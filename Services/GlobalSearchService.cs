using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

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
        string KindLabel, DateTime Date, GlobalSearchContractSource Source);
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

        /// <summary>تطبيع عربي للمقارنة: همزات، تاء مربوطة، ألف مقصورة، تشكيل، أرقام عربية.</summary>
        public static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (var ch in text.Trim())
            {
                char c = ch;
                switch (c)
                {
                    case 'أ': case 'إ': case 'آ': case 'ٱ': c = 'ا'; break;
                    case 'ة': c = 'ه'; break;
                    case 'ى': c = 'ي'; break;
                    case 'ؤ': c = 'و'; break;
                    case 'ئ': c = 'ي'; break;
                    case 'ـ': continue; // تطويل
                    default:
                        if (c >= 'ً' && c <= 'ٟ') continue; // تشكيل
                        if (c == 'ٰ') continue;               // ألف خنجرية
                        if (c >= '٠' && c <= '٩') c = (char)('0' + (c - '٠'));
                        else if (c >= '۰' && c <= '۹') c = (char)('0' + (c - '۰'));
                        break;
                }
                sb.Append(char.ToLowerInvariant(c));
            }
            // توحيد المسافات
            return string.Join(" ", sb.ToString()
                .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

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
        /// بحث نقي في بيانات محملة — قابل للاختبار بلا قاعدة بيانات.
        /// <paramref name="role"/> غائب = لا نتائج (لا صلاحية بلا دور).
        /// </summary>
        public static GlobalSearchResult Search(GlobalSearchData data, string? query,
            int perKindLimit = DefaultPerKindLimit, UserRole? role = null)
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

            AddKind(GlobalSearchKind.Client, data.Clients,
                c => new[] { c.Name, c.Code, c.Phone, c.Piece, c.Neighborhood, c.District },
                c => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Client, KindLabel = "عميل", Id = c.Id,
                    Title = c.Name, OpensExactItem = true,
                    Summary = JoinSummary(
                        string.IsNullOrWhiteSpace(c.Code) ? null : $"كود {c.Code}",
                        string.IsNullOrWhiteSpace(c.Phone) ? null : $"هاتف {c.Phone}",
                        string.IsNullOrWhiteSpace(c.Piece) ? null : $"قطعة {c.Piece}",
                        string.IsNullOrWhiteSpace(c.Neighborhood) ? null : $"حي {c.Neighborhood}",
                        string.IsNullOrWhiteSpace(c.District) ? null : $"مجاورة {c.District}")
                });

            AddKind(GlobalSearchKind.Supplier, data.Suppliers,
                s => new[] { s.Name, s.Type, s.Phone },
                s => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Supplier, KindLabel = "مورد", Id = s.Id,
                    Title = s.Name, OpensExactItem = true,
                    Summary = JoinSummary(s.Type,
                        string.IsNullOrWhiteSpace(s.Phone) ? null : $"هاتف {s.Phone}")
                });

            AddKind(GlobalSearchKind.PurchaseInvoice, data.Invoices,
                v => new[] { v.Number, v.SupplierName, v.ClientName },
                v => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.PurchaseInvoice, KindLabel = "فاتورة شراء", Id = v.Id,
                    Title = $"فاتورة {v.Number}", OpensExactItem = true,
                    Summary = JoinSummary(v.SupplierName,
                        v.Date.ToString("yyyy/MM/dd"),
                        $"{v.Total:N2} جنيه",
                        string.IsNullOrWhiteSpace(v.ClientName) ? null : $"عميل: {v.ClientName}")
                });

            AddKind(GlobalSearchKind.Contract, data.Contracts,
                c => new[] { c.Number, c.ClientName },
                c => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Contract, KindLabel = "عقد", Id = c.Id,
                    ContractSource = c.Source,
                    OpensExactItem = c.Source != GlobalSearchContractSource.Legacy,
                    Title = string.IsNullOrWhiteSpace(c.Number) ? c.KindLabel : $"{c.KindLabel} {c.Number}",
                    Summary = JoinSummary(c.ClientName, c.Date.ToString("yyyy/MM/dd"))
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
                p => new[] { p.Name, p.Code, p.ClientName, p.Piece, p.City, p.Status },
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

            // المصروف الشخصي محجوب عمّن لا يملك عرض السجلات المالية
            // حتى لو وصلت بياناته إلى هنا (دفاع مزدوج مع استعلام التحميل)
            bool canSeePersonal = PermissionService.Can(
                role, AppPermission.ViewFinancialRecords);
            AddKind(GlobalSearchKind.OfficeExpense,
                data.Expenses.Where(x => canSeePersonal || !x.IsPersonal),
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

        /// <summary>
        /// تحميل خفيف قراءة فقط (AsNoTracking وإسقاط حقول البحث فقط — بلا مرفقات فواتير)
        /// ثم بحث في الذاكرة؛ مناسب لحجم بيانات مكتب، والتطبيع العربي لا يترجم إلى SQL.
        /// لا تُحمَّل أصلًا أنواع لا يحق للدور رؤيتها.
        /// <paramref name="role"/> غائب = دور المستخدم الحالي، وغياب
        /// الجلسة = لا نتائج.
        /// </summary>
        public static async Task<GlobalSearchResult> SearchAsync(AppDbContext db, string? query,
            int perKindLimit = DefaultPerKindLimit, UserRole? role = null)
        {
            var effectiveRole = role ?? PermissionService.CurrentRole;
            if (Normalize(query).Length < MinQueryLength || effectiveRole == null)
                return Search(new GlobalSearchData(), query, perKindLimit, effectiveRole);

            bool Can(GlobalSearchKind kind) => CanSeeKind(effectiveRole, kind);
            bool canSeePersonal = PermissionService.Can(
                effectiveRole, AppPermission.ViewFinancialRecords);
            var data = new GlobalSearchData
            {
                Clients = Can(GlobalSearchKind.Client)
                    ? await db.Clients.AsNoTracking()
                        .Select(c => new ClientSearchEntry(c.ID, c.ClientCode, c.OwnerName,
                            c.PhoneNumber, c.PieceNumber, c.NeighborhoodNumber, c.DistrictNumber))
                        .ToListAsync()
                    : Array.Empty<ClientSearchEntry>(),
                Suppliers = Can(GlobalSearchKind.Supplier)
                    ? await db.SuppliersOrContractors.AsNoTracking()
                        .Select(s => new SupplierSearchEntry(s.ID, s.Name, s.Type, s.PhoneNumber))
                        .ToListAsync()
                    : Array.Empty<SupplierSearchEntry>(),
                Invoices = Can(GlobalSearchKind.PurchaseInvoice)
                    ? await db.PurchaseInvoices.AsNoTracking()
                        .Select(v => new InvoiceSearchEntry(v.ID, v.InvoiceNumber,
                            v.SupplierOrContractor != null ? v.SupplierOrContractor.Name : null,
                            v.Client != null ? v.Client.OwnerName : null,
                            v.InvoiceDate, v.TotalAmount))
                        .ToListAsync()
                    : Array.Empty<InvoiceSearchEntry>(),
                LicenseRequests = Can(GlobalSearchKind.LicenseRequest)
                    ? await db.Workflows.AsNoTracking()
                        .Select(w => new LicenseSearchEntry(w.Id, w.Title,
                            w.Client != null ? w.Client.OwnerName : null,
                            w.Status,
                            w.LicenseDetail != null ? w.LicenseDetail.LicenseNumber : null,
                            w.WorkflowType != null ? w.WorkflowType.Name : null))
                        .ToListAsync()
                    : Array.Empty<LicenseSearchEntry>(),
                SiteProjects = Can(GlobalSearchKind.SiteProject)
                    ? await db.SiteProjects.AsNoTracking()
                        .Select(p => new SiteProjectSearchEntry(p.Id, p.ProjectCode,
                            p.ProjectName,
                            p.Client != null ? p.Client.OwnerName : null,
                            p.Status, p.PieceNumber, p.City))
                        .ToListAsync()
                    : Array.Empty<SiteProjectSearchEntry>(),
                Employees = Can(GlobalSearchKind.Employee)
                    ? await db.Employees.AsNoTracking()
                        .Select(e => new EmployeeSearchEntry(e.Id, e.Name, e.JobTitle,
                            e.Status == EmployeeStatus.Active ? "نشط"
                            : e.Status == EmployeeStatus.OnLeave ? "إجازة"
                            : e.Status == EmployeeStatus.Resigned ? "مستقيل"
                            : e.Status == EmployeeStatus.Terminated ? "منتهي خدمته"
                            : "متقاعد"))
                        .ToListAsync()
                    : Array.Empty<EmployeeSearchEntry>(),
                Expenses = Can(GlobalSearchKind.OfficeExpense)
                    ? await db.OfficeExpenses.AsNoTracking()
                        // الشخصي لا يُحمَّل أصلًا لغير مالك عرض السجلات المالية
                        .Where(x => canSeePersonal || x.ExpenseType != "شخصي")
                        .Select(x => new ExpenseSearchEntry(x.ID, x.Description,
                            x.Category, x.Receiver, x.Date, x.Amount, x.ExpenseType))
                        .ToListAsync()
                    : Array.Empty<ExpenseSearchEntry>()
            };

            if (Can(GlobalSearchKind.Contract))
            {
                var contracts = new List<ContractSearchEntry>();
                contracts.AddRange(await db.ProfessionalLicenseContracts.AsNoTracking()
                    .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber,
                        c.Client != null ? c.Client.OwnerName : null, "عقد ترخيص",
                        c.ContractDate, GlobalSearchContractSource.License))
                    .ToListAsync());
                contracts.AddRange(await db.ProfessionalSupervisionContracts.AsNoTracking()
                    .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber,
                        c.Client != null ? c.Client.OwnerName : null, "عقد إشراف",
                        c.ContractDate, GlobalSearchContractSource.Supervision))
                    .ToListAsync());
                contracts.AddRange(await db.NewContracts.AsNoTracking()
                    .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber ?? string.Empty,
                        c.Client != null ? c.Client.OwnerName : null, "عقد قديم",
                        c.ContractDate, GlobalSearchContractSource.Legacy))
                    .ToListAsync());
                data = new GlobalSearchData
                {
                    Clients = data.Clients,
                    Suppliers = data.Suppliers,
                    Invoices = data.Invoices,
                    Contracts = contracts,
                    LicenseRequests = data.LicenseRequests,
                    SiteProjects = data.SiteProjects,
                    Employees = data.Employees,
                    Expenses = data.Expenses
                };
            }

            return Search(data, query, perKindLimit, effectiveRole);
        }
    }
}
