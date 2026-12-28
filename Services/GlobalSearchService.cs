using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>أنواع النتائج في البحث الشامل (بند 11).</summary>
    public enum GlobalSearchKind
    {
        Client,
        Supplier,
        PurchaseInvoice,
        Contract,
        LicenseRequest,
        SiteProject,
        Employee,
        OfficeExpense
    }

    /// <summary>
    /// مصدر العقد: معرفات العقود تتكرر بين ثلاثة جداول، فالمعرف وحده
    /// لا يحدد العقد — يلزم المصدر معه لفتح العنصر الصحيح.
    /// Legacy = جدول NewContracts القديم، لا صفحة عرض له في البرنامج.
    /// </summary>
    public enum GlobalSearchContractSource
    {
        License,
        Supervision,
        Legacy
    }

    /// <summary>نتيجة بحث واحدة مصنفة النوع مع ملخص سطر واحد.</summary>
    public sealed class GlobalSearchHit
    {
        public GlobalSearchKind Kind { get; init; }
        public string KindLabel { get; init; } = string.Empty;
        public int Id { get; init; }

        /// <summary>مصدر العقد (لنتائج العقود فقط) — بدونه قد يُفتح عقد آخر بنفس المعرف.</summary>
        public GlobalSearchContractSource? ContractSource { get; init; }

        public string Title { get; init; } = string.Empty;
        public string Summary { get; init; } = string.Empty;

        /// <summary>
        /// true حين يمرَّر معرف العنصر فعلًا ويُفتح/يُحدَّد بعينه.
        /// الاستثناء الوحيد: عقود NewContracts القديمة (Legacy) —
        /// لا شاشة تعرضها، فيُفتح قسم العقود ويُصرَّح بذلك.
        /// </summary>
        public bool OpensExactItem { get; init; }

        /// <summary>وصف صريح لما سيحدث عند الضغط — يظهر في الواجهة.</summary>
        public string OpenHint => OpensExactItem
            ? "يفتح العنصر نفسه"
            : "عقد قديم بلا صفحة عرض — يفتح قسم العقود";

        /// <summary>
        /// عقد Shell (W1): مفتاح وجهة النتيجة ومعاملات ربطها
        /// العميق، بنفس مفاتيح HomeRouteKeys. العقد القديم
        /// (Legacy) وجهته قسم العقود بلا معرف — كما OpenHint.
        /// </summary>
        public HomeRouteRequest ToRouteRequest()
        {
            string id = Id.ToString(CultureInfo.InvariantCulture);
            Dictionary<string, string> Param(string name) =>
                new() { [name] = id };
            return Kind switch
            {
                GlobalSearchKind.Client => new(
                    HomeRouteKeys.ClientAccounts, Param(HomeRouteKeys.ParamClientId)),
                GlobalSearchKind.Supplier => new(
                    HomeRouteKeys.Suppliers, Param(HomeRouteKeys.ParamSupplierId)),
                GlobalSearchKind.PurchaseInvoice => new(
                    HomeRouteKeys.PurchaseInvoices, Param(HomeRouteKeys.ParamInvoiceId)),
                GlobalSearchKind.Contract => OpensExactItem
                    ? new(HomeRouteKeys.Contracts, new Dictionary<string, string>
                    {
                        [HomeRouteKeys.ParamContractId] = id,
                        [HomeRouteKeys.ParamContractSource] =
                            ContractSource?.ToString() ?? string.Empty
                    })
                    : new(HomeRouteKeys.Contracts),
                GlobalSearchKind.LicenseRequest => new(
                    HomeRouteKeys.LicensesWorkflow,
                    Param(HomeRouteKeys.ParamWorkflowId)),
                GlobalSearchKind.SiteProject => new(
                    HomeRouteKeys.Sites, Param(HomeRouteKeys.ParamProjectId)),
                GlobalSearchKind.Employee => new(
                    HomeRouteKeys.Employees, Param(HomeRouteKeys.ParamEmployeeId)),
                GlobalSearchKind.OfficeExpense => new(
                    HomeRouteKeys.OfficeExpenses, Param(HomeRouteKeys.ParamExpenseId)),
                _ => new(HomeRouteKeys.Home)
            };
        }
    }

    public sealed class GlobalSearchResult
    {
        public string Query { get; init; } = string.Empty;
        public IReadOnlyList<GlobalSearchHit> Hits { get; init; } = Array.Empty<GlobalSearchHit>();

        /// <summary>إجمالي المطابقات قبل تطبيق الحد (ضمن الأنواع المسموحة للدور فقط).</summary>
        public int TotalMatches { get; init; }

        public int PerKindLimit { get; init; }

        /// <summary>true إن حُجبت نتائج بسبب الحد — يجب التصريح به في الواجهة.</summary>
        public bool Truncated => TotalMatches > Hits.Count;
    }

    // سجلات خفيفة للبحث: حقول العرض/المطابقة فقط، بلا مرفقات أو علاقات ثقيلة،
    // وبلا بيانات حساسة (لا رقم بطاقة/بنك/راتب موظف، لا عنوان/هاتف مشروع موقع).
    public sealed record ClientSearchEntry(int Id, string Code, string Name, string? Phone,
        string? Piece, string? Neighborhood, string? District);
    public sealed record SupplierSearchEntry(int Id, string Name, string? Type, string? Phone);
    public sealed record InvoiceSearchEntry(int Id, string Number, string? SupplierName,
        string? ClientName, DateTime Date, decimal Total);
    public sealed record ContractSearchEntry(int Id, string Number, string? ClientName,
        string KindLabel, DateTime Date, GlobalSearchContractSource Source,
        bool IsArchived = false);
    public sealed record LicenseSearchEntry(int Id, string Title, string? ClientName,
        string? Status, string? LicenseNumber, string? TypeName);
    public sealed record SiteProjectSearchEntry(int Id, string Code, string Name,
        string? ClientName, string? Status, string? Piece, string? City);
    public sealed record EmployeeSearchEntry(int Id, string Name, string? JobTitle,
        string? StatusDisplay);
    public sealed record ExpenseSearchEntry(int Id, string Description, string? Category,
        string? Receiver, DateTime Date, decimal Amount, string ExpenseType)
    {
        /// <summary>مصروف شخصي — لا يظهر إلا لمن يملك عرض السجلات المالية.</summary>
        public bool IsPersonal => ExpenseType == "شخصي";
    }

    public sealed class GlobalSearchData
    {
        public IReadOnlyList<ClientSearchEntry> Clients { get; init; } = Array.Empty<ClientSearchEntry>();
        public IReadOnlyList<SupplierSearchEntry> Suppliers { get; init; } = Array.Empty<SupplierSearchEntry>();
        public IReadOnlyList<InvoiceSearchEntry> Invoices { get; init; } = Array.Empty<InvoiceSearchEntry>();
        public IReadOnlyList<ContractSearchEntry> Contracts { get; init; } = Array.Empty<ContractSearchEntry>();
        public IReadOnlyList<LicenseSearchEntry> LicenseRequests { get; init; } = Array.Empty<LicenseSearchEntry>();
        public IReadOnlyList<SiteProjectSearchEntry> SiteProjects { get; init; } = Array.Empty<SiteProjectSearchEntry>();
        public IReadOnlyList<EmployeeSearchEntry> Employees { get; init; } = Array.Empty<EmployeeSearchEntry>();
        public IReadOnlyList<ExpenseSearchEntry> Expenses { get; init; } = Array.Empty<ExpenseSearchEntry>();
    }

    /// <summary>
    /// بحث شامل واحد (بند 11): عملاء، موردون، فواتير شراء، عقود،
    /// طلبات ترخيص/معاملات، مشاريع مواقع، موظفون، مصروفات.
    /// قراءة فقط — لا تعديل بيانات. المطابقة بعد تطبيع عربي (همزات/تاء مربوطة/ألف مقصورة/
    /// تشكيل/أرقام عربية) وتجاهل فواصل الهاتف. كل كلمات البحث يجب أن تطابق (AND).
    ///
    /// الصلاحيات (v02.15.01) تُفرض هنا لا في الواجهة وحدها، بنفس توزيع
    /// الصفحة الرئيسية: السجلات المالية (عميل/مورد/فاتورة/عقد/ترخيص)
    /// لمن يملك ViewFinancialRecords، والتشغيلي (مشروع موقع/مصروف مكتب)
    /// لمن يملك Create، والموظفون لمن يديرهم أو يعرض مرفقاتهم،
    /// والمصروف الشخصي لمن يملك ViewFinancialRecords فقط.
    /// غياب الدور = لا نتائج إطلاقًا.
    /// </summary>
    public static class GlobalSearchService
    {
        public const int DefaultPerKindLimit = 20;
        public const int MinQueryLength = 2;

        /// <summary>هل يحق للدور رؤية هذا النوع في نتائج البحث؟</summary>
        public static bool CanSeeKind(UserRole? role, GlobalSearchKind kind) => kind switch
        {
            GlobalSearchKind.Client or GlobalSearchKind.Supplier
                or GlobalSearchKind.PurchaseInvoice or GlobalSearchKind.Contract
                or GlobalSearchKind.LicenseRequest
                => PermissionService.Can(role, AppPermission.ViewFinancialRecords),
            GlobalSearchKind.SiteProject or GlobalSearchKind.OfficeExpense
                => PermissionService.Can(role, AppPermission.Create),
            GlobalSearchKind.Employee
                => PermissionService.Can(role, AppPermission.ManageEmployees)
                   || PermissionService.Can(role, AppPermission.ViewEmployeeAttachments),
            _ => false
        };

        /// <summary>
        /// تطبيع عربي للمقارنة: همزات، تاء مربوطة، ألف مقصورة،
        /// تشكيل، أرقام عربية — التنفيذ الموحد في
        /// <see cref="ArabicTextNormalizer"/> وهذه واجهة متوافقة.
        /// </summary>
        public static string Normalize(string? text) =>
            ArabicTextNormalizer.NormalizeForSearch(text);

        private static string DigitsOnly(string normalized) =>
            new string(normalized.Where(char.IsDigit).ToArray());

        /// <summary>
        /// أرقام الاستعلام للمطابقة بلا فواصل — فقط إن كان الاستعلام رقميًا بلا حروف،
        /// وإلا طابق «INV-100» أي هاتف يحتوي 100.
        /// </summary>
        private static string QueryDigits(string normalized) =>
            normalized.Any(char.IsLetter) ? string.Empty : DigitsOnly(normalized);

        /// <summary>درجة مطابقة حقل واحد: 0 تطابق تام، 1 يبدأ بـ، 2 يحتوي، -1 لا مطابقة.</summary>
        private static int FieldScore(string? field, string normalizedQuery, string queryDigits)
        {
            var f = Normalize(field);
            if (f.Length == 0 || normalizedQuery.Length == 0) return -1;
            if (f == normalizedQuery) return 0;
            if (f.StartsWith(normalizedQuery, StringComparison.Ordinal)) return 1;
            if (f.Contains(normalizedQuery, StringComparison.Ordinal)) return 2;
            // هاتف/أرقام: تجاهل الفواصل والمسافات والشرطات
            if (queryDigits.Length >= 3)
            {
                var fd = DigitsOnly(f);
                if (fd.Length > 0 && fd.Contains(queryDigits, StringComparison.Ordinal)) return 2;
            }
            return -1;
        }

        /// <summary>
        /// يطابق إن طابقت كل كلمة من كلمات البحث حقلًا ما؛ الدرجة = أفضل درجة حقل
        /// للاستعلام الكامل إن وُجدت، وإلا 3 (مطابقة موزعة على حقول).
        /// </summary>
        private static int MatchScore(IEnumerable<string?> fields, string normalizedQuery, string[] tokens)
        {
            var fieldList = fields.ToList();
            var queryDigits = QueryDigits(normalizedQuery);
            int best = -1;
            foreach (var f in fieldList)
            {
                int s = FieldScore(f, normalizedQuery, queryDigits);
                if (s >= 0 && (best < 0 || s < best)) best = s;
            }
            if (best >= 0) return best;
            if (tokens.Length <= 1) return -1;
            foreach (var token in tokens)
            {
                var td = QueryDigits(token);
                bool ok = fieldList.Any(f => FieldScore(f, token, td) >= 0);
                if (!ok) return -1;
            }
            return 3;
        }

        /// <summary>
        /// فلترة قائمة موحدة (خانات بحث القوائم): استعلام فارغ يطابق الكل،
        /// وإلا نفس مطابقة البحث الشامل (تطبيع عربي، كل الكلمات AND) بلا
        /// حد أدنى لطول الاستعلام حتى تعمل الفلترة من أول حرف.
        /// </summary>
        public static bool MatchesListQuery(IEnumerable<string?> fields, string? query)
        {
            var normalized = Normalize(query);
            if (normalized.Length == 0) return true;
            var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return MatchScore(fields, normalized, tokens) >= 0;
        }

        /// <summary>نص عدّاد نتائج القوائم: «X نتيجة» (ومع فلترة: «X نتيجة من Y»).</summary>
        public static string ResultCountText(int shown, int? total = null) =>
            total.HasValue && total.Value != shown
                ? $"{shown} نتيجة من {total.Value}"
                : $"{shown} نتيجة";

        private static string JoinSummary(params string?[] parts) =>
            string.Join(" • ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

        /// <summary>
        /// حقل موسوم بنوعه («قطعة 16»، «حي 35»، «هاتف 0100…»،
        /// «فاتورة INV-1») حتى يطابق بحث المستخدم بصيغته الطبيعية
        /// الموسومة، لا الرقم وحده. نفس التسميات في SQL والذاكرة.
        /// </summary>
        private static string? Labelled(string label, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : $"{label} {value}";

        /// <summary>
        /// بحث نقي في بيانات محملة — قابل للاختبار بلا قاعدة بيانات.
        /// <paramref name="role"/> غائب = لا نتائج (لا صلاحية بلا دور).
        /// </summary>
        public static GlobalSearchResult Search(GlobalSearchData data, string? query,
            int perKindLimit = DefaultPerKindLimit, UserRole? role = null,
            RecordSubject? subject = null)
        {
            var normalized = Normalize(query);
            if (normalized.Length < MinQueryLength || data == null || role == null)
            {
                return new GlobalSearchResult
                {
                    Query = query?.Trim() ?? string.Empty,
                    PerKindLimit = perKindLimit
                };
            }
            var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var hits = new List<GlobalSearchHit>();
            int total = 0;

            // مهمة 39: سجلات العملاء والحسابات تمر بترشيح
            // RecordAccessPolicy في الخدمة نفسها (مديول معطّل
            // لهذا المكتب أو نطاق أضيق أو مكتب آخر = لا تظهر)،
            // فوق صلاحية النوع القائمة في CanSeeKind.
            var effectiveSubject = subject
                ?? RecordSubject.FromRole(
                    "global-search",
                    ModuleShellGate.CurrentOfficeId,
                    role.Value, RecordScope.Office);
            var visibleClients = RecordAccessGate.Filter(
                effectiveSubject, data.Clients,
                c => RecordAccessGate.ClientRecord(c.Id),
                RecordAction.View,
                AppPermission.ViewFinancialRecords);
            var visibleInvoices = RecordAccessGate.Filter(
                effectiveSubject, data.Invoices,
                v => RecordAccessGate.AccountRecord(
                    "purchase-invoice", v.Id, v.Total),
                RecordAction.View,
                AppPermission.ViewFinancialRecords);

            void AddKind<T>(GlobalSearchKind kind, IEnumerable<T> entries,
                Func<T, IEnumerable<string?>> fields,
                Func<T, GlobalSearchHit> toHit)
            {
                if (!CanSeeKind(role, kind)) return;
                var matched = new List<(int Score, int Index, GlobalSearchHit Hit)>();
                int i = 0;
                foreach (var e in entries)
                {
                    int score = MatchScore(fields(e), normalized, tokens);
                    if (score >= 0) matched.Add((score, i, toHit(e)));
                    i++;
                }
                total += matched.Count;
                hits.AddRange(matched
                    .OrderBy(m => m.Score).ThenBy(m => m.Index)
                    .Take(perKindLimit)
                    .Select(m => m.Hit));
            }

            AddKind(GlobalSearchKind.Client, visibleClients,
                c => new[] { c.Name, c.Code, c.Phone, c.Piece, c.Neighborhood, c.District,
                    Labelled("هاتف", c.Phone), Labelled("قطعة", c.Piece),
                    Labelled("حي", c.District), Labelled("مجاورة", c.Neighborhood) },
                c => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Client, KindLabel = "عميل", Id = c.Id,
                    Title = c.Name, OpensExactItem = true,
                    Summary = JoinSummary(
                        string.IsNullOrWhiteSpace(c.Code) ? null : $"كود {c.Code}",
                        string.IsNullOrWhiteSpace(c.Phone) ? null : $"هاتف {c.Phone}",
                        string.IsNullOrWhiteSpace(c.Piece) ? null : $"قطعة {c.Piece}",
                        // كما في شاشة إدخال العميل: الحي DistrictNumber
                        // والمجاورة NeighborhoodNumber.
                        string.IsNullOrWhiteSpace(c.District) ? null : $"حي {c.District}",
                        string.IsNullOrWhiteSpace(c.Neighborhood) ? null : $"مجاورة {c.Neighborhood}")
                });

            AddKind(GlobalSearchKind.Supplier, data.Suppliers,
                s => new[] { s.Name, s.Type, s.Phone, Labelled("هاتف", s.Phone) },
                s => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Supplier, KindLabel = "مورد", Id = s.Id,
                    Title = s.Name, OpensExactItem = true,
                    Summary = JoinSummary(s.Type,
                        string.IsNullOrWhiteSpace(s.Phone) ? null : $"هاتف {s.Phone}")
                });

            AddKind(GlobalSearchKind.PurchaseInvoice, visibleInvoices,
                v => new[] { v.Number, v.SupplierName, v.ClientName, Labelled("فاتورة", v.Number) },
                v => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.PurchaseInvoice, KindLabel = "فاتورة شراء", Id = v.Id,
                    Title = $"فاتورة {v.Number}", OpensExactItem = true,
                    Summary = JoinSummary(v.SupplierName,
                        v.Date.ToString("yyyy/MM/dd"),
                        $"{v.Total:N2} جنيه",
                        string.IsNullOrWhiteSpace(v.ClientName) ? null : $"عميل: {v.ClientName}")
                });

            // المؤرشف يبقى قابلًا للعثور عليه هنا (طريق إلغاء
            // أرشفته) لكنه موسوم «مؤرشف» في الملخص حتى لا يُقرأ
            // كعقد قائم؛ فتحه يظهره محددًا في صفحة العقود
            AddKind(GlobalSearchKind.Contract, data.Contracts,
                c => new[] { c.Number, c.ClientName, c.KindLabel, Labelled("عقد", c.Number), c.IsArchived ? "مؤرشف" : null },
                c => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Contract, KindLabel = "عقد", Id = c.Id,
                    ContractSource = c.Source,
                    OpensExactItem = c.Source != GlobalSearchContractSource.Legacy,
                    Title = string.IsNullOrWhiteSpace(c.Number) ? c.KindLabel : $"{c.KindLabel} {c.Number}",
                    Summary = JoinSummary(c.ClientName, c.Date.ToString("yyyy/MM/dd"),
                        c.IsArchived ? "مؤرشف" : null)
                });

            AddKind(GlobalSearchKind.LicenseRequest, data.LicenseRequests,
                l => new[] { l.Title, l.ClientName, l.LicenseNumber, l.TypeName, l.Status },
                l => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.LicenseRequest, KindLabel = "طلب ترخيص/معاملة", Id = l.Id,
                    Title = l.Title, OpensExactItem = true,
                    Summary = JoinSummary(l.ClientName, l.TypeName, l.Status,
                        string.IsNullOrWhiteSpace(l.LicenseNumber) ? null : $"رقم الترخيص {l.LicenseNumber}")
                });

            AddKind(GlobalSearchKind.SiteProject, data.SiteProjects,
                p => new[] { p.Name, p.Code, p.ClientName, p.Piece, p.City, p.Status, Labelled("قطعة", p.Piece) },
                p => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.SiteProject, KindLabel = "مشروع موقع", Id = p.Id,
                    Title = p.Name, OpensExactItem = true,
                    Summary = JoinSummary(
                        string.IsNullOrWhiteSpace(p.Code) ? null : $"كود {p.Code}",
                        string.IsNullOrWhiteSpace(p.ClientName) ? null : $"عميل: {p.ClientName}",
                        p.Status,
                        string.IsNullOrWhiteSpace(p.Piece) ? null : $"قطعة {p.Piece}",
                        p.City)
                });

            // الموظف: الاسم والمسمى والحالة فقط — لا هاتف ولا راتب ولا بطاقة/بنك
            AddKind(GlobalSearchKind.Employee, data.Employees,
                e => new[] { e.Name, e.JobTitle },
                e => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Employee, KindLabel = "موظف", Id = e.Id,
                    Title = e.Name, OpensExactItem = true,
                    Summary = JoinSummary(e.JobTitle, e.StatusDisplay)
                });

            // المصروف الشخصي محجوب عمّن لا يملك عرض السجلات المالية،
            // وصفوف الرواتب محجوبة عن الموظف/العارض، حتى لو وصلت
            // بياناتهما إلى هنا (دفاع مزدوج مع استعلام التحميل)
            bool canSeePersonal = PermissionService.Can(
                role, AppPermission.ViewFinancialRecords);
            bool canSeeSalaries = MonthlyDraftService.CanSeeSalaryExpenses(role);
            AddKind(GlobalSearchKind.OfficeExpense,
                data.Expenses.Where(x =>
                    (canSeePersonal || !x.IsPersonal)
                    && (canSeeSalaries
                        || !MonthlyDraftService.IsSalaryCategory(x.Category))),
                x => new[] { x.Description, x.Category, x.Receiver },
                x => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.OfficeExpense, KindLabel = "مصروف", Id = x.Id,
                    Title = x.Description, OpensExactItem = true,
                    Summary = JoinSummary(x.Category, x.ExpenseType,
                        x.Date.ToString("yyyy/MM/dd"),
                        $"{x.Amount:N2} جنيه",
                        string.IsNullOrWhiteSpace(x.Receiver) ? null : $"مستلم: {x.Receiver}")
                });

            return new GlobalSearchResult
            {
                Query = query!.Trim(),
                Hits = hits,
                TotalMatches = total,
                PerKindLimit = perKindLimit
            };
        }

        /// <summary>سقف مرشحين لكل جدول يصل للذاكرة قبل الترتيب بالدرجة.</summary>
        internal const int CandidateCapPerTable = 500;

        /// <summary>
        /// بحث مفلتر في قاعدة البيانات نفسها: لا تُحمَّل كل صفوف
        /// الجداول الثمانية إلى الذاكرة. التطبيع العربي يُسجَّل دالة
        /// SQLite (triplea_ar_norm بنفس تنفيذ
        /// <see cref="ArabicTextNormalizer"/>) فيُفلتر كل جدول
        /// بشرط «كل كلمة في حقل ما» نفسه الذي يطبقه
        /// <see cref="Search"/>، مع عدّ دقيق للإجمالي وحدّ مرشحين
        /// لكل جدول قبل الترتيب بالدرجة في الذاكرة. أنواع لا يحق
        /// للدور رؤيتها لا تُستعلم أصلًا، والشخصي/الرواتب يُستبعدان
        /// من الاستعلام نفسه لغير المخوَّل.
        /// مزوّد غير SQLite (اختبارات InMemory): فلترة LINQ باحتواء
        /// خام كمرشح أولي ثم نفس المطابقة الدقيقة في الذاكرة.
        /// <paramref name="role"/> غائب = دور المستخدم الحالي،
        /// وغياب الجلسة = لا نتائج.
        /// </summary>
        public static async Task<GlobalSearchResult> SearchAsync(AppDbContext db, string? query,
            int perKindLimit = DefaultPerKindLimit, UserRole? role = null,
            RecordSubject? subject = null)
        {
            var effectiveRole = role ?? PermissionService.CurrentRole;
            string normalized = Normalize(query);
            if (normalized.Length < MinQueryLength || effectiveRole == null)
                return Search(new GlobalSearchData(), query, perKindLimit,
                    effectiveRole, subject);

            // مهمة 39: نوع سجلاته مرفوضة بسياسة السجل (مديول
            // العملاء/الحسابات معطّل لهذا المكتب مثلًا) لا
            // يُستعلم أصلًا، فلا يتسرب في العدّ الدقيق أيضًا؛
            // والترشيح نفسه داخل Search على الصفوف الواصلة.
            var effectiveSubject = subject
                ?? RecordSubject.FromRole(
                    "global-search",
                    ModuleShellGate.CurrentOfficeId,
                    effectiveRole.Value, RecordScope.Office);
            bool RecordKindAllowed(GlobalSearchKind kind) => kind switch
            {
                GlobalSearchKind.Client => RecordAccessPolicy.Evaluate(
                    effectiveSubject,
                    RecordAccessGate.ClientRecord(0),
                    RecordAction.View,
                    AppPermission.ViewFinancialRecords).Allowed,
                GlobalSearchKind.PurchaseInvoice =>
                    RecordAccessPolicy.Evaluate(
                        effectiveSubject,
                        RecordAccessGate.AccountRecord(
                            "purchase-invoice", 0),
                        RecordAction.View,
                        AppPermission.ViewFinancialRecords).Allowed,
                _ => true
            };
            bool Can(GlobalSearchKind kind) =>
                CanSeeKind(effectiveRole, kind)
                && RecordKindAllowed(kind);
            bool canSeePersonal = PermissionService.Can(
                effectiveRole, AppPermission.ViewFinancialRecords);
            bool canSeeSalaries = MonthlyDraftService.CanSeeSalaryExpenses(effectiveRole);
            int cap = Math.Max(CandidateCapPerTable, perKindLimit);

            // GetDbConnection علائقي فقط ويرمي على InMemory،
            // ففحص IsRelational أولًا بقصر الدائرة.
            if (!db.Database.IsRelational()
                || db.Database.GetDbConnection() is not SqliteConnection sqlite)
            {
                return await SearchViaLinqPrefilterAsync(db, query, normalized,
                    perKindLimit, effectiveRole!.Value, Can, canSeePersonal,
                    canSeeSalaries, cap, subject);
            }

            // دالتا التطبيع والأرقام على اتصال EF نفسه؛ التسجيل
            // المتكرر بالاسم نفسه يستبدل السابق بلا أثر جانبي.
            if (sqlite.State != System.Data.ConnectionState.Open)
                await sqlite.OpenAsync();
            sqlite.CreateFunction<string?, string>(
                "triplea_ar_norm", text => Normalize(text));
            sqlite.CreateFunction<string?, string>(
                "triplea_digits", text => DigitsOnly(Normalize(text)));

            string[] tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int sqlTotal = 0;

            // أسماء الجداول/الأعمدة من نموذج EF نفسه لا نصوص يدوية،
            // حتى لا ينكسر البحث عند إعادة تسمية عمود بمigration.
            string Table(Type entity) =>
                Quote(db.Model.FindEntityType(entity)!.GetTableName()!);
            string Col(Type entity, string property) =>
                Quote(db.Model.FindEntityType(entity)!
                    .FindProperty(property)!.GetColumnName()!);
            static string Quote(string identifier) =>
                "\"" + identifier.Replace("\"", "\"\"") + "\"";

            // حقل موسوم في SQL بنفس تسميات الذاكرة (Labelled):
            // «قطعة 16»/«حي 35»/«مجاورة 6»/«هاتف …»/«فاتورة …»
            static string LabelExpr(string label, string expr) =>
                $"'{label} ' || COALESCE({expr}, '')";

            // شرط المطابقة نفسه في Search: كل كلمة محتواة بعد
            // التطبيع في حقل ما، أو أرقامها (لاستعلام رقمي) محتواة
            // في أرقام حقل ما بلا فواصل.
            (string Where, List<(string Name, object Value)> Params) MatchWhere(
                IReadOnlyList<string> fieldExprs, string? extraWhere = null,
                List<(string, object)>? extraParams = null)
            {
                var clauses = new List<string>();
                var parameters = new List<(string, object)>();
                int p = 0;
                foreach (string token in tokens)
                {
                    string name = $"@t{p++}";
                    parameters.Add((name, "%" + EscapeLike(token) + "%"));
                    var ors = fieldExprs
                        .Select(f => $"triplea_ar_norm({f}) LIKE {name} ESCAPE '\\'")
                        .ToList();
                    string digits = QueryDigits(token);
                    if (digits.Length >= 3)
                    {
                        string dName = $"@t{p++}";
                        parameters.Add((dName, "%" + digits + "%"));
                        ors.AddRange(fieldExprs.Select(
                            f => $"triplea_digits({f}) LIKE {dName} ESCAPE '\\'"));
                    }
                    clauses.Add("(" + string.Join(" OR ", ors) + ")");
                }
                if (extraWhere != null)
                {
                    clauses.Add("(" + extraWhere + ")");
                    if (extraParams != null) parameters.AddRange(extraParams);
                }
                return (string.Join(" AND ", clauses), parameters);
            }

            async Task<List<T>> QueryAsync<T>(
                string selectColumns, string fromAndJoins, string orderBy,
                IReadOnlyList<string> fieldExprs, Func<DbDataReader, T> map,
                string? extraWhere = null,
                List<(string, object)>? extraParams = null)
            {
                var (where, parameters) = MatchWhere(fieldExprs, extraWhere, extraParams);

                await using (var countCmd = sqlite.CreateCommand())
                {
                    countCmd.CommandText =
                        $"SELECT COUNT(*) FROM {fromAndJoins} WHERE {where}";
                    foreach (var (name, value) in parameters)
                        countCmd.Parameters.AddWithValue(name, value);
                    sqlTotal += Convert.ToInt32(
                        await countCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
                }

                // سقف المرشحين لا يخفي تطابقًا تامًا: الترتيب في
                // SQL نفسه بالتطابق التام ثم البادئة ثم المعرف،
                // فيصل التام للذاكرة مهما كثرت المطابقات الجزئية
                // قبله بالمعرف. والإجمالي الدقيق مصرّح به أعلاه.
                string exactDigits = QueryDigits(normalized);
                var exactOrs = fieldExprs
                    .Select(f => $"triplea_ar_norm({f}) = @exact").ToList();
                if (exactDigits.Length >= 3)
                    exactOrs.AddRange(fieldExprs.Select(
                        f => $"triplea_digits({f}) = @exactDigits"));
                string prefixOrs = string.Join(" OR ", fieldExprs.Select(
                    f => $"triplea_ar_norm({f}) LIKE @exactPrefix ESCAPE '\\'"));
                string rank =
                    $"CASE WHEN ({string.Join(" OR ", exactOrs)}) THEN 0 " +
                    $"WHEN ({prefixOrs}) THEN 1 ELSE 2 END";

                var rows = new List<T>();
                await using var cmd = sqlite.CreateCommand();
                cmd.CommandText =
                    $"SELECT {selectColumns} FROM {fromAndJoins} WHERE {where} " +
                    $"ORDER BY {rank}, {orderBy} LIMIT @cap";
                foreach (var (name, value) in parameters)
                    cmd.Parameters.AddWithValue(name, value);
                cmd.Parameters.AddWithValue("@cap", cap);
                cmd.Parameters.AddWithValue("@exact", normalized);
                cmd.Parameters.AddWithValue("@exactPrefix",
                    EscapeLike(normalized) + "%");
                if (exactDigits.Length >= 3)
                    cmd.Parameters.AddWithValue("@exactDigits", exactDigits);
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    rows.Add(map(reader));
                return rows;
            }

            static string? Text(DbDataReader r, int i) =>
                r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture);
            static int Int(DbDataReader r, int i) =>
                Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);
            static decimal Money(DbDataReader r, int i) =>
                r.IsDBNull(i) ? 0m : Convert.ToDecimal(r.GetValue(i), CultureInfo.InvariantCulture);
            static DateTime Date(DbDataReader r, int i) =>
                r.IsDBNull(i) ? default
                    : Convert.ToDateTime(r.GetValue(i), CultureInfo.InvariantCulture);

            var clients = new List<ClientSearchEntry>();
            if (Can(GlobalSearchKind.Client))
            {
                string t = Table(typeof(Client));
                string[] cols = { "ID", "ClientCode", "OwnerName", "PhoneNumber",
                    "PieceNumber", "NeighborhoodNumber", "DistrictNumber" };
                clients = await QueryAsync(
                    string.Join(", ", cols.Select(c => Col(typeof(Client), c))),
                    t, Col(typeof(Client), "ID"),
                    cols.Skip(1).Select(c => Col(typeof(Client), c))
                        .Concat(new[]
                        {
                            LabelExpr("هاتف", Col(typeof(Client), "PhoneNumber")),
                            LabelExpr("قطعة", Col(typeof(Client), "PieceNumber")),
                            LabelExpr("حي", Col(typeof(Client), "DistrictNumber")),
                            LabelExpr("مجاورة", Col(typeof(Client), "NeighborhoodNumber"))
                        }).ToList(),
                    r => new ClientSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2) ?? "", Text(r, 3), Text(r, 4), Text(r, 5), Text(r, 6)));
            }

            var suppliers = new List<SupplierSearchEntry>();
            if (Can(GlobalSearchKind.Supplier))
            {
                string[] cols = { "ID", "Name", "Type", "PhoneNumber" };
                suppliers = await QueryAsync(
                    string.Join(", ", cols.Select(c => Col(typeof(SupplierOrContractor), c))),
                    Table(typeof(SupplierOrContractor)), Col(typeof(SupplierOrContractor), "ID"),
                    cols.Skip(1).Select(c => Col(typeof(SupplierOrContractor), c))
                        .Append(LabelExpr("هاتف",
                            Col(typeof(SupplierOrContractor), "PhoneNumber"))).ToList(),
                    r => new SupplierSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2), Text(r, 3)));
            }

            var invoices = new List<InvoiceSearchEntry>();
            if (Can(GlobalSearchKind.PurchaseInvoice))
            {
                string v = Table(typeof(PurchaseInvoice));
                string s = Table(typeof(SupplierOrContractor));
                string c = Table(typeof(Client));
                string from = $"{v} LEFT JOIN {s} ON {s}.{Col(typeof(SupplierOrContractor), "ID")} = {v}.{Col(typeof(PurchaseInvoice), "SupplierOrContractorId")}"
                    + $" LEFT JOIN {c} ON {c}.{Col(typeof(Client), "ID")} = {v}.{Col(typeof(PurchaseInvoice), "ClientId")}";
                invoices = await QueryAsync(
                    $"{v}.{Col(typeof(PurchaseInvoice), "ID")}, {v}.{Col(typeof(PurchaseInvoice), "InvoiceNumber")}, " +
                    $"{s}.{Col(typeof(SupplierOrContractor), "Name")}, {c}.{Col(typeof(Client), "OwnerName")}, " +
                    $"{v}.{Col(typeof(PurchaseInvoice), "InvoiceDate")}, {v}.{Col(typeof(PurchaseInvoice), "TotalAmount")}",
                    from, $"{v}.{Col(typeof(PurchaseInvoice), "ID")}",
                    new[]
                    {
                        $"{v}.{Col(typeof(PurchaseInvoice), "InvoiceNumber")}",
                        $"{s}.{Col(typeof(SupplierOrContractor), "Name")}",
                        $"{c}.{Col(typeof(Client), "OwnerName")}",
                        LabelExpr("فاتورة",
                            $"{v}.{Col(typeof(PurchaseInvoice), "InvoiceNumber")}")
                    },
                    r => new InvoiceSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2), Text(r, 3), Date(r, 4), Money(r, 5)));
            }

            var contracts = new List<ContractSearchEntry>();
            if (Can(GlobalSearchKind.Contract))
            {
                async Task AddContractsAsync(Type entity, string kindLabel,
                    GlobalSearchContractSource source)
                {
                    string t = Table(entity);
                    string c = Table(typeof(Client));
                    string from = $"{t} LEFT JOIN {c} ON {c}.{Col(typeof(Client), "ID")} = {t}.{Col(entity, "ClientId")}";
                    // عقود الإشراف/الترخيص لها أرشفة، والقديمة لا
                    string archivedExpr =
                        db.Model.FindEntityType(entity)!.FindProperty("IsArchived") != null
                            ? $"{t}.{Col(entity, "IsArchived")}"
                            : "0";
                    contracts.AddRange(await QueryAsync(
                        $"{t}.{Col(entity, "ID")}, {t}.{Col(entity, "ContractNumber")}, " +
                        $"{c}.{Col(typeof(Client), "OwnerName")}, {t}.{Col(entity, "ContractDate")}, " +
                        archivedExpr,
                        from, $"{t}.{Col(entity, "ID")}",
                        new[]
                        {
                            $"{t}.{Col(entity, "ContractNumber")}",
                            $"{c}.{Col(typeof(Client), "OwnerName")}",
                            // «عقد ترخيص»/«عقد إشراف»/«مؤرشف» قابلة
                            // للبحث في SQL كما في الذاكرة تمامًا
                            $"'{kindLabel}'",
                            LabelExpr("عقد",
                                $"{t}.{Col(entity, "ContractNumber")}"),
                            $"CASE WHEN {archivedExpr} <> 0 THEN 'مؤرشف' ELSE '' END"
                        },
                        r => new ContractSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                            Text(r, 2), kindLabel, Date(r, 3), source,
                            Int(r, 4) != 0)));
                }
                await AddContractsAsync(typeof(ProfessionalLicenseContract),
                    "عقد ترخيص", GlobalSearchContractSource.License);
                await AddContractsAsync(typeof(ProfessionalSupervisionContract),
                    "عقد إشراف", GlobalSearchContractSource.Supervision);
                await AddContractsAsync(typeof(NewContract),
                    "عقد قديم", GlobalSearchContractSource.Legacy);
            }

            var licenseRequests = new List<LicenseSearchEntry>();
            if (Can(GlobalSearchKind.LicenseRequest))
            {
                string w = Table(typeof(Workflow));
                string c = Table(typeof(Client));
                string l = Table(typeof(LicenseDetail));
                string wt = Table(typeof(WorkflowType));
                string from = $"{w} LEFT JOIN {c} ON {c}.{Col(typeof(Client), "ID")} = {w}.{Col(typeof(Workflow), "ClientId")}"
                    + $" LEFT JOIN {l} ON {l}.{Col(typeof(LicenseDetail), "WorkflowId")} = {w}.{Col(typeof(Workflow), "Id")}"
                    + $" LEFT JOIN {wt} ON {wt}.{Col(typeof(WorkflowType), "Id")} = {w}.{Col(typeof(Workflow), "WorkflowTypeId")}";
                licenseRequests = await QueryAsync(
                    $"{w}.{Col(typeof(Workflow), "Id")}, {w}.{Col(typeof(Workflow), "Title")}, " +
                    $"{c}.{Col(typeof(Client), "OwnerName")}, {w}.{Col(typeof(Workflow), "Status")}, " +
                    $"{l}.{Col(typeof(LicenseDetail), "LicenseNumber")}, {wt}.{Col(typeof(WorkflowType), "Name")}",
                    from, $"{w}.{Col(typeof(Workflow), "Id")}",
                    new[]
                    {
                        $"{w}.{Col(typeof(Workflow), "Title")}",
                        $"{c}.{Col(typeof(Client), "OwnerName")}",
                        $"{l}.{Col(typeof(LicenseDetail), "LicenseNumber")}",
                        $"{wt}.{Col(typeof(WorkflowType), "Name")}",
                        $"{w}.{Col(typeof(Workflow), "Status")}"
                    },
                    r => new LicenseSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5)));
            }

            var siteProjects = new List<SiteProjectSearchEntry>();
            if (Can(GlobalSearchKind.SiteProject))
            {
                string p = Table(typeof(SiteProject));
                string c = Table(typeof(Client));
                string from = $"{p} LEFT JOIN {c} ON {c}.{Col(typeof(Client), "ID")} = {p}.{Col(typeof(SiteProject), "ClientId")}";
                siteProjects = await QueryAsync(
                    $"{p}.{Col(typeof(SiteProject), "Id")}, {p}.{Col(typeof(SiteProject), "ProjectCode")}, " +
                    $"{p}.{Col(typeof(SiteProject), "ProjectName")}, {c}.{Col(typeof(Client), "OwnerName")}, " +
                    $"{p}.{Col(typeof(SiteProject), "Status")}, {p}.{Col(typeof(SiteProject), "PieceNumber")}, " +
                    $"{p}.{Col(typeof(SiteProject), "City")}",
                    from, $"{p}.{Col(typeof(SiteProject), "Id")}",
                    new[]
                    {
                        $"{p}.{Col(typeof(SiteProject), "ProjectName")}",
                        $"{p}.{Col(typeof(SiteProject), "ProjectCode")}",
                        $"{c}.{Col(typeof(Client), "OwnerName")}",
                        $"{p}.{Col(typeof(SiteProject), "PieceNumber")}",
                        $"{p}.{Col(typeof(SiteProject), "City")}",
                        $"{p}.{Col(typeof(SiteProject), "Status")}",
                        LabelExpr("قطعة",
                            $"{p}.{Col(typeof(SiteProject), "PieceNumber")}")
                    },
                    r => new SiteProjectSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2) ?? "", Text(r, 3), Text(r, 4), Text(r, 5), Text(r, 6)));
            }

            var employees = new List<EmployeeSearchEntry>();
            if (Can(GlobalSearchKind.Employee))
            {
                // الاسم والمسمى والحالة فقط — لا هاتف ولا راتب ولا بطاقة/بنك
                employees = await QueryAsync(
                    $"{Col(typeof(Employee), "Id")}, {Col(typeof(Employee), "Name")}, " +
                    $"{Col(typeof(Employee), "JobTitle")}, {Col(typeof(Employee), "Status")}",
                    Table(typeof(Employee)), Col(typeof(Employee), "Id"),
                    new[] { Col(typeof(Employee), "Name"), Col(typeof(Employee), "JobTitle") },
                    r => new EmployeeSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2), EmployeeStatusText(Int(r, 3))));
            }

            var expenses = new List<ExpenseSearchEntry>();
            if (Can(GlobalSearchKind.OfficeExpense))
            {
                // الشخصي والرواتب لا يُحمَّلان أصلًا لغير المخوَّل:
                // الاستبعاد في SQL نفسه لا بعد التحميل
                var extra = new List<string>();
                var extraParams = new List<(string, object)>();
                if (!canSeePersonal)
                {
                    extra.Add($"{Col(typeof(OfficeExpense), "ExpenseType")} <> @personal");
                    extraParams.Add(("@personal", "شخصي"));
                }
                if (!canSeeSalaries)
                {
                    // نفس قاعدة IsSalaryCategory لكن داخل SQL:
                    // فئة مطبَّعة تحمل راتب/رواتب/مرتب
                    string category = Col(typeof(OfficeExpense), "Category");
                    extra.Add($"triplea_ar_norm({category}) NOT LIKE '%راتب%' ESCAPE '\\' " +
                              $"AND triplea_ar_norm({category}) NOT LIKE '%رواتب%' ESCAPE '\\' " +
                              $"AND triplea_ar_norm({category}) NOT LIKE '%مرتب%' ESCAPE '\\'");
                }
                expenses = await QueryAsync(
                    $"{Col(typeof(OfficeExpense), "ID")}, {Col(typeof(OfficeExpense), "Description")}, " +
                    $"{Col(typeof(OfficeExpense), "Category")}, {Col(typeof(OfficeExpense), "Receiver")}, " +
                    $"{Col(typeof(OfficeExpense), "Date")}, {Col(typeof(OfficeExpense), "Amount")}, " +
                    $"{Col(typeof(OfficeExpense), "ExpenseType")}",
                    Table(typeof(OfficeExpense)), Col(typeof(OfficeExpense), "ID"),
                    new[]
                    {
                        Col(typeof(OfficeExpense), "Description"),
                        Col(typeof(OfficeExpense), "Category"),
                        Col(typeof(OfficeExpense), "Receiver")
                    },
                    r => new ExpenseSearchEntry(Int(r, 0), Text(r, 1) ?? "",
                        Text(r, 2), Text(r, 3), Date(r, 4), Money(r, 5),
                        Text(r, 6) ?? ""),
                    extra.Count > 0 ? string.Join(" AND ", extra) : null,
                    extraParams);
            }

            var data = new GlobalSearchData
            {
                Clients = clients,
                Suppliers = suppliers,
                Invoices = invoices,
                Contracts = contracts,
                LicenseRequests = licenseRequests,
                SiteProjects = siteProjects,
                Employees = employees,
                Expenses = expenses
            };
            var result = Search(data, query, perKindLimit, effectiveRole, subject);
            // الإجمالي من عدّ SQL الدقيق لا من المرشحين المحدودين،
            // فيبقى «حُجبت نتائج» صادقًا حتى فوق سقف المرشحين
            return new GlobalSearchResult
            {
                Query = result.Query,
                Hits = result.Hits,
                TotalMatches = Math.Max(sqlTotal, result.TotalMatches),
                PerKindLimit = result.PerKindLimit
            };
        }

        private static string EscapeLike(string token) =>
            token.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

        private static string EmployeeStatusText(int status) =>
            status == (int)EmployeeStatus.Active ? "نشط"
            : status == (int)EmployeeStatus.OnLeave ? "إجازة"
            : status == (int)EmployeeStatus.Resigned ? "مستقيل"
            : status == (int)EmployeeStatus.Terminated ? "منتهي خدمته"
            : "متقاعد";

        /// <summary>
        /// مسار مزوّد غير SQLite (InMemory في الاختبارات): بثّ
        /// متدفق بإسقاط حقول البحث فقط، والمطابقة الدقيقة نفسها
        /// (بالتسميات: قطعة/حي/مجاورة/هاتف/فاتورة/عقد/مؤرشف)
        /// أثناء البث، مع عدّ دقيق للإجمالي. سقف المرشحين
        /// للجزئي فقط: التطابق التام يُحتفظ به دائمًا (حتى حد
        /// العرض لكل نوع) فلا يحجبه جزئيّون قبله، والزائد
        /// مصرّح به في TotalMatches/Truncated. الإنتاج SQLite
        /// دائمًا فيمر بالمسار المفلتر في SQL أعلاه.
        /// </summary>
        private static async Task<GlobalSearchResult> SearchViaLinqPrefilterAsync(
            AppDbContext db, string? query, string normalized, int perKindLimit,
            UserRole effectiveRole, Func<GlobalSearchKind, bool> can,
            bool canSeePersonal, bool canSeeSalaries, int cap,
            RecordSubject? subject = null)
        {
            string[] tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int totalMatches = 0;

            async Task<List<T>> CollectAsync<T>(
                IQueryable<T> source, Func<T, IEnumerable<string?>> fields,
                Func<T, bool>? keep = null)
            {
                var rows = new List<T>();
                int exactKept = 0, partialKept = 0;
                await foreach (var row in source.AsAsyncEnumerable())
                {
                    if (keep != null && !keep(row)) continue;
                    int score = MatchScore(fields(row), normalized, tokens);
                    if (score < 0) continue;
                    totalMatches++;
                    if (score == 0)
                    {
                        if (exactKept < Math.Max(perKindLimit, 1))
                        {
                            rows.Add(row);
                            exactKept++;
                        }
                    }
                    else if (partialKept < cap)
                    {
                        rows.Add(row);
                        partialKept++;
                    }
                }
                return rows;
            }

            var clients = can(GlobalSearchKind.Client)
                ? await CollectAsync(db.Clients.AsNoTracking()
                    .Select(c => new ClientSearchEntry(c.ID, c.ClientCode, c.OwnerName,
                        c.PhoneNumber, c.PieceNumber, c.NeighborhoodNumber, c.DistrictNumber)),
                    c => new[] { c.Name, c.Code, c.Phone, c.Piece,
                        c.Neighborhood, c.District,
                        Labelled("هاتف", c.Phone), Labelled("قطعة", c.Piece),
                        Labelled("حي", c.District),
                        Labelled("مجاورة", c.Neighborhood) })
                : new List<ClientSearchEntry>();
            var suppliers = can(GlobalSearchKind.Supplier)
                ? await CollectAsync(db.SuppliersOrContractors.AsNoTracking()
                    .Select(s => new SupplierSearchEntry(s.ID, s.Name, s.Type, s.PhoneNumber)),
                    s => new[] { s.Name, s.Type, s.Phone, Labelled("هاتف", s.Phone) })
                : new List<SupplierSearchEntry>();
            var invoices = can(GlobalSearchKind.PurchaseInvoice)
                ? await CollectAsync(db.PurchaseInvoices.AsNoTracking()
                    .Select(v => new InvoiceSearchEntry(v.ID, v.InvoiceNumber,
                        v.SupplierOrContractor != null ? v.SupplierOrContractor.Name : null,
                        v.Client != null ? v.Client.OwnerName : null,
                        v.InvoiceDate, v.TotalAmount)),
                    v => new[] { v.Number, v.SupplierName, v.ClientName,
                        Labelled("فاتورة", v.Number) })
                : new List<InvoiceSearchEntry>();
            var licenseRequests = can(GlobalSearchKind.LicenseRequest)
                ? await CollectAsync(db.Workflows.AsNoTracking()
                    .Select(w => new LicenseSearchEntry(w.Id, w.Title,
                        w.Client != null ? w.Client.OwnerName : null,
                        w.Status,
                        w.LicenseDetail != null ? w.LicenseDetail.LicenseNumber : null,
                        w.WorkflowType != null ? w.WorkflowType.Name : null)),
                    w => new[] { w.Title, w.ClientName, w.LicenseNumber,
                        w.TypeName, w.Status })
                : new List<LicenseSearchEntry>();
            var siteProjects = can(GlobalSearchKind.SiteProject)
                ? await CollectAsync(db.SiteProjects.AsNoTracking()
                    .Select(p => new SiteProjectSearchEntry(p.Id, p.ProjectCode,
                        p.ProjectName,
                        p.Client != null ? p.Client.OwnerName : null,
                        p.Status, p.PieceNumber, p.City)),
                    p => new[] { p.Name, p.Code, p.ClientName, p.Piece,
                        p.City, p.Status, Labelled("قطعة", p.Piece) })
                : new List<SiteProjectSearchEntry>();
            var employees = can(GlobalSearchKind.Employee)
                ? await CollectAsync(db.Employees.AsNoTracking()
                    .Select(e => new EmployeeSearchEntry(e.Id, e.Name, e.JobTitle,
                        e.Status == EmployeeStatus.Active ? "نشط"
                        : e.Status == EmployeeStatus.OnLeave ? "إجازة"
                        : e.Status == EmployeeStatus.Resigned ? "مستقيل"
                        : e.Status == EmployeeStatus.Terminated ? "منتهي خدمته"
                        : "متقاعد")),
                    e => new[] { e.Name, e.JobTitle })
                : new List<EmployeeSearchEntry>();
            var expenses = can(GlobalSearchKind.OfficeExpense)
                ? await CollectAsync(db.OfficeExpenses.AsNoTracking()
                    .Where(x => canSeePersonal || x.ExpenseType != "شخصي")
                    .Select(x => new ExpenseSearchEntry(x.ID, x.Description,
                        x.Category, x.Receiver, x.Date, x.Amount, x.ExpenseType)),
                    x => new[] { x.Description, x.Category, x.Receiver },
                    x => canSeeSalaries
                        || !MonthlyDraftService.IsSalaryCategory(x.Category))
                : new List<ExpenseSearchEntry>();

            var contracts = new List<ContractSearchEntry>();
            if (can(GlobalSearchKind.Contract))
            {
                string?[] ContractFields(ContractSearchEntry c) => new[]
                {
                    c.Number, c.ClientName, c.KindLabel,
                    Labelled("عقد", c.Number),
                    c.IsArchived ? "مؤرشف" : null
                };
                contracts.AddRange(await CollectAsync(
                    db.ProfessionalLicenseContracts.AsNoTracking()
                        .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber,
                            c.Client != null ? c.Client.OwnerName : null, "عقد ترخيص",
                            c.ContractDate, GlobalSearchContractSource.License,
                            c.IsArchived)),
                    ContractFields));
                contracts.AddRange(await CollectAsync(
                    db.ProfessionalSupervisionContracts.AsNoTracking()
                        .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber,
                            c.Client != null ? c.Client.OwnerName : null, "عقد إشراف",
                            c.ContractDate, GlobalSearchContractSource.Supervision,
                            c.IsArchived)),
                    ContractFields));
                contracts.AddRange(await CollectAsync(
                    db.NewContracts.AsNoTracking()
                        .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber ?? string.Empty,
                            c.Client != null ? c.Client.OwnerName : null, "عقد قديم",
                            c.ContractDate, GlobalSearchContractSource.Legacy,
                            false)),
                    ContractFields));
            }

            var data = new GlobalSearchData
            {
                Clients = clients,
                Suppliers = suppliers,
                Invoices = invoices,
                Contracts = contracts,
                LicenseRequests = licenseRequests,
                SiteProjects = siteProjects,
                Employees = employees,
                Expenses = expenses
            };
            var result = Search(data, query, perKindLimit, effectiveRole, subject);
            return new GlobalSearchResult
            {
                Query = result.Query,
                Hits = result.Hits,
                TotalMatches = Math.Max(totalMatches, result.TotalMatches),
                PerKindLimit = result.PerKindLimit
            };
        }
    }
}
