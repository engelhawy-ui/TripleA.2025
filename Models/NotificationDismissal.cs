using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// أثر حذف إشعار مبلغ تلقائي (عميل/مورد/خزينة): الحذف
    /// يخفي نفس السبب بنفس المبلغ عن الفحص الدوري، فلا يعود
    /// الإشعار كل 15 دقيقة، ويظهر من جديد فقط إذا تغيّر
    /// المبلغ المعروض أو زال السبب ثم عاد. جدول مستقل صغير
    /// حتى ينتقل قرار الحذف مع مزامنة قاعدة البيانات ودمجها،
    /// بدل إبقاء صف إشعار مخفي يظهر في القوائم والتصدير.
    /// </summary>
    public class NotificationDismissal
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public NotificationType Type { get; set; }

        public int? RelatedEntityId { get; set; }

        [MaxLength(100)]
        public string? RelatedEntityType { get; set; }

        /// <summary>المبلغ كما كان معروضًا وقت الحذف (خانتان عشريتان).</summary>
        [Required]
        public decimal Amount { get; set; }

        [Required]
        public DateTime DismissedAt { get; set; } = DateTime.Now;
    }
}
