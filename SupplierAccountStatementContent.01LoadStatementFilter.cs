// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierAccountStatementContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class SupplierAccountStatementContent
    {
        public void LoadAccountStatement()
        {
            // قائمة العملاء على المورد الحالي وبياناته الحالية قبل
            // حساب الكشف، مع بقاء العميل المختار إن ظل صالحًا
            RefreshClientFilterOptions();

            if (SelectedSupplier == null || SelectedSupplier.ID == 0)
            {
                AccountStatementEntries.Clear();
                TotalDebit = 0;
                TotalCredit = 0;
                FinalBalance = 0;
                ClientDirectDocumentaryTotal = 0;
                ClientDirectPaidTotal = 0;
                ClientDirectPayableTotal = 0;
                return;
            }

            AccountStatementEntries.Clear();
            decimal runningBalance = 0;

            using var context = new AppDbContext();
            var invoices = context.PurchaseInvoices
                                 .Include(pi => pi.Client)
                                 .Include(pi => pi.Items)
                                 .Where(pi => pi.SupplierOrContractorId == SelectedSupplier.ID);

            var payments = context.SupplierPayments
                                 .Include(sp => sp.PurchaseInvoice)
                                 .ThenInclude(pi => pi!.Client)
                                 .Include(sp => sp.Client)
                                 .Where(sp => sp.SupplierOrContractorId == SelectedSupplier.ID);

            if (FromDate.HasValue)
            {
                invoices = invoices.Where(pi => pi.InvoiceDate >= FromDate.Value);
                payments = payments.Where(sp => sp.PaymentDate >= FromDate.Value);
            }
            if (ToDate.HasValue)
            {
                DateTime endDate = ToDate.Value.Date.AddDays(1);
                invoices = invoices.Where(pi => pi.InvoiceDate < endDate);
                payments = payments.Where(sp => sp.PaymentDate < endDate);
            }

            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                invoices = invoices.Where(pi => pi.ClientId == SelectedClientFilter.ID);
                // إسناد واحد: عميل الفاتورة مرجع الدفعة المرتبطة، فلا تظهر
                // الدفعة دائنة في كشفَي عميلين عند اختلاف CustomerId عنه
                payments = payments.Where(
                    SupplierPaymentClientAttribution.ForClient(SelectedClientFilter.ID));
            }

            // فواتير دفعها العميل مباشرة (Payer != Office) ليست مدينًا
            // على المكتب ولا تدخل الرصيد: تُعرض توثيقيًا في قسم مستقل
            // أسفل الكشف بنفس فلاتر التاريخ/العميل المطبقة أعلاه.
            var allInvoices = invoices.ToList();
            var officeInvoices = allInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office).ToList();
            var clientDirectInvoices = allInvoices
                .Where(pi => pi.Payer != PurchaseInvoicePayer.Office)
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID).ToList();

            // لا SupplierPayment لفاتورة عميل مباشرة بالتصميم؛ أي دفعة
            // مرتبطة بها (بيانات قديمة/خاطئة) لا تُحسب دائنًا للمكتب
            // وتُسمّى تنبيهًا في القسم التوثيقي بدل إخفائها.
            var allPayments = payments.ToList();
            var officePayments = allPayments
                .Where(sp => sp.PurchaseInvoice == null
                             || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                .ToList();
            var clientDirectLinkedPayments = allPayments
                .Where(sp => sp.PurchaseInvoice != null
                             && sp.PurchaseInvoice.Payer != PurchaseInvoicePayer.Office)
                .ToList();

            // الشكل السابق كما طلبه المستخدم: حركات متداخلة مرتبة
            // بالتاريخ في الشاشة والطباعة والتصدير (فاتورة ثم دفعة ثم
            // فاتورة...) برصيد جارٍ، لا قسم فواتير ثم قسم دفعات.
            // في نفس اليوم الفاتورة قبل الدفعة. الحسابات كما هي:
            // المستحق فواتير مكتب الفترة، والمدفوع دفعات الفترة،
            // والنهائي = افتتاحي + مستحق − مدفوع، وإجماليات أسفل
            // الشاشة تعرضها (لا صفوف إجمالي/نهائي داخل الحركات).
            var movements = new List<(DateTime Date, int KindOrder, int Id,
                string Description, string InvoiceNumber, string ClientName,
                decimal Debit, decimal Credit, string Type)>();
            foreach (var invoice in officeInvoices)
            {
                movements.Add((invoice.InvoiceDate, 0, invoice.ID,
                    "فاتورة شراء",
                    invoice.InvoiceNumber ?? "غير محدد",
                    invoice.Client?.OwnerName ?? "غير محدد",
                    invoice.TotalAmount, 0m, "Invoice"));
            }
            foreach (var payment in officePayments)
            {
                movements.Add((payment.PaymentDate, 1, payment.ID,
                    string.IsNullOrWhiteSpace(payment.PaymentMethod)
                        ? "دفعة للمورد"
                        : $"دفعة للمورد ({payment.PaymentMethod})",
                    payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد",
                    SupplierPaymentClientAttribution.ClientDisplayName(payment),
                    0m, payment.Amount, "Payment"));
            }
            // فواتير مستخلصات المقاول بدافع المكتب في الدفتر
            // نفسه (لا شاشة BOQ وحدها): دفعة على الحساب لمقاول
            // لم تعد تجعل رصيده سالبًا بلا التزام يقابلها.
            int? statementClientId =
                SelectedClientFilter is { ID: not 0 }
                    ? SelectedClientFilter.ID : null;
            var (certificateMovements, certificateOpeningNet) =
                LoadCertificateLedger(
                    context, SelectedSupplier.ID,
                    FromDate, ToDate, statementClientId);
            foreach (var movement in certificateMovements)
            {
                movements.Add((movement.Date, 0, movement.Id,
                    movement.Description,
                    movement.DocumentNumber,
                    movement.ClientName,
                    movement.Debit, movement.Credit,
                    "CertificateInvoice"));
            }
            var sortedMovements = movements
                .OrderBy(m => m.Date).ThenBy(m => m.KindOrder).ThenBy(m => m.Id)
                .ToList();

            // رصيد افتتاحي: كل ما قبل «من تاريخ» (بنفس فلتر العميل) حتى يكون
            // الرصيد النهائي هو المستحق الحقيقي لا نتيجة الفترة وحدها.
            decimal openingBalance = 0;
            if (FromDate.HasValue)
            {
                // الافتتاحي من فواتير المكتب ودفعاته العادية فقط —
                // فواتير العميل المباشرة قبل الفترة لا تصنع مديونية مكتب.
                var priorInvoices = context.PurchaseInvoices
                    .Where(pi => pi.SupplierOrContractorId == SelectedSupplier.ID
                                 && pi.Payer == PurchaseInvoicePayer.Office
                                 && pi.InvoiceDate < FromDate.Value);
                var priorPayments = context.SupplierPayments
                    .Where(sp => sp.SupplierOrContractorId == SelectedSupplier.ID
                                 && (sp.PurchaseInvoice == null
                                     || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                                 && sp.PaymentDate < FromDate.Value);
                if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
                {
                    priorInvoices = priorInvoices.Where(pi => pi.ClientId == SelectedClientFilter.ID);
                    priorPayments = priorPayments.Where(
                        SupplierPaymentClientAttribution.ForClient(SelectedClientFilter.ID));
                }
                openingBalance = priorInvoices.Sum(pi => (decimal?)pi.TotalAmount) ?? 0;
                openingBalance -= priorPayments.Sum(sp => (decimal?)sp.Amount) ?? 0;
            }
            openingBalance += certificateOpeningNet;

            TotalDebit = sortedMovements.Sum(m => m.Debit);
            TotalCredit = sortedMovements.Sum(m => m.Credit);
            FinalBalance = openingBalance + TotalDebit - TotalCredit;
            runningBalance = openingBalance;

            if (openingBalance != 0)
            {
                AccountStatementEntries.Add(new AccountEntry
                {
                    Date = FromDate!.Value,
                    Description = "رصيد افتتاحي (قبل الفترة)",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Balance = openingBalance,
                    Type = "Opening"
                });
            }

            if (sortedMovements.Count == 0)
            {
                AccountStatementEntries.Add(new AccountEntry
                {
                    Description = "لا توجد حركات (فواتير أو دفعات) في الفترة/الفلاتر المختارة.",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Balance = FinalBalance,
                    Type = "EmptyNote"
                });
            }

            foreach (var movement in sortedMovements)
            {
                runningBalance += movement.Debit - movement.Credit;
                AccountStatementEntries.Add(new AccountEntry
                {
                    Date = movement.Date,
                    Description = movement.Description,
                    InvoiceNumber = movement.InvoiceNumber,
                    ClientName = movement.ClientName,
                    Debit = movement.Debit != 0 ? movement.Debit : null,
                    Credit = movement.Credit != 0 ? movement.Credit : null,
                    Balance = runningBalance,
                    Type = movement.Type
                });
            }

            // قسم توثيقي مستقل: مدين/دائن صفر فلا يتحرك الرصيد، والمبلغ
            // والحالة والبنود في البيان نفسه حتى تظهر في شبكة الشاشة
            // الحالية بلا أعمدة إضافية.
            ClientDirectPaidTotal = clientDirectInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.ClientDirectPaid)
                .Sum(pi => pi.TotalAmount);
            ClientDirectPayableTotal = clientDirectInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.ClientDirectPayable)
                .Sum(pi => pi.TotalAmount);
            ClientDirectDocumentaryTotal =
                ClientDirectPaidTotal + ClientDirectPayableTotal;

            if (clientDirectInvoices.Count > 0 || clientDirectLinkedPayments.Count > 0)
            {
                AccountStatementEntries.Add(new AccountEntry
                {
                    Description = "— فواتير دفعها العميل مباشرة (توثيقية، خارج رصيد المكتب) —",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Balance = FinalBalance,
                    Type = "ClientDirectHeader"
                });

                foreach (var invoice in clientDirectInvoices)
                {
                    var itemsText = invoice.Items == null || invoice.Items.Count == 0
                        ? "بلا بنود مسجلة"
                        : string.Join("، ", invoice.Items.Select(item =>
                            $"{item.ItemDescription} × {(item.Quantity ?? 0):N2} {item.Unit} = {item.LineTotal:N2} ج.م"));
                    AccountStatementEntries.Add(new AccountEntry
                    {
                        Date = invoice.InvoiceDate,
                        Description =
                            $"فاتورة دفعها العميل مباشرة — {ClientDirectStatusText(invoice.Payer)}" +
                            $"{(invoice.IsApproved ? "" : " — غير معتمدة بعد")} — " +
                            $"{invoice.TotalAmount:N2} ج.م (خارج الرصيد) — البنود: {itemsText}",
                        InvoiceNumber = invoice.InvoiceNumber ?? "غير محدد",
                        ClientName = invoice.Client?.OwnerName ?? "غير محدد",
                        Balance = FinalBalance,
                        DocumentaryAmount = invoice.TotalAmount,
                        Type = "ClientDirectInvoice"
                    });
                }

                foreach (var payment in clientDirectLinkedPayments)
                {
                    AccountStatementEntries.Add(new AccountEntry
                    {
                        Date = payment.PaymentDate,
                        Description =
                            $"تنبيه: دفعة مورد {payment.Amount:N2} ج.م مرتبطة بفاتورة دفعها " +
                            "العميل مباشرة — لم تُحسب دائنًا في رصيد المكتب، راجع تسجيلها",
                        InvoiceNumber = payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد",
                        ClientName = SupplierPaymentClientAttribution.ClientDisplayName(payment),
                        Balance = FinalBalance,
                        DocumentaryAmount = payment.Amount,
                        Type = "ClientDirectLinkedPaymentWarning"
                    });
                }

                AccountStatementEntries.Add(new AccountEntry
                {
                    Description =
                        $"إجمالي توثيقي خارج الرصيد: {ClientDirectDocumentaryTotal:N2} ج.م " +
                        $"(مسدد من العميل: {ClientDirectPaidTotal:N2} ج.م، " +
                        $"مستحق على العميل للمورد: {ClientDirectPayableTotal:N2} ج.م)",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Balance = FinalBalance,
                    DocumentaryAmount = ClientDirectDocumentaryTotal,
                    Type = "ClientDirectTotal"
                });
            }

            // تحذيرات إسناد العملاء في الشاشة كما في التصدير/الطباعة:
            // دفعة عميلها المسجل يختلف عن عميل فاتورتها تُحسب على عميل
            // الفاتورة فقط وتُسمّى صراحة بدل تمريرها بصمت.
            var mismatchedPayments = officePayments
                .Where(SupplierPaymentClientAttribution.HasClientMismatch)
                .OrderBy(sp => sp.PaymentDate).ThenBy(sp => sp.ID).ToList();
            if (mismatchedPayments.Count > 0)
            {
                AccountStatementEntries.Add(new AccountEntry
                {
                    Description = "— تنبيهات إسناد العملاء —",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Balance = FinalBalance,
                    Type = "AttributionWarningHeader"
                });
                foreach (var payment in mismatchedPayments)
                {
                    AccountStatementEntries.Add(new AccountEntry
                    {
                        Date = payment.PaymentDate,
                        Description =
                            $"تنبيه: دفعة {payment.TransactionNumber} بمبلغ {payment.Amount:N2} ج.م " +
                            $"مرتبطة بفاتورة {payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"} " +
                            $"مسجلة على عميل «{payment.Client?.OwnerName ?? "غير محدد"}» بينما عميل " +
                            $"الفاتورة «{payment.PurchaseInvoice?.Client?.OwnerName ?? "غير محدد"}»؛ " +
                            "حُسبت على عميل الفاتورة فقط ولم تُحسب على العميل المسجل بالدفعة. " +
                            "راجع تسجيل الدفعة/الفاتورة لتصحيحه.",
                        InvoiceNumber = payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد",
                        ClientName = SupplierPaymentClientAttribution.ClientDisplayName(payment),
                        Balance = FinalBalance,
                        Type = "AttributionWarning"
                    });
                }
            }
        }

        /// <summary>حالة فاتورة العميل المباشرة كما تُقرأ في الكشف والمخرجات.</summary>
        internal static string ClientDirectStatusText(PurchaseInvoicePayer payer) => payer switch
        {
            PurchaseInvoicePayer.ClientDirectPaid => "مسددة من العميل للمورد",
            PurchaseInvoicePayer.ClientDirectPayable => "مستحقة على العميل للمورد",
            _ => "فاتورة مكتب"
        };

        private void ApplyFilterButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplier == null)
            {
                AppDialogs.Show("اختر المورد أولًا ثم طبّق الفلتر.", "كشف حساب المورد",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
            {
                AppDialogs.Show("تاريخ البداية بعد تاريخ النهاية — راجع الفترة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            LoadAccountStatement();
        }

        private void ClearFilterButton_Click(object sender, RoutedEventArgs e)
        {
            FromDate = null;
            ToDate = null;
            var allClients = ClientsList.FirstOrDefault(c => c.ID == 0);
            SelectedClientFilter = allClients;
            // الاسم ظاهر في الخانة بعد المسح أيضًا، لا خانة فارغة
            ClientFilterComboBox.SelectedItem = allClients;
            ClientFilterComboBox.Text = allClients?.OwnerName ?? string.Empty;
            LoadAccountStatement();
        }
    }
}
