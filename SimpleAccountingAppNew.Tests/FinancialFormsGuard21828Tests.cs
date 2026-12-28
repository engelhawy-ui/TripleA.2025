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

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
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
            ReadPartialAware(RepoRoot(), parts);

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
            string source = Read("SupplierPaymentsContent.xaml.cs");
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
            string source = Read("SupplierPaymentsContent.xaml.cs");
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
            string source = Read("SupplierPaymentsContent.xaml.cs");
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
            string source = Read("PurchaseInvoicesContent.xaml.cs");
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
            string source = Read("PurchaseInvoicesContent.xaml.cs");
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
            string source = Read("PurchaseInvoicesContent.xaml.cs");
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
            // الحارس وفحص الخانتين موحّدان حرفيًا في قاعدة
            // نوافذ المال؛ النافذة تستدعيهما بزرّها ومنتقيها
            string handler = Slice(source,
                $"private async void {click}",
                $"private async Task {core}");
            Assert.Contains("await RunSaveGuardedAsync(", handler);
            Assert.Contains($"{saveButton}, CancelButton, {core}", handler);
            string guard = Slice(
                Read("Views", "DirectMoneyWindowBase.cs"),
                "protected async Task RunSaveGuardedAsync(",
                "protected bool ValidateAmountAndDate(");
            Assert.Contains("if (_isSaving) return;", guard);
            AssertBefore(guard, "_isSaving = true;",
                "await saveCoreAsync();");
            Assert.Contains("saveButton.IsEnabled = false;", guard);
            Assert.Contains("cancelButton.IsEnabled = false;", guard);
            AssertBefore(guard, "finally", "_isSaving = false;");
            Assert.Contains("saveButton.IsEnabled = true;", guard);
            Assert.Contains("cancelButton.IsEnabled = true;", guard);
            // لا ضبط متأخر للحارس بعد إنشاء المعاملة كما كان
            Assert.Equal(0, source.Split("_isSaving = true;").Length - 1);

            string body = Slice(source,
                $"private async Task {core}",
                "SaveChangesAsync");
            // مسح المبلغ/التاريخ يُفحص قبل التحقق من القيمة القديمة
            // وقبل أي await (فحص الرصيد) أو حفظ
            Assert.Contains("if (!ValidateAmountAndDate(", body);
            Assert.Contains($"AmountTextBox, {datePicker}", body);
            string validate = Slice(
                Read("Views", "DirectMoneyWindowBase.cs"),
                "protected bool ValidateAmountAndDate(",
                "protected void CancelButton_Click");
            Assert.Contains(
                "string.IsNullOrWhiteSpace(amountTextBox.Text)", validate);
            Assert.Contains("Validation.GetHasError(amountTextBox)",
                validate);
            Assert.Contains("datePicker.SelectedDate == null", validate);
            Assert.Contains("Validation.GetHasError(datePicker)", validate);
            Assert.Contains("حتى لا يُحفظ بمبلغ سابق", validate);
            Assert.Contains("حتى لا يُحفظ بتاريخ سابق", validate);
            AssertBefore(body, "ValidateAmountAndDate", "SaveChangesAsync");
            if (body.Contains("await GetAccountBalance"))
                AssertBefore(body, "ValidateAmountAndDate",
                    "await GetAccountBalance");
        }

        // ===== 6: تكلفة مشتريات العميل =====

        [Fact]
        public void ClientCostOfPurchase_HidesIgnoredPaymentMethodList()
        {
            string source = Read("AccountsContent.xaml.cs");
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
