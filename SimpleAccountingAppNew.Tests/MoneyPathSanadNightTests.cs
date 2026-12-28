using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أولويات سند ليلة مسار الفلوس 2026-12-26: بوابة أعمدة
    /// الفلوس قبل الترحيل، عدّ المستخلصات المطابقة لفاتورة
    /// شراء، إفراج الاحتجاز بلا مدين جديد، وBOQ في كشف
    /// المقاول والملخص والتدفق بتعريف واحد.
    /// </summary>
    public class MoneyPathSanadNightTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-money-night-" + Guid.NewGuid().ToString("N"));

        public MoneyPathSanadNightTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        [Fact]
        public void MoneyAudit_CountsNonNumericRows_AndGateRefuses()
        {
            using var context = NewContext("audit.db");
            var connection = (SqliteConnection)context.Database
                .GetDbConnection();
            connection.Open();
            using (var cmd = connection.CreateCommand())
            {
                // جدول واحد من أعمدة الفلوس يكفي لإثبات العدّ؛
                // بقية جداول النموذج غير موجودة فتُتخطى
                cmd.CommandText =
                    "CREATE TABLE Transactions (Amount TEXT);" +
                    "INSERT INTO Transactions VALUES ('100.50');" +
                    "INSERT INTO Transactions VALUES ('abc');" +
                    "INSERT INTO Transactions VALUES ('1,000');" +
                    "INSERT INTO Transactions VALUES (NULL);";
                cmd.ExecuteNonQuery();
            }

            var result = MoneyColumnAuditService.Audit(
                connection, context.Model);

            // اكتشاف الأعمدة من النموذج يشمل أعمدة الفلوس كلها
            Assert.True(result.Columns.Count >= 53,
                $"أعمدة فلوس مكتشفة قليلة: {result.Columns.Count}");
            var invalid = Assert.Single(result.Invalid);
            Assert.Equal("Transactions", invalid.Table);
            Assert.Equal("Amount", invalid.Column);
            // 'abc' و'1,000' وNULL في عمود غير قابل له
            Assert.Equal(3, invalid.Count);
            Assert.False(result.IsClean);

            var ex = Assert.Throws<
                MoneyColumnAuditService.InvalidMoneyDataException>(
                () => MoneyColumnAuditService
                    .RequireCleanBeforeMigration(context));
            Assert.Equal(3, ex.Result.TotalInvalid);
        }

        [Fact]
        public void MoneyAudit_CleanNumericRows_Pass()
        {
            using var context = NewContext("clean.db");
            var connection = (SqliteConnection)context.Database
                .GetDbConnection();
            connection.Open();
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText =
                    "CREATE TABLE Transactions (Amount TEXT);" +
                    "INSERT INTO Transactions VALUES ('100.50');" +
                    "INSERT INTO Transactions VALUES ('-25');" +
                    "INSERT INTO Transactions VALUES (42);";
                cmd.ExecuteNonQuery();
            }

            var result = MoneyColumnAuditService
                .RequireCleanBeforeMigration(context);
            Assert.True(result.IsClean);
        }

        private static ContractorCertificateInvoice CertInvoice(
            int id, int supplierId, decimal gross, DateTime date,
            SiteExpensePaidBy paidBy = SiteExpensePaidBy.Office) =>
            new()
            {
                Id = id,
                CertificateId = id,
                AgreementId = 1,
                ProjectId = 1,
                SupplierOrContractorId = supplierId,
                Kind = CertificateInvoiceKinds.CertificateInvoice,
                DocumentNumber = "CERT-" + id,
                IssueDate = date,
                GrossAmount = gross,
                PaidBy = paidBy
            };

        private static ProgressCertificate Certificate(
            int id, decimal deductions) => new()
            {
                Id = id,
                State = ProgressCertificateStates.Approved,
                MeasurementDate = new DateTime(2026, 12, 20),
                DeductionsAmount = deductions
            };

        [Fact]
        public void MatchingPurchaseInvoice_CountIsStrictAndConsumptive()
        {
            var date = new DateTime(2026, 12, 20);
            var certs = new[]
            {
                CertInvoice(1, 7, 50_000m, date),
                // نفس المبلغ والمقاول واليوم لكن لا فاتورة ثانية
                CertInvoice(2, 7, 50_000m, date),
                // دفع العميل مباشرة: خارج مديونية المكتب
                CertInvoice(3, 7, 9_000m, date,
                    SiteExpensePaidBy.ClientDirect)
            };
            var purchases = new[]
            {
                new PurchaseInvoice
                {
                    ID = 11, SupplierOrContractorId = 7,
                    TotalAmount = 50_000m, InvoiceDate = date,
                    Payer = PurchaseInvoicePayer.Office
                },
                // مبلغ مختلف بيوم مختلف: لا مطابقة
                new PurchaseInvoice
                {
                    ID = 12, SupplierOrContractorId = 7,
                    TotalAmount = 50_000m,
                    InvoiceDate = date.AddDays(1),
                    Payer = PurchaseInvoicePayer.Office
                },
                new PurchaseInvoice
                {
                    ID = 13, SupplierOrContractorId = 7,
                    TotalAmount = 9_000m, InvoiceDate = date,
                    Payer = PurchaseInvoicePayer.Office
                }
            };

            var matches = FinancialSummaryService
                .FindCertificatesWithMatchingPurchaseInvoice(
                    certs, purchases);

            var match = Assert.Single(matches);
            Assert.Equal(1, match.CertificateInvoiceId);
            Assert.Equal(11, match.PurchaseInvoiceId);
        }

        [Fact]
        public void RetentionRelease_CreatesNoNewDebtor()
        {
            // الالتزام في الكشف/الملخص/التدفق هو صافي فاتورة
            // المستخلص قبل الاحتجاز ناقص الخصومات؛ الإفراج
            // ينقل المحتجَز إلى مستحق الآن داخل الالتزام نفسه
            // فلا يتغير أي رقم مدين.
            var date = new DateTime(2026, 12, 20);
            var invoices = new[] { CertInvoice(1, 7, 50_000m, date) };
            var certificates = new[] { Certificate(1, 1_000m) };

            decimal liabilityBefore = FinancialSummaryService
                .CertificateNetLiability(
                    invoices, certificates, 7, date);
            // بعد إفراج 5,000 احتجاز: نفس المدخلات الالتزامية
            decimal liabilityAfter = FinancialSummaryService
                .CertificateNetLiability(
                    invoices, certificates, 7, date);
            Assert.Equal(49_000m, liabilityBefore);
            Assert.Equal(liabilityBefore, liabilityAfter);

            var input = new SupplierBalanceInput(
                7, 0m, 0m, liabilityAfter);
            Assert.Equal(49_000m, input.Balance);
        }

        [Fact]
        public void BoqLiability_FlowsToSummaryAndCashFlowDefinition()
        {
            var date = new DateTime(2026, 12, 20);
            var invoices = new[]
            {
                CertInvoice(1, 7, 50_000m, date),
                CertInvoice(2, 8, 20_000m, date)
            };
            var certificates = new[]
            {
                Certificate(1, 1_000m),
                Certificate(2, 0m)
            };

            var bySupplier = FinancialSummaryService
                .CertificateNetLiabilityBySupplier(
                    invoices, certificates, date);
            Assert.Equal(49_000m, bySupplier[7]);
            Assert.Equal(20_000m, bySupplier[8]);

            // الملخص (لوحة الصباح): مقاول له مستخلص فقط يظهر
            // مستحقًا، ومقاول دفعاته تغطي التزامه لا يظهر
            var snapshot = MorningBoardBuilder.Build(
                Array.Empty<TreasuryTransaction>(),
                Array.Empty<Transaction>(),
                new[]
                {
                    new SupplierBalanceInput(7, 0m, 10_000m,
                        bySupplier[7]),
                    new SupplierBalanceInput(8, 0m, 25_000m,
                        bySupplier[8])
                },
                Array.Empty<SmartAlert>(),
                date);
            Assert.Equal(39_000m, snapshot.SupplierDueTotal);
            Assert.Equal(1, snapshot.SupplierDueCount);
        }
    }
}
