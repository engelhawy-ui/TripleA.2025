using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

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
        private readonly System.Action _attachDraft;

        public SiteExpenseWindow(int projectId, SiteProjectExpense? editing = null)
        {
            InitializeComponent();
            _context = AppDbContextFactory.Default.CreateDbContext();
            _expenseService = new SiteProjectExpenseService(_context);
            _projectId = projectId;
            _editing = editing;
            Loaded += SiteExpenseWindow_Loaded;
            // مسودة مصروف بمفتاح الكيان: تعديل برقمه، وجديد
            // بمشروعه/عقده؛ الربط بعد اكتمال التعبئة غير
            // المتزامنة حتى لا تُلتقط لقطة قبل ملء القوائم.
            _attachDraft = FormDraftAutosave.AttachToWindow(
                this, nameof(SiteExpenseWindow),
                () => _editing is not null
                    ? $"expense-{_editing.Id}"
                    : _projectId.HasValue
                        ? $"new-project-{_projectId.Value}"
                        : $"new-license-{_licenseContractId}",
                attachOnLoaded: false);
        }

        public SiteExpenseWindow(int licenseContractId, bool isLicenseContract, SiteProjectExpense? editing = null)
        {
            InitializeComponent();
            _context = AppDbContextFactory.Default.CreateDbContext();
            _expenseService = new SiteProjectExpenseService(_context);
            _licenseContractId = licenseContractId;
            _editing = editing;
            StagePanel.Visibility = Visibility.Collapsed;
            FeeItemPanel.Visibility = Visibility.Collapsed;
            Loaded += SiteExpenseWindow_Loaded;
            // مسودة مصروف بمفتاح الكيان: تعديل برقمه، وجديد
            // بمشروعه/عقده؛ الربط بعد اكتمال التعبئة غير
            // المتزامنة حتى لا تُلتقط لقطة قبل ملء القوائم.
            _attachDraft = FormDraftAutosave.AttachToWindow(
                this, nameof(SiteExpenseWindow),
                () => _editing is not null
                    ? $"expense-{_editing.Id}"
                    : _projectId.HasValue
                        ? $"new-project-{_projectId.Value}"
                        : $"new-license-{_licenseContractId}",
                attachOnLoaded: false);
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

                    // بنود أتعاب عقد المشروع: النشطة + بند المصروف الحالي إن عُطّل
                    var project = await _context.SiteProjects
                        .FirstOrDefaultAsync(p => p.Id == _projectId.Value);
                    if (project?.SupervisionContractId.HasValue == true)
                    {
                        var feeService = new SupervisionFeeService(_context);
                        var contract = await _context.ProfessionalSupervisionContracts
                            .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
                        if (contract?.EffectiveKind == SupervisionContractKind.Percentage)
                            await feeService.EnsureFeeItemsAsync(contract, isNewContract: false);
                        var items = (await feeService.GetFeeItemsAsync(project.SupervisionContractId.Value))
                            .Where(i => i.IsActive || i.Id == _editing?.FeeItemId)
                            .ToList();
                        // خيار «بدون بند» أولًا: لا أتعاب على هذا المصروف
                        items.Insert(0, new SupervisionFeeItem
                        {
                            Id = 0, Name = "بدون بند أتعاب", Percentage = 0m
                        });
                        FeeItemComboBox.ItemsSource = items;
                        if (_editing?.FeeItemId.HasValue == true)
                        {
                            FeeItemComboBox.SelectedValue = _editing.FeeItemId.Value;
                        }
                        else if (_editing == null)
                        {
                            // افتراضيًا مصروف الموقع على بند التشطيب
                            var finishing = items.FirstOrDefault(
                                i => i.IsActive && i.Kind == SupervisionFeeItemKind.Finishing)
                                ?? items.FirstOrDefault(
                                    i => i.IsActive && i.Kind == SupervisionFeeItemKind.Legacy);
                            if (finishing != null)
                                FeeItemComboBox.SelectedValue = finishing.Id;
                        }
                        else
                        {
                            FeeItemComboBox.SelectedValue = 0;
                        }
                    }
                }

                // تاريخ المصروف مطلوب ويختاره المستخدم صراحة —
                // لا تعبئة صامتة بتاريخ اليوم (التعديل يعرض تاريخه)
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
                _attachDraft();
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل نافذة مصروف الموقع", ex.InnerException ?? ex);
            }
        }

        private void KindComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IncludeInFeeBaseCheckBox == null) return;
            // الافتراضي: تكلفة المشروع تدخل أساس بندها؛ النيابة تدخل
            // فقط إن اختير لها بند أتعاب (فرش نيابة عن العميل مثلًا)
            bool explicitNone = FeeItemComboBox?.SelectedValue is int sel && sel == 0;
            IncludeInFeeBaseCheckBox.IsChecked = !explicitNone
                && (KindComboBox.SelectedIndex == 0
                    || (FeeItemComboBox?.SelectedValue is int id && id > 0));
        }

        private void FeeItemComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FeeItemBasisText == null) return;
            var item = FeeItemComboBox.SelectedItem as SupervisionFeeItem;
            FeeItemBasisText.Visibility = item?.Kind == SupervisionFeeItemKind.Furnishing
                ? Visibility.Visible : Visibility.Collapsed;
            if (IncludeInFeeBaseCheckBox != null && item != null)
            {
                // «بدون بند أتعاب» قصد صريح: لا أساس أتعاب،
                // وخانة الأساس معطلة حتى لا تناقض الاختيار
                bool explicitNone = item.Id == 0;
                IncludeInFeeBaseCheckBox.IsEnabled = !explicitNone;
                IncludeInFeeBaseCheckBox.IsChecked = !explicitNone;
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isSaving) return;
            _isSaving = true;
            try
            {
                if (!DatePicker.SelectedDate.HasValue)
                {
                    AppDialogs.Show("تاريخ المصروف مطلوب — اختر التاريخ صراحة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (string.IsNullOrWhiteSpace(DescriptionTextBox.Text))
                {
                    AppDialogs.Show("البيان مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (!decimal.TryParse(AmountTextBox.Text, out var amount) || amount <= 0)
                {
                    AppDialogs.Show("أدخل مبلغًا صحيحًا أكبر من صفر", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (_projectId.HasValue && StageComboBox.SelectedValue == null)
                {
                    AppDialogs.Show("اختر المرحلة المرتبطة بالمصروف", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var expense = new SiteProjectExpense
                {
                    Id = _editing?.Id ?? 0,
                    SiteProjectId = _projectId,
                    LicenseContractId = _licenseContractId,
                    StageId = _projectId.HasValue ? StageComboBox.SelectedValue as int? : null,
                    Date = DatePicker.SelectedDate.Value,
                    Description = DescriptionTextBox.Text.Trim(),
                    Category = CategoryComboBox.Text?.Trim() ?? string.Empty,
                    ExpenseKind = KindComboBox.SelectedIndex == 1 ? SiteExpenseKind.PassThrough : SiteExpenseKind.ProjectCost,
                    FeeItemId = FeeItemComboBox.SelectedValue is int feeItemId && feeItemId > 0
                        ? feeItemId : null,
                    // اختيار «بدون بند أتعاب» (القيمة 0 في القائمة)
                    // قصد صريح يمنع الإسناد التلقائي لبند التشطيب
                    ExplicitlyNoFeeItem = FeeItemComboBox.SelectedValue is int chosen && chosen == 0,
                    IncludeInFeeBase = !(FeeItemComboBox.SelectedValue is int chosenItem && chosenItem == 0)
                        && (IncludeInFeeBaseCheckBox.IsChecked ?? false),
                    PaidBy = PaidByComboBox.SelectedIndex == 1 ? SiteExpensePaidBy.ClientDirect : SiteExpensePaidBy.Office,
                    Amount = amount,
                    PaymentMethod = PaymentMethodComboBox.Text?.Trim() ?? string.Empty,
                    Notes = string.IsNullOrWhiteSpace(NotesTextBox.Text) ? null : NotesTextBox.Text.Trim()
                };

                // تحذير مطابقة: نفس المشتريات قد تكون فاتورة شراء
                // مسجلة — تسجيلها مصروفًا أيضًا يضاعف الأتعاب والاسترداد
                if (_projectId.HasValue && expense.FeeItemId.HasValue)
                {
                    var project = await _context.SiteProjects
                        .FirstOrDefaultAsync(p => p.Id == _projectId.Value);
                    if (project != null)
                    {
                        var duplicates = await new SupervisionFeeService(_context)
                            .FindPotentialDuplicateInvoicesAsync(
                                project.ClientId, _projectId, expense.Date, expense.Amount);
                        if (duplicates.Count > 0
                            && !SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                                $"يوجد {duplicates.Count} فاتورة شراء بنفس التاريخ والمبلغ لهذا المشروع/العميل:\n" +
                                $"فاتورة رقم {duplicates[0].InvoiceNumber} — {duplicates[0].TotalAmount:N2} ج.م بتاريخ {duplicates[0].InvoiceDate:yyyy-MM-dd}.\n\n" +
                                "إن كانت هي نفس المشتريات، فحفظ المصروف أيضًا قد يضاعف الأتعاب والاسترداد. هل تؤكد أنها مشتريات مختلفة وتريد الحفظ؟",
                                "احتمال ازدواج تسجيل"))
                        {
                            return;
                        }
                    }
                }

                if (_editing == null)
                    await _expenseService.CreateExpenseAsync(expense);
                else
                    await _expenseService.UpdateExpenseAsync(expense);

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ المصروف", ex.InnerException ?? ex);
            }
            finally
            {
                _isSaving = false;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
