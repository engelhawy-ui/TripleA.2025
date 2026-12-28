// تفاصيل العميل وسجل الحركات وبحثه والأرصدة ومسح الإدخال والتنقل.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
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

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // أرقام غربية/عربية وفاصلة آلاف وعلامة عشرية واحدة؛
            // القراءة الفعلية عبر MoneyTextParser عند الحفظ.
            string current = ((TextBox)sender).Text;
            bool hasDecimal = current.Contains('.') || current.Contains(',')
                || current.Contains('٫');
            e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '٬'
                || ((c == '.' || c == ',' || c == '٫') && !hasDecimal));
        }

        private void UpdateClientDetails(Client client)
        {
            PlotNumberTextBlock.Text = client.PieceNumber ?? string.Empty;
            NeighborhoodTextBlock.Text = client.NeighborhoodNumber ?? string.Empty;
            AdjacentTextBlock.Text = client.DistrictNumber ?? string.Empty;
            CityTextBlock.Text = CityDisplay(client.CityAndGovernorate);
            PlotNumberLabel.Text = $"رقم القطعة: {client.PieceNumber ?? string.Empty}";
            NeighborhoodLabel.Text = $"المجاورة: {client.NeighborhoodNumber ?? string.Empty}";
            AdjacentLabel.Text = $"الحي: {client.DistrictNumber ?? string.Empty}";
            CityLabel.Text = $"المدينة: {CityDisplay(client.CityAndGovernorate)}";
        }

        private void UpdateTransactionsDataGrid(int clientId)
        {
            _viewModel.AllClientTransactions.Clear();
            _viewModel.AllClientTransactions.AddRange(
                LoadClientTransactions(_context, clientId));
            ApplyTransactionSearch();
        }

        // خانة بحث موحدة لسجل معاملات العميل (بند 11): فلترة فورية
        // بنفس مطابقة البحث الشامل (تطبيع عربي) وعدّاد «X نتيجة» وزر
        // مسح. عرض فقط: الأرصدة وكشف الحساب يُحسبان من كل الحركات
        // في قاعدة البيانات ولا يتأثران بالفلترة.
        private static readonly TransactionTypeArabicConverter TransactionTypeDisplay =
            new TransactionTypeArabicConverter();

        private void ApplyTransactionSearch()
        {
            int shown = _viewModel.ApplyTransactionSearch(
                TransactionSearchBox?.Text,
                t => TransactionTypeDisplay.Convert(
                    t.Type, typeof(string), null,
                    CultureInfo.CurrentCulture) as string);
            if (TransactionSearchCountText != null)
                TransactionSearchCountText.Text = GlobalSearchService.ResultCountText(
                    shown, _viewModel.AllClientTransactions.Count);
        }

        private void TransactionSearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ApplyTransactionSearch();

        private void ClearTransactionSearchButton_Click(object sender, RoutedEventArgs e)
        {
            TransactionSearchBox.Clear(); // يطلق TextChanged فيعيد السجل كاملًا
            TransactionSearchBox.Focus();
        }

        private void CalculateBalances()
        {
            if (ClientComboBox.SelectedItem is Client selectedClient)
            {
                decimal totalIncome = _context.Transactions
                                                .Where(t => t.ClientId == selectedClient.ID && t.Type == TransactionType.Income)
                                                .Sum(t => t.Amount);
                decimal officeExpense = _context.Transactions
                                                .Where(t => t.ClientId == selectedClient.ID && (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase))
                                                .Sum(t => t.Amount);
                // أتعاب الإشراف المستحقة عن خامات دفعها العميل مباشرة:
                // تزيد المنصرف/المستحق على العميل بقيمة الأتعاب فقط —
                // قيمة الخامات نفسها لا تدخل وارد/منصرف الحساب إطلاقًا
                // (فاتورة حديد 100,000 بنسبة 10% تحرّك الرصيد 10,000 لا 100,000).
                // مرآة أتعاب أمر تغيير مكررة من جهازين تُحسب مرة
                // واحدة بالأقدم (دالة التصفية المشتركة — بند 7)
                decimal supervisionFees = FinancialSummaryService
                    .DeduplicateChangeOrderMirrors(_context.Transactions
                        .AsNoTracking()
                        .Where(t => t.ClientId == selectedClient.ID
                            && t.Type == TransactionType.SupervisionFeeAccrual)
                        .ToList())
                    .Sum(t => t.Amount);
                _viewModel.ApplyBalances(
                    totalIncome, officeExpense, supervisionFees);
                TotalIncome.Text = $"{_viewModel.TotalIncome:N2}";
                TotalExpense.Text = $"{_viewModel.TotalExpense:N2}";
                RemainingBalance.Text = $"{_viewModel.RemainingBalance:N2}";
                ClientBalance.Text = $"{_viewModel.RemainingBalance:N2}";
                if (_viewModel.SupervisionFeesNote != null)
                {
                    SupervisionFeesNote.Text =
                        _viewModel.SupervisionFeesNote;
                    SupervisionFeesNote.Visibility = Visibility.Visible;
                }
                else
                {
                    SupervisionFeesNote.Text = string.Empty;
                    SupervisionFeesNote.Visibility = Visibility.Collapsed;
                }
            }
        }

        // مسح حقول الإدخال بعد الحفظ مع إبقاء سياق الإدخال المتكرر
        // (النوع وطريقة الدفع والموظف والتاريخ)؛ المسح الكامل بلا
        // إبقاء يبقى متاحًا لغير ما بعد الحفظ.
        private void ClearInputFields(bool keepEntryContext = false)
        {
            if (!keepEntryContext)
            {
                TransactionTypeComboBox.SelectedIndex = -1;
                DatePicker.SelectedDate = DateTime.Today;
                IncomePaymentMethodComboBox.SelectedIndex = -1;
                ExpensePaymentMethodComboBox.SelectedIndex = -1;
                EmployeePettyCashComboBox.SelectedIndex = -1;
            }
            ItemTextBox.Clear();
            AmountTextBox.Clear();
            NotesTextBox.Clear();
            // الأصلي/السعر يُمسحان دائمًا حتى لا تتكرر دفعة
            // أجنبية بالقصور؛ اختيار العملة يبقى مع سياق
            // الإدخال، وبلا إبقاء يرجع للجنيه.
            OriginalAmountTextBox.Clear();
            ExchangeRateTextBox.Clear();
            _amountBeforeForeignCurrency = null;
            if (!keepEntryContext)
                ResetForeignCurrencyInputs();
            else
                RefreshForeignEquivalent();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            RequestRoute("home");
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            bool result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من أنك تريد الخروج؟", "تأكيد الخروج", yesText: "نعم، الخروج");
            if (result)
            {
                App.ShutdownApplication();
            }
        }
    }
}
