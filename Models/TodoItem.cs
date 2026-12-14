using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>مهمة واحدة في قائمة المهام.</summary>
    public class TodoItem
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(2000)]
        public string? Notes { get; set; }

        /// <summary>اليوم الذي تنتمي إليه المهمة حاليًا (تاريخ فقط).</summary>
        [Column(TypeName = "date")]
        public DateTime DueDate { get; set; }

        /// <summary>اليوم الذي أُنشئت له أول مرة (تاريخ فقط، لا يتغير).</summary>
        [Column(TypeName = "date")]
        public DateTime OriginalDate { get; set; }

        public TodoPriority Priority { get; set; } = TodoPriority.Normal;

        [MaxLength(100)]
        public string? Category { get; set; }

        /// <summary>وقت تذكير اختياري داخل اليوم.</summary>
        public TimeSpan? ReminderTime { get; set; }

        public bool IsCompleted { get; set; }

        public DateTime? CompletedAt { get; set; }

        /// <summary>عدد مرات ترحيل المهمة ليوم جديد.</summary>
        public int RolloverCount { get; set; } = 0;

        /// <summary>ترتيب يدوي داخل اليوم.</summary>
        public int SortOrder { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        // ===== الربط والتكرار (بند 17) =====

        /// <summary>
        /// عميل مرتبط اختياريًا (رقم العميل فقط بلا مفتاح أجنبي،
        /// كنموذج الإشعارات: حذف عميل لا يحذف مهامه ولا يمنعه).
        /// </summary>
        public int? ClientId { get; set; }

        /// <summary>مشروع موقع مرتبط اختياريًا (رقمه فقط، بلا مفتاح أجنبي).</summary>
        public int? SiteProjectId { get; set; }

        /// <summary>تكرار المهمة: عند إكمالها تُنشأ التالية تلقائيًا.</summary>
        public TodoRecurrence Recurrence { get; set; } = TodoRecurrence.None;

        /// <summary>
        /// رقم المهمة التي وُلدت منها هذه عند إكمالها (لمنع
        /// إنشاء التالية مرتين عند إلغاء الإكمال وإعادته).
        /// </summary>
        public int? RecurrenceSourceId { get; set; }

        // ===== عرض فقط (لا تُخزَّن) =====

        [NotMapped]
        public string? ClientName { get; set; }

        [NotMapped]
        public string? SiteProjectName { get; set; }

        /// <summary>سطر الربط/التكرار كما يظهر في قائمة المهام، أو فارغ.</summary>
        [NotMapped]
        public string LinkLabel
        {
            get
            {
                var parts = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrWhiteSpace(ClientName))
                    parts.Add($"العميل: {ClientName}");
                else if (ClientId.HasValue)
                    parts.Add($"عميل رقم {ClientId.Value}");
                if (!string.IsNullOrWhiteSpace(SiteProjectName))
                    parts.Add($"المشروع: {SiteProjectName}");
                else if (SiteProjectId.HasValue)
                    parts.Add($"مشروع رقم {SiteProjectId.Value}");
                if (Recurrence != TodoRecurrence.None)
                    parts.Add($"تتكرر {TodoRecurrenceLogic.Label(Recurrence)}");
                return string.Join(" • ", parts);
            }
        }

        [NotMapped]
        public bool HasLinkLabel => LinkLabel.Length > 0;
    }

    public enum TodoPriority
    {
        Low = 0,
        Normal = 1,
        High = 2,
        Urgent = 3
    }

    /// <summary>تكرار المهمة (بند 17) — بأقل إدخال: اختيار واحد.</summary>
    public enum TodoRecurrence
    {
        None = 0,
        Daily = 1,
        Weekly = 2,
        Monthly = 3
    }

    /// <summary>
    /// منطق تكرار المهام النقي: التاريخ التالي وتسميته العربية.
    /// التالي يُحسب من تاريخ استحقاق المهمة المكتملة، وإن كان
    /// الإكمال متأخرًا يتقدم بفترات كاملة حتى يصير بعد يوم
    /// الإكمال — فلا تولد مهمة في الماضي ولا تتكدس فائتات.
    /// </summary>
    public static class TodoRecurrenceLogic
    {
        public static string Label(TodoRecurrence recurrence) => recurrence switch
        {
            TodoRecurrence.Daily => "يوميًا",
            TodoRecurrence.Weekly => "أسبوعيًا",
            TodoRecurrence.Monthly => "شهريًا",
            _ => "بدون تكرار"
        };

        public static string PriorityLabel(TodoPriority priority) => priority switch
        {
            TodoPriority.Low => "منخفضة",
            TodoPriority.Normal => "عادية",
            TodoPriority.High => "عالية",
            TodoPriority.Urgent => "عاجلة",
            _ => "عادية"
        };

        /// <summary>تاريخ المهمة التالية، أو null إن لا تكرار.</summary>
        public static DateTime? NextDueDate(
            DateTime dueDate, TodoRecurrence recurrence, DateTime completedOn)
        {
            if (recurrence == TodoRecurrence.None)
                return null;

            DateTime next = Advance(dueDate.Date, recurrence);
            // إكمال متأخر: تقدم بفترات كاملة حتى بعد يوم الإكمال
            while (next <= completedOn.Date)
                next = Advance(next, recurrence);
            return next;
        }

        private static DateTime Advance(DateTime date, TodoRecurrence recurrence) =>
            recurrence switch
            {
                TodoRecurrence.Daily => date.AddDays(1),
                TodoRecurrence.Weekly => date.AddDays(7),
                // AddMonths يقصّ آخر الشهر (31 يناير ← 28 فبراير)
                TodoRecurrence.Monthly => date.AddMonths(1),
                _ => date
            };

        /// <summary>
        /// نسخة المهمة التالية من المكتملة: نفس العنوان والربط
        /// والتكرار، بلا إكمال وبلا ترحيل، ومصدرها المهمة
        /// المكتملة لمنع الازدواج.
        /// </summary>
        public static TodoItem? BuildNext(TodoItem completed, DateTime completedOn)
        {
            DateTime? nextDue = NextDueDate(
                completed.DueDate, completed.Recurrence, completedOn);
            if (nextDue == null)
                return null;

            return new TodoItem
            {
                Title = completed.Title,
                Notes = completed.Notes,
                DueDate = nextDue.Value,
                OriginalDate = nextDue.Value,
                Priority = completed.Priority,
                Category = completed.Category,
                ReminderTime = completed.ReminderTime,
                IsCompleted = false,
                CompletedAt = null,
                RolloverCount = 0,
                ClientId = completed.ClientId,
                SiteProjectId = completed.SiteProjectId,
                Recurrence = completed.Recurrence,
                RecurrenceSourceId = completed.Id,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };
        }
    }
}
