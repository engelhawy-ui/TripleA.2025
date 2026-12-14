using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>أنواع النتائج في البحث الشامل (بند 10).</summary>
    public enum GlobalSearchKind
    {
        Client,
        Supplier,
        PurchaseInvoice,
        Contract,
        LicenseRequest
    }

    /// <summary>نتيجة بحث واحدة مصنفة النوع مع ملخص سطر واحد.</summary>
    public sealed class GlobalSearchHit
    {
        public GlobalSearchKind Kind { get; init; }
        public string KindLabel { get; init; } = string.Empty;
        public int Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Summary { get; init; } = string.Empty;

        /// <summary>
        /// true فقط حين يدعم التنقل الحالي تمرير معرف العنصر وفتحه بعينه
        /// (طلبات الترخيص/المعاملات: WorkflowDetailsWindow(int)).
        /// بقية الصفحات منشئها بلا معاملات، فيُفتح القسم فقط.
        /// </summary>
        public bool OpensExactItem { get; init; }

        /// <summary>وصف صريح لما سيحدث عند الضغط — يظهر في الواجهة.</summary>
        public string OpenHint => OpensExactItem
            ? "يفتح العنصر نفسه"
            : "يفتح القسم (الصفحة لا تقبل معرف عنصر)";
    }

    public sealed class GlobalSearchResult
    {
        public string Query { get; init; } = string.Empty;
        public IReadOnlyList<GlobalSearchHit> Hits { get; init; } = Array.Empty<GlobalSearchHit>();

        /// <summary>إجمالي المطابقات قبل تطبيق الحد.</summary>
        public int TotalMatches { get; init; }

        public int PerKindLimit { get; init; }

        /// <summary>true إن حُجبت نتائج بسبب الحد — يجب التصريح به في الواجهة.</summary>
        public bool Truncated => TotalMatches > Hits.Count;
    }

    // سجلات خفيفة للبحث: حقول العرض/المطابقة فقط، بلا مرفقات أو علاقات ثقيلة.
    public sealed record ClientSearchEntry(int Id, string Code, string Name, string? Phone,
        string? Piece, string? Neighborhood, string? District);
    public sealed record SupplierSearchEntry(int Id, string Name, string? Type, string? Phone);
    public sealed record InvoiceSearchEntry(int Id, string Number, string? SupplierName,
        string? ClientName, DateTime Date, decimal Total);
    public sealed record ContractSearchEntry(int Id, string Number, string? ClientName,
        string KindLabel, DateTime Date);
    public sealed record LicenseSearchEntry(int Id, string Title, string? ClientName,
        string? Status, string? LicenseNumber, string? TypeName);

    public sealed class GlobalSearchData
    {
        public IReadOnlyList<ClientSearchEntry> Clients { get; init; } = Array.Empty<ClientSearchEntry>();
        public IReadOnlyList<SupplierSearchEntry> Suppliers { get; init; } = Array.Empty<SupplierSearchEntry>();
        public IReadOnlyList<InvoiceSearchEntry> Invoices { get; init; } = Array.Empty<InvoiceSearchEntry>();
        public IReadOnlyList<ContractSearchEntry> Contracts { get; init; } = Array.Empty<ContractSearchEntry>();
        public IReadOnlyList<LicenseSearchEntry> LicenseRequests { get; init; } = Array.Empty<LicenseSearchEntry>();
    }

    /// <summary>
    /// بحث شامل واحد (بند 10): عملاء، موردون، فواتير شراء، عقود، طلبات ترخيص/معاملات.
    /// قراءة فقط — لا تعديل بيانات. المطابقة بعد تطبيع عربي (همزات/تاء مربوطة/ألف مقصورة/
    /// تشكيل/أرقام عربية) وتجاهل فواصل الهاتف. كل كلمات البحث يجب أن تطابق (AND).
    /// </summary>
    public static class GlobalSearchService
    {
        public const int DefaultPerKindLimit = 20;
        public const int MinQueryLength = 2;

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

        private static string JoinSummary(params string?[] parts) =>
            string.Join(" • ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

        /// <summary>بحث نقي في بيانات محملة — قابل للاختبار بلا قاعدة بيانات.</summary>
        public static GlobalSearchResult Search(GlobalSearchData data, string? query,
            int perKindLimit = DefaultPerKindLimit)
        {
            var normalized = Normalize(query);
            if (normalized.Length < MinQueryLength || data == null)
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

            void AddKind<T>(IEnumerable<T> entries,
                Func<T, IEnumerable<string?>> fields,
                Func<T, GlobalSearchHit> toHit)
            {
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

            AddKind(data.Clients,
                c => new[] { c.Name, c.Code, c.Phone, c.Piece, c.Neighborhood, c.District },
                c => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Client, KindLabel = "عميل", Id = c.Id,
                    Title = c.Name,
                    Summary = JoinSummary(
                        string.IsNullOrWhiteSpace(c.Code) ? null : $"كود {c.Code}",
                        string.IsNullOrWhiteSpace(c.Phone) ? null : $"هاتف {c.Phone}",
                        string.IsNullOrWhiteSpace(c.Piece) ? null : $"قطعة {c.Piece}",
                        string.IsNullOrWhiteSpace(c.Neighborhood) ? null : $"حي {c.Neighborhood}",
                        string.IsNullOrWhiteSpace(c.District) ? null : $"مجاورة {c.District}")
                });

            AddKind(data.Suppliers,
                s => new[] { s.Name, s.Type, s.Phone },
                s => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Supplier, KindLabel = "مورد", Id = s.Id,
                    Title = s.Name,
                    Summary = JoinSummary(s.Type,
                        string.IsNullOrWhiteSpace(s.Phone) ? null : $"هاتف {s.Phone}")
                });

            AddKind(data.Invoices,
                v => new[] { v.Number, v.SupplierName, v.ClientName },
                v => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.PurchaseInvoice, KindLabel = "فاتورة شراء", Id = v.Id,
                    Title = $"فاتورة {v.Number}",
                    Summary = JoinSummary(v.SupplierName,
                        v.Date.ToString("yyyy/MM/dd"),
                        $"{v.Total:N2} جنيه",
                        string.IsNullOrWhiteSpace(v.ClientName) ? null : $"عميل: {v.ClientName}")
                });

            AddKind(data.Contracts,
                c => new[] { c.Number, c.ClientName },
                c => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.Contract, KindLabel = "عقد", Id = c.Id,
                    Title = string.IsNullOrWhiteSpace(c.Number) ? c.KindLabel : $"{c.KindLabel} {c.Number}",
                    Summary = JoinSummary(c.ClientName, c.Date.ToString("yyyy/MM/dd"))
                });

            AddKind(data.LicenseRequests,
                l => new[] { l.Title, l.ClientName, l.LicenseNumber, l.TypeName, l.Status },
                l => new GlobalSearchHit
                {
                    Kind = GlobalSearchKind.LicenseRequest, KindLabel = "طلب ترخيص/معاملة", Id = l.Id,
                    Title = l.Title, OpensExactItem = true,
                    Summary = JoinSummary(l.ClientName, l.TypeName, l.Status,
                        string.IsNullOrWhiteSpace(l.LicenseNumber) ? null : $"رقم الترخيص {l.LicenseNumber}")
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
        /// </summary>
        public static async Task<GlobalSearchResult> SearchAsync(AppDbContext db, string? query,
            int perKindLimit = DefaultPerKindLimit)
        {
            if (Normalize(query).Length < MinQueryLength)
                return Search(new GlobalSearchData(), query, perKindLimit);

            var clients = await db.Clients.AsNoTracking()
                .Select(c => new ClientSearchEntry(c.ID, c.ClientCode, c.OwnerName,
                    c.PhoneNumber, c.PieceNumber, c.NeighborhoodNumber, c.DistrictNumber))
                .ToListAsync();
            var suppliers = await db.SuppliersOrContractors.AsNoTracking()
                .Select(s => new SupplierSearchEntry(s.ID, s.Name, s.Type, s.PhoneNumber))
                .ToListAsync();
            var invoices = await db.PurchaseInvoices.AsNoTracking()
                .Select(v => new InvoiceSearchEntry(v.ID, v.InvoiceNumber,
                    v.SupplierOrContractor != null ? v.SupplierOrContractor.Name : null,
                    v.Client != null ? v.Client.OwnerName : null,
                    v.InvoiceDate, v.TotalAmount))
                .ToListAsync();

            var contracts = new List<ContractSearchEntry>();
            contracts.AddRange(await db.ProfessionalLicenseContracts.AsNoTracking()
                .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber,
                    c.Client != null ? c.Client.OwnerName : null, "عقد ترخيص", c.ContractDate))
                .ToListAsync());
            contracts.AddRange(await db.ProfessionalSupervisionContracts.AsNoTracking()
                .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber,
                    c.Client != null ? c.Client.OwnerName : null, "عقد إشراف", c.ContractDate))
                .ToListAsync());
            contracts.AddRange(await db.NewContracts.AsNoTracking()
                .Select(c => new ContractSearchEntry(c.ID, c.ContractNumber ?? string.Empty,
                    c.Client != null ? c.Client.OwnerName : null, "عقد", c.ContractDate))
                .ToListAsync());

            var licenses = await db.Workflows.AsNoTracking()
                .Select(w => new LicenseSearchEntry(w.Id, w.Title,
                    w.Client != null ? w.Client.OwnerName : null,
                    w.Status,
                    w.LicenseDetail != null ? w.LicenseDetail.LicenseNumber : null,
                    w.WorkflowType != null ? w.WorkflowType.Name : null))
                .ToListAsync();

            return Search(new GlobalSearchData
            {
                Clients = clients,
                Suppliers = suppliers,
                Invoices = invoices,
                Contracts = contracts,
                LicenseRequests = licenses
            }, query, perKindLimit);
        }
    }
}
