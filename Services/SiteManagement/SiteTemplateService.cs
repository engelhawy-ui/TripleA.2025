using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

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
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteTemplates, "site-template",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            return await _context.SiteWorkflowTemplates
                .Include(t => t.ProjectType)
                .Include(t => t.Stages)
                .Where(t => t.IsActive)
                .OrderBy(t => t.ProjectType.SortOrder)
                .ThenBy(t => t.TemplateName)
                .ToListAsync();
        }

        // الحصول على قوالب حسب نوع المشروع
         // إنشاء قالب جديد
        public async Task<SiteWorkflowTemplate> CreateTemplateAsync(SiteWorkflowTemplate template)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteTemplates, "site-template",
                (template.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            template.CreatedAt = DateTime.UtcNow;
            template.IsActive = true;

            _context.SiteWorkflowTemplates.Add(template);
            await _context.SaveChangesAsync();

            return template;
        }

        // تحديث قالب
         /// <summary>
        /// نسخ مراحل بكل مستوياتها (رئيسية وفرعية وفرعية الفرعية…)
        /// بترتيب الأب قبل الابن مهما كان عمق الشجرة — كان النسخ
        /// القديم يقف عند مستويين فيُسقط الأحفاد بصمت. سلسلة أب
        /// منقطعة أو دائرية ترفض النسخ كله برسالة صريحة قبل أي
        /// حفظ، فلا نسخ جزئي صامت ولا مراحل متخطاة بلا تنبيه.
        /// </summary>
        private async Task<List<SiteProjectStage>> CopyStagesAllLevelsAsync<TSource>(
            IReadOnlyCollection<TSource> sources,
            Func<TSource, int> idOf,
            Func<TSource, int?> parentIdOf,
            Func<TSource, string> nameOf,
            Func<TSource, int> sortOrderOf,
            Func<TSource, int?, SiteProjectStage> createStage)
        {
            var sourceIds = new HashSet<int>(sources.Select(idOf));
            var broken = sources
                .Where(s => parentIdOf(s).HasValue
                            && !sourceIds.Contains(parentIdOf(s)!.Value))
                .Select(nameOf).ToList();
            if (broken.Count > 0)
                throw new Exception(
                    "لا يمكن نسخ المراحل: مراحل تشير إلى مرحلة أم غير موجودة في المصدر: "
                    + string.Join("، ", broken));

            var stages = new List<SiteProjectStage>();
            var stageMapping = new Dictionary<int, int>();
            var remaining = sources.OrderBy(sortOrderOf).ToList();
            while (remaining.Count > 0)
            {
                var ready = remaining
                    .Where(s => !parentIdOf(s).HasValue
                                || stageMapping.ContainsKey(parentIdOf(s)!.Value))
                    .ToList();
                if (ready.Count == 0)
                    throw new Exception(
                        "لا يمكن نسخ المراحل: علاقة أب دائرية بين المراحل: "
                        + string.Join("، ", remaining.Select(nameOf)));
                foreach (var source in ready)
                {
                    int? newParentId = parentIdOf(source).HasValue
                        ? stageMapping[parentIdOf(source)!.Value]
                        : null;
                    var newStage = createStage(source, newParentId);
                    _context.SiteProjectStages.Add(newStage);
                    await _context.SaveChangesAsync();
                    stages.Add(newStage);
                    stageMapping[idOf(source)] = newStage.Id;
                    remaining.Remove(source);
                }
            }
            return stages;
        }

        /// <summary>
        /// نسخ المراحل كلها (حفظ لكل مرحلة للحصول على معرّف
        /// الأب) مع سجل التدقيق وإعادة حساب المشروع في معاملة
        /// واحدة: فشل أي مرحلة أو التدقيق أو إعادة الحساب في
        /// المنتصف كان يترك مراحل منسوخة جزئيًا بلا تدقيق
        /// وبنسبة مشروع قديمة. معاملة خارجية قائمة (إنشاء
        /// مشروع+مراحل من النافذة) تُحترم فلا التزام/تراجع
        /// داخلي؛ ومزوّد الذاكرة في الاختبارات بلا معاملات.
        /// عند التراجع يُنظَّف المتعقّب فلا تُكتب المراحل
        /// الفاشلة مع حفظ لاحق على السياق نفسه.
        /// </summary>
        private async Task<List<SiteProjectStage>> CopyStagesAtomicallyAsync(
            Func<Task<List<SiteProjectStage>>> copy)
        {
            bool ownTransaction = _context.Database.IsRelational()
                && _context.Database.CurrentTransaction == null;
            await using var transaction = ownTransaction
                ? await _context.Database.BeginTransactionAsync()
                : null;
            // كيانات قبل النسخ: عند التراجع تُفصل الكيانات
            // الجديدة (مراحل حُفظت داخل المعاملة ثم تراجعت
            // فصارت Unchanged بمعرّفات وهمية) ويُستعاد المعدَّل
            var trackedBefore = new HashSet<object>(
                _context.ChangeTracker.Entries().Select(e => e.Entity),
                ReferenceEqualityComparer.Instance);
            try
            {
                var stages = await copy();
                if (transaction != null)
                    await transaction.CommitAsync();
                return stages;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                    foreach (var entry in _context.ChangeTracker
                                 .Entries().ToList())
                    {
                        if (!trackedBefore.Contains(entry.Entity))
                            entry.State = EntityState.Detached;
                    }
                    _context.DiscardPendingChanges();
                }
                throw;
            }
        }

        // نسخ مراحل من قالب إلى مشروع. sortOrderOffset تُضاف
        // لترتيب كل مرحلة منسوخة داخل المعاملة نفسها (إضافة
        // بعد مراحل قائمة) بدل حفظ ثانٍ بعد النسخ كان فشله
        // يترك ترتيبًا مكررًا مع مراحل محفوظة.
        public Task<List<SiteProjectStage>> CopyTemplateStagesToProjectAsync(
            int templateId, int projectId, int sortOrderOffset = 0)
            => CopyStagesAtomicallyAsync(() =>
                CopyTemplateStagesCoreAsync(templateId, projectId, sortOrderOffset));

        private async Task<List<SiteProjectStage>> CopyTemplateStagesCoreAsync(
            int templateId, int projectId, int sortOrderOffset)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteTemplates, "site-template",
                (projectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            var template = await _context.SiteWorkflowTemplates
                .Include(t => t.Stages)
                .FirstOrDefaultAsync(t => t.Id == templateId);

            if (template == null)
                throw new Exception("القالب غير موجود");

            var project = await _context.SiteProjects.FindAsync(projectId);
            if (project == null)
                throw new Exception("المشروع غير موجود");

            var stages = await CopyStagesAllLevelsAsync(
                template.Stages.ToList(),
                s => s.Id,
                s => s.ParentStageId,
                s => s.StageName,
                s => s.SortOrder,
                (templateStage, newParentId) => new SiteProjectStage
                {
                    ProjectId = projectId,
                    StageName = templateStage.StageName,
                    Description = templateStage.Description,
                    SortOrder = templateStage.SortOrder + sortOrderOffset,
                    ParentStageId = newParentId,
                    PlannedDurationDays = templateStage.PlannedDurationDays,
                    Weight = templateStage.DefaultWeight,
                    Status = "لم تبدأ",
                    ProgressPercentage = 0m
                });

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

        // نسخ مراحل من مشروع آخر — ذري كنسخ القالب تمامًا
        public Task<List<SiteProjectStage>> CopyProjectStagesAsync(
            int sourceProjectId, int targetProjectId)
            => CopyStagesAtomicallyAsync(() =>
                CopyProjectStagesCoreAsync(sourceProjectId, targetProjectId));

        private async Task<List<SiteProjectStage>> CopyProjectStagesCoreAsync(
            int sourceProjectId, int targetProjectId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteTemplates, "site-template",
                (targetProjectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            var sourceProject = await _context.SiteProjects
                .Include(p => p.Stages)
                .FirstOrDefaultAsync(p => p.Id == sourceProjectId);

            if (sourceProject == null)
                throw new Exception("المشروع المصدر غير موجود");

            var targetProject = await _context.SiteProjects.FindAsync(targetProjectId);
            if (targetProject == null)
                throw new Exception("المشروع الهدف غير موجود");

            // نصيب الأتعاب اليدوي (FixedFeeShareOverride) قرار
            // خاص بعقد المشروع المصدر فلا يُنسخ أبدًا — مراحل
            // الهدف تبدأ بالتوزيع بالوزن حتى يقرر المستخدم.
            var stages = await CopyStagesAllLevelsAsync(
                sourceProject.Stages.ToList(),
                s => s.Id,
                s => s.ParentStageId,
                s => s.StageName,
                s => s.SortOrder,
                (sourceStage, newParentId) => new SiteProjectStage
                {
                    ProjectId = targetProjectId,
                    StageName = sourceStage.StageName,
                    Description = sourceStage.Description,
                    SortOrder = sourceStage.SortOrder,
                    ParentStageId = newParentId,
                    PlannedDurationDays = sourceStage.PlannedDurationDays,
                    Weight = sourceStage.Weight,
                    IsInContractScope = sourceStage.IsInContractScope,
                    FixedFeeShareOverride = null,
                    Status = "لم تبدأ",
                    ProgressPercentage = 0m
                });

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
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteTemplates, "site-template",
                (templateId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var template = await _context.SiteWorkflowTemplates.FindAsync(templateId);
            if (template == null)
                throw new Exception("القالب غير موجود");

            template.IsActive = false;
            await _context.SaveChangesAsync();
        }
    }
}
