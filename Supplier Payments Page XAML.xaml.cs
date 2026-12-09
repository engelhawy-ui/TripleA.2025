using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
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
    public partial class SupplierPaymentsPage : Window, ICompanyInfoContainer, INotifyPropertyChanged
    {
        private readonly AppDbContext _dbContext;
        private bool _isEditing = false;
        private bool _isNewEntry = false;
        private SupplierPayment? _selectedSupplierPayment;
        private decimal _totalPayments;
        private PurchaseInvoice? _selectedPurchaseInvoice;

        public ObservableCollection<SupplierPayment> SupplierPayments { get; set; } = new ObservableCollection<SupplierPayment>();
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
                _selectedSupplierPayment = value;
                OnPropertyChanged();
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

        public SupplierPaymentsPage()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            DataContext = this;

            // تحديث أكواد الدفعات القديمة إلى الصيغة الجديدة
            UpdateOldPaymentCodes();

            LoadDataAsync();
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
                        // الحصول على آخر رقم من الأكواد الجديدة
                        var lastNewCode = context.SupplierPayments
                            .Where(sp => sp.TransactionNumber.StartsWith("pay-"))
                            .OrderByDescending(sp => sp.TransactionNumber)
                            .FirstOrDefault();

                        int nextNumber = 1;
                        if (lastNewCode != null)
                        {
                            var lastNumberStr = lastNewCode.TransactionNumber.Substring(4);
                            if (int.TryParse(lastNumberStr, out int lastNumber))
                            {
                                nextNumber = lastNumber + 1;
                            }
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

        private async void LoadDataAsync()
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
                    .LoadAsync();
                await _dbContext.TreasuryAccounts.LoadAsync();
                await _dbContext.TreasuryTransactions.LoadAsync();

                SuppliersList.Clear();
                foreach (var item in _dbContext.SuppliersOrContractors.Local.OrderBy(s => s.Name)) SuppliersList.Add(item);

                CustomersList.Clear();
                foreach (var item in _dbContext.Clients.Local.OrderBy(c => c.OwnerName)) CustomersList.Add(item);

                // تحميل الفواتير المفلترة
                LoadFilteredPurchaseInvoices();

                EmployeesList.Clear();
                foreach (var item in _dbContext.Employees.Local) EmployeesList.Add(item);

                SupplierPayments.Clear();
                foreach (var item in _dbContext.SupplierPayments.Local) SupplierPayments.Add(item);

                CalculateTotalPayments();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CalculateTotalPayments()
        {
            TotalPayments = SupplierPayments.Sum(sp => sp.Amount);
        }

        private async void LoadFilteredPurchaseInvoices()
        {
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
                
                var paidAmounts = invoicePayments.ToDictionary(x => x.InvoiceId, x => x.TotalPaid);
                
                IQueryable<PurchaseInvoice> query = _dbContext.PurchaseInvoices
                    .Include(pi => pi.SupplierOrContractor)
                    .Include(pi => pi.Client);
                
                // تطبيق فلاتر المورد والعميل
                if (supplierId.HasValue && clientId.HasValue)
                {
                    query = query.Where(pi => pi.SupplierOrContractorId == supplierId.Value &&
                                            pi.ClientId == clientId.Value);
                }
                else if (supplierId.HasValue)
                {
                    query = query.Where(pi => pi.SupplierOrContractorId == supplierId.Value);
                }
                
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
                    
                    // إضافة الفاتورة فقط إذا كان المتبقي أكبر من صفر
                    if (remainingBalance > 0)
                    {
                        PurchaseInvoicesList.Add(invoice);
                        totalOutstanding += remainingBalance;
                        invoiceCount++;
                    }
                }
                
                // تحديث ملخص المستحقات
                TotalOutstandingText.Text = $"{totalOutstanding:N2} ج.م";
                InvoiceCountText.Text = $"({invoiceCount} فواتير)";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل الفواتير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string GenerateTransactionNumber()
        {
            try
            {
                // البحث عن آخر كود دفعة يبدأ بـ pay-
                var lastPayment = _dbContext.SupplierPayments
                    .Where(sp => sp.TransactionNumber.StartsWith("pay-"))
                    .OrderByDescending(sp => sp.TransactionNumber)
                    .FirstOrDefault();

                if (lastPayment != null)
                {
                    // استخراج الرقم من الكود الأخير
                    var lastNumberStr = lastPayment.TransactionNumber.Substring(4); // إزالة "pay-"
                    if (int.TryParse(lastNumberStr, out int lastNumber))
                    {
                        // زيادة الرقم بـ 1
                        return $"pay-{(lastNumber + 1):D2}"; // D2 لضمان رقمين (01, 02, 03...)
                    }
                }

                // إذا لم يوجد دفعات أو فشل التحليل، ابدأ من 01
                return "pay-01";
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "pay-01";
            }
        }

        private async void SavePayment_Click(object sender, RoutedEventArgs e)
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

            var client = await _dbContext.Clients.FindAsync(SelectedSupplierPayment.CustomerId);
            if (client != null)
            {
                SelectedSupplierPayment.Client = client;
            }
            else
            {
                SelectedSupplierPayment.Client = null;
                MessageBox.Show("لم يتم العثور على العميل المحدد.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            SelectedSupplierPayment.SupplierOrContractor = await _dbContext.SuppliersOrContractors.FindAsync(SelectedSupplierPayment.SupplierOrContractorId);

            IDbContextTransaction? transactionScope = null;
            try
            {
                transactionScope = await _dbContext.Database.BeginTransactionAsync();

                decimal oldAmount = 0;
                if (!_isNewEntry)
                {
                    var existingPayment = await _dbContext.SupplierPayments.AsNoTracking().FirstOrDefaultAsync(sp => sp.ID == SelectedSupplierPayment.ID);
                    if (existingPayment != null)
                    {
                        oldAmount = existingPayment.Amount;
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

                var existingTreasuryTransactions = _dbContext.TreasuryTransactions
                    .Where(t => t.RelatedAccountId == SelectedSupplierPayment.ID && t.Type == TransactionType.PaySupplier);
                _dbContext.TreasuryTransactions.RemoveRange(existingTreasuryTransactions);

                var supplierName = SelectedSupplierPayment.SupplierOrContractor?.Name ?? "غير محدد";
                var treasuryTransaction = new TreasuryTransaction
                {
                    Type = TransactionType.PaySupplier,
                    Date = SelectedSupplierPayment.PaymentDate,
                    Amount = SelectedSupplierPayment.Amount,
                    Description = $"دفع للمورد {supplierName}",
                    FromAccount = fromAccountName,
                    ToAccount = supplierName,
                    RelatedAccountId = SelectedSupplierPayment.ID
                };

                if (SelectedSupplierPayment.PaymentMethod == "عهدة" && SelectedSupplierPayment.EmployeeId != null)
                {
                    treasuryTransaction.EmployeeId = SelectedSupplierPayment.EmployeeId;
                }

                _dbContext.TreasuryTransactions.Add(treasuryTransaction);

                await _dbContext.SaveChangesAsync();
                await transactionScope.CommitAsync();

                MessageBox.Show("تم حفظ الدفعة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);

                ClearFields();
                _isNewEntry = false;
                IsEditing = false;
                await ReloadSupplierPayments();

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
                Console.WriteLine($"خطأ أثناء الحفظ: {ex.Message}\nStackTrace: {ex.StackTrace}");
                MessageBox.Show($"حدث خطأ أثناء الحفظ: {ex.Message}", "خطأ في قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddNewPaymentButton_Click(object sender, RoutedEventArgs e)
        {
            ClearFields();
            _isNewEntry = true;
            SelectedSupplierPayment = new SupplierPayment
            {
                PaymentDate = DateTime.Today,
                Amount = 0,
                PaymentMethod = PaymentMethods.FirstOrDefault() ?? string.Empty,
                TransactionNumber = GenerateTransactionNumber(),
                SupplierOrContractorId = SuppliersList.Any() ? SuppliersList.First().ID : 0
            };
            if (SuppliersList.Any())
            {
                SelectedSupplierPayment.SupplierOrContractor = SuppliersList.First();
            }
            IsEditing = true;
        }

        private void EditPaymentButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplierPayment == null)
            {
                MessageBox.Show("الرجاء تحديد دفعة لتعديلها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _isNewEntry = false;
            IsEditing = true;
        }

        private async void DeletePaymentButton_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من الصلاحيات - فقط Admin و Accountant يمكنهم الحذف
            if (CurrentUser.LoggedInUser?.Role == UserRole.Viewer)
            {
                MessageBox.Show("ليس لديك صلاحية لحذف الدفعات. اتصل بالمسؤول.", "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SelectedSupplierPayment == null)
            {
                MessageBox.Show("الرجاء تحديد دفعة لحذفها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (MessageBox.Show("هل أنت متأكد من أنك تريد حذف هذه الدفعة؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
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

                    _dbContext.SupplierPayments.Remove(SelectedSupplierPayment);

                    await _dbContext.SaveChangesAsync();
                    await transactionScope.CommitAsync();

                    MessageBox.Show("تم حذف الدفعة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    ClearFields();
                    await ReloadSupplierPayments();
                }
                catch (Exception ex)
                {
                    transactionScope?.Rollback();
                    Console.WriteLine($"خطأ أثناء الحذف: {ex.Message}\nStackTrace: {ex.StackTrace}");
                    MessageBox.Show($"حدث خطأ أثناء الحذف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                .LoadAsync();
            SupplierPayments.Clear();
            foreach (var item in _dbContext.SupplierPayments.Local)
            {
                SupplierPayments.Add(item);
            }
            CalculateTotalPayments();
            
            // إعادة تحميل الفواتير المفلترة بعد الحفظ
            LoadFilteredPurchaseInvoices();
        }

        private async void PurchaseInvoiceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SelectedPurchaseInvoice != null && SelectedSupplierPayment != null)
            {
                SelectedSupplierPayment.PurchaseInvoiceId = SelectedPurchaseInvoice.ID;
                SelectedSupplierPayment.PurchaseInvoice = SelectedPurchaseInvoice;
                SelectedSupplierPayment.CustomerId = SelectedPurchaseInvoice.ClientId;
                var client = CustomersList.FirstOrDefault(c => c.ID == SelectedPurchaseInvoice.ClientId);
                SelectedSupplierPayment.Client = client;
                
                // حساب المبلغ المتبقي للفاتورة
                var totalPaid = await _dbContext.SupplierPayments
                    .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                    .SumAsync(sp => sp.Amount);
                
                var remainingBalance = SelectedPurchaseInvoice.TotalAmount - totalPaid;
                
                // تعبئة المبلغ بالمبلغ المتبقي
                SelectedSupplierPayment.Amount = remainingBalance;
                
                // إضافة رقم الفاتورة للملاحظات
                if (!string.IsNullOrEmpty(SelectedPurchaseInvoice.InvoiceNumber))
                {
                    SelectedSupplierPayment.Notes = $"فاتورة: {SelectedPurchaseInvoice.InvoiceNumber} - المتبقي: {remainingBalance:N2} ج.م";
                }
            }
        }

        private async void CustomerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SelectedSupplierPayment != null && e.AddedItems.Count > 0)
            {
                var selectedClient = e.AddedItems[0] as Client;
                if (selectedClient != null)
                {
                    SelectedSupplierPayment.CustomerId = selectedClient.ID;
                    SelectedSupplierPayment.Client = selectedClient;
                    
                    // مسح اختيار الفاتورة القديم
                    SelectedSupplierPayment.PurchaseInvoiceId = null;
                    SelectedSupplierPayment.PurchaseInvoice = null;
                    SelectedPurchaseInvoice = null;
                    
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
                if (selectedSupplier != null)
                {
                    SelectedSupplierPayment.SupplierOrContractorId = selectedSupplier.ID;
                    SelectedSupplierPayment.SupplierOrContractor = selectedSupplier;
                    
                    // مسح اختيار الفاتورة القديم
                    SelectedSupplierPayment.PurchaseInvoiceId = null;
                    SelectedSupplierPayment.PurchaseInvoice = null;
                    SelectedPurchaseInvoice = null;
                    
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
            LoadFilteredPurchaseInvoices();
        }

        private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            FromDateFilter.SelectedDate = null;
            ToDateFilter.SelectedDate = null;
            MinAmountFilter.Text = string.Empty;
            LoadFilteredPurchaseInvoices();
        }

        private void PrintPaymentsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Prepare data for professional report
                var headers = new[] { "كود الدفعة", "المورد", "العميل", "المبلغ", "تاريخ الدفع", "طريقة الدفع", "ملاحظات" };
                var data = new List<string[]>();

                foreach (var payment in SupplierPayments.OrderByDescending(p => p.PaymentDate))
                {
                    data.Add(new[]
                    {
                        payment.TransactionNumber ?? "",
                        payment.SupplierOrContractor?.Name ?? "غير محدد",
                        payment.Client?.OwnerName ?? "غير محدد",
                        payment.Amount.ToString("N2"),
                        payment.PaymentDate.ToString("dd/MM/yyyy"),
                        payment.PaymentMethod ?? "غير محدد",
                        payment.Notes ?? "-"
                    });
                }

                // Create professional report
                var reportTitle = "كشف مدفوعات الموردين";
                var reportContent = ProfessionalReportPrinter.FormatProfessionalReport(reportTitle, headers, data.ToArray(), 
                    $"إجمالي المدفوعات: {TotalPayments:N2}\n" +
                    $"عدد المدفوعات: {SupplierPayments.Count}\n" +
                    $"تاريخ التقرير: {DateTime.Now:dd/MM/yyyy HH:mm}");

                // Print with professional formatting
                ProfessionalReportPrinter.PrintProfessionalReport(reportTitle, reportContent, "SupplierPayments");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            Window.GetWindow(this)?.Hide();
            HomePage homePage = new HomePage();
            homePage.Show();
            Close();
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
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void RefreshCompanyInfo()
        {
            // هذه الدالة تسمح بتحديث معلومات الشركة في هذه الصفحة
            // سيتم استدعاؤها عند تغيير الإعدادات
            // يمكن إضافة منطق تحديث هنا إذا لزم
        }
    }
}