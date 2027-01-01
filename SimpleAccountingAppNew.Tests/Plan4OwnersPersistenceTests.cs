using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 3 (حفظ اتحاد الملاك): كيانات الصناديق
    /// والمطالبات والإيصالات والاجتماعات والصيانة ومستودعها.
    /// الاختبار على DbContext اختباري معزول بقاعدة ذاكرة —
    /// لا AppDbContext ولا Migration ولا بيانات حية. أول
    /// اختبار يطابق النموذج مع خطة الحفظ جدولًا بجدول حتى
    /// لا ينحرف الترحيل اللاحق عن المخطط المخطط.
    /// </summary>
    public class Plan4OwnersPersistenceTests
    {
        private sealed class OwnersTestDbContext : DbContext
        {
            public OwnersTestDbContext(
                DbContextOptions<OwnersTestDbContext> options)
                : base(options) { }

            public DbSet<Plan4OwnersAssociation> Associations =>
                Set<Plan4OwnersAssociation>();
            public DbSet<Plan4OwnersUnit> Units =>
                Set<Plan4OwnersUnit>();
            public DbSet<Plan4OwnersFund> Funds =>
                Set<Plan4OwnersFund>();
            public DbSet<Plan4OwnersClaim> Claims =>
                Set<Plan4OwnersClaim>();
            public DbSet<Plan4OwnersReceipt> Receipts =>
                Set<Plan4OwnersReceipt>();
            public DbSet<Plan4OwnersReceiptAllocation> Allocations =>
                Set<Plan4OwnersReceiptAllocation>();
            public DbSet<Plan4OwnersFundExpense> FundExpenses =>
                Set<Plan4OwnersFundExpense>();
            public DbSet<Plan4OwnersFundTransfer> FundTransfers =>
                Set<Plan4OwnersFundTransfer>();
            public DbSet<Plan4OwnersAdvanceRefund> AdvanceRefunds =>
                Set<Plan4OwnersAdvanceRefund>();
            public DbSet<Plan4OwnersAdvanceRefundSource> RefundSources =>
                Set<Plan4OwnersAdvanceRefundSource>();
            public DbSet<Plan4OwnersQuorumRule> QuorumRules =>
                Set<Plan4OwnersQuorumRule>();
            public DbSet<Plan4OwnersMeeting> Meetings =>
                Set<Plan4OwnersMeeting>();
            public DbSet<Plan4OwnersMeetingAgendaItem> AgendaItems =>
                Set<Plan4OwnersMeetingAgendaItem>();
            public DbSet<Plan4OwnersProxyGrant> ProxyGrants =>
                Set<Plan4OwnersProxyGrant>();
            public DbSet<Plan4OwnersMeetingAttendance> Attendances =>
                Set<Plan4OwnersMeetingAttendance>();
            public DbSet<Plan4OwnersResolution> Resolutions =>
                Set<Plan4OwnersResolution>();
            public DbSet<Plan4OwnersResolutionBallot> Ballots =>
                Set<Plan4OwnersResolutionBallot>();
            public DbSet<Plan4OwnersMaintenancePlan> MaintenancePlans =>
                Set<Plan4OwnersMaintenancePlan>();
            public DbSet<Plan4OwnersMaintenanceChecklistItem>
                ChecklistItems =>
                Set<Plan4OwnersMaintenanceChecklistItem>();
            public DbSet<Plan4OwnersMaintenanceCompletion> Completions =>
                Set<Plan4OwnersMaintenanceCompletion>();
            public DbSet<Plan4OwnersMaintenanceCompletionItem>
                CompletionItems =>
                Set<Plan4OwnersMaintenanceCompletionItem>();
            public DbSet<Plan4OwnersWorkOrder> WorkOrders =>
                Set<Plan4OwnersWorkOrder>();

            protected override void OnModelCreating(
                ModelBuilder modelBuilder) =>
                Plan4OwnersModelConfiguration.Configure(modelBuilder);
        }

        private static DbContextOptions<OwnersTestDbContext> Options(
            string? name = null) =>
            new DbContextOptionsBuilder<OwnersTestDbContext>()
                .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
                .Options;

        private sealed record Seed(
            Plan4OwnersAssociation Association,
            Plan4OwnersUnit Unit1,
            Plan4OwnersUnit Unit2);

        private static readonly DateTime FixedNow =
            new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

        private static OwnersRepository Repo(DbContext context) =>
            new(context, () => FixedNow);

        /// <summary>اتحاد بصناديقه الثلاثة ووحدتين، محفوظ وجاهز.</summary>
        private static async Task<Seed> SeedAsync(OwnersRepository repo)
        {
            var association = await repo.AddAssociationAsync(
                new Plan4OwnersAssociation
                {
                    CompanyId = 7,
                    AssociationKey = "TOWER-A",
                    Name = "اتحاد برج أ",
                    ReceiptPrefix = "OWN",
                    FirstReceiptSequence = 1
                });
            await repo.SaveChangesAsync();
            await repo.AddFundAsync(new Plan4OwnersFund
            {
                AssociationId = association.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                OpeningBalance = 1000m
            });
            await repo.AddFundAsync(new Plan4OwnersFund
            {
                AssociationId = association.Id,
                FundKind = Plan4OwnersFundKind.Reserve,
                OpeningBalance = 500m
            });
            await repo.AddFundAsync(new Plan4OwnersFund
            {
                AssociationId = association.Id,
                FundKind = Plan4OwnersFundKind.Deposit,
                OpeningBalance = 0m
            });
            var unit1 = await repo.AddUnitAsync(new Plan4OwnersUnit
            {
                AssociationId = association.Id,
                UnitCode = "U-101",
                UnitLabel = "شقة 101",
                OwnerName = "مالك أول",
                VotingWeight = 1m
            });
            var unit2 = await repo.AddUnitAsync(new Plan4OwnersUnit
            {
                AssociationId = association.Id,
                UnitCode = "U-102",
                VotingWeight = 2m
            });
            await repo.SaveChangesAsync();
            return new Seed(association, unit1, unit2);
        }

        private static async Task<Plan4OwnersClaim> AddClaimAsync(
            OwnersRepository repo, Seed seed, string claimId,
            Plan4OwnersFundKind fund, decimal amount,
            Plan4OwnersUnit? unit = null)
        {
            var claim = await repo.AddClaimAsync(new Plan4OwnersClaim
            {
                AssociationId = seed.Association.Id,
                ClaimId = claimId,
                UnitId = (unit ?? seed.Unit1).Id,
                FundKind = fund,
                Title = $"مطالبة {claimId}",
                Amount = amount,
                DueDate = new DateOnly(2026, 12, 1),
                IssuedDate = new DateOnly(2026, 11, 20)
            });
            await repo.SaveChangesAsync();
            return claim;
        }

        // ---------- مطابقة خطة الحفظ ----------

        [Fact]
        public void Model_MatchesPersistencePlan_OwnersTablesExactly()
        {
            using var context = new OwnersTestDbContext(Options());
            var planTables = Plan4PersistencePlan.Current
                .OfModule(Plan4Module.OwnersUnion);
            var entityTypes = context.Model.GetEntityTypes()
                .Where(e => (e.GetTableName() ?? string.Empty)
                    .StartsWith("Plan4OwnersUnion", StringComparison.Ordinal))
                .ToList();
            Assert.Equal(planTables.Count, entityTypes.Count);

            foreach (var table in planTables)
            {
                var entity = entityTypes.SingleOrDefault(
                    e => e.GetTableName() == table.Name);
                Assert.True(entity != null,
                    $"كيان مفقود لجدول الخطة {table.Name}.");

                // الأعمدة نفسها: لا عمود زائد ولا ناقص.
                Assert.Equal(
                    table.Columns.Select(c => c.Name)
                        .OrderBy(n => n, StringComparer.Ordinal),
                    entity!.GetProperties()
                        .Select(p => p.GetColumnName())
                        .OrderBy(n => n, StringComparer.Ordinal));

                // المفتاح الأساسي نفسه.
                Assert.Equal(table.PrimaryKey,
                    entity.FindPrimaryKey()!.Properties
                        .Select(p => p.GetColumnName()).ToList());

                // الفهارس بأسمائها وأعمدتها وتفرّدها وفلترها.
                foreach (var index in table.Indexes)
                {
                    var actual = entity.GetIndexes().SingleOrDefault(
                        i => i.GetDatabaseName() == index.Name);
                    Assert.True(actual != null,
                        $"فهرس مفقود {index.Name} في {table.Name}.");
                    Assert.Equal(index.Columns,
                        actual!.Properties
                            .Select(p => p.GetColumnName()).ToList());
                    Assert.Equal(index.IsUnique, actual.IsUnique);
                    Assert.Equal(index.Filter, actual.GetFilter());
                }

                // قيود الفحص بأسمائها وتعبيراتها.
                foreach (var check in table.Checks)
                {
                    var actual = entity.GetCheckConstraints()
                        .SingleOrDefault(c => c.Name == check.Name);
                    Assert.True(actual != null,
                        $"قيد فحص مفقود {check.Name} في {table.Name}.");
                    Assert.Equal(check.Expression, actual!.Sql);
                }

                // المفاتيح الخارجية وسلوك حذفها؛ المؤجل للشركات
                // وحده غائب عمدًا حتى يُؤكَّد جدولها الفعلي.
                foreach (var fk in table.ForeignKeys)
                {
                    var actual = entity.GetForeignKeys()
                        .SingleOrDefault(f =>
                            f.GetConstraintName() == fk.Name);
                    if (fk.IsDeferredExternal)
                    {
                        Assert.Null(actual);
                        continue;
                    }
                    Assert.True(actual != null,
                        $"مفتاح خارجي مفقود {fk.Name} في {table.Name}.");
                    Assert.Equal(fk.Columns,
                        actual!.Properties
                            .Select(p => p.GetColumnName()).ToList());
                    Assert.Equal(fk.ReferencedTable,
                        actual.PrincipalEntityType.GetTableName());
                    Assert.Equal(
                        fk.OnDelete switch
                        {
                            Plan4DeleteBehavior.Cascade =>
                                DeleteBehavior.Cascade,
                            Plan4DeleteBehavior.SetNull =>
                                DeleteBehavior.SetNull,
                            _ => DeleteBehavior.Restrict
                        },
                        actual.DeleteBehavior);
                }
            }
        }

        [Fact]
        public void EntityEnums_MatchLogicEnumValues()
        {
            Assert.Equal((int)OwnersFundKind.Operating,
                (int)Plan4OwnersFundKind.Operating);
            Assert.Equal((int)OwnersFundKind.Reserve,
                (int)Plan4OwnersFundKind.Reserve);
            Assert.Equal((int)OwnersFundKind.Deposit,
                (int)Plan4OwnersFundKind.Deposit);
            Assert.Equal((int)OwnersReceiptStatus.Reversed,
                (int)Plan4OwnersReceiptStatus.Reversed);
            Assert.Equal((int)OwnersAllocationSource.Advance,
                (int)Plan4OwnersAllocationSource.Advance);
            Assert.Equal((int)OwnersMeetingStatus.Held,
                (int)Plan4OwnersMeetingStatus.Held);
            Assert.Equal((int)AttendanceMode.ByProxy,
                (int)Plan4OwnersAttendanceMode.ByProxy);
            Assert.Equal((int)OwnersResolutionStatus.Adopted,
                (int)Plan4OwnersResolutionStatus.Adopted);
            Assert.Equal((int)MaintenanceFrequencyUnit.Months,
                (int)Plan4OwnersMaintenanceFrequencyUnit.Months);
            Assert.Equal((int)WorkOrderStatus.Verified,
                (int)Plan4OwnersWorkOrderStatus.Verified);
        }

        // ---------- صناديق ومطالبات وإيصالات ----------

        [Fact]
        public async Task FundsClaimsReceipts_BalanceDerivedFromRows()
        {
            using var context = new OwnersTestDbContext(Options());
            var repo = Repo(context);
            var seed = await SeedAsync(repo);
            var operatingClaim = await AddClaimAsync(repo, seed, "C-OP",
                Plan4OwnersFundKind.Operating, 300m);
            var reserveClaim = await AddClaimAsync(repo, seed, "C-RES",
                Plan4OwnersFundKind.Reserve, 200m);

            // إيصال 600: نقد 300 تشغيل + 100 احتياطي + مقدم 200 تشغيل.
            var receipt = await repo.AddReceiptAsync(
                new Plan4OwnersReceipt
                {
                    AssociationId = seed.Association.Id,
                    Number = "OWN-2026-0001",
                    Sequence = 1,
                    ReceiptYear = 2026,
                    UnitId = seed.Unit1.Id,
                    Amount = 600m,
                    ReceiptDate = new DateOnly(2026, 12, 5),
                    Method = "نقدي",
                    AdvanceFundKind = Plan4OwnersFundKind.Operating,
                    AdvanceOriginalAmount = 200m,
                    IdempotencyKey = "pay-1"
                },
                new[]
                {
                    new Plan4OwnersReceiptAllocation
                    {
                        ClaimId = operatingClaim.Id, Amount = 300m,
                        Source = Plan4OwnersAllocationSource.ReceiptCash,
                        AllocationDate = new DateOnly(2026, 12, 5)
                    },
                    new Plan4OwnersReceiptAllocation
                    {
                        ClaimId = reserveClaim.Id, Amount = 100m,
                        Source = Plan4OwnersAllocationSource.ReceiptCash,
                        AllocationDate = new DateOnly(2026, 12, 5)
                    }
                });
            await repo.SaveChangesAsync();

            var opPosition = await repo.GetClaimPositionAsync(
                operatingClaim.Id);
            Assert.Equal(OwnersClaimStatus.Paid, opPosition.Status);
            Assert.Equal(0m, opPosition.Remaining);
            var resPosition = await repo.GetClaimPositionAsync(
                reserveClaim.Id);
            Assert.Equal(OwnersClaimStatus.PartiallyPaid,
                resPosition.Status);
            Assert.Equal(100m, resPosition.Remaining);

            var operating = await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Operating);
            Assert.Equal(1000m, operating.OpeningBalance);
            Assert.Equal(500m, operating.ReceiptsIn);
            Assert.Equal(1500m, operating.Balance);
            var reserve = await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Reserve);
            Assert.Equal(600m, reserve.Balance);
            Assert.True(reserve.IsRestricted);

            // تطبيق 150 من الدفع المقدم على مطالبة تشغيل لاحقة:
            // لا نقد جديد فلا يتغير رصيد الصندوق.
            var laterClaim = await AddClaimAsync(repo, seed, "C-OP-2",
                Plan4OwnersFundKind.Operating, 150m);
            await repo.ApplyAdvanceAsync(receipt.Id, laterClaim.Id,
                150m, new DateOnly(2026, 12, 20));
            await repo.SaveChangesAsync();
            Assert.Equal(50m, receipt.AdvanceRemaining);
            Assert.Equal(OwnersClaimStatus.Paid,
                (await repo.GetClaimPositionAsync(laterClaim.Id)).Status);
            Assert.Equal(1500m, (await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Operating)).Balance);

            // مصروف وتحويل ورد باقي الدفع المقدم.
            await repo.AddFundExpenseAsync(new Plan4OwnersFundExpense
            {
                AssociationId = seed.Association.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Amount = 200m,
                ExpenseDate = new DateOnly(2026, 12, 21),
                Title = "نظافة"
            });
            await repo.SaveChangesAsync();
            await repo.AddFundTransferAsync(new Plan4OwnersFundTransfer
            {
                AssociationId = seed.Association.Id,
                FromFundKind = Plan4OwnersFundKind.Operating,
                ToFundKind = Plan4OwnersFundKind.Reserve,
                Amount = 300m,
                TransferDate = new DateOnly(2026, 12, 22),
                Reason = "قرار مجلس"
            });
            await repo.SaveChangesAsync();
            await repo.AddAdvanceRefundAsync(
                new Plan4OwnersAdvanceRefund
                {
                    AssociationId = seed.Association.Id,
                    UnitId = seed.Unit1.Id,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Amount = 50m,
                    RefundDate = new DateOnly(2026, 12, 23),
                    Reason = "رد باقي دفع مقدم"
                },
                new[]
                {
                    new Plan4OwnersAdvanceRefundSource
                    {
                        ReceiptId = receipt.Id, Amount = 50m
                    }
                });
            await repo.SaveChangesAsync();

            operating = await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Operating);
            Assert.Equal(950m, operating.Balance);
            Assert.Equal(300m, operating.TransfersOut);
            Assert.Equal(200m, operating.ExpensesOut);
            Assert.Equal(50m, operating.AdvanceRefundsOut);
            reserve = await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Reserve);
            Assert.Equal(900m, reserve.Balance);
            Assert.Equal(0m, receipt.AdvanceRemaining);

            // البحث برقم الإيصال وبمفتاح عدم التكرار.
            Assert.Equal(receipt.Id, (await repo
                .FindReceiptByNumberAsync("OWN-2026-0001"))!.Id);
            Assert.Equal(receipt.Id, (await repo
                .FindReceiptByIdempotencyKeyAsync(
                    seed.Association.Id, "pay-1"))!.Id);
            Assert.Equal(3, (await repo.ListFundBalancesAsync(
                seed.Association.Id)).Count);
        }

        [Fact]
        public async Task ReverseReceipt_ReopensClaimsAndRestoresBalance()
        {
            using var context = new OwnersTestDbContext(Options());
            var repo = Repo(context);
            var seed = await SeedAsync(repo);
            var claim = await AddClaimAsync(repo, seed, "C-1",
                Plan4OwnersFundKind.Operating, 400m);
            var receipt = await repo.AddReceiptAsync(
                new Plan4OwnersReceipt
                {
                    AssociationId = seed.Association.Id,
                    Number = "OWN-2026-0007",
                    Sequence = 7,
                    ReceiptYear = 2026,
                    UnitId = seed.Unit1.Id,
                    Amount = 500m,
                    ReceiptDate = new DateOnly(2026, 12, 5),
                    AdvanceFundKind = Plan4OwnersFundKind.Operating,
                    AdvanceOriginalAmount = 100m
                },
                new[]
                {
                    new Plan4OwnersReceiptAllocation
                    {
                        ClaimId = claim.Id, Amount = 400m,
                        Source = Plan4OwnersAllocationSource.ReceiptCash,
                        AllocationDate = new DateOnly(2026, 12, 5)
                    }
                });
            await repo.SaveChangesAsync();
            Assert.Equal(1500m, (await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Operating)).Balance);

            await repo.ReverseReceiptAsync(receipt.Id, "OWN-REV-1",
                new DateOnly(2026, 12, 10), "شيك مرتجع");
            await repo.SaveChangesAsync();

            var position = await repo.GetClaimPositionAsync(claim.Id);
            Assert.Equal(OwnersClaimStatus.Open, position.Status);
            Assert.Equal(400m, position.Remaining);
            var balance = await repo.ComputeFundBalanceAsync(
                seed.Association.Id, OwnersFundKind.Operating);
            Assert.Equal(500m, balance.ReceiptsIn);
            Assert.Equal(500m, balance.ReversalsOut);
            Assert.Equal(1000m, balance.Balance);
            Assert.Equal(0m, receipt.AdvanceRemaining);
            Assert.All(await repo.ListAllocationsForClaimAsync(claim.Id),
                a => Assert.True(a.IsReversed));

            // عكس ثانٍ مرفوض، ورقم الإيصال لا يُعاد استخدامه.
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.ReverseReceiptAsync(receipt.Id, "OWN-REV-2",
                    new DateOnly(2026, 12, 11), "تكرار"));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddReceiptAsync(new Plan4OwnersReceipt
                {
                    AssociationId = seed.Association.Id,
                    Number = "OWN-2026-0007",
                    Sequence = 8,
                    ReceiptYear = 2026,
                    UnitId = seed.Unit1.Id,
                    Amount = 100m,
                    ReceiptDate = new DateOnly(2026, 12, 12),
                    AdvanceFundKind = Plan4OwnersFundKind.Operating,
                    AdvanceOriginalAmount = 100m
                }, Array.Empty<Plan4OwnersReceiptAllocation>()));
        }

        [Fact]
        public async Task Guards_DuplicatesDepositAndRestrictedBalance()
        {
            using var context = new OwnersTestDbContext(Options());
            var repo = Repo(context);
            var seed = await SeedAsync(repo);

            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddAssociationAsync(new Plan4OwnersAssociation
                {
                    CompanyId = 7, AssociationKey = "TOWER-A",
                    Name = "مكرر", ReceiptPrefix = "OWN"
                }));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddUnitAsync(new Plan4OwnersUnit
                {
                    AssociationId = seed.Association.Id,
                    UnitCode = "U-101", VotingWeight = 1m
                }));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddUnitAsync(new Plan4OwnersUnit
                {
                    AssociationId = seed.Association.Id,
                    UnitCode = "U-103", VotingWeight = 1m,
                    IsEligibleToVote = false
                }));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddFundAsync(new Plan4OwnersFund
                {
                    AssociationId = seed.Association.Id,
                    FundKind = Plan4OwnersFundKind.Reserve,
                    OpeningBalance = -1m
                }));

            // الوديعة لا تُصرف ولا تُحوَّل، والمقيّد لا يُسلب.
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddFundExpenseAsync(new Plan4OwnersFundExpense
                {
                    AssociationId = seed.Association.Id,
                    FundKind = Plan4OwnersFundKind.Deposit,
                    Amount = 10m,
                    ExpenseDate = new DateOnly(2026, 12, 5),
                    Title = "مصروف وديعة"
                }));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddFundTransferAsync(new Plan4OwnersFundTransfer
                {
                    AssociationId = seed.Association.Id,
                    FromFundKind = Plan4OwnersFundKind.Deposit,
                    ToFundKind = Plan4OwnersFundKind.Operating,
                    Amount = 10m,
                    TransferDate = new DateOnly(2026, 12, 5),
                    Reason = "تحويل وديعة"
                }));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddFundExpenseAsync(new Plan4OwnersFundExpense
                {
                    AssociationId = seed.Association.Id,
                    FundKind = Plan4OwnersFundKind.Reserve,
                    Amount = 501m,
                    ExpenseDate = new DateOnly(2026, 12, 5),
                    Title = "فوق رصيد الاحتياطي"
                }));

            // إيصال توزيعه ناقص، ومطالبة عليها سداد لا تُلغى.
            var claim = await AddClaimAsync(repo, seed, "C-G",
                Plan4OwnersFundKind.Operating, 100m);
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddReceiptAsync(new Plan4OwnersReceipt
                {
                    AssociationId = seed.Association.Id,
                    Number = "OWN-2026-0090",
                    Sequence = 90, ReceiptYear = 2026,
                    UnitId = seed.Unit1.Id, Amount = 100m,
                    ReceiptDate = new DateOnly(2026, 12, 5),
                    AdvanceFundKind = Plan4OwnersFundKind.Operating
                }, Array.Empty<Plan4OwnersReceiptAllocation>()));
            var receipt = await repo.AddReceiptAsync(
                new Plan4OwnersReceipt
                {
                    AssociationId = seed.Association.Id,
                    Number = "OWN-2026-0091",
                    Sequence = 91, ReceiptYear = 2026,
                    UnitId = seed.Unit1.Id, Amount = 100m,
                    ReceiptDate = new DateOnly(2026, 12, 5),
                    AdvanceFundKind = Plan4OwnersFundKind.Operating,
                    IdempotencyKey = "pay-g"
                },
                new[]
                {
                    new Plan4OwnersReceiptAllocation
                    {
                        ClaimId = claim.Id, Amount = 100m,
                        Source = Plan4OwnersAllocationSource.ReceiptCash,
                        AllocationDate = new DateOnly(2026, 12, 5)
                    }
                });
            await repo.SaveChangesAsync();
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.CancelClaimAsync(claim.Id, "إلغاء بعد سداد"));
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.AddReceiptAsync(new Plan4OwnersReceipt
                {
                    AssociationId = seed.Association.Id,
                    Number = "OWN-2026-0092",
                    Sequence = 92, ReceiptYear = 2026,
                    UnitId = seed.Unit1.Id, Amount = 50m,
                    ReceiptDate = new DateOnly(2026, 12, 6),
                    AdvanceFundKind = Plan4OwnersFundKind.Operating,
                    AdvanceOriginalAmount = 50m,
                    IdempotencyKey = "pay-g"
                }, Array.Empty<Plan4OwnersReceiptAllocation>()));
            Assert.NotNull(receipt);
        }

        // ---------- اجتماعات وحوكمة ----------

        [Fact]
        public async Task Meetings_ProxiesAttendanceResolutions_RoundTrip()
        {
            using var context = new OwnersTestDbContext(Options());
            var repo = Repo(context);
            var seed = await SeedAsync(repo);

            var rule = await repo.AddQuorumRuleAsync(
                new Plan4OwnersQuorumRule
                {
                    AssociationId = seed.Association.Id,
                    FirstCallFraction = 0.5m,
                    SecondCallFraction = 0.25m,
                    Basis = Plan4OwnersQuorumBasis.Units,
                    MinimumNoticeDays = 15,
                    EffectiveFrom = new DateOnly(2026, 1, 1)
                });
            await repo.SaveChangesAsync();
            Assert.Equal(rule.Id, (await repo.GetCurrentQuorumRuleAsync(
                seed.Association.Id, new DateOnly(2026, 12, 1)))!.Id);
            Assert.Null(await repo.GetCurrentQuorumRuleAsync(
                seed.Association.Id, new DateOnly(2025, 12, 1)));

            var meeting = await repo.AddMeetingAsync(
                new Plan4OwnersMeeting
                {
                    AssociationId = seed.Association.Id,
                    QuorumRuleId = rule.Id,
                    Title = "جمعية عادية",
                    Kind = Plan4OwnersMeetingKind.Ordinary,
                    CallNumber = 1,
                    ScheduledAtUtc = new DateTime(
                        2027, 1, 15, 17, 0, 0, DateTimeKind.Utc),
                    NoticeSentOn = new DateOnly(2026, 12, 27),
                    Status = Plan4OwnersMeetingStatus.NoticeSent
                },
                new[]
                {
                    new Plan4OwnersMeetingAgendaItem
                        { SortOrder = 1, ItemText = "اعتماد الميزانية" },
                    new Plan4OwnersMeetingAgendaItem
                        { SortOrder = 2, ItemText = "خطة الصيانة" }
                });
            await repo.SaveChangesAsync();

            var proxy = await repo.AddProxyGrantAsync(
                new Plan4OwnersProxyGrant
                {
                    GrantorUnitId = seed.Unit2.Id,
                    HolderKey = "holder-1",
                    HolderName = "مالك أول",
                    HolderUnitId = seed.Unit1.Id,
                    IssuedOn = new DateOnly(2026, 12, 27),
                    ValidFrom = new DateOnly(2026, 12, 27),
                    MeetingId = meeting.Id
                });
            await repo.SaveChangesAsync();

            await repo.RecordAttendanceAsync(
                new Plan4OwnersMeetingAttendance
                {
                    MeetingId = meeting.Id, UnitId = seed.Unit1.Id,
                    Mode = Plan4OwnersAttendanceMode.InPerson
                });
            await repo.RecordAttendanceAsync(
                new Plan4OwnersMeetingAttendance
                {
                    MeetingId = meeting.Id, UnitId = seed.Unit2.Id,
                    Mode = Plan4OwnersAttendanceMode.ByProxy,
                    ProxyId = proxy.Id
                });
            await repo.SaveChangesAsync();
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.RecordAttendanceAsync(
                    new Plan4OwnersMeetingAttendance
                    {
                        MeetingId = meeting.Id, UnitId = seed.Unit1.Id,
                        Mode = Plan4OwnersAttendanceMode.Remote
                    }));

            var resolution = await repo.AddResolutionAsync(
                new Plan4OwnersResolution
                {
                    MeetingId = meeting.Id,
                    Title = "اعتماد الميزانية",
                    ResolutionText = "تُعتمد ميزانية 2027 كما عُرضت.",
                    RequiredFraction = 0.5m,
                    Denominator =
                        Plan4OwnersResolutionDenominator
                            .VotesCastExcludingAbstain,
                    Comparison =
                        Plan4OwnersThresholdComparison.StrictlyGreater,
                    Status = Plan4OwnersResolutionStatus.Proposed
                });
            await repo.SaveChangesAsync();
            await repo.RecordBallotAsync(new Plan4OwnersResolutionBallot
            {
                ResolutionId = resolution.Id, UnitId = seed.Unit1.Id,
                Choice = Plan4OwnersBallotChoice.For
            });
            await repo.RecordBallotAsync(new Plan4OwnersResolutionBallot
            {
                ResolutionId = resolution.Id, UnitId = seed.Unit2.Id,
                Choice = Plan4OwnersBallotChoice.For, ProxyId = proxy.Id
            });
            await repo.SaveChangesAsync();
            await Assert.ThrowsAsync<OwnersRepositoryException>(() =>
                repo.RecordBallotAsync(new Plan4OwnersResolutionBallot
                {
                    ResolutionId = resolution.Id, UnitId = seed.Unit1.Id,
                    Choice = Plan4OwnersBallotChoice.Against
                }));

            Assert.Single(await repo.ListMeetingsAsync(
                seed.Association.Id));
            Assert.Single(await repo.ListResolutionsAsync(meeting.Id));
            Assert.Equal(2, (await repo.ListBallotsAsync(
                resolution.Id)).Count);
        }

        // ---------- صيانة وأوامر شغل وإعادة تحميل ----------

        [Fact]
        public async Task Maintenance_WorkOrders_AndReloadFromDatabase()
        {
            var options = Options();
            long associationId, planId, workOrderId;
            using (var context = new OwnersTestDbContext(options))
            {
                var repo = Repo(context);
                var seed = await SeedAsync(repo);
                associationId = seed.Association.Id;

                var plan = await repo.AddMaintenancePlanAsync(
                    new Plan4OwnersMaintenancePlan
                    {
                        AssociationId = associationId,
                        AssetName = "أسانسير أ",
                        TaskTitle = "فحص شهري",
                        FrequencyUnit =
                            Plan4OwnersMaintenanceFrequencyUnit.Months,
                        IntervalCount = 1,
                        AnchorDate = new DateOnly(2026, 1, 1),
                        Policy = Plan4OwnersMaintenanceReschedulePolicy
                            .FixedSchedule,
                        GraceDays = 5,
                        LeadAlertDays = 7,
                        EstimatedCost = 800m,
                        ResponsibleName = "شركة الصيانة"
                    },
                    new[]
                    {
                        new Plan4OwnersMaintenanceChecklistItem
                        {
                            SortOrder = 1, ItemText = "فحص الكابينة"
                        },
                        new Plan4OwnersMaintenanceChecklistItem
                        {
                            SortOrder = 2, ItemText = "فحص البئر",
                            IsRequired = false
                        }
                    });
                await repo.SaveChangesAsync();
                planId = plan.Id;
                var checklist = context.ChecklistItems
                    .Where(x => x.PlanId == planId)
                    .OrderBy(x => x.SortOrder).ToList();

                await repo.RecordMaintenanceCompletionAsync(
                    new Plan4OwnersMaintenanceCompletion
                    {
                        PlanId = planId,
                        CompletedOn = new DateOnly(2026, 12, 1),
                        ActualCost = 750m,
                        PerformedBy = "فني الشركة"
                    },
                    checklist.Select(item =>
                        new Plan4OwnersMaintenanceCompletionItem
                        {
                            ChecklistItemId = item.Id,
                            IsCompleted = true
                        }).ToList());
                await repo.SaveChangesAsync();
                Assert.Equal(new DateOnly(2026, 12, 1),
                    plan.LastCompletedOn);

                // تنفيذ أقدم يُسجل متأخرًا لا يُرجع آخر تنفيذ.
                await repo.RecordMaintenanceCompletionAsync(
                    new Plan4OwnersMaintenanceCompletion
                    {
                        PlanId = planId,
                        CompletedOn = new DateOnly(2026, 11, 1)
                    });
                await repo.SaveChangesAsync();
                Assert.Equal(new DateOnly(2026, 12, 1),
                    plan.LastCompletedOn);
                Assert.Equal(2, (await repo
                    .ListMaintenanceCompletionsAsync(planId)).Count);

                var workOrder = await repo.AddWorkOrderAsync(
                    new Plan4OwnersWorkOrder
                    {
                        AssociationId = associationId,
                        Title = "إصلاح مضخة",
                        Source = Plan4OwnersWorkOrderSource
                            .PreventiveMaintenance,
                        SourceReferenceId = planId,
                        Priority = Plan4OwnersWorkOrderPriority.High,
                        Status = Plan4OwnersWorkOrderStatus.New,
                        DueAtUtc = new DateTime(
                            2026, 12, 30, 9, 0, 0, DateTimeKind.Utc),
                        EstimatedCost = 1200m
                    });
                await repo.SaveChangesAsync();
                workOrderId = workOrder.Id;
                var versionBefore = workOrder.RowVersion;
                await repo.SetWorkOrderStatusAsync(workOrderId,
                    Plan4OwnersWorkOrderStatus.InProgress);
                await repo.SaveChangesAsync();
                Assert.True(workOrder.RowVersion > versionBefore);
            }

            // سياق جديد على نفس القاعدة يرى المحفوظ كله.
            using (var context = new OwnersTestDbContext(options))
            {
                var repo = Repo(context);
                var plans = await repo.ListMaintenancePlansAsync(
                    associationId, activeOnly: true);
                Assert.Single(plans);
                Assert.Equal(new DateOnly(2026, 12, 1),
                    plans[0].LastCompletedOn);
                var open = await repo.ListWorkOrdersAsync(
                    associationId, openOnly: true);
                Assert.Single(open);
                Assert.Equal(Plan4OwnersWorkOrderStatus.InProgress,
                    open[0].Status);
                Assert.Equal(3, (await repo.ListFundBalancesAsync(
                    associationId)).Count);
                Assert.Equal(2, (await repo.ListUnitsAsync(
                    associationId)).Count);
            }
        }
    }
}
