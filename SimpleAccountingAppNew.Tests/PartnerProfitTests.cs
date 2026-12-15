using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات منطق الشركاء وتوزيع الأرباح (v02.16.00) على
    /// قواعد SQLite مؤقتة ببيانات اصطناعية فقط: أسهم سارية
    /// وتغييرها، عضوية دخول/خروج، توزيع مشروع وفترة بتعريف
    /// الربح المعلن، منع الازدواج، الحساب الجاري والمسحوبات
    /// وحدها الشهري، والخسارة بأساسيها.
    /// </summary>
    public class PartnerProfitTests
    {
        private sealed class TempDb : IDisposable
        {
            public string Dir { get; } = Path.Combine(
                Path.GetTempPath(), $"partner-profit-{Guid.NewGuid():N}");
            public string DbPath => Path.Combine(Dir, "synthetic.db");

            public TempDb()
            {
                Directory.CreateDirectory(Dir);
                using var ctx = Create();
                ctx.Database.EnsureCreated();
            }

            public AppDbContext Create() => new(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={DbPath};Pooling=False")
                    .Options);

            public void Dispose()
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(Dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        private static DateTime D(int month, int day) => new(2026, month, day);

        /// <summary>عميل + عقد إشراف + مشروع موقع مرتبط به.</summary>
        private static (int ClientId, int ContractId, int ProjectId) SeedProject(
            AppDbContext ctx, bool withContract = true)
        {
            var client = new Client
            {
                ClientCode = "C-T1", OwnerName = "عميل تجريبي"
            };
            ctx.Clients.Add(client);
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            ctx.Engineers.Add(engineer);
            var type = new SiteProjectType { TypeName = "سكني" };
            ctx.SiteProjectTypes.Add(type);
            ctx.SaveChanges();

            int? contractId = null;
            if (withContract)
            {
                var contract = new ProfessionalSupervisionContract
                {
                    ClientId = client.ID,
                    EngineerId = engineer.Id,
                    ContractNumber = "SUP-T1"
                };
                ctx.ProfessionalSupervisionContracts.Add(contract);
                ctx.SaveChanges();
                contractId = contract.ID;
            }

            var project = new SiteProject
            {
                ProjectCode = "PRJ-T1",
                ProjectName = "مشروع تجريبي",
                ClientId = client.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id,
                SupervisionContractId = contractId,
                Status = "جارٍ"
            };
            ctx.SiteProjects.Add(project);
            ctx.SaveChanges();
            return (client.ID, contractId ?? 0, project.Id);
        }

        // clientId اختياري: إيراد الفترة العام بلا عميل يُمرَّر null
        // لا 0 — فالمفتاح الخارجي مفعَّل و0 صف أب غير موجود.
        private static Transaction AddTransaction(
            AppDbContext ctx, int? clientId, TransactionType type,
            decimal amount, DateTime date)
        {
            var tx = new Transaction
            {
                PaymentCode = Guid.NewGuid().ToString("N")[..8],
                Item = "بند تجريبي",
                Amount = amount,
                Date = date,
                Type = type,
                ClientId = clientId
            };
            ctx.Transactions.Add(tx);
            ctx.SaveChanges();
            return tx;
        }

        // ---------- الأسهم السارية وتغييرها ----------

        [Fact]
        public async Task Shares_EffectiveDated_ChangeDoesNotTouchLockedDistribution()
        {
            using var db = new TempDb();
            using var ctx = db.Create();
            var service = new PartnerProfitService(ctx);

            var a = await service.AddPartnerAsync(
                "شريك أول", PartnerKind.Silent, 60m, D(1, 1), 0m, 0m);
            var b = await service.AddPartnerAsync(
                "شريك ثانٍ", PartnerKind.Silent, 40m, D(1, 1), 0m, 0m);

            Assert.Equal(60m, await service.SharesAtAsync(a.Id, D(1, 15)));
            Assert.Equal(0m, await service.SharesAtAsync(a.Id, D(1, 1).AddDays(-1)));

            AddTransaction(ctx, null, TransactionType.Income, 10000m, D(1, 15));
            var preview = await service.PreviewPeriodAsync(D(1, 1), D(1, 31), 0m);
            Assert.Equal(10000m, preview.NetProfit);
            Assert.Equal(6000m, preview.Lines.Single(l => l.PartnerId == a.Id).Amount);
            Assert.Equal(4000m, preview.Lines.Single(l => l.PartnerId == b.Id).Amount);
            var distribution = await service.CommitDistributionAsync(preview, "اختبار");

            // تغيير الأسهم لاحقًا لا يمس التوزيع المقفل ولا رصيد الجاري.
            await service.ChangeSharesAsync(a.Id, 10m, D(2, 1));
            Assert.Equal(60m, await service.SharesAtAsync(a.Id, D(1, 15)));
            Assert.Equal(10m, await service.SharesAtAsync(a.Id, D(2, 15)));
            var line = await ctx.PartnerDistributionLines
                .SingleAsync(l => l.DistributionId == distribution.Id
                                  && l.PartnerId == a.Id);
            Assert.Equal(6000m, line.Amount);
            Assert.Equal(6000m, await service.CurrentBalanceAsync(a.Id));
        }

        // ---------- عضوية مشروع: دخول متأخر وخروج ----------

        [Fact]
        public async Task ProjectDistribution_MembershipEntryClipsProfitByMovementDates()
        {
            using var db = new TempDb();
            using var ctx = db.Create();
            var service = new PartnerProfitService(ctx);
            var (clientId, contractId, projectId) = SeedProject(ctx);

            var a = await service.AddPartnerAsync(
                "عضو قديم", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            var b = await service.AddPartnerAsync(
                "عضو داخل", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await service.AddMembershipAsync(a.Id, projectId, 50m, D(1, 1));
            await service.AddMembershipAsync(b.Id, projectId, 50m, D(2, 1));

            // مجموع فوق 100% في زمن متداخل يُرفض، وتداخل نفس الشريك يُرفض.
            var c = await service.AddPartnerAsync(
                "عضو زائد", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AddMembershipAsync(c.Id, projectId, 60m, D(2, 1)));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AddMembershipAsync(a.Id, projectId, 10m, D(3, 1)));

            // تحصيلات أتعاب: يناير 10000 وفبراير 10000، واستحقاق 25000.
            foreach (var (date, amount) in new[] { (D(1, 10), 10000m), (D(2, 10), 10000m) })
            {
                var tx = AddTransaction(ctx, clientId,
                    TransactionType.Income, amount, date);
                ctx.SupervisionFeeCollections.Add(new SupervisionFeeCollection
                {
                    SupervisionContractId = contractId,
                    TransactionId = tx.ID,
                    AllocatedTo = SupervisionCollectionAllocation.Fees,
                    Amount = amount
                });
            }
            ctx.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = contractId,
                SiteProjectId = projectId,
                SourceType = SupervisionAccrualSource.ManualAdjustment,
                Amount = 25000m,
                CreatedAt = D(1, 5)
            });
            // تكلفة مكتب 2000 في يناير؛ نيابة 5000 وعميل مباشرة 3000 خارجان.
            ctx.SiteProjectExpenses.AddRange(
                new SiteProjectExpense
                {
                    SiteProjectId = projectId, Date = D(1, 20),
                    Description = "تكلفة", Amount = 2000m,
                    PaidBy = SiteExpensePaidBy.Office,
                    ExpenseKind = SiteExpenseKind.ProjectCost
                },
                new SiteProjectExpense
                {
                    SiteProjectId = projectId, Date = D(1, 21),
                    Description = "رسوم نيابة", Amount = 5000m,
                    PaidBy = SiteExpensePaidBy.Office,
                    ExpenseKind = SiteExpenseKind.PassThrough
                },
                new SiteProjectExpense
                {
                    SiteProjectId = projectId, Date = D(1, 22),
                    Description = "خامات عميل", Amount = 3000m,
                    PaidBy = SiteExpensePaidBy.ClientDirect,
                    ExpenseKind = SiteExpenseKind.ProjectCost
                });
            ctx.SaveChanges();

            var preview = await service.PreviewProjectAsync(
                projectId, D(1, 1), D(2, 28), 0m);
            Assert.Equal(20000m, preview.CollectedRevenue);
            Assert.Equal(2000m, preview.DirectCosts);
            Assert.Equal(18000m, preview.NetProfit);
            Assert.Equal(5000m, preview.UndistributedReceivable);
            // يناير ربحه 8000 للعضو القديم وحده بنسبته 50% = 4000
            // (النصف الآخر غير موزّع)، وفبراير 10000 مناصفة.
            Assert.Equal(9000m, preview.Lines.Single(l => l.PartnerId == a.Id).Amount);
            Assert.Equal(5000m, preview.Lines.Single(l => l.PartnerId == b.Id).Amount);
            Assert.Contains(preview.Warnings, w => w.Contains("غير موزّع"));

            await service.CommitDistributionAsync(preview, "اختبار");
            Assert.Equal(9000m, await service.CurrentBalanceAsync(a.Id));

            // ازدواج نفس المشروع بفترة متداخلة مرفوض.
            var again = await service.PreviewProjectAsync(
                projectId, D(2, 1), D(2, 28), 0m);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CommitDistributionAsync(again, "اختبار"));
        }

        // ---------- توزيع فترة: مقابل عمل ومصروفات عامة ----------

        [Fact]
        public async Task PeriodDistribution_WorkCompensationBeforeProfit_AndOverhead()
        {
            using var db = new TempDb();
            using var ctx = db.Create();
            var service = new PartnerProfitService(ctx);
            var (clientId, _, projectId) = SeedProject(ctx);

            var working = await service.AddPartnerAsync(
                "شريك شغّال", PartnerKind.Working, 50m, D(1, 1), 3000m, 0m);
            var silent = await service.AddPartnerAsync(
                "شريك صامت", PartnerKind.Silent, 50m, D(1, 1), 0m, 0m);

            AddTransaction(ctx, clientId, TransactionType.Income, 20000m, D(1, 15));
            AddTransaction(ctx, clientId, TransactionType.Expense, 1000m, D(1, 16));
            ctx.OfficeExpenses.AddRange(
                new OfficeExpense
                {
                    Description = "إيجار", Amount = 2000m, Date = D(1, 5),
                    Category = "إيجار", PaymentMethod = "كاش", ExpenseType = "مكتب"
                },
                new OfficeExpense
                {
                    Description = "شخصي", Amount = 999m, Date = D(1, 6),
                    Category = "أخرى", PaymentMethod = "كاش", ExpenseType = "شخصي"
                });
            ctx.SiteProjectExpenses.Add(new SiteProjectExpense
            {
                SiteProjectId = projectId, Date = D(1, 20),
                Description = "تكلفة موقع", Amount = 1000m,
                PaidBy = SiteExpensePaidBy.Office,
                ExpenseKind = SiteExpenseKind.ProjectCost
            });
            ctx.SaveChanges();

            // مباشر: 1000 معاملة + 2000 مكتب + 1000 موقع + 3000 مقابل عمل.
            // عامة 10% من 20000 = 2000. صافي = 11000 مناصفة.
            var preview = await service.PreviewPeriodAsync(D(1, 1), D(1, 31), 10m);
            Assert.Equal(20000m, preview.CollectedRevenue);
            Assert.Equal(7000m, preview.DirectCosts);
            Assert.Equal(2000m, preview.OverheadAmount);
            Assert.Equal(11000m, preview.NetProfit);
            Assert.Equal(5500m,
                preview.Lines.Single(l => l.PartnerId == working.Id).Amount);
            Assert.Equal(3000m, preview.WorkCompensationLines
                .Single(l => l.PartnerId == working.Id).Amount);

            await service.CommitDistributionAsync(preview, "اختبار");
            Assert.Equal(8500m, await service.CurrentBalanceAsync(working.Id));
            Assert.Equal(5500m, await service.CurrentBalanceAsync(silent.Id));
            Assert.True(await ctx.PartnerCurrentEntries.AnyAsync(e =>
                e.PartnerId == working.Id
                && e.Kind == PartnerCurrentEntryKind.WorkCompensation
                && e.Amount == 3000m));

            // ازدواج نطاق الفترة مرفوض.
            var again = await service.PreviewPeriodAsync(D(1, 15), D(2, 15), 0m);
            Assert.Contains(again.Warnings, w => w.Contains("مقفل"));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CommitDistributionAsync(again, "اختبار"));
        }

        // ---------- الجاري والمسحوبات والحد الشهري ----------

        [Fact]
        public async Task Withdrawal_CreatesTreasuryMovement_EnforcesBalanceAndMonthlyLimit()
        {
            using var db = new TempDb();
            using var ctx = db.Create();
            var service = new PartnerProfitService(ctx);

            var a = await service.AddPartnerAsync(
                "شريك مسحوبات", PartnerKind.Silent, 100m, D(1, 1), 0m, 0m);
            AddTransaction(ctx, null, TransactionType.Income, 5000m, D(1, 15));
            var preview = await service.PreviewPeriodAsync(D(1, 1), D(1, 31), 0m);
            await service.CommitDistributionAsync(preview, "اختبار");
            Assert.Equal(5000m, await service.CurrentBalanceAsync(a.Id));

            var entry = await service.RecordWithdrawalAsync(
                a.Id, 1000m, D(2, 10), "كاش", "مسحوبات فبراير",
                monthlyLimit: 1500m);
            Assert.Equal(-1000m, entry.Amount);
            Assert.Equal(PartnerCurrentEntryKind.Withdrawal, entry.Kind);
            Assert.NotNull(entry.TreasuryTransactionId);
            var treasury = await ctx.TreasuryTransactions
                .SingleAsync(t => t.Id == entry.TreasuryTransactionId);
            Assert.Equal(TransactionType.Withdrawal, treasury.Type);
            Assert.Equal("كاش", treasury.FromAccount);
            Assert.Equal("شريك: شريك مسحوبات", treasury.ToAccount);
            Assert.Equal(1000m, treasury.Amount);
            Assert.Equal(4000m, await service.CurrentBalanceAsync(a.Id));

            // حد شهري: 1000 + 600 فوق 1500 يُرفض، و500 تمر.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordWithdrawalAsync(
                    a.Id, 600m, D(2, 20), "كاش", null, monthlyLimit: 1500m));
            await service.RecordWithdrawalAsync(
                a.Id, 500m, D(2, 20), "كاش", null, monthlyLimit: 1500m);
            Assert.Equal(3500m, await service.CurrentBalanceAsync(a.Id));

            // فوق رصيد الجاري يُرفض ولا يترك حركة خزينة.
            int treasuryCount = await ctx.TreasuryTransactions.CountAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordWithdrawalAsync(
                    a.Id, 3501m, D(3, 1), "كاش", null));
            Assert.Equal(treasuryCount, await ctx.TreasuryTransactions.CountAsync());
            Assert.Equal(3500m, await service.CurrentBalanceAsync(a.Id));
        }

        // ---------- الخسارة بأساسيها ----------

        [Fact]
        public async Task Loss_DistributedBySharesOrCapital()
        {
            using var db = new TempDb();
            using var ctx = db.Create();
            var service = new PartnerProfitService(ctx);

            var a = await service.AddPartnerAsync(
                "أكبر أسهمًا", PartnerKind.Silent, 75m, D(1, 1), 0m, 10000m);
            var b = await service.AddPartnerAsync(
                "أكبر رأس مال", PartnerKind.Silent, 25m, D(1, 1), 0m, 30000m);

            AddTransaction(ctx, null, TransactionType.Income, 1000m, D(1, 15));
            ctx.OfficeExpenses.Add(new OfficeExpense
            {
                Description = "مصروف", Amount = 5000m, Date = D(1, 10),
                Category = "أخرى", PaymentMethod = "كاش", ExpenseType = "مكتب"
            });
            ctx.SaveChanges();

            var byShares = await service.PreviewPeriodAsync(
                D(1, 1), D(1, 31), 0m, PartnerLossBasis.Shares);
            Assert.Equal(-4000m, byShares.NetProfit);
            Assert.Equal(-3000m, byShares.Lines.Single(l => l.PartnerId == a.Id).Amount);
            Assert.Equal(-1000m, byShares.Lines.Single(l => l.PartnerId == b.Id).Amount);

            var byCapital = await service.PreviewPeriodAsync(
                D(1, 1), D(1, 31), 0m, PartnerLossBasis.Capital);
            Assert.Equal(-1000m, byCapital.Lines.Single(l => l.PartnerId == a.Id).Amount);
            Assert.Equal(-3000m, byCapital.Lines.Single(l => l.PartnerId == b.Id).Amount);

            await service.CommitDistributionAsync(byShares, "اختبار");
            Assert.Equal(-3000m, await service.CurrentBalanceAsync(a.Id));
            Assert.True(await ctx.PartnerCurrentEntries.AnyAsync(e =>
                e.PartnerId == a.Id
                && e.Kind == PartnerCurrentEntryKind.LossShare
                && e.Amount == -3000m));
        }

        // ---------- حارس الذكاء الاصطناعي ----------

        [Fact]
        public void PartnerTables_ExcludedFromAi()
        {
            foreach (var table in new[]
                     {
                         "Partners", "PartnerSharePeriods",
                         "PartnerProjectMemberships", "PartnerDistributions",
                         "PartnerDistributionLines", "PartnerCurrentEntries"
                     })
            {
                Assert.True(AiSensitiveDataGuard.IsSensitiveTable(table), table);
                Assert.True(AiSensitiveDataGuard.SqlReferencesSensitive(
                    $"SELECT * FROM {table}", out _), table);
            }
        }
    }
}
