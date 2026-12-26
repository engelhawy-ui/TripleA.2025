using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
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

        private async void LoadFilteredPurchaseInvoices()
        {
            int loadSequence = ++_filteredInvoicesLoadSequence;
            try
            {
                PurchaseInvoicesList.Clear();

                var supplierId = SelectedSupplierPayment?.SupplierOrContractorId;
                var clientId = SelectedSupplierPayment?.CustomerId;
                var fromDate = FromDateFilter.SelectedDate;
                var toDate = ToDateFilter.SelectedDate;
                var minAmount = decimal.TryParse(MinAmountFilter.Text, out var parsedMinAmount) ? parsedMinAmount : (decimal?)null;

                decimal totalOutstanding = 0;
                int invoiceCount = 0;

                // جلب جميع المدفوعات المربوطة بالفواتير
                var invoicePayments = await _dbContext.SupplierPayments
                    .Where(sp => sp.PurchaseInvoiceId.HasValue)
                    .GroupBy(sp => sp.PurchaseInvoiceId!.Value)
                    .Select(g => new { InvoiceId = g.Key, TotalPaid = g.Sum(sp => sp.Amount) })
                    .ToListAsync();
                if (loadSequence != _filteredInvoicesLoadSequence)
                    return;

                var paidAmounts = invoicePayments.ToDictionary(x => x.InvoiceId, x => x.TotalPaid);

                // فواتير دفع العميل المباشر لا تظهر هنا أصلًا: ليست مديونية
                // مورد على المكتب، وسداد العميل يُسجل بتغيير حالة الفاتورة
                // من صفحة المشتريات لا بدفعة خزينة مكتبية.
                IQueryable<PurchaseInvoice> query = _dbContext.PurchaseInvoices
                    .Include(pi => pi.SupplierOrContractor)
                    .Include(pi => pi.Client)
                    .Where(pi => pi.Payer == PurchaseInvoicePayer.Office);

                // فلاتر المورد والعميل مستقلة: كل فلتر يعمل وحده
                // أو مع الآخر (كان فلتر العميل لا يعمل إلا مع مورد).
                if (supplierId.HasValue)
                    query = query.Where(pi =>
                        pi.SupplierOrContractorId == supplierId.Value);
                if (clientId.HasValue)
                    query = query.Where(pi => pi.ClientId == clientId.Value);

                // تطبيق فلاتر التاريخ
                if (fromDate.HasValue)
                {
                    query = query.Where(pi => pi.InvoiceDate >= fromDate.Value);
                }

                if (toDate.HasValue)
                {
                    query = query.Where(pi => pi.InvoiceDate <= toDate.Value);
                }

                // تطبيق فلتر المبلغ الأدنى
                if (minAmount.HasValue)
                {
                    query = query.Where(pi => pi.TotalAmount >= minAmount.Value);
                }

                var filteredInvoices = await query.OrderBy(pi => pi.InvoiceDate).ToListAsync();
                if (loadSequence != _filteredInvoicesLoadSequence)
                    return;

                foreach (var invoice in filteredInvoices)
                {
                    // حساب المبلغ المتبقي
                    var totalPaid = paidAmounts.ContainsKey(invoice.ID) ? paidAmounts[invoice.ID] : 0;
                    var remainingBalance = invoice.TotalAmount - totalPaid;

                    // تعيين المبلغ المتبقي
                    invoice.RemainingAmount = remainingBalance;

                    // تحديد ما إذا كانت الفاتورة متأخرة (أكثر من 30 يوم)
                    var daysSinceInvoice = (DateTime.Now - invoice.InvoiceDate).Days;
                    invoice.IsDelayed = daysSinceInvoice > 30;

                    // قائمة الاختيار للمفتوحة فقط (متبقٍ موجب)
                    if (remainingBalance > 0)
                    {
                        PurchaseInvoicesList.Add(invoice);
                        invoiceCount++;
                    }
                }

                // دفعات «على الحساب» (بلا فاتورة مرتبطة) في نطاق
                // الفلاتر نفسه: تخصم من المستحق الفعلي كما في
                // كشف المورد، وتجاهلها كان يضخّم الترويسة بمبالغ
                // مسددة فعلًا. الفلترة هنا دفعًا إلى SQL، والحساب
                // نفسه في FinancialSummaryService يعيد التحقق.
                var onAccountQuery = _dbContext.SupplierPayments
                    .AsNoTracking()
                    .Where(sp => !sp.PurchaseInvoiceId.HasValue);
                if (supplierId.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.SupplierOrContractorId == supplierId.Value);
                if (clientId.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.CustomerId == clientId.Value);
                if (fromDate.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.PaymentDate >= fromDate.Value);
                if (toDate.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.PaymentDate <= toDate.Value);
                var onAccountPayments = await onAccountQuery.ToListAsync();
                if (loadSequence != _filteredInvoicesLoadSequence)
                    return;

                // المستحق الفعلي بتعريف كشف المورد موقّعًا لكل
                // الفواتير المفلترة ناقص دفعات على الحساب أعلاه:
                // بواقي سالبة (مدفوع زيادة) تخصم منه، لا جمع
                // للبواقي الموجبة فقط فيضخّم المستحق.
                totalOutstanding =
                    FinancialSummaryService.SupplierFilteredOutstandingTotal(
                        filteredInvoices, paidAmounts, onAccountPayments,
                        supplierId, clientId, fromDate, toDate);
                TotalOutstandingText.Text = $"{totalOutstanding:N2} ج.م";
                InvoiceCountText.Text =
                    $"({invoiceCount} فاتورة مفتوحة من {filteredInvoices.Count} بالفلتر)";
            }
            catch (Exception ex)
            {
                if (loadSequence == _filteredInvoicesLoadSequence)
                    ArabicError.Show(Window.GetWindow(this), "تحميل فواتير المورد", ex.InnerException ?? ex);
            }
        }

        // اقتراحات الملاحظات من أحدث 2000 دفعة كقيم فقط، مرتبة
        // بالتكرار ثم الأحدث؛ فشلها لا يعطل الصفحة.
        private void RefreshNotesSuggestions()
        {
            try
            {
                var previous = _dbContext.SupplierPayments.AsNoTracking()
                    .OrderByDescending(sp => sp.PaymentDate)
                    .ThenByDescending(sp => sp.ID)
                    .Take(2000)
                    .Select(sp => new { sp.Notes, sp.PaymentDate })
                    .ToList();
                _notesSuggestions = FasterEntryLogic.RankSuggestions(
                    previous.Select(sp => new FasterEntryLogic.SuggestionSource(
                        sp.Notes, sp.PaymentDate)));
            }
            catch
            {
                _notesSuggestions = Array.Empty<string>();
            }
        }

        private string GenerateTransactionNumber()
        {
            try
            {
                // أكبر رقم عددي بين أكواد pay- (الفرز النصي ينكسر عند pay-1000
                // لأن "pay-999" أكبر نصيًا من "pay-1000" فيتكرر الكود)
                int maxNumber = 0;
                foreach (var code in _dbContext.SupplierPayments
                             .Where(sp => sp.TransactionNumber.StartsWith("pay-"))
                             .Select(sp => sp.TransactionNumber)
                             .ToList())
                {
                    if (int.TryParse(code.Substring(4), out int parsed) && parsed > maxNumber)
                        maxNumber = parsed;
                }

                return $"pay-{(maxNumber + 1):D2}";
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "pay-01";
            }
        }

        private async void SavePayment_Click(object sender, RoutedEventArgs e)
            => await SavePaymentCoreAsync(saveAndAddAnother: false);

        private async void SaveAndAddAnotherButton_Click(object sender, RoutedEventArgs e)
            => await SavePaymentCoreAsync(saveAndAddAnother: true);

        // مسار حفظ دفعة المورد الأصلي الوحيد: الحفظ العادي و«حفظ
        // وإضافة أخرى» يمران هنا بمرآة الخزينة ومزامنة حالة
        // الفاتورة والصلاحيات نفسها.
        private async Task SavePaymentCoreAsync(bool saveAndAddAnother)
        {
            if (_isSaving)
                return;
            _isSaving = true;
            SavePaymentButton.SetCurrentValue(IsEnabledProperty, false);
            SaveAndAddAnotherButton.SetCurrentValue(IsEnabledProperty, false);
            CancelEditButton.SetCurrentValue(IsEnabledProperty, false);
            try
            {
                await SavePaymentCoreInnerAsync(saveAndAddAnother);
            }
            finally
            {
                _isSaving = false;
                // SetCurrentValue يحفظ ربط IsEnabled بـ IsEditing:
                // بعد نجاح الحفظ IsEditing=false فتبقى معطلة، وبعد
                // رفض تحقق تبقى مفعّلة للتصحيح وإعادة الحفظ
                SavePaymentButton.SetCurrentValue(IsEnabledProperty, IsEditing);
                SaveAndAddAnotherButton.SetCurrentValue(IsEnabledProperty, IsEditing);
                CancelEditButton.SetCurrentValue(IsEnabledProperty, IsEditing);
            }
        }

        private async Task SavePaymentCoreInnerAsync(bool saveAndAddAnother)
        {
            if (!IsEditing)
            {
                MessageBox.Show("يجب تفعيل وضع التعديل لحفظ التغييرات.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SelectedSupplierPayment == null)
            {
                MessageBox.Show("الرجاء اختيار أو إضافة دفعة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // مسح خانة مربوطة لا يصفّر القيمة في النموذج (المبلغ
            // decimal والتاريخ DateTime غير قابلين للفراغ) فيبقى
            // الرقم/التاريخ القديم: افحص نص الخانة وSelectedDate
            // الفعليين قبل أي حفظ حتى لا تُحفظ قيمة سابقة صامتة
            if (string.IsNullOrWhiteSpace(AmountTextBox.Text)
                || Validation.GetHasError(AmountTextBox))
            {
                MessageBox.Show("خانة المبلغ فارغة أو غير صحيحة؛ أدخل مبلغ الدفعة قبل الحفظ حتى لا تُحفظ بمبلغ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                AmountTextBox.Focus();
                return;
            }
            if (PaymentDatePicker.SelectedDate == null
                || Validation.GetHasError(PaymentDatePicker))
            {
                MessageBox.Show("خانة تاريخ الدفع فارغة أو غير صحيحة؛ أدخل تاريخ الدفع قبل الحفظ حتى لا تُحفظ بتاريخ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                PaymentDatePicker.Focus();
                return;
            }

            if (!PermissionService.RequireOrWarn(
                    _isNewEntry ? AppPermission.Create : AppPermission.Edit, Window.GetWindow(this)))
                return;

            if (SelectedSupplierPayment.SupplierOrContractorId <= 0)
            {
                MessageBox.Show("الرجاء اختيار المورد.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrEmpty(SelectedSupplierPayment.TransactionNumber))
            {
                SelectedSupplierPayment.TransactionNumber = GenerateTransactionNumber();
            }

            if (SelectedSupplierPayment.Amount <= 0)
            {
                MessageBox.Show("الرجاء إدخال مبلغ صحيح (أكبر من صفر).", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (SelectedSupplierPayment.PaymentDate == default)
            {
                MessageBox.Show("الرجاء إدخال تاريخ الدفع.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrEmpty(SelectedSupplierPayment.PaymentMethod))
            {
                MessageBox.Show("الرجاء اختيار طريقة دفع.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (SelectedSupplierPayment.PaymentMethod == "عهدة" && SelectedSupplierPayment.EmployeeId == null)
            {
                MessageBox.Show("الرجاء اختيار الموظف في حالة الدفع بنظام العهدة.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ قبل ربط العميل/الفاتورة وتأكيد تجاوز
            // المتبقي فلا أثر عند الرفض.
            if (SelectedSupplierPayment.PaymentDate.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
            {
                return;
            }

            // دفعة غير عهدة لا تحمل موظفًا: اختيار سابق من طريقة
            // عهدة لا يلتصق بدفعة كاش/محفظة/بنك عند الحفظ
            if (SelectedSupplierPayment.PaymentMethod != "عهدة")
            {
                SelectedSupplierPayment.EmployeeId = null;
                SelectedSupplierPayment.Employee = null;
            }

            if (SelectedSupplierPayment.CustomerId.HasValue)
            {
                var client = await _dbContext.Clients.FindAsync(SelectedSupplierPayment.CustomerId.Value);
                SelectedSupplierPayment.Client = client;
                if (client == null)
                {
                    MessageBox.Show("لم يتم العثور على العميل المحدد، سيتم الحفظ بدون عميل.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    SelectedSupplierPayment.CustomerId = null;
                }
            }
            else
            {
                SelectedSupplierPayment.Client = null;
            }

            // تحذير عند تجاوز المتبقي على الفاتورة المرتبطة (قد يكون مقصودًا كدفعة مقدمة)
            bool correctedPaymentClient = false;
            if (SelectedSupplierPayment.PurchaseInvoiceId.HasValue)
            {
                var linkedInvoice = await _dbContext.PurchaseInvoices
                    .AsNoTracking()
                    .FirstOrDefaultAsync(pi => pi.ID == SelectedSupplierPayment.PurchaseInvoiceId.Value);
                if (linkedInvoice != null)
                {
                    // فاتورة مورد آخر لا تُربط بدفعة هذا المورد مهما
                    // وصلت إليها (قائمة قديمة/بيانات سابقة): الربط
                    // الخاطئ يجعل الدفعة دائنة في كشف مورد ومدينة
                    // فاتورة مورد آخر فلا يستقيم كشف أيٍّ منهما.
                    if (linkedInvoice.SupplierOrContractorId
                        != SelectedSupplierPayment.SupplierOrContractorId)
                    {
                        MessageBox.Show(
                            $"الفاتورة {linkedInvoice.InvoiceNumber} تابعة لمورد آخر غير مورد الدفعة المختار، لذلك لا يمكن ربط هذه الدفعة بها ولا حفظها عليها.\n" +
                            "اختر فاتورة من فواتير المورد المختار، أو غيّر مورد الدفعة ليوافق مورد الفاتورة، ثم احفظ.",
                            "فاتورة مورد آخر", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    if (linkedInvoice.Payer != PurchaseInvoicePayer.Office)
                    {
                        MessageBox.Show(
                            $"الفاتورة {linkedInvoice.InvoiceNumber} مسجلة على أن العميل يدفع للمورد مباشرة، لذلك لا يمكن تسجيل دفعة مكتب عليها من صفحة دفعات الموردين.\n" +
                            "عند سداد العميل للمورد غيّر حالة الفاتورة من صفحة المشتريات إلى «العميل دفع للمورد مباشرة»؛ لا تُنشأ هنا حركة خزينة ولا مديونية مورد على المكتب.",
                            "فاتورة دفع عميل مباشر", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    // عميل الدفعة المرتبطة بفاتورة هو عميل الفاتورة نفسه؛
                    // اختلافه يجعل الدفعة تظهر دائنة في كشفَي عميلين
                    if (linkedInvoice.ClientId.HasValue &&
                        SelectedSupplierPayment.CustomerId != linkedInvoice.ClientId)
                    {
                        SelectedSupplierPayment.CustomerId = linkedInvoice.ClientId;
                        SelectedSupplierPayment.Client = CustomersList
                            .FirstOrDefault(c => c.ID == linkedInvoice.ClientId.Value);
                        correctedPaymentClient = true;
                    }
                    decimal paidByOthers = await _dbContext.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == linkedInvoice.ID &&
                                     sp.ID != SelectedSupplierPayment.ID)
                        .SumAsync(sp => (decimal?)sp.Amount) ?? 0m;
                    decimal remaining = linkedInvoice.TotalAmount - paidByOthers;
                    if (SelectedSupplierPayment.Amount > remaining &&
                        !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المبلغ المدخل ({SelectedSupplierPayment.Amount:N2}) أكبر من المتبقي على الفاتورة {linkedInvoice.InvoiceNumber} ({remaining:N2} ج.م).\n" + "هل تريد الحفظ رغم ذلك (كدفعة مقدمة للمورد مثلاً)؟", "تجاوز متبقي الفاتورة"))
                    {
                        return;
                    }
                }
            }

            SelectedSupplierPayment.SupplierOrContractor = await _dbContext.SuppliersOrContractors.FindAsync(SelectedSupplierPayment.SupplierOrContractorId);

            IDbContextTransaction? transactionScope = null;
            try
            {
                transactionScope = await _dbContext.Database.BeginTransactionAsync();

                int? oldInvoiceId = null;
                if (!_isNewEntry)
                {
                    var existingPayment = await _dbContext.SupplierPayments.AsNoTracking().FirstOrDefaultAsync(sp => sp.ID == SelectedSupplierPayment.ID);
                    if (existingPayment != null)
                    {
                        oldInvoiceId = existingPayment.PurchaseInvoiceId;
                    }
                }

                if (_isNewEntry)
                {
                    _dbContext.SupplierPayments.Add(SelectedSupplierPayment);
                }
                else
                {
                    _dbContext.SupplierPayments.Update(SelectedSupplierPayment);
                }

                await _dbContext.SaveChangesAsync();

                string fromAccountName = SelectedSupplierPayment.PaymentMethod == "عهدة"
                    ? $"عهدة {(SelectedSupplierPayment.Employee?.Name ?? "غير محدد")}"
                    : SelectedSupplierPayment.PaymentMethod ?? "غير محدد";

                var treasuryAccount = await _dbContext.TreasuryAccounts.FirstOrDefaultAsync(ta => ta.AccountName == fromAccountName);
                if (treasuryAccount == null)
                {
                    treasuryAccount = new TreasuryAccount { AccountName = fromAccountName };
                    _dbContext.TreasuryAccounts.Add(treasuryAccount);
                }

                // مرآة الخزينة: تحديث في مكانها بدل الحذف وإعادة الإنشاء
                // (حتى لا يتغير معرفها/SyncId مع كل تعديل وتضطرب المزامنة)
                var existingTreasuryTransactions = await _dbContext.TreasuryTransactions
                    .Where(t => t.RelatedAccountId == SelectedSupplierPayment.ID && t.Type == TransactionType.PaySupplier)
                    .OrderBy(t => t.Id)
                    .ToListAsync();

                var supplierName = SelectedSupplierPayment.SupplierOrContractor?.Name ?? "غير محدد";
                var treasuryTransaction = existingTreasuryTransactions.FirstOrDefault();
                if (treasuryTransaction == null)
                {
                    treasuryTransaction = new TreasuryTransaction { Type = TransactionType.PaySupplier };
                    _dbContext.TreasuryTransactions.Add(treasuryTransaction);
                }
                treasuryTransaction.Date = SelectedSupplierPayment.PaymentDate;
                treasuryTransaction.Amount = SelectedSupplierPayment.Amount;
                treasuryTransaction.Description = $"دفع للمورد {supplierName}";
                treasuryTransaction.FromAccount = fromAccountName;
                treasuryTransaction.ToAccount = supplierName;
                treasuryTransaction.RelatedAccountId = SelectedSupplierPayment.ID;
                treasuryTransaction.EmployeeId =
                    SelectedSupplierPayment.PaymentMethod == "عهدة" ? SelectedSupplierPayment.EmployeeId : null;

                foreach (var duplicate in existingTreasuryTransactions.Skip(1))
                    _dbContext.TreasuryTransactions.Remove(duplicate);

                await _dbContext.SaveChangesAsync();

                // مزامنة حالة سداد الفاتورة (الحالية والسابقة إن تغيّرت)
                await UpdateInvoicePaymentStatusAsync(SelectedSupplierPayment.PurchaseInvoiceId);
                if (oldInvoiceId.HasValue && oldInvoiceId != SelectedSupplierPayment.PurchaseInvoiceId)
                    await UpdateInvoicePaymentStatusAsync(oldInvoiceId);
                await _dbContext.SaveChangesAsync();

                await transactionScope.CommitAsync();

                int savedPaymentId = SelectedSupplierPayment.ID;
                bool wasNewPayment = _isNewEntry;
                decimal savedAmount = SelectedSupplierPayment.Amount;
                string savedSupplierName =
                    SelectedSupplierPayment.SupplierOrContractor?.Name ?? "المورد";
                // إبقاء سياق الدفعة التالية قبل مسح النموذج
                _retainedSupplierId = SelectedSupplierPayment.SupplierOrContractorId;
                _retainedPaymentMethod = SelectedSupplierPayment.PaymentMethod;
                _retainedPaymentDate = SelectedSupplierPayment.PaymentDate;
                _retainedEmployeeId = SelectedSupplierPayment.EmployeeId;
                ClearFields();
                _isNewEntry = false;
                IsEditing = false;
                await ReloadSupplierPayments();
                RefreshNotesSuggestions();

                if (saveAndAddAnother)
                    StartNewPayment();

                bool offerReceipt = FasterEntryLogic.ShouldOfferReceiptPrint(
                    PermissionService.CurrentRole, wasNewPayment,
                    receiptEligible: true);
                ToastNotificationWindow.ShowSuccess(
                    "تم حفظ الدفعة",
                    $"حُفظت دفعة {savedSupplierName} — {savedAmount:N2} ج.م"
                    + (correctedPaymentClient
                        ? " صُحّح عميل الدفعة ليطابق عميل الفاتورة المرتبطة."
                        : string.Empty)
                    + (saveAndAddAnother
                        ? " — جاهز لدفعة أخرى بنفس المورد وطريقة الدفع والتاريخ."
                        : string.Empty),
                    offerReceipt ? "طباعة إيصال" : null,
                    offerReceipt
                        ? () => { _ = PrintReceiptForPaymentAsync(savedPaymentId); }
                        : null);

                if (saveAndAddAnother)
                {
                    AmountTextBox.Focus();
                    AmountTextBox.SelectAll();
                }

                // إشعار صفحة كشف الحساب بإعادة التحميل
                if (Application.Current.Windows.OfType<SupplierAccountStatementPage>().Any())
                {
                    var statementPage = Application.Current.Windows.OfType<SupplierAccountStatementPage>().First();
                    statementPage.LoadAccountStatement();
                }
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                App.LogException(ex, "SupplierPayments.Save");
                ArabicError.Show(Window.GetWindow(this), "حفظ دفعة المورد", ex.InnerException ?? ex);
            }
        }

        // اشتقاق حالة سداد الفاتورة من دفعاتها الفعلية ومزامنتها مع
        // PurchaseInvoice.IsPaid ومعاملة تكلفة المشتريات المرتبطة،
        // حتى لا تبقى فواتير مسددة ظاهرة كغير مدفوعة (160 فاتورة حاليًا).
        private async Task UpdateInvoicePaymentStatusAsync(int? invoiceId)
        {
            if (!invoiceId.HasValue)
                return;

            var invoice = await _dbContext.PurchaseInvoices
                .FirstOrDefaultAsync(pi => pi.ID == invoiceId.Value);
            if (invoice == null)
                return;

            if (invoice.Payer != PurchaseInvoicePayer.Office)
            {
                // سداد الدفع المباشر يشتق من حالة الدافع، لا من دفعات مكتب
                // لا يجوز أن توجد؛ حذف دفعة خاطئة قديمة لا يقلب فاتورة
                // دفعها العميل إلى غير مسددة.
                invoice.IsPaid = invoice.Payer == PurchaseInvoicePayer.ClientDirectPaid;
                return;
            }

            decimal totalPaid = await _dbContext.SupplierPayments
                .Where(sp => sp.PurchaseInvoiceId == invoice.ID)
                .SumAsync(sp => (decimal?)sp.Amount) ?? 0m;

            invoice.IsPaid = invoice.TotalAmount > 0 && totalPaid >= invoice.TotalAmount;

            var costTransactions = await _dbContext.Transactions
                .Where(t => t.PurchaseInvoiceId == invoice.ID &&
                            t.Type == TransactionType.CostOfPurchase)
                .ToListAsync();
            foreach (var costTransaction in costTransactions)
                costTransaction.PaymentStatus = invoice.IsPaid ? "Paid" : "Unpaid";
        }

        private void AddNewPaymentButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            StartNewPayment();
        }

        // بدء دفعة جديدة بسياق آخر دفعة محفوظة إن وُجد (المورد
        // وطريقة الدفع والتاريخ وموظف العهدة)، وإلا بالافتراضيات
        // الأولى كما كان. المبلغ والفاتورة والعميل والملاحظات
        // تبدأ فارغة دائمًا.
        private void StartNewPayment()
        {
            ClearFields();
            _isNewEntry = true;
            int supplierId = _retainedSupplierId.HasValue
                && SuppliersList.Any(su => su.ID == _retainedSupplierId.Value)
                ? _retainedSupplierId.Value
                : SuppliersList.Any() ? SuppliersList.First().ID : 0;
            string paymentMethod = _retainedPaymentMethod != null
                && PaymentMethods.Contains(_retainedPaymentMethod)
                ? _retainedPaymentMethod
                : PaymentMethods.FirstOrDefault() ?? string.Empty;
            int? employeeId = _retainedEmployeeId.HasValue
                && EmployeesList.Any(em => em.Id == _retainedEmployeeId.Value)
                ? _retainedEmployeeId : null;
            SelectedSupplierPayment = FasterEntryLogic.BuildNextSupplierPayment(
                supplierId, paymentMethod,
                _retainedPaymentDate ?? DateTime.Today,
                employeeId, GenerateTransactionNumber());
            SelectedSupplierPayment.SupplierOrContractor =
                SuppliersList.FirstOrDefault(su => su.ID == supplierId);
            IsEditing = true;
            // قائمة الفواتير على مورد الدفعة الجديدة وبلا عميل، لا
            // بقايا فلتر الدفعة السابقة (ولو كان المورد نفسه محفوظًا
            // من سياق آخر دفعة فلا حدث اختيار سيطلق إعادة التحميل)
            LoadFilteredPurchaseInvoices();
        }

        private void EditPaymentButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            if (SelectedSupplierPayment == null)
            {
                MessageBox.Show("الرجاء تحديد دفعة لتعديلها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _isNewEntry = false;
            IsEditing = true;
            // تعديل دفعة من القائمة: الفواتير على موردها وعميلها هي،
            // لا على فلتر ما كان معروضًا قبلها
            SyncAppliedSelections(SelectedSupplierPayment);
            LoadFilteredPurchaseInvoices();
        }

        private async void DeletePaymentButton_Click(object sender, RoutedEventArgs e)
        {
            // الحذف Admin/Manager فقط بقرار الأدوار
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;

            if (SelectedSupplierPayment == null)
            {
                MessageBox.Show("الرجاء تحديد دفعة لحذفها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من أنك تريد حذف هذه الدفعة؟", "تأكيد الحذف", yesText: "نعم، احذف"))
            {
                IDbContextTransaction? transactionScope = null;
                try
                {
                    transactionScope = await _dbContext.Database.BeginTransactionAsync();

                    var treasuryTransactions = _dbContext.TreasuryTransactions
                        .Where(t => t.RelatedAccountId == SelectedSupplierPayment.ID && t.Type == TransactionType.PaySupplier);
                    _dbContext.TreasuryTransactions.RemoveRange(treasuryTransactions);

                    string fromAccountName = SelectedSupplierPayment.PaymentMethod == "عهدة"
                        ? $"عهدة {(SelectedSupplierPayment.Employee?.Name ?? "غير محدد")}"
                        : SelectedSupplierPayment.PaymentMethod ?? "غير محدد";

                    int? deletedPaymentInvoiceId = SelectedSupplierPayment.PurchaseInvoiceId;
                    _dbContext.SupplierPayments.Remove(SelectedSupplierPayment);

                    await _dbContext.SaveChangesAsync();
                    await UpdateInvoicePaymentStatusAsync(deletedPaymentInvoiceId);
                    await _dbContext.SaveChangesAsync();
                    await transactionScope.CommitAsync();

                    MessageBox.Show("تم حذف الدفعة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    ClearFields();
                    await ReloadSupplierPayments();
                }
                catch (Exception ex)
                {
                    transactionScope?.Rollback();
                    App.LogException(ex, "SupplierPayments.Delete");
                    ArabicError.Show(Window.GetWindow(this), "حذف دفعة المورد", ex.InnerException ?? ex);
                }
            }
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplierPayment != null && !_isNewEntry)
            {
                _dbContext.Entry(SelectedSupplierPayment).Reload();
            }

            ClearFields();
            _isNewEntry = false;
            IsEditing = false;
        }

        private void SetEditMode(bool isEditing)
        {
            IsEditing = isEditing;
            if (!isEditing)
            {
                ClearFields();
            }
        }

        private void ClearFields()
        {
            SelectedSupplierPayment = null;
            SelectedPurchaseInvoice = null;
            IsEditing = false;
        }

        private async Task ReloadSupplierPayments()
        {
            await _dbContext.SupplierPayments
                .Include(sp => sp.Employee)
                .Include(sp => sp.SupplierOrContractor)
                .Include(sp => sp.Client)
                .Include(sp => sp.PurchaseInvoice)
                .ThenInclude(pi => pi!.Client)
                .LoadAsync();
            SupplierPayments.Clear();
            foreach (var item in _dbContext.SupplierPayments.Local)
            {
                SupplierPayments.Add(item);
            }
            CalculateTotalPayments();
            // الجدول المعروض على الفلاتر الحالية بعد الحفظ/الحذف
            ApplyPaymentsFilter();

            // إعادة تحميل الفواتير المفلترة بعد الحفظ
            LoadFilteredPurchaseInvoices();
        }

        private async void PurchaseInvoiceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                // الحراسة بآخر فاتورة طُبّقت فعلًا لا بـ PurchaseInvoiceId:
                // الربط ثنائي الاتجاه يحدّثها قبل الحدث فكانت المقارنة بها
                // تبتلع كل اختيار ولا يُعبَّأ المبلغ بالمتبقي أبدًا. وبنفس
                // الأساس تُتجاهل إعادة إطلاق الحدث بالفاتورة المطبقة
                // (استعادة بعد بحث ملغي، بند 12) فلا إعادة تعبئة للمبلغ
                // والملاحظات فوق تعديلات المستخدم حينها.
                var addedInvoice = e.AddedItems.OfType<PurchaseInvoice>().FirstOrDefault();
                if (addedInvoice == null
                    || SelectedSupplierPayment == null
                    || !_appliedInvoiceSelection.TryApply(addedInvoice.ID))
                    return;
                SelectedPurchaseInvoice = addedInvoice;

                if (IsEditing &&
                    SelectedPurchaseInvoice != null &&
                    SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office)
                {
                    MessageBox.Show(
                        $"الفاتورة {SelectedPurchaseInvoice.InvoiceNumber} مسجلة على أن العميل يدفع للمورد مباشرة، فلا تُسجل عليها دفعة مكتب هنا.\n" +
                        "عند سداد العميل غيّر حالة الفاتورة من صفحة المشتريات إلى «العميل دفع للمورد مباشرة».",
                        "فاتورة دفع عميل مباشر", MessageBoxButton.OK, MessageBoxImage.Warning);
                    if (SelectedSupplierPayment != null)
                    {
                        SelectedSupplierPayment.PurchaseInvoiceId = null;
                        SelectedSupplierPayment.PurchaseInvoice = null;
                    }
                    SelectedPurchaseInvoice = null;
                    _appliedInvoiceSelection.Sync(null);
                    PurchaseInvoiceComboBox.SelectedItem = null;
                    return;
                }

                if (SelectedPurchaseInvoice != null && SelectedSupplierPayment != null)
                {
                    SelectedSupplierPayment.PurchaseInvoiceId = SelectedPurchaseInvoice.ID;
                    SelectedSupplierPayment.PurchaseInvoice = SelectedPurchaseInvoice;
                    SelectedSupplierPayment.CustomerId = SelectedPurchaseInvoice.ClientId;
                    var client = CustomersList.FirstOrDefault(c => c.ID == SelectedPurchaseInvoice.ClientId);
                    SelectedSupplierPayment.Client = client;
                    // المورد يتبع الفاتورة حتى لا تُسجَّل الدفعة على مورد آخر
                    SelectedSupplierPayment.SupplierOrContractorId = SelectedPurchaseInvoice.SupplierOrContractorId;
                    SelectedSupplierPayment.SupplierOrContractor =
                        SuppliersList.FirstOrDefault(s => s.ID == SelectedPurchaseInvoice.SupplierOrContractorId);
                    // انعكاس المورد/العميل التابعين للفاتورة على قائمتيهما
                    // (الدفعة بلا إشعار تغيير فلا يحدّثهما الربط وحده)،
                    // بعد مزامنة الأساس حتى لا يُعاملا كاختيارين جديدين
                    // يمسحان الفاتورة المختارة للتو
                    _appliedSupplierSelection.Sync(SelectedPurchaseInvoice.SupplierOrContractorId);
                    _appliedCustomerSelection.Sync(SelectedPurchaseInvoice.ClientId);
                    SupplierComboBox.SelectedValue = SelectedPurchaseInvoice.SupplierOrContractorId;
                    CustomerComboBox.SelectedValue = SelectedPurchaseInvoice.ClientId;

                    // حساب المبلغ المتبقي للفاتورة بلا هذه الدفعة نفسها
                    // عند تعديل دفعة مرتبطة بها أصلًا (كما في فحص الحفظ)
                    var totalPaid = await _dbContext.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID
                                     && sp.ID != SelectedSupplierPayment.ID)
                        .SumAsync(sp => (decimal?)sp.Amount) ?? 0m;

                    var remainingBalance = SelectedPurchaseInvoice.TotalAmount - totalPaid;

                    // تعبئة المبلغ بالمبلغ المتبقي، ظاهرًا في خانته حتى
                    // لا يرجع الحفظ بقيمة الخانة القديمة عند فقد التركيز
                    SelectedSupplierPayment.Amount = remainingBalance;
                    AmountTextBox.Text = remainingBalance.ToString("N2");

                    // إضافة رقم الفاتورة للملاحظات
                    if (!string.IsNullOrEmpty(SelectedPurchaseInvoice.InvoiceNumber))
                    {
                        SelectedSupplierPayment.Notes = $"فاتورة: {SelectedPurchaseInvoice.InvoiceNumber} - المتبقي: {remainingBalance:N2} ج.م";
                        NotesTextBox.Text = SelectedSupplierPayment.Notes;
                    }
                }
            }
            catch (Exception ex)
            {
                // إعادة ضبط حارس الاختيار حتى يمكن إعادة اختيار الفاتورة نفسها بعد الفشل
                _appliedInvoiceSelection.Sync(null);
                ArabicError.Show(Window.GetWindow(this), "اختيار فاتورة المشتريات لدفعة المورد", ex.InnerException ?? ex);
            }
        }

        private async void CustomerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SelectedSupplierPayment != null && e.AddedItems.Count > 0)
            {
                var selectedClient = e.AddedItems[0] as Client;
                // الحراسة بآخر عميل طُبّق فعلًا لا بـ CustomerId
                // (الربط يحدّثها قبل الحدث فيبتلع الاختيار)، وبنفس
                // الأساس استعادة العميل المطبق بعد بحث ملغي (بند 12)
                // لا تمسح اختيار الفاتورة
                if (selectedClient != null
                    && _appliedCustomerSelection.TryApply(selectedClient.ID))
                {
                    SelectedSupplierPayment.CustomerId = selectedClient.ID;
                    SelectedSupplierPayment.Client = selectedClient;

                    // مسح اختيار الفاتورة القديم (وإظهاره ممسوحًا)
                    SelectedSupplierPayment.PurchaseInvoiceId = null;
                    SelectedSupplierPayment.PurchaseInvoice = null;
                    SelectedPurchaseInvoice = null;
                    _appliedInvoiceSelection.Sync(null);
                    PurchaseInvoiceComboBox.SelectedItem = null;

                    // تحديث قائمة الفواتير المفلترة
                    LoadFilteredPurchaseInvoices();
                }
            }
        }

        private async void SupplierOrContractorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SelectedSupplierPayment != null && e.AddedItems.Count > 0)
            {
                var selectedSupplier = e.AddedItems[0] as SupplierOrContractor;
                // الحراسة بآخر مورد طُبّق فعلًا لا بـ
                // SupplierOrContractorId (الربط يحدّثها قبل الحدث
                // فيبتلع الاختيار وتبقى قائمة «الكل»)، وبنفس الأساس
                // استعادة المورد المطبق بعد بحث ملغي (بند 12) لا
                // تمسح اختيار الفاتورة
                if (selectedSupplier != null
                    && _appliedSupplierSelection.TryApply(selectedSupplier.ID))
                {
                    SelectedSupplierPayment.SupplierOrContractorId = selectedSupplier.ID;
                    SelectedSupplierPayment.SupplierOrContractor = selectedSupplier;

                    // مسح اختيار الفاتورة القديم (وإظهاره ممسوحًا)
                    SelectedSupplierPayment.PurchaseInvoiceId = null;
                    SelectedSupplierPayment.PurchaseInvoice = null;
                    SelectedPurchaseInvoice = null;
                    _appliedInvoiceSelection.Sync(null);
                    PurchaseInvoiceComboBox.SelectedItem = null;

                    // تحديث قائمة الفواتير المفلترة
                    LoadFilteredPurchaseInvoices();
                }
            }
        }

        private async void PaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // يمكن إضافة منطق إذا لزم الأمر
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            // نفس الفلاتر على جدول المدفوعات (تاريخ/مبلغ الدفعة)
            // وعلى قائمة الفواتير المستحقة (تاريخ/إجمالي الفاتورة)
            ApplyPaymentsFilter();
            LoadFilteredPurchaseInvoices();
        }

        private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            FromDateFilter.SelectedDate = null;
            ToDateFilter.SelectedDate = null;
            MinAmountFilter.Text = string.Empty;
            ApplyPaymentsFilter();
            LoadFilteredPurchaseInvoices();
        }

        /// <summary>
        /// اختيار نطاق المدفوعات (المحددة/المفلتر/الكل) بتأكيد صريح — مشترك
        /// بين الطباعة والتصدير حتى لا يضيّق التحديد أو الفلاتر النطاق بصمت
        /// في أيٍّ منهما. يعيد null عند الإلغاء أو غياب صفوف مطابقة.
        /// </summary>
        private (List<SupplierPayment> Payments, string ScopeDescription, string PeriodText)?
            ChoosePaymentsScope(
                IReadOnlyList<SupplierPayment> allPayments,
                string action,
                string emptyScopeSuffix,
                string extraWarning)
        {
            // فلاتر الصفحة الحالية (من تاريخ/إلى تاريخ/أقل مبلغ) تُطبَّق هنا على
            // مدفوعات الموردين نفسها بنفس منطق جدول المدفوعات المعروض
            // (SupplierPaymentFilter) حتى يطابق نطاق الطباعة/التصدير
            // المفلتر ما يراه المستخدم في الجدول، مع بقاء تأكيد النطاق
            // صريحًا ورفض القيم غير الصالحة قبل الإخراج.
            var fromDate = FromDateFilter.SelectedDate?.Date;
            var toDate = ToDateFilter.SelectedDate?.Date;
            decimal? minAmount = null;
            if (!string.IsNullOrWhiteSpace(MinAmountFilter.Text))
            {
                if (!decimal.TryParse(MinAmountFilter.Text.Trim(), out var parsedMinAmount))
                {
                    MessageBox.Show($"قيمة «أقل مبلغ» غير صالحة. صحّحها أو امسح الفلاتر ثم حاول ال{action} مرة أخرى.",
                        $"{action} كشف المدفوعات", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return null;
                }
                minAmount = parsedMinAmount;
            }
            if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
            {
                MessageBox.Show($"تاريخ «من» بعد تاريخ «إلى». صحّح نطاق التاريخ أو امسح الفلاتر ثم حاول ال{action} مرة أخرى.",
                    $"{action} كشف المدفوعات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            bool hasFilters = fromDate.HasValue || toDate.HasValue || minAmount.HasValue;
            var filterParts = new List<string>();
            if (fromDate.HasValue && toDate.HasValue)
                filterParts.Add($"من {fromDate.Value:yyyy-MM-dd} إلى {toDate.Value:yyyy-MM-dd}");
            else if (fromDate.HasValue)
                filterParts.Add($"من {fromDate.Value:yyyy-MM-dd} فصاعدًا");
            else if (toDate.HasValue)
                filterParts.Add($"حتى {toDate.Value:yyyy-MM-dd}");
            if (minAmount.HasValue)
                filterParts.Add($"مبلغ لا يقل عن {minAmount.Value:N2} ج.م");
            string filteredScope = hasFilters
                ? "المدفوعات المطابقة للفلاتر الحالية (" + string.Join("، ", filterParts) + ")"
                : "كل المدفوعات (بدون فلاتر)";
            string filteredPeriod = filterParts.Count > 0
                ? string.Join("، ", filterParts)
                : "كل الفترات (بدون فلاتر)";

            var filteredPayments = new SupplierPaymentFilter(
                    fromDate, toDate, minAmount)
                .Apply(allPayments)
                .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.ID)
                .ToList();

            // الدفعة المحددة في الشبكة، بشرط أن تكون محفوظة وموجودة في القائمة
            // (الدفعة الجديدة غير المحفوظة لا تُعرض خيارًا وحدها)
            var selectedPayment = SelectedSupplierPayment == null
                ? null
                : allPayments.FirstOrDefault(p => p.ID != 0 && p.ID == SelectedSupplierPayment.ID);

            List<SupplierPayment> chosenPayments;
            string scopeDescription;
            string periodText;

            if (selectedPayment != null)
            {
                // التحديد الحالي لا يُضيّق النطاق بصمت: المستخدم يختار صراحة
                // بين الدفعة المحددة وحدها والنطاق المفلتر (أو الكل بلا فلاتر)
                var choice = MessageBox.Show(
                    $"اختر نطاق {action} كشف مدفوعات الموردين:\n\n" +
                    $"• نعم: الدفعة المحددة فقط ({selectedPayment.TransactionNumber} — {selectedPayment.SupplierOrContractor?.Name ?? "غير محدد"} — {selectedPayment.Amount:N2} ج.م — {selectedPayment.PaymentDate:yyyy-MM-dd}).\n" +
                    $"• لا: {filteredScope} — {filteredPayments.Count} صفًا من {allPayments.Count}، مجموعها {filteredPayments.Sum(p => p.Amount):N2} ج.م.\n" +
                    $"• إلغاء: عدم ال{action}." + extraWarning,
                    $"نطاق ال{action}", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (choice == MessageBoxResult.Cancel)
                    return null;
                if (choice == MessageBoxResult.Yes)
                {
                    chosenPayments = new List<SupplierPayment> { selectedPayment };
                    scopeDescription = $"الدفعة المحددة فقط ({selectedPayment.TransactionNumber})";
                    periodText = selectedPayment.PaymentDate.ToString("yyyy-MM-dd");
                }
                else
                {
                    chosenPayments = filteredPayments;
                    scopeDescription = filteredScope;
                    periodText = filteredPeriod;
                }
            }
            else if (hasFilters)
            {
                var choice = MessageBox.Show(
                    $"اختر نطاق {action} كشف مدفوعات الموردين:\n\n" +
                    $"• نعم: {filteredScope} — {filteredPayments.Count} صفًا من {allPayments.Count}، مجموعها {filteredPayments.Sum(p => p.Amount):N2} ج.م.\n" +
                    $"• لا: كل المدفوعات بدون فلاتر — {allPayments.Count} صفًا، مجموعها {allPayments.Sum(p => p.Amount):N2} ج.م.\n" +
                    $"• إلغاء: عدم ال{action}." + extraWarning,
                    $"نطاق ال{action}", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (choice == MessageBoxResult.Cancel)
                    return null;
                if (choice == MessageBoxResult.Yes)
                {
                    chosenPayments = filteredPayments;
                    scopeDescription = filteredScope;
                    periodText = filteredPeriod;
                }
                else
                {
                    chosenPayments = allPayments
                        .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.ID)
                        .ToList();
                    scopeDescription = "كل المدفوعات (بدون فلاتر)";
                    periodText = "كل الفترات (بدون فلاتر)";
                }
            }
            else
            {
                // لا فلاتر ولا دفعة محددة: تأكيد صريح قبل النطاق الكامل
                var choice = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"لا توجد فلاتر مطبقة ولا دفعة محددة، وسيُ{(action == "طباعة" ? "طبع" : "صدَّر")} كشف بكل مدفوعات الموردين:\n" + $"{allPayments.Count} صفًا، مجموعها {allPayments.Sum(p => p.Amount):N2} ج.م.\n\n" + $"هل تتابع ال{action} بالنطاق الكامل؟" + extraWarning, $"تأكيد {action} كل المدفوعات");
                if (!choice)
                    return null;
                chosenPayments = filteredPayments; // تساوي الكل لعدم وجود فلاتر
                scopeDescription = "كل المدفوعات (بدون فلاتر)";
                periodText = "كل الفترات (بدون فلاتر)";
            }

            if (chosenPayments.Count == 0)
            {
                MessageBox.Show($"لا توجد مدفوعات مطابقة للنطاق المختار: {scopeDescription}.\n{emptyScopeSuffix}",
                    $"{action} كشف المدفوعات", MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }

            return (chosenPayments, scopeDescription, periodText);
        }

        private async void PrintReceiptButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplierPayment == null || SelectedSupplierPayment.ID <= 0)
            {
                MessageBox.Show("حدّد دفعة محفوظة من الجدول أولًا لطباعة إيصال دفعها.",
                    "إيصال دفع", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await PrintReceiptForPaymentAsync(SelectedSupplierPayment.ID);
        }

        /// <summary>
        /// إيصال دفع لدفعة مورد محددة، بإعادة استعلام لحظة الضغط.
        /// المتبقي بعد الدفعة بتعريف كشف المورد ولوحة الصباح حرفيًا
        /// (FinancialSummaryService.SupplierRemainingAfterPayment):
        /// فواتير دافعها المكتب فقط حتى تاريخ الدفعة ناقص دفعات
        /// رصيد المورد حتى هذه الدفعة (تاريخ ثم رقم) — فواتير دفعها
        /// العميل مباشرة ودفعاتها خارجة، فالمتبقي مديونية مكتب فقط.
        /// قراءة وطباعة فقط، بلا أي تغيير في الحسابات.
        /// </summary>
        private async Task PrintReceiptForPaymentAsync(int paymentId)
        {
            try
            {
                using var context = new AppDbContext();
                var payment = await context.SupplierPayments.AsNoTracking()
                    .Include(sp => sp.SupplierOrContractor)
                    .Include(sp => sp.PurchaseInvoice)
                    .Include(sp => sp.Employee)
                    .Include(sp => sp.Client)
                    .FirstOrDefaultAsync(sp => sp.ID == paymentId);
                if (payment == null)
                {
                    MessageBox.Show("الدفعة المحددة لم تعد موجودة. حدّث الشاشة وحاول مجددًا.",
                        "إيصال دفع", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // فواتير/دفعات هذا المورد فقط، والدفعات بفاتورتها
                // محمّلة حتى يطبَّق فلتر الدافع المركزي كما هو.
                var supplierInvoices = await context.PurchaseInvoices.AsNoTracking()
                    .Where(pi => pi.SupplierOrContractorId == payment.SupplierOrContractorId)
                    .ToListAsync();
                var supplierPayments = await context.SupplierPayments.AsNoTracking()
                    .Include(sp => sp.PurchaseInvoice)
                    .Where(sp => sp.SupplierOrContractorId == payment.SupplierOrContractorId)
                    .ToListAsync();
                decimal remainingAfterPayment =
                    FinancialSummaryService.SupplierRemainingAfterPayment(
                        supplierInvoices, supplierPayments,
                        payment.SupplierOrContractorId,
                        payment.PaymentDate, payment.ID);

                string account = payment.PaymentMethod == "عهدة"
                    ? $"عهدة {payment.Employee?.Name ?? "غير محدد"}"
                    : payment.PaymentMethod == "بنك" ? "حساب بنكي" : payment.PaymentMethod;
                string? reference = payment.PurchaseInvoice == null
                    ? null
                    : $"فاتورة {payment.PurchaseInvoice.InvoiceNumber}";
                if (payment.Client != null)
                    reference = (reference == null ? "" : reference + " — ") +
                                $"لصالح عميل {payment.Client.OwnerName}";

                var settings = SettingsManager.CurrentSettings;
                var receiptData = new ReceiptData(
                    ReceiptKind.SupplierPayment,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    string.IsNullOrWhiteSpace(payment.TransactionNumber)
                        ? $"PAY-{payment.ID}" : payment.TransactionNumber,
                    payment.PaymentDate,
                    payment.SupplierOrContractor?.Name ?? "غير مسجل",
                    $"SUP-{payment.SupplierOrContractorId}",
                    payment.Amount,
                    payment.PaymentMethod,
                    account,
                    payment.Notes,
                    reference,
                    remainingAfterPayment,
                    "المتبقي للمورد بعد الدفعة",
                    DateTime.Now,
                    OfficeActivity: "مكتب استشارات هندسية",
                    OfficeAddress: CleanSetting(settings?.CompanyAddress),
                    OfficePhone: CleanSetting(settings?.CompanyPhone),
                    OfficeEmail: CleanSetting(settings?.CompanyEmail),
                    PartyPhone: payment.SupplierOrContractor?.PhoneNumber,
                    PartyAddress: payment.SupplierOrContractor?.Address,
                    Notes: payment.Notes);

                // نافذة معاينة/طباعة الإيصال (زر الإيصال والعرض بعد
                // حفظ دفعة جديدة يمران هنا معًا).
                ReceiptPrintHelper.ShowPrintWindow(receiptData, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء إيصال الدفع", ex.InnerException ?? ex, "إيصال دفع");
            }
        }

        private static string? CleanSetting(string? value)
            => string.IsNullOrWhiteSpace(value) || value == "Default Address" ? null : value.Trim();

        private void PrintPaymentsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (SupplierPayments.Count == 0)
                {
                    MessageBox.Show("لا توجد مدفوعات موردين لطباعتها.", "طباعة كشف المدفوعات",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                string editingWarning = IsEditing
                    ? "\n\nتنبيه: وضع التعديل مفعَّل، وستظهر في المطبوع القيم الحالية على الشاشة ولو لم تُحفظ بعد."
                    : string.Empty;

                var scope = ChoosePaymentsScope(
                    SupplierPayments.ToList(), "طباعة", "لم يُطبع شيء.", editingWarning);
                if (scope == null)
                    return;

                // الطباعة من نفس مستند النواة الذي يُصدَّر، لا من طابعة نصية
                // تحذف الإجماليات وتزحزح الأعمدة.
                var snapshot = new SupplierPaymentsSnapshot
                {
                    OfficeName = CompanyInfoService.CompanyName,
                    LogoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    Payments = scope.Value.Payments,
                    ScopeDescription = scope.Value.ScopeDescription,
                    PeriodText = scope.Value.PeriodText,
                    TotalPaymentsCount = SupplierPayments.Count,
                    IssuedAt = DateTime.Now,
                    UserName = App.CurrentUsername
                };
                var document = SupplierPaymentsReportBuilder.Build(snapshot);

                // نافذة معاينة/طباعة موحدة من نفس المستند: طباعة
                // مباشرة على طابعة مختارة وحفظ PDF/HTML/Excel من
                // النافذة — لا PDF مؤقت للطابعة الافتراضية.
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة مدفوعات الموردين", ex.InnerException ?? ex);
            }
        }

        private async void ExportPaymentsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // لقطة واحدة لحظة الضغط: إعادة استعلام من قاعدة البيانات حتى
                // يطابق المصدَّر المحفوظ فعلًا لا قائمة شاشة قديمة أو تعديلات
                // غير محفوظة، وبنفس فلاتر الطباعة ونطاق تأكيدها.
                List<SupplierPayment> allPayments;
                using (var context = new AppDbContext())
                {
                    allPayments = context.SupplierPayments
                        .AsNoTracking()
                        .Include(sp => sp.SupplierOrContractor)
                        .Include(sp => sp.Client)
                        .Include(sp => sp.PurchaseInvoice)
                        .ThenInclude(pi => pi!.Client)
                        .OrderByDescending(sp => sp.PaymentDate).ThenByDescending(sp => sp.ID)
                        .ToList();
                }

                if (allPayments.Count == 0)
                {
                    MessageBox.Show("لا توجد مدفوعات موردين لتصديرها.", "تصدير كشف المدفوعات",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                string editingWarning = IsEditing
                    ? "\n\nتنبيه: وضع التعديل مفعَّل، وسيُصدَّر المحفوظ في قاعدة البيانات فقط دون التعديلات غير المحفوظة على الشاشة."
                    : string.Empty;

                var scope = ChoosePaymentsScope(
                    allPayments, "تصدير", "لم يُصدَّر شيء.", editingWarning);
                if (scope == null)
                    return;

                var snapshot = new SupplierPaymentsSnapshot
                {
                    OfficeName = CompanyInfoService.CompanyName,
                    LogoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    Payments = scope.Value.Payments,
                    ScopeDescription = scope.Value.ScopeDescription,
                    PeriodText = scope.Value.PeriodText,
                    TotalPaymentsCount = allPayments.Count,
                    IssuedAt = DateTime.Now,
                    UserName = App.CurrentUsername
                };
                var document = SupplierPaymentsReportBuilder.Build(snapshot);
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير مدفوعات الموردين", ex.InnerException ?? ex);
            }
        }
        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار الرئيسية من Shell بدل فتح
            // HomePage موازية وإغلاق الحامل؛ بلا مشترك
            // يبقى الانتقال الكلاسيكي أدناه كما هو
            if (RequestRoute("home"))
                return;
            Window? hostWindow = Window.GetWindow(this);
            hostWindow?.Hide();
            HomePage homePage = new HomePage();
            homePage.Show();
            Window.GetWindow(this)?.Close();
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        [GeneratedRegex("[^0-9.]+")]
        private static partial Regex DecimalRegex();

        private void DecimalTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = DecimalRegex().IsMatch(e.Text ?? string.Empty);
            // منع نقطة عشرية ثانية (مثل 1.2.3) التي تفشل في الربط بصمت
            if (!e.Handled && e.Text == "." && sender is TextBox tb && tb.Text.Contains('.'))
                e.Handled = true;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void RefreshCompanyInfo()
        {
            // هذه الدالة تسمح بتحديث معلومات الشركة في هذه الصفحة
            // سيتم استدعاؤها عند تغيير الإعدادات
            // يمكن إضافة منطق تحديث هنا إذا لزم
        }
    }

    /// <summary>لقطة مدفوعات موردين لحظة التصدير بعد اختيار النطاق (بيانات صرفة قابلة للاختبار).</summary>
    public sealed class SupplierPaymentsSnapshot
    {
        public string OfficeName { get; set; } = string.Empty;
        public string? LogoPath { get; set; }
        public List<SupplierPayment> Payments { get; set; } = new();

        /// <summary>وصف النطاق المختار صراحة: محددة/مفلتر/الكل.</summary>
        public string ScopeDescription { get; set; } = string.Empty;

        /// <summary>فترة النطاق المختار كما ستظهر في الترويسة واسم الملف.</summary>
        public string PeriodText { get; set; } = string.Empty;

        /// <summary>عدد كل المدفوعات قبل تضييق النطاق.</summary>
        public int TotalPaymentsCount { get; set; }

        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? UserName { get; set; }
    }

    /// <summary>
    /// بناء مستند كشف مدفوعات الموردين لنواة التصدير: ملخص بعدد الصفوف
    /// وإجمالي ظاهر، وجدول المدفوعات بمجموع حي في Excel. منطق نقي بلا
    /// قاعدة بيانات ولا واجهة حتى يُختبر ببيانات اصطناعية.
    /// </summary>
    public static class SupplierPaymentsReportBuilder
    {
        public static ReportDocument Build(SupplierPaymentsSnapshot snapshot)
        {
            var payments = snapshot.Payments;
            decimal total = payments.Sum(p => p.Amount);

            // اسم الجهة في الترويسة/اسم الملف فقط إن كانت كل الصفوف لمورد واحد
            var supplierNames = payments
                .Select(p => p.SupplierOrContractor?.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct()
                .ToList();

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName,
                    LogoPath = snapshot.LogoPath,
                    // عدد الصفوف في اسم الملف أيضًا حتى لا يلتبس كشفان بنفس الفترة
                    ReportType = $"كشف مدفوعات موردين - {payments.Count} صف",
                    Title = "كشف مدفوعات الموردين",
                    EntityName = supplierNames.Count == 1 ? supplierNames[0] : null,
                    PeriodText = snapshot.PeriodText,
                    AppliedFilters = new List<string>
                    {
                        $"النطاق: {snapshot.ScopeDescription}",
                        $"عدد الصفوف: {payments.Count} من {snapshot.TotalPaymentsCount}",
                        $"الفترة: {snapshot.PeriodText}"
                    },
                    IssuedAt = snapshot.IssuedAt,
                    UserName = snapshot.UserName
                }
            };

            document.Sections.Add(new SummarySection
            {
                Title = "ملخص الكشف",
                SheetName = "ملخص الكشف",
                Metrics = new List<SummaryMetric>
                {
                    new("النطاق", ReportValue.FromText(snapshot.ScopeDescription)),
                    new("عدد الصفوف",
                        ReportValue.FromNumber(payments.Count)),
                    new("إجمالي مبالغ الصفوف المصدَّرة",
                        ReportValue.FromMoney(total), SummaryEmphasis.Total)
                }
            });

            var table = new TableSection
            {
                Title = "مدفوعات الموردين",
                SheetName = "مدفوعات الموردين",
                EmptyText = "لا توجد مدفوعات في النطاق المختار.",
                Columns = new List<ReportColumn>
                {
                    new("code", "كود الدفعة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("supplier", "المورد/المقاول", ReportValueKind.Text, 28),
                    new("client", "العميل", ReportValueKind.Text, 26),
                    new("invoice", "الفاتورة المرتبطة", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("date", "تاريخ الدفع", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("method", "طريقة الدفع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 30)
                }
            };

            foreach (var payment in payments)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(payment.TransactionNumber),
                    ReportValue.FromText(payment.SupplierOrContractor?.Name ?? "غير محدد"),
                    ReportValue.FromText(
                        SupplierPaymentClientAttribution.ClientDisplayName(payment)),
                    ReportValue.FromText(payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"),
                    ReportValue.FromMoney(payment.Amount),
                    ReportValue.FromDate(payment.PaymentDate),
                    ReportValue.FromText(
                        string.IsNullOrWhiteSpace(payment.PaymentMethod)
                            ? "غير محدد"
                            : payment.PaymentMethod),
                    ReportValue.FromText(payment.Notes)));
            }

            if (payments.Count > 0)
            {
                // خلية المبلغ فارغة ليبني Excel صيغة SUM حية على صفوف البيانات؛
                // وباقي الصيغ تعرض المجموع المحسوب من الصفوف نفسها.
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("المجموع"),
                    ReportValue.FromText(
                        $"عدد الصفوف: {payments.Count} من {snapshot.TotalPaymentsCount}"),
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.FromText($"النطاق: {snapshot.ScopeDescription}")));
            }

            document.Sections.Add(table);
            return document;
        }
    }
}
