using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// تهيئة جدول اعتمادات تجاوز الرصيد (نقطة Claude 8):
    /// فهرسا وقت/معتمد لشاشة الاعتمادات وتقاريرها، وفهرس
    /// ارتباط للبحث عن اعتماد حركة بعينها. بلا مفتاح أجنبي
    /// على الارتباط (رابط رقمي كروابط المرايا القائمة).
    /// </summary>
    public static class BalanceOverrunApprovalConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BalanceOverrunApproval>(b =>
            {
                b.HasIndex(x => x.OccurredAtUtc)
                    .HasDatabaseName(
                        "IX_BalanceOverrunApprovals_OccurredAtUtc");
                b.HasIndex(x => x.ApproverUsername)
                    .HasDatabaseName(
                        "IX_BalanceOverrunApprovals_Approver");
                b.HasIndex(x => new
                    {
                        x.RelatedEntityType,
                        x.RelatedEntityId
                    })
                    .HasDatabaseName(
                        "IX_BalanceOverrunApprovals_Related");
                b.HasIndex(x => x.SyncId)
                    .HasDatabaseName(
                        "IX_BalanceOverrunApprovals_SyncId");
            });
        }
    }
}
