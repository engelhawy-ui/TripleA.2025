using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات سلامة المحاسبة 2026-12-26: توحيد التقريب AwayFromZero، تنظيف
    /// متعقّب التغييرات عند التراجع، حماية جداول الحركات من
    /// كتابة AI المباشرة، وربط فاتورة المستخلص بدفتر المورد.
    /// حارس عكس المستخلص بعد سداد/إفراج في BoqCertificateTests.
    /// بيانات اصطناعية ومسارات مؤقتة فقط.
    /// </summary>
    public class AccountingIntegrityFixesTests : IDisposable
    {

        // صنف مفكك إلى partials (موجة الشاشات الكبيرة 2026-12-26):
        // مصدره مجموع أجزائه بترتيبها الأصلي، النواة أولًا،
        // لا ملف واحد بعينه — كما ReadGeminiPartials قبلها
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? pattern = name switch
            {
                "AccountsContent.xaml.cs" => "AccountsContent*.cs",
                "AIChatPage.xaml.cs" => "AIChatPage*.cs",
                "PurchaseInvoicesContent.xaml.cs" =>
                    "PurchaseInvoicesContent*.cs",
                "BackupRestoreWindow.xaml.cs" =>
                    "BackupRestoreWindow*.cs",
                "App.xaml.cs" => "App.*.cs",
                "AppDbContext.cs" => "AppDbContext*.cs",
                "ExcelFilesPage.xaml.cs" => "ExcelFilesPage*.cs",
                "OfficeAccountsContent.xaml.cs" =>
                    "OfficeAccountsContent*.cs",
                "ProfessionalContractsPage.xaml.cs" =>
                    "ProfessionalContractsPage*.cs",
                _ => null
            };
            if (pattern == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            return string.Concat(Directory
                .GetFiles(Path.GetDirectoryName(path)!, pattern)
                .OrderBy(f => f == path ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-acctcmp-" + Guid.NewGuid().ToString("N"));

        public AccountingIntegrityFixesTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, "test.db")};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        // ---------- توحيد التقريب AwayFromZero ----------

        [Fact]
        public void Rounding_HalfPiasterRoundsAwayFromZero()
        {
            // 100.05 × 10% = 10.005: نصفي-زوجي كان يعطي 10.00
            Assert.Equal(10.01m,
                ClientDirectPurchaseService.CalculateFee(100.05m, 10m));
            // والسالب بعيدًا عن الصفر لا نحوه
            Assert.Equal(-10.01m,
                ClientDirectPurchaseService.CalculateFee(-100.05m, 10m));
        }

        [Fact]
        public void Rounding_FinancialFilesHaveNoBankersRounding()
        {
            string root = RepoRoot();
            string[] files =
            {
                "Services/SiteManagement/SupervisionFeeService.cs",
                "Services/ClientDirectPurchaseService.cs",
                "Services/QuickClientDirectMaterialService.cs",
                "Services/SiteManagement/MaterialReservationService.cs",
                "Services/SupplierQuoteLogic.cs",
                "Services/NotificationService.cs",
                "Services/PartnerProfitService.cs",
                "AccountsContent.xaml.cs",
            };
            foreach (string file in files)
            {
                string source = ReadPartialAware(root, file);
                // Math.Round(x, N) بسطر واحد بلا نمط صريح = مصرفي
                Assert.False(
                    Regex.IsMatch(source,
                        @"Math\.Round\([^\n]*,\s*\d+\)"),
                    $"{file}: تقريب بلا MidpointRounding.AwayFromZero");
                Assert.False(
                    Regex.IsMatch(source,
                        @"decimal\.Round\([^\n]*,\s*\d+\)"),
                    $"{file}: تقريب بلا MidpointRounding.AwayFromZero");
            }
        }

        // ---------- حماية جداول الحركات من كتابة AI ----------

        [Theory]
        [InlineData("UPDATE Transactions SET Amount = 1 WHERE ID = 1")]
        [InlineData("DELETE FROM TreasuryTransactions WHERE ID = 1")]
        [InlineData("INSERT INTO SupplierPayments (Amount) VALUES (1)")]
        [InlineData("UPDATE PurchaseInvoices SET TotalAmount = 1 WHERE ID = 1")]
        [InlineData("UPDATE PurchaseInvoiceItems SET UnitPrice = 1 WHERE ID = 1")]
        [InlineData("DELETE FROM OfficeExpenses WHERE ID = 1")]
        [InlineData("UPDATE [Transactions] SET Amount = 1 WHERE ID = 1")]
        [InlineData("UPDATE ContractorCertificateInvoices SET GrossAmount = 1 WHERE ID = 1")]
        [InlineData("DELETE FROM RetentionEvents WHERE Id = 'x'")]
        [InlineData("INSERT INTO CertificatePaymentAllocations (Amount) VALUES (1)")]
        [InlineData("UPDATE OwnersPayments SET Amount = 1 WHERE Id = 1")]
        [InlineData("DELETE FROM AuditEntries WHERE Id = 1")]
        [InlineData("UPDATE SupervisionFeeAccruals SET Amount = 1 WHERE Id = 1")]
        public void AiWrite_MovementTablesRejected(string sql)
        {
            Assert.False(
                GeminiAIService.IsSafeNonQuery(sql, out string reason),
                $"كان يجب رفض: {sql}");
            // سجل التدقيق جدول حساس يُرفض باسمه قبل قائمة
            // الحركات؛ البقية برسالة شاشات البرنامج
            if (sql.Contains("AuditEntries"))
            {
                Assert.Contains("غير مسموح", reason);
                Assert.Contains("AuditEntries", reason);
            }
            else
                Assert.Contains("شاشات البرنامج", reason);
        }

        [Fact]
        public void AiWrite_NonMovementTableStillAllowed()
        {
            Assert.True(GeminiAIService.IsSafeNonQuery(
                "UPDATE Clients SET PhoneNumber = '0100' WHERE ID = 5",
                out string reason), reason);
        }

        // ---------- تنظيف المتعقّب عند التراجع ----------

        [Fact]
        public void DiscardPendingChanges_RevertsModifiedDetachesAdded()
        {
            using var context = NewContext();
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار تنظيف المتعقّب");
            int seeded = context.LicenseCities.Count();
            var city = new LicenseCity { Name = "مدينة تجريبية" };
            context.LicenseCities.Add(city);
            context.SaveChanges();

            city.Name = "اسم معدَّل غير محفوظ";
            var added = new LicenseCity { Name = "مدينة مضافة" };
            context.LicenseCities.Add(added);
            context.DiscardPendingChanges();

            Assert.Equal("مدينة تجريبية", city.Name);
            Assert.Equal(EntityState.Unchanged,
                context.Entry(city).State);
            Assert.Equal(EntityState.Detached,
                context.Entry(added).State);
            // حفظ لاحق لا يكتب شيئًا من العملية المتجاهلة
            Assert.Equal(0, context.SaveChanges());
            Assert.Equal(seeded + 1, context.LicenseCities.Count());
            Assert.False(context.LicenseCities
                .Any(c => c.Name == "مدينة مضافة"));
        }

        [Fact]
        public void FailedSave_CleansTrackerSoLaterSaveWritesNothing()
        {
            using var context = NewContext();
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار فشل حفظ");
            int seeded = context.LicenseCities.Count();
            context.LicenseCities.Add(
                new LicenseCity { Name = "مدينة وحيدة" });
            context.SaveChanges();

            // اسم مكرر يكسر القيد الفريد: العملية كلها تتراجع
            context.LicenseCities.Add(
                new LicenseCity { Name = "مدينة وحيدة" });
            context.LicenseCities.Add(
                new LicenseCity { Name = "مدينة بريئة" });
            Assert.ThrowsAny<Exception>(() => context.SaveChanges());

            // لا بقايا معلّقة: حفظ لاحق لا يكتب «البريئة» جزئيًا
            Assert.Equal(0, context.SaveChanges());
            Assert.Equal(seeded + 1, context.LicenseCities.Count());
            Assert.False(context.LicenseCities
                .Any(c => c.Name == "مدينة بريئة"));
        }

        // ---------- ربط فاتورة المستخلص بدفتر المورد ----------

        private static readonly DateTime Day = new(2026, 12, 20);

        private static ContractorCertificateInvoice CertInvoice(
            int id, int certificateId, decimal gross,
            string kind = CertificateInvoiceKinds.CertificateInvoice,
            SiteExpensePaidBy paidBy = SiteExpensePaidBy.Office) => new()
            {
                Id = id,
                CertificateId = certificateId,
                AgreementId = 1,
                ProjectId = 9,
                SupplierOrContractorId = 7,
                Kind = kind,
                DocumentNumber = $"CERT-1-{id:000}",
                IssueDate = Day,
                GrossAmount = gross,
                PaidBy = paidBy
            };

        private static ProgressCertificate Certificate(
            int id, decimal deductions,
            string state = ProgressCertificateStates.Approved) => new()
            {
                Id = id,
                AgreementId = 1,
                Number = id,
                State = state,
                MeasurementDate = Day,
                DeductionsAmount = deductions
            };

        [Fact]
        public void CertificateLedger_GrossMinusDeductionsOfficeOnly()
        {
            var invoices = new[]
            {
                CertInvoice(1, 1, 50_000m),
                CertInvoice(2, 2, -10_000m,
                    CertificateInvoiceKinds.CreditNote),
                // دفع العميل مباشرة: خارج مديونية المكتب
                CertInvoice(3, 3, 99_000m,
                    paidBy: SiteExpensePaidBy.ClientDirect),
            };
            var certificates = new[]
            {
                Certificate(1, 1_000m),
                Certificate(2, 0m,
                    ProgressCertificateStates.Reversed),
                Certificate(3, 5_000m),
            };
            var movements = FinancialSummaryService
                .CertificateLedgerMovements(
                    invoices, certificates,
                    new Dictionary<int, string>
                    {
                        [9] = "عميل المشروع"
                    });

            Assert.Equal(50_000m, movements.Sum(m => m.Debit));
            // إشعار دائن 10,000 + خصومات معتمد 1,000
            Assert.Equal(11_000m, movements.Sum(m => m.Credit));
            Assert.All(movements,
                m => Assert.Equal("عميل المشروع", m.ClientName));
            Assert.Equal(39_000m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day));
            // قبل تاريخ الإصدار لا التزام
            Assert.Equal(0m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day.AddDays(-1)));
        }

        [Fact]
        public void SupplierRemaining_IncludesCertificateLiability()
        {
            var purchaseInvoices = new List<PurchaseInvoice>
            {
                new()
                {
                    ID = 1, SupplierOrContractorId = 7,
                    TotalAmount = 10_000m,
                    Payer = PurchaseInvoicePayer.Office,
                    InvoiceDate = Day.AddDays(-5)
                }
            };
            var payments = new List<SupplierPayment>
            {
                new()
                {
                    ID = 1, SupplierOrContractorId = 7,
                    Amount = 20_000m, PaymentDate = Day
                }
            };
            var certInvoices = new[] { CertInvoice(1, 1, 50_000m) };
            var certificates = new[] { Certificate(1, 1_000m) };

            // بلا مستخلص: 10,000 − 20,000 = −10,000 (دفعة على
            // الحساب بلا التزام يقابلها)؛ بالمستخلص: +49,000
            Assert.Equal(39_000m,
                FinancialSummaryService.SupplierRemainingAfterPayment(
                    purchaseInvoices, payments,
                    certInvoices, certificates, 7, Day, 1));
        }

        [Fact]
        public void SupplierStatement_CertificateMovementsInLedgerTotals()
        {
            var movements = FinancialSummaryService
                .CertificateLedgerMovements(
                    new[] { CertInvoice(1, 1, 50_000m) },
                    new[] { Certificate(1, 1_000m) },
                    new Dictionary<int, string>
                    {
                        [9] = "عميل المشروع"
                    });
            var document = SupplierStatementReportBuilder.Build(
                new SupplierStatementSnapshot
                {
                    OfficeName = "مكتب تجريبي",
                    SupplierName = "مقاول تجريبي",
                    FromDate = Day.AddDays(-10),
                    ToDate = Day.AddDays(10),
                    OpeningBalance = 0m,
                    CertificateMovements = movements,
                    IssuedAt = Day,
                    UserName = "مستخدم تجريبي"
                });

            Assert.Empty(document.Validate());
            var ledger = Assert.IsType<TableSection>(
                document.Sections.Single(
                    s => s.SheetName == "دفتر الحركات"));
            // مدين المستخلص ودائن خصوماته في دفتر الحركات
            Assert.Equal(50_000m, ledger.SumDataRows(4));
            Assert.Equal(1_000m, ledger.SumDataRows(5));
            var total = ledger.Rows.Single(
                r => r.Kind == ReportRowKind.Total);
            Assert.Equal(49_000m, total.Cells[6].Number);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException(
                "لم يُعثر على جذر المشروع");
        }
    }
}
