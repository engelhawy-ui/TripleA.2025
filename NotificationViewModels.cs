// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من NotificationsPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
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
                NotificationPriority.Critical => SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                NotificationPriority.High => SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                NotificationPriority.Medium => SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningBrush"),
                _ => SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush")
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

        // خريطة أسماء أنواع الإشعارات المعروضة في البطاقة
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
                NotificationPriority.Critical => SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                NotificationPriority.High => SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                NotificationPriority.Medium => SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningBrush"),
                NotificationPriority.Low => SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                _ => SimpleAccountingAppNew.Services.ThemeService.Brush("UiNeutralButtonBrush")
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
}
