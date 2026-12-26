using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew
{
    public partial class NotificationsPage : Page
    {
        // تحميل تدريجي: صفحة واحدة (100) في كل جلب بدل كل
        // الإشعارات، و«عرض المزيد» يجلب التالية. الفلتر/الترتيب
        // في SQL والبحث المطبّع على إسقاط خفيف فلا تضيع نتائج
        // خارج الصفحة الأولى، والإحصائيات تجميعات SQL.
        private const int PageSize = 100;

        private readonly ObservableCollection<NotificationViewModel> _shownNotifications = new();
        private readonly ObservableCollection<SmartAlertViewModel> _shownSmartAlerts = new();
        private List<Notification> _loadedNotifications = new();
        private List<SmartAlert> _smartAlerts = new();
        private List<int> _hiddenDuplicateIds = new();
        private int _matchingCount;
        private int _totalVisibleCount;
        private int _unreadVisibleCount;
        private int _highVisibleCount;
        private bool _exportOrPrintInProgress;
        private bool _initialized;
        private bool _isLoadingPage;
        // رقم جيل التحميل: كل طلب جديد يلغي تطبيق نتيجة سابقه
        // (بحث سريع/فلتر متتابع) فلا تصل نتيجة قديمة فوق أحدث.
        private int _loadGeneration;
        private DispatcherTimer? _searchDebounce;

        public NotificationsPage()
        {
            InitializeComponent();
            NotificationsList.ItemsSource = _shownNotifications;
            SmartAlertsList.ItemsSource = _shownSmartAlerts;
            _searchDebounce = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            _searchDebounce.Tick += (_, _) =>
            {
                _searchDebounce!.Stop();
                _ = LoadNotificationsAsync(reloadSmartAlerts: false);
            };
            ApplyPermissions();
            _initialized = true;
            LoadNotifications();
        }

        /// <summary>
        /// أزرار الإجراءات حسب الصلاحيات (بند 15/17): المعطّل
        /// يحمل سببًا في تلميحه يظهر وهو معطّل، والحراس في
        /// المعالجات يعيدون الفحص فعليًا.
        /// </summary>
        private void ApplyPermissions()
        {
            Gate(MarkAllAsReadButton, AppPermission.Edit, "تحديد الكل كمقروء");
            Gate(DeleteAllButton, AppPermission.Delete, "حذف كل الإشعارات");
            Gate(SendCustomButton, AppPermission.Create, "إرسال إشعار مخصص");
            Gate(ExportButton, AppPermission.Export, "تصدير الإشعارات");
            Gate(PrintButton, AppPermission.Print, "طباعة الإشعارات");
        }

        private static void Gate(Button button, AppPermission permission, string action)
        {
            if (PermissionService.CanCurrentUser(permission))
                return;
            button.IsEnabled = false;
            DisabledButtonTooltips.SetReason(button,
                $"غير متاح: {action} يحتاج صلاحية {PermissionService.PermissionDisplayName(permission)} " +
                $"ودورك الحالي ({PermissionService.RoleDisplayName(PermissionService.CurrentRole)}) لا يملكها.");
        }

        private void LoadNotifications() =>
            _ = LoadNotificationsAsync(reloadSmartAlerts: true);

        /// <summary>
        /// عقد دورة حياة Shell (W1): الصفحة Page مستضافة أصلًا؛
        /// عند تفعيل وجهة الإشعارات ينادي الهيكل هذا التحديث
        /// فتُعاد التنبيهات الحية وقائمة المخزّنة من مصادرها،
        /// ولا تبقى شارة/قائمة قديمة بعد زوال سبب تنبيه.
        /// </summary>
        public Task RefreshAsync() =>
            LoadNotificationsAsync(reloadSmartAlerts: true);

        /// <summary>بيانات صفحة واحدة جُلبت خارج خيط الواجهة.</summary>
        private sealed record PageData(
            List<SmartAlert>? SmartAlerts,
            string? SmartAlertsError,
            List<int> HiddenDuplicateIds,
            int TotalVisible,
            int UnreadVisible,
            int HighVisible,
            int MatchingCount,
            List<Notification> Rows);

        /// <summary>
        /// تحميل غير متزامن: حساب التنبيهات الذكية (~25 استعلامًا)
        /// وجلب الصفحة والإحصائيات كلها على خيط خلفي بسياق خاص،
        /// ولا يصل خيط الواجهة إلا النتيجة الجاهزة. طلب أحدث
        /// أثناء التحميل يلغي تطبيق نتيجة الأقدم (جيل التحميل).
        /// </summary>
        private async Task LoadNotificationsAsync(bool reloadSmartAlerts, bool append = false)
        {
            // حالة الواجهة تُلتقط هنا على خيطها قبل الخلفية
            var filter = CurrentFilter();
            var sort = CurrentSort();
            var search = SearchTextBox?.Text;
            var skip = append ? _loadedNotifications.Count : 0;
            var generation = ++_loadGeneration;
            _isLoadingPage = true;
            if (!append && ShownCountText != null)
                ShownCountText.Text = "جارٍ التحميل…";
            try
            {
                var data = await Task.Run(() =>
                    LoadPageData(reloadSmartAlerts, filter, search, sort, skip));
                if (generation != _loadGeneration)
                    return; // طلب أحدث سبقه: نتيجة قديمة لا تُطبق
                ApplyLoaded(data, append);
            }
            catch (Exception ex)
            {
                if (generation == _loadGeneration)
                    ArabicError.Show(Window.GetWindow(this), "تحميل الإشعارات", ex);
            }
            finally
            {
                if (generation == _loadGeneration)
                    _isLoadingPage = false;
            }
        }

        /// <summary>الجلب الفعلي (خيط خلفي فقط): تنبيهات حية عند الطلب + صفحة + إحصائيات.</summary>
        private static PageData LoadPageData(
            bool reloadSmartAlerts,
            NotificationExportFilter filter,
            string? search,
            NotificationExportSort sort,
            int skip)
        {
            using var context = new AppDbContext();

            List<SmartAlert>? smartAlerts = null;
            string? smartError = null;
            if (reloadSmartAlerts)
            {
                // التنبيهات الحية أولًا حتى يُخفى ازدواجها المخزّن
                // (انتهاء عقد/ترخيص) من العرض لصالحها (بند 17)
                // دون حذف أي صف تاريخي من القاعدة. فشلها لا
                // يعطّل قائمة الإشعارات المخزّنة.
                try
                {
                    smartAlerts = SmartAlertsService.Load(context, DateTime.Today);
                }
                catch (Exception ex)
                {
                    smartAlerts = new List<SmartAlert>();
                    smartError = ex.Message;
                }
            }

            var service = new NotificationService(context);
            var hiddenIds = service.HiddenLiveDuplicateNotificationIds();
            // فلترة صلاحية قبل العرض: ما لا يملك الدور فتح
            // وجهته لا يظهر عنوانه ولا يُحسب في إحصائياته
            var role = PermissionService.CurrentRole;
            var allowedIds = service.VisibleNotificationIds(role);
            if (smartAlerts != null)
                smartAlerts = smartAlerts
                    .Where(a => a.Target == null
                        || a.Target.IsVisibleTo(role))
                    .ToList();
            var visible = context.Notifications.AsNoTracking()
                .Where(n => !hiddenIds.Contains(n.Id)
                    && allowedIds.Contains(n.Id));
            var total = visible.Count();
            var unread = visible.Count(n => !n.IsRead);
            var high = visible.Count(n =>
                n.Priority == NotificationPriority.High ||
                n.Priority == NotificationPriority.Critical);

            var (matching, rows) = QueryViewPage(
                context, filter, search, sort, hiddenIds, skip, PageSize,
                allowedIds);

            return new PageData(smartAlerts, smartError, hiddenIds,
                total, unread, high, matching, rows);
        }

        /// <summary>
        /// صفحة من العرض الحالي: إخفاء المكرر الحي + فلتر + ترتيب
        /// في SQL، والبحث (عنوان/رسالة) بمطابقة البحث الشامل
        /// الموحدة — تطبيع عربي على الطرفين كما ApplyView — على
        /// إسقاط خفيف (Id/عنوان/رسالة) في الذاكرة لأن التطبيع لا
        /// يُترجم إلى SQL؛ ثم تُجلب صفوف الصفحة وحدها كاملة
        /// بترتيبها. مصدر واحد للصفحة واللقطة، والعدّ للمطابق كله.
        /// </summary>
        private static (int Matching, List<Notification> Rows) QueryViewPage(
            AppDbContext context,
            NotificationExportFilter filter,
            string? search,
            NotificationExportSort sort,
            IReadOnlyCollection<int> hiddenDuplicateIds,
            int skip,
            int take,
            IReadOnlyCollection<int>? allowedIds = null)
        {
            var hidden = hiddenDuplicateIds.ToList();
            IQueryable<Notification> query = context.Notifications
                .AsNoTracking()
                .Where(n => !hidden.Contains(n.Id));
            if (allowedIds != null)
            {
                var allowed = allowedIds.ToList();
                query = query.Where(n => allowed.Contains(n.Id));
            }

            query = filter switch
            {
                NotificationExportFilter.Unread =>
                    query.Where(n => !n.IsRead),
                NotificationExportFilter.HighPriority =>
                    query.Where(n => n.Priority == NotificationPriority.High
                                     || n.Priority == NotificationPriority.Critical),
                NotificationExportFilter.MediumPriority =>
                    query.Where(n => n.Priority == NotificationPriority.Medium
                                     || n.Priority == NotificationPriority.Low),
                _ => query
            };

            IOrderedQueryable<Notification> ordered = sort switch
            {
                NotificationExportSort.Newest =>
                    query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id),
                NotificationExportSort.Oldest =>
                    query.OrderBy(n => n.CreatedAt).ThenBy(n => n.Id),
                NotificationExportSort.Priority =>
                    query.OrderByDescending(n => n.Priority)
                        .ThenBy(n => n.IsRead)
                        .ThenByDescending(n => n.CreatedAt)
                        .ThenByDescending(n => n.Id),
                _ => query.OrderBy(n => n.IsRead)
                    .ThenByDescending(n => n.CreatedAt)
                    .ThenByDescending(n => n.Id)
            };

            if (string.IsNullOrWhiteSpace(search))
            {
                return (ordered.Count(),
                    ordered.Skip(skip).Take(take).ToList());
            }

            var matchingIds = ordered
                .Select(n => new { n.Id, n.Title, n.Message })
                .ToList()
                .Where(n => GlobalSearchService.MatchesListQuery(
                    new[] { n.Title, n.Message }, search))
                .Select(n => n.Id)
                .ToList();

            var pageIds = matchingIds.Skip(skip).Take(take).ToList();
            if (pageIds.Count == 0)
                return (matchingIds.Count, new List<Notification>());

            var byId = context.Notifications
                .AsNoTracking()
                .Where(n => pageIds.Contains(n.Id))
                .ToList()
                .ToDictionary(n => n.Id);
            var rows = pageIds
                .Where(byId.ContainsKey)
                .Select(id => byId[id])
                .ToList();
            return (matchingIds.Count, rows);
        }

        /// <summary>تطبيق نتيجة الجلب على الواجهة (خيط الواجهة فقط).</summary>
        private void ApplyLoaded(PageData data, bool append)
        {
            _hiddenDuplicateIds = data.HiddenDuplicateIds;
            _totalVisibleCount = data.TotalVisible;
            _unreadVisibleCount = data.UnreadVisible;
            _highVisibleCount = data.HighVisible;
            _matchingCount = data.MatchingCount;

            if (append)
                _loadedNotifications.AddRange(data.Rows);
            else
                _loadedNotifications = data.Rows;

            if (data.SmartAlerts != null)
            {
                _smartAlerts = data.SmartAlerts;
                _shownSmartAlerts.Clear();
                foreach (var alert in _smartAlerts)
                    _shownSmartAlerts.Add(new SmartAlertViewModel(alert));
                if (SmartAlertsCountText != null)
                    SmartAlertsCountText.Text =
                        _smartAlerts.Count > 0 ? $"({_smartAlerts.Count})" : "";
                if (SmartAlertsEmptyText != null)
                {
                    if (data.SmartAlertsError != null)
                    {
                        SmartAlertsEmptyText.Text = ArabicError.Format(
                            "حساب التنبيهات الذكية", new Exception(data.SmartAlertsError));
                        SmartAlertsEmptyText.Visibility = Visibility.Visible;
                    }
                    else if (_smartAlerts.Count == 0)
                    {
                        SmartAlertsEmptyText.Text =
                            "لا توجد تنبيهات ذكية حاليًا: لا مستحقات، ولا عقود أو رخص قربت تنتهي، ولا تراخيص واقفة، ولا عهد أو مديونية قديمة.";
                        SmartAlertsEmptyText.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        SmartAlertsEmptyText.Visibility = Visibility.Collapsed;
                    }
                }
            }

            if (HiddenDuplicatesText != null)
            {
                var hidden = _hiddenDuplicateIds.Count;
                HiddenDuplicatesText.Text = hidden > 0
                    ? $"أُخفي {hidden} إشعار انتهاء عقد مخزّن مكرر لأن التنبيه الحي أعلاه يغطيه؛ " +
                      "لم يُحذف من القاعدة ويظهر إن قُرئ أو زال التنبيه الحي."
                    : "";
                HiddenDuplicatesText.Visibility =
                    hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            RefreshShownFromLoaded();
            UpdateStatistics();
        }

        /// <summary>
        /// إعادة بناء المعروض من الصفوف المحمّلة محليًا فقط (بلا
        /// قاعدة ولا حساب تنبيهات) — للإجراءات المفردة كتعليق/
        /// حذف/قراءة حتى لا تُعاد الصفحة كلها مع كل إجراء.
        /// </summary>
        private void RefreshShownFromLoaded()
        {
            _shownNotifications.Clear();
            foreach (var notification in _loadedNotifications)
                _shownNotifications.Add(new NotificationViewModel(notification));
            if (LoadMoreButton != null)
                LoadMoreButton.Visibility =
                    _loadedNotifications.Count < _matchingCount
                        ? Visibility.Visible : Visibility.Collapsed;
            if (ShownCountText != null)
                ShownCountText.Text = _matchingCount > 0
                    ? $"عرض {_loadedNotifications.Count} من {_matchingCount}"
                    : "";
        }

        private void LoadMore_Click(object sender, RoutedEventArgs e)
        {
            if (_isLoadingPage || _loadedNotifications.Count >= _matchingCount)
                return;
            _ = LoadNotificationsAsync(reloadSmartAlerts: false, append: true);
        }

        /// <summary>
        /// ملخص واتساب: نص عربي جاهز يُنسخ للحافظة ويُعرض للنسخ اليدوي —
        /// بلا إرسال تلقائي وبلا أرقام هواتف (لا تدخل المدخلات أصلًا).
        /// يُعاد حساب التنبيهات لحظة الضغط حتى لا يُنسخ ملخص قديم.
        /// </summary>
        private async void WhatsAppSummary_Click(object sender, RoutedEventArgs e)
        {
            // إعادة الحساب لحظة الضغط لكن خارج خيط الواجهة
            try
            {
                var alerts = await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    return SmartAlertsService.Load(context, DateTime.Today);
                });
                _smartAlerts = alerts;
                _shownSmartAlerts.Clear();
                foreach (var alert in _smartAlerts)
                    _shownSmartAlerts.Add(new SmartAlertViewModel(alert));
                if (SmartAlertsCountText != null)
                    SmartAlertsCountText.Text =
                        _smartAlerts.Count > 0 ? $"({_smartAlerts.Count})" : "";
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "حساب التنبيهات الذكية", ex);
                return;
            }
            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(_smartAlerts, DateTime.Today);

            var copied = false;
            try
            {
                Clipboard.SetText(summary);
                copied = true;
            }
            catch
            {
                // الحافظة قد تكون مشغولة — النص معروض في النافذة للنسخ اليدوي
            }

            var textBox = new TextBox
            {
                Text = summary,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 14,
                Margin = new Thickness(10)
            };
            var copyButton = new Button
            {
                Content = copied ? "تم النسخ — انسخ مرة أخرى" : "نسخ النص",
                Padding = new Thickness(15, 8, 15, 8),
                Margin = new Thickness(10, 0, 5, 10)
            };
            var closeButton = new Button
            {
                Content = "إغلاق",
                Padding = new Thickness(15, 8, 15, 8),
                Margin = new Thickness(5, 0, 10, 10)
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            buttons.Children.Add(copyButton);
            buttons.Children.Add(closeButton);

            var layout = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);
            layout.Children.Add(textBox);

            var window = new Window
            {
                Title = "ملخص واتساب — جاهز للنسخ (لا يُرسل تلقائيًا)",
                Content = layout,
                Width = 560,
                Height = 520,
                FlowDirection = FlowDirection.RightToLeft,
                Owner = Window.GetWindow(this),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            copyButton.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(summary);
                    copyButton.Content = "تم النسخ";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"تعذّر النسخ للحافظة: {ex.Message}\nحدّد النص وانسخه يدويًا.",
                        "نسخ", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            closeButton.Click += (_, _) => window.Close();
            window.ShowDialog();
        }

        private void OpenSmartAlert_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is SmartAlertViewModel viewModel)
                OpenTarget(viewModel.Target);
        }

        private void OpenNotificationTarget_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not NotificationViewModel viewModel)
                return;
            MarkNotificationRead(viewModel.Id);
            OpenTarget(viewModel.Target);
        }

        private void MarkNotificationRead(int notificationId)
        {
            try
            {
                using var context = new AppDbContext();
                var notification = context.Notifications.FirstOrDefault(n => n.Id == notificationId);
                if (notification != null && !notification.IsRead)
                {
                    notification.IsRead = true;
                    notification.ReadAt = DateTime.Now;
                    context.SaveChanges();
                    ApplyLocalRead(notificationId);
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationsPage.MarkNotificationRead");
            }
        }

        /// <summary>
        /// انعكاس «قُرئ» على الحالة المحلية فقط: تحديث الصف
        /// المحمّل والعدّادات، وإخراجه من عرض «غير مقروء» إن كان
        /// هو الفلتر — بلا إعادة جلب ولا حساب تنبيهات.
        /// </summary>
        private void ApplyLocalRead(int notificationId)
        {
            var row = _loadedNotifications.FirstOrDefault(n => n.Id == notificationId);
            if (row == null || row.IsRead)
                return;
            row.IsRead = true;
            row.ReadAt = DateTime.Now;
            if (_unreadVisibleCount > 0)
                _unreadVisibleCount--;
            if (CurrentFilter() == NotificationExportFilter.Unread)
            {
                _loadedNotifications.Remove(row);
                if (_matchingCount > 0)
                    _matchingCount--;
            }
            RefreshShownFromLoaded();
            UpdateStatistics();
        }

        /// <summary>
        /// نقل الإشعار/التنبيه إلى شاشة عنصره المرتبط (بند 17)
        /// مع احترام الصلاحيات وحارس التغييرات عبر التنقل
        /// المركزي. تفاصيل المشروع/المعاملة حوارات مملوكة فوق
        /// الإشعارات؛ الباقي صفحات رئيسية تحل محلها.
        /// </summary>
        private void OpenTarget(NotificationTarget? target)
        {
            if (target == null)
            {
                MessageBox.Show(
                    "هذا الإشعار لا يحمل عنصرًا مرتبطًا يمكن فتحه. ما تفعل: راجع نصه أو ابحث عن العنصر بالبحث الشامل (Ctrl+K).",
                    "لا وجهة مرتبطة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Window? owner = Window.GetWindow(this);
            bool allowed = target.Kind == NotificationTargetKind.Employee
                ? PermissionService.CanCurrentUser(AppPermission.ManageEmployees) ||
                  PermissionService.CanCurrentUser(AppPermission.ViewEmployeeAttachments)
                : PermissionService.CanCurrentUser(target.RequiredPermission);
            if (!allowed)
            {
                PermissionService.RequireOrWarn(
                    target.Kind == NotificationTargetKind.Employee
                        ? AppPermission.ManageEmployees
                        : target.RequiredPermission, owner);
                return;
            }

            try
            {
                switch (target.Kind)
                {
                    case NotificationTargetKind.SiteProject when target.Id.HasValue:
                        new SiteProjectDetailsWindow(target.Id.Value) { Owner = owner }.ShowDialog();
                        LoadNotifications();
                        return;
                    case NotificationTargetKind.LicenseWorkflow when target.Id.HasValue:
                        new WorkflowDetailsWindow(target.Id.Value) { Owner = owner }.ShowDialog();
                        LoadNotifications();
                        return;
                }

                Window destination = target.Kind switch
                {
                    NotificationTargetKind.Client => new AccountsForm(target.Id),
                    NotificationTargetKind.LicenseContract =>
                        new ProfessionalContractsWindow(target.Id, GlobalSearchContractSource.License),
                    NotificationTargetKind.SupervisionContract =>
                        new ProfessionalContractsWindow(target.Id, GlobalSearchContractSource.Supervision),
                    // العقد القديم لا صفحة عرض بعينه: يُفتح قسم العقود
                    NotificationTargetKind.LegacyContract => new ProfessionalContractsWindow(),
                    NotificationTargetKind.Employee => new EmployeesPage(target.Id),
                    NotificationTargetKind.Supplier => new SuppliersPage(target.Id),
                    NotificationTargetKind.Treasury => new TreasuryWindow(),
                    NotificationTargetKind.DocumentExpiry =>
                        new DocumentExpiriesWindow(target.Id),
                    NotificationTargetKind.EmployeeDocumentExpiry =>
                        new DocumentExpiriesWindow(target.Id),
                    NotificationTargetKind.SupplierQuoteRequest =>
                        new SupplierQuotesWindow(target.Id),
                    NotificationTargetKind.WorkflowDashboard => new WorkflowDashboard(),
                    NotificationTargetKind.OwnersAssociation =>
                        Views.OwnersUnion.OwnersUnionContent
                            .CreateWindow(target.Id),
                    _ => new HomePage()
                };
                WindowStateService.Navigate(owner, destination);
            }
            catch (Exception ex)
            {
                ArabicError.Show(owner, "فتح العنصر المرتبط بالإشعار", ex);
            }
        }

        /// <summary>فلتر الشاشة المطبق فعلًا الآن (أزرار الراديو).</summary>
        private NotificationExportFilter CurrentFilter()
        {
            if (UnreadRadio?.IsChecked == true)
                return NotificationExportFilter.Unread;
            if (HighPriorityRadio?.IsChecked == true)
                return NotificationExportFilter.HighPriority;
            if (MediumPriorityRadio?.IsChecked == true)
                return NotificationExportFilter.MediumPriority;
            return NotificationExportFilter.All;
        }

        /// <summary>ترتيب الشاشة المطبق فعلًا الآن؛ بلا اختيار يبقى ترتيب التحميل.</summary>
        private NotificationExportSort CurrentSort()
        {
            if (SortComboBox?.SelectedItem is ComboBoxItem item && item.Tag != null)
            {
                return item.Tag.ToString() switch
                {
                    "Newest" => NotificationExportSort.Newest,
                    "Oldest" => NotificationExportSort.Oldest,
                    "Priority" => NotificationExportSort.Priority,
                    _ => NotificationExportSort.ScreenOrder
                };
            }
            return NotificationExportSort.ScreenOrder;
        }

        private void UpdateStatistics()
        {
            if (TotalCountText != null)
                TotalCountText.Text = _totalVisibleCount.ToString();
            if (UnreadCountText != null)
                UnreadCountText.Text = _unreadVisibleCount.ToString();
            if (HighPriorityCountText != null)
                HighPriorityCountText.Text = _highVisibleCount.ToString();
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            if (!_initialized)
                return;
            // صفحة أولى من العرض الجديد فقط، بلا حساب تنبيهات ذكية
            _ = LoadNotificationsAsync(reloadSmartAlerts: false);
        }

        private async void MarkAllAsRead_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            try
            {
                await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    // تحديث SQL واحد عبر الخدمة (بند 20)؛ حارس
                    // الصلاحية أعلاه وفي الخدمة معًا.
                    new NotificationService(context).MarkAllAsRead();
                });

                // انعكاس محلي فقط: لا إعادة جلب ولا حساب تنبيهات.
                // المخفي المكرر صار مقروءًا فيظهر تاريخًا عند
                // التحديث التالي؛ حتى ذلك الحين تبقى أعداد
                // المعروض كما هي عدا غير المقروء = صفر.
                foreach (var row in _loadedNotifications)
                    row.IsRead = true;
                _unreadVisibleCount = 0;
                if (CurrentFilter() == NotificationExportFilter.Unread)
                {
                    _loadedNotifications.Clear();
                    _matchingCount = 0;
                }
                RefreshShownFromLoaded();
                UpdateStatistics();
                MessageBox.Show("تم تحديد جميع الإشعارات كمقروءة", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحديد الإشعارات كمقروءة", ex);
            }
        }

        private async void DeleteAll_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;
            // تأكيد حذف خطر: الافتراضي «لا» وEnter لا يعني نعم
            bool result = SafeConfirm.Ask(Window.GetWindow(this),
                $"هل أنت متأكد من حذف جميع الإشعارات ({_totalVisibleCount} إشعار معروض، والمخفي المكرر أيضًا)؟ لا يمكن التراجع. إشعار المبلغ التلقائي لن يعود بنفس المبلغ، وسيظهر من جديد إذا تغيّر المبلغ.",
                "تأكيد الحذف", yesText: "نعم، احذف الكل", noText: "لا، إلغاء");
            if (result)
            {
                try
                {
                    await Task.Run(() =>
                    {
                        using var context = new AppDbContext();
                        // عبر الخدمة حتى يُسجَّل إخفاء أسباب
                        // إشعارات المبلغ بنفس مبالغها فلا تعود
                        // في الفحص الدوري التالي.
                        new NotificationService(context).DeleteAllNotifications();
                    });

                    // تصفير محلي؛ التنبيهات الحية تبقى (تُحسب من البيانات)
                    _loadedNotifications.Clear();
                    _hiddenDuplicateIds.Clear();
                    _matchingCount = 0;
                    _totalVisibleCount = 0;
                    _unreadVisibleCount = 0;
                    _highVisibleCount = 0;
                    if (HiddenDuplicatesText != null)
                    {
                        HiddenDuplicatesText.Text = "";
                        HiddenDuplicatesText.Visibility = Visibility.Collapsed;
                    }
                    RefreshShownFromLoaded();
                    UpdateStatistics();
                    MessageBox.Show("تم حذف جميع الإشعارات", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حذف الإشعارات", ex);
                }
            }
        }

#if DEBUG
        // زر/معالج الإشعار التجريبي متاح في نسخ التطوير فقط — لا يظهر في نسخة الإنتاج
        private void CreateTestNotification_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var notification = new Notification
                    {
                        Title = "إشعار تجريبي",
                        Message = $"هذا إشعار تجريبي تم إنشاؤه في {DateTime.Now:HH:mm:ss}",
                        Type = NotificationType.General,
                        Priority = NotificationPriority.Medium,
                        IsRead = false,
                        CreatedAt = DateTime.Now
                    };

                    context.Notifications.Add(notification);
                    context.SaveChanges();
                }

                LoadNotifications();
                MessageBox.Show("تم إنشاء إشعار تجريبي بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إنشاء الإشعار التجريبي: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

#endif

        private async void CheckNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // الفحص (تنظيف + توليد، ~25 استعلامًا) خارج خيط
                // الواجهة بسياق خاص، ثم إعادة تحميل الصفحة.
                await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    new NotificationService(context).CheckAndGenerateNotifications();
                });

                await LoadNotificationsAsync(reloadSmartAlerts: true);
                MessageBox.Show("تم إجراء الفحص الآن وتحديث الإشعارات", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فحص الإشعارات الآن", ex);
            }
        }

        private async void RefreshNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await LoadNotificationsAsync(reloadSmartAlerts: true);
                MessageBox.Show("تم تحديث الإشعارات بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحديث الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SendCustomNotification_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            var title = Microsoft.VisualBasic.Interaction.InputBox("أدخل عنوان الإشعار:", "إرسال إشعار مخصص", "");
            if (string.IsNullOrEmpty(title))
                return;

            var message = Microsoft.VisualBasic.Interaction.InputBox("أدخل رسالة الإشعار:", "إرسال إشعار مخصص", "");
            if (string.IsNullOrEmpty(message))
                return;

            var useReminder = SafeConfirm.Ask(Window.GetWindow(this),
                "هل تريد تحديد موعد للتذكير؟", "تذكير مجدول",
                yesText: "نعم، حدّد موعدًا", noText: "لا، بدون تذكير");

            DateTime? reminderDate = null;
            if (useReminder)
            {
                var dateInput = Microsoft.VisualBasic.Interaction.InputBox(
                    "أدخل التاريخ والوقت (مثال: 2026-10-22 14:30):",
                    "موعد التذكير",
                    DateTime.Now.AddDays(1).ToString("yyyy-MM-dd HH:mm")
                );

                if (!string.IsNullOrEmpty(dateInput) && DateTime.TryParse(dateInput, out var parsedDate))
                {
                    reminderDate = parsedDate;
                }
                else
                {
                    MessageBox.Show("تنسيق التاريخ غير صحيح. سيتم إنشاء الإشعار بدون تذكير مجدول.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            try
            {
                using (var context = new AppDbContext())
                {
                    var now = DateTime.Now;
                    // تذكير مستقبلي يُنشأ مقروءًا حتى لا يظهر في
                    // الشارة قبل موعده؛ المجدول يقلبه غير مقروء
                    // عند حلول ReminderDate.
                    bool futureReminder = reminderDate.HasValue &&
                                          reminderDate.Value > now;
                    var notification = new Notification
                    {
                        Title = title,
                        Message = message,
                        Type = NotificationType.General,
                        Priority = reminderDate.HasValue ? NotificationPriority.High : NotificationPriority.Medium,
                        IsRead = futureReminder,
                        ReadAt = futureReminder ? now : null,
                        CreatedAt = now,
                        ReminderDate = reminderDate,
                        IsReminderSent = false
                    };

                    context.Notifications.Add(notification);
                    context.SaveChanges();
                }

                // صفحة أولى محدثة فقط، بلا حساب تنبيهات ذكية
                await LoadNotificationsAsync(reloadSmartAlerts: false);

                var reminderText = reminderDate.HasValue ?
                    $"سيتم تذكيرك في: {ArabicDate.FormatWithTime(reminderDate.Value)}" :
                    "تم إنشاء الإشعار بدون تذكير مجدول";

                MessageBox.Show($"تم إرسال الإشعار بنجاح!\n\n{reminderText}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إرسال الإشعار", ex);
            }
        }

        /// <summary>
        /// لقطة واحدة لحظة الضغط: استعلام طازج خارج خيط الواجهة
        /// بفلتر وبحث وترتيب الشاشة المطبقة فعلًا (كل المطابق،
        /// بلا سقف الصفحة — التصدير/الطباعة فعل صريح بطلب
        /// المستخدم)، ونفس إخفاء المكرر الحي كما الشاشة فالمُصدَّر
        /// هو المعروض. لا يُصدَّر الكل أبدًا عند وجود فلتر/بحث.
        /// الشاشة تُحدَّث من اللقطة ذاتها (أول صفحة منها +
        /// إحصائياتها) حتى لا يختلف المُصدَّر عما يراه المستخدم.
        /// </summary>
        private async Task<ReportDocument> BuildSnapshotDocumentAsync()
        {
            var filter = CurrentFilter();
            var sort = CurrentSort();
            var searchText = SearchTextBox?.Text ?? string.Empty;

            var snapshot = await Task.Run(() =>
            {
                using var context = new AppDbContext();
                var service = new NotificationService(context);
                var hiddenIds = service.HiddenLiveDuplicateNotificationIds();
                var allowedIds = service.VisibleNotificationIds(
                    PermissionService.CurrentRole);
                var visible = context.Notifications.AsNoTracking()
                    .Where(n => !hiddenIds.Contains(n.Id)
                        && allowedIds.Contains(n.Id));
                var rows = QueryViewPage(context, filter, searchText, sort,
                    hiddenIds, skip: 0, take: int.MaxValue, allowedIds).Rows;
                return (Rows: rows, HiddenIds: hiddenIds,
                    Total: visible.Count(),
                    Unread: visible.Count(n => !n.IsRead),
                    High: visible.Count(n =>
                        n.Priority == NotificationPriority.High ||
                        n.Priority == NotificationPriority.Critical));
            });

            _hiddenDuplicateIds = snapshot.HiddenIds;
            _totalVisibleCount = snapshot.Total;
            _unreadVisibleCount = snapshot.Unread;
            _highVisibleCount = snapshot.High;
            _matchingCount = snapshot.Rows.Count;
            _loadedNotifications = snapshot.Rows.Take(PageSize).ToList();
            RefreshShownFromLoaded();
            UpdateStatistics();

            return NotificationsReportBuilder.Build(
                snapshot.Rows,
                totalCount: snapshot.Total,
                filter: filter,
                searchText: searchText,
                sort: sort,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                issuedAt: DateTime.Now);
        }

        private async void ExportNotifications_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = await BuildSnapshotDocumentAsync();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير الإشعارات", ex, "خطأ في التصدير");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// الطباعة من نفس مستند التقرير: نافذة معاينة/طباعة موحدة
        /// (معاينة BuildGeneric، طباعة مباشرة على طابعة مختارة،
        /// وحفظ PDF/HTML/Excel من النافذة) — لا PDF مؤقت للطابعة
        /// الافتراضية ولا مسار طباعة منفصل.
        /// </summary>
        private async void PrintNotifications_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = await BuildSnapshotDocumentAsync();
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة الإشعارات", ex, "خطأ في الطباعة");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private void SortChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized)
                return;
            _ = LoadNotificationsAsync(reloadSmartAlerts: false);
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_initialized || _searchDebounce == null)
                return;
            // Debounce: لا استعلام مع كل حرف؛ 300ms بعد آخر حرف
            // فقط، وأي تحميل أقدم تُلغى نتيجته بجيل التحميل.
            _searchDebounce!.Stop();
            _searchDebounce.Start();
        }

        private void ViewNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                try
                {
                    // تعليم مقروء + انعكاس محلي، بلا إعادة تحميل الصفحة
                    MarkNotificationRead(viewModel.Id);

                    string commentText = !string.IsNullOrEmpty(viewModel.Comment) ? $"\n\nالتعليق: {viewModel.Comment}" : "";
                    MessageBox.Show(
                        $"العنوان: {viewModel.Title}\n\n" +
                        $"الرسالة: {viewModel.Message}\n\n" +
                        $"التاريخ: {viewModel.CreatedAtFormatted}\n\n" +
                        $"الأولوية: {viewModel.PriorityName}{commentText}",
                        "تفاصيل الإشعار",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information
                    );
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "عرض الإشعار", ex);
                }
            }
        }

        private void AddComment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                try
                {
                    var currentComment = viewModel.Comment ?? "";
                    var comment = Microsoft.VisualBasic.Interaction.InputBox(
                        "أدخل تعليقك على هذا الإشعار:",
                        "إضافة تعليق",
                        currentComment
                    );

                    // إلغاء InputBox يعيد نصاً فارغاً — لا نمسح التعليق الحالي عند الإلغاء
                    if (!string.IsNullOrWhiteSpace(comment))
                    {
                        using (var context = new AppDbContext())
                        {
                            var notification = context.Notifications.FirstOrDefault(n => n.Id == viewModel.Id);
                            if (notification != null)
                            {
                                notification.Comment = comment;
                                context.SaveChanges();
                            }
                        }

                        // انعكاس محلي فقط
                        var row = _loadedNotifications.FirstOrDefault(n => n.Id == viewModel.Id);
                        if (row != null)
                            row.Comment = comment;
                        RefreshShownFromLoaded();
                        MessageBox.Show("تم حفظ التعليق بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حفظ تعليق الإشعار", ex);
                }
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SafeConfirm.Ask(Window.GetWindow(this),
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج",
                    yesText: "نعم، الخروج", noText: "لا، البقاء"))
            {
                Application.Current.Shutdown();
            }
        }

        private void DeleteNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                    return;
                bool result = SafeConfirm.Ask(Window.GetWindow(this),
                    "هل أنت متأكد من حذف هذا الإشعار؟ إشعار المبلغ التلقائي لن يعود بنفس المبلغ، وسيظهر من جديد إذا تغيّر المبلغ.", "تأكيد الحذف",
                    yesText: "نعم، احذف", noText: "لا، إلغاء");
                if (result)
                {
                    try
                    {
                        using (var context = new AppDbContext())
                        {
                            // عبر الخدمة حتى يُخفى سبب إشعار
                            // المبلغ بنفس مبلغه حتى يتغيّر.
                            new NotificationService(context)
                                .DeleteNotification(viewModel.Id);
                        }

                        // إزالة محلية وتعديل العدّادات، بلا إعادة تحميل
                        var row = _loadedNotifications.FirstOrDefault(n => n.Id == viewModel.Id);
                        if (row != null)
                        {
                            _loadedNotifications.Remove(row);
                            if (_matchingCount > 0) _matchingCount--;
                            if (_totalVisibleCount > 0) _totalVisibleCount--;
                            if (!row.IsRead && _unreadVisibleCount > 0) _unreadVisibleCount--;
                            if ((row.Priority == NotificationPriority.High ||
                                 row.Priority == NotificationPriority.Critical) &&
                                _highVisibleCount > 0)
                                _highVisibleCount--;
                        }
                        RefreshShownFromLoaded();
                        UpdateStatistics();
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حذف الإشعار", ex);
                    }
                }
            }
        }
    }

    /// <summary>عرض تنبيه ذكي حي في اللوحة (لون الأولوية بنفس ألوان الإشعارات).</summary>
    public class SmartAlertViewModel
    {
        public SmartAlertViewModel(SmartAlert alert)
        {
            Target = alert.Target;
            OpenLabel = alert.OpenLabel;
            KindLabel = alert.KindLabel;
            Title = alert.Title;
            Detail = alert.Detail;
            DueText = alert.DueText;
            PriorityLabel = alert.PriorityLabel;
            PriorityColor = alert.Priority switch
            {
                NotificationPriority.Critical => new SolidColorBrush(Color.FromRgb(192, 57, 43)),
                NotificationPriority.High => new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                NotificationPriority.Medium => new SolidColorBrush(Color.FromRgb(243, 156, 18)),
                _ => new SolidColorBrush(Color.FromRgb(46, 204, 113))
            };
        }

        public NotificationTarget? Target { get; }
        public string OpenLabel { get; }
        public string KindLabel { get; }
        public string Title { get; }
        public string Detail { get; }
        public string DueText { get; }
        public string PriorityLabel { get; }
        public Brush PriorityColor { get; }
    }

    public class NotificationViewModel
    {
        public NotificationViewModel(Notification notification)
        {
            Id = notification.Id;
            Title = notification.Title;
            Message = notification.Message;
            Type = notification.Type;
            TypeName = GetNotificationTypeName(notification.Type);
            Priority = notification.Priority;
            PriorityName = GetPriorityName(notification.Priority);
            IsRead = notification.IsRead;
            CreatedAt = notification.CreatedAt;
            CreatedAtFormatted = FormatDate(notification.CreatedAt);
            ActionUrl = notification.ActionUrl;
            ActionButtonText = notification.ActionButtonText;
            Comment = !string.IsNullOrEmpty(notification.Comment) ? notification.Comment : null;
            ReminderDate = notification.ReminderDate;
            ReminderDateFormatted = notification.ReminderDate.HasValue ? FormatReminderDate(notification.ReminderDate.Value) : null;
            if (string.IsNullOrEmpty(ReminderDateFormatted))
                ReminderDateFormatted = null;
            PriorityColor = GetPriorityColor(notification.Priority);
            Target = NotificationTarget.FromStored(notification);
        }

        public int Id { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
        public NotificationType Type { get; set; }
        public string TypeName { get; set; }
        public NotificationPriority Priority { get; set; }
        public string PriorityName { get; set; }
        public bool IsRead { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CreatedAtFormatted { get; set; }
        public string? ActionUrl { get; set; }
        public string? ActionButtonText { get; set; }
        public string? Comment { get; set; }
        public DateTime? ReminderDate { get; set; }
        public string? ReminderDateFormatted { get; set; }
        public Brush PriorityColor { get; set; }
        public NotificationTarget? Target { get; set; }
        public string OpenLabel => Target?.OpenLabel ?? "فتح المرتبط";
        public Visibility OpenVisibility =>
            Target != null ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>
        /// سطر اسم النوع تحت العنوان يُخفى إن طابق العنوان حرفيًا
        /// (إشعار المورد عنوانه ونوعه «رصيد مستحق للمورد» معًا
        /// فكان يظهر مكررًا داخل البطاقة نفسها) — يشمل الصفوف
        /// المخزّنة القائمة لا الجديدة فقط.
        /// </summary>
        public Visibility TypeNameVisibility =>
            string.Equals((Title ?? string.Empty).Trim(),
                          (TypeName ?? string.Empty).Trim(),
                          StringComparison.Ordinal)
                ? Visibility.Collapsed : Visibility.Visible;

        // نفس خريطة أسماء الأنواع في HomePage.GetNotificationTypeName — يجب أن تبقيا متطابقتين
        internal static string GetNotificationTypeName(NotificationType type)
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

        internal static string GetPriorityName(NotificationPriority priority)
        {
            return priority switch
            {
                NotificationPriority.Critical => "عاجل جداً",
                NotificationPriority.High => "عاجل",
                NotificationPriority.Medium => "متوسط",
                NotificationPriority.Low => "عادي",
                _ => "غير محدد"
            };
        }

        private string FormatDate(DateTime date)
        {
            var now = DateTime.Now;
            var span = now - date;

            if (span.TotalMinutes < 1)
                return "الآن";
            if (span.TotalMinutes < 60)
                return $"منذ {(int)span.TotalMinutes} دقيقة";
            if (span.TotalHours < 24)
                return $"منذ {(int)span.TotalHours} ساعة";
            if (span.TotalDays < 7)
                return $"منذ {(int)span.TotalDays} يوم";
            if (span.TotalDays < 30)
                return $"منذ {(int)(span.TotalDays / 7)} أسبوع";
            if (span.TotalDays < 365)
                return $"منذ {(int)(span.TotalDays / 30)} شهر";
            return ArabicDate.Format(date);
        }

        private string FormatReminderDate(DateTime date)
        {
            var now = DateTime.Now;
            var span = date - now;

            if (span.TotalMinutes < 0)
                return "تم التذكير";
            if (span.TotalMinutes < 60)
                return $"خلال {(int)span.TotalMinutes} دقيقة";
            if (span.TotalHours < 24)
                return $"خلال {(int)span.TotalHours} ساعة";
            if (span.TotalDays < 7)
                return $"خلال {(int)span.TotalDays} يوم";
            if (span.TotalDays < 30)
                return $"خلال {(int)(span.TotalDays / 7)} أسبوع";
            if (span.TotalDays < 365)
                return $"خلال {(int)(span.TotalDays / 30)} شهر";
            return ArabicDate.FormatWithTime(date);
        }

        private Brush GetPriorityColor(NotificationPriority priority)
        {
            return priority switch
            {
                NotificationPriority.Critical => new SolidColorBrush(Color.FromRgb(192, 57, 43)),
                NotificationPriority.High => new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                NotificationPriority.Medium => new SolidColorBrush(Color.FromRgb(243, 156, 18)),
                NotificationPriority.Low => new SolidColorBrush(Color.FromRgb(46, 204, 113)),
                _ => new SolidColorBrush(Color.FromRgb(149, 165, 166))
            };
        }
    }

    /// <summary>فلاتر شاشة الإشعارات كما هي في أزرار الراديو.</summary>
    public enum NotificationExportFilter
    {
        All,
        Unread,
        /// <summary>زر «عاجل»: High + Critical.</summary>
        HighPriority,
        /// <summary>زر «عادي»: Medium + Low (كما تطبقه الشاشة فعلًا).</summary>
        MediumPriority
    }

    /// <summary>ترتيب شاشة الإشعارات كما هو في قائمة الترتيب.</summary>
    public enum NotificationExportSort
    {
        /// <summary>بلا اختيار في القائمة: ترتيب التحميل (غير المقروء أولًا ثم الأحدث).</summary>
        ScreenOrder,
        Newest,
        Oldest,
        Priority
    }

    /// <summary>
    /// بناء مستند «الإشعارات» الموحد من لقطة صفوف جاهزة — منطق خالص بلا
    /// واجهة ولا قاعدة بيانات حتى يُختبر ببيانات اصطناعية. نفس المستند
    /// يغذي Excel/HTML/PDF وCSV الإضافي والطباعة عبر نواة التصدير،
    /// وApplyView هي مصدر دلالات الفلتر/البحث/الترتيب الوحيد للشاشة
    /// واللقطة معًا.
    /// </summary>
    public static class NotificationsReportBuilder
    {
        public const string ReportTitle = "الإشعارات";
        public const string PeriodText = "كل الفترات";

        /// <summary>
        /// تطبيق فلتر وبحث وترتيب الشاشة على صفوف بترتيب التحميل:
        /// البحث احتواء نصي في العنوان والرسالة فقط (كما الشاشة)،
        /// والترتيب ثابت (stable) فيحفظ ترتيب التحميل عند التساوي.
        /// </summary>
        public static List<Notification> ApplyView(
            IReadOnlyList<Notification> all,
            NotificationExportFilter filter,
            string? searchText,
            NotificationExportSort sort)
        {
            IEnumerable<Notification> filtered = filter switch
            {
                NotificationExportFilter.Unread =>
                    all.Where(n => !n.IsRead),
                NotificationExportFilter.HighPriority =>
                    all.Where(n => n.Priority == NotificationPriority.High
                                   || n.Priority == NotificationPriority.Critical),
                NotificationExportFilter.MediumPriority =>
                    all.Where(n => n.Priority == NotificationPriority.Medium
                                   || n.Priority == NotificationPriority.Low),
                _ => all
            };

            if (!string.IsNullOrEmpty(searchText))
            {
                // مطابقة البحث الشامل الموحدة (تطبيع عربي على الطرفين)
                filtered = filtered.Where(n =>
                    GlobalSearchService.MatchesListQuery(
                        new[] { n.Title, n.Message }, searchText));
            }

            filtered = sort switch
            {
                NotificationExportSort.Newest => filtered.OrderByDescending(n => n.CreatedAt),
                NotificationExportSort.Oldest => filtered.OrderBy(n => n.CreatedAt),
                NotificationExportSort.Priority => filtered.OrderByDescending(n => n.Priority),
                _ => filtered
            };

            return filtered.ToList();
        }

        /// <summary>اسم الفلتر كما يظهر على زر الشاشة.</summary>
        public static string FilterLabel(NotificationExportFilter filter) => filter switch
        {
            NotificationExportFilter.Unread => "غير مقروء",
            NotificationExportFilter.HighPriority => "عاجل",
            NotificationExportFilter.MediumPriority => "عادي",
            _ => "الكل"
        };

        private static string FilterDetail(NotificationExportFilter filter) => filter switch
        {
            NotificationExportFilter.Unread => "غير المقروء فقط",
            NotificationExportFilter.HighPriority => "عاجل (يشمل عاجل وعاجل جدًا)",
            NotificationExportFilter.MediumPriority => "عادي (يشمل متوسط وعادي كما تطبقه الشاشة)",
            _ => "الكل (بلا فلتر حالة/أولوية)"
        };

        public static string SortLabel(NotificationExportSort sort) => sort switch
        {
            NotificationExportSort.Newest => "الأحدث أولًا",
            NotificationExportSort.Oldest => "الأقدم أولًا",
            NotificationExportSort.Priority => "الأولوية (عاجل أولًا)",
            _ => "ترتيب الشاشة الافتراضي (غير المقروء أولًا ثم الأحدث)"
        };

        public static ReportDocument Build(
            IReadOnlyList<Notification> rows,
            int totalCount,
            NotificationExportFilter filter,
            string? searchText,
            NotificationExportSort sort,
            string? officeName,
            string? logoPath,
            DateTime issuedAt)
        {
            var search = searchText ?? string.Empty;
            var hasSearch = search.Length > 0;
            var filterLabel = FilterLabel(filter);

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // نوع التقرير يدخل اسم الملف: الفلتر والبحث والعدد يظهرون فيه
                    ReportType = hasSearch
                        ? $"{ReportTitle} - {filterLabel} - بحث {search} - {rows.Count} إشعار"
                        : $"{ReportTitle} - {filterLabel} - {rows.Count} إشعار",
                    Title = ReportTitle,
                    PeriodText = PeriodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفلتر: {FilterDetail(filter)}",
                        hasSearch
                            ? $"البحث: «{search}» (في العنوان والرسالة)"
                            : "البحث: بدون بحث",
                        $"الترتيب: {SortLabel(sort)}",
                        $"عدد الإشعارات في التقرير: {rows.Count} من إجمالي {totalCount} إشعار"
                    },
                    IssuedAt = issuedAt
                }
            };

            var summary = new SummarySection
            {
                Title = "ملخص اللقطة",
                SheetName = ReportTitle,
                Metrics = new List<SummaryMetric>
                {
                    new("عدد الإشعارات في التقرير", ReportValue.FromNumber(rows.Count)),
                    new("غير المقروء في التقرير",
                        ReportValue.FromNumber(rows.Count(n => !n.IsRead))),
                    new("العاجل في التقرير",
                        ReportValue.FromNumber(rows.Count(n =>
                            n.Priority == NotificationPriority.High
                            || n.Priority == NotificationPriority.Critical))),
                    new("إجمالي الإشعارات قبل الفلتر", ReportValue.FromNumber(totalCount))
                }
            };
            document.Sections.Add(summary);

            var table = new TableSection
            {
                Title = ReportTitle,
                SheetName = ReportTitle,
                EmptyText = hasSearch
                    ? $"لا توجد إشعارات مطابقة لفلتر «{filterLabel}» وبحث «{search}»."
                    : filter != NotificationExportFilter.All
                        ? $"لا توجد إشعارات في فلتر «{filterLabel}»."
                        : "لا توجد إشعارات مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("id", "الرقم", ReportValueKind.Number, 8, ReportAlignment.Center),
                    new("title", "العنوان", ReportValueKind.Text, 30),
                    new("message", "الرسالة", ReportValueKind.Text, 45),
                    new("type", "النوع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("priority", "الأولوية", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("isRead", "الحالة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("createdAt", "تاريخ الإنشاء", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("createdTime", "وقت الإنشاء", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("readAt", "تاريخ القراءة", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("readTime", "وقت القراءة", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("comment", "التعليق", ReportValueKind.Text, 30),
                    new("reminderDate", "تاريخ التذكير", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("reminderTime", "وقت التذكير", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("isReminderSent", "تم إرسال التذكير", ReportValueKind.Text, 13, ReportAlignment.Center),
                    new("relatedEntityType", "نوع الكيان المرتبط", ReportValueKind.Text, 18),
                    new("relatedEntityId", "رقم الكيان المرتبط", ReportValueKind.Number, 13, ReportAlignment.Center),
                    new("actionButtonText", "نص زر الإجراء", ReportValueKind.Text, 16),
                    new("actionUrl", "رابط الإجراء", ReportValueKind.Text, 30),
                    new("targetUser", "المستخدم المستهدف", ReportValueKind.Text, 16),
                    new("additionalData", "بيانات إضافية", ReportValueKind.Text, 30),
                    new("isDesktopNotificationSent", "أُرسل إشعار سطح مكتب", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("desktopNotificationSentAt", "تاريخ إرسال إشعار سطح المكتب", ReportValueKind.Date, 16, ReportAlignment.Center),
                    new("desktopNotificationSentTime", "وقت إرسال إشعار سطح المكتب", ReportValueKind.Text, 13, ReportAlignment.Center),
                }
            };

            foreach (var n in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(n.Id),
                    ReportValue.FromText(n.Title),
                    ReportValue.FromText(n.Message),
                    ReportValue.FromText(
                        $"{NotificationViewModel.GetNotificationTypeName(n.Type)} ({(int)n.Type})"),
                    ReportValue.FromText(
                        $"{NotificationViewModel.GetPriorityName(n.Priority)} ({(int)n.Priority})"),
                    ReportValue.FromText(n.IsRead ? "مقروء" : "غير مقروء"),
                    ReportValue.FromDate(n.CreatedAt),
                    TimeValue(n.CreatedAt),
                    DateValue(n.ReadAt),
                    TimeValue(n.ReadAt),
                    ReportValue.FromText(n.Comment),
                    DateValue(n.ReminderDate),
                    TimeValue(n.ReminderDate),
                    YesNo(n.IsReminderSent),
                    ReportValue.FromText(n.RelatedEntityType),
                    n.RelatedEntityId.HasValue
                        ? ReportValue.FromNumber(n.RelatedEntityId.Value)
                        : ReportValue.Empty,
                    ReportValue.FromText(n.ActionButtonText),
                    ReportValue.FromText(n.ActionUrl),
                    ReportValue.FromText(n.TargetUser),
                    ReportValue.FromText(n.AdditionalData),
                    YesNo(n.IsDesktopNotificationSent),
                    DateValue(n.DesktopNotificationSentAt),
                    TimeValue(n.DesktopNotificationSentAt)));
            }
            document.Sections.Add(table);

            document.Sections.Add(new TextSection
            {
                Title = "ملاحظات",
                SheetName = ReportTitle,
                Paragraphs = new List<string>
                {
                    "هذا التقرير لقطة لحظة الضغط تحترم فلتر وبحث وترتيب شاشة الإشعارات؛ " +
                    "البحث في العنوان والرسالة فقط كما في الشاشة. النوع والأولوية يظهران " +
                    "بالاسم العربي وبين قوسين رمز القيمة في النموذج. التواريخ قيم مكتوبة " +
                    "النوع، والوقت في عمود منفصل بجانب كل تاريخ حتى لا يضيع في أي صيغة."
                }
            });

            return document;
        }

        private static ReportValue DateValue(DateTime? value)
            => value.HasValue ? ReportValue.FromDate(value.Value) : ReportValue.Empty;

        private static ReportValue TimeValue(DateTime? value)
            => value.HasValue
                ? ReportValue.FromText(value.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture))
                : ReportValue.Empty;

        private static ReportValue YesNo(bool value)
            => ReportValue.FromText(value ? "نعم" : "لا");
    }

}
