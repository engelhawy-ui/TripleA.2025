using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.ServiceProviders;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// «مقدم خدمة» نوع طرف مستقل: خدمات مسندة وأجر ومدفوع
    /// ومتبقي وكشف حساب وربط عميل/عقد — على قاعدة مؤقتة
    /// وبيانات اصطناعية فقط، وبلا لمس أي حساب قائم.
    /// </summary>
    public class ServiceProviderTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-service-provider-" + Guid.NewGuid().ToString("N"));

        public ServiceProviderTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "test.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        private static async Task<(ServiceProviderService Service,
            ServiceProvider Provider)> SeedProviderAsync(
            AppDbContext context)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار مقدم خدمة");
            var service = new ServiceProviderService(context);
            var provider = await service.SaveProviderAsync(
                new ServiceProvider
                {
                    Name = "مقدم خدمة تجريبي",
                    Specialty = "مجال تجريبي",
                    PhoneNumber = "01000000000"
                });
            return (service, provider);
        }

        [Fact]
        public async Task AssignmentAndPayments_FeePaidRemaining()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");

            var assignment = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة تجريبية",
                    AgreedFee = 10000m,
                    AssignedDate = new DateTime(2026, 12, 1),
                    DueDate = new DateTime(2026, 12, 20)
                });
            await service.RecordPaymentAsync(
                assignment.Id, 4000m, new DateTime(2026, 12, 5),
                "تحويل بنكي", "REF-1", null);
            await service.RecordPaymentAsync(
                assignment.Id, 2500m, new DateTime(2026, 12, 10),
                "نقدي", null, null);

            var balance = (await service.ListBalancesAsync()).Single();
            Assert.Equal(10000m, balance.TotalFee);
            Assert.Equal(6500m, balance.TotalPaid);
            Assert.Equal(3500m, balance.Remaining);
            Assert.Equal(1, balance.OpenAssignmentsCount);

            var view = (await service.ListAssignmentsAsync(provider.Id))
                .Single();
            Assert.Equal(6500m, view.Paid);
            Assert.Equal(3500m, view.Remaining);
            Assert.Equal("بلا ربط", view.LinkText);
        }

        [Fact]
        public async Task PaymentAboveRemaining_Rejected()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");
            var assignment = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة",
                    AgreedFee = 1000m
                });
            await service.RecordPaymentAsync(
                assignment.Id, 900m, DateTime.Today, "نقدي", null, null);

            var ex = await Assert.ThrowsAsync<ServiceProviderException>(
                () => service.RecordPaymentAsync(
                    assignment.Id, 200m, DateTime.Today,
                    "نقدي", null, null));
            Assert.Contains("أكبر من متبقي", ex.Message);
            Assert.Equal(100m,
                (await service.ListBalancesAsync()).Single().Remaining);
        }

        [Fact]
        public async Task CancelledPaymentAndAssignment_LeaveTotals()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");
            var assignment = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة",
                    AgreedFee = 5000m
                });
            var payment = await service.RecordPaymentAsync(
                assignment.Id, 2000m, DateTime.Today,
                "نقدي", null, null);

            // إلغاء بلا سبب مرفوض، وبسبب يخرج من الحساب ويبقى ظاهرًا
            await Assert.ThrowsAsync<ServiceProviderException>(
                () => service.CancelPaymentAsync(payment.Id, " "));
            await service.CancelPaymentAsync(payment.Id, "سجل مكرر");
            var balance = (await service.ListBalancesAsync()).Single();
            Assert.Equal(0m, balance.TotalPaid);
            Assert.Equal(5000m, balance.Remaining);
            Assert.Equal(
                ServiceProviderConstants.PaymentCancelled,
                (await service.ListPaymentsAsync(provider.Id))
                    .Single().Status);

            // إلغاء الخدمة بسبب يخرج أجرها من المتبقي كله
            assignment.Status =
                ServiceProviderConstants.AssignmentCancelled;
            assignment.CancellationReason = "لم تعد مطلوبة";
            await service.SaveAssignmentAsync(assignment);
            balance = (await service.ListBalancesAsync()).Single();
            Assert.Equal(0m, balance.TotalFee);
            Assert.Equal(0m, balance.Remaining);
        }

        [Fact]
        public async Task ClientContractLink_ValidatedAndDerived()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");
            var clientA = new Client
            {
                ClientCode = "C-T1", OwnerName = "عميل تجريبي أول"
            };
            var clientB = new Client
            {
                ClientCode = "C-T2", OwnerName = "عميل تجريبي ثانٍ"
            };
            context.Clients.AddRange(clientA, clientB);
            await context.SaveChangesAsync();
            var contract = new NewContract
            {
                ClientId = clientA.ID,
                ContractType = ContractType.LandLicenseContract,
                ContractNumber = "LIC-TEST-1",
                ContractDate = new DateTime(2026, 12, 1)
            };
            context.NewContracts.Add(contract);
            await context.SaveChangesAsync();

            // عقد لعميل آخر مع عميل مختار = ربط متناقض مرفوض
            await Assert.ThrowsAsync<ServiceProviderException>(
                () => service.SaveAssignmentAsync(
                    new ServiceProviderAssignment
                    {
                        ServiceProviderId = provider.Id,
                        Title = "خدمة مرتبطة خطأ",
                        AgreedFee = 100m,
                        ClientId = clientB.ID,
                        ContractId = contract.ID
                    }));

            // العقد وحده يكفي ويُشتق عميله منه
            var saved = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة مرتبطة",
                    AgreedFee = 3000m,
                    ContractId = contract.ID
                });
            Assert.Equal(clientA.ID, saved.ClientId);
            var view = (await service.ListAssignmentsAsync(provider.Id))
                .Single();
            Assert.Contains("LIC-TEST-1", view.LinkText);
            Assert.Contains("عميل تجريبي أول", view.LinkText);
        }

        [Fact]
        public async Task Statement_RunningRemainingAndTotals()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");
            var first = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة أولى",
                    AgreedFee = 8000m,
                    AssignedDate = new DateTime(2026, 12, 1)
                });
            await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة ثانية",
                    AgreedFee = 2000m,
                    AssignedDate = new DateTime(2026, 12, 3)
                });
            await service.RecordPaymentAsync(
                first.Id, 3000m, new DateTime(2026, 12, 5),
                "نقدي", null, null);

            var statement = await service.StatementAsync(provider.Id);
            Assert.Equal(3, statement.Lines.Count);
            Assert.Equal(8000m, statement.Lines[0].RunningRemaining);
            Assert.Equal(10000m, statement.Lines[1].RunningRemaining);
            Assert.Equal(7000m, statement.Lines[2].RunningRemaining);
            Assert.Equal(10000m, statement.TotalFee);
            Assert.Equal(3000m, statement.TotalPaid);
            Assert.Equal(7000m, statement.Remaining);

            string text = ServiceProviderLogic.RenderStatement(statement);
            Assert.Contains("كشف حساب — مقدم خدمة", text);
            Assert.Contains("المتبقي: 7,000.00", text);
        }

        [Fact]
        public async Task ExistingAccounts_UntouchedByProviderActivity()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");
            int transactionsBefore = await context.Transactions.CountAsync();
            int treasuryBefore =
                await context.TreasuryTransactions.CountAsync();
            int supplierPaymentsBefore =
                await context.SupplierPayments.CountAsync();
            int employeesBefore = await context.Employees.CountAsync();

            var assignment = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة",
                    AgreedFee = 4000m
                });
            await service.RecordPaymentAsync(
                assignment.Id, 1500m, DateTime.Today,
                "نقدي", null, null);

            Assert.Equal(transactionsBefore,
                await context.Transactions.CountAsync());
            Assert.Equal(treasuryBefore,
                await context.TreasuryTransactions.CountAsync());
            Assert.Equal(supplierPaymentsBefore,
                await context.SupplierPayments.CountAsync());
            Assert.Equal(employeesBefore,
                await context.Employees.CountAsync());
        }

        [Fact]
        public async Task Guards_DuplicateNameInactiveAndFeeBelowPaid()
        {
            using var context = NewContext();
            var (service, provider) = await SeedProviderAsync(context);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار مقدم خدمة");

            await Assert.ThrowsAsync<ServiceProviderException>(
                () => service.SaveProviderAsync(new ServiceProvider
                    { Name = provider.Name }));

            var assignment = await service.SaveAssignmentAsync(
                new ServiceProviderAssignment
                {
                    ServiceProviderId = provider.Id,
                    Title = "خدمة",
                    AgreedFee = 1000m
                });
            await service.RecordPaymentAsync(
                assignment.Id, 600m, DateTime.Today,
                "نقدي", null, null);
            assignment.AgreedFee = 500m;
            await Assert.ThrowsAsync<ServiceProviderException>(
                () => service.SaveAssignmentAsync(assignment));

            provider.IsActive = false;
            await service.SaveProviderAsync(provider);
            await Assert.ThrowsAsync<ServiceProviderException>(
                () => service.SaveAssignmentAsync(
                    new ServiceProviderAssignment
                    {
                        ServiceProviderId = provider.Id,
                        Title = "خدمة جديدة",
                        AgreedFee = 100m
                    }));
        }

        [Fact]
        public void Route_RegisteredAsServiceProviderInAccounts()
        {
            var route = ShellRouteRegistry.Find(
                ShellRoutes.ServiceProvider);
            Assert.NotNull(route);
            Assert.Equal("مقدم خدمة", route!.Title);
            Assert.Equal(ShellGroups.Accounts, route.GroupKey);
            Assert.True(route.ShowInSidebar);
            Assert.Equal(AppPermission.ViewFinancialRecords,
                route.Permission);
            Assert.Contains(
                ShellRouteRegistry.Search(
                    UserRole.Manager, "مقدم خدمة"),
                r => r.Key == ShellRoutes.ServiceProvider);
            Assert.False(ShellRouteRegistry.CanAccess(null, route));
            // ظاهر في الشريط مباشرة بجانب الموردين والمقاولين
            var accounts = ShellRouteRegistry
                .SidebarRoutes(ShellGroups.Accounts)
                .Select(r => r.Key).ToList();
            Assert.Equal(
                accounts.IndexOf(ShellRoutes.Suppliers) + 1,
                accounts.IndexOf(ShellRoutes.ServiceProvider));
        }
    }
}
