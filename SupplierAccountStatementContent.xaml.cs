using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class SupplierAccountStatementContent : UserControl, INotifyPropertyChanged
    {
        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            RequestRoute("home");
        }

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

        // اختيار «كل العملاء» نسخة واحدة ثابتة أول القائمة دائمًا
        private readonly Client _allClientsOption = new() { ID = 0, OwnerName = "كل العملاء" };

        // كتم إعادة تحميل الكشف أثناء إعادة بناء قائمة العملاء
        // برمجيًا (تبديل مورد/حفظ دفعة) حتى لا يتكرر التحميل
        private bool _suppressClientFilterReload;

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
                // بحث الكتابة الموحد (بند 12) يعلّق الرابط أثناء البحث
                // فلا يصل null منه؛ ويبقى تجاهل null هنا حماية إضافية:
                // لا يوجد اختيار «بلا مورد» مشروع، فلا يختفي الكشف
                // المطبق بأي تصفير عابر.
                if (value == null && _selectedSupplier != null)
                    return;
                _selectedSupplier = value;
                OnPropertyChanged();
                if (value != null)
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
                // كما في المورد: null العابر لا يلغي الفلتر المطبق؛
                // «كل العملاء» (ID=0) هو اختيار الإلغاء المشروع.
                if (value == null && _selectedClientFilter != null)
                    return;
                _selectedClientFilter = value;
                OnPropertyChanged();
                if (!_suppressClientFilterReload)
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

        public SupplierAccountStatementContent()
        {
            InitializeComponent();
            _context = new AppDbContext();
            DataContext = this;
            LoadSuppliers();
            LoadClients();
            ApplyPermissionGates();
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
            // قبل اختيار مورد لا عملاء في القائمة إلا «كل العملاء»؛
            // باختيار المورد تُبنى من عملائه هو فقط (أدناه)
            RefreshClientFilterOptions();
        }

        /// <summary>
        /// إعادة بناء قائمة عملاء الفلتر من عملاء فواتير المورد
        /// المختار ودفعاته المتميزين فقط، بقاعدة إسناد الكشف نفسها
        /// (عميل الفاتورة المرتبطة، وإلا عميل الدفعة المسجل) فيدخل
        /// عميل دفعة مقدمة بلا فاتورة، وبلا تقييد بفترة التاريخ
        /// المختارة للكشف. «كل العملاء» أول عنصر دائمًا، والعميل
        /// المختار يبقى إن ظل من عملاء المورد الجديد وإلا رجع
        /// الاختيار إلى «كل العملاء». تُستدعى مع كل تحميل كشف
        /// (تبديل مورد، تطبيق فلتر، حفظ دفعة من صفحة المدفوعات)
        /// فلا تبقى القائمة على مورد سابق أو بيانات قديمة.
        /// </summary>
        private void RefreshClientFilterOptions()
        {
            int? previousClientId = _selectedClientFilter?.ID;
            _allClients = _context.Clients.AsNoTracking()
                .OrderBy(c => c.OwnerName).ToList();

            IReadOnlyList<int> supplierClientIds = Array.Empty<int>();
            if (SelectedSupplier is { ID: not 0 })
            {
                int supplierId = SelectedSupplier.ID;
                var invoiceClientIds = _context.PurchaseInvoices.AsNoTracking()
                    .Where(pi => pi.SupplierOrContractorId == supplierId)
                    .Select(pi => pi.ClientId)
                    .ToList();
                var paymentClientIds = _context.SupplierPayments.AsNoTracking()
                    .Where(sp => sp.SupplierOrContractorId == supplierId)
                    .Select(SupplierPaymentClientAttribution.EffectiveClientIdSelector)
                    .ToList();
                supplierClientIds =
                    SupplierPaymentClientAttribution.DistinctStatementClientIds(
                        invoiceClientIds, paymentClientIds);
            }

            var clientsById = _allClients.ToDictionary(c => c.ID);
            var supplierClients = supplierClientIds
                .Where(clientsById.ContainsKey)
                .Select(id => clientsById[id])
                .OrderBy(c => c.OwnerName)
                .ToList();

            ClientsList.Clear();
            ClientsList.Add(_allClientsOption);
            foreach (var client in supplierClients)
                ClientsList.Add(client);

            int preservedId =
                SupplierPaymentClientAttribution.PreservedClientFilterId(
                    previousClientId,
                    supplierClients.Select(c => c.ID).ToList());
            var preserved = ClientsList.FirstOrDefault(c => c.ID == preservedId)
                            ?? _allClientsOption;

            _suppressClientFilterReload = true;
            try
            {
                SelectedClientFilter = preserved;
                ClientFilterComboBox.SelectedItem = preserved;
                // الاسم ظاهر في الخانة دائمًا، لا خانة فارغة فوق فلتر مطبق
                ClientFilterComboBox.Text = preserved.OwnerName;
            }
            finally
            {
                _suppressClientFilterReload = false;
            }
        }

        // بحث المورد/العميل بالكتابة: سلوك SearchableComboBox الموحد
        // (بند 12) بتطبيع عربي، بلا تصفير للاختيار المطبق أثناء البحث،
        // واستعادة الاسم عند مغادرة الخانة — كان منطقًا محليًا هنا.

        /// <summary>
        /// حركات فواتير مستخلصات المقاول في دفتر المورد
        /// وافتتاحيها قبل الفترة، بتعريف
        /// FinancialSummaryService.CertificateLedgerMovements
        /// نفسه (دافع المكتب فقط، إجمالي قبل الاحتجاز ناقص
        /// خصومات المعتمد) وبفلاتر الكشف نفسها: تاريخ الإصدار
        /// للفترة، وعميل مشروع المستخلص لفلتر العميل.
        /// </summary>
        private static (
            IReadOnlyList<FinancialSummaryService
                .SupplierCertificateLedgerMovement> Movements,
            decimal OpeningNet)
            LoadCertificateLedger(
                AppDbContext context, int supplierId,
                DateTime? fromDate, DateTime? toDate,
                int? clientId)
        {
            var certInvoices = context
                .ContractorCertificateInvoices.AsNoTracking()
                .Where(i => i.SupplierOrContractorId == supplierId)
                .ToList();
            if (certInvoices.Count == 0)
                return (Array.Empty<FinancialSummaryService
                    .SupplierCertificateLedgerMovement>(), 0m);
            var projectIds = certInvoices
                .Select(i => i.ProjectId).Distinct().ToList();
            var projects = context.SiteProjects.AsNoTracking()
                .Include(pr => pr.Client)
                .Where(pr => projectIds.Contains(pr.Id))
                .ToList();
            if (clientId.HasValue)
            {
                var allowedProjects = projects
                    .Where(pr => pr.ClientId == clientId.Value)
                    .Select(pr => pr.Id).ToHashSet();
                certInvoices = certInvoices
                    .Where(i => allowedProjects.Contains(i.ProjectId))
                    .ToList();
            }
            var clientNameByProjectId = projects.ToDictionary(
                pr => pr.Id,
                pr => pr.Client?.OwnerName ?? "غير محدد");
            var certificateIds = certInvoices
                .Select(i => i.CertificateId).Distinct().ToList();
            var certificates = context.ProgressCertificates
                .AsNoTracking()
                .Where(c => certificateIds.Contains(c.Id))
                .ToList();

            // الدفتر كاملًا ثم التقسيم بتاريخ الحركة نفسه:
            // تقسيم الفواتير بتاريخ إصدارها والمستخلصات
            // بتاريخ قياسها منفصلين كان يُسقط خصومات مستخلص
            // اختلف تاريخا قياسه وإصداره عن حد الفترة،
            // ويُسقط عكس خصومات إشعار دائن في فترة لاحقة
            // لقياس أصله — فلا يطابق الافتتاحي ما أظهره
            // كشف الفترة السابقة.
            bool InPeriod(DateTime date) =>
                (!fromDate.HasValue || date >= fromDate.Value)
                && (!toDate.HasValue
                    || date < toDate.Value.Date.AddDays(1));
            var allMovements = FinancialSummaryService
                .CertificateLedgerMovements(
                    certInvoices, certificates,
                    clientNameByProjectId);
            var movements = allMovements
                .Where(m => InPeriod(m.Date)).ToList();
            decimal openingNet = fromDate.HasValue
                ? allMovements
                    .Where(m => m.Date < fromDate.Value)
                    .Sum(m => m.Debit - m.Credit)
                : 0m;
            return (movements, openingNet);
        }
    }
}
