// لقطة كشف الحساب وباني مستنده (النصف الأول).
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{

    /// <summary>
    /// لقطة كشف حساب عميل لحظة الضغط: العميل وحركاته مع فواتير المشتريات
    /// وبنودها والمورد. كل المخرجات (طباعة/Excel/PDF/HTML/CSV/واتساب)
    /// تُبنى منها وحدها حتى لا تختلف الأرقام بين صيغة وأخرى.
    /// </summary>
    internal sealed class ClientStatementSnapshot
    {
        public ClientStatementSnapshot(Client client, IReadOnlyList<Transaction> transactions,
            DateTime issuedAt, string officeName, string? logoPath = null,
            IReadOnlyList<PurchaseInvoice>? clientDirectInvoices = null,
            IReadOnlyDictionary<int, string>? supervisionContractNumbers = null,
            IReadOnlyDictionary<int, string>? siteProjectNames = null)
        {
            Client = client;
            Transactions = transactions;
            IssuedAt = issuedAt;
            OfficeName = officeName;
            LogoPath = logoPath;
            ClientDirectInvoices = clientDirectInvoices ?? Array.Empty<PurchaseInvoice>();
            SupervisionContractNumbers = supervisionContractNumbers
                ?? new Dictionary<int, string>();
            SiteProjectNames = siteProjectNames ?? new Dictionary<int, string>();
        }

        public Client Client { get; }
        public IReadOnlyList<Transaction> Transactions { get; }
        public DateTime IssuedAt { get; }
        public string OfficeName { get; }
        public string? LogoPath { get; }

        /// <summary>
        /// فواتير خامات دفعها العميل مباشرة (Payer غير Office) ببنودها
        /// وموردها، شاملة غير المعتمدة. قيمتها خارج وارد/منصرف النقدي؛
        /// المستحق على العميل منها هو أتعاب الإشراف فقط، وتظهر كحركة
        /// SupervisionFeeAccrual مرتبطة بالفاتورة ضمن Transactions.
        /// </summary>
        public IReadOnlyList<PurchaseInvoice> ClientDirectInvoices { get; }

        /// <summary>رقم عقد الإشراف برقمه (SupervisionContractId) إن وُجد.</summary>
        public IReadOnlyDictionary<int, string> SupervisionContractNumbers { get; }

        /// <summary>اسم مشروع الموقع برقمه (SiteProjectId) إن وُجد.</summary>
        public IReadOnlyDictionary<int, string> SiteProjectNames { get; }
    }

    /// <summary>
    /// بناء مستند كشف حساب العميل (ReportDocument) ورسالة واتساب من لقطة
    /// واحدة، بلا أي اعتماد على الواجهة حتى يُختبر ببيانات اصطناعية.
    /// تعريف الرصيد: الوارد − (مصروفات/تكاليف المكتب + أتعاب الإشراف
    /// المستحقة عن خامات دفعها العميل مباشرة)، والمبالغ المعتمدة مبالغ
    /// الحركات المسجلة بالحساب؛ قيمة خامات العميل المباشرة نفسها خارج
    /// وارد/منصرف النقدي وتظهر في قسم مستقل ببنودها وحالتها وأتعابها.
    /// بنود الفواتير تفصيلية مع سطر تسوية صريح عند أي فرق.
    /// </summary>
    static partial class ClientStatementReportBuilder
    {
        private const decimal Tolerance = 0.005m;

        /// <summary>
        /// إجماليات الكشف مفصلة: وارد، مصروفات/تكاليف مكتب، أتعاب إشراف
        /// مستحقة (مرايا SupervisionFeeAccrual فقط — لا قيمة خامات
        /// العميل المباشرة)، ومتبقٍ = وارد − مصروفات − أتعاب.
        /// </summary>
        public static (decimal Income, decimal Expense, decimal SupervisionFees,
            decimal Remaining) Totals(ClientStatementSnapshot snapshot)
        {
            decimal income = snapshot.Transactions
                .Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount);
            decimal expense = snapshot.Transactions
                .Where(t => t.Type == TransactionType.Expense
                         || t.Type == TransactionType.CostOfPurchase)
                .Sum(t => t.Amount);
            decimal supervisionFees = FinancialSummaryService
                .DeduplicateChangeOrderMirrors(snapshot.Transactions)
                .Where(t => t.Type == TransactionType.SupervisionFeeAccrual)
                .Sum(t => t.Amount);
            return (income, expense, supervisionFees,
                income - expense - supervisionFees);
        }

        private static List<Transaction> Sorted(ClientStatementSnapshot snapshot)
            => snapshot.Transactions.OrderBy(t => t.Date).ThenBy(t => t.ID).ToList();

        // مصروفات/تكاليف المكتب وحدها (بلا أتعاب الإشراف المستحقة)
        private static bool IsExpense(Transaction t)
            => t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase;

        // مرآة أتعاب الإشراف المستحقة عن فاتورة خامات دفعها العميل مباشرة
        private static bool IsSupervisionFee(Transaction t)
            => t.Type == TransactionType.SupervisionFeeAccrual;

        // كل ما ينقص رصيد العميل: مصروفات/تكاليف مكتب + أتعاب مستحقة
        private static bool IsOutflow(Transaction t)
            => IsExpense(t) || IsSupervisionFee(t);

        internal static string TypeLabel(TransactionType type) => type switch
        {
            TransactionType.Income => "وارد",
            TransactionType.Expense => "مصروف",
            TransactionType.CostOfPurchase => "تكلفة مشتريات",
            TransactionType.TreasuryTransfer => "تحويل خزينة",
            TransactionType.PettyCash => "عهدة",
            TransactionType.Deposit => "إيداع",
            TransactionType.Withdrawal => "سحب",
            TransactionType.Transfer => "تحويل",
            TransactionType.IssueCommitment => "التزام",
            TransactionType.PaySupplier => "دفع مورد",
            TransactionType.CustomerPayment => "دفعة عميل",
            TransactionType.OfficeExpense => "مصروف مكتب",
            TransactionType.SupervisionFeeAccrual => "أتعاب إشراف مستحقة",
            _ => "أخرى"
        };

        private static string Money(decimal value)
            => value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string JoinNotes(params string?[] notes)
            => string.Join(" — ", notes.Where(n => !string.IsNullOrWhiteSpace(n))
                                       .Select(n => n!.Trim())
                                       .Distinct());

        private static string PlotText(Client client)
            => string.Join(" — ", new[]
            {
                string.IsNullOrWhiteSpace(client.PieceNumber) ? null : $"قطعة {client.PieceNumber}",
                string.IsNullOrWhiteSpace(client.DistrictNumber) ? null : $"حي {client.DistrictNumber}",
                string.IsNullOrWhiteSpace(client.NeighborhoodNumber) ? null : $"مجاورة {client.NeighborhoodNumber}",
                AccountsContent.CityDisplay(client.CityAndGovernorate) == "غير محددة"
                    ? null : AccountsContent.CityDisplay(client.CityAndGovernorate)
            }.Where(s => s != null));

        private static string PeriodText(List<Transaction> transactions)
            => PeriodText(transactions, null);

        // الفترة تشمل تواريخ فواتير العميل المباشرة أيضًا: فاتورة غير
        // معتمدة بلا حركة أتعاب بعد يجب ألا تقع خارج فترة كشف يعرضها.
        private static string PeriodText(List<Transaction> transactions,
            List<ClientDirectInvoiceView>? clientDirect)
        {
            var dates = transactions.Select(t => t.Date)
                .Concat((clientDirect ?? new List<ClientDirectInvoiceView>())
                    .Select(v => v.Invoice.InvoiceDate))
                .ToList();
            return dates.Count == 0
                ? "كل الحركات (لا حركات مسجلة)"
                : $"كل الحركات من {dates.Min():yyyy-MM-dd} إلى {dates.Max():yyyy-MM-dd}";
        }

        // فواتير مشتريات المكتب المرتبطة بحركات العميل، بترتيب أول حركة
        // مرتبطة. فواتير العميل المباشرة مستثناة: لها قسمها المستقل،
        // ومرآة أتعابها ليست «مبلغًا معتمدًا» من قيمة الفاتورة.
        private static List<(PurchaseInvoice Invoice, List<Transaction> Linked)> Invoices(
            List<Transaction> transactions)
            => transactions.Where(t => t.PurchaseInvoice != null
                                       && t.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                .GroupBy(t => t.PurchaseInvoice!.ID)
                .Select(g => (Invoice: g.First().PurchaseInvoice!, Linked: g.ToList()))
                .ToList();

        // ---------- فواتير خامات دفعها العميل مباشرة ----------
        // القيمة نفسها خارج وارد/منصرف النقدي وخارج الخزينة؛ المستحق
        // على العميل هو أتعاب الإشراف فقط، وتُقرأ من مرآتها المرتبطة
        // بالفاتورة (SupervisionFeeAccrual) لا تُعاد حسابها هنا حتى
        // يطابق القسمُ الملخصَ ودفترَ الحركات دائمًا.

        private sealed record ClientDirectInvoiceView(
            PurchaseInvoice Invoice, decimal AccruedFees, string Status);

        private static string ClientDirectStatus(PurchaseInvoice invoice)
            => !invoice.IsApproved
                ? "غير معتمدة — لا أتعاب مستحقة بعد"
                : invoice.Payer == PurchaseInvoicePayer.ClientDirectPaid
                    ? "مسددة من العميل للمورد مباشرة"
                    : "مستحقة على العميل للمورد";

        private static decimal AppliedFeePercentage(PurchaseInvoice invoice)
            => invoice.AppliedFeePercentage is decimal percentage ? percentage : 0m;

        // الأتعاب المتوقعة عند الاعتماد (للعرض فقط عند غياب مرآة مستحقة)
        private static decimal ExpectedFees(PurchaseInvoice invoice)
            => Math.Round(invoice.TotalAmount * AppliedFeePercentage(invoice) / 100m, 2, MidpointRounding.AwayFromZero);

        private static List<ClientDirectInvoiceView> ClientDirectInvoices(
            ClientStatementSnapshot snapshot, List<Transaction> transactions)
        {
            // مصدرا الفواتير: قائمة اللقطة المحمّلة من القاعدة (تشمل غير
            // المعتمدة بلا مرآة)، وأي فاتورة عميل مباشرة مرتبطة بحركة
            // أتعاب في الدفتر ولم تصل في القائمة — حتى لا يظهر مستحق
            // في الملخص بلا فاتورة تفسره في القسم المستقل.
            var byId = new Dictionary<int, PurchaseInvoice>();
            foreach (var invoice in snapshot.ClientDirectInvoices)
                byId[invoice.ID] = invoice;
            foreach (var t in transactions)
            {
                if (t.PurchaseInvoice != null
                    && t.PurchaseInvoice.Payer != PurchaseInvoicePayer.Office)
                    byId.TryAdd(t.PurchaseInvoice.ID, t.PurchaseInvoice);
            }

            return byId.Values
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .Select(pi => new ClientDirectInvoiceView(
                    pi,
                    transactions
                        .Where(t => IsSupervisionFee(t)
                                    && (t.PurchaseInvoiceId == pi.ID
                                        || t.PurchaseInvoice?.ID == pi.ID))
                        .Sum(t => t.Amount),
                    ClientDirectStatus(pi)))
                .ToList();
        }

        private static (decimal Costs, decimal Fees, decimal ClientBorne)
            ClientDirectTotals(List<ClientDirectInvoiceView> views)
        {
            decimal costs = views.Sum(v => v.Invoice.TotalAmount);
            decimal fees = views.Sum(v => v.AccruedFees);
            return (costs, fees, costs + fees);
        }

        private static string PercentageText(decimal percentage)
            => percentage.ToString("0.##", CultureInfo.InvariantCulture) + "%";

        public static ReportDocument Build(ClientStatementSnapshot snapshot)
        {
            var client = snapshot.Client;
            var transactions = Sorted(snapshot);
            var (income, expense, supervisionFees, remaining) = Totals(snapshot);
            var invoices = Invoices(transactions);
            var clientDirect = ClientDirectInvoices(snapshot, transactions);
            var (directCosts, directFees, directBorne) = ClientDirectTotals(clientDirect);
            int incomeCount = transactions.Count(t => t.Type == TransactionType.Income);
            int expenseCount = transactions.Count(IsExpense);
            int feeCount = transactions.Count(IsSupervisionFee);
            int otherCount = transactions.Count - incomeCount - expenseCount - feeCount;
            int costWithoutInvoice = transactions.Count(t =>
                t.Type == TransactionType.CostOfPurchase && t.PurchaseInvoice == null);

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName,
                    LogoPath = snapshot.LogoPath,
                    ReportType = "كشف_حساب_عميل",
                    Title = "كشف حساب عميل",
                    EntityName = client.OwnerName,
                    EntityCode = string.IsNullOrWhiteSpace(client.ClientCode)
                        ? null : client.ClientCode,
                    PeriodText = PeriodText(transactions, clientDirect),
                    AppliedFilters = new List<string>
                    {
                        "الفلاتر المطبقة: لا فلاتر فترة/نوع/بحث على الحركات في شاشة حسابات العملاء — الكشف يشمل كل حركات العميل",
                        $"عدد صفوف دفتر الحركات: {transactions.Count} (وارد {incomeCount}، منصرف مكتب {expenseCount}" +
                            (feeCount > 0 ? $"، أتعاب إشراف مستحقة {feeCount}" : string.Empty) +
                            (otherCount > 0 ? $"، أنواع أخرى {otherCount}" : string.Empty) + ")",
                        $"عدد فواتير مشتريات المكتب المفصلة البنود: {invoices.Count}" +
                            (clientDirect.Count > 0
                                ? $"، وفواتير خامات دفعها العميل مباشرة: {clientDirect.Count} (قيمتها خارج وارد/منصرف النقدي)"
                                : string.Empty)
                    },
                    IssuedAt = snapshot.IssuedAt
                }
            };

            // ---------- الملخص ----------
            var summary = new SummarySection
            {
                Title = "ملخص الحساب",
                SheetName = "ملخص الحساب",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي الواردات", ReportValue.FromMoney(income), SummaryEmphasis.Income),
                    new("إجمالي مصروفات/تكاليف المكتب (مصروفات + تكلفة مشتريات)",
                        ReportValue.FromMoney(expense), SummaryEmphasis.Expense),
                    new("أتعاب إشراف مستحقة (عن خامات دفعها العميل مباشرة)",
                        ReportValue.FromMoney(supervisionFees), SummaryEmphasis.Expense),
                    new("الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)",
                        ReportValue.FromMoney(remaining), SummaryEmphasis.Total),
                    new("عدد الحركات", ReportValue.FromNumber(transactions.Count)),
                    new("عدد فواتير مشتريات المكتب المفصلة", ReportValue.FromNumber(invoices.Count))
                }
            };
            if (clientDirect.Count > 0)
            {
                // خارج وارد/منصرف النقدي: للعلم والتحمل الكلي فقط،
                // والمستحق داخل الرصيد هو الأتعاب وحدها أعلاه.
                summary.Metrics.Add(new SummaryMetric(
                    "تكاليف دفعها العميل مباشرة (خارج وارد/منصرف النقدي)",
                    ReportValue.FromMoney(directCosts)));
                summary.Metrics.Add(new SummaryMetric(
                    "إجمالي ما تحمله العميل عنها (التكاليف + الأتعاب المستحقة)",
                    ReportValue.FromMoney(directBorne)));
            }
            string plot = PlotText(client);
            if (plot.Length > 0)
                summary.Metrics.Add(new SummaryMetric("بيانات القطعة", ReportValue.FromText(plot)));
            document.Sections.Add(summary);

            // ---------- دفتر الحركات الزمني برصيد جارٍ ----------
            var ledger = new TableSection
            {
                Title = "دفتر الحركات",
                SheetName = "دفتر الحركات",
                EmptyText = "لا توجد حركات مسجلة لهذا العميل حتى تاريخ الإصدار.",
                Columns = new List<ReportColumn>
                {
                    new("seq", "م", ReportValueKind.Number, 7, ReportAlignment.Center),
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("item", "البيان", ReportValueKind.Text, 34),
                    new("invoice", "رقم الفاتورة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("payment", "طريقة/كود الدفع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("income", "وارد", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                    new("expense", "منصرف", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                    new("balance", "الرصيد الجاري", ReportValueKind.Money, 18, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 36)
                }
            };

            var keptMirrors = new HashSet<Transaction>(
                FinancialSummaryService.DeduplicateChangeOrderMirrors(
                    transactions));
            decimal running = 0m;
            int seq = 0;
            foreach (var t in transactions)
            {
                seq++;
                bool isIncome = t.Type == TransactionType.Income;
                bool isFee = IsSupervisionFee(t);
                bool isDuplicateMirror = isFee && !keptMirrors.Contains(t);
                bool isOutflow = IsOutflow(t) && !isDuplicateMirror;
                if (isIncome) running += t.Amount;
                else if (isOutflow) running -= t.Amount;
                // الأنواع الأخرى تظهر في الدفتر ولا تدخل تعريف رصيد العميل.
                // مرآة الأتعاب في عمود المنصرف بقيمة الأتعاب فقط، وبيانها
                // وربطها بالفاتورة يميزانها عن منصرف المكتب النقدي.

                string item = isFee
                    ? (string.IsNullOrWhiteSpace(t.Item)
                        ? "أتعاب إشراف مستحقة عن خامات دفعها العميل مباشرة" : t.Item)
                    : !string.IsNullOrWhiteSpace(t.Item) ? t.Item : (t.Notes ?? string.Empty);
                string notes = JoinNotes(
                    // دفع بعملة أخرى: الأصلي والسعر الصريح
                    // والمعادل صراحةً بجانب وارد الجنيه
                    ForeignCurrencyPaymentLogic.Describe(t),
                    string.IsNullOrWhiteSpace(t.Item) ? null : t.Notes,
                    t.PurchaseInvoice?.SupplierOrContractor?.Name is { Length: > 0 } supplier
                        ? $"المورد: {supplier}" : null,
                    isFee && t.PurchaseInvoice != null
                        ? $"أتعاب {PercentageText(AppliedFeePercentage(t.PurchaseInvoice))} " +
                          $"من قيمة فاتورة {Money(t.PurchaseInvoice.TotalAmount)} ج.م دفعها العميل " +
                          "مباشرة — قيمة الخامات خارج وارد/منصرف النقدي، والمستحق هو الأتعاب فقط"
                        : null,
                    isFee && t.PurchaseInvoice == null
                        ? "أتعاب إشراف مستحقة بلا فاتورة مرتبطة في اللقطة" : null,
                    t.Type == TransactionType.CostOfPurchase && t.PurchaseInvoice == null
                        ? "تكلفة مشتريات بلا فاتورة مرتبطة" : null,
                    isDuplicateMirror
                        ? "تأكيد أتعاب مكرر لأمر التغيير نفسه من جهازين — الأول زمنيًا يحكم، وهذا الصف لا يُحسب في الرصيد"
                        : !isIncome && !isOutflow
                        ? "نوع غير داخل في تعريف رصيد العميل (وارد/منصرف) — لم يؤثر في الرصيد الجاري" : null);

                ledger.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(seq),
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(TypeLabel(t.Type)),
                    ReportValue.FromText(item),
                    ReportValue.FromText(t.PurchaseInvoice?.InvoiceNumber),
                    ReportValue.FromText(isFee
                        ? "مستحقة على العميل"
                        : !string.IsNullOrWhiteSpace(t.PaymentCode)
                            ? t.PaymentCode
                            : t.PurchaseInvoice != null ? "فاتورة مشتريات" : null),
                    isIncome ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    isOutflow ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    ReportValue.FromMoney(running),
                    ReportValue.FromText(notes)));
            }

            if (transactions.Count > 0)
            {
                // خليتا وارد/منصرف فارغتان: Excel يبني SUM حية وباقي الصيغ
                // تعرض مجموع صفوف البيانات نفسه
                ledger.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(remaining),
                    ReportValue.FromText(
                        "الرصيد المتبقي = الوارد − مصروفات/تكاليف المكتب − أتعاب الإشراف المستحقة" +
                        (feeCount > 0
                            ? $" (عمود المنصرف يشمل الأتعاب المستحقة {Money(supervisionFees)} ج.م؛ " +
                              "قيمة خامات العميل المباشرة ليست فيه)"
                            : string.Empty))));
            }
            document.Sections.Add(ledger);

            // ---------- قسم لكل فاتورة مشتريات مكتب ببنودها ----------
            foreach (var (invoice, linked) in invoices)
                document.Sections.Add(BuildInvoiceSection(invoice, linked));

            // ---------- تكاليف دفعها العميل مباشرة (قسم مستقل) ----------
            if (clientDirect.Count > 0)
                document.Sections.Add(BuildClientDirectSection(snapshot, clientDirect));

            // ---------- ملاحظات ----------
            var notesSection = new TextSection
            {
                Title = "ملاحظات",
                SheetName = "ملخص الحساب",
                Paragraphs = new List<string>
                {
                    "الرصيد المتبقي = إجمالي الواردات − مصروفات/تكاليف المكتب − أتعاب الإشراف المستحقة. " +
                    "المبالغ المعتمدة في الإجماليات هي مبالغ الحركات المسجلة بالحساب؛ " +
                    "بنود الفواتير تفصيلية، ويظهر سطر تسوية صريح إن اختلف مجموع بنود " +
                    "فاتورة عن إجماليها أو عن المبلغ المعتمد بالحساب."
                }
            };
            if (otherCount > 0)
                notesSection.Paragraphs.Add(
                    $"تنبيه: توجد {otherCount} حركة بأنواع أخرى (غير وارد/منصرف) معروضة في " +
                    "دفتر الحركات دون أن تدخل في إجماليات الوارد/المنصرف أو الرصيد.");
            if (clientDirect.Count > 0)
                notesSection.Paragraphs.Add(
                    $"تكاليف دفعها العميل مباشرة بإجمالي {Money(directCosts)} ج.م معروضة في قسمها " +
                    "المستقل خارج وارد/منصرف النقدي؛ لم تدخل قيمتها في الرصيد، والمستحق على " +
                    $"العميل منها هو أتعاب الإشراف فقط ({Money(directFees)} ج.م)، فيكون إجمالي " +
                    $"ما تحمله عنها {Money(directBorne)} ج.م.");
            if (Math.Abs(directFees - supervisionFees) > Tolerance)
                notesSection.Paragraphs.Add(
                    $"تنبيه: أتعاب الإشراف المستحقة في الملخص {Money(supervisionFees)} ج.م بينما " +
                    $"المرتبطة بفواتير العميل المباشرة المعروضة {Money(directFees)} ج.م؛ الفرق " +
                    "حركة أتعاب بلا فاتورة عميل مباشرة مقابلة في اللقطة — راجع ربط الفواتير.");
            if (costWithoutInvoice > 0)
                notesSection.Paragraphs.Add(
                    $"تنبيه: توجد {costWithoutInvoice} حركة تكلفة مشتريات بلا فاتورة مرتبطة؛ " +
                    "مبلغها داخل في المنصرف بلا بنود مفصلة.");
            document.Sections.Add(notesSection);

            return document;
        }
    }
}
