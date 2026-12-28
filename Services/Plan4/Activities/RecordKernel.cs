using System.Globalization;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Activities
{
    /// <summary>نوع بند نواة السجل الواحدة.</summary>
    public enum RecordKernelKind
    {
        Activity,
        Task,
        Notification
    }

    /// <summary>
    /// بند واحد في نواة «أنشطة/مهام/إشعارات على كل سجل»
    /// (خطة 4 مهمة 38): النشاط والمهمة والإشعار أشكال
    /// عرض لبند واحد مربوط بسجل (RecordRef) أو عام بلا
    /// سجل، بمعرّف حتمي من مصدره فالدمج لا يكرر، وحالة
    /// مفتوح/منجز، واستحقاق وأولوية للترتيب في قائمة
    /// اليوم الواحدة. المصادر القائمة تبقى كما هي
    /// (TodoItems وNotifications والتنبيهات الحية وسجل
    /// التدقيق) — النواة توحّد القراءة والربط والترتيب
    /// ولا تنسخ بيانات ولا تهاجر تاريخًا.
    /// </summary>
    public sealed record RecordKernelItem(
        string Id,
        RecordKernelKind Kind,
        RecordRef? Record,
        string Title,
        string Detail,
        DateTime? DueAt,
        int Priority,
        bool IsOpen,
        DateTime OccurredAt)
    {
        public string KindText => Kind switch
        {
            RecordKernelKind.Task => "مهمة",
            RecordKernelKind.Notification => "إشعار",
            _ => "نشاط"
        };
    }

    public static class RecordKernel
    {
        /// <summary>نشاط نواة/تدقيق كبند نواة مربوط بسجله.</summary>
        public static RecordKernelItem FromActivity(
            RecordActivityEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            return new RecordKernelItem(
                "activity:" + entry.Id,
                RecordKernelKind.Activity,
                entry.Record,
                entry.Summary,
                entry.KindText + " — " + entry.Actor,
                DueAt: null,
                Priority: 0,
                IsOpen: false,
                OccurredAt: entry.OccurredAtUtc.ToLocalTime());
        }

        /// <summary>
        /// مهمة قائمة كبند نواة: ربطها بالعميل أولًا ثم
        /// مشروع الموقع كما يحمله TodoItem نفسه، وبلا ربط
        /// تبقى مهمة عامة صريحة لا سجل مخترع لها.
        /// </summary>
        public static RecordKernelItem FromTodo(TodoItem task)
        {
            ArgumentNullException.ThrowIfNull(task);
            RecordRef? record = task.ClientId is { } clientId
                ? new RecordRef("Client",
                    clientId.ToString(CultureInfo.InvariantCulture))
                : task.SiteProjectId is { } projectId
                    ? new RecordRef("SiteProject",
                        projectId.ToString(
                            CultureInfo.InvariantCulture))
                    : null;
            return new RecordKernelItem(
                "task:" + task.Id.ToString(
                    CultureInfo.InvariantCulture),
                RecordKernelKind.Task,
                record,
                task.Title,
                TodoRecurrenceLogic.PriorityLabel(task.Priority)
                    + (string.IsNullOrWhiteSpace(task.LinkLabel)
                        ? string.Empty
                        : " — " + task.LinkLabel),
                DueAt: task.DueDate.Date
                    + (task.ReminderTime ?? TimeSpan.Zero),
                Priority: (int)task.Priority,
                IsOpen: !task.IsCompleted,
                OccurredAt: task.UpdatedAt);
        }

        /// <summary>
        /// إشعار مخزّن كبند نواة: سجله من وجهته المستنتجة
        /// بالقاعدة القائمة نفسها (NotificationTarget)،
        /// وبلا وجهة معروفة يبقى إشعارًا عامًا.
        /// </summary>
        public static RecordKernelItem FromNotification(
            Notification notification)
        {
            ArgumentNullException.ThrowIfNull(notification);
            var target = NotificationTarget.FromStored(notification);
            RecordRef? record = target?.Id is { } id
                ? new RecordRef(target.Kind.ToString(),
                    id.ToString(CultureInfo.InvariantCulture))
                : null;
            return new RecordKernelItem(
                "notification:" + notification.Id.ToString(
                    CultureInfo.InvariantCulture),
                RecordKernelKind.Notification,
                record,
                notification.Title,
                notification.Message,
                DueAt: notification.ReminderDate,
                Priority: PriorityOf(notification.Priority),
                IsOpen: !notification.IsRead,
                OccurredAt: notification.CreatedAt);
        }

        /// <summary>
        /// تنبيه ذكي حي كبند إشعار نواة بمعرّف حتمي من
        /// نوعه ووجهته وعنوانه، فدمجه مع نفسه أو مع
        /// إشعار مخزّن يغطيه لا يكرره في قائمة اليوم.
        /// </summary>
        public static RecordKernelItem FromSmartAlert(
            SmartAlert alert)
        {
            ArgumentNullException.ThrowIfNull(alert);
            RecordRef? record = alert.Target?.Id is { } id
                ? new RecordRef(alert.Target.Kind.ToString(),
                    id.ToString(CultureInfo.InvariantCulture))
                : null;
            return new RecordKernelItem(
                "alert:" + alert.Kind + ":"
                    + (alert.Target?.Kind.ToString() ?? "-") + ":"
                    + (alert.Target?.Id?.ToString(
                        CultureInfo.InvariantCulture) ?? "-") + ":"
                    + alert.Title.Trim(),
                RecordKernelKind.Notification,
                record,
                alert.Title,
                alert.Detail,
                DueAt: alert.DueDate,
                Priority: PriorityOf(alert.Priority),
                IsOpen: true,
                OccurredAt: alert.DueDate ?? DateTime.MinValue);
        }

        private static int PriorityOf(NotificationPriority priority) =>
            priority switch
            {
                NotificationPriority.Critical => 3,
                NotificationPriority.High => 2,
                NotificationPriority.Medium => 1,
                _ => 0
            };

        /// <summary>
        /// دمج بنود النواة من كل المصادر بلا ازدواج:
        /// المعرّف الحتمي أولًا، وتذكير مهمة مخزّن
        /// (AdditionalData يحمل رقمها بقاعدة
        /// TodoReminderLogic القائمة) يُحذف إن حضرت
        /// مهمته نفسها — بند واحد لا بندين لشيء واحد.
        /// </summary>
        public static IReadOnlyList<RecordKernelItem> Merge(
            IEnumerable<RecordKernelItem> items,
            IEnumerable<Notification>? storedNotifications = null)
        {
            ArgumentNullException.ThrowIfNull(items);
            var list = items.ToList();
            if (storedNotifications is not null)
            {
                var taskIds = new HashSet<string>(
                    list.Where(i => i.Kind == RecordKernelKind.Task)
                        .Select(i => i.Id),
                    StringComparer.Ordinal);
                var reminderIds = new HashSet<string>(
                    storedNotifications
                        .Select(n => (
                            NotificationId: n.Id,
                            TaskId: TodoReminderLogic
                                .TryParseTodoItemId(n.AdditionalData)))
                        .Where(x => x.TaskId is { } taskId
                            && taskIds.Contains("task:" + taskId
                                .ToString(
                                    CultureInfo.InvariantCulture)))
                        .Select(x => "notification:" + x.NotificationId
                            .ToString(CultureInfo.InvariantCulture)),
                    StringComparer.Ordinal);
                list.RemoveAll(i => reminderIds.Contains(i.Id));
            }
            return list
                .GroupBy(i => i.Id, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToArray();
        }

        /// <summary>
        /// بنود سجل واحد من النواة: أنشطته ومهامه
        /// وإشعاراته في خط واحد، المفتوح المستحق أولًا
        /// ثم الأحدث. هذا هو «على كل سجل» لأي شاشة
        /// تعرض سجلًا بعينه.
        /// </summary>
        public static IReadOnlyList<RecordKernelItem> ForRecord(
            IEnumerable<RecordKernelItem> items, RecordRef record,
            int limit = 200)
        {
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(record);
            if (limit < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(limit), limit, "حد النتائج واحد على الأقل.");
            return Merge(items)
                .Where(i => record.Equals(i.Record))
                .OrderByDescending(i => i.IsOpen)
                .ThenBy(i => i.DueAt ?? DateTime.MaxValue)
                .ThenByDescending(i => i.OccurredAt)
                .ThenBy(i => i.Id, StringComparer.Ordinal)
                .Take(limit)
                .ToArray();
        }

        /// <summary>
        /// قائمة اليوم الواحدة التي تمتص شاشات اليوم
        /// المتداخلة: مهام مفتوحة مستحقة اليوم أو قبله
        /// وإشعارات مفتوحة وأنشطة اليوم، مرتبة: متأخر
        /// مفتوح أولًا بالأولوية، ثم مستحق اليوم، ثم
        /// إشعار مفتوح، ثم نشاط اليوم الأحدث. المنجز
        /// والمقروء ومستحق الغد خارجها.
        /// </summary>
        public static IReadOnlyList<RecordKernelItem> TodayQueue(
            IEnumerable<RecordKernelItem> items, DateTime today,
            int limit = 50)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (limit < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(limit), limit, "حد النتائج واحد على الأقل.");
            var day = today.Date;
            int Rank(RecordKernelItem item) => item switch
            {
                { IsOpen: true, DueAt: { } due }
                    when due.Date < day => 0,
                { IsOpen: true, DueAt: { } due }
                    when due.Date == day => 1,
                { IsOpen: true, Kind: RecordKernelKind.Notification }
                    => 2,
                { IsOpen: true } => 3,
                { Kind: RecordKernelKind.Activity } => 4,
                _ => 5
            };
            return Merge(items)
                .Where(item => Rank(item) < 5
                    && (item.Kind != RecordKernelKind.Activity
                        || item.OccurredAt.Date == day)
                    && !(item.IsOpen
                        && item.DueAt is { } due
                        && due.Date > day))
                .OrderBy(Rank)
                .ThenByDescending(i => i.Priority)
                .ThenBy(i => i.DueAt ?? DateTime.MaxValue)
                .ThenByDescending(i => i.OccurredAt)
                .ThenBy(i => i.Id, StringComparer.Ordinal)
                .Take(limit)
                .ToArray();
        }
    }
}
