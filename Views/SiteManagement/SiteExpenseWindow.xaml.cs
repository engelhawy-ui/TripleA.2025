using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// نافذة إدخال/تعديل مصروف مشروع موقع أو مصروف عقد خدمة (v1.3.00).
    /// وضع المشروع: الربط بمرحلة نهائية إلزامي. وضع عقد الخدمة: بلا مرحلة.
    /// </summary>
    public partial class SiteExpenseWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteProjectExpenseService _expenseService;
        private readonly int? _projectId;
        private readonly int? _licenseContractId;
        private readonly SiteProjectExpense? _editing;
        private bool _isSaving;

        public SiteExpenseWindow(int projectId, SiteProjectExpense? editing = null)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _expenseService = new SiteProjectExpenseService(_context);
            _projectId = projectId;
            _editing = editing;
            Loaded += SiteExpenseWindow_Loaded;
        }

        public SiteExpenseWindow(int licenseContractId, bool isLicenseContract, SiteProjectExpense? editing = null)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _expenseService = new SiteProjectExpenseService(_context);
            _licenseContractId = licenseContractId;
            _editing = editing;
            StagePanel.Visibility = Visibility.Collapsed;
            Loaded += SiteExpenseWindow_Loaded;
        }

        private async void SiteExpenseWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_projectId.HasValue)
                {
                    var stages = await _context.SiteProjectStages
                        .Where(s => s.ProjectId == _projectId.Value)
                        .OrderBy(s => s.SortOrder)
                        .ToListAsync();
                    // المراحل النهائية فقط صالحة للربط
                    var leaves = SupervisionFeeService.GetLeafStages(stages);
                    StageComboBox.ItemsSource = leaves;
                }

                DatePicker.SelectedDate = DateTime.Today;
                KindComboBox.SelectedIndex = 0;
                PaidByComboBox.SelectedIndex = 0;

                if (_editing != null)
                {
                    Title = "تعديل مصروف";
                    DatePicker.SelectedDate = _editing.Date;
                    DescriptionTextBox.Text = _editing.Description;
                    CategoryComboBox.Text = _editing.Category;
                    AmountTextBox.Text = _editing.Amount.ToString(System.Globalization.CultureInfo.CurrentCulture);
                    KindComboBox.SelectedIndex = _editing.ExpenseKind == SiteExpenseKind.PassThrough ? 1 : 0;
                    IncludeInFeeBaseCheckBox.IsChecked = _editing.IncludeInFeeBase;
                    PaidByComboBox.SelectedIndex = _editing.PaidBy == SiteExpensePaidBy.ClientDirect ? 1 : 0;
                    PaymentMethodComboBox.Text = _editing.PaymentMethod;
                    NotesTextBox.Text = _editing.Notes ?? string.Empty;
                    if (_editing.StageId.HasValue)
                        StageComboBox.SelectedValue = _editing.StageId.Value;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل النافذة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void KindComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IncludeInFeeBaseCheckBox == null) return;
            // الافتراضي: النيابة لا تدخل أساس الأتعاب — ويبقى قابلًا للتعديل اليدوي لحالة شاذة
            IncludeInFeeBaseCheckBox.IsChecked = KindComboBox.SelectedIndex == 0;
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(DescriptionTextBox.Text))
                {
                    MessageBox.Show("البيان مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (!decimal.TryParse(AmountTextBox.Text, out var amount) || amount <= 0)
                {
                    MessageBox.Show("أدخل مبلغًا صحيحًا أكبر من صفر", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (_projectId.HasValue && StageComboBox.SelectedValue == null)
                {
                    MessageBox.Show("اختر المرحلة المرتبطة بالمصروف", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var expense = new SiteProjectExpense
                {
                    Id = _editing?.Id ?? 0,
                    SiteProjectId = _projectId,
                    LicenseContractId = _licenseContractId,
                    StageId = _projectId.HasValue ? StageComboBox.SelectedValue as int? : null,
                    Date = DatePicker.SelectedDate ?? DateTime.Today,
                    Description = DescriptionTextBox.Text.Trim(),
                    Category = CategoryComboBox.Text?.Trim() ?? string.Empty,
                    ExpenseKind = KindComboBox.SelectedIndex == 1 ? SiteExpenseKind.PassThrough : SiteExpenseKind.ProjectCost,
                    IncludeInFeeBase = IncludeInFeeBaseCheckBox.IsChecked ?? false,
                    PaidBy = PaidByComboBox.SelectedIndex == 1 ? SiteExpensePaidBy.ClientDirect : SiteExpensePaidBy.Office,
                    Amount = amount,
                    PaymentMethod = PaymentMethodComboBox.Text?.Trim() ?? string.Empty,
                    Notes = string.IsNullOrWhiteSpace(NotesTextBox.Text) ? null : NotesTextBox.Text.Trim()
                };

                if (_isSaving) return;
                _isSaving = true;
                if (_editing == null)
                    await _expenseService.CreateExpenseAsync(expense);
                else
                    await _expenseService.UpdateExpenseAsync(expense);

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                _isSaving = false;
                MessageBox.Show($"خطأ في حفظ المصروف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
