using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 57–60 (إكمال): رفض الصلاحيات في
    /// الخدمة نفسها لا الواجهة. عضو مجلس مرتبط باتحاد
    /// واحد: قراءة اتحاده فقط حتى عبر المستودع مباشرة
    /// وبمعرّفات كيانات مفردة (اجتماع/قرار/مطالبة/
    /// إيصال/خطة صيانة/حساب بنكي)، وكل كتابة مرفوضة
    /// بما فيها حفظ المستودع وحفظ أزواج المطابقة
    /// البنكية. عارض/موظف بلا سجلات مالية مرفوضان من
    /// عرض القسم، ومحاسب بلا اعتماد مرفوض من الاعتماد.
    /// قاعدة مؤقتة وبيانات اصطناعية فقط — لا بناء هنا.
    /// </summary>
    public class Plan4OwnersPermissionRejectionTests
        : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-owners-perm-"
                + Guid.NewGuid().ToString("N"));

        public Plan4OwnersPermissionRejectionTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            CurrentUser.LoggedInUser = null;
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext()
        {
            var options =
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(
                        "Data Source="
                        + Path.Combine(_dir, "test.db")
                        + ";Pooling=False")
                    .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        private sealed class Session : IDisposable
        {
            private readonly User? _previous;
            public Session(UserRole role,
                int? ownersAssociationId = null)
            {
                _previous = CurrentUser.LoggedInUser;
                CurrentUser.LoggedInUser = new User
                {
                    Id = 88, Username = "perm-test",
                    Role = role,
                    OwnersAssociationId = ownersAssociationId
                };
            }
            public void Dispose() =>
                CurrentUser.LoggedInUser = _previous;
        }

        private sealed record Seed(
            int OwnExistingId, int OtherExistingId,
            long OwnPlan4Id, long OtherPlan4Id,
            long OwnUnitId, long OtherUnitId,
            long OtherClaimId, string OtherReceiptNumber,
            long OtherMeetingId, long OtherResolutionId,
            long OtherPlanId, long OwnBankId, long OtherBankId);

        private static async Task<Seed> SeedAsync(
            AppDbContext context)
        {
            using var scope =
                PermissionService.BeginSystemSaveScope(
                    "بذر اختبار رفض صلاحيات اتحاد");
            var service = new OwnersUnionService(context);
            var own = await service.SaveAssociationAsync(
                new OwnersAssociation
                {
                    Name = "اتحاد المجلس",
                    DefaultBasis =
                        OwnersUnionConstants.BasisFixed
                });
            var other = await service.SaveAssociationAsync(
                new OwnersAssociation
                {
                    Name = "اتحاد آخر",
                    DefaultBasis =
                        OwnersUnionConstants.BasisFixed
                });

            async Task<Plan4OwnersAssociation> Mirror(
                int existingId, string name)
            {
                var association = new Plan4OwnersAssociation
                {
                    CompanyId = 1,
                    AssociationKey =
                        OwnersBoardAccess.Plan4KeyForExisting(
                            existingId),
                    Name = name, ReceiptPrefix = "OU",
                    FirstReceiptSequence = 1, IsActive = true
                };
                context.Set<Plan4OwnersAssociation>()
                    .Add(association);
                await context.SaveChangesAsync();
                return association;
            }

            var ownPlan4 = await Mirror(own.Id, own.Name);
            var otherPlan4 = await Mirror(other.Id, other.Name);

            async Task<Plan4OwnersUnit> Unit(
                long associationId, string code)
            {
                var unit = new Plan4OwnersUnit
                {
                    AssociationId = associationId,
                    UnitCode = code, OwnerName = "مالك",
                    VotingWeight = 100m
                };
                context.Set<Plan4OwnersUnit>().Add(unit);
                await context.SaveChangesAsync();
                return unit;
            }

            var ownUnit = await Unit(ownPlan4.Id, "101");
            var otherUnit = await Unit(otherPlan4.Id, "201");

            var claim = new Plan4OwnersClaim
            {
                AssociationId = otherPlan4.Id,
                ClaimId = "OTHER-1", UnitId = otherUnit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "صيانة", Amount = 500m,
                DueDate = new DateOnly(2027, 1, 15),
                IssuedDate = new DateOnly(2027, 1, 1)
            };
            context.Set<Plan4OwnersClaim>().Add(claim);
            var receipt = new Plan4OwnersReceipt
            {
                AssociationId = otherPlan4.Id,
                Number = "OU-2027-000001", Sequence = 1,
                ReceiptYear = 2027, UnitId = otherUnit.Id,
                Amount = 500m,
                ReceiptDate = new DateOnly(2027, 1, 10),
                AdvanceFundKind =
                    Plan4OwnersFundKind.Operating
            };
            context.Set<Plan4OwnersReceipt>().Add(receipt);
            var meeting = new Plan4OwnersMeeting
            {
                AssociationId = otherPlan4.Id,
                Title = "جمعية أخرى", CallNumber = 1,
                ScheduledAtUtc =
                    new DateTime(2027, 2, 1, 10, 0, 0,
                        DateTimeKind.Utc)
            };
            context.Set<Plan4OwnersMeeting>().Add(meeting);
            var plan = new Plan4OwnersMaintenancePlan
            {
                AssociationId = otherPlan4.Id,
                AssetName = "أسانسير", TaskTitle = "فحص",
                IntervalCount = 1,
                AnchorDate = new DateOnly(2027, 1, 1)
            };
            context.Set<Plan4OwnersMaintenancePlan>().Add(plan);
            await context.SaveChangesAsync();

            var resolution = new Plan4OwnersResolution
            {
                MeetingId = meeting.Id, ResolutionNumber = 1,
                Title = "قرار آخر", ResolutionText = "نص",
                RequiredFraction = 0.5m
            };
            context.Set<Plan4OwnersResolution>().Add(resolution);

            async Task<Plan4OwnersBankAccount> Bank(
                long associationId, string name)
            {
                var bank = new Plan4OwnersBankAccount
                {
                    AssociationId = associationId, Name = name,
                    FundKind = Plan4OwnersFundKind.Operating,
                    OpeningBalance = 0m,
                    OpeningDate = new DateOnly(2027, 1, 1),
                    IsActive = true
                };
                context.Set<Plan4OwnersBankAccount>().Add(bank);
                await context.SaveChangesAsync();
                return bank;
            }

            var ownBank = await Bank(ownPlan4.Id, "بنك المجلس");
            var otherBank = await Bank(otherPlan4.Id, "بنك آخر");
            await context.SaveChangesAsync();
            return new Seed(own.Id, other.Id, ownPlan4.Id,
                otherPlan4.Id, ownUnit.Id, otherUnit.Id,
                claim.Id, receipt.Number, meeting.Id,
                resolution.Id, plan.Id, ownBank.Id,
                otherBank.Id);
        }

        [Fact]
        public async Task Board_RepositoryReads_OtherAssociationRejected()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            using var session = new Session(
                UserRole.BoardMember, seed.OwnExistingId);

            // اتحاده المرتبط يقرأ.
            Assert.NotNull(await repository.GetAssociationAsync(
                seed.OwnPlan4Id));
            Assert.NotEmpty(await repository.ListUnitsAsync(
                seed.OwnPlan4Id));
            Assert.NotNull(await repository.FindAssociationAsync(
                1, OwnersBoardAccess.Plan4KeyForExisting(
                    seed.OwnExistingId)));

            // اتحاد آخر مرفوض بكل مدخل، مفردًا وقائمة.
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.GetAssociationAsync(
                    seed.OtherPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.FindAssociationAsync(1,
                    OwnersBoardAccess.Plan4KeyForExisting(
                        seed.OtherExistingId)));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListUnitsAsync(seed.OtherPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListClaimsAsync(seed.OtherUnitId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.GetClaimPositionAsync(
                    seed.OtherClaimId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.FindReceiptByNumberAsync(
                    seed.OtherReceiptNumber));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListReceiptsAsync(seed.OtherUnitId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListAllocationsForClaimAsync(
                    seed.OtherClaimId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListMeetingsAsync(
                    seed.OtherPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListResolutionsAsync(
                    seed.OtherMeetingId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListBallotsAsync(
                    seed.OtherResolutionId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListMaintenancePlansAsync(
                    seed.OtherPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListMaintenanceCompletionsAsync(
                    seed.OtherPlanId));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListWorkOrdersAsync(
                    seed.OtherPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListFundBalancesAsync(
                    seed.OtherPlan4Id));

            // خدمات القسم: قراءة اتحاده بصلاحية المجلس
            // المقيدة تمر، واتحاد آخر مرفوض.
            var budget =
                new OwnersSectionBudgetService(context);
            var people =
                new OwnersPeopleFundsFeePlanService(context);
            Assert.Empty(await budget.ListVendorsAsync(
                seed.OwnPlan4Id));
            Assert.Empty(await people.ListPeopleAsync(
                seed.OwnPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.ListVendorsAsync(seed.OtherPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                people.ListPeopleAsync(seed.OtherPlan4Id));
        }

        [Fact]
        public async Task Board_AllWritesRejected_IncludingSaveAndReconcilePersist()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            var money = new OwnersSectionMoneyService(context);
            var budget =
                new OwnersSectionBudgetService(context);
            var governance =
                new OwnersSectionGovernanceShadowService(
                    context);
            var people =
                new OwnersPeopleFundsFeePlanService(context);
            var existing = new OwnersUnionService(context);
            using var session = new Session(
                UserRole.BoardMember, seed.OwnExistingId);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                money.IssueReceiptAsync(seed.OwnPlan4Id,
                    seed.OwnUnitId, 100m,
                    new DateOnly(2027, 1, 10),
                    OwnersFundKind.Operating, "نقدي", null));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.AddVendorAsync(new Plan4OwnersVendor
                {
                    AssociationId = seed.OwnPlan4Id,
                    Name = "مورد"
                }));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                governance.CreateMeetingAsync(
                    new Plan4OwnersMeeting
                    {
                        AssociationId = seed.OwnPlan4Id,
                        Title = "اجتماع", CallNumber = 1,
                        ScheduledAtUtc = DateTime.UtcNow
                    }));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                people.AddPersonAsync(
                    seed.OwnPlan4Id, "شخص"));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.AddUnitAsync(new Plan4OwnersUnit
                {
                    AssociationId = seed.OwnPlan4Id,
                    UnitCode = "999", VotingWeight = 1m
                }));
            // حفظ المستودع نفسه مرفوض ولو بلا تغييرات.
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.SaveChangesAsync());
            await Assert.ThrowsAnyAsync<Exception>(() =>
                existing.SaveAssociationAsync(
                    new OwnersAssociation
                    {
                        Name = "جديد",
                        DefaultBasis =
                            OwnersUnionConstants.BasisFixed
                    }));
            // مطابقة بنكية: قراءة اتحاده بلا حفظ تمر،
            // وحفظ الأزواج أو حساب اتحاد آخر مرفوض.
            var read = await budget.ReconcileBankAccountAsync(
                seed.OwnBankId, seed.OwnExistingId,
                persistMatches: false);
            Assert.NotNull(read);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.ReconcileBankAccountAsync(
                    seed.OwnBankId, seed.OwnExistingId,
                    persistMatches: true));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.ReconcileBankAccountAsync(
                    seed.OtherBankId, seed.OtherExistingId,
                    persistMatches: false));
        }

        [Fact]
        public async Task Board_Unlinked_ReadsNothing()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            using var session = new Session(
                UserRole.BoardMember, null);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListUnitsAsync(seed.OwnPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.FindAssociationAsync(1,
                    OwnersBoardAccess.Plan4KeyForExisting(
                        seed.OwnExistingId)));
        }

        [Theory]
        [InlineData(UserRole.Viewer)]
        [InlineData(UserRole.Employee)]
        public async Task NoFinancialRecords_SectionViewRejected(
            UserRole role)
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            var budget =
                new OwnersSectionBudgetService(context);
            using var session = new Session(role);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                repository.ListUnitsAsync(seed.OwnPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.ListVendorsAsync(seed.OwnPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.ReconcileBankAccountAsync(
                    seed.OwnBankId, seed.OwnExistingId,
                    persistMatches: false));
        }

        [Fact]
        public async Task Accountant_ApproveRejected()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var budget =
                new OwnersSectionBudgetService(context);
            using var session = new Session(
                UserRole.Accountant);
            // عرض القسم للمحاسب، والاعتماد للمسؤول/المدير.
            Assert.Empty(await budget.ListVendorsAsync(
                seed.OwnPlan4Id));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                budget.ApproveVendorInvoiceAsync(1, "محاسب",
                    new DateOnly(2027, 1, 10)));
            Assert.ThrowsAny<Exception>(() =>
                OwnersSectionAccess.Require(
                    OwnersSectionAction.Approve));
        }

        [Fact]
        public void Ui_BoardReadOnlyWired_BothScreens()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName,
                    "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string root = dir!.FullName;
            string section = File.ReadAllText(Path.Combine(
                root, "Views", "Plan4",
                "OwnersUnionSectionContent.xaml.cs"));
            // تحميل القسم للمجلس قراءة فقط: لا مرآة ولا
            // مزامنة مطالبات أثناء العرض.
            Assert.Contains("boardReadOnly", section);
            Assert.Contains(
                "OwnersBoardAccess.IsBoardMember", section);
            string existing = File.ReadAllText(Path.Combine(
                root, "Views", "OwnersUnion",
                "OwnersUnionContent.xaml.cs"));
            Assert.Contains("ApplyBoardReadOnly", existing);
        }
    }
}
