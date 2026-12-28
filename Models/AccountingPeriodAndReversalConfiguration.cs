using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// تهيئة قفل الفترات الفعلي والعكس بدل الحذف
    /// (نقطتا Claude 1+2): جدولا فترة/أحداث جديدان، وفهارس
    /// فريدة على روابط العكس في الجداول المالية الأربعة
    /// (عكس واحد لكل أصل، وأصل واحد لكل عكس؛ قيم null
    /// متميزة في SQLite وPostgreSQL فلا تحتاج فلترًا).
    /// بلا مفاتيح أجنبية على روابط العكس/الحدث: روابط
    /// رقمية كروابط المرايا القائمة، والفرض في الحارس
    /// المركزي والخدمة، فلا يكسر حذفٌ نظامي معتمد سلسلة.
    /// </summary>
    public static class AccountingPeriodAndReversalConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AccountingPeriod>(b =>
            {
                b.HasIndex(x => new { x.Year, x.Month })
                    .IsUnique()
                    .HasDatabaseName("UX_AccountingPeriods_Year_Month");
                b.HasIndex(x => x.SyncId)
                    .HasDatabaseName("IX_AccountingPeriods_SyncId");
            });

            modelBuilder.Entity<AccountingPeriodEvent>(b =>
            {
                b.HasIndex(x => x.PeriodId)
                    .HasDatabaseName(
                        "IX_AccountingPeriodEvents_PeriodId");
                b.HasIndex(x => x.CorrelationId)
                    .HasDatabaseName(
                        "IX_AccountingPeriodEvents_CorrelationId");
            });

            ConfigureReversalIndexes<Transaction>(modelBuilder);
            ConfigureReversalIndexes<TreasuryTransaction>(modelBuilder);
            ConfigureReversalIndexes<SupplierPayment>(modelBuilder);
            ConfigureReversalIndexes<OfficeExpense>(modelBuilder);
        }

        private static void ConfigureReversalIndexes<T>(
            ModelBuilder modelBuilder)
            where T : class, IReversibleFinancialEntry
        {
            string table = typeof(T).Name switch
            {
                nameof(Transaction) => "Transactions",
                nameof(TreasuryTransaction) => "TreasuryTransactions",
                nameof(SupplierPayment) => "SupplierPayments",
                nameof(OfficeExpense) => "OfficeExpenses",
                _ => typeof(T).Name + "s"
            };
            modelBuilder.Entity<T>(b =>
            {
                b.HasIndex(x => x.ReversalOfId)
                    .IsUnique()
                    .HasDatabaseName($"UX_{table}_ReversalOfId");
                b.HasIndex(x => x.ReversedById)
                    .IsUnique()
                    .HasDatabaseName($"UX_{table}_ReversedById");
            });
        }
    }
}
