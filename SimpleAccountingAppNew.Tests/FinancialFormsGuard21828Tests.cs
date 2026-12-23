using System;
using System.IO;
using System.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات نماذج مالية (فحص مصدري): حارس انشغال حفظ يُضبط عند
    /// الدخول ويُصفَّر في finally مع تعطيل الأزرار، ومسح مبلغ/تاريخ
    /// في خانة مربوطة لا يحفظ قيمة قديمة، ودفعة مورد غير عهدة بلا
    /// موظف، وإخفاء قائمة طريقة الدفع المهملة في تكلفة المشتريات.
    /// لا قاعدة حقيقية ولا تغيير قواعد مالية.
    /// </summary>
    public class FinancialFormsGuard21828Tests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray())).Replace("\r\n", "\n");

        private static string Slice(string source, string start, string end)
        {
            int from = source.IndexOf(start, StringComparison.Ordinal);
            Assert.True(from >= 0, $"لم يُعثر على: {start}");
            int to = source.IndexOf(end, from, StringComparison.Ordinal);
            Assert.True(to > from, $"لم يُعثر على نهاية المقطع: {end}");
            return source.Substring(from, to - from);
        }

        private static void AssertBefore(string source, string first, string second)
        {
            int a = source.IndexOf(first, StringComparison.Ordinal);
            int b = source.IndexOf(second, StringComparison.Ordinal);
            Assert.True(a >= 0, $"لم يُعثر على: {first}");
            Assert.True(b >= 0, $"لم يُعثر على: {second}");
            Assert.True(a < b, $"يجب أن يسبق «{first}» كلًّا من «{second}»");
        }

        // ===== 1+2+5: مدفوعات الموردين =====

        [Fact]
        public void SupplierPayment_SaveGuardSetOnEntryResetInFinallyButtonsDisabled()
        {
            string source = Read("Supplier Payments Page XAML.xaml.cs");
            string wrapper = Slice(source,
                "private async Task SavePaymentCoreAsync",
                "private async Task SavePaymentCoreInnerAsync");
            Assert.Contains("if (_isSaving)", wrapper);
            AssertBefore(wrapper, "_isSaving = true;",
                "await SavePaymentCoreInnerAsync");
            Assert.Contains(
                "SavePaymentButton.SetCurrentValue(IsEnabledProperty, false)",
                wrapper);
            Assert.Contains(
                "SaveAndAddAnotherButton.SetCurrentValue(IsEnabledProperty, false)",
                wrapper);
            Assert.Contains(
                "CancelEditButton.SetCurrentValue(IsEnabledProperty, false)",
                wrapper);
            AssertBefore(wrapper, "finally", "_isSaving = false;");
            // إعادة التفعيل تحترم IsEditing فلا تُفعَّل بعد نجاح الحفظ
            Assert.Contains(
                "SavePaymentButton.SetCurrentValue(IsEnabledProperty, IsEditing)",
                wrapper);
        }

        [Fact]
        public void SupplierPayment_ClearedAmountOrDate_BlockedBeforeSave()
        {
            string source = Read("Supplier Payments Page XAML.xaml.cs");
            string inner = Slice(source,
                "private async Task SavePaymentCoreInnerAsync",
                "private async Task UpdateInvoicePaymentStatusAsync");
            Assert.Contains("string.IsNullOrWhiteSpace(AmountTextBox.Text)",
                inner);
            Assert.Contains("Validation.GetHasError(AmountTextBox)", inner);
            Assert.Contains("PaymentDatePicker.SelectedDate == null", inner);
            Assert.Contains("Validation.GetHasError(PaymentDatePicker)", inner);
            Assert.Contains("حتى لا تُحفظ بمبلغ سابق", inner);
            Assert.Contains("حتى لا تُحفظ بتاريخ سابق", inner);
            // الفحص قبل أي await/حفظ فعلي
            AssertBefore(inner, "AmountTextBox.Text", "await _dbContext");
            AssertBefore(inner, "PaymentDatePicker.SelectedDate",
                "SaveChangesAsync");
        }

        [Fact]
        public void SupplierPayment_NonCustody_ClearsEmployeeBeforeSave()
        {
            string source = Read("Supplier Payments Page XAML.xaml.cs");
            string inner = Slice(source,
                "private async Task SavePaymentCoreInnerAsync",
                "private async Task UpdateInvoicePaymentStatusAsync");
            Assert.Contains(
                "if (SelectedSupplierPayment.PaymentMethod != \"عهدة\")",
                inner);
            Assert.Contains("SelectedSupplierPayment.EmployeeId = null;",
                inner);
            AssertBefore(inner,
                "SelectedSupplierPayment.EmployeeId = null;",
                "_dbContext.SupplierPayments.Add");
            AssertBefore(inner,
                "SelectedSupplierPayment.EmployeeId = null;",
                "SaveChangesAsync");
        }

        // ===== 1+2: فواتير المشتريات =====

        [Fact]
        public void PurchaseInvoice_SaveGuardSetOnEntryResetInFinallyButtonsDisabled()
        {
            string source = Read("PurchaseInvoicesPage.xaml.cs");
            string wrapper = Slice(source,
                "private async System.Threading.Tasks.Task<bool> SaveInvoiceAsync()",
                "private bool HasStaleInvoiceFieldText");
            Assert.Contains("if (_isSaving)", wrapper);
            AssertBefore(wrapper, "_isSaving = true;",
                "return await SaveInvoiceInnerAsync();");
            Assert.Contains(
                "SaveInvoiceButton.SetCurrentValue(IsEnabledProperty, false)",
                wrapper);
            Assert.Contains(
                "CancelEditButton.SetCurrentValue(IsEnabledProperty, false)",
                wrapper);
            AssertBefore(wrapper, "finally", "_isSaving = false;");
            Assert.Contains(
                "SaveInvoiceButton.SetCurrentValue(IsEnabledProperty, IsSavable)",
                wrapper);
        }

        [Fact]
        public void PurchaseInvoice_BeginTransactionInsideTry()
        {
            string source = Read("PurchaseInvoicesPage.xaml.cs");
            string inner = Slice(source,
                "private async System.Threading.Tasks.Task<bool> SaveInvoiceInnerAsync()",
                "private void CancelEdit_Click");
            Assert.DoesNotContain(
                "using var transaction = _context.Database.BeginTransaction()",
                inner);
            Assert.Contains("IDbContextTransaction? transaction = null;",
                inner);
            AssertBefore(inner, "try\n            {",
                "transaction = _context.Database.BeginTransaction();");
            Assert.Contains("transaction?.Rollback();", inner);
            Assert.Contains("transaction?.Dispose();", inner);
        }

        [Fact]
        public void PurchaseInvoice_ClearedDateOrItemAmount_BlockedBeforeSave()
        {
            string source = Read("PurchaseInvoicesPage.xaml.cs");
            string helper = Slice(source,
                "private bool HasStaleInvoiceFieldText",
                "private async System.Threading.Tasks.Task<bool> SaveInvoiceInnerAsync()");
            Assert.Contains("InvoiceDatePicker.SelectedDate == null", helper);
            Assert.Contains("Validation.GetHasError(InvoiceDatePicker)",
                helper);
            Assert.Contains("nameof(PurchaseInvoiceItem.Quantity)", helper);
            Assert.Contains("nameof(PurchaseInvoiceItem.UnitPrice)", helper);
            Assert.Contains("Validation.GetHasError(textBox)", helper);
            Assert.Contains("string.IsNullOrWhiteSpace(textBox.Text)", helper);
            Assert.Contains("حتى لا تُحفظ بتاريخ سابق", helper);

            string inner = Slice(source,
                "private async System.Threading.Tasks.Task<bool> SaveInvoiceInnerAsync()",
                "private void CancelEdit_Click");
            // الفحص أول ما في الحفظ، قبل حساب الإجمالي وأي حفظ فعلي
            AssertBefore(inner, "HasStaleInvoiceFieldText",
                "CalculateTotalAmount();");
            AssertBefore(inner, "HasStaleInvoiceFieldText", "SaveChanges()");
        }

        // ===== 1+2: الخزينة الثلاثة =====

        [Theory]
        [InlineData("DirectWithdrawalWindow.xaml.cs",
            "SaveWithdrawalButton_Click", "SaveWithdrawalCoreAsync",
            "SaveWithdrawalButton", "WithdrawalDatePicker")]
        [InlineData("DirectTransferWindow.xaml.cs",
            "SaveTransferButton_Click", "SaveTransferCoreAsync",
            "SaveTransferButton", "TransferDatePicker")]
        [InlineData("DirectDepositWindow.xaml.cs",
            "SaveDepositButton_Click", "SaveDepositCoreAsync",
            "SaveDepositButton", "DepositDatePicker")]
        public void Treasury_SaveGuardBeforeAnyAwaitResetInFinally(
            string file, string click, string core,
            string saveButton, string datePicker)
        {
            string source = Read(file);
            string handler = Slice(source,
                $"private async void {click}",
                $"private async Task {core}");
            Assert.Contains("if (_isSaving) return;", handler);
            AssertBefore(handler, "_isSaving = true;", $"await {core}();");
            Assert.Contains($"{saveButton}.IsEnabled = false;", handler);
            Assert.Contains("CancelButton.IsEnabled = false;", handler);
            AssertBefore(handler, "finally", "_isSaving = false;");
            Assert.Contains($"{saveButton}.IsEnabled = true;", handler);
            Assert.Contains("CancelButton.IsEnabled = true;", handler);
            // لا ضبط متأخر للحارس بعد إنشاء المعاملة كما كان
            Assert.Equal(1, source.Split("_isSaving = true;").Length - 1);

            string body = Slice(source,
                $"private async Task {core}",
                "private void CancelButton_Click");
            // مسح المبلغ/التاريخ يُفحص قبل التحقق من القيمة القديمة
            // وقبل أي await (فحص الرصيد) أو حفظ
            Assert.Contains("string.IsNullOrWhiteSpace(AmountTextBox.Text)",
                body);
            Assert.Contains("Validation.GetHasError(AmountTextBox)", body);
            Assert.Contains($"{datePicker}.SelectedDate == null", body);
            Assert.Contains($"Validation.GetHasError({datePicker})", body);
            Assert.Contains("حتى لا يُحفظ بمبلغ سابق", body);
            Assert.Contains("حتى لا يُحفظ بتاريخ سابق", body);
            AssertBefore(body, "AmountTextBox.Text", "SaveChangesAsync");
            if (body.Contains("await GetAccountBalance"))
                AssertBefore(body, "AmountTextBox.Text",
                    "await GetAccountBalance");
        }

        // ===== 6: تكلفة مشتريات العميل =====

        [Fact]
        public void ClientCostOfPurchase_HidesIgnoredPaymentMethodList()
        {
            string source = Read("AccountsForm.xaml.cs");
            string branch = Slice(source,
                "else if (transactionType == \"تكلفة مشتريات\")",
                "private void IncomePaymentMethodComboBox_SelectionChanged");
            Assert.Contains(
                "PaymentMethodLabel.Visibility = Visibility.Collapsed;",
                branch);
            Assert.Contains(
                "ExpensePaymentMethodComboBox.Visibility = Visibility.Collapsed;",
                branch);
            Assert.Contains(
                "IncomePaymentMethodComboBox.Visibility = Visibility.Collapsed;",
                branch);
            Assert.Contains(
                "ExpensePaymentMethodComboBox.SelectedIndex = -1;", branch);
            Assert.DoesNotContain("Visibility.Visible", branch);

            // المصروفات تبقى تُظهر قائمة طريقة الدفع كما كانت
            string expenseBranch = Slice(source,
                "else if (transactionType == \"مصروفات\")",
                "else if (transactionType == \"تكلفة مشتريات\")");
            Assert.Contains(
                "ExpensePaymentMethodComboBox.Visibility = Visibility.Visible;",
                expenseBranch);
            Assert.Contains(
                "PaymentMethodLabel.Visibility = Visibility.Visible;",
                expenseBranch);
        }
    }
}
