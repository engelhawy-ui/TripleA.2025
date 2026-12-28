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
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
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
