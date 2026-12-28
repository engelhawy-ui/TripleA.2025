// مسح الإدخال وتحميل المصروفات والإجماليات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class OfficeAccountsContent
    {

        // مسح حقول الإدخال؛ بعد الحفظ يُبقى سياق الإدخال المتكرر
        // (النوع والفئة وطريقة الدفع وصاحب العهدة والتاريخ) ويُمسح
        // الوصف والمبلغ والمستلم والملاحظات فقط. المسح الكامل
        // للإلغاء والتهيئة كما كان.
        private void ClearInputFields(bool keepEntryContext = false)
        {
            DescriptionTextBox.Clear();
            AmountTextBox.Clear();
            NotesTextBox.Clear();
            ReceiverOtherTextBox.Clear();
            ReceiverEmployeeComboBox.SelectedIndex = -1;
            if (keepEntryContext)
                return;
            DatePicker.SelectedDate = DateTime.Today;
            ExpenseTypeComboBox.SelectedValue = "مكتب";
            UpdateCategoriesBasedOnExpenseType();
            CategoryComboBox.SelectedIndex = 0;
            TreasuryAccountComboBox.SelectedIndex = -1;
            // عودة لوضع الإضافة: لا صاحب عهدة مختارًا ولا صاحب حالي
            // غير نشط باقيًا في القائمة لعهدة جديدة
            EmployeeAdvanceComboBox.SelectedItem = null;
            EmployeeAdvanceLabel.Visibility = Visibility.Collapsed;
            EmployeeAdvanceComboBox.Visibility = Visibility.Collapsed;
            RefreshCustodyEmployeeOptions();
        }

        private void EnableInputFields(bool enable)
        {
            DescriptionTextBox.IsEnabled = enable;
            AmountTextBox.IsEnabled = enable;
            DatePicker.IsEnabled = enable;
            ExpenseTypeComboBox.IsEnabled = enable;
            CategoryComboBox.IsEnabled = enable;
            TreasuryAccountComboBox.IsEnabled = enable;
            EmployeeAdvanceComboBox.IsEnabled = enable;
            NotesTextBox.IsEnabled = enable;
            ReceiverOtherTextBox.IsEnabled = enable;
            ReceiverEmployeeComboBox.IsEnabled = enable;
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var box = sender as TextBox;
            e.Handled = box == null || !IsAmountTextInputAllowed(
                box.Text, e.Text, box.SelectionStart, box.SelectionLength);
        }

        /// <summary>
        /// فلتر خانة مبلغ المصروف بنفس قارئ الحفظ
        /// (MoneyTextParser): أرقام عربية/غربية وفاصلة أو نقطة
        /// عشرية بلا اعتماد على ثقافة الجهاز. يُفحص النص
        /// المقترح بعد استبدال التحديد لا الإلحاق الأعمى،
        /// وتُمنع علامة عشرية ثانية تعيد تفسير الأولى
        /// («100,50» ثم نقطة تصبح 10050 عند القراءة).
        /// فواصل آلاف قائمة من تعبئة التعديل (N2) تبقى قابلة
        /// للكتابة حولها ما لم تُضف علامة عشرية جديدة.
        /// </summary>
        internal static bool IsAmountTextInputAllowed(
            string? current, string? input,
            int selectionStart, int selectionLength)
        {
            current ??= string.Empty;
            if (string.IsNullOrEmpty(input))
                return false;
            int start = Math.Clamp(selectionStart, 0, current.Length);
            int length = Math.Clamp(
                selectionLength, 0, current.Length - start);
            string proposed = current.Remove(start, length)
                .Insert(start, input);

            bool addsDecimalPoint = input.Any(
                c => c == '.' || c == '٫');
            bool addsComma = input.Contains(',');
            int decimalPoints = proposed.Count(
                c => c == '.' || c == '٫');
            int commas = proposed.Count(c => c == ',');
            if (decimalPoints > 1)
                return false;
            // نقطة/علامة عربية مع فاصلة قائمة: القراءة عندئذ
            // تعامل الفاصلة آلافًا فيتضخم المبلغ صامتًا.
            if ((addsDecimalPoint && commas > 0)
                || (addsComma && decimalPoints > 0))
                return false;
            // فواصل متعددة لا تُقبل إلا تجميع آلاف سليمًا
            // (1,234,567): فاصلة ثانية بعد فاصلة عشرية
            // («100,5,») تحوّلها القراءة إلى آلاف فيتضخم
            // المبلغ، والتجميع السليم وحده معناه آلاف فعلًا.
            if (addsComma && commas > 1)
            {
                string[] groups = proposed.Split(',');
                bool grouping = groups[0].Length is >= 1 and <= 3
                    && groups.All(g => g.All(char.IsDigit))
                    && groups.Skip(1).Take(groups.Length - 2)
                        .All(g => g.Length == 3)
                    && groups[^1].Length <= 3;
                if (!grouping)
                    return false;
            }
            return MoneyTextParser.TryParse(proposed).HasValue;
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            RequestRoute("home");
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        private void OfficeExpensesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isAddingOrEditing && OfficeExpensesDataGrid.SelectedItem is OfficeExpense exp)
            {
                FillFormFromExpense(exp);
            }
        }
    }
}
