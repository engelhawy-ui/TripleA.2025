using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// أنواع مستندات الانتهاء في النطاق الأول (بند 11 بمراجعة
    /// سند القبلية): ما لا مصدر له اليوم فقط — رخص المكتب
    /// وبطاقته الضريبية وسجله التجاري وقيد النقابة والسجل
    /// الهندسي وبطاقات الموظفين. المصادر القائمة (رخصة صادرة/
    /// عقود) لا تُرحَّل هنا وتُعرض قراءة فقط من مصادرها.
    /// </summary>
    public static class DocumentExpiryKinds
    {
        public const string OfficeLicense = "رخصة مكتب";
        public const string TaxCard = "بطاقة ضريبية";
        public const string CommercialRegistry = "سجل تجاري";
        public const string SyndicateRegistration = "قيد نقابة";
        public const string EngineeringRegistry = "سجل هندسي";
        public const string EmployeeIdCard = "بطاقة موظف";
        public const string Other = "مستند آخر";

        public static readonly string[] All =
        {
            OfficeLicense, TaxCard, CommercialRegistry,
            SyndicateRegistration, EngineeringRegistry,
            EmployeeIdCard, Other
        };

        /// <summary>مستند موظف: عنوانه ورقمه بصلاحية مرفقات الموظفين (قرار 6).</summary>
        public static bool IsEmployeeDocument(string? kind) =>
            kind == EmployeeIdCard;

        /// <summary>أنواع إجراءاتها بطيئة: مدة تنبيهها الافتراضية أطول.</summary>
        public static bool IsSlowProcedure(string? kind) =>
            kind is OfficeLicense or TaxCard or CommercialRegistry
                or SyndicateRegistration or EngineeringRegistry;
    }

    /// <summary>حالة السجل المخزّنة؛ «قرب ينتهي/منتهي» مشتقة من التاريخ لا مخزّنة.</summary>
    public static class DocumentExpiryStates
    {
        public const string Active = "ساري";
        public const string Renewed = "جُدّد";
        public const string Closed = "مغلق";
        public static readonly string[] All = { Active, Renewed, Closed };
    }

    public static class DocumentExpiryEventTypes
    {
        public const string Created = "Created";
        public const string Edited = "Edited";
        public const string Renewed = "Renewed";
        public const string Closed = "Closed";
        public const string Snoozed = "Snoozed";
        public const string SnoozeCleared = "SnoozeCleared";

        public static string DisplayName(string? type) => type switch
        {
            Created => "إنشاء السجل",
            Edited => "تعديل البيانات",
            Renewed => "تجديد",
            Closed => "إغلاق",
            Snoozed => "تأجيل التنبيه",
            SnoozeCleared => "إلغاء التأجيل",
            _ => type ?? string.Empty
        };
    }

    /// <summary>
    /// سجل مستند له انتهاء (بند 11): عنوان ونوع وصاحب وانتهاء
    /// ومدة تنبيه قابلة للضبط لكل سجل ومسؤول متابعة. لا تاريخ
    /// مخترع: بلا انتهاء = «بلا تاريخ — يحتاج استكمال» ولا
    /// تنبيه. التجديد سجل جديد يشير لسابقه والقديم «جُدّد»
    /// فيبقى التاريخ؛ الإغلاق بسبب صريح؛ لا حذف. رقم المستند
    /// حساس: لا يخرج لتنبيه ولا ملخص واتساب ولا إشعار سطح مكتب.
    /// </summary>
    [Table("DocumentExpiries")]
    public class DocumentExpiry
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Kind { get; set; } = DocumentExpiryKinds.Other;

        /// <summary>اسم صاحب المستند كما يُعرض (مكتب/مهندس/موظف) — لقطة عرض.</summary>
        [MaxLength(200)]
        public string? OwnerLabel { get; set; }

        /// <summary>بطاقة موظف: رابط صريح للموظف (صلاحيته مرفقات الموظفين).</summary>
        public int? EmployeeId { get; set; }

        /// <summary>قيد نقابة/سجل هندسي لمهندس مسجل اختياريًا.</summary>
        public int? EngineerId { get; set; }

        /// <summary>رقم المستند اختياري وحساس — لا يظهر في التنبيهات.</summary>
        [MaxLength(100)]
        public string? DocumentNumber { get; set; }

        public DateTime? IssueDate { get; set; }

        /// <summary>الانتهاء كما سجّله المستخدم؛ فارغ = بلا تاريخ ولا تنبيه.</summary>
        public DateTime? ExpiryDate { get; set; }

        /// <summary>مدة التنبيه قبل الانتهاء بالأيام لهذا السجل.</summary>
        public int AlertLeadDays { get; set; } = 30;

        [MaxLength(100)]
        public string? ResponsibleUsername { get; set; }

        [Required]
        [MaxLength(20)]
        public string State { get; set; } = DocumentExpiryStates.Active;

        [MaxLength(500)]
        public string? ClosedReason { get; set; }

        /// <summary>السجل السابق الذي جُدّد هذا منه (سلسلة التجديد).</summary>
        public int? RenewedFromId { get; set; }

        // تأجيل التنبيه: بتاريخ صريح وسبب وسقف (قرار 5)
        public DateTime? SnoozedUntil { get; set; }

        [MaxLength(500)]
        public string? SnoozeReason { get; set; }

        [MaxLength(100)]
        public string? SnoozedByUsername { get; set; }

        /// <summary>مجموع أيام التأجيل المستهلكة في دورة الانتهاء الحالية.</summary>
        public int SnoozedTotalDays { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        [MaxLength(100)]
        public string? LastModifiedByUsername { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual Employee? Employee { get; set; }
        public virtual Engineer? Engineer { get; set; }
        public virtual DocumentExpiry? RenewedFrom { get; set; }
    }

    /// <summary>
    /// حدث سجل مستند إلحاقي بمفتاح GUID يُدمج اتحادًا كأحداث
    /// بنود 7 و10: إنشاء/تعديل/تجديد/إغلاق/تأجيل بسببها
    /// وفاعلها — لا تعديل ولا حذف بعد التسجيل.
    /// </summary>
    [Table("DocumentExpiryEvents")]
    public class DocumentExpiryEvent
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int DocumentExpiryId { get; set; }

        [Required]
        [MaxLength(50)]
        public string EventType { get; set; } = string.Empty;

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }

        [MaxLength(2000)]
        public string? Reason { get; set; }

        /// <summary>لقطة انتهاء قبل/بعد الحدث (تجديد/تعديل) كنص تاريخ.</summary>
        [MaxLength(100)]
        public string? Detail { get; set; }

        public virtual DocumentExpiry DocumentExpiry { get; set; } = null!;
    }
}
