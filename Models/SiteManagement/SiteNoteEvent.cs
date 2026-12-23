using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    /// <summary>أنواع أحداث بند التسليم.</summary>
    public static class SiteNoteEventTypes
    {
        public const string Created = "Created";
        public const string RepairStarted = "RepairStarted";
        public const string VerificationRequested = "VerificationRequested";
        public const string ClosureApproved = "ClosureApproved";
        public const string ClosureReturned = "ClosureReturned";
        public const string Deferred = "Deferred";
        public const string NotDefect = "NotDefect";
        public const string Reopened = "Reopened";
        public const string VisibilityChanged = "VisibilityChanged";
        public const string FieldsEdited = "FieldsEdited";

        public static string DisplayName(string? type) => type switch
        {
            Created => "رصد البند",
            RepairStarted => "بدء الإصلاح",
            VerificationRequested => "طلب التحقق",
            ClosureApproved => "اعتماد الإغلاق",
            ClosureReturned => "إعادة للمنفذ",
            Deferred => "تأجيل باتفاق",
            NotDefect => "ليس عيبًا",
            Reopened => "إعادة فتح",
            VisibilityChanged => "تغيير الظهور للعميل",
            FieldsEdited => "تعديل بيانات البند",
            _ => type ?? string.Empty
        };
    }

    /// <summary>
    /// حدث واحد في تاريخ بند تسليم (بند 10، قيد سند الثالث):
    /// مفتاح GUID ودمج اتحاد (union) كسجل التدقيق لا دمج حقول،
    /// فبند أُغلق على جهاز وفُتح على آخر لا يرتد لحالة الأصل —
    /// الحالة الحاكمة تُشتق من الأحداث مرتبة بوقتها، وعمود
    /// SnagState في الملاحظة ذاكرة عرض فقط تُصالَح منها.
    /// إلحاقي فقط: لا تعديل ولا حذف بعد التسجيل (حارس حفظ مركزي)،
    /// وإعادة الفتح حدث جديد لا يمحو إغلاقًا سابقًا.
    /// </summary>
    [Table("SiteNoteEvents")]
    public class SiteNoteEvent
    {
        /// <summary>معرّف GUID نصي — هوية الدمج الإلحاقي.</summary>
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int NoteId { get; set; }

        /// <summary>المشروع مكررًا للاستعلام السريع ولقطة تاريخية.</summary>
        [Required]
        public int ProjectId { get; set; }

        [Required]
        [MaxLength(50)]
        public string EventType { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? FromState { get; set; }

        [MaxLength(50)]
        public string? ToState { get; set; }

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// مفتاح مستخدم الجلسة كلقطة تاريخية لا رابط حي (منع
        /// اعتماد الذات يقارن بالمفتاح لا بالاسم — ثغرة سند 4).
        /// </summary>
        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }

        /// <summary>سبب/تعليق الانتقال — إلزامي حيث تشترطه الخدمة.</summary>
        [MaxLength(2000)]
        public string? Reason { get; set; }

        /// <summary>مرفق الدليل (صورة بعد/مستند) إن وُجد.</summary>
        public int? EvidenceAttachmentId { get; set; }

        /// <summary>بصمة SHA-256 لملف الدليل لحظة الحدث — استبداله لاحقًا يُكشف.</summary>
        [MaxLength(64)]
        public string? EvidenceHash { get; set; }

        [MaxLength(255)]
        public string? EvidenceFileName { get; set; }

        /// <summary>
        /// اعتماد ذات استثنائي لمكتب الشخص الواحد (قرار المستخدم
        /// «اعمل الصح والأفضل»): بسبب إلزامي، ويُطبع «استثنائي»
        /// في التقرير ويدخل التدقيق — لا تجاوز صامت أبدًا.
        /// </summary>
        public bool IsExceptionalApproval { get; set; } = false;

        [MaxLength(100)]
        public string? MachineName { get; set; }

        // العلاقات
        public virtual SiteNote Note { get; set; } = null!;
    }

    /// <summary>
    /// تقرير قائمة تسليم مولّد ومحفوظ داخل قاعدة البيانات
    /// (قرار المستخدم بترشيح سند): الصور تبقى ملفات محلية،
    /// والتقرير PDF مكتمل بصوره يُحفظ هنا فيسافر مع المزامنة
    /// لجهاز آخر. لقطة الظهور لحظة التوليد محفوظة نصًا حتى لا
    /// يغيّر تحويل بند لداخلي لاحقًا تاريخ تقرير طُبع قبله
    /// (ثغرة سند 5). إلحاقي: لا تعديل بعد التوليد.
    /// </summary>
    [Table("SnagReports")]
    public class SnagReport
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int ProjectId { get; set; }

        /// <summary>جمهور التقرير: عميل (ظاهرة له فقط) أو داخلي (الكل).</summary>
        [Required]
        [MaxLength(20)]
        public string Audience { get; set; } = "عميل";

        [MaxLength(50)]
        public string? RoundType { get; set; }

        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;

        public int? GeneratedByUserKey { get; set; }

        [MaxLength(100)]
        public string? GeneratedByUsername { get; set; }

        [Required]
        [MaxLength(255)]
        public string FileName { get; set; } = string.Empty;

        /// <summary>محتوى PDF المكتمل بصوره المصغرة.</summary>
        [Required]
        public byte[] PdfBytes { get; set; } = Array.Empty<byte>();

        [Required]
        [MaxLength(64)]
        public string PdfSha256 { get; set; } = string.Empty;

        /// <summary>
        /// لقطة JSON لحظة التوليد: كل بند دخل التقرير برقمه
        /// وعنوانه وحالته وظهوره للعميل واعتماده الاستثنائي —
        /// من كان ظاهرًا للعميل وقتها يبقى مثبتًا مهما تغير بعدها.
        /// </summary>
        [Required]
        public string SnapshotJson { get; set; } = "[]";

        public int ItemCount { get; set; }
        public int OpenCount { get; set; }
        public int BlockerOpenCount { get; set; }
        public int ClosedCount { get; set; }

        /// <summary>
        /// سبب تجاوز تحذير «مانع مفتوح» عند توليد تقرير تسليم
        /// بوجود مانع مفتوح — تجاوز موثق لا صامت، فارغ إن لم يوجد مانع.
        /// </summary>
        [MaxLength(1000)]
        public string? BlockerOverrideReason { get; set; }

        [MaxLength(100)]
        public string? MachineName { get; set; }
    }

    /// <summary>
    /// مسح توقيع العميل على قائمة التسليم المطبوعة (طباعة ومسح
    /// مرفق — قرار سند)، محفوظ داخل القاعدة فيسافر مع المزامنة
    /// كالتقرير نفسه. إلحاقي بمفتاح GUID.
    /// </summary>
    [Table("SnagReportSignatures")]
    public class SnagReportSignature
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        [MaxLength(36)]
        public string ReportId { get; set; } = string.Empty;

        [Required]
        public int ProjectId { get; set; }

        [Required]
        [MaxLength(255)]
        public string FileName { get; set; } = string.Empty;

        [Required]
        public byte[] FileBytes { get; set; } = Array.Empty<byte>();

        [Required]
        [MaxLength(64)]
        public string FileSha256 { get; set; } = string.Empty;

        public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;

        public int? UploadedByUserKey { get; set; }

        [MaxLength(100)]
        public string? UploadedByUsername { get; set; }

        [MaxLength(500)]
        public string? Note { get; set; }
    }
}
