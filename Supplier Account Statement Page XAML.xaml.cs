using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.IO;

namespace SimpleAccountingAppNew
{
    public partial class SupplierAccountStatementPage : Window, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(this);

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(this);

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _context;
        private ObservableCollection<SupplierOrContractor> _suppliersList = new();
        private ObservableCollection<Client> _clientsList = new();
        private ObservableCollection<AccountEntry> _accountStatementEntries = new();

        private SupplierOrContractor? _selectedSupplier;
        private Client? _selectedClientFilter;
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private List<SupplierOrContractor> _allSuppliers = new();
        private List<Client> _allClients = new();
        private bool _comboFilterGuard;
        private decimal _totalDebit;
        private decimal _totalCredit;
        private decimal _finalBalance;
        private decimal _clientDirectDocumentaryTotal;
        private decimal _clientDirectPaidTotal;
        private decimal _clientDirectPayableTotal;

        public ObservableCollection<SupplierOrContractor> SuppliersList
        {
            get => _suppliersList;
            set
            {
                _suppliersList = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<Client> ClientsList
        {
            get => _clientsList;
            set
            {
                _clientsList = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<AccountEntry> AccountStatementEntries
        {
            get => _accountStatementEntries;
            set
            {
                _accountStatementEntries = value;
                OnPropertyChanged();
            }
        }

        public SupplierOrContractor? SelectedSupplier
        {
            get => _selectedSupplier;
            set
            {
                _selectedSupplier = value;
                OnPropertyChanged();
                if (_comboFilterGuard)
                {
                    // أثناء فلترة القائمة بالكتابة لا نمسح الكشف
                }
                else if (value != null)
                {
                    LoadAccountStatement();
                }
                else
                {
                    AccountStatementEntries.Clear();
                    TotalDebit = 0;
                    TotalCredit = 0;
                    FinalBalance = 0;
                    ClientDirectDocumentaryTotal = 0;
                    ClientDirectPaidTotal = 0;
                    ClientDirectPayableTotal = 0;
                }
            }
        }

        public Client? SelectedClientFilter
        {
            get => _selectedClientFilter;
            set
            {
                _selectedClientFilter = value;
                OnPropertyChanged();
                if (!_comboFilterGuard)
                    LoadAccountStatement();
            }
        }

        public DateTime? FromDate
        {
            get => _fromDate;
            set
            {
                _fromDate = value;
                OnPropertyChanged();
            }
        }

        public DateTime? ToDate
        {
            get => _toDate;
            set
            {
                _toDate = value;
                OnPropertyChanged();
            }
        }

        public decimal TotalDebit
        {
            get => _totalDebit;
            set
            {
                _totalDebit = value;
                OnPropertyChanged();
            }
        }

        public decimal TotalCredit
        {
            get => _totalCredit;
            set
            {
                _totalCredit = value;
                OnPropertyChanged();
            }
        }

        public decimal FinalBalance
        {
            get => _finalBalance;
            set
            {
                _finalBalance = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// إجمالي توثيقي لفواتير دفعها العميل مباشرة في الفترة/الفلاتر
        /// الحالية — خارج المدين والرصيد النهائي تمامًا (ليست مديونية
        /// مكتب للمورد)، ويظهر مفصّلًا في قسم مستقل أسفل الكشف.
        /// </summary>
        public decimal ClientDirectDocumentaryTotal
        {
            get => _clientDirectDocumentaryTotal;
            set
            {
                _clientDirectDocumentaryTotal = value;
                OnPropertyChanged();
            }
        }

        /// <summary>من الإجمالي التوثيقي: مسدد من العميل للمورد مباشرة.</summary>
        public decimal ClientDirectPaidTotal
        {
            get => _clientDirectPaidTotal;
            set
            {
                _clientDirectPaidTotal = value;
                OnPropertyChanged();
            }
        }

        /// <summary>من الإجمالي التوثيقي: مستحق على العميل للمورد (لا على المكتب).</summary>
        public decimal ClientDirectPayableTotal
        {
            get => _clientDirectPayableTotal;
            set
            {
                _clientDirectPayableTotal = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public SupplierAccountStatementPage()
        {
            InitializeComponent();
            _context = new AppDbContext();
            DataContext = this;
            LoadSuppliers();
            LoadClients();
            AttachComboSearch();
            FromDate = DateTime.Today.AddMonths(-1);
            ToDate = DateTime.Today;
        }

        private void LoadSuppliers()
        {
            _allSuppliers = _context.SuppliersOrContractors.OrderBy(s => s.Name).ToList();
            SuppliersList.Clear();
            foreach (var supplier in _allSuppliers)
            {
                SuppliersList.Add(supplier);
            }
        }

        private void LoadClients()
        {
            _allClients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
            ClientsList.Clear();
            ClientsList.Add(new Client { ID = 0, OwnerName = "كل العملاء" });
            foreach (var client in _allClients)
            {
                ClientsList.Add(client);
            }
            ClientFilterComboBox.SelectedIndex = 0;
        }

        // بحث فوري أثناء الكتابة في قائمتي المورد والعميل
        private void AttachComboSearch()
        {
            SupplierComboBox.AddHandler(
                System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((s, e) => FilterCombo(
                    SupplierComboBox,
                    _allSuppliers.Where(x => x.Name != null &&
                        x.Name.Contains(SupplierComboBox.Text?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)).ToList(),
                    SelectedSupplier?.Name)));
            ClientFilterComboBox.AddHandler(
                System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((s, e) => FilterCombo(
                    ClientFilterComboBox,
                    _allClients.Where(x => x.OwnerName != null &&
                        x.OwnerName.Contains(ClientFilterComboBox.Text?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                        .Prepend(new Client { ID = 0, OwnerName = "كل العملاء" }).ToList(),
                    SelectedClientFilter?.OwnerName)));
        }

        private void FilterCombo<T>(ComboBox combo, List<T> filtered, string? selectedName) where T : class
        {
            if (_comboFilterGuard) return;
            var text = combo.Text?.Trim() ?? string.Empty;
            if (string.Equals(selectedName, text, StringComparison.Ordinal)) return;

            _comboFilterGuard = true;
            try
            {
                if (combo == SupplierComboBox)
                {
                    SuppliersList.Clear();
                    foreach (var item in filtered.Cast<SupplierOrContractor>()) SuppliersList.Add(item);
                }
                else
                {
                    ClientsList.Clear();
                    foreach (var item in filtered.Cast<Client>()) ClientsList.Add(item);
                }
                combo.Text = text;
                combo.IsDropDownOpen = filtered.Count > 0;
                if (combo.Template?.FindName("PART_EditableTextBox", combo) is TextBox editBox)
                    editBox.CaretIndex = editBox.Text.Length;
            }
            finally
            {
                _comboFilterGuard = false;
            }
        }

        public void LoadAccountStatement()
        {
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

            var combinedEntries = new List<AccountEntry>();
            foreach (var invoice in officeInvoices)
            {
                combinedEntries.Add(new AccountEntry
                {
                    Date = invoice.InvoiceDate,
                    Description = "فاتورة شراء",
                    InvoiceNumber = invoice.InvoiceNumber ?? "غير محدد",
                    ClientName = invoice.Client?.OwnerName ?? "غير محدد",
                    Debit = invoice.TotalAmount,
                    Credit = 0,
                    Type = "Invoice"
                });
            }

            foreach (var payment in officePayments)
            {
                combinedEntries.Add(new AccountEntry
                {
                    Date = payment.PaymentDate,
                    Description = "دفعة للمورد",
                    InvoiceNumber = payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد",
                    ClientName = SupplierPaymentClientAttribution.ClientDisplayName(payment),
                    Debit = 0,
                    Credit = payment.Amount,
                    Type = "Payment"
                });
            }

            var sortedEntries = combinedEntries.OrderBy(e => e.Date).ToList();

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

            TotalDebit = 0;
            TotalCredit = 0;
            runningBalance = openingBalance;

            if (openingBalance != 0)
            {
                AccountStatementEntries.Add(new AccountEntry
                {
                    Date = FromDate!.Value,
                    Description = "رصيد افتتاحي (قبل الفترة)",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Debit = 0,
                    Credit = 0,
                    Balance = openingBalance,
                    Type = "Opening"
                });
            }

            foreach (var entry in sortedEntries)
            {
                runningBalance += entry.Debit - entry.Credit;
                entry.Balance = runningBalance;
                AccountStatementEntries.Add(entry);
                TotalDebit += entry.Debit;
                TotalCredit += entry.Credit;
            }

            FinalBalance = openingBalance + TotalDebit - TotalCredit;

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
                    Date = clientDirectInvoices.FirstOrDefault()?.InvoiceDate
                           ?? clientDirectLinkedPayments[0].PaymentDate,
                    Description = "— فواتير دفعها العميل مباشرة (توثيقية، خارج رصيد المكتب) —",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Debit = 0,
                    Credit = 0,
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
                        Debit = 0,
                        Credit = 0,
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
                        Debit = 0,
                        Credit = 0,
                        Balance = FinalBalance,
                        DocumentaryAmount = payment.Amount,
                        Type = "ClientDirectLinkedPaymentWarning"
                    });
                }

                AccountStatementEntries.Add(new AccountEntry
                {
                    Date = clientDirectInvoices.LastOrDefault()?.InvoiceDate
                           ?? clientDirectLinkedPayments[^1].PaymentDate,
                    Description =
                        $"إجمالي توثيقي خارج الرصيد: {ClientDirectDocumentaryTotal:N2} ج.م " +
                        $"(مسدد من العميل: {ClientDirectPaidTotal:N2} ج.م، " +
                        $"مستحق على العميل للمورد: {ClientDirectPayableTotal:N2} ج.م)",
                    InvoiceNumber = "-",
                    ClientName = "-",
                    Debit = 0,
                    Credit = 0,
                    Balance = FinalBalance,
                    DocumentaryAmount = ClientDirectDocumentaryTotal,
                    Type = "ClientDirectTotal"
                });
            }
        }

        /// <summary>حالة فاتورة العميل المباشرة كما تُقرأ في الكشف والمخرجات.</summary>
        internal static string ClientDirectStatusText(PurchaseInvoicePayer payer) => payer switch
        {
            PurchaseInvoicePayer.ClientDirectPaid => "مسددة من العميل للمورد",
            PurchaseInvoicePayer.ClientDirectPayable => "مستحقة على العميل للمورد",
            _ => "فاتورة مكتب"
        };

        private void SupplierComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Handled by SelectedSupplier setter
        }

        private void ClientFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Handled by SelectedClientFilter setter
        }

        private void ApplyFilterButton_Click(object sender, RoutedEventArgs e)
        {
            if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
            {
                MessageBox.Show("تاريخ البداية بعد تاريخ النهاية — راجع الفترة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            LoadAccountStatement();
        }

        private void ClearFilterButton_Click(object sender, RoutedEventArgs e)
        {
            FromDate = null;
            ToDate = null;
            SelectedClientFilter = ClientsList.FirstOrDefault(c => c.ID == 0);
            LoadAccountStatement();
        }

        // ---------- تصدير/طباعة عبر نواة التصدير الموحدة (مرحلة 2) ----------

        /// <summary>
        /// لقطة واحدة لحظة الضغط: تُقرأ قيم الفلاتر الحالية (مورد/عميل/فترة)
        /// ويُعاد الاستعلام بها من قاعدة البيانات، فلا يخرج عنوان أو فترة
        /// جديدة فوق بيانات شاشة قديمة لم تُطبَّق فلاترها بعد. تعريفات
        /// الافتتاحي/المدين/الدائن/الرصيد هي تعريفات الشاشة نفسها دون تغيير:
        /// الافتتاحي كل ما قبل «من تاريخ» بنفس فلتر العميل، والمدين فواتير
        /// الفترة، والدائن مدفوعات الفترة، والرصيد = افتتاحي + مدين − دائن.
        /// فواتير العميل المباشرة (Payer != Office) خارج الافتتاحي والمدين
        /// والرصيد في الشاشة والمخرجات معًا، وتظهر بقسم توثيقي مستقل
        /// ببنودها وحالتها وإجمالي خارج الرصيد، بنفس فلاتر التاريخ/العميل.
        /// </summary>
        private SupplierStatementSnapshot? CaptureSnapshot()
        {
            if (SelectedSupplier == null || SelectedSupplier.ID == 0)
            {
                MessageBox.Show("الرجاء تحديد مورد أولًا.", "كشف حساب المورد",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
            {
                MessageBox.Show("تاريخ البداية بعد تاريخ النهاية — راجع الفترة.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            int supplierId = SelectedSupplier.ID;
            string supplierName = SelectedSupplier.Name;
            int? clientId = SelectedClientFilter is { ID: not 0 } ? SelectedClientFilter.ID : null;
            string? clientName = clientId.HasValue ? SelectedClientFilter!.OwnerName : null;
            DateTime? from = FromDate;
            DateTime? to = ToDate;

            using var context = new AppDbContext();
            var invoicesQuery = context.PurchaseInvoices
                .AsNoTracking()
                .Include(pi => pi.Client)
                .Include(pi => pi.Items)
                .Where(pi => pi.SupplierOrContractorId == supplierId);
            var paymentsQuery = context.SupplierPayments
                .AsNoTracking()
                .Include(sp => sp.PurchaseInvoice)
                .ThenInclude(pi => pi!.Client)
                .Include(sp => sp.Client)
                .Where(sp => sp.SupplierOrContractorId == supplierId);

            if (from.HasValue)
            {
                invoicesQuery = invoicesQuery.Where(pi => pi.InvoiceDate >= from.Value);
                paymentsQuery = paymentsQuery.Where(sp => sp.PaymentDate >= from.Value);
            }
            if (to.HasValue)
            {
                DateTime endDate = to.Value.Date.AddDays(1);
                invoicesQuery = invoicesQuery.Where(pi => pi.InvoiceDate < endDate);
                paymentsQuery = paymentsQuery.Where(sp => sp.PaymentDate < endDate);
            }
            if (clientId.HasValue)
            {
                invoicesQuery = invoicesQuery.Where(pi => pi.ClientId == clientId.Value);
                paymentsQuery = paymentsQuery.Where(
                    SupplierPaymentClientAttribution.ForClient(clientId.Value));
            }

            var invoices = invoicesQuery
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID).ToList();
            var payments = paymentsQuery
                .OrderBy(sp => sp.PaymentDate).ThenBy(sp => sp.ID).ToList();

            // رصيد افتتاحي بنفس تعريف الشاشة: كل ما قبل «من تاريخ» وبنفس
            // فلتر العميل، ومن فواتير المكتب ودفعاته العادية فقط
            decimal openingBalance = 0;
            if (from.HasValue)
            {
                var priorInvoices = context.PurchaseInvoices
                    .Where(pi => pi.SupplierOrContractorId == supplierId
                                 && pi.Payer == PurchaseInvoicePayer.Office
                                 && pi.InvoiceDate < from.Value);
                var priorPayments = context.SupplierPayments
                    .Where(sp => sp.SupplierOrContractorId == supplierId
                                 && (sp.PurchaseInvoice == null
                                     || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                                 && sp.PaymentDate < from.Value);
                if (clientId.HasValue)
                {
                    priorInvoices = priorInvoices.Where(pi => pi.ClientId == clientId.Value);
                    priorPayments = priorPayments.Where(
                        SupplierPaymentClientAttribution.ForClient(clientId.Value));
                }
                openingBalance = (priorInvoices.Sum(pi => (decimal?)pi.TotalAmount) ?? 0)
                               - (priorPayments.Sum(sp => (decimal?)sp.Amount) ?? 0);
            }

            return new SupplierStatementSnapshot
            {
                OfficeName = CompanyInfoService.CompanyName,
                LogoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                SupplierName = supplierName,
                ClientFilterName = clientName,
                FromDate = from,
                ToDate = to,
                OpeningBalance = openingBalance,
                Invoices = invoices,
                Payments = payments,
                IssuedAt = DateTime.Now,
                UserName = App.CurrentUsername
            };
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var snapshot = CaptureSnapshot();
                if (snapshot == null)
                    return;
                var document = SupplierStatementReportBuilder.Build(snapshot);
                // الشاشة تطابق اللقطة المصدَّرة حتى لا تبقى بيانات قديمة تحت فلاتر جديدة
                LoadAccountStatement();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var snapshot = CaptureSnapshot();
                if (snapshot == null)
                    return;
                var document = SupplierStatementReportBuilder.Build(snapshot);
                LoadAccountStatement();

                // الطباعة من نفس مستند النواة: PDF مؤقت يُرسل للطابعة
                // الافتراضية عبر نظام التشغيل، بلا HTML مؤقت في المتصفح.
                var tempPath = Path.Combine(Path.GetTempPath(),
                    $"كشف_حساب_المورد_{ExportService.SanitizeFileNamePart(snapshot.SupplierName)}" +
                    $"_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.pdf");
                var auditContext = ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print);
                var result = await new ExportService().GenerateAsync(
                    document, ExportFormat.Pdf, tempPath, auditContext: auditContext);
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذّر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                try
                {
                    await Task.Run(() => ShellPrintService.PrintFile(result.FilePath, 1, auditContext));
                    try { File.Delete(result.FilePath); }
                    catch { /* ملف مؤقت يتيم أفضل من إزعاج المستخدم */ }
                }
                catch (Exception printEx)
                {
                    // لا تطبيق مقترن يدعم الطباعة أو لا طابعة افتراضية:
                    // افتح الـ PDF نفسه ليطبع المستخدم منه مباشرة.
                    try
                    {
                        Process.Start(new ProcessStartInfo(result.FilePath)
                        {
                            UseShellExecute = true
                        });
                    }
                    catch { /* الرسالة التالية تشرح البديل */ }
                    MessageBox.Show(
                        $"تعذّرت الطباعة المباشرة: {printEx.Message}\n" +
                        "فُتح الكشف بصيغة PDF — اطبعه من قارئ PDF (Ctrl+P).",
                        "طباعة الكشف", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    /// <summary>لقطة بيانات كشف حساب مورد لحظة التصدير/الطباعة (بيانات صرفة قابلة للاختبار).</summary>
    public sealed class SupplierStatementSnapshot
    {
        public string OfficeName { get; set; } = string.Empty;
        public string? LogoPath { get; set; }
        public string SupplierName { get; set; } = string.Empty;

        /// <summary>اسم العميل المفلتر به، أو null يعني كل العملاء.</summary>
        public string? ClientFilterName { get; set; }

        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }

        /// <summary>الرصيد قبل الفترة (فواتير سابقة − مدفوعات سابقة، بنفس فلتر العميل).</summary>
        public decimal OpeningBalance { get; set; }

        /// <summary>كل فواتير الفترة بالفلاتر؛ الباني يفصل فواتير المكتب
        /// (المدين) عن فواتير العميل المباشرة (توثيقية خارج الرصيد).</summary>
        public List<PurchaseInvoice> Invoices { get; set; } = new();
        public List<SupplierPayment> Payments { get; set; } = new();
        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? UserName { get; set; }
    }

    /// <summary>
    /// بناء مستند كشف حساب المورد لنواة التصدير: ملخص افتتاحي/مدين/دائن/رصيد،
    /// دفتر حركات برصيد جارٍ، وقسم لكل فاتورة ببنودها كاملة مع مجموع فرعي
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

            decimal totalDebit = invoices.Sum(pi => pi.TotalAmount);
            decimal totalCredit = payments.Sum(sp => sp.Amount);
            decimal finalBalance = snapshot.OpeningBalance + totalDebit - totalCredit;
            decimal clientDirectPaidTotal = clientDirectInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.ClientDirectPaid)
                .Sum(pi => pi.TotalAmount);
            decimal clientDirectPayableTotal = clientDirectInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.ClientDirectPayable)
                .Sum(pi => pi.TotalAmount);
            decimal clientDirectDocumentaryTotal =
                clientDirectPaidTotal + clientDirectPayableTotal;
            int movementCount = invoices.Count + payments.Count;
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
                        $"المورد: {snapshot.SupplierName}",
                        $"العميل/المشروع: {snapshot.ClientFilterName ?? "كل العملاء"}",
                        $"الفترة: {periodText}",
                        $"عدد صفوف دفتر الحركات: {movementCount} " +
                        $"(فواتير مكتب: {invoices.Count}، مدفوعات: {payments.Count})",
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
                new("إجمالي المستحقات خلال الفترة (مدين — فواتير المكتب فقط)",
                    ReportValue.FromMoney(totalDebit), SummaryEmphasis.Expense),
                new("إجمالي المدفوعات خلال الفترة (دائن — مدفوعات)",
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

        private static string PeriodText(DateTime? from, DateTime? to)
        {
            if (from.HasValue && to.HasValue)
                return $"من {from.Value:dd/MM/yyyy} إلى {to.Value:dd/MM/yyyy}";
            if (from.HasValue)
                return $"من {from.Value:dd/MM/yyyy} فصاعدًا";
            if (to.HasValue)
                return $"حتى {to.Value:dd/MM/yyyy}";
            return "كل الفترات (بدون فلتر تاريخ)";
        }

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
                    new("balance", "الرصيد", ReportValueKind.Money, 18, ReportAlignment.Center)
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

        private static GroupSection BuildInvoiceGroup(PurchaseInvoice invoice)
        {
            var items = invoice.Items?.ToList() ?? new List<PurchaseInvoiceItem>();
            decimal itemsTotal = items.Sum(item => item.LineTotal);
            decimal reconciliation = invoice.TotalAmount - itemsTotal;

            var subtitleParts = new List<string>
            {
                $"تاريخ الفاتورة: {invoice.InvoiceDate:dd/MM/yyyy}",
                $"العميل/المشروع: {invoice.Client?.OwnerName ?? "غير محدد"}",
                $"إجمالي الفاتورة المعتمد: {invoice.TotalAmount:N2} ج.م"
            };
            if (invoice.Payer != PurchaseInvoicePayer.Office)
            {
                subtitleParts.Add(
                    "دفعها العميل مباشرة — " +
                    SupplierAccountStatementPage.ClientDirectStatusText(invoice.Payer) +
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

    public class AccountEntry : INotifyPropertyChanged
    {
        private decimal _debit;
        private decimal _credit;
        private decimal _balance;

        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? InvoiceNumber { get; set; }
        public string? ClientName { get; set; }

        public decimal Debit
        {
            get => _debit;
            set
            {
                if (_debit != value)
                {
                    _debit = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal Credit
        {
            get => _credit;
            set
            {
                if (_credit != value)
                {
                    _credit = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal Balance
        {
            get => _balance;
            set
            {
                if (_balance != value)
                {
                    _balance = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Type { get; set; } = string.Empty;

        /// <summary>
        /// مبلغ توثيقي لصفوف فواتير العميل المباشرة فقط — لا يدخل
        /// المدين/الدائن/الرصيد، ويظهر في البيان حتى يقرأ في الشاشة.
        /// </summary>
        public decimal DocumentaryAmount { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}