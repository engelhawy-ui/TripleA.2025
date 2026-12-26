using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>حالة جدولة النسخة الشاملة بالمرفقات عند لحظة فحص.</summary>
    public enum FullBackupScheduleState
    {
        /// <summary>المستخدم عطّل الجدولة صراحة — لا نسخ ولا تنبيه.</summary>
        Disabled,
        /// <summary>مفعّلة لكن لم تُختر وجهة محلية بعد — لا نسخ، وتنبيه إن قدمت آخر نسخة.</summary>
        NoDestination,
        /// <summary>وجهة مختارة وآخر نسخة حديثة — لا شيء مستحق.</summary>
        NotDue,
        /// <summary>مستحقة الآن (لم تُنشأ قط أو مرت الفترة).</summary>
        Due
    }

    /// <summary>قرار جدولة نقي قابل للاختبار دون قرص أو واجهة.</summary>
    public sealed record FullBackupScheduleDecision(
        FullBackupScheduleState State,
        bool IsStale,
        int? DaysSinceLastFullBackup,
        DateTime? NextDueUtc,
        string? WarningMessage);

    /// <summary>
    /// جدولة النسخة الشاملة بالمرفقات إلى وجهة محلية يختارها
    /// المستخدم مرة في صفحة النسخ الاحتياطي. لا رفع سحابي للمرفقات هنا ولا
    /// في أي مسار: الأرشيف .zip يبقى على القرص المحلي/الخارجي
    /// الذي اختاره المستخدم، ومزامنة Drive تبقى لقاعدة البيانات
    /// وحدها كما هي.
    ///
    /// الفحص عند بدء التشغيل ثم كل 6 ساعات طالما البرنامج يعمل
    /// (البرنامج المكتبي قد يبقى مفتوحًا أيامًا). التنبيه يظهر
    /// مرة واحدة في التشغيل إن مرت الفترة بلا نسخة شاملة ولم
    /// يمكن إنشاؤها تلقائيًا (بلا وجهة أو فشل الإنشاء).
    /// الصلاحية: الإنشاء نفسه عبر BackupService فيخضع لصلاحية
    /// النسخ (Admin/Manager) لمستخدم مسجل، وغياب الجلسة عند بدء
    /// التشغيل يمر كالنسخ اليومي القائم.
    /// </summary>
    public static class BackupSchedulerService
    {
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
        private static Timer? _timer;
        private static bool _started;
        private static bool _warningShown;
        private static bool _restoreTrialWarningShown;
        private static readonly object Gate = new();

        /// <summary>تطبيع الفترة: قيمة تالفة/صفرية تعود للأسبوع الافتراضي.</summary>
        public static int NormalizeIntervalDays(int intervalDays) =>
            intervalDays <= 0 ? 7 : Math.Min(intervalDays, 365);

        /// <summary>
        /// قرار الجدولة والقدم. القدم = لا نسخة شاملة قط، أو مرت
        /// الفترة كاملة منذ آخر نسخة ناجحة (مجدولة أو يدوية).
        /// </summary>
        public static FullBackupScheduleDecision Evaluate(
            bool enabled,
            string? destinationPath,
            int intervalDays,
            DateTime? lastFullBackupUtc,
            DateTime nowUtc)
        {
            int interval = NormalizeIntervalDays(intervalDays);
            int? daysSince = lastFullBackupUtc.HasValue
                ? Math.Max(0, (int)(nowUtc - lastFullBackupUtc.Value).TotalDays)
                : null;
            bool isStale = !lastFullBackupUtc.HasValue ||
                           nowUtc - lastFullBackupUtc.Value >= TimeSpan.FromDays(interval);
            DateTime? nextDue = lastFullBackupUtc.HasValue
                ? lastFullBackupUtc.Value + TimeSpan.FromDays(interval)
                : nowUtc;

            if (!enabled)
                return new FullBackupScheduleDecision(
                    FullBackupScheduleState.Disabled, isStale, daysSince, null, null);

            if (string.IsNullOrWhiteSpace(destinationPath))
            {
                string? warning = isStale
                    ? (lastFullBackupUtc.HasValue
                        ? $"مرت {daysSince} يومًا بلا نسخة احتياطية شاملة بالمرفقات، " +
                          "ولم تُختر وجهة محلية للنسخ الشامل المجدول بعد.\n" +
                          "اختر مجلد الوجهة مرة واحدة من صفحة النسخ الاحتياطي " +
                          "ليُنشأ الأرشيف الشامل تلقائيًا كل فترة، أو عطّل الجدولة من هناك إن لم تردها."
                        : "لا توجد أي نسخة احتياطية شاملة بالمرفقات بعد، " +
                          "ولم تُختر وجهة محلية للنسخ الشامل المجدول بعد.\n" +
                          "اختر مجلد الوجهة مرة واحدة من صفحة النسخ الاحتياطي " +
                          "ليُنشأ الأرشيف الشامل تلقائيًا كل فترة، أو عطّل الجدولة من هناك إن لم تردها.")
                    : null;
                return new FullBackupScheduleDecision(
                    FullBackupScheduleState.NoDestination, isStale, daysSince, nextDue, warning);
            }

            return new FullBackupScheduleDecision(
                isStale ? FullBackupScheduleState.Due : FullBackupScheduleState.NotDue,
                isStale, daysSince, nextDue, null);
        }

        /// <summary>
        /// بدء صيانة التشغيل مرة واحدة: تنظيف نسخ مرفقات الموظفين
        /// المؤقتة من الجلسة السابقة، فحص النسخة الشاملة المجدولة
        /// فورًا، ثم مؤقت فحص دوري. يُستدعى بسطر واحد من App.
        /// </summary>
        public static void StartShared()
        {
            AppProfile.ThrowIfTrial("النسخ المجدول");
            lock (Gate)
            {
                if (_started)
                    return;
                _started = true;
            }

            try
            {
                EmployeeAttachmentService.CleanupTempCopies();
            }
            catch
            {
                // تنظيف مؤقت لا يمنع بدء التشغيل أبدًا
            }

            _ = CheckOnceAsync();
            _timer = new Timer(
                _ => _ = CheckOnceAsync(), null, CheckInterval, CheckInterval);
        }

        private static async Task CheckOnceAsync()
        {
            try
            {
                var service = new BackupService(null);
                BackupService.ScheduledFullBackupResult result =
                    await service.EnsureScheduledFullBackupAsync();

                string? warning = result.Outcome switch
                {
                    BackupService.ScheduledFullBackupOutcome.NoDestination =>
                        result.Decision.WarningMessage,
                    BackupService.ScheduledFullBackupOutcome.Failed =>
                        "تعذر إنشاء النسخة الاحتياطية الشاملة المجدولة بالمرفقات:\n" +
                        result.Message +
                        "\nتحقق من مجلد الوجهة في صفحة النسخ الاحتياطي (موجود وقابل للكتابة) " +
                        "ثم أنشئ نسخة شاملة يدويًا من نافذة النسخ الاحتياطي.",
                    _ => null
                };
                if (!string.IsNullOrEmpty(warning))
                    ShowWarningOnce(warning);
                CheckRestoreTrialStalenessOnce();
            }
            catch
            {
                // فحص الجدولة لا يعطل البرنامج؛ القدم يظهر في
                // الإعدادات ونافذة النسخ عند فتحهما
            }
        }

        /// <summary>
        /// تنبيه قدم تجربة الاستعادة مرة واحدة في التشغيل (بند 6):
        /// النسخة التي لم تُجرَّب استعادتها منذ الفترة (شهريًا
        /// افتراضيًا) أو لم تُجرَّب قط لا تُعد حماية مثبتة. التنبيه
        /// إرشادي فقط ولا يشغّل تجربة تلقائية ولا يمس بيانات.
        /// </summary>
        private static void CheckRestoreTrialStalenessOnce()
        {
            try
            {
                var settings = UnifiedSettingsStore.Load();
                if (!RestoreTrialService.IsTrialStale(
                        settings.LastSuccessfulRestoreTrialUtc,
                        DateTime.UtcNow,
                        settings.RestoreTrialIntervalDays))
                    return;
                lock (Gate)
                {
                    if (_restoreTrialWarningShown)
                        return;
                    _restoreTrialWarningShown = true;
                }
                string message =
                    RestoreTrialService.TrialStalenessText(
                        settings.LastSuccessfulRestoreTrialUtc,
                        DateTime.UtcNow,
                        settings.RestoreTrialIntervalDays) +
                    "\nافتح نافذة النسخ الاحتياطي واضغط «تجربة استعادة " +
                    "(لا تمس بياناتك)» على أحدث نسخة لإثبات أنها قابلة " +
                    "للاستعادة فعلًا.";
                Application.Current?.Dispatcher.BeginInvoke(() =>
                    MessageBox.Show(message, "تنبيه تجربة الاستعادة",
                        MessageBoxButton.OK, MessageBoxImage.Warning));
            }
            catch
            {
                // فشل قراءة الإعدادات هنا لا يعطل التشغيل؛ حالة
                // التجربة ظاهرة أيضًا في نافذة النسخ الاحتياطي
            }
        }

        private static void ShowWarningOnce(string warning)
        {
            lock (Gate)
            {
                if (_warningShown)
                    return;
                _warningShown = true;
            }
            Application.Current?.Dispatcher.BeginInvoke(() =>
                MessageBox.Show(warning, "تنبيه النسخة الشاملة",
                    MessageBoxButton.OK, MessageBoxImage.Warning));
        }
    }
}
