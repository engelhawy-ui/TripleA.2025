using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteTemplateService
    {
        private readonly AppDbContext _context;

        public SiteTemplateService(AppDbContext context)
        {
            _context = context;
        }

        // الحصول على جميع القوالب
        public async Task<List<SiteWorkflowTemplate>> GetAllTemplatesAsync()
        {
            return await _context.SiteWorkflowTemplates
                .Include(t => t.ProjectType)
                .Include(t => t.Stages)
                .Where(t => t.IsActive)
                .OrderBy(t => t.ProjectType.SortOrder)
                .ThenBy(t => t.TemplateName)
                .ToListAsync();
        }

        // الحصول على قوالب حسب نوع المشروع
        public async Task<List<SiteWorkflowTemplate>> GetTemplatesByProjectTypeAsync(int projectTypeId)
        {
            return await _context.SiteWorkflowTemplates
                .Include(t => t.ProjectType)
                .Include(t => t.Stages)
                    .ThenInclude(s => s.ParentStage)
                .Where(t => t.ProjectTypeId == projectTypeId && t.IsActive)
                .OrderBy(t => t.TemplateName)
                .ToListAsync();
        }

        // إنشاء قالب جديد
        public async Task<SiteWorkflowTemplate> CreateTemplateAsync(SiteWorkflowTemplate template)
        {
            template.CreatedAt = DateTime.UtcNow;
            template.IsActive = true;

            _context.SiteWorkflowTemplates.Add(template);
            await _context.SaveChangesAsync();

            return template;
        }

        // تحديث قالب
        public async Task<SiteWorkflowTemplate> UpdateTemplateAsync(SiteWorkflowTemplate template)
        {
            var existing = await _context.SiteWorkflowTemplates.FindAsync(template.Id);
            if (existing == null)
                throw new Exception("القالب غير موجود");

            template.UpdatedAt = DateTime.UtcNow;
            _context.Entry(existing).CurrentValues.SetValues(template);
            await _context.SaveChangesAsync();

            return template;
        }

        // نسخ مراحل من قالب إلى مشروع
        public async Task<List<SiteProjectStage>> CopyTemplateStagesToProjectAsync(int templateId, int projectId)
        {
            var template = await _context.SiteWorkflowTemplates
                .Include(t => t.Stages)
                    .ThenInclude(s => s.SubStages)
                .FirstOrDefaultAsync(t => t.Id == templateId);

            if (template == null)
                throw new Exception("القالب غير موجود");

            var project = await _context.SiteProjects.FindAsync(projectId);
            if (project == null)
                throw new Exception("المشروع غير موجود");

            var stages = new List<SiteProjectStage>();
            var stageMapping = new Dictionary<int, int>(); // ربط المراحل بالمراحل الفرعية

            // نسخ المراحل الرئيسية أولاً
            foreach (var templateStage in template.Stages.Where(s => s.ParentStageId == null).OrderBy(s => s.SortOrder))
            {
                var newStage = new SiteProjectStage
                {
                    ProjectId = projectId,
                    StageName = templateStage.StageName,
                    Description = templateStage.Description,
                    SortOrder = templateStage.SortOrder,
                    PlannedDurationDays = templateStage.PlannedDurationDays,
                    Weight = templateStage.DefaultWeight,
                    Status = "لم تبدأ",
                    ProgressPercentage = 0m
                };

                _context.SiteProjectStages.Add(newStage);
                await _context.SaveChangesAsync();

                stages.Add(newStage);
                stageMapping[templateStage.Id] = newStage.Id;
            }

            // نسخ المراحل الفرعية
            foreach (var templateStage in template.Stages.Where(s => s.ParentStageId != null).OrderBy(s => s.SortOrder))
            {
                if (stageMapping.ContainsKey(templateStage.ParentStageId.Value))
                {
                    var newStage = new SiteProjectStage
                    {
                        ProjectId = projectId,
                        StageName = templateStage.StageName,
                        Description = templateStage.Description,
                        SortOrder = templateStage.SortOrder,
                        ParentStageId = stageMapping[templateStage.ParentStageId.Value],
                        PlannedDurationDays = templateStage.PlannedDurationDays,
                        Weight = templateStage.DefaultWeight,
                        Status = "لم تبدأ",
                        ProgressPercentage = 0m
                    };

                    _context.SiteProjectStages.Add(newStage);
                    await _context.SaveChangesAsync();

                    stages.Add(newStage);
                }
            }

            // تسجيل سجل التدقيق
            var log = new SiteAuditLog
            {
                ProjectId = projectId,
                EventType = "TemplateCopied",
                Description = $"نسخ القالب: {template.TemplateName}",
                PerformedAt = DateTime.UtcNow
            };

            _context.SiteAuditLogs.Add(log);
            await _context.SaveChangesAsync();
            await SyncProjectAfterAddingStagesAsync(projectId);

            return stages;
        }

        // إضافة مراحل (قالب/نسخ) تعيد حساب نسبة المشروع
        // وحالته من النهائية فقط (بندا 3 و5): مشروع مكتمل
        // أُضيفت له مراحل يخرج من الإكمال ويُمسح CompletedAt.
        private async Task SyncProjectAfterAddingStagesAsync(int projectId)
        {
            var project = await _context.SiteProjects
                .Include(p => p.Stages)
                .FirstOrDefaultAsync(p => p.Id == projectId);
            if (project == null) return;
            SiteProjectService.ApplyLeafProgressAndStatus(
                project, project.Stages, DateTime.UtcNow);
            project.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // نسخ مراحل من مشروع آخر
        public async Task<List<SiteProjectStage>> CopyProjectStagesAsync(int sourceProjectId, int targetProjectId)
        {
            var sourceProject = await _context.SiteProjects
                .Include(p => p.Stages)
                    .ThenInclude(s => s.SubStages)
                .FirstOrDefaultAsync(p => p.Id == sourceProjectId);

            if (sourceProject == null)
                throw new Exception("المشروع المصدر غير موجود");

            var targetProject = await _context.SiteProjects.FindAsync(targetProjectId);
            if (targetProject == null)
                throw new Exception("المشروع الهدف غير موجود");

            var stages = new List<SiteProjectStage>();
            var stageMapping = new Dictionary<int, int>();

            // نسخ المراحل الرئيسية
            foreach (var sourceStage in sourceProject.Stages.Where(s => s.ParentStageId == null).OrderBy(s => s.SortOrder))
            {
                var newStage = new SiteProjectStage
                {
                    ProjectId = targetProjectId,
                    StageName = sourceStage.StageName,
                    Description = sourceStage.Description,
                    SortOrder = sourceStage.SortOrder,
                    PlannedDurationDays = sourceStage.PlannedDurationDays,
                    Weight = sourceStage.Weight,
                    IsInContractScope = sourceStage.IsInContractScope,
                    FixedFeeShareOverride = sourceStage.FixedFeeShareOverride,
                    Status = "لم تبدأ",
                    ProgressPercentage = 0m
                };

                _context.SiteProjectStages.Add(newStage);
                await _context.SaveChangesAsync();

                stages.Add(newStage);
                stageMapping[sourceStage.Id] = newStage.Id;
            }

            // نسخ المراحل الفرعية
            foreach (var sourceStage in sourceProject.Stages.Where(s => s.ParentStageId != null).OrderBy(s => s.SortOrder))
            {
                if (stageMapping.ContainsKey(sourceStage.ParentStageId.Value))
                {
                    var newStage = new SiteProjectStage
                    {
                        ProjectId = targetProjectId,
                        StageName = sourceStage.StageName,
                        Description = sourceStage.Description,
                        SortOrder = sourceStage.SortOrder,
                        ParentStageId = stageMapping[sourceStage.ParentStageId.Value],
                        PlannedDurationDays = sourceStage.PlannedDurationDays,
                        Weight = sourceStage.Weight,
                        IsInContractScope = sourceStage.IsInContractScope,
                        FixedFeeShareOverride = sourceStage.FixedFeeShareOverride,
                        Status = "لم تبدأ",
                        ProgressPercentage = 0m
                    };

                    _context.SiteProjectStages.Add(newStage);
                    await _context.SaveChangesAsync();

                    stages.Add(newStage);
                }
            }

            // تسجيل سجل التدقيق
            var log = new SiteAuditLog
            {
                ProjectId = targetProjectId,
                EventType = "ProjectStagesCopied",
                Description = $"نسخ مراحل من مشروع: {sourceProject.ProjectName}",
                PerformedAt = DateTime.UtcNow
            };

            _context.SiteAuditLogs.Add(log);
            await _context.SaveChangesAsync();
            await SyncProjectAfterAddingStagesAsync(targetProjectId);

            return stages;
        }

        // حذف قالب (تعطيل فقط)
        public async Task DisableTemplateAsync(int templateId)
        {
            var template = await _context.SiteWorkflowTemplates.FindAsync(templateId);
            if (template == null)
                throw new Exception("القالب غير موجود");

            template.IsActive = false;
            await _context.SaveChangesAsync();
        }
    }
}
