using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>فرق حقل واحد في سطر تدقيق.</summary>
    public sealed class AuditFieldChange
    {
        public string Field { get; set; } = string.Empty;
        public string? Old { get; set; }
        public string? New { get; set; }
        /// <summary>حقل مالي (مبلغ/سعر/أتعاب...) يُبرز في العرض.</summary>
        public bool IsMoney { get; set; }
    }

    /// <summary>
    /// التقاط تدقيق تغييرات البيانات من طبقة الحفظ المركزية
    /// (بند 6، توصيات سند قبل التنفيذ):
    /// - قائمة مراقبة صريحة للكيانات المالية والأساسية، لا كل
    ///   الجداول (إشعارات/مهام/قوالب ضوضاء خارجة بتوثيق).
    /// - القيم القديمة من OriginalValues للكيان المتتبع، وقراءة
    ///   GetDatabaseValues عند الحاجة فقط: كيان منفصل وصل
    ///   بـUpdate() قيمه الأصلية تساوي الحالية فتخفي التغيير
    ///   (درس حارس الأرشفة). زمن الالتقاط يُقاس ويُحفظ في
    ///   <see cref="LastCaptureMilliseconds"/> للمراجعة.
    /// - فروق حقول فقط، وحذف بلقطة صف كاملة، ومعرّف ارتباط
    ///   واحد لحفظ واحد يربط المرايا المحاسبية بأصلها.
    /// - أسرار لا تدخل أبدًا (PasswordHash وأي Password/Secret/
    ///   Token/Key يُحجب)، وهاتف/رقم بطاقة يُقنَّعان جزئيًا،
    ///   وثنائيات تُسجل بحجمها لا بمحتواها، واقتطاع معلن لا صامت.
    /// - تعديل مراقب بلا مستخدم جلسة وبلا نطاق نظامي مسبب
    ///   يُرفض حفظه كله بعد قيام جلسة في العملية أو على قاعدة
    ///   المكتب الحية؛ قبل أول دخول على قاعدة غير حية (بذر/
    ///   اختبار) يُسجل كمصدر نظامي صريح لا مستخدم وهمي.
    /// - فشل كتابة سطر التدقيق يفشل الحفظ المالي كله (معاملة
    ///   واحدة في AppDbContext): لا تغيير بلا سجل صامتًا.
    /// مسارات SQL الصريح خارج SaveChanges (دمج مزامنة، حسم
    /// تعارض، كتابة AI بسجلها) لا يلتقطها هذا الالتقاط؛ أحداثها
    /// الصريحة في سجل الجهاز، ودمج جدول التدقيق نفسه إلحاقي.
    /// </summary>
    public static class DataAuditService
    {
        /// <summary>زمن آخر التقاط بالملي ثانية (قياس أداء موثق).</summary>
        public static double LastCaptureMilliseconds { get; private set; }

        /// <summary>عدد أسطر آخر التقاط.</summary>
        public static int LastCaptureCount { get; private set; }

        private static readonly HashSet<Type> AuditedTypes = new()
        {
            typeof(Client), typeof(Transaction),
            typeof(TreasuryTransaction), typeof(TreasuryAccount),
            typeof(OfficeExpense),
            typeof(SupplierOrContractor), typeof(PurchaseInvoice),
            typeof(PurchaseInvoiceItem), typeof(SupplierPayment),
            typeof(Employee), typeof(EmployeeFile), typeof(User),
            typeof(Engineer),
            typeof(ProfessionalLicenseContract),
            typeof(ProfessionalSupervisionContract),
            typeof(LandLicenseContract), typeof(SupervisionContract),
            typeof(SupervisionItem), typeof(ContractPayment),
            typeof(NewContract),
            typeof(Partner), typeof(PartnerSharePeriod),
            typeof(PartnerProjectMembership), typeof(PartnerDistribution),
            typeof(PartnerDistributionLine), typeof(PartnerCurrentEntry),
            typeof(LicenseCostItem), typeof(LicenseCity),
            typeof(LicenseActivity), typeof(ClientModelConfiguration),
            typeof(SiteProject), typeof(SiteProjectExpense),
            typeof(SupervisionFeeAccrual), typeof(SupervisionFeeCollection),
            typeof(MaterialReservation), typeof(MaterialReservationPayment),
            typeof(MaterialMovement),
            // تخطيط تدفق نقدي (بند 9): ضبط تاريخ/يقين/استبعاد
            // وبنود يدوية أحداث تخطيط حساسة تُدقَّق كغيرها
            typeof(CashFlowPlanItem),
            // ملاحظات التسليم (بند 10، ثغرة سند 2): الملاحظة
            // وأحداثها وتقريرها المولّد ومسح توقيعه تدخل سجل
            // بند 6 — انتقالات البند واعتماده الاستثنائي وتجاوز
            // تحذير المانع كلها ظاهرة في التدقيق لا في شاشتها فقط
            typeof(SiteNote), typeof(SiteNoteEvent),
            typeof(SnagReport), typeof(SnagReportSignature),
            // أوامر التغيير (بند 7، مراجعة سند): الأمر وبنوده
            // وأحداثه باعتمادها الاستثنائي وتأكيد أتعابها في
            // سجل بند 6 — الثنائيات بحجمها لا بمحتواها أصلًا
            typeof(ChangeOrder), typeof(ChangeOrderLine),
            typeof(ChangeOrderEvent),
            // انتهاء المستندات (بند 11) وعروض الموردين
            // (بند 13): السجل والطلب والعرض وسطوره وأحداثهما
            // باعتمادها الذاتي في سجل بند 6؛ رقم المستند
            // يُقنَّع كرقم البطاقة
            typeof(DocumentExpiry), typeof(DocumentExpiryEvent),
            typeof(SupplierQuoteRequest), typeof(SupplierQuote),
            typeof(SupplierQuoteLine), typeof(SupplierQuoteEvent),
            // مستخلصات مقاولين BOQ (بند 8): الاتفاق وبنوده
            // والمستخلص وسطوره وخصوماته وفاتورته المستقلة
            // وإشعارها الدائن وسجل احتجازه وأحداثه باعتمادها
            // الذاتي في سجل بند 6 لا في شاشتها فقط
            typeof(ContractorAgreement), typeof(BoqLine),
            typeof(ProgressCertificate), typeof(CertificateLine),
            typeof(CertificateDeduction),
            typeof(ContractorCertificateInvoice),
            typeof(RetentionEvent), typeof(CertificateEvent),
            typeof(CertificatePaymentAllocation),
            // اتحاد الملاك إدارة مستمرة (ci/owners-service):
            // اتحاد ووحدات وخطط رسوم ومطالبات وأسطرها وسدادات
            // ومصروفات صندوق — مال ملاك يديره المكتب فكل تغيير
            // فيه بسجل بند 6، وهاتف المالك يُقنَّع كغيره
            typeof(OwnersAssociation), typeof(OwnersUnit),
            typeof(OwnersFeePlan), typeof(OwnersCharge),
            typeof(OwnersChargeLine), typeof(OwnersPayment),
            typeof(OwnersExpense),
            // مقدم خدمة: طرف مستقل بأجر ومدفوع — كل تغيير فيه
            // بسجل بند 6، وهاتفه يُقنَّع كغيره
            typeof(ServiceProvider),
            typeof(ServiceProviderAssignment),
            typeof(ServiceProviderPayment),
            // CRM خطة 4 (موجة 2، 69-75): أنشطة الفرصة
            // والعرض وتغيير المرحلة أسطر تدقيق داخل قاعدة
            // البيانات في معاملة الحفظ نفسها، لا ملف جانبي
            typeof(Plan4CrmOpportunityEntity),
            typeof(Plan4CrmFollowUpEntity),
            typeof(Plan4CrmOpportunityStageChangeEntity),
            typeof(Plan4CrmOfferEntity),
            typeof(Plan4CrmOfferLineEntity)
        };

        private static readonly Dictionary<Type, string> EntityLabels = new()
        {
            [typeof(Client)] = "عميل",
            [typeof(Transaction)] = "معاملة عميل",
            [typeof(TreasuryTransaction)] = "حركة خزينة",
            [typeof(TreasuryAccount)] = "حساب خزينة",
            [typeof(OfficeExpense)] = "مصروف مكتب",
            [typeof(SupplierOrContractor)] = "مورد/مقاول",
            [typeof(PurchaseInvoice)] = "فاتورة شراء",
            [typeof(PurchaseInvoiceItem)] = "بند فاتورة شراء",
            [typeof(SupplierPayment)] = "دفعة مورد",
            [typeof(Employee)] = "موظف",
            [typeof(EmployeeFile)] = "ملف موظف",
            [typeof(User)] = "مستخدم",
            [typeof(Engineer)] = "مهندس",
            [typeof(ProfessionalLicenseContract)] = "عقد ترخيص",
            [typeof(ProfessionalSupervisionContract)] = "عقد إشراف",
            [typeof(LandLicenseContract)] = "عقد ترخيص أرض",
            [typeof(SupervisionContract)] = "عقد إشراف",
            [typeof(SupervisionItem)] = "بند إشراف",
            [typeof(ContractPayment)] = "دفعة عقد",
            [typeof(NewContract)] = "عقد",
            [typeof(Partner)] = "شريك",
            [typeof(PartnerSharePeriod)] = "فترة حصص شركاء",
            [typeof(PartnerProjectMembership)] = "عضوية شريك بمشروع",
            [typeof(PartnerDistribution)] = "توزيع أرباح",
            [typeof(PartnerDistributionLine)] = "سطر توزيع أرباح",
            [typeof(PartnerCurrentEntry)] = "قيد جارٍ لشريك",
            [typeof(LicenseCostItem)] = "بند تكاليف ترخيص",
            [typeof(LicenseCity)] = "مدينة ترخيص",
            [typeof(LicenseActivity)] = "نشاط ترخيص",
            [typeof(ClientModelConfiguration)] = "نموذج عميل",
            [typeof(SiteProject)] = "مشروع موقع",
            [typeof(SiteProjectExpense)] = "مصروف مشروع موقع",
            [typeof(SupervisionFeeAccrual)] = "استحقاق أتعاب إشراف",
            [typeof(SupervisionFeeCollection)] = "تحصيل أتعاب إشراف",
            [typeof(MaterialReservation)] = "حجز خامات",
            [typeof(MaterialReservationPayment)] = "دفعة حجز خامات",
            [typeof(MaterialMovement)] = "حركة خامات",
            [typeof(CashFlowPlanItem)] = "بند تدفق نقدي متوقع",
            [typeof(SiteNote)] = "ملاحظة موقع/بند تسليم",
            [typeof(SiteNoteEvent)] = "حدث بند تسليم",
            [typeof(SnagReport)] = "تقرير قائمة تسليم",
            [typeof(SnagReportSignature)] = "مسح توقيع تقرير تسليم",
            [typeof(ChangeOrder)] = "أمر تغيير",
            [typeof(ChangeOrderLine)] = "بند أمر تغيير",
            [typeof(ChangeOrderEvent)] = "حدث أمر تغيير",
            [typeof(DocumentExpiry)] = "سجل مستند",
            [typeof(DocumentExpiryEvent)] = "حدث سجل مستند",
            [typeof(SupplierQuoteRequest)] = "طلب عروض موردين",
            [typeof(SupplierQuote)] = "عرض مورد",
            [typeof(SupplierQuoteLine)] = "سطر عرض مورد",
            [typeof(SupplierQuoteEvent)] = "حدث طلب عروض موردين",
            [typeof(ContractorAgreement)] = "اتفاق مقاول بجدول كميات",
            [typeof(BoqLine)] = "بند جدول كميات",
            [typeof(ProgressCertificate)] = "مستخلص أعمال بجدول كميات",
            [typeof(CertificateLine)] = "سطر مستخلص",
            [typeof(CertificateDeduction)] = "خصم مستخلص",
            [typeof(ContractorCertificateInvoice)] = "فاتورة مستخلص/إشعار دائن",
            [typeof(RetentionEvent)] = "حدث سجل احتجاز",
            [typeof(CertificateEvent)] = "حدث مستخلص",
            [typeof(CertificatePaymentAllocation)] =
                "تخصيص دفعة مستخلص",
            [typeof(OwnersAssociation)] = "اتحاد ملاك",
            [typeof(OwnersUnit)] = "وحدة اتحاد ملاك",
            [typeof(OwnersFeePlan)] = "خطة رسوم اتحاد ملاك",
            [typeof(OwnersCharge)] = "مطالبة اتحاد ملاك",
            [typeof(OwnersChargeLine)] = "نصيب وحدة في مطالبة اتحاد",
            [typeof(OwnersPayment)] = "سداد وحدة اتحاد ملاك",
            [typeof(OwnersExpense)] = "مصروف صندوق اتحاد ملاك",
            [typeof(ServiceProvider)] = "مقدم خدمة",
            [typeof(ServiceProviderAssignment)] = "خدمة مسندة لمقدم خدمة",
            [typeof(ServiceProviderPayment)] = "مدفوع لمقدم خدمة",
            [typeof(Plan4CrmOpportunityEntity)] = "فرصة CRM",
            [typeof(Plan4CrmFollowUpEntity)] = "متابعة CRM",
            [typeof(Plan4CrmOpportunityStageChangeEntity)] =
                "تغيير مرحلة فرصة CRM",
            [typeof(Plan4CrmOfferEntity)] = "عرض سعر CRM",
            [typeof(Plan4CrmOfferLineEntity)] = "بند عرض سعر CRM"
        };

        public static bool IsAudited(Type type) => AuditedTypes.Contains(type);

        /// <summary>مسودة سطر تدقيق قبل معرفة مفتاح الصف المولّد.</summary>
        internal sealed class Draft
        {
            public EntityEntry Entry = null!;
            public AuditEntry Audit = null!;
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder
                .UnsafeRelaxedJsonEscaping
        };

        // حقول لا تُسجل قيمتها أبدًا مهما كان الكيان
        private static bool IsSecretField(string name) =>
            name.Contains("Password", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Secret", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Token", StringComparison.OrdinalIgnoreCase)
            || name.Contains("ApiKey", StringComparison.OrdinalIgnoreCase)
            || name.Equals("UrbanPassword", StringComparison.OrdinalIgnoreCase);

        private static bool IsMaskedField(string name) =>
            name.Contains("Phone", StringComparison.OrdinalIgnoreCase)
            || name.Contains("IDCard", StringComparison.OrdinalIgnoreCase)
            || name.Contains("NationalId", StringComparison.OrdinalIgnoreCase)
            || name.Equals("DocumentNumber", StringComparison.OrdinalIgnoreCase);

        private static bool IsMoneyField(string name, Type clrType)
        {
            var type = Nullable.GetUnderlyingType(clrType) ?? clrType;
            if (type != typeof(decimal))
                return false;
            return name.Contains("Amount", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Price", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Fee", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Cost", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Balance", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Total", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Salary", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Payment", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Value", StringComparison.OrdinalIgnoreCase);
        }

        // طوابع كتابية تتغير مع كل حفظ فتصنع ضوضاء لا معلومة
        private static bool IsStampField(string name) =>
            name is "UpdatedAtUtc" or "LastModifiedDate" or "UpdatedAt"
                or "LastUpdated" or "LastUpdatedAt";

        internal static string? FormatValue(
            string fieldName, object? value, Type clrType)
        {
            if (IsSecretField(fieldName))
                return value == null ? null : "[محجوب]";
            if (value == null)
                return null;
            string text = value switch
            {
                byte[] bytes => $"[ملف/صورة: {bytes.Length} بايت]",
                decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
                DateTime dt => dt.ToString(
                    "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                bool b => b ? "نعم" : "لا",
                _ => Convert.ToString(value, CultureInfo.InvariantCulture)
                     ?? string.Empty
            };
            if (IsMaskedField(fieldName) && text.Length > 5)
                text = text[..3] + "***" + text[^2..];
            if (text.Length > 500)
                text = text[..500] + "…[مقتطع]";
            return text;
        }

        /// <summary>
        /// هل يحتاج هذا التعديل قراءة قيم القاعدة؟ كيان منفصل
        /// وصل بـUpdate(): كل خصائصه معدّلة وقيمه الأصلية تساوي
        /// الحالية، فالمقارنة بها تخفي كل تغيير. المتتبع الحقيقي
        /// عنده أصل يختلف عن الحالي في حقل واحد على الأقل أو
        /// خصائص غير معدّلة، فتكفي OriginalValues بلا استعلام.
        /// </summary>
        internal static bool NeedsDatabaseValues(EntityEntry entry)
        {
            if (entry.State != EntityState.Modified)
                return false;
            var scalars = entry.Properties
                .Where(p => !p.Metadata.IsPrimaryKey())
                .ToList();
            if (scalars.Count == 0)
                return false;
            bool allModified = scalars.All(p => p.IsModified);
            bool originalEqualsCurrent = scalars.All(p =>
                ValuesEqual(p.OriginalValue, p.CurrentValue));
            return allModified && originalEqualsCurrent;
        }

        private static bool ValuesEqual(object? a, object? b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            if (a is byte[] ba && b is byte[] bb)
                return ba.SequenceEqual(bb);
            return a.Equals(b);
        }

        /// <summary>
        /// سبب اختياري لحفظ واحد (يُضبط حول SaveChanges من
        /// مسار يعرف سببه، مثل حذف بتأكيد المستخدم). لا يُخترع.
        /// </summary>
        private static readonly AsyncLocal<string?> PendingReason = new();

        public static IDisposable BeginReasonScope(string reason)
        {
            string? previous = PendingReason.Value;
            PendingReason.Value = reason;
            return new ReasonScope(previous);
        }

        private sealed class ReasonScope : IDisposable
        {
            private readonly string? _previous;
            private bool _disposed;
            public ReasonScope(string? previous) => _previous = previous;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                PendingReason.Value = _previous;
            }
        }

        private sealed class Actor
        {
            public string Type = "User";
            public string? Username;
            public string? Role;
            public int? UserKey;
            public string? Reason;
        }

        private static Actor ResolveActor(AppDbContext context, bool hasAudited)
        {
            var user = CurrentUser.LoggedInUser;
            if (user != null)
            {
                return new Actor
                {
                    Type = "User",
                    Username = user.Username,
                    Role = user.Role.ToString(),
                    UserKey = user.Id,
                    Reason = PendingReason.Value
                };
            }
            if (PermissionService.IsSystemSaveScope)
            {
                return new Actor
                {
                    Type = "System",
                    Reason = PermissionService.CurrentSystemSaveReason
                             ?? PendingReason.Value
                             ?? "مسار نظامي داخلي"
                };
            }
            if (!hasAudited)
                return new Actor { Type = "System", Reason = "لا تغيير مراقب" };
            // بلا مستخدم وبلا مسار نظامي: الرفض بعد قيام جلسة
            // في العملية أو على قاعدة المكتب الحية، حتى لا يمر
            // تعديل مالي بلا صاحب. قبل أول دخول على قاعدة غير
            // حية (بذر/اختبار/قاعدة تجريبية) مصدر نظامي معلن.
            if (PermissionService.SessionEstablishedInProcess
                || IsLiveDatabase(context))
            {
                throw new InvalidOperationException(
                    "رُفض الحفظ: تعديل على بيانات مالية/أساسية بلا " +
                    "مستخدم مسجل الدخول وبلا مسار نظامي معرّف بسبب. " +
                    "سجّل الدخول ثم أعد المحاولة — لم يُحفظ أي تغيير.");
            }
            return new Actor
            {
                Type = "System",
                Reason = PendingReason.Value
                         ?? "قبل تسجيل الدخول (تهيئة/بذر/قاعدة تجريبية)"
            };
        }

        private static bool IsLiveDatabase(AppDbContext context)
        {
            try
            {
                if (!context.Database.IsRelational())
                    return false;
                string? connectionString =
                    context.Database.GetConnectionString();
                if (string.IsNullOrWhiteSpace(connectionString))
                    return false;
                // PostgreSQL هي قاعدة الإنتاج الأساسية: أي اتصال
                // Npgsql هنا هو قاعدة العميل الحية على السيرفر
                // المُدار، فيجب تدقيق تغييراته لا تجاهلها.
                if (context.Database.ProviderName?.Contains(
                        "Npgsql", StringComparison.OrdinalIgnoreCase)
                    == true)
                    return true;
                var builder = new Microsoft.Data.Sqlite
                    .SqliteConnectionStringBuilder(connectionString);
                if (string.IsNullOrWhiteSpace(builder.DataSource)
                    || builder.DataSource == ":memory:")
                    return false;
                string live = System.IO.Path.GetFullPath(
                    DataMigration.GetDatabasePath());
                string actual = System.IO.Path.GetFullPath(builder.DataSource);
                return string.Equals(live, actual,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static List<EntityEntry> AuditedEntries(AppDbContext context) =>
            context.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added
                        or EntityState.Modified or EntityState.Deleted
                    && IsAudited(e.Entity.GetType()))
                .ToList();

        public static bool HasAuditedChanges(AppDbContext context) =>
            AuditedEntries(context).Count > 0;

        /// <summary>التقاط مسودات أسطر التدقيق لحفظ واحد (متزامن).</summary>
        internal static List<Draft> Capture(AppDbContext context)
        {
            var stopwatch = Stopwatch.StartNew();
            var entries = AuditedEntries(context);
            var actor = ResolveActor(context, entries.Count > 0);
            var drafts = new List<Draft>();
            if (entries.Count == 0)
            {
                LastCaptureMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                LastCaptureCount = 0;
                return drafts;
            }
            string correlationId = Guid.NewGuid().ToString();
            var now = DateTime.UtcNow;
            int offset = (int)TimeZoneInfo.Local
                .GetUtcOffset(now).TotalMinutes;
            foreach (var entry in entries)
            {
                PropertyValues? databaseValues = NeedsDatabaseValues(entry)
                    ? entry.GetDatabaseValues()
                    : null;
                var draft = BuildDraft(entry, databaseValues, actor,
                    correlationId, now, offset);
                if (draft != null)
                    drafts.Add(draft);
            }
            LastCaptureMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
            LastCaptureCount = drafts.Count;
            return drafts;
        }

        /// <summary>التقاط مسودات أسطر التدقيق لحفظ واحد (غير متزامن).</summary>
        internal static async Task<List<Draft>> CaptureAsync(
            AppDbContext context, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var entries = AuditedEntries(context);
            var actor = ResolveActor(context, entries.Count > 0);
            var drafts = new List<Draft>();
            if (entries.Count == 0)
            {
                LastCaptureMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                LastCaptureCount = 0;
                return drafts;
            }
            string correlationId = Guid.NewGuid().ToString();
            var now = DateTime.UtcNow;
            int offset = (int)TimeZoneInfo.Local
                .GetUtcOffset(now).TotalMinutes;
            foreach (var entry in entries)
            {
                PropertyValues? databaseValues = NeedsDatabaseValues(entry)
                    ? await entry.GetDatabaseValuesAsync(cancellationToken)
                    : null;
                var draft = BuildDraft(entry, databaseValues, actor,
                    correlationId, now, offset);
                if (draft != null)
                    drafts.Add(draft);
            }
            LastCaptureMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
            LastCaptureCount = drafts.Count;
            return drafts;
        }

        private static Draft? BuildDraft(
            EntityEntry entry,
            PropertyValues? databaseValues,
            Actor actor,
            string correlationId,
            DateTime nowUtc,
            int offsetMinutes)
        {
            var type = entry.Entity.GetType();
            string label = EntityLabels.TryGetValue(type, out var l)
                ? l
                : type.Name;
            string action = entry.State switch
            {
                EntityState.Added => "Created",
                EntityState.Deleted => "Deleted",
                _ => "Updated"
            };
            var changes = new List<AuditFieldChange>();
            foreach (var property in entry.Properties)
            {
                string name = property.Metadata.Name;
                if (IsStampField(name))
                    continue;
                object? oldValue = entry.State == EntityState.Added
                    ? null
                    : databaseValues != null
                        ? databaseValues[name]
                        : property.OriginalValue;
                object? newValue = entry.State == EntityState.Deleted
                    ? null
                    : property.CurrentValue;
                if (entry.State == EntityState.Modified
                    && ValuesEqual(oldValue, newValue))
                    continue;
                if (entry.State == EntityState.Added && newValue == null)
                    continue;
                if (entry.State == EntityState.Deleted && oldValue == null)
                    continue;
                changes.Add(new AuditFieldChange
                {
                    Field = name,
                    Old = FormatValue(name, oldValue,
                        property.Metadata.ClrType),
                    New = FormatValue(name, newValue,
                        property.Metadata.ClrType),
                    IsMoney = IsMoneyField(name, property.Metadata.ClrType)
                });
            }

            // تعديل بلا أي فرق فعلي (نموذج حفظ بلا تغيير) ليس
            // حدث تدقيق؛ إنشاء/حذف بلا حقول غير فارغة يبقى حدثًا
            if (action == "Updated" && changes.Count == 0)
                return null;
            string summary = BuildSummary(label, action, changes);
            if (summary.Length > 1000)
                summary = summary[..1000] + "…[مقتطع]";
            string changesJson = JsonSerializer.Serialize(changes, JsonOptions);
            if (changesJson.Length > 20000)
            {
                // اقتطاع معلن: نبقي أول فروق كاملة ونعلن الباقي
                var kept = new List<AuditFieldChange>();
                foreach (var change in changes)
                {
                    kept.Add(change);
                    if (JsonSerializer.Serialize(kept, JsonOptions).Length
                        > 19000)
                    {
                        kept.RemoveAt(kept.Count - 1);
                        break;
                    }
                }
                kept.Add(new AuditFieldChange
                {
                    Field = "[مقتطع]",
                    Old = null,
                    New = $"حُذفت {changes.Count - kept.Count} فروق إضافية لطولها",
                    IsMoney = false
                });
                changesJson = JsonSerializer.Serialize(kept, JsonOptions);
            }

            return new Draft
            {
                Entry = entry,
                Audit = new AuditEntry
                {
                    DeviceId = DeviceAuditIdentity.DeviceId,
                    SegmentId = DeviceAuditIdentity.SegmentId,
                    OccurredAtUtc = nowUtc,
                    LocalOffsetMinutes = offsetMinutes,
                    CorrelationId = correlationId,
                    ActorUsername = actor.Username,
                    ActorRole = actor.Role,
                    ActorUserKey = actor.UserKey,
                    ActorType = actor.Type,
                    MachineName = Environment.MachineName,
                    EntityType = type.Name,
                    TableName = entry.Metadata.GetTableName(),
                    // مفتاح الصف يُملأ بعد حفظ البيانات وقبل كتابة
                    // السطر، حتى يحمل المفتاح المولّد الحقيقي
                    EntityKey = string.Empty,
                    Action = action,
                    Summary = summary,
                    ChangesJson = changesJson,
                    Reason = actor.Reason
                }
            };
        }

        private static string BuildSummary(
            string label, string action, List<AuditFieldChange> changes)
        {
            string verb = action switch
            {
                "Created" => "إنشاء",
                "Deleted" => "حذف",
                _ => "تعديل"
            };
            if (changes.Count == 0)
                return $"{verb} {label}";
            var ordered = changes
                .OrderBy(c => c.Field.Contains("Name")
                    || c.Field.Contains("Code")
                    || c.Field.Contains("Amount")
                    || c.Field.Contains("Total") ? 0 : 1)
                .ToList();
            var parts = ordered.Take(4).Select(c =>
                $"{c.Field}: {c.Old ?? "—"} ← {c.New ?? "—"}");
            string more = changes.Count > 4
                ? $" (+{changes.Count - 4} حقول أخرى)"
                : string.Empty;
            return $"{verb} {label}: {string.Join("؛ ", parts)}{more}";
        }

        /// <summary>
        /// إتمام المسودات بعد حفظ البيانات داخل المعاملة نفسها:
        /// مفتاح الصف الحقيقي، ثم التسلسل والسلسلة لكل
        /// جهاز/مقطع بمرجع آخر تسلسل موجود في القاعدة، ثم
        /// إضافة الأسطر للسياق ليحفظها الحفظ الثاني. أي فشل
        /// هنا يرمي فيتراجع الحفظ المالي كله معه.
        /// </summary>
        internal static void CompleteAndAttach(
            AppDbContext context, List<Draft> drafts)
        {
            if (drafts.Count == 0)
                return;
            string deviceId = drafts[0].Audit.DeviceId;
            string segmentId = drafts[0].Audit.SegmentId;
            var last = context.AuditEntries.AsNoTracking()
                .Where(a => a.DeviceId == deviceId
                            && a.SegmentId == segmentId)
                .OrderByDescending(a => a.Sequence)
                .Select(a => new { a.Sequence, a.Hash })
                .FirstOrDefault();
            long sequence = last?.Sequence ?? 0;
            string prevHash = last?.Hash
                ?? DeviceAuditLog.GenesisHash(deviceId, segmentId);
            foreach (var draft in drafts)
            {
                draft.Audit.EntityKey = EntityKeyText(draft.Entry);
                sequence++;
                draft.Audit.Sequence = sequence;
                draft.Audit.PrevHash = prevHash;
                draft.Audit.Hash = ComputeHash(draft.Audit);
                prevHash = draft.Audit.Hash;
                context.AuditEntries.Add(draft.Audit);
            }
        }

        private static string EntityKeyText(EntityEntry entry)
        {
            var key = entry.Metadata.FindPrimaryKey();
            if (key == null)
                return string.Empty;
            return string.Join("|", key.Properties.Select(p =>
                Convert.ToString(
                    entry.Property(p.Name).CurrentValue,
                    CultureInfo.InvariantCulture) ?? string.Empty));
        }

        private static string?[] HashFields(AuditEntry entry) => new[]
        {
            entry.PrevHash, entry.Id, entry.DeviceId, entry.SegmentId,
            entry.Sequence.ToString(CultureInfo.InvariantCulture),
            DateTime.SpecifyKind(entry.OccurredAtUtc, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture),
            entry.LocalOffsetMinutes.ToString(CultureInfo.InvariantCulture),
            entry.CorrelationId,
            entry.ActorUsername,
            entry.ActorRole,
            entry.ActorUserKey?.ToString(CultureInfo.InvariantCulture),
            entry.ActorType,
            entry.MachineName,
            entry.EntityType, entry.TableName,
            entry.EntityKey, entry.Action, entry.Summary,
            entry.ChangesJson, entry.Reason,
        };

        internal static string ComputeHash(AuditEntry entry) =>
            AuditHashChain.Compute(
                "TRIPLEA-DATA-AUDIT-V2", HashFields(entry));

        internal static bool HashMatches(AuditEntry entry) =>
            AuditHashChain.Matches(entry.Hash,
                "TRIPLEA-DATA-AUDIT-V2", HashFields(entry));

        /// <summary>
        /// التحقق من سلاسل تدقيق البيانات لكل جهاز/مقطع موجود:
        /// تسلسل متصل من 1 وبصمات متصلة ومطابقة للمحتوى.
        /// مقطع جهاز لم يزامن بعد غائب أصلًا فليس كسرًا؛ فجوة
        /// داخل مقطع موجود كسر مسمى بمكانه. آخر تسلسل متوقع
        /// لكل مقطع يُعاد في التقرير لتمييز «لم يصل بعد» عند
        /// مقارنة جهازين.
        /// </summary>
        public sealed class ChainReport
        {
            public bool Ok { get; init; }
            public int Checked { get; init; }
            public string? Problem { get; init; }
            /// <summary>آخر تسلسل لكل «جهاز/مقطع» موجود.</summary>
            public IReadOnlyDictionary<string, long> LastSequenceBySegment
            { get; init; } = new Dictionary<string, long>();
        }

        public static ChainReport VerifyChains(
            IEnumerable<AuditEntry> entries)
        {
            var list = entries.ToList();
            var lastBySegment = new Dictionary<string, long>();
            foreach (var segment in list.GroupBy(
                         e => (e.DeviceId, e.SegmentId)))
            {
                long expectedSequence = 1;
                string? expectedPrev = null;
                foreach (var entry in segment.OrderBy(e => e.Sequence))
                {
                    expectedPrev ??= DeviceAuditLog.GenesisHash(
                        entry.DeviceId, entry.SegmentId);
                    string where =
                        $"جهاز {ShortId(entry.DeviceId)} مقطع " +
                        $"{ShortId(entry.SegmentId)} تسلسل {entry.Sequence}";
                    if (entry.Sequence != expectedSequence)
                        return new ChainReport
                        {
                            Ok = false,
                            Checked = list.Count,
                            Problem = $"فجوة في سجل تدقيق البيانات عند " +
                                      $"{where}: المتوقع {expectedSequence} " +
                                      "— حُذف سطر أو لم يصل بعد من جهاز آخر.",
                            LastSequenceBySegment = lastBySegment
                        };
                    if (!string.Equals(entry.PrevHash, expectedPrev,
                            StringComparison.Ordinal))
                        return new ChainReport
                        {
                            Ok = false,
                            Checked = list.Count,
                            Problem = $"انكسرت سلسلة تدقيق البيانات عند {where}.",
                            LastSequenceBySegment = lastBySegment
                        };
                    if (!HashMatches(entry))
                        return new ChainReport
                        {
                            Ok = false,
                            Checked = list.Count,
                            Problem = $"بصمة سطر تدقيق البيانات عند {where} " +
                                      "لا تطابق محتواه — عُدّل بعد تسجيله.",
                            LastSequenceBySegment = lastBySegment
                        };
                    expectedPrev = entry.Hash;
                    expectedSequence++;
                    lastBySegment[$"{entry.DeviceId}/{entry.SegmentId}"] =
                        entry.Sequence;
                }
            }
            return new ChainReport
            {
                Ok = true,
                Checked = list.Count,
                LastSequenceBySegment = lastBySegment
            };
        }

        private static string ShortId(string id) =>
            id.Length > 8 ? id[..8] : id;

        /// <summary>آخر فشل في كتابة مرجع رأس السلسلة، إن حدث.</summary>
        public static string? LastHeadReferenceError { get; private set; }

        /// <summary>
        /// إصلاح مراجعة سند (6): بعد التزام الحفظ يُخزَّن رأس
        /// سلسلة هذا الجهاز/المقطع خارج القاعدة (ملف حالة
        /// سجل الجهاز) حتى تكشف مقارنة التحقق استعادةً قديمة
        /// أرجعت السجل للخلف. فشل الكتابة لا يفشل حفظًا التزم
        /// فعلًا ولا يمر صامتًا: يُحفظ في
        /// <see cref="LastHeadReferenceError"/> والسجل
        /// التشخيصي، والتحقق التالي يقدّم المرجع لما في
        /// القاعدة إن كانت أحدث.
        /// </summary>
        internal static void RecordChainHeadReference(List<Draft> drafts)
        {
            if (drafts.Count == 0)
                return;
            try
            {
                var head = drafts[^1].Audit;
                DeviceAuditIdentity.RecordDataAuditHead(
                    head.DeviceId, head.SegmentId,
                    head.Sequence, head.Hash);
                LastHeadReferenceError = null;
            }
            catch (Exception ex)
            {
                LastHeadReferenceError = ex.Message;
                try
                {
                    RotatingLogService.WriteInfo("DataAudit",
                        "فشل تخزين مرجع رأس سلسلة التدقيق: " + ex.Message);
                }
                catch
                {
                    // السجل التشخيصي نفسه متعذر: الخطأ باقٍ أعلاه
                }
            }
        }

        /// <summary>
        /// التحقق الداخلي زائد مقارنة الرؤوس المخزّنة خارج
        /// القاعدة (إصلاح 6): مقطع غائب كله، أو أعلى تسلسل
        /// فيه أقل من المخزّن، أو بصمة السطر عند التسلسل
        /// المخزّن مختلفة = السجل رجع للخلف (استعادة قديمة
        /// أو حذف ذيل) ولو كانت السلسلة الباقية سليمة داخليًا.
        /// قاعدة أحدث من المرجع ليست مشكلة؛ المستدعي يقدّم
        /// المرجع بعد نجاح التحقق.
        /// </summary>
        public static ChainReport VerifyChains(
            IEnumerable<AuditEntry> entries,
            IReadOnlyDictionary<string, DeviceAuditIdentity.DataAuditHead>
                storedHeads)
        {
            var list = entries.ToList();
            var report = VerifyChains(list);
            if (!report.Ok || storedHeads.Count == 0)
                return report;
            foreach (var head in storedHeads.Values)
            {
                var segment = list
                    .Where(e => e.DeviceId == head.DeviceId
                                && e.SegmentId == head.SegmentId)
                    .ToList();
                string where =
                    $"جهاز {ShortId(head.DeviceId)} مقطع " +
                    $"{ShortId(head.SegmentId)}";
                if (segment.Count == 0)
                    return new ChainReport
                    {
                        Ok = false,
                        Checked = list.Count,
                        Problem = $"سجل تدقيق البيانات رجع للخلف: مقطع " +
                                  $"{where} كان عند التسلسل {head.Sequence} " +
                                  "على هذا الجهاز وغائب كله من القاعدة " +
                                  "الحالية — استعادة نسخة أقدم أو حذف. " +
                                  "الأسطر المفقودة في نسخة الأمان/النسخة " +
                                  "السابقة إن وُجدت.",
                        LastSequenceBySegment = report.LastSequenceBySegment
                    };
                long maxSequence = segment.Max(e => e.Sequence);
                if (maxSequence < head.Sequence)
                    return new ChainReport
                    {
                        Ok = false,
                        Checked = list.Count,
                        Problem = $"سجل تدقيق البيانات رجع للخلف عند " +
                                  $"{where}: المرجع المخزّن على هذا " +
                                  $"الجهاز عند التسلسل {head.Sequence} " +
                                  $"والقاعدة الحالية عند {maxSequence} — " +
                                  "استعادة نسخة أقدم أو حذف ذيل السجل.",
                        LastSequenceBySegment = report.LastSequenceBySegment
                    };
                var atStored = segment.FirstOrDefault(
                    e => e.Sequence == head.Sequence);
                if (atStored == null
                    || !string.Equals(atStored.Hash, head.Hash,
                        StringComparison.Ordinal))
                    return new ChainReport
                    {
                        Ok = false,
                        Checked = list.Count,
                        Problem = $"رأس سلسلة تدقيق البيانات عند {where} " +
                                  $"تسلسل {head.Sequence} لا يطابق " +
                                  "المرجع المخزّن على هذا الجهاز — " +
                                  "تفرّع سلسلة أو استبدال سجل.",
                        LastSequenceBySegment = report.LastSequenceBySegment
                    };
            }
            return report;
        }
    }
}
