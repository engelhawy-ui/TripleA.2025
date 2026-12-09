using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteProjectService
    {
        private readonly AppDbContext _context;

        public SiteProjectService(AppDbContext context)
        {
            _context = context;
        }

        // الحصول على جميع المواقع
        public async Task<List<SiteProject>> GetAllProjectsAsync()
        {
            return await _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ProjectType)
                .Include(p => p.ResponsibleEngineer)
                .Where(p => !p.IsArchived)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();
        }

        // الحصول على موقع بالمعرف
        public async Task<SiteProject?> GetProjectByIdAsync(int id)
        {
            return await _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ProjectType)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.Stages)
                    .ThenInclude(s => s.ResponsibleEngineer)
                .Include(p => p.Stages)
                    .ThenInclude(s => s.Pauses)
                .Include(p => p.DailyLogs)
                .Include(p => p.Attachments)
                .Include(p => p.Notes)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        // إنشاء موقع جديد
        public async Task<SiteProject> CreateProjectAsync(SiteProject project)
        {
            // إنشاء كود المشروع
            project.ProjectCode = await GenerateProjectCodeAsync();
            project.CreatedAt = DateTime.UtcNow;
            project.Status = "لم تبدأ";
            project.ProgressPercentage = 0m;

            _context.SiteProjects.Add(project);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(project.Id, "ProjectCreated", "إنشاء مشروع جديد", null, null);

            return project;
        }

        // تحديث موقع
        public async Task<SiteProject> UpdateProjectAsync(SiteProject project)
        {
            var existing = await _context.SiteProjects.FindAsync(project.Id);
            if (existing == null)
                throw new Exception("الموقع غير موجود");

            project.UpdatedAt = DateTime.UtcNow;
            _context.Entry(existing).CurrentValues.SetValues(project);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(project.Id, "ProjectUpdated", "تحديث بيانات المشروع", null, null);

            return project;
        }

        // أرشفة موقع
        public async Task ArchiveProjectAsync(int projectId)
        {
            var project = await _context.SiteProjects.FindAsync(projectId);
            if (project == null)
                throw new Exception("الموقع غير موجود");

            project.IsArchived = true;
            project.ArchivedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await AddAuditLogAsync(projectId, "ProjectArchived", "أرشفة المشروع", null, null);
        }

        // الحصول على إحصائيات المواقع
        public async Task<Dictionary<string, int>> GetProjectStatisticsAsync()
        {
            var projects = await _context.SiteProjects
                .Where(p => !p.IsArchived)
                .ToListAsync();

            return new Dictionary<string, int>
            {
                ["Total"] = projects.Count,
                ["InProgress"] = projects.Count(p => p.Status == "قيد التنفيذ"),
                ["Stopped"] = projects.Count(p => p.Status == "متوقفة"),
                ["Delayed"] = projects.Count(p => IsProjectDelayed(p)),
                ["Completed"] = projects.Count(p => p.Status == "مكتملة")
            };
        }

        // البحث في المواقع
        public async Task<List<SiteProject>> SearchProjectsAsync(string searchTerm, int? typeId = null, int? engineerId = null, int? clientId = null)
        {
            var query = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ProjectType)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.Stages)
                .Where(p => !p.IsArchived);

            if (!string.IsNullOrEmpty(searchTerm))
            {
                query = query.Where(p =>
                    p.ProjectName.Contains(searchTerm) ||
                    p.ProjectCode.Contains(searchTerm) ||
                    p.Client.OwnerName.Contains(searchTerm) ||
                    p.SiteAddress.Contains(searchTerm) ||
                    (p.PhoneNumber != null && p.PhoneNumber.Contains(searchTerm)) ||
                    (p.PieceNumber != null && p.PieceNumber.Contains(searchTerm)));
            }

            if (typeId.HasValue)
                query = query.Where(p => p.ProjectTypeId == typeId.Value);

            if (engineerId.HasValue)
                query = query.Where(p => p.ResponsibleEngineerId == engineerId.Value);

            if (clientId.HasValue)
                query = query.Where(p => p.ClientId == clientId.Value);

            var projects = await query.OrderByDescending(p => p.CreatedAt).ToListAsync();

            // تحديث حالة المشروع بناءً على المراحل
            foreach (var project in projects)
            {
                if (project.Stages != null && project.Stages.Any())
                {
                    var hasInProgress = project.Stages.Any(s => s.Status == "قيد التنفيذ");
                    var hasStopped = project.Stages.Any(s => s.Status == "متوقفة");
                    var allCompleted = project.Stages.All(s => s.Status == "مكتملة");

                    if (hasInProgress)
                        project.Status = "قيد التنفيذ";
                    else if (hasStopped)
                        project.Status = "متوقفة";
                    else if (allCompleted)
                        project.Status = "مكتملة";
                    else
                        project.Status = "لم تبدأ";
                }
            }

            return projects;
        }

        // توليد كود المشروع
        private async Task<string> GenerateProjectCodeAsync()
        {
            var lastProject = await _context.SiteProjects
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync();

            if (lastProject == null)
                return "PRJ001";

            var lastCode = lastProject.ProjectCode;
            var numberPart = lastCode.Substring(3);
            if (int.TryParse(numberPart, out int number))
            {
                return $"PRJ{number + 1:D3}";
            }

            return $"PRJ{lastProject.Id + 1:D3}";
        }

        // التحقق من تأخير المشروع
        private bool IsProjectDelayed(SiteProject project)
        {
            if (project.PlannedEndDate == null || project.Status == "مكتملة")
                return false;

            return DateTime.UtcNow > project.PlannedEndDate.Value;
        }

        // إضافة سجل تدقيق
        private async Task AddAuditLogAsync(int projectId, string eventType, string description, string? oldValue, string? newValue)
        {
            var log = new SiteAuditLog
            {
                ProjectId = projectId,
                EventType = eventType,
                Description = description,
                OldValue = oldValue,
                NewValue = newValue,
                PerformedAt = DateTime.UtcNow
            };

            _context.SiteAuditLogs.Add(log);
            await _context.SaveChangesAsync();
        }
    }
}
