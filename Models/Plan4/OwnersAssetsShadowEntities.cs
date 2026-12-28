using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>
    /// خطة 4 — مهمتا 59/60 (اتحاد الملاك): سجل أصول مشتركة
    /// مستعمل داخل قسم الاتحاد (أسانسير/مضخات/خزانات/مولد)
    /// ترتبط به خطط الصيانة الوقائية بدل اسم حر وحده، وسجل
    /// جسر أتعاب الإدارة الوحيد من صندوق الاتحاد إلى إيراد
    /// المكتب: صف واحد لكل اتحاد×صندوق×فترة بقيد فريد، فلا
    /// عبور ثانٍ صامت ولا أتعاب إدارة بمصروف عام.
    /// جداول إضافية فقط (Migration 20261228040000)؛ الفلوس
    /// decimal(18,2)، ولا علاقات تنقّل: مفاتيح عددية تفرض
    /// سلامتها خدمة القسم كما في كيانات 57/58.
    /// </summary>

    /// <summary>حالة أصل مشترك: عامل أو متقاعد بسبب مكتوب.</summary>
    public enum Plan4OwnersAssetStatus
    {
        Active = 0,
        Retired = 1
    }

    /// <summary>
    /// أصل مشترك داخل اتحاد بعينه: كوده فريد داخل الاتحاد،
    /// وخطط صيانته تشير إليه بـ AssetId مع بقاء AssetName
    /// لقطة اسم وقت إنشاء الخطة. التقاعد بسبب مكتوب ويمنع
    /// خطط صيانة جديدة عليه، ولا يحذف تاريخه.
    /// </summary>
    [Table("Plan4OwnersAssets")]
    public class Plan4OwnersAsset : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(64)]
        public string Code { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? Category { get; set; }

        [MaxLength(200)]
        public string? Location { get; set; }

        public Plan4OwnersAssetStatus Status { get; set; } =
            Plan4OwnersAssetStatus.Active;

        public DateOnly? InstalledOn { get; set; }

        [MaxLength(500)]
        public string? RetireReason { get; set; }

        public DateOnly? RetiredOn { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// عبور أتعاب إدارة واحد من صندوق اتحاد إلى إيراد
    /// المكتب (4105) بقيد ظلي أبعاده اتحاد×صندوق. الفترة
    /// بصيغة yyyy-MM، والصف فريد لكل اتحاد×صندوق×فترة،
    /// ومصروف الصندوق المرافق (FundExpenseId) هو أثره على
    /// رصيد الصندوق في الحفظ نفسه فلا ازدواج ولا نقص.
    /// </summary>
    [Table("Plan4OwnersManagementFeeBridges")]
    public class Plan4OwnersManagementFeeBridge
        : Plan4OwnersAppendOnlyEntity
    {
        public long AssociationId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Required]
        [MaxLength(7)]
        public string PeriodKey { get; set; } = string.Empty;

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly BridgeDate { get; set; }

        [Required]
        [MaxLength(128)]
        public string ShadowEntryId { get; set; } = string.Empty;

        [Required]
        [MaxLength(128)]
        public string SourceRef { get; set; } = string.Empty;

        public long FundExpenseId { get; set; }

        [MaxLength(200)]
        public string? ApprovedBy { get; set; }
    }

    /// <summary>تهيئة كيانَي 59/60 لأي DbContext عام.</summary>
    public static class Plan4OwnersAssetsShadowModelConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            if (modelBuilder == null)
                throw new ArgumentNullException(
                    nameof(modelBuilder));

            modelBuilder.Entity<Plan4OwnersAsset>(e =>
            {
                e.Property(x => x.RowVersion)
                    .IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.Code })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersAssets_Association_Code");
                e.HasIndex(x => new
                    { x.AssociationId, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersAssets_Association_Status");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersAssets_Retire",
                    "\"Status\" <> 1 OR (\"RetireReason\" IS NOT NULL " +
                    "AND \"RetiredOn\" IS NOT NULL)");
            });

            modelBuilder.Entity<Plan4OwnersManagementFeeBridge>(e =>
            {
                // الجسر وحيد: عبور واحد لكل اتحاد×صندوق×فترة.
                e.HasIndex(x => new
                    { x.AssociationId, x.FundKind, x.PeriodKey })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersManagementFeeBridges_" +
                        "Association_Fund_Period");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersManagementFeeBridges_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersManagementFeeBridges_Fund",
                    "\"FundKind\" IN (1, 2)");
            });
        }
    }
}
