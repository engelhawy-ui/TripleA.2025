using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteProjectStages")]
    public class SiteProjectStage
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ProjectId { get; set; }

        [Required]
        [MaxLength(200)]
        public string StageName { get; set; } = string.Empty;

        /// <summary>كود المرحلة الاختياري (من استيراد الجدول الزمني) — مفتاح المطابقة الأول عند إعادة الاستيراد حتى لا تتكرر المرحلة لو تغيّر اسمها.</summary>
        [MaxLength(50)]
        public string? StageCode { get; set; }

        /// <summary>أكواد/أسماء المراحل السابقة كما وردت في ملف الجدول الزمني (مفصولة بفاصلة) — توثيق للعلاقة، لا يُستخدم في حساب التواريخ.</summary>
        [MaxLength(500)]
        public string? PredecessorCodes { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        public int SortOrder { get; set; } = 0;

        public int? ParentStageId { get; set; }

        // التواريخ المخططة
        public DateTime? PlannedStartDate { get; set; }

        public DateTime? PlannedEndDate { get; set; }

        public int? PlannedDurationDays { get; set; }

        // التواريخ الفعلية
        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        // الحالة والإنجاز
        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "لم تبدأ"; // لم تبدأ, قيد التنفيذ, متوقفة, مكتملة

        public decimal ProgressPercentage { get; set; } = 0m;

        public decimal Weight { get; set; } = 0m;

        // أتعاب الإشراف (v1.3.00)
        /// <summary>هل المرحلة داخل نطاق عقد الإشراف؟ مرحلة خارج النطاق لا تستحق أتعابًا ولا تدخل في توزيع المبلغ الثابت.</summary>
        public bool IsInContractScope { get; set; } = true;

        /// <summary>نصيب أتعاب يدوي لمرحلة في عقد مبلغ ثابت — عند وجوده يُستخدم بدل التوزيع بالوزن لهذه المرحلة.</summary>
        public decimal? FixedFeeShareOverride { get; set; }

        // الميزانية التقديرية (بند 3)
        /// <summary>
        /// الميزانية التقديرية لتكلفة المرحلة — اختيارية وقابلة
        /// للتعديل في أي وقت. الفارغ = لا ميزانية محددة (لا مقارنة
        /// ولا تنبيه)، ولا تُخترع قيمة للمراحل القائمة عند الهجرة.
        /// تُقارن بالفعلي من مصروفات المشروع المرتبطة بالمرحلة
        /// (وفروعها للمرحلة الأم) في StageBudgetLogic.
        /// </summary>
        public decimal? EstimatedBudget { get; set; }

        // المسؤولين
        public int? ResponsibleEngineerId { get; set; }

        [MaxLength(200)]
        public string? Contractor { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public DateTime? LastUpdatedAt { get; set; }

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? ParentStage { get; set; }
        public virtual ICollection<SiteProjectStage> SubStages { get; set; } = new List<SiteProjectStage>();
        public virtual Engineer? ResponsibleEngineer { get; set; }
        public virtual ICollection<SiteStagePause> Pauses { get; set; } = new List<SiteStagePause>();
        public virtual ICollection<SiteAttachment> Attachments { get; set; } = new List<SiteAttachment>();
    }
}
