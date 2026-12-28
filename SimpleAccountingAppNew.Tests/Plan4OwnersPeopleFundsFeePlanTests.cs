using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 54/55/56: أشخاص وملكية مؤرخة بسند
    /// ونقل موثق (54)، وصناديق بحسابات وافتتاحي بمحضر
    /// وتحويل داخلي لا إيراد (55)، وخطط رسوم بمكونات
    /// وإصدارات بسند قرار وتصحيح بإشعار مرقّم (56).
    /// حفظ EF على قاعدة ذاكرة معزولة — لا بيانات حقيقية
    /// ولا نشر ولا بناء في هذه الموجة.
    /// </summary>
    public class Plan4OwnersPeopleFundsFeePlanTests
    {
        private sealed class TestDbContext : DbContext
        {
            public TestDbContext(
                DbContextOptions<TestDbContext> options)
                : base(options) { }

            protected override void OnModelCreating(
                ModelBuilder modelBuilder)
            {
                Plan4OwnersModelConfiguration.Configure(
                    modelBuilder);
                Plan4OwnersCollectionBudgetModelConfiguration
                    .Configure(modelBuilder);
                Plan4OwnersPeopleFundsFeePlansModelConfiguration
                    .Configure(modelBuilder);
                modelBuilder.Entity<Plan4OwnersCollectionPolicy>();
                modelBuilder.Entity<Plan4OwnersInstallmentPlan>();
                modelBuilder.Entity<Plan4OwnersBudget>();
                modelBuilder.Entity<Plan4OwnersBudgetLine>();
                modelBuilder.Entity<Plan4OwnersVendor>();
                modelBuilder.Entity<Plan4OwnersVendorContract>();
                modelBuilder.Entity<Plan4OwnersVendorInvoice>();
                modelBuilder.Entity<Plan4OwnersBankAccount>();
                modelBuilder.Entity<Plan4OwnersBankStatementLine>();
                modelBuilder.Entity<Plan4OwnersPeriodClose>();
                modelBuilder.Entity<Plan4OwnersPerson>();
                modelBuilder.Entity<Plan4OwnersUnitOwnership>();
                modelBuilder.Entity<Plan4OwnersFundOpeningRecord>();
                modelBuilder.Entity<Plan4OwnersFundAccountLink>();
                modelBuilder.Entity<Plan4OwnersFeePlan>();
                modelBuilder.Entity<Plan4OwnersFeePlanVersion>();
                modelBuilder.Entity<Plan4OwnersFeePlanComponent>();
                modelBuilder.Entity<
                    Plan4OwnersFeeCorrectionNotice>();
            }
        }

        private static TestDbContext NewContext() =>
            new(new DbContextOptionsBuilder<TestDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private sealed record Seed(
            long AssociationId, long UnitId, long ClaimRowId);

        private static async Task<Seed> SeedAsync(
            TestDbContext context)
        {
            var repository = new OwnersRepository(context);
            var association = await repository.AddAssociationAsync(
                new Plan4OwnersAssociation
                {
                    CompanyId = 1,
                    AssociationKey = "test-54-56",
                    Name = "اتحاد اختبار",
                    ReceiptPrefix = "OU",
                    FirstReceiptSequence = 1,
                    IsActive = true
                });
            await repository.SaveChangesAsync();
            var unit = await repository.AddUnitAsync(
                new Plan4OwnersUnit
                {
                    AssociationId = association.Id,
                    UnitCode = "101",
                    OwnerName = "مالك أول",
                    VotingWeight = 100m,
                    IsEligibleToVote = true
                });
            foreach (var kind in new[]
                     {
                         Plan4OwnersFundKind.Operating,
                         Plan4OwnersFundKind.Reserve,
                         Plan4OwnersFundKind.Deposit
                     })
                await repository.AddFundAsync(new Plan4OwnersFund
                {
                    AssociationId = association.Id,
                    FundKind = kind,
                    OpeningBalance = 0m
                });
            await repository.SaveChangesAsync();
            var claim = await repository.AddClaimAsync(
                new Plan4OwnersClaim
                {
                    AssociationId = association.Id,
                    ClaimId = "FEE-2027-01-101",
                    UnitId = unit.Id,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Title = "صيانة يناير",
                    Amount = 1000m,
                    DueDate = new DateOnly(2027, 1, 10),
                    IssuedDate = new DateOnly(2027, 1, 1)
                });
            await repository.SaveChangesAsync();
            return new Seed(association.Id, unit.Id, claim.Id);
        }

        private static OwnersPeopleFundsFeePlanService Service(
            TestDbContext context) => new(context);

        // ===================== 54 =====================

        [Fact]
        public async Task Ownership_IsDatedDocumented_AndTransfers()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var first = await service.AddPersonAsync(
                seed.AssociationId, "مالك أول", "01000000000");
            var second = await service.AddPersonAsync(
                seed.AssociationId, "مالك ثانٍ");
            var ownership = await service.RecordOwnershipAsync(
                seed.AssociationId, seed.UnitId, first.Id,
                Plan4OwnersOwnershipRole.Owner, 100m,
                new DateOnly(2025, 1, 1), "عقد بيع",
                "عقد 55/2025", new DateOnly(2024, 12, 20));

            // بلا سند أو بنسبة تتجاوز المجموع: رفض صريح.
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.RecordOwnershipAsync(
                    seed.AssociationId, seed.UnitId, second.Id,
                    Plan4OwnersOwnershipRole.CoOwner, 10m,
                    new DateOnly(2026, 1, 1), "عقد", ""));
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.RecordOwnershipAsync(
                    seed.AssociationId, seed.UnitId, second.Id,
                    Plan4OwnersOwnershipRole.CoOwner, 10m,
                    new DateOnly(2026, 1, 1), "عقد", "عقد 1"));

            var next = await service.TransferOwnershipAsync(
                seed.AssociationId, seed.UnitId, ownership.Id,
                second.Id, new DateOnly(2027, 2, 1), 100m,
                "عقد بيع موثق", "شهر عقاري 9/2027",
                new DateOnly(2027, 1, 28));

            var history = await service
                .ListOwnershipHistoryAsync(seed.AssociationId,
                    seed.UnitId);
            Assert.Equal(2, history.Count);
            Assert.Equal(new DateOnly(2027, 1, 31),
                history[0].ToDate);
            Assert.Equal(new DateOnly(2027, 2, 1),
                next.FromDate);
            Assert.Null(next.ToDate);

            var before = await service.OwnershipAtAsync(
                seed.UnitId, new DateOnly(2026, 6, 1));
            Assert.Single(before);
            Assert.Equal(first.Id, before[0].PersonId);
            var after = await service.OwnershipAtAsync(
                seed.UnitId, new DateOnly(2027, 3, 1));
            Assert.Single(after);
            Assert.Equal(second.Id, after[0].PersonId);

            // مرآة العرض على الوحدة تتبع المالك الحالي فقط.
            var unit = await context.Set<Plan4OwnersUnit>()
                .SingleAsync(u => u.Id == seed.UnitId);
            Assert.Equal("مالك ثانٍ", unit.OwnerName);

            // نقل صف مغلق أو بتاريخ لا يلي البدء: رفض.
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.TransferOwnershipAsync(
                    seed.AssociationId, seed.UnitId,
                    ownership.Id, first.Id,
                    new DateOnly(2027, 4, 1), 100m,
                    "عقد", "عقد 2"));
        }

        [Fact]
        public async Task Ownership_TenantNeedsNoShare_OwnerDoes()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var tenant = await service.AddPersonAsync(
                seed.AssociationId, "مستأجر");
            var row = await service.RecordOwnershipAsync(
                seed.AssociationId, seed.UnitId, tenant.Id,
                Plan4OwnersOwnershipRole.Tenant, null,
                new DateOnly(2027, 1, 1), "عقد إيجار",
                "إيجار 3/2027");
            Assert.Null(row.SharePercent);
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.RecordOwnershipAsync(
                    seed.AssociationId, seed.UnitId, tenant.Id,
                    Plan4OwnersOwnershipRole.Owner, null,
                    new DateOnly(2027, 2, 1), "عقد", "عقد 3"));
        }

        // ===================== 55 =====================

        [Fact]
        public async Task FundOpening_ByMinutes_SupersedesNotEdits()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var first = await service.RecordFundOpeningAsync(
                seed.AssociationId,
                Plan4OwnersFundKind.Reserve, 5000m,
                new DateOnly(2027, 1, 1), "محضر 1/2027",
                new DateOnly(2026, 12, 30), "أمين الصندوق");
            var second = await service.RecordFundOpeningAsync(
                seed.AssociationId,
                Plan4OwnersFundKind.Reserve, 5500m,
                new DateOnly(2027, 1, 1), "محضر تصحيح 2/2027",
                new DateOnly(2027, 1, 5), "أمين الصندوق");
            Assert.Equal(first.Id, second.SupersedesRecordId);
            var records = await service.ListOpeningRecordsAsync(
                seed.AssociationId);
            Assert.Equal(2, records.Count);
            Assert.Equal(5000m, records[0].Amount);
            var fund = await context.Set<Plan4OwnersFund>()
                .SingleAsync(f =>
                    f.AssociationId == seed.AssociationId
                    && f.FundKind
                        == Plan4OwnersFundKind.Reserve);
            Assert.Equal(5500m, fund.OpeningBalance);

            // بلا محضر أو افتتاحي سالب لمقيد: رفض.
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.RecordFundOpeningAsync(
                    seed.AssociationId,
                    Plan4OwnersFundKind.Operating, 100m,
                    new DateOnly(2027, 1, 1), "",
                    new DateOnly(2027, 1, 1), "مسجل"));
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.RecordFundOpeningAsync(
                    seed.AssociationId,
                    Plan4OwnersFundKind.Deposit, -100m,
                    new DateOnly(2027, 1, 1), "محضر 3",
                    new DateOnly(2027, 1, 1), "مسجل"));
        }

        [Fact]
        public async Task FundAccounts_OneOpenPrimaryPerFund()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var account1 = new Plan4OwnersBankAccount
            {
                AssociationId = seed.AssociationId,
                Name = "حساب التشغيل",
                BankName = "بنك اختبار",
                FundKind = Plan4OwnersFundKind.Operating,
                OpeningBalance = 0m,
                OpeningDate = new DateOnly(2027, 1, 1),
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            var account2 = new Plan4OwnersBankAccount
            {
                AssociationId = seed.AssociationId,
                Name = "خزنة نقدية",
                FundKind = Plan4OwnersFundKind.Operating,
                OpeningBalance = 0m,
                OpeningDate = new DateOnly(2027, 1, 1),
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            context.Set<Plan4OwnersBankAccount>()
                .AddRange(account1, account2);
            await context.SaveChangesAsync();

            var link = await service.LinkFundAccountAsync(
                seed.AssociationId,
                Plan4OwnersFundKind.Operating, account1.Id,
                isPrimary: true, new DateOnly(2027, 1, 1));
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.LinkFundAccountAsync(
                    seed.AssociationId,
                    Plan4OwnersFundKind.Operating, account2.Id,
                    isPrimary: true, new DateOnly(2027, 2, 1)));
            // مساند مسموح، وإغلاق الأساسي يحرر التعيين.
            await service.LinkFundAccountAsync(
                seed.AssociationId,
                Plan4OwnersFundKind.Operating, account2.Id,
                isPrimary: false, new DateOnly(2027, 2, 1));
            await service.CloseFundAccountLinkAsync(link.Id,
                new DateOnly(2027, 3, 1));
            var links = await service.ListFundAccountLinksAsync(
                seed.AssociationId);
            Assert.Equal(2, links.Count);
            Assert.Equal(new DateOnly(2027, 3, 1),
                links.Single(l => l.Id == link.Id).ToDate);
        }

        [Fact]
        public async Task InternalTransfer_IsNeverIncome()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var repository = new OwnersRepository(context);
            await service.RecordFundOpeningAsync(
                seed.AssociationId,
                Plan4OwnersFundKind.Operating, 10000m,
                new DateOnly(2027, 1, 1), "محضر 1/2027",
                new DateOnly(2026, 12, 30), "أمين الصندوق");
            await repository.AddFundTransferAsync(
                new Plan4OwnersFundTransfer
                {
                    AssociationId = seed.AssociationId,
                    FromFundKind =
                        Plan4OwnersFundKind.Operating,
                    ToFundKind = Plan4OwnersFundKind.Reserve,
                    Amount = 3000m,
                    TransferDate = new DateOnly(2027, 1, 15),
                    Reason = "تكوين احتياطي بقرار جمعية"
                });
            await repository.AddFundExpenseAsync(
                new Plan4OwnersFundExpense
                {
                    AssociationId = seed.AssociationId,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Amount = 500m,
                    ExpenseDate = new DateOnly(2027, 1, 20),
                    Title = "نظافة"
                });
            await repository.SaveChangesAsync();

            Assert.Equal(
                OwnersFundMovementClass.InternalTransfer,
                OwnersPeopleFundsFeePlanService.Classify(
                    "transfer"));
            var summary = await service.FundIncomeSummaryAsync(
                seed.AssociationId, new DateOnly(2027, 1, 1),
                new DateOnly(2027, 1, 31));
            Assert.Equal(0m, summary.ReceiptCashIn);
            Assert.Equal(500m, summary.FundExpensesOut);
            Assert.Equal(3000m, summary.InternalTransfers);
            Assert.Equal(-500m, summary.NetIncome);
            Assert.Equal(0m, summary.TransferNetEffect);

            // مجموع الصناديق لا يتغير بالتحويل وحده.
            var balances = await repository
                .ListFundBalancesAsync(seed.AssociationId);
            Assert.Equal(9500m, balances.Sum(b => b.Balance));
        }

        // ===================== 56 =====================

        private static OwnersFeeComponentInput[] Components(
            decimal cleaning, decimal reserve) => new[]
            {
                new OwnersFeeComponentInput("نظافة وحراسة",
                    Plan4OwnersFundKind.Operating, cleaning),
                new OwnersFeeComponentInput("احتياطي",
                    Plan4OwnersFundKind.Reserve, reserve)
            };

        [Fact]
        public async Task FeePlan_VersionsByResolution_Supersede()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);

            // بلا سند قرار: لا إصدار معتمد.
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.CreateFeePlanAsync(
                    seed.AssociationId, "صيانة شهرية",
                    Plan4OwnersFundKind.Operating,
                    Plan4OwnersFeePlanFrequency.Monthly,
                    Plan4OwnersFeePlanBasis.AreaCoefficient,
                    Components(8000m, 2000m),
                    new DateOnly(2027, 1, 1), null, null,
                    "مجلس الإدارة", new DateOnly(2026, 12, 20)));
            Assert.Empty(await service.ListFeePlansAsync(
                seed.AssociationId));

            var created = await service.CreateFeePlanAsync(
                seed.AssociationId, "صيانة شهرية",
                Plan4OwnersFundKind.Operating,
                Plan4OwnersFeePlanFrequency.Monthly,
                Plan4OwnersFeePlanBasis.AreaCoefficient,
                Components(8000m, 2000m),
                new DateOnly(2027, 1, 1), "محضر جمعية 4/2026",
                null, "مجلس الإدارة",
                new DateOnly(2026, 12, 20));
            Assert.Equal(10000m, created.VersionTotal);
            Assert.Equal(1,
                created.CurrentVersion!.VersionNumber);
            Assert.Equal(2, created.Components.Count);

            var second = await service.AddFeePlanVersionAsync(
                created.Plan.Id, Components(9000m, 2500m),
                new DateOnly(2027, 7, 1), "محضر جمعية 2/2027",
                null, "مجلس الإدارة",
                new DateOnly(2027, 6, 15));
            Assert.Equal(11500m, second.VersionTotal);
            Assert.Equal(2,
                second.CurrentVersion!.VersionNumber);

            var versions = await service.ListFeePlanVersionsAsync(
                created.Plan.Id);
            Assert.Equal(2, versions.Count);
            Assert.Equal(
                Plan4OwnersFeePlanVersionStatus.Superseded,
                versions[0].Status);
            Assert.Equal(new DateOnly(2027, 6, 30),
                versions[0].EffectiveTo);
            var atMarch = await service.FeePlanVersionAtAsync(
                created.Plan.Id, new DateOnly(2027, 3, 1));
            Assert.Equal(1, atMarch!.VersionNumber);
            var atAugust = await service.FeePlanVersionAtAsync(
                created.Plan.Id, new DateOnly(2027, 8, 1));
            Assert.Equal(2, atAugust!.VersionNumber);

            // سريان لا يلي القائم: رفض.
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.AddFeePlanVersionAsync(
                    created.Plan.Id, Components(1m, 1m),
                    new DateOnly(2027, 7, 1), "محضر 3/2027",
                    null, "مجلس الإدارة",
                    new DateOnly(2027, 6, 20)));
        }

        [Fact]
        public async Task CorrectionNotice_IncreaseCreatesClaim()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var notice = await service
                .IssueFeeCorrectionNoticeAsync(
                    seed.AssociationId, seed.ClaimRowId, 1200m,
                    "أُغفل مكوّن الأسانسير", "المحاسب",
                    new DateOnly(2027, 1, 20));
            Assert.Equal("CN-2027-001", notice.NoticeNumber);
            Assert.Equal(200m, notice.Delta);
            // الإصدار وحده لا يغير المطالبة.
            var claim = await context.Set<Plan4OwnersClaim>()
                .SingleAsync(c => c.Id == seed.ClaimRowId);
            Assert.Equal(1000m, claim.Amount);

            var applied = await service
                .ApplyFeeCorrectionNoticeAsync(notice.Id);
            Assert.Equal(
                Plan4OwnersFeeCorrectionNoticeStatus.Applied,
                applied.Status);
            Assert.NotNull(applied.AppliedClaimRowId);
            var supplementary = await context
                .Set<Plan4OwnersClaim>()
                .SingleAsync(c =>
                    c.Id == applied.AppliedClaimRowId!.Value);
            Assert.Equal(200m, supplementary.Amount);
            Assert.Equal("CN-2027-001", supplementary.ClaimId);
            Assert.Equal(seed.UnitId, supplementary.UnitId);
        }

        [Fact]
        public async Task CorrectionNotice_DecreaseBoundedByUnpaid()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var service = Service(context);
            var notice = await service
                .IssueFeeCorrectionNoticeAsync(
                    seed.AssociationId, seed.ClaimRowId, 700m,
                    "ازدواج مكوّن النظافة", "المحاسب",
                    new DateOnly(2027, 1, 20));
            await service.ApplyFeeCorrectionNoticeAsync(
                notice.Id);
            var claim = await context.Set<Plan4OwnersClaim>()
                .SingleAsync(c => c.Id == seed.ClaimRowId);
            Assert.Equal(700m, claim.Amount);
            var saved = await service
                .ListFeeCorrectionNoticesAsync(seed.AssociationId);
            Assert.Equal(1000m, saved[0].OriginalAmount);
            Assert.Equal(700m, saved[0].CorrectedAmount);

            // إلغاء مطبق مرفوض؛ وإشعار جديد ثم إلغاؤه بسبب.
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => service.CancelFeeCorrectionNoticeAsync(
                    notice.Id, "تراجع"));
            var second = await service
                .IssueFeeCorrectionNoticeAsync(
                    seed.AssociationId, seed.ClaimRowId, 650m,
                    "مراجعة ثانية", "المحاسب",
                    new DateOnly(2027, 1, 25));
            Assert.Equal("CN-2027-002", second.NoticeNumber);
            var cancelled = await service
                .CancelFeeCorrectionNoticeAsync(second.Id,
                    "تبين صحة المبلغ");
            Assert.Equal(
                Plan4OwnersFeeCorrectionNoticeStatus.Cancelled,
                cancelled.Status);
        }

        [Fact]
        public async Task CorrectionNotice_MirrorClaimRejected()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            var mirror = await repository.AddClaimAsync(
                new Plan4OwnersClaim
                {
                    AssociationId = seed.AssociationId,
                    ClaimId = "L42",
                    UnitId = seed.UnitId,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Title = "مرآة مطالبة قائمة",
                    Amount = 300m,
                    DueDate = new DateOnly(2027, 1, 10),
                    IssuedDate = new DateOnly(2027, 1, 1)
                });
            await repository.SaveChangesAsync();
            await Assert.ThrowsAsync<OwnersRepositoryException>(
                () => Service(context)
                    .IssueFeeCorrectionNoticeAsync(
                        seed.AssociationId, mirror.Id, 250m,
                        "تصحيح", "المحاسب",
                        new DateOnly(2027, 1, 20)));
        }

        [Fact]
        public void Migration030000_IsAdditiveOnly()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string migration = File.ReadAllText(Path.Combine(
                dir!.FullName, "Migrations",
                "20261228030000_AddOwnersPeopleFundsFeePlans.cs"));
            foreach (string table in new[]
                     {
                         "Plan4OwnersPeople",
                         "Plan4OwnersUnitOwnerships",
                         "Plan4OwnersFundOpeningRecords",
                         "Plan4OwnersFundAccountLinks",
                         "Plan4OwnersFeePlans",
                         "Plan4OwnersFeePlanVersions",
                         "Plan4OwnersFeePlanComponents",
                         "Plan4OwnersFeeCorrectionNotices"
                     })
                Assert.Contains($"name: \"{table}\"", migration);
            Assert.DoesNotContain("AlterTable", migration);
            Assert.DoesNotContain("DropColumn", migration);
            Assert.DoesNotContain("RenameTable", migration);
            string xaml = File.ReadAllText(Path.Combine(
                dir.FullName, "Views", "Plan4",
                "OwnersUnionSectionContent.xaml"));
            Assert.Contains(
                "Header=\"الأشخاص والملكية وخطط الرسوم\"", xaml);
            Assert.Contains("التحويل لا إيراد", xaml);
        }
    }
}
