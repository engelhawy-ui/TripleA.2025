// النواة: ثوابت الروابط والأنواع الداخلية.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// محرك الدمج الثلاثي على مستوى الحقل:
    ///
    ///   merged = three_way_merge(base, local, cloud)
    ///
    /// المخطط موحَّد من النسخ الثلاث معاً وبالاسم لا الموضع: جدول أو عمود جديد في أي
    /// نسخة (ترقية برنامج على جهاز دون الآخر) يدخل الناتج ولا يضيع، والصفوف تُقرأ
    /// بأسماء الأعمدة صراحة — لا SELECT * موضعي يزيح القيم عند اختلاف ترتيب الأعمدة
    /// أو عددها. جدول غائب في نسخة لا يُعد حذفاً لبياناته (قد تكون نسخة أقدم/مستعادة):
    /// يُعامل ذلك الجانب كغير معدِّل للجدول ويُسجَّل تحذير، فلا يسقط جدول ببياناته صمتاً.
    ///
    /// لكل جدول تُطابَق الصفوف بالمفتاح الأساسي عبر النسخ الثلاث وتُدمج خلية خلية:
    ///   * حقل تغيّر في جانب واحد فقط            ← قيمة ذلك الجانب
    ///   * حقل تغيّر في الجانبين للقيمة نفسها     ← تلك القيمة (إلا رابطاً أُعيد ترقيم
    ///     هدفه: القيمة نفسها تعني صفين مختلفين عند الجانبين ← تعارض مسجل)
    ///   * حقل تغيّر في الجانبين لقيمتين مختلفتين ← تعارض حقيقي: لا تخمين؛ تبقى قيمة
    ///     الأصل في الناتج ويُسجَّل التعارض في جدول _MergeConflicts
    ///   * صف أُضيف في جانب واحد                 ← يدخل كما هو
    ///   * صف أُضيف في الجانبين بنفس المعرف الجديد (تصادم، مفتاح INTEGER) ← المحلي
    ///     يحتفظ بالمعرف، والسحابي يُعاد ترقيمه وتُصلَّح كل الروابط التي تشير إليه:
    ///     المفاتيح الخارجية المعلنة، والروابط بلا مفتاح أجنبي المسجلة في
    ///     <see cref="SoftLinks"/>/<see cref="ConditionalSoftLinks"/> (مهام مرتبطة
    ///     بعميل/مشروع، معاملة عميل مرتبطة بعقد ترخيص، مرايا الخزينة، مصدر
    ///     الاستحقاق، إشعارات مرتبطة بكيان…)، وأي عمود ‎*Id يطابق اسمه جدولاً
    ///     قائماً بالاصطلاح. رابط لا يمكن تحديد هدفه بأمان وقيمته أُعيد ترقيمها في
    ///     جدول ما ← يُرفض الدمج كله برسالة عربية صريحة بدل توجيهه لصف آخر بصمت.
    ///   * صفان بمعرفين مختلفين تصادما على مفتاح طبيعي فريد
    ///     (كود/رقم/مفتاح عدم تكرار أُنشئ على الجهازين) ← لا
    ///     رفض للمزامنة كلها: المتماثل المحتوى يُدمج صفًا
    ///     واحدًا وتتبعه روابطه، وتعديلٌ صدم إضافةً يرجع
    ///     لقيمة الأصل بتعارض مسجل فيبقى الصفان، وإضافة-إضافة
    ///     مختلفة المحتوى يبقى منها المحلي ويُحفظ السحابي
    ///     كاملًا في تعارض __ROW__ وتُعاد روابطه للباقي،
    ///     وعدّاد تسلسل ترقيم يأخذ الأكبر فلا يُعاد رقم صدر.
    ///   * صف حُذف في جانب ولم يُمس في الآخر     ← يُحذف
    ///   * صف حُذف في جانب وعُدّل في الآخر       ← تعارض (حذف-مقابل-تعديل): يبقى الصف
    ///     بقيم الأصل ويُسجَّل بلقطات كاملة للصف
    /// جداول بلا مفتاح أساسي تُدمج بعدّ الصفوف المتماثلة (multiset)، وجداول بمفتاح
    /// نصي/مركب تُدمج بالمفتاح دون إعادة ترقيم (إضافة-إضافة مختلفة = تعارض مسجل).
    ///
    /// جداول داخلية خاصة: _SyncMeta (هوية السلالة والجيل) و__EFMigrationsHistory
    /// تُدمج باتحاد الصفوف حتى لا تضيع هوية أو سجل ترقية من أي نسخة، و_MergeConflicts
    /// يُكتب من جديد بتعارضات هذه الجولة، و__EFMigrationsLock يُنسخ كما هو.
    /// أفعال المفاتيح الخارجية (ON DELETE / ON UPDATE) تُدمج ثلاثياً كالبيانات:
    /// جانب واحد غيّرها بترحيل (CASCADE ← RESTRICT مثلاً) يُعتمد تغييره ويُعاد
    /// إنشاء الجدول به ولو لم تتغير الأعمدة، وجانبان غيّراها لقيمتين مختلفتين
    /// يُعتمد الأكثر تقييداً مع تحذير صريح، فلا يسقط RESTRICT ولا ينكسر
    /// CASCADE مقصود في قيد آخر.
    /// أعمدة الطوابع الكتابية تُستبعد من المقارنة لأن البرنامج يحدّثها مع كل كتابة
    /// فتصنع تعارضات وهمية: LastModifiedDate، UpdatedAt، LastUpdated، LastUpdatedAt،
    /// UpdatedAtUtc. (طوابع الإنشاء CreatedDate / CreatedAt تُقارن عادياً.)
    ///
    /// كل الاتصالات Pooling=False حتى لا تبقى مقابض ملفات مفتوحة بعد الإغلاق.
    /// </summary>
    public sealed partial class ThreeWayMergeService
    {
        private static readonly HashSet<string> StampColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LastModifiedDate", "UpdatedAt", "LastUpdated", "LastUpdatedAt", "UpdatedAtUtc"
        };

        public const string ConflictsTableName = "_MergeConflicts";
        public const string RowConflictFieldName = "__ROW__";
        public const string DeletedMarker = "DELETED";

        private const string SyncMetaTable = "_SyncMeta";
        public const string AuditEntriesTable = "AuditEntries";
        // جداول إلحاقية بمفتاح GUID تُدمج اتحادًا كسجل التدقيق
        // (بند 10 قيد سند الثالث، وبند 7 بمراجعته القبلية):
        // أحداث بند التسليم وتقاريره ومسح توقيعه، وأحداث أمر
        // التغيير بمستندها المجمّد ودليل توقيعها — لا دمج حقول
        // ولا حذف ولا تعديل صف بنفس GUID يمر صامتًا، والحالة
        // تُشتق من الأحداث واعتمادان متزامنان تعارض ظاهر.
        public static readonly HashSet<string> AppendOnlyGuidTables =
            new(StringComparer.OrdinalIgnoreCase)
            {
                AuditEntriesTable, "SiteNoteEvents",
                "SnagReports", "SnagReportSignatures",
                "ChangeOrderEvents",
                // بندا 11 و13: أحداث سجل المستندات وطلبات
                // عروض الموردين إلحاقية كذلك — اعتمادان
                // متزامنان يبقيان ظاهرين لا يُحسمان صامتًا
                "DocumentExpiryEvents", "SupplierQuoteEvents",
                // مستخلصات BOQ (بند 8): أحداث المستخلص وسجل
                // الاحتجاز إلحاقية GUID — اعتمادان/إفراجان
                // متزامنان يبقيان ظاهرين لا يُحسمان صامتًا
                "CertificateEvents", "RetentionEvents",
                "CertificatePaymentAllocations",
                // بوابة خطة 4 (76/77): سجل تدقيق API إلحاقي
                // بمفتاح نصي وسلسلة بصمات — اتحاد بالمعرف،
                // وتعديل سطر بنفس المعرف رفض صريح.
                "Plan4PortalAuditEntries"
            };
        /// <summary>
        /// جداول خطة 4 الـ83 (Migrations
        /// 20261228010000_AddPlan4Persistence و28020000
        /// تحصيل/ميزانية/إقفال و28030000 أشخاص/صناديق/
        /// خطط رسوم و28040000 أصول/جسر أتعاب و28130000
        /// بوابة 76/77 و28150000 تسلسلات ترقيم) كما هي
        /// في AppDbContext. الدمج والنسخ
        /// الاحتياطي عامّان على
        /// مستوى المخطط فيشملانها بلا قائمة، وهذا السجل
        /// حارس تصنيف: اختبار يقارنه بجداول النموذج الفعلية،
        /// فجدول Plan4 جديد لا يدخل صامتًا قبل تصنيف روابطه
        /// (FK/رابط ناعم/معرّف نطاق) وطبيعته الإلحاقية.
        /// </summary>
        public static readonly string[] Plan4Tables =
        {
            // GL (4)
            "Plan4GlAccounts", "Plan4GlJournalEntries",
            "Plan4GlJournalLines", "Plan4GlPeriods",
            // العمليات: CRM وETA وHR وضبط موقع ومالية (28)
            "Plan4CrmOpportunities", "Plan4CrmFollowUps",
            "Plan4CrmOpportunityStageChanges", "Plan4CrmOffers",
            "Plan4CrmOfferLines", "Plan4EtaDocuments",
            "Plan4EtaDocumentTransitions",
            "Plan4EtaSubmissionReceipts", "Plan4HrPayrollRuns",
            "Plan4HrPayslips", "Plan4HrPayslipLines",
            "Plan4HrWorkCalendars", "Plan4HrHolidays",
            "Plan4HrLeavePolicies", "Plan4HrLeaveRequests",
            "Plan4HrTimesheetEntries", "Plan4HrEngineerCapacities",
            "Plan4SiteControlItems", "Plan4SiteControlEvidence",
            "Plan4SiteControlHistory", "Plan4SiteEscalationOutbox",
            "Plan4FinanceCommitments",
            "Plan4FinanceCommitmentMovements",
            "Plan4FinanceOpenItems",
            "Plan4FinanceOpenItemAllocations",
            "Plan4FinanceRetentions",
            "Plan4FinanceRetentionMovements",
            "Plan4FinanceRetentionTranches",
            // اتحاد الملاك: صناديق وحوكمة وصيانة (42)
            "Plan4OwnersAssociations", "Plan4OwnersUnits",
            "Plan4OwnersFunds", "Plan4OwnersClaims",
            "Plan4OwnersReceipts", "Plan4OwnersReceiptAllocations",
            "Plan4OwnersFundExpenses", "Plan4OwnersFundTransfers",
            "Plan4OwnersAdvanceRefunds",
            "Plan4OwnersAdvanceRefundSources",
            "Plan4OwnersQuorumRules", "Plan4OwnersMeetings",
            "Plan4OwnersMeetingAgendaItems",
            "Plan4OwnersProxyGrants",
            "Plan4OwnersMeetingAttendances",
            "Plan4OwnersResolutions", "Plan4OwnersResolutionBallots",
            "Plan4OwnersMaintenancePlans",
            "Plan4OwnersMaintenanceChecklistItems",
            "Plan4OwnersMaintenanceCompletions",
            "Plan4OwnersMaintenanceCompletionItems",
            "Plan4OwnersWorkOrders",
            // تحصيل وميزانية وموردون وبنك وإقفال (57/58)
            "Plan4OwnersCollectionPolicies",
            "Plan4OwnersInstallmentPlans",
            "Plan4OwnersBudgets", "Plan4OwnersBudgetLines",
            "Plan4OwnersVendors",
            "Plan4OwnersVendorContracts",
            "Plan4OwnersVendorInvoices",
            "Plan4OwnersBankAccounts",
            "Plan4OwnersBankStatementLines",
            "Plan4OwnersPeriodCloses",
            // أشخاص وملكية وصناديق بحسابات وخطط رسوم
            // (54/55/56)
            "Plan4OwnersPeople",
            "Plan4OwnersUnitOwnerships",
            "Plan4OwnersFundOpeningRecords",
            "Plan4OwnersFundAccountLinks",
            "Plan4OwnersFeePlans",
            "Plan4OwnersFeePlanVersions",
            "Plan4OwnersFeePlanComponents",
            "Plan4OwnersFeeCorrectionNotices",
            // أصول مشتركة وجسر أتعاب إدارة (59/60)
            "Plan4OwnersAssets",
            "Plan4OwnersManagementFeeBridges",
            // بوابة عميل/مالك/اتحاد (76/77، Migration
            // 28130000) مصنفة هنا وفي الروابط الآمنة
            // والإلحاقية
            "Plan4PortalGrants",
            "Plan4PortalClientRequests",
            "Plan4PortalPaymentNotifications",
            "Plan4PortalMaintenanceRequests",
            "Plan4PortalDocuments",
            "Plan4PortalAnnouncements",
            "Plan4PortalIdempotencyRecords",
            "Plan4PortalAuditEntries",
            // تسلسلات الترقيم التجاري (46، Migration
            // 28150000): مفتاح طبيعي فريد (شركة × نطاق ×
            // سنة) وعدّاد NextValue لا يرجع أبدًا عند الدمج
            "Plan4NumberSequences"
        };

        /// <summary>
        /// جداول Plan4 إلحاقية بمفتاح INTEGER (تاريخ مالي/
        /// سجل انتقالات يُضاف ولا يُعدَّل ولا يُحذف): صف الأصل
        /// لا يسقط بحذف جانب ولا يتغير بتعديل جانب — يبقى
        /// بقيم الأصل مع تعارض مسجل — وإضافة-إضافة بنفس
        /// المعرف تُعاد ترقيم السحابية وتُصلَّح روابطها كالعادة،
        /// فلا فقد ولا ازدواج ولا رفض لمجرد تصادم معرفات.
        /// </summary>
        public static readonly HashSet<string> AppendOnlyIntTables =
            new(StringComparer.OrdinalIgnoreCase)
            {
                // Plan4OwnersAppendOnlyEntity: تاريخ مالي اتحاد
                "Plan4OwnersFundExpenses", "Plan4OwnersFundTransfers",
                "Plan4OwnersAdvanceRefunds",
                "Plan4OwnersMaintenanceCompletions",
                // جسر أتعاب الإدارة الوحيد (60): عبور مسجل
                // لا يُعدَّل ولا يُحذف عبر المزامنة
                "Plan4OwnersManagementFeeBridges",
                // سجلات انتقال/تدقيق
                "Plan4CrmOpportunityStageChanges",
                "Plan4EtaDocumentTransitions",
                "Plan4SiteControlHistory",
                // حركات مالية رقابية بمفاتيح عدم تكرار
                "Plan4FinanceCommitmentMovements",
                "Plan4FinanceOpenItemAllocations",
                "Plan4FinanceRetentionMovements"
            };

        private const string MigrationsHistoryTable = "__EFMigrationsHistory";
        private const string MigrationsLockTable = "__EFMigrationsLock";

        /// <summary>
        /// روابط بلا مفتاح أجنبي معلن في المخطط، اكتُشفت من النماذج: العمود يحمل رقم
        /// صف في الجدول الهدف دون قيد FK، فإعادة ترقيم الهدف دون إصلاحه توجّهه لصف
        /// آخر بصمت. المفتاح "الجدول.العمود" والقيمة جدول الهدف.
        /// </summary>
        private static readonly Dictionary<string, string> SoftLinks =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                // مهام مرتبطة بعميل/مشروع موقع/مهمة مصدر التكرار (TodoItem)
                ["TodoItems.ClientId"] = "Clients",
                ["TodoItems.SiteProjectId"] = "SiteProjects",
                ["TodoItems.RecurrenceSourceId"] = "TodoItems",
                // معاملة عميل مرتبطة بعقد ترخيص (Transaction.ProfessionalLicenseContractId)
                ["Transactions.ProfessionalLicenseContractId"] = "ProfessionalLicenseContracts",
                // مرآة أتعاب مصروف موقع ومرآة تسوية تقريب عقد إشراف
                ["Transactions.SiteProjectExpenseId"] = "SiteProjectExpenses",
                ["Transactions.SupervisionContractId"] = "ProfessionalSupervisionContracts",
                // عقد ترخيص مرتبط بمعاملة الدفعة الأولى
                ["ProfessionalLicenseContracts.DownPaymentTransactionId"] = "Transactions",
                // سجل تدقيق الموقع: مرحلة مرتبطة
                ["SiteAuditLogs.RelatedStageId"] = "SiteProjectStages",
                // خطوة سير عمل منسوخة من خطوة قالب
                ["WorkflowSteps.SourceTemplateStepId"] = "WorkflowTemplateSteps",
                // مسؤول معيّن (مهندس) بلا FK معلن
                ["Workflows.AssignedTo"] = "Engineers",
                // بند تسليم (10): مسؤول مقاول ودليل مرفق وتقرير
                // مشروع ومسح توقيع — روابط بلا FK معلن تُصلَح
                // بعد إعادة الترقيم حتى لا تشير لصف آخر بصمت
                ["SiteNotes.ResponsibleContractorId"] = "SuppliersOrContractors",
                ["SiteNoteEvents.EvidenceAttachmentId"] = "SiteAttachments",
                ["SiteNoteEvents.ProjectId"] = "SiteProjects",
                ["SnagReports.ProjectId"] = "SiteProjects",
                ["SnagReportSignatures.ProjectId"] = "SiteProjects",
                // أمر تغيير (7): روابط بلا FK معلن تُصلَح بعد
                // إعادة الترقيم — بند مصدر ورسمة مرفقة وأمر سابق
                // وحدث مشروع واستحقاق أتعاب ومرآة حساب العميل
                ["ChangeOrders.ProjectId"] = "SiteProjects",
                ["ChangeOrders.StageId"] = "SiteProjectStages",
                ["ChangeOrderLines.ChangeOrderId"] = "ChangeOrders",
                ["ChangeOrderEvents.ChangeOrderId"] = "ChangeOrders",
                ["ChangeOrders.SourceSnagNoteId"] = "SiteNotes",
                ["ChangeOrders.DrawingAttachmentId"] = "SiteAttachments",
                ["ChangeOrders.ReplacesChangeOrderId"] = "ChangeOrders",
                ["ChangeOrderEvents.ProjectId"] = "SiteProjects",
                ["ChangeOrderEvents.FeeAccrualId"] = "SupervisionFeeAccruals",
                ["SiteNotes.ChangeOrderId"] = "ChangeOrders",
                ["Transactions.ChangeOrderId"] = "ChangeOrders",
                // مستخلصات BOQ (بند 8): روابط بلا FK معلن
                // تُصلَح بعد إعادة الترقيم حتى لا يشير التزام
                // أو احتجاز لصف آخر بصمت
                ["ContractorAgreements.ProjectId"] = "SiteProjects",
                ["ContractorAgreements.StageId"] = "SiteProjectStages",
                ["ContractorAgreements.SupplierOrContractorId"] =
                    "SuppliersOrContractors",
                ["BoqLines.AgreementId"] = "ContractorAgreements",
                ["BoqLines.ChangeOrderId"] = "ChangeOrders",
                ["ProgressCertificates.AgreementId"] =
                    "ContractorAgreements",
                ["ProgressCertificates.PreviousCertificateId"] =
                    "ProgressCertificates",
                ["CertificateLines.CertificateId"] =
                    "ProgressCertificates",
                ["CertificateLines.BoqLineId"] = "BoqLines",
                ["CertificateDeductions.CertificateId"] =
                    "ProgressCertificates",
                ["ContractorCertificateInvoices.CertificateId"] =
                    "ProgressCertificates",
                ["ContractorCertificateInvoices.AgreementId"] =
                    "ContractorAgreements",
                ["ContractorCertificateInvoices.ProjectId"] =
                    "SiteProjects",
                ["ContractorCertificateInvoices.SupplierOrContractorId"] =
                    "SuppliersOrContractors",
                ["ContractorCertificateInvoices.OriginalInvoiceId"] =
                    "ContractorCertificateInvoices",
                ["RetentionEvents.AgreementId"] =
                    "ContractorAgreements",
                ["RetentionEvents.CertificateId"] =
                    "ProgressCertificates",
                ["CertificateEvents.CertificateId"] =
                    "ProgressCertificates",
                ["CertificateEvents.AgreementId"] =
                    "ContractorAgreements",
                ["CertificatePaymentAllocations.AgreementId"] =
                    "ContractorAgreements",
                ["CertificatePaymentAllocations.CertificateId"] =
                    "ProgressCertificates",
                ["CertificatePaymentAllocations.SupplierPaymentId"] =
                    "SupplierPayments",
                ["WorkflowSteps.AssignedTo"] = "Engineers",
                // انتهاء المستندات (11): روابط معلنة FK أصلًا،
                // وتُسجَّل هنا أيضًا حتى تُصلَح إعادة الترقيم
                // في نسخ بلا قيد (قاعدة أقدم/مستعادة)
                ["DocumentExpiries.EmployeeId"] = "Employees",
                ["DocumentExpiries.EngineerId"] = "Engineers",
                ["DocumentExpiries.RenewedFromId"] = "DocumentExpiries",
                ["DocumentExpiryEvents.DocumentExpiryId"] = "DocumentExpiries",
                // عروض الموردين (13): طلب وعرض وسطور وعرض
                // مختار وإصدار سابق وحدث — كلها تُصلَح بعد
                // إعادة ترقيم أي هدف
                ["SupplierQuoteRequests.SiteProjectId"] = "SiteProjects",
                ["SupplierQuoteRequests.ClientId"] = "Clients",
                ["SupplierQuoteRequests.SelectedQuoteId"] = "SupplierQuotes",
                ["SupplierQuotes.RequestId"] = "SupplierQuoteRequests",
                ["SupplierQuotes.SupplierId"] = "SuppliersOrContractors",
                ["SupplierQuotes.SupersedesQuoteId"] = "SupplierQuotes",
                ["SupplierQuoteLines.QuoteId"] = "SupplierQuotes",
                ["SupplierQuoteEvents.RequestId"] = "SupplierQuoteRequests",
                ["SupplierQuoteEvents.QuoteId"] = "SupplierQuotes",
                // خطة 4: روابط جداول الحفظ الأولى (54) مفاتيح
                // خارجية معلنة فتُصلَّح من المخطط نفسه، عدا
                // SourceReferenceId متعدد الأشكال أدناه وAssetId
                // المضاف لاحقًا بلا قيد. أما جداول 54–60 العشرون
                // (28020000–28040000) فمفاتيحها العددية بلا أي
                // FK معلن عمدًا (سلامتها في خدمة القسم)،
                // فكل روابطها مسجلة هنا صراحة: بلا التسجيل
                // كان اصطلاح التسمية لا يطابق Plan4OwnersUnion*
                // فيُرفض الدمج كرابط مجهول عند أول إعادة
                // ترقيم، أو يبقى الرابط مشيرًا لصف الجهاز
                // الآخر بصمت.
                ["Plan4OwnersMaintenancePlans.AssetId"] =
                    "Plan4OwnersAssets",
                // تحصيل وميزانية وموردون وبنك وإقفال (57/58)
                ["Plan4OwnersCollectionPolicies.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersInstallmentPlans.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersInstallmentPlans.UnitId"] =
                    "Plan4OwnersUnits",
                ["Plan4OwnersBudgets.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersBudgetLines.BudgetId"] =
                    "Plan4OwnersBudgets",
                ["Plan4OwnersBudgetLines.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersVendors.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersVendorContracts.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersVendorContracts.VendorId"] =
                    "Plan4OwnersVendors",
                ["Plan4OwnersVendorInvoices.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersVendorInvoices.VendorId"] =
                    "Plan4OwnersVendors",
                ["Plan4OwnersVendorInvoices.ContractId"] =
                    "Plan4OwnersVendorContracts",
                ["Plan4OwnersBankAccounts.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersBankStatementLines.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersBankStatementLines.BankAccountId"] =
                    "Plan4OwnersBankAccounts",
                ["Plan4OwnersPeriodCloses.AssociationId"] =
                    "Plan4OwnersAssociations",
                // أشخاص وملكية وصناديق وخطط رسوم (54/55/56)
                ["Plan4OwnersPeople.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersUnitOwnerships.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersUnitOwnerships.UnitId"] =
                    "Plan4OwnersUnits",
                ["Plan4OwnersUnitOwnerships.PersonId"] =
                    "Plan4OwnersPeople",
                ["Plan4OwnersFundOpeningRecords.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersFundOpeningRecords.SupersedesRecordId"] =
                    "Plan4OwnersFundOpeningRecords",
                ["Plan4OwnersFundAccountLinks.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersFundAccountLinks.BankAccountId"] =
                    "Plan4OwnersBankAccounts",
                ["Plan4OwnersFeePlans.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersFeePlanVersions.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersFeePlanVersions.FeePlanId"] =
                    "Plan4OwnersFeePlans",
                ["Plan4OwnersFeePlanVersions.ResolutionId"] =
                    "Plan4OwnersResolutions",
                ["Plan4OwnersFeePlanComponents.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersFeePlanComponents.FeePlanVersionId"] =
                    "Plan4OwnersFeePlanVersions",
                ["Plan4OwnersFeeCorrectionNotices.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersFeeCorrectionNotices.FeePlanVersionId"] =
                    "Plan4OwnersFeePlanVersions",
                ["Plan4OwnersFeeCorrectionNotices.ClaimRowId"] =
                    "Plan4OwnersClaims",
                ["Plan4OwnersFeeCorrectionNotices.UnitId"] =
                    "Plan4OwnersUnits",
                ["Plan4OwnersFeeCorrectionNotices.AppliedClaimRowId"] =
                    "Plan4OwnersClaims",
                // أصول وجسر أتعاب (59/60)
                ["Plan4OwnersAssets.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersManagementFeeBridges.AssociationId"] =
                    "Plan4OwnersAssociations",
                ["Plan4OwnersManagementFeeBridges.FundExpenseId"] =
                    "Plan4OwnersFundExpenses",
            };

        /// <summary>
        /// أعمدة ‎*Id في جداول Plan4 هي معرّفات نطاق/مجال
        /// نصية لا روابط صفوف: قيمتها قد تكون رقمية الشكل
        /// («1») فلا يجوز أن ترفض الدمج كرابط مجهول الهدف
        /// عند إعادة ترقيم القيمة نفسها في جدول آخر، ولا أن
        /// تُعاد كتابتها. المفتاح "الجدول.العمود".
        /// </summary>
        private static readonly HashSet<string> KnownSafeIdColumns =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "Plan4CrmOpportunities.OpportunityId",
                "Plan4CrmFollowUps.FollowUpId",
                "Plan4CrmOffers.OfferId",
                "Plan4EtaDocuments.InternalId",
                "Plan4EtaSubmissionReceipts.InternalId",
                "Plan4FinanceCommitments.CommitmentId",
                "Plan4FinanceOpenItems.OpenItemId",
                "Plan4FinanceRetentions.RetentionId",
                "Plan4HrLeaveRequests.RequestId",
                "Plan4HrTimesheetEntries.EntryId",
                "Plan4OwnersClaims.ClaimId",
                // مرجع قيد ظلي نصي وبطاقة ضريبية مورد:
                // قيمتهما الرقمية الشكل ليست رابط صف
                "Plan4OwnersManagementFeeBridges.ShadowEntryId",
                "Plan4OwnersVendors.TaxId",
                // بوابة خطة 4 (76/77): معرّفات نطاق/فاعل
                // نصية في مجال البوابة لا روابط صفوف في
                // هذه القاعدة، فلا تُرفض ولا تُعاد كتابتها
                // عند إعادة ترقيم قيمة رقمية الشكل.
                "Plan4PortalGrants.PrincipalId",
                "Plan4PortalGrants.ClientId",
                "Plan4PortalGrants.UnionId",
                "Plan4PortalGrants.UnitId",
                "Plan4PortalClientRequests.ClientId",
                "Plan4PortalClientRequests.PrincipalId",
                "Plan4PortalPaymentNotifications.ClientId",
                "Plan4PortalPaymentNotifications.PrincipalId",
                "Plan4PortalMaintenanceRequests.UnionId",
                "Plan4PortalMaintenanceRequests.UnitId",
                "Plan4PortalMaintenanceRequests.PrincipalId",
                "Plan4PortalDocuments.ClientId",
                "Plan4PortalIdempotencyRecords.PrincipalId",
                "Plan4PortalAuditEntries.PrincipalId",
                "Plan4PortalAuditEntries.ClientId",
                "Plan4PortalAuditEntries.UnionId",
                "Plan4PortalAuditEntries.UnitId",
                "Plan4PortalAuditEntries.ResourceId",
                "Plan4PortalAuditEntries.CorrelationId",
                "Plan4PortalAnnouncements.UnionId"
            };

        /// <summary>
        /// روابط متعددة الأشكال: هدف العمود يتحدد بقيمة عمود مميِّز في الصف نفسه.
        /// المفتاح "الجدول.العمود"، والقيمة: عمود التمييز + خريطة قيمته (كنص ثابت
        /// الثقافة) إلى جدول الهدف. قيمة مميِّز غير معروفة مع قيمة رابط أُعيد
        /// ترقيمها في أي جدول ← رفض الدمج صراحة بدل التخمين.
        /// </summary>
        private static readonly Dictionary<string, (string Discriminator, Dictionary<string, string> Targets)>
            ConditionalSoftLinks =
            new Dictionary<string, (string, Dictionary<string, string>)>(StringComparer.OrdinalIgnoreCase)
            {
                // مرآة الخزينة: الهدف بحسب نوع الحركة (TransactionType)
                ["TreasuryTransactions.RelatedAccountId"] = ("Type", new Dictionary<string, string>
                {
                    ["0"] = "Transactions",        // Income: مرآة معاملة عميل
                    ["1"] = "Transactions",        // Expense: مرآة معاملة عميل
                    ["10"] = "Transactions",       // CustomerPayment: مرآة معاملة عميل قديمة
                    ["9"] = "SupplierPayments",    // PaySupplier: مرآة دفعة مورد
                    ["12"] = "OfficeExpenses",     // OfficeExpense: مرآة مصروف مكتب
                }),
                // مصدر استحقاق أتعاب الإشراف بحسب نوع المصدر (SupervisionAccrualSource)
                ["SupervisionFeeAccruals.SourceId"] = ("SourceType", new Dictionary<string, string>
                {
                    ["1"] = "SiteProjectExpenses", // ExpensePercentage
                    ["2"] = "SiteProjectStages",   // StageProgress
                    ["5"] = "PurchaseInvoices",    // PurchaseInvoicePercentage
                    ["7"] = "ChangeOrders",        // ChangeOrder (بند 7)
                    // 3 ManualAdjustment و4 Reversal: لا هدف مؤكد من الكود ← رفض آمن عند إعادة الترقيم
                }),
                // إشعار مرتبط بكيان بحسب نوعه (NotificationNavigation)
                ["Notifications.RelatedEntityId"] = ("RelatedEntityType", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Client"] = "Clients",
                    ["LicenseContract"] = "ProfessionalLicenseContracts",
                    ["SupervisionContract"] = "ProfessionalSupervisionContracts",
                    ["Contract"] = "NewContracts",
                    ["Employee"] = "Employees",
                    ["SiteProject"] = "SiteProjects",
                    ["SiteProjectStage"] = "SiteProjectStages",
                    ["Supplier"] = "SuppliersOrContractors",
                    ["SupplierBalance"] = "SuppliersOrContractors",
                    ["Workflow"] = "Workflows",
                    ["WorkflowStep"] = "WorkflowSteps",
                    ["Transaction"] = "Transactions",
                }),
                // أمر شغل اتحاد (خطة 4): مرجعه بحسب منشئه
                // (Plan4OwnersWorkOrderSource) — خطة صيانة أو
                // قرار جمعية، بلا FK عمدًا. بقية المناشئ
                // (يدوي/طارئ/طلب ساكن) بلا مرجع صفّي؛ قيمة
                // غير فارغة معها وأُعيد ترقيمها ترفض الدمج
                // صراحة بدل التخمين.
                ["Plan4OwnersWorkOrders.SourceReferenceId"] = ("Source", new Dictionary<string, string>
                {
                    ["1"] = "Plan4OwnersMaintenancePlans", // PreventiveMaintenance
                    ["2"] = "Plan4OwnersResolutions",      // Resolution
                }),
            };

        /// <summary>صفحات ActionUrl في الإشعارات وجدول هدف معرّفها (?id=).</summary>
        private static readonly Dictionary<string, string> NotificationActionUrlTargets =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ClientDetails"] = "Clients",
                ["LicenseContractDetails"] = "ProfessionalLicenseContracts",
                ["SupervisionContractDetails"] = "ProfessionalSupervisionContracts",
                ["ContractDetails"] = "NewContracts",
                ["EmployeeDetails"] = "Employees",
                ["ProjectDetails"] = "SiteProjects",
                ["WorkflowDetails"] = "Workflows",
                ["WorkflowStepDetails"] = "WorkflowSteps",
                ["TransactionDetails"] = "Transactions",
            };

        /// <summary>أعمدة ‎*Id ليست روابط صفوف فلا تُفحص كروابط مجهولة.</summary>
        private static readonly HashSet<string> NonLinkIdColumns =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "SyncId", "EngineerTaxId",
                // نطاق شركة خطة 4: ثابت 1 في ملف القاعدة
                // الواحد ولا جدول شركات يشير إليه (FK مؤجل
                // في خطة الحفظ) — بلا هذا كان أي صف Plan4
                // سحابي جديد مع إعادة ترقيم المعرف 1 في أي
                // جدول يرفض الدمج كله كرابط مجهول الهدف
                "CompanyId",
                // مفاتيح مستخدمين لقطات تاريخية في بند 10 لا روابط حية
                "ActorUserKey", "CreatedByUserKey",
                "LastVerificationRequestedByUserKey",
                "ClosureApprovedByUserKey", "GeneratedByUserKey",
                "UploadedByUserKey",
                // مفاتيح مستخدمين لقطات تاريخية في بند 7
                "IssuedByUserKey", "ApprovalRecordedByUserKey",
                "FeeConfirmedByUserKey",
                // مفاتيح مستخدمين لقطات تاريخية في بند 13
                "DecidedByUserKey",
                // مفاتيح مستخدمين لقطات تاريخية في بند 8
                "ApprovedByUserKey", "ReversedByUserKey"
            };

        private sealed class ColumnMeta
        {
            public string Name = string.Empty;
            public string Type = string.Empty;
            public bool NotNull;
            public string? DefaultSql;
            public int PkOrdinal;
            /// <summary>عمود مولّد (table_xinfo hidden 2/3): قيمته محسوبة لا تُكتب.</summary>
            public bool Generated;
        }

        private sealed class ForeignKeyMeta
        {
            public string FromColumn = string.Empty;
            public string RefTable = string.Empty;
            public string? RefColumn;
            public bool Composite;
            /// <summary>تجميع أعمدة FK المركبة كما وردت في نسختها (لإعادة إنشائها).</summary>
            public string GroupKey = string.Empty;
            public int Seq;
            /// <summary>
            /// فعل الحذف المعلن (CASCADE / RESTRICT / SET NULL / SET DEFAULT /
            /// NO ACTION) كما يعيده PRAGMA foreign_key_list. ترحيل يحوّل قيداً
            /// من CASCADE إلى RESTRICT لا يغيّر الأعمدة، فبدون حمله هنا كان
            /// الدمج يبقي نسخة الأصل كما هي فيسقط RESTRICT بصمت ويعود حذف
            /// الأب يمسح الأبناء — أو عند إعادة الإنشاء لسبب آخر يُكتب القيد
            /// بلا فعل فيسقط CASCADE المقصود إلى NO ACTION.
            /// </summary>
            public string OnDelete = "NO ACTION";
            /// <summary>فعل التحديث المعلن، بنفس منطق <see cref="OnDelete"/>.</summary>
            public string OnUpdate = "NO ACTION";
        }

        /// <summary>
        /// فهرس/قيد فريد واحد كما في المخطط الفعلي: أعمدته
        /// بترتيبها، وترتيب المقارنة لكل عمود (COLLATE)،
        /// وشرط الفهرس الجزئي إن وجد. تصادم صفين مدموجين
        /// على مفتاحه الطبيعي كان يرفض المزامنة كلها عند
        /// الكتابة؛ تمريرة حل التصادم تقرأ هذا الوصف فتحسمه
        /// قبل الكتابة بلا فقد صامت ولا ازدواج.
        /// </summary>
        private sealed class UniqueIndexMeta
        {
            public string Name = string.Empty;
            public List<string> Columns = new List<string>();
            /// <summary>COLLATE لكل عمود بنفس ترتيب الأعمدة.</summary>
            public List<string> Collations = new List<string>();
            /// <summary>شرط WHERE للفهرس الجزئي، أو null لفهرس كامل.</summary>
            public string? PredicateSql;
            /// <summary>
            /// عمود تعبير/rowid داخل الفهرس: لا يمكن تقييم
            /// مفتاحه من قيم الصفوف، فلا يُحسم تصادمه في
            /// الذاكرة ويبقى رفض الكتابة الصريح كما كان.
            /// </summary>
            public bool HasExpression;

            /// <summary>بصمة تعريف لمقارنة الاتحاد بالأصل.</summary>
            public string Signature =>
                Name.ToUpperInvariant() + "("
                + string.Join(",", Columns.Select(
                    c => c.ToUpperInvariant()))
                + ")|" + (PredicateSql ?? string.Empty)
                    .ToUpperInvariant();
        }

        private sealed class SchemaSnapshot
        {
            public Dictionary<string, TableMeta> Tables =
                new Dictionary<string, TableMeta>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Views =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            /// <summary>اسم المشغل ← (جدوله، نص إنشائه).</summary>
            public Dictionary<string, (string Table, string Sql)> Triggers =
                new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class TableMeta
        {
            public string Name = string.Empty;
            public List<ColumnMeta> Cols = new List<ColumnMeta>();
            public List<ForeignKeyMeta> Fks = new List<ForeignKeyMeta>();
            /// <summary>اسم الفهرس ← نص إنشائه (الفهارس التلقائية لقيود UNIQUE بلا نص).</summary>
            public Dictionary<string, string> Indexes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            /// <summary>قيود UNIQUE (قائمة أعمدة لكل قيد) من فهارس origin='u'.</summary>
            public List<List<string>> UniqueConstraints = new List<List<string>>();
            /// <summary>كل الفهارس/القيود الفريدة (origin='c' و'u') بأوصافها.</summary>
            public List<UniqueIndexMeta> UniqueIndexes =
                new List<UniqueIndexMeta>();
            /// <summary>تعابير قيود CHECK المعلنة في تعريف الجدول.</summary>
            public List<string> CheckConstraints =
                new List<string>();
            public string Sql = string.Empty;
            public bool WithoutRowId;

            public List<string> PkColumns =>
                Cols.Where(c => c.PkOrdinal > 0).OrderBy(c => c.PkOrdinal).Select(c => c.Name).ToList();

            public ColumnMeta? FindColumn(string name) =>
                Cols.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>جدول بمخطط موحّد من النسخ الثلاث.</summary>
        private sealed class UnionTable
        {
            public string Name = string.Empty;
            /// <summary>أعمدة الاتحاد بترتيب: الأصل ثم المحلي فقط ثم السحابي فقط.</summary>
            public List<ColumnMeta> Cols = new List<ColumnMeta>();
            public List<string> PkColumns = new List<string>();
            public bool IsIntPk;
            public List<ForeignKeyMeta> Fks = new List<ForeignKeyMeta>();
            public Dictionary<string, string> Indexes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<List<string>> UniqueConstraints = new List<List<string>>();
            /// <summary>فهارس فريدة الاتحاد التي سيحملها الناتج.</summary>
            public List<UniqueIndexMeta> UniqueIndexes =
                new List<UniqueIndexMeta>();
            /// <summary>قيود CHECK المدموجة ثلاثيًا للناتج.</summary>
            public List<string> CheckConstraints =
                new List<string>();
            public bool WithoutRowId;
            public bool Autoincrement;
            public TableMeta? Base;
            public TableMeta? Local;
            public TableMeta? Cloud;
            /// <summary>الناتج يحتاج إعادة إنشاء الجدول بمخطط الاتحاد لا نسخة الأصل.</summary>
            public bool NeedsRecreate;

            public ColumnMeta? FindColumn(string name) =>
                Cols.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private sealed class Cell
        {
            public object? Value;
            // "base" أو "local" أو "cloud" — مصدر القيمة الفائزة؛ يقرر إصلاح الروابط
            public string Source = "base";
            /// <summary>غيّرها الجانبان للقيمة نفسها (قد تعني صفين مختلفين إن كانت رابطاً أُعيد ترقيمه).</summary>
            public bool BothChangedSame;
            public object? BaseValue;
        }

        private sealed class MergedRow
        {
            public string KeyText = string.Empty;
            public Dictionary<string, Cell> Cells = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
        }

        private struct TableStats
        {
            public int LocalAdds;
            public int CloudAdds;
            public int Remapped;
            public int Deleted;
            public int NaturalKeyDeduplicated;
        }
    }
}
