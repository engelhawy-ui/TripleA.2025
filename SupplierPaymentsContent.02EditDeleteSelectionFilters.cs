// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierPaymentsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class SupplierPaymentsContent
    {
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

        private async void AddNewPaymentButton_Click(object sender, RoutedEventArgs e)
        {
            await TryStartNewPaymentAsync(refreshLists: true);
        }

        // بدء دفعة جديدة بعد تحديث القوائم واكتمال تحميلها:
        // مقاول/عميل أُضيفا للتو (أو تحميل فتح الصفحة ما زال
        // جاريًا) لا يتركان خانتي المورد والعميل فارغتين ولا
        // يبدأ النموذج بمورد افتراضي صفر. مسار Shell يمرر
        // refreshLists: false لأنه انتظر تحميل التفعيل للتو
        // قبل تطبيق النية/الفاتورة، فلا تحميل مكرر.
        internal async Task<bool> TryStartNewPaymentAsync(
            bool refreshLists)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return false;
            if (refreshLists)
            {
                // إخلاء النموذج قبل إعادة بناء القوائم حتى
                // لا يكتب ربط خانة المورد/العميل قيمة فارغة
                // فوق الدفعة المعروضة أثناء مسح قائمتها
                ClearFields();
                RefreshData();
            }
            if (_loadTask != null)
                await _loadTask;
            if (_cleanedUp)
                return false;
            StartNewPayment();
            return true;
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
                AppDialogs.Show("الرجاء تحديد دفعة لتعديلها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            // نقطة Claude 2: لا حذف نهائي لدفعة مسجلة؛ الزر
            // يعكس بصف مقابل مرتبط بسبب إلزامي وصلاحية عكس،
            // ومرآة الخزينة تُعكس معها حتى تتوازن الخزينة.
            if (!PermissionService.RequireOrWarn(AppPermission.ReverseFinancialEntry, Window.GetWindow(this)))
                return;

            if (SelectedSupplierPayment == null)
            {
                AppDialogs.Show("الرجاء تحديد دفعة لعكسها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string? reason = ReversalReasonDialog.Ask(
                Window.GetWindow(this),
                $"دفعة المورد بمبلغ {SelectedSupplierPayment.Amount:N2} ج.م بتاريخ {SelectedSupplierPayment.PaymentDate:yyyy-MM-dd}");
            if (reason == null) return;

            IDbContextTransaction? transactionScope = null;
            try
            {
                transactionScope = await _dbContext.Database.BeginTransactionAsync();
                int paymentId = SelectedSupplierPayment.ID;
                int? invoiceId = SelectedSupplierPayment.PurchaseInvoiceId;
                var mirrors = await _dbContext.TreasuryTransactions
                    .Where(t => t.RelatedAccountId == paymentId
                        && t.Type == TransactionType.PaySupplier
                        && t.ReversalOfId == null && t.ReversedById == null)
                    .ToListAsync();
                var reversal = new FinancialReversalService(_dbContext);
                string actor = ReversalReasonDialog.Actor();
                reversal.ReverseSupplierPayment(paymentId, reason, actor);
                foreach (var mirror in mirrors)
                    reversal.ReverseTreasuryTransaction(mirror.Id, reason, actor);
                await UpdateInvoicePaymentStatusAsync(invoiceId);
                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_dbContext);
                await transactionScope.CommitAsync();

                AppDialogs.Show("تم عكس الدفعة بصف مقابل مرتبط، والأصل باقٍ موسومًا بسبب العكس.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                ClearFields();
                await ReloadSupplierPayments();
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                App.LogException(ex, "SupplierPayments.Reverse");
                ArabicError.Show(Window.GetWindow(this), "عكس دفعة المورد", ex.InnerException ?? ex);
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
                    AppDialogs.Show(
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
    }
}
