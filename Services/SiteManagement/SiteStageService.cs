using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteStageService
    {
        private readonly AppDbContext _context;

        public SiteStageService(AppDbContext context)
        {
            _context = context;
        }

        // بدء مرحلة
        public async Task<SiteProjectStage> StartStageAsync(int stageId)
        {
            var stage = await _context.SiteProjectStages
                .Include(s => s.Project)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            if (stage.Status != "لم تبدأ")
                throw new Exception("المرحلة بدأت بالفعل");

            stage.Status = "قيد التنفيذ";
            stage.ActualStartDate = DateTime.UtcNow;
            stage.LastUpdatedAt = DateTime.UtcNow;

            // تحديث حالة المشروع إذا كان لم يبدأ
            if (stage.Project.Status == "لم تبدأ")
            {
                stage.Project.Status = "قيد التنفيذ";
                stage.Project.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync();

            // تحديث نسبة إنجاز المشروع
            await RecalculateProjectProgressAsync(stage.ProjectId);

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(stage.ProjectId, "StageStarted", $"بدء المرحلة: {stage.StageName}", null, null, stageId);

            return stage;
        }

        // إنهاء مرحلة
        public async Task<SiteProjectStage> CompleteStageAsync(int stageId)
        {
            var stage = await _context.SiteProjectStages
                .Include(s => s.Project)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            if (stage.Status != "قيد التنفيذ")
                throw new Exception("المرحلة ليست قيد التنفيذ");

            if (stage.ProgressPercentage < 100m)
                throw new Exception("نسبة إنجاز المرحلة أقل من 100%");

            stage.Status = "مكتملة";
            stage.ActualEndDate = DateTime.UtcNow;
            stage.ProgressPercentage = 100m;
            stage.LastUpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            // تحديث نسبة إنجاز المشروع
            await RecalculateProjectProgressAsync(stage.ProjectId);

            // تحديث حالة المشروع إذا جميع المراحل مكتملة
            var allStages = await _context.SiteProjectStages
                .Where(s => s.ProjectId == stage.ProjectId)
                .ToListAsync();

            if (allStages.All(s => s.Status == "مكتملة"))
            {
                stage.Project.Status = "مكتملة";
                stage.Project.CompletedAt = DateTime.UtcNow;
                stage.Project.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(stage.ProjectId, "StageCompleted", $"إنهاء المرحلة: {stage.StageName}", null, null, stageId);

            // الإكمال عند 100% — الاستحقاق يصل لكامل نصيب المرحلة (Delta صفر عادةً لأن التقدم سبقه)
            await ApplySupervisionFeeHookAsync(stage, stage.ProgressPercentage, 100m);

            return stage;
        }

        // تحديث نسبة إنجاز مرحلة
        public async Task<SiteProjectStage> UpdateStageProgressAsync(int stageId, decimal progress)
        {
            var stage = await _context.SiteProjectStages
                .Include(s => s.Project)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            if (progress < 0 || progress > 100)
                throw new Exception("نسبة الإنجاز يجب أن تكون بين 0 و 100");

            var oldProgress = stage.ProgressPercentage;
            stage.ProgressPercentage = progress;
            stage.LastUpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            // تحديث نسبة إنجاز المشروع
            await RecalculateProjectProgressAsync(stage.ProjectId);

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(stage.ProjectId, "StageProgressUpdated",
                $"تحديث نسبة إنجاز المرحلة: {stage.StageName}",
                oldProgress.ToString(),
                progress.ToString(),
                stageId);

            // تحديث استحقاق أتعاب الإشراف (عقود المبلغ الثابت)
            await ApplySupervisionFeeHookAsync(stage, oldProgress, progress);

            return stage;
        }

        // تسجيل توقف مرحلة
        public async Task<SiteStagePause> PauseStageAsync(int stageId, string reason, string? additionalDescription = null, bool isExcludedFromDuration = false, bool showReasonToClient = false)
        {
            var stage = await _context.SiteProjectStages
                .Include(s => s.Project)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            if (stage.Status != "قيد التنفيذ")
                throw new Exception("المرحلة ليست قيد التنفيذ");

            // التحقق من عدم وجود توقف مفتوح
            var existingPause = await _context.SiteStagePauses
                .Where(p => p.StageId == stageId && p.ResumeTime == null)
                .FirstOrDefaultAsync();

            if (existingPause != null)
                throw new Exception("يوجد توقف مفتوح بالفعل لهذه المرحلة");

            stage.Status = "متوقفة";
            stage.LastUpdatedAt = DateTime.UtcNow;

            // تحديث حالة المشروع إذا كانت المرحلة الوحيدة قيد التنفيذ
            var inProgressStages = await _context.SiteProjectStages
                .Where(s => s.ProjectId == stage.ProjectId && s.Status == "قيد التنفيذ" && s.Id != stageId)
                .CountAsync();

            if (inProgressStages == 0)
            {
                stage.Project.Status = "متوقفة";
                stage.Project.UpdatedAt = DateTime.UtcNow;
            }

            var pause = new SiteStagePause
            {
                ProjectId = stage.ProjectId,
                StageId = stageId,
                PauseStartTime = DateTime.UtcNow,
                PauseReason = reason,
                AdditionalDescription = additionalDescription,
                IsExcludedFromDuration = isExcludedFromDuration,
                ShowReasonToClient = showReasonToClient,
                CreatedAt = DateTime.UtcNow
            };

            _context.SiteStagePauses.Add(pause);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(stage.ProjectId, "StagePaused", $"توقف المرحلة: {stage.StageName}", null, reason, stageId);

            return pause;
        }

        // استئناف مرحلة متوقفة
        public async Task<SiteStagePause> ResumeStageAsync(int stageId)
        {
            var stage = await _context.SiteProjectStages
                .Include(s => s.Project)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            if (stage.Status != "متوقفة")
                throw new Exception("المرحلة ليست متوقفة");

            var pause = await _context.SiteStagePauses
                .Where(p => p.StageId == stageId && p.ResumeTime == null)
                .FirstOrDefaultAsync();

            if (pause == null)
                throw new Exception("لا يوجد توقف مفتوح لهذه المرحلة");

            stage.Status = "قيد التنفيذ";
            stage.LastUpdatedAt = DateTime.UtcNow;
            pause.ResumeTime = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(stage.ProjectId, "StageResumed", $"استئناف المرحلة: {stage.StageName}", null, null, stageId);

            return pause;
        }

        // إعادة فتح مرحلة مكتملة
        public async Task<SiteProjectStage> ReopenStageAsync(int stageId)
        {
            var stage = await _context.SiteProjectStages
                .Include(s => s.Project)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            if (stage.Status != "مكتملة")
                throw new Exception("المرحلة ليست مكتملة");

            var oldEndDate = stage.ActualEndDate;
            stage.Status = "قيد التنفيذ";
            stage.ActualEndDate = null;
            stage.LastUpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            // تحديث نسبة إنجاز المشروع
            await RecalculateProjectProgressAsync(stage.ProjectId);

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(stage.ProjectId, "StageReopened",
                $"إعادة فتح المرحلة: {stage.StageName}",
                oldEndDate?.ToString(),
                null,
                stageId);

            // إعادة الفتح لا تغيّر نسبة التقدم بذاتها — أي تخفيض لاحق للتقدم يضبط الاستحقاق عبر Hook التحديث
            await ApplySupervisionFeeHookAsync(stage, stage.ProgressPercentage, stage.ProgressPercentage);

            return stage;
        }

        // حساب تأخير المرحلة (بالأيام)
        public int? CalculateStageDelay(SiteProjectStage stage)
        {
            if (stage.Status == "لم تبدأ")
                return null;

            if (stage.Status == "مكتملة")
            {
                if (stage.ActualEndDate.HasValue && stage.PlannedEndDate.HasValue)
                {
                    return (int)(stage.ActualEndDate.Value - stage.PlannedEndDate.Value).TotalDays;
                }
                return null;
            }

            // قيد التنفيذ أو متوقفة
            if (stage.PlannedEndDate.HasValue)
            {
                return (int)(DateTime.UtcNow - stage.PlannedEndDate.Value).TotalDays;
            }

            return null;
        }

        // حساب المدة الفعلية للمرحلة
        public int? CalculateActualDuration(SiteProjectStage stage)
        {
            if (!stage.ActualStartDate.HasValue)
                return null;

            var endDate = stage.ActualEndDate ?? DateTime.UtcNow;
            var duration = (int)(endDate - stage.ActualStartDate.Value).TotalDays;

            // استبعاد فترات التوقف
            var pauses = _context.SiteStagePauses
                .Where(p => p.StageId == stage.Id && p.IsExcludedFromDuration && p.ResumeTime.HasValue)
                .ToList();

            foreach (var pause in pauses)
            {
                if (pause.ResumeTime.HasValue)
                {
                    duration -= (int)(pause.ResumeTime.Value - pause.PauseStartTime).TotalDays;
                }
            }

            return duration > 0 ? duration : 0;
        }

        // ربط أتعاب الإشراف (v1.3.00): يُستدعى بعد أي تغيير في تقدم مرحلة.
        // فشل الربط لا يُسقط عملية المرحلة نفسها، لكنه لا يمر بصمت — يُسجَّل في سجل تدقيق المشروع.
        private async Task ApplySupervisionFeeHookAsync(SiteProjectStage stage, decimal oldProgress, decimal newProgress)
        {
            try
            {
                var feeService = new SupervisionFeeService(_context);
                await feeService.OnStageProgressChangedAsync(stage, oldProgress, newProgress);
            }
            catch (Exception ex)
            {
                await AddAuditLogAsync(stage.ProjectId, "SupervisionFeeError",
                    $"تعذّر تحديث استحقاق أتعاب الإشراف للمرحلة: {stage.StageName} — {ex.Message}",
                    oldProgress.ToString(), newProgress.ToString(), stage.Id);
            }
        }

        // إعادة حساب نسبة إنجاز المشروع
        private async Task RecalculateProjectProgressAsync(int projectId)
        {
            var project = await _context.SiteProjects
                .Include(p => p.Stages)
                .FirstOrDefaultAsync(p => p.Id == projectId);

            if (project == null)
                return;

            if (!project.Stages.Any())
            {
                project.ProgressPercentage = 0m;
            }
            else
            {
                // حساب بناءً على الأوزان
                var totalWeight = project.Stages.Sum(s => s.Weight);
                if (totalWeight > 0)
                {
                    var weightedProgress = project.Stages.Sum(s => s.Weight * s.ProgressPercentage);
                    project.ProgressPercentage = weightedProgress / totalWeight;
                }
                else
                {
                    // إذا لم تكن هناك أوزان، استخدم المتوسط البسيط
                    project.ProgressPercentage = project.Stages.Average(s => s.ProgressPercentage);
                }
            }

            // تحديث حالة المشروع
            if (project.ProgressPercentage >= 100m)
            {
                project.Status = "مكتملة";
                project.CompletedAt = DateTime.UtcNow;
            }
            else if (project.ProgressPercentage > 0)
            {
                project.Status = "قيد التنفيذ";
            }

            project.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // إضافة سجل تدقيق
        private async Task AddAuditLogAsync(int projectId, string eventType, string description, string? oldValue, string? newValue, int? relatedStageId = null)
        {
            var log = new SiteAuditLog
            {
                ProjectId = projectId,
                EventType = eventType,
                Description = description,
                OldValue = oldValue,
                NewValue = newValue,
                PerformedAt = DateTime.UtcNow,
                RelatedStageId = relatedStageId
            };

            _context.SiteAuditLogs.Add(log);
            await _context.SaveChangesAsync();
        }
    }
}
