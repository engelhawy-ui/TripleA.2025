using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 8 — إكمال الواجهة والطباعة وربط الدفعات:
    /// ربط دفعة قائمة تصنيف إلحاقي بسقوفه (باقي الدفعة،
    /// متبقي المستحق، صافي المستخلص، الدفعة المقدمة
    /// منفصلة)، عكسه بسبب وصلاحية، وتوصيف أموال قبل/بعد
    /// يثبت أن رصيد المورد وفواتير الشراء والخزينة لم
    /// تتغير بالربط. طباعة من لقطات مجمدة بهوية تسوية
    /// ظاهرة واعتماد ذاتي موسوم. بيانات اصطناعية مؤقتة.
    /// </summary>
    public class BoqCertificateUiTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-boq-ui-" + Guid.NewGuid().ToString("N"));

        public BoqCertificateUiTests() =>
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

        private sealed record Seed(
            int ProjectId, int SupplierId,
            BoqActor Admin, BoqActor Manager, BoqActor Employee);

        private static Seed SeedProject(
            AppDbContext context, bool withManager = true)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار ربط دفعات BOQ");
            var client = new Client
            {
                ClientCode = "C-802", OwnerName = "عميل تجريبي",
                PieceNumber = "802", PhoneNumber = "01000000000"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            var supplier = new SupplierOrContractor
            {
                Name = "مقاول تجريبي", Type = "مقاول"
            };
            var other = new SupplierOrContractor
            {
                Name = "مقاول آخر", Type = "مقاول"
            };
            context.SuppliersOrContractors.AddRange(supplier, other);
            var admin = new User
            {
                Username = "admin802", PasswordHash = "x",
                Role = UserRole.Admin, IsActive = true
            };
            var manager = new User
            {
                Username = "manager802", PasswordHash = "x",
                Role = UserRole.Manager, IsActive = withManager
            };
            var employee = new User
            {
                Username = "employee802", PasswordHash = "x",
                Role = UserRole.Employee, IsActive = true
            };
            context.Users.AddRange(admin, manager, employee);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-802",
                ProjectName = "مشروع تجريبي",
                ClientId = client.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            context.SaveChanges();
            return new Seed(
                project.Id, supplier.ID,
                new BoqActor(admin.Id, admin.Username, UserRole.Admin),
                new BoqActor(
                    manager.Id, manager.Username, UserRole.Manager),
                new BoqActor(
                    employee.Id, employee.Username,
                    UserRole.Employee));
        }

        private static async Task<(ContractorAgreement Agreement,
            ProgressCertificate Certificate)> ApprovedCertificateAsync(
            AppDbContext context, Seed seed,
            ContractorBoqService service)
        {
            var agreement = await service.CreateAgreementAsync(
                new ContractorAgreementInput
                {
                    ProjectId = seed.ProjectId,
                    SupplierOrContractorId = seed.SupplierId,
                    Title = "أعمال خرسانة",
                    PaidBy = SiteExpensePaidBy.Office,
                    RetentionPercentage = 10m,
                    RetentionCapAmount = 15_000m,
                    AdvanceAmount = 20_000m,
                    AdvanceRecoveryPercentage = 10m,
                    Lines = new List<BoqLineInput>
                    {
                        new()
                        {
                            Code = "1", Description = "خرسانة",
                            Unit = "م3", ContractQuantity = 100m,
                            UnitPrice = 1_000m
                        }
                    }
                }, seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id,
                new ProgressCertificateInput
                {
                    MeasurementDate = new DateTime(2026, 12, 26),
                    CumulativeQuantities = new Dictionary<int, decimal>
                    {
                        [agreement.Lines.ElementAt(0).Id] = 50m
                    },
                    Deductions = new List<CertificateDeductionInput>
                    {
                        new()
                        {
                            Description = "غرامة موثقة",
                            Amount = 1_000m,
                            DocumentReference = "محضر 2"
                        }
                    }
                }, seed.Admin);
            // إجمالي 50,000 احتجاز 5,000 استرداد 5,000 خصم 1,000 صافي 39,000
            Assert.Equal(39_000m, cert.NetPayableAmount);
            await service.ApproveAsync(cert.Id, seed.Manager);
            return (agreement, cert);
        }

        private static SupplierPayment SeedPayment(
            AppDbContext context, Seed seed, decimal amount,
            string number, int? purchaseInvoiceId = null,
            int? supplierId = null)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر دفعة قائمة لربط BOQ");
            var payment = new SupplierPayment
            {
                SupplierOrContractorId = supplierId ?? seed.SupplierId,
                Amount = amount,
                PaymentDate = new DateTime(2026, 12, 26),
                PaymentMethod = "تحويل",
                TransactionNumber = number,
                PurchaseInvoiceId = purchaseInvoiceId
            };
            context.SupplierPayments.Add(payment);
            context.SaveChanges();
            return payment;
        }

        private static (decimal SupplierBalance,
            decimal PurchaseTotal, int PurchaseCount,
            decimal TreasuryTotal, int TreasuryCount,
            decimal PaymentsTotal, int PaymentsCount)
            MoneyCharacterization(
                AppDbContext context, int supplierId)
        {
            var invoices = context.PurchaseInvoices
                .AsNoTracking().ToList();
            var payments = context.SupplierPayments
                .AsNoTracking().Include(p => p.PurchaseInvoice)
                .ToList();
            decimal balance =
                FinancialSummaryService
                    .SupplierRemainingAfterPayment(
                        invoices, payments, supplierId,
                        DateTime.MaxValue.Date, int.MaxValue);
            var treasury = context.TreasuryTransactions
                .AsNoTracking().ToList();
            return (balance, invoices.Sum(i => i.TotalAmount),
                invoices.Count, treasury.Sum(t => t.Amount),
                treasury.Count, payments.Sum(p => p.Amount),
                payments.Count);
        }

        [Fact]
        public async Task PaymentLinking_CapsAdvanceSeparateAndMoneyUnchanged()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var service = new ContractorBoqService(context);
            var (agreement, cert) =
                await ApprovedCertificateAsync(context, seed, service);

            // أموال قائمة: فاتورة شراء مكتب ودفعة على الحساب كبيرة
            int invoiceId;
            using (var scope = PermissionService
                       .BeginSystemSaveScope("بذر فاتورة شراء"))
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = "PI-802",
                    InvoiceDate = new DateTime(2026, 12, 1),
                    SupplierOrContractorId = seed.SupplierId,
                    TotalAmount = 10_000m,
                    Payer = PurchaseInvoicePayer.Office
                };
                context.PurchaseInvoices.Add(invoice);
                context.SaveChanges();
                invoiceId = invoice.ID;
            }
            var advancePayment = SeedPayment(
                context, seed, 20_000m, "SP-ADV");
            var certPayment = SeedPayment(
                context, seed, 50_000m, "SP-CERT");
            var linkedPayment = SeedPayment(
                context, seed, 5_000m, "SP-PI", invoiceId);
            int otherSupplierId = await context.SuppliersOrContractors
                .Where(s => s.ID != seed.SupplierId)
                .Select(s => s.ID).FirstAsync();
            var otherPayment = SeedPayment(
                context, seed, 9_000m, "SP-OTHER",
                supplierId: otherSupplierId);

            var before = MoneyCharacterization(context, seed.SupplierId);

            // دفعة مقدمة منفصلة: لا تخصم من متبقي المستحق الآن
            await service.AllocatePaymentAsync(
                agreement.Id, null, advancePayment.ID, 20_000m,
                CertificatePaymentAllocationKinds.AdvancePayment,
                seed.Admin);
            var summary1 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(20_000m, summary1.AdvancePaidAmount);
            Assert.Equal(0m, summary1.AdvanceRemainingToPayAmount);
            Assert.Equal(39_000m, summary1.RemainingPayableNowAmount);
            // فوق متبقي الدفعة المقدمة مرفوض
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.AllocatePaymentAsync(
                    agreement.Id, null, certPayment.ID, 1m,
                    CertificatePaymentAllocationKinds.AdvancePayment,
                    seed.Admin));

            // ربط جزئي بصافي المستخلص ثم سقوفه
            var allocation = await service.AllocatePaymentAsync(
                agreement.Id, cert.Id, certPayment.ID, 30_000m,
                CertificatePaymentAllocationKinds.CertificatePayment,
                seed.Employee);
            var summary2 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(30_000m,
                summary2.CertificatePaymentsAllocatedAmount);
            Assert.Equal(9_000m, summary2.RemainingPayableNowAmount);
            // فوق متبقي صافي المستخلص (9,000) مرفوض ولو الدفعة تكفي
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.AllocatePaymentAsync(
                    agreement.Id, cert.Id, certPayment.ID, 9_001m,
                    CertificatePaymentAllocationKinds
                        .CertificatePayment, seed.Admin));
            // دفعة فاتورة شراء ومقاول آخر لا تُربطان
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.AllocatePaymentAsync(
                    agreement.Id, null, linkedPayment.ID, 1_000m,
                    CertificatePaymentAllocationKinds
                        .CertificatePayment, seed.Admin));
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.AllocatePaymentAsync(
                    agreement.Id, null, otherPayment.ID, 1_000m,
                    CertificatePaymentAllocationKinds
                        .CertificatePayment, seed.Admin));
            // القابلة للربط: باقي certPayment فقط (20,000)
            var allocatable = await service
                .GetAllocatablePaymentsAsync(seed.SupplierId);
            Assert.Single(allocatable);
            Assert.Equal(20_000m, allocatable[0].RemainingAmount);

            // توصيف: الربط لم يغير رصيد مورد ولا شراء ولا خزينة ولا دفعات
            Assert.Equal(before,
                MoneyCharacterization(context, seed.SupplierId));

            // عكس الربط: موظف بلا صلاحية اعتماد مرفوض، وبلا سبب مرفوض
            await Assert.ThrowsAsync<PermissionDeniedException>(
                () => service.ReversePaymentAllocationAsync(
                    allocation.Id, 5_000m, seed.Employee, "خطأ ربط"));
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ReversePaymentAllocationAsync(
                    allocation.Id, 5_000m, seed.Manager, " "));
            await service.ReversePaymentAllocationAsync(
                allocation.Id, 5_000m, seed.Manager, "ربط زائد بالخطأ");
            var summary3 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(25_000m,
                summary3.CertificatePaymentsAllocatedAmount);
            Assert.Equal(14_000m, summary3.RemainingPayableNowAmount);
            // الأصل باقٍ والعكس صف سالب، والمال القائم كما هو
            Assert.Equal(3, await context
                .CertificatePaymentAllocations.CountAsync());
            Assert.Equal(before,
                MoneyCharacterization(context, seed.SupplierId));

            // إفراج احتجاز يرفع المستحق الآن ثم يُربط على الاتفاق
            await service.ReleaseRetentionAsync(
                agreement.Id, 5_000m, seed.Manager, "استلام ابتدائي");
            var summary4 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(44_000m, summary4.PayableNowBeforePayments);
            Assert.Equal(19_000m, summary4.RemainingPayableNowAmount);
            await service.AllocatePaymentAsync(
                agreement.Id, null, certPayment.ID, 19_000m,
                CertificatePaymentAllocationKinds.CertificatePayment,
                seed.Admin);
            var summary5 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(0m, summary5.RemainingPayableNowAmount);
            Assert.Equal(before,
                MoneyCharacterization(context, seed.SupplierId));
        }

        [Fact]
        public async Task PrintDocument_SettlementIdentitySelfApprovalAndDraft()
        {
            using var context = NewContext();
            var seed = SeedProject(context, withManager: false);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                new ContractorAgreementInput
                {
                    ProjectId = seed.ProjectId,
                    SupplierOrContractorId = seed.SupplierId,
                    Title = "أعمال خرسانة",
                    RetentionPercentage = 10m,
                    AdvanceAmount = 20_000m,
                    AdvanceRecoveryPercentage = 10m,
                    Lines = new List<BoqLineInput>
                    {
                        new()
                        {
                            Code = "1", Description = "خرسانة",
                            Unit = "م3", ContractQuantity = 100m,
                            UnitPrice = 1_000m
                        }
                    }
                }, seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id,
                new ProgressCertificateInput
                {
                    MeasurementDate = new DateTime(2026, 12, 26),
                    CumulativeQuantities = new Dictionary<int, decimal>
                    {
                        [agreement.Lines.ElementAt(0).Id] = 50m
                    }
                }, seed.Admin);

            async Task<ReportDocument> BuildAsync()
            {
                var detail = await service.GetDetailAsync(agreement.Id);
                var current = detail.Certificates
                    .First(c => c.Id == cert.Id);
                var lines = await context.CertificateLines
                    .Where(l => l.CertificateId == cert.Id)
                    .ToListAsync();
                var deductions = await context.CertificateDeductions
                    .Where(d => d.CertificateId == cert.Id)
                    .ToListAsync();
                return BoqCertificateReportBuilder.Build(
                    detail, current, lines, deductions);
            }

            // مسودة موسومة مسودة بلا فاتورة
            var draftDoc = await BuildAsync();
            Assert.True(draftDoc.CompactPortrait);
            Assert.Contains(draftDoc.Header.AppliedFilters,
                f => f.Contains("مسودة غير معتمدة"));

            // اعتماد ذاتي بسبب عند غياب معتمِد آخر يظهر في الطباعة
            await service.ApproveAsync(
                cert.Id, seed.Admin, "لا معتمِد آخر في المكتب");
            var doc = await BuildAsync();
            Assert.Empty(doc.Validate());
            var summary = doc.Sections.OfType<SummarySection>()
                .First().Metrics;
            string AllText() => string.Join(" | ", summary.Select(
                m => m.Label + "=" + m.Value.FormatForDisplay()));
            Assert.Contains("اعتماد ذاتي", AllText());
            Assert.Contains("لا معتمِد آخر في المكتب", AllText());
            Assert.Contains("فاتورة مستخلص مستقلة", AllText());
            Assert.Contains("احتجاز منفصل", AllText());
            var table = doc.Sections.OfType<TableSection>()
                .First(t => t.Title.Contains("جدول الكميات"));
            var dataRow = table.Rows.First(
                r => r.Kind == ReportRowKind.Data);
            // فترة قيمة 50,000 وتراكمي 50,000 وسابق صفر
            Assert.Equal(50_000m, dataRow.Cells[10].Number);
            Assert.Equal(50_000m, dataRow.Cells[9].Number);
            Assert.Equal(0m, dataRow.Cells[8].Number);
            Assert.Contains(doc.Sections,
                s => s is SignatureSection);
        }

        [Fact]
        public async Task Migration_CreatesAllocationTable()
        {
            using var context = NewContext();
            var tables = new List<string>();
            using var cmd = context.Database
                .GetDbConnection().CreateCommand();
            if (cmd.Connection!.State
                != System.Data.ConnectionState.Open)
                cmd.Connection.Open();
            cmd.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table'";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));
            Assert.Contains("CertificatePaymentAllocations", tables);
            Assert.False(context.Database.HasPendingModelChanges());
            await Task.CompletedTask;
        }

        [Fact]
        public void UiWiring_TabWindowPrintAndPaymentLinking()
        {
            string root = FindRepoRoot();
            string detailsXaml = File.ReadAllText(Path.Combine(
                root, "Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml"));
            string detailsCode = ReadPartialAware(
                root, "Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml.cs");
            Assert.Contains("مستخلصات المقاولين BOQ", detailsXaml);
            Assert.Contains("AddBoqAgreementButton", detailsXaml);
            Assert.Contains("ContractorBoqWindow", detailsCode);
            Assert.Contains("LoadBoqAgreementsAsync", detailsCode);

            string windowXaml = File.ReadAllText(Path.Combine(
                root, "Views", "SiteManagement",
                "ContractorBoqWindow.xaml"));
            string windowCode = File.ReadAllText(Path.Combine(
                root, "Views", "SiteManagement",
                "ContractorBoqWindow.xaml.cs"));
            foreach (string marker in new[]
                     {
                         "CreateBoqAgreementButton",
                         "NewBoqDraftButton", "SaveBoqDraftButton",
                         "ApproveBoqButton", "PrintBoqButton",
                         "AllocateBoqPaymentButton"
                     })
                Assert.Contains(marker, windowXaml);
            Assert.Contains("ApproveAsync", windowCode);
            Assert.Contains("ReverseAsync", windowCode);
            Assert.Contains("ReleaseRetentionAsync", windowCode);
            Assert.Contains("AllocatePaymentAsync", windowCode);
            Assert.Contains("ReversePaymentAllocationAsync",
                windowCode);
            Assert.Contains("BoqCertificateReportBuilder.Build",
                windowCode);
            Assert.Contains("ReportPrintHelper.ShowPrintWindow",
                windowCode);
            Assert.Contains("اعتماد ذاتي", windowCode);
        }

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException(
                "جذر المشروع غير موجود من مجلد الاختبارات.");
        }
    }
}
