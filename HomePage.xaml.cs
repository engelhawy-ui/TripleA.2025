using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views.Workflow;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Settings;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class HomePage : Window
    {
        private DispatcherTimer? _dateTimeTimer;
        // زر حل تعارضات الدمج (إصدار 1.2) — يُنشأ برمجياً بجانب أزرار المزامنة ويظهر فقط عند وجود تعارضات
        private Button? _mergeConflictsButton;

        public HomePage()
        {
            InitializeComponent();
            InitializeTimer();
            LoadCompanyInfo();
            LoadUserStats();
            CheckUserRolePermissions();
            LoadVersionInfo();
            RefreshCloudSyncStatus();

            // استعادة حالة Full Screen
            ApplyFullScreenState();

            // الاستماع لتغييرات الإعدادات
            SettingsManager.SettingsChanged += OnSettingsChanged;
        }

        private void ApplyFullScreenState()
        {
            if (App.IsFullScreen)
            {
                this.WindowState = WindowState.Maximized;
                this.WindowStyle = WindowStyle.None;
            }
            else
            {
                this.WindowState = WindowState.Normal;
                this.WindowStyle = WindowStyle.SingleBorderWindow;
            }
        }

        private void ToggleFullScreen()
        {
            App.IsFullScreen = !App.IsFullScreen;
            ApplyFullScreenState();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        }

        // دالة مساعدة لتطبيق حالة Full Screen على أي نافذة
        private void ApplyFullScreenToWindow(Window window)
        {
            if (App.IsFullScreen)
            {
                window.WindowState = WindowState.Maximized;
                window.WindowStyle = WindowStyle.None;
            }
        }

        // دالة مساعدة لفتح نافذة مع تطبيق Full Screen
        private void OpenWindowWithFullScreen(Window window)
        {
            ApplyFullScreenToWindow(window);
            window.Show();
            this.Close();
        }

        private void OnSettingsChanged(object? sender, EventArgs e)
        {
            // تحديث معلومات الشركة عند تغيير الإعدادات
            LoadCompanyInfo();
        }

        private void InitializeTimer()
        {
            _dateTimeTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _dateTimeTimer.Tick += UpdateDateTime;
            _dateTimeTimer.Start();
        }

        private void UpdateDateTime(object? sender, EventArgs e)
        {
            DateTimeTextBlock.Text = DateTime.Now.ToString("dddd, dd MMMM yyyy HH:mm:ss");
        }

        private void LoadCompanyInfo()
        {
            try
            {
                // تحميل اسم الشركة من الإعدادات
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    // تحديث اسم الشركة في رأس الصفحة
                    var companyTextBlock = this.FindName("CompanyTitleTextBlock") as TextBlock;
                    if (companyTextBlock != null)
                    {
                        companyTextBlock.Text = $"{SettingsManager.CurrentSettings.CompanyName}  HCO";
                    }
                }

                // تحميل شعار الشركة من الإعدادات
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.LogoPath) && File.Exists(SettingsManager.CurrentSettings.LogoPath))
                {
                    try
                    {
                        var companyLogo = this.FindName("CompanyLogoImage") as Image;
                        if (companyLogo != null)
                        {
                            BitmapImage bitmap = new BitmapImage();
                            using (FileStream stream = File.OpenRead(SettingsManager.CurrentSettings.LogoPath))
                            {
                                bitmap.BeginInit();
                                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                                bitmap.StreamSource = stream;
                                bitmap.EndInit();
                            }
                            companyLogo.Source = bitmap;
                        }
                    }
                    catch (Exception ex)
                    {
                        // في حالة خطأ في تحميل الشعار، لا نعرض شيئاً
                        System.Diagnostics.Debug.WriteLine($"Error loading company logo: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading company info: {ex.Message}");
            }
        }

        private void LoadUserStats()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var clientsCount = context.Clients.Count();
                    var transactionsCount = context.Transactions.Count();
                    var invoicesCount = context.PurchaseInvoices.Count();

                    ClientsCountText.Text = clientsCount.ToString();
                    TransactionsCountText.Text = transactionsCount.ToString();
                    InvoicesCountText.Text = invoicesCount.ToString();
                }

                // تحديث شارة/عدّاد الإشعارات غير المقروءة + الرسم البياني
                RefreshNotificationsBadge();
                LoadNotificationsChart();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل الإحصائيات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// تحديث عدّاد الإشعارات غير المقروءة وشارة زر الإشعارات (NotificationBadge).
        /// تُستدعى عند تحميل الإحصائيات وعند إغلاق نافذة الإشعارات حتى تبقى الشارة حيّة.
        /// </summary>
        private void RefreshNotificationsBadge()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var notificationsCount = context.Notifications.Count(n => !n.IsRead);

                    NotificationsCountText.Text = notificationsCount.ToString();

                    if (notificationsCount > 0)
                    {
                        NotificationBadge.Visibility = Visibility.Visible;
                        NotificationBadgeText.Text = notificationsCount.ToString();
                    }
                    else
                    {
                        NotificationBadge.Visibility = Visibility.Collapsed;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error refreshing notifications badge: {ex.Message}");
            }
        }

        private void LoadNotificationsChart()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var notifications = context.Notifications.ToList();
                    
                    // Group by type
                    var groupedNotifications = notifications
                        .GroupBy(n => n.Type)
                        .Select(g => new { Type = GetNotificationTypeName(g.Key), Count = g.Count() })
                        .ToList();

                    // Update summary list
                    NotificationsSummaryList.ItemsSource = groupedNotifications;

                    // Update pie chart
                    var pieModel = new PlotModel { Title = "توزيع الإشعارات" };
                    var pieSeries = new PieSeries
                    {
                        StrokeThickness = 2,
                        InsideLabelFormat = "{0}"
                    };

                    var colors = new[]
                    {
                        OxyColor.FromRgb(135, 206, 250),  // Light Blue
                        OxyColor.FromRgb(255, 99, 71),    // Light Red
                        OxyColor.FromRgb(129, 199, 132),  // Light Green
                        OxyColor.FromRgb(255, 209, 102),  // Light Orange
                        OxyColor.FromRgb(199, 125, 255),  // Light Purple
                        OxyColor.FromRgb(72, 209, 204),   // Light Teal
                        OxyColor.FromRgb(149, 165, 166)   // Light Gray
                    };

                    var colorIndex = 0;
                    foreach (var group in groupedNotifications)
                    {
                        pieSeries.Slices.Add(new PieSlice(group.Type, group.Count)
                        {
                            Fill = colors[colorIndex % colors.Length]
                        });
                        colorIndex++;
                    }

                    pieModel.Series.Add(pieSeries);
                    NotificationsPieChart.Model = pieModel;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading notifications chart: {ex.Message}");
            }
        }

        private string GetNotificationTypeName(NotificationType type)
        {
            return type switch
            {
                NotificationType.TransactionDelayed => "معاملة متأخرة",
                NotificationType.SupplierOverdue => "رصيد مستحق للمورد",
                NotificationType.ProjectPaused => "مشروع متوقف",
                NotificationType.WorkflowStepDelayed => "بند متأخر",
                NotificationType.TreasuryShortage => "عجز خزينة",
                NotificationType.ContractExpiring => "عقد منتهي",
                NotificationType.EmployeeContractExpiring => "عقد موظف منتهي",
                NotificationType.General => "عام",
                NotificationType.BalanceExhausted => "انتهاء رصيد",
                NotificationType.SiteStageDelayed => "تأخر مرحلة مشروع",
                _ => "غير محدد"
            };
        }

        private void CheckUserRolePermissions()
        {
            UserRole? currentUserRole = CurrentUser.LoggedInUser?.Role;

            if (currentUserRole.HasValue)
            {
                string userName = CurrentUser.LoggedInUser?.Username ?? "مستخدم";
                string roleText = currentUserRole switch
                {
                    UserRole.Admin => "المسؤول",
                    UserRole.Manager => "المدير",
                    UserRole.Accountant => "المحاسب",
                    UserRole.Employee => "الموظف",
                    UserRole.Viewer => "المشاهد",
                    _ => "مستخدم"
                };

                UserInfoTextBlock.Text = $"مرحباً {userName} ({roleText})";
                WelcomeTextBlock.Text = $"مرحباً {userName} في النظام";
            }

            bool isAdmin = currentUserRole == UserRole.Admin;
            bool isManager = currentUserRole == UserRole.Manager;
            bool isAccountant = currentUserRole == UserRole.Accountant;
            bool isEmployee = currentUserRole == UserRole.Employee;
            bool isViewer = currentUserRole == UserRole.Viewer;

            // Show/hide buttons based on role
            if (TransactionsButton != null) TransactionsButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (ClientsSummaryButton != null) ClientsSummaryButton.Visibility = (isAdmin || isManager || isAccountant || isViewer) ? Visibility.Visible : Visibility.Collapsed;
            if (DashboardButton != null) DashboardButton.Visibility = (isAdmin || isManager || isAccountant || isViewer) ? Visibility.Visible : Visibility.Collapsed;
            if (ClientsButton != null) ClientsButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (SuppliersButton != null) SuppliersButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (PurchaseInvoicesButton != null) PurchaseInvoicesButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (SupplierAccountStatementButton != null) SupplierAccountStatementButton.Visibility = (isAdmin || isManager || isAccountant || isViewer) ? Visibility.Visible : Visibility.Collapsed;
            if (OfficeExpensesButton != null) OfficeExpensesButton.Visibility = (isAdmin || isManager || isAccountant || isEmployee) ? Visibility.Visible : Visibility.Collapsed;
            if (TreasuryButton != null) TreasuryButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (ContractsButton != null) ContractsButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (WorkflowButton != null) WorkflowButton.Visibility = (isAdmin || isManager || isAccountant) ? Visibility.Visible : Visibility.Collapsed;
            if (ReportsButton != null) ReportsButton.Visibility = (isAdmin || isManager || isAccountant || isViewer) ? Visibility.Visible : Visibility.Collapsed;
            if (SettingsButton != null) SettingsButton.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            if (BackupButton != null) BackupButton.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
            if (ManageEmployeesButton != null) ManageEmployeesButton.Visibility = (isAdmin || isManager) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TransactionsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new AccountsForm());
        }

        private void ClientsSummaryButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new ClientsSummaryPage());
        }

        private void DashboardButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new DashboardPage());
        }

        private void ClientsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new ClientsPage());
        }

        private void SuppliersButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new SuppliersPage());
        }

        private void PurchaseInvoicesButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new PurchaseInvoicesPage());
        }

        private void SupplierPaymentsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new SupplierPaymentsPage());
        }

        private void SupplierAccountStatementButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new SupplierAccountStatementPage());
        }

        private void OfficeExpensesButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new OfficeAccountsForm());
        }

        private void TreasuryButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new TreasuryWindow());
        }

        private void ContractsButton_Click(object sender, RoutedEventArgs e)
        {
            DashboardContent.Visibility = Visibility.Collapsed;
            ContractsContentHost.Visibility = Visibility.Visible;
            ContractsContentHost.Content = new ProfessionalContractsPage(this);
        }

        private void WorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new WorkflowDashboard());
        }

        private void SiteManagementButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new SiteManagementPage());
        }

        public void NavigateToDashboard()
        {
            ContractsContentHost.Content = null;
            ContractsContentHost.Visibility = Visibility.Collapsed;
            DashboardContent.Visibility = Visibility.Visible;
        }

        private void ReportsButton_Click(object sender, RoutedEventArgs e)
        {
            // [COORD — Phase 3 integration] الباب الواحد للتقارير: مركز التقارير الموحّد
            // بدل فتح التقارير المتقدمة مباشرة (نافذة التقارير المتقدمة متاحة كأول مدخل داخل المركز)
            OpenWindowWithFullScreen(new Views.ReportsCenterWindow());
        }

        public void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            // إخفاء المحتوى الأصلي وإظهار Frame
            WelcomeSection.Visibility = Visibility.Collapsed;
            MenuScrollViewer.Visibility = Visibility.Collapsed;
            MainFrame.Visibility = Visibility.Visible;
            MainFrame.Navigate(new SettingsPage());
        }

        public void ShowDashboard()
        {
            // إظهار المحتوى الأصلي وإخفاء Frame
            WelcomeSection.Visibility = Visibility.Visible;
            MenuScrollViewer.Visibility = Visibility.Visible;
            MainFrame.Visibility = Visibility.Collapsed;
            MainFrame.Navigate(null);
        }

        private void BackupButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new BackupRestoreWindow());
        }

        private void LogoutButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد تسجيل الخروج؟", "تأكيد تسجيل الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        private void AboutButton_Click(object sender, RoutedEventArgs e)
        {
            var aboutWindow = new AboutWindow();
            aboutWindow.Owner = this;
            aboutWindow.ShowDialog();
        }

        private async void UpdateButton_Click(object sender, RoutedEventArgs e)
        {
            var updateService = new Services.UpdateService();
            
            // إظهار رسالة جاري التحقق
            var checkingWindow = new System.Windows.Window
            {
                Title = "التحقق من التحديثات",
                Width = 400,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = System.Windows.ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.White
            };
            
            var grid = new System.Windows.Controls.Grid();
            var textBlock = new System.Windows.Controls.TextBlock
            {
                Text = "جاري التحقق من التحديثات...",
                FontSize = 16,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
            grid.Children.Add(textBlock);
            checkingWindow.Content = grid;
            
            checkingWindow.Show();
            
            try
            {
                var release = await updateService.CheckForUpdatesAsync();
                
                checkingWindow.Close();
                
                if (release != null)
                {
                    var result = MessageBox.Show(
                        $"يوجد إصدار جديد متاح: {release.TagName}\n\nهل تريد تحديث البرنامج الآن؟",
                        "تحديث متاح",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);
                    
                    if (result == MessageBoxResult.Yes)
                    {
                        // تنزيل وتثبيت التحديث
                        var progressWindow = new UpdateProgressWindow
                        {
                            Owner = this
                        };
                        progressWindow.SetVersion(release.TagName);
                        progressWindow.Show();
                        
                        bool success = await updateService.DownloadAndInstallUpdateAsync(release, 
                            (progress, downloaded, total, status) =>
                            {
                                progressWindow.UpdateProgress(progress, downloaded, total, status);
                            });
                        
                        progressWindow.Close();
                        
                        if (success)
                        {
                            System.Windows.Application.Current.Shutdown();
                        }
                        else
                        {
                            MessageBox.Show(
                                "فشل تنزيل التحديث. يرجى المحاولة مرة أخرى.",
                                "خطأ",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);
                        }
                    }
                }
                else
                {
                    MessageBox.Show(
                        "البرنامج محدث بالفعل إلى أحدث إصدار.",
                        "لا توجد تحديثات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                checkingWindow.Close();
                MessageBox.Show(
                    $"حدث خطأ أثناء التحقق من التحديثات: {ex.Message}",
                    "خطأ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void NotificationsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenNotifications();
        }

        private void NotificationsMenuButton_Click(object sender, RoutedEventArgs e)
        {
            OpenNotifications();
        }

        /// <summary>
        /// معالج موحّد لزري الإشعارات: يفتح نافذة الإشعارات ويحدّث الشارة عند إغلاقها
        /// (ملحوظة: OpenWindowWithFullScreen يُغلق هذه الصفحة عند الفتح، وعند العودة
        /// تُبنى HomePage جديدة تُحمّل إحصائياتها من جديد — وربط Closed هنا يغطي أي
        /// مسار إغلاق آخر تبقى فيه هذه الصفحة حيّة).
        /// </summary>
        private void OpenNotifications()
        {
            var window = new NotificationsWindow();
            window.Closed += (s, args) => RefreshNotificationsBadge();
            OpenWindowWithFullScreen(window);
        }

        private void UserManagementButton_Click(object sender, RoutedEventArgs e)
        {
            OpenWindowWithFullScreen(new UserManagementPage());
        }

        private void TodoListButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            var todoWindow = new Window
            {
                Title = "قائمة المهام",
                Content = new TodoPage(),
                Width = 1200,
                Height = 800,
                MinWidth = 800,
                MinHeight = 600,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize
            };

            // تطبيق حالة Full Screen
            if (App.IsFullScreen)
            {
                todoWindow.WindowState = WindowState.Maximized;
                todoWindow.WindowStyle = WindowStyle.None;
            }

            todoWindow.Show();
            Close();
        }

        private void AIChatButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            var aiChatWindow = new Window
            {
                Title = "المساعد الذكي",
                Content = new AIChatPage(),
                Width = 1200,
                Height = 800,
                MinWidth = 800,
                MinHeight = 600,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize
            };

            // تطبيق حالة Full Screen
            if (App.IsFullScreen)
            {
                aiChatWindow.WindowState = WindowState.Maximized;
                aiChatWindow.WindowStyle = WindowStyle.None;
            }

            aiChatWindow.Show();
            Close();
        }

        private void AutoCADImportButton_Click(object sender, MouseButtonEventArgs e)
        {
            this.Hide();
            var autocadImportWindow = new Window
            {
                Title = "استيراد من AutoCAD",
                Content = new AutoCADImportPage(),
                Width = 1200,
                Height = 800,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize
            };
            autocadImportWindow.Show();
            Close();
        }

        private void ManageEmployeesButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            EmployeesPage employeePage = new EmployeesPage();
            employeePage.Show();
            Close();
        }

        private void ManageAccountsButton_Click(object sender, RoutedEventArgs e)
        {
            TransactionsButton_Click(sender, e);
        }

        private void ManageClientsButton_Click(object sender, RoutedEventArgs e)
        {
            ClientsButton_Click(sender, e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                LogoutButton_Click(this, new RoutedEventArgs());
            }
            base.OnKeyDown(e);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine($"HomePage.OnClosing called. Windows count: {Application.Current.Windows.Count}");
            LogShutdownEvent($"HomePage.OnClosing called. Windows count: {Application.Current.Windows.Count}");

            // Log all open windows
            foreach (Window window in Application.Current.Windows.OfType<Window>())
            {
                System.Diagnostics.Debug.WriteLine($"  Open window: {window.Title} ({window.GetType().Name})");
                LogShutdownEvent($"  Open window: {window.Title} ({window.GetType().Name})");
            }

            base.OnClosing(e);

            // Only shutdown if this is the last window (or no windows left)
            // WPF counts the current window during OnClosing, so we check <= 1
            if (Application.Current.Windows.Count <= 1)
            {
                System.Diagnostics.Debug.WriteLine("Last window closing, calling App.ShutdownApplication()");
                LogShutdownEvent("Last window closing, calling App.ShutdownApplication()");
                App.ShutdownApplication();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            System.Diagnostics.Debug.WriteLine("HomePage.OnClosed called");
            LogShutdownEvent("HomePage.OnClosed called");

            _dateTimeTimer?.Stop();
            System.Diagnostics.Debug.WriteLine("DateTimeTimer stopped");
            LogShutdownEvent("DateTimeTimer stopped");

            base.OnClosed(e);
        }

        private void LogShutdownEvent(string message)
        {
            try
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Logs");
                Directory.CreateDirectory(logDir);
                string logFilePath = Path.Combine(logDir, $"shutdown_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                string logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}\n";
                File.AppendAllText(logFilePath, logMessage);
            }
            catch
            {
                // Ignore logging errors
            }
        }

        private void LoadVersionInfo()
        {
            try
            {
                string versionJsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "version.json");
                if (File.Exists(versionJsonPath))
                {
                    string jsonContent = File.ReadAllText(versionJsonPath);
                    var versionInfo = System.Text.Json.JsonSerializer.Deserialize<VersionInfo>(jsonContent);
                    
                    if (versionInfo != null)
                    {
                        string versionText = $"الإصدار الحالي: {versionInfo.Version} - آخر تحديث: {versionInfo.ReleaseDate}";
                        VersionTextBlock.Text = versionText;
                    }
                }
            }
            catch (Exception ex)
            {
                // في حالة الخطأ، استخدم النص الافتراضي
                // لا تفعل شيئاً
            }
        }

        // ---------------------------------------------------------------
        // المزامنة السحابية مع Google Drive (إصدار 1.1.1)
        // ---------------------------------------------------------------

        private void RefreshCloudSyncStatus()
        {
            // مؤشر تعارضات الدمج يُحدَّث دائماً (حتى دون اتصال — التعارضات محلية)
            int mergeConflicts = RefreshMergeConflictsIndicator();
            string conflictsNote = mergeConflicts > 0
                ? $" — توجد {mergeConflicts} تعارضات دمج بانتظار قرارك (زر «حل تعارضات الدمج»)."
                : string.Empty;

            try
            {
                var syncService = new GoogleDriveSyncService();
                bool connected = syncService.IsConnected;
                CloudDisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;

                if (!connected)
                {
                    CloudSyncStatusText.Text = "غير متصل بحساب جوجل — اضغط «مزامنة الآن» للاتصال والمزامنة." + conflictsNote;
                    return;
                }

                var state = GoogleDriveSyncService.GetSavedState();
                string statusText;
                if (state?.LastSyncUtc != null)
                {
                    string directionText = state.LastDirection == "Download" ? "تنزيل من السحابة" : "رفع إلى السحابة";
                    string lastSyncLocal = state.LastSyncUtc.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
                    statusText = $"متصل بحساب جوجل — آخر مزامنة: {lastSyncLocal} ({directionText})";
                }
                else
                {
                    statusText = "متصل بحساب جوجل — لم تتم أي مزامنة بعد.";
                }

                if (GoogleDriveSyncService.HasPendingDownload)
                {
                    statusText += " — توجد نسخة أحدث تم تنزيلها: أعد تشغيل البرنامج لتطبيقها.";
                    RestartButton.Visibility = Visibility.Visible;
                }
                else
                {
                    RestartButton.Visibility = Visibility.Collapsed;
                }

                if (state?.LastConflictUtc != null)
                {
                    statusText += $" — آخر تعارض: {state.LastConflictUtc.Value.ToLocalTime():yyyy/MM/dd HH:mm} (محفوظ كملف تعارض).";
                }

                CloudSyncStatusText.Text = statusText + conflictsNote;
            }
            catch
            {
                CloudSyncStatusText.Text = "حالة المزامنة غير متاحة حالياً." + conflictsNote;
            }
        }

        /// <summary>
        /// تحديث زر/مؤشر تعارضات الدمج بجانب بطاقة المزامنة: يُنشئ الزر عند أول حاجة
        /// ويُظهره فقط عندما توجد تعارضات غير محسومة في القاعدة الحية. يعيد العدد.
        /// </summary>
        private int RefreshMergeConflictsIndicator()
        {
            int count = 0;
            try
            {
                count = GoogleDriveSyncService.CountUnresolvedMergeConflicts();
            }
            catch
            {
                count = 0;
            }

            if (_mergeConflictsButton == null && CloudSyncButton.Parent is Panel buttonsPanel)
            {
                _mergeConflictsButton = new Button
                {
                    Padding = new Thickness(15, 8, 15, 8),
                    Margin = new Thickness(10, 0, 0, 0),
                    FontSize = 12,
                    Visibility = Visibility.Collapsed
                };
                if (TryFindResource("SecondaryButtonStyle") is Style secondaryStyle)
                {
                    _mergeConflictsButton.Style = secondaryStyle;
                }
                _mergeConflictsButton.Click += MergeConflictsButton_Click;
                buttonsPanel.Children.Add(_mergeConflictsButton);
            }

            if (_mergeConflictsButton != null)
            {
                _mergeConflictsButton.Content = $"حل تعارضات الدمج ({count})";
                _mergeConflictsButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            return count;
        }

        private void MergeConflictsButton_Click(object sender, RoutedEventArgs e)
        {
            var window = new MergeConflictsWindow(GoogleDriveSyncService.GetLiveDatabasePath())
            {
                Owner = this
            };
            window.ShowDialog();
            RefreshCloudSyncStatus();
        }

        private async void CloudSyncButton_Click(object sender, RoutedEventArgs e)
        {
            CloudSyncButton.IsEnabled = false;
            CloudDisconnectButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                var progress = new Progress<string>(text => CloudSyncStatusText.Text = text);

                // الاتصال أولاً إن لم يوجد اتصال محفوظ — خطوة صريحة بطلب المستخدم (تفتح المتصفح)
                if (!syncService.IsConnected)
                {
                    CloudSyncStatusText.Text = "جارٍ فتح المتصفح لتسجيل الدخول إلى حساب جوجل…";
                    try
                    {
                        await syncService.ConnectAsync(CancellationToken.None);
                    }
                    catch (ClientSecretMissingException ex)
                    {
                        MessageBox.Show(ex.Message, "ملف بيانات اعتماد جوجل مفقود", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    catch (Exception)
                    {
                        MessageBox.Show("لم يكتمل تسجيل الدخول إلى حساب جوجل. تأكد من اتصال الإنترنت ومن إتمام خطوات الدخول في المتصفح ثم حاول مرة أخرى.", "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                var result = await syncService.SyncAsync(progress, CancellationToken.None);

                switch (result.Status)
                {
                    case CloudSyncStatus.Uploaded:
                        CloudSyncStatusText.Text = $"تمت المزامنة {DateTime.Now:HH:mm} — تم رفع قاعدة البيانات إلى جوجل درايف.";
                        break;

                    case CloudSyncStatus.UpToDate:
                        CloudSyncStatusText.Text = $"تمت المزامنة {DateTime.Now:HH:mm} — قاعدة البيانات محدّثة.";
                        break;

                    case CloudSyncStatus.Downloaded:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Information);
                        break;

                    case CloudSyncStatus.Conflict:
                        CloudSyncStatusText.Text = "يوجد تعارض بين النسخة المحلية والنسخة السحابية — راجع الرسالة.";
                        MessageBox.Show(result.Message + $"\n\nملف التعارض:\n{result.ConflictFilePath}", "تعارض في المزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.Merged:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية — تم الدمج", MessageBoxButton.OK, MessageBoxImage.Information);
                        break;

                    case CloudSyncStatus.UnrecognizedLocalDatabase:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية — قاعدة غير معروفة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.NotConnected:
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    default:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;
                }
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                CloudDisconnectButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }

        private async void CloudDisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "سيتم قطع اتصال البرنامج بحساب جوجل وحذف بيانات الدخول المحفوظة على هذا الجهاز.\n" +
                "النسخة الموجودة على جوجل درايف لن تُحذف.\n\nهل تريد المتابعة؟",
                "قطع الاتصال بحساب جوجل",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            CloudSyncButton.IsEnabled = false;
            CloudDisconnectButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                await syncService.DisconnectAsync();
                CloudSyncStatusText.Text = "تم قطع الاتصال بحساب جوجل.";
                RestartButton.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"فشل قطع الاتصال: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                CloudDisconnectButton.IsEnabled = true;
            }
        }

        private void RestartButton_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "توجد تحديثات سحابية معلقة تحتاج إعادة تشغيل لتطبيقها.\n\nهل تريد إعادة تشغيل البرنامج الآن؟",
                "إعادة تشغيل البرنامج",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                Process.Start(Process.GetCurrentProcess().MainModule.FileName);
                Application.Current.Shutdown();
            }
        }

        private class VersionInfo
        {
            public string Version { get; set; } = "";
            public string ReleaseDate { get; set; } = "";
            public string ReleaseNotes { get; set; } = "";
        }
    }
}