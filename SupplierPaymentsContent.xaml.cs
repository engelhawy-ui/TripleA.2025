using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleAccountingAppNew
{
    public partial class SupplierPaymentsContent : UserControl, ICompanyInfoContainer, INotifyPropertyChanged
    {
        private readonly AppDbContext _dbContext;

        private bool _isEditing = false;

        // حارس انشغال الحفظ: يُضبط عند دخول الحفظ ويُصفَّر في
        // finally، فلا تُحفظ الدفعة مرتين بضغط متكرر أثناء await
        private bool _isSaving;

        private bool _isNewEntry = false;

        private SupplierPayment? _selectedSupplierPayment;

        private decimal _totalPayments;

        private PurchaseInvoice? _selectedPurchaseInvoice;

        // سياق آخر دفعة محفوظة (بند 9): يبقى المورد وطريقة الدفع
        // والتاريخ وموظف العهدة للدفعة التالية بدل مسحها، ولا
        // يُنقل مبلغ أو فاتورة أو عميل.
        private int? _retainedSupplierId;

        private string? _retainedPaymentMethod;

        private DateTime? _retainedPaymentDate;

        private int? _retainedEmployeeId;

        private IReadOnlyList<string> _notesSuggestions = Array.Empty<string>();

        // آخر قيم اختيار طُبّقت فعلًا في النموذج (مورد/عميل/فاتورة).
        // حراسة معالجات الاختيار بها لا بخواص الدفعة نفسها: الربط
        // ثنائي الاتجاه يحدّث الخاصية قبل SelectionChanged فكانت
        // المقارنة بها تبتلع كل اختيار حقيقي ولا تُعاد تحميل
        // الفواتير المفلترة ولا يُعبَّأ المبلغ بالمتبقي.
        private readonly AppliedSelectionTracker<int> _appliedSupplierSelection = new();

        private readonly AppliedSelectionTracker<int?> _appliedCustomerSelection = new();

        private readonly AppliedSelectionTracker<int?> _appliedInvoiceSelection = new();

        // تسلسل تحميلات قائمة الفواتير: تحميل أحدث (بدء دفعة جديدة
        // بعد حفظ مثلًا) يلغي نتيجة تحميل أقدم ما زال منتظرًا حتى
        // لا تختلط قائمتان أو تتكرر الفواتير
        private int _filteredInvoicesLoadSequence;

        // أثناء إعادة بناء جدول المدفوعات بالفلاتر قد يمسح الجدول
        // تحديده إن خرجت الدفعة الجاري تعديلها من الفلتر؛ الحراسة
        // في SelectedSupplierPayment تبقيها في النموذج حينها
        private bool _applyingPaymentsFilter;

        // مهمة التحميل الجارية: معاملات Shell تنتظرها حتى
        // لا تُطبق على قوائم فارغة، والتحديث يستبدلها
        internal System.Threading.Tasks.Task? _loadTask;

        // مزامنة أساس التتبّع مع دفعة فُرضت برمجيًا (فتح قائمة،
        // بدء جديدة) حتى لا تُعامل استعادة اختيارها كتغيير جديد
        // ولا يبتلع أساس دفعة سابقة اختيارًا حقيقيًا.
        private void SyncAppliedSelections(SupplierPayment? payment)
        {
            if (payment == null)
            {
                _appliedSupplierSelection.Reset();
                _appliedCustomerSelection.Reset();
                _appliedInvoiceSelection.Reset();
                return;
            }
            _appliedSupplierSelection.Sync(payment.SupplierOrContractorId);
            _appliedCustomerSelection.Sync(payment.CustomerId);
            _appliedInvoiceSelection.Sync(payment.PurchaseInvoiceId);
        }

        /// <summary>كل المدفوعات المحملة (أساس الطباعة/التصدير وإجماليها، لا يضيّقه فلتر العرض).</summary>
        public ObservableCollection<SupplierPayment> SupplierPayments { get; set; } = new ObservableCollection<SupplierPayment>();

        /// <summary>
        /// ما يعرضه جدول المدفوعات فعلًا: SupplierPayments بعد
        /// فلاتر الصفحة (من/إلى تاريخ على تاريخ الدفع، وأقل مبلغ
        /// على مبلغ الدفعة) بنفس قيم الفلاتر التي تُصفّي قائمة
        /// الفواتير المستحقة. مجموعة عرض منفصلة حتى لا يضيّق
        /// الفلتر نطاق الطباعة/التصدير صامتًا.
        /// </summary>
        public ObservableCollection<SupplierPayment> FilteredSupplierPayments { get; set; } = new ObservableCollection<SupplierPayment>();

        public ObservableCollection<SupplierOrContractor> SuppliersList { get; set; } = new ObservableCollection<SupplierOrContractor>();

        public ObservableCollection<Client> CustomersList { get; set; } = new ObservableCollection<Client>();

        public ObservableCollection<PurchaseInvoice> PurchaseInvoicesList { get; set; } = new ObservableCollection<PurchaseInvoice>();

        public ObservableCollection<string> PaymentMethods { get; set; } = new ObservableCollection<string> { "كاش", "محفظة", "حساب بنكي", "عهدة" };

        public ObservableCollection<Employee> EmployeesList { get; set; } = new ObservableCollection<Employee>();

        public ObservableCollection<NewContract> ContractsList { get; set; } = new ObservableCollection<NewContract>();

        public ObservableCollection<SupervisionItem> SupervisionItemsList { get; set; } = new ObservableCollection<SupervisionItem>();

        public SupplierPayment? SelectedSupplierPayment
        {
            get => _selectedSupplierPayment;
            set
            {
                // إعادة دفع الربط للدفعة نفسها (استعادة تحديد
                // الجدول بعد إعادة بنائه بالفلتر مثلًا) ليست
                // اختيارًا جديدًا: لا تلغي وضع التعديل الجاري
                if (ReferenceEquals(value, _selectedSupplierPayment))
                    return;
                // مسح تحديد الجدول وحده أثناء تطبيق فلتر المدفوعات
                // لا يلغي دفعة جارٍ تعديلها/إدخالها خرجت من الفلتر:
                // تبقى في النموذج حتى حفظها أو إلغائها صراحة
                if (value == null && _applyingPaymentsFilter
                    && _selectedSupplierPayment != null
                    && (IsEditing || _isNewEntry))
                    return;
                _selectedSupplierPayment = value;
                OnPropertyChanged();
                SyncAppliedSelections(_selectedSupplierPayment);
                if (_selectedSupplierPayment != null && !_isNewEntry)
                {
                    IsEditing = false;
                    var supplier = SuppliersList.FirstOrDefault(s => s.ID == _selectedSupplierPayment.SupplierOrContractorId);
                    _selectedSupplierPayment.SupplierOrContractor = supplier;
                    var client = CustomersList.FirstOrDefault(c => c.ID == _selectedSupplierPayment.CustomerId);
                    _selectedSupplierPayment.Client = client;
                }
            }
        }

        public PurchaseInvoice? SelectedPurchaseInvoice
        {
            get => _selectedPurchaseInvoice;
            set
            {
                _selectedPurchaseInvoice = value;
                OnPropertyChanged();
                if (SelectedSupplierPayment != null && _selectedPurchaseInvoice != null)
                {
                    SelectedSupplierPayment.PurchaseInvoiceId = _selectedPurchaseInvoice.ID;
                    SelectedSupplierPayment.PurchaseInvoice = _selectedPurchaseInvoice;
                    SelectedSupplierPayment.CustomerId = _selectedPurchaseInvoice.ClientId;
                    var client = CustomersList.FirstOrDefault(c => c.ID == _selectedPurchaseInvoice.ClientId);
                    SelectedSupplierPayment.Client = client;
                }
            }
        }

        public decimal TotalPayments
        {
            get => _totalPayments;
            set
            {
                _totalPayments = value;
                OnPropertyChanged();
            }
        }

        public bool IsEditing
        {
            get => _isEditing;
            set
            {
                _isEditing = value;
                OnPropertyChanged();
            }
        }

        public SupplierPaymentsContent()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            DataContext = this;
            TextBoxAutoComplete.Attach(NotesTextBox, () => _notesSuggestions);

            // تحديث أكواد الدفعات القديمة إلى الصيغة الجديدة
            UpdateOldPaymentCodes();

            ApplyPermissionGates();
            _loadTask = LoadDataAsync();
        }

        private static void UpdateOldPaymentCodes()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    // البحث عن الدفعات التي لديها أكواد قديمة (PAY-...)
                    var oldCodePayments = context.SupplierPayments
                        .Where(sp => sp.TransactionNumber.StartsWith("PAY-"))
                        .ToList();

                    if (oldCodePayments.Any())
                    {
                        // أكبر رقم عددي بين الأكواد الجديدة (الفرز النصي ينكسر عند pay-1000)
                        int nextNumber = 1;
                        foreach (var code in context.SupplierPayments
                                     .Where(sp => sp.TransactionNumber.StartsWith("pay-"))
                                     .Select(sp => sp.TransactionNumber)
                                     .ToList())
                        {
                            if (int.TryParse(code.Substring(4), out int parsed) && parsed >= nextNumber)
                                nextNumber = parsed + 1;
                        }

                        // تحديث الأكواد القديمة
                        foreach (var payment in oldCodePayments)
                        {
                            payment.TransactionNumber = $"pay-{nextNumber:D2}";
                            nextNumber++;
                        }

                        context.SaveChanges();
                    }
                }
            }
            catch
            {
                // تجاهل الأخطاء - لا نريد منع تشغيل البرنامج
            }
        }

        private async System.Threading.Tasks.Task LoadDataAsync()
        {
            try
            {
                await _dbContext.SuppliersOrContractors.LoadAsync();
                await _dbContext.Clients.LoadAsync();
                await _dbContext.Employees.LoadAsync();
                await _dbContext.SupplierPayments
                    .Include(sp => sp.Employee)
                    .Include(sp => sp.SupplierOrContractor)
                    .Include(sp => sp.Client)
                    .Include(sp => sp.PurchaseInvoice)
                    .ThenInclude(pi => pi!.Client)
                    .LoadAsync();

                SuppliersList.Clear();
                foreach (var item in _dbContext.SuppliersOrContractors.Local.OrderBy(s => s.Name)) SuppliersList.Add(item);

                CustomersList.Clear();
                foreach (var item in _dbContext.Clients.Local.OrderBy(c => c.OwnerName)) CustomersList.Add(item);

                // تحميل الفواتير المفلترة
                LoadFilteredPurchaseInvoices();

                EmployeesList.Clear();
                foreach (var item in _dbContext.Employees.Local.Where(e => e.IsCurrentEmployee).OrderBy(e => e.Name)) EmployeesList.Add(item); // النشطون فقط لعهدة جديدة

                SupplierPayments.Clear();
                foreach (var item in _dbContext.SupplierPayments.Local) SupplierPayments.Add(item);

                CalculateTotalPayments();
                ApplyPaymentsFilter();
                RefreshNotesSuggestions();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحميل مدفوعات الموردين", ex.InnerException ?? ex);
            }
        }

        private void CalculateTotalPayments()
        {
            // إجمالي كل المدفوعات كما كان؛ مجموع المعروض بالفلتر
            // وحده في سطر ملخص الفلاتر (ApplyPaymentsFilter)
            TotalPayments = SupplierPayments.Sum(sp => sp.Amount);
        }

        /// <summary>
        /// فلاتر الصفحة الحالية كما يقرؤها جدول المدفوعات: نفس
        /// خانات قائمة الفواتير المستحقة وقراءة أقل مبلغ نفسها
        /// (غير الصالح = بلا فلتر مبلغ، كما في استعلام الفواتير؛
        /// والطباعة/التصدير وحدهما يرفضان القيمة غير الصالحة
        /// صراحة قبل الإخراج).
        /// </summary>
        private SupplierPaymentFilter CurrentPaymentsFilter()
            => new(
                FromDateFilter.SelectedDate,
                ToDateFilter.SelectedDate,
                decimal.TryParse(MinAmountFilter.Text, out var minAmount)
                    ? minAmount
                    : (decimal?)null);

        /// <summary>
        /// إعادة بناء جدول المدفوعات المعروض من القائمة الكاملة
        /// بفلاتر الصفحة الحالية (تاريخ الدفع ومبلغ الدفعة)،
        /// وتحديث سطر ملخصه (المعروض من الكل ومجموعه). لا تمس
        /// SupplierPayments الكاملة ولا قائمة الفواتير المستحقة
        /// ولا اختيار المورد/العميل في النموذج.
        /// </summary>
        private void ApplyPaymentsFilter()
        {
            if (FromDateFilter == null || ToDateFilter == null
                || MinAmountFilter == null || PaymentsFilterSummaryText == null)
                return;

            var selectedBefore = SelectedSupplierPayment;
            var filtered = CurrentPaymentsFilter().Apply(SupplierPayments);
            _applyingPaymentsFilter = true;
            try
            {
                FilteredSupplierPayments.Clear();
                foreach (var payment in filtered)
                    FilteredSupplierPayments.Add(payment);
            }
            finally
            {
                _applyingPaymentsFilter = false;
            }

            // الدفعة المحددة إن بقيت داخل الفلتر تُستعاد في
            // النموذج والجدول (إعادة البناء مسحت تحديد الجدول)،
            // وإن خرجت منه وهي جارية التعديل/الإدخال تبقى في
            // النموذج مع إعلان ذلك، وإن خرجت بلا تعديل جارٍ
            // يبقى تحديدها ممسوحًا كما يقتضي الفلتر
            bool selectedOutsideFilter = selectedBefore != null
                && !FilteredSupplierPayments.Contains(selectedBefore);
            if (selectedBefore != null && !selectedOutsideFilter)
            {
                if (SelectedSupplierPayment != selectedBefore)
                    SelectedSupplierPayment = selectedBefore;
                if (SupplierPaymentsDataGrid.SelectedItem != selectedBefore)
                    SupplierPaymentsDataGrid.SelectedItem = selectedBefore;
            }

            PaymentsFilterSummaryText.Text =
                $"المعروض في جدول المدفوعات: {FilteredSupplierPayments.Count} " +
                $"من {SupplierPayments.Count} دفعة — مجموعها " +
                $"{FilteredSupplierPayments.Sum(sp => sp.Amount):N2} ج.م" +
                (selectedOutsideFilter && (IsEditing || _isNewEntry)
                    ? " — الدفعة الحالية في النموذج خارج الفلتر وتبقى حتى حفظها أو إلغائها"
                    : string.Empty);
        }
    }
}
