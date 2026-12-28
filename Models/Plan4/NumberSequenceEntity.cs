using System;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>
    /// خطة 4 — مهمة 46: جدول تسلسلات الترقيم المعلن في
    /// Plan4PersistencePlan ولم يكن في نموذج EF الفعلي،
    /// فبقي الترقيم التجاري Max+1 في الكود سباقًا بين
    /// جهازين/عمليتين بلا شبكة أمان إلا القيد الفريد حيث
    /// وُجد. صف واحد لكل (شركة، نطاق، سنة): النطاق نص
    /// صريح يشمل الاتحاد/المشروع/الاتفاق عند الحاجة
    /// (مثل owners-receipt:12)، والسنة 0 لترقيم غير سنوي.
    /// الحجز عبر NumberSequenceAllocator داخل وحدة عمل
    /// المستدعي نفسها: لا يُحفظ الرقم إلا بحفظ المستند،
    /// وفشل الحفظ لا يحرق رقمًا، وتعارض RowVersion عند
    /// سباق حجزين يرفض الحفظ الثاني بدل تكرار الرقم.
    /// </summary>
    public sealed class Plan4NumberSequenceEntity
    {
        public long Id { get; set; }
        public long CompanyId { get; set; }
        public string Scope { get; set; } = string.Empty;
        public int SequenceYear { get; set; }
        public long NextValue { get; set; } = 1;
        public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    public static class Plan4NumberSequenceModel
    {
        public static ModelBuilder ConfigurePlan4NumberSequences(
            this ModelBuilder modelBuilder)
        {
            if (modelBuilder == null)
                throw new ArgumentNullException(
                    nameof(modelBuilder));
            modelBuilder.Entity<Plan4NumberSequenceEntity>(e =>
            {
                e.ToTable("Plan4NumberSequences", table =>
                {
                    table.HasCheckConstraint(
                        "CK_Plan4NumberSequences_NextValue",
                        "\"NextValue\" >= 1");
                    table.HasCheckConstraint(
                        "CK_Plan4NumberSequences_Year",
                        "\"SequenceYear\" >= 0");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.Scope)
                    .HasMaxLength(128).IsRequired();
                e.Property(x => x.RowVersion)
                    .IsConcurrencyToken();
                e.HasIndex(x => new
                    {
                        x.CompanyId, x.Scope, x.SequenceYear
                    })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4NumberSequences_Company_Scope_Year");
            });
            return modelBuilder;
        }
    }
}
