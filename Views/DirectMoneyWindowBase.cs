// DirectMoneyWindowBase.cs
// القاعدة المشتركة حرفيًا لنوافذ المال المباشرة الثلاث
// (إيداع/تحويل/سحب): إشعار الخصائص، وحارس انشغال الحفظ،
// وفحص خانتي المبلغ والتاريخ قبل أي حفظ، والإلغاء، وفلتر
// إدخال المبلغ، وحساب رصيد حساب (تحويل/سحب) — كانت منسوخة
// بنفس النص في النوافذ الثلاث. كل نافذة تحتفظ بحقولها
// وقوائمها ومنطق معاملتها الخاص؛ جذر XAML لكل نافذة يجب أن
// يكون views:DirectMoneyWindowBase لا Window (الـpartial
// المولّد يأخذ قاعدته من الجذر، كدرس ShellHostedPage).
// الأنماط المشتركة في Styles/DirectMoneyWindowStyles.xaml.
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public abstract class DirectMoneyWindowBase
        : Window, INotifyPropertyChanged
    {
        private bool _isSaving;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged(
            [CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(
                this, new PropertyChangedEventArgs(propertyName));
        }

        /// <summary>
        /// حارس الانشغال يُضبط قبل أي await (فحص الرصيد مثلًا)
        /// ويُصفَّر في finally، مع تعطيل زري الحفظ والإلغاء
        /// أثناء الحفظ فلا يُحفظ مرتين ولا تُغلق النافذة منتصفه.
        /// </summary>
        protected async Task RunSaveGuardedAsync(
            Button saveButton, Button cancelButton,
            Func<Task> saveCoreAsync)
        {
            if (_isSaving) return;
            _isSaving = true;
            saveButton.IsEnabled = false;
            cancelButton.IsEnabled = false;
            try
            {
                await saveCoreAsync();
            }
            finally
            {
                _isSaving = false;
                saveButton.IsEnabled = true;
                cancelButton.IsEnabled = true;
            }
        }

        /// <summary>
        /// مسح خانة مربوطة لا يصفّر القيمة في النموذج (المبلغ
        /// decimal والتاريخ DateTime غير قابلين للفراغ) فيبقى
        /// الرقم/التاريخ القديم: افحص نص الخانة وSelectedDate
        /// الفعليين قبل أي حفظ حتى لا تُحفظ قيمة سابقة صامتة،
        /// ثم تأكيد التاريخ المستقبلي. dateLabel هو اسم التاريخ
        /// كما كان في رسالة كل نافذة (الإيداع/التحويل/السحب).
        /// </summary>
        protected bool ValidateAmountAndDate(
            TextBox amountTextBox, DatePicker datePicker,
            string dateLabel, DateTime date)
        {
            if (string.IsNullOrWhiteSpace(amountTextBox.Text)
                || Validation.GetHasError(amountTextBox))
            {
                AppDialogs.Show("خانة المبلغ فارغة أو غير صحيحة؛ أدخل المبلغ قبل الحفظ حتى لا يُحفظ بمبلغ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                amountTextBox.Focus();
                return false;
            }
            if (datePicker.SelectedDate == null
                || Validation.GetHasError(datePicker))
            {
                AppDialogs.Show($"خانة تاريخ {dateLabel} فارغة أو غير صحيحة؛ أدخل التاريخ قبل الحفظ حتى لا يُحفظ بتاريخ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                datePicker.Focus();
                return false;
            }
            if (date.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
                return false;
            return true;
        }

        protected void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close(); // إغلاق النافذة دون حفظ
        }

        // دالة للتحقق من أن الإدخال في مربع النص للمبلغ هو رقم فقط
        protected void AmountTextBox_PreviewTextInput(
            object sender, TextCompositionEventArgs e)
        {
            e.Handled = !ArabicInputLogic.IsAmountKeystroke(
                e.Text, ((TextBox)sender).Text);
        }

        // رصيد الحساب من خدمة الخزينة (حدود الطبقات: قاعدة
        // الواجهة لا تعرف AppDbContext؛ الاستعلام نفسه حرفيًا
        // في TreasuryBalanceService.GetAccountBalanceAsync)
        protected Task<decimal> GetAccountBalance(
            System.Linq.IQueryable<TreasuryTransaction> transactions,
            string accountToCheck) =>
            TreasuryBalanceService.GetAccountBalanceAsync(
                transactions, accountToCheck);
    }
}
