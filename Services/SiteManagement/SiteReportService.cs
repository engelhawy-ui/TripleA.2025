// SiteReportService.cs
// مرحلة 4 — توحيد تصدير تقارير الموقع (صفوف التدقيق 18-21):
// مصدر واحد لبناء مستند التقرير لكل الأنواع الأربعة (عميل/مشروع/مراحل/يوميات).
//   SiteReportData            لقطة بيانات نقية (بلا EF/WPF) قابلة للاختبار.
//   SiteReportDocumentBuilder يحوّل اللقطة إلى ReportDocument واحد؛ كل الصيغ
//                             (Excel/HTML/PDF عبر النواة، وWord للعميل) تخرج
//                             من المستند نفسه فلا يختلف المحتوى بين صيغة وأخرى.
//   SiteReportService         محمّل EF: يقرأ المشروع وملحقاته مرة واحدة ويبني.
//   SiteWordReportWriter      كاتب Word (docx) بنفس المستند وجداول حقيقية.
// لا قصّ صامت: كل الصور والملاحظات الظاهرة للعميل واليوميات تدخل كاملة
// (أُلغي Take(4)/Take(5) وقصّ اليوميات عند 60 حرفًا في الطباعة القديمة).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;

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

    // ===== الباني الواحد =====

    /// <summary>
    /// يبني ReportDocument واحدًا لأي نوع تقرير موقع من لقطة البيانات.
    /// قلب نقي بلا EF/WPF: يُختبر ببيانات اصطناعية، وكل الصيغ تقرأ المستند نفسه.
    /// </summary>
    public static class SiteReportDocumentBuilder
    {
        public static ReportDocument Build(
            SiteReportKind kind,
            SiteReportData data,
            SiteReportOptions? options = null,
            string? officeName = null,
            string? logoPath = null,
            DateTime? issuedAt = null,
            string? officeAddress = null,
            string? officePhone = null)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            options ??= new SiteReportOptions();

            var (title, reportType) = kind switch
            {
                SiteReportKind.Client => ("تقرير متابعة المشروع", "تقرير_عميل_موقع"),
                SiteReportKind.Project => ("تقرير المشروع", "تقرير_مشروع_موقع"),
                SiteReportKind.Stages => ("تقرير المراحل", "تقرير_مراحل_موقع"),
                SiteReportKind.DailyLogs => ("تقرير اليوميات", "تقرير_يوميات_موقع"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "نوع تقرير موقع غير معروف.")
            };

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    // قيم مكتب حقيقية فقط: الافتراضيات المزروعة في
                    // الإعدادات («Default Address» واسم المكتب
                    // الافتراضي) تُعامل كغياب وتُخفى لا تُطبع.
                    OfficeName = ContractAutoFillLogic.CleanOfficeValue(officeName),
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    ReportType = reportType,
                    Title = title,
                    EntityName = data.ProjectName,
                    EntityCode = string.IsNullOrWhiteSpace(data.ProjectCode) ? null : data.ProjectCode,
                    IssuedAt = issuedAt ?? DateTime.Now
                }
            };

            switch (kind)
            {
                case SiteReportKind.Client:
                    ClientProjectReportBuilder.Build(
                        document, data, options, issuedAt ?? DateTime.Now);
                    break;
                case SiteReportKind.Project:
                    BuildProject(document, data);
                    break;
                case SiteReportKind.Stages:
                    document.Sections.Add(ProjectSummary(data, includeCounts: true));
                    document.Sections.Add(StagesTable(data));
                    break;
                case SiteReportKind.DailyLogs:
                    document.Sections.Add(ProjectSummary(data, includeCounts: true));
                    document.Sections.Add(DailyLogsTable(data));
                    break;
            }

            // عنوان/هاتف المكتب الحقيقيان سطر ترويسة واحد؛ الغائب
            // أو الافتراضي يُخفى (MissingOfficeFields تسميه لمن
            // يراجع الإعدادات، ولا يظهر للعميل).
            var officeLine = OfficeContactLine(officeAddress, officePhone);
            if (officeLine != null
                && !document.Header.AppliedFilters.Contains(officeLine))
            {
                document.Header.AppliedFilters.Insert(0, officeLine);
            }

            document.ThrowIfInvalid();
            return document;
        }

        /// <summary>سطر عنوان/هاتف المكتب بالحاضر الحقيقي فقط، أو null.</summary>
        internal static string? OfficeContactLine(
            string? officeAddress, string? officePhone)
        {
            var parts = new List<string>();
            var address = ContractAutoFillLogic.CleanOfficeValue(officeAddress);
            var phone = ContractAutoFillLogic.CleanOfficeValue(officePhone);
            if (address.Length > 0)
                parts.Add("عنوان المكتب: " + address);
            if (phone.Length > 0)
                parts.Add("هاتف المكتب: " + phone);
            return parts.Count == 0 ? null : string.Join(" — ", parts);
        }

        /// <summary>
        /// حقول إعدادات المكتب الناقصة أو الافتراضية بأسمائها،
        /// لتقريرها لمن يعبّئ الإعدادات بدل طبعها في التقرير.
        /// </summary>
        public static IReadOnlyList<string> MissingOfficeFields(
            string? officeName, string? officeAddress, string? officePhone)
        {
            var missing = new List<string>();
            if (ContractAutoFillLogic.CleanOfficeValue(officeName).Length == 0)
                missing.Add("اسم المكتب");
            if (ContractAutoFillLogic.CleanOfficeValue(officeAddress).Length == 0)
                missing.Add("عنوان المكتب");
            if (ContractAutoFillLogic.CleanOfficeValue(officePhone).Length == 0)
                missing.Add("هاتف المكتب");
            return missing;
        }

        private static void BuildProject(ReportDocument document, SiteReportData data)
        {
            document.Sections.Add(ProjectSummary(data, includeCounts: true));

            var paragraphs = new List<string>();
            if (!string.IsNullOrWhiteSpace(data.Description))
                paragraphs.Add($"الوصف: {data.Description}");
            if (!string.IsNullOrWhiteSpace(data.GeneralNotes))
                paragraphs.Add($"ملاحظات عامة: {data.GeneralNotes}");
            if (paragraphs.Count > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "وصف المشروع وملاحظاته",
                    Paragraphs = paragraphs
                });
            }

            document.Sections.Add(StagesTable(data));

            // تقرير المشروع يعرض تكاليفه وتحمل العميل وأتعابه أسطرًا
            // مستقلة دائمًا (تقرير داخلي) متى حُمّلت اللقطة المالية.
            AddFinancial(document, data, includeClientBalance: false);
        }

        // ----- أقسام مشتركة -----

        private static SummarySection ClientInfo(SiteReportData data)
        {
            var metrics = new List<SummaryMetric>();
            if (data.Client != null)
            {
                metrics.Add(Text("اسم العميل", data.Client.OwnerName));
                metrics.Add(Text("رقم القطعة", OrUnavailable(data.Client.PieceNumber)));
                // كما في شاشة الإدخال: الحي DistrictNumber
                // والمجاورة NeighborhoodNumber.
                metrics.Add(Text("الحي", OrUnavailable(data.Client.DistrictNumber)));
                metrics.Add(Text("المجاورة", OrUnavailable(data.Client.NeighborhoodNumber)));
                metrics.Add(Text("المدينة", OrUnavailable(data.Client.PieceCity)));
                metrics.Add(Text("المحافظة", OrUnavailable(data.Client.PieceGovernorate)));
                metrics.Add(Text("العنوان", OrUnavailable(data.Client.Address)));
            }
            else
            {
                metrics.Add(Text("بيانات العميل", "غير متوفرة"));
            }

            if (data.Contract != null)
            {
                metrics.Add(Text("عقد الإشراف", OrUnspecified(data.Contract.ContractNumber)));
                metrics.Add(new SummaryMetric("تاريخ العقد", ReportValue.FromDate(data.Contract.ContractDate)));
                metrics.Add(Text("المهندس المسؤول", OrUnspecified(data.Contract.EngineerName)));
            }

            if (data.ContractorContact != null)
            {
                metrics.Add(Text("المقاول", data.ContractorContact.Name));
                metrics.Add(Text("هاتف المقاول", OrUnavailable(data.ContractorContact.PhoneNumber)));
            }

            return new SummarySection { Title = "معلومات العميل وبيانات الأرض", Metrics = metrics };
        }

        private static SummarySection ProjectSummary(SiteReportData data, bool includeCounts)
        {
            // القيم الحقيقية فقط: الفارغ يُحذف سطره بدل «غير محدد»
            // المتكررة التي تطيل التقرير وتصنع فراغًا.
            var metrics = new List<SummaryMetric>();
            AddText(metrics, "اسم المشروع", data.ProjectName);
            AddText(metrics, "كود المشروع", data.ProjectCode);
            AddText(metrics, "العميل", data.Client?.OwnerName);
            metrics.Add(Text("الحالة", DeriveStatus(data)));
            metrics.Add(new SummaryMetric("نسبة الإنجاز",
                ReportValue.FromPercent(data.ProgressPercentage / 100m)));
            AddText(metrics, "نوع المشروع", data.ProjectTypeName);

            if (includeCounts)
            {
                AddText(metrics, "عنوان الموقع", data.SiteAddress);
                AddText(metrics, "المدينة", data.City);
                AddText(metrics, "رقم القطعة", data.PieceNumber);
                AddText(metrics, "الحي", data.Client?.DistrictNumber);
                AddText(metrics, "المجاورة", data.Client?.NeighborhoodNumber);
                AddText(metrics, "طبيعة العمل", data.WorkNature);
                AddDate(metrics, "تاريخ العقد", data.ContractDate);
                AddDate(metrics, "البدء المخطط", data.PlannedStartDate);
                AddDate(metrics, "الانتهاء المخطط", data.PlannedEndDate);
                AddText(metrics, "المهندس المسؤول", data.ResponsibleEngineerName);
                AddText(metrics, "المقاول",
                    data.ContractorName ?? data.ContractorContact?.Name);
                metrics.Add(new SummaryMetric("عدد المراحل", ReportValue.FromNumber(data.Stages.Count)));
                metrics.Add(new SummaryMetric("عدد اليوميات", ReportValue.FromNumber(Math.Max(data.DailyLogsCount, data.DailyLogs.Count))));
            }

            return new SummarySection { Title = "معلومات المشروع", Metrics = metrics };
        }

        /// <summary>
        /// حالة المشروع مشتقة من مراحله (نفس قاعدة تقرير العميل القديم،
        /// موحّدة الآن لكل الأنواع). بلا مراحل تبقى الحالة المسجلة —
        /// القديم كان يحوّل غياب المراحل إلى «مكتملة» عبر All() على قائمة فارغة.
        /// </summary>
        private static string DeriveStatus(SiteReportData data)
        {
            if (data.Stages.Count == 0)
                return string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;
            if (data.Stages.Any(s => s.Status == "قيد التنفيذ")) return "قيد التنفيذ";
            if (data.Stages.Any(s => s.Status == "متوقفة")) return "متوقفة";
            // مشروع متوقف صراحة ومراحله المسجلة مكتملة كلها:
            // التوقف حالة المشروع القائمة فلا يُعرض «مكتملة»
            // ما لم توجد مرحلة جارية تناقضه (عولجت أعلاه).
            if (data.Status == "متوقفة"
                && !data.Stages.Any(s => s.Status == "قيد التنفيذ"))
                return "متوقفة";
            if (data.Stages.All(s => s.Status == "مكتملة")) return "مكتملة";
            if (data.Stages.All(s => s.Status == "لم تبدأ")) return "لم تبدأ";
            return string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;
        }

        private static TableSection StagesTable(SiteReportData data)
        {
            var table = new TableSection
            {
                Title = "المراحل",
                SheetName = "المراحل",
                EmptyText = "لا توجد مراحل مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("index", "#", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("stage", "المرحلة", ReportValueKind.Text, 30),
                    new("status", "الحالة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("progress", "نسبة الإنجاز", ReportValueKind.Percent, 14, ReportAlignment.Center),
                    new("weight", "الوزن", ReportValueKind.Number, 10, ReportAlignment.Center),
                    new("start", "تاريخ البدء", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("duration", "المدة (يوم)", ReportValueKind.Number, 12, ReportAlignment.Center),
                    new("end", "تاريخ الانتهاء", ReportValueKind.Date, 14, ReportAlignment.Center)
                }
            };

            for (var i = 0; i < data.Stages.Count; i++)
            {
                var stage = data.Stages[i];
                var start = stage.ActualStartDate ?? stage.PlannedStartDate;
                var end = stage.ActualEndDate ?? stage.PlannedEndDate
                    ?? (stage.PlannedStartDate.HasValue && stage.PlannedDurationDays.HasValue
                        ? stage.PlannedStartDate.Value.AddDays(stage.PlannedDurationDays.Value)
                        : (DateTime?)null);

                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(stage.StageName),
                    ReportValue.FromText(stage.Status),
                    ReportValue.FromPercent(stage.ProgressPercentage / 100m),
                    ReportValue.FromNumber(stage.Weight),
                    start.HasValue ? ReportValue.FromDate(start.Value) : ReportValue.Empty,
                    stage.PlannedDurationDays.HasValue
                        ? ReportValue.FromNumber(stage.PlannedDurationDays.Value)
                        : ReportValue.Empty,
                    end.HasValue ? ReportValue.FromDate(end.Value) : ReportValue.Empty));
            }

            return table;
        }

        private static TableSection DailyLogsTable(SiteReportData data)
        {
            var table = new TableSection
            {
                Title = "اليوميات",
                SheetName = "اليوميات",
                EmptyText = "لا توجد يوميات مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("completed", "الأعمال المنجزة", ReportValueKind.Text, 36),
                    new("inProgress", "الأعمال الجارية", ReportValueKind.Text, 36),
                    new("labor", "العمالة", ReportValueKind.Text, 22),
                    new("equipment", "المعدات", ReportValueKind.Text, 22),
                    new("materials", "الخامات", ReportValueKind.Text, 22),
                    new("technical", "ملاحظات فنية", ReportValueKind.Text, 28),
                    new("problems", "مشاكل", ReportValueKind.Text, 28),
                    new("required", "إجراءات مطلوبة", ReportValueKind.Text, 28),
                    new("recordedBy", "سجّلها", ReportValueKind.Text, 18)
                }
            };

            // كل اليوميات بنصها الكامل — لا قصّ عند 60 حرفًا كما في الطباعة القديمة.
            foreach (var log in data.DailyLogs)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(log.LogDate),
                    ReportValue.FromText(log.WorksCompleted),
                    ReportValue.FromText(log.WorksInProgress),
                    ReportValue.FromText(log.LaborTeams),
                    ReportValue.FromText(log.Equipment),
                    ReportValue.FromText(log.Materials),
                    ReportValue.FromText(log.TechnicalNotes),
                    ReportValue.FromText(log.Problems),
                    ReportValue.FromText(log.RequiredActions),
                    ReportValue.FromText(log.RecordedByUser)));
            }

            return table;
        }

        private static TableSection NotesTable(SiteReportData data)
        {
            // فلتر IsClientVisible هنا في الباني نفسه (دفاع مزدوج مع استعلام
            // المحمّل): ملاحظة داخلية لا تصل لتقرير العميل في أي صيغة.
            var visible = data.Notes.Where(n => n.IsClientVisible).ToList();

            var table = new TableSection
            {
                Title = "الملاحظات",
                SheetName = "الملاحظات",
                EmptyText = "لا توجد ملاحظات ظاهرة للعميل لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("title", "العنوان", ReportValueKind.Text, 32),
                    new("details", "التفاصيل", ReportValueKind.Text, 54),
                    new("status", "الحالة", ReportValueKind.Text, 16, ReportAlignment.Center)
                }
            };

            foreach (var note in visible)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(note.CreatedAt),
                    ReportValue.FromText(note.Title),
                    ReportValue.FromText(note.Details),
                    ReportValue.FromText(note.Status)));
            }

            return table;
        }

        private static GroupSection PhotosGroup(SiteReportData data)
        {
            var group = new GroupSection
            {
                Title = "صور المشروع",
                Subtitle = $"عدد الصور: {data.Photos.Count} (كل الصور المرفقة، بلا قصّ)"
            };

            var table = new TableSection
            {
                Title = "قائمة الصور",
                SheetName = "صور المشروع",
                EmptyText = "لا توجد صور مرفقة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("index", "#", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("file", "الملف", ReportValueKind.Text, 38),
                    new("uploaded", "تاريخ الرفع", ReportValueKind.Date, 15, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 44)
                }
            };

            for (var i = 0; i < data.Photos.Count; i++)
            {
                var photo = data.Photos[i];
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(photo.FileName),
                    ReportValue.FromDate(photo.UploadedAt),
                    ReportValue.FromText(photo.Description)));
            }
            group.Children.Add(table);

            // الصور نفسها مضمّنة في PDF/HTML/Word؛ Excel يكتب ملاحظة إحالة
            // لجدول القائمة أعلاه (نمط ImageSection في النواة). صورة ملفها
            // غائب تظهر بتصريح صريح لا غيابًا صامتًا.
            foreach (var photo in data.Photos)
            {
                group.Children.Add(new ImageSection
                {
                    Title = photo.FileName,
                    SheetName = "صور المشروع",
                    PngBytes = photo.ImageBytes is { Length: > 0 } ? photo.ImageBytes : null,
                    Caption = string.IsNullOrWhiteSpace(photo.Description)
                        ? $"{photo.FileName} — {photo.UploadedAt:yyyy-MM-dd}"
                        : $"{photo.FileName} — {photo.UploadedAt:yyyy-MM-dd} — {photo.Description}",
                    EmptyText = $"الصورة «{photo.FileName}» غير متوفرة على هذا الجهاز (ملفها غير موجود).",
                    DataTableNote = "صورة موقع — تظهر مضمّنة في PDF وHTML وWord؛ قائمتها الكاملة في جدول «قائمة الصور» بهذا التقرير."
                });
            }

            return group;
        }

        private static void AddFinancial(
            ReportDocument document, SiteReportData data,
            bool includeClientBalance = true)
        {
            if (includeClientBalance && data.Client != null)
            {
                // نفس تسوية تقرير العميل: مقبوضات ومصروفات ورصيد
                // حساب ثم تكاليف المشروع وأتعابه والصافي، بتعريف
                // واحد في التقريرين.
                document.Sections.Add(
                    ClientProjectReportBuilder.ClientBalanceSection(data));
            }

            if (data.ProjectCosts != null)
            {
                var costs = data.ProjectCosts;
                // أصفار «لا شيء مسجل بعد» تُشرح أو تُحذف، لا تُعرض
                // متتالية بلا معنى (عرض فقط، بلا تغيير محاسبي).
                var costMetrics = new List<SummaryMetric>();
                if (!costs.FeesLoadFailed && costs.ProjectCosts == 0m
                    && costs.ClientDirectCosts == 0m
                    && costs.ClientDirectPayableCosts == 0m
                    && costs.PassThroughPaidByOffice == 0m
                    && costs.AccruedFees == 0m)
                {
                    costMetrics.Add(Text("تكاليف المشروع وأتعاب الإشراف",
                        "لا توجد تكاليف مشروع أو مبالغ مدفوعة نيابةً أو " +
                        "أتعاب إشراف مستحقة مسجلة حتى تاريخ التقرير، " +
                        "فلا إجمالي لتحمل العميل بعد."));
                }
                else
                {
                if (costs.ProjectCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric("تكاليف المشروع",
                        ReportValue.FromMoney(costs.ProjectCosts),
                        SummaryEmphasis.Expense));
                }
                else
                {
                    costMetrics.Add(Text("تكاليف المشروع",
                        "لا تكاليف مشروع مسجلة حتى تاريخ التقرير"));
                }
                if (costs.ClientDirectCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric("منها دفعها العميل مباشرة",
                        ReportValue.FromMoney(costs.ClientDirectCosts)));
                }
                if (costs.ClientDirectPayableCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        "منها سيدفعها العميل مباشرة للمورد — غير مسددة بعد",
                        ReportValue.FromMoney(costs.ClientDirectPayableCosts)));
                }
                if (costs.OfficePurchaseCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        "منها مشتريات مكتب نيابةً عن العميل",
                        ReportValue.FromMoney(costs.OfficePurchaseCosts)));
                }
                if (costs.PassThroughPaidByOffice != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        "دفعها المكتب نيابةً عن العميل في هذا المشروع " +
                        "(خارج تكاليف المشروع، قابلة للاسترداد)",
                        ReportValue.FromMoney(costs.PassThroughPaidByOffice)));
                }
                if (costs.FeesLoadFailed)
                {
                    // لا إجمالي تحمل ناقص يُقرأ كاملًا: الأتعاب مجهولة هنا
                    // ويُصرَّح بفشل تحميلها في قسم الأتعاب والتحذيرات.
                    costMetrics.Add(new SummaryMetric(
                        "أتعاب إشراف مستحقة",
                        ReportValue.FromText("تعذّر تحميلها — راجع عقد الإشراف")));
                }
                else if (costs.AccruedFees != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        costs.HasSupervisionContract
                            ? "أتعاب إشراف مستحقة"
                            : "أتعاب إشراف مستحقة (لا عقد إشراف مرتبط)",
                        ReportValue.FromMoney(costs.AccruedFees)));
                    costMetrics.Add(new SummaryMetric(
                        ClientProjectReportBuilder.TotalClientBorneLabel(costs),
                        ReportValue.FromMoney(costs.TotalClientBorne),
                        SummaryEmphasis.Total));
                }
                else
                {
                    costMetrics.Add(Text("أتعاب إشراف مستحقة",
                        costs.HasSupervisionContract
                            ? "لا أتعاب إشراف مستحقة مسجلة حتى تاريخ التقرير"
                            : "لا عقد إشراف مرتبط، فلا أتعاب مستحقة مسجلة"));
                    costMetrics.Add(new SummaryMetric(
                        ClientProjectReportBuilder.TotalClientBorneLabel(costs),
                        ReportValue.FromMoney(costs.TotalClientBorne),
                        SummaryEmphasis.Total));
                }
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "تكاليف المشروع وتحمل العميل",
                    SheetName = "تكاليف المشروع",
                    Metrics = costMetrics
                });

                if (costs.Warnings.Count > 0)
                {
                    document.Sections.Add(new TextSection
                    {
                        Title = "تنبيهات تكاليف المشروع",
                        SheetName = "تكاليف المشروع",
                        Paragraphs = costs.Warnings.ToList()
                    });
                }
            }

            if (data.Fees != null)
            {
                var fees = data.Fees;
                var feeMetrics = new List<SummaryMetric>();
                AddText(feeMetrics, "عقد الإشراف", fees.ContractNumber);
                AddText(feeMetrics, "نوع الأتعاب", fees.KindText);
                if (fees.AccruedFees == 0m && fees.CollectedFees == 0m
                    && fees.RemainingFees == 0m)
                {
                    feeMetrics.Add(Text("أتعاب الإشراف",
                        "لا أتعاب إشراف مستحقة أو محصّلة مسجلة حتى تاريخ التقرير."));
                }
                else
                {
                    feeMetrics.Add(new SummaryMetric("إجمالي الأتعاب المستحقة",
                        ReportValue.FromMoney(fees.AccruedFees), SummaryEmphasis.Total));
                    if (fees.CollectedFees != 0m)
                    {
                        feeMetrics.Add(new SummaryMetric("المحصّل",
                            ReportValue.FromMoney(fees.CollectedFees),
                            SummaryEmphasis.Income));
                    }
                    else
                    {
                        feeMetrics.Add(Text("المحصّل",
                            "لا أتعاب محصّلة مسجلة حتى تاريخ التقرير"));
                    }
                    feeMetrics.Add(new SummaryMetric("المتبقي",
                        ReportValue.FromMoney(fees.RemainingFees),
                        SummaryEmphasis.Total));
                    // تقرير المشروع الداخلي بلا قسم رصيد/صافي:
                    // التعريف فقط، ولا ادعاء صافي غير معروض.
                    feeMetrics.Add(ClientProjectReportBuilder
                        .RemainingFeesNote(
                            includeClientBalance
                            && ClientProjectReportBuilder.NetIsComputed(data)));
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "أتعاب الإشراف",
                    Metrics = feeMetrics
                });

                var stageRows = fees.StageRows.Where(r => r.Accrued != 0m).ToList();
                if (stageRows.Count > 0)
                {
                    var table = new TableSection
                    {
                        Title = "الأتعاب المستحقة لكل مرحلة",
                        SheetName = "أتعاب الإشراف",
                        EmptyText = "لا توجد أتعاب مستحقة لمراحل بعد.",
                        Columns = new List<ReportColumn>
                        {
                            new("stage", "المرحلة", ReportValueKind.Text, 38),
                            new("accrued", "أتعاب مستحقة", ReportValueKind.Money, 22,
                                ReportAlignment.Center, isSummable: true)
                        }
                    };
                    foreach (var row in stageRows)
                    {
                        table.Rows.Add(ReportRow.Data(
                            ReportValue.FromText(row.StageName),
                            ReportValue.FromMoney(row.Accrued)));
                    }
                    table.Rows.Add(ReportRow.Total(
                        ReportValue.FromText("إجمالي الأتعاب المستحقة"),
                        ReportValue.Empty));
                    document.Sections.Add(table);
                }

                var itemRows = fees.ItemRows.Where(r =>
                    r.Accrued != 0m || r.Collected != 0m || r.Remaining != 0m).ToList();
                if (itemRows.Count > 0)
                {
                    var itemTable = new TableSection
                    {
                        Title = "الأتعاب مفصّلة ببنودها",
                        SheetName = "أتعاب الإشراف",
                        EmptyText = "لا بنود أتعاب بعد.",
                        Columns = new List<ReportColumn>
                        {
                            new("item", "بند الأتعاب", ReportValueKind.Text, 30),
                            new("pct", "النسبة %", ReportValueKind.Number, 16,
                                ReportAlignment.Center),
                            new("accrued", "مستحق", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true),
                            new("collected", "محصّل", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true),
                            new("remaining", "متبقٍّ", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true)
                        }
                    };
                    foreach (var row in itemRows)
                    {
                        itemTable.Rows.Add(ReportRow.Data(
                            ReportValue.FromText(row.Name),
                            ReportValue.FromNumber(row.Percentage),
                            ReportValue.FromMoney(row.Accrued),
                            ReportValue.FromMoney(row.Collected),
                            ReportValue.FromMoney(row.Remaining)));
                    }
                    itemTable.Rows.Add(ReportRow.Total(
                        ReportValue.FromText("إجمالي الأتعاب المستحقة"),
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.Empty, ReportValue.Empty));
                    document.Sections.Add(itemTable);
                }

                if (fees.HasRecoverable
                    && (fees.RecoverablePaid != 0m
                        || fees.RecoverableCollected != 0m
                        || fees.RecoverableRemaining != 0m))
                {
                    document.Sections.Add(new SummarySection
                    {
                        Title = "مبالغ مدفوعة نيابةً عن العميل (إجمالي عقد الإشراف)",
                        Metrics = new List<SummaryMetric>
                        {
                            new("مدفوع نيابةً عن العميل (إجمالي العقد)",
                                ReportValue.FromMoney(fees.RecoverablePaid)),
                            new("المسترد", ReportValue.FromMoney(fees.RecoverableCollected),
                                SummaryEmphasis.Income),
                            new("المتبقي (إجمالي العقد)",
                                ReportValue.FromMoney(fees.RecoverableRemaining),
                                SummaryEmphasis.Total),
                            ClientProjectReportBuilder.RecoverableScopeNote(
                                includeClientBalance
                                && ClientProjectReportBuilder.NetIsComputed(data))
                        }
                    });
                }
            }
            else if (data.FeesLoadFailed)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "أتعاب الإشراف",
                    Paragraphs = new List<string>
                    {
                        "تعذّر تحميل بيانات أتعاب الإشراف لهذا التقرير — راجع عقد الإشراف وحاول مجددًا."
                    }
                });
            }
            else if (!(includeClientBalance && data.Client != null)
                     && data.ProjectCosts == null)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "التدفق المالي",
                    Paragraphs = new List<string>
                    {
                        "لا توجد بيانات مالية متاحة لهذا المشروع (لا عميل مرتبط ولا عقد إشراف)."
                    }
                });
            }
        }

        private static SummarySection ImportantDates(SiteReportData data)
        {
            var contractDate = data.Contract?.ContractDate ?? data.ContractDate;
            return new SummarySection
            {
                Title = "التواريخ المهمة",
                Metrics = new List<SummaryMetric>
                {
                    DateOrUnspecified("تاريخ التعاقد", contractDate),
                    DateOrUnspecified("تاريخ بدء التنفيذ", data.PlannedStartDate),
                    DateOrUnspecified("تاريخ التسليم المخطط", data.PlannedEndDate)
                }
            };
        }

        // ----- مساعدات عرض -----

        private static SummaryMetric Text(string label, string? value)
            => new(label, ReportValue.FromText(string.IsNullOrWhiteSpace(value) ? "غير محدد" : value));

        private static void AddText(
            List<SummaryMetric> metrics, string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                metrics.Add(Text(label, value.Trim()));
        }

        private static void AddDate(
            List<SummaryMetric> metrics, string label, DateTime? value)
        {
            if (value.HasValue)
                metrics.Add(new SummaryMetric(label, ReportValue.FromDate(value.Value)));
        }

        private static SummaryMetric DateOrUnspecified(string label, DateTime? value)
            => value.HasValue
                ? new SummaryMetric(label, ReportValue.FromDate(value.Value))
                : new SummaryMetric(label, ReportValue.FromText("غير محدد"));

        private static string OrUnavailable(string? value)
            => string.IsNullOrWhiteSpace(value) ? "غير متوفر" : value;

        private static string OrUnspecified(string? value)
            => string.IsNullOrWhiteSpace(value) ? "غير محدد" : value;
    }

    // ===== محمّل EF: لقطة واحدة ثم الباني =====

    /// <summary>
    /// خدمة تقارير الموقع الموحدة: تقرأ المشروع وملحقاته من قاعدة البيانات
    /// مرة واحدة (لقطة <see cref="SiteReportData"/>) وتبني المستند بالباني
    /// الواحد. لا توليد صيغ هنا — التصدير والطباعة عبر ExportService.
    /// </summary>
    public class SiteReportService
    {
        private readonly AppDbContext _context;

        public SiteReportService(AppDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>يبني مستند التقرير المطلوب للمشروع المحدد نفسه.</summary>
        public ReportDocument BuildReport(int projectId, SiteReportKind kind, SiteReportOptions? options = null)
        {
            options ??= new SiteReportOptions();
            var data = LoadSnapshot(projectId, kind, options);
            return SiteReportDocumentBuilder.Build(
                kind, data, options,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                officeAddress: SettingsManager.CurrentSettings?.CompanyAddress,
                officePhone: SettingsManager.CurrentSettings?.CompanyPhone);
        }

        /// <summary>ملخص واتساب ورقم العميل من لقطة تقرير العميل نفسها.</summary>
        public (string Summary, string? ClientPhone, string? ClientName)
            BuildWhatsAppSummary(int projectId)
        {
            var options = new SiteReportOptions
            {
                IncludeAttachments = true,
                IncludeNotes = true,
                IncludeDailyLogs = true,
                IncludeFinancial = true
            };
            var data = LoadSnapshot(projectId, SiteReportKind.Client, options);
            return (ClientProjectReportBuilder.BuildWhatsAppSummary(data, DateTime.Now),
                data.Client?.PhoneNumber, data.Client?.OwnerName);
        }

        /// <summary>حفظ تاريخ آخر إصدار بعد تصدير ناجح فقط.</summary>
        public void MarkClientReportIssued(int projectId, DateTime issuedAt)
        {
            var project = _context.SiteProjects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) return;
            project.LastClientReportIssuedAt = issuedAt;
            _context.SaveChanges();
        }

        private SiteReportData LoadSnapshot(int projectId, SiteReportKind kind, SiteReportOptions options)
        {
            var project = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.SupervisionContract)
                .Include(p => p.ProjectType)
                .FirstOrDefault(p => p.Id == projectId);
            if (project == null)
                throw new InvalidOperationException("المشروع غير موجود.");

            var clientData = _context.Clients.FirstOrDefault(c => c.ID == project.ClientId);
            // رصيد العميل بتعريف ملخص الأرصدة من الحركات نفسها؛ خاصية
            // Client.Balance تعتمد على مجموعة Transactions المحمّلة،
            // وهي غير محمّلة هنا فكانت تعيد صفرًا دائمًا في التقرير.
            // مرآة أتعاب الإشراف (SupervisionFeeAccrual) قيد مستحق على
            // العميل فيُخصم من رصيده هنا — وهي ليست دخل مكتب ولا
            // مصروفه، والدخل يبقى الأتعاب المحصّلة (وارد) فقط.
            decimal ClientTxSum(params TransactionType[] types)
                => clientData == null ? 0m
                    : FinancialSummaryService
                        .DeduplicateChangeOrderMirrors(
                            _context.Transactions
                                .Where(t => t.ClientId == clientData.ID
                                            && types.Contains(t.Type))
                                .ToList())
                        .Sum(t => t.Amount);
            var clientIncome = ClientTxSum(TransactionType.Income);
            var clientExpenses = ClientTxSum(
                TransactionType.Expense, TransactionType.CostOfPurchase);
            var clientFeeMirrors = ClientTxSum(
                TransactionType.SupervisionFeeAccrual);
            var clientBalance = clientIncome - clientExpenses - clientFeeMirrors;
            var contractData = project.SupervisionContractId.HasValue
                ? _context.ProfessionalSupervisionContracts
                    .Include(sc => sc.Engineer)
                    .FirstOrDefault(sc => sc.ID == project.SupervisionContractId.Value)
                : null;
            var contractorData = project.ContractorId.HasValue
                ? _context.SuppliersOrContractors.FirstOrDefault(s => s.ID == project.ContractorId.Value)
                : null;

            var stages = _context.SiteProjectStages
                .Where(s => s.ProjectId == projectId)
                .OrderBy(s => s.SortOrder)
                .ToList();

            var data = new SiteReportData
            {
                ProjectName = project.ProjectName,
                ProjectCode = project.ProjectCode,
                // حالة العرض مشتقة من المراحل بنفس منطق قائمة
                // المشاريع، لا الحالة المخزنة وحدها: مشروع اكتملت
                // مراحله أو بعضها لا يُعرض «لم تبدأ» في التقرير
                // و«جارٍ» في القائمة.
                // من المراحل النهائية فقط كالقائمة والإحصائيات؛
                // ومشروع متوقف صراحة بلا مرحلة جارية تبقى حالته
                // «متوقفة» في اللقطة ولو اكتملت مراحله المسجلة،
                // حتى لا يحوّلها الاشتقاق إلى «مكتملة» في التقرير
                // ويضيع التوقف قبل وصوله لبانيي التقرير.
                Status = project.Status == "متوقفة"
                         && !stages.Any(s => s.Status == "قيد التنفيذ")
                    ? "متوقفة"
                    : SiteProjectService.DeriveDisplayStatus(
                        stages, project.Status),
                ProgressPercentage = project.ProgressPercentage,
                ProjectTypeName = project.ProjectType?.TypeName,
                SiteAddress = project.SiteAddress,
                City = project.City,
                PieceNumber = project.PieceNumber,
                WorkNature = project.WorkNature,
                ContractDate = project.ContractDate,
                PlannedStartDate = project.PlannedStartDate,
                PlannedEndDate = project.PlannedEndDate,
                ResponsibleEngineerName = project.ResponsibleEngineer?.Name,
                ContractorName = project.Contractor,
                Description = project.Description,
                GeneralNotes = project.GeneralNotes,
                Client = clientData == null ? null : new SiteReportClientInfo
                {
                    OwnerName = clientData.OwnerName,
                    PieceNumber = clientData.PieceNumber,
                    NeighborhoodNumber = clientData.NeighborhoodNumber,
                    DistrictNumber = clientData.DistrictNumber,
                    PieceCity = clientData.PieceCity,
                    PieceGovernorate = clientData.PieceGovernorate,
                    Address = clientData.Address,
                    Balance = clientBalance,
                    IncomeTotal = clientIncome,
                    ExpenseTotal = clientExpenses,
                    FeeAccrualMirrorTotal = clientFeeMirrors,
                    HasOtherSiteProjects = _context.SiteProjects.Any(p =>
                        p.ClientId == clientData.ID && p.Id != project.Id),
                    Model = clientData.Model,
                    LandArea = clientData.LandArea,
                    PhoneNumber = clientData.PhoneNumber,
                    FloorsText = BuildFloorsText(clientData, stages, project.WorkNature)
                },
                Contract = contractData == null ? null : new SiteReportContractInfo
                {
                    ContractNumber = contractData.ContractNumber,
                    ContractDate = contractData.ContractDate,
                    EngineerName = contractData.Engineer?.Name
                },
                ContractorContact = contractorData == null ? null : new SiteReportContractorInfo
                {
                    Name = contractorData.Name,
                    PhoneNumber = contractorData.PhoneNumber
                },
                Stages = stages.Select(s => new SiteReportStage
                {
                    Id = s.Id,
                    StageName = s.StageName,
                    Status = s.Status,
                    ProgressPercentage = s.ProgressPercentage,
                    Weight = s.Weight,
                    PlannedStartDate = s.PlannedStartDate,
                    PlannedEndDate = s.PlannedEndDate,
                    PlannedDurationDays = s.PlannedDurationDays,
                    ActualStartDate = s.ActualStartDate,
                    ActualEndDate = s.ActualEndDate,
                    Contractor = s.Contractor
                }).ToList(),
                LastClientReportIssuedAt = project.LastClientReportIssuedAt,
                CoverImageBytes = TryReadPhotoBytes(project.CoverImagePath)
            };

            // حالة الترخيص لقطعة هذا المشروع تحديدًا: أحدث عقد
            // للعميل قد يخص قطعة أخرى فلا يُنسب لهذا المشروع.
            // بلا رقم قطعة معروف أو بلا عقد مطابق للقطعة يُحذف
            // السطر بدل عرض ترخيص قطعة غيرها.
            var licenseCandidates = _context.ProfessionalLicenseContracts
                .Where(c => c.ClientId == project.ClientId)
                .ToList();
            var license = SelectLicenseForPlot(
                licenseCandidates,
                project.PieceNumber ?? clientData?.PieceNumber,
                clientData?.DistrictNumber,
                clientData?.NeighborhoodNumber);
            if (license != null)
            {
                data.LicenseStatusText =
                    $"عقد ترخيص/خدمة للقطعة رقم {license.ContractNumber}" +
                    (string.IsNullOrWhiteSpace(license.ServiceType)
                        ? string.Empty
                        : $" — {license.ServiceType}");
            }

            // سجل التوقفات كاملًا لتقرير العميل (السبب يُحجب في الباني
            // إن عُلّم غير ظاهر؛ المدة والحالة تظهران دائمًا).
            if (kind == SiteReportKind.Client)
            {
                var stageNames = stages.ToDictionary(s => s.Id, s => s.StageName);
                data.Pauses = _context.SiteStagePauses
                    .Where(pause => pause.ProjectId == projectId)
                    .OrderBy(pause => pause.PauseStartTime)
                    .ToList()
                    .Select(pause => new SiteReportPause
                    {
                        StageName = stageNames.TryGetValue(pause.StageId, out var name)
                            ? name : "مرحلة غير معروفة",
                        PauseStartTime = pause.PauseStartTime,
                        ResumeTime = pause.ResumeTime,
                        PauseReason = pause.PauseReason,
                        AdditionalDescription = pause.AdditionalDescription,
                        ShowReasonToClient = pause.ShowReasonToClient,
                        IsExcludedFromDuration = pause.IsExcludedFromDuration
                    })
                    .ToList();
            }

            data.DailyLogsCount = _context.SiteDailyLogs.Count(dl => dl.ProjectId == projectId);
            var wantLogs = kind == SiteReportKind.DailyLogs
                || kind == SiteReportKind.Project
                || (kind == SiteReportKind.Client && options.IncludeDailyLogs);
            if (wantLogs)
            {
                var stageNames = stages.ToDictionary(s => s.Id, s => s.StageName);
                var logsQuery = _context.SiteDailyLogs
                    .Where(dl => dl.ProjectId == projectId);
                // تقرير العميل: اليوميات المعتمدة فقط، وملخص أعمالها لا
                // نصها الخام (سد تسريب المشاكل والملاحظات الفنية).
                if (kind == SiteReportKind.Client)
                    logsQuery = logsQuery.Where(dl => dl.LogStatus == "معتمدة");
                data.DailyLogs = logsQuery
                    .OrderByDescending(dl => dl.LogDate)
                    .ToList()
                    .Select(dl => new SiteReportDailyLog
                    {
                        LogDate = dl.LogDate,
                        WorksCompleted = dl.WorksCompleted,
                        WorksInProgress = dl.WorksInProgress,
                        LaborTeams = dl.LaborTeams,
                        Equipment = dl.Equipment,
                        Materials = dl.Materials,
                        TechnicalNotes = dl.TechnicalNotes,
                        Problems = dl.Problems,
                        RequiredActions = dl.RequiredActions,
                        RecordedByUser = dl.RecordedByUser,
                        LogStatus = dl.LogStatus,
                        StageName = dl.StageId.HasValue
                                    && stageNames.TryGetValue(dl.StageId.Value, out var stageName)
                            ? stageName : null
                    })
                    .ToList();
            }

            if (kind == SiteReportKind.Client && options.IncludeNotes)
            {
                // الظاهرة للعميل فقط من الاستعلام، والباني يفلتر مجددًا.
                data.Notes = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId && n.IsClientVisible
                                && !n.IsSnag)
                    .OrderByDescending(n => n.CreatedAt)
                    .ToList()
                    .Select(n => new SiteReportNote
                    {
                        Title = n.Title,
                        Details = n.Details,
                        CreatedAt = n.CreatedAt,
                        Status = n.Status,
                        IsClientVisible = n.IsClientVisible,
                        IsSnag = n.IsSnag,
                        Category = string.IsNullOrWhiteSpace(n.Category)
                            ? SiteNoteCategories.General : n.Category,
                        Priority = n.Priority,
                        DueDate = n.DueDate,
                        AssignedTo = n.AssignedTo,
                        ClosedAt = n.ClosedAt,
                        StageName = n.StageId.HasValue
                            ? stages.FirstOrDefault(s => s.Id == n.StageId.Value)?.StageName
                            : null
                    })
                    .ToList();
            }

            if (kind == SiteReportKind.Client)
            {
                // أوامر تغيير معتمدة مختارة للظهور لكل أمر
                // (بند 7): الحالة مشتقة من الأحداث، والتوقيع
                // ودليله لا يدخلان اللقطة أصلًا.
                var orders = _context.ChangeOrders
                    .Where(o => o.ProjectId == projectId)
                    .OrderBy(o => o.Number).ThenBy(o => o.Id)
                    .ToList();
                if (orders.Count > 0)
                {
                    var display = DisplayNumbers.For(
                        orders, o => o.Id, o => (int?)o.Number,
                        o => o.CreatedAtUtc, "CO");
                    var orderIds = orders.Select(o => o.Id).ToList();
                    var orderEvents = _context.ChangeOrderEvents
                        .Where(e => orderIds.Contains(e.ChangeOrderId))
                        .ToList();
                    var orderLines = _context.ChangeOrderLines
                        .Where(l => orderIds.Contains(l.ChangeOrderId))
                        .ToList();
                    data.ChangeOrders = orders
                        .Select(o => new
                        {
                            Order = o,
                            Derived = ChangeOrderLogic.Derive(
                                orderEvents.Where(
                                    e => e.ChangeOrderId == o.Id),
                                o.State)
                        })
                        .Where(x => x.Order.ShowInClientReport
                            && ChangeOrderStates
                                .CountsInAdjustedEstimate(
                                    x.Derived.State))
                        .Select(x => new SiteReportChangeOrder
                        {
                            NumberText = display.TryGetValue(
                                x.Order.Id, out var d)
                                ? d.Display
                                : $"CO-{x.Order.Number:000}",
                            Title = x.Order.Title,
                            State = x.Derived.State,
                            NetAmount = ChangeOrderLogic.Totals(
                                orderLines.Where(l =>
                                    l.ChangeOrderId == x.Order.Id)).Net,
                            DurationEffectDays =
                                x.Order.DurationEffectDays,
                            ApprovedAt = x.Derived.ApprovedAtUtc
                                ?.ToLocalTime(),
                            StageName = x.Order.StageId.HasValue
                                ? stages.FirstOrDefault(st =>
                                    st.Id == x.Order.StageId.Value)
                                    ?.StageName
                                : null,
                            ShowInClientReport = true
                        })
                        .ToList();
                }
            }

            if (kind == SiteReportKind.Client && options.IncludeAttachments)
            {
                // كل الصور بلا قصّ. مرفق قديم بلا FileType يُعرَف بامتداده
                // (بدل تعديل قاعدة البيانات من مسار تقرير كما كان يحدث).
                var visibleNoteIds = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId && n.IsClientVisible
                                && !n.IsSnag)
                    .Select(n => n.Id).ToList();
                // صورة مرفقة بيومية غير معتمدة لا تصل للعميل تلقائيًا؛
                // اختيار صريح بالإظهار وحده يتجاوز ذلك.
                var approvedLogIds = _context.SiteDailyLogs
                    .Where(dl => dl.ProjectId == projectId && dl.LogStatus == "معتمدة")
                    .Select(dl => dl.Id).ToList();
                var attachments = _context.SiteAttachments
                    .Where(a => a.ProjectId == projectId &&
                        (a.NoteId == null || visibleNoteIds.Contains(a.NoteId.Value)) &&
                        (a.DailyLogId == null
                         || approvedLogIds.Contains(a.DailyLogId.Value)
                         || a.ShowInClientReport == true))
                    .OrderByDescending(a => a.UploadedAt)
                    .ToList()
                    .Where(IsImageAttachment)
                    .ToList();

                // بيانات وصفية لكل الصور (العدد يظهر في التقرير)،
                // وبايتات الملفات تُقرأ للصور المختارة كلها بلا سقف
                // عددي — سقف 12 السابق أخفى أحدث مرحلتين كاملتين.
                var photoPaths = new Dictionary<SiteReportPhoto, string?>();
                data.Photos = attachments.Select(a =>
                {
                    var stage = a.StageId.HasValue
                        ? stages.FirstOrDefault(s => s.Id == a.StageId.Value)
                        : null;
                    var photo = new SiteReportPhoto
                    {
                        FileName = a.FileName,
                        UploadedAt = a.UploadedAt,
                        Description = a.Description,
                        StageName = stage?.StageName,
                        StageStatus = stage?.Status,
                        ShowInClientReport = a.ShowInClientReport
                    };
                    photoPaths[photo] = ResolvePhotoPath(
                        a.FilePath, a.ThumbnailPath, a.FileName,
                        clientData?.OwnerName, clientData?.ClientCode);
                    return photo;
                }).ToList();
                foreach (var selected in
                         ClientProjectReportBuilder.SelectPhotos(data))
                {
                    var (bytes, capturedAt) = TryReadPhoto(
                        photoPaths.TryGetValue(selected, out var path)
                            ? path : null);
                    selected.ImageBytes = bytes;
                    selected.CapturedAt = capturedAt;
                }
            }

            // المالية لتقرير العميل عند طلبها، ولتقرير المشروع دائمًا:
            // تكاليف المشروع ومنها دفع العميل المباشر والأتعاب المستحقة
            // وإجمالي تحمل العميل أسطر مستقلة في التقريرين.
            // الأتعاب تُحمَّل لتقرير العميل دائمًا (نوع الأتعاب في بيانات
            // المشروع والمقارنة)، وقسم الحسابات نفسه يخضع لخيار التصدير
            // في الباني فلا تظهر أرقام إن أُطفئ.
            if (kind == SiteReportKind.Project || kind == SiteReportKind.Client)
            {
                data.Fees = LoadSupervisionFees(project, stages, out var failed);
                data.FeesLoadFailed = failed;
                data.ProjectCosts = LoadProjectCosts(project, data.Fees, failed);
            }

            return data;
        }

        /// <summary>
        /// عقد الترخيص/الخدمة الخاص بقطعة المشروع: تطابق رقم القطعة
        /// شرط، والحي/المجاورة إن وُجدا في الطرفين لا يتعارضان.
        /// الأحدث بين المطابقين فقط — عقد قطعة أخرى للعميل نفسه
        /// لا يُعرض في تقرير هذا المشروع أبدًا.
        /// </summary>
        // district هو الحي (DistrictNumber في شاشة إدخال العميل)
        // وneighborhood هي المجاورة (NeighborhoodNumber) — بنفس
        // اتجاه حقلي العقد PlotDistrict/PlotNeighborhood، لا معكوسين.
        internal static ProfessionalLicenseContract? SelectLicenseForPlot(
            IEnumerable<ProfessionalLicenseContract> candidates,
            string? pieceNumber, string? district, string? neighborhood)
        {
            var pieceKey = NormalizePlotKey(pieceNumber);
            if (pieceKey.Length == 0)
                return null;
            var districtKey = NormalizePlotKey(district);
            var neighborhoodKey = NormalizePlotKey(neighborhood);
            return candidates
                .Where(c => NormalizePlotKey(c.PlotNumber) == pieceKey)
                .Where(c => districtKey.Length == 0
                            || NormalizePlotKey(c.PlotDistrict).Length == 0
                            || NormalizePlotKey(c.PlotDistrict) == districtKey)
                .Where(c => neighborhoodKey.Length == 0
                            || NormalizePlotKey(c.PlotNeighborhood).Length == 0
                            || NormalizePlotKey(c.PlotNeighborhood) == neighborhoodKey)
                .OrderByDescending(c => c.ContractDate)
                .FirstOrDefault();
        }

        /// <summary>تطبيع رقم قطعة/حي للمقارنة: أرقام عربية ومسافات وأصفار بادئة.</summary>
        internal static string NormalizePlotKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var builder = new System.Text.StringBuilder();
            foreach (var ch in value.Trim())
            {
                var c = ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠')
                    : ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰')
                    : ch;
                if (char.IsLetterOrDigit(c))
                    builder.Append(char.ToLowerInvariant(c));
            }
            var key = builder.ToString();
            // «٠١٠» و«10» قطعة واحدة
            if (key.Length > 0 && key.All(char.IsDigit))
            {
                var trimmed = key.TrimStart('0');
                return trimmed.Length > 0 ? trimmed : "0";
            }
            return key;
        }

        internal static string? BuildFloorsText(
            Client client, List<SiteProjectStage>? stages = null,
            string? workNature = null)
        {
            var parts = new List<string>();
            if (client.BasementCount is > 0)
                parts.Add(client.BasementCount == 1
                    ? "البدروم" : $"{client.BasementCount} بدروم");
            if (client.GroundFloor > 0) parts.Add("الدور الأرضي");
            if (client.RepeatedFloors is > 0)
                parts.Add(client.RepeatedFloors switch
                {
                    1 => "دور متكرر",
                    2 => "دوران متكرران",
                    3 => "ثلاثة أدوار متكررة",
                    _ => $"{client.RepeatedFloors} أدوار متكررة"
                });
            if (client.RoofRooms is > 0) parts.Add("غرف السطح");

            string scope = string.Join(" ", stages?.Select(x => x.StageName)
                ?? Enumerable.Empty<string>()) + " " + (workNature ?? string.Empty);
            bool hasSetbacks = scope.Contains("ردود");
            bool explicitMezzanine = scope.Contains("ميزانين");
            if (hasSetbacks) parts.Add("الردود");
            else if (client.HasMezzanineFloor || explicitMezzanine)
                parts.Add("ميزانين");
            if (scope.Contains("سور")) parts.Add("السور");
            if (client.HasWaterTank) parts.Add("خزان مياه");
            return parts.Count == 0 ? null : string.Join(" + ", parts);
        }

        private static bool IsImageAttachment(SiteAttachment attachment)
        {
            if (!string.IsNullOrWhiteSpace(attachment.FileType))
                return attachment.FileType.Contains("image", StringComparison.OrdinalIgnoreCase);
            var extension = Path.GetExtension(attachment.FileName ?? string.Empty).ToLowerInvariant();
            return extension is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp";
        }

        /// <summary>
        /// مسار الصورة الفعلي: المسجل إن وُجد، وإلا المصغرة، وإلا
        /// بحث بالاسم نفسه داخل ملف العميل (مسارات 278 اليدوية
        /// ومجلدات المراحل) حتى لا تختفي صورة موجودة لمجرد تغير
        /// جذر أو نقل مجلد. لا بحث خارج ملف العميل.
        /// </summary>
        internal static string? ResolvePhotoPath(
            string? filePath, string? thumbnailPath, string? fileName,
            string? clientName, string? clientCode,
            string? clientFilesRootOverride = null)
        {
            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
                return filePath;
            if (!string.IsNullOrWhiteSpace(thumbnailPath)
                && File.Exists(thumbnailPath))
                return thumbnailPath;
            if (string.IsNullOrWhiteSpace(fileName))
                return filePath;
            try
            {
                string root = clientFilesRootOverride
                    ?? ClientContractFileService.BaseClientFilesPath;
                string clientFolder = ClientContractFileService
                    .ResolveClientFolderPath(root, clientName, clientCode);
                if (!Directory.Exists(clientFolder))
                    return filePath;
                return Directory.EnumerateFiles(
                        clientFolder, Path.GetFileName(fileName),
                        SearchOption.AllDirectories)
                    .FirstOrDefault() ?? filePath;
            }
            catch
            {
                return filePath;
            }
        }

        private static byte[]? TryReadPhotoBytes(string? filePath)
            => TryReadPhoto(filePath).Bytes;

        /// <summary>
        /// يقرأ الصورة مرة واحدة: تاريخ الالتقاط من EXIF الأصل
        /// (قبل النزع)، والبايتات الخارجة منزوعة البيانات الوصفية.
        /// </summary>
        private static (byte[]? Bytes, DateTime? CapturedAt) TryReadPhoto(
            string? filePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                    return (null, null);
                var raw = File.ReadAllBytes(filePath);
                return (PrepareReportPhotoBytes(raw), ExtractCaptureDate(raw));
            }
            catch
            {
                // تُصرَّح «غير متوفرة» في المستند بدل إسقاط التقرير
                return (null, null);
            }
        }

        /// <summary>
        /// بايتات صورة التقرير: إعادة ترميز مصغّرة (أقصى بعد
        /// 1280) تطبّق اتجاه EXIF قبل نزع بياناته وتحدّ حجم
        /// المستند والذاكرة مهما كثرت الصور المختارة، بلا سقف
        /// عدد يخفي أحدث المراحل. ما تعذّر فك ترميزه يخرج
        /// منزوع البيانات الوصفية إن كان حجمه معقولًا، وإلا
        /// يُعلن غير متوفر بدل تضخيم التقرير.
        /// </summary>
        internal static byte[]? PrepareReportPhotoBytes(byte[] raw)
        {
            var resized = EmployeeAttachmentService.CreateThumbnailBytes(
                raw, maxDimension: 1280);
            if (resized is { Length: > 0 })
                return resized;
            var stripped = StripImageMetadata(raw);
            return stripped is { Length: <= 2_000_000 } ? stripped : null;
        }

        /// <summary>
        /// تاريخ التقاط JPEG من EXIF ‏(DateTimeOriginal ‏0x9003،
        /// وإلا DateTime ‏0x0132 في IFD0). لا حقل تاريخ التقاط في
        /// SiteAttachment، فهذا هو المصدر الوحيد؛ غيابه أو تلف
        /// البنية يعيد null فيُعرض تاريخ الرفع باسمه لا مخترعًا.
        /// </summary>
        internal static DateTime? ExtractCaptureDate(byte[] bytes)
        {
            try
            {
                if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
                    return null;
                var i = 2;
                while (i + 4 <= bytes.Length && bytes[i] == 0xFF)
                {
                    var marker = bytes[i + 1];
                    if (marker == 0xDA) break; // بدء بيانات الصورة
                    var length = (bytes[i + 2] << 8) | bytes[i + 3];
                    if (length < 2 || i + 2 + length > bytes.Length)
                        return null;
                    if (marker == 0xE1 && length >= 8
                        && System.Text.Encoding.ASCII.GetString(
                               bytes, i + 4, 6) == "Exif\0\0")
                    {
                        return ParseExifDate(bytes, i + 10, i + 2 + length);
                    }
                    i += 2 + length;
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static DateTime? ParseExifDate(byte[] bytes, int tiff, int end)
        {
            if (tiff + 8 > end) return null;
            var little = bytes[tiff] == (byte)'I' && bytes[tiff + 1] == (byte)'I';
            var big = bytes[tiff] == (byte)'M' && bytes[tiff + 1] == (byte)'M';
            if (!little && !big) return null;

            ushort U16(int offset) => little
                ? (ushort)(bytes[offset] | (bytes[offset + 1] << 8))
                : (ushort)((bytes[offset] << 8) | bytes[offset + 1]);
            uint U32(int offset) => little
                ? (uint)(bytes[offset] | (bytes[offset + 1] << 8)
                         | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24))
                : (uint)((bytes[offset] << 24) | (bytes[offset + 1] << 16)
                         | (bytes[offset + 2] << 8) | bytes[offset + 3]);

            string? ReadAsciiTag(int ifdOffset, ushort tag)
            {
                if (ifdOffset < tiff || ifdOffset + 2 > end) return null;
                var count = U16(ifdOffset);
                for (var e = 0; e < count; e++)
                {
                    var entry = ifdOffset + 2 + e * 12;
                    if (entry + 12 > end) return null;
                    if (U16(entry) != tag || U16(entry + 2) != 2) continue;
                    var size = (int)U32(entry + 4);
                    if (size <= 0) return null;
                    var valueOffset = size <= 4
                        ? entry + 8
                        : tiff + (int)U32(entry + 8);
                    if (valueOffset < tiff || valueOffset + size > end)
                        return null;
                    return System.Text.Encoding.ASCII
                        .GetString(bytes, valueOffset, size)
                        .TrimEnd('\0', ' ');
                }
                return null;
            }

            uint? ReadLongTag(int ifdOffset, ushort tag)
            {
                if (ifdOffset < tiff || ifdOffset + 2 > end) return null;
                var count = U16(ifdOffset);
                for (var e = 0; e < count; e++)
                {
                    var entry = ifdOffset + 2 + e * 12;
                    if (entry + 12 > end) return null;
                    if (U16(entry) == tag)
                        return U32(entry + 8);
                }
                return null;
            }

            var ifd0 = tiff + (int)U32(tiff + 4);
            string? text = null;
            if (ReadLongTag(ifd0, 0x8769) is { } exifOffset)
                text = ReadAsciiTag(tiff + (int)exifOffset, 0x9003);
            text ??= ReadAsciiTag(ifd0, 0x0132);
            if (text == null) return null;
            return DateTime.TryParseExact(text.Trim(),
                       new[] { "yyyy:MM:dd HH:mm:ss", "yyyy:MM:dd HH:mm" },
                       System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.None,
                       out var captured)
                && captured.Year >= 1990
                && captured <= DateTime.Now.AddDays(1)
                ? captured
                : null;
        }

        /// <summary>
        /// تكاليف المشروع وتحمل العميل من مصدرين بلا ازدواج:
        /// مصروفات الموقع ProjectCost المرتبطة بالمشروع، وفواتير
        /// الشراء التي دفعها العميل مباشرة (Payer != Office) المعتمدة
        /// المرتبطة بالمشروع نفسه — أو بعقد إشراف المشروع عند غياب
        /// SiteProjectId بشرط ألا يشارك العقد مشروع آخر وألا يختلف
        /// عميل الفاتورة عن عميل المشروع. فاتورة تطابق مصروف موقع
        /// ClientDirect تمامًا (مشروع/تاريخ/مبلغ) تُحسب مرة واحدة
        /// ويُوثَّق منع الازدواج تحذيرًا في التقرير. مبالغ النيابة
        /// PassThrough خارج تكاليف المشروع (قسمها المسترد قائم).
        /// </summary>
        /// <summary>
        /// ينزع بيانات EXIF/GPS والنصوص الوصفية من الصورة قبل
        /// خروجها للعميل، أيًا كانت صيغتها: مقاطع APPn/COM في
        /// JPEG (عدا JFIF وAdobe اللازمين للعرض)، وقطع
        /// eXIf/tEXt/iTXt/zTXt/tIME في PNG، وتعليقات GIF،
        /// وقطع EXIF/XMP في WebP. بنية تالفة أو صيغة مجهولة
        /// تعيد null فتُعلن الصورة غير متوفرة بدل تسريب بياناتها.
        /// </summary>
        internal static byte[]? StripImageMetadata(byte[] bytes)
        {
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                return StripJpegMetadata(bytes);
            if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50
                && bytes[2] == 0x4E && bytes[3] == 0x47)
                return StripPngMetadata(bytes);
            if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I'
                && bytes[2] == (byte)'F')
                return StripGifMetadata(bytes);
            if (bytes.Length >= 12
                && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF"
                && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP")
                return StripWebpMetadata(bytes);
            // BMP بلا بيانات وصفية قياسية؛ غيره مجهول فلا يخرج.
            if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
                return bytes;
            return null;
        }

        private static byte[]? StripJpegMetadata(byte[] bytes)
        {
            using var output = new MemoryStream();
            output.Write(bytes, 0, 2);
            var i = 2;
            while (i + 4 <= bytes.Length && bytes[i] == 0xFF)
            {
                var marker = bytes[i + 1];
                if (marker == 0xDA) // SOS: بيانات الصورة نفسها بعدها
                {
                    output.Write(bytes, i, bytes.Length - i);
                    return output.ToArray();
                }
                var length = (bytes[i + 2] << 8) | bytes[i + 3];
                if (length < 2 || i + 2 + length > bytes.Length)
                    return null;
                // APP0 ‏(JFIF) وAPP14 ‏(Adobe) للعرض؛ بقية APPn
                // ‏(EXIF/GPS/XMP/ICC/تعليقات) وCOM تُنزع.
                bool keep = marker is not (>= 0xE1 and <= 0xEF) and not 0xFE
                            || marker == 0xEE;
                if (keep)
                    output.Write(bytes, i, 2 + length);
                i += 2 + length;
            }
            return null; // لا SOS: ملف ناقص
        }

        private static byte[]? StripPngMetadata(byte[] bytes)
        {
            using var output = new MemoryStream();
            output.Write(bytes, 0, 8);
            var i = 8;
            var sawIhdr = false;
            var sawIend = false;
            while (i + 12 <= bytes.Length)
            {
                var length = (bytes[i] << 24) | (bytes[i + 1] << 16)
                             | (bytes[i + 2] << 8) | bytes[i + 3];
                if (length < 0 || i + 12 + length > bytes.Length)
                    return null;
                var type = System.Text.Encoding.ASCII.GetString(bytes, i + 4, 4);
                if (!sawIhdr && type != "IHDR")
                    return null;
                sawIhdr = true;
                if (type is not ("eXIf" or "tEXt" or "iTXt" or "zTXt" or "tIME"))
                    output.Write(bytes, i, 12 + length);
                i += 12 + length;
                if (type == "IEND")
                {
                    sawIend = true;
                    break;
                }
            }
            return sawIhdr && sawIend ? output.ToArray() : null;
        }

        private static byte[]? StripGifMetadata(byte[] bytes)
        {
            // ترويسة 6 + واصف شاشة 7 + جدول ألوان عام اختياري
            if (bytes.Length < 13)
                return null;
            var i = 13;
            if ((bytes[10] & 0x80) != 0)
                i += 3 * (1 << ((bytes[10] & 0x07) + 1));
            if (i > bytes.Length)
                return null;
            using var output = new MemoryStream();
            output.Write(bytes, 0, i);

            bool CopySubBlocks(ref int pos, bool copy)
            {
                while (pos < bytes.Length)
                {
                    var size = bytes[pos];
                    if (pos + 1 + size > bytes.Length)
                        return false;
                    if (copy)
                        output.Write(bytes, pos, 1 + size);
                    pos += 1 + size;
                    if (size == 0)
                        return true;
                }
                return false;
            }

            while (i < bytes.Length)
            {
                var introducer = bytes[i];
                if (introducer == 0x3B) // نهاية الملف
                {
                    output.WriteByte(0x3B);
                    return output.ToArray();
                }
                if (introducer == 0x21) // امتداد: التعليق FE يُنزع
                {
                    if (i + 2 > bytes.Length)
                        return null;
                    var label = bytes[i + 1];
                    var start = i;
                    i += 2;
                    // امتداد التطبيق FF: كتلة ثابتة 11 قبل الفرعيات
                    if (label == 0xFF)
                    {
                        if (i + 12 > bytes.Length)
                            return null;
                        i += 12;
                    }
                    if (!CopySubBlocks(ref i, copy: false))
                        return null;
                    if (label != 0xFE)
                        output.Write(bytes, start, i - start);
                    continue;
                }
                if (introducer == 0x2C) // واصف صورة
                {
                    if (i + 10 > bytes.Length)
                        return null;
                    var start = i;
                    var packed = bytes[i + 9];
                    i += 10;
                    if ((packed & 0x80) != 0)
                        i += 3 * (1 << ((packed & 0x07) + 1));
                    if (i >= bytes.Length)
                        return null;
                    i++; // حد أدنى لحجم رمز LZW
                    if (!CopySubBlocks(ref i, copy: false))
                        return null;
                    output.Write(bytes, start, i - start);
                    continue;
                }
                return null;
            }
            return null;
        }

        private static byte[]? StripWebpMetadata(byte[] bytes)
        {
            using var output = new MemoryStream();
            output.Write(bytes, 0, 12);
            var i = 12;
            while (i + 8 <= bytes.Length)
            {
                var type = System.Text.Encoding.ASCII.GetString(bytes, i, 4);
                var length = bytes[i + 4] | (bytes[i + 5] << 8)
                             | (bytes[i + 6] << 16) | (bytes[i + 7] << 24);
                if (length < 0 || i + 8 + length > bytes.Length)
                    return null;
                var padded = length + (length % 2);
                if (type is not ("EXIF" or "XMP "))
                    output.Write(bytes, i, Math.Min(8 + padded, bytes.Length - i));
                i += 8 + padded;
            }
            if (i < bytes.Length)
                return null;
            var result = output.ToArray();
            // حجم RIFF = طول الملف − 8
            var riffSize = result.Length - 8;
            result[4] = (byte)riffSize;
            result[5] = (byte)(riffSize >> 8);
            result[6] = (byte)(riffSize >> 16);
            result[7] = (byte)(riffSize >> 24);
            return result;
        }

        private SiteReportProjectCosts LoadProjectCosts(
            SiteProject project, SiteReportFees? fees, bool feesLoadFailed)
        {
            var costs = new SiteReportProjectCosts
            {
                HasSupervisionContract = project.SupervisionContractId.HasValue,
                FeesLoadFailed = feesLoadFailed,
                AccruedFees = fees?.AccruedFees ?? 0m
                // FeesOnClientAccount وCostsOnClientAccount يُحسبان
                // بعد حسم الفواتير الداخلة في تكاليف المشروع، لأن
                // مرايا الفواتير وقيود تكلفتها تتبع الداخل فعلًا.
            };

            var expenses = _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == project.Id
                            && e.ExpenseKind == SiteExpenseKind.ProjectCost)
                .OrderBy(e => e.Date).ThenBy(e => e.Id)
                .ToList();
            costs.ProjectCosts = expenses.Sum(e => e.Amount);
            costs.ClientDirectCosts = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.ClientDirect)
                .Sum(e => e.Amount);
            var passThroughExpenses = _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == project.Id
                            && e.ExpenseKind == SiteExpenseKind.PassThrough
                            && e.PaidBy == SiteExpensePaidBy.Office)
                .OrderBy(e => e.Date).ThenBy(e => e.Id)
                .ToList();
            costs.PassThroughPaidByOffice =
                passThroughExpenses.Sum(e => e.Amount);

            // تفصيل بالفئة وبالمرحلة من مصروفات الموقع كلها الداخلة
            // في إجمالي التكاليف المعروض: تكاليف المشروع ومصروفات
            // النيابة التي دفعها المكتب (PassThrough) بفئتها
            // ومرحلتها كما هي مسجلة — استبعاد النيابة من التفصيل
            // كان يجعل مجموعه أقل من الإجمالي بمقدارها (عيب تقرير
            // 278: فرق 67,517.22). فواتير العميل المباشرة المضافة
            // لاحقًا تُلحق بفئة «خامات دفعها العميل مباشرة» أو
            // «خامات سيدفعها… (غير مسددة بعد)» بحسب حالتها، فلا
            // تختلط المدفوعة بغير المسددة.
            var breakdownExpenses = expenses
                .Concat(passThroughExpenses).ToList();
            costs.ByCategory = breakdownExpenses
                // الفئة الفارغة «غير مصنفة» بصراحة، لا «أخرى» توحي
                // بتصنيف مقصود؛ والفئة المسجلة فعلًا تظهر كما هي.
                .GroupBy(e => string.IsNullOrWhiteSpace(e.Category)
                    ? "غير مصنفة" : e.Category.Trim())
                .Select(g => (g.Key, g.Sum(e => e.Amount)))
                .OrderByDescending(x => x.Item2)
                .ToList();
            var stageNames = _context.SiteProjectStages
                .Where(s => s.ProjectId == project.Id)
                .ToDictionary(s => s.Id, s => s.StageName);
            costs.ByStage = breakdownExpenses
                .GroupBy(e => e.StageId.HasValue
                              && stageNames.TryGetValue(e.StageId.Value, out var stageName)
                    ? stageName : "غير مرتبطة بمرحلة")
                .Select(g => (g.Key, g.Sum(e => e.Amount)))
                .OrderByDescending(x => x.Item2)
                .ToList();

            // منذ آخر إصدار تقرير: مصروفات بتاريخها بعد الإصدار،
            // وفواتير مباشرة معتمدة بعده تُضاف في حلقتها أدناه.
            var since = project.LastClientReportIssuedAt;
            if (since.HasValue)
            {
                costs.CostsSinceLastReport = expenses
                    .Where(e => e.Date > since.Value)
                    .Sum(e => e.Amount);
                costs.FeesAccruedSinceLastReport = project.SupervisionContractId.HasValue
                    ? _context.SupervisionFeeAccruals
                        .Where(a => a.SupervisionContractId == project.SupervisionContractId.Value
                                    && a.CreatedAt > since.Value)
                        .Sum(a => (decimal?)a.Amount) ?? 0m
                    : 0m;
            }

            // ربط بالعقد عند غياب المشروع حذر: عقد يشاركه مشروع آخر
            // لا يُنسب إليه مبلغ بلا SiteProjectId (ازدواج عبر مشاريع).
            bool contractIsExclusive = false;
            if (project.SupervisionContractId.HasValue)
            {
                contractIsExclusive = _context.SiteProjects
                    .Count(p => p.SupervisionContractId
                                == project.SupervisionContractId.Value) == 1;
            }

            // المرشحة: فواتير العميل المباشرة، وفواتير المكتب
            // المسندة لبند أتعاب (شراء نيابةً عن العميل يتحمل
            // إجماليه + أتعاب البند) — فاتورة مكتب بلا بند شراءُ
            // مكتبٍ خاص لا يدخل تحمل العميل أبدًا. الربط بالمشروع
            // نفسه، أو بلا مشروع لكن بعقد المشروع (وحصرية العقد
            // تُفحص في الحلقة بتحذير عند المشاركة).
            var candidateInvoices = _context.PurchaseInvoices
                .Where(pi => (pi.Payer != PurchaseInvoicePayer.Office
                              || pi.FeeItemId.HasValue)
                             && (pi.SiteProjectId == project.Id
                                 || (pi.SiteProjectId == null
                                     && project.SupervisionContractId.HasValue
                                     && pi.SupervisionContractId
                                        == project.SupervisionContractId.Value)))
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .ToList();
            var includedOfficeInvoices = new List<PurchaseInvoice>();
            var includedInvoiceIds = new List<int>();

            // توزيع الفواتير على المراحل من تخصيصات موجودة أصلًا:
            // أساس استحقاقات أتعاب كل فاتورة (BasisAmount) مربوط
            // بمرحلته، فالفاتورة الواحدة قد تتوزع على أكثر من
            // مرحلة. لا إعادة تصنيف ولا تغيير حسابات — قراءة
            // التخصيص المسجل كما هو لعرض التفصيل بالمرحلة.
            var candidateInvoiceIds = candidateInvoices
                .Select(pi => pi.ID).ToList();
            var invoiceStageAllocations = candidateInvoiceIds.Count == 0
                ? new Dictionary<int, List<(int StageId, decimal Basis)>>()
                : _context.SupervisionFeeAccruals
                    .Where(a => a.SourceType
                                    == SupervisionAccrualSource
                                        .PurchaseInvoicePercentage
                                && a.SourceId.HasValue
                                && candidateInvoiceIds.Contains(a.SourceId.Value)
                                && a.StageId.HasValue
                                && a.BasisAmount.HasValue)
                    .ToList()
                    .GroupBy(a => a.SourceId!.Value)
                    .ToDictionary(
                        g => g.Key,
                        g => g.GroupBy(a => a.StageId!.Value)
                            .Select(sg => (sg.Key,
                                sg.Sum(a => a.BasisAmount!.Value)))
                            .Where(x => x.Item2 != 0m)
                            .ToList());

            // مصروفات ClientDirect القابلة للمطابقة، تُستهلك واحدة لواحدة
            var matchableExpenses = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.ClientDirect)
                .ToList();

            foreach (var invoice in candidateInvoices)
            {
                string label = $"فاتورة {invoice.InvoiceNumber} " +
                               $"بتاريخ {invoice.InvoiceDate:yyyy-MM-dd} " +
                               $"بمبلغ {invoice.TotalAmount:N2} ج.م";

                if (invoice.SiteProjectId == null && !contractIsExclusive)
                {
                    costs.Warnings.Add(
                        $"تنبيه: {label} مرتبطة بعقد إشراف يشاركه أكثر من " +
                        "مشروع وبلا مشروع محدد — لم تُحسب في تكاليف هذا " +
                        "المشروع منعًا للازدواج؛ اربطها بمشروعها صراحة.");
                    continue;
                }
                bool officePurchase =
                    invoice.Payer == PurchaseInvoicePayer.Office;
                // فاتورة المكتب نيابةً لا تُنسب إلا لعميل المشروع
                // صراحة: عميل مختلف أو غير مسندة لعميل أصلًا تُستبعد
                // بتحذير، فلا يتحمل عميلٌ مشتريات غيره. المباشرة
                // يبقى غياب عميلها مقبولًا كما كان (ربطها بالمشروع
                // أو عقده الحصري يكفي) واختلافه مستبعدًا.
                if (officePurchase
                        ? invoice.ClientId != project.ClientId
                        : invoice.ClientId.HasValue
                          && invoice.ClientId.Value != project.ClientId)
                {
                    costs.Warnings.Add(
                        $"تنبيه: {label} عميلها مختلف عن عميل المشروع — " +
                        "لم تُحسب في تكاليف هذا المشروع؛ راجع ربطها.");
                    continue;
                }
                if (!officePurchase && !invoice.IsApproved)
                {
                    costs.Warnings.Add(
                        $"تنبيه: {label} " +
                        (invoice.Payer == PurchaseInvoicePayer.ClientDirectPayable
                            ? "سيدفعها العميل مباشرة وهي غير مسددة بعد"
                            : "دفعها العميل مباشرة") +
                        " ولم تُعتمد بعد — لم تُحسب في تكاليف المشروع " +
                        "حتى اعتمادها.");
                    continue;
                }

                if (!officePurchase)
                {
                    var duplicateExpense = matchableExpenses.FirstOrDefault(e =>
                        e.Date.Date == invoice.InvoiceDate.Date
                        && e.Amount == invoice.TotalAmount);
                    if (duplicateExpense != null)
                    {
                        matchableExpenses.Remove(duplicateExpense);
                        costs.Warnings.Add(
                            $"تنبيه ازدواج محتمل: {label} تطابق مصروف موقع " +
                            $"«{duplicateExpense.Description}» مسجلًا مدفوعًا " +
                            "من العميل مباشرة بنفس التاريخ والمبلغ — حُسبت " +
                            "مرة واحدة فقط في تكاليف المشروع (ضمن مصروفات " +
                            "الموقع)، ولم تُضف الفاتورة مرة ثانية.");
                        continue;
                    }
                }

                // الداخلة بقيمتها الصافية TotalAmount كما هي: بنود
                // التسوية السالبة داخل الإجمالي أصلًا فلا تُخصم
                // ثانية. غير المسددة (سيدفعها العميل) تدخل تكاليف
                // المشروع وتحمّله وأتعابها كما هي، لكنها منفصلة
                // عن المدفوعة فعلًا في كل عرض — لا «دفعها» لما
                // لم يُدفع بعد؛ ومشتريات المكتب نيابةً منفصلة
                // بسطرها وفئتها فلا تختلط بما دفعه العميل بنفسه.
                bool payable =
                    invoice.Payer == PurchaseInvoicePayer.ClientDirectPayable;
                costs.ProjectCosts += invoice.TotalAmount;
                includedInvoiceIds.Add(invoice.ID);
                string categoryLabel;
                if (officePurchase)
                {
                    costs.OfficePurchaseCosts += invoice.TotalAmount;
                    includedOfficeInvoices.Add(invoice);
                    categoryLabel = "مشتريات مكتب نيابةً عن العميل";
                }
                else
                {
                    if (payable)
                        costs.ClientDirectPayableCosts += invoice.TotalAmount;
                    else
                        costs.ClientDirectCosts += invoice.TotalAmount;
                    categoryLabel = payable
                        ? "خامات سيدفعها العميل مباشرة (غير مسددة بعد)"
                        : "خامات دفعها العميل مباشرة";
                }
                AddToBreakdown(costs.ByCategory, categoryLabel, invoice.TotalAmount);
                AddInvoiceToStageBreakdown(
                    costs.ByStage, invoice, invoiceStageAllocations,
                    stageNames);
                if (costs.CostsSinceLastReport.HasValue
                    && project.LastClientReportIssuedAt.HasValue
                    && invoice.InvoiceDate > project.LastClientReportIssuedAt.Value)
                {
                    costs.CostsSinceLastReport += invoice.TotalAmount;
                }
            }

            // ما سُجل أصلًا على حساب العميل من تكاليف هذا المشروع
            // وأتعابه: يقابل خصمهما في الصافي حتى لا يُخصما مرتين.
            var officePaidSiteExpenses = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.Office)
                .Concat(passThroughExpenses)
                .ToList();
            costs.CostsOnClientAccount = ComputeCostsOnClientAccount(
                project, includedOfficeInvoices, officePaidSiteExpenses,
                costs.Warnings);
            var projectExpenseIds = _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == project.Id)
                .Select(e => e.Id)
                .ToList();
            costs.FeesOnClientAccount = ComputeFeesOnClientAccount(
                project, includedInvoiceIds, projectExpenseIds,
                costs.AccruedFees, costs.Warnings);

            costs.ByCategory = costs.ByCategory.OrderByDescending(x => x.Amount).ToList();
            costs.ByStage = costs.ByStage.OrderByDescending(x => x.Amount).ToList();
            ValidateCostBreakdownTotals(costs);
            return costs;
        }

        /// <summary>
        /// تكاليف هذا المشروع المسجلة أصلًا على حساب العميل:
        /// قيود CostOfPurchase المرتبطة بفواتير المكتب الداخلة
        /// في تكاليف المشروع، وقيود Expense للعميل المطابقة
        /// واحدًا لواحد لمصروفات موقع هذا المشروع المدفوعة من
        /// المكتب (ProjectCost وPassThrough) — برابط
        /// SiteProjectExpenseId الصريح إن وُجد، وإلا بالتاريخ
        /// والمبلغ بآلية استهلاك فلا يقابل القيد الواحد مصروفين
        /// ولا المصروف الواحد قيدين. مطابقة غامضة (أعداد غير
        /// متساوية لتاريخ ومبلغ واحد) يُحتسب منها المقابل
        /// المؤكد العدد فقط مع تحذير، وما لا قيد له يبقى مخصومًا
        /// في الصافي كما كان.
        /// </summary>
        private decimal ComputeCostsOnClientAccount(
            SiteProject project,
            List<PurchaseInvoice> includedOfficeInvoices,
            List<SiteProjectExpense> officePaidSiteExpenses,
            List<string> warnings)
        {
            var total = 0m;

            if (includedOfficeInvoices.Count > 0)
            {
                var officeInvoiceIds =
                    includedOfficeInvoices.Select(pi => pi.ID).ToList();
                var costEntries = _context.Transactions
                    .Where(t => t.ClientId == project.ClientId
                                && t.Type == TransactionType.CostOfPurchase
                                && t.PurchaseInvoiceId.HasValue
                                && officeInvoiceIds.Contains(
                                    t.PurchaseInvoiceId.Value))
                    .ToList();
                total += costEntries.Sum(t => t.Amount);
                // قيد تكلفة يزيد عن إجمالي فاتورته الصافي ائتمانٌ
                // زائد في الصافي: يُحتسب كما هو مسجل (رصيد الحساب
                // خصمه فعلًا) مع تحذير صريح لمراجعة القيد.
                foreach (var group in costEntries
                             .GroupBy(t => t.PurchaseInvoiceId!.Value))
                {
                    var invoice = includedOfficeInvoices
                        .First(pi => pi.ID == group.Key);
                    var charged = group.Sum(t => t.Amount);
                    if (charged > invoice.TotalAmount)
                    {
                        warnings.Add(
                            $"تنبيه: قيود تكلفة المشتريات على حساب العميل " +
                            $"للفاتورة {invoice.InvoiceNumber} بمبلغ " +
                            $"{charged:N2} ج.م تزيد عن إجماليها الصافي " +
                            $"{invoice.TotalAmount:N2} ج.م — راجع قيودها.");
                    }
                }
            }

            if (officePaidSiteExpenses.Count == 0)
                return total;

            var matchableIds =
                officePaidSiteExpenses.Select(e => e.Id).ToList();
            // قيد Expense مربوط صراحة بمصروف خارج هذا المشروع لا
            // يدخل المطابقة أصلًا ولو تطابق تاريخه ومبلغه.
            var expenseEntries = _context.Transactions
                .Where(t => t.ClientId == project.ClientId
                            && t.Type == TransactionType.Expense
                            && (t.SiteProjectExpenseId == null
                                || matchableIds.Contains(
                                    t.SiteProjectExpenseId.Value)))
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .ToList();
            var remainingExpenses = officePaidSiteExpenses.ToList();

            // الربط الصريح أولًا: يقابل مصروفه بعينه ويستهلكه،
            // وبمبلغ القيد المسجل فعلًا على الحساب.
            foreach (var entry in expenseEntries
                         .Where(t => t.SiteProjectExpenseId.HasValue))
            {
                var expense = remainingExpenses.FirstOrDefault(
                    e => e.Id == entry.SiteProjectExpenseId!.Value);
                if (expense != null)
                    remainingExpenses.Remove(expense);
                total += entry.Amount;
            }

            // ثم المطابقة بالتاريخ والمبلغ باستهلاك واحد لواحد.
            var unlinkedEntries = expenseEntries
                .Where(t => !t.SiteProjectExpenseId.HasValue)
                .ToList();

            // مطابقة غامضة: لتاريخ ومبلغ واحد أعداد مصروفات
            // الموقع المتبقية وقيود Expense غير المربوطة غير
            // متساوية (وكلاهما موجود) — المقابل المؤكد العدد
            // وحده يُحتسب بالمطابقة أدناه، والفارق يُحذَّر منه
            // صراحة بدل صمت يوهم بمقابلة كاملة أو غياب كامل.
            var expenseGroups = remainingExpenses
                .GroupBy(e => (e.Date.Date, e.Amount))
                .ToDictionary(g => g.Key, g => g.Count());
            foreach (var entryGroup in unlinkedEntries
                         .GroupBy(t => (t.Date.Date, t.Amount)))
            {
                if (!expenseGroups.TryGetValue(
                        entryGroup.Key, out var expenseCount))
                    continue;
                var entryCount = entryGroup.Count();
                if (expenseCount == entryCount)
                    continue;
                warnings.Add(
                    $"تنبيه مطابقة غامضة: مصروفات موقع مدفوعة من " +
                    $"المكتب بتاريخ {entryGroup.Key.Date:yyyy-MM-dd} " +
                    $"وبمبلغ {entryGroup.Key.Amount:N2} ج.م عددها " +
                    $"{expenseCount}، وقيود Expense على حساب العميل " +
                    $"المطابقة لها بالتاريخ والمبلغ عددها {entryCount} " +
                    $"— حُسب المقابل المؤكد العدد فقط " +
                    $"({Math.Min(expenseCount, entryCount)}) في " +
                    "تكاليف هذا المشروع المسجلة على حساب العميل، " +
                    "واربط الباقي صراحة بالمصروف لرفع الغموض.");
            }
            foreach (var expense in remainingExpenses.ToList())
            {
                var entry = unlinkedEntries.FirstOrDefault(t =>
                    t.Date.Date == expense.Date.Date && t.Amount == expense.Amount);
                if (entry == null) continue;
                unlinkedEntries.Remove(entry);
                remainingExpenses.Remove(expense);
                total += entry.Amount;
            }

            // مصروف واحد قد يقابله أكثر من قيد على حساب العميل
            // بتاريخ مختلف (جواب التعدين 4,000 = 2,500+500+1,000).
            // لا نطابق إلا مجموعة جزئية وحيدة بمجموع المصروف تمامًا
            // من القيود المتبقية، فلا نخترع مقابلة غامضة.
            foreach (var expense in remainingExpenses.ToList())
            {
                var subset = UniqueSubsetSum(unlinkedEntries, expense.Amount);
                if (subset == null) continue;
                foreach (var entry in subset)
                    unlinkedEntries.Remove(entry);
                remainingExpenses.Remove(expense);
                total += expense.Amount;
            }
            return total;
        }

        /// <summary>
        /// مجموعة جزئية وحيدة من قيود موجبة مجموعها الهدف تمامًا،
        /// أو null عند الغياب/الغموض. بحث محدود العدد حتى لا
        /// يتحول تقرير كبير لبحث أسي.
        /// </summary>
        internal static List<Transaction>? UniqueSubsetSum(
            List<Transaction> entries, decimal target)
        {
            var candidates = entries.Where(t => t.Amount > 0m && t.Amount <= target)
                .Take(28).ToList();
            List<Transaction>? found = null;
            var current = new List<Transaction>();
            bool Search(int index, decimal sum)
            {
                if (sum == target && current.Count > 1)
                {
                    if (found != null) return true; // غامض
                    found = current.ToList();
                    return false;
                }
                if (index >= candidates.Count || sum >= target)
                    return false;
                current.Add(candidates[index]);
                if (Search(index + 1, sum + candidates[index].Amount))
                    return true;
                current.RemoveAt(current.Count - 1);
                return Search(index + 1, sum);
            }
            return Search(0, 0m) ? null : found;
        }

        /// <summary>
        /// أتعاب هذا المشروع المسجلة أصلًا على حساب العميل بمرايا
        /// SupervisionFeeAccrual، بلا ازدواج بين الفئات (المرآة
        /// الواحدة تُحسب مرة ولو انتمت لأكثر من فئة): مرايا
        /// فواتير داخلة في تكاليف المشروع أو مرتبطة بعقد
        /// المشروع، ومرايا مربوطة بمصروفات موقع هذا المشروع
        /// (SiteProjectExpenseId)، ومرآة تسوية مربوطة بعقد
        /// المشروع (SupervisionContractId)، ثم مرايا غير مربوطة
        /// للعميل نفسه بسقف باقي الأتعاب المستحقة — بيانات قديمة
        /// قبل الربط لا تُهمل فتُخصم أتعابها مرتين، ولا تتجاوز
        /// المستحق فتسرق مرايا مشروع آخر فوق الحاجة.
        /// </summary>
        private decimal ComputeFeesOnClientAccount(
            SiteProject project,
            List<int> includedInvoiceIds,
            List<int> projectExpenseIds,
            decimal accruedFees,
            List<string> warnings)
        {
            var linkedMirrors =
                new Dictionary<int, (decimal Amount,
                    int? ChangeOrderId, DateTime Date)>();
            void Collect(IQueryable<Transaction> query)
            {
                foreach (var mirror in query
                             .Select(t => new
                             {
                                 t.ID, t.Amount, t.ChangeOrderId,
                                 t.Date
                             })
                             .ToList())
                {
                    linkedMirrors[mirror.ID] =
                        (mirror.Amount, mirror.ChangeOrderId,
                         mirror.Date);
                }
            }

            var clientMirrors = _context.Transactions
                .Where(t => t.ClientId == project.ClientId
                            && t.Type == TransactionType.SupervisionFeeAccrual);
            if (includedInvoiceIds.Count > 0
                || project.SupervisionContractId.HasValue)
            {
                var contractId = project.SupervisionContractId;
                Collect(clientMirrors.Where(t =>
                    t.PurchaseInvoiceId.HasValue
                    && (includedInvoiceIds.Contains(t.PurchaseInvoiceId.Value)
                        || (contractId.HasValue
                            && _context.PurchaseInvoices.Any(pi =>
                                pi.ID == t.PurchaseInvoiceId.Value
                                && pi.SupervisionContractId
                                   == contractId.Value)))));
            }
            if (projectExpenseIds.Count > 0)
            {
                Collect(clientMirrors.Where(t =>
                    t.SiteProjectExpenseId.HasValue
                    && projectExpenseIds.Contains(
                        t.SiteProjectExpenseId.Value)));
            }
            if (project.SupervisionContractId.HasValue)
            {
                var contractId = project.SupervisionContractId.Value;
                Collect(clientMirrors.Where(t =>
                    t.SupervisionContractId == contractId));
            }
            // مرايا أتعاب أوامر تغيير هذا المشروع (بند 7)
            var projectChangeOrderIds = _context.ChangeOrders
                .Where(o => o.ProjectId == project.Id)
                .Select(o => o.Id).ToList();
            if (projectChangeOrderIds.Count > 0)
            {
                Collect(clientMirrors.Where(t =>
                    t.ChangeOrderId.HasValue
                    && projectChangeOrderIds.Contains(
                        t.ChangeOrderId.Value)));
            }
            // تأكيدا أتعاب أمر واحد من جهازين: مرآتان في
            // السجل والأولى زمنيًا تحكم الحساب وحدها (بند 7)
            var linkedTotal = linkedMirrors
                .GroupBy(kv => kv.Value.ChangeOrderId.HasValue
                    ? $"CO:{kv.Value.ChangeOrderId.Value}"
                    : $"M:{kv.Key}")
                .Select(g => g.OrderBy(kv => kv.Value.Date)
                    .First().Value.Amount)
                .Sum();

            var unlinkedTotal = clientMirrors
                .Where(t => t.PurchaseInvoiceId == null
                            && t.SiteProjectExpenseId == null
                            && t.SupervisionContractId == null
                            && t.ChangeOrderId == null)
                .Sum(t => (decimal?)t.Amount) ?? 0m;
            // الموجبة بسقف الباقي من المستحق؛ والسالبة (عكس
            // مسجل على الحساب) تُحتسب كما هي حتى لا يبقى أثرها
            // في رصيد الحساب بلا مقابلة في الأتعاب.
            var unlinkedApplied = unlinkedTotal > 0m
                ? Math.Min(unlinkedTotal,
                    Math.Max(0m, accruedFees - linkedTotal))
                : unlinkedTotal;
            if (unlinkedApplied != 0m)
            {
                warnings.Add(
                    $"تنبيه: أتعاب إشراف مسجلة على حساب العميل بمبلغ " +
                    $"{unlinkedApplied:N2} ج.م بلا رابط فاتورة أو " +
                    "مصروف موقع أو عقد — حُسبت ضمن أتعاب هذا " +
                    "المشروع المسجلة على حسابه" +
                    (unlinkedTotal > unlinkedApplied
                        ? $" بسقف باقي المستحق (إجمالي غير المربوط " +
                          $"{unlinkedTotal:N2} ج.م)"
                        : string.Empty) +
                    "؛ اربطها صراحة لرفع الغموض.");
            }
            return linkedTotal + unlinkedApplied;
        }

        private static void AddToBreakdown(
            List<(string Label, decimal Amount)> breakdown, string label, decimal amount)
        {
            var index = breakdown.FindIndex(x => x.Label == label);
            if (index >= 0)
                breakdown[index] = (label, breakdown[index].Amount + amount);
            else
                breakdown.Add((label, amount));
        }

        /// <summary>
        /// توزيع فاتورة شراء على المراحل في تفصيل التكاليف من
        /// تخصيصات استحقاقات أتعابها المسجلة (أساس كل مرحلة):
        /// الأساس الكامل يوزَّع كما هو، والأساس الجزئي يوزَّع
        /// وباقي الفاتورة «غير مرتبطة بمرحلة» بصراحة، والأساس
        /// الزائد عن قيمة الفاتورة (تخصيص قديم) يوزَّع بنفس
        /// نسب مراحله على قيمة الفاتورة. بلا تخصيص مسجل تبقى
        /// الفاتورة كلها «غير مرتبطة بمرحلة» — لا مرحلة مخترعة.
        /// مجموع ما يُضاف يساوي قيمة الفاتورة دائمًا.
        /// </summary>
        private static void AddInvoiceToStageBreakdown(
            List<(string Label, decimal Amount)> byStage,
            PurchaseInvoice invoice,
            Dictionary<int, List<(int StageId, decimal Basis)>> allocations,
            Dictionary<int, string> stageNames)
        {
            const string unlinked = "غير مرتبطة بمرحلة";
            if (!allocations.TryGetValue(invoice.ID, out var parts)
                || parts.Count == 0)
            {
                AddToBreakdown(byStage, unlinked, invoice.TotalAmount);
                return;
            }

            var basisTotal = parts.Sum(p => p.Basis);
            if (basisTotal <= 0m)
            {
                AddToBreakdown(byStage, unlinked, invoice.TotalAmount);
                return;
            }

            // أساس زائد عن الفاتورة: نفس نسب المراحل على قيمتها.
            var scale = basisTotal > invoice.TotalAmount
                ? invoice.TotalAmount / basisTotal : 1m;
            var allocated = 0m;
            foreach (var (stageId, basis) in parts)
            {
                var amount = basis * scale;
                allocated += amount;
                var label = stageNames.TryGetValue(stageId, out var name)
                    ? name : unlinked;
                AddToBreakdown(byStage, label, amount);
            }
            var remainder = invoice.TotalAmount - allocated;
            if (Math.Abs(remainder) > 0.005m)
                AddToBreakdown(byStage, unlinked, remainder);
        }

        /// <summary>
        /// حارس تساوي المجاميع قبل إصدار التقرير: مجموع تفصيل
        /// التكاليف بالفئة ومجموعه بالمرحلة يجب أن يساوي كلٌّ
        /// منهما إجمالي التكاليف المعروض (تكاليف المشروع + ما
        /// دفعه المكتب نيابةً عن العميل في هذا المشروع). عدم
        /// التساوي عيب عرض يوقف الإصدار برسالة عربية بسيطة بدل
        /// تقرير يصل العميل بأرقام متناقضة.
        /// </summary>
        internal static void ValidateCostBreakdownTotals(
            SiteReportProjectCosts costs)
        {
            var total = costs.ProjectCosts + costs.PassThroughPaidByOffice;
            var byCategory = costs.ByCategory.Sum(x => x.Amount);
            var byStage = costs.ByStage.Sum(x => x.Amount);
            if (Math.Abs(byCategory - total) > 0.01m
                || Math.Abs(byStage - total) > 0.01m)
            {
                throw new InvalidOperationException(
                    "تعذّر إصدار التقرير: مجموع تفصيل التكاليف " +
                    "لا يساوي إجمالي تكاليف المشروع. " +
                    "راجع تكاليف المشروع ثم حاول مرة أخرى.");
            }
        }

        /// <summary>
        /// نص نوع أتعاب النسبة ببنود ذات حركة فقط: بند افتراضي
        /// بلا مستحق ولا محصّل (فرش ومشتريات في مشروع هيكل
        /// خرساني مثلًا) لا يُعرض على المالك كأنه جزء من حسابه.
        /// </summary>
        internal static string PercentageKindText(
            IEnumerable<(string Name, decimal Percentage, decimal Accrued, decimal Collected)> items,
            decimal contractPercentage)
        {
            var relevant = items
                .Where(i => i.Accrued != 0m || i.Collected != 0m).ToList();
            return relevant.Count > 0
                ? "بنود أتعاب بنسب: " + string.Join("، ",
                    relevant.Select(i => $"{i.Name} {i.Percentage:0.####}%"))
                : $"نسبة مئوية ({contractPercentage:0.####}%)";
        }

        // كل أرقام الأتعاب من SupervisionFeeService (نفس مصدر ما قبل التوحيد).
        private SiteReportFees? LoadSupervisionFees(
            SiteProject project, List<SiteProjectStage> stages, out bool failed)
        {
            failed = false;
            if (!project.SupervisionContractId.HasValue)
                return null;
            try
            {
                var feeService = new SupervisionFeeService(_context);
                var summary = feeService.GetContractFeeSummaryAsync(project.SupervisionContractId.Value)
                    .GetAwaiter().GetResult();
                var contract = _context.ProfessionalSupervisionContracts
                    .FirstOrDefault(c => c.ID == project.SupervisionContractId.Value);

                var data = new SiteReportFees
                {
                    ContractNumber = contract?.ContractNumber ?? "غير محدد",
                    AccruedFees = summary.AccruedFees,
                    CollectedFees = summary.CollectedFees,
                    RemainingFees = summary.RemainingFees,
                    RecoverablePaid = summary.RecoverablePaid,
                    RecoverableCollected = summary.RecoverableCollected,
                    RecoverableRemaining = summary.RecoverableRemaining,
                    SharedContract = _context.SiteProjects.Count(sp =>
                        sp.SupervisionContractId == project.SupervisionContractId) > 1,
                    HasRecoverable = summary.Kind == SupervisionContractKind.Service
                                     || summary.RecoverablePaid != 0m
                                     || summary.RecoverableCollected != 0m,
                    KindText = summary.Kind switch
                    {
                        SupervisionContractKind.Percentage => PercentageKindText(
                            summary.Items.Select(i => (i.Name, i.Percentage,
                                i.AccruedFees, i.CollectedFees)),
                            contract?.FeesPercentage ?? 0m),
                        SupervisionContractKind.FixedAmount => "مبلغ ثابت",
                        SupervisionContractKind.Service => "عقد خدمة",
                        _ => contract?.FeesType ?? "غير محدد"
                    }
                };

                foreach (var stage in stages)
                {
                    if (summary.AccruedPerStage.TryGetValue(stage.Id, out var accrued) && accrued != 0m)
                        data.StageRows.Add((stage.StageName, accrued));
                }
                foreach (var item in summary.Items)
                {
                    data.ItemRows.Add((item.Name, item.Percentage,
                        item.AccruedFees, item.CollectedFees, item.RemainingFees));
                }
                return data;
            }
            catch
            {
                failed = true; // يُصرَّح به في المستند بدل قسم غائب صامت
                return null;
            }
        }
    }
}

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    using System.Globalization;
    using DocumentFormat.OpenXml;
    using DocumentFormat.OpenXml.Packaging;
    using DocumentFormat.OpenXml.Wordprocessing;
    using A = DocumentFormat.OpenXml.Drawing;
    using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
    using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

    /// <summary>
    /// كاتب Word (docx) لمستند التقرير نفسه: جداول حقيقية وصور مضمّنة وRTL،
    /// بمكتبة DocumentFormat.OpenXml المجانية (MIT) الموجودة أصلًا في المشروع.
    /// لم يُستخدم OpenXmlWordService هنا لأن واجهته فقرات فقط ومسار ملف لا
    /// Stream — فلا جداول ولا تسجيل في ExportService؛ هذا الكاتب يتبع عقد
    /// IReportWriter فيُسجَّل في ExportService لتقرير العميل.
    /// </summary>
    public sealed class SiteWordReportWriter : IReportWriter
    {
        public ExportFormat Format => ExportFormat.Word;
        public string Extension => "docx";
        public string DialogFilter => "مستند Word (*.docx)|*.docx";
        public string DisplayName => "Word";

        private const string FontName = "Tahoma";
        private uint _nextDrawingId = 1;

        public void Write(ReportDocument document, Stream stream)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.ThrowIfInvalid();

            // OpenXml يشترط مجرى قابلًا للقراءة، وExportService يمرر مجرى
            // كتابة فقط — نبني في ذاكرة ثم ننسخ حتى يعمل أي مجرى إخراج.
            using var buffer = new MemoryStream();
            using (var word = WordprocessingDocument.Create(buffer, WordprocessingDocumentType.Document))
            {
                WriteDocument(word, document);
            }
            buffer.Position = 0;
            buffer.CopyTo(stream);
        }

        private void WriteDocument(WordprocessingDocument word, ReportDocument document)
        {
            var mainPart = word.AddMainDocumentPart();
            var body = new Body();
            mainPart.Document = new Document(body);

            WriteHeader(body, document.Header);
            foreach (var section in document.Sections)
                WriteSection(body, mainPart, section, level: 1);

            if (!string.IsNullOrWhiteSpace(document.FooterText))
                body.AppendChild(Paragraph(document.FooterText, size: 9, centered: true, muted: true));

            // A4 بهوامش 2سم واتجاه RTL للمستند كله (نفس إعداد OpenXmlWordService).
            body.AppendChild(new SectionProperties(
                new PageSize { Width = 11906, Height = 16838 },
                new PageMargin
                {
                    Top = 1134,
                    Bottom = 1134,
                    Left = 1134,
                    Right = 1134,
                    Header = 567,
                    Footer = 567,
                    Gutter = 0
                },
                new BiDi()));

            mainPart.Document.Save();
        }

        private static void WriteHeader(Body body, ReportHeader header)
        {
            if (!string.IsNullOrWhiteSpace(header.OfficeName))
                body.AppendChild(Paragraph(header.OfficeName, size: 15, bold: true));
            // سطر التواصل والفترة كما في باقي الصيغ إن توفرا؛
            // حارس التكرار لأن باني تقرير الموقع يضع سطر عنوان/
            // هاتف المكتب داخل AppliedFilters أصلًا.
            if (header.OfficeContactLine != null
                && !header.AppliedFilters.Contains(header.OfficeContactLine))
                body.AppendChild(Paragraph(header.OfficeContactLine, size: 10.5, muted: true));
            body.AppendChild(Paragraph(header.Title, size: 14, bold: true));
            if (!string.IsNullOrWhiteSpace(header.EntityName))
            {
                var entity = string.IsNullOrWhiteSpace(header.EntityCode)
                    ? header.EntityName
                    : $"{header.EntityName} ({header.EntityCode})";
                body.AppendChild(Paragraph($"المشروع: {entity}", size: 11.5));
            }
            if (!string.IsNullOrWhiteSpace(header.PeriodText)
                && !header.AppliedFilters.Contains("الفترة: " + header.PeriodText))
                body.AppendChild(Paragraph($"الفترة: {header.PeriodText}", size: 10.5, muted: true));
            body.AppendChild(Paragraph(
                $"تاريخ الإصدار: {header.IssuedAt.ToString(ReportTheme.DateTimeFormat, CultureInfo.InvariantCulture)}",
                size: 10.5, muted: true));
            foreach (var filter in header.AppliedFilters.Where(f => !string.IsNullOrWhiteSpace(f)))
                body.AppendChild(Paragraph(filter, size: 10, muted: true));
            body.AppendChild(Paragraph(string.Empty, size: 6));
        }

        private void WriteSection(Body body, MainDocumentPart mainPart, ReportSection section, int level)
        {
            if (section.PageBreakBefore)
            {
                var breakParagraph = new Paragraph();
                breakParagraph.AppendChild(new Run(new Break { Type = BreakValues.Page }));
                body.AppendChild(breakParagraph);
            }
            switch (section)
            {
                case SummarySection summary:
                    body.AppendChild(Heading(summary.Title, level));
                    body.AppendChild(BuildTable(
                        new[] { "البند", "القيمة" },
                        summary.Metrics.Select(m => new[]
                        {
                            m.Label,
                            m.Value.FormatForDisplay()
                        }).ToList(),
                        boldRows: summary.Metrics
                            .Select(m => m.Emphasis == SummaryEmphasis.Total).ToList()));
                    break;

                case TableSection table:
                    body.AppendChild(Heading(table.Title, level));
                    if (table.Rows.Count == 0)
                    {
                        body.AppendChild(Paragraph(table.EmptyText, size: 11, centered: true, muted: true));
                        break;
                    }
                    var rows = new List<string[]>();
                    var bold = new List<bool>();
                    foreach (var row in table.Rows)
                    {
                        if (row.Kind == ReportRowKind.Note)
                        {
                            rows.Add(new[] { row.Cells.FirstOrDefault()?.FormatForDisplay() ?? string.Empty });
                            bold.Add(false);
                            continue;
                        }
                        var cells = new string[table.Columns.Count];
                        for (var c = 0; c < table.Columns.Count; c++)
                        {
                            var column = table.Columns[c];
                            var value = c < row.Cells.Count ? row.Cells[c] : ReportValue.Empty;
                            cells[c] = value.Kind == ReportValueKind.Empty
                                       && column.IsSummable
                                       && row.Kind is ReportRowKind.Total or ReportRowKind.Subtotal
                                ? FormatSum(column, table.SumDataRows(c))
                                : value.FormatForDisplay();
                        }
                        rows.Add(cells);
                        bold.Add(row.Kind == ReportRowKind.Subtotal);
                    }
                    body.AppendChild(BuildTable(
                        table.Columns.Select(c => c.DisplayTitle).ToArray(), rows, bold));
                    break;

                case TextSection text:
                    body.AppendChild(Heading(text.Title, level));
                    foreach (var paragraph in text.Paragraphs)
                        body.AppendChild(Paragraph(paragraph, size: 11));
                    break;

                case SignatureSection signature:
                    body.AppendChild(BuildSignatureTable(signature));
                    break;

                case ImageSection image:
                    // عنوان Word كان 12، فيصغر درجتين إلى 10
                    // (قيمة PDF الأساسية 9 بعد أن كانت 11).
                    body.AppendChild(Heading(image.Title, level, image.KeepWithNext,
                        image.TitleFontSizePt.HasValue
                            ? image.TitleFontSizePt.Value + 1 : null));
                    if (image.HasImage && TryAppendImage(body, mainPart, image.PngBytes!,
                            image.MaxHeightPt))
                    {
                        if (!string.IsNullOrWhiteSpace(image.Caption))
                            body.AppendChild(Paragraph(image.Caption!, size: 9, centered: true, muted: true));
                    }
                    else
                    {
                        body.AppendChild(Paragraph(image.EmptyText, size: 11, centered: true, muted: true));
                    }
                    break;

                case GroupSection group when group.Columns > 1
                    && group.Children.All(c => c is ImageSection):
                    body.AppendChild(Heading(group.Title, level, group.KeepWithNext));
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        body.AppendChild(Paragraph(group.Subtitle!, size: 11, muted: true,
                            keepNext: group.KeepWithNext));
                    body.AppendChild(BuildPhotoGridTable(mainPart, group));
                    break;

                case GroupSection group:
                    body.AppendChild(Heading(group.Title, level, group.KeepWithNext));
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        body.AppendChild(Paragraph(group.Subtitle!, size: 11, muted: true,
                            keepNext: group.KeepWithNext));
                    foreach (var child in group.Children)
                        WriteSection(body, mainPart, child, level + 1);
                    break;
            }
        }

        private static string FormatSum(ReportColumn column, decimal sum) => column.Kind switch
        {
            ReportValueKind.Money => ReportValue.FromMoney(sum).FormatForDisplay(),
            ReportValueKind.Percent => ReportValue.FromPercent(sum).FormatForDisplay(),
            ReportValueKind.Quantity => ReportValue.FromQuantity(sum).FormatForDisplay(),
            _ => ReportValue.FromNumber(sum).FormatForDisplay()
        };

        private static Paragraph Heading(string text, int level, bool keepNext = false,
            double? size = null)
            => Paragraph(text, size: size ?? (level <= 1 ? 14 : 12), bold: true,
                keepNext: keepNext);

        private static Paragraph Paragraph(
            string text, double size, bool bold = false, bool centered = false, bool muted = false,
            string? colorHex = null, bool keepNext = false)
        {
            var runProperties = new RunProperties(
                new RunFonts
                {
                    Ascii = FontName,
                    HighAnsi = FontName,
                    ComplexScript = FontName,
                    EastAsia = FontName
                });
            if (bold)
            {
                runProperties.AppendChild(new Bold());
                runProperties.AppendChild(new BoldComplexScript());
            }
            if (muted)
                runProperties.AppendChild(new Color { Val = ReportTheme.MutedTextHex.TrimStart('#') });
            else if (colorHex != null)
                runProperties.AppendChild(new Color { Val = colorHex });
            var halfPoints = Math.Max(1, (int)Math.Round(size * 2))
                .ToString(CultureInfo.InvariantCulture);
            runProperties.AppendChild(new FontSize { Val = halfPoints });
            runProperties.AppendChild(new FontSizeComplexScript { Val = halfPoints });
            runProperties.AppendChild(new RightToLeftText());
            runProperties.AppendChild(new ComplexScript());

            var paragraph = new Paragraph();
            var markProperties = new ParagraphMarkRunProperties();
            foreach (var child in runProperties.ChildElements)
                markProperties.AppendChild(child.CloneNode(true));
            var paragraphProperties = new ParagraphProperties();
            // عنوان لا يتيتم أسفل صفحة وصورته في التالية
            if (keepNext)
                paragraphProperties.AppendChild(new KeepNext());
            paragraphProperties.Append(
                new BiDi(),
                new SpacingBetweenLines { After = "100" },
                // Start لا Right: مع w:bidi تنعكس Right في بعض
                // العارضات فتبدأ العربية من الشمال (تحقق بصري 2026-12-13).
                new Justification
                {
                    Val = centered ? JustificationValues.Center : JustificationValues.Start
                },
                markProperties);
            paragraph.AppendChild(paragraphProperties);

            var run = new Run(runProperties);
            var normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    run.AppendChild(new Break());
                if (lines[i].Length > 0)
                    run.AppendChild(new Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
            }
            paragraph.AppendChild(run);
            return paragraph;
        }

        private static Table BuildTable(
            IReadOnlyList<string> headers, IReadOnlyList<string[]> rows, IReadOnlyList<bool>? boldRows)
        {
            var table = new Table();
            table.AppendChild(new TableProperties(
                new BiDiVisual(),
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new RightBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" })));

            var headerRow = new TableRow();
            // رأس الجدول يتكرر أعلى كل صفحة يمتد إليها الجدول
            // (w:tblHeader) كما في PDF/HTML، لا يظهر مرة واحدة.
            headerRow.AppendChild(new TableRowProperties(new TableHeader()));
            foreach (var header in headers)
                headerRow.AppendChild(Cell(header, bold: true, white: true, fill: "2C3E50", centered: true));
            table.AppendChild(headerRow);

            for (var r = 0; r < rows.Count; r++)
            {
                var row = new TableRow();
                var bold = boldRows != null && r < boldRows.Count && boldRows[r];
                if (rows[r].Length == 1 && headers.Count > 1)
                {
                    // صف ملاحظة يمتد على عرض الجدول.
                    var cell = Cell(rows[r][0], bold: false, white: false, fill: null, centered: false);
                    cell.GetFirstChild<TableCellProperties>()!
                        .AppendChild(new GridSpan { Val = headers.Count });
                    row.AppendChild(cell);
                }
                else
                {
                    foreach (var value in rows[r])
                        row.AppendChild(Cell(value, bold, white: false, fill: null, centered: false));
                }
                table.AppendChild(row);
            }

            return table;
        }

        private static TableCell Cell(string text, bool bold, bool white, string? fill, bool centered)
        {
            var properties = new TableCellProperties();
            if (fill != null)
                properties.AppendChild(new Shading
                {
                    Val = ShadingPatternValues.Clear,
                    Color = "auto",
                    Fill = fill
                });

            var paragraph = Paragraph(text ?? string.Empty, size: 10.5, bold: bold, centered: centered,
                colorHex: white ? "FFFFFF" : null);
            return new TableCell(properties, paragraph);
        }

        /// <summary>مكانا توقيع وختم فارغان بإطار في Word.</summary>
        private static Table BuildSignatureTable(SignatureSection signature)
        {
            var table = new Table();
            table.AppendChild(new TableProperties(
                new BiDiVisual(),
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new RightBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" })));
            var row = new TableRow();
            foreach (var label in new[] { signature.SignatureLabel, signature.StampLabel })
            {
                var cell = new TableCell();
                cell.AppendChild(Paragraph(label, size: 11, bold: true));
                cell.AppendChild(Paragraph("\u00A0", size: 28));
                row.AppendChild(cell);
            }
            table.AppendChild(row);
            return table;
        }

        /// <summary>جدول صور بعمودين في Word على قدر PDF.</summary>
        private Table BuildPhotoGridTable(MainDocumentPart mainPart, GroupSection group)
        {
            var columns = Math.Clamp(group.Columns, 1, 3);
            var table = new Table();
            table.AppendChild(new TableProperties(
                new BiDiVisual(),
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Nil },
                    new LeftBorder { Val = BorderValues.Nil },
                    new BottomBorder { Val = BorderValues.Nil },
                    new RightBorder { Val = BorderValues.Nil },
                    new InsideHorizontalBorder { Val = BorderValues.Nil },
                    new InsideVerticalBorder { Val = BorderValues.Nil })));
            var images = group.Children.OfType<ImageSection>().ToList();
            for (var start = 0; start < images.Count; start += columns)
            {
                var row = new TableRow();
                foreach (var image in images.Skip(start).Take(columns))
                {
                    var cell = new TableCell();
                    cell.AppendChild(Paragraph(image.Title, size: 10, bold: true,
                        centered: true, keepNext: true));
                    if (!image.HasImage || !TryAppendImage(cell, mainPart,
                            image.PngBytes!, image.MaxHeightPt,
                            maxWidthCm: 15.5 / columns))
                        cell.AppendChild(Paragraph(image.EmptyText, size: 10,
                            centered: true, muted: true));
                    row.AppendChild(cell);
                }
                while (row.ChildElements.OfType<TableCell>().Count() < columns)
                    row.AppendChild(new TableCell(Paragraph(string.Empty, size: 10)));
                table.AppendChild(row);
            }
            return table;
        }

        // ----- تضمين الصور -----

        private bool TryAppendImage(OpenXmlCompositeElement body,
            MainDocumentPart mainPart, byte[] bytes,
            double? maxHeightPt = null, double maxWidthCm = 15.5)
        {
            var partType = DetectImagePartType(bytes);
            if (partType == null)
                return false;
            try
            {
                var imagePart = mainPart.AddImagePart(partType.Value);
                using (var imageStream = new MemoryStream(bytes))
                    imagePart.FeedData(imageStream);
                var relationshipId = mainPart.GetIdOfPart(imagePart);

                var (widthPx, heightPx) = ReadImageSize(bytes);
                // عرض أقصى 15.5سم وارتفاع أقصى 20سم مع حفظ النسبة (EMU: 360000/سم).
                long maxWidthEmu = (long)(maxWidthCm * 360000);
                // ارتفاع الصورة المضبوط بالنقطة (EMU: 12700/نقطة)
                long maxHeightEmu = maxHeightPt.HasValue
                    ? (long)(maxHeightPt.Value * 12700)
                    : 7200000;
                long widthEmu = maxWidthEmu;
                long heightEmu = widthPx > 0 && heightPx > 0
                    ? (long)(maxWidthEmu * (double)heightPx / widthPx)
                    : maxWidthEmu * 3 / 4;
                if (heightEmu > maxHeightEmu)
                {
                    widthEmu = (long)(widthEmu * (double)maxHeightEmu / heightEmu);
                    heightEmu = maxHeightEmu;
                }

                var element = new Drawing(
                    new DW.Inline(
                        new DW.Extent { Cx = widthEmu, Cy = heightEmu },
                        new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
                        new DW.DocProperties { Id = _nextDrawingId++, Name = "SitePhoto" },
                        new DW.NonVisualGraphicFrameDrawingProperties(
                            new A.GraphicFrameLocks { NoChangeAspect = true }),
                        new A.Graphic(
                            new A.GraphicData(
                                new PIC.Picture(
                                    new PIC.NonVisualPictureProperties(
                                        new PIC.NonVisualDrawingProperties { Id = 0, Name = "SitePhoto" },
                                        new PIC.NonVisualPictureDrawingProperties()),
                                    new PIC.BlipFill(
                                        new A.Blip { Embed = relationshipId },
                                        new A.Stretch(new A.FillRectangle())),
                                    new PIC.ShapeProperties(
                                        new A.Transform2D(
                                            new A.Offset { X = 0, Y = 0 },
                                            new A.Extents { Cx = widthEmu, Cy = heightEmu }),
                                        new A.PresetGeometry(new A.AdjustValueList())
                                            { Preset = A.ShapeTypeValues.Rectangle })))
                            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
                    {
                        DistanceFromTop = 0,
                        DistanceFromBottom = 0,
                        DistanceFromLeft = 0,
                        DistanceFromRight = 0
                    });

                var paragraph = new Paragraph();
                paragraph.AppendChild(new ParagraphProperties(
                    new Justification { Val = JustificationValues.Center }));
                paragraph.AppendChild(new Run(element));
                body.AppendChild(paragraph);
                return true;
            }
            catch
            {
                return false; // صورة تالفة: يظهر تصريح «غير متوفرة» بدل انهيار التقرير
            }
        }

        private static PartTypeInfo? DetectImagePartType(byte[] bytes)
        {
            if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return ImagePartType.Png;
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                return ImagePartType.Jpeg;
            if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
                return ImagePartType.Gif;
            if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
                return ImagePartType.Bmp;
            return null;
        }

        /// <summary>أبعاد الصورة من ترويستها (PNG/JPEG/GIF/BMP) بلا مكتبة صور.</summary>
        private static (int Width, int Height) ReadImageSize(byte[] bytes)
        {
            try
            {
                // PNG: IHDR عند الإزاحة 16 (عرض/ارتفاع big-endian).
                if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 0x50)
                {
                    return (ReadBigEndian32(bytes, 16), ReadBigEndian32(bytes, 20));
                }
                // GIF: little-endian عند 6/8.
                if (bytes.Length >= 10 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I')
                {
                    return (bytes[6] | (bytes[7] << 8), bytes[8] | (bytes[9] << 8));
                }
                // BMP: little-endian عند 18/22.
                if (bytes.Length >= 26 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
                {
                    return (ReadLittleEndian32(bytes, 18), Math.Abs(ReadLittleEndian32(bytes, 22)));
                }
                // JPEG: مسح علامات SOF0/SOF2.
                if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                {
                    var i = 2;
                    while (i + 9 < bytes.Length)
                    {
                        if (bytes[i] != 0xFF) { i++; continue; }
                        var marker = bytes[i + 1];
                        if (marker is 0xC0 or 0xC1 or 0xC2)
                        {
                            var height = (bytes[i + 5] << 8) | bytes[i + 6];
                            var width = (bytes[i + 7] << 8) | bytes[i + 8];
                            return (width, height);
                        }
                        if (marker == 0xD9 || marker == 0xDA)
                            break;
                        var segmentLength = (bytes[i + 2] << 8) | bytes[i + 3];
                        if (segmentLength < 2)
                            break;
                        i += 2 + segmentLength;
                    }
                }
            }
            catch
            {
                // أبعاد مجهولة: نسبة افتراضية في المستدعي.
            }
            return (0, 0);
        }

        private static int ReadBigEndian32(byte[] bytes, int offset)
            => (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];

        private static int ReadLittleEndian32(byte[] bytes, int offset)
            => bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);
    }
}
