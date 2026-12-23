using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteNotes")]
    public class SiteNote
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(5000)]
        public string Details { get; set; } = string.Empty;

        [Required]
        public int ProjectId { get; set; }

        public int? StageId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(100)]
        public string? CreatedByUser { get; set; }

        [MaxLength(100)]
        public string? AssignedTo { get; set; }

        public DateTime? DueDate { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "مفتوحة"; // مفتوحة, قيد المعالجة, مغلقة

        [MaxLength(50)]
        public string? Priority { get; set; } // عالية, متوسطة, منخفضة

        public DateTime? ClosedAt { get; set; }

        public bool IsClientVisible { get; set; } = false;

        /// <summary>تصنيف الملاحظة لتقرير العميل — قائمة واحدة، افتراضيها «عام».</summary>
        [Required]
        [MaxLength(50)]
        public string Category { get; set; } = SiteNoteCategories.General;

        // ===== ملاحظات التسليم Snag (بند 10) — قيود سند 2123-2125 =====
        // علامة منطقية منفصلة: لا تصنيف «تسليم» جديد في Category
        // (تقرير العميل يوزع بالتعداد الصريح ونسخة أقدم ترجع المجهول
        // «عام»)، وحالات التسليم كلها في SnagState لا في Status
        // (التقرير يقارن Status بنص «مغلقة»). Status يبقى بقيمه
        // الثلاث مرآة مشتقة من حالة التسليم، والحالة الحاكمة تُشتق
        // من أحداث SiteNoteEvent لا من هذا العمود وحده.

        /// <summary>هل هذه الملاحظة بند تسليم؟ افتراضيها لا للقديم كله.</summary>
        public bool IsSnag { get; set; } = false;

        /// <summary>رقم بند ثابت داخل المشروع لا يُعاد استعماله.</summary>
        public int? SnagNumber { get; set; }

        /// <summary>حالة التسليم (SnagStates) — ذاكرة مشتقة من الأحداث.</summary>
        [MaxLength(50)]
        public string? SnagState { get; set; }

        /// <summary>نوع البند: عيب / عمل ناقص / مستندي (مستقل عن الخطورة).</summary>
        [MaxLength(50)]
        public string? SnagKind { get; set; }

        /// <summary>الخطورة: مانع / رئيسي / بسيط — ثلاث فقط.</summary>
        [MaxLength(50)]
        public string? SnagSeverity { get; set; }

        /// <summary>الموقع المنظم: مبنى/دور/غرفة/عنصر/موضع.</summary>
        [MaxLength(300)]
        public string? SnagLocation { get; set; }

        /// <summary>الحرفة نصًا: قائمة أساسية + إضافة حرة تُقترح من سابق.</summary>
        [MaxLength(100)]
        public string? SnagTrade { get; set; }

        /// <summary>جولة الرصد: داخلية/عميل/استلام ابتدائي/استلام نهائي.</summary>
        [MaxLength(50)]
        public string? SnagRoundType { get; set; }

        public DateTime? SnagRoundDate { get; set; }

        /// <summary>المسؤول مقاولًا من سجلات المقاولين إن عُرف.</summary>
        public int? ResponsibleContractorId { get; set; }

        /// <summary>الإصلاح المطلوب صراحة، منفصلًا عن وصف العيب.</summary>
        [MaxLength(2000)]
        public string? RequiredRepair { get; set; }

        /// <summary>عدد مرات إعادة الفتح — ذاكرة مشتقة من الأحداث.</summary>
        public int SnagReopenCount { get; set; } = 0;

        /// <summary>مفتاح مستخدم من سجّل آخر طلب تحقق (لمنع اعتماد الذات بالمفتاح لا بالاسم).</summary>
        public int? LastVerificationRequestedByUserKey { get; set; }

        /// <summary>مفتاح مستخدم معتمِد الإغلاق الأخير.</summary>
        public int? ClosureApprovedByUserKey { get; set; }

        /// <summary>هل كان اعتماد الإغلاق الأخير استثنائيًا (اعتماد ذات بسبب إلزامي)؟</summary>
        public bool ClosureWasExceptional { get; set; } = false;

        /// <summary>موعد التأجيل باتفاق إن أُجّل البند.</summary>
        public DateTime? DeferredUntil { get; set; }

        /// <summary>
        /// أمر التغيير المرتبط إن أُقفل «ليس عيبًا» لعمل إضافي
        /// (بند 7، بمراجعة سند: رابط للأمر نفسه بدل مرجع حر).
        /// رقم ربط بلا FK يصلحه دمج المزامنة عبر SoftLinks.
        /// </summary>
        public int? ChangeOrderId { get; set; }

        /// <summary>مفتاح مستخدم منشئ البند كلقطة لا رابط حي.</summary>
        public int? CreatedByUserKey { get; set; }

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual ICollection<SiteAttachment> Attachments { get; set; } = new List<SiteAttachment>();
    }

    /// <summary>تصنيفات ملاحظة الموقع كما تظهر في تقرير متابعة العميل.</summary>
    public static class SiteNoteCategories
    {
        public const string General = "عام";
        public const string Obstacle = "معوق";
        public const string ContractorChange = "تغيير مقاول";
        public const string Legal = "قانوني";
        public const string ClientDecision = "قرار عميل";
        public const string Quality = "جودة";

        public static readonly string[] All =
            { General, Obstacle, ContractorChange, Legal, ClientDecision, Quality };
    }

    /// <summary>حالات بند التسليم — في SnagState وحده، لا في Status.</summary>
    public static class SnagStates
    {
        public const string Open = "مفتوحة";
        public const string InRepair = "جارٍ إصلاحها";
        public const string AwaitingVerification = "بانتظار التحقق";
        public const string ClosedApproved = "مغلقة معتمدة";
        public const string Deferred = "مؤجلة باتفاق";
        public const string NotDefect = "ليست عيبًا";
        public const string Reopened = "أُعيد فتحها";

        public static readonly string[] All =
            { Open, InRepair, AwaitingVerification, ClosedApproved,
              Deferred, NotDefect, Reopened };

        /// <summary>حالة ما زالت تحتاج عملًا/قرارًا (ليست إغلاقًا).</summary>
        public static bool IsStillOpen(string? state) =>
            state is Open or InRepair or AwaitingVerification
                or Deferred or Reopened;
    }

    /// <summary>خطورة بند التسليم — ثلاث درجات فقط (المستندي نوع لا درجة).</summary>
    public static class SnagSeverities
    {
        public const string Blocker = "مانع";
        public const string Major = "رئيسي";
        public const string Minor = "بسيط";
        public static readonly string[] All = { Blocker, Major, Minor };
    }

    /// <summary>نوع بند التسليم؛ المستندي دليل إغلاقه مستند لا صورة.</summary>
    public static class SnagKinds
    {
        public const string Defect = "عيب";
        public const string IncompleteWork = "عمل ناقص";
        public const string Documentary = "مستندي";
        public static readonly string[] All =
            { Defect, IncompleteWork, Documentary };
    }

    /// <summary>جولات رصد ملاحظات التسليم.</summary>
    public static class SnagRoundTypes
    {
        public const string Internal = "داخلية";
        public const string Client = "عميل";
        public const string PreliminaryHandover = "استلام ابتدائي";
        public const string FinalHandover = "استلام نهائي";
        public static readonly string[] All =
            { Internal, Client, PreliminaryHandover, FinalHandover };
    }

    /// <summary>دور مرفق بند التسليم.</summary>
    public static class SnagAttachmentRoles
    {
        public const string Before = "قبل";
        public const string After = "بعد";
        public const string Document = "مستند";
        public const string General = "عام";
        public static readonly string[] All =
            { Before, After, Document, General };
    }

}
