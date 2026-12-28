// اختيار العميل ونوع الحركة وطريقة الدفع والعملة الأجنبية.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AccountsContent
    {

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ClientComboBox.SelectedItem is Client selectedClient)
            {
                UpdateClientDetails(selectedClient);
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
            }
            else
            {
                // أثناء بحث بلا تطابق يزول الاختيار؛ لا تبقَ بيانات/أرصدة
                // العميل السابق معروضة كأنها للبحث الحالي.
                PlotNumberTextBlock.Text = string.Empty;
                NeighborhoodTextBlock.Text = string.Empty;
                AdjacentTextBlock.Text = string.Empty;
                CityTextBlock.Text = string.Empty;
                PlotNumberLabel.Text = "رقم القطعة: ";
                NeighborhoodLabel.Text = "المجاورة: ";
                AdjacentLabel.Text = "الحي: ";
                CityLabel.Text = "المدينة: ";
                _viewModel.ClearClientData();
                if (TransactionSearchCountText != null)
                    TransactionSearchCountText.Text =
                        GlobalSearchService.ResultCountText(0, 0);
                TotalIncome.Text = string.Empty;
                TotalExpense.Text = string.Empty;
                RemainingBalance.Text = string.Empty;
                ClientBalance.Text = string.Empty;
                SupervisionFeesNote.Text = string.Empty;
                SupervisionFeesNote.Visibility = Visibility.Collapsed;
            }
        }

        private void TransactionTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // غير الوارد بالجنيه دائمًا: تُخفى العملة وتُرجع
            // للجنيه وتمسح مدخلاتها حتى لا تلتصق دفعة أجنبية
            // بمصروف/تكلفة لا تدعمها هذه الموجة.
            CurrencyLabel.Visibility = Visibility.Collapsed;
            CurrencyComboBox.Visibility = Visibility.Collapsed;
            ResetForeignCurrencyInputs();
            IncomePaymentMethodComboBox.Visibility = Visibility.Collapsed;
            ExpensePaymentMethodComboBox.Visibility = Visibility.Collapsed;
            PaymentMethodLabel.Visibility = Visibility.Collapsed;
            EmployeeLabel.Visibility = Visibility.Collapsed;
            EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
            EmployeePettyCashComboBox.SelectedIndex = -1;
            if (TransactionTypeComboBox.SelectedItem is ComboBoxItem selectedItem)
            {
                string transactionType = selectedItem.Content?.ToString() ?? string.Empty;
                if (transactionType == "واردات")
                {
                    PaymentMethodLabel.Visibility = Visibility.Visible;
                    IncomePaymentMethodComboBox.Visibility = Visibility.Visible;
                    ExpensePaymentMethodComboBox.SelectedIndex = -1;
                    // عملة الدفع لدفع العميل الوارد فقط
                    CurrencyLabel.Visibility = Visibility.Visible;
                    CurrencyComboBox.Visibility = Visibility.Visible;
                    UpdateForeignCurrencyVisibility();
                }
                else if (transactionType == "مصروفات")
                {
                    PaymentMethodLabel.Visibility = Visibility.Visible;
                    ExpensePaymentMethodComboBox.Visibility = Visibility.Visible;
                    IncomePaymentMethodComboBox.SelectedIndex = -1;
                }
                else if (transactionType == "تكلفة مشتريات")
                {
                    // طريقة الدفع مهملة في تكلفة المشتريات (الحفظ
                    // يثبّتها «فاتورة مشتريات» بلا مرآة خزينة): تُخفى
                    // القائمة واسمها ويُمسح أي اختيار سابق حتى لا
                    // يظن المستخدم أن اختياره سيُحفظ أو يؤثر
                    PaymentMethodLabel.Visibility = Visibility.Collapsed;
                    IncomePaymentMethodComboBox.Visibility = Visibility.Collapsed;
                    ExpensePaymentMethodComboBox.Visibility = Visibility.Collapsed;
                    IncomePaymentMethodComboBox.SelectedIndex = -1;
                    ExpensePaymentMethodComboBox.SelectedIndex = -1;
                    EmployeeLabel.Visibility = Visibility.Collapsed;
                    EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
                }
            }
        }

        // «عهدة» واردة كانت (عميل دفع لموظف) أم مصروفة (صرف من
        // عهدة موظف) تظهر قائمة الموظف صاحب العهدة، وأي طريقة
        // أخرى تخفيها وتمسح اختيارها حتى لا يلتصق موظف بحركة
        // كاش/بنك/محفظة. فرض الاختيار نفسه عند الحفظ في
        // AddTransactionCoreAsync.
        private void IncomePaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateEmployeeVisibilityForPaymentMethod(
                IncomePaymentMethodComboBox);

        private void ExpensePaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateEmployeeVisibilityForPaymentMethod(
                ExpensePaymentMethodComboBox);

        private void UpdateEmployeeVisibilityForPaymentMethod(ComboBox paymentMethodComboBox)
        {
            string? method = (paymentMethodComboBox.SelectedItem as ComboBoxItem)
                ?.Content?.ToString();
            if (ClientCustodyPaymentLogic.RequiresEmployee(method))
            {
                EmployeeLabel.Visibility = Visibility.Visible;
                EmployeePettyCashComboBox.Visibility = Visibility.Visible;
            }
            else
            {
                EmployeeLabel.Visibility = Visibility.Collapsed;
                EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
                EmployeePettyCashComboBox.SelectedIndex = -1;
            }
        }

        // ---------- دفع عميل بعملة أخرى ----------
        // الواجهة تجمع العملة والمبلغ الأصلي وسعر الصرف الصريح
        // فقط؛ التحقق والحساب والتقريب في
        // ForeignCurrencyPaymentLogic، وخانة المبلغ تعرض
        // المعادل بالجنيه مقفلًا حتى لا يُحرَّر رقم ويُحفظ آخر.

        private string SelectedCurrencyCode() =>
            CurrencyComboBox.SelectedValue as string
            ?? ForeignCurrencyPaymentLogic.BaseCurrencyCode;

        private bool IsForeignPaymentSelected() =>
            ForeignCurrencyPaymentLogic.IsForeignCurrency(
                SelectedCurrencyCode());

        private void CurrencyComboBox_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (IsForeignPaymentSelected()
                && _amountBeforeForeignCurrency == null
                && !AmountTextBox.IsReadOnly)
                _amountBeforeForeignCurrency = AmountTextBox.Text;
            UpdateForeignCurrencyVisibility();
        }

        private void ForeignCurrencyInput_TextChanged(
            object sender, TextChangedEventArgs e) =>
            RefreshForeignEquivalent();

        private void UpdateForeignCurrencyVisibility()
        {
            bool foreign = IsForeignPaymentSelected()
                && CurrencyComboBox.Visibility == Visibility.Visible;
            ForeignCurrencyPanel.Visibility = foreign
                ? Visibility.Visible : Visibility.Collapsed;
            AmountTextBox.IsReadOnly = foreign;
            AmountLabel.Content = foreign ? "المعادل (ج.م):" : "المبلغ (ج.م):";
            if (foreign)
                RefreshForeignEquivalent();
        }

        // المعادل الحي: أصلي × سعر صريح مقربًا لقرشين، أو سبب
        // النقص صراحةً وخانة مبلغ فارغة فلا يُحفظ رقم وهمي.
        private void RefreshForeignEquivalent()
        {
            if (!IsForeignPaymentSelected())
                return;
            if (TryResolveForeignPayment(out var payment, out string? error)
                && payment != null)
            {
                AmountTextBox.Text = payment.AmountEgp.ToString(
                    "0.00", CultureInfo.InvariantCulture);
                ForeignEquivalentText.Text =
                    ForeignCurrencyPaymentLogic.Describe(payment) +
                    " — يُقيد المعادل بالجنيه في حساب العميل والخزينة.";
            }
            else
            {
                AmountTextBox.Text = string.Empty;
                ForeignEquivalentText.Text = error
                    ?? "المعادل بالجنيه يظهر بعد إدخال المبلغ الأصلي وسعر الصرف.";
            }
        }

        private bool TryResolveForeignPayment(
            out ForeignCurrencyPaymentLogic.ForeignPayment? payment,
            out string? error)
        {
            payment = null;
            error = null;
            if (!IsForeignPaymentSelected())
                return true;
            return ForeignCurrencyPaymentLogic.TryCreate(
                SelectedCurrencyCode(),
                MoneyTextParser.TryParse(OriginalAmountTextBox.Text),
                ForeignCurrencyPaymentLogic.TryParseExchangeRate(
                    ExchangeRateTextBox.Text),
                out payment, out error);
        }

        // إرجاع النموذج للجنيه: مسح الأصلي/السعر واستعادة مبلغ
        // الجنيه المكتوب قبل التبديل إن وُجد.
        private void ResetForeignCurrencyInputs()
        {
            bool wasForeign = IsForeignPaymentSelected();
            OriginalAmountTextBox.Clear();
            ExchangeRateTextBox.Clear();
            ForeignCurrencyPanel.Visibility = Visibility.Collapsed;
            AmountTextBox.IsReadOnly = false;
            AmountLabel.Content = "المبلغ (ج.م):";
            if (wasForeign)
            {
                CurrencyComboBox.SelectedValue =
                    ForeignCurrencyPaymentLogic.BaseCurrencyCode;
                AmountTextBox.Text = _amountBeforeForeignCurrency
                    ?? string.Empty;
            }
            _amountBeforeForeignCurrency = null;
        }
    }
}
