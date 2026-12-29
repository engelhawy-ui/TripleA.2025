using System.ComponentModel.DataAnnotations;
using SimpleAccountingAppNew.Services.AccountingPeriod;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// فترة محاسبية شهرية فعلية (نقطة Claude 1): جدول منفصل
    /// عن Plan4GlPeriods الظلي عمدًا — قفل الفعلي قرار تشغيلي
    /// وقفل الظلي قرار تجريبي، ولا يُوحَّدان إلا عند تفعيل GL
    /// رسميًا (نقطة 3). غياب صف فترة = مفتوحة، فلا بذر رجعي
    /// يجمّد تاريخ المكتب عند الترقية؛ أول قفل قرار صريح.
    /// التاريخ التجاري كما هو مخزن (ساعة حائط محلية) بلا تحويل
    /// UTC حتى لا تنزاح حركات أول/آخر الشهر.
    /// </summary>
    public class AccountingPeriod
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int Year { get; set; }

        [Required]
        public int Month { get; set; }

        [Required]
        public AccountingPeriodState Status { get; set; }
            = AccountingPeriodState.Open;

        /// <summary>عدّاد نسخة يزيد مع كل انتقال (لا توكن تزامن — نقطة 4).</summary>
        public long RowVersion { get; set; }

        public DateTime? ClosedAtUtc { get; set; }

        [MaxLength(200)]
        public string? ClosedByUsername { get; set; }

        public int ReopenCount { get; set; }

        [MaxLength(1000)]
        public string? LastReopenReason { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(64)]
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// حدث انتقال حالة فترة — إلحاقي فقط: لا تعديل ولا حذف
    /// (يفرضه حارس AppDbContext)، والتصحيح انتقال جديد.
    /// إعادة الفتح تعود بالفترة إلى إقفال مبدئي لا مفتوحة
    /// كاملة (الأأمن ماليًا: قيود تسوية معتمدة فقط حتى يعاد
    /// القفل أو يُفتح مبدئيًا بقرار صريح من الخدمة).
    /// </summary>
    public class AccountingPeriodEvent
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public int PeriodId { get; set; }

        [Required]
        public AccountingPeriodState FromStatus { get; set; }

        [Required]
        public AccountingPeriodState ToStatus { get; set; }

        [MaxLength(1000)]
        public string? Reason { get; set; }

        [Required]
        [MaxLength(200)]
        public string RequestedBy { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? ApprovedBy { get; set; }

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        [Required]
        [MaxLength(64)]
        public string CorrelationId { get; set; }
            = Guid.NewGuid().ToString();
    }

}
