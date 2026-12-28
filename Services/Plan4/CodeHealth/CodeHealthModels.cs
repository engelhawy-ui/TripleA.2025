
namespace SimpleAccountingAppNew.Services.Plan4.CodeHealth
{
    /// <summary>
    /// خطة 4 / مسار 20: تقليل الكود وحدود المديولات.
    /// DTOs صافية (BCL فقط) لقياس الحجم المنطقي لا الفيزيائي:
    /// ملف منطقي = كل الـpartials المرقّمة وxaml.cs لنفس الجذع،
    /// وكلاس منطقي = كل إعلانات partial لنفس الاسم الكامل عبر
    /// الملفات. الغرض راتشت يمنع النمو الصامت ويقفل أي تقليل،
    /// وكشف اعتماد دائري بين المديولات من خريطة اعتماد DTO.
    /// لا قراءة قرص ولا بيانات حقيقية هنا: المدخل نصوص DTO فقط،
    /// والمستدعي مسؤول عن جلبها واستبعاد Migrations/obj/bin.
    /// </summary>
    public sealed record SourceFileDto(string RelativePath, string Text);

    /// <summary>حافة اعتماد مديول ← مديول؛ الوزن عدد المراجع.</summary>
    public sealed record ModuleDependencyDto(
        string FromModule, string ToModule, int Weight = 1);

    /// <summary>
    /// عدّ أسطر: Gross = Blank + CommentOnly + NetCode.
    /// NetCode = أسطر فيها كود فعلي (ولو معها تعليق ذيلي)،
    /// وسطر القوس وحده كود. أسطر النصوص متعددة الأسطر كود.
    /// </summary>
    public sealed record LineCountsDto(
        int Gross, int Blank, int CommentOnly, int NetCode)
    {
        public static LineCountsDto Zero { get; } = new(0, 0, 0, 0);

        public LineCountsDto Plus(LineCountsDto other) => new(
            Gross + other.Gross, Blank + other.Blank,
            CommentOnly + other.CommentOnly, NetCode + other.NetCode);
    }

    public sealed record LogicalFileDto(
        string Key, string Module, IReadOnlyList<string> Files,
        LineCountsDto Lines);

    public sealed record LogicalClassDto(
        string FullName, string Name, string Namespace,
        IReadOnlyList<string> Modules, IReadOnlyList<string> Files,
        int DeclarationCount, int NetCodeLines, int GrossSpanLines);

    public sealed record ModuleSummaryDto(
        string Module, int FileCount, int DeclaredTypeCount,
        LineCountsDto Lines, int OutgoingModules, int IncomingModules);

    /// <summary>دورة: Modules مرتبة، وPath مسار فعلي يعود لبدايته.</summary>
    public sealed record CycleDto(
        IReadOnlyList<string> Modules, IReadOnlyList<string> Path,
        bool IsSelfLoop)
    {
        public string Key => string.Join("|", Modules);
    }

    public sealed record CodeHealthReportDto(
        int FileCount,
        IReadOnlyList<LogicalFileDto> LogicalFiles,
        IReadOnlyList<LogicalClassDto> LogicalClasses,
        LineCountsDto Lines,
        IReadOnlyList<ModuleSummaryDto> Modules,
        IReadOnlyList<ModuleDependencyDto> Dependencies,
        IReadOnlyList<CycleDto> Cycles,
        IReadOnlyList<LogicalFileDto> LargestLogicalFiles,
        IReadOnlyList<LogicalClassDto> LargestLogicalClasses);

    /// <summary>
    /// خط أساس الراتشت: سقوف مقاسة لحظة الاعتماد. الافتراضي
    /// بلا سقف (MaxValue) عدا الدورات: أي دورة غير مسماة في
    /// AllowedCycleKeys مخالفة. مفاتيح الدورات بصيغة CycleDto.Key.
    /// </summary>
    public sealed record RatchetBaselineDto
    {
        public int TotalNetCodeLines { get; init; } = int.MaxValue;
        public int MaxLogicalFileNetCodeLines { get; init; } = int.MaxValue;
        public int MaxLogicalClassNetCodeLines { get; init; } = int.MaxValue;
        public int MaxFilesPerLogicalClass { get; init; } = int.MaxValue;
        public IReadOnlyList<string> AllowedCycleKeys { get; init; } =
            Array.Empty<string>();
        public IReadOnlyDictionary<string, int> PerLogicalFileCeilings
        { get; init; } = new Dictionary<string, int>();
        public IReadOnlyDictionary<string, int> PerLogicalClassCeilings
        { get; init; } = new Dictionary<string, int>();
    }

    public enum RatchetViolationKind
    {
        TotalNetCodeLines,
        LogicalFileNetCodeLines,
        LogicalClassNetCodeLines,
        FilesPerLogicalClass,
        CircularDependency,
        Loosening,
    }

    public sealed record RatchetViolationDto(
        RatchetViolationKind Kind, string Key, int Actual,
        int Ceiling, string Message);

    public sealed record RatchetResultDto(
        IReadOnlyList<RatchetViolationDto> Violations,
        IReadOnlyList<string> TighteningOpportunities)
    {
        public bool Passed => Violations.Count == 0;
    }
}
