// SiteReportData.cs
// لقطة بيانات تقرير الموقع وأنواعها (نقية، بلا EF/WPF) — نُقلت حرفيًا من SiteReportService.cs في تفكيك معماري بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>أنواع تقارير الموقع الأربعة — كلها تُبنى بالباني نفسه.</summary>
    public enum SiteReportKind
    {
        Client,
        Project,
        Stages,
        DailyLogs
    }

    /// <summary>خيارات تضمين تقرير العميل (تُتجاهل في بقية الأنواع).</summary>
    public sealed class SiteReportOptions
    {
        public bool IncludeAttachments { get; set; } = true;
        public bool IncludeNotes { get; set; } = true;
        public bool IncludeDailyLogs { get; set; }
        public bool IncludeFinancial { get; set; }
    }

    // ===== لقطة البيانات (نقية، بلا EF) =====

    public sealed class SiteReportClientInfo
    {
        public string OwnerName { get; set; } = string.Empty;
        public string? PieceNumber { get; set; }
        public string? NeighborhoodNumber { get; set; }
        public string? DistrictNumber { get; set; }
        public string? PieceCity { get; set; }
        public string? PieceGovernorate { get; set; }
        public string? Address { get; set; }
        public decimal Balance { get; set; }

        /// <summary>
        /// مكونات رصيد حساب العميل بتعريفه المعتمد:
        /// Balance = IncomeTotal − ExpenseTotal − FeeAccrualMirrorTotal.
        /// تُعرض مفصّلة في التقرير حتى لا يظهر الوارد وحده كأنه
        /// رصيد نهائي قبل خصم تكاليف المشروع وأتعابه.
        /// </summary>
        public decimal IncomeTotal { get; set; }
        public decimal ExpenseTotal { get; set; }
        public decimal FeeAccrualMirrorTotal { get; set; }

        /// <summary>للعميل مشاريع موقع أخرى: رصيد حسابه عام لا يخص هذا المشروع وحده.</summary>
        public bool HasOtherSiteProjects { get; set; }
        public string? Model { get; set; }
        public decimal? LandArea { get; set; }
        public string? FloorsText { get; set; }

        /// <summary>لملخص واتساب فقط — لا يُطبع في التقرير.</summary>
        public string? PhoneNumber { get; set; }
    }

    public sealed class SiteReportContractInfo
    {
        public string? ContractNumber { get; set; }
        public DateTime ContractDate { get; set; }
        public string? EngineerName { get; set; }
    }

    public sealed class SiteReportContractorInfo
    {
        public string Name { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
    }

    public sealed class SiteReportStage
    {
        public int Id { get; set; }
        public string StageName { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public decimal ProgressPercentage { get; set; }
        public decimal Weight { get; set; }
        public DateTime? PlannedStartDate { get; set; }
        public DateTime? PlannedEndDate { get; set; }
        public int? PlannedDurationDays { get; set; }
        public DateTime? ActualStartDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
        public string? Contractor { get; set; }
    }

    public sealed class SiteReportNote
    {
        public string Title { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public string Status { get; set; } = string.Empty;

        /// <summary>تقرير العميل يعرض الظاهرة للعميل فقط — يفلترها الباني نفسه.</summary>
        public bool IsClientVisible { get; set; }
        /// <summary>بند تسليم Snag: تقريره مستقل، لا يدخل تقرير المتابعة الدوري.</summary>
        public bool IsSnag { get; set; }
        public string Category { get; set; } = SiteNoteCategories.General;
        public string? Priority { get; set; }
        public DateTime? DueDate { get; set; }
        public string? AssignedTo { get; set; }
        public DateTime? ClosedAt { get; set; }
        public string? StageName { get; set; }
    }

    /// <summary>توقف مرحلة كما يراه تقرير العميل — السبب يُخفى إن عُلّم كذلك.</summary>
    public sealed class SiteReportPause
    {
        public string StageName { get; set; } = string.Empty;
        public DateTime PauseStartTime { get; set; }
        public DateTime? ResumeTime { get; set; }
        public string PauseReason { get; set; } = string.Empty;
        public string? AdditionalDescription { get; set; }

        /// <summary>لا يظهر السبب بوصفه الكامل للعميل إلا بعلم رؤية صريح — الافتراضي الإخفاء.</summary>
        public bool ShowReasonToClient { get; set; }

        /// <summary>مستثنى من حساب المدة: لا يُرحّل التسليم المتوقع.</summary>
        public bool IsExcludedFromDuration { get; set; }
    }

    public sealed class SiteReportDailyLog
    {
        public DateTime LogDate { get; set; }
        public string? WorksCompleted { get; set; }
        public string? WorksInProgress { get; set; }
        public string? LaborTeams { get; set; }
        public string? Equipment { get; set; }
        public string? Materials { get; set; }
        public string? TechnicalNotes { get; set; }
        public string? Problems { get; set; }
        public string? RequiredActions { get; set; }
        public string? RecordedByUser { get; set; }
        public string? StageName { get; set; }
        public string LogStatus { get; set; } = string.Empty;
    }

    public sealed class SiteReportPhoto
    {
        public string FileName { get; set; } = string.Empty;
        public DateTime UploadedAt { get; set; }

        /// <summary>
        /// تاريخ الالتقاط من EXIF الصورة الأصلية إن وُجد، قبل نزع
        /// بياناتها الوصفية عن النسخة الخارجة للعميل. null = لا
        /// تاريخ التقاط مسجل، فيُعرض تاريخ الرفع باسمه الصريح.
        /// </summary>
        public DateTime? CapturedAt { get; set; }
        public string? Description { get; set; }

        /// <summary>بايتات الصورة إن وُجد ملفها على الجهاز؛ null = غير متوفرة (تُصرَّح في المستند).</summary>
        public byte[]? ImageBytes { get; set; }
        public string? StageName { get; set; }
        public string? StageStatus { get; set; }

        /// <summary>null = تلقائي بحالة المرحلة، true/false = اختيار صريح.</summary>
        public bool? ShowInClientReport { get; set; }
    }

    public sealed class SiteReportFees
    {
        public string ContractNumber { get; set; } = string.Empty;
        public string KindText { get; set; } = string.Empty;
        public List<(string StageName, decimal Accrued)> StageRows { get; set; } = new();
        /// <summary>تفصيل بنود الأتعاب (تشطيب/فرش) لكشف العميل.</summary>
        public List<(string Name, decimal Percentage, decimal Accrued, decimal Collected, decimal Remaining)> ItemRows { get; set; } = new();
        public decimal AccruedFees { get; set; }
        public decimal CollectedFees { get; set; }
        public decimal RemainingFees { get; set; }
        public bool HasRecoverable { get; set; }
        public decimal RecoverablePaid { get; set; }
        public decimal RecoverableCollected { get; set; }
        public decimal RecoverableRemaining { get; set; }
        public bool SharedContract { get; set; }
    }

    /// <summary>
    /// تكاليف مشروع وتحمل العميل: تكاليف المشروع (مصروفات موقع
    /// ProjectCost + فواتير عميل مباشرة معتمدة + فواتير مكتب
    /// مسندة لبند أتعاب نيابةً عن العميل، مرتبطة بالمشروع أو
    /// بعقده الحصري عند غياب SiteProjectId)، منها ما دفعه
    /// العميل مباشرة فعلًا ومنها ما سيدفعه مباشرة ولم يُسدد بعد
    /// ومنها مشتريات المكتب نيابةً عنه (كلها داخل تكاليف
    /// المشروع)، والمدفوع نيابةً عنه في هذا المشروع، والأتعاب
    /// المستحقة. ما سُجل من هذه التكاليف أصلًا على حساب العميل
    /// بقيود (CostOfPurchase/Expense) يُقابل في تسوية الصافي
    /// عبر CostsOnClientAccount حتى لا يُخصم مرتين. أي منع
    /// ازدواج أو استبعاد حذر يُوثَّق في Warnings ويظهر في التقرير.
    /// </summary>
    public sealed class SiteReportProjectCosts
    {
        public decimal ProjectCosts { get; set; }

        /// <summary>
        /// جزء تكاليف المشروع من فواتير شراء دفعها المكتب نيابةً
        /// عن العميل (Payer=Office مسندة لبند أتعاب وعميلها عميل
        /// المشروع) بقيمتها الصافية TotalAmount — بنود التسوية
        /// السالبة داخل الإجمالي أصلًا فلا تُخصم ثانية. قيد
        /// CostOfPurchase على حساب العميل يقابلها في الصافي عبر
        /// CostsOnClientAccount، فلا تُخصم مرتين.
        /// </summary>
        public decimal OfficePurchaseCosts { get; set; }

        /// <summary>
        /// جزء تكاليف المشروع الذي دفعه العميل مباشرة فعلًا
        /// (مصروفات موقع ClientDirect + فواتير ClientDirectPaid
        /// معتمدة): يُضاف لمقبوضاته في تسوية الصافي.
        /// </summary>
        public decimal ClientDirectCosts { get; set; }

        /// <summary>
        /// جزء تكاليف المشروع من فواتير ClientDirectPayable
        /// معتمدة: العميل سيدفعها للمورد مباشرة وهي غير مسددة
        /// بعد، فلا تُعرض «دفعها العميل مباشرة» أبدًا. داخلة في
        /// تكاليف المشروع (تحمّلٌ قائم وأتعابها مستحقة باعتمادها)
        /// وتُقابل في تسوية الصافي حتى لا تظهر مستحقة للمكتب —
        /// أثرها في الصافي محايد، فلا يتغير الصافي بفصلها.
        /// </summary>
        public decimal ClientDirectPayableCosts { get; set; }
        public decimal AccruedFees { get; set; }

        /// <summary>
        /// جزء الأتعاب المستحقة المسجل أصلًا على حساب العميل
        /// بمرايا SupervisionFeeAccrual فخُصم من رصيد حسابه
        /// فعلًا: مرايا فواتير هذا المشروع/العقد، ومرايا مربوطة
        /// بمصروفات موقع هذا المشروع (SiteProjectExpenseId)،
        /// ومرآة تسوية مربوطة بعقد المشروع
        /// (SupervisionContractId)، ومرايا غير مربوطة للعميل
        /// نفسه بسقف باقي الأتعاب المستحقة (بيانات قديمة قبل
        /// الربط). الصافي في التقرير يخصم الباقي فقط حتى لا
        /// تُخصم الأتعاب مرتين.
        /// </summary>
        public decimal FeesOnClientAccount { get; set; }

        /// <summary>
        /// تكاليف هذا المشروع المسجلة أصلًا على حساب العميل
        /// بقيود خصمت رصيده فعلًا: قيود CostOfPurchase المرتبطة
        /// بفواتير المكتب الداخلة في تكاليف المشروع، وقيود
        /// Expense المطابقة واحدًا لواحد لمصروفات موقع هذا
        /// المشروع المدفوعة من المكتب (ProjectCost وPassThrough)
        /// بالتاريخ والمبلغ أو برابط SiteProjectExpenseId.
        /// تُضاف في تسوية الصافي مقابلةً لخصم التكاليف والنيابة
        /// فيها، حتى لا تُخصم التكلفة مرتين؛ وما لا قيد له على
        /// الحساب يبقى مخصومًا في الصافي كما هو.
        /// </summary>
        public decimal CostsOnClientAccount { get; set; }

        /// <summary>
        /// مصروفات PassThrough دفعها المكتب نيابةً عن العميل في
        /// هذا المشروع: خارج تكاليف المشروع وتُخصم كاملة في
        /// صافي التقرير (المسترد منها وارد في حسابه أصلًا،
        /// فيبقى أثرها هو المتبقي)؛ ما سُجل منها أصلًا على حساب
        /// العميل بقيد Expense مطابق يقابله CostsOnClientAccount
        /// فلا يُخصم مرتين. فواتير شراء المكتب المسندة لبند
        /// ليست هنا: داخل تكاليف المشروع (OfficePurchaseCosts).
        /// </summary>
        public decimal PassThroughPaidByOffice { get; set; }
        public bool HasSupervisionContract { get; set; }
        public bool FeesLoadFailed { get; set; }

        /// <summary>تفصيل تكاليف المشروع بالفئة وبالمرحلة (نفس المصدرين، بلا ازدواج).</summary>
        public List<(string Label, decimal Amount)> ByCategory { get; set; } = new();
        public List<(string Label, decimal Amount)> ByStage { get; set; } = new();

        /// <summary>تكاليف وأتعاب منذ آخر إصدار تقرير — للمقارنة بالتقرير السابق.</summary>
        public decimal? CostsSinceLastReport { get; set; }
        public decimal? FeesAccruedSinceLastReport { get; set; }

        /// <summary>
        /// إجمالي تحمل العميل عن هذا المشروع: تكاليفه (بما فيها
        /// ما دفعه/سيدفعه مباشرة) + ما دفعه المكتب نيابةً عنه في
        /// هذا المشروع وحده + الأتعاب المستحقة. نيابة إجمالي
        /// العقد (مشاريع أخرى وفواتير شراء المكتب المسندة لبند)
        /// ليست هنا؛ قسمها موسوم بنطاقه في التقرير.
        /// </summary>
        public decimal TotalClientBorne =>
            ProjectCosts + PassThroughPaidByOffice + AccruedFees;
        public List<string> Warnings { get; set; } = new();
    }

    /// <summary>
    /// أمر تغيير معتمد اختار المستخدم إظهاره في تقرير العميل
    /// (بند 7): بلا توقيع ولا دليل أبدًا — الرقم والعنوان
    /// والصافي وأثر المدة وتاريخ الاعتماد فقط.
    /// </summary>
    public sealed class SiteReportChangeOrder
    {
        public string NumberText { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public decimal NetAmount { get; set; }
        public int? DurationEffectDays { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string? StageName { get; set; }
        public bool ShowInClientReport { get; set; }
    }

    /// <summary>لقطة مشروع موقع كاملة كما يراها باني التقرير.</summary>
    public sealed class SiteReportData
    {
        public string ProjectName { get; set; } = string.Empty;
        public string ProjectCode { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public decimal ProgressPercentage { get; set; }
        public string? ProjectTypeName { get; set; }
        public string? SiteAddress { get; set; }
        public string? City { get; set; }
        public string? PieceNumber { get; set; }
        public string? WorkNature { get; set; }
        public DateTime? ContractDate { get; set; }
        public DateTime? PlannedStartDate { get; set; }
        public DateTime? PlannedEndDate { get; set; }
        public string? ResponsibleEngineerName { get; set; }
        public string? ContractorName { get; set; }
        public string? Description { get; set; }
        public string? GeneralNotes { get; set; }

        public SiteReportClientInfo? Client { get; set; }
        public SiteReportContractInfo? Contract { get; set; }
        public SiteReportContractorInfo? ContractorContact { get; set; }

        public List<SiteReportStage> Stages { get; set; } = new();
        public List<SiteReportNote> Notes { get; set; } = new();
        public List<SiteReportDailyLog> DailyLogs { get; set; } = new();
        public int DailyLogsCount { get; set; }
        public List<SiteReportPhoto> Photos { get; set; } = new();
        public List<SiteReportPause> Pauses { get; set; } = new();
        public List<SiteReportChangeOrder> ChangeOrders { get; set; } = new();
        public byte[]? CoverImageBytes { get; set; }
        public string? LicenseStatusText { get; set; }
        public DateTime? LastClientReportIssuedAt { get; set; }

        public SiteReportFees? Fees { get; set; }
        public SiteReportProjectCosts? ProjectCosts { get; set; }

        /// <summary>فشل تحميل الأتعاب (لا غياب عقد) — يُصرَّح به في القسم المالي بدل الصمت.</summary>
        public bool FeesLoadFailed { get; set; }
    }
}
