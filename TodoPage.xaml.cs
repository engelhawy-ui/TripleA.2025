using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class TodoPage : Page, INotifyPropertyChanged
    {
        private DateTime _selectedDate;
        private ObservableCollection<TodoItem> _tasks;
        private DateTime _lastRolloverCheck;
        private DispatcherTimer? _rolloverTimer;
        private bool _isLoadingTasks;

        public TodoPage()
        {
            try
            {
                InitializeComponent();
                _selectedDate = DateTime.Today;
                _tasks = new ObservableCollection<TodoItem>();
                _lastRolloverCheck = DateTime.Today;

                DataContext = this;
                InitializeRolloverTimer();
                LoadDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تهيئة الصفحة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public DateTime SelectedDate
        {
            get => _selectedDate;
            set
            {
                _selectedDate = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DateDisplayText));
                _ = LoadTasksAsync();
            }
        }

        public string DateDisplayText => SelectedDate.ToString("dddd dd/MM/yyyy", new System.Globalization.CultureInfo("ar-EG"));

        public ObservableCollection<TodoItem> Tasks
        {
            get => _tasks;
            set
            {
                _tasks = value;
                OnPropertyChanged();
            }
        }

        public int TotalCount => Tasks.Count;
        public int CompletedCount => Tasks.Count(t => t.IsCompleted);
        public int RemainingCount => Tasks.Count(t => !t.IsCompleted);
        public double CompletionPercentage => TotalCount > 0 ? (CompletedCount * 100.0 / TotalCount) : 0;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private ITodoService GetTodoService()
        {
            return new TodoService(new AppDbContext());
        }

        private void InitializeRolloverTimer()
        {
            _rolloverTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMinutes(1)
            };
            _rolloverTimer.Tick += async (s, e) => _ = CheckRolloverAsync();
            _rolloverTimer.Start();
        }

        private async Task CheckRolloverAsync()
        {
            if (DateTime.Today != _lastRolloverCheck)
            {
                var service = GetTodoService();
                await service.PerformRolloverAsync();
                _lastRolloverCheck = DateTime.Today;
                await Dispatcher.InvokeAsync(() => LoadTasksAsync());
            }
        }

        private async void LoadDataAsync()
        {
            try
            {
                var service = GetTodoService();
                await service.PerformRolloverAsync();
                await LoadTasksAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task LoadTasksAsync()
        {
            var service = GetTodoService();
            var tasks = await service.GetTasksForDateAsync(SelectedDate);
            _isLoadingTasks = true;
            try { Tasks = new ObservableCollection<TodoItem>(tasks); }
            finally { _isLoadingTasks = false; }
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(CompletedCount));
            OnPropertyChanged(nameof(RemainingCount));
            OnPropertyChanged(nameof(CompletionPercentage));

            UpdateEmptyState();
        }

        private void UpdateEmptyState()
        {
            if (EmptyStateBorder != null)
            {
                EmptyStateBorder.Visibility = Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void QuickAddTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (QuickAddTextBox.Text == "أضف مهمة جديدة...")
            {
                QuickAddTextBox.Text = "";
                QuickAddTextBox.Foreground = System.Windows.Media.Brushes.Black;
            }
        }

        private void QuickAddTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(QuickAddTextBox.Text))
            {
                QuickAddTextBox.Text = "أضف مهمة جديدة...";
                QuickAddTextBox.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(189, 195, 199));
            }
        }

        private async void QuickAddTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                await AddTaskAsync();
            }
        }

        private async void AddTaskButton_Click(object sender, RoutedEventArgs e)
        {
            await AddTaskAsync();
        }

        private void ToggleDetails_Click(object sender, RoutedEventArgs e)
        {
            if (DetailsBorder.Visibility == Visibility.Collapsed)
            {
                DetailsBorder.Visibility = Visibility.Visible;
            }
            else
            {
                DetailsBorder.Visibility = Visibility.Collapsed;
            }
        }

        private async Task AddTaskAsync()
        {
            var title = QuickAddTextBox.Text.Trim();
            if (title != "أضف مهمة جديدة..." && !string.IsNullOrWhiteSpace(title))
            {
                try
                {
                    // Parse reminder time
                    TimeSpan? reminderTime = null;
                    if (!string.IsNullOrWhiteSpace(ReminderTimeTextBox.Text))
                    {
                        if (TimeSpan.TryParse(ReminderTimeTextBox.Text, out var time))
                        {
                            reminderTime = time;
                        }
                    }

                    var task = new TodoItem
                    {
                        Title = title,
                        DueDate = SelectedDate,
                        Priority = TodoPriority.Normal,
                        Category = string.IsNullOrWhiteSpace(CategoryTextBox.Text) ? null : CategoryTextBox.Text.Trim(),
                        ReminderTime = reminderTime
                    };

                    var service = GetTodoService();
                    await service.AddTaskAsync(task);

                    // Create notification if reminder time is set
                    if (reminderTime.HasValue)
                    {
                        var reminderDateTime = SelectedDate.Date + reminderTime.Value;
                        await CreateReminderNotificationAsync(task, reminderDateTime);
                    }

                    QuickAddTextBox.Text = "أضف مهمة جديدة...";
                    QuickAddTextBox.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(189, 195, 199));
                    ReminderTimeTextBox.Text = "";
                    CategoryTextBox.Text = "";
                    DetailsBorder.Visibility = Visibility.Collapsed;
                    await LoadTasksAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async Task CreateReminderNotificationAsync(TodoItem task, DateTime reminderDateTime)
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var notification = new Notification
                    {
                        Title = $"تذكير: {task.Title}",
                        Message = $"لديك مهمة مجدولة في {reminderDateTime:HH:mm}" +
                                  (!string.IsNullOrEmpty(task.Category) ? $"\nالتصنيف: {task.Category}" : ""),
                        Type = NotificationType.General,
                        Priority = NotificationPriority.High,
                        IsRead = false,
                        CreatedAt = DateTime.Now,
                        ReminderDate = reminderDateTime,
                        IsReminderSent = false
                    };

                    context.Notifications.Add(notification);
                    await context.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                // Log error but don't fail the task creation
                Console.WriteLine($"Error creating notification: {ex.Message}");
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var currentWindow = Window.GetWindow(this);
            if (currentWindow != null)
            {
                currentWindow.Hide();
                var homePage = new HomePage();
                homePage.Show();
                currentWindow.Close();
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        private void PreviousDay_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = SelectedDate.AddDays(-1);
        }

        private void TodayButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = DateTime.Today;
        }

        private void NextDay_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = SelectedDate.AddDays(1);
        }

        private void ToggleCalendar_Click(object sender, RoutedEventArgs e)
        {
            if (CalendarContainer.Visibility == Visibility.Visible)
            {
                CalendarContainer.Visibility = Visibility.Collapsed;
            }
            else
            {
                LoadCalendarTasks();
                CalendarContainer.Visibility = Visibility.Visible;
            }
        }

        private async void LoadCalendarTasks()
        {
            try
            {
                var service = GetTodoService();
                var tasks = await service.GetAllTasksAsync();
                
                var datesWithTasks = tasks
                    .Where(t => !t.IsCompleted)
                    .Select(t => t.DueDate.Date)
                    .Distinct()
                    .ToHashSet();

                // Mark days with tasks in the calendar
                if (TaskCalendar != null)
                {
                    // ملحوظة: تقويم WPF لا يدعم تمييز أيام بعينها افتراضياً —
                    // يُستخدم هنا للتنقل بين الأيام فقط
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading calendar tasks: {ex.Message}");
            }
        }

        private void Calendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
        {
            // Only close calendar when a date is actually selected by user clicking on a day
            // Don't close on month navigation
            if (e.AddedItems.Count > 0 && e.AddedItems[0] is DateTime selectedDate)
            {
                // Only proceed if this is a new selection (not just navigation)
                if (TaskCalendar.SelectedDate.HasValue && TaskCalendar.SelectedDate.Value == selectedDate)
                {
                    SelectedDate = selectedDate;
                    LoadTasksAsync();
                    CalendarContainer.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void QuickAddToday_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = DateTime.Today;
            DetailsBorder.Visibility = Visibility.Visible;
            QuickAddTextBox.Focus();
        }

        private void ViewTasksForSelectedDate_Click(object sender, RoutedEventArgs e)
        {
            if (TaskCalendar.SelectedDate.HasValue)
            {
                SelectedDate = TaskCalendar.SelectedDate.Value;
                LoadTasksAsync();
                CalendarContainer.Visibility = Visibility.Collapsed;
            }
        }

        private void AddTaskForSelectedDate_Click(object sender, RoutedEventArgs e)
        {
            if (TaskCalendar.SelectedDate.HasValue)
            {
                SelectedDate = TaskCalendar.SelectedDate.Value;
                LoadTasksAsync();
                CalendarContainer.Visibility = Visibility.Collapsed;
                DetailsBorder.Visibility = Visibility.Visible;
                QuickAddTextBox.Focus();
            }
        }

        private void ViewTask_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TodoItem task)
            {
                string reminderTime = task.ReminderTime.HasValue ? $"الوقت: {task.ReminderTime.Value:hh\\:mm}" : "";
                string category = !string.IsNullOrEmpty(task.Category) ? $"التصنيف: {task.Category}" : "";
                string notes = !string.IsNullOrEmpty(task.Notes) ? $"الملاحظات: {task.Notes}" : "";
                string rollover = task.RolloverCount > 0 ? $"تم تأجيلها {task.RolloverCount} مرة" : "";

                string message = $"العنوان: {task.Title}\n\n" +
                               $"الحالة: {(task.IsCompleted ? "مكتملة" : "غير مكتملة")}\n" +
                               $"الأولوية: {task.Priority}\n" +
                               $"التاريخ: {task.DueDate:dd/MM/yyyy}\n" +
                               $"{reminderTime}\n" +
                               $"{category}\n" +
                               $"{notes}\n" +
                               $"{rollover}";

                MessageBox.Show(message, "تفاصيل المهمة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void TaskCompleted_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoadingTasks) return; // أحداث التحميل الأولي ليست تعديلاً من المستخدم
            if (sender is CheckBox checkBox && checkBox.Tag is TodoItem task)
            {
                try
                {
                    var service = GetTodoService();
                    if (checkBox.IsChecked == true)
                        await service.CompleteTaskAsync(task.Id);
                    else
                        await service.UncompleteTaskAsync(task.Id);
                    OnPropertyChanged(nameof(CompletedCount));
                    OnPropertyChanged(nameof(RemainingCount));
                    OnPropertyChanged(nameof(CompletionPercentage));
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في حفظ حالة المهمة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    await LoadTasksAsync();
                }
            }
        }

        private async void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TodoItem task)
            {
                var result = MessageBox.Show(
                    "هل أنت متأكد من حذف هذه المهمة؟",
                    "تأكيد الحذف",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        var service = GetTodoService();
                        await service.DeleteTaskAsync(task.Id);
                        await LoadTasksAsync();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }
    }
}
