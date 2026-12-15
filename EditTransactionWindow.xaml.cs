using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;
using SimpleAccountingAppNew.Models; // تأكد من إضافة هذا السطر للوصول إلى TransactionType

namespace SimpleAccountingAppNew
{
    public partial class EditTransactionWindow : Window
    {
        public Transaction EditedTransaction { get; private set; }

        public EditTransactionWindow(Transaction transaction)
        {
            InitializeComponent();
            EditedTransaction = transaction;

            // تهيئة ComboBox للنوع قبل تعيين القيمة المختارة
            // تم تحديث القائمة لتشمل كل الأنواع الممكنة
            // معاملات العميل لا يصح تحويلها لأنواع خزينة (إيداع/سحب/...) لأن ذلك
            // يُخرجها من رصيد العميل ويكسر مرآة الخزينة؛ القائمة مقصورة على
            // الأنواع الثلاثة التي تدخل في رصيد العميل، مع إبقاء النوع الحالي
            // ظاهرًا إن كان من خارجها حتى لا يتغير صامتًا عند الحفظ.
            var typeOptions = new List<string> { "واردات", "مصروفات", "تكلفة مشتريات" };
            TransactionTypeComboBox.ItemsSource = typeOptions;

            // Populate fields with current transaction data
            ItemTextBox.Text = transaction.Item;
            AmountTextBox.Text = transaction.Amount.ToString();
            DatePicker.SelectedDate = transaction.Date;
            NotesTextBox.Text = transaction.Notes;

            // تحويل قيمة الـ enum إلى string لعرضها في ComboBox
            string typeString = string.Empty;
            switch (transaction.Type)
            {
                case TransactionType.Income:
                    typeString = "واردات";
                    break;
                case TransactionType.Expense:
                    typeString = "مصروفات";
                    break;
                case TransactionType.CostOfPurchase:
                    typeString = "تكلفة مشتريات";
                    break;
                case TransactionType.TreasuryTransfer:
                    typeString = "تحويل خزينة";
                    break;
                case TransactionType.PettyCash:
                    typeString = "نثريات";
                    break;
                case TransactionType.Deposit:
                    typeString = "إيداع";
                    break;
                case TransactionType.Withdrawal:
                    typeString = "سحب";
                    break;
                case TransactionType.Transfer:
                    typeString = "تحويل";
                    break;
                case TransactionType.IssueCommitment:
                    typeString = "التزام";
                    break;
                case TransactionType.CustomerPayment:
                    typeString = "دفعة عميل";
                    break;
                case TransactionType.OfficeExpense:
                    typeString = "مصروفات مكتب";
                    break;
                case TransactionType.PaySupplier:
                    typeString = "دفع مورد";
                    break;
                case TransactionType.Other:
                    typeString = "أخرى";
                    break;
                case TransactionType.SupervisionFeeAccrual:
                    // لا تُعرض «أخرى» فتتحول صامتًا عند الحفظ؛
                    // AccountsForm يمنع فتحها أصلًا، وهذا دفاع ثانٍ.
                    typeString = "أتعاب إشراف مستحقة";
                    break;
                default:
                    typeString = "أخرى";
                    break;
            }
            if (!typeOptions.Contains(typeString))
                typeOptions.Add(typeString);
            TransactionTypeComboBox.SelectedValue = typeString;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(ItemTextBox.Text) || string.IsNullOrWhiteSpace(AmountTextBox.Text) || DatePicker.SelectedDate == null)
            {
                MessageBox.Show("الرجاء إدخال البند والمبلغ والتاريخ.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(AmountTextBox.Text, out decimal amount) || amount <= 0)
            {
                MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من صفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (DatePicker.SelectedDate.Value.Date > DateTime.Today &&
                MessageBox.Show("تاريخ المعاملة في المستقبل. هل تريد الحفظ بهذا التاريخ؟", "تأكيد التاريخ",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            // Update the original object directly
            EditedTransaction.Item = ItemTextBox.Text.Trim();
            EditedTransaction.Amount = amount;
            EditedTransaction.Date = DatePicker.SelectedDate.Value;
            EditedTransaction.Notes = NotesTextBox.Text;

            // ** الكود المصحح **
            // تحويل القيمة النصية من ComboBox إلى قيمة الـ enum الصحيحة
            string selectedTypeString = TransactionTypeComboBox.SelectedValue?.ToString() ?? string.Empty;
            switch (selectedTypeString)
            {
                case "واردات":
                    EditedTransaction.Type = TransactionType.Income;
                    break;
                case "مصروفات":
                    EditedTransaction.Type = TransactionType.Expense;
                    break;
                case "تكلفة مشتريات":
                    EditedTransaction.Type = TransactionType.CostOfPurchase;
                    break;
                case "تحويل خزينة":
                    EditedTransaction.Type = TransactionType.TreasuryTransfer;
                    break;
                case "نثريات":
                    EditedTransaction.Type = TransactionType.PettyCash;
                    break;
                case "إيداع":
                    EditedTransaction.Type = TransactionType.Deposit;
                    break;
                case "سحب":
                    EditedTransaction.Type = TransactionType.Withdrawal;
                    break;
                case "تحويل":
                    EditedTransaction.Type = TransactionType.Transfer;
                    break;
                case "التزام":
                    EditedTransaction.Type = TransactionType.IssueCommitment;
                    break;
                case "دفعة عميل":
                    EditedTransaction.Type = TransactionType.CustomerPayment;
                    break;
                case "مصروفات مكتب":
                    EditedTransaction.Type = TransactionType.OfficeExpense;
                    break;
                case "دفع مورد":
                    EditedTransaction.Type = TransactionType.PaySupplier;
                    break;
                case "أتعاب إشراف مستحقة":
                    EditedTransaction.Type = TransactionType.SupervisionFeeAccrual;
                    break;
                default:
                    // قيمة افتراضية في حالة عدم التطابق
                    EditedTransaction.Type = TransactionType.Other;
                    break;
            }

            DialogResult = true;
            this.Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            this.Close();
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // استخدام char.IsDigit و string.Contains(char) لتحسين الأداء وتجنب التحذير
            // استخدام StringComparison.Ordinal للحصول على مقارنة غير حساسة للثقافة
            e.Handled = !e.Text.All(c => char.IsDigit(c) || (c == '.' && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)));
        }
    }
}