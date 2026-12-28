using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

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
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-stage",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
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

            // بدء مرحلة يجعل مخزن المشروع «قيد التنفيذ» (بند 4)
            // ولو كان مخزنًا «متوقفة»/«مكتملة» قديمة، ما لم
            // مؤرشفًا أو مكتملًا فعلًا بكل مراحله النهائية.
            var projectStages = await _context.SiteProjectStages
                .Where(s => s.ProjectId == stage.ProjectId)
                .ToListAsync();
            if (!stage.Project.IsArchived
                && !SiteProjectService.AllLeafStagesCompleted(projectStages))
            {
                stage.Project.Status = "قيد التنفيذ";
                stage.Project.CompletedAt = null;
                stage.Project.UpdatedAt = DateTime.UtcNow;
            }

            // حفظ واحد ذري: المرحلة وحالة/نسبة المشروع وسجل
            // التدقيق معًا — حفظات متفرقة كانت تترك المرحلة
            // جارية بنسبة مشروع قديمة أو بلا سجل لو فشل حفظ لاحق.
            await QueueProjectProgressRecalculationAsync(stage.ProjectId,
                suppressInProgress: stage.Project.IsArchived);
            QueueAuditLog(stage.ProjectId, "StageStarted", $"بدء المرحلة: {stage.StageName}", null, null, stageId);
            await _context.SaveChangesAsync();

            return stage;
        }

        // إنهاء مرحلة
        public async Task<SiteProjectStage> CompleteStageAsync(int stageId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-stage",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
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

            // نسبة المشروع وحالته: الإكمال من اكتمال كل المراحل
            // النهائية فقط داخل إعادة الحساب (بندا 3 و5) — مرحلة
            // أب غير مكتملة لا تمنع، وCompletedAt عند الانتقال فقط.
            // إعادة الحساب والتدقيق في الحفظ الذري نفسه مع المرحلة.
            await QueueProjectProgressRecalculationAsync(stage.ProjectId);
            QueueAuditLog(stage.ProjectId, "StageCompleted", $"إنهاء المرحلة: {stage.StageName}", null, null, stageId);
            await _context.SaveChangesAsync();

            // الإكمال عند 100% — الاستحقاق يصل لكامل نصيب المرحلة (Delta صفر عادةً لأن التقدم سبقه)
            await ApplySupervisionFeeHookAsync(stage, stage.ProgressPercentage, 100m);

            return stage;
        }

        // تحديث نسبة إنجاز مرحلة
        public async Task<SiteProjectStage> UpdateStageProgressAsync(int stageId, decimal progress)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-stage",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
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

            // نزول مرحلة مكتملة تحت 100٪ يخرجها من الإكمال
            // (بند 3): قيد التنفيذ إن بقي تقدم، ولم تبدأ عند
            // صفر، وتاريخ الانتهاء الفعلي يُمسح. ومرحلة جارية
            // ترجع نسبتها لصفر ترجع «لم تبدأ» كذلك لا تبقى
            // جارية بلا تقدم. ورفع جارية إلى 100٪ بلا إنهاء
            // يبقيها قيد التنفيذ فلا يُكمل المشروع.
            if ((stage.Status == "مكتملة" && progress < 100m)
                || (stage.Status == "قيد التنفيذ" && progress == 0m))
            {
                stage.Status = progress > 0m ? "قيد التنفيذ" : "لم تبدأ";
                stage.ActualEndDate = null;
            }

            // المرحلة ونسبة المشروع والتدقيق في حفظ واحد ذري
            await QueueProjectProgressRecalculationAsync(stage.ProjectId);
            QueueAuditLog(stage.ProjectId, "StageProgressUpdated",
                $"تحديث نسبة إنجاز المرحلة: {stage.StageName}",
                oldProgress.ToString(),
                progress.ToString(),
                stageId);
            await _context.SaveChangesAsync();

            // تحديث استحقاق أتعاب الإشراف (عقود المبلغ الثابت)
            await ApplySupervisionFeeHookAsync(stage, oldProgress, progress);

            return stage;
        }

        // تسجيل توقف مرحلة
        public async Task<SiteStagePause> PauseStageAsync(int stageId, string reason, string? additionalDescription = null, bool isExcludedFromDuration = false, bool showReasonToClient = false)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-stage",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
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

            // تحديث حالة المشروع إذا لم تبق مرحلة نهائية قيد
            // التنفيذ (الأب الجاري لا يُحسب، بند 5)
            var projectStages = await _context.SiteProjectStages
                .Where(s => s.ProjectId == stage.ProjectId)
                .ToListAsync();
            var inProgressStages = SiteProjectService.LeafStages(projectStages)
                .Count(s => s.Status == "قيد التنفيذ" && s.Id != stageId);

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
            QueueAuditLog(stage.ProjectId, "StagePaused", $"توقف المرحلة: {stage.StageName}", null, reason, stageId);
            await _context.SaveChangesAsync();

            return pause;
        }

        // استئناف مرحلة متوقفة
        public async Task<SiteStagePause> ResumeStageAsync(int stageId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-stage",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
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

            // استئناف مرحلة يجعل مخزن المشروع «قيد التنفيذ»
            // (بند 4) ما لم مؤرشفًا أو مكتملًا فعلًا بكل
            // مراحله النهائية — كان الاستئناف يترك المخزن
            // «متوقفة» رغم مرحلة جارية.
            var projectStages = await _context.SiteProjectStages
                .Where(s => s.ProjectId == stage.ProjectId)
                .ToListAsync();
            if (!stage.Project.IsArchived
                && !SiteProjectService.AllLeafStagesCompleted(projectStages))
            {
                stage.Project.Status = "قيد التنفيذ";
                stage.Project.CompletedAt = null;
                stage.Project.UpdatedAt = DateTime.UtcNow;
            }

            QueueAuditLog(stage.ProjectId, "StageResumed", $"استئناف المرحلة: {stage.StageName}", null, null, stageId);
            await _context.SaveChangesAsync();

            return pause;
        }

        // إعادة فتح مرحلة مكتملة
        public async Task<SiteProjectStage> ReopenStageAsync(int stageId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-stage",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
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

            await QueueProjectProgressRecalculationAsync(stage.ProjectId);
            QueueAuditLog(stage.ProjectId, "StageReopened",
                $"إعادة فتح المرحلة: {stage.StageName}",
                oldEndDate?.ToString(),
                null,
                stageId);
            await _context.SaveChangesAsync();

            // إعادة الفتح لا تغيّر نسبة التقدم بذاتها — أي تخفيض لاحق للتقدم يضبط الاستحقاق عبر Hook التحديث
            await ApplySupervisionFeeHookAsync(stage, stage.ProgressPercentage, stage.ProgressPercentage);

            return stage;
        }

        // حساب تأخير المرحلة (بالأيام) بتاريخ محلي (بند 12):
        // مرحلة لم تبدأ تتأخر من تاريخها المخطط كالجارية،
        // والمكتملة يقف تأخيرها عند انتهائها الفعلي (بند 16).
        public int? CalculateStageDelay(SiteProjectStage stage) =>
            CalculateStageDelay(stage, DateTime.Today);

        /// <param name="localToday">
        /// اليوم المحلي الذي يُقاس عنده التأخير؛ تفاصيل مشروع
        /// مؤرشف تمرّر تاريخ الأرشفة المحلي فيقف التأخير عنده.
        /// </param>
        public static int? CalculateStageDelay(
            SiteProjectStage stage, DateTime localToday)
        {
            if (!stage.PlannedEndDate.HasValue)
                return null;
            var plannedEnd = stage.PlannedEndDate.Value.Date;

            if (stage.Status == "مكتملة")
            {
                if (!stage.ActualEndDate.HasValue)
                    return null; // مكتملة بلا انتهاء فعلي: لا تأخير نامٍ
                return (stage.ActualEndDate.Value.ToLocalTime().Date
                    - plannedEnd).Days;
            }

            // لم تبدأ / قيد التنفيذ / متوقفة: PlannedEnd < Today
            // المحلي يعني متأخرة بعدد الأيام الفرق.
            return (localToday.Date - plannedEnd).Days;
        }

        /// <summary>
        /// أيام التوقف بدمج الفترات المتداخلة وبتواريخ محلية
        /// (بند 16): توقفا مرحلتين في الأيام نفسها لا يُحسبان
        /// مرتين، والتوقف المفتوح يقف عند اليوم المحلي أو عند
        /// stopAtUtc (إكمال/أرشفة المشروع) أيهما أسبق.
        /// أوقات التوقف مخزنة UTC فتُحوَّل محليًا قبل أخذ التاريخ.
        /// </summary>
        public static int MergedPauseDays(
            IEnumerable<SiteStagePause> pauses, DateTime localToday,
            DateTime? stopAtUtc = null)
        {
            var stopLocal = stopAtUtc?.ToLocalTime().Date;
            var intervals = new List<(DateTime Start, DateTime End)>();
            foreach (var pause in pauses)
            {
                var start = pause.PauseStartTime.ToLocalTime().Date;
                var end = pause.ResumeTime.HasValue
                    ? pause.ResumeTime.Value.ToLocalTime().Date
                    : localToday.Date;
                if (stopLocal.HasValue && end > stopLocal.Value)
                    end = stopLocal.Value;
                if (end > start)
                    intervals.Add((start, end));
            }

            int total = 0;
            DateTime? mergedStart = null, mergedEnd = null;
            foreach (var (start, end) in intervals.OrderBy(i => i.Start))
            {
                if (mergedStart == null)
                {
                    mergedStart = start;
                    mergedEnd = end;
                }
                else if (start <= mergedEnd!.Value)
                {
                    if (end > mergedEnd.Value) mergedEnd = end;
                }
                else
                {
                    total += (mergedEnd.Value - mergedStart.Value).Days;
                    mergedStart = start;
                    mergedEnd = end;
                }
            }
            if (mergedStart != null)
                total += (mergedEnd!.Value - mergedStart.Value).Days;
            return total;
        }

        // حساب المدة الفعلية للمرحلة: تواريخ محلية، وفترات
        // التوقف المستبعدة مدموجة المتداخل لا تُطرح مرتين.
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

        // إعادة حساب نسبة إنجاز المشروع وحالته المخزنة من
        // المراحل النهائية فقط (بنود 3 و5) بالمنطق الموحد
        // الوحيد نفسه للنسخ والاستيراد وإضافة مرحلة: لا إكمال
        // عند 100٪ بلا إنهاء كل النهائية، وCompletedAt عند
        // الانتقال فقط ويُمسح عند الخروج.
        // إعادة الحساب في الذاكرة على الكيانات المتعقَّبة نفسها
        // (قيم المرحلة المعدَّلة ظاهرة فيها قبل الحفظ) بلا حفظ
        // مستقل: المستدعي يحفظ المرحلة والمشروع والتدقيق مرة
        // واحدة ذريًا.
        private async Task QueueProjectProgressRecalculationAsync(
            int projectId, bool suppressInProgress = false)
        {
            var project = await _context.SiteProjects
                .Include(p => p.Stages)
                .FirstOrDefaultAsync(p => p.Id == projectId);

            if (project == null)
                return;

            SiteProjectService.ApplyLeafProgressAndStatus(
                project, project.Stages, DateTime.UtcNow,
                suppressInProgress);
            project.UpdatedAt = DateTime.UtcNow;
        }

        // تجهيز سجل تدقيق ليُحفظ مع عملية المرحلة نفسها ذريًا
        private void QueueAuditLog(int projectId, string eventType, string description, string? oldValue, string? newValue, int? relatedStageId = null)
        {
            _context.SiteAuditLogs.Add(new SiteAuditLog
            {
                ProjectId = projectId,
                EventType = eventType,
                Description = description,
                OldValue = oldValue,
                NewValue = newValue,
                PerformedAt = DateTime.UtcNow,
                RelatedStageId = relatedStageId
            });
        }

        // إضافة سجل تدقيق بحفظ مستقل — لمسار خطأ خطاف الأتعاب
        // وحده، بعد أن حُفظت عملية المرحلة أصلًا (فشل الخطاف
        // مقصود ألا يُسقطها، لكنه يُسجَّل).
        private async Task AddAuditLogAsync(int projectId, string eventType, string description, string? oldValue, string? newValue, int? relatedStageId = null)
        {
            QueueAuditLog(projectId, eventType, description, oldValue, newValue, relatedStageId);
            await _context.SaveChangesAsync();
        }
    }
}
