using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
        private readonly List<UIElement> _classicHomeToolOrder = new();
        private readonly Dictionary<string, UIElement> _homeToolsByKey =
            new(StringComparer.Ordinal);
        private bool _homeLayoutReady;
        private string _selectedHomeGroup =
            HomeNavigationCatalog.DailyGroup;

        public HomePage()
        {
            InitializeComponent();
            InitializeTimer();
            LoadCompanyInfo();
            LoadUserStats();
            LoadMorningBoard();
            CheckUserRolePermissions();
            InitializeHomeToolLayout();
            Title += AppProfile.WindowSuffix;
            TrialBannerText.Visibility = AppProfile.IsTrial
                ? Visibility.Visible : Visibility.Collapsed;
            TrialBannerText.Text = TrialModeService.BannerText;
            TrialModeButton.Content = AppProfile.IsTrial
                ? "تصفير التجريبي" : "🧪 تجربة البرنامج";
            TrialSnapshotButton.Visibility = AppProfile.IsTrial
                ? Visibility.Collapsed : Visibility.Visible;
            RefreshSyncBadge();
            LoadVersionInfo();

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
            else if (e.Key == Key.K
                && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                // Ctrl+K بحث شامل (عميل/مشروع/ترخيص) كما في الصورة
                // المعتمدة؛ بحث الأدوات يبقى في مربعه الظاهر.
                HomeGlobalSearchButton_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.F1)
            {
                HomeHelpButton_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }

        // فتح صفحة رئيسية مع توريث حالة هذه النافذة (تكبير/حجم/موضع،
        // وملء الشاشة F11 يعلو عليها داخل الخدمة) ثم إغلاق الحالية
        private void OpenWindowWithFullScreen(Window window)
        {
            WindowStateService.Navigate(this, window);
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

        private int _syncBadgeTick;

        private void UpdateDateTime(object? sender, EventArgs e)
        {
            // تاريخ عربي صريح مهما كانت لغة الجهاز، بأرقام لاتينية
            // كسائر أرقام البرنامج (كان يخرج إنجليزيًا على جهاز إنجليزي)
            DateTimeTextBlock.Text = ArabicDate.FormatLongWithTime(DateTime.Now);
            CopyrightTextBlock.Text = $"© {DateTime.Now.Year} مكتب تريبل إيه للاستشارات الهندسية";

            // شارة المزامنة كل 10 ثوانٍ: المزامنة التلقائية عند بدء التشغيل
            // قد تنتهي (بتحذير أو تنزيل معلّق) بعد فتح الرئيسية، فلا تبقى
            // الشارة على حالة لحظة الفتح. قراءة حالة محلية فقط، لا شبكة.
            if (++_syncBadgeTick >= 10)
            {
                _syncBadgeTick = 0;
                RefreshSyncBadge();
            }
        }

        /// <summary>
        /// شارة حالة المزامنة في الترويسة: تعارض/منع رفع، استعادة بانتظار
        /// مصالحة، تحذير محفوظ، تعارضات دمج، أو تنزيل معلّق بانتظار إعادة
        /// التشغيل. تظهر فقط لمن يملك صلاحية الإعدادات لأن وجهتها بطاقة
        /// المزامنة فيها (Admin/Manager بقرار الأدوار) — غيرهم لا يرى زراً
        /// يقوده لرفض صلاحية.
        /// </summary>
        private void RefreshSyncBadge()
        {
            try
            {
                if (!PermissionService.CanCurrentUser(AppPermission.ManageSettings))
                {
                    SyncStatusBadgeButton.Visibility = Visibility.Collapsed;
                    return;
                }

                SyncBadgeInfo badge = GoogleDriveSyncService.GetSyncBadgeInfo();
                if (!badge.Visible)
                {
                    SyncStatusBadgeButton.Visibility = Visibility.Collapsed;
                    return;
                }

                SyncStatusBadgeText.Text = badge.Text;
                SyncStatusBadgeButton.ToolTip = badge.Detail;
                SyncStatusBadgeButton.Background = new SolidColorBrush(
                    (Color)ColorConverter.ConvertFromString(badge.Severity switch
                    {
                        SyncBadgeSeverity.Conflict => "#922B21",
                        SyncBadgeSeverity.Warning => "#7D6608",
                        _ => "#1A5276"
                    }));
                SyncStatusBadgeButton.BorderBrush = new SolidColorBrush(
                    (Color)ColorConverter.ConvertFromString(badge.Severity switch
                    {
                        SyncBadgeSeverity.Conflict => "#CD6155",
                        SyncBadgeSeverity.Warning => "#D4AC0D",
                        _ => "#5DADE2"
                    }));
                SyncStatusBadgeButton.Visibility = Visibility.Visible;
            }
            catch
            {
                // فشل قراءة الحالة لا يكسر الرئيسية؛ الشارة تختبئ حتى التحديث التالي
                SyncStatusBadgeButton.Visibility = Visibility.Collapsed;
            }
        }

        private void SyncStatusBadgeButton_Click(object sender, RoutedEventArgs e)
        {
            // بيانات معدّلة في مكانين: نافذة الاختيار مباشرة من الرئيسية،
            // من غير المرور بالإعدادات. غير ذلك: بطاقة المزامنة كالمعتاد
            if (GoogleDriveSyncService.CountUnresolvedMergeConflicts() > 0)
            {
                var window = new MergeConflictsWindow(
                    GoogleDriveSyncService.GetLiveDatabasePath())
                {
                    Owner = Window.GetWindow(this)
                };
                window.ShowDialog();
                RefreshSyncBadge();
                return;
            }
            OpenSettings(scrollToCloudSync: true);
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
                        companyTextBlock.Text = SettingsManager.CurrentSettings.CompanyName;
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
                // ملحوظة: قسم الرسم البياني للإشعارات مخفي في الواجهة، فلا نحسبه أصلاً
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
                    // الشارة تعدّ ما تعرضه صفحة الإشعارات فقط
                    // (بلا ازدواج انتهاء العقد المخفي لصالح الحي)
                    var notificationsCount =
                        new NotificationService(context).GetUnreadCount();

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


        private void CheckUserRolePermissions()
        {
            UserRole? currentUserRole = CurrentUser.LoggedInUser?.Role;

            if (currentUserRole.HasValue)
            {
                string userName = CurrentUser.LoggedInUser?.Username ?? "مستخدم";
                UserInfoTextBlock.Text =
                    $"مرحباً {userName} ({PermissionService.RoleDisplayName(currentUserRole)})";
                WelcomeTextBlock.Text = $"مرحباً {userName} في النظام";
            }

            // ظهور الوجهات من مصفوفة الصلاحيات المركزية وحدها
            // (PermissionService) لا من فحوص أدوار مبعثرة هنا.
            // التوزيع يحفظ سلوك الواجهة القائم: شاشات السجلات
            // المالية Admin/Manager/Accountant، الملخصات والتقارير
            // لهم وللعارض، والتشغيلي (مصروفات/مواقع/AutoCAD) لمن
            // يملك الإضافة؛ والحساس (إعدادات/نسخ/مستخدمون/موظفون)
            // Admin/Manager بقرار الأدوار — المدير يراه الآن بعد أن
            // كان Admin فقط. الإخفاء وحده ليس حماية: حراس الفتح
            // داخل الصفحات الحساسة والخدمات يعيدون الفحص فعليًا.
            bool Can(AppPermission permission) =>
                PermissionService.Can(currentUserRole, permission);
            void Show(UIElement? element, AppPermission permission)
            {
                if (element != null)
                    element.Visibility = Can(permission)
                        ? Visibility.Visible : Visibility.Collapsed;
            }

            Show(TransactionsButton, AppPermission.ViewFinancialRecords);
            Show(ClientsButton, AppPermission.ViewFinancialRecords);
            Show(SuppliersButton, AppPermission.ViewFinancialRecords);
            Show(PurchaseInvoicesButton, AppPermission.ViewFinancialRecords);
            Show(SupplierPaymentsButton, AppPermission.ViewFinancialRecords);
            Show(TreasuryButton, AppPermission.ViewFinancialRecords);
            Show(ContractsButton, AppPermission.ViewFinancialRecords);
            Show(WorkflowButton, AppPermission.ViewFinancialRecords);
            Show(AIChatButton, AppPermission.ViewFinancialRecords);

            Show(ClientsSummaryButton, AppPermission.ViewReports);
            Show(DashboardButton, AppPermission.ViewReports);
            Show(SupplierAccountStatementButton, AppPermission.ViewReports);
            Show(ReportsButton, AppPermission.ViewReports);

            Show(OfficeExpensesButton, AppPermission.Create);
            Show(SiteManagementButton, AppPermission.Create);
            Show(AutoCADImportButton, AppPermission.Create);

            Show(SettingsButton, AppPermission.ManageSettings);
            Show(MaterialPricesButton, AppPermission.ManageSettings);
            Show(BackupButton, AppPermission.Backup);
            // المحاسب يدخل صفحة الموظفين لوضع المرفقات فقط (عرض/إضافة/تنزيل)
            if (ManageEmployeesButton != null)
                ManageEmployeesButton.Visibility =
                    Can(AppPermission.ManageEmployees) ||
                    Can(AppPermission.ViewEmployeeAttachments)
                        ? Visibility.Visible : Visibility.Collapsed;
            Show(UserManagementSection, AppPermission.ManageUsers);
            // الشركاء وتوزيع الأرباح للمدير وحده (Admin/Manager):
            // تُخفى البطاقة عن غيره، وحارس الضغط وفتح الصفحة يعيدان الفحص.
            if (PartnersButton != null)
                PartnersButton.Visibility = PartnersPage.IsManager
                    ? Visibility.Visible : Visibility.Collapsed;
        }


        /// <summary>
        /// [بند 14] لوحة صباح المكتب في الرئيسية: بطاقات حالة من
        /// MorningBoardService بالتعريفات الموحدة نفسها في لوحة
        /// التحكم والتصدير. تظهر لمن يملك ViewReports (كملخصات
        /// الأرصدة ومركز التقارير)؛ النقر لوجهة تشغيلية يعيد فحص
        /// صلاحيتها فلا يقود العارض لشاشة لا يملكها.
        /// </summary>
        private void LoadMorningBoard()
        {
            try
            {
                if (!PermissionService.CanCurrentUser(AppPermission.ViewReports))
                {
                    MorningBoardSection.Visibility = Visibility.Collapsed;
                    return;
                }
                MorningBoardSection.Visibility = Visibility.Visible;
                ApplyMorningBoardCollapsedState();

                using var context = new AppDbContext();
                var board = MorningBoardService.Load(context, DateTime.Today);
                var t = board.Treasury;
                string Money(decimal v) => $"{v:N2} ج.م";

                MorningBoardDateText.Text =
                    $"حالة اليوم {board.Date:yyyy-MM-dd} — أرصدة قائمة لحظة الفتح";
                MorningTreasuryTotalText.Text = Money(t.Total);
                MorningTreasuryDetailText.Text =
                    $"كاش {Money(t.Cash)} • بنك {Money(t.Bank)} • محفظة {Money(t.Wallet)} • عهد {Money(t.Custody)}";
                MorningClientsTotalText.Text = Money(board.ClientReceivablesTotal);
                MorningClientsDetailText.Text = board.ClientReceivablesCount > 0
                    ? $"على {board.ClientReceivablesCount} عميل (ملخص الأرصدة)"
                    : "لا مستحقات على العملاء";
                MorningSuppliersTotalText.Text = Money(board.SupplierDueTotal);
                MorningSuppliersDetailText.Text = board.SupplierDueCount > 0
                    ? $"{board.SupplierDueCount} مورد له رصيد مستحق\n{board.DebtAgingText}"
                    : "لا مستحق للموردين";
                MorningCustodyTotalText.Text = Money(t.Custody);
                MorningCustodyDetailText.Text = board.OpenCustodyCount > 0
                    ? $"{board.CustodyCountText}\n{board.OldestCustodyText}"
                    : "لا عهد مفتوحة";
                MorningLicensesTotalText.Text = board.StalledLicensesCount.ToString();
                MorningLicensesDetailText.Text = board.StalledLicensesCount > 0
                    ? $"منها {board.UrgentStalledLicensesCount} عاجلة (تنبيهات ذكية)"
                    : "لا تراخيص واقفة";
                MorningContractsTotalText.Text = board.ExpiringContractsCount.ToString();
                // سيولة متوقعة بمدى سيناريوهين، لصلاحية مالية+تقارير
                // فقط (المشاهد يرى اللوحة ولا يرى السيولة)
                if (Services.CashFlowForecastService.CanView(
                        CurrentUser.LoggedInUser?.Role))
                {
                    var cfItems = Services.CashFlowForecastService
                        .LoadItems(context);
                    var (cfOpening, cfCustody, _) =
                        Services.CashFlowForecastService.LoadOpening(context);
                    var confirmed = Services.CashFlowForecastLogic.Build(
                        cfItems, cfOpening, cfCustody, DateTime.Today, true);
                    var expected = Services.CashFlowForecastLogic.Build(
                        cfItems, cfOpening, cfCustody, DateTime.Today, false);
                    MorningCashFlowText.Visibility = Visibility.Visible;
                    MorningCashFlowText.Text =
                        $"💧 تدفق نقدي 90 يومًا (ختامي): مؤكد فقط " +
                        $"{confirmed.Buckets[2].ClosingBalance:N2} — " +
                        $"مؤكد+متوقع {expected.Buckets[2].ClosingBalance:N2} ج.م؛ " +
                        $"أدنى فترة {expected.LowestClosingBalance:N2} " +
                        $"في «{expected.LowestBucketLabel}»" +
                        (expected.Undated.Count > 0
                            ? $"؛ {expected.Undated.Count} بندًا غير مؤرخ/مقترح خارج الفترات"
                            : "");
                }
                MorningContractsDetailText.Text = board.ExpiringContractsCount > 0
                    ? $"منتهية حديثًا {board.ExpiredContractsCount} • تنتهي خلال 30 يومًا {board.UpcomingContractsCount}"
                    : "لا عقود تنتهي قريبًا";
            }
            catch (Exception ex)
            {
                // فشل اللوحة لا يكسر الرئيسية؛ تختفي حتى فتح تالٍ
                System.Diagnostics.Debug.WriteLine($"Morning board: {ex.Message}");
                MorningBoardSection.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>حالة طي لوحة صباح المكتب من الإعدادات الموحدة.</summary>
        private void ApplyMorningBoardCollapsedState()
        {
            bool collapsed = false;
            try { collapsed = UnifiedSettingsStore.Load().MorningBoardCollapsed; }
            catch { /* إعدادات غير مقروءة: اللوحة مفتوحة افتراضيًا */ }
            MorningBoardCards.Visibility = collapsed
                ? Visibility.Collapsed : Visibility.Visible;
            MorningBoardToggleButton.Content = collapsed ? "▸" : "▾";
            MorningBoardToggleButton.ToolTip = collapsed
                ? "فتح لوحة صباح المكتب (تُحفظ الحالة)"
                : "طي لوحة صباح المكتب (تُحفظ الحالة)";
        }

        private void MorningBoardToggleButton_Click(object sender, RoutedEventArgs e)
        {
            bool collapsed = MorningBoardCards.Visibility == Visibility.Visible;
            MorningBoardCards.Visibility = collapsed
                ? Visibility.Collapsed : Visibility.Visible;
            MorningBoardToggleButton.Content = collapsed ? "▸" : "▾";
            MorningBoardToggleButton.ToolTip = collapsed
                ? "فتح لوحة صباح المكتب (تُحفظ الحالة)"
                : "طي لوحة صباح المكتب (تُحفظ الحالة)";
            try
            {
                var settings = UnifiedSettingsStore.Load();
                settings.MorningBoardCollapsed = collapsed;
                UnifiedSettingsStore.Save(settings);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Morning board collapse save: {ex.Message}");
            }
        }

        private void MorningTreasuryCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, this))
                return;
            TreasuryButton_Click(sender, e);
        }

        private void MorningCustodyCard_Click(object sender, RoutedEventArgs e) =>
            MorningTreasuryCard_Click(sender, e);

        private void MorningClientsCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, this))
                return;
            ClientsSummaryButton_Click(sender, e);
        }

        private void MorningSuppliersCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, this))
                return;
            SupplierAccountStatementButton_Click(sender, e);
        }

        private void MorningLicensesCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, this))
                return;
            WorkflowButton_Click(sender, e);
        }

        private void MorningContractsCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, this))
                return;
            NavigateToContracts();
        }

        /// <summary>فتح العقود داخل الرئيسية (تستخدمها بطاقة اللوحة ولوحة التحكم).</summary>
        public void NavigateToContracts()
        {
            DashboardContent.Visibility = Visibility.Collapsed;
            ContractsContentHost.Visibility = Visibility.Visible;
            ContractsContentHost.Content = new ProfessionalContractsPage(this);
        }


        private void InitializeHomeToolLayout()
        {
            foreach (var item in ClassicHomeToolsControl.Items)
                if (item is UIElement element)
                {
                    _classicHomeToolOrder.Add(element);
                    // Reparenting drops the XAML name scope, so pin the
                    // automation id explicitly for accessibility/smoke.
                    if (element is FrameworkElement fe &&
                        !string.IsNullOrEmpty(fe.Name))
                    {
                        AutomationProperties.SetAutomationId(fe, fe.Name);
                        if (!_homeToolsByKey.TryAdd(fe.Name, element))
                            throw new InvalidOperationException(
                                $"بطاقة رئيسية مكررة: {fe.Name}");
                    }
                }
            try
            {
                var settings = UnifiedSettingsStore.Load();
                ShowAdvancedHomeToolsToggle.IsChecked =
                    settings.ShowAdvancedHomeTools;
                ClassicHomeLayoutToggle.IsChecked =
                    settings.UseClassicHomeLayout;
            }
            catch { /* إعدادات غير مقروءة: مبسط ومتقدم مطوي */ }
            _homeLayoutReady = true;
            ApplyHomeToolLayout();
        }

        private void ApplyHomeToolLayout()
        {
            try { ApplyHomeToolLayoutCore(); }
            catch (InvalidOperationException ex)
            {
                // Guard stays loud in tests/CI; in production the boundary
                // logs and tells the user instead of crashing the office.
                RotatingLogService.WriteInfo("HomeLayoutGuard", ex.Message);
                MessageBox.Show(
                    "تعذر ترتيب أدوات الصفحة الرئيسية. أعد تشغيل البرنامج، وإذا تكرر الأمر أبلغ المسؤول.",
                    "ترتيب الأدوات", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void ApplyHomeToolLayoutCore()
        {
            if (!_homeLayoutReady) return;
            bool classic = ClassicHomeLayoutToggle.IsChecked == true;
            bool showAdvanced =
                ShowAdvancedHomeToolsToggle.IsChecked == true;
            var visible = HomeNavigationCatalog.Search(
                PermissionService.CurrentRole,
                HomeToolSearchBox.Text,
                showAdvanced || classic)
                .Select(d => d.Key)
                .ToHashSet(StringComparer.Ordinal);

            // فصل كل البطاقات من حاويتها الحالية دون لمس handlers
            foreach (var element in _classicHomeToolOrder)
            {
                if (element is FrameworkElement fe)
                {
                    if (fe.Parent is Panel panel)
                        panel.Children.Remove(fe);
                    else
                        ClassicHomeToolsControl.Items.Remove(fe);
                }
            }
            HomeNoResultsText.Visibility =
                visible.Count == 0 && !string.IsNullOrWhiteSpace(HomeToolSearchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            GroupedHomeToolsPanel.Children.Clear();
            ClassicHomeToolsControl.Items.Clear();

            if (classic)
            {
                ClassicHomeToolsControl.Visibility = Visibility.Visible;
                GroupedHomeToolsPanel.Visibility = Visibility.Collapsed;
                foreach (var element in _classicHomeToolOrder)
                {
                    // Only visible cards enter the grid: collapsed items
                    // would reserve empty cells during classic search.
                    if (!IsHomeToolVisible(element, visible)) continue;
                    element.Visibility = Visibility.Visible;
                    ClassicHomeToolsControl.Items.Add(element);
                }
                return;
            }

            ClassicHomeToolsControl.Visibility = Visibility.Collapsed;
            GroupedHomeToolsPanel.Visibility = Visibility.Visible;
            bool searching = !string.IsNullOrWhiteSpace(HomeToolSearchBox.Text);
            if (!searching)
            {
                var tabs = new WrapPanel { Margin = new Thickness(10, 6, 10, 2) };
                foreach (string tabGroup in new[]
                {
                    HomeNavigationCatalog.DailyGroup,
                    HomeNavigationCatalog.SitesGroup,
                    HomeNavigationCatalog.ReportsGroup,
                    HomeNavigationCatalog.AdminGroup
                })
                {
                    var tab = new Button
                    {
                        Content = tabGroup,
                        Height = 36,
                        Padding = new Thickness(16, 0, 16, 0),
                        Margin = new Thickness(0, 0, 8, 0),
                        Cursor = System.Windows.Input.Cursors.Hand,
                        FontSize = 14,
                        FontWeight = tabGroup == _selectedHomeGroup
                            ? FontWeights.Bold : FontWeights.Normal,
                        Background = new SolidColorBrush((Color)ColorConverter
                            .ConvertFromString(tabGroup == _selectedHomeGroup
                                ? "#1E3A5F" : "#EBF5FF")),
                        Foreground = new SolidColorBrush((Color)ColorConverter
                            .ConvertFromString(tabGroup == _selectedHomeGroup
                                ? "#FFFFFF" : "#1A5276")),
                        BorderBrush = new SolidColorBrush((Color)ColorConverter
                            .ConvertFromString("#AED6F1")),
                        BorderThickness = new Thickness(1)
                    };
                    string captured = tabGroup;
                    tab.Click += (_, _) =>
                    {
                        _selectedHomeGroup = captured;
                        ApplyHomeToolLayout();
                    };
                    tabs.Children.Add(tab);
                }
                GroupedHomeToolsPanel.Children.Add(tabs);
            }
            foreach (string group in new[]
            {
                HomeNavigationCatalog.DailyGroup,
                HomeNavigationCatalog.SitesGroup,
                HomeNavigationCatalog.ReportsGroup,
                HomeNavigationCatalog.AdminGroup
            })
            {
                var destinations = HomeNavigationCatalog.Search(
                        PermissionService.CurrentRole,
                        HomeToolSearchBox.Text, showAdvanced)
                    .Where(d => d.Group == group)
                    .ToList();
                if (destinations.Count == 0) continue;
                if (!searching && group != _selectedHomeGroup) continue;
                GroupedHomeToolsPanel.Children.Add(new TextBlock
                {
                    Text = group,
                    FontSize = 17,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(
                        (Color)ColorConverter.ConvertFromString("#1E3A5F")),
                    Margin = new Thickness(10, 14, 10, 4)
                });
                var grid = new UniformGrid { Columns = 8 };
                foreach (var destination in destinations)
                {
                    if (!_homeToolsByKey.TryGetValue(
                            destination.Key, out var element))
                        throw new InvalidOperationException(
                            $"بطاقة رئيسية مفقودة من الخريطة: {destination.Key}");
                    element.Visibility = Visibility.Visible;
                    grid.Children.Add(element);
                }
                if (grid.Children.Count != destinations.Count)
                    throw new InvalidOperationException(
                        $"عدد بطاقات {group} المعروضة {grid.Children.Count} لا يساوي الكتالوج {destinations.Count}");
                GroupedHomeToolsPanel.Children.Add(grid);
            }
        }

        private static bool IsHomeToolVisible(
            UIElement element, HashSet<string> visibleKeys) =>
            element is FrameworkElement fe
            && visibleKeys.Contains(fe.Name);

        private void SaveHomeToolLayoutSettings()
        {
            if (!_homeLayoutReady) return;
            try
            {
                var settings = UnifiedSettingsStore.Load();
                settings.ShowAdvancedHomeTools =
                    ShowAdvancedHomeToolsToggle.IsChecked == true;
                settings.UseClassicHomeLayout =
                    ClassicHomeLayoutToggle.IsChecked == true;
                UnifiedSettingsStore.Save(settings);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Home layout settings save: {ex.Message}");
            }
        }

        private void HomeToolSearchBox_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            if (HomeToolSearchPlaceholder != null)
                HomeToolSearchPlaceholder.Visibility =
                    string.IsNullOrEmpty(HomeToolSearchBox.Text)
                        ? Visibility.Visible : Visibility.Collapsed;
            ApplyHomeToolLayout();
        }

        private void ShowAdvancedHomeToolsToggle_Changed(
            object sender, RoutedEventArgs e)
        {
            SaveHomeToolLayoutSettings();
            ApplyHomeToolLayout();
        }

        private void ClassicHomeLayoutToggle_Changed(
            object sender, RoutedEventArgs e)
        {
            SaveHomeToolLayoutSettings();
            ApplyHomeToolLayout();
        }

        /// <summary>
        /// ترجمة احتياطية كلاسيكية لمفاتيح وجهات الرئيسية الجديدة
        /// (HomeRouteKeys القانونية في سجل W1) إلى النوافذ القائمة،
        /// حتى يدمج W1 هيكل Shell ويستبدلها بسجل الوجهات المركزي.
        /// المعاملات (معرف عميل/مشروع/معاملة ترخيص/مورد/فاتورة)
        /// تُمرَّر حيث تقبلها الشاشة كلاسيكيًا. حدّان معروفان
        /// يُغلقان بعقد Shell عند الدمج لا هنا: contractId (شاشة
        /// العقود الكلاسيكية لا تستقبل معرفًا بأمان من هذه الترجمة)
        /// وintent=add/add-payment (تُفتح الشاشة بلا نموذج إضافة
        /// مباشر) — W1 يمررهما في NavigateRouteAsync.
        /// </summary>
        internal void OpenHomeRoute(HomeRouteRequest request)
        {
            int? Id(string name) =>
                int.TryParse(request.Parameter(name), out var v) ? v : null;
            switch (request.RouteKey)
            {
                case HomeRouteKeys.Treasury:
                    TreasuryButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.ClientsSummary:
                    ClientsSummaryButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.CashFlow:
                    OpenWindowWithFullScreen(new Views.CashFlowForecastWindow()); break;
                case HomeRouteKeys.LicensesWorkflow:
                    if (Id(HomeRouteKeys.ParamWorkflowId) is { } wid)
                        new WorkflowDetailsWindow(wid) { Owner = this }.ShowDialog();
                    else
                        WorkflowButton_Click(this, new RoutedEventArgs());
                    break;
                case HomeRouteKeys.Notifications:
                    OpenNotifications(); break;
                case HomeRouteKeys.Clients:
                    ClientsButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.ClientAccounts:
                    OpenWindowWithFullScreen(Id(HomeRouteKeys.ParamClientId) is { } cid
                        ? new AccountsForm(cid) : new AccountsForm()); break;
                case HomeRouteKeys.PurchaseInvoices:
                    OpenWindowWithFullScreen(Id(HomeRouteKeys.ParamInvoiceId) is { } iid
                        ? new PurchaseInvoicesPage(preselectedInvoiceId: iid)
                        : new PurchaseInvoicesPage()); break;
                case HomeRouteKeys.Sites:
                    if (Id(HomeRouteKeys.ParamProjectId) is { } pid)
                        new SiteProjectDetailsWindow(pid) { Owner = this }.ShowDialog();
                    else
                        SiteManagementButton_Click(this, new RoutedEventArgs());
                    break;
                case HomeRouteKeys.Suppliers:
                    OpenWindowWithFullScreen(Id(HomeRouteKeys.ParamSupplierId) is { } sid
                        ? new SuppliersPage(sid) : new SuppliersPage()); break;
                case HomeRouteKeys.SupplierPayments:
                    SupplierPaymentsButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.Contracts:
                    ContractsButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.Reports:
                    ReportsButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.Todo:
                    TodoListButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.OfficeExpenses:
                    OfficeExpensesButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.Employees:
                    ManageEmployeesButton_Click(this, new RoutedEventArgs()); break;
                case HomeRouteKeys.GlobalSearch:
                    HomeGlobalSearchButton_Click(this, new RoutedEventArgs()); break;
                default:
                    ShowDashboard(); break;
            }
        }

        /// <summary>
        /// معاينة جسم الرئيسية الجديد المستضاف قبل دمج Shell:
        /// نفس المحتوى الذي سيستضيفه W1، بترجمة كلاسيكية للوجهات.
        /// </summary>
        private void NewHomeButton_Click(object sender, RoutedEventArgs e)
        {
            var content = new HomeContentControl();
            var window = new Window
            {
                Title = "TRIPLE.A - الرئيسية",
                Content = content,
                Width = 1280,
                Height = 860,
                MinWidth = 900,
                MinHeight = 620,
                FlowDirection = FlowDirection.RightToLeft,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this
            };
            content.RouteRequested += (_, request) =>
            {
                window.Close();
                OpenHomeRoute(request);
            };
            window.ShowDialog();
        }

        /// <summary>
        /// رجوع من الرئيسية الكلاسيكية إلى Shell بنفس الجلسة
        /// والصلاحيات (W1-wire): الرئيسية الكلاسيكية بلا شريط
        /// جانبي، فهذا الزر مسار الرجوع منها.
        /// </summary>
        private void ShellReturnHomeButton_Click(
            object sender, RoutedEventArgs e) =>
            Views.Shell.ShellWindow.ReturnFromClassic(this);

        private void HomeGlobalSearchButton_Click(
            object sender, RoutedEventArgs e)
        {
            var window = new GlobalSearchWindow { Owner = this };
            window.ShowDialog();
        }

        private void TrialModeButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, this))
                return;
            if (!AppProfile.IsTrial)
            {
                TrialModeService.LaunchTrial();
                MessageBox.Show(
                    $"فتحت النسخة التجريبية المعزولة. الدخول: {TrialModeService.TrialUsername} / {TrialModeService.TrialPassword}",
                    "النسخة التجريبية", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string? typed = Microsoft.VisualBasic.Interaction.InputBox(
                "اكتب: مسح التجريبي\nسيُعاد تسمية مجلد التجربة ثم حذفه وإنشاء بيانات وهمية جديدة. بيانات المكتب لا تتأثر.",
                "تصفير النسخة التجريبية", "");
            if (typed?.Trim() != "مسح التجريبي") return;
            TrialModeService.LaunchTrial(reset: true);
            Application.Current.Shutdown();
        }

        private void TrialSnapshotButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, this))
                return;
            if (!SafeConfirm.Ask(this,
                    "ستُنسخ لقطة من قاعدة المكتب إلى النسخة التجريبية فقط، ولن تعود أي بيانات منها للمكتب. اللقطة ليست حية. متابعة؟",
                    "لقطة للتجريبي", yesText: "نعم، انسخ اللقطة", noText: "لا"))
                return;
            try
            {
                var snapshot = TrialModeService.ImportRealSnapshotToTrial(
                    DataMigration.GetDatabasePath());
                TrialModeService.LaunchTrial();
                MessageBox.Show(
                    $"استُوردت لقطة بيانات المكتب. دخول التجريبي: {TrialModeService.TrialUsername} / {snapshot.Password}\nممنوع مشاركة لقطات منها.",
                    "لقطة للتجريبي", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "لقطة للتجريبي",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void HomeHelpButton_Click(
            object sender, RoutedEventArgs e)
        {
            var window = new HelpWindow(OpenHomeScreenByKey)
            {
                Owner = this
            };
            window.ShowDialog();
        }

        private void OpenHomeScreenByKey(string key)
        {
            if (!HomeNavigationCatalog.CanAccess(
                    PermissionService.CurrentRole, key))
            {
                MessageBox.Show(
                    HomeNavigationCatalog.DeniedReason(
                        PermissionService.CurrentRole, key),
                    "صلاحية غير متاحة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!HomeScreenActions.TryGetValue(key, out var action))
            {
                var ex = new InvalidOperationException(
                    $"لا إجراء فتح لبطاقة الرئيسية: {key}");
                RotatingLogService.WriteInfo("HomeHelpGuard", ex.Message);
                MessageBox.Show("تعذر فتح هذه الشاشة من المساعدة.",
                    "المساعدة", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            action();
        }

        private IReadOnlyDictionary<string, Action>? _homeScreenActions;
        internal IReadOnlyDictionary<string, Action> HomeScreenActions =>
            _homeScreenActions ??= BuildHomeScreenActions();

        private IReadOnlyDictionary<string, Action> BuildHomeScreenActions()
        {
                return new Dictionary<string, Action>(StringComparer.Ordinal)
                {
                    ["TransactionsButton"] = () => TransactionsButton_Click(this, new RoutedEventArgs()),
                    ["ClientsButton"] = () => ClientsButton_Click(this, new RoutedEventArgs()),
                    ["SuppliersButton"] = () => SuppliersButton_Click(this, new RoutedEventArgs()),
                    ["PurchaseInvoicesButton"] = () => PurchaseInvoicesButton_Click(this, new RoutedEventArgs()),
                    ["SupplierPaymentsButton"] = () => SupplierPaymentsButton_Click(this, new RoutedEventArgs()),
                    ["TreasuryButton"] = () => TreasuryButton_Click(this, new RoutedEventArgs()),
                    ["OfficeExpensesButton"] = () => OfficeExpensesButton_Click(this, new RoutedEventArgs()),
                    ["TodoListButton"] = () => TodoListButton_Click(this, new RoutedEventArgs()),
                    ["NotificationsMenuButton"] = () => NotificationsMenuButton_Click(this, new RoutedEventArgs()),
                    ["SiteManagementButton"] = () => SiteManagementButton_Click(this, new RoutedEventArgs()),
                    ["ContractsButton"] = () => ContractsButton_Click(this, new RoutedEventArgs()),
                    ["WorkflowButton"] = () => WorkflowButton_Click(this, new RoutedEventArgs()),
                    ["MaterialPricesButton"] = () => MaterialPricesButton_Click(this, new RoutedEventArgs()),
                    ["AutoCADImportButton"] = () => AutoCADImportButton_Click(this, new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)),
                    ["DashboardButton"] = () => DashboardButton_Click(this, new RoutedEventArgs()),
                    ["ClientsSummaryButton"] = () => ClientsSummaryButton_Click(this, new RoutedEventArgs()),
                    ["SupplierAccountStatementButton"] = () => SupplierAccountStatementButton_Click(this, new RoutedEventArgs()),
                    ["ReportsButton"] = () => ReportsButton_Click(this, new RoutedEventArgs()),
                    ["AIChatButton"] = () => AIChatButton_Click(this, new RoutedEventArgs()),
                    ["ManageEmployeesButton"] = () => ManageEmployeesButton_Click(this, new RoutedEventArgs()),
                    ["PartnersButton"] = () => PartnersButton_Click(this, new RoutedEventArgs()),
                    ["SettingsButton"] = () => SettingsButton_Click(this, new RoutedEventArgs()),
                    ["BackupButton"] = () => BackupButton_Click(this, new RoutedEventArgs()),
                    ["UserManagementSection"] = () => UserManagementButton_Click(this, new RoutedEventArgs()),
                };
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

        private void PartnersButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PartnersPage.RequireManager(this))
                return;
            OpenWindowWithFullScreen(new PartnersPage());
        }

        private void ContractsButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToContracts();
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

        public void SettingsButton_Click(object sender, RoutedEventArgs e) =>
            OpenSettings(scrollToCloudSync: false);

        private void MaterialPricesButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, this))
                return;
            DashboardContent.Visibility = Visibility.Visible;
            ContractsContentHost.Content = null;
            ContractsContentHost.Visibility = Visibility.Collapsed;
            WelcomeSection.Visibility = Visibility.Collapsed;
            MorningBoardSection.Visibility = Visibility.Collapsed;
            MenuScrollViewer.Visibility = Visibility.Collapsed;
            HomeToolsToolbar.Visibility = Visibility.Collapsed;
            MainFrame.Visibility = Visibility.Visible;
            MainFrame.Navigate(new MaterialPricesPage());
        }

        private void OpenSettings(bool scrollToCloudSync)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, this))
                return;
            // إخفاء المحتوى الأصلي وإظهار Frame. الإعدادات داخل
            // DashboardContent، فتُعاد رؤيته ويُخفى مضيف العقود
            // أولًا: القدوم من شارة المزامنة أثناء عرض العقود كان
            // يفتح الإعدادات داخل حاوية مخفية فلا تظهر أصلًا.
            DashboardContent.Visibility = Visibility.Visible;
            ContractsContentHost.Content = null;
            ContractsContentHost.Visibility = Visibility.Collapsed;
            WelcomeSection.Visibility = Visibility.Collapsed;
            MorningBoardSection.Visibility = Visibility.Collapsed;
            MenuScrollViewer.Visibility = Visibility.Collapsed;
            HomeToolsToolbar.Visibility = Visibility.Collapsed;
            MainFrame.Visibility = Visibility.Visible;
            MainFrame.Navigate(new SettingsPage(scrollToCloudSync));
        }

        public void ShowDashboard()
        {
            // إظهار المحتوى الأصلي وإخفاء Frame، مع استعادة حاوية
            // اللوحة نفسها وإخفاء مضيف العقود: زر «الرئيسية» في
            // الإعدادات يجب أن يردّ للوحة ظاهرة دائمًا مهما كان
            // المسار الذي فُتحت منه الإعدادات، لا للوحة مخفية
            // فيبدو الزر صامتًا لا يفعل شيئًا.
            DashboardContent.Visibility = Visibility.Visible;
            ContractsContentHost.Content = null;
            ContractsContentHost.Visibility = Visibility.Collapsed;
            WelcomeSection.Visibility = Visibility.Visible;
            MorningBoardSection.Visibility =
                PermissionService.CanCurrentUser(AppPermission.ViewReports)
                    ? Visibility.Visible : Visibility.Collapsed;
            MenuScrollViewer.Visibility = Visibility.Visible;
            HomeToolsToolbar.Visibility = Visibility.Visible;
            MainFrame.Visibility = Visibility.Collapsed;
            MainFrame.Navigate(null);
            // العودة من الإعدادات قد تكون بعد مصالحة/مزامنة غيّرت الحالة
            RefreshSyncBadge();
        }

        private void BackupButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Backup, this))
                return;
            OpenWindowWithFullScreen(new BackupRestoreWindow());
        }

        private void LogoutButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد تسجيل الخروج؟", "تأكيد تسجيل الخروج", yesText: "نعم، الخروج"))
            {
                // تسجيل خروج فعلي: مسح المستخدم الحالي والعودة لشاشة الدخول
                // (كان الزر يغلق البرنامج كله رغم اسمه)
                SimpleAccountingAppNew.Services.DeviceAudit.TryRecord(
                    SimpleAccountingAppNew.Services.DeviceAuditCategory.Login,
                    "Logout", "سجّل المستخدم الخروج");
                CurrentUser.LoggedInUser = null;
                // تُلتقط الحالة وتُحفظ لما بعد الدخول التالي، ولا تُفرض
                // على شاشة الدخول ثابتة الحجم
                WindowStateService.Navigate(this, new LoginPage(), applyToDestination: false);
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
            // التحديث تثبيت على الجهاز: للمدير وحده كالإعدادات (v02.15.03)
            if (Services.PermissionService.IsDeniedForLoggedInUser(
                    Services.AppPermission.ManageSettings))
            {
                MessageBox.Show(
                    Services.PermissionService.DeniedMessage(
                        Services.PermissionService.CurrentRole,
                        Services.AppPermission.ManageSettings),
                    "صلاحية غير متاحة", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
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
                    var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد إصدار جديد متاح: {release.TagName}\n\nهل تريد تحديث البرنامج الآن؟", "تحديث متاح");

                    if (result)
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
                        else if (string.IsNullOrEmpty(updateService.LastError))
                        {
                            // عند الرفض/الإعلان الصريح عُرض سببه أصلًا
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
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers, this))
                return;
            OpenWindowWithFullScreen(new UserManagementPage());
        }

        private void TodoListButton_Click(object sender, RoutedEventArgs e)
        {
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

            WindowStateService.Navigate(this, todoWindow);
        }

        private void AIChatButton_Click(object sender, RoutedEventArgs e)
        {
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

            WindowStateService.Navigate(this, aiChatWindow);
        }

        private void AutoCADImportButton_Click(object sender, MouseButtonEventArgs e)
        {
            var autocadImportWindow = new Window
            {
                Title = "استيراد من AutoCAD",
                Content = new AutoCADImportPage(),
                Width = 1200,
                Height = 800,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize
            };
            WindowStateService.Navigate(this, autocadImportWindow);
        }

        private void ManageEmployeesButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.CanCurrentUser(AppPermission.ManageEmployees) &&
                !PermissionService.RequireOrWarn(
                    AppPermission.ViewEmployeeAttachments, this))
                return;
            WindowStateService.Navigate(this, new EmployeesPage());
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
            if (e.Key == Key.Escape && !e.Handled)
            {
                // داخل الإعدادات (إطارها ظاهر فوق اللوحة) Escape
                // رجوع للرئيسية، لا تأكيد تسجيل خروج: كان يفتح
                // تأكيد الخروج فوق الإعدادات فيفاجئ المستخدم.
                // Escape المعالج أصلًا (إغلاق قائمة/منتقي تاريخ)
                // يبقى لصاحبه ولا يصل هنا بفضل فحص Handled.
                if (MainFrame.Visibility == Visibility.Visible)
                {
                    ShowDashboard();
                    e.Handled = true;
                    return;
                }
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

            SettingsManager.SettingsChanged -= OnSettingsChanged;
            _dateTimeTimer?.Stop();
            System.Diagnostics.Debug.WriteLine("DateTimeTimer stopped");
            LogShutdownEvent("DateTimeTimer stopped");

            base.OnClosed(e);
        }

        private void LogShutdownEvent(string message) =>
            // سجل واحد مدوّر (بند 20) بدل ملف إغلاق جديد كل مرة
            RotatingLogService.WriteInfo("Shutdown", message);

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
                        // شارة الترويسة من نفس مصدر النسخة (version.json) لا نص ثابت
                        if (!string.IsNullOrWhiteSpace(versionInfo.Version))
                            VersionBadgeTextBlock.Text = versionInfo.Version;
                    }
                }
            }
            catch (Exception ex)
            {
                // في حالة الخطأ، استخدم النص الافتراضي
                // لا تفعل شيئاً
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