// أقسام مستند كشف الحساب ورسالة واتساب.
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
    static partial class ClientStatementReportBuilder
    {

        private static List<ReportColumn> InvoiceItemColumns() => new()
        {
            new("seq", "م", ReportValueKind.Number, 7, ReportAlignment.Center),
            new("general", "البند العام", ReportValueKind.Text, 22),
            new("item", "الصنف/الوصف", ReportValueKind.Text, 34),
            new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
            new("qty", "الكمية", ReportValueKind.Quantity, 13, ReportAlignment.Center),
            new("price", "سعر الوحدة", ReportValueKind.Money, 16, ReportAlignment.Center),
            new("total", "إجمالي البند", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
            new("notes", "ملاحظات", ReportValueKind.Text, 34)
        };

        // صفوف بنود فاتورة؛ يعيد مجموع البنود المحسوب للتسوية
        private static decimal AddInvoiceItemRows(
            TableSection table, List<PurchaseInvoiceItem> items)
        {
            decimal itemsSum = 0m;
            int seq = 0;
            foreach (var item in items)
            {
                seq++;
                // إجمالي البند: الكمية × السعر إن وُجدا، وإلا الإجمالي المسجل
                decimal? lineTotal = null;
                if (item.Quantity.HasValue && item.UnitPrice.HasValue)
                    lineTotal = item.Quantity.Value * item.UnitPrice.Value;
                else if (item.LineTotal != 0m)
                    lineTotal = item.LineTotal;
                if (lineTotal.HasValue) itemsSum += lineTotal.Value;

                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(seq),
                    ReportValue.FromText(item.GeneralItem),
                    ReportValue.FromText(item.ItemDescription),
                    ReportValue.FromText(item.Unit),
                    item.Quantity.HasValue
                        ? ReportValue.FromQuantity(item.Quantity.Value) : ReportValue.Empty,
                    item.UnitPrice.HasValue
                        ? ReportValue.FromMoney(item.UnitPrice.Value) : ReportValue.Empty,
                    lineTotal.HasValue
                        ? ReportValue.FromMoney(lineTotal.Value) : ReportValue.Empty,
                    ReportValue.FromText(item.Notes)));
            }
            return itemsSum;
        }

        /// <summary>
        /// قسم مستقل «تكاليف دفعها العميل مباشرة» خارج وارد/منصرف
        /// النقدي: كل فاتورة ببنودها وحالتها وقيمتها ونسبتها وأتعابها
        /// المستحقة، ثم إجمالي التكاليف والأتعاب وإجمالي تحمل العميل.
        /// </summary>
        private static GroupSection BuildClientDirectSection(
            ClientStatementSnapshot snapshot, List<ClientDirectInvoiceView> views)
        {
            var (costs, fees, borne) = ClientDirectTotals(views);
            var group = new GroupSection
            {
                Title = "تكاليف دفعها العميل مباشرة",
                SheetName = "تكاليف دفعها العميل",
                Subtitle =
                    "خامات سددها العميل للمورد مباشرة أو ما زالت مستحقة عليه له؛ " +
                    "قيمتها خارج وارد/منصرف النقدي وخارج الخزينة، والمستحق على " +
                    "العميل في حسابه هو أتعاب الإشراف فقط."
            };

            foreach (var view in views)
                group.Children.Add(BuildClientDirectInvoiceSection(snapshot, view));

            var totalsTable = new TableSection
            {
                Title = "إجماليات تكاليف دفعها العميل مباشرة",
                // ورقة Excel مستقلة: أعمدته الثلاثة على ورقة البنود ذات
                // الأعمدة الثمانية كانت ستشوّه عروض أعمدتها
                SheetName = "إجماليات تكاليف العميل",
                EmptyText = "لا توجد فواتير خامات دفعها العميل مباشرة.",
                Columns = new List<ReportColumn>
                {
                    new("label", "البيان", ReportValueKind.Text, 52),
                    new("amount", "المبلغ", ReportValueKind.Money, 20, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 52)
                }
            };
            totalsTable.Rows.Add(ReportRow.Data(
                ReportValue.FromText("إجمالي تكاليف الخامات التي دفعها/يتحملها العميل مباشرة"),
                ReportValue.FromMoney(costs),
                ReportValue.FromText("خارج وارد/منصرف النقدي — لم تدخل في رصيد الحساب")));
            totalsTable.Rows.Add(ReportRow.Data(
                ReportValue.FromText("إجمالي أتعاب الإشراف المستحقة عنها"),
                ReportValue.FromMoney(fees),
                ReportValue.FromText("داخلة في منصرف الحساب ومخصومة من الرصيد المتبقي")));
            totalsTable.Rows.Add(ReportRow.Total(
                ReportValue.FromText("إجمالي ما تحمله العميل (التكاليف + الأتعاب المستحقة)"),
                ReportValue.FromMoney(borne),
                ReportValue.FromText("للبيان الكلي؛ المستحق للمكتب منها هو الأتعاب فقط")));
            group.Children.Add(totalsTable);
            return group;
        }

        private static GroupSection BuildClientDirectInvoiceSection(
            ClientStatementSnapshot snapshot, ClientDirectInvoiceView view)
        {
            var invoice = view.Invoice;
            var items = (invoice.Items ?? new List<PurchaseInvoiceItem>())
                .OrderBy(i => i.ID).ToList();
            string? supplier = invoice.SupplierOrContractor?.Name;
            decimal percentage = AppliedFeePercentage(invoice);
            decimal expected = ExpectedFees(invoice);
            string? contractText = invoice.SupervisionContractId is int contractId
                ? snapshot.SupervisionContractNumbers.TryGetValue(contractId, out var number)
                    && !string.IsNullOrWhiteSpace(number)
                    ? $"عقد إشراف رقم {number}" : $"عقد إشراف #{contractId}"
                : null;
            string? siteText = invoice.SiteProjectId is int siteId
                ? snapshot.SiteProjectNames.TryGetValue(siteId, out var siteName)
                    && !string.IsNullOrWhiteSpace(siteName)
                    ? $"مشروع الموقع: {siteName}" : $"مشروع موقع #{siteId}"
                : null;
            string? approvedText = invoice.IsApproved
                ? invoice.ApprovedAt is DateTime approvedAt
                    ? $"اعتمدت بتاريخ {approvedAt:yyyy-MM-dd}" : "معتمدة"
                : null;

            var group = new GroupSection
            {
                Title = $"فاتورة خامات رقم {invoice.InvoiceNumber}" +
                    (string.IsNullOrWhiteSpace(supplier) ? string.Empty : $" — {supplier}"),
                SheetName = "تكاليف دفعها العميل",
                Subtitle = JoinNotes(
                    $"الحالة: {view.Status}",
                    $"تاريخ الفاتورة: {invoice.InvoiceDate:yyyy-MM-dd}",
                    $"قيمة الفاتورة: {Money(invoice.TotalAmount)} ج.م (خارج وارد/منصرف النقدي)",
                    $"نسبة أتعاب الإشراف: {PercentageText(percentage)}",
                    invoice.IsApproved
                        ? $"أتعاب إشراف مستحقة: {Money(view.AccruedFees)} ج.م"
                        : $"أتعاب متوقعة عند الاعتماد: {Money(expected)} ج.م (غير مستحقة بعد)",
                    approvedText,
                    contractText,
                    siteText,
                    invoice.Notes)
            };

            var table = new TableSection
            {
                Title = $"بنود فاتورة خامات رقم {invoice.InvoiceNumber}",
                EmptyText =
                    $"لا توجد بنود مسجلة لهذه الفاتورة. قيمتها {Money(invoice.TotalAmount)} ج.م، " +
                    $"وحالتها: {view.Status}، ونسبة الأتعاب {PercentageText(percentage)}، " +
                    $"والأتعاب المستحقة {Money(view.AccruedFees)} ج.م." +
                    (string.IsNullOrWhiteSpace(invoice.Notes)
                        ? string.Empty : $" ملاحظات الفاتورة: {invoice.Notes}"),
                Columns = InvoiceItemColumns()
            };

            decimal itemsSum = AddInvoiceItemRows(table, items);
            if (items.Count > 0)
            {
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("مجموع بنود الفاتورة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
                if (Math.Abs(itemsSum - invoice.TotalAmount) > Tolerance)
                {
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية: فرق بين مجموع البنود وقيمة الفاتورة"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(invoice.TotalAmount - itemsSum),
                        ReportValue.FromText(
                            $"قيمة الفاتورة {Money(invoice.TotalAmount)} ج.م − مجموع البنود " +
                            $"{Money(itemsSum)} ج.م؛ الفرق غير مفصّل في بنود مسجلة")));
                }
            }

            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("قيمة الفاتورة (تحملها العميل مباشرة)"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(invoice.TotalAmount),
                ReportValue.FromText(view.Status)));
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText(
                    $"أتعاب إشراف مستحقة ({PercentageText(percentage)})"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(view.AccruedFees),
                ReportValue.FromText(JoinNotes(
                    invoice.IsApproved
                        ? "مستحقة على العميل وداخلة في منصرف الحساب"
                        : $"غير معتمدة بعد؛ المتوقع عند الاعتماد {Money(expected)} ج.م",
                    invoice.IsApproved && Math.Abs(view.AccruedFees - expected) > Tolerance
                        ? $"الأتعاب الصافية المستحقة تختلف عن {PercentageText(percentage)} " +
                          $"من القيمة ({Money(expected)} ج.م) — المعتمد هو مبلغ حركة الأتعاب المسجل"
                        : null,
                    !invoice.IsApproved && view.AccruedFees != 0m
                        ? "تنبيه: توجد حركة أتعاب مرتبطة رغم عدم الاعتماد — راجع حالة الفاتورة"
                        : null))));
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("إجمالي تحمل العميل عن هذه الفاتورة"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(invoice.TotalAmount + view.AccruedFees),
                ReportValue.FromText("القيمة للمورد مباشرة + الأتعاب المستحقة للمكتب")));

            group.Children.Add(table);
            return group;
        }

        private static GroupSection BuildInvoiceSection(
            PurchaseInvoice invoice, List<Transaction> linked)
        {
            var items = (invoice.Items ?? new List<PurchaseInvoiceItem>())
                .OrderBy(i => i.ID).ToList();
            decimal approved = linked.Where(IsExpense).Sum(t => t.Amount);
            bool hasApproved = linked.Any(IsExpense);
            string? supplier = invoice.SupplierOrContractor?.Name;
            DateTime invoiceDate = invoice.InvoiceDate == default
                ? linked.Min(t => t.Date) : invoice.InvoiceDate;

            var group = new GroupSection
            {
                Title = $"فاتورة مشتريات رقم {invoice.InvoiceNumber}" +
                    (string.IsNullOrWhiteSpace(supplier) ? string.Empty : $" — {supplier}"),
                SheetName = "بنود الفواتير",
                Subtitle = JoinNotes(
                    $"تاريخ الفاتورة: {invoiceDate:yyyy-MM-dd}",
                    $"إجمالي الفاتورة المسجل: {Money(invoice.TotalAmount)} ج.م",
                    hasApproved
                        ? $"المبلغ المعتمد بالحساب: {Money(approved)} ج.م" +
                          (linked.Count > 1 ? $" ({linked.Count} حركات مرتبطة)" : string.Empty)
                        : "لا حركة منصرف مرتبطة بهذه الفاتورة في حساب العميل",
                    invoice.Notes)
            };

            var table = new TableSection
            {
                Title = $"بنود فاتورة رقم {invoice.InvoiceNumber}",
                // يظهر هذا النص وحده في HTML/PDF عند غياب البنود، فيحمل
                // مبلغ الفاتورة والمبلغ المعتمد والملاحظة كاملة
                EmptyText =
                    $"لا توجد بنود مسجلة لهذه الفاتورة. إجمالي الفاتورة المسجل " +
                    $"{Money(invoice.TotalAmount)} ج.م، والمبلغ المعتمد بالحساب " +
                    $"{Money(approved)} ج.م." +
                    (string.IsNullOrWhiteSpace(invoice.Notes)
                        ? string.Empty : $" ملاحظات الفاتورة: {invoice.Notes}"),
                Columns = InvoiceItemColumns()
            };

            decimal itemsSum = AddInvoiceItemRows(table, items);

            if (items.Count > 0)
            {
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("مجموع بنود الفاتورة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, // SUM حية في Excel، ومجموع البيانات في باقي الصيغ
                    ReportValue.Empty));

                if (Math.Abs(itemsSum - invoice.TotalAmount) > Tolerance)
                {
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية: فرق بين مجموع البنود وإجمالي الفاتورة"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(invoice.TotalAmount - itemsSum),
                        ReportValue.FromText(
                            $"إجمالي الفاتورة {Money(invoice.TotalAmount)} ج.م − مجموع البنود " +
                            $"{Money(itemsSum)} ج.م؛ الفرق غير مفصّل في بنود مسجلة")));
                }
            }

            if (hasApproved && Math.Abs(approved - invoice.TotalAmount) > Tolerance)
            {
                table.Rows.Add(ReportRow.Reconciliation(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("تسوية: فرق بين إجمالي الفاتورة والمبلغ المعتمد بالحساب"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(approved - invoice.TotalAmount),
                    ReportValue.FromText(
                        $"المبلغ المعتمد بالحساب {Money(approved)} ج.م − إجمالي الفاتورة " +
                        $"{Money(invoice.TotalAmount)} ج.م؛ قد يكون دفعًا جزئيًا أو فرق تسجيل — " +
                        "الإجماليات تعتمد مبلغ الحركة المسجل")));
            }

            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("إجمالي الفاتورة المسجل"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(invoice.TotalAmount),
                ReportValue.FromText(JoinNotes(invoice.Notes,
                    string.Join(" — ", linked.Select(t => t.Notes)
                        .Where(n => !string.IsNullOrWhiteSpace(n)))))));

            group.Children.Add(table);
            return group;
        }

        /// <summary>رسالة واتساب من نفس اللقطة وإجماليات الكشف وإشاراته.</summary>
        public static string BuildWhatsAppMessage(ClientStatementSnapshot snapshot)
        {
            var client = snapshot.Client;
            var transactions = Sorted(snapshot);
            var (income, expense, supervisionFees, remaining) = Totals(snapshot);
            var clientDirect = ClientDirectInvoices(snapshot, transactions);
            var (directCosts, directFees, directBorne) = ClientDirectTotals(clientDirect);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"*كشف حساب — {client.OwnerName}*");
            string plot = PlotText(client);
            if (plot.Length > 0) sb.AppendLine(plot);
            sb.AppendLine($"الفترة: {PeriodText(transactions, clientDirect)}");
            sb.AppendLine($"التاريخ: {snapshot.IssuedAt:yyyy-MM-dd}");
            sb.AppendLine("———————————");
            sb.AppendLine($"إجمالي الواردات: *{Money(income)} ج.م*");
            sb.AppendLine($"مصروفات/تكاليف المكتب: *{Money(expense)} ج.م*");
            sb.AppendLine($"أتعاب إشراف مستحقة: *{Money(supervisionFees)} ج.م*");
            sb.AppendLine($"الرصيد المتبقي: *{Money(remaining)} ج.م*");
            sb.AppendLine("———————————");
            sb.AppendLine("*تفاصيل الحركات:*");
            if (transactions.Count == 0)
                sb.AppendLine("لا توجد حركات مسجلة حتى تاريخ الإصدار.");
            var keptMirrors = new HashSet<Transaction>(
                FinancialSummaryService.DeduplicateChangeOrderMirrors(
                    transactions));
            foreach (var t in transactions)
            {
                bool isDuplicateMirror = IsSupervisionFee(t)
                    && !keptMirrors.Contains(t);
                string sign = t.Type == TransactionType.Income ? "+"
                    : IsOutflow(t) && !isDuplicateMirror ? "-" : string.Empty;
                string invoiceRef = t.PurchaseInvoice == null
                    ? string.Empty : $" | فاتورة {t.PurchaseInvoice.InvoiceNumber}";
                string foreignText =
                    ForeignCurrencyPaymentLogic.Describe(t) is { } foreign
                        ? $" ({foreign})" : string.Empty;
                sb.AppendLine(
                    $"• {t.Date:yyyy-MM-dd} | {TypeLabel(t.Type)} | {t.Item}{invoiceRef} | " +
                    $"{sign}{Money(t.Amount)} ج.م{foreignText}" +
                    (isDuplicateMirror
                        ? " (مكرر — لا يُحسب، الأول يحكم)" : string.Empty));
            }
            if (clientDirect.Count > 0)
            {
                sb.AppendLine("———————————");
                sb.AppendLine("*تكاليف دفعها العميل مباشرة* (خارج وارد/منصرف النقدي؛ المستحق للمكتب هو الأتعاب فقط):");
                foreach (var view in clientDirect)
                {
                    var invoice = view.Invoice;
                    string supplier = string.IsNullOrWhiteSpace(
                        invoice.SupplierOrContractor?.Name)
                        ? string.Empty : $" | {invoice.SupplierOrContractor!.Name}";
                    string feesText = invoice.IsApproved
                        ? $"أتعاب مستحقة {Money(view.AccruedFees)} ج.م"
                        : $"أتعاب متوقعة عند الاعتماد {Money(ExpectedFees(invoice))} ج.م";
                    sb.AppendLine(
                        $"• فاتورة {invoice.InvoiceNumber}{supplier} | {view.Status} | " +
                        $"القيمة {Money(invoice.TotalAmount)} ج.م | " +
                        $"نسبة الأتعاب {PercentageText(AppliedFeePercentage(invoice))} | {feesText}");
                    foreach (var item in (invoice.Items ?? new List<PurchaseInvoiceItem>())
                                 .OrderBy(i => i.ID))
                    {
                        decimal? lineTotal = item.Quantity.HasValue && item.UnitPrice.HasValue
                            ? item.Quantity.Value * item.UnitPrice.Value
                            : item.LineTotal != 0m ? item.LineTotal : null;
                        string qtyText = item.Quantity.HasValue
                            ? $" | {item.Quantity.Value.ToString("0.###", CultureInfo.InvariantCulture)}" +
                              (string.IsNullOrWhiteSpace(item.Unit) ? string.Empty : $" {item.Unit}")
                            : string.Empty;
                        sb.AppendLine(
                            $"   - {item.ItemDescription}{qtyText}" +
                            (lineTotal.HasValue ? $" | {Money(lineTotal.Value)} ج.م" : string.Empty));
                    }
                }
                sb.AppendLine($"إجمالي التكاليف: *{Money(directCosts)} ج.م*");
                sb.AppendLine($"إجمالي الأتعاب المستحقة: *{Money(directFees)} ج.م*");
                sb.AppendLine($"إجمالي ما تحمله العميل: *{Money(directBorne)} ج.م*");
            }
            sb.AppendLine("———————————");
            sb.AppendLine(snapshot.OfficeName);
            return sb.ToString();
        }
    }
}
