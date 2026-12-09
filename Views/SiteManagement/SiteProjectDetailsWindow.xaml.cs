using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteProjectDetailsWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteProjectService _projectService;
        private readonly SiteStageService _stageService;
        private readonly SiteDailyLogService _dailyLogService;
        private readonly SiteAttachmentService _attachmentService;
        // [W3] سياق مستقل لتبويب المصروفات والأتعاب حتى لا تتعارض الكيانات المتعقَّبة مع نوافذ الإدخال (لكل نافذة سياقها)
        private readonly AppDbContext _tabContext;
        private readonly SiteProjectExpenseService _expenseService;
        private readonly SupervisionFeeService _feeService;
        private bool _isSavingStageFee;
        private SiteProject _project = null!;
        private int _projectId;

        public SiteProjectDetailsWindow(int projectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _projectService = new SiteProjectService(_context);
            _stageService = new SiteStageService(_context);
            _dailyLogService = new SiteDailyLogService(_context);
            _attachmentService = new SiteAttachmentService(_context);
            _tabContext = new AppDbContext();
            _expenseService = new SiteProjectExpenseService(_tabContext);
            _feeService = new SupervisionFeeService(_tabContext);
            _projectId = projectId;

            Loaded += SiteProjectDetailsWindow_Loaded;
        }

        private async void SiteProjectDetailsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadProjectAsync();
        }

        private async Task LoadProjectAsync()
        {
            try
            {
                // [W3] تفريغ المتعقِّب حتى تنعكس التعديلات المحفوظة عبر سياقات أخرى (نوافذ الإدخال/تبويب الأتعاب)
                _context.ChangeTracker.Clear();
                _project = await _projectService.GetProjectByIdAsync(_projectId);
                if (_project == null)
                {
                    MessageBox.Show("المشروع غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    Close();
                    return;
                }

                // تحديث معلومات الرأس
                ProjectNameText.Text = _project.ProjectName;
                ProjectCodeText.Text = _project.ProjectCode;
                ClientNameText.Text = _project.Client.OwnerName;
                StatusText.Text = _project.Status;
                ProgressText.Text = $"{_project.ProgressPercentage:F1}%";
                EngineerText.Text = _project.ResponsibleEngineer?.Name ?? "غير محدد";

                // تحديث ملخص المشروع
                SummaryProgressText.Text = $"{_project.ProgressPercentage:F1}%";
                SummaryProgressBar.Value = (double)_project.ProgressPercentage;

                if (_project.PlannedStartDate.HasValue && _project.PlannedEndDate.HasValue)
                {
                    var plannedDuration = (_project.PlannedEndDate.Value - _project.PlannedStartDate.Value).Days;
                    PlannedDurationText.Text = $"{plannedDuration} يوم";
                }

                // تحديث إحصائيات المراحل
                var completedStages = _project.Stages.Count(s => s.Status == "مكتملة");
                var inProgressStages = _project.Stages.Count(s => s.Status == "قيد التنفيذ");
                var delayedStages = _project.Stages.Count(s => _stageService.CalculateStageDelay(s) > 0);

                CompletedStagesText.Text = completedStages.ToString();
                InProgressStagesText.Text = inProgressStages.ToString();
                DelayedStagesText.Text = delayedStages.ToString();

                PlannedEndDateText.Text = _project.PlannedEndDate?.ToString("yyyy-MM-dd") ?? "—";
                LastUpdatedText.Text = _project.UpdatedAt?.ToString("yyyy-MM-dd HH:mm") ?? "—";

                // تحميل المراحل
                StagesItemsControl.ItemsSource = _project.Stages.OrderBy(s => s.SortOrder).ToList();

                // تحميل اليوميات
                var dailyLogs = await _dailyLogService.GetProjectDailyLogsAsync(_projectId);
                DailyLogsItemsControl.ItemsSource = dailyLogs;

                // تحميل المرفقات
                var attachments = await _attachmentService.GetProjectAttachmentsAsync(_projectId);
                AttachmentsItemsControl.ItemsSource = attachments;

                // تحميل الملاحظات
                NotesItemsControl.ItemsSource = _project.Notes.OrderByDescending(n => n.CreatedAt).ToList();

                // تحميل سجل التعديلات
                AuditLogsItemsControl.ItemsSource = _project.AuditLogs.OrderByDescending(a => a.PerformedAt).ToList();

                // تحميل تبويب مصروفات المشروع والأتعاب
                await LoadExpensesAndFeesAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل المشروع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void StartStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int stageId)
            {
                try
                {
                    await _stageService.StartStageAsync(stageId);
                    await LoadProjectAsync();
                    MessageBox.Show("تم بدء المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void CompleteStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int stageId)
            {
                try
                {
                    await _stageService.CompleteStageAsync(stageId);
                    await LoadProjectAsync();
                    MessageBox.Show("تم إنهاء المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void PauseStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int stageId)
            {
                try
                {
                    var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب التوقف:", "توقف المرحلة", "");
                    if (!string.IsNullOrEmpty(reason))
                    {
                        await _stageService.PauseStageAsync(stageId, reason);
                        await LoadProjectAsync();
                        MessageBox.Show("تم تسجيل التوقف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void AddStageButton_Click(object sender, RoutedEventArgs e)
        {
            var addStageWindow = new AddStageWindow(_projectId);
            if (addStageWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private void AddFromTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("إضافة من قالب - قيد التطوير", "معلومات", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void AddDailyLogButton_Click(object sender, RoutedEventArgs e)
        {
            var addDailyLogWindow = new AddDailyLogWindow(_projectId);
            if (addDailyLogWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void AddAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            var addAttachmentWindow = new AddAttachmentWindow(_projectId);
            if (addAttachmentWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void AddNoteButton_Click(object sender, RoutedEventArgs e)
        {
            var addNoteWindow = new AddNoteWindow(_projectId);
            if (addNoteWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e)
        {
            var editWindow = new CreateSiteProjectWindow(_project);
            if (editWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void ArchiveButton_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("هل أنت متأكد من أرشفة هذا المشروع؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    await _projectService.ArchiveProjectAsync(_projectId);
                    MessageBox.Show("تم أرشفة المشروع بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadProjectAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            // فتح نافذة التقارير مع تحديد المشروع الحالي
            var reportsWindow = new SiteReportsWindow();
            reportsWindow.Owner = this;
            reportsWindow.ShowDialog();
        }

        private void OpenAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            string? filePath = null;

            // محاولة الحصول على مسار الملف من أي عنصر
            if (sender is Button button && button.Tag is string buttonPath)
            {
                filePath = buttonPath;
            }
            else if (sender is Border border && border.Tag is string borderPath)
            {
                filePath = borderPath;
            }
            else if (sender is Image image && image.Tag is string imagePath)
            {
                filePath = imagePath;
            }

            if (!string.IsNullOrEmpty(filePath))
            {
                try
                {
                    if (System.IO.File.Exists(filePath))
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = filePath,
                            UseShellExecute = true
                        });
                    }
                    else
                    {
                        MessageBox.Show("الملف غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في فتح الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void DeleteAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button != null && button.Tag is int attachmentId)
            {
                var result = MessageBox.Show("هل أنت متأكد من حذف هذا المرفق؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        var attachment = await _context.SiteAttachments.FindAsync(attachmentId);
                        if (attachment != null)
                        {
                            // حذف الملف من القرص
                            if (System.IO.File.Exists(attachment.FilePath))
                            {
                                System.IO.File.Delete(attachment.FilePath);
                            }

                            // حذف من قاعدة البيانات
                            _context.SiteAttachments.Remove(attachment);
                            await _context.SaveChangesAsync();

                            MessageBox.Show("تم حذف المرفق بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                            await LoadProjectAsync();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"خطأ في حذف المرفق: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        // ===================== تبويب مصروفات المشروع والأتعاب [W3] =====================

        private async Task LoadExpensesAndFeesAsync()
        {
            try
            {
                // قيم جديدة دائمًا: نوافذ الإدخال تحفظ عبر سياقات أخرى
                _tabContext.ChangeTracker.Clear();

                var expenses = await _expenseService.GetProjectExpensesAsync(_projectId);
                ExpensesDataGrid.ItemsSource = expenses.Select(e => new ProjectExpenseRow
                {
                    Expense = e,
                    Date = e.Date,
                    Description = e.Description,
                    Category = e.Category,
                    KindDisplay = e.ExpenseKind == SiteExpenseKind.PassThrough ? "مبالغ نيابةً عن العميل" : "تكلفة مشروع",
                    PaidByDisplay = e.PaidBy == SiteExpensePaidBy.ClientDirect ? "العميل بنفسه" : "المكتب",
                    Amount = e.Amount,
                    StageName = e.Stage?.StageName ?? "—",
                    IncludeInFeeBase = e.IncludeInFeeBase
                }).ToList();

                ExpensesSummaryText.Text = $"إجمالي مصروفات المشروع: {expenses.Sum(e => e.Amount):N2}  |  عدد المصروفات: {expenses.Count}";

                SupervisionFeeSummary? summary = null;
                System.Collections.Generic.Dictionary<int, decimal> fixedShares = new();
                if (_project.SupervisionContractId.HasValue)
                {
                    try
                    {
                        summary = await _feeService.GetContractFeeSummaryAsync(_project.SupervisionContractId.Value);
                        string kindDisplay = summary.Kind switch
                        {
                            SupervisionContractKind.Percentage => "نسبة مئوية",
                            SupervisionContractKind.FixedAmount => "مبلغ ثابت",
                            SupervisionContractKind.Service => "خدمة",
                            _ => "غير محدد"
                        };
                        FeesSummaryText.Text =
                            $"عقد الإشراف: {kindDisplay}  |  المتفق عليه: {(summary.AgreedFees.HasValue ? summary.AgreedFees.Value.ToString("N2") : "—")}" +
                            $"  |  المستحق حتى الآن: {summary.AccruedFees:N2}  |  المحصّل: {summary.CollectedFees:N2}  |  المتبقي: {summary.RemainingFees:N2}" +
                            $"  |  مدفوع نيابةً عن العميل: {summary.RecoverablePaid:N2}  |  مسترد منه: {summary.RecoverableCollected:N2}  |  متبقٍ للاسترداد: {summary.RecoverableRemaining:N2}";

                        if (summary.Kind == SupervisionContractKind.FixedAmount && summary.AgreedFees.HasValue)
                        {
                            fixedShares = _feeService.ComputeFixedShares(_project, summary.AgreedFees.Value);
                        }
                    }
                    catch (Exception ex)
                    {
                        FeesSummaryText.Text = $"تعذر تحميل ملخص أتعاب عقد الإشراف: {ex.Message}";
                    }
                }
                else
                {
                    FeesSummaryText.Text = "لا يوجد عقد إشراف مرتبط بهذا المشروع — المصروفات تُسجَّل دون أي استحقاق أتعاب";
                }

                var leafStages = SupervisionFeeService.GetLeafStages(_project.Stages).OrderBy(s => s.SortOrder).ToList();
                StageFeesDataGrid.ItemsSource = leafStages.Select(s => new StageFeeRow
                {
                    StageId = s.Id,
                    StageName = s.StageName,
                    ProgressPercentage = s.ProgressPercentage,
                    FixedShareDisplay = fixedShares.TryGetValue(s.Id, out var share) ? share.ToString("N2") : "—",
                    Accrued = summary != null && summary.AccruedPerStage.TryGetValue(s.Id, out var accrued) ? accrued : 0m,
                    IsInContractScope = s.IsInContractScope,
                    FixedFeeShareOverrideText = s.FixedFeeShareOverride?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty
                }).ToList();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل مصروفات المشروع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void AddExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            var window = new SiteExpenseWindow(_projectId) { Owner = this };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void EditExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is not ProjectExpenseRow selected)
            {
                MessageBox.Show("الرجاء اختيار مصروف للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new SiteExpenseWindow(_projectId, selected.Expense) { Owner = this };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void DeleteExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is not ProjectExpenseRow selected)
            {
                MessageBox.Show("الرجاء اختيار مصروف للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MessageBox.Show(
                $"هل أنت متأكد من حذف المصروف «{selected.Description}» بمبلغ {selected.Amount:N2}؟\nسيتم عكس أي استحقاق أتعاب مترتب عليه تلقائيًا.",
                "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                await _expenseService.DeleteExpenseAsync(selected.Expense.Id);
                MessageBox.Show("تم حذف المصروف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حذف المصروف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void StageScopeCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_isSavingStageFee) return;
            if (sender is not CheckBox checkBox || checkBox.Tag is not int stageId) return;

            _isSavingStageFee = true;
            try
            {
                bool inScope = checkBox.IsChecked ?? true;
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == stageId);
                if (stage != null && stage.IsInContractScope != inScope)
                {
                    stage.IsInContractScope = inScope;
                    await _tabContext.SaveChangesAsync();
                    // مصالحة الاستحقاقات: إخراج مرحلة من النطاق يصفّي استحقاقها، وإعادتها تعيد حسابه
                    await _feeService.ReconcileProjectFixedAccrualsAsync(_projectId);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ نطاق المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageFee = false;
            }
        }

        private async void StageFeesDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (_isSavingStageFee) return;
            if (e.Column.Header?.ToString() != "نصيب يدوي") return;
            if (e.Row.Item is not StageFeeRow row) return;
            if (e.EditingElement is not TextBox textBox) return;

            string text = textBox.Text?.Trim() ?? string.Empty;
            decimal? newOverride = null;
            if (!string.IsNullOrEmpty(text))
            {
                if (!decimal.TryParse(text, out decimal parsed) || parsed < 0)
                {
                    MessageBox.Show("النصيب اليدوي يجب أن يكون رقمًا صحيحًا (أو فارغًا لإلغائه والعودة للتوزيع بالوزن)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Cancel = true;
                    return;
                }
                newOverride = parsed;
            }

            _isSavingStageFee = true;
            try
            {
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == row.StageId);
                if (stage != null && stage.FixedFeeShareOverride != newOverride)
                {
                    stage.FixedFeeShareOverride = newOverride;
                    await _tabContext.SaveChangesAsync();
                    // الأنصبة المجمّدة للمراحل المستحقة لا تتغير بأثر رجعي؛ المصالحة تطبّق النطاق والتصفية فقط
                    await _feeService.ReconcileProjectFixedAccrualsAsync(_projectId);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ النصيب اليدوي: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageFee = false;
            }
        }
    }

    /// <summary>صف عرض مصروف مشروع في تبويب المصروفات والأتعاب.</summary>
    public class ProjectExpenseRow
    {
        public SiteProjectExpense Expense { get; set; } = null!;
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string KindDisplay { get; set; } = string.Empty;
        public string PaidByDisplay { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string StageName { get; set; } = string.Empty;
        public bool IncludeInFeeBase { get; set; }
    }

    /// <summary>صف عرض أتعاب مرحلة نهائية في تبويب المصروفات والأتعاب.</summary>
    public class StageFeeRow
    {
        public int StageId { get; set; }
        public string StageName { get; set; } = string.Empty;
        public decimal ProgressPercentage { get; set; }
        public string FixedShareDisplay { get; set; } = "—";
        public decimal Accrued { get; set; }
        public bool IsInContractScope { get; set; }
        public string FixedFeeShareOverrideText { get; set; } = string.Empty;
    }
}
