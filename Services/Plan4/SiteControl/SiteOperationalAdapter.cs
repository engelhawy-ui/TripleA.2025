using System.Globalization;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.Plan4.SiteControl
{
    /// <summary>
    /// خطة 4 — موجة 4 (موقع): محوّل تشغيلي قراءة فقط من المشروعات
    /// والمراحل القائمة (<see cref="SiteProject"/> /
    /// <see cref="SiteProjectStage"/>) إلى لقطات ضبط موقع
    /// (SiteControl) ثابتة.
    ///
    /// حدود صريحة:
    /// - لا قاعدة بيانات ولا EF ولا حفظ: المستدعي يجلب الكيانات
    ///   (يُفضَّل AsNoTracking) ويمرّرها، والمحوّل يقرأ حقولها
    ///   القياسية فقط ولا يلمس علاقات تنقّل (عميل/مهندس/مقاول)
    ///   حتى لا يثير تحميلًا كسولًا.
    /// - لا تعديل على أي كيان مصدر، ولا اشتراك في أحداث، ولا
    ///   ربط واجهة: الناتج سجلّات غير قابلة للتعديل، والربط
    ///   الفعلي بصفحة ضبط الموقع خطوة لاحقة منفصلة.
    /// - مرجع المشروع لضبط الموقع مشتق من المعرّف الرقمي الثابت
    ///   (SITE-{id}) لا من كود المشروع القابل للتغيّر أو التكرار،
    ///   فيصلح قيمةً لـ SiteControlItem.ProjectRef كما هو.
    /// - مشاكل جودة البيانات (حالة غير معروفة، أب مفقود/دائري،
    ///   نسبة خارج 0..100، تواريخ مخططة مقلوبة، مرحلة غريبة)
    ///   تُعلَن في DataQualityIssues ولا تُصلَح صامتًا ولا تُسقط
    ///   المشروع من اللقطة.
    /// </summary>
    public enum SiteOperationalStatus
    {
        NotStarted,
        InProgress,
        Stopped,
        Completed,
        Archived,
        Unknown
    }

    /// <summary>لقطة مرحلة واحدة؛ المسار والعمق من سلسلة الآباء داخل المشروع نفسه.</summary>
    public sealed record SiteStageSnapshot(
        int StageId,
        int ProjectId,
        int? ParentStageId,
        string StageRef,
        string ProjectRef,
        string? StageCode,
        string Name,
        string Path,
        int Depth,
        bool IsLeaf,
        SiteOperationalStatus Status,
        string StatusText,
        decimal ProgressPercentage,
        int SortOrder,
        DateOnly? PlannedStartDate,
        DateOnly? PlannedEndDate,
        DateOnly? ActualStartDate,
        DateOnly? ActualEndDate,
        int? ResponsibleEngineerId,
        string? Contractor,
        bool IsInContractScope)
    {
        /// <summary>غير مكتملة وفات انتهاؤها المخطط؛ الحالة غير المعروفة لا تُحسب تأخيرًا.</summary>
        public bool IsOverdue(DateOnly today) =>
            Status is SiteOperationalStatus.NotStarted
                or SiteOperationalStatus.InProgress
                or SiteOperationalStatus.Stopped
            && PlannedEndDate.HasValue
            && PlannedEndDate.Value < today;
    }

    /// <summary>
    /// لقطة مشروع بمراحله. StoredStatus هي حالة الكيان كما هي،
    /// وDisplayStatus مشتقة من المراحل النهائية (Leaf) فقط بنفس
    /// أسبقية قائمة المشروعات القائمة: جارية تغلب، ثم متوقفة،
    /// ثم مخزّن «متوقفة» يغلب اكتمال الكل (حالة إيقاف صريح)،
    /// ثم كلها مكتملة، ثم بعضها مكتمل، وإلا لم تبدأ؛ وبلا مراحل
    /// تبقى المخزّنة، والمؤرشف مؤرشف مهما كانت حالته المخزّنة.
    /// </summary>
    public sealed record SiteProjectSnapshot(
        int ProjectId,
        string ProjectRef,
        string? ProjectCode,
        string Name,
        int ClientId,
        string? Location,
        string? City,
        string? PieceNumber,
        SiteOperationalStatus StoredStatus,
        string StoredStatusText,
        SiteOperationalStatus DisplayStatus,
        decimal ProgressPercentage,
        bool IsArchived,
        DateOnly? PlannedStartDate,
        DateOnly? PlannedEndDate,
        int? ResponsibleEngineerId,
        string? Contractor,
        IReadOnlyList<SiteStageSnapshot> Stages,
        IReadOnlyList<string> DataQualityIssues)
    {
        /// <summary>المؤرشف وحده لا تُرفع عليه بنود ضبط موقع جديدة؛ المكتمل يقبل ملاحظات استلام.</summary>
        public bool CanRaiseSiteItem =>
            !IsArchived && DisplayStatus != SiteOperationalStatus.Archived;

        public IReadOnlyList<SiteStageSnapshot> LeafStages =>
            Stages.Where(s => s.IsLeaf).ToArray();

        public int LeafStageCount => Stages.Count(s => s.IsLeaf);

        public int CompletedLeafCount => LeafCount(SiteOperationalStatus.Completed);

        public int InProgressLeafCount => LeafCount(SiteOperationalStatus.InProgress);

        public int StoppedLeafCount => LeafCount(SiteOperationalStatus.Stopped);

        /// <summary>المراحل النهائية الجارية الآن، بترتيب العرض نفسه.</summary>
        public IReadOnlyList<SiteStageSnapshot> CurrentStages =>
            Stages.Where(s => s.IsLeaf
                && s.Status == SiteOperationalStatus.InProgress).ToArray();

        /// <summary>أول مرحلة نهائية غير مكتملة بترتيب العرض؛ null إن اكتمل الكل أو لا مراحل.</summary>
        public SiteStageSnapshot? NextStage =>
            Stages.FirstOrDefault(s => s.IsLeaf
                && s.Status != SiteOperationalStatus.Completed);

        public SiteStageSnapshot? FindStage(int stageId) =>
            Stages.FirstOrDefault(s => s.StageId == stageId);

        /// <summary>النهائية المتأخرة فقط حتى لا يُحسب تأخير الأب وفروعه مرتين.</summary>
        public IReadOnlyList<SiteStageSnapshot> OverdueLeafStages(DateOnly today) =>
            Stages.Where(s => s.IsLeaf && s.IsOverdue(today)).ToArray();

        public bool IsOverdue(DateOnly today) =>
            CanRaiseSiteItem
            && DisplayStatus != SiteOperationalStatus.Completed
            && (OverdueLeafStages(today).Count > 0
                || (PlannedEndDate.HasValue && PlannedEndDate.Value < today));

        private int LeafCount(SiteOperationalStatus status) =>
            Stages.Count(s => s.IsLeaf && s.Status == status);
    }

    /// <summary>لقطة كل المشروعات الممرّرة مرتّبة تشغيليًا: الجاري أولًا والمؤرشف أخيرًا.</summary>
    public sealed record SiteOperationalSnapshot(
        IReadOnlyList<SiteProjectSnapshot> Projects)
    {
        public int Total => Projects.Count;

        public int ActiveCount => Projects.Count(p => p.CanRaiseSiteItem);

        public int InProgressCount => Count(SiteOperationalStatus.InProgress);

        public int StoppedCount => Count(SiteOperationalStatus.Stopped);

        public int CompletedCount => Count(SiteOperationalStatus.Completed);

        public int ArchivedCount => Count(SiteOperationalStatus.Archived);

        public int TotalLeafStages => Projects.Sum(p => p.LeafStageCount);

        public int OverdueLeafCount(DateOnly today) =>
            Projects.Sum(p => p.OverdueLeafStages(today).Count);

        public SiteProjectSnapshot? FindProject(int projectId) =>
            Projects.FirstOrDefault(p => p.ProjectId == projectId);

        public SiteProjectSnapshot? FindProjectByRef(string? projectRef) =>
            string.IsNullOrWhiteSpace(projectRef)
                ? null
                : Projects.FirstOrDefault(p => string.Equals(
                    p.ProjectRef, projectRef.Trim(),
                    StringComparison.OrdinalIgnoreCase));

        private int Count(SiteOperationalStatus status) =>
            Projects.Count(p => p.DisplayStatus == status);
    }

    public static class SiteOperationalAdapter
    {
        /// <summary>مرجع ثابت لضبط الموقع من معرّف المشروع القائم.</summary>
        public static string ProjectRefFor(int projectId) =>
            "SITE-" + projectId.ToString(CultureInfo.InvariantCulture);

        /// <summary>مرجع ثابت للمرحلة داخل مشروعها.</summary>
        public static string StageRefFor(int projectId, int stageId) =>
            ProjectRefFor(projectId) + "/STAGE-"
            + stageId.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// ترجمة حالة عربية مخزّنة؛ الأرشفة تغلب أي نص، والنص غير
        /// المعروف يبقى Unknown ولا يُخمَّن له معنى.
        /// </summary>
        public static SiteOperationalStatus MapStatus(
            string? statusText, bool isArchived = false)
        {
            if (isArchived) return SiteOperationalStatus.Archived;
            return Clean(statusText) switch
            {
                "لم تبدأ" => SiteOperationalStatus.NotStarted,
                "قيد التنفيذ" => SiteOperationalStatus.InProgress,
                "متوقفة" => SiteOperationalStatus.Stopped,
                "مكتملة" => SiteOperationalStatus.Completed,
                "مؤرشفة" => SiteOperationalStatus.Archived,
                _ => SiteOperationalStatus.Unknown
            };
        }

        /// <summary>لقطة مشروع من مراحله المحمّلة عليه؛ مرّر المراحل صراحة بالحمل الثاني تجنّبًا لأي تنقّل.</summary>
        public static SiteProjectSnapshot FromProject(SiteProject project)
        {
            if (project is null)
                throw new ArgumentNullException(nameof(project));
            return FromProject(project, project.Stages);
        }

        /// <summary>
        /// لقطة مشروع من مراحل ممرّرة صراحة. مرحلة تابعة لمشروع
        /// آخر تُستبعد وتُعلَن، وتكرار معرّف مرحلة خطأ مستدعٍ
        /// يُرفض بدل إخفاء صفّ بصمت.
        /// </summary>
        public static SiteProjectSnapshot FromProject(
            SiteProject project, IEnumerable<SiteProjectStage>? stages)
        {
            if (project is null)
                throw new ArgumentNullException(nameof(project));

            var issues = new List<string>();
            var projectRef = ProjectRefFor(project.Id);
            var storedStatus = MapStatus(project.Status, project.IsArchived);
            if (storedStatus == SiteOperationalStatus.Unknown)
                issues.Add(
                    $"حالة المشروع المخزّنة غير معروفة: «{project.Status}».");

            var included = new List<SiteProjectStage>();
            var seenStageIds = new HashSet<int>();
            foreach (var stage in stages ?? Enumerable.Empty<SiteProjectStage>())
            {
                if (stage is null)
                    throw new ArgumentException(
                        "قائمة المراحل لا تقبل عناصر فارغة (null).",
                        nameof(stages));
                if (stage.ProjectId != project.Id)
                {
                    issues.Add(
                        $"استُبعدت مرحلة #{stage.Id} لأنها تابعة " +
                        $"للمشروع #{stage.ProjectId} لا لهذا المشروع.");
                    continue;
                }
                if (!seenStageIds.Add(stage.Id))
                    throw new ArgumentException(
                        $"معرّف المرحلة {stage.Id} مكرر داخل المشروع " +
                        $"{project.Id}.", nameof(stages));
                included.Add(stage);
            }

            var byId = included.ToDictionary(s => s.Id);
            var parentIds = new HashSet<int>(included
                .Where(s => s.ParentStageId.HasValue)
                .Select(s => s.ParentStageId!.Value));

            var snapshots = included
                .OrderBy(s => s.SortOrder)
                .ThenBy(s => s.Id)
                .Select(stage => ToStageSnapshot(
                    stage, projectRef, byId, parentIds, issues))
                .ToArray();

            var progress = ClampProgress(
                project.ProgressPercentage, "المشروع", issues);
            CheckPlannedDates(
                project.PlannedStartDate, project.PlannedEndDate,
                "المشروع", issues);

            return new SiteProjectSnapshot(
                ProjectId: project.Id,
                ProjectRef: projectRef,
                ProjectCode: Clean(project.ProjectCode),
                Name: Clean(project.ProjectName)
                    ?? $"مشروع #{project.Id}",
                ClientId: project.ClientId,
                Location: ComposeLocation(project),
                City: Clean(project.City),
                PieceNumber: Clean(project.PieceNumber),
                StoredStatus: storedStatus,
                StoredStatusText: project.Status ?? string.Empty,
                DisplayStatus: DeriveDisplayStatus(
                    snapshots, storedStatus, project.IsArchived),
                ProgressPercentage: progress,
                IsArchived: project.IsArchived,
                PlannedStartDate: ToDateOnly(project.PlannedStartDate),
                PlannedEndDate: ToDateOnly(project.PlannedEndDate),
                ResponsibleEngineerId: project.ResponsibleEngineerId,
                Contractor: Clean(project.Contractor),
                Stages: snapshots,
                DataQualityIssues: issues.ToArray());
        }

        /// <summary>لقطة مشروعات من مراحل كلٍّ المحمّلة عليه.</summary>
        public static SiteOperationalSnapshot FromProjects(
            IEnumerable<SiteProject> projects)
        {
            if (projects is null)
                throw new ArgumentNullException(nameof(projects));
            return Build(projects.Select(p => FromProject(p)));
        }

        /// <summary>
        /// لقطة مشروعات ومراحل محمّلة منفصلة (استعلامان خفيفان):
        /// تُجمَّع المراحل بمشروعها، ومرحلة مشروع غير ممرّر تُتجاهل
        /// لأن المستدعي قد يجلب مجموعة أوسع عمدًا.
        /// </summary>
        public static SiteOperationalSnapshot FromProjects(
            IEnumerable<SiteProject> projects,
            IEnumerable<SiteProjectStage> stages)
        {
            if (projects is null)
                throw new ArgumentNullException(nameof(projects));
            if (stages is null)
                throw new ArgumentNullException(nameof(stages));

            var stagesByProject = new Dictionary<int, List<SiteProjectStage>>();
            foreach (var stage in stages)
            {
                if (stage is null)
                    throw new ArgumentException(
                        "قائمة المراحل لا تقبل عناصر فارغة (null).",
                        nameof(stages));
                if (!stagesByProject.TryGetValue(stage.ProjectId, out var list))
                    stagesByProject[stage.ProjectId] =
                        list = new List<SiteProjectStage>();
                list.Add(stage);
            }

            return Build(projects.Select(p => FromProject(
                p,
                stagesByProject.TryGetValue(p.Id, out var own)
                    ? own
                    : Enumerable.Empty<SiteProjectStage>())));
        }

        /// <summary>
        /// بذرة طلب بند ضبط موقع على مشروع/مرحلة قائمين: المرجع
        /// والموقع والوصف من اللقطة، والأشخاص والاستحقاق من
        /// المستدعي كما هم — لا يُخترع مسؤول ولا محقّق ولا مهلة.
        /// التحقق الكامل (أشخاص/مهلة/موقع ملاحظة) يبقى على
        /// SiteControlRegister.Create؛ هنا يُرفض المؤرشف والمرحلة
        /// الغائبة فقط قبل بناء الطلب.
        /// </summary>
        public static SiteControlResult<SiteControlCreateRequest>
            BuildCreateRequest(
                SiteProjectSnapshot project,
                int? stageId,
                SiteItemKind kind,
                string title,
                string raisedBy,
                string responsible,
                string verifier,
                string? escalationTo,
                DateOnly dueDate,
                SiteItemPriority priority = SiteItemPriority.Normal)
        {
            if (project is null)
                throw new ArgumentNullException(nameof(project));

            if (!project.CanRaiseSiteItem)
                return SiteControlResult<SiteControlCreateRequest>.Fail(
                    SiteControlError.Validation,
                    $"المشروع «{project.Name}» مؤرشف: " +
                    "لا تُرفع عليه بنود ضبط موقع جديدة.");

            SiteStageSnapshot? stage = null;
            if (stageId.HasValue)
            {
                stage = project.FindStage(stageId.Value);
                if (stage is null)
                    return SiteControlResult<SiteControlCreateRequest>.Fail(
                        SiteControlError.NotFound,
                        $"المرحلة #{stageId.Value} ليست من مراحل " +
                        $"المشروع «{project.Name}».");
            }

            var location = stage?.Path ?? project.Location;
            if (kind == SiteItemKind.Punch && Clean(location) is null)
                return SiteControlResult<SiteControlCreateRequest>.Fail(
                    SiteControlError.Validation,
                    "ملاحظة الموقع تحتاج مرحلة أو عنوان موقع للمشروع.");

            return SiteControlResult<SiteControlCreateRequest>.Ok(
                new SiteControlCreateRequest(
                    Kind: kind,
                    ProjectRef: project.ProjectRef,
                    Title: title,
                    Description: stage is null
                        ? null
                        : $"مرحلة: {stage.Path} ({stage.StageRef})",
                    Location: location,
                    RaisedBy: raisedBy,
                    Responsible: responsible,
                    Verifier: verifier,
                    EscalationTo: escalationTo,
                    DueDate: dueDate,
                    Priority: priority));
        }

        // ---------- داخلي ----------

        private static SiteOperationalSnapshot Build(
            IEnumerable<SiteProjectSnapshot> snapshots)
        {
            var list = new List<SiteProjectSnapshot>();
            var seen = new HashSet<int>();
            foreach (var snapshot in snapshots)
            {
                if (!seen.Add(snapshot.ProjectId))
                    throw new ArgumentException(
                        $"معرّف المشروع {snapshot.ProjectId} مكرر في " +
                        "القائمة الممرّرة.", nameof(snapshots));
                list.Add(snapshot);
            }

            return new SiteOperationalSnapshot(list
                .OrderBy(p => DisplayRank(p.DisplayStatus))
                .ThenBy(p => p.PlannedEndDate ?? DateOnly.MaxValue)
                .ThenBy(p => p.Name, StringComparer.Ordinal)
                .ThenBy(p => p.ProjectId)
                .ToArray());
        }

        private static int DisplayRank(SiteOperationalStatus status) =>
            status switch
            {
                SiteOperationalStatus.InProgress => 0,
                SiteOperationalStatus.Stopped => 1,
                SiteOperationalStatus.NotStarted => 2,
                SiteOperationalStatus.Unknown => 3,
                SiteOperationalStatus.Completed => 4,
                _ => 5
            };

        private static SiteOperationalStatus DeriveDisplayStatus(
            IReadOnlyList<SiteStageSnapshot> stages,
            SiteOperationalStatus storedStatus,
            bool isArchived)
        {
            if (isArchived) return SiteOperationalStatus.Archived;

            var leaves = stages.Where(s => s.IsLeaf).ToArray();
            if (leaves.Length == 0) return storedStatus;
            if (leaves.Any(s => s.Status == SiteOperationalStatus.InProgress))
                return SiteOperationalStatus.InProgress;
            if (leaves.Any(s => s.Status == SiteOperationalStatus.Stopped))
                return SiteOperationalStatus.Stopped;
            if (storedStatus == SiteOperationalStatus.Stopped)
                return SiteOperationalStatus.Stopped;
            if (leaves.All(s => s.Status == SiteOperationalStatus.Completed))
                return SiteOperationalStatus.Completed;
            if (leaves.Any(s => s.Status == SiteOperationalStatus.Completed))
                return SiteOperationalStatus.InProgress;
            if (leaves.All(s => s.Status == SiteOperationalStatus.Unknown))
                return SiteOperationalStatus.Unknown;
            return SiteOperationalStatus.NotStarted;
        }

        private static SiteStageSnapshot ToStageSnapshot(
            SiteProjectStage stage,
            string projectRef,
            IReadOnlyDictionary<int, SiteProjectStage> byId,
            HashSet<int> parentIds,
            List<string> issues)
        {
            var status = MapStatus(stage.Status);
            if (status == SiteOperationalStatus.Unknown)
                issues.Add(
                    $"حالة المرحلة #{stage.Id} غير معروفة: " +
                    $"«{stage.Status}».");

            var (path, depth) = StagePath(stage, byId, issues);
            CheckPlannedDates(
                stage.PlannedStartDate, stage.PlannedEndDate,
                $"المرحلة #{stage.Id}", issues);

            return new SiteStageSnapshot(
                StageId: stage.Id,
                ProjectId: stage.ProjectId,
                ParentStageId: stage.ParentStageId,
                StageRef: StageRefFor(stage.ProjectId, stage.Id),
                ProjectRef: projectRef,
                StageCode: Clean(stage.StageCode),
                Name: Clean(stage.StageName) ?? $"مرحلة #{stage.Id}",
                Path: path,
                Depth: depth,
                IsLeaf: !parentIds.Contains(stage.Id),
                Status: status,
                StatusText: stage.Status ?? string.Empty,
                ProgressPercentage: ClampProgress(
                    stage.ProgressPercentage,
                    $"المرحلة #{stage.Id}", issues),
                SortOrder: stage.SortOrder,
                PlannedStartDate: ToDateOnly(stage.PlannedStartDate),
                PlannedEndDate: ToDateOnly(stage.PlannedEndDate),
                ActualStartDate: ToDateOnly(stage.ActualStartDate),
                ActualEndDate: ToDateOnly(stage.ActualEndDate),
                ResponsibleEngineerId: stage.ResponsibleEngineerId,
                Contractor: Clean(stage.Contractor),
                IsInContractScope: stage.IsInContractScope);
        }

        /// <summary>مسار «أب / ابن» وعمق، بحارس أب مفقود ودورة آباء فلا حلقة لا نهائية.</summary>
        private static (string Path, int Depth) StagePath(
            SiteProjectStage stage,
            IReadOnlyDictionary<int, SiteProjectStage> byId,
            List<string> issues)
        {
            var names = new List<string>();
            var visited = new HashSet<int>();
            var current = stage;
            while (true)
            {
                if (!visited.Add(current.Id))
                {
                    issues.Add(
                        $"دورة آباء عند المرحلة #{stage.Id}: " +
                        "قُطع المسار قبل التكرار.");
                    break;
                }
                names.Add(Clean(current.StageName)
                    ?? $"مرحلة #{current.Id}");
                if (!current.ParentStageId.HasValue) break;
                if (!byId.TryGetValue(current.ParentStageId.Value, out var parent))
                {
                    issues.Add(
                        $"المرحلة #{current.Id} تشير لأب غائب " +
                        $"#{current.ParentStageId.Value}.");
                    break;
                }
                current = parent;
            }
            names.Reverse();
            return (string.Join(" / ", names), names.Count - 1);
        }

        private static string? ComposeLocation(SiteProject project)
        {
            var parts = new List<string>();
            var address = Clean(project.SiteAddress);
            if (address is not null) parts.Add(address);
            var city = Clean(project.City);
            if (city is not null
                && (address is null
                    || !address.Contains(city, StringComparison.Ordinal)))
                parts.Add(city);
            var piece = Clean(project.PieceNumber);
            if (piece is not null
                && (address is null
                    || !address.Contains(piece, StringComparison.Ordinal)))
                parts.Add($"قطعة {piece}");
            return parts.Count == 0 ? null : string.Join("، ", parts);
        }

        private static decimal ClampProgress(
            decimal progress, string owner, List<string> issues)
        {
            if (progress is >= 0m and <= 100m) return progress;
            issues.Add(
                $"نسبة إنجاز {owner} خارج 0..100 " +
                $"({progress.ToString(CultureInfo.InvariantCulture)}): " +
                "قُصّت في اللقطة وبقي المصدر كما هو.");
            return Math.Clamp(progress, 0m, 100m);
        }

        private static void CheckPlannedDates(
            DateTime? start, DateTime? end, string owner,
            List<string> issues)
        {
            if (start.HasValue && end.HasValue && end.Value.Date < start.Value.Date)
                issues.Add(
                    $"انتهاء {owner} المخطط قبل بدئها المخطط.");
        }

        private static DateOnly? ToDateOnly(DateTime? value) =>
            value.HasValue ? DateOnly.FromDateTime(value.Value) : null;

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
