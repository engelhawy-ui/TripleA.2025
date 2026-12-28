// ProfessionalDraftScreenLogic.cs — ربط الأسس المهنية ومسوداتها
// (قيد مزدوج/دفتر، ETA، مطابقة بنك، ضرائب، CRM، مخزن، HR،
// RFI) بواجهة قراءة/مسودة آمنة فقط.
//
// حدود صارمة لهذا الربط:
// - قراءة AsNoTracking من الجداول القائمة حيث يوجد مصدر حقيقي
//   (حركات الخزينة البنكية، حجز/حركات الخامات، الموظفون)،
//   ومسودات ذاكرية تُدخل يدويًا حيث لا مصدر (فرص CRM، RFI،
//   أسطر ضرائب، إعداد رواتب) — لا اختراع بيانات ولا نسب قانونية.
// - لا حفظ ولا SaveChanges ولا ترحيلات إنتاجية ولا تغيير أي
//   رقم قائم ولا إرسال خارجي (لا ETA ولا بنك ولا رسائل).
// - كل الحساب في الأسس النقية القائمة (FinanceCompliance
//   وCommercial/Office/SiteOperations وInventoryAndPartners)؛
//   هذا الملف تجميع/تحويل/تحليل نص مسودة فقط، قابل للاختبار
//   بلا واجهة.
using System.Globalization;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.FinanceCompliance;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using SimpleAccountingAppNew.Services.OfficeOperations;

namespace SimpleAccountingAppNew.Services.ProfessionalDrafts
{
    /// <summary>سطر حالة أساس واحد في نظرة المركز العامة.</summary>
    public sealed record FoundationStatusRow(
        string Feature,
        string Foundation,
        string Wiring,
        string SafetyBoundary);

    /// <summary>صف رصيد مخزن مشتق للعرض فقط.</summary>
    public sealed record WarehousePositionRow(
        string Material,
        string Unit,
        decimal Quantity,
        decimal Value,
        decimal AverageCost,
        string QuantityText,
        string ValueText,
        string AverageCostText,
        string Warnings);

    /// <summary>حركة كمية واحدة كما تُقرأ من حجز خامة قائم.</summary>
    public sealed record ReservationMovementInput(
        MaterialMovementType Type,
        DateTime Date,
        int Id,
        decimal Quantity,
        decimal UnitPrice);

    /// <summary>حجز خامة بحركاته كما يُقرأ للاشتقاق.</summary>
    public sealed record ReservationStockInput(
        string MaterialName,
        string Unit,
        IReadOnlyList<ReservationMovementInput> Movements);

    /// <summary>صف موظف للقراءة في تبويب HR (بلا إعادة حساب).</summary>
    public sealed record HrEmployeeRow(
        string Name,
        string Status,
        string HireDateText,
        string BaseSalaryText,
        string RecordedNetSalaryText);

    public static class ProfessionalDraftScreenLogic
    {
        public static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        /// <summary>
        /// كتالوج الأسس الثمانية وحالة ربطها وحد أمانها — مصدر
        /// واحد تعرضه الواجهة وتختبره الاختبارات، فلا ادعاء ربط
        /// غير موجود ولا إخفاء لما هو مسودة فقط.
        /// </summary>
        public static IReadOnlyList<FoundationStatusRow> Catalog { get; } =
            new[]
            {
                new FoundationStatusRow(
                    "قيد مزدوج / دفتر",
                    "DoubleEntry + AccountingBridge",
                    "مربوط: شاشة الدفتر الظلّي والإقفال (قراءة فقط)",
                    "قيود ذاكرية مشتقة؛ لا ترحيل إنتاجي ولا قفل فترة"),
                new FoundationStatusRow(
                    "ETA فاتورة إلكترونية",
                    "EInvoice + آلة حالات ETA (FinanceCompliance)",
                    "مربوط: مسودة من حسابات العميل + محاكاة حالة هنا",
                    "لا توقيع ولا إرسال للمنظومة من أي شاشة"),
                new FoundationStatusRow(
                    "مطابقة بنك",
                    "FinanceCompliance BankReconciliation",
                    "مربوط هنا: كشف CSV ملصوق × حركات «حساب بنكي» قراءة",
                    "نتيجة ذاكرية؛ لا حفظ مطابقة ولا قفل شهر فعلي"),
                new FoundationStatusRow(
                    "ضرائب (قيمة مضافة / نموذج 41)",
                    "FinanceCompliance TaxReports",
                    "مربوط هنا: أسطر مسودة بنسب صريحة لفترة مختارة",
                    "لا نسبة مفترضة ولا تقديم ولا ملف رسمي"),
                new FoundationStatusRow(
                    "CRM فرص",
                    "CommercialOperations CrmOpportunity",
                    "مربوط هنا: فرص مسودة ذاكرية وملخص خطها",
                    "لا جدول فرص بعد؛ لا تُشتق فرص من عملاء قائمين"),
                new FoundationStatusRow(
                    "مخزن",
                    "InventoryAndPartners Warehouse + جسر القيد",
                    "مربوط هنا: أرصدة مشتقة قراءة من حجز/حركات الخامات + محاكاة حركة",
                    "اشتقاق عرضي بمتوسط مرجح؛ لا رصيد رسمي ولا حفظ حركة"),
                new FoundationStatusRow(
                    "HR رواتب وإجازات",
                    "OfficeOperations EgyptianHr",
                    "مربوط هنا: موظفون قراءة + مسودة راتب/إجازة بإعداد صريح",
                    "لا نسبة تأمينات/شريحة مفترضة؛ فراغ الإعداد يوقف الحساب"),
                new FoundationStatusRow(
                    "RFI طلبات معلومات",
                    "SiteOperations SiteCorrespondence",
                    "مربوط هنا: طلبات مسودة ذاكرية بتحقق وانتقالات",
                    "لا حفظ ولا إرسال للمقاول/الاستشاري"),
            };

        // ---------- مطابقة البنك: دفتر من حركات الخزينة ----------

        /// <summary>
        /// قيود دفتر بنكية مرشحة للمطابقة من حركات الخزينة
        /// القائمة في شهر محدد: الداخل إلى «حساب بنكي» موجب،
        /// والخارج منه سالب (اتفاقية إشارة الأساس نفسها).
        /// مرآة استحقاق الأتعاب ليست نقدًا فتُستبعد، والحركة
        /// من البنك إلى البنك أثرها صفر فتُستبعد. لا مرجع
        /// بنكي مسجل على الحركة القائمة، فيبقى المرجع فارغًا
        /// صراحة ولا يُخترع — المطابقة حينها بالمبلغ والتاريخ.
        /// </summary>
        public static IReadOnlyList<BankLedgerEntry> BankLedgerFromTreasury(
            IEnumerable<TreasuryTransaction> movements, int year, int month)
        {
            var entries = new List<BankLedgerEntry>();
            foreach (var movement in movements
                         .Where(m => m.Date.Year == year && m.Date.Month == month)
                         .OrderBy(m => m.Date).ThenBy(m => m.Id))
            {
                if (movement.Type == TransactionType.SupervisionFeeAccrual)
                    continue;
                bool intoBank =
                    movement.ToAccount == TreasuryBalanceService.BankAccount;
                bool outOfBank =
                    movement.FromAccount == TreasuryBalanceService.BankAccount;
                if (intoBank == outOfBank)
                    continue; // لا يمس البنك، أو من البنك إلى البنك
                entries.Add(new BankLedgerEntry(
                    $"T-{movement.Id}",
                    DateOnly.FromDateTime(movement.Date),
                    intoBank ? movement.Amount : -movement.Amount,
                    Reference: null,
                    string.IsNullOrWhiteSpace(movement.Description)
                        ? "حركة خزينة بنكية"
                        : movement.Description.Trim()));
            }
            return entries;
        }

        // ---------- ضرائب: تحليل أسطر مسودة ----------

        /// <summary>
        /// أسطر قيمة مضافة مسودة، سطر لكل حركة:
        /// «مخرجات|الأساس|النسبة%» أو «مدخلات|الأساس|النسبة%»
        /// وتاريخها أول يوم في الفترة المختارة (مسودة فترة لا
        /// مستندات مؤرخة). النسبة صريحة دائمًا؛ سطر خاطئ يُسجَّل
        /// خطؤه برقمه ويُستكمل الباقي.
        /// </summary>
        public static (IReadOnlyList<VatEntry> Entries,
            IReadOnlyList<string> Errors) ParseVatDraftLines(
            string? text, TaxPeriodRange period)
        {
            var entries = new List<VatEntry>();
            var errors = new List<string>();
            int lineNumber = 0;
            foreach (string raw in Lines(text))
            {
                lineNumber++;
                string[] parts = raw.Split('|');
                if (parts.Length != 3
                    || !TryDirection(parts[0], out var direction)
                    || !TryDecimal(parts[1], out decimal baseAmount)
                    || !TryDecimal(parts[2], out decimal rate))
                {
                    errors.Add(
                        $"سطر {lineNumber}: الصيغة «مخرجات|الأساس|النسبة» " +
                        "أو «مدخلات|الأساس|النسبة».");
                    continue;
                }
                entries.Add(new VatEntry(
                    $"VAT-{lineNumber}", period.From, direction,
                    baseAmount, rate));
            }
            return (entries, errors);
        }

        /// <summary>
        /// أسطر خصم وإضافة (نموذج 41) مسودة:
        /// «المورد|الأساس|النسبة%» واختياريًا «|الرقم الضريبي».
        /// </summary>
        public static (IReadOnlyList<WithholdingEntry> Entries,
            IReadOnlyList<string> Errors) ParseWithholdingDraftLines(
            string? text, TaxPeriodRange period)
        {
            var entries = new List<WithholdingEntry>();
            var errors = new List<string>();
            int lineNumber = 0;
            foreach (string raw in Lines(text))
            {
                lineNumber++;
                string[] parts = raw.Split('|');
                if (parts.Length is < 3 or > 4
                    || string.IsNullOrWhiteSpace(parts[0])
                    || !TryDecimal(parts[1], out decimal baseAmount)
                    || !TryDecimal(parts[2], out decimal rate))
                {
                    errors.Add(
                        $"سطر {lineNumber}: الصيغة «المورد|الأساس|النسبة» " +
                        "واختياريًا «|الرقم الضريبي».");
                    continue;
                }
                string supplier = parts[0].Trim();
                entries.Add(new WithholdingEntry(
                    $"WHT-{lineNumber}", period.From,
                    SupplierId: supplier, SupplierName: supplier,
                    SupplierTaxId: parts.Length == 4
                        && !string.IsNullOrWhiteSpace(parts[3])
                        ? parts[3].Trim() : null,
                    baseAmount, rate));
            }
            return (entries, errors);
        }

        private static bool TryDirection(
            string text, out VatDirection direction)
        {
            string value = text.Trim();
            if (value is "مخرجات" || value.Equals(
                    "output", StringComparison.OrdinalIgnoreCase))
            {
                direction = VatDirection.Output;
                return true;
            }
            if (value is "مدخلات" || value.Equals(
                    "input", StringComparison.OrdinalIgnoreCase))
            {
                direction = VatDirection.Input;
                return true;
            }
            direction = default;
            return false;
        }

        // ---------- HR: شرائح مسودة وصفوف موظفين ----------

        /// <summary>
        /// شرائح ضريبة كسب عمل مسودة كما يكتبها المسؤول:
        /// «من-إلى:النسبة؛ من-:النسبة» (إلى فارغة = بلا سقف).
        /// لا جدول مدمج هنا إطلاقًا؛ الفراغ يعني غير مُعدّ.
        /// </summary>
        public static (IReadOnlyList<IncomeTaxBracket> Brackets,
            IReadOnlyList<string> Errors) ParsePayrollBrackets(string? text)
        {
            var brackets = new List<IncomeTaxBracket>();
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return (brackets, errors);
            foreach (string raw in text.Split(
                         new[] { ';', '؛', '\n' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                string[] halves = part.Split(':');
                string[] range = halves.Length == 2
                    ? halves[0].Split('-') : Array.Empty<string>();
                if (range.Length != 2
                    || !TryDecimal(range[0], out decimal from)
                    || !TryDecimal(halves[1], out decimal rate)
                    || (range[1].Trim().Length > 0
                        && !TryDecimal(range[1], out _)))
                {
                    errors.Add(
                        $"شريحة «{part}»: الصيغة «من-إلى:النسبة» " +
                        "و«من-:النسبة» للأخيرة بلا سقف.");
                    continue;
                }
                decimal? to = range[1].Trim().Length == 0
                    ? null
                    : decimal.Parse(range[1].Trim(),
                        CultureInfo.InvariantCulture);
                brackets.Add(new IncomeTaxBracket(from, to, rate));
            }
            return (brackets, errors);
        }

        /// <summary>صفوف موظفين للقراءة كما هي مسجلة، بلا إعادة حساب صافي.</summary>
        public static IReadOnlyList<HrEmployeeRow> EmployeeRows(
            IEnumerable<Employee> employees) =>
            employees
                .OrderBy(e => e.Name, StringComparer.CurrentCulture)
                .Select(e => new HrEmployeeRow(
                    e.Name,
                    e.StatusDisplay,
                    e.HireDate == default
                        ? "—"
                        : e.HireDate.ToString(
                            "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Money(e.BaseSalary),
                    Money(e.NetSalary)))
                .ToList();

        // ---------- مخزن: أرصدة مشتقة من حجز الخامات ----------

        /// <summary>
        /// رصيد موقع مشتق لكل خامة/وحدة بتطبيق حركات الحجز
        /// القائمة زمنيًا على منطق المخزن (متوسط مرجح):
        /// استلام وارد بسعره، وتنفيذ/مرتجع مورد منصرف، وهالك
        /// تسوية نقص، وإلغاء حجز لم يدخل المخزن أصلًا فيُتخطى.
        /// حركة لا يقبلها المنطق (منصرف أكبر من الرصيد مثلًا)
        /// تظهر تحذيرًا على الصف ولا تُسقط بقية الاشتقاق.
        /// هذا اشتقاق عرضي لا رصيد رسمي: مصدره حجز مواقع
        /// بعينها لا مخزن عام.
        /// </summary>
        public static IReadOnlyList<WarehousePositionRow> WarehousePositions(
            IEnumerable<ReservationStockInput> reservations)
        {
            var rows = new List<WarehousePositionRow>();
            foreach (var group in reservations
                         .GroupBy(r => (r.MaterialName.Trim(), r.Unit.Trim()))
                         .OrderBy(g => g.Key.Item1,
                             StringComparer.CurrentCulture))
            {
                var position = StockPosition.Empty;
                var warnings = new List<string>();
                var movements = group
                    .SelectMany(r => r.Movements)
                    .OrderBy(m => m.Date).ThenBy(m => m.Id);
                foreach (var movement in movements)
                {
                    StockMovementInput? input = movement.Type switch
                    {
                        MaterialMovementType.Receipt => new StockMovementInput(
                            StockMovementKind.Receipt,
                            movement.Quantity, movement.UnitPrice),
                        MaterialMovementType.Consumption => new StockMovementInput(
                            StockMovementKind.Issue, movement.Quantity),
                        MaterialMovementType.Waste => new StockMovementInput(
                            StockMovementKind.AdjustmentDecrease,
                            movement.Quantity),
                        MaterialMovementType.ReturnToSupplier => new StockMovementInput(
                            StockMovementKind.Issue, movement.Quantity),
                        _ => null // إلغاء حجز: لم يدخل مخزن الموقع
                    };
                    if (input is null || movement.Quantity <= 0m)
                        continue;
                    var result = WarehouseLogic.Apply(position, input);
                    if (result.IsValid)
                        position = result.Position;
                    else
                        warnings.AddRange(result.Validation.Errors);
                }
                rows.Add(new WarehousePositionRow(
                    group.Key.Item1, group.Key.Item2,
                    position.Quantity, position.Value,
                    position.AverageCost,
                    position.Quantity.ToString(
                        "#,##0.####", CultureInfo.InvariantCulture),
                    Money(position.Value),
                    Money(position.AverageCost),
                    warnings.Count == 0
                        ? "—"
                        : string.Join("؛ ", warnings.Distinct())));
            }
            return rows;
        }

        // ---------- أدوات تحليل مشتركة ----------

        private static IEnumerable<string> Lines(string? text) =>
            (text ?? string.Empty)
            .Split('\n')
            .Select(line => line.Trim().TrimEnd('\r'))
            .Where(line => line.Length > 0);

        /// <summary>رقم مسودة: أرقام عربية وفواصل آلاف وعلامة ٪ مقبولة.</summary>
        public static bool TryDecimal(string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            string cleaned = text.Trim()
                .Replace("٪", string.Empty)
                .Replace("%", string.Empty)
                .Replace(",", string.Empty)
                .Replace("٬", string.Empty)
                .Replace("٫", ".");
            var chars = cleaned.Select(c =>
                c is >= '٠' and <= '٩' ? (char)('0' + (c - '٠')) : c);
            return decimal.TryParse(
                new string(chars.ToArray()),
                NumberStyles.Number, CultureInfo.InvariantCulture,
                out value);
        }
    }
}
