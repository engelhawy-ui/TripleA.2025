using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة الإشعارات - مسؤولة عن توليد وإدارة الإشعارات
    /// </summary>
    public class NotificationService
    {
        private readonly AppDbContext _context;

        // تنبيه رصيد العميل على السالب فقط (تدقيق 184): الرصيد
        // الصفر/الموجب الصغير ليس مستحقًا على العميل، وكان يولّد
        // ضوضاء (عملاء بلا حركة وأرصدة موجبة صغيرة). لا حدّ موجب.

        // حدّ تنبيه عجز الخزينة — لا يوجد مفتاح مناسب في إعدادات التطبيق (AppSettings)،
        // لذا يبقى ثابتًا مسمّى هنا بدل رقم مبعثر داخل الكود.
        private const decimal TreasuryShortageThreshold = 5000m;

        // حدّ الرصيد المستحق للمورد
        private const decimal SupplierOverdueThreshold = 1000m;

        public NotificationService(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// إنشاء إشعار جديد
        /// </summary>
        public Notification CreateNotification(
            string title,
            string message,
            NotificationType type,
            NotificationPriority priority = NotificationPriority.Medium,
            int? relatedEntityId = null,
            string? relatedEntityType = null,
            string? actionUrl = null,
            string? actionButtonText = null,
            string? targetUser = null,
            string? additionalData = null)
        {
            var notification = new Notification
            {
                Title = title,
                Message = message,
                Type = type,
                Priority = priority,
                CreatedAt = DateTime.Now,
                RelatedEntityId = relatedEntityId,
                RelatedEntityType = relatedEntityType,
                ActionUrl = actionUrl,
                ActionButtonText = actionButtonText,
                TargetUser = targetUser,
                AdditionalData = additionalData
            };

            _context.Notifications.Add(notification);
            _context.SaveChanges();

            return notification;
        }

        /// <summary>سقف افتراضي لأي جلب قائمة إشعارات (لا جلب بلا سقف).</summary>
        public const int DefaultListCap = 200;

        /// <summary>
        /// الحصول على الإشعارات (غير المقروءة أولاً) بسقف صريح:
        /// الأحدث/غير المقروء أولًا حتى <paramref name="take"/> فقط،
        /// فلا تُجلب القائمة كلها مهما تراكمت الصفوف.
        /// </summary>
        public List<Notification> GetAllNotifications(int take = DefaultListCap)
        {
            return _context.Notifications
                .AsNoTracking()
                .OrderBy(n => n.IsRead)
                .ThenByDescending(n => n.CreatedAt)
                .Take(Math.Max(1, take))
                .ToList();
        }

        /// <summary>الإشعارات غير المقروءة بسقف صريح (الأحدث أولًا).</summary>
        public List<Notification> GetUnreadNotifications(int take = DefaultListCap)
        {
            return _context.Notifications
                .AsNoTracking()
                .Where(n => !n.IsRead)
                .OrderByDescending(n => n.CreatedAt)
                .Take(Math.Max(1, take))
                .ToList();
        }

        /// <summary>
        /// عدد غير المقروء كما تعرضه صفحة الإشعارات تمامًا (الشارة):
        /// كل غير مقروء ما عدا ازدواج انتهاء العقد المخزّن الذي
        /// تُخفيه الصفحة لصالح التنبيه الحي، وإشعار انتهاء عقد
        /// مؤرشف (إغلاق متعمد). بلا مرشحين (الحال الطبيعي بعد
        /// التنظيف) هو استعلام عدّ واحد + فحص وجود، ولا يُحسب
        /// أي تنبيه ذكي.
        /// </summary>
        public int GetUnreadCount()
        {
            var unread = _context.Notifications.Count(n => !n.IsRead);
            if (unread == 0)
                return 0;
            return unread - HiddenLiveDuplicateNotificationIds().Count;
        }

        /// <summary>
        /// معرفات الإشعارات التي يراها الدور: وجهتها بصلاحيته
        /// (إشعار عام بلا وجهة يراه الجميع). فلترة قبل العرض
        /// والشارة حتى لا تتسرب عناوين/مبالغ لا يملك فتحها.
        /// </summary>
        public HashSet<int> VisibleNotificationIds(UserRole? role)
        {
            var rows = _context.Notifications.AsNoTracking()
                .Select(n => new
                {
                    n.Id, n.Type, n.RelatedEntityType,
                    n.RelatedEntityId, n.ActionUrl, n.ActionButtonText
                })
                .ToList();
            var ids = new HashSet<int>();
            foreach (var row in rows)
            {
                var probe = new Notification
                {
                    Id = row.Id, Type = row.Type,
                    RelatedEntityType = row.RelatedEntityType,
                    RelatedEntityId = row.RelatedEntityId,
                    ActionUrl = row.ActionUrl,
                    ActionButtonText = row.ActionButtonText
                };
                NotificationTarget? target =
                    NotificationTarget.FromStored(probe);
                if (target == null || target.IsVisibleTo(role))
                    ids.Add(row.Id);
            }
            return ids;
        }

        /// <summary>
        /// أحدث إشعارات يراها الدور (لقائمة زر الإشعارات
        /// المنسدلة): نفس فلترة الصلاحية قبل العرض ونفس إخفاء
        /// ازدواج انتهاء العقد كالصفحة والشارة، الأحدث أولًا
        /// وبسقف صريح.
        /// </summary>
        public List<Notification> GetRecentForRole(
            UserRole? role, int take = 10)
        {
            HashSet<int> visible = VisibleNotificationIds(role);
            HashSet<int> hidden =
                HiddenLiveDuplicateNotificationIds().ToHashSet();
            List<int> ids = _context.Notifications.AsNoTracking()
                .OrderByDescending(n => n.CreatedAt)
                .Select(n => n.Id)
                .ToList()
                .Where(id => visible.Contains(id) && !hidden.Contains(id))
                .Take(Math.Max(1, take))
                .ToList();
            return _context.Notifications.AsNoTracking()
                .Where(n => ids.Contains(n.Id))
                .OrderByDescending(n => n.CreatedAt)
                .ToList();
        }

        /// <summary>شارة غير المقروء للدور وحده بعد فلترة الصلاحية.</summary>
        public int GetUnreadCountForRole(UserRole? role)
        {
            HashSet<int> visible = VisibleNotificationIds(role);
            HashSet<int> hidden =
                HiddenLiveDuplicateNotificationIds().ToHashSet();
            return _context.Notifications.AsNoTracking()
                .Where(n => !n.IsRead)
                .Select(n => n.Id)
                .ToList()
                .Count(id => visible.Contains(id) && !hidden.Contains(id));
        }

        /// <summary>
        /// معرفات إشعارات انتهاء العقد المخزّنة غير المقروءة التي
        /// تُخفى من العرض: إما لأن تنبيهًا حيًا لنفس العقد يغطيها
        /// (نفس تعريف SmartAlertsService.LoadContractExpiries:
        /// نفس الجداول الثلاثة ونفس نافذة ±30 يومًا حول اليوم،
        /// والمؤرشف خارج الحي)، أو لأن العقد نفسه مؤرشف فلا
        /// تنبيه انتهاء له أصلًا — بلا حساب بقية التنبيهات
        /// الذكية. الصفحة والشارة والتنظيف كلها تستخدم هذا
        /// التعريف الواحد، فيختفي الإشعار فور الأرشفة لا عند
        /// التنظيف الدوري التالي.
        /// </summary>
        public List<int> HiddenLiveDuplicateNotificationIds()
        {
            var candidates = _context.Notifications
                .AsNoTracking()
                .Where(n => !n.IsRead && n.Type == NotificationType.ContractExpiring)
                .Select(n => new
                {
                    n.Id, n.RelatedEntityId, n.RelatedEntityType,
                    n.ActionUrl, n.ActionButtonText
                })
                .ToList();
            if (candidates.Count == 0)
                return new List<int>();

            var live = LiveContractExpiryTargets();
            var archived = ArchivedContractTargets();
            if (live.Count == 0 && archived.Count == 0)
                return new List<int>();

            return candidates
                .Where(c =>
                {
                    var target = NotificationTarget.FromStored(new Notification
                    {
                        Type = NotificationType.ContractExpiring,
                        RelatedEntityId = c.RelatedEntityId,
                        RelatedEntityType = c.RelatedEntityType,
                        ActionUrl = c.ActionUrl,
                        ActionButtonText = c.ActionButtonText
                    });
                    return target != null && target.Id.HasValue &&
                           (live.Contains((target.Kind, target.Id.Value)) ||
                            archived.Contains((target.Kind, target.Id.Value)));
                })
                .Select(c => c.Id)
                .ToList();
        }

        /// <summary>عقود داخل نافذة التنبيه الحي لانتهاء العقد (نوع الوجهة + المعرف).</summary>
        private HashSet<(NotificationTargetKind Kind, int Id)> LiveContractExpiryTargets()
        {
            var today = DateTime.Today;
            var from = today.AddDays(-SmartAlertsBuilder.ContractExpiryWindowDays);
            var to = today.AddDays(SmartAlertsBuilder.ContractExpiryWindowDays);
            var live = new HashSet<(NotificationTargetKind, int)>();
            foreach (var id in _context.NewContracts.AsNoTracking()
                         .Where(c => c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                         .Select(c => c.ID).ToList())
                live.Add((NotificationTargetKind.LegacyContract, id));
            foreach (var id in _context.ProfessionalLicenseContracts.AsNoTracking()
                         .Where(c => !c.IsArchived && c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                         .Select(c => c.ID).ToList())
                live.Add((NotificationTargetKind.LicenseContract, id));
            foreach (var id in _context.ProfessionalSupervisionContracts.AsNoTracking()
                         .Where(c => !c.IsArchived && c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                         .Select(c => c.ID).ToList())
                live.Add((NotificationTargetKind.SupervisionContract, id));
            return live;
        }

        /// <summary>عقود إشراف/ترخيص مؤرشفة (نوع الوجهة + المعرف) — إغلاق متعمد لا تنبيه انتهاء له.</summary>
        private HashSet<(NotificationTargetKind Kind, int Id)> ArchivedContractTargets()
        {
            var archived = new HashSet<(NotificationTargetKind, int)>();
            foreach (var id in _context.ProfessionalLicenseContracts.AsNoTracking()
                         .Where(c => c.IsArchived)
                         .Select(c => c.ID).ToList())
                archived.Add((NotificationTargetKind.LicenseContract, id));
            foreach (var id in _context.ProfessionalSupervisionContracts.AsNoTracking()
                         .Where(c => c.IsArchived)
                         .Select(c => c.ID).ToList())
                archived.Add((NotificationTargetKind.SupervisionContract, id));
            return archived;
        }

        /// <summary>
        /// تواريخ انتهاء عقود بعينها (نوع الوجهة + المعرف) من
        /// العائلات الثلاث نفسها — لتنظيف إشعار عقد منتهٍ منذ
        /// أكثر من نافذة التنبيه الحي. غياب المفتاح = العقد
        /// مفقود فلا يُحكم على إشعاره.
        /// </summary>
        private Dictionary<(NotificationTargetKind Kind, int Id), DateTime?>
            LoadContractEndDates(
                IEnumerable<(NotificationTargetKind Kind, int Id)> targets)
        {
            var wanted = targets.ToHashSet();
            var result = new Dictionary<(NotificationTargetKind, int), DateTime?>();
            void Add(NotificationTargetKind kind, List<int> ids,
                Func<List<int>, List<(int Id, DateTime? EndDate)>> load)
            {
                if (ids.Count == 0) return;
                foreach (var (id, endDate) in load(ids))
                    result[(kind, id)] = endDate;
            }
            Add(NotificationTargetKind.LegacyContract,
                wanted.Where(t => t.Kind == NotificationTargetKind.LegacyContract)
                    .Select(t => t.Id).ToList(),
                ids => _context.NewContracts.AsNoTracking()
                    .Where(c => ids.Contains(c.ID))
                    .Select(c => new { c.ID, c.EndDate }).ToList()
                    .Select(c => (c.ID, c.EndDate)).ToList());
            Add(NotificationTargetKind.LicenseContract,
                wanted.Where(t => t.Kind == NotificationTargetKind.LicenseContract)
                    .Select(t => t.Id).ToList(),
                ids => _context.ProfessionalLicenseContracts.AsNoTracking()
                    .Where(c => ids.Contains(c.ID))
                    .Select(c => new { c.ID, c.EndDate }).ToList()
                    .Select(c => (c.ID, c.EndDate)).ToList());
            Add(NotificationTargetKind.SupervisionContract,
                wanted.Where(t => t.Kind == NotificationTargetKind.SupervisionContract)
                    .Select(t => t.Id).ToList(),
                ids => _context.ProfessionalSupervisionContracts.AsNoTracking()
                    .Where(c => ids.Contains(c.ID))
                    .Select(c => new { c.ID, c.EndDate }).ToList()
                    .Select(c => (c.ID, c.EndDate)).ToList());
            return result;
        }

        /// <summary>
        /// تعليم إشعار كمقروء
        /// </summary>
        public void MarkAsRead(int notificationId)
        {
            // خطة 4 مهمة 39: سجل الإشعار (نواة) بسياسة
            // صلاحية السجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Notifications, "notification",
                notificationId.ToString(CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.View);
            var notification = _context.Notifications.Find(notificationId);
            if (notification != null)
            {
                notification.IsRead = true;
                notification.ReadAt = DateTime.Now;
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// تعليم جميع الإشعارات كمقروءة
        /// </summary>
        public void MarkAllAsRead()
        {
            // تحديث SQL واحد بدل تحميل كل غير المقروء (بند 20).
            // ExecuteUpdate يتجاوز حارس SaveChanges، فالصلاحية
            // تُفحص هنا صراحة لمستخدم مسجل بلا تعديل.
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit))
                throw new PermissionDeniedException(AppPermission.Edit,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Edit));
            // خطة 4 مهمة 39: بوابة سجل النواة أيضًا (مديول
            // معطّل يرفض) لا صلاحية الفعل وحدها.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Notifications, "notification",
                "all", RecordAction.Edit);
            var now = DateTime.Now;
            // يشمل المقروء قديمًا بلا ReadAt (صفوف قبل توحيد الختم):
            // بعد «تعليم الكل كمقروء» لا يبقى مقروء بلا وقت قراءة.
            _context.Notifications
                .Where(n => !n.IsRead || n.ReadAt == null)
                .ExecuteUpdate(setters => setters
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAt, now));
        }

        // إشعارات المبلغ التلقائية التي يُحدَّث مبلغها في مكانه
        // ويُخفى سببها بعد الحذف حتى يتغيّر المبلغ: رصيد عميل
        // سالب، مستحق مورد، وعجز خزينة. بقية الأنواع التلقائية
        // بلا مبلغ واحد حاكم فتبقى على منع التكرار الزمني.
        private static bool IsAmountNotification(NotificationType type) =>
            type == NotificationType.BalanceExhausted ||
            type == NotificationType.SupplierOverdue ||
            type == NotificationType.TreasuryShortage;

        // المقارنة بالمبلغ المعروض (خانتان عشريتان) حتى لا
        // يُبعث الإشعار المحذوف لفرق كسور لا يراه المستخدم.
        private static decimal NormalizeAmount(decimal amount) =>
            decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

        private static string EncodeAmountData(decimal amount) =>
            JsonSerializer.Serialize(new Dictionary<string, decimal>
            {
                ["autoAmount"] = NormalizeAmount(amount)
            });

        /// <summary>
        /// مبلغ إشعار قائم: من AdditionalData إن كتبه الفحص،
        /// وإلا من نص الرسالة (صفوف قبل هذا الإصلاح تحمل
        /// المبلغ في النص وحده قبل «ج.م»).
        /// </summary>
        private static decimal? TryParseNotificationAmount(Notification notification)
        {
            if (!string.IsNullOrWhiteSpace(notification.AdditionalData))
            {
                try
                {
                    using var doc = JsonDocument.Parse(notification.AdditionalData);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("autoAmount", out var value) &&
                        value.TryGetDecimal(out var stored))
                        return NormalizeAmount(stored);
                }
                catch (JsonException)
                {
                    // بيانات إضافية ليست JSON المبلغ: نكمل من النص
                }
            }

            var matches = Regex.Matches(notification.Message ?? string.Empty,
                @"-?\d{1,3}(?:,\d{3})*(?:\.\d+)?|-?\d+(?:\.\d+)?");
            decimal? last = null;
            foreach (Match match in matches)
            {
                var text = match.Value.Replace(",", string.Empty);
                if (decimal.TryParse(text, NumberStyles.Number,
                        CultureInfo.InvariantCulture, out var parsed))
                    last = parsed;
            }
            return last.HasValue ? NormalizeAmount(last.Value) : null;
        }

        /// <summary>
        /// تسجيل إخفاء سبب إشعار مبلغ محذوف قبل حذفه فعليًا،
        /// حتى لا يولّده الفحص الدوري بنفس المبلغ من جديد.
        /// لا حفظ هنا: الحفظ مع الحذف نفسه في حركة واحدة.
        /// </summary>
        private void RecordDismissals(IEnumerable<Notification> notifications)
        {
            foreach (var notification in notifications)
            {
                if (!IsAmountNotification(notification.Type))
                    continue;
                var amount = TryParseNotificationAmount(notification);
                if (!amount.HasValue)
                    continue;

                var existing = _context.NotificationDismissals
                    .Where(d => d.Type == notification.Type &&
                                d.RelatedEntityId == notification.RelatedEntityId &&
                                d.RelatedEntityType == notification.RelatedEntityType)
                    .ToList();
                if (existing.Count == 0)
                {
                    _context.NotificationDismissals.Add(new NotificationDismissal
                    {
                        Type = notification.Type,
                        RelatedEntityId = notification.RelatedEntityId,
                        RelatedEntityType = notification.RelatedEntityType,
                        Amount = amount.Value,
                        DismissedAt = DateTime.Now
                    });
                }
                else
                {
                    existing[0].Amount = amount.Value;
                    existing[0].DismissedAt = DateTime.Now;
                    // دمج مزامنة قديم قد يترك مكررًا (خزينة بلا
                    // كيان): يُبقى سجل إخفاء واحد فقط.
                    foreach (var duplicate in existing.Skip(1))
                        _context.NotificationDismissals.Remove(duplicate);
                }
            }
        }

        private List<NotificationDismissal> LoadDismissals(
            NotificationType type, int? relatedEntityId, string? relatedEntityType) =>
            _context.NotificationDismissals
                .Where(d => d.Type == type &&
                            d.RelatedEntityId == relatedEntityId &&
                            d.RelatedEntityType == relatedEntityType)
                .ToList();

        /// <summary>
        /// حذف إشعار. إشعار المبلغ التلقائي المحذوف يبقى سببه
        /// مخفيًا بنفس المبلغ حتى يتغيّر المبلغ أو يزول السبب.
        /// </summary>
        public void DeleteNotification(int notificationId)
        {
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Notifications, "notification",
                notificationId.ToString(CultureInfo.InvariantCulture),
                RecordAction.Delete);
            var notification = _context.Notifications.Find(notificationId);
            if (notification != null)
            {
                RecordDismissals(new[] { notification });
                _context.Notifications.Remove(notification);
                _context.SaveChanges();
            }
        }

        private void RequireDeletePermission()
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Delete))
                throw new PermissionDeniedException(AppPermission.Delete,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Delete));
            // خطة 4 مهمة 39: بوابة سجل النواة أيضًا (مديول
            // معطّل يرفض) لا صلاحية الفعل وحدها.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Notifications, "notification",
                "all", RecordAction.Delete);
        }

        /// <summary>
        /// حذف جميع الإشعارات المقروءة، مع إخفاء أسباب إشعارات
        /// المبلغ المحذوفة بنفس مبالغها حتى تتغيّر.
        /// </summary>
        public void DeleteAllRead()
        {
            RequireDeletePermission();
            // التذكير المستقبلي غير المرسل مقروء شكليًا حتى
            // موعده (لا يظهر في الشارة)، فلا يحذفه «حذف
            // المقروء» قبل أن يحلّ ويُرسل.
            var now = DateTime.Now;
            var amountRows = _context.Notifications
                .Where(n => n.IsRead &&
                            (n.Type == NotificationType.BalanceExhausted ||
                             n.Type == NotificationType.SupplierOverdue ||
                             n.Type == NotificationType.TreasuryShortage))
                .ToList();
            RecordDismissals(amountRows);
            _context.Notifications
                .Where(n => n.IsRead &&
                            !(n.ReminderDate.HasValue &&
                              n.ReminderDate.Value > now &&
                              !n.IsReminderSent))
                .ExecuteDelete();
            _context.SaveChanges();
        }

        /// <summary>
        /// حذف كل الإشعارات (زر الصفحة)، مع إخفاء أسباب
        /// إشعارات المبلغ التلقائية بنفس مبالغها حتى تتغيّر،
        /// فلا تعود كلها في الفحص الدوري التالي.
        /// </summary>
        public void DeleteAllNotifications()
        {
            RequireDeletePermission();
            var amountRows = _context.Notifications
                .Where(n => n.Type == NotificationType.BalanceExhausted ||
                            n.Type == NotificationType.SupplierOverdue ||
                            n.Type == NotificationType.TreasuryShortage)
                .ToList();
            RecordDismissals(amountRows);
            _context.Notifications.ExecuteDelete();
            _context.SaveChanges();
        }

        /// <summary>
        /// منع التكرار الموحّد لكل الفحوص التلقائية:
        /// لا إشعار جديد لنفس (النوع + الكيان) ما دام يوجد إشعار غير مقروء لنفس الزوج،
        /// وبعد قراءته تُحترم النافذة الزمنية الخاصة بالنوع قبل إعادة التنبيه.
        /// </summary>
        private bool ShouldCreateNotification(NotificationType type, int? relatedEntityId, string? relatedEntityType, int renotifyWindowDays)
        {
            var hasUnread = _context.Notifications.Any(n =>
                n.Type == type &&
                n.RelatedEntityId == relatedEntityId &&
                n.RelatedEntityType == relatedEntityType &&
                !n.IsRead);
            if (hasUnread)
                return false;

            var cutoff = DateTime.Now.AddDays(-renotifyWindowDays);
            var hasRecent = _context.Notifications.Any(n =>
                n.Type == type &&
                n.RelatedEntityId == relatedEntityId &&
                n.RelatedEntityType == relatedEntityType &&
                n.CreatedAt > cutoff);
            return !hasRecent;
        }

        /// <summary>
        /// إنشاء إشعار تلقائي بعد فحص منع التكرار.
        /// إشعار المبلغ القائم غير المقروء يُحدَّث نصه ومبلغه
        /// وأولويته في مكانه (نفس الصف وتاريخ الإنشاء وحالة
        /// القراءة) بدل بقاء رقم قديم أو إنشاء مكرر. وسبب
        /// حُذف إشعاره يبقى مخفيًا بنفس المبلغ؛ فإذا تغيّر
        /// المبلغ ظهر إشعار جديد بالمبلغ الجديد فورًا.
        /// تخفيف إغراق أول تشغيل (خطة §B.3): إن كان تاريخ الحالة المُطلِقة للإشعار
        /// أقدم من ٣٠ يومًا، يُنشأ الإشعار مقروءًا من البداية حتى لا يدفن المستخدم.
        /// </summary>
        private void CreateAutoNotification(
            string title,
            string message,
            NotificationType type,
            NotificationPriority priority,
            int? relatedEntityId,
            string? relatedEntityType,
            int renotifyWindowDays,
            string? actionUrl = null,
            string? actionButtonText = null,
            DateTime? conditionDate = null,
            decimal? amount = null)
        {
            var amountChangedAfterDismissal = false;
            if (amount.HasValue && IsAmountNotification(type))
            {
                var currentAmount = NormalizeAmount(amount.Value);
                var dismissals = LoadDismissals(type, relatedEntityId, relatedEntityType);
                if (dismissals.Any(d => NormalizeAmount(d.Amount) == currentAmount))
                    return;
                if (dismissals.Count > 0)
                {
                    // تغيّر المبلغ بعد الحذف: الإخفاء انتهى
                    // ويظهر إشعار جديد، بلا انتظار نافذة إعادة
                    // التنبيه الزمنية.
                    amountChangedAfterDismissal = true;
                    _context.NotificationDismissals.RemoveRange(dismissals);
                }

                var unread = _context.Notifications
                    .Where(n => n.Type == type &&
                                n.RelatedEntityId == relatedEntityId &&
                                n.RelatedEntityType == relatedEntityType &&
                                !n.IsRead)
                    .ToList();
                if (unread.Count > 0)
                {
                    foreach (var existing in unread)
                    {
                        existing.Title = title;
                        existing.Message = message;
                        existing.Priority = priority;
                        existing.ActionUrl = actionUrl;
                        existing.ActionButtonText = actionButtonText;
                        existing.AdditionalData = EncodeAmountData(currentAmount);
                    }
                    _context.SaveChanges();
                    return;
                }
            }

            if (!amountChangedAfterDismissal &&
                !ShouldCreateNotification(type, relatedEntityId, relatedEntityType, renotifyWindowDays))
            {
                // قد يكون إخفاء منتهيًا حُذف أعلاه وينتظر الحفظ
                _context.SaveChanges();
                return;
            }

            var notification = CreateNotification(
                title: title,
                message: message,
                type: type,
                priority: priority,
                relatedEntityId: relatedEntityId,
                relatedEntityType: relatedEntityType,
                actionUrl: actionUrl,
                actionButtonText: actionButtonText,
                additionalData: amount.HasValue && IsAmountNotification(type)
                    ? EncodeAmountData(amount.Value)
                    : null);

            if (conditionDate.HasValue && conditionDate.Value < DateTime.Now.AddDays(-30))
            {
                notification.IsRead = true;
                notification.ReadAt = DateTime.Now;
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// زوال سبب إشعار مبلغ محذوف ينهي إخفاءه، حتى إذا عاد
        /// السبب لاحقًا بنفس المبلغ ظهر إشعاره من جديد كحالة
        /// جديدة لا كتكرار لما حذفه المستخدم.
        /// </summary>
        private void ClearDismissalsForResolved(
            NotificationType type, IReadOnlyCollection<int?> stillActiveEntityIds)
        {
            var stale = _context.NotificationDismissals
                .Where(d => d.Type == type)
                .ToList()
                .Where(d => !stillActiveEntityIds.Contains(d.RelatedEntityId))
                .ToList();
            if (stale.Count == 0)
                return;
            _context.NotificationDismissals.RemoveRange(stale);
            _context.SaveChanges();
        }

        /// <summary>
        /// تشغيل فحص فرعي واحد معزول: فشله يُسجَّل في سجل البرنامج ولا يقتل بقية الفحوص.
        /// </summary>
        private void RunCheck(Action check, string checkName)
        {
            try
            {
                check();
            }
            catch (Exception ex)
            {
                App.LogException(ex, $"NotificationService.{checkName}");
            }
        }

        /// <summary>
        /// فحص وإنشاء إشعارات تلقائياً
        /// هذه الدالة ستستدعى بشكل دوري من الخدمة الخلفية
        /// كل فحص فرعي مغلف بشكل مستقل: فشل فحص واحد لا يمنع الباقي ولا يمر بصمت.
        /// </summary>
        public void CheckAndGenerateNotifications()
        {
            // توليد تلقائي نظامي: لا يباشره المستخدم، فلا يوقفه
            // حارس الصلاحيات المركزي مهما كان دور الجلسة الحالية.
            using var systemScope = PermissionService.BeginSystemSaveScope("توليد/تنظيف إشعارات تلقائي");
            // التنظيف أولًا: منتهي السبب يُعلَّم مقروءًا قبل أي توليد،
            // فلا يبقى وهمي قديم بجانب حقيقي جديد لنفس الكيان.
            // يعمل عند بدء التشغيل (المجدول) وكل فحص دوري و«فحص
            // الآن»؛ إيدمبوتنت: ما عُلّم مقروءًا لا يعود مرشحًا.
            RunCheck(() => CleanupExpiredNotifications(),
                nameof(CleanupExpiredNotifications));
            RunCheck(CheckClientBalances, nameof(CheckClientBalances));
            RunCheck(CheckDelayedTransactions, nameof(CheckDelayedTransactions));
            RunCheck(CheckTreasuryShortage, nameof(CheckTreasuryShortage));
            RunCheck(CheckUnpaidPurchaseInvoices, nameof(CheckUnpaidPurchaseInvoices));
            // انتهاء عقد/ترخيص/إشراف لم يعد يولّد إشعارًا مخزّنًا
            // (بند 17): التنبيه الذكي الحي في SmartAlertsService
            // يغطيه ويختفي وحده عند التجديد، فالمخزّن كان ازدواجًا
            // يبقى بعد زوال سببه. الصفوف التاريخية القائمة لا
            // تُحذف؛ غير المقروء المكرر يُخفى من العرض فقط
            // (NotificationTarget.HideLiveDuplicates). انتهاء عقد
            // الموظف ليس في التنبيهات الحية فيبقى مخزّنًا أدناه.
            RunCheck(CheckEmployeeContractExpiry, nameof(CheckEmployeeContractExpiry));
            RunCheck(CheckPausedProjects, nameof(CheckPausedProjects));
            RunCheck(CheckDelayedWorkflowSteps, nameof(CheckDelayedWorkflowSteps));
            RunCheck(CheckDelayedSiteStages, nameof(CheckDelayedSiteStages));
        }

        /// <summary>
        /// أرصدة العملاء بتعريف ClientsSummaryPage نفسه: لكل عميل
        /// الدخل (Income) − (المصروفات Expense + تكلفة المشتريات
        /// CostOfPurchase + أتعاب الإشراف المستحقة
        /// SupervisionFeeAccrual عن خامات دفعها العميل مباشرة؛ قيمة
        /// الخامات نفسها خارج الرصيد) عبر تجميع Transactions —
        /// أبدًا لا استعلام على Client.Balance (خاصية [NotMapped]
        /// محسوبة لا يستطيع EF ترجمتها وتجمع بلا تمييز إشارة).
        /// تعريف واحد للتوليد والتنظيف حتى لا ينحرفا.
        /// <paramref name="onlyClientIds"/> يقصر التجميع على عملاء
        /// بعينهم (مرشحو التنظيف) بدل كل العملاء.
        /// </summary>
        private Dictionary<int, (decimal Income, decimal Expense, DateTime? LastActivity)>
            LoadClientBalances(IReadOnlyCollection<int>? onlyClientIds = null)
        {
            var incomeQuery = _context.Transactions
                .Where(t => t.ClientId != null && t.Type == TransactionType.Income);
            var expenseQuery = _context.Transactions
                .Where(t => t.ClientId != null &&
                            (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase
                             || t.Type == TransactionType.SupervisionFeeAccrual));
            var activityQuery = _context.Transactions
                .Where(t => t.ClientId != null);
            if (onlyClientIds != null)
            {
                var ids = onlyClientIds.ToList();
                incomeQuery = incomeQuery.Where(t => ids.Contains(t.ClientId!.Value));
                expenseQuery = expenseQuery.Where(t => ids.Contains(t.ClientId!.Value));
                activityQuery = activityQuery.Where(t => ids.Contains(t.ClientId!.Value));
            }

            var result = new Dictionary<int, (decimal, decimal, DateTime?)>();
            foreach (var row in incomeQuery
                         .GroupBy(t => t.ClientId)
                         .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                         .ToList())
                result[row.ClientId!.Value] = (row.Total, 0m, null);
            foreach (var group in FinancialSummaryService
                         .DeduplicateChangeOrderMirrors(
                             expenseQuery.ToList())
                         .GroupBy(t => t.ClientId))
            {
                var current = result.TryGetValue(group.Key!.Value, out var v)
                    ? v : (0m, 0m, (DateTime?)null);
                result[group.Key!.Value] =
                    (current.Item1, group.Sum(t => t.Amount),
                     current.Item3);
            }
            // آخر حركة لكل عميل — تاريخ حالة حتى تصل التنبيهات القديمة مقروءة
            foreach (var row in activityQuery
                         .GroupBy(t => t.ClientId)
                         .Select(g => new { ClientId = g.Key, LastDate = g.Max(t => t.Date) })
                         .ToList())
            {
                var current = result.TryGetValue(row.ClientId!.Value, out var v)
                    ? v : (0m, 0m, (DateTime?)null);
                result[row.ClientId!.Value] = (current.Item1, current.Item2, row.LastDate);
            }
            return result;
        }

        private void CheckClientBalances()
        {
            var balances = LoadClientBalances();
            var clients = _context.Clients
                .Select(c => new { c.ID, c.OwnerName })
                .ToList();
            ClearDismissalsForResolved(
                NotificationType.BalanceExhausted,
                clients
                    .Where(c =>
                    {
                        var entry = balances.TryGetValue(c.ID, out var value)
                            ? value : (0m, 0m, (DateTime?)null);
                        return entry.Item1 - entry.Item2 < 0;
                    })
                    .Select(c => (int?)c.ID)
                    .ToList());

            foreach (var client in clients)
            {
                var (income, expense, lastActivity) =
                    balances.TryGetValue(client.ID, out var entry)
                        ? entry : (0m, 0m, (DateTime?)null);
                var balance = income - expense;

                // السالب فقط (تدقيق 184): عميل بلا أي حركة رصيده
                // صفر، والموجب الصغير رصيد قائم لا مستحق — لا
                // تنبيه لأيٍّ منهما. كان الحد < 1000 يولّد 155
                // وهميًا لعملاء بلا حركة + 3 لأرصدة موجبة صغيرة.
                if (balance >= 0)
                    continue;

                CreateAutoNotification(
                    title: "انتهاء رصيد العميل",
                    message: $"رصيد العميل {client.OwnerName} وصل إلى {balance:N2} ج.م",
                    type: NotificationType.BalanceExhausted,
                    priority: NotificationPriority.High,
                    relatedEntityId: client.ID,
                    relatedEntityType: "Client",
                    renotifyWindowDays: 7,
                    actionUrl: $"ClientDetails?id={client.ID}",
                    actionButtonText: "رؤية العميل",
                    conditionDate: lastActivity,
                    amount: balance);
            }
        }

        private void CheckDelayedTransactions()
        {
            // فقط المعاملات غير المدفوعة صراحةً (PaymentStatus == "Unpaid") الأقدم من ٧ أيام.
            // كتّاب PaymentStatus في البرنامج يستخدمون "Paid"/"Unpaid" حرفيًا
            // (AccountsContent يسجل "Paid"، وPurchaseInvoicesContent يسجل "Paid"/"Unpaid"،
            // وDashboardPage يستعلم عن "Unpaid") — لذا القيم الفارغة (بيانات قديمة بلا حالة)
            // لا تُحتسب متأخرة حتى لا يُغرق الفحص الجدول بسجل تاريخي كامل.
            var delayedThreshold = DateTime.Now.AddDays(-7);
            // إسقاط بالحقول اللازمة فقط (بند 20): لا كيان عميل/موظف
            // كامل لكل معاملة متأخرة.
            var delayedTransactions = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date < delayedThreshold && t.PaymentStatus == "Unpaid" &&
                            t.Type == TransactionType.Income)
                .Select(t => new
                {
                    t.ID,
                    t.Date,
                    t.Type,
                    t.Amount,
                    ClientName = t.Client != null ? t.Client.OwnerName : null
                })
                .ToList();

            foreach (var transaction in delayedTransactions)
            {
                var daysDelayed = (DateTime.Now - transaction.Date).Days;
                var clientName = transaction.ClientName ?? "غير محدد";
                var typeDisplayName = GetEnumDisplayName(transaction.Type);

                CreateAutoNotification(
                    title: "تأخر معاملة",
                    message: $"معاملة: {typeDisplayName} - العميل: {clientName} - المبلغ: {transaction.Amount:N2} ج.م - متأخرة منذ {daysDelayed} يوم",
                    type: NotificationType.TransactionDelayed,
                    priority: NotificationPriority.Medium,
                    relatedEntityId: transaction.ID,
                    relatedEntityType: "Transaction",
                    renotifyWindowDays: 3,
                    actionUrl: $"TransactionDetails?id={transaction.ID}",
                    actionButtonText: "رؤية المعاملة",
                    conditionDate: transaction.Date);
            }
        }

        private string GetEnumDisplayName(Enum value)
        {
            var field = value.GetType().GetField(value.ToString());
            var attribute = field?.GetCustomAttribute<DisplayAttribute>();
            return attribute?.Name ?? value.ToString();
        }

        private void CheckTreasuryShortage()
        {
            // رصيد الخزينة الرسمي وحده (كاش+بنك+محفظة+عهد) عبر
            // TreasuryBalanceService — لا مجاميع الأنواع (إيرادات
            // ناقص مصروفات حسب النوع تحليل فترة في التقارير، وليست
            // الرصيد: حركة بنوع دخل لحساب غير رسمي لا تزيد الخزينة،
            // ومال العهدة ما زال داخلها). مرآة أتعاب الإشراف مستبعدة
            // قبل الحساب كما في FinancialSummaryService.
            // GetTreasuryBasedSummary، حتى لو ظهرت خطأً في حركات
            // الخزينة (وTreasuryBalanceService يستبعدها أيضًا داخليًا).
            // تجميع SQL بمجموعين (بند 20) بدل تحميل كل حركات
            // الخزينة عند كل فحص دوري.
            var treasuryBalance =
                TreasuryBalanceService.GetOfficialBalance(_context.TreasuryTransactions);

            if (treasuryBalance < TreasuryShortageThreshold)
            {
                CreateAutoNotification(
                    title: "عجز في الخزينة",
                    message: $"رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) الحالي {treasuryBalance:N2} ج.م أقل من الحد المسموح",
                    type: NotificationType.TreasuryShortage,
                    priority: NotificationPriority.Critical,
                    relatedEntityId: null,
                    relatedEntityType: null,
                    renotifyWindowDays: 1,
                    amount: treasuryBalance);
            }
            else
            {
                ClearDismissalsForResolved(
                    NotificationType.TreasuryShortage,
                    Array.Empty<int?>());
            }
        }

        /// <summary>
        /// أرصدة الموردين المستحقة بنفس تعريف كشف حساب المورد
        /// تمامًا (SupplierAccountStatementPage: الشاشة والافتتاحي
        /// وباني المستند): المدين فواتير المكتب فقط
        /// (Payer == SupplierDebtPayer أي Office) — فواتير دفعها
        /// العميل مباشرة ليست مديونية على المكتب مسددة كانت أو
        /// مستحقة على العميل. والدائن دفعات بلا فاتورة مرتبطة أو
        /// مرتبطة بفاتورة Office فقط؛ أي دفعة مرتبطة خطأً بفاتورة
        /// عميل مباشرة مستبعدة كما يستبعدها الكشف من الدائن
        /// (SupplierBalancePaymentFilter هي صيغة الكشف نفسها).
        /// تعريف واحد للتوليد والتنظيف حتى لا ينحرفا.
        /// </summary>
        private Dictionary<int, (decimal Balance, DateTime? LastInvoiceDate)>
            LoadSupplierBalances(IReadOnlyCollection<int>? onlySupplierIds = null)
        {
            var invoiceQuery = _context.PurchaseInvoices
                .Where(pi => pi.Payer == FinancialSummaryService.SupplierDebtPayer);
            var paymentQuery = _context.SupplierPayments
                .Where(FinancialSummaryService.SupplierBalancePaymentFilter);
            if (onlySupplierIds != null)
            {
                var ids = onlySupplierIds.ToList();
                invoiceQuery = invoiceQuery.Where(
                    pi => ids.Contains(pi.SupplierOrContractorId));
                paymentQuery = paymentQuery.Where(
                    sp => ids.Contains(sp.SupplierOrContractorId));
            }

            var result = new Dictionary<int, (decimal, DateTime?)>();
            foreach (var row in invoiceQuery
                         .GroupBy(pi => pi.SupplierOrContractorId)
                         .Select(g => new
                         {
                             SupplierId = g.Key,
                             Total = g.Sum(pi => pi.TotalAmount),
                             LastInvoiceDate = g.Max(pi => pi.InvoiceDate)
                         })
                         .ToList())
                result[row.SupplierId] = (row.Total, row.LastInvoiceDate);
            foreach (var row in paymentQuery
                         .GroupBy(sp => sp.SupplierOrContractorId)
                         .Select(g => new { SupplierId = g.Key, Total = g.Sum(sp => sp.Amount) })
                         .ToList())
            {
                var current = result.TryGetValue(row.SupplierId, out var v)
                    ? v : (0m, (DateTime?)null);
                result[row.SupplierId] = (current.Item1 - row.Total, current.Item2);
            }
            // مستخلصات BOQ بتعريف كشف المقاول نفسه حتى لا يختفي
            // التزام مقاول من تنبيه المستحقات وهو ظاهر في كشفه
            var certificateLiability = FinancialSummaryService
                .CertificateNetLiabilityBySupplier(
                    _context.ContractorCertificateInvoices
                        .AsNoTracking().ToList(),
                    _context.ProgressCertificates
                        .AsNoTracking().ToList(),
                    DateTime.Today);
            foreach (var (supplierId, liability) in certificateLiability)
            {
                if (onlySupplierIds != null
                    && !onlySupplierIds.Contains(supplierId))
                    continue;
                var current = result.TryGetValue(supplierId, out var v)
                    ? v : (0m, (DateTime?)null);
                result[supplierId] = (current.Item1 + liability, current.Item2);
            }
            return result;
        }

        private void CheckUnpaidPurchaseInvoices()
        {
            // فحص الموردين الذين لديهم رصيد مستحق (الباقي > 1000 جنيه)
            var suppliersWithBalance = LoadSupplierBalances()
                .Where(kvp => kvp.Value.Balance > SupplierOverdueThreshold)
                .ToList();
            ClearDismissalsForResolved(
                NotificationType.SupplierOverdue,
                suppliersWithBalance
                    .Select(kvp => (int?)kvp.Key)
                    .ToList());

            // أسماء الموردين فوق الحد بإسقاط واحد، لا Find لكل مورد
            var supplierIdsWithBalance = suppliersWithBalance.Select(kvp => kvp.Key).ToList();
            var supplierNames = supplierIdsWithBalance.Count == 0
                ? new Dictionary<int, string>()
                : _context.SuppliersOrContractors
                    .AsNoTracking()
                    .Where(sp => supplierIdsWithBalance.Contains(sp.ID))
                    .Select(sp => new { sp.ID, sp.Name })
                    .ToDictionary(sp => sp.ID, sp => sp.Name);

            foreach (var kvp in suppliersWithBalance)
            {
                var supplierId = kvp.Key;
                var balance = kvp.Value.Balance;

                var supplierName = supplierNames.TryGetValue(supplierId, out var name)
                    ? name : "مورد غير معروف";

                CreateAutoNotification(
                    title: "رصيد مستحق للمورد",
                    message: $"المورد {supplierName} لديه رصيد مستحق قدره {balance:N2} ج.م - يرجى الدفع",
                    type: NotificationType.SupplierOverdue,
                    priority: balance > 10000 ? NotificationPriority.High : NotificationPriority.Medium,
                    relatedEntityId: supplierId,
                    relatedEntityType: "SupplierBalance",
                    renotifyWindowDays: 7,
                    actionUrl: null,
                    actionButtonText: null,
                    conditionDate: kvp.Value.LastInvoiceDate,
                    amount: balance);
            }
        }

        private void CheckEmployeeContractExpiry()
        {
            // فحص عقود الموظفين المنتهية خلال 30 يوم: الفلترة
            // والإسقاط في SQL (بند 20) بدل تحميل كل الحاليين،
            // ولا تنبيهات عقود للسابقين.
            var now = DateTime.Now;
            var expiryThreshold = now.AddDays(30);
            var employees = _context.Employees
                .AsNoTracking()
                .Where(e => (e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave)
                            && e.ContractEndDate.HasValue
                            && e.ContractEndDate.Value <= expiryThreshold
                            && e.ContractEndDate.Value > now)
                .Select(e => new { e.Id, e.Name, ContractEndDate = e.ContractEndDate!.Value })
                .ToList();

            foreach (var employee in employees)
            {
                var daysRemaining = (employee.ContractEndDate - now).Days;
                CreateAutoNotification(
                    title: "انتهاء عقد موظف",
                    message: $"عقد الموظف {employee.Name} سينتهي خلال {daysRemaining} يوم",
                    type: NotificationType.EmployeeContractExpiring,
                    priority: daysRemaining <= 7 ? NotificationPriority.High : NotificationPriority.Medium,
                    relatedEntityId: employee.Id,
                    relatedEntityType: "Employee",
                    renotifyWindowDays: 7,
                    actionUrl: $"EmployeeDetails?id={employee.Id}",
                    actionButtonText: "رؤية الموظف");
            }
        }

        private void CheckPausedProjects()
        {
            // فحص المشاريع المتوقفة
            var pausedProjects = _context.SiteProjects
                .AsNoTracking()
                // المؤرشف قرار إغلاق متعمد: لا تنبيه توقف له
                .Where(p => p.Status == "متوقفة" && !p.IsArchived)
                .Select(p => new { p.Id, p.ProjectName, p.UpdatedAt, p.CreatedAt })
                .ToList();

            foreach (var project in pausedProjects)
            {
                CreateAutoNotification(
                    title: "توقف مشروع",
                    message: $"المشروع {project.ProjectName} متوقف حالياً",
                    type: NotificationType.ProjectPaused,
                    priority: NotificationPriority.High,
                    relatedEntityId: project.Id,
                    relatedEntityType: "SiteProject",
                    renotifyWindowDays: 7,
                    actionUrl: $"ProjectDetails?id={project.Id}",
                    actionButtonText: "رؤية المشروع",
                    conditionDate: project.UpdatedAt ?? project.CreatedAt);
            }
        }

        private void CheckDelayedWorkflowSteps()
        {
            // فحص خطوات الـ Workflow المتأخرة (أكثر من أسبوع):
            // معاملة مؤرشفة أو غير نشطة (مكتملة/متوقفة/ملغاة)
            // قرار إغلاق/إيقاف متعمد فلا تنبيه تأخر لبنودها،
            // وبند ملغي كذلك. الارتباط برقم البند (منع التكرار
            // والتنظيف)، ورقم المعاملة في ActionUrl حتى يفتح
            // الزر تفاصيلها فعلًا (نمط مرحلة المشروع).
            var delayedThreshold = DateTime.Now.AddDays(-7);
            var delayedSteps = _context.WorkflowSteps
                .AsNoTracking()
                .Where(ws => ws.StartDate.HasValue &&
                           ws.StartDate < delayedThreshold &&
                           ws.Status == "قيد التنفيذ" &&
                           !ws.IsCancelled &&
                           !ws.Workflow.IsArchived &&
                           ws.Workflow.Status == "نشطة")
                .Select(ws => new { ws.Id, ws.WorkflowId, ws.Name, ws.StartDate })
                .ToList();

            foreach (var step in delayedSteps)
            {
                CreateAutoNotification(
                    title: "تأخر بند",
                    message: $"البند {step.Name} متأخر منذ {(DateTime.Now - step.StartDate!.Value).Days} يوم",
                    type: NotificationType.WorkflowStepDelayed,
                    priority: NotificationPriority.Medium,
                    relatedEntityId: step.Id,
                    relatedEntityType: "WorkflowStep",
                    renotifyWindowDays: 3,
                    actionUrl: $"WorkflowDetails?id={step.WorkflowId}",
                    actionButtonText: "فتح المعاملة",
                    conditionDate: step.StartDate);
            }
        }

        private void CheckDelayedSiteStages()
        {
            // فحص مراحل مشاريع المواقع المتأخرة: تجاوزت تاريخها المخطط ولم تُكمل،
            // ومشروعها غير مؤرشف
            var today = DateTime.Now.Date;
            var delayedStages = _context.SiteProjectStages
                .AsNoTracking()
                .Where(s => s.PlannedEndDate.HasValue &&
                            s.PlannedEndDate.Value < today &&
                            s.Status != "مكتملة" &&
                            !s.Project.IsArchived)
                .Select(s => new
                {
                    s.Id,
                    s.StageName,
                    s.ProjectId,
                    ProjectName = s.Project.ProjectName,
                    s.PlannedEndDate
                })
                .ToList();

            foreach (var stage in delayedStages)
            {
                var daysDelayed = (today - stage.PlannedEndDate!.Value.Date).Days;
                CreateAutoNotification(
                    title: "تأخر مرحلة مشروع",
                    message: $"مرحلة «{stage.StageName}» في مشروع «{stage.ProjectName}» تجاوزت تاريخها المخطط منذ {daysDelayed} يوم ولم تُكمل بعد",
                    type: NotificationType.SiteStageDelayed,
                    priority: NotificationPriority.Medium,
                    relatedEntityId: stage.Id,
                    relatedEntityType: "SiteProjectStage",
                    renotifyWindowDays: 3,
                    actionUrl: $"ProjectDetails?id={stage.ProjectId}",
                    actionButtonText: "رؤية المشروع",
                    conditionDate: stage.PlannedEndDate);
            }
        }

        /// <summary>
        /// تنظيف الإشعارات التلقائية منتهية السبب بتعليمها مقروءة
        /// (لا حذف أبدًا، ولا مساس بأي بيانات مالية). يعمل في أول
        /// كل فحص: بدء التشغيل بعد التحديث، الفحص الدوري كل 15
        /// دقيقة، و«فحص الآن» — فالمرة الأولى تُنزّل مخزون
        /// الوهمي القديم (تدقيق 184: 155 عميلًا بلا حركة + 3
        /// أرصدة موجبة صغيرة + عقدا ترخيص مكرران مع الحي + بند
        /// سير عمل مكتمل + لقطة خزينة قديمة = 162) ويبقى الحقيقي
        /// (~22: 9 عملاء سالبين + 13 موردًا)، وبعدها كل فحص
        /// يُقفل ما انتهى سببه منذ آخر فحص. إيدمبوتنت.
        ///
        /// الشروط الدقيقة — لا يُعلَّم إلا غير مقروء تلقائي النوع
        /// (لا General/يدوي/تذكير مجدول: ReminderDate أو Comment
        /// أو TargetUser أيٌّ منها موجود = يُترك كما هو لأن
        /// المستخدم تفاعل معه أو وُجّه لشخص) تحقق زوال سببه
        /// بالحالة الحالية للكيان المرتبط بعينه:
        /// • BalanceExhausted/Client: العميل موجود ورصيده الحالي
        ///   ≥ 0 (يشمل بلا حركة أصلًا والموجب الصغير). السالب
        ///   يبقى غير مقروء دائمًا.
        /// • SupplierOverdue/SupplierBalance: المورد موجود
        ///   ورصيده المستحق الحالي ≤ حد التنبيه (1000). فوقه يبقى.
        /// • TreasuryShortage بلا كيان مرتبط (كما يُولَّد): الرصيد
        ///   الرسمي الحالي ≥ حد العجز (5000). تحته يبقى.
        /// • ContractExpiring: مكرر مع تنبيه حي لنفس العقد أو
        ///   عقد مؤرشف (HiddenLiveDuplicateNotificationIds)، أو
        ///   عقد انتهى منذ أكثر من نافذة التنبيه الحي (30 يومًا)
        ///   فلا حي يغطيه ولا يبقى «عاجل جدًا» مخزّنًا بلا
        ///   نهاية؛ عقد جُدّد لما بعد النافذة يبقى معروضًا كما كان.
        /// • WorkflowStepDelayed/WorkflowStep: البند موجود ولم
        ///   يعد «قيد التنفيذ» متأخرًا (اكتمل/أُلغي/تغيّرت حالته،
        ///   أو بلا تاريخ بدء، أو بدؤه داخل آخر 7 أيام)، أو
        ///   معاملته أُرشفت أو لم تعد نشطة.
        /// • TransactionDelayed/Transaction: المعاملة موجودة ولم
        ///   تعد دخلًا غير مدفوع أقدم من 7 أيام.
        /// • ProjectPaused/SiteProject: المشروع موجود وحالته لم
        ///   تعد «متوقفة» أو أُرشف.
        /// • EmployeeContractExpiring/Employee: الموظف موجود ولم
        ///   يعد نشطًا/في إجازة بعقد ينتهي خلال 30 يومًا قادمة
        ///   (جُدّد/بلا تاريخ نهاية/ترك الخدمة). المنتهي فعلًا
        ///   (تاريخه مضى) يبقى: يحتاج قرارًا لا إخفاء.
        /// • SiteStageDelayed/SiteProjectStage: المرحلة موجودة
        ///   واكتملت أو بلا تاريخ مخطط أو تاريخها لم يمضِ أو
        ///   مشروعها مؤرشف.
        /// كيان مرتبط مفقود أو نوع/ارتباط غير معروف = يُترك غير
        /// مقروء (لا نخفي ما لا نستطيع التحقق من زوال سببه).
        /// يُرجع عدد ما عُلّم مقروءًا في هذه الدورة.
        /// </summary>
        public int CleanupExpiredNotifications()
        {
            using var systemScope = PermissionService.BeginSystemSaveScope("توليد/تنظيف إشعارات تلقائي");

            var candidates = _context.Notifications
                .AsNoTracking()
                .Where(n => !n.IsRead && n.Type != NotificationType.General)
                .Select(n => new
                {
                    n.Id, n.Type, n.RelatedEntityId, n.RelatedEntityType,
                    n.ActionUrl, n.ActionButtonText,
                    n.ReminderDate, n.Comment, n.TargetUser
                })
                .ToList()
                .Where(n => n.ReminderDate == null
                            && string.IsNullOrWhiteSpace(n.Comment)
                            && string.IsNullOrWhiteSpace(n.TargetUser))
                .ToList();
            if (candidates.Count == 0)
                return 0;

            var expiredIds = new List<int>();
            var now = DateTime.Now;

            // رصيد عميل: ≥ 0 حاليًا (بلا حركة أو موجب صغير أو تعافى)
            var clientCandidates = candidates.Where(n =>
                n.Type == NotificationType.BalanceExhausted &&
                n.RelatedEntityType == "Client" && n.RelatedEntityId.HasValue).ToList();
            if (clientCandidates.Count > 0)
            {
                var clientIds = clientCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var existing = _context.Clients.AsNoTracking()
                    .Where(c => clientIds.Contains(c.ID))
                    .Select(c => c.ID).ToHashSet();
                var balances = LoadClientBalances(clientIds);
                foreach (var candidate in clientCandidates)
                {
                    var clientId = candidate.RelatedEntityId!.Value;
                    if (!existing.Contains(clientId))
                        continue;
                    var (income, expense, _) =
                        balances.TryGetValue(clientId, out var entry)
                            ? entry : (0m, 0m, (DateTime?)null);
                    if (income - expense >= 0)
                        expiredIds.Add(candidate.Id);
                }
            }

            // مستحق مورد: ≤ الحد حاليًا (سُدّد أو لم يكن مديونية مكتب)
            var supplierCandidates = candidates.Where(n =>
                n.Type == NotificationType.SupplierOverdue &&
                (n.RelatedEntityType == "SupplierBalance" ||
                 n.RelatedEntityType == "Supplier") &&
                n.RelatedEntityId.HasValue).ToList();
            if (supplierCandidates.Count > 0)
            {
                var supplierIds = supplierCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var existing = _context.SuppliersOrContractors.AsNoTracking()
                    .Where(sp => supplierIds.Contains(sp.ID))
                    .Select(sp => sp.ID).ToHashSet();
                var balances = LoadSupplierBalances(supplierIds);
                foreach (var candidate in supplierCandidates)
                {
                    var supplierId = candidate.RelatedEntityId!.Value;
                    if (!existing.Contains(supplierId))
                        continue;
                    var balance = balances.TryGetValue(supplierId, out var entry)
                        ? entry.Balance : 0m;
                    if (balance <= SupplierOverdueThreshold)
                        expiredIds.Add(candidate.Id);
                }
            }

            // عجز خزينة: لقطة قديمة والرصيد الرسمي تعافى فوق الحد
            var treasuryCandidates = candidates.Where(n =>
                n.Type == NotificationType.TreasuryShortage &&
                n.RelatedEntityId == null && n.RelatedEntityType == null).ToList();
            if (treasuryCandidates.Count > 0 &&
                TreasuryBalanceService.GetOfficialBalance(_context.TreasuryTransactions)
                    >= TreasuryShortageThreshold)
            {
                expiredIds.AddRange(treasuryCandidates.Select(n => n.Id));
            }

            // انتهاء عقد مكرر مع التنبيه الحي لنفس العقد أو عقد
            // مؤرشف (قائمة الإخفاء نفسها)، أو منتهٍ منذ أكثر من
            // نافذة الحي فلا يغطيه تنبيه حي ولا يبقى إشعاره
            // المخزّن «عاجل جدًا» للأبد. العقد المجدد لما بعد
            // النافذة يبقى معروضًا كما كان، والمفقود/غير القابل
            // للربط يُترك لعدم التحقق.
            var contractCandidates = candidates.Where(n =>
                n.Type == NotificationType.ContractExpiring).ToList();
            if (contractCandidates.Count > 0)
            {
                var hidden = HiddenLiveDuplicateNotificationIds().ToHashSet();
                expiredIds.AddRange(contractCandidates
                    .Where(n => hidden.Contains(n.Id))
                    .Select(n => n.Id));

                var targets = contractCandidates
                    .Where(n => !hidden.Contains(n.Id))
                    .Select(n => (Candidate: n, Target: NotificationTarget.FromStored(
                        new Notification
                        {
                            Type = n.Type,
                            RelatedEntityId = n.RelatedEntityId,
                            RelatedEntityType = n.RelatedEntityType,
                            ActionUrl = n.ActionUrl,
                            ActionButtonText = n.ActionButtonText
                        })))
                    .Where(x => x.Target?.Id.HasValue == true)
                    .ToList();
                if (targets.Count > 0)
                {
                    var staleBefore = now.Date.AddDays(
                        -SmartAlertsBuilder.ContractExpiryWindowDays);
                    var endDates = LoadContractEndDates(
                        targets.Select(x => (x.Target!.Kind, x.Target.Id!.Value)));
                    foreach (var (candidate, target) in targets)
                    {
                        if (endDates.TryGetValue(
                                (target!.Kind, target.Id!.Value), out var endDate)
                            && endDate.HasValue
                            && endDate.Value.Date < staleBefore)
                            expiredIds.Add(candidate.Id);
                    }
                }
            }

            // بند سير عمل لم يعد متأخرًا قيد التنفيذ (مكتمل مثلًا)،
            // أو معاملته أُرشفت/لم تعد نشطة فلا يبقى تنبيهه
            var workflowCandidates = candidates.Where(n =>
                n.Type == NotificationType.WorkflowStepDelayed &&
                n.RelatedEntityType == "WorkflowStep" && n.RelatedEntityId.HasValue).ToList();
            if (workflowCandidates.Count > 0)
            {
                var stepIds = workflowCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var steps = _context.WorkflowSteps.AsNoTracking()
                    .Where(ws => stepIds.Contains(ws.Id))
                    .Select(ws => new
                    {
                        ws.Id, ws.Status, ws.StartDate, ws.IsCancelled,
                        WorkflowArchived = ws.Workflow.IsArchived,
                        WorkflowStatus = ws.Workflow.Status
                    })
                    .ToDictionary(ws => ws.Id);
                var delayedThreshold = now.AddDays(-7);
                foreach (var candidate in workflowCandidates)
                {
                    if (!steps.TryGetValue(candidate.RelatedEntityId!.Value, out var step))
                        continue;
                    if (step.IsCancelled || step.Status != "قيد التنفيذ" ||
                        !step.StartDate.HasValue || step.StartDate.Value >= delayedThreshold ||
                        step.WorkflowArchived || step.WorkflowStatus != "نشطة")
                        expiredIds.Add(candidate.Id);
                }
            }

            // معاملة لم تعد دخلًا غير مدفوع متأخرًا
            var transactionCandidates = candidates.Where(n =>
                n.Type == NotificationType.TransactionDelayed &&
                n.RelatedEntityType == "Transaction" && n.RelatedEntityId.HasValue).ToList();
            if (transactionCandidates.Count > 0)
            {
                var transactionIds = transactionCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var transactions = _context.Transactions.AsNoTracking()
                    .Where(t => transactionIds.Contains(t.ID))
                    .Select(t => new { t.ID, t.Date, t.Type, t.PaymentStatus })
                    .ToDictionary(t => t.ID);
                var delayedThreshold = now.AddDays(-7);
                foreach (var candidate in transactionCandidates)
                {
                    if (!transactions.TryGetValue(candidate.RelatedEntityId!.Value, out var transaction))
                        continue;
                    var stillDelayed = transaction.Date < delayedThreshold &&
                                       transaction.PaymentStatus == "Unpaid" &&
                                       transaction.Type == TransactionType.Income;
                    if (!stillDelayed)
                        expiredIds.Add(candidate.Id);
                }
            }

            // مشروع لم يعد متوقفًا أو أُرشف (إغلاق متعمد)
            var projectCandidates = candidates.Where(n =>
                n.Type == NotificationType.ProjectPaused &&
                n.RelatedEntityType == "SiteProject" && n.RelatedEntityId.HasValue).ToList();
            if (projectCandidates.Count > 0)
            {
                var projectIds = projectCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var projects = _context.SiteProjects.AsNoTracking()
                    .Where(p => projectIds.Contains(p.Id))
                    .Select(p => new { p.Id, p.Status, p.IsArchived })
                    .ToDictionary(p => p.Id);
                foreach (var candidate in projectCandidates)
                {
                    if (projects.TryGetValue(candidate.RelatedEntityId!.Value, out var project) &&
                        (project.Status != "متوقفة" || project.IsArchived))
                        expiredIds.Add(candidate.Id);
                }
            }

            // عقد موظف: جُدّد أو بلا نهاية أو ترك الخدمة (المنتهي فعلًا يبقى)
            var employeeCandidates = candidates.Where(n =>
                n.Type == NotificationType.EmployeeContractExpiring &&
                n.RelatedEntityType == "Employee" && n.RelatedEntityId.HasValue).ToList();
            if (employeeCandidates.Count > 0)
            {
                var employeeIds = employeeCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var employees = _context.Employees.AsNoTracking()
                    .Where(e => employeeIds.Contains(e.Id))
                    .Select(e => new { e.Id, e.Status, e.ContractEndDate })
                    .ToDictionary(e => e.Id);
                var expiryThreshold = now.AddDays(30);
                foreach (var candidate in employeeCandidates)
                {
                    if (!employees.TryGetValue(candidate.RelatedEntityId!.Value, out var employee))
                        continue;
                    var stillExpiring =
                        (employee.Status == EmployeeStatus.Active ||
                         employee.Status == EmployeeStatus.OnLeave) &&
                        employee.ContractEndDate.HasValue &&
                        employee.ContractEndDate.Value <= expiryThreshold &&
                        employee.ContractEndDate.Value > now;
                    // المنتهي فعلًا (مضى تاريخه وهو ما زال نشطًا)
                    // ليس «انتهى سببه»: يبقى حتى يقرر المستخدم.
                    var alreadyEnded =
                        (employee.Status == EmployeeStatus.Active ||
                         employee.Status == EmployeeStatus.OnLeave) &&
                        employee.ContractEndDate.HasValue &&
                        employee.ContractEndDate.Value <= now;
                    if (!stillExpiring && !alreadyEnded)
                        expiredIds.Add(candidate.Id);
                }
            }

            // مرحلة مشروع اكتملت/تأجلت/أُرشف مشروعها
            var stageCandidates = candidates.Where(n =>
                n.Type == NotificationType.SiteStageDelayed &&
                n.RelatedEntityType == "SiteProjectStage" && n.RelatedEntityId.HasValue).ToList();
            if (stageCandidates.Count > 0)
            {
                var stageIds = stageCandidates
                    .Select(n => n.RelatedEntityId!.Value).Distinct().ToList();
                var stages = _context.SiteProjectStages.AsNoTracking()
                    .Where(st => stageIds.Contains(st.Id))
                    .Select(st => new
                    {
                        st.Id, st.Status, st.PlannedEndDate,
                        ProjectArchived = st.Project.IsArchived
                    })
                    .ToDictionary(st => st.Id);
                var today = now.Date;
                foreach (var candidate in stageCandidates)
                {
                    if (!stages.TryGetValue(candidate.RelatedEntityId!.Value, out var stage))
                        continue;
                    var stillDelayed = stage.PlannedEndDate.HasValue &&
                                       stage.PlannedEndDate.Value < today &&
                                       stage.Status != "مكتملة" &&
                                       !stage.ProjectArchived;
                    if (!stillDelayed)
                        expiredIds.Add(candidate.Id);
                }
            }

            if (expiredIds.Count == 0)
                return 0;

            // تعليم مقروء بتحديث SQL مجمّع (لا حذف، لا تحميل كيانات)
            var readAt = DateTime.Now;
            var marked = 0;
            foreach (var chunk in expiredIds.Distinct().Chunk(500))
            {
                var ids = chunk.ToList();
                marked += _context.Notifications
                    .Where(n => ids.Contains(n.Id) && !n.IsRead)
                    .ExecuteUpdate(setters => setters
                        .SetProperty(n => n.IsRead, true)
                        .SetProperty(n => n.ReadAt, readAt));
            }
            return marked;
        }

        /// <summary>
        /// حذف جميع الإشعارات التلقائية (غير المخصصة)
        /// </summary>
        public void DeleteAllAutoNotifications()
        {
            RequireDeletePermission();
            var amountRows = _context.Notifications
                .Where(n => n.Type == NotificationType.BalanceExhausted ||
                            n.Type == NotificationType.SupplierOverdue ||
                            n.Type == NotificationType.TreasuryShortage)
                .ToList();
            RecordDismissals(amountRows);
            _context.Notifications
                .Where(n => n.Type != NotificationType.General)
                .ExecuteDelete();
            _context.SaveChanges();
        }

        /// <summary>
        /// فحص التذكيرات المجدولة وإرسالها
        /// (صفوف TodoPage اليدوية — مسار توصيلها الوحيد؛ الدلالات محفوظة كما هي:
        /// ReminderDate حلّ وقته و IsReminderSent = false ← تُعلَّم مرسلة وغير مقروءة وبأولوية عالية)
        /// </summary>
        public List<Notification> CheckScheduledReminders()
        {
            try
            {
                var now = DateTime.Now;

                // Find notifications that have a reminder date in the past or now, and haven't been sent yet
                var pendingReminders = _context.Notifications
                    .Where(n => n.ReminderDate.HasValue &&
                               n.ReminderDate <= now &&
                               !n.IsReminderSent)
                    .ToList();

                var remindersToSend = new List<Notification>();

                foreach (var reminder in pendingReminders)
                {
                    // Mark as sent
                    reminder.IsReminderSent = true;
                    // التذكير المستقبلي أُنشئ مقروءًا حتى موعده؛
                    // عند الحلول يقلبه المجدول غير مقروء بلا ختم
                    // قراءة قديم حتى يظهر في القائمة والشارة.
                    reminder.IsRead = false;
                    reminder.ReadAt = null;
                    reminder.Priority = NotificationPriority.High; // Make it high priority
                    remindersToSend.Add(reminder);
                }

                if (remindersToSend.Count > 0)
                {
                    _context.SaveChanges();
                }

                return remindersToSend;
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationService.CheckScheduledReminders");
                return new List<Notification>();
            }
        }
    }
}
