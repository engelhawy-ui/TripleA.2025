using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمتا 59/60 (اتحاد الملاك): اجتماعات وأصول
    /// مشتركة وصيانة مرتبطة بأصل مستعملة داخل القسم،
    /// وصلاحيات قسم مفروضة في الخدمة، وقيود ظلية بأبعاد
    /// اتحاد×صندوق، وجسر أتعاب إدارة وحيد. اختبارات رفض
    /// صريحة لكل حارس. حفظ EF على قاعدة ذاكرة معزولة —
    /// لا بيانات حقيقية ولا نشر ولا بناء في هذه الموجة.
    /// </summary>
    public class Plan4OwnersGovernanceShadowTests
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
                Plan4OwnersAssetsShadowModelConfiguration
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
                modelBuilder.Entity<Plan4OwnersAsset>();
                modelBuilder
                    .Entity<Plan4OwnersManagementFeeBridge>();
            }
        }

        private static TestDbContext NewContext() =>
            new(new DbContextOptionsBuilder<TestDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private sealed class RestoreUser : IDisposable
        {
            private readonly User? _previous;
            public RestoreUser(UserRole? role)
            {
                _previous = CurrentUser.LoggedInUser;
                CurrentUser.LoggedInUser = role.HasValue
                    ? new User
                    {
                        Id = 99, Username = "test",
                        Role = role.Value
                    }
                    : null;
            }
            public void Dispose() =>
                CurrentUser.LoggedInUser = _previous;
        }

        private static async Task<long> SeedAsync(
            TestDbContext context, string key = "test-59-60")
        {
            var repository = new OwnersRepository(context);
            var association = await repository.AddAssociationAsync(
                new Plan4OwnersAssociation
                {
                    CompanyId = 1,
                    AssociationKey = key,
                    Name = "اتحاد اختبار",
                    ReceiptPrefix = "OU",
                    FirstReceiptSequence = 1,
                    IsActive = true
                });
            await repository.SaveChangesAsync();
            foreach (var (kind, opening) in new[]
            {
                (Plan4OwnersFundKind.Operating, 10000m),
                (Plan4OwnersFundKind.Reserve, 5000m),
                (Plan4OwnersFundKind.Deposit, 3000m)
            })
                await repository.AddFundAsync(
                    new Plan4OwnersFund
                    {
                        AssociationId = association.Id,
                        FundKind = kind,
                        OpeningBalance = opening
                    });
            var unit = await repository.AddUnitAsync(
                new Plan4OwnersUnit
                {
                    AssociationId = association.Id,
                    UnitCode = "101",
                    OwnerName = "مالك أول",
                    VotingWeight = 100m
                });
            await repository.SaveChangesAsync();
            var claim = await repository.AddClaimAsync(
                new Plan4OwnersClaim
                {
                    AssociationId = association.Id,
                    ClaimId = "C-1",
                    UnitId = unit.Id,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Title = "صيانة يناير",
                    Amount = 1000m,
                    DueDate = new DateOnly(2027, 1, 10),
                    IssuedDate = new DateOnly(2027, 1, 1)
                });
            await repository.SaveChangesAsync();
            context.Set<Plan4OwnersReceiptAllocation>().Add(
                new Plan4OwnersReceiptAllocation
                {
                    ReceiptId = 1,
                    ClaimId = claim.Id,
                    Amount = 400m,
                    Source =
                        Plan4OwnersAllocationSource.ReceiptCash,
                    AllocationDate = new DateOnly(2027, 1, 5)
                });
            await context.SaveChangesAsync();
            await repository.AddFundExpenseAsync(
                new Plan4OwnersFundExpense
                {
                    AssociationId = association.Id,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Amount = 250m,
                    ExpenseDate = new DateOnly(2027, 1, 6),
                    Title = "نظافة"
                });
            await repository.SaveChangesAsync();
            return association.Id;
        }

        private static Plan4OwnersMaintenancePlan Plan(
            long associationId) => new()
        {
            AssociationId = associationId,
            AssetName = "يُستبدل من الأصل",
            TaskTitle = "فحص دوري",
            FrequencyUnit =
                Plan4OwnersMaintenanceFrequencyUnit.Months,
            IntervalCount = 1,
            AnchorDate = new DateOnly(2027, 2, 1),
            Policy =
                Plan4OwnersMaintenanceReschedulePolicy
                    .FixedSchedule,
            GraceDays = 0,
            LeadAlertDays = 7,
            IsActive = true
        };

        // ---------- 59: أصول واجتماعات وصيانة ----------

        [Fact]
        public async Task Assets_Meeting_AndLinkedMaintenance_UsedInSection()
        {
            using var context = NewContext();
            long associationId = await SeedAsync(context);
            var service =
                new OwnersSectionGovernanceShadowService(context);
            var asset = await service.AddAssetAsync(
                associationId, "LIFT-A", "أسانسير أ",
                "أسانسير", "مدخل أ");
            var plan = await service
                .AddMaintenancePlanForAssetAsync(
                    asset.Id, Plan(associationId));
            Assert.Equal(asset.Id, plan.AssetId);
            Assert.Equal("أسانسير أ", plan.AssetName);
            var meeting = await service.CreateMeetingAsync(
                new Plan4OwnersMeeting
                {
                    AssociationId = associationId,
                    Title = "جمعية عمومية",
                    Kind = Plan4OwnersMeetingKind.Ordinary,
                    CallNumber = 1,
                    ScheduledAtUtc = new DateTime(
                        2027, 2, 1, 17, 0, 0,
                        DateTimeKind.Utc),
                    NoticeSentOn = new DateOnly(2027, 1, 15),
                    Status = Plan4OwnersMeetingStatus.NoticeSent
                },
                new[]
                {
                    new Plan4OwnersMeetingAgendaItem
                    {
                        SortOrder = 1,
                        ItemText = "اعتماد الميزانية"
                    }
                });
            Assert.True(meeting.Id > 0);
            Assert.Single(await service.ListAssetsAsync(
                associationId));
            Assert.Single(await service.ListMeetingsAsync(
                associationId));
        }

        [Fact]
        public async Task Assets_DuplicateCrossAssociationRetired_Rejected()
        {
            using var context = NewContext();
            long associationId = await SeedAsync(context);
            long otherId = await SeedAsync(context, "other-59");
            var service =
                new OwnersSectionGovernanceShadowService(context);
            var asset = await service.AddAssetAsync(
                associationId, "PUMP-1", "مضخات المياه");
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.AddAssetAsync(
                    associationId, "PUMP-1", "مضخات أخرى"));
            // أصل اتحاد آخر لا يرتبط بخطة هذا الاتحاد.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.AddMaintenancePlanForAssetAsync(
                    asset.Id, Plan(otherId)));
            var plan = await service
                .AddMaintenancePlanForAssetAsync(
                    asset.Id, Plan(associationId));
            // تقاعد مع خطة مفعّلة مرفوض.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.RetireAssetAsync(
                    asset.Id, "استبدال", new DateOnly(2027, 3, 1)));
            plan.IsActive = false;
            await context.SaveChangesAsync();
            await service.RetireAssetAsync(
                asset.Id, "استبدال بمضخات جديدة",
                new DateOnly(2027, 3, 1));
            // خطة جديدة على متقاعد مرفوضة، وتقاعد ثانٍ مرفوض.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.AddMaintenancePlanForAssetAsync(
                    asset.Id, Plan(associationId)));
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.RetireAssetAsync(
                    asset.Id, "مرة أخرى",
                    new DateOnly(2027, 3, 2)));
        }

        // ---------- 60: صلاحيات في الخدمة ----------

        [Theory]
        [InlineData(UserRole.Admin, true)]
        [InlineData(UserRole.Manager, true)]
        [InlineData(UserRole.Accountant, false)]
        [InlineData(UserRole.Employee, false)]
        [InlineData(UserRole.Viewer, false)]
        public void Access_ApproveOwnersUnion_AdminManagerOnly(
            UserRole role, bool expected) =>
            Assert.Equal(expected, OwnersSectionAccess.Can(
                role, OwnersSectionAction.Approve));

        [Fact]
        public async Task ServicePermissions_RejectInsufficientRoles()
        {
            using var context = NewContext();
            long associationId = await SeedAsync(context);
            var service =
                new OwnersSectionGovernanceShadowService(context);
            using (new RestoreUser(UserRole.Viewer))
            {
                var ex = await Assert
                    .ThrowsAsync<PermissionDeniedException>(
                        () => service.AddAssetAsync(
                            associationId, "GEN-1", "مولد"));
                Assert.Equal(AppPermission.Create, ex.Permission);
                await Assert
                    .ThrowsAsync<PermissionDeniedException>(
                        () => service.ListAssetsAsync(
                            associationId));
            }
            using (new RestoreUser(UserRole.Employee))
            {
                // موظف بلا سجلات مالية: عرض القسم مرفوض خدميًا.
                await Assert
                    .ThrowsAsync<PermissionDeniedException>(
                        () => service.ListMeetingsAsync(
                            associationId));
            }
            using (new RestoreUser(UserRole.Accountant))
            {
                // محاسب يضيف لكن اعتماد الجسر ليس له.
                await service.AddAssetAsync(
                    associationId, "GEN-1", "مولد");
                var ex = await Assert
                    .ThrowsAsync<PermissionDeniedException>(
                        () => service
                            .RecordManagementFeeBridgeAsync(
                                associationId,
                                OwnersFundKind.Operating,
                                "2027-01", 500m,
                                new DateOnly(2027, 1, 31)));
                Assert.Equal(
                    AppPermission.ApproveOwnersUnion,
                    ex.Permission);
            }
            using (new RestoreUser(null))
            {
                // جسر بلا جلسة مرفوض دائمًا.
                await Assert
                    .ThrowsAsync<PermissionDeniedException>(
                        () => service
                            .RecordManagementFeeBridgeAsync(
                                associationId,
                                OwnersFundKind.Operating,
                                "2027-01", 500m,
                                new DateOnly(2027, 1, 31)));
            }
            Assert.Empty(await service
                .ListManagementFeeBridgesAsync(associationId));
        }

        // ---------- 60: قيد ظلي اتحاد×صندوق ----------

        [Fact]
        public void ShadowEntry_DimensionsBalancedAndControlAccounts()
        {
            var entry = OwnersShadowEntryBuilder.ClaimIssued(
                7, OwnersFundKind.Reserve, "OWNERS-CLAIM-9",
                new DateOnly(2027, 1, 1), 1200m, "احتياطي");
            Assert.True(entry.IsBalanced);
            Assert.Equal(GlSubledgerModule.OwnersUnion,
                entry.SourceModule);
            Assert.All(entry.Lines, line =>
            {
                Assert.Equal("OWNERS-ASSOC-7",
                    line.EffectiveDimensions.AssociationRef);
                Assert.Equal("FUND-RESERVE",
                    line.EffectiveDimensions.FundRef);
            });
            var chart = GlChartOfAccounts.DefaultProposedChart();
            foreach (string code in new[] { "1110", "1111", "2105" })
            {
                var account = chart.Find(code);
                Assert.NotNull(account);
                Assert.True(account!.IsControl);
                Assert.Equal(GlSubledgerModule.OwnersUnion,
                    account.ControlModule);
                Assert.True(account.RequiredDimensions.HasFlag(
                    GlDimensionRequirement.Association));
                Assert.True(account.RequiredDimensions.HasFlag(
                    GlDimensionRequirement.Fund));
            }
            // قيد يدوي على رقابي الاتحاد مرفوض، ونقص بُعد
            // الصندوق مرفوض من تحقق GL نفسه.
            var manual = GlJournalEntry.CreateManual(
                "M-1", new DateOnly(2027, 1, 1), "يدوي",
                new[]
                {
                    GlJournalLine.DebitLine("1110", 100m,
                        new GlDimensions(
                            AssociationRef: "OWNERS-ASSOC-7",
                            FundRef: "FUND-OPERATING")),
                    GlJournalLine.CreditLine("4105", 100m,
                        new GlDimensions(
                            AssociationRef: "OWNERS-ASSOC-7",
                            FundRef: "FUND-OPERATING"))
                });
            Assert.Contains(manual.Validate(chart),
                e => e.Contains("رقابي"));
            var missingFund = GlJournalEntry.CreateFromSubledger(
                "SH-X", new DateOnly(2027, 1, 1), "ناقص",
                GlSubledgerModule.OwnersUnion, "X",
                new[]
                {
                    GlJournalLine.DebitLine("1110", 100m,
                        new GlDimensions(
                            AssociationRef: "OWNERS-ASSOC-7")),
                    GlJournalLine.CreditLine("2105", 100m,
                        new GlDimensions(
                            AssociationRef: "OWNERS-ASSOC-7"))
                });
            Assert.Contains(missingFund.Validate(chart),
                e => e.Contains("صندوق الاتحاد"));
        }

        [Fact]
        public void ShadowBuilder_RejectsBadInputs()
        {
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersShadowEntryBuilder.ClaimIssued(
                    0, OwnersFundKind.Operating, "X",
                    new DateOnly(2027, 1, 1), 100m, "t"));
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersShadowEntryBuilder.ClaimIssued(
                    1, OwnersFundKind.Operating, "X",
                    new DateOnly(2027, 1, 1), 0m, "t"));
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersShadowEntryBuilder.ClaimIssued(
                    1, OwnersFundKind.Operating, "X",
                    new DateOnly(2027, 1, 1), 100.001m, "t"));
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersShadowEntryBuilder.ManagementFeeBridge(
                    1, OwnersFundKind.Deposit, "2027-01",
                    new DateOnly(2027, 1, 31), 100m));
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersShadowEntryBuilder.ManagementFeeBridge(
                    1, OwnersFundKind.Operating, "2027-13",
                    new DateOnly(2027, 1, 31), 100m));
        }

        [Fact]
        public async Task BuildFundShadow_FromSavedRows_AllDimensioned()
        {
            using var context = NewContext();
            long associationId = await SeedAsync(context);
            var service =
                new OwnersSectionGovernanceShadowService(context);
            var entries = await service
                .BuildFundShadowEntriesAsync(
                    associationId, OwnersFundKind.Operating,
                    new DateOnly(2027, 1, 1),
                    new DateOnly(2027, 1, 31));
            // مطالبة 1000 + تحصيل 400 + مصروف 250.
            Assert.Equal(3, entries.Count);
            Assert.Equal(1650m, entries.Sum(e => e.TotalDebit));
            Assert.Equal(1650m, entries.Sum(e => e.TotalCredit));
            Assert.All(entries.SelectMany(e => e.Lines), line =>
            {
                Assert.Equal(
                    OwnersShadowEntryBuilder.AssociationRef(
                        associationId),
                    line.EffectiveDimensions.AssociationRef);
                Assert.Equal("FUND-OPERATING",
                    line.EffectiveDimensions.FundRef);
            });
            // صندوق آخر بلا حركات: فارغ صادق لا مخترع.
            Assert.Empty(await service
                .BuildFundShadowEntriesAsync(
                    associationId, OwnersFundKind.Reserve,
                    new DateOnly(2027, 1, 1),
                    new DateOnly(2027, 1, 31)));
        }

        // ---------- 60: جسر أتعاب إدارة وحيد ----------

        [Fact]
        public async Task ManagementFeeBridge_SingleAndRejectsDuplicates()
        {
            using var context = NewContext();
            long associationId = await SeedAsync(context);
            var service =
                new OwnersSectionGovernanceShadowService(context);
            var repository = new OwnersRepository(context);
            decimal before = (await repository
                .ComputeFundBalanceAsync(
                    associationId, OwnersFundKind.Operating))
                .Balance;
            using var manager = new RestoreUser(UserRole.Manager);
            var result = await service
                .RecordManagementFeeBridgeAsync(
                    associationId, OwnersFundKind.Operating,
                    "2027-01", 700m, new DateOnly(2027, 1, 31),
                    "مدير المكتب");
            Assert.True(result.ShadowEntry.IsBalanced);
            Assert.Contains(result.ShadowEntry.Lines,
                l => l.AccountCode == "4105" && l.Credit == 700m);
            Assert.Contains(result.ShadowEntry.Lines,
                l => l.AccountCode == "2105" && l.Debit == 700m);
            decimal after = (await repository
                .ComputeFundBalanceAsync(
                    associationId, OwnersFundKind.Operating))
                .Balance;
            Assert.Equal(before - 700m, after);
            Assert.True(result.Bridge.FundExpenseId > 0);
            // تكرار الفترة نفسها مرفوض — الجسر وحيد.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.RecordManagementFeeBridgeAsync(
                    associationId, OwnersFundKind.Operating,
                    "2027-01", 100m, new DateOnly(2027, 1, 31)));
            // فوق رصيد الصندوق مرفوض، ومن الوديعة مرفوض.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.RecordManagementFeeBridgeAsync(
                    associationId, OwnersFundKind.Reserve,
                    "2027-01", 999999m,
                    new DateOnly(2027, 1, 31)));
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => service.RecordManagementFeeBridgeAsync(
                    associationId, OwnersFundKind.Deposit,
                    "2027-01", 100m, new DateOnly(2027, 1, 31)));
            Assert.Single(await service
                .ListManagementFeeBridgesAsync(associationId));
        }

        [Fact]
        public async Task ManagementFee_AsGenericExpense_Rejected()
        {
            using var context = NewContext();
            long associationId = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            var ex = await Assert
                .ThrowsAsync<OwnersRepositoryException>(
                    () => repository.AddFundExpenseAsync(
                        new Plan4OwnersFundExpense
                        {
                            AssociationId = associationId,
                            FundKind =
                                Plan4OwnersFundKind.Operating,
                            Amount = 500m,
                            ExpenseDate =
                                new DateOnly(2027, 1, 31),
                            Title = "أتعاب إدارة شهرية"
                        }));
            Assert.Contains("جسر أتعاب الإدارة", ex.Message);
        }

        // ---------- 59/60 مستعملة داخل القسم (عقد الشاشة) ----------

        [Fact]
        public void Section_UsesAssetsBridgeAndShadow()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName,
                    "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string xaml = File.ReadAllText(Path.Combine(
                dir!.FullName, "Views", "Plan4",
                "OwnersUnionSectionContent.xaml"));
            string code = File.ReadAllText(Path.Combine(
                dir.FullName, "Views", "Plan4",
                "OwnersUnionSectionContent.xaml.cs"));
            foreach (string name in new[]
            {
                "AssetsGrid", "AssetsEmptyText", "AssetCodeBox",
                "PlanAssetCombo", "BridgeFundCombo",
                "BridgePeriodBox", "BridgeAmountBox",
                "ShadowSummaryText", "BridgesSummaryText"
            })
                Assert.Contains($"x:Name=\"{name}\"", xaml);
            foreach (string api in new[]
            {
                "OwnersSectionGovernanceShadowService",
                "AddAssetAsync", "RetireAssetAsync",
                "AddMaintenancePlanForAssetAsync",
                "CreateMeetingAsync",
                "RecordManagementFeeBridgeAsync",
                "BuildFundShadowEntriesAsync",
                "ListAssetsAsync",
                "ListManagementFeeBridgesAsync"
            })
                Assert.Contains(api, code);
        }
    }
}
