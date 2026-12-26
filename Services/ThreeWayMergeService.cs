using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// سجل تعارض واحد اكتشفه الدمج الثلاثي — يُكتب في جدول _MergeConflicts داخل قاعدة
    /// البيانات الناتجة عن الدمج، ويُعرض لاحقاً على المستخدم ليحسمه بنفسه.
    /// </summary>
    public sealed class MergeConflictRecord
    {
        public string TableName { get; set; } = string.Empty;
        /// <summary>المفتاح الأساسي للصف (كنص بثقافة ثابتة).</summary>
        public string RowKey { get; set; } = string.Empty;
        /// <summary>اسم الحقل المتعارض، أو "__ROW__" لتعارض حذف-مقابل-تعديل على الصف كله.</summary>
        public string FieldName { get; set; } = string.Empty;
        /// <summary>القيمة في نسخة الأصل (الأب المشترك). لتعارض __ROW__: لقطة JSON للصف كاملاً.</summary>
        public string? BaseValue { get; set; }
        /// <summary>القيمة في النسخة المحلية، أو "DELETED" إذا حُذف الصف محلياً.</summary>
        public string? LocalValue { get; set; }
        /// <summary>القيمة في النسخة السحابية، أو "DELETED" إذا حُذف الصف سحابياً.</summary>
        public string? CloudValue { get; set; }
    }

    /// <summary>نتيجة عملية الدمج الثلاثي: عدّادات + سجلات التعارض + نتيجة فحوص السلامة.</summary>
    public sealed class MergeResult
    {
        public int TablesProcessed { get; set; }
        public int RowsWritten { get; set; }
        public int LocalAdds { get; set; }
        public int CloudAdds { get; set; }
        /// <summary>عدد صفوف السحابة التي أُعيد ترقيمها بسبب تصادم المعرفات.</summary>
        public int AddsRemapped { get; set; }
        /// <summary>عدد صفوف الأصل التي سقطت (حذف نظيف من جانب واحد أو من الجانبين).</summary>
        public int RowsDeleted { get; set; }
        public List<MergeConflictRecord> Conflicts { get; } = new List<MergeConflictRecord>();
        /// <summary>
        /// تحذيرات عربية صريحة عن قرارات مخطط/روابط اتخذها الدمج حفاظاً على البيانات
        /// (جدول غائب في نسخة عومل كغير معدَّل، قيد NOT NULL خُفّف لاستيعاب نسخة أقدم…)
        /// — لا قرار صامت أبداً؛ على المستدعي تسجيلها أو عرضها.
        /// </summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>إعادة الترقيم لكل جدول: معرف سحابي قديم ← معرف جديد.</summary>
        public Dictionary<string, Dictionary<long, long>> RemapsByTable { get; } = new Dictionary<string, Dictionary<long, long>>();
        public bool IntegrityOk { get; set; }
        public int ForeignKeyViolations { get; set; }
        /// <summary>إشعارات مكررة أُزيلت بمفتاح طبيعي (نفس الإشعار وُلّد على الجهازين).</summary>
        public int NotificationsDeduplicated { get; set; }
    }

    /// <summary>
    /// رفض الدمج لأن إتمامه كان سيضيّع بيانات أو يوجّه رابطاً لصف آخر بصمت.
    /// الرسالة عربية صريحة جاهزة للعرض/الحفظ كتحذير؛ لم تُكتب أي نسخة عند رميه
    /// (ملف الناتج يُحذف إن كان قد بدأ)، والنسخ الثلاث المدخلة لا تُمس أبداً.
    /// </summary>
    public sealed class MergeRefusedException : Exception
    {
        public MergeRefusedException(string message) : base(message) { }
    }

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
    public sealed class ThreeWayMergeService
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
                "CertificatePaymentAllocations"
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
                    ["9"] = "Transactions",        // CustomerPayment: مرآة معاملة عميل قديمة
                    ["8"] = "SupplierPayments",    // PaySupplier: مرآة دفعة مورد
                    ["11"] = "OfficeExpenses",     // OfficeExpense: مرآة مصروف مكتب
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
        }

        /// <summary>
        /// تنفيذ الدمج: يبني outputPath من الصفر (نسخة من basePath تُستبدل جداولها
        /// بالمحتوى المدموج بمخطط موحّد من النسخ الثلاث)، ويكتب التعارضات في جدول
        /// _MergeConflicts داخل الناتج. الملفات الثلاثة المدخلة لا تُعدَّل أبداً
        /// (تُفتح للقراءة فقط). عند تعذر الدمج بأمان يُرمى
        /// <see cref="MergeRefusedException"/> برسالة عربية ولا يبقى ملف ناتج.
        /// </summary>
        public MergeResult Merge(string basePath, string localPath, string cloudPath, string outputPath)
        {
            var result = new MergeResult();
            var conflicts = new List<MergeConflictRecord>();

            try
            {
                using var baseCon = OpenReadOnly(basePath);
                using var localCon = OpenReadOnly(localPath);
                using var cloudCon = OpenReadOnly(cloudPath);

                var baseSchema = LoadSchema(baseCon);
                var localSchema = LoadSchema(localCon);
                var cloudSchema = LoadSchema(cloudCon);

                var tables = BuildUnionTables(baseSchema.Tables, localSchema.Tables, cloudSchema.Tables, result.Warnings);

                // تمريرة 1: دمج كل جدول وجمع إعادة الترقيمات
                var mergedAll = new Dictionary<string, List<MergedRow>>(StringComparer.OrdinalIgnoreCase);
                var remaps = new Dictionary<string, Dictionary<long, long>>(StringComparer.OrdinalIgnoreCase);

                foreach (var table in tables)
                {
                    var stats = new TableStats();
                    // سجل تدقيق البيانات إلحاقي صراحة (بند 6):
                    // اتحاد بالـ GUID لا دمج حقول، فلا حذف ولا
                    // تعديل سطر تدقيق يمر عبر المزامنة صامتًا
                    if (AppendOnlyGuidTables.Contains(table.Name))
                    {
                        mergedAll[table.Name] = MergeAppendOnlyGuidTable(
                            table,
                            LoadRows(baseCon, table, table.Base, "الأصل"),
                            LoadRows(localCon, table, table.Local, "المحلية"),
                            LoadRows(cloudCon, table, table.Cloud, "السحابية"),
                            result.Warnings, ref stats);
                        remaps[table.Name] =
                            new Dictionary<long, long>();
                        result.LocalAdds += stats.LocalAdds;
                        result.CloudAdds += stats.CloudAdds;
                        continue;
                    }
                    mergedAll[table.Name] = MergeTable(
                        table,
                        LoadRows(baseCon, table, table.Base, "الأصل"),
                        LoadRows(localCon, table, table.Local, "المحلية"),
                        LoadRows(cloudCon, table, table.Cloud, "السحابية"),
                        conflicts, result.Warnings, out var remap, ref stats);
                    remaps[table.Name] = remap;

                    result.LocalAdds += stats.LocalAdds;
                    result.CloudAdds += stats.CloudAdds;
                    result.AddsRemapped += stats.Remapped;
                    result.RowsDeleted += stats.Deleted;
                    if (remap.Count > 0)
                    {
                        result.RemapsByTable[table.Name] = new Dictionary<long, long>(remap);
                    }
                }

                // تمريرة 2: إصلاح الروابط بعد إعادة الترقيم (FK معلنة + روابط بلا FK)
                FixLinksAfterRemap(tables, mergedAll, remaps, conflicts, result.Warnings);

                // تمريرة 3: إشعار وُلّد على الجهازين بمعرفين مختلفين
                // لا يتكرر في الناتج — إزالة بمفتاح طبيعي بعد إصلاح
                // روابطه حتى تتساوى مفاتيح النسختين
                result.NotificationsDeduplicated =
                    DeduplicateNotifications(tables, mergedAll, result.Warnings);

                // التطبيق: الناتج = نسخة من الأصل تُستبدل فيها الجداول بالمحتوى المدموج
                if (File.Exists(outputPath)) File.Delete(outputPath);
                TryDeleteQuiet(outputPath + "-wal");
                TryDeleteQuiet(outputPath + "-shm");
                // مراجعة سند الثانية (5): ناتج الدمج يبدأ من
                // الأصل بواجهة SQLite Backup API لا File.Copy،
                // فلو رافق الأصل WAL غير مفرّغ لم يضع ما فيه
                using (var baseBackupSource = new SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(basePath)))
                using (var outputBackup = new SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(outputPath)))
                {
                    baseBackupSource.Open();
                    outputBackup.Open();
                    baseBackupSource.BackupDatabase(outputBackup);
                }

                using (var outCon = OpenReadWrite(outputPath))
                {
                    using (var pragma = outCon.CreateCommand())
                    {
                        pragma.CommandText = "PRAGMA foreign_keys=OFF";
                        pragma.ExecuteNonQuery();
                    }

                    using var tx = outCon.BeginTransaction();

                    foreach (var table in tables)
                    {
                        WriteMergedTable(outCon, tx, table, mergedAll[table.Name], result);
                    }

                    // عروض ومشغلات جديدة في أي نسخة لا تضيع مع نسخة الأصل
                    SyncViewsAndTriggers(outCon, tx, baseSchema, localSchema, cloudSchema, result.Warnings);

                    // جداول داخلية باتحاد الصفوف: هوية السلالة وسجل الترقية لا يضيعان
                    MergeInternalKeyValueTable(outCon, tx, SyncMetaTable,
                        baseCon, localCon, cloudCon, result.Warnings);
                    MergeMigrationsHistory(outCon, tx, baseCon, localCon, cloudCon, result.Warnings);
                    CopyMigrationsLockIfMissing(outCon, tx, baseCon, localCon, cloudCon);

                    EnsureConflictsTable(outCon, tx);
                    // جدول التعارضات في الناتج يبدأ فارغاً كل مرة: تعارضات هذه الجولة فقط.
                    using (var clear = outCon.CreateCommand())
                    {
                        clear.Transaction = tx;
                        clear.CommandText = $"DELETE FROM \"{ConflictsTableName}\"";
                        clear.ExecuteNonQuery();
                    }
                    WriteConflicts(outCon, tx, conflicts);

                    tx.Commit();

                    using var integrityCmd = outCon.CreateCommand();
                    integrityCmd.CommandText = "PRAGMA integrity_check";
                    string? integrity = integrityCmd.ExecuteScalar() as string;
                    result.IntegrityOk = string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase);

                    using var fkCmd = outCon.CreateCommand();
                    fkCmd.CommandText = "PRAGMA foreign_key_check";
                    using var fkReader = fkCmd.ExecuteReader();
                    int violations = 0;
                    while (fkReader.Read())
                    {
                        violations++;
                    }
                    result.ForeignKeyViolations = violations;
                }

                result.TablesProcessed = tables.Count;
                result.Conflicts.AddRange(conflicts);
                return result;
            }
            catch (MergeRefusedException)
            {
                // لا ناتج نصف مدموج يبدو صالحاً: احذف ملف الناتج إن كان قد بدأ
                TryDeleteQuiet(outputPath);
                TryDeleteQuiet(outputPath + "-wal");
                TryDeleteQuiet(outputPath + "-shm");
                throw;
            }
            catch (SqliteException ex)
            {
                TryDeleteQuiet(outputPath);
                TryDeleteQuiet(outputPath + "-wal");
                TryDeleteQuiet(outputPath + "-shm");
                throw new MergeRefusedException(
                    "تعذّر إتمام الدمج الثلاثي بأمان ولم تُستبدل أي نسخة، لأن كتابة الناتج اصطدمت بقيد في قاعدة البيانات " +
                    $"({ex.Message}). راجع النسختين يدوياً أو حدّث البرنامج على الجهازين ثم أعد المزامنة.");
            }
        }

        // ---------------------------------------------------------------
        // بناء المخطط الموحّد
        // ---------------------------------------------------------------

        private static bool IsInternalTable(string table) =>
            table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, ConflictsTableName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, SyncMetaTable, StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, MigrationsHistoryTable, StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, MigrationsLockTable, StringComparison.OrdinalIgnoreCase);

        private static List<UnionTable> BuildUnionTables(
            Dictionary<string, TableMeta> baseSchema,
            Dictionary<string, TableMeta> localSchema,
            Dictionary<string, TableMeta> cloudSchema,
            List<string> warnings)
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in baseSchema.Keys.Concat(localSchema.Keys).Concat(cloudSchema.Keys))
            {
                if (!IsInternalTable(name))
                {
                    names.Add(name);
                }
            }

            var tables = new List<UnionTable>();
            foreach (string name in names)
            {
                baseSchema.TryGetValue(name, out var baseMeta);
                localSchema.TryGetValue(name, out var localMeta);
                cloudSchema.TryGetValue(name, out var cloudMeta);

                var table = new UnionTable
                {
                    Name = (baseMeta ?? localMeta ?? cloudMeta)!.Name,
                    Base = baseMeta,
                    Local = localMeta,
                    Cloud = cloudMeta
                };

                // المفتاح الأساسي يجب أن يتفق عليه كل جانب يملك الجدول، وإلا لا مطابقة آمنة
                var pkSets = new[] { baseMeta, localMeta, cloudMeta }
                    .Where(m => m != null)
                    .Select(m => m!.PkColumns)
                    .ToList();
                var firstPk = pkSets[0];
                foreach (var pk in pkSets.Skip(1))
                {
                    if (!pk.SequenceEqual(firstPk, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new MergeRefusedException(
                            $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: المفتاح الأساسي لجدول «{table.Name}» " +
                            "مختلف بين النسخ، فلا يمكن مطابقة صفوفه بيقين. حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
                    }
                }
                table.PkColumns = firstPk;

                // أعمدة الاتحاد بالاسم: الأصل ثم إضافات المحلي ثم إضافات السحابي
                foreach (var side in new[] { baseMeta, localMeta, cloudMeta })
                {
                    if (side == null) continue;
                    foreach (var col in side.Cols)
                    {
                        var existing = table.FindColumn(col.Name);
                        if (existing == null)
                        {
                            table.Cols.Add(new ColumnMeta
                            {
                                Name = col.Name,
                                Type = col.Type,
                                NotNull = col.NotNull,
                                DefaultSql = col.DefaultSql,
                                PkOrdinal = col.PkOrdinal,
                                Generated = col.Generated
                            });
                        }
                        else
                        {
                            // اختلاف نوع العمود نفسه بين النسخ: بلا نوع (BLOB affinity)
                            // حتى لا تُحوَّل قيم أي نسخة قسراً عند الكتابة
                            if (!string.Equals(existing.Type, col.Type, StringComparison.OrdinalIgnoreCase)
                                && existing.Type.Length > 0 && col.Type.Length > 0)
                            {
                                warnings.Add(
                                    $"العمود «{col.Name}» في جدول «{table.Name}» معرّف بأنواع مختلفة بين النسخ " +
                                    $"({existing.Type} و{col.Type})؛ أُبقي بلا نوع في الناتج حتى لا تُحوَّل قيم أي نسخة قسراً.");
                                existing.Type = string.Empty;
                            }
                            // NOT NULL في نسخة وغياب العمود/قيم فارغة في أخرى:
                            // التخفيف يحفظ الصفوف، والتشديد قد يرفضها أو يخترع قيماً
                            if (existing.NotNull && !col.NotNull)
                            {
                                existing.NotNull = false;
                            }
                            if (existing.DefaultSql == null)
                            {
                                existing.DefaultSql = col.DefaultSql;
                            }
                            else if (col.DefaultSql != null
                                     && !string.Equals(existing.DefaultSql, col.DefaultSql, StringComparison.Ordinal))
                            {
                                warnings.Add(
                                    $"القيمة الافتراضية للعمود «{col.Name}» في جدول «{table.Name}» مختلفة بين النسخ؛ " +
                                    "أُبقيت أول قيمة معلنة في الناتج، والصفوف الحالية محفوظة بقيمها الفعلية.");
                            }
                            existing.Generated = existing.Generated || col.Generated;
                        }
                    }
                }
                // عمود غائب في جانب يملك الجدول: صفوف ذلك الجانب قد تحمل NULL مكانه،
                // فلا يصح NOT NULL في الناتج مهما قال الجانب الذي أضاف العمود
                foreach (var col in table.Cols)
                {
                    bool missingSomewhere = new[] { baseMeta, localMeta, cloudMeta }
                        .Any(m => m != null && m.FindColumn(col.Name) == null);
                    if (missingSomewhere && col.NotNull && col.PkOrdinal == 0)
                    {
                        col.NotNull = false;
                        warnings.Add(
                            $"العمود «{col.Name}» في جدول «{table.Name}» غير موجود في كل النسخ، " +
                            "فخُفّف قيد عدم الفراغ عنه في الناتج حتى لا تضيع صفوف النسخة الأقدم.");
                    }
                }

                if (table.PkColumns.Count == 1)
                {
                    var pkCol = table.FindColumn(table.PkColumns[0])!;
                    table.IsIntPk = string.Equals(pkCol.Type, "INTEGER", StringComparison.OrdinalIgnoreCase);
                }

                // مفاتيح خارجية الاتحاد: هوية القيد بأعمدته وهدفه، وفعله
                // (ON DELETE / ON UPDATE) مدموج ثلاثياً — انظر UnionForeignKeys
                table.Fks.AddRange(UnionForeignKeys(
                    table.Name, baseMeta, localMeta, cloudMeta, warnings));

                // فهارس وقيود UNIQUE الاتحاد (بالاسم/التعريف، دون تكرار)
                foreach (var side in new[] { baseMeta, localMeta, cloudMeta })
                {
                    if (side == null) continue;
                    foreach (var (indexName, indexSql) in side.Indexes)
                    {
                        if (!table.Indexes.TryGetValue(indexName, out string? existingSql))
                        {
                            table.Indexes[indexName] = indexSql;
                        }
                        else if (!string.Equals(existingSql, indexSql, StringComparison.Ordinal))
                        {
                            warnings.Add(
                                $"الفهرس «{indexName}» على جدول «{table.Name}» معرّف بصيغ مختلفة بين النسخ؛ " +
                                "أُبقيت أول صيغة في الناتج والبيانات نفسها محفوظة كاملة.");
                        }
                    }
                    foreach (var unique in side.UniqueConstraints)
                    {
                        if (!table.UniqueConstraints.Any(u =>
                                u.SequenceEqual(unique, StringComparer.OrdinalIgnoreCase)))
                        {
                            table.UniqueConstraints.Add(unique);
                        }
                    }
                    table.WithoutRowId = table.WithoutRowId || side.WithoutRowId;
                    table.Autoincrement = table.Autoincrement
                        || side.Sql.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase);
                }

                // إعادة إنشاء إن غاب الجدول عن الأصل أو اختلف مخطط الاتحاد عن
                // مخطط الأصل — ومنه اختلاف المفاتيح الخارجية أو أفعالها وحدها:
                // ترحيل CASCADE ← RESTRICT لا يغيّر عموداً، وبلا إعادة إنشاء
                // يبقى جدول الأصل بفعله القديم فيضيع الترحيل بصمت
                table.NeedsRecreate = baseMeta == null
                    || baseMeta.Cols.Count != table.Cols.Count
                    || baseMeta.Cols.Any(c => table.FindColumn(c.Name) == null)
                    || table.Cols.Any(c => baseMeta.FindColumn(c.Name) == null)
                    || !ForeignKeySignatures(baseMeta.Fks)
                        .SetEquals(ForeignKeySignatures(table.Fks));

                if (baseMeta != null && (localMeta == null || cloudMeta == null))
                {
                    string missingSide = localMeta == null ? "المحلية" : "السحابية";
                    warnings.Add(
                        $"جدول «{table.Name}» موجود في الأصل وغائب في النسخة {missingSide}؛ " +
                        "عومل غيابه كعدم تعديل لا كحذف، حتى لا تضيع بياناته إن كانت تلك النسخة أقدم أو مستعادة.");
                }
                if (baseMeta == null && (localMeta == null) != (cloudMeta == null))
                {
                    string presentSide = localMeta != null ? "المحلية" : "السحابية";
                    warnings.Add(
                        $"جدول «{table.Name}» جديد في النسخة {presentSide} فقط؛ نُقل إلى الناتج بصفوفه كما هو.");
                }

                tables.Add(table);
            }

            return tables;
        }

        /// <summary>قيود FK مجمّعة: كل قيد قائمة أجزائه مرتبة بـ Seq (مركب أو مفرد).</summary>
        private static List<List<ForeignKeyMeta>> GroupForeignKeys(List<ForeignKeyMeta> fks)
        {
            var groups = new List<List<ForeignKeyMeta>>();
            var byKey = new Dictionary<string, List<ForeignKeyMeta>>(StringComparer.Ordinal);
            foreach (var fk in fks)
            {
                if (!byKey.TryGetValue(fk.GroupKey, out var group))
                {
                    group = new List<ForeignKeyMeta>();
                    byKey[fk.GroupKey] = group;
                    groups.Add(group);
                }
                group.Add(fk);
            }
            foreach (var group in groups)
            {
                group.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            }
            return groups;
        }

        /// <summary>هوية قيد FK: أعمدته مرتبة وجدول هدفه وأعمدته، بلا فعل.</summary>
        private static string ForeignKeyIdentity(List<ForeignKeyMeta> group) =>
            string.Join(",", group.Select(f => f.FromColumn.ToUpperInvariant()))
            + "->" + group[0].RefTable.ToUpperInvariant()
            + "(" + string.Join(",", group.Select(
                f => (f.RefColumn ?? string.Empty).ToUpperInvariant())) + ")";

        /// <summary>بصمات قيود FK بهويتها وفعليها — لمقارنة الاتحاد بالأصل.</summary>
        private static HashSet<string> ForeignKeySignatures(List<ForeignKeyMeta> fks) =>
            GroupForeignKeys(fks)
                .Select(g => ForeignKeyIdentity(g)
                             + "|" + g[0].OnDelete + "|" + g[0].OnUpdate)
                .ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// مفاتيح خارجية الاتحاد من النسخ الثلاث: القيد الموجود في أي نسخة
        /// يبقى (اتحاد لا حذف صامت)، وفعله يُدمج ثلاثياً كقيمة بيانات:
        /// جانب واحد غيّره عن الأصل (ترحيل CASCADE ← RESTRICT) يُعتمد
        /// تغييره، والجانبان على قيمة واحدة تُعتمد، وجانبان غيّراه لقيمتين
        /// مختلفتين (أو أضافا القيد نفسه بفعلين مختلفين بلا أصل) يُعتمد
        /// الأكثر تقييداً — RESTRICT ثم NO ACTION ثم SET NULL ثم SET DEFAULT
        /// ثم CASCADE — مع تحذير صريح، فلا يُختار فعل يمسح صفوفاً أو يفك
        /// رابطها تخميناً. غياب القيد أو الجدول في جانب = لا رأي لذلك
        /// الجانب، لا حذف للقيد.
        /// </summary>
        private static List<ForeignKeyMeta> UnionForeignKeys(
            string tableName, TableMeta? baseMeta, TableMeta? localMeta,
            TableMeta? cloudMeta, List<string> warnings)
        {
            var sides = new[] { baseMeta, localMeta, cloudMeta };
            var groupsBySide = sides
                .Select(m => m == null
                    ? new Dictionary<string, List<ForeignKeyMeta>>(StringComparer.Ordinal)
                    : GroupForeignKeys(m.Fks).ToDictionary(
                        ForeignKeyIdentity, g => g, StringComparer.Ordinal))
                .ToList();

            var identities = new List<string>();
            foreach (var sideGroups in groupsBySide)
            {
                foreach (string identity in sideGroups.Keys)
                {
                    if (!identities.Contains(identity))
                    {
                        identities.Add(identity);
                    }
                }
            }

            var union = new List<ForeignKeyMeta>();
            foreach (string identity in identities)
            {
                var present = groupsBySide
                    .Select(d => d.TryGetValue(identity, out var g) ? g : null)
                    .ToList();
                // قالب الأسماء من أول نسخة تملك القيد (الأصل ثم المحلي ثم السحابي)
                var template = present.First(g => g != null)!;
                string description =
                    $"«{tableName}.{string.Join(", ", template.Select(f => f.FromColumn))}»" +
                    $" ← «{template[0].RefTable}»";
                string onDelete = ResolveForeignKeyAction(
                    present.Select(g => g?[0].OnDelete).ToList(),
                    description, "ON DELETE", warnings);
                string onUpdate = ResolveForeignKeyAction(
                    present.Select(g => g?[0].OnUpdate).ToList(),
                    description, "ON UPDATE", warnings);

                foreach (var part in template)
                {
                    union.Add(new ForeignKeyMeta
                    {
                        FromColumn = part.FromColumn,
                        RefTable = part.RefTable,
                        RefColumn = part.RefColumn,
                        Composite = template.Count > 1,
                        GroupKey = "union#" + identity,
                        Seq = part.Seq,
                        OnDelete = onDelete,
                        OnUpdate = onUpdate
                    });
                }
            }
            return union;
        }

        /// <summary>
        /// فعل FK واحد مدموج ثلاثياً من [الأصل، المحلي، السحابي]؛ null =
        /// القيد غائب في تلك النسخة فلا رأي لها. تغيّر الفعل عن الأصل
        /// باعتماد جانب واحد يُسجَّل تحذيراً (قرار مخطط لا يمر صامتاً)،
        /// وتعارض الجانبين يُحسم بالأكثر تقييداً مع تحذير صريح.
        /// </summary>
        private static string ResolveForeignKeyAction(
            List<string?> actions, string description, string kind,
            List<string> warnings)
        {
            string? baseAction = actions[0];
            string? localAction = actions[1];
            string? cloudAction = actions[2];

            string resolved;
            if (localAction != null && cloudAction != null
                && !string.Equals(localAction, cloudAction, StringComparison.Ordinal))
            {
                if (baseAction != null
                    && string.Equals(localAction, baseAction, StringComparison.Ordinal))
                {
                    resolved = cloudAction;
                }
                else if (baseAction != null
                         && string.Equals(cloudAction, baseAction, StringComparison.Ordinal))
                {
                    resolved = localAction;
                }
                else
                {
                    resolved = ForeignKeyActionRank(localAction)
                               >= ForeignKeyActionRank(cloudAction)
                        ? localAction
                        : cloudAction;
                    warnings.Add(
                        $"قيد المفتاح الخارجي {description} معرّف بـ {kind} مختلف بين النسختين " +
                        $"({localAction} محلياً و{cloudAction} سحابياً" +
                        (baseAction != null ? $" والأصل {baseAction}" : " وبلا أصل مشترك") +
                        $")؛ اعتُمد الأكثر تقييداً {resolved} في الناتج حتى لا تُحذف صفوف " +
                        "أو تُفك روابطها تخميناً، وراجع القيد بعد تحديث الجهازين لنفس الإصدار.");
                    return resolved;
                }
            }
            else
            {
                resolved = localAction ?? cloudAction ?? baseAction ?? "NO ACTION";
            }

            if (baseAction != null
                && !string.Equals(resolved, baseAction, StringComparison.Ordinal))
            {
                warnings.Add(
                    $"قيد المفتاح الخارجي {description} تغيّر {kind} فيه من {baseAction} " +
                    $"في الأصل إلى {resolved} في إحدى النسخ (ترحيل)؛ اعتُمد {resolved} " +
                    "في الناتج وأُعيد إنشاء الجدول به حتى لا يضيع الترحيل بصمت.");
            }
            return resolved;
        }

        /// <summary>فعل FK بصيغة موحدة للمقارنة والكتابة (فارغ = NO ACTION).</summary>
        private static string NormalizeForeignKeyAction(string? action) =>
            string.IsNullOrWhiteSpace(action)
                ? "NO ACTION"
                : action.Trim().ToUpperInvariant();

        /// <summary>ترتيب تقييد أفعال FK: الأعلى يحفظ الصفوف والروابط أكثر.</summary>
        private static int ForeignKeyActionRank(string action) => action switch
        {
            "RESTRICT" => 5,
            "NO ACTION" => 4,
            "SET NULL" => 3,
            "SET DEFAULT" => 2,
            "CASCADE" => 1,
            _ => 0
        };

        // ---------------------------------------------------------------
        // قراءة الصفوف بالأسماء (لا موضعياً أبداً)
        // ---------------------------------------------------------------

        /// <summary>
        /// صفوف جدول من نسخة واحدة مفهرسة بمفتاحها المسلسل، أو null إن غاب الجدول
        /// عن تلك النسخة. الأعمدة تُختار بالاسم من مخطط الاتحاد؛ عمود غائب في هذه
        /// النسخة يُملأ بقيمته الافتراضية المعلنة (كما فعلت الترقية بصفوفها) أو NULL.
        /// </summary>
        private static Dictionary<string, List<Dictionary<string, object?>>>? LoadRows(
            SqliteConnection con, UnionTable table, TableMeta? sideMeta, string sideName)
        {
            if (sideMeta == null)
            {
                return null;
            }

            var presentCols = table.Cols
                .Where(c => sideMeta.FindColumn(c.Name) != null)
                .Select(c => c.Name)
                .ToList();
            string colList = string.Join(", ", presentCols.Select(Quote));

            var rows = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.Ordinal);
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT {colList} FROM {Quote(sideMeta.Name)}";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var col in table.Cols)
                {
                    row[col.Name] = ParseDefaultLiteral(col.DefaultSql);
                }
                for (int i = 0; i < presentCols.Count; i++)
                {
                    row[presentCols[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                }

                string key = RowKey(table, row);
                if (!rows.TryGetValue(key, out var bucket))
                {
                    bucket = new List<Dictionary<string, object?>>();
                    rows[key] = bucket;
                }
                bucket.Add(row);
            }

            if (table.PkColumns.Count > 0)
            {
                var duplicate = rows.FirstOrDefault(kv => kv.Value.Count > 1);
                if (duplicate.Value != null)
                {
                    throw new MergeRefusedException(
                        $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{table.Name}» في النسخة {sideName} " +
                        "يحمل أكثر من صف بنفس المفتاح الأساسي، فلا يمكن مطابقة صفوفه بيقين. راجع تلك النسخة يدوياً.");
                }
            }

            return rows;
        }

        /// <summary>مفتاح صف مسلسل بوسم نوع وطول حتى لا تتصادم قيم مختلفة الشكل.</summary>
        private static string RowKey(UnionTable table, Dictionary<string, object?> row)
        {
            var sb = new StringBuilder();
            var keyCols = table.PkColumns.Count > 0
                ? table.PkColumns
                : table.Cols.Select(c => c.Name).ToList();
            foreach (string col in keyCols)
            {
                AppendKeyPart(sb, row[col]);
            }
            return sb.ToString();
        }

        private static void AppendKeyPart(StringBuilder sb, object? value)
        {
            switch (value)
            {
                case null:
                    sb.Append("N;");
                    break;
                case long l:
                    sb.Append('I').Append(l.ToString(CultureInfo.InvariantCulture)).Append(';');
                    break;
                case double d:
                    sb.Append('R')
                      .Append(BitConverter.DoubleToInt64Bits(d).ToString(CultureInfo.InvariantCulture))
                      .Append(';');
                    break;
                case string s:
                    sb.Append('T').Append(s.Length.ToString(CultureInfo.InvariantCulture))
                      .Append(':').Append(s).Append(';');
                    break;
                case byte[] blob:
                    sb.Append('B').Append(Convert.ToHexString(blob)).Append(';');
                    break;
                default:
                    string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                    sb.Append('T').Append(text.Length.ToString(CultureInfo.InvariantCulture))
                      .Append(':').Append(text).Append(';');
                    break;
            }
        }

        /// <summary>قيمة افتراضية معلنة بسيطة (عدد/نص مقتبس/NULL) كقيمة فعلية، وغيرها NULL.</summary>
        private static object? ParseDefaultLiteral(string? defaultSql)
        {
            if (string.IsNullOrWhiteSpace(defaultSql))
            {
                return null;
            }
            string sql = defaultSql.Trim();
            if (string.Equals(sql, "NULL", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (sql.Length >= 2 && sql[0] == '\'' && sql[^1] == '\'')
            {
                return sql[1..^1].Replace("''", "'");
            }
            if (long.TryParse(sql, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
            {
                return l;
            }
            if (double.TryParse(sql, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            {
                return d;
            }
            return null;
        }

        // ---------------------------------------------------------------
        // دمج جدول واحد
        // ---------------------------------------------------------------

        private static List<MergedRow> MergeTable(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>>? baseRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? localRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? cloudRowsOrNull,
            List<MergeConflictRecord> conflicts,
            List<string> warnings,
            out Dictionary<long, long> remap,
            ref TableStats stats)
        {
            remap = new Dictionary<long, long>();
            var empty = new Dictionary<string, List<Dictionary<string, object?>>>();
            var baseRows = baseRowsOrNull ?? empty;
            // جدول غائب في جانب: ذلك الجانب لم يعدّله (لا حذف جماعي صامت)
            var localRows = localRowsOrNull ?? baseRows;
            var cloudRows = cloudRowsOrNull ?? baseRows;

            // عمود غائب في جانب يملك الجدول (نسخة أقدم/مستعادة): ذلك الجانب لا رأي
            // له في العمود، فقيم صفوف الأصل عنده هي قيم الأصل نفسها — لا قيمة
            // افتراضية تبدو تعديلاً يمسح العمود من الناتج بصمت. الصفوف المضافة
            // في ذلك الجانب تبقى بقيمتها الافتراضية فلا أصل لها.
            NormalizeAbsentColumns(table, baseRows, localRows, table.Local);
            NormalizeAbsentColumns(table, baseRows, cloudRows, table.Cloud);

            if (table.PkColumns.Count == 0)
            {
                return MergeTableWithoutPk(table, baseRows, localRows, cloudRows, warnings, ref stats);
            }

            string pk = table.PkColumns.Count == 1 ? table.PkColumns[0] : string.Empty;
            var cmpCols = table.Cols
                .Where(c => !table.PkColumns.Contains(c.Name, StringComparer.OrdinalIgnoreCase)
                            && !StampColumns.Contains(c.Name)
                            && !c.Generated)
                .Select(c => c.Name)
                .ToList();

            MergedRow Wrap(Dictionary<string, object?> row, string source)
            {
                var merged = new MergedRow { KeyText = KeyText(table, row) };
                foreach (var col in table.Cols)
                {
                    merged.Cells[col.Name] = new Cell { Value = row[col.Name], Source = source };
                }
                return merged;
            }

            bool Changed(Dictionary<string, object?> a, Dictionary<string, object?> b)
            {
                foreach (string c in cmpCols)
                {
                    if (!ValuesEqual(a[c], b[c]))
                    {
                        return true;
                    }
                }
                return false;
            }

            var mergedByKey = new Dictionary<string, MergedRow>(StringComparer.Ordinal);

            // --- صفوف موجودة في الأصل ---
            foreach (string key in baseRows.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var brow = baseRows[key][0];
                bool inLocal = localRows.TryGetValue(key, out var localBucket);
                bool inCloud = cloudRows.TryGetValue(key, out var cloudBucket);
                var lrow = inLocal ? localBucket![0] : null;
                var crow = inCloud ? cloudBucket![0] : null;

                if (inLocal && inCloud)
                {
                    var outRow = new MergedRow { KeyText = KeyText(table, brow) };
                    foreach (var col in table.Cols)
                    {
                        string c = col.Name;
                        if (table.PkColumns.Contains(c, StringComparer.OrdinalIgnoreCase) || col.Generated)
                        {
                            outRow.Cells[c] = new Cell { Value = brow[c], Source = "base" };
                            continue;
                        }
                        if (StampColumns.Contains(c))
                        {
                            // أحدث طابع من الجانبين، لا طابع الأصل القديم
                            outRow.Cells[c] = new Cell
                            {
                                Value = LaterStamp(lrow![c], crow![c]) ?? brow[c],
                                Source = "base"
                            };
                            continue;
                        }
                        object? b = brow[c], l = lrow![c], v = crow![c];
                        if (ValuesEqual(l, v))
                        {
                            bool bothChanged = !ValuesEqual(l, b);
                            outRow.Cells[c] = new Cell
                            {
                                Value = l,
                                Source = bothChanged ? "local" : "base",
                                BothChangedSame = bothChanged,
                                BaseValue = b
                            };
                        }
                        else if (ValuesEqual(l, b))
                        {
                            outRow.Cells[c] = new Cell { Value = v, Source = "cloud", BaseValue = b };
                        }
                        else if (ValuesEqual(v, b))
                        {
                            outRow.Cells[c] = new Cell { Value = l, Source = "local", BaseValue = b };
                        }
                        else
                        {
                            conflicts.Add(new MergeConflictRecord
                            {
                                TableName = table.Name,
                                RowKey = KeyText(table, brow),
                                FieldName = c,
                                BaseValue = ValueToText(b),
                                LocalValue = ValueToText(l),
                                CloudValue = ValueToText(v)
                            });
                            outRow.Cells[c] = new Cell { Value = b, Source = "base", BaseValue = b };
                        }
                    }
                    mergedByKey[key] = outRow;
                }
                else if (inLocal) // حُذف في السحابة
                {
                    if (Changed(lrow!, brow))
                    {
                        conflicts.Add(new MergeConflictRecord
                        {
                            TableName = table.Name,
                            RowKey = KeyText(table, brow),
                            FieldName = RowConflictFieldName,
                            BaseValue = RowToJson(brow, table.Cols),
                            LocalValue = RowToJson(lrow!, table.Cols),
                            CloudValue = DeletedMarker
                        });
                        mergedByKey[key] = Wrap(brow, "base");
                    }
                    else
                    {
                        stats.Deleted++; // لم يُمس محلياً ← الحذف يكسب، الصف يسقط
                    }
                }
                else if (inCloud) // حُذف محلياً
                {
                    if (Changed(crow!, brow))
                    {
                        conflicts.Add(new MergeConflictRecord
                        {
                            TableName = table.Name,
                            RowKey = KeyText(table, brow),
                            FieldName = RowConflictFieldName,
                            BaseValue = RowToJson(brow, table.Cols),
                            LocalValue = DeletedMarker,
                            CloudValue = RowToJson(crow!, table.Cols)
                        });
                        mergedByKey[key] = Wrap(brow, "base");
                    }
                    else
                    {
                        stats.Deleted++;
                    }
                }
                else
                {
                    stats.Deleted++; // حُذف في الجانبين
                }
            }

            // --- صفوف أُضيفت بعد الأصل ---
            var localAdds = localRows.Keys.Where(k => !baseRows.ContainsKey(k))
                .OrderBy(k => k, StringComparer.Ordinal).ToList();
            var cloudAdds = cloudRows.Keys.Where(k => !baseRows.ContainsKey(k))
                .OrderBy(k => k, StringComparer.Ordinal).ToList();

            foreach (string key in localAdds)
            {
                mergedByKey[key] = Wrap(localRows[key][0], "local");
                stats.LocalAdds++;
            }

            var usedIds = new HashSet<long>();
            if (table.IsIntPk)
            {
                foreach (var row in mergedByKey.Values)
                {
                    if (row.Cells[pk].Value is long id)
                    {
                        usedIds.Add(id);
                    }
                }
            }
            long nextFresh = usedIds.Count > 0 ? usedIds.Max() + 1 : 1;

            foreach (string key in cloudAdds)
            {
                stats.CloudAdds++;
                var cloudRow = cloudRows[key][0];
                if (!mergedByKey.TryGetValue(key, out var existing))
                {
                    mergedByKey[key] = Wrap(cloudRow, "cloud");
                    if (table.IsIntPk && cloudRow[pk] is long addedId)
                    {
                        usedIds.Add(addedId);
                    }
                    continue;
                }

                // إضافة-إضافة بنفس المفتاح
                if (!Changed(cloudRow, RowValues(existing)) && !Changed(RowValues(existing), cloudRow))
                {
                    continue; // الصف نفسه أُضيف في الجانبين: نسخة واحدة تكفي
                }

                if (table.IsIntPk && cloudRow[pk] is long collidedId)
                {
                    // تصادم معرفات: المحلي يحتفظ بالمعرف والسحابي يُعاد ترقيمه
                    while (usedIds.Contains(nextFresh))
                    {
                        nextFresh++;
                    }
                    remap[collidedId] = nextFresh;
                    var row = Wrap(cloudRow, "cloud");
                    row.Cells[pk] = new Cell { Value = nextFresh, Source = "cloud" };
                    row.KeyText = nextFresh.ToString(CultureInfo.InvariantCulture);
                    mergedByKey[RowKey(table, RowValues(row))] = row;
                    usedIds.Add(nextFresh);
                    nextFresh++;
                    stats.Remapped++;
                }
                else
                {
                    // مفتاح نصي/مركب لا يُعاد ترقيمه: يبقى المحلي ويُسجَّل السحابي
                    // كاملاً في تعارض ليحسمه المستخدم — لا فقد صامت
                    conflicts.Add(new MergeConflictRecord
                    {
                        TableName = table.Name,
                        RowKey = KeyText(table, cloudRow),
                        FieldName = RowConflictFieldName,
                        BaseValue = null,
                        LocalValue = RowToJson(RowValues(existing), table.Cols),
                        CloudValue = RowToJson(cloudRow, table.Cols)
                    });
                }
            }

            return mergedByKey.Values
                .OrderBy(r => r.KeyText, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// دمج سجل تدقيق البيانات إلحاقيًا صريحًا (بند 6،
        /// توصية سند: GUID وحده لا يكفي):
        /// - بوابة مخطط: جدول موجود بلا أعمدة السلسلة المطلوبة
        ///   (Id/DeviceId/SegmentId/Sequence/PrevHash/Hash)
        ///   يرفض الدمج كله صراحة بدل اتحاد أعمى.
        /// - الاتحاد بالـ GUID من النسخ الثلاث: سطر في أي نسخة
        ///   يبقى، وحذفه من نسخة (استعادة قديمة/عبث) لا يمحوه.
        /// - نفس GUID بمحتوى مختلف في نسختين = تعديل سطر
        ///   تدقيق: رفض صريح، لا اختيار صامت لأي نسخة.
        /// - نفس جهاز/مقطع/تسلسل بـ GUIDين مختلفين = تفرع
        ///   سلسلة: رفض صريح.
        /// - غياب الجدول في نسخة (إصدار أقدم) = لا أسطر منها،
        ///   مع تحذير، لا حذف لأسطر النسخ الأخرى.
        /// </summary>
        private static List<MergedRow> MergeAppendOnlyGuidTable(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>>? baseRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? localRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? cloudRowsOrNull,
            List<string> warnings,
            ref TableStats stats)
        {
            bool isAudit = string.Equals(table.Name, AuditEntriesTable,
                StringComparison.OrdinalIgnoreCase);
            string[] required = isAudit
                ? new[] { "Id", "DeviceId", "SegmentId", "Sequence", "PrevHash", "Hash" }
                : new[] { "Id" };
            foreach (string column in required)
            {
                if (table.FindColumn(column) == null)
                    throw new MergeRefusedException(
                        "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                        $"جدول إلحاقي «{table.Name}» ينقصه عمود " +
                        $"«{column}» اللازم لدمج إلحاقي موثوق (بوابة مخطط). " +
                        "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
            if (baseRowsOrNull == null || localRowsOrNull == null
                || cloudRowsOrNull == null)
                warnings.Add(
                    $"جدول «{table.Name}» الإلحاقي غائب في إحدى النسخ (إصدار أقدم غالبًا)؛ " +
                    "دُمجت أسطر النسخ الموجودة اتحادًا ولم يُحذف أي سطر.");

            int localAdds = 0, cloudAdds = 0;
            var byId = new Dictionary<string, (Dictionary<string, object?> Row, string Source)>(
                StringComparer.OrdinalIgnoreCase);
            void Absorb(
                Dictionary<string, List<Dictionary<string, object?>>>? rows,
                string source, bool countAdds)
            {
                if (rows == null)
                    return;
                foreach (var bucket in rows.Values)
                {
                    foreach (var row in bucket)
                    {
                        string id = ValueToText(row["Id"]) ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(id))
                            throw new MergeRefusedException(
                                "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                                $"سطر في «{table.Name}» بلا معرّف GUID، فلا يمكن دمجه " +
                                "إلحاقيًا بيقين.");
                        if (!byId.TryGetValue(id, out var existing))
                        {
                            byId[id] = (row, source);
                            if (countAdds && source == "local")
                                localAdds++;
                            if (countAdds && source == "cloud")
                                cloudAdds++;
                            continue;
                        }
                        foreach (var col in table.Cols)
                        {
                            if (col.Generated)
                                continue;
                            if (!ValuesEqual(existing.Row[col.Name], row[col.Name]))
                                throw new MergeRefusedException(
                                    "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                                    (isAudit
                                        ? $"سطر سجل التدقيق {id} موجود بمحتوى مختلف "
                                        : $"سطر «{table.Name}» {id} موجود بمحتوى مختلف ") +
                                    $"في عمود «{col.Name}» بين النسخ — سطر تدقيق " +
                                    "عُدّل بعد تسجيله، ولا يُختار أي محتوى صامتًا. " +
                                    "راجع النسختين يدويًا.");
                        }
                    }
                }
            }
            Absorb(baseRowsOrNull, "base", countAdds: false);
            int baseCount = byId.Count;
            Absorb(localRowsOrNull, "local", countAdds: true);
            Absorb(cloudRowsOrNull, "cloud", countAdds: true);
            _ = baseCount;
            stats.LocalAdds += localAdds;
            stats.CloudAdds += cloudAdds;

            // تفرع سلسلة التدقيق فقط: نفس جهاز/مقطع/تسلسل بسطرين مختلفين
            if (isAudit)
            {
            var sequenceOwners = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var (id, (row, _)) in byId)
            {
                string slot = string.Join("|",
                    ValueToText(row["DeviceId"]) ?? string.Empty,
                    ValueToText(row["SegmentId"]) ?? string.Empty,
                    ValueToText(row["Sequence"]) ?? string.Empty);
                if (sequenceOwners.TryGetValue(slot, out string? owner)
                    && !string.Equals(owner, id,
                        StringComparison.OrdinalIgnoreCase))
                    throw new MergeRefusedException(
                        "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                        "تفرّعت سلسلة سجل تدقيق جهاز واحد عند التسلسل " +
                        $"{ValueToText(row["Sequence"])} بسطرين مختلفين " +
                        $"({owner} و{id})، فلا يمكن اعتماد أي فرع صامتًا.");
                sequenceOwners[slot] = id;
            }

            }
            return byId.Values
                .Select(v =>
                {
                    var merged = new MergedRow
                    {
                        KeyText = ValueToText(v.Row["Id"]) ?? string.Empty
                    };
                    foreach (var col in table.Cols)
                        merged.Cells[col.Name] = new Cell
                        {
                            Value = v.Row[col.Name],
                            Source = v.Source
                        };
                    return merged;
                })
                .OrderBy(r => r.KeyText, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// جدول بلا مفتاح أساسي: هوية الصف هي محتواه كاملاً، والدمج بعدّ النسخ
        /// المتماثلة: merged = local + cloud − base لكل محتوى مميز.
        /// </summary>
        private static List<MergedRow> MergeTableWithoutPk(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>> baseRows,
            Dictionary<string, List<Dictionary<string, object?>>> localRows,
            Dictionary<string, List<Dictionary<string, object?>>> cloudRows,
            List<string> warnings,
            ref TableStats stats)
        {
            var merged = new List<MergedRow>();
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string key in baseRows.Keys.Concat(localRows.Keys).Concat(cloudRows.Keys))
            {
                keys.Add(key);
            }

            foreach (string key in keys)
            {
                int baseCount = baseRows.TryGetValue(key, out var b) ? b.Count : 0;
                int localCount = localRows.TryGetValue(key, out var l) ? l.Count : 0;
                int cloudCount = cloudRows.TryGetValue(key, out var c) ? c.Count : 0;

                int mergedCount;
                if (localCount == cloudCount)
                {
                    mergedCount = localCount;
                }
                else if (localCount == baseCount)
                {
                    mergedCount = cloudCount;
                }
                else if (cloudCount == baseCount)
                {
                    mergedCount = localCount;
                }
                else
                {
                    // الجانبان غيّرا العدد باتجاهين مختلفين: الأكبر يحفظ البيانات
                    mergedCount = Math.Max(localCount, cloudCount);
                    warnings.Add(
                        $"جدول «{table.Name}» بلا مفتاح أساسي وتغيّر عدد صفوف متماثلة فيه من الجانبين " +
                        $"({baseCount} في الأصل، {localCount} محلياً، {cloudCount} سحابياً)؛ أُبقي العدد الأكبر حتى لا تضيع صفوف.");
                }

                if (mergedCount > baseCount)
                {
                    stats.LocalAdds += Math.Max(0, Math.Min(localCount, mergedCount) - baseCount);
                    stats.CloudAdds += Math.Max(0, mergedCount - Math.Max(baseCount, localCount));
                }
                else if (mergedCount < baseCount)
                {
                    stats.Deleted += baseCount - mergedCount;
                }

                var sample = (l?.FirstOrDefault() ?? c?.FirstOrDefault() ?? b?.FirstOrDefault())!;
                string source = localCount > baseCount ? "local" : cloudCount > baseCount ? "cloud" : "base";
                for (int i = 0; i < mergedCount; i++)
                {
                    var row = new MergedRow { KeyText = KeyText(table, sample) };
                    foreach (var col in table.Cols)
                    {
                        row.Cells[col.Name] = new Cell { Value = sample[col.Name], Source = source };
                    }
                    merged.Add(row);
                }
            }

            return merged;
        }

        private static void NormalizeAbsentColumns(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>> baseRows,
            Dictionary<string, List<Dictionary<string, object?>>> sideRows,
            TableMeta? sideMeta)
        {
            if (sideMeta == null || ReferenceEquals(sideRows, baseRows))
            {
                return;
            }
            var absentCols = table.Cols
                .Where(c => sideMeta.FindColumn(c.Name) == null)
                .Select(c => c.Name)
                .ToList();
            if (absentCols.Count == 0)
            {
                return;
            }
            foreach (var (key, bucket) in sideRows)
            {
                if (!baseRows.TryGetValue(key, out var baseBucket))
                {
                    continue;
                }
                foreach (string col in absentCols)
                {
                    bucket[0][col] = baseBucket[0][col];
                }
            }
        }

        private static Dictionary<string, object?> RowValues(MergedRow row) =>
            row.Cells.ToDictionary(kv => kv.Key, kv => kv.Value.Value, StringComparer.OrdinalIgnoreCase);

        private static string KeyText(UnionTable table, Dictionary<string, object?> row)
        {
            if (table.PkColumns.Count == 0)
            {
                return RowToJson(row, table.Cols);
            }
            return string.Join("|", table.PkColumns.Select(c => ValueToText(row[c]) ?? "NULL"));
        }

        private static object? LaterStamp(object? a, object? b)
        {
            if (a == null) return b;
            if (b == null) return a;
            return string.CompareOrdinal(ValueToText(a), ValueToText(b)) >= 0 ? a : b;
        }

        // ---------------------------------------------------------------
        // إصلاح الروابط بعد إعادة الترقيم
        // ---------------------------------------------------------------

        /// <summary>
        /// خلية فازت من جانب السحابة وتشير إلى صف سحابي أُعيد ترقيمه يجب أن تتبع
        /// إعادة الترقيم، أياً كان نوع الرابط: مفتاح خارجي معلن، رابط بلا FK مسجل،
        /// رابط متعدد الأشكال، أو عمود ‎*Id يطابق جدولاً بالاصطلاح. خلايا المحلي/
        /// الأصل تحتفظ بقيمتها (تشير إلى صفوف احتفظت بمعرفاتها). ورابط غيّره
        /// الجانبان للقيمة نفسها لكنها أُعيد ترقيمها سحابياً يعني صفين مختلفين،
        /// فيتحول لتعارض مسجل بقيمة الأصل. ورابط مجهول الهدف قيمته أُعيد ترقيمها
        /// في جدول ما يرفض الدمج صراحة بدل توجيهه لصف آخر بصمت.
        /// </summary>
        /// <summary>
        /// إزالة تكرار الإشعارات بمفتاح طبيعي: النوع والعنوان والنص
        /// والكيان المرتبط (بعد إصلاح روابطه) ورابط الإجراء
        /// والمستخدم المستهدف ووقت التذكير والتعليق والبيانات
        /// الإضافية. إشعار مجدول وُلّد على الجهازين قبل المزامنة
        /// يصل بمعرفين مختلفين فيبدو إشعارين؛ يُبقى واحد: المقروء
        /// أولًا (حالة القراءة لا تضيع)، ثم الأقدم إنشاءً، ثم
        /// الأصغر معرفًا، وتُدمج أعلام الإرسال لسطح المكتب.
        /// تاريخ الإنشاء وحده ليس جزءًا من المفتاح لأن لحظة
        /// التوليد تختلف بين الجهازين حتمًا.
        /// </summary>
        private static int DeduplicateNotifications(
            List<UnionTable> tables,
            Dictionary<string, List<MergedRow>> mergedAll,
            List<string> warnings)
        {
            var table = tables.FirstOrDefault(t =>
                string.Equals(t.Name, "Notifications", StringComparison.OrdinalIgnoreCase));
            if (table == null || !mergedAll.TryGetValue(table.Name, out var rows)
                || rows.Count < 2)
                return 0;

            string[] keyColumns =
            {
                "Type", "Title", "Message", "RelatedEntityType",
                "RelatedEntityId", "ActionUrl", "TargetUser",
                "ReminderDate", "Comment", "AdditionalData"
            };
            // مخطط أقدم بلا أعمدة المفتاح الأساسية: لا تخمين
            if (table.FindColumn("Title") == null
                || table.FindColumn("Message") == null
                || table.FindColumn("Type") == null)
                return 0;
            var presentKeyColumns = keyColumns
                .Where(c => table.FindColumn(c) != null).ToList();

            string NaturalKey(MergedRow row) => string.Join("\u001f",
                presentKeyColumns.Select(c =>
                    ValueToText(row.Cells.TryGetValue(c, out var cell)
                        ? cell.Value : null) ?? "\u0000"));
            bool IsRead(MergedRow row) =>
                row.Cells.TryGetValue("IsRead", out var cell)
                && cell.Value is long read && read != 0;
            string CreatedAt(MergedRow row) =>
                ValueToText(row.Cells.TryGetValue("CreatedAt", out var cell)
                    ? cell.Value : null) ?? string.Empty;
            long Id(MergedRow row) =>
                row.Cells.TryGetValue("Id", out var cell)
                && cell.Value is long id ? id : long.MaxValue;

            var kept = new List<MergedRow>();
            int removed = 0;
            foreach (var group in rows.GroupBy(NaturalKey))
            {
                var ordered = group
                    .OrderByDescending(IsRead)
                    .ThenBy(CreatedAt, StringComparer.Ordinal)
                    .ThenBy(Id)
                    .ToList();
                var keeper = ordered[0];
                foreach (var duplicate in ordered.Skip(1))
                {
                    removed++;
                    // أعلام الإرسال: أُرسل من أي نسخة = أُرسل
                    foreach (string flag in new[]
                             { "IsDesktopNotificationSent", "IsReminderSent" })
                    {
                        if (keeper.Cells.TryGetValue(flag, out var keeperCell)
                            && duplicate.Cells.TryGetValue(flag, out var dupCell)
                            && dupCell.Value is long sent && sent != 0)
                        {
                            keeperCell.Value = 1L;
                        }
                    }
                    if (keeper.Cells.TryGetValue(
                            "DesktopNotificationSentAt", out var keeperAt)
                        && keeperAt.Value == null
                        && duplicate.Cells.TryGetValue(
                            "DesktopNotificationSentAt", out var dupAt))
                    {
                        keeperAt.Value = dupAt.Value;
                    }
                }
                kept.Add(keeper);
            }

            if (removed == 0)
                return 0;
            mergedAll[table.Name] = kept
                .OrderBy(r => r.KeyText, StringComparer.Ordinal).ToList();
            warnings.Add(
                $"أُزيل {removed} إشعار مكرر عند الدمج (نفس الإشعار وُلّد على الجهازين) " +
                "وأُبقيت نسخة واحدة بحالة قراءتها.");
            return removed;
        }

        private static void FixLinksAfterRemap(
            List<UnionTable> tables,
            Dictionary<string, List<MergedRow>> mergedAll,
            Dictionary<string, Dictionary<long, long>> remaps,
            List<MergeConflictRecord> conflicts,
            List<string> warnings)
        {
            if (remaps.Values.All(r => r.Count == 0))
            {
                return;
            }

            var tableByName = tables.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
            bool IdWasRemappedSomewhere(long id) => remaps.Values.Any(r => r.ContainsKey(id));

            foreach (var table in tables)
            {
                foreach (var row in mergedAll[table.Name])
                {
                    foreach (var col in table.Cols)
                    {
                        if (table.PkColumns.Contains(col.Name, StringComparer.OrdinalIgnoreCase) || col.Generated)
                        {
                            continue;
                        }
                        var cell = row.Cells[col.Name];
                        if (cell.Source != "cloud" && !cell.BothChangedSame)
                        {
                            continue;
                        }

                        // رابط مضمّن في نص: ActionUrl إشعار بصيغة Page?id=N
                        if (string.Equals(table.Name, "Notifications", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(col.Name, "ActionUrl", StringComparison.OrdinalIgnoreCase)
                            && cell.Value is string url)
                        {
                            FixNotificationActionUrl(table, row, cell, url, remaps, conflicts, warnings);
                            continue;
                        }

                        if (!TryGetIdValue(cell.Value, out long id))
                        {
                            continue;
                        }

                        var (targetTable, knownSafe) = ResolveLinkTarget(table, col.Name, row, tableByName);

                        if (targetTable != null
                            && remaps.TryGetValue(targetTable, out var rmap)
                            && rmap.TryGetValue(id, out long newId))
                        {
                            if (cell.BothChangedSame)
                            {
                                conflicts.Add(new MergeConflictRecord
                                {
                                    TableName = table.Name,
                                    RowKey = row.KeyText,
                                    FieldName = col.Name,
                                    BaseValue = ValueToText(cell.BaseValue),
                                    LocalValue = ValueToText(cell.Value),
                                    CloudValue = ValueToText(cell.Value)
                                });
                                cell.Value = cell.BaseValue;
                                cell.Source = "base";
                                cell.BothChangedSame = false;
                            }
                            else
                            {
                                cell.Value = newId;
                            }
                            continue;
                        }

                        if (targetTable == null && !knownSafe && IdWasRemappedSomewhere(id)
                            && IsIdLikeColumn(col.Name))
                        {
                            if (cell.BothChangedSame)
                            {
                                conflicts.Add(new MergeConflictRecord
                                {
                                    TableName = table.Name,
                                    RowKey = row.KeyText,
                                    FieldName = col.Name,
                                    BaseValue = ValueToText(cell.BaseValue),
                                    LocalValue = ValueToText(cell.Value),
                                    CloudValue = ValueToText(cell.Value)
                                });
                                cell.Value = cell.BaseValue;
                                cell.Source = "base";
                                cell.BothChangedSame = false;
                                continue;
                            }
                            throw new MergeRefusedException(
                                $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: العمود «{col.Name}» في جدول «{table.Name}» " +
                                $"يحمل قيمة ({id}) أُعيد ترقيمها في جدول آخر أثناء الدمج، ولا يمكن تحديد الجدول الذي يشير إليه هذا العمود بيقين، " +
                                "فإبقاؤه كما هو قد يوجّهه إلى صف آخر بصمت. راجع النسختين يدوياً أو حدّث البرنامج على الجهازين ثم أعد المزامنة.");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// هدف رابط عمود: (جدول الهدف، هل الهدف معروف وآمن بلا إعادة ترقيم).
        /// الهدف null مع knownSafe=false يعني رابطاً محتملاً مجهول الهدف.
        /// </summary>
        private static (string? TargetTable, bool KnownSafe) ResolveLinkTarget(
            UnionTable table,
            string column,
            MergedRow row,
            Dictionary<string, UnionTable> tableByName)
        {
            // مفتاح خارجي معلن أحادي العمود يشير لمفتاح الجدول المرجعي
            foreach (var fk in table.Fks)
            {
                if (fk.Composite
                    || !string.Equals(fk.FromColumn, column, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!tableByName.TryGetValue(fk.RefTable, out var refTable))
                {
                    return (null, true); // هدف خارج جداول الدمج: لا إعادة ترقيم تمسه
                }
                if (fk.RefColumn == null
                    || (refTable.PkColumns.Count == 1
                        && string.Equals(fk.RefColumn, refTable.PkColumns[0], StringComparison.OrdinalIgnoreCase)))
                {
                    return (refTable.Name, false);
                }
                return (null, true); // يشير لعمود فريد غير المفتاح: قيمته لا تُعاد ترقيمها
            }

            string registryKey = table.Name + "." + column;
            if (SoftLinks.TryGetValue(registryKey, out string? softTarget))
            {
                return (softTarget, false);
            }

            if (ConditionalSoftLinks.TryGetValue(registryKey, out var conditional))
            {
                string? discriminator = row.Cells.TryGetValue(conditional.Discriminator, out var discCell)
                    ? ValueToText(discCell.Value)
                    : null;
                if (discriminator != null
                    && conditional.Targets.TryGetValue(discriminator, out string? conditionalTarget))
                {
                    return (conditionalTarget, false);
                }
                return (null, false); // مميِّز غير معروف: لا تخمين
            }

            // اصطلاح التسمية: ClientId ← Clients، CategoryId ← Categories
            if (IsIdLikeColumn(column))
            {
                string stem = column[..^2];
                foreach (string candidate in new[]
                         {
                             stem,
                             stem + "s",
                             stem.EndsWith("y", StringComparison.OrdinalIgnoreCase)
                                 ? stem[..^1] + "ies"
                                 : stem + "es"
                         })
                {
                    if (tableByName.TryGetValue(candidate, out var conventionTarget))
                    {
                        return (conventionTarget.Name, false);
                    }
                }
            }

            return (null, false);
        }

        private static bool IsIdLikeColumn(string column) =>
            !NonLinkIdColumns.Contains(column)
            && column.Length > 2
            && (column.EndsWith("Id", StringComparison.Ordinal)
                || column.EndsWith("ID", StringComparison.Ordinal));

        private static bool TryGetIdValue(object? value, out long id)
        {
            switch (value)
            {
                case long l:
                    id = l;
                    return true;
                case string s when long.TryParse(s.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long parsed):
                    id = parsed;
                    return true;
                default:
                    id = 0;
                    return false;
            }
        }

        private static void FixNotificationActionUrl(
            UnionTable table,
            MergedRow row,
            Cell cell,
            string url,
            Dictionary<string, Dictionary<long, long>> remaps,
            List<MergeConflictRecord> conflicts,
            List<string> warnings)
        {
            int queryIndex = url.IndexOf('?');
            if (queryIndex < 0)
            {
                return;
            }
            string page = url[..queryIndex];
            if (!NotificationActionUrlTargets.TryGetValue(page, out string? targetTable))
            {
                return; // صفحة غير معروفة: لا تُمس ولا تُخمَّن
            }

            string[] pairs = url[(queryIndex + 1)..].Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string[] parts = pairs[i].Split('=', 2);
                if (parts.Length != 2
                    || !parts[0].Equals("id", StringComparison.OrdinalIgnoreCase)
                    || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
                    || !remaps.TryGetValue(targetTable, out var rmap)
                    || !rmap.TryGetValue(id, out long newId))
                {
                    continue;
                }

                if (cell.BothChangedSame)
                {
                    conflicts.Add(new MergeConflictRecord
                    {
                        TableName = table.Name,
                        RowKey = row.KeyText,
                        FieldName = "ActionUrl",
                        BaseValue = ValueToText(cell.BaseValue),
                        LocalValue = url,
                        CloudValue = url
                    });
                    cell.Value = cell.BaseValue;
                    cell.Source = "base";
                    cell.BothChangedSame = false;
                    return;
                }

                pairs[i] = parts[0] + "=" + newId.ToString(CultureInfo.InvariantCulture);
                cell.Value = page + "?" + string.Join("&", pairs);
                return;
            }
        }

        // ---------------------------------------------------------------
        // كتابة الناتج
        // ---------------------------------------------------------------

        private static void WriteMergedTable(
            SqliteConnection outCon, SqliteTransaction tx, UnionTable table,
            List<MergedRow> mergedRows, MergeResult result)
        {
            if (table.NeedsRecreate)
            {
                RecreateTableWithUnionSchema(outCon, tx, table, result.Warnings);
            }
            else
            {
                using var del = outCon.CreateCommand();
                del.Transaction = tx;
                del.CommandText = $"DELETE FROM {Quote(table.Name)}";
                del.ExecuteNonQuery();
            }

            var insertCols = table.Cols.Where(c => !c.Generated).Select(c => c.Name).ToList();
            string colList = string.Join(", ", insertCols.Select(Quote));
            string placeholders = string.Join(", ", insertCols.Select((_, i) => "@p" + i));
            using var insert = outCon.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = $"INSERT INTO {Quote(table.Name)} ({colList}) VALUES ({placeholders})";
            for (int i = 0; i < insertCols.Count; i++)
            {
                insert.Parameters.Add(new SqliteParameter("@p" + i, DBNull.Value));
            }

            foreach (var row in mergedRows)
            {
                for (int i = 0; i < insertCols.Count; i++)
                {
                    insert.Parameters[i].Value = row.Cells[insertCols[i]].Value ?? DBNull.Value;
                }
                insert.ExecuteNonQuery();
                result.RowsWritten++;
            }

            if (table.NeedsRecreate)
            {
                // فهارس الاتحاد بعد إدخال الصفوف: فشل فهرس فريد بسبب صفوف مدموجة
                // مكررة يرفض الدمج صراحة (يلتقطه Merge) بدل إسقاط الفهرس بصمت
                foreach (string indexSql in table.Indexes.Values)
                {
                    using var indexCmd = outCon.CreateCommand();
                    indexCmd.Transaction = tx;
                    indexCmd.CommandText = indexSql;
                    indexCmd.ExecuteNonQuery();
                }
            }

            // إبقاء عدّادات AUTOINCREMENT متقدمة عن المحتوى المدموج
            if (table.IsIntPk && TableExists(outCon, tx, "sqlite_sequence"))
            {
                using var seq = outCon.CreateCommand();
                seq.Transaction = tx;
                seq.CommandText =
                    $"DELETE FROM sqlite_sequence WHERE name = @name; " +
                    $"INSERT INTO sqlite_sequence (name, seq) " +
                    $"SELECT @name, COALESCE(MAX({Quote(table.PkColumns[0])}), 0) FROM {Quote(table.Name)}";
                seq.Parameters.AddWithValue("@name", table.Name);
                seq.ExecuteNonQuery();
            }
        }

        private static void RecreateTableWithUnionSchema(
            SqliteConnection outCon, SqliteTransaction tx, UnionTable table, List<string> warnings)
        {
            if (table.Cols.Any(c => c.Generated))
            {
                throw new MergeRefusedException(
                    $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{table.Name}» يحمل عموداً مولّداً " +
                    "واختلف مخططه بين النسخ، فلا يمكن إعادة إنشائه بمخطط موحّد دون مخاطرة بفقد تعريف العمود. " +
                    "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
            foreach (var side in new[] { table.Base, table.Local, table.Cloud })
            {
                if (side != null && side.Sql.Contains("CHECK", StringComparison.OrdinalIgnoreCase))
                {
                    throw new MergeRefusedException(
                        $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{table.Name}» يحمل قيد CHECK " +
                        "واختلف مخططه بين النسخ، فإعادة إنشائه قد تسقط القيد بصمت. " +
                        "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
                }
                if (side != null && side.Sql.Contains("COLLATE", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(
                        $"جدول «{table.Name}» أُعيد إنشاؤه بمخطط موحّد وقد لا تنتقل إليه ترتيبات COLLATE " +
                        "المعلنة في إحدى النسخ؛ البيانات نفسها محفوظة كاملة.");
                    break;
                }
            }

            using (var drop = outCon.CreateCommand())
            {
                drop.Transaction = tx;
                drop.CommandText = $"DROP TABLE IF EXISTS {Quote(table.Name)}";
                drop.ExecuteNonQuery();
            }

            var definitions = new List<string>();
            foreach (var col in table.Cols)
            {
                var sb = new StringBuilder(Quote(col.Name));
                if (col.Type.Length > 0)
                {
                    sb.Append(' ').Append(col.Type);
                }
                if (table.PkColumns.Count == 1
                    && string.Equals(col.Name, table.PkColumns[0], StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(" PRIMARY KEY");
                    if (table.Autoincrement && table.IsIntPk)
                    {
                        sb.Append(" AUTOINCREMENT");
                    }
                }
                else if (col.NotNull)
                {
                    sb.Append(" NOT NULL");
                }
                if (!string.IsNullOrWhiteSpace(col.DefaultSql))
                {
                    sb.Append(" DEFAULT ").Append(col.DefaultSql);
                }
                definitions.Add(sb.ToString());
            }
            if (table.PkColumns.Count > 1)
            {
                definitions.Add($"PRIMARY KEY ({string.Join(", ", table.PkColumns.Select(Quote))})");
            }
            foreach (var unique in table.UniqueConstraints)
            {
                definitions.Add($"UNIQUE ({string.Join(", ", unique.Select(Quote))})");
            }
            foreach (var fkGroup in table.Fks.GroupBy(f => f.GroupKey))
            {
                var parts = fkGroup.OrderBy(f => f.Seq).ToList();
                string fromCols = string.Join(", ", parts.Select(f => Quote(f.FromColumn)));
                string refTable = parts[0].RefTable;
                // الفعل جزء من تعريف القيد: إسقاطه عند إعادة الإنشاء كان
                // يحوّل CASCADE/RESTRICT/SET NULL إلى NO ACTION بصمت
                string actions =
                    ForeignKeyActionSql("ON DELETE", parts[0].OnDelete, table.Name)
                    + ForeignKeyActionSql("ON UPDATE", parts[0].OnUpdate, table.Name);
                if (parts.All(f => f.RefColumn != null))
                {
                    string refCols = string.Join(", ", parts.Select(f => Quote(f.RefColumn!)));
                    definitions.Add(
                        $"FOREIGN KEY ({fromCols}) REFERENCES {Quote(refTable)} ({refCols}){actions}");
                }
                else
                {
                    definitions.Add(
                        $"FOREIGN KEY ({fromCols}) REFERENCES {Quote(refTable)}{actions}");
                }
            }

            string ddl = $"CREATE TABLE {Quote(table.Name)} ({string.Join(", ", definitions)})"
                         + (table.WithoutRowId && table.PkColumns.Count > 0 ? " WITHOUT ROWID" : string.Empty);
            using var create = outCon.CreateCommand();
            create.Transaction = tx;
            create.CommandText = ddl;
            create.ExecuteNonQuery();
        }

        /// <summary>
        /// نص فعل FK في DDL إعادة الإنشاء. NO ACTION هو الافتراضي فيُحذف،
        /// وغيره يُكتب صراحة. فعل خارج قائمة SQLite المعروفة يرفض الدمج
        /// بدل كتابة نص مخطط غير موثوق في DDL الناتج.
        /// </summary>
        private static string ForeignKeyActionSql(
            string kind, string action, string tableName)
        {
            switch (action)
            {
                case "NO ACTION":
                    return string.Empty;
                case "RESTRICT":
                case "SET NULL":
                case "SET DEFAULT":
                case "CASCADE":
                    return $" {kind} {action}";
                default:
                    throw new MergeRefusedException(
                        $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{tableName}» " +
                        $"يحمل فعل مفتاح خارجي غير معروف ({kind} {action})، فلا يمكن إعادة " +
                        "إنشائه دون مخاطرة بتغيير سلوك الحذف/التحديث. " +
                        "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
        }

        /// <summary>عروض ومشغلات أي نسخة تنتقل للناتج؛ تعريف مختلف لنفس الاسم يُحذَّر منه.</summary>
        private static void SyncViewsAndTriggers(
            SqliteConnection outCon, SqliteTransaction tx,
            SchemaSnapshot baseSchema, SchemaSnapshot localSchema, SchemaSnapshot cloudSchema,
            List<string> warnings)
        {
            var viewSql = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in new[] { baseSchema, cloudSchema, localSchema })
            {
                foreach (var (name, sql) in snapshot.Views)
                {
                    if (viewSql.TryGetValue(name, out string? existing)
                        && !string.Equals(existing, sql, StringComparison.Ordinal))
                    {
                        warnings.Add(
                            $"العرض «{name}» معرّف بصيغ مختلفة بين النسخ؛ أُبقيت صيغة النسخة المحلية في الناتج.");
                    }
                    viewSql[name] = sql;
                }
            }
            foreach (var (name, sql) in viewSql)
            {
                using var drop = outCon.CreateCommand();
                drop.Transaction = tx;
                drop.CommandText = $"DROP VIEW IF EXISTS {Quote(name)}";
                drop.ExecuteNonQuery();
                using var create = outCon.CreateCommand();
                create.Transaction = tx;
                create.CommandText = sql;
                create.ExecuteNonQuery();
            }

            var triggerSql = new Dictionary<string, (string Table, string Sql)>(StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in new[] { baseSchema, cloudSchema, localSchema })
            {
                foreach (var (name, trigger) in snapshot.Triggers)
                {
                    if (triggerSql.TryGetValue(name, out var existing)
                        && !string.Equals(existing.Sql, trigger.Sql, StringComparison.Ordinal))
                    {
                        warnings.Add(
                            $"المشغل «{name}» معرّف بصيغ مختلفة بين النسخ؛ أُبقيت صيغة النسخة المحلية في الناتج.");
                    }
                    triggerSql[name] = trigger;
                }
            }
            foreach (var (name, trigger) in triggerSql)
            {
                using var drop = outCon.CreateCommand();
                drop.Transaction = tx;
                drop.CommandText = $"DROP TRIGGER IF EXISTS {Quote(name)}";
                drop.ExecuteNonQuery();
                using var create = outCon.CreateCommand();
                create.Transaction = tx;
                create.CommandText = trigger.Sql;
                create.ExecuteNonQuery();
            }
        }

        // ---------------------------------------------------------------
        // جداول داخلية باتحاد الصفوف
        // ---------------------------------------------------------------

        /// <summary>_SyncMeta: اتحاد المفاتيح، المحلي أولوية، وهوية متباينة تُحذَّر.</summary>
        private static void MergeInternalKeyValueTable(
            SqliteConnection outCon, SqliteTransaction tx, string tableName,
            SqliteConnection baseCon, SqliteConnection localCon, SqliteConnection cloudCon,
            List<string> warnings)
        {
            var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            bool anySide = false;
            foreach (var con in new[] { baseCon, cloudCon, localCon })
            {
                if (!TableExists(con, null, tableName))
                {
                    continue;
                }
                anySide = true;
                using var cmd = con.CreateCommand();
                cmd.CommandText = $"SELECT \"Key\", \"Value\" FROM {Quote(tableName)}";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string key = reader.GetString(0);
                    string? value = reader.IsDBNull(1) ? null : reader.GetString(1);
                    merged[key] = value;
                    if (string.Equals(key, "DatabaseId", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(value))
                    {
                        identities.Add(value);
                    }
                }
            }
            if (!anySide)
            {
                return;
            }
            if (identities.Count > 1)
            {
                warnings.Add(
                    "هوية سلالة قاعدة البيانات مختلفة بين النسخ المدموجة؛ أُبقيت هوية النسخة المحلية في الناتج. " +
                    "راجع أن النسخ من نفس قاعدة البيانات قبل اعتماد الناتج.");
            }

            EnsureSimpleTable(outCon, tx, tableName,
                $"CREATE TABLE {Quote(tableName)} (\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)");
            using (var clear = outCon.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = $"DELETE FROM {Quote(tableName)}";
                clear.ExecuteNonQuery();
            }
            using var insert = outCon.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = $"INSERT INTO {Quote(tableName)} (\"Key\", \"Value\") VALUES (@k, @v)";
            var pKey = insert.Parameters.Add(new SqliteParameter("@k", DBNull.Value));
            var pValue = insert.Parameters.Add(new SqliteParameter("@v", DBNull.Value));
            foreach (var (key, value) in merged)
            {
                pKey.Value = key;
                pValue.Value = (object?)value ?? DBNull.Value;
                insert.ExecuteNonQuery();
            }
        }

        /// <summary>__EFMigrationsHistory: اتحاد الترحيلات حتى لا تُعاد ترقية مطبقة أصلاً.</summary>
        private static void MergeMigrationsHistory(
            SqliteConnection outCon, SqliteTransaction tx,
            SqliteConnection baseCon, SqliteConnection localCon, SqliteConnection cloudCon,
            List<string> warnings)
        {
            var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
            bool anySide = false;
            foreach (var con in new[] { baseCon, cloudCon, localCon })
            {
                if (!TableExists(con, null, MigrationsHistoryTable))
                {
                    continue;
                }
                anySide = true;
                using var cmd = con.CreateCommand();
                cmd.CommandText =
                    $"SELECT \"MigrationId\", \"ProductVersion\" FROM {Quote(MigrationsHistoryTable)}";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string migrationId = reader.GetString(0);
                    string? productVersion = reader.IsDBNull(1) ? null : reader.GetString(1);
                    if (!merged.TryGetValue(migrationId, out string? existing)
                        || CompareVersions(productVersion, existing) > 0)
                    {
                        merged[migrationId] = productVersion;
                    }
                }
            }
            if (!anySide)
            {
                return;
            }

            EnsureSimpleTable(outCon, tx, MigrationsHistoryTable,
                $"CREATE TABLE {Quote(MigrationsHistoryTable)} " +
                "(\"MigrationId\" TEXT NOT NULL PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL)");
            using (var clear = outCon.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = $"DELETE FROM {Quote(MigrationsHistoryTable)}";
                clear.ExecuteNonQuery();
            }
            using var insert = outCon.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText =
                $"INSERT INTO {Quote(MigrationsHistoryTable)} (\"MigrationId\", \"ProductVersion\") VALUES (@id, @v)";
            var pId = insert.Parameters.Add(new SqliteParameter("@id", DBNull.Value));
            var pVersion = insert.Parameters.Add(new SqliteParameter("@v", DBNull.Value));
            foreach (var (migrationId, productVersion) in merged.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                pId.Value = migrationId;
                pVersion.Value = (object?)productVersion ?? string.Empty;
                insert.ExecuteNonQuery();
            }
        }

        private static int CompareVersions(string? a, string? b)
        {
            bool aOk = Version.TryParse(a, out var versionA);
            bool bOk = Version.TryParse(b, out var versionB);
            if (aOk && bOk) return versionA!.CompareTo(versionB);
            if (aOk) return 1;
            if (bOk) return -1;
            return string.CompareOrdinal(a, b);
        }

        private static void CopyMigrationsLockIfMissing(
            SqliteConnection outCon, SqliteTransaction tx,
            SqliteConnection baseCon, SqliteConnection localCon, SqliteConnection cloudCon)
        {
            if (TableExists(outCon, tx, MigrationsLockTable))
            {
                return;
            }
            foreach (var con in new[] { localCon, cloudCon, baseCon })
            {
                if (!TableExists(con, null, MigrationsLockTable))
                {
                    continue;
                }
                EnsureSimpleTable(outCon, tx, MigrationsLockTable,
                    $"CREATE TABLE {Quote(MigrationsLockTable)} (\"Id\" INTEGER NOT NULL PRIMARY KEY)");
                using var cmd = con.CreateCommand();
                cmd.CommandText = $"SELECT \"Id\" FROM {Quote(MigrationsLockTable)}";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    using var insert = outCon.CreateCommand();
                    insert.Transaction = tx;
                    insert.CommandText =
                        $"INSERT OR IGNORE INTO {Quote(MigrationsLockTable)} (\"Id\") VALUES (@id)";
                    insert.Parameters.AddWithValue("@id", reader.GetValue(0));
                    insert.ExecuteNonQuery();
                }
                return;
            }
        }

        private static void EnsureSimpleTable(
            SqliteConnection con, SqliteTransaction tx, string tableName, string createSql)
        {
            if (TableExists(con, tx, tableName))
            {
                return;
            }
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = createSql;
            cmd.ExecuteNonQuery();
        }

        private static void WriteConflicts(
            SqliteConnection outCon, SqliteTransaction tx, List<MergeConflictRecord> conflicts)
        {
            string detectedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            using var insertConflict = outCon.CreateCommand();
            insertConflict.Transaction = tx;
            insertConflict.CommandText =
                $"INSERT INTO \"{ConflictsTableName}\" (TableName, RowKey, FieldName, BaseValue, LocalValue, CloudValue, DetectedUtc, Resolved) " +
                "VALUES (@table, @key, @field, @base, @local, @cloud, @utc, 0)";
            var pTable = insertConflict.Parameters.Add(new SqliteParameter("@table", DBNull.Value));
            var pKey = insertConflict.Parameters.Add(new SqliteParameter("@key", DBNull.Value));
            var pField = insertConflict.Parameters.Add(new SqliteParameter("@field", DBNull.Value));
            var pBase = insertConflict.Parameters.Add(new SqliteParameter("@base", DBNull.Value));
            var pLocal = insertConflict.Parameters.Add(new SqliteParameter("@local", DBNull.Value));
            var pCloud = insertConflict.Parameters.Add(new SqliteParameter("@cloud", DBNull.Value));
            insertConflict.Parameters.Add(new SqliteParameter("@utc", detectedUtc));

            foreach (var conflict in conflicts)
            {
                pTable.Value = conflict.TableName;
                pKey.Value = conflict.RowKey;
                pField.Value = conflict.FieldName;
                pBase.Value = (object?)conflict.BaseValue ?? DBNull.Value;
                pLocal.Value = (object?)conflict.LocalValue ?? DBNull.Value;
                pCloud.Value = (object?)conflict.CloudValue ?? DBNull.Value;
                insertConflict.ExecuteNonQuery();
            }
        }

        // ---------------------------------------------------------------
        // قراءة المخطط
        // ---------------------------------------------------------------

        private static SchemaSnapshot LoadSchema(SqliteConnection con)
        {
            var snapshot = new SchemaSnapshot();
            var tableSql = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT type, name, tbl_name, sql FROM sqlite_master " +
                    "WHERE sql IS NOT NULL ORDER BY name";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string type = reader.GetString(0);
                    string name = reader.GetString(1);
                    string tblName = reader.GetString(2);
                    string sql = reader.GetString(3);
                    switch (type)
                    {
                        case "table":
                            tableSql[name] = sql;
                            break;
                        case "view":
                            snapshot.Views[name] = sql;
                            break;
                        case "trigger":
                            snapshot.Triggers[name] = (tblName, sql);
                            break;
                    }
                }
            }

            foreach (var (table, sql) in tableSql)
            {
                var meta = new TableMeta
                {
                    Name = table,
                    Sql = sql,
                    WithoutRowId = sql.Contains("WITHOUT ROWID", StringComparison.OrdinalIgnoreCase)
                };

                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA table_xinfo({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        meta.Cols.Add(new ColumnMeta
                        {
                            Name = reader.GetString(1),
                            Type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            NotNull = reader.GetInt64(3) != 0,
                            DefaultSql = reader.IsDBNull(4) ? null : reader.GetString(4),
                            PkOrdinal = (int)reader.GetInt64(5),
                            Generated = reader.GetInt64(6) is 2 or 3
                        });
                    }
                }

                using (var cmd = con.CreateCommand())
                {
                    // foreign_key_list: id, seq, table, from, to, on_update,
                    // on_delete, match — الفعلان جزء من تعريف القيد لا زخرفة
                    cmd.CommandText = $"PRAGMA foreign_key_list({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    var groupSizes = new Dictionary<long, int>();
                    var rawFks = new List<(long Id, int Seq, string RefTable, string From,
                        string? To, string OnUpdate, string OnDelete)>();
                    while (reader.Read())
                    {
                        long id = reader.GetInt64(0);
                        rawFks.Add((
                            id,
                            (int)reader.GetInt64(1),
                            reader.GetString(2),
                            reader.GetString(3),
                            reader.IsDBNull(4) ? null : reader.GetString(4),
                            NormalizeForeignKeyAction(
                                reader.IsDBNull(5) ? null : reader.GetString(5)),
                            NormalizeForeignKeyAction(
                                reader.IsDBNull(6) ? null : reader.GetString(6))));
                        groupSizes[id] = groupSizes.TryGetValue(id, out int count) ? count + 1 : 1;
                    }
                    foreach (var fk in rawFks)
                    {
                        meta.Fks.Add(new ForeignKeyMeta
                        {
                            FromColumn = fk.From,
                            RefTable = fk.RefTable,
                            RefColumn = fk.To,
                            Composite = groupSizes[fk.Id] > 1,
                            GroupKey = table + "#" + fk.Id.ToString(CultureInfo.InvariantCulture),
                            Seq = fk.Seq,
                            OnDelete = fk.OnDelete,
                            OnUpdate = fk.OnUpdate
                        });
                    }
                }

                // فهارس معلنة وقيود UNIQUE
                var indexRows = new List<(string Name, string Origin)>();
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA index_list({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        indexRows.Add((reader.GetString(1), reader.GetString(3)));
                    }
                }
                foreach (var (indexName, origin) in indexRows)
                {
                    if (origin == "u")
                    {
                        var uniqueCols = new List<string>();
                        using var cmd = con.CreateCommand();
                        cmd.CommandText = $"PRAGMA index_info({Quote(indexName)})";
                        using var reader = cmd.ExecuteReader();
                        while (reader.Read())
                        {
                            if (!reader.IsDBNull(2))
                            {
                                uniqueCols.Add(reader.GetString(2));
                            }
                        }
                        if (uniqueCols.Count > 0)
                        {
                            meta.UniqueConstraints.Add(uniqueCols);
                        }
                    }
                    else if (origin == "c")
                    {
                        using var cmd = con.CreateCommand();
                        cmd.CommandText =
                            "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = @name";
                        cmd.Parameters.AddWithValue("@name", indexName);
                        if (cmd.ExecuteScalar() is string indexSql)
                        {
                            meta.Indexes[indexName] = indexSql;
                        }
                    }
                }

                snapshot.Tables[table] = meta;
            }

            return snapshot;
        }

        private static bool TableExists(SqliteConnection con, SqliteTransaction? tx, string name)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
            cmd.Parameters.AddWithValue("@name", name);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }

        private static void EnsureConflictsTable(SqliteConnection con, SqliteTransaction tx)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                $"CREATE TABLE IF NOT EXISTS \"{ConflictsTableName}\" (" +
                "Id INTEGER PRIMARY KEY, " +
                "TableName TEXT, RowKey TEXT, FieldName TEXT, " +
                "BaseValue TEXT, LocalValue TEXT, CloudValue TEXT, " +
                "DetectedUtc TEXT, Resolved INTEGER DEFAULT 0)";
            cmd.ExecuteNonQuery();
        }

        // ---------------------------------------------------------------
        // مقارنة القيم وتحويلها
        // ---------------------------------------------------------------

        internal static bool ValuesEqual(object? a, object? b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;

            if (a is byte[] blobA && b is byte[] blobB)
            {
                return blobA.SequenceEqual(blobB);
            }

            bool aNumeric = a is long or double or float;
            bool bNumeric = b is long or double or float;
            if (aNumeric && bNumeric)
            {
                if (a is long la && b is long lb)
                {
                    return la == lb;
                }
                return Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture);
            }

            if (a is string sa && b is string sb)
            {
                return string.Equals(sa, sb, StringComparison.Ordinal);
            }

            return a.Equals(b);
        }

        /// <summary>تحويل قيمة إلى نص بثقافة ثابتة لحفظها في جدول التعارضات (BLOB ← base64).</summary>
        internal static string? ValueToText(object? value)
        {
            return value switch
            {
                null => null,
                byte[] blob => Convert.ToBase64String(blob),
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                float f => f.ToString("R", CultureInfo.InvariantCulture),
                long l => l.ToString(CultureInfo.InvariantCulture),
                string s => s,
                _ => Convert.ToString(value, CultureInfo.InvariantCulture)
            };
        }

        /// <summary>لقطة JSON لصف كامل (تُستخدم في تعارضات __ROW__).</summary>
        private static string RowToJson(Dictionary<string, object?> row, List<ColumnMeta> cols)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
            {
                writer.WriteStartObject();
                foreach (var col in cols)
                {
                    writer.WritePropertyName(col.Name);
                    WriteJsonValue(writer, row[col.Name]);
                }
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void WriteJsonValue(Utf8JsonWriter writer, object? value)
        {
            switch (value)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case long l:
                    writer.WriteNumberValue(l);
                    break;
                case double d when double.IsNaN(d) || double.IsInfinity(d):
                    writer.WriteStringValue(d.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case double d:
                    writer.WriteNumberValue(d);
                    break;
                case float f:
                    writer.WriteNumberValue(f);
                    break;
                case string s:
                    writer.WriteStringValue(s);
                    break;
                case byte[] blob:
                    writer.WriteStringValue(Convert.ToBase64String(blob));
                    break;
                case bool boolean:
                    writer.WriteBooleanValue(boolean);
                    break;
                default:
                    writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
            }
        }

        // ---------------------------------------------------------------
        // اتصالات
        // ---------------------------------------------------------------

        private static SqliteConnection OpenReadOnly(string path)
        {
            var con = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(path));
            con.Open();
            return con;
        }

        private static SqliteConnection OpenReadWrite(string path)
        {
            var con = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(path));
            con.Open();
            return con;
        }

        private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static void TryDeleteQuiet(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // تجاهل — التنظيف لا يجب أن يوقف الدمج
            }
        }
    }
}
