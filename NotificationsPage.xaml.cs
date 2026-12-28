using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views;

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

        private int? _pendingNotificationId;

        /// <summary>
        /// تحديث بمعاملات الرابط العميق (نواة اليوم، مهمة
        /// 38): notificationId يحدد الإشعار بعينه في
        /// القائمة بعد التحميل، وغيابه تحديث عادي.
        /// </summary>
        public Task RefreshAsync(NavigationParameters parameters)
        {
            _pendingNotificationId = parameters.GetInt(
                ShellParameterKeys.NotificationId);
            return LoadNotificationsAsync(reloadSmartAlerts: true);
        }

        private void SelectPendingNotification()
        {
            if (_pendingNotificationId is not { } id)
                return;
            _pendingNotificationId = null;
            var item = _shownNotifications.FirstOrDefault(
                n => n.Id == id);
            if (item is null)
                return;
            NotificationsList.SelectedItem = item;
            NotificationsList.ScrollIntoView(item);
        }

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
            SelectPendingNotification();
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
    }
}
