using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>
    /// خطة 4 — مهام 54/55/56 (أشخاص وملكية مؤرخة، صناديق
    /// بحسابات وافتتاحي بمحضر، خطط رسوم بمكونات وإصدارات):
    /// كيانات EF إضافية فقط، بلا خصائص تنقّل (نمط مهمتي
    /// 57/58) فلا مفاتيح خارجية تنقّلية في اللقطة، والربط
    /// المنطقي بالمعرّفات تفرضه الخدمة عند الكتابة وقيود
    /// الفحص عند القاعدة.
    ///
    /// ثوابت المهام الثلاث:
    /// - 54: الملكية سجل مؤرخ (من/إلى) بسند موثق إلزامي،
    ///   والنقل إغلاق صف وفتح صف في حفظ واحد — لا تعديل
    ///   اسم مالك فوق الماضي. OwnerName على الوحدة مرآة
    ///   عرض للمالك الحالي فقط.
    /// - 55: افتتاحي الصندوق بمحضر (مرجع وتاريخ ومن سجّل)
    ///   في صفوف لا تُعدَّل، وربط الصندوق بحساباته البنكية/
    ///   النقدية مؤرخًا بحساب أساسي واحد مفتوح، والتحويل
    ///   بين الصناديق حركة داخلية لا إيراد أبدًا (تصنيفه
    ///   في الخدمة وملخص الدخل يستبعده صراحة).
    /// - 56: خطة الرسوم هوية ثابتة وإصداراتها مؤرخة
    ///   بمكوناتها، ولا إصدار معتمد بلا سند قرار (قرار
    ///   محفوظ أو مرجع قرار مكتوب)، وتصحيح مطالبة صادرة
    ///   بإشعار تصحيح مرقّم يحفظ الأصلي والمصحَّح — لا
    ///   تعديل صامت لمبلغ مطالبة.
    /// الفلوس decimal(18,2)، ونسبة الملكية decimal(9,4).
    /// </summary>

    /// <summary>دور الشخص في الوحدة (مهمة 54).</summary>
    public enum Plan4OwnersOwnershipRole
    {
        Owner = 0,
        CoOwner = 1,
        Tenant = 2,
        Usufructuary = 3,
        Representative = 4
    }

    /// <summary>دورية خطة الرسوم (مهمة 56).</summary>
    public enum Plan4OwnersFeePlanFrequency
    {
        Monthly = 0,
        Quarterly = 1,
        SemiAnnual = 2,
        Annual = 3
    }

    /// <summary>أساس توزيع خطة الرسوم على الوحدات.</summary>
    public enum Plan4OwnersFeePlanBasis
    {
        AreaCoefficient = 0,
        FixedPerUnit = 1
    }

    /// <summary>حالة إصدار خطة الرسوم.</summary>
    public enum Plan4OwnersFeePlanVersionStatus
    {
        Draft = 0,
        Approved = 1,
        Superseded = 2
    }

    /// <summary>حالة إشعار تصحيح الرسوم.</summary>
    public enum Plan4OwnersFeeCorrectionNoticeStatus
    {
        Issued = 0,
        Applied = 1,
        Cancelled = 2
    }

    // ===================== 54: أشخاص وملكية مؤرخة =====================

    /// <summary>
    /// شخص مرتبط باتحاد (مالك/شريك/مستأجر/منتفع/وكيل):
    /// سجل أسماء ووسائل تواصل، وعلاقته بالوحدات في صفوف
    /// الملكية المؤرخة وحدها. مرجع الهوية اختياري نصي كما
    /// يقدمه المكتب — لا رقم مخترع ولا تحقق خارجي مدّعى.
    /// </summary>
    [Table("Plan4OwnersPeople")]
    public class Plan4OwnersPerson : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(200)]
        public string FullName { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Phone { get; set; }

        [MaxLength(200)]
        public string? Email { get; set; }

        [MaxLength(100)]
        public string? IdentityReference { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// علاقة شخص بوحدة مؤرخة بسند موثق: من تاريخ إلى تاريخ
    /// (مفتوحة إن غاب الإلى)، ونسبة ملكية إلزامية للمالك
    /// والشريك. النقل يغلق الصف القائم قبل يوم النقل
    /// ويفتح صفًا جديدًا بسند النقل — الصفوف المغلقة تاريخ
    /// لا يُمس.
    /// </summary>
    [Table("Plan4OwnersUnitOwnerships")]
    public class Plan4OwnersUnitOwnership : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long UnitId { get; set; }

        public long PersonId { get; set; }

        public Plan4OwnersOwnershipRole Role { get; set; }

        [Precision(9, 4)]
        public decimal? SharePercent { get; set; }

        public DateOnly FromDate { get; set; }

        public DateOnly? ToDate { get; set; }

        /// <summary>نوع السند (عقد/محضر جمعية/حكم/توكيل...).</summary>
        [Required]
        [MaxLength(100)]
        public string DocumentType { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string DocumentReference { get; set; } =
            string.Empty;

        public DateOnly? DocumentDate { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    // ===================== 55: صناديق بحسابات ومحضر =====================

    /// <summary>
    /// رصيد افتتاحي لصندوق بسند محضر: مرجع المحضر وتاريخه
    /// ومن سجّله. صفوف لا تُعدَّل؛ تصحيح الافتتاحي صف جديد
    /// يشير لما يستبدله (SupersedesRecordId) فيبقى الأصل
    /// ظاهرًا. أحدث صف هو السند القائم، ومطابقته لافتتاحي
    /// الصندوق تُعلن ولا تُفرض صامتًا على طبقة التصنيف.
    /// </summary>
    [Table("Plan4OwnersFundOpeningRecords")]
    public class Plan4OwnersFundOpeningRecord : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly OpeningDate { get; set; }

        [Required]
        [MaxLength(200)]
        public string MinutesReference { get; set; } =
            string.Empty;

        public DateOnly MinutesDate { get; set; }

        [Required]
        [MaxLength(200)]
        public string RecordedBy { get; set; } = string.Empty;

        public long? SupersedesRecordId { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// ربط صندوق بحساب بنكي/نقدي مؤرخ: حساب أساسي واحد
    /// مفتوح لكل صندوق (قيد فريد مفلتر)، وروابط إضافية
    /// مساندة. إغلاق الرابط بتاريخ إلى لا حذف.
    /// </summary>
    [Table("Plan4OwnersFundAccountLinks")]
    public class Plan4OwnersFundAccountLink : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        public long BankAccountId { get; set; }

        public bool IsPrimary { get; set; }

        public DateOnly FromDate { get; set; }

        public DateOnly? ToDate { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }
    }

    // ===================== 56: خطط رسوم وإصدارات وتصحيح =====================

    /// <summary>
    /// هوية خطة رسوم (صيانة شهرية/احتياطي...): صندوقها
    /// ودوريتها وأساس توزيعها. المبالغ في إصداراتها
    /// المؤرخة ومكونات كل إصدار، لا مبلغ على الهوية نفسها
    /// ينحرف عن إصداره.
    /// </summary>
    [Table("Plan4OwnersFeePlans")]
    public class Plan4OwnersFeePlan : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        public Plan4OwnersFundKind FundKind { get; set; }

        public Plan4OwnersFeePlanFrequency Frequency { get; set; }

        public Plan4OwnersFeePlanBasis Basis { get; set; }

        public bool IsActive { get; set; } = true;

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// إصدار خطة رسوم مؤرخ بسند قرار: رقم إصدار متسلسل
    /// داخل الخطة، سريان من/إلى، ولا اعتماد بلا قرار
    /// محفوظ (ResolutionId) أو مرجع قرار مكتوب ومن اعتمد
    /// ومتى. إصدار جديد يُلغي سريان سابقه (Superseded)
    /// ولا يعدّل مكوناته.
    /// </summary>
    [Table("Plan4OwnersFeePlanVersions")]
    public class Plan4OwnersFeePlanVersion : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long FeePlanId { get; set; }

        public int VersionNumber { get; set; }

        public DateOnly EffectiveFrom { get; set; }

        public DateOnly? EffectiveTo { get; set; }

        public Plan4OwnersFeePlanVersionStatus Status { get; set; }

        /// <summary>قرار جمعية محفوظ في حوكمة Plan4 إن وُجد.</summary>
        public long? ResolutionId { get; set; }

        /// <summary>مرجع قرار مكتوب (محضر/رقم قرار) بديلًا أو تأكيدًا.</summary>
        [MaxLength(200)]
        public string? ResolutionReference { get; set; }

        [MaxLength(200)]
        public string? ApprovedBy { get; set; }

        public DateOnly? ApprovedOn { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// مكوّن رسوم داخل إصدار (نظافة/أسانسير/حراسة/احتياطي):
    /// مبلغه لكل فترة وصندوقه — قد يختلف عن صندوق الخطة
    /// (مكوّن احتياطي داخل خطة تشغيل مثلًا). إجمالي الإصدار
    /// مشتق من مجموع مكوناته، لا عمود مخزن يتناقض معها.
    /// </summary>
    [Table("Plan4OwnersFeePlanComponents")]
    public class Plan4OwnersFeePlanComponent : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long FeePlanVersionId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal AmountPerPeriod { get; set; }

        public int SortOrder { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// إشعار تصحيح رسوم مرقّم: يصحّح مطالبة صادرة بسبب
    /// مكتوب حافظًا مبلغها الأصلي والمصحَّح، وتطبيقه صريح:
    /// زيادة تولّد مطالبة تكميلية برقم الإشعار، ونقص يخفض
    /// المطالبة بقدر غير المسدد منها والإشعار سند التخفيض.
    /// إلغاء الإشعار بسبب، والصف يبقى ظاهرًا.
    /// </summary>
    [Table("Plan4OwnersFeeCorrectionNotices")]
    public class Plan4OwnersFeeCorrectionNotice : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(64)]
        public string NoticeNumber { get; set; } = string.Empty;

        public DateOnly NoticeDate { get; set; }

        public long? FeePlanVersionId { get; set; }

        /// <summary>صف المطالبة المصحَّحة (لا ClaimId النصي).</summary>
        public long ClaimRowId { get; set; }

        public long UnitId { get; set; }

        [Required]
        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        [Precision(18, 2)]
        public decimal OriginalAmount { get; set; }

        [Precision(18, 2)]
        public decimal CorrectedAmount { get; set; }

        public Plan4OwnersFeeCorrectionNoticeStatus Status { get; set; }

        [Required]
        [MaxLength(200)]
        public string IssuedBy { get; set; } = string.Empty;

        /// <summary>المطالبة التكميلية عند تطبيق زيادة.</summary>
        public long? AppliedClaimRowId { get; set; }

        [MaxLength(500)]
        public string? CancelReason { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        /// <summary>فرق التصحيح — مشتق، لا عمود.</summary>
        [NotMapped]
        public decimal Delta => CorrectedAmount - OriginalAmount;
    }

    /// <summary>
    /// تهيئة كيانات مهام 54/55/56 وحدها: فهارس (فريدة
    /// ومفلترة) وقيود فحص، بلا مفاتيح خارجية تنقّلية.
    /// يستدعيها AppDbContext بعد تهيئتي الاتحاد القائمتين.
    /// </summary>
    public static class
        Plan4OwnersPeopleFundsFeePlansModelConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            if (modelBuilder == null)
                throw new ArgumentNullException(
                    nameof(modelBuilder));

            modelBuilder.Entity<Plan4OwnersPerson>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.FullName })
                    .HasDatabaseName(
                        "IX_Plan4OwnersPeople_Association_Name");
                e.HasIndex(x => new { x.AssociationId, x.IsActive })
                    .HasDatabaseName(
                        "IX_Plan4OwnersPeople_Association_Active");
            });

            modelBuilder.Entity<Plan4OwnersUnitOwnership>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.UnitId, x.FromDate })
                    .HasDatabaseName(
                        "IX_Plan4OwnersUnitOwnerships_Unit_From");
                e.HasIndex(x => new { x.PersonId, x.FromDate })
                    .HasDatabaseName(
                        "IX_Plan4OwnersUnitOwnerships_Person_From");
                e.HasIndex(x => new { x.UnitId, x.Role })
                    .HasFilter("\"ToDate\" IS NULL")
                    .HasDatabaseName(
                        "IX_Plan4OwnersUnitOwnerships_Unit_Role_Open");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersUnitOwnerships_Dates",
                    "\"ToDate\" IS NULL OR \"ToDate\" >= \"FromDate\"");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersUnitOwnerships_Share",
                    "(\"Role\" NOT IN (0, 1) OR \"SharePercent\" IS NOT NULL) " +
                    "AND (\"SharePercent\" IS NULL OR " +
                    "(CAST(\"SharePercent\" AS NUMERIC) > 0 AND CAST(\"SharePercent\" AS NUMERIC) <= 100))");
            });

            modelBuilder.Entity<Plan4OwnersFundOpeningRecord>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                        { x.AssociationId, x.FundKind, x.OpeningDate })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFundOpeningRecords_Fund_Date");
                // مهمة 46: سلسلة الاستبدال لها جذر واحد لكل
                // صندوق (SupersedesRecordId فارغ) ولا تفرّع:
                // سجلان لا يستبدلان السجل نفسه. الخدمة تبني
                // السلسلة هكذا أصلًا؛ القيد شبكة أمان سباق.
                e.HasIndex(x => new
                        { x.AssociationId, x.FundKind })
                    .IsUnique()
                    .HasFilter("\"SupersedesRecordId\" IS NULL")
                    .HasDatabaseName(
                        "UX_Plan4OwnersFundOpeningRecords_Root");
                e.HasIndex(x => x.SupersedesRecordId)
                    .IsUnique()
                    .HasFilter("\"SupersedesRecordId\" IS NOT NULL")
                    .HasDatabaseName(
                        "UX_Plan4OwnersFundOpeningRecords_Supersedes");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFundOpeningRecords_Restricted",
                    "\"FundKind\" = 1 OR CAST(\"Amount\" AS NUMERIC) >= 0");
            });

            modelBuilder.Entity<Plan4OwnersFundAccountLink>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.FundKind })
                    .IsUnique()
                    .HasFilter("\"IsPrimary\" AND \"ToDate\" IS NULL")
                    .HasDatabaseName(
                        "UX_Plan4OwnersFundAccountLinks_PrimaryOpen");
                e.HasIndex(x => x.BankAccountId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersFundAccountLinks_Account");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFundAccountLinks_Dates",
                    "\"ToDate\" IS NULL OR \"ToDate\" >= \"FromDate\"");
            });

            modelBuilder.Entity<Plan4OwnersFeePlan>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.IsActive })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFeePlans_Association_Active");
            });

            modelBuilder.Entity<Plan4OwnersFeePlanVersion>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.FeePlanId, x.VersionNumber })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersFeePlanVersions_Plan_Number");
                e.HasIndex(x => new
                        { x.AssociationId, x.Status, x.EffectiveFrom })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFeePlanVersions_Status_From");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFeePlanVersions_NumberDates",
                    "\"VersionNumber\" >= 1 AND " +
                    "(\"EffectiveTo\" IS NULL OR " +
                    "\"EffectiveTo\" >= \"EffectiveFrom\")");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFeePlanVersions_Resolution",
                    "\"Status\" = 0 OR ((\"ResolutionId\" IS NOT NULL OR " +
                    "\"ResolutionReference\" IS NOT NULL) AND " +
                    "\"ApprovedBy\" IS NOT NULL AND " +
                    "\"ApprovedOn\" IS NOT NULL)");
            });

            modelBuilder.Entity<Plan4OwnersFeePlanComponent>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                        { x.FeePlanVersionId, x.SortOrder })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFeePlanComponents_Version_Sort");
                e.HasIndex(x => new
                        { x.FeePlanVersionId, x.Title, x.FundKind })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersFeePlanComponents_Version_Title_Fund");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFeePlanComponents_Amount",
                    "CAST(\"AmountPerPeriod\" AS NUMERIC) > 0 AND \"SortOrder\" >= 0");
            });

            modelBuilder.Entity<Plan4OwnersFeeCorrectionNotice>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                        { x.AssociationId, x.NoticeNumber })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersFeeCorrectionNotices_Number");
                e.HasIndex(x => new { x.ClaimRowId, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFeeCorrectionNotices_Claim_Status");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFeeCorrectionNotices_Amounts",
                    "CAST(\"OriginalAmount\" AS NUMERIC) >= 0 AND CAST(\"CorrectedAmount\" AS NUMERIC) >= 0 " +
                    "AND CAST(\"CorrectedAmount\" AS NUMERIC) <> CAST(\"OriginalAmount\" AS NUMERIC)");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFeeCorrectionNotices_Cancel",
                    "\"Status\" <> 2 OR \"CancelReason\" IS NOT NULL");
            });
        }
    }
}
