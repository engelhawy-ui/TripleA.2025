using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;

namespace SimpleAccountingAppNew
{
    public partial class EditOfficeExpenseWindow : Window
    {
        public OfficeExpense EditedOfficeExpense { get; private set; }

        public EditOfficeExpenseWindow(OfficeExpense officeExpense)
        {
            InitializeComponent();
            EditedOfficeExpense = officeExpense; // Keep a reference to the original object

            // تهيئة ComboBoxes
            ExpenseTypeComboBox.ItemsSource = new List<string> { "مكتب", "شخصي" };
            PaymentMethodComboBox.ItemsSource = new List<string> { "كاش", "فيزا", "محفظة", "عهدة", "تحويل بنكي" };

            // تحديث الفئات بناءً على النوع
            UpdateCategoriesBasedOnExpenseType();

            // Populate fields with current transaction data
            DescriptionTextBox.Text = officeExpense.Description;
            AmountTextBox.Text = officeExpense.Amount.ToString();
            DatePicker.SelectedDate = officeExpense.Date;
            NotesTextBox.Text = officeExpense.Notes;
            ExpenseTypeComboBox.SelectedValue = officeExpense.ExpenseType;
            CategoryComboBox.SelectedValue = officeExpense.Category;
            PaymentMethodComboBox.SelectedValue = officeExpense.PaymentMethod;

            // تغيير الفئات عند تغيير النوع
            ExpenseTypeComboBox.SelectionChanged += ExpenseTypeComboBox_SelectionChanged;
        }

        private void ExpenseTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateCategoriesBasedOnExpenseType();
        }

        private void UpdateCategoriesBasedOnExpenseType()
        {
            string expenseType = ExpenseTypeComboBox.SelectedValue?.ToString() ?? "مكتب";

            if (expenseType == "مكتب")
            {
                CategoryComboBox.ItemsSource = new List<string> { "رواتب الموظفين", "إيجار", "فواتير (كهرباء، مياه، إنترنت)", "لوازم مكتبية", "صيانة", "نفقات تسويق", "ضرائب ورسوم", "أخرى" };
            }
            else if (expenseType == "شخصي")
            {
                CategoryComboBox.ItemsSource = new List<string> { "أكل", "نقل", "ملابس", "فواتير منزلية", "صحة", "تعليم", "ترفيه", "أخرى" };
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(DescriptionTextBox.Text) || string.IsNullOrWhiteSpace(AmountTextBox.Text) || DatePicker.SelectedDate == null || ExpenseTypeComboBox.SelectedItem == null || CategoryComboBox.SelectedItem == null || PaymentMethodComboBox.SelectedItem == null)
            {
                MessageBox.Show("الرجاء إدخال جميع البيانات المطلوبة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(AmountTextBox.Text, out decimal amount))
            {
                MessageBox.Show("الرجاء إدخال مبلغ صحيح.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Update the original object directly
            EditedOfficeExpense.Description = DescriptionTextBox.Text;
            EditedOfficeExpense.Amount = amount;
            EditedOfficeExpense.Date = DatePicker.SelectedDate.Value;
            EditedOfficeExpense.Notes = NotesTextBox.Text;
            EditedOfficeExpense.ExpenseType = ExpenseTypeComboBox.SelectedValue?.ToString() ?? "مكتب";
            EditedOfficeExpense.Category = CategoryComboBox.SelectedValue?.ToString() ?? "أخرى";
            EditedOfficeExpense.PaymentMethod = PaymentMethodComboBox.SelectedValue?.ToString() ?? "كاش";

            DialogResult = true; // Indicate success
            this.Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false; // Indicate cancellation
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
