using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// اعتماد تجاوز رصيد واحد (نقطة Claude 8): جدول مستقل
    /// إلحاقي فقط — لا تعديل ولا حذف (يفرضه الحارس المركزي
    /// في AppDbContext.07) — حتى يُسأل «من اعتمد تجاوزًا
    /// ومتى وبكم ولماذا» من جدول الاعتمادات نفسه لا من نص
    /// سبب داخل سجل التدقيق العام وحده (النص باقٍ كما هو
    /// في AuditEntry.Reason بمعاملة الحفظ نفسها).
    /// صف واحد لكل اعتماد وإن غطّى فحصين (فاتورة/مورد
    /// وخزينة معًا كما تحكم OverrunPolicyService): تفاصيل
    /// كل فحص بأرقامه الأربعة في ChecksSummary، وأكبر
    /// تجاوز ومبلغ الحركة عمودان رقميان للفرز والتقارير.
    /// يُضاف الصف إلى سياق الحركة نفسه قبل حفظها فيدخل
    /// معاملتها: فشل الحفظ يلغي الاعتماد، فلا اعتماد
    /// يتيم لحركة لم تُحفظ ولا تجاوز محفوظ بلا اعتماد.
    /// RelatedEntityId رقمي بلا مفتاح أجنبي (كنموذج روابط
    /// المرايا): يُملأ حين يكون معرّف الحركة معروفًا قبل
    /// الحفظ (تعديل دفعة قائمة) ويبقى فارغًا لحركة جديدة
    /// يولد معرّفها داخل الحفظ نفسه — الربط عندئذ
    /// بالحركة والوقت والمعتمد وملخص الأرقام.
    /// </summary>
    public class BalanceOverrunApproval
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>وصف الحركة كما عُرض للمعتمد (دفعة المورد/السحب المباشر/التحويل المباشر).</summary>
        [Required]
        [MaxLength(100)]
        public string MovementLabel { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? RelatedEntityType { get; set; }

        public int? RelatedEntityId { get; set; }

        [Required]
        [MaxLength(200)]
        public string ApproverUsername { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? ApproverRole { get; set; }

        /// <summary>تصنيف السبب من قائمة OverrunPolicyService.ReasonCategories.</summary>
        [Required]
        [MaxLength(100)]
        public string ReasonCategory { get; set; } = string.Empty;

        [Required]
        [MaxLength(1000)]
        public string ReasonText { get; set; } = string.Empty;

        /// <summary>أرقام كل فحص متجاوز (قبل/مبلغ/تجاوز/ناتج/حد صلب) كما رآها المعتمد.</summary>
        [Required]
        [MaxLength(2000)]
        public string ChecksSummary { get; set; } = string.Empty;

        /// <summary>أكبر مقدار تجاوز بين فحوص الاعتماد.</summary>
        public decimal MaxOverrunAmount { get; set; }

        /// <summary>مبلغ الحركة نفسها.</summary>
        public decimal MovementAmount { get; set; }

        [Required]
        [MaxLength(64)]
        public string CorrelationId { get; set; }
            = Guid.NewGuid().ToString();

        [MaxLength(64)]
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}
