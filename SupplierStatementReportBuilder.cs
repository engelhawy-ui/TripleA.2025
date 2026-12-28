// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierAccountStatementContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// بناء مستند كشف حساب المورد لنواة التصدير والطباعة بالشكل
    /// السابق نفسه في الشاشة: ملخص افتتاحي/مدين/دائن/رصيد، ثم دفتر
    /// حركات متداخلة مرتبة بالتاريخ برصيد جارٍ وإجمالي ختامي، وقسم
    /// لكل فاتورة ببنودها كاملة مع مجموع فرعي
    /// وتسوية صريحة عند اختلاف مجموع البنود عن إجمالي الفاتورة المعتمد.
    /// فواتير العميل المباشرة لا تدخل المدين ولا الرصيد: قسم مستقل
    /// «فواتير دفعها العميل مباشرة» ببنودها وحالتها وإجمالي توثيقي.
    /// منطق نقي بلا قاعدة بيانات ولا واجهة حتى يُختبر ببيانات اصطناعية.
    /// </summary>
    public static class SupplierStatementReportBuilder
    {
        public static ReportDocument Build(SupplierStatementSnapshot snapshot)
        {
            var allInvoices = snapshot.Invoices
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID).ToList();
            // مدين الكشف فواتير المكتب فقط؛ فواتير العميل المباشرة
            // توثيقية خارج الرصيد مهما كانت حالتها (مسددة/مستحقة).
            var invoices = allInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office).ToList();
            var clientDirectInvoices = allInvoices
                .Where(pi => pi.Payer != PurchaseInvoicePayer.Office).ToList();
            var allPayments = snapshot.Payments
                .OrderBy(sp => sp.PaymentDate).ThenBy(sp => sp.ID).ToList();
            // دفعة مرتبطة بفاتورة عميل مباشرة لا تُحسب دائنًا للمكتب
            // (لا SupplierPayment لها بالتصميم) وتُسمّى تنبيهًا أدناه.
            var payments = allPayments
                .Where(sp => sp.PurchaseInvoice == null
                             || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                .ToList();
            var clientDirectLinkedPayments = allPayments
                .Where(sp => sp.PurchaseInvoice != null
                             && sp.PurchaseInvoice.Payer != PurchaseInvoicePayer.Office)
                .ToList();

            decimal totalDebit = invoices.Sum(pi => pi.TotalAmount)
                + snapshot.CertificateMovements.Sum(m => m.Debit);
            decimal totalCredit = payments.Sum(sp => sp.Amount)
                + snapshot.CertificateMovements.Sum(m => m.Credit);
            decimal finalBalance = snapshot.OpeningBalance + totalDebit - totalCredit;
            decimal clientDirectPaidTotal = clientDirectInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.ClientDirectPaid)
                .Sum(pi => pi.TotalAmount);
            decimal clientDirectPayableTotal = clientDirectInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.ClientDirectPayable)
                .Sum(pi => pi.TotalAmount);
            decimal clientDirectDocumentaryTotal =
                clientDirectPaidTotal + clientDirectPayableTotal;
            int movementCount = invoices.Count + payments.Count
                + snapshot.CertificateMovements.Count;
            string periodText = PeriodText(snapshot.FromDate, snapshot.ToDate);

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName,
                    LogoPath = snapshot.LogoPath,
                    // عدد الصفوف في اسم الملف أيضًا حتى لا يلتبس كشفان بنفس الفترة
                    ReportType = $"كشف حساب مورد - {movementCount} حركة",
                    Title = "كشف حساب المورد",
                    EntityName = snapshot.SupplierName,
                    PeriodText = periodText,
                    AppliedFilters = new List<string>
                    {
                        // المورد والفترة في EntityName/PeriodText أصلًا؛
                        // تكرارهما هنا كان يظهرهما مرتين في الترويسة.
                        $"العميل/المشروع: {snapshot.ClientFilterName ?? "كل العملاء"}",
                        $"عدد صفوف دفتر الحركات: {movementCount} " +
                        $"(فواتير مكتب: {invoices.Count}، " +
                        $"مستخلصات مقاولين: {snapshot.CertificateMovements.Count}، " +
                        $"مدفوعات: {payments.Count})",
                        $"فواتير دفعها العميل مباشرة (توثيقية خارج الرصيد): " +
                        $"{clientDirectInvoices.Count} فاتورة بإجمالي " +
                        $"{clientDirectDocumentaryTotal:N2} ج.م",
                        "إسناد دفعة المورد لعميل: عميل الفاتورة المرتبطة، وإلا عميل " +
                        "الدفعة المسجل — تُحسب الدفعة مرة واحدة لا في كشفَي عميلين"
                    },
                    IssuedAt = snapshot.IssuedAt,
                    UserName = snapshot.UserName
                }
            };

            var summaryMetrics = new List<SummaryMetric>
            {
                new("رصيد افتتاحي قبل الفترة",
                    ReportValue.FromMoney(snapshot.OpeningBalance)),
                new("إجمالي المستحقات خلال الفترة (مدين — فواتير مكتب ومستخلصات مقاولين)",
                    ReportValue.FromMoney(totalDebit), SummaryEmphasis.Expense),
                new("إجمالي المدفوعات خلال الفترة (دائن — مدفوعات وخصومات/إشعارات مستخلصات)",
                    ReportValue.FromMoney(totalCredit), SummaryEmphasis.Income),
                new("الرصيد النهائي المستحق على المكتب",
                    ReportValue.FromMoney(finalBalance), SummaryEmphasis.Total)
            };
            if (clientDirectInvoices.Count > 0)
            {
                summaryMetrics.Add(new SummaryMetric(
                    "فواتير دفعها العميل مباشرة — إجمالي توثيقي خارج الرصيد",
                    ReportValue.FromMoney(clientDirectDocumentaryTotal)));
                summaryMetrics.Add(new SummaryMetric(
                    "منها مسددة من العميل للمورد",
                    ReportValue.FromMoney(clientDirectPaidTotal)));
                summaryMetrics.Add(new SummaryMetric(
                    "منها مستحقة على العميل للمورد (لا على المكتب)",
                    ReportValue.FromMoney(clientDirectPayableTotal)));
            }
            document.Sections.Add(new SummarySection
            {
                Title = "ملخص الحساب",
                SheetName = "ملخص الحساب",
                Metrics = summaryMetrics
            });

            // جسم الكشف بالشكل السابق نفسه في الشاشة: دفتر حركات
            // متداخلة مرتبة بالتاريخ برصيد جارٍ وإجمالي ختامي.
            // بنود الفواتير والتوثيقي والتحذيرات بعدها.
            document.Sections.Add(BuildLedger(snapshot, invoices, payments, finalBalance));

            if (invoices.Count == 0 && clientDirectInvoices.Count == 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "بنود الفواتير",
                    SheetName = "بنود الفواتير",
                    Paragraphs = new List<string>
                    {
                        "لا توجد فواتير في الفترة/الفلاتر المختارة."
                    }
                });
            }
            else
            {
                foreach (var invoice in invoices)
                    document.Sections.Add(BuildInvoiceGroup(invoice));
            }

            if (clientDirectInvoices.Count > 0)
            {
                document.Sections.Add(new SummarySection
                {
                    Title = "فواتير دفعها العميل مباشرة (توثيقية — خارج رصيد المكتب)",
                    SheetName = "فواتير العميل المباشرة",
                    Metrics = new List<SummaryMetric>
                    {
                        new("عدد الفواتير",
                            ReportValue.FromNumber(clientDirectInvoices.Count)),
                        new("مسددة من العميل للمورد",
                            ReportValue.FromMoney(clientDirectPaidTotal)),
                        new("مستحقة على العميل للمورد",
                            ReportValue.FromMoney(clientDirectPayableTotal)),
                        new("الإجمالي التوثيقي خارج الرصيد",
                            ReportValue.FromMoney(clientDirectDocumentaryTotal),
                            SummaryEmphasis.Total)
                    }
                });
                foreach (var invoice in clientDirectInvoices)
                    document.Sections.Add(BuildInvoiceGroup(invoice));
            }

            if (clientDirectLinkedPayments.Count > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "تنبيهات دفعات مرتبطة بفواتير عميل مباشرة",
                    SheetName = "ملخص الحساب",
                    Paragraphs = clientDirectLinkedPayments.Select(payment =>
                        $"تنبيه: دفعة {payment.TransactionNumber} بمبلغ " +
                        $"{payment.Amount:N2} ج.م مرتبطة بفاتورة " +
                        $"{payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"} " +
                        "التي دفعها العميل مباشرة؛ لم تُحسب دائنًا في رصيد " +
                        "المكتب لأن فاتورة العميل المباشرة لا مديونية مكتب " +
                        "ولا دفعة مورد لها — راجع تسجيل الدفعة.").ToList()
                });
            }

            // اختلاف عميل الدفعة المسجل عن عميل فاتورتها يُسمّى صراحة ولا
            // يُحسب المبلغ إلا على عميل الفاتورة (انظر قاعدة الإسناد أعلاه)
            var mismatched = payments
                .Where(SupplierPaymentClientAttribution.HasClientMismatch).ToList();
            if (mismatched.Count > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "تنبيهات إسناد العملاء",
                    SheetName = "ملخص الحساب",
                    Paragraphs = mismatched.Select(payment =>
                        $"تنبيه: دفعة {payment.TransactionNumber} بمبلغ " +
                        $"{payment.Amount:N2} ج.م مرتبطة بفاتورة " +
                        $"{payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"} " +
                        $"مسجلة على عميل «{payment.Client?.OwnerName ?? "غير محدد"}» " +
                        $"بينما عميل الفاتورة «{payment.PurchaseInvoice?.Client?.OwnerName ?? "غير محدد"}»؛ " +
                        "حُسبت في هذا الكشف على عميل الفاتورة فقط ولم تُحسب على " +
                        "العميل المسجل بالدفعة. راجع تسجيل الدفعة/الفاتورة لتصحيحه.")
                        .ToList()
                });
            }

            return document;
        }

        internal static string PeriodText(DateTime? from, DateTime? to)
        {
            if (from.HasValue && to.HasValue)
                return $"من {from.Value:yyyy-MM-dd} إلى {to.Value:yyyy-MM-dd}";
            if (from.HasValue)
                return $"من {from.Value:yyyy-MM-dd} فصاعدًا";
            if (to.HasValue)
                return $"حتى {to.Value:yyyy-MM-dd}";
            return "كل الفترات (بدون فلتر تاريخ)";
        }

        /// <summary>
        /// دفتر الحركات بالشكل السابق: فواتير المكتب ودفعاته متداخلة
        /// مرتبة بالتاريخ (وفي نفس اليوم الفاتورة قبل الدفعة) برصيد
        /// جارٍ يبدأ من الافتتاحي وينتهي بالنهائي، يتصدره الافتتاحي
        /// إن وُجد ويُختم بإجمالي الفترة والرصيد النهائي.
        /// </summary>
        private static TableSection BuildLedger(
            SupplierStatementSnapshot snapshot,
            List<PurchaseInvoice> invoices,
            List<SupplierPayment> payments,
            decimal finalBalance)
        {
            var table = new TableSection
            {
                Title = "دفتر الحركات",
                SheetName = "دفتر الحركات",
                EmptyText = "لا توجد حركات (فواتير أو مدفوعات) في الفترة/الفلاتر المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("desc", "البيان", ReportValueKind.Text, 30),
                    new("invoice", "رقم الفاتورة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("client", "العميل/المشروع", ReportValueKind.Text, 26),
                    new("debit", "مدين (فواتير)", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("credit", "دائن (مدفوعات)", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    // أوسع من باقي أعمدة المال حتى لا يُقص الرصيد الكبير
                    new("balance", "الرصيد", ReportValueKind.Money, 20, ReportAlignment.Center)
                }
            };

            if (snapshot.OpeningBalance != 0)
            {
                table.Rows.Add(ReportRow.Reconciliation(
                    ReportValue.FromDate(snapshot.FromDate ?? snapshot.IssuedAt.Date),
                    ReportValue.FromText("رصيد افتتاحي (قبل الفترة)"),
                    ReportValue.FromText("-"),
                    ReportValue.FromText("-"),
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.FromMoney(snapshot.OpeningBalance)));
            }

            // نفس ترتيب الشاشة: بالتاريخ، والفاتورة قبل الدفعة في نفس اليوم
            var movements = new List<(DateTime Date, int KindOrder, int Id,
                string Description, string InvoiceNumber, string ClientName,
                decimal Debit, decimal Credit)>();
            foreach (var invoice in invoices)
            {
                movements.Add((invoice.InvoiceDate, 0, invoice.ID,
                    "فاتورة شراء",
                    string.IsNullOrWhiteSpace(invoice.InvoiceNumber) ? "غير محدد" : invoice.InvoiceNumber,
                    invoice.Client?.OwnerName ?? "غير محدد",
                    invoice.TotalAmount, 0m));
            }
            foreach (var payment in payments)
            {
                movements.Add((payment.PaymentDate, 1, payment.ID,
                    string.IsNullOrWhiteSpace(payment.PaymentMethod)
                        ? "دفعة للمورد"
                        : $"دفعة للمورد ({payment.PaymentMethod})",
                    payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد",
                    SupplierPaymentClientAttribution.ClientDisplayName(payment),
                    0m, payment.Amount));
            }

            foreach (var movement in snapshot.CertificateMovements)
            {
                movements.Add((movement.Date, 0, movement.Id,
                    movement.Description,
                    movement.DocumentNumber,
                    movement.ClientName,
                    movement.Debit, movement.Credit));
            }

            decimal runningBalance = snapshot.OpeningBalance;
            foreach (var movement in movements
                         .OrderBy(m => m.Date).ThenBy(m => m.KindOrder).ThenBy(m => m.Id))
            {
                runningBalance += movement.Debit - movement.Credit;
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(movement.Date),
                    ReportValue.FromText(movement.Description),
                    ReportValue.FromText(movement.InvoiceNumber),
                    ReportValue.FromText(movement.ClientName),
                    movement.Debit != 0 ? ReportValue.FromMoney(movement.Debit) : ReportValue.Empty,
                    movement.Credit != 0 ? ReportValue.FromMoney(movement.Credit) : ReportValue.Empty,
                    ReportValue.FromMoney(runningBalance)));
            }

            if (movements.Count > 0 || snapshot.OpeningBalance != 0)
            {
                // خلايا المدين/الدائن فارغة ليبني Excel صيغة SUM حية على صفوف
                // الحركات؛ وباقي الصيغ تعرض المجموع المحسوب من الصفوف نفسها.
                // بلا حركات تُكتب صفر صريحة حتى لا تخرج خلية فارغة في Excel.
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي خلال الفترة والرصيد النهائي"),
                    ReportValue.Empty,
                    ReportValue.Empty,
                    movements.Count > 0 ? ReportValue.Empty : ReportValue.FromMoney(0m),
                    movements.Count > 0 ? ReportValue.Empty : ReportValue.FromMoney(0m),
                    ReportValue.FromMoney(finalBalance)));
            }

            return table;
        }

        internal static GroupSection BuildInvoiceGroup(PurchaseInvoice invoice)
        {
            var items = invoice.Items?.ToList() ?? new List<PurchaseInvoiceItem>();
            decimal itemsTotal = items.Sum(item => item.LineTotal);
            decimal reconciliation = invoice.TotalAmount - itemsTotal;

            var subtitleParts = new List<string>
            {
                $"تاريخ الفاتورة: {invoice.InvoiceDate:yyyy-MM-dd}",
                $"العميل/المشروع: {invoice.Client?.OwnerName ?? "غير محدد"}",
                $"إجمالي الفاتورة المعتمد: {invoice.TotalAmount:N2} ج.م"
            };
            if (invoice.Payer != PurchaseInvoicePayer.Office)
            {
                subtitleParts.Add(
                    "دفعها العميل مباشرة — " +
                    SupplierAccountStatementContent.ClientDirectStatusText(invoice.Payer) +
                    (invoice.IsApproved ? "" : " — غير معتمدة بعد") +
                    " — توثيقية خارج رصيد المكتب");
            }
            if (!string.IsNullOrWhiteSpace(invoice.Notes))
                subtitleParts.Add($"ملاحظات الفاتورة: {invoice.Notes.Trim()}");

            var group = new GroupSection
            {
                Title = invoice.Payer == PurchaseInvoicePayer.Office
                    ? $"فاتورة {invoice.InvoiceNumber}"
                    : $"فاتورة دفعها العميل مباشرة {invoice.InvoiceNumber}",
                Subtitle = string.Join(" — ", subtitleParts),
                SheetName = invoice.Payer == PurchaseInvoicePayer.Office
                    ? "بنود الفواتير"
                    : "فواتير العميل المباشرة"
            };

            var table = new TableSection
            {
                Title = $"بنود فاتورة {invoice.InvoiceNumber}",
                SheetName = group.SheetName,
                EmptyText = "لا توجد بنود مسجلة لهذه الفاتورة.",
                Columns = new List<ReportColumn>
                {
                    new("general", "البند العام", ReportValueKind.Text, 24),
                    new("item", "الصنف/البند", ReportValueKind.Text, 34),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("qty", "الكمية", ReportValueKind.Quantity, 14, ReportAlignment.Center),
                    new("price", "السعر", ReportValueKind.Money, 16, ReportAlignment.Center),
                    new("total", "إجمالي البند", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("notes", "ملاحظات", ReportValueKind.Text, 24)
                }
            };

            if (items.Count == 0)
            {
                table.Rows.Add(ReportRow.Note(
                    "لا توجد بنود مسجلة لهذه الفاتورة — يُعتمد إجمالي الفاتورة كما هو دون تفصيل بنود."));
            }
            else
            {
                foreach (var item in items)
                {
                    table.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(
                            string.IsNullOrWhiteSpace(item.GeneralItem) ? "غير محدد" : item.GeneralItem),
                        ReportValue.FromText(item.ItemDescription),
                        ReportValue.FromText(
                            string.IsNullOrWhiteSpace(item.Unit) ? "غير محدد" : item.Unit),
                        item.Quantity.HasValue
                            ? ReportValue.FromQuantity(item.Quantity.Value)
                            : ReportValue.Empty,
                        item.UnitPrice.HasValue
                            ? ReportValue.FromMoney(item.UnitPrice.Value)
                            : ReportValue.Empty,
                        ReportValue.FromMoney(item.LineTotal),
                        ReportValue.FromText(item.Notes)));
                }

                // مجموع فرعي بصيغة حية في Excel ومحسوب من الصفوف في باقي الصيغ
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.FromText("مجموع البنود"),
                    ReportValue.Empty,
                    ReportValue.Empty));

                if (reconciliation != 0)
                {
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.Empty,
                        ReportValue.FromText("تسوية صريحة (إجمالي الفاتورة − مجموع البنود)"),
                        ReportValue.FromMoney(reconciliation),
                        ReportValue.Empty));
                }
            }

            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.FromText("إجمالي الفاتورة"),
                ReportValue.FromMoney(invoice.TotalAmount),
                ReportValue.Empty));

            group.Children.Add(table);
            return group;
        }

    }
}
