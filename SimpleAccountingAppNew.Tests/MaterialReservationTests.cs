using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Metadata;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Migrations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    [Collection("PermissionService")]
    public class MaterialReservationTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            public MaterialReservationService Service { get; }
            public SiteProject Project { get; }
            public SiteProjectStage Footings { get; }
            public SiteProjectStage Columns { get; }
            public SupplierOrContractor Supplier { get; }
            public SupervisionFeeItem FeeItem { get; }

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-materials-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options);
                Context.Database.EnsureCreated();
                Service = new MaterialReservationService(Context);
                var client = new Client { ClientCode = "C-MAT", OwnerName = "عميل تجريبي" };
                Supplier = new SupplierOrContractor { Name = "شونة تجريبية", Type = "مورد" };
                var engineer = new Engineer { Name = "مهندس تجريبي" };
                var type = new SiteProjectType { TypeName = "سكني" };
                Context.AddRange(client, Supplier, engineer, type);
                Context.SaveChanges();
                var contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-MAT", ClientId = client.ID,
                    EngineerId = engineer.Id, FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 10m
                };
                Context.ProfessionalSupervisionContracts.Add(contract);
                Context.SaveChanges();
                FeeItem = new SupervisionFeeItem
                {
                    SupervisionContractId = contract.ID, Name = "هيكل",
                    Kind = SupervisionFeeItemKind.Finishing, Percentage = 10m
                };
                Context.SupervisionFeeItems.Add(FeeItem);
                Project = new SiteProject
                {
                    ProjectCode = "PRJ-MAT", ProjectName = "مشروع تجريبي",
                    ClientId = client.ID, SiteAddress = "عنوان",
                    ProjectTypeId = type.Id, SupervisionContractId = contract.ID,
                    Status = "قيد التنفيذ"
                };
                Context.SiteProjects.Add(Project);
                Context.SaveChanges();
                Footings = new SiteProjectStage
                    { ProjectId = Project.Id, StageName = "القواعد", Status = "قيد التنفيذ" };
                Columns = new SiteProjectStage
                    { ProjectId = Project.Id, StageName = "الأعمدة", Status = "لم تبدأ" };
                Context.SiteProjectStages.AddRange(Footings, Columns);
                Context.SaveChanges();
            }

            public decimal Accrued() => Context.SupervisionFeeAccruals
                .AsNoTracking().Sum(a => a.Amount);
            public void Dispose()
            {
                Context.Dispose();
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(_dir, true); } catch { }
            }
        }

        [Fact]
        public async Task Steel_100_10_9_1_FeesOnlyOnConsumed()
        {
            using var fx = new Fixture();
            var reservation = await fx.Service.CreateReservationAsync(
                new MaterialReservation
                {
                    SiteProjectId = fx.Project.Id, SupplierId = fx.Supplier.ID,
                    MaterialName = "حديد تسليح", Unit = "طن",
                    ReservedQuantity = 100m, UnitPrice = 1000m,
                    FeeItemId = fx.FeeItem.Id, Date = new DateTime(2026, 1, 1)
                },
                new MaterialReservationPayment
                {
                    Date = new DateTime(2026, 1, 1), Amount = 100000m,
                    Payer = MaterialReservationPayer.ClientDirect,
                    ClientOperationId = "pay-steel"
                });
            Assert.Equal(0m, fx.Accrued());

            await fx.Service.ReceiveAsync(reservation.Id, 10m,
                new DateTime(2026, 1, 2), clientOperationId: "recv-steel");
            var balance = await fx.Service.GetBalanceAsync(reservation.Id);
            Assert.Equal(90m, balance.ReservedRemaining);
            Assert.Equal(10m, balance.SiteStock);
            Assert.Equal(0m, fx.Accrued());

            await fx.Service.ConsumeAsync(reservation.Id, fx.Footings.Id, 9m,
                new DateTime(2026, 1, 3), clientOperationId: "use-footings");
            balance = await fx.Service.GetBalanceAsync(reservation.Id);
            Assert.Equal(1m, balance.SiteStock);
            Assert.Equal(9000m, balance.ExecutedValue);
            Assert.Equal(900m, fx.Accrued());

            await fx.Service.ConsumeAsync(reservation.Id, fx.Columns.Id, 1m,
                new DateTime(2026, 1, 4), clientOperationId: "use-columns");
            balance = await fx.Service.GetBalanceAsync(reservation.Id);
            Assert.Equal(0m, balance.SiteStock);
            Assert.Equal(1000m, fx.Accrued());
        }

        [Fact]
        public async Task Concrete_ReceiveAndPour_NoSiteStock_FeesOnPoured()
        {
            using var fx = new Fixture();
            var reservation = await fx.Service.CreateReservationAsync(
                new MaterialReservation
                {
                    SiteProjectId = fx.Project.Id, SupplierId = fx.Supplier.ID,
                    MaterialName = "خرسانة جاهزة", Unit = "م3",
                    ReservedQuantity = 1000m, UnitPrice = 100m,
                    FeeItemId = fx.FeeItem.Id, Date = new DateTime(2026, 1, 1)
                });
            await fx.Service.ReceiveAndConsumeAsync(reservation.Id,
                fx.Footings.Id, 120m, new DateTime(2026, 1, 2),
                clientOperationId: "pour-1");
            var balance = await fx.Service.GetBalanceAsync(reservation.Id);
            Assert.Equal(880m, balance.ReservedRemaining);
            Assert.Equal(0m, balance.SiteStock);
            Assert.Equal(120m, balance.Consumed);
            Assert.Equal(1200m, fx.Accrued());
        }

        [Fact]
        public async Task Payments_SeparateQuantityAndMoney_OfficeReceivableUntilExecution()
        {
            using var fx = new Fixture();
            var reservation = await fx.Service.CreateReservationAsync(
                new MaterialReservation
                {
                    SiteProjectId = fx.Project.Id, SupplierId = fx.Supplier.ID,
                    MaterialName = "أسمنت", Unit = "شيكارة",
                    ReservedQuantity = 100m, UnitPrice = 10m,
                    FeeItemId = fx.FeeItem.Id, Date = new DateTime(2026, 1, 1)
                },
                new MaterialReservationPayment
                {
                    Date = new DateTime(2026, 1, 1), Amount = 400m,
                    Payer = MaterialReservationPayer.OfficeOnBehalf,
                    ClientOperationId = "pay-office"
                });
            var balance = await fx.Service.GetBalanceAsync(reservation.Id);
            Assert.Equal(100m, balance.ReservedRemaining);
            Assert.Equal(600m, balance.MoneyRemaining);
            Assert.Equal(400m, balance.OfficeReceivableUntilExecution);
            Assert.Equal(0m, fx.Accrued());
        }

        [Fact]
        public async Task OverReceiptAndOverConsumption_RequireExplicitAllow()
        {
            using var fx = new Fixture();
            var reservation = await fx.Service.CreateReservationAsync(
                new MaterialReservation
                {
                    SiteProjectId = fx.Project.Id, SupplierId = fx.Supplier.ID,
                    MaterialName = "رمل", Unit = "م3", ReservedQuantity = 5m,
                    UnitPrice = 10m, FeeItemId = fx.FeeItem.Id,
                    Date = new DateTime(2026, 1, 1)
                });
            await Assert.ThrowsAsync<Exception>(() =>
                fx.Service.ReceiveAsync(reservation.Id, 6m, DateTime.Today));
            await fx.Service.ReceiveAsync(reservation.Id, 5m, DateTime.Today);
            await Assert.ThrowsAsync<Exception>(() =>
                fx.Service.ConsumeAsync(reservation.Id, fx.Footings.Id, 6m, DateTime.Today));
        }
        [Fact]
        public void MaterialReservationsMigration_TargetModelBuilds()
        {
            // Regression: navigation configuration order in the hand-written
            // snapshot made EF fail before applying the migration.
            var migration = new AddMaterialReservations();
            var build = typeof(AddMaterialReservations).GetMethod(
                "BuildTargetModel", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var builder = new ModelBuilder();
            build.Invoke(migration, new object[] { builder });
            var model = builder.FinalizeModel();
            var reservation = model.FindEntityType(typeof(MaterialReservation))!;
            Assert.NotNull(reservation.FindNavigation(nameof(MaterialReservation.Payments)));
            Assert.NotNull(reservation.FindNavigation(nameof(MaterialReservation.Movements)));
        }

        [Fact]
        public void Model_MatchesMigrationSnapshot_NoPendingChanges()
        {
            // Regression v02.18.43/44: the hand-written snapshot missed
            // the convention index on MaterialReservations.SupplierId,
            // so EF refused to migrate (PendingModelChangesWarning).
            using var fx = new Fixture();
            var differ = fx.Context.GetService<IMigrationsModelDiffer>();
            var snapshot = fx.Context.GetService<IModelRuntimeInitializer>()
                .Initialize(fx.Context.GetService<IMigrationsAssembly>()
                    .ModelSnapshot!.Model, designTime: true);
            var designTime = fx.Context.GetService<IDesignTimeModel>().Model;
            var differences = differ.GetDifferences(
                snapshot.GetRelationalModel(), designTime.GetRelationalModel());
            Assert.Empty(differences);
        }

    }
}