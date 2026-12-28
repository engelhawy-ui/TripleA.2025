// MorningBoardService.cs
// [بند 14] لوحة صباح المكتب: بطاقات حالة حقيقية لحظة الفتح في
// الرئيسية المستضافة ولوحة التحكم من مصدر حسابي
// واحد هنا، فلا تختلف الأرقام بين الشاشتين ولا عن التصدير/الطباعة.
//
// كل رقم من تعريفه الموحّد القائم، لا حساب موازٍ:
//  - رصيد الخزينة الرسمي وتفصيله (كاش/بنك/محفظة/عهد):
//    TreasuryBalanceService.GetBreakdown (العهد داخلة في الإجمالي،
//    وبطاقة «العهد المفتوحة» تفصيل منها لا مبلغ إضافي فوقه).
//  - مستحقات العملاء: أرصدة العملاء السالبة بتعريف ملخص الأرصدة
//    الضيق في FinancialSummaryService (وارد − (مصروف + تكلفة
//    مشتريات + مرآة أتعاب إشراف))، وهي تشمل أتعاب الإشراف
//    المستحقة عبر المرآة، فلا تُضاف مستحقات الإشراف من التنبيهات
//    مرة ثانية فوقها (ازدواج).
//  - مستحق الموردين: فواتير دافعها المكتب فقط
//    (FinancialSummaryService.SupplierDebtPayer) ناقص الدفعات
//    الداخلة في رصيد المورد (SupplierBalancePaymentFilter)،
//    ويُجمع موجب كل مورد على حدة بلا مقاصة مع مورد مدفوع له زيادة.
//  - تراخيص متوقفة وعقود تنتهي: عدّ تنبيهات SmartAlertsService
//    الحية بنفس حدودها (ترخيص واقف 14 يومًا/خطوة متأخرة/استيفاء،
//    عقد انتهى أو ينتهي خلال 30 يومًا) — لا تعريف ثانٍ هنا.
//
// التحليل المطابق للتقارير المتقدمة (دخل/مصروفات/شهري/فئات/أعلى
// عملاء/أحدث معاملات) حُذف من لوحة التحكم؛ مكانه مركز التقارير،
// وتصدير/طباعة اللوحة يعكسان هذه البطاقات والتنبيهات فقط.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>مدخل رصيد مورد واحد للباني النقي.</summary>
    /// <param name="OfficeInvoicesTotal">فواتير دافعها المكتب فقط.</param>
    /// <param name="BalancePaymentsTotal">دفعات داخلة في رصيد المورد
    /// بصيغة SupplierBalancePaymentFilter.</param>
    public sealed record SupplierBalanceInput(
        int SupplierId, decimal OfficeInvoicesTotal, decimal BalancePaymentsTotal,
        decimal CertificateNetLiabilityTotal = 0m)
    {
        // صافي التزام مستخلصات BOQ داخل الرصيد بتعريف كشف
        // المقاول نفسه (إجمالي قبل الاحتجاز ناقص الخصومات) —
        // إفراج الاحتجاز إعادة تصنيف داخل الالتزام لا مدين
        // جديد، فلا يغيّر هذا الرقم.
        public decimal Balance => OfficeInvoicesTotal
            + CertificateNetLiabilityTotal - BalancePaymentsTotal;
    }

    /// <summary>لقطة بطاقات صباح المكتب كما تُعرض وتُصدَّر.</summary>
    public sealed class MorningBoardSnapshot
    {
        public DateTime Date { get; init; }

        /// <summary>رصيد الخزينة الرسمي بتفصيله (العهد داخلة في Total).</summary>
        public TreasuryBalanceBreakdown Treasury { get; init; } = new();

        /// <summary>مجموع الأرصدة السالبة للعملاء (المستحق عليهم) وعددها.</summary>
        public decimal ClientReceivablesTotal { get; init; }
        public int ClientReceivablesCount { get; init; }

        /// <summary>مجموع أرصدة الموردين الموجبة (المستحق لهم) وعددها.</summary>
        public decimal SupplierDueTotal { get; init; }
        public int SupplierDueCount { get; init; }

        /// <summary>عهد مفتوحة: صفوف CustodyAging نفسها التي
        /// تُصدَّر جدولًا (مصدر واحد للعدّ والتصدير، مربوطة
        /// بالموظف/الحساب) — تفصيل من رصيد الخزينة لا فوقه.</summary>
        public int OpenCustodyCount { get; init; }

        /// <summary>منها أرصدة عهدة سالبة (صرف زائد/مستحق
        /// للشخص) — تُسمّى سالبة لا «عهدة مفتوحة» عادية.</summary>
        public int NegativeCustodyCount { get; init; }
        public IReadOnlyList<KeyValuePair<string, decimal>> OpenCustodyByPerson { get; init; } =
            Array.Empty<KeyValuePair<string, decimal>>();

        public int StalledLicensesCount { get; init; }
        public int UrgentStalledLicensesCount { get; init; }

        /// <summary>عقود انتهت حديثًا أو تنتهي خلال نافذة التنبيهات (30 يومًا).</summary>
        public int ExpiringContractsCount { get; init; }
        public int ExpiredContractsCount { get; init; }

        /// <summary>مستندات قربت تنتهي/منتهية بتنبيه حي (بند 11).</summary>
        public int ExpiringDocumentsCount { get; init; }
        public int ExpiredDocumentsCount { get; init; }
        public int UpcomingContractsCount => ExpiringContractsCount - ExpiredContractsCount;

        /// <summary>أعمار مديونية الموردين 0-30/31-60/+60 (بند 19) —
        /// تفصيل لمستحق الموردين أعلاه لا مبلغ فوقه.</summary>
        public DebtAgingResult DebtAging { get; init; } =
            new(new AgingBucket(0, 0), new AgingBucket(0, 0), new AgingBucket(0, 0), null, 0);

        /// <summary>أقدم عهدة مفتوحة بعمرها (بند 19)، أو null إن لا عهد مفتوحة.</summary>
        public OpenCustodyAging? OldestOpenCustody { get; init; }

        /// <summary>كل العهد المفتوحة بأعمارها مرتبة بالأقدم (للعرض/التصدير).</summary>
        public IReadOnlyList<OpenCustodyAging> CustodyAging { get; init; } =
            Array.Empty<OpenCustodyAging>();

        /// <summary>التنبيهات الذكية الحية نفسها (للقائمة والتصدير).</summary>
        public IReadOnlyList<SmartAlert> Alerts { get; init; } = Array.Empty<SmartAlert>();

        /// <summary>سطر شرائح أعمار المديونية لبطاقة الموردين (بند 19).</summary>
        public string DebtAgingText => DebtAging.Total > 0
            ? $"الأعمار: 0-30 يوم {DebtAging.Days0To30.Amount:N2} • " +
              $"31-60 يوم {DebtAging.Days31To60.Amount:N2} • " +
              $"أقدم من 60 يوم {DebtAging.Over60.Amount:N2} ج.م"
            : "لا مديونية موردين قائمة";

        /// <summary>سطر أقدم عهدة مفتوحة لبطاقة العهد (بند 19)،
        /// مع تسمية السالب باسمه إن وُجد.</summary>
        public string OldestCustodyText =>
            (OldestOpenCustody == null
                ? NegativeCustodyCount > 0
                    ? "لا عهد موجبة مفتوحة"
                    : "لا عهد مفتوحة"
                : $"أقدم عهدة مفتوحة: {OldestOpenCustody.AccountName} " +
                  $"({OldestOpenCustody.Balance:N2} ج.م) منذ {OldestOpenCustody.OldestAgeDays} يوم")
            + (NegativeCustodyCount > 0
                ? $"\nمنها {NegativeCustodyCount} رصيد عهدة سالب (صرف زائد عن العهدة — مستحق للشخص لا عليه)"
                : string.Empty);

        /// <summary>سطر عدّ العهد لبطاقة اللوحة/الرئيسية.</summary>
        public string CustodyCountText => OpenCustodyCount == 0
            ? "لا عهد مفتوحة"
            : $"{OpenCustodyCount} عهدة غير مصفاة لدى أفراد" +
              (NegativeCustodyCount > 0
                  ? $" (منها {NegativeCustodyCount} سالبة)"
                  : string.Empty) +
              " — داخلة في رصيد الخزينة لا فوقه";
    }

    /// <summary>بناء اللقطة من مدخلات نقية — قابل للاختبار بلا قاعدة.</summary>
    public static class MorningBoardBuilder
    {
        public static MorningBoardSnapshot Build(
            IEnumerable<TreasuryTransaction> treasuryTransactions,
            IEnumerable<Transaction> clientTransactions,
            IEnumerable<SupplierBalanceInput> supplierBalances,
            IReadOnlyList<SmartAlert> alerts,
            DateTime today,
            DebtAgingResult? debtAging = null)
        {
            var treasuryList = treasuryTransactions.ToList();
            var treasury = TreasuryBalanceService.GetBreakdown(treasuryList);
            // أعمار العهد FIFO من الحركات نفسها (بند 19)
            var custodyAging = CustodyAgingLogic.Compute(treasuryList, today);

            // رصيد العميل بتعريف ملخص الأرصدة: وارد يزيده، ومصروف +
            // تكلفة مشتريات + مرآة أتعاب إشراف تنقصه. غيرها (إيداع/
            // دفع عميل/تحويل...) خارج التعريف الضيق كما في الكشف.
            decimal receivablesTotal = 0;
            int receivablesCount = 0;
            foreach (var group in FinancialSummaryService
                         .DeduplicateChangeOrderMirrors(clientTransactions)
                         .Where(t => t.ClientId.HasValue)
                         .GroupBy(t => t.ClientId!.Value))
            {
                decimal balance = 0;
                foreach (var t in group)
                {
                    if (FinancialSummaryService.IsClientBalanceCreditType(t.Type))
                        balance += t.Amount;
                    else if (FinancialSummaryService.IsClientBalanceDebitType(t.Type))
                        balance -= t.Amount;
                }
                if (balance < 0)
                {
                    receivablesTotal += -balance;
                    receivablesCount++;
                }
            }

            decimal supplierDueTotal = 0;
            int supplierDueCount = 0;
            foreach (var supplier in supplierBalances)
            {
                if (supplier.Balance > 0)
                {
                    supplierDueTotal += supplier.Balance;
                    supplierDueCount++;
                }
            }

            // مصدر واحد للعدّ والتصدير: صفوف CustodyAging
            // (بالموظف/الحساب) هي جدول التصدير نفسه، فلا يختلف
            // عدّ البطاقة عن صفوف الجدول عند حساب «عهدة» عام
            // لموظفين أو حسابين لموظف واحد. CustodyByPerson
            // بالاسم وحده كان يدمج/يفصل بخلاف الجدول.
            var openCustody = custodyAging
                .OrderByDescending(c => Math.Abs(c.Balance))
                .Select(c => new KeyValuePair<string, decimal>(
                    c.AccountName, c.Balance))
                .ToList();

            var stalled = alerts
                .Where(a => a.Kind == SmartAlertKind.LicenseStalled).ToList();
            var expiring = alerts
                .Where(a => a.Kind == SmartAlertKind.ContractExpiring).ToList();
            var expiringDocuments = alerts
                .Where(a => a.Kind == SmartAlertKind.DocumentExpiring)
                .ToList();

            return new MorningBoardSnapshot
            {
                Date = today.Date,
                Treasury = treasury,
                ClientReceivablesTotal = receivablesTotal,
                ClientReceivablesCount = receivablesCount,
                SupplierDueTotal = supplierDueTotal,
                SupplierDueCount = supplierDueCount,
                OpenCustodyCount = custodyAging.Count,
                NegativeCustodyCount = custodyAging.Count(c => c.Balance < 0),
                OpenCustodyByPerson = openCustody,
                StalledLicensesCount = stalled.Count,
                UrgentStalledLicensesCount = stalled.Count(a =>
                    a.Priority >= NotificationPriority.High),
                ExpiringContractsCount = expiring.Count,
                ExpiredContractsCount = expiring.Count(a =>
                    a.DueDate.HasValue && a.DueDate.Value.Date < today.Date),
                ExpiringDocumentsCount = expiringDocuments.Count,
                ExpiredDocumentsCount = expiringDocuments.Count(a =>
                    a.DueDate.HasValue && a.DueDate.Value.Date < today.Date),
                DebtAging = debtAging ?? new DebtAgingResult(
                    new AgingBucket(0, 0), new AgingBucket(0, 0),
                    new AgingBucket(0, 0), null, 0),
                CustodyAging = custodyAging,
                OldestOpenCustody = custodyAging
                    .Where(c => c.Balance > 0 && c.OldestOpenDate.HasValue)
                    .OrderByDescending(c => c.OldestAgeDays)
                    .FirstOrDefault(),
                Alerts = alerts
            };
        }
    }

    /// <summary>جمع مدخلات اللوحة من القاعدة — قراءة فقط.</summary>
    public static class MorningBoardService
    {
        public static MorningBoardSnapshot Load(AppDbContext context, DateTime today)
        {
            var treasuryTransactions = context.TreasuryTransactions
                .AsNoTracking()
                .ToList();

            var clientBalanceTypes = FinancialSummaryService.ClientBalanceCreditTypes
                .Concat(FinancialSummaryService.ClientBalanceDebitTypes)
                .ToArray();
            var clientTransactions = context.Transactions
                .AsNoTracking()
                .Where(t => t.ClientId != null && clientBalanceTypes.Contains(t.Type))
                .ToList();

            var invoiceTotals = context.PurchaseInvoices
                .AsNoTracking()
                .Where(i => i.Payer == FinancialSummaryService.SupplierDebtPayer)
                .GroupBy(i => i.SupplierOrContractorId)
                .Select(g => new { SupplierId = g.Key, Total = g.Sum(i => i.TotalAmount) })
                .ToList()
                .ToDictionary(x => x.SupplierId, x => x.Total);
            var paymentTotals = context.SupplierPayments
                .AsNoTracking()
                .Where(FinancialSummaryService.SupplierBalancePaymentFilter)
                .GroupBy(p => p.SupplierOrContractorId)
                .Select(g => new { SupplierId = g.Key, Total = g.Sum(p => p.Amount) })
                .ToList()
                .ToDictionary(x => x.SupplierId, x => x.Total);
            // مستخلصات BOQ في الملخص بتعريف كشف المقاول نفسه
            var certificateLiability = FinancialSummaryService
                .CertificateNetLiabilityBySupplier(
                    context.ContractorCertificateInvoices
                        .AsNoTracking().ToList(),
                    context.ProgressCertificates
                        .AsNoTracking().ToList(),
                    today);
            var supplierBalances = invoiceTotals.Keys
                .Union(paymentTotals.Keys)
                .Union(certificateLiability.Keys)
                .Select(id => new SupplierBalanceInput(
                    id,
                    invoiceTotals.TryGetValue(id, out var inv) ? inv : 0m,
                    paymentTotals.TryGetValue(id, out var pay) ? pay : 0m,
                    certificateLiability.TryGetValue(id, out var cert)
                        ? cert : 0m))
                .ToList();

            var alerts = SmartAlertsService.Load(context, today);
            var debtAging = SmartAlertsService.LoadDebtAging(context, today);

            return MorningBoardBuilder.Build(
                treasuryTransactions, clientTransactions, supplierBalances,
                alerts, today, debtAging);
        }
    }

    /// <summary>
    /// مستند تصدير/طباعة لوحة الصباح: البطاقات نفسها بقيم مكتوبة
    /// النوع، ثم العهد المفتوحة والتنبيهات الحية — لا تحليل دخل/
    /// مصروفات (ذلك في التقارير المتقدمة بمركز التقارير).
    /// </summary>
    public static class MorningBoardReportBuilder
    {
        public const string ReportTitle = "لوحة صباح المكتب";

        public static ReportDocument Build(
            MorningBoardSnapshot snapshot,
            string? officeName,
            string? logoPath,
            DateTime issuedAt)
        {
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    ReportType = "لوحة_صباح_المكتب",
                    Title = ReportTitle,
                    PeriodText = $"حالة المكتب يوم {snapshot.Date:yyyy-MM-dd}",
                    AppliedFilters = new List<string>
                    {
                        "بطاقات حالة لحظية بلا فترة: أرصدة قائمة حتى لحظة الإصدار",
                        $"التراخيص المتوقفة والعقود المنتهية/القاربة بحدود التنبيهات الذكية (واقف {SmartAlertsBuilder.LicenseStalledDays} يومًا فأكثر أو خطوة متأخرة أو مطلوب استيفاء؛ عقد خلال {SmartAlertsBuilder.ContractExpiryWindowDays} يومًا)",
                        "التحليل المالي (دخل/مصروفات/شهري/فئات) في التقارير المتقدمة بمركز التقارير — ليس في هذه اللوحة"
                    },
                    IssuedAt = issuedAt
                }
            };

            var t = snapshot.Treasury;
            document.Sections.Add(new SummarySection
            {
                Title = "بطاقات الحالة",
                SheetName = "بطاقات الحالة",
                Metrics = new List<SummaryMetric>
                {
                    new("رصيد الخزينة الرسمي (كاش + بنك + محفظة + عهد)",
                        ReportValue.FromMoney(t.Total), SummaryEmphasis.Total),
                    new("منه: كاش", ReportValue.FromMoney(t.Cash)),
                    new("منه: حساب بنكي", ReportValue.FromMoney(t.Bank)),
                    new("منه: محفظة", ReportValue.FromMoney(t.Wallet)),
                    new($"منه: عهد لدى الأفراد ({snapshot.OpenCustodyCount} عهدة غير مصفاة" +
                        (snapshot.NegativeCustodyCount > 0
                            ? $"، منها {snapshot.NegativeCustodyCount} رصيد سالب (مستحق للشخص)"
                            : string.Empty) +
                        " — داخلة في الرصيد لا فوقه)",
                        ReportValue.FromMoney(t.Custody)),
                    new($"مستحقات العملاء ({snapshot.ClientReceivablesCount} عميل برصيد سالب)",
                        ReportValue.FromMoney(snapshot.ClientReceivablesTotal),
                        SummaryEmphasis.Income),
                    new($"مستحق الموردين ({snapshot.SupplierDueCount} مورد له رصيد مستحق)",
                        ReportValue.FromMoney(snapshot.SupplierDueTotal),
                        SummaryEmphasis.Expense),
                    new("تراخيص متوقفة", ReportValue.FromNumber(snapshot.StalledLicensesCount)),
                    new("منها عاجلة", ReportValue.FromNumber(snapshot.UrgentStalledLicensesCount)),
                    new($"عقود تنتهي/انتهت حديثًا (منتهية {snapshot.ExpiredContractsCount}، قاربة {snapshot.UpcomingContractsCount})",
                        ReportValue.FromNumber(snapshot.ExpiringContractsCount)),
                    // أعمار المديونية تفصيل لمستحق الموردين لا فوقه (بند 19)
                    new($"من مستحق الموردين: عمر 0-30 يوم ({snapshot.DebtAging.Days0To30.InvoiceCount} فاتورة)",
                        ReportValue.FromMoney(snapshot.DebtAging.Days0To30.Amount)),
                    new($"من مستحق الموردين: عمر 31-60 يوم ({snapshot.DebtAging.Days31To60.InvoiceCount} فاتورة)",
                        ReportValue.FromMoney(snapshot.DebtAging.Days31To60.Amount)),
                    new($"من مستحق الموردين: أقدم من 60 يوم ({snapshot.DebtAging.Over60.InvoiceCount} فاتورة)",
                        ReportValue.FromMoney(snapshot.DebtAging.Over60.Amount),
                        snapshot.DebtAging.Over60.Amount > 0
                            ? SummaryEmphasis.Expense : SummaryEmphasis.Neutral),
                    new(snapshot.OldestOpenCustody == null
                            ? "أقدم عهدة مفتوحة"
                            : $"أقدم عهدة مفتوحة: {snapshot.OldestOpenCustody.AccountName} " +
                              $"منذ {snapshot.OldestOpenCustody.OldestAgeDays} يوم",
                        snapshot.OldestOpenCustody == null
                            ? ReportValue.Empty
                            : ReportValue.FromMoney(snapshot.OldestOpenCustody.Balance))
                }
            });

            var custody = new TableSection
            {
                Title = "العهد المفتوحة لدى الأفراد",
                SheetName = "العهد المفتوحة",
                EmptyText = "لا توجد عهد مفتوحة حاليًا.",
                Columns = new List<ReportColumn>
                {
                    new("account", "حساب العهدة", ReportValueKind.Text, 34),
                    new("balance", "الرصيد", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("oldest", "أقدم مبلغ مفتوح", ReportValueKind.Date, 16,
                        ReportAlignment.Center),
                    new("age", "عمره (يوم)", ReportValueKind.Number, 14,
                        ReportAlignment.Center),
                    new("status", "الحالة", ReportValueKind.Text, 26,
                        ReportAlignment.Center)
                }
            };
            foreach (var open in snapshot.CustodyAging)
            {
                custody.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(open.AccountName),
                    ReportValue.FromMoney(open.Balance),
                    open.OldestOpenDate.HasValue
                        ? ReportValue.FromDate(open.OldestOpenDate.Value)
                        : ReportValue.Empty,
                    open.OldestOpenDate.HasValue
                        ? ReportValue.FromNumber(open.OldestAgeDays)
                        : ReportValue.Empty,
                    ReportValue.FromText(open.Balance < 0
                        ? "رصيد سالب — صرف زائد (مستحق للشخص لا عليه)"
                        : "عهدة مفتوحة")));
            }
            if (snapshot.CustodyAging.Count > 0)
                custody.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(
                        $"إجمالي العهد ({snapshot.OpenCustodyCount} عهدة" +
                        (snapshot.NegativeCustodyCount > 0
                            ? $"، منها {snapshot.NegativeCustodyCount} سالبة"
                            : string.Empty) + ")"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty));
            document.Sections.Add(custody);

            var alerts = new TableSection
            {
                Title = "التنبيهات الحية (مستحقات/عقود/تراخيص)",
                SheetName = "التنبيهات",
                EmptyText = "لا توجد تنبيهات حاليًا.",
                Columns = new List<ReportColumn>
                {
                    new("kind", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("alert", "التنبيه", ReportValueKind.Text, 52),
                    new("detail", "التفصيل", ReportValueKind.Text, 52),
                    new("amount", "المبلغ", ReportValueKind.Money, 16, ReportAlignment.Center),
                    new("due", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center)
                }
            };
            foreach (var alert in snapshot.Alerts)
            {
                alerts.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(alert.KindLabel),
                    ReportValue.FromText(alert.Title),
                    ReportValue.FromText(alert.Detail),
                    alert.Amount.HasValue
                        ? ReportValue.FromMoney(alert.Amount.Value)
                        : ReportValue.Empty,
                    alert.DueDate.HasValue
                        ? ReportValue.FromDate(alert.DueDate.Value)
                        : ReportValue.Empty));
            }
            document.Sections.Add(alerts);

            document.Sections.Add(new TextSection
            {
                Title = "تعريفات ومصادر الأرقام",
                SheetName = "بطاقات الحالة",
                Paragraphs = new List<string>
                {
                    "رصيد الخزينة الرسمي = كاش + حساب بنكي + محفظة + عهد لدى الأفراد، من حركات الخزينة؛ العهد داخلة في الإجمالي وتظهر بطاقةً وجدولًا تفصيليًا لا مبلغًا إضافيًا. " +
                    "مستحقات العملاء = مجموع الأرصدة السالبة بتعريف ملخص أرصدة العملاء (وارد − (مصروف + تكلفة مشتريات + " +
                    "أتعاب إشراف مستحقة مرآة))، فتشمل الأتعاب المستحقة ولا تُضاف مرة ثانية. " +
                    "مستحق الموردين = موجب رصيد كل مورد (فواتير دفعها المكتب فقط ناقص دفعات رصيد المورد) بلا مقاصة بين الموردين، " +
                    "وفواتير دفعها العميل مباشرة خارجة. التراخيص المتوقفة والعقود المنتهية/القاربة بعدّ التنبيهات الذكية الحية " +
                    "بنفس حدودها في صفحة الإشعارات. مرآة أتعاب الإشراف ليست دخلًا ولا حركة خزينة."
                }
            });

            return document;
        }
    }
}
