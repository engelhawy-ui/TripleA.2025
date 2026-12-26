using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using WorkflowEntity = SimpleAccountingAppNew.Models.Workflow.Workflow;

namespace SimpleAccountingAppNew.Views.Workflow
{
    public partial class WorkflowDashboardContent : UserControl
    {
        private readonly AppDbContext _context;
        private readonly WorkflowService _workflowService;
        private bool _isLoading = false;
        private List<WorkflowEntity> _allWorkflows = new List<WorkflowEntity>();
        private bool _showArchived = false;
        // مغادرة أثناء التحميل: النتيجة تُهمَل بلا لمس واجهة مغلقة
        private bool _closed;
        private bool _initialLoadDone;
        private bool _disposed;

        /// <summary>هل المحتوى معروض داخل Shell (لا نافذة كلاسيكية)؟</summary>
        public bool IsHostedInShell { get; private set; }

        private Window? HostWindow => Window.GetWindow(this);

        /// <summary>
        /// استضافة Shell: إخفاء السايدبار الداخلي وأزرار
        /// الرئيسية/الخروج المكررة وتحرير عرض عمودها للمحتوى؛
        /// البحث والفلاتر والجدول وكل الإجراءات تبقى كما هي.
        /// </summary>
        public void SetHostedInShell(bool hosted)
        {
            IsHostedInShell = hosted;
            var visibility = hosted
                ? Visibility.Collapsed : Visibility.Visible;
            NavigationChrome.Visibility = visibility;
            SidebarChrome.Visibility = visibility;
            SidebarColumn.Width = hosted
                ? new GridLength(0) : new GridLength(200);
        }

        /// <summary>تحديث صريح عند تفعيل المسار مع حفظ الفلاتر الحالية.</summary>
        public async System.Threading.Tasks.Task RefreshAsync()
        {
            if (_disposed)
                return;
            _initialLoadDone = true;
            await LoadDataAsync();
        }

        /// <summary>لا مسودة بيانات هنا: البحث/الفلاتر حالة عرض فقط.</summary>
        public bool HasUnsavedChanges => false;

        public void OnHostWindowClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            if (!e.Cancel)
                _closed = true;
        }

        public void DisposeContent()
        {
            if (_disposed)
                return;
            _disposed = true;
            _closed = true;
            Loaded -= WorkflowDashboard_Loaded;
            _context.Dispose();
        }

        public WorkflowDashboardContent()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _workflowService = new WorkflowService(_context);

            Loaded += WorkflowDashboard_Loaded;
        }

        private async void WorkflowDashboard_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed || _initialLoadDone)
                return;
            _initialLoadDone = true;
            await LoadDataAsync();
        }

        private async System.Threading.Tasks.Task LoadDataAsync()
        {
            try
            {
                _isLoading = true;

                // بطاقات الإحصاء لا تُجلب منفصلة: تُحسب في
                // ApplyFilters من صفوف الجدول المعروضة نفسها،
                // فتتبع «عرض المؤرشفة» وبقية الفلاتر مع الجدول.
                if (_closed) return;

                // حفظ فلتري النوع/الحالة قبل استبدال مصدريهما:
                // إعادة التحميل بعد إضافة/تعديل/أرشفة لا تُسقط
                // اختيار المستخدم وترجع به إلى «الكل».
                int? selectedTypeId =
                    (WorkflowTypeFilter.SelectedItem as WorkflowType)?.Id;
                string? selectedStatus =
                    StatusFilter.SelectedItem as string;

                // تحميل أنواع المعاملات
                var workflowTypes = await _context.WorkflowTypes.Where(wt => wt.IsActive).ToListAsync();
                var workflowTypeList = workflowTypes.ToList();
                workflowTypeList.Insert(0, new WorkflowType { Id = 0, Name = "جميع الأنواع" });
                WorkflowTypeFilter.ItemsSource = workflowTypeList;
                WorkflowTypeFilter.DisplayMemberPath = "Name";
                WorkflowTypeFilter.SelectedValuePath = "Id";

                // تحميل حالات المعاملات
                var statusList = new List<string> { "جميع الحالات", "نشطة", "مكتملة", "متوقفة", "ملغاة" };
                StatusFilter.ItemsSource = statusList;

                // استعادة الفلترين المحفوظين قبل جلب المعاملات
                // حتى تُطبَّق التصفية بهما؛ ما اختفى من القائمة
                // (نوع أُلغي تفعيله) يرجع إلى «الكل» وحده.
                WorkflowTypeFilter.SelectedItem =
                    workflowTypeList.FirstOrDefault(
                        t => t.Id == (selectedTypeId ?? 0))
                    ?? workflowTypeList[0];
                StatusFilter.SelectedItem =
                    selectedStatus != null && statusList.Contains(selectedStatus)
                        ? selectedStatus
                        : statusList[0];

                // تحميل المعاملات
                await LoadWorkflowsAsync();

                _isLoading = false;
            }
            catch (Exception ex)
            {
                _isLoading = false;
                if (_closed)
                    App.LogException(ex, "WorkflowDashboard.Load");
                else
                    ArabicError.Show(HostWindow, "تحميل بيانات المعاملات", ex);
            }
        }

        private async System.Threading.Tasks.Task LoadWorkflowsAsync()
        {
            _allWorkflows = await _workflowService.GetAllWorkflowsAsync();

            // تطبيق التصفية
            ApplyFilters(_allWorkflows);
        }

        private void ApplyFilters(List<WorkflowEntity> workflows)
        {
            // استبعاد أو تضمين المعاملات المؤرشفة حسب الحالة
            if (!_showArchived)
            {
                workflows = workflows.Where(w => !w.IsArchived).ToList();
            }
            else
            {
                workflows = workflows.Where(w => w.IsArchived).ToList();
            }

            if (!string.IsNullOrEmpty(SearchTextBox.Text))
            {
                // مطابقة البحث الشامل الموحدة (تطبيع عربي على الطرفين)
                workflows = workflows.Where(w =>
                    GlobalSearchService.MatchesListQuery(
                        new[] { w.Title, w.Client?.OwnerName, w.Client?.PieceNumber },
                        SearchTextBox.Text)).ToList();
            }

            if (WorkflowTypeFilter.SelectedItem is WorkflowType selectedType && selectedType.Id != 0)
            {
                workflows = workflows.Where(w => w.WorkflowTypeId == selectedType.Id).ToList();
            }

            if (StatusFilter.SelectedItem is string selectedStatus && selectedStatus != "جميع الحالات")
            {
                workflows = workflows.Where(w => w.Status == selectedStatus).ToList();
            }

            WorkflowsDataGrid.ItemsSource = workflows;
            UpdateStatisticsCards(workflows);
        }

        // أساس واحد للبطاقات والجدول: الأرقام من الصفوف المعروضة
        // بعد فلتر الأرشفة والبحث والنوع والحالة، فلا تشمل
        // البطاقات مؤرشفةً يستبعدها الجدول (أو العكس).
        private void UpdateStatisticsCards(List<WorkflowEntity> displayed)
        {
            var stats = WorkflowProgressService.ComputeStatistics(displayed);
            TotalCountText.Text = stats["الإجمالي"].ToString();
            ActiveCountText.Text = stats["نشطة"].ToString();
            CompletedCountText.Text = stats["مكتملة"].ToString();
            DelayedCountText.Text =
                WorkflowProgressService.CountDelayed(displayed).ToString();
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isLoading) return;
            ApplyFilters(_allWorkflows);
        }

        private void WorkflowTypeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            ApplyFilters(_allWorkflows);
        }

        private void StatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            ApplyFilters(_allWorkflows);
        }

        private async void AddWorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            var createWindow = new CreateWorkflowWindow();
            if (createWindow.ShowDialog() == true)
            {
                await LoadDataAsync();
            }
        }

        private async void EditWorkflow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is WorkflowEntity workflow)
            {
                var detailsWindow = new WorkflowDetailsWindow(workflow.Id);
                detailsWindow.ShowDialog();
                await LoadDataAsync();
            }
        }

        private async void ArchiveWorkflow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is WorkflowEntity workflow)
            {
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(_showArchived ? $"هل تريد استعادة المعاملة من الأرشيف: {workflow.Title}؟" : $"هل تريد أرشفة المعاملة: {workflow.Title}؟", _showArchived ? "تأكيد الاستعادة" : "تأكيد الأرشفة", yesText: _showArchived ? "نعم، استعد" : "نعم، أرشف");

                if (result)
                {
                    try
                    {
                        // استخدام DbContext جديد لتجنب مشكلة التتبع
                        using (var newContext = new AppDbContext())
                        {
                            var entity = await newContext.Workflows.FindAsync(workflow.Id);
                            if (entity != null)
                            {
                                entity.IsArchived = !_showArchived;
                                await newContext.SaveChangesAsync();
                            }
                        }
                        await LoadDataAsync();
                        MessageBox.Show(_showArchived ? "تمت استعادة المعاملة من الأرشيف بنجاح!" : "تم أرشفة المعاملة بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "أرشفة المعاملة", ex);
                    }
                }
            }
        }

        private async void DeleteWorkflow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is WorkflowEntity workflow)
            {
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف المعاملة: {workflow.Title}؟", "تأكيد الحذف", yesText: "نعم، احذف");

                if (result)
                {
                    // طلب كلمة المرور
                    var passwordWindow = new Window
                    {
                        Title = "تأكيد كلمة المرور",
                        Width = 400,
                        Height = 200,
                        WindowStartupLocation = WindowStartupLocation.CenterScreen,
                        ResizeMode = ResizeMode.NoResize,
                        FlowDirection = FlowDirection.RightToLeft,
                        Owner = HostWindow
                    };

                    var stackPanel = new StackPanel { Margin = new Thickness(20, 20, 20, 20) };
                    var passwordBox = new PasswordBox { Margin = new Thickness(0, 10, 0, 10), Height = 30 };
                    var confirmButton = new Button { Content = "تأكيد", Margin = new Thickness(0, 10, 0, 10), Width = 100, HorizontalAlignment = HorizontalAlignment.Center, IsDefault = true };
                    var cancelButton = new Button { Content = "إلغاء", Margin = new Thickness(0, 0, 0, 10), Width = 100, HorizontalAlignment = HorizontalAlignment.Center, IsCancel = true };

                    stackPanel.Children.Add(new TextBlock { Text = "أدخل كلمة المرور للمستخدم الحالي:" });
                    stackPanel.Children.Add(passwordBox);
                    stackPanel.Children.Add(confirmButton);
                    stackPanel.Children.Add(cancelButton);
                    passwordWindow.Content = stackPanel;

                    confirmButton.Click += (s, args) =>
                    {
                        if (!string.IsNullOrEmpty(App.CurrentUsername))
                        {
                            var currentUser = _context.Users.FirstOrDefault(u => u.Username == App.CurrentUsername);
                            if (currentUser != null && PasswordHasher.VerifyPassword(passwordBox.Password, currentUser.PasswordHash))
                            {
                                passwordWindow.DialogResult = true;
                                passwordWindow.Close();
                            }
                            else
                            {
                                MessageBox.Show("كلمة المرور غير صحيحة!", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            }
                        }
                    };

                    if (passwordWindow.ShowDialog() == true)
                    {
                        try
                        {
                            // استخدام DbContext جديد لتجنب مشكلة التتبع
                            // حذف العلاقات يدوياً بالترتيب الصحيح
                            using (var newContext = new AppDbContext())
                            {
                                // 1. حذف Movements أولاً
                                var movements = await newContext.WorkflowMovements
                                    .Where(m => m.WorkflowId == workflow.Id)
                                    .ToListAsync();
                                newContext.WorkflowMovements.RemoveRange(movements);

                                // 2. حذف Attachments
                                var attachments = await newContext.WorkflowAttachments
                                    .Where(a => a.WorkflowId == workflow.Id)
                                    .ToListAsync();
                                newContext.WorkflowAttachments.RemoveRange(attachments);

                                // 3. حذف History
                                var history = await newContext.WorkflowHistory
                                    .Where(h => h.WorkflowId == workflow.Id)
                                    .ToListAsync();
                                newContext.WorkflowHistory.RemoveRange(history);

                                // 4. حذف Steps المرتبطة مباشرة بالـ Workflow
                                var directSteps = await newContext.WorkflowSteps
                                    .Where(s => s.WorkflowId == workflow.Id)
                                    .ToListAsync();
                                newContext.WorkflowSteps.RemoveRange(directSteps);

                                // 5. حذف Steps المرتبطة بالـ Stages
                                var stages = await newContext.WorkflowStages
                                    .Include(s => s.Steps)
                                    .Where(s => s.WorkflowId == workflow.Id)
                                    .ToListAsync();
                                foreach (var stage in stages)
                                {
                                    newContext.WorkflowSteps.RemoveRange(stage.Steps);
                                }
                                newContext.WorkflowStages.RemoveRange(stages);

                                // 7. حذف Workflow نفسه
                                var entity = await newContext.Workflows.FindAsync(workflow.Id);
                                if (entity != null)
                                {
                                    newContext.Workflows.Remove(entity);
                                }

                                await newContext.SaveChangesAsync();
                            }
                            await LoadDataAsync();
                            MessageBox.Show("تم حذف المعاملة بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        catch (Exception ex)
                        {
                            ArabicError.Show(HostWindow, "حذف المعاملة", ex);
                        }
                    }
                }
            }
        }

        private async void ShowArchivedButton_Click(object sender, RoutedEventArgs e)
        {
            _showArchived = true;
            ShowArchivedButton.Visibility = Visibility.Collapsed;
            ShowActiveButton.Visibility = Visibility.Visible;
            await LoadDataAsync();
        }

        private async void ShowActiveButton_Click(object sender, RoutedEventArgs e)
        {
            _showArchived = false;
            ShowArchivedButton.Visibility = Visibility.Visible;
            ShowActiveButton.Visibility = Visibility.Collapsed;
            await LoadDataAsync();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(HostWindow, new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                // Logout logic - clear the logged in user
                Application.Current.Shutdown();
            }
        }
    }

    public class ArchiveButtonTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && b ? "استعادة" : "أرشفة";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }
}
