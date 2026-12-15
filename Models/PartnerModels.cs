using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Models
{
    // ===== الشركاء وتوزيع الأرباح (v02.16.00) =====
    // دفتر الشركاء: شركاء بأسهم سارية بتاريخها، عضويات مشروع
    // بنسب، توزيعات أرباح مقفلة (مشروع/فترة)، وحساب جارٍ لكل
    // شريك قيوده موقّعة (موجب = دائن للشريك، سالب = مدين عليه).
    // التوزيع على التحصيل الفعلي فقط؛ المستحق غير المحصّل يُعرض
    // منفصلًا ولا يدخل الربح الموزّع. جداول الشركاء مستبعدة من
    // مسار الذكاء الاصطناعي (AiSensitiveDataGuard).

    /// <summary>نوع الشريك: شغّال (له مقابل عمل شهري) أو صامت.</summary>
    public enum PartnerKind
    {
        Working = 0,
        Silent = 1
    }

    /// <summary>نطاق توزيع الأرباح: مشروع بعينه أو فترة عامة للمكتب.</summary>
    public enum PartnerDistributionScope
    {
        Project = 0,
        Period = 1
    }

    /// <summary>
    /// نوع قيد الحساب الجاري للشريك. مبلغ القيد موقّع دائمًا:
    /// موجب دائن للشريك (له)، سالب مدين عليه.
    /// </summary>
    public enum PartnerCurrentEntryKind
    {
        ProfitShare = 0,        // نصيب ربح (+) من توزيع مقفل
        LossShare = 1,          // نصيب خسارة (−) من توزيع مقفل
        Withdrawal = 2,         // مسحوبات (−) بحركة خزينة مرتبطة
        WorkCompensation = 3,   // مقابل عمل الشريك الشغّال (+)
        CapitalContribution = 4,// مساهمة رأس مال (+)
        Adjustment = 5          // تسوية بإشارتها كما تُدخل
    }

    /// <summary>أساس توزيع الخسارة: بالأسهم/النسب أو برأس المال.</summary>
    public enum PartnerLossBasis
    {
        Shares = 0,
        Capital = 1
    }

    /// <summary>شريك في المكتب. الأسهم ليست هنا — في PartnerSharePeriod بتاريخ سريانها.</summary>
    [Table("Partners")]
    public class Partner
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public PartnerKind Kind { get; set; } = PartnerKind.Silent;

        /// <summary>
        /// مقابل العمل الشهري للشريك الشغّال (صفر للصامت عادةً).
        /// قيمة حالية واحدة بلا تاريخ سريان — لا جدول تاريخ لها
        /// (إضافته ترحيل قاعدة بيانات ومزامنة مؤجل بقرار صريح،
        /// خلافًا للأسهم المؤرخة في PartnerSharePeriod): تعديلها
        /// يسري على أي معاينة لاحقة ولو عن فترة ماضية لم تُقفل،
        /// ولا يمس توزيعًا مقفلًا. المعاينة والواجهة تحذّران بذلك.
        /// </summary>
        public decimal WorkCompensationMonthly { get; set; }

        /// <summary>
        /// رأس المال المساهم به — أساس توزيع الخسارة عند اختيار
        /// Capital. قيمة حالية واحدة بلا تاريخ سريان كذلك (انظر
        /// WorkCompensationMonthly): تعديلها يغيّر معاينة خسارة
        /// فترة لم تُقفل ولو ماضية، ولا يمس توزيعًا مقفلًا.
        /// </summary>
        public decimal CapitalAmount { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(1000)]
        public string? Notes { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// أسهم شريك سارية من EffectiveFrom إلى EffectiveTo (غير شامل
    /// لليوم الأخير: الفترة السارية هي التي تحقق From ≤ التاريخ
    /// &lt; To، وTo = null تعني سارية حتى الآن). تغيير الأسهم يغلق
    /// الفترة السارية ويفتح جديدة — لا يمس توزيعات مقفلة سابقة.
    /// </summary>
    [Table("PartnerSharePeriods")]
    public class PartnerSharePeriod
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int PartnerId { get; set; }
        [ForeignKey("PartnerId")]
        public virtual Partner? Partner { get; set; }

        /// <summary>عدد الأسهم (ليس نسبة — النسبة تُشتق من مجموع أسهم الشركاء).</summary>
        [Required]
        public decimal Shares { get; set; }

        [Required]
        public DateTime EffectiveFrom { get; set; }

        /// <summary>نهاية السريان (غير شاملة) — null = سارية.</summary>
        public DateTime? EffectiveTo { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// عضوية شريك في مشروع موقع بنسبة مئوية من ربح المشروع
    /// (SharePercent نقاط مئوية: 40 = 40%). الدخول/الخروج يقصّان
    /// الفترة: ربح ما قبل JoinedAt أو بعد LeftAt لا يخص الشريك.
    /// LeftAt شامل لليوم الأخير.
    /// </summary>
    [Table("PartnerProjectMemberships")]
    public class PartnerProjectMembership
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int PartnerId { get; set; }
        [ForeignKey("PartnerId")]
        public virtual Partner? Partner { get; set; }

        [Required]
        public int SiteProjectId { get; set; }
        [ForeignKey("SiteProjectId")]
        public virtual SiteProject? SiteProject { get; set; }

        /// <summary>نسبة الشريك من ربح المشروع — نقاط مئوية (40 = 40%).</summary>
        [Required]
        public decimal SharePercent { get; set; }

        [Required]
        public DateTime JoinedAt { get; set; }

        /// <summary>يوم الخروج (شامل) — null = عضو حتى الآن.</summary>
        public DateTime? LeftAt { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// توزيع أرباح مثبّت ومقفل (IsLocked) عن مشروع أو فترة.
    /// أرقامه لقطة لحظة التثبيت بتعريف الربح المعلن في
    /// DefinitionNote — لا تُعاد حساباته بعد ذلك أبدًا، وأي تصحيح
    /// بتسوية في الحساب الجاري لا بتعديل التوزيع.
    /// </summary>
    [Table("PartnerDistributions")]
    public class PartnerDistribution
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public PartnerDistributionScope Scope { get; set; }

        /// <summary>المشروع عند Scope=Project، وnull عند Scope=Period.</summary>
        public int? SiteProjectId { get; set; }
        [ForeignKey("SiteProjectId")]
        public virtual SiteProject? SiteProject { get; set; }

        [Required]
        public DateTime PeriodFrom { get; set; }

        [Required]
        public DateTime PeriodTo { get; set; }

        [Required]
        public DateTime DistributionDate { get; set; }

        /// <summary>الإيراد المحصّل فعليًا داخل الفترة بتعريف DefinitionNote.</summary>
        public decimal CollectedRevenue { get; set; }

        /// <summary>التكاليف المباشرة (وفي توزيع الفترة: شاملة مقابل عمل الشركاء الشغّالين).</summary>
        public decimal DirectCosts { get; set; }

        /// <summary>نسبة المصروفات العامة — نقاط مئوية من الإيراد المحصّل.</summary>
        public decimal OverheadPercent { get; set; }

        public decimal OverheadAmount { get; set; }

        /// <summary>صافي الربح الموزّع (سالب = خسارة موزعة بأساسها المعلن).</summary>
        public decimal NetProfit { get; set; }

        /// <summary>مستحق غير محصّل معروض منفصلًا — لا يدخل الربح الموزّع.</summary>
        public decimal UndistributedReceivable { get; set; }

        /// <summary>تعريف الربح المطبق فعليًا في هذا التوزيع بنص صريح.</summary>
        [MaxLength(2000)]
        public string? DefinitionNote { get; set; }

        [MaxLength(200)]
        public string? CreatedBy { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>مقفل: يمنع توزيعًا آخر متداخلًا لنفس المشروع/الفترة.</summary>
        public bool IsLocked { get; set; } = true;

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>سطر نصيب شريك داخل توزيع مقفل. Amount موقّع (سالب عند الخسارة).</summary>
    [Table("PartnerDistributionLines")]
    public class PartnerDistributionLine
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int DistributionId { get; set; }
        [ForeignKey("DistributionId")]
        public virtual PartnerDistribution? Distribution { get; set; }

        [Required]
        public int PartnerId { get; set; }
        [ForeignKey("PartnerId")]
        public virtual Partner? Partner { get; set; }

        /// <summary>النسبة الفعلية من صافي الربح — نقاط مئوية.</summary>
        public decimal SharePercent { get; set; }

        /// <summary>النصيب موقّعًا: موجب ربح، سالب خسارة.</summary>
        public decimal Amount { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// قيد في الحساب الجاري لشريك — دفتر الجاري الوحيد؛ رصيد
    /// الشريك = مجموع Amount الموقّعة (موجب دائن له، سالب مدين
    /// عليه). أسطر التوزيع لا تُضاف فوق القيود حتى لا يُحسب
    /// النصيب مرتين: تثبيت التوزيع يقيّد النصيب هنا مرة واحدة.
    /// </summary>
    [Table("PartnerCurrentEntries")]
    public class PartnerCurrentEntry
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int PartnerId { get; set; }
        [ForeignKey("PartnerId")]
        public virtual Partner? Partner { get; set; }

        [Required]
        public PartnerCurrentEntryKind Kind { get; set; }

        /// <summary>موقّع: موجب دائن للشريك، سالب مدين عليه (مسحوبات/خسارة).</summary>
        [Required]
        public decimal Amount { get; set; }

        [Required]
        public DateTime EntryDate { get; set; }

        /// <summary>التوزيع مصدر القيد إن كان نصيب ربح/خسارة/مقابل عمل.</summary>
        public int? DistributionId { get; set; }
        [ForeignKey("DistributionId")]
        public virtual PartnerDistribution? Distribution { get; set; }

        /// <summary>حركة الخزينة الحقيقية إن كان القيد مسحوبات.</summary>
        public int? TreasuryTransactionId { get; set; }
        [ForeignKey("TreasuryTransactionId")]
        public virtual TreasuryTransaction? TreasuryTransaction { get; set; }

        [MaxLength(500)]
        public string? Description { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}
