using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهمة 46 مرحلة ثانية: RowVersion على سبعة
    /// جداول مالية قديمة تالية (دفعات عقود، مستخلصات،
    /// اتفاقات مقاولين، أوامر تغيير، دفعات مقدمي خدمة،
    /// دفعات حجز خامة، موظفون) فوق خمسة المرحلة الأولى.
    /// أرقام وهمية في SQLite ذاكرة؛ سياقان = جهازان.
    /// </summary>
    public class Plan4Task46RowVersionPhase2Tests : IDisposable
    {
        private static readonly string[] Phase2Tables =
        {
            "ContractPayments",
            "ProgressCertificates",
            "ContractorAgreements",
            "ChangeOrders",
            "ServiceProviderPayments",
            "MaterialReservationPayments",
            "Employees",
        };

        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;

        public Plan4Task46RowVersionPhase2Tests()
        {
            _connection = new SqliteConnection(
                "Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;
            using var context = new AppDbContext(_options);
            context.Database.EnsureCreated();
        }

        public void Dispose() => _connection.Dispose();

        private AppDbContext NewContext() =>
            new AppDbContext(_options);

        [Fact]
        public void Model_Phase2TablesHaveToken_RegistryTwelve()
        {
            using var context = NewContext();
            var registry = ModelHygieneRegistries
                .LegacyFinancialVersionProtectedTables;
            Assert.Equal(12, registry.Length);
            foreach (string table in Phase2Tables)
            {
                Assert.Contains(table, registry);
                var entity = context.Model.GetEntityTypes()
                    .Single(e => e.GetTableName() == table);
                var token = entity.GetProperties()
                    .Single(p => p.Name == "RowVersion");
                Assert.True(token.IsConcurrencyToken, table);
                Assert.Equal(typeof(long), token.ClrType);
            }
        }

        [Fact]
        public void ConcurrentEmployeeSalaryEdits_SecondRejected()
        {
            int id;
            using (var seed = NewContext())
            {
                var employee = new Employee
                {
                    Name = "موظف وهمي",
                    BaseSalary = 10000m,
                    NetSalary = 9000m,
                    HireDate = new DateTime(2026, 1, 1)
                };
                seed.Employees.Add(employee);
                seed.SaveChanges();
                id = employee.Id;
            }

            using var first = NewContext();
            using var second = NewContext();
            var firstRow = first.Employees.Find(id)!;
            var secondRow = second.Employees.Find(id)!;

            firstRow.NetSalary = 9500m;
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(first);

            secondRow.NetSalary = 9800m;
            Assert.Throws<FinancialConcurrencyConflictException>(
                () => ConcurrencyConflictPresenter
                    .SaveChangesOrThrowArabic(second));

            using var verify = NewContext();
            var kept = verify.Employees.Find(id)!;
            Assert.Equal(9500m, kept.NetSalary);
            Assert.Equal(1, kept.RowVersion);
        }

        [Fact]
        public void DetachedStaleEmployeeUpdate_Rejected()
        {
            int id;
            using (var seed = NewContext())
            {
                var employee = new Employee
                {
                    Name = "موظف وهمي آخر",
                    BaseSalary = 8000m,
                    NetSalary = 8000m,
                    HireDate = new DateTime(2026, 1, 1)
                };
                seed.Employees.Add(employee);
                seed.SaveChanges();
                id = employee.Id;
            }
            using (var edit = NewContext())
            {
                var row = edit.Employees.Find(id)!;
                row.NetSalary = 8200m;
                edit.SaveChanges();
            }

            // كائن منفصل بتوكن قديم 0 لا يدوس الحفظ السابق.
            using var stale = NewContext();
            stale.Employees.Update(new Employee
            {
                Id = id,
                Name = "موظف وهمي آخر",
                BaseSalary = 8000m,
                NetSalary = 7000m,
                HireDate = new DateTime(2026, 1, 1),
                RowVersion = 0
            });
            Assert.Throws<DbUpdateConcurrencyException>(
                () => stale.SaveChanges());

            using var verify = NewContext();
            Assert.Equal(8200m,
                verify.Employees.Find(id)!.NetSalary);
        }
    }
}
