using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteProjectService
    {
        private readonly AppDbContext _context;

        public SiteProjectService(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// إسقاط قائمة المشروعات (بند 20): حقول البطاقة/البحث فقط،
        /// بلا مراحل أو مرفقات أو يوميات وبلا كيانات عميل/مهندس
        /// كاملة، وبلا تتبع حتى لا تُحفظ حالة عرض مشتقة بالصدفة.
        /// التفاصيل الكاملة تبقى في GetProjectByIdAsync لمشروع واحد.
        /// </summary>
        // archived: true = المؤرشفة فقط، false = غير المؤرشفة فقط،
        // null = الاثنان معًا (خيار «إظهار المؤرشفة» في القائمة)
        private IQueryable<SiteProject> ProjectListQuery(bool? archived)
        {
            var query = _context.SiteProjects.AsNoTracking();
            if (archived.HasValue)
                query = query.Where(p => p.IsArchived == archived.Value);
            return query.Select(p => new SiteProject
            {
                Id = p.Id,
                ProjectCode = p.ProjectCode,
                ProjectName = p.ProjectName,
                ClientId = p.ClientId,
                PhoneNumber = p.PhoneNumber,
                SiteAddress = p.SiteAddress,
                PieceNumber = p.PieceNumber,
                ProjectTypeId = p.ProjectTypeId,
                PlannedEndDate = p.PlannedEndDate,
                ResponsibleEngineerId = p.ResponsibleEngineerId,
                CoverImagePath = p.CoverImagePath,
                Status = p.Status,
                ProgressPercentage = p.ProgressPercentage,
                CreatedAt = p.CreatedAt,
                ArchivedAt = p.ArchivedAt,
                IsArchived = p.IsArchived,
                Client = new Client { ID = p.Client.ID, OwnerName = p.Client.OwnerName },
                ProjectType = new SiteProjectType
                {
                    Id = p.ProjectType.Id,
                    TypeName = p.ProjectType.TypeName
                },
                ResponsibleEngineer = p.ResponsibleEngineer == null
                    ? null
                    : new Engineer
                    {
                        Id = p.ResponsibleEngineer.Id,
                        Name = p.ResponsibleEngineer.Name
                    }
            });
        }

        // الحصول على جميع المواقع (إسقاط قائمة) بحالة عرض مشتقة
        // من المراحل النهائية كالبحث، لا الحالة المخزنة الخام.
        public async Task<List<SiteProject>> GetAllProjectsAsync()
        {
            var projects = await ProjectListQuery(archived: false)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();
            await ApplyDisplayStatusesAsync(projects);
            return projects;
        }

        /// <summary>المشروعات المؤرشفة بنفس إسقاط القائمة الخفيف وحالة العرض المشتقة.</summary>
        public async Task<List<SiteProject>> GetArchivedProjectsAsync()
        {
            var projects = await ProjectListQuery(archived: true)
                .OrderByDescending(p => p.ArchivedAt)
                .ToListAsync();
            await ApplyDisplayStatusesAsync(projects);
            return projects;
        }

        /// <summary>
        /// حالة عرض كل مشروع من عدّادات مراحله النهائية (Leaf)
        /// فقط — مرحلة أب لها فروع لا تُحسب ولا تُخفي حالة
        /// فروعها. إسقاط خفيف لصفوف المراحل (معرّف/أب/حالة).
        /// </summary>
        private async Task ApplyDisplayStatusesAsync(List<SiteProject> projects)
        {
            if (projects.Count == 0) return;
            var ids = projects.Select(p => p.Id).ToList();
            var stageRows = await _context.SiteProjectStages
                .AsNoTracking()
                .Where(stage => ids.Contains(stage.ProjectId))
                .Select(stage => new
                {
                    stage.Id, stage.ProjectId, stage.ParentStageId, stage.Status
                })
                .ToListAsync();
            var byProject = stageRows.GroupBy(r => r.ProjectId)
                .ToDictionary(g => g.Key, g => g.ToList());
            foreach (var project in projects)
            {
                if (!byProject.TryGetValue(project.Id, out var rows))
                    continue;
                var parentIds = new HashSet<int>(rows
                    .Where(r => r.ParentStageId.HasValue)
                    .Select(r => r.ParentStageId!.Value));
                var leaves = rows.Where(r => !parentIds.Contains(r.Id)).ToList();
                project.Status = DeriveDisplayStatus(
                    leaves.Count,
                    leaves.Count(r => r.Status == "قيد التنفيذ"),
                    leaves.Count(r => r.Status == "متوقفة"),
                    leaves.Count(r => r.Status == "مكتملة"),
                    project.Status);
            }
        }

        /// <summary>
        /// حالة العرض المشتقة من عدّادات حالات المراحل: مرحلة
        /// جارية تغلب كل شيء (عمل مستأنف فعلًا)، ثم مرحلة
        /// متوقفة، ثم الحالة المخزنة «متوقفة» تغلب اكتمال كل
        /// المراحل أو بعضها (مشروع أوقفه المستخدم صراحة — قطعة
        /// 278: 18 مرحلة مكتملة ومخزنه متوقفة كان يظهر
        /// «مكتملة»)، ثم كلها مكتملة، ثم بعضها مكتمل (بدأ
        /// العمل ولو بين مرحلتين — كان يظهر «لم تبدأ» رغم تقدم
        /// فعلي كـ92.8%)، وإلا لم تبدأ. بلا مراحل تبقى الحالة
        /// المخزنة كما هي. تُستخدم في القائمة ونافذة التفاصيل
        /// معًا فلا تتناقض الحالتان.
        /// </summary>
        public static string DeriveDisplayStatus(
            int stageCount, int inProgress, int stopped, int completed, string storedStatus)
        {
            if (stageCount <= 0) return storedStatus;
            if (inProgress > 0) return "قيد التنفيذ";
            if (stopped > 0) return "متوقفة";
            if (storedStatus == "متوقفة") return "متوقفة";
            if (completed >= stageCount) return "مكتملة";
            if (completed > 0) return "قيد التنفيذ";
            return "لم تبدأ";
        }

        /// <summary>المراحل النهائية (Leaf) فقط: لا مرحلة أخرى تشير إليها كأب.</summary>
        public static List<SiteProjectStage> LeafStages(
            IEnumerable<SiteProjectStage> stages) =>
            SupervisionFeeService.GetLeafStages(stages);

        /// <summary>حالة العرض من المراحل النهائية فقط (بند 5).</summary>
        public static string DeriveDisplayStatus(
            IEnumerable<SiteProjectStage> stages, string storedStatus)
        {
            var leaves = LeafStages(stages);
            return DeriveDisplayStatus(
                leaves.Count,
                leaves.Count(s => s.Status == "قيد التنفيذ"),
                leaves.Count(s => s.Status == "متوقفة"),
                leaves.Count(s => s.Status == "مكتملة"),
                storedStatus);
        }

        /// <summary>
        /// نسبة إنجاز المشروع من المراحل النهائية فقط: موزونة
        /// بالأوزان إن وُجدت، وإلا متوسط بسيط؛ بلا مراحل نهائية صفر.
        /// </summary>
        public static decimal CalculateLeafProgress(
            IEnumerable<SiteProjectStage> stages)
        {
            var leaves = LeafStages(stages);
            if (leaves.Count == 0) return 0m;
            var totalWeight = leaves.Sum(s => s.Weight);
            return totalWeight > 0
                ? leaves.Sum(s => s.Weight * s.ProgressPercentage) / totalWeight
                : leaves.Average(s => s.ProgressPercentage);
        }

        /// <summary>اكتمل المشروع فعلًا: توجد مرحلة نهائية وكل النهائية مكتملة.</summary>
        public static bool AllLeafStagesCompleted(
            IEnumerable<SiteProjectStage> stages)
        {
            var leaves = LeafStages(stages);
            return leaves.Count > 0
                && leaves.All(s => s.Status == "مكتملة");
        }

        /// <summary>
        /// تعريف «متأخر» الوحيد للمشروع (بندا 2 و12): غير مؤرشف،
        /// حالة عرضه ليست مكتملة، وتاريخه المخطط للانتهاء قبل
        /// اليوم المحلي (PlannedEnd &lt; Today بتاريخ محلي، لا UTC
        /// ولا لحظة الآن). بطاقات الإحصاء وفلتر القائمة معًا.
        /// </summary>
        public static bool IsDelayedProject(
            string displayStatus, DateTime? plannedEndDate,
            bool isArchived, DateTime localToday) =>
            !isArchived
            && displayStatus != "مكتملة"
            && plannedEndDate.HasValue
            && plannedEndDate.Value.Date < localToday.Date;

        /// <summary>نفس التعريف على مشروع حالته المعروضة مشتقة أصلًا.</summary>
        public static bool IsDelayedProject(
            SiteProject project, DateTime localToday) =>
            IsDelayedProject(project.Status, project.PlannedEndDate,
                project.IsArchived, localToday);

        /// <summary>
        /// مزامنة نسبة المشروع وحالته المخزنة مع مراحله النهائية
        /// (بنود 3 و4 و5): الإكمال من اكتمال كل النهائية فقط —
        /// رفع النسبة إلى 100٪ بلا إنهاء المراحل لا يُكمل —
        /// وCompletedAt يُكتب عند الانتقال للإكمال فقط (لا يُجدَّد
        /// كل إعادة حساب) ويُمسح عند الخروج منه، والنزول عن
        /// الإكمال يعيد «قيد التنفيذ» ما دام التقدم موجبًا أو
        /// توجد مرحلة جارية/منتهية، و«متوقفة» إن توقفت النهائية
        /// بلا جارية، و«لم تبدأ» عند صفر بلا أي بدء. استثناء
        /// المشروع المخزن «متوقفة» (أوقفه المستخدم صراحة، قطعة
        /// 278): اكتمال كل النهائية لا يحوّله «مكتملة» ولا يكتب
        /// CompletedAt جديدًا ونسبته 100٪، والخروج من ذلك
        /// الاكتمال (مرحلة جديدة مثلًا) أو بعض المراحل مكتملًا
        /// بلا مرحلة جارية لا يمسح «متوقفة» — مرحلة جارية وحدها
        /// تغلبها (عمل مستأنف)، كحالة العرض تمامًا.
        /// suppressInProgress (بدء/استئناف في مشروع مؤرشف، بند 4):
        /// لا يُدفع المخزن إلى «قيد التنفيذ» وتبقى حالته كما هي.
        /// لا حفظ هنا — الحفظ على المستدعي.
        /// </summary>
        public static void ApplyLeafProgressAndStatus(
            SiteProject project, IEnumerable<SiteProjectStage> stages,
            DateTime utcNow, bool suppressInProgress = false)
        {
            var stageList = stages.ToList();
            var leaves = LeafStages(stageList);
            project.ProgressPercentage = CalculateLeafProgress(stageList);

            if (leaves.Count > 0 && leaves.All(s => s.Status == "مكتملة"))
            {
                if (project.Status == "متوقفة")
                {
                    // أوقفه المستخدم صراحة: يبقى متوقفة بنسبة
                    // 100٪، ولا يُكتب CompletedAt جديدًا
                    project.ProgressPercentage = 100m;
                    return;
                }
                if (project.Status != "مكتملة" || !project.CompletedAt.HasValue)
                    project.CompletedAt = utcNow;
                project.Status = "مكتملة";
                return;
            }

            bool storedStopped = project.Status == "متوقفة";
            bool wasCompleted = project.Status == "مكتملة"
                || project.CompletedAt.HasValue;
            project.CompletedAt = null;

            string? derived = null;
            if (leaves.Any(s => s.Status == "قيد التنفيذ"))
                derived = "قيد التنفيذ";
            else if (leaves.Any(s => s.Status == "متوقفة"))
                derived = "متوقفة";
            else if (!storedStopped
                     && (project.ProgressPercentage > 0m
                         || leaves.Any(s => s.Status == "مكتملة")))
                // بعض المراحل مكتمل/تقدم موجب بلا مرحلة جارية
                // لا يمسح إيقافًا صريحًا مخزنًا (خروج من اكتمال
                // كل النهائية بمرحلة جديدة مثلًا)
                derived = "قيد التنفيذ";
            else if (stageList.Any(s => s.Status == "قيد التنفيذ"))
                // مرحلة أب بدأت وفروعها لم تبدأ بعد: بدء أي مرحلة
                // يجعل المخزن قيد التنفيذ (بند 4) ولا تُسقطه
                // إعادة الحساب إلى «لم تبدأ»
                derived = "قيد التنفيذ";

            if (derived != null)
            {
                if (!(suppressInProgress && derived == "قيد التنفيذ"))
                    project.Status = derived;
            }
            else if (wasCompleted || leaves.Count > 0)
                // الإيقاف الصريح المخزن يبقى حتى لو تبقّى
                // CompletedAt قديم جعل wasCompleted صادقة
                project.Status = storedStopped ? "متوقفة" : "لم تبدأ";
            // بلا مراحل ولم يكن مكتملًا: تبقى الحالة المخزنة
        }

        /// <summary>
        /// المدة المخططة بالأيام (بند 16): مسح أحد التاريخين أو
        /// كليهما يصفّرها، لا تبقى قيمة قديمة معروضة.
        /// </summary>
        public static int PlannedDurationDays(
            DateTime? plannedStart, DateTime? plannedEnd) =>
            plannedStart.HasValue && plannedEnd.HasValue
                ? Math.Max(0, (plannedEnd.Value.Date
                    - plannedStart.Value.Date).Days)
                : 0;

        // الحصول على موقع بالمعرف
        public async Task<SiteProject?> GetProjectByIdAsync(int id)
        {
            // خطة 4 مهمة 39: سجل المشروع بسياسة صلاحية
            // السجل في الخدمة (مديول المواقع) قبل القراءة؛
            // صلاحية وجهته القائمة Create هي الحد الأدنى.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-project",
                id.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.Create);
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

        /// <summary>عقد إشراف المشروع يجب أن يخص عميل المشروع نفسه.</summary>
        private async Task ValidateSupervisionContractClientAsync(SiteProject project)
        {
            if (!project.SupervisionContractId.HasValue) return;
            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value)
                ?? throw new Exception("عقد الإشراف المختار غير موجود");
            if (contract.ClientId != project.ClientId)
                throw new Exception(
                    "عقد الإشراف المختار يخص عميلًا آخر — اختر عقدًا لعميل المشروع نفسه");
        }

        // إنشاء موقع جديد
        public async Task<SiteProject> CreateProjectAsync(SiteProject project)
        {
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-project", "0",
                RecordAction.Create);
            await ValidateSupervisionContractClientAsync(project);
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
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-project",
                project.Id.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            await ValidateSupervisionContractClientAsync(project);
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
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-project",
                projectId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var project = await _context.SiteProjects.FindAsync(projectId);
            if (project == null)
                throw new Exception("الموقع غير موجود");

            project.IsArchived = true;
            project.ArchivedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await AddAuditLogAsync(projectId, "ProjectArchived", "أرشفة المشروع", null, null);
        }

        // إحصائيات بطاقات القائمة (بند 2): تُشتق حالة كل مشروع
        // بـDeriveDisplayStatus من مراحله النهائية كالبحث/الفلتر
        // تمامًا، لا من الحالة المخزنة — مشروع مخزن «لم تبدأ»
        // ومراحله جارية كان يُحسب خارج «قيد التنفيذ» بينما
        // الفلتر يعرضه فيها. والمتأخرة بتعريف IsDelayedProject
        // الوحيد (تاريخ محلي، غير مؤرشف، غير مكتمل العرض).
        // الأساس غير المؤرشفة كما كانت البطاقات.
        public async Task<Dictionary<string, int>> GetProjectStatisticsAsync()
        {
            var projects = await _context.SiteProjects
                .AsNoTracking()
                .Where(p => !p.IsArchived)
                .Select(p => new SiteProject
                {
                    Id = p.Id,
                    Status = p.Status,
                    PlannedEndDate = p.PlannedEndDate,
                    IsArchived = p.IsArchived
                })
                .ToListAsync();
            await ApplyDisplayStatusesAsync(projects);
            var today = DateTime.Today;
            int CountOf(string status) =>
                projects.Count(p => p.Status == status);

            return new Dictionary<string, int>
            {
                ["Total"] = projects.Count,
                ["InProgress"] = CountOf("قيد التنفيذ"),
                ["Stopped"] = CountOf("متوقفة"),
                ["Delayed"] = projects.Count(
                    p => IsDelayedProject(p, today)),
                ["Completed"] = CountOf("مكتملة")
            };
        }

        // البحث في المواقع: فلاتر SQL + بحث نصي مطبّع على إسقاط
        // حقول البحث ثم إسقاط القائمة، وحالة
        // العرض من تجميع عدّادات المراحل لا من تحميلها كلها.
        // includeArchived (خيار «إظهار المؤرشفة»): المؤرشفة تدخل
        // بنفس فلاتر البحث/النوع/المهندس/العميل، لا تُلحق بلا فلتر.
        public async Task<List<SiteProject>> SearchProjectsAsync(string searchTerm, int? typeId = null, int? engineerId = null, int? clientId = null, bool includeArchived = false)
        {
            var idsQuery = _context.SiteProjects
                .AsNoTracking();
            if (!includeArchived)
                idsQuery = idsQuery.Where(p => !p.IsArchived);

            if (typeId.HasValue)
                idsQuery = idsQuery.Where(p => p.ProjectTypeId == typeId.Value);

            if (engineerId.HasValue)
                idsQuery = idsQuery.Where(p => p.ResponsibleEngineerId == engineerId.Value);

            if (clientId.HasValue)
                idsQuery = idsQuery.Where(p => p.ClientId == clientId.Value);

            // البحث النصي بمطابقة البحث الشامل الموحدة (تطبيع عربي
            // على الطرفين) على إسقاط حقول البحث فقط في الذاكرة؛
            // التطبيع لا يُترجم إلى SQL وعدد المواقع صغير.
            var candidates = await idsQuery
                .Select(p => new
                {
                    p.Id, p.ProjectName, p.ProjectCode,
                    ClientName = p.Client.OwnerName,
                    p.SiteAddress, p.PhoneNumber, p.PieceNumber
                })
                .ToListAsync();
            var ids = candidates
                .Where(p => GlobalSearchService.MatchesListQuery(
                    new[]
                    {
                        p.ProjectName, p.ProjectCode, p.ClientName,
                        p.SiteAddress, p.PhoneNumber, p.PieceNumber
                    },
                    searchTerm))
                .Select(p => p.Id)
                .ToList();
            if (ids.Count == 0)
                return new List<SiteProject>();

            var projects = await ProjectListQuery(
                    archived: includeArchived ? (bool?)null : false)
                .Where(p => ids.Contains(p.Id))
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            // حالة العرض من المراحل النهائية فقط كالإحصائيات
            await ApplyDisplayStatusesAsync(projects);

            return projects;
        }

        // توليد كود المشروع
        private async Task<string> GenerateProjectCodeAsync()
        {
            // مهمة 46: بذرة الأرضية أكبر لاحقة PRJ قائمة
            // (لا آخر مشروع بمعرفه: حذف/كود يدوي كان يكرر)،
            // والحجز نفسه من جدول التسلسلات.
            int floor = 1;
            foreach (string code in await _context.SiteProjects
                         .AsNoTracking()
                         .Select(p => p.ProjectCode)
                         .ToListAsync())
            {
                if (code != null && code.Length > 3
                    && code.StartsWith("PRJ",
                        StringComparison.Ordinal)
                    && int.TryParse(code.Substring(3),
                        out int parsed)
                    && parsed >= floor)
                    floor = parsed + 1;
            }
            long reserved = await NumberSequenceAllocator
                .ReserveAsync(_context, 0,
                    "legacy:site-project", 0, floor);
            return $"PRJ{reserved:D3}";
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
