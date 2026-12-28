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
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 8 — مستخلصات مقاولين BOQ: منطق تراكمي وسقوف،
    /// اعتماد واحد بفاتورة مستقلة بلا ازدواج، احتجاز
    /// منفصل بسجل إفراج، عكس بإشعار دائن، اعتماد ذاتي
    /// مشروط بغياب معتمِد آخر، وتوصيف أموال قبل/بعد يثبت
    /// أن دلالات فواتير الشراء ورصيد المورد والخزينة
    /// القائمة لم تتغير. بيانات اصطناعية ومسارات مؤقتة.
    /// </summary>
    public class BoqCertificateTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-boq-" + Guid.NewGuid().ToString("N"));

        public BoqCertificateTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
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

        private sealed record Seed(
            int ProjectId, int SupplierId,
            BoqActor Admin, BoqActor Manager, BoqActor Employee);

        private static Seed SeedProject(
            AppDbContext context, bool withManager = true)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار مستخلصات BOQ");
            var client = new Client
            {
                ClientCode = "C-801", OwnerName = "عميل تجريبي",
                PieceNumber = "801", PhoneNumber = "01000000000"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            var supplier = new SupplierOrContractor
            {
                Name = "مقاول تجريبي", Type = "مقاول"
            };
            context.SuppliersOrContractors.Add(supplier);
            var admin = new User
            {
                Username = "admin801", PasswordHash = "x",
                Role = UserRole.Admin, IsActive = true
            };
            var manager = new User
            {
                Username = "manager801", PasswordHash = "x",
                Role = UserRole.Manager, IsActive = withManager
            };
            var employee = new User
            {
                Username = "employee801", PasswordHash = "x",
                Role = UserRole.Employee, IsActive = true
            };
            context.Users.AddRange(admin, manager, employee);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-801",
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

        private static ContractorAgreementInput AgreementInput(
            Seed seed) => new()
            {
                ProjectId = seed.ProjectId,
                SupplierOrContractorId = seed.SupplierId,
                Title = "أعمال خرسانة وحديد",
                PaidBy = SiteExpensePaidBy.Office,
                RetentionPercentage = 10m,
                RetentionCapAmount = 15_000m,
                AdvanceAmount = 20_000m,
                AdvanceRecoveryPercentage = 10m,
                Lines = new List<BoqLineInput>
                {
                    new()
                    {
                        Code = "1", Description = "خرسانة مسلحة",
                        Unit = "م3", ContractQuantity = 100m,
                        UnitPrice = 1_000m
                    },
                    new()
                    {
                        Code = "2", Description = "حديد تسليح",
                        Unit = "طن", ContractQuantity = 10m,
                        UnitPrice = 5_000m
                    }
                }
            };

        private static ProgressCertificateInput Measure(
            ContractorAgreement agreement,
            decimal concrete, decimal steel,
            bool isFinal = false,
            params CertificateDeductionInput[] deductions) => new()
            {
                MeasurementDate = new DateTime(2026, 12, 26),
                IsFinal = isFinal,
                CumulativeQuantities = new Dictionary<int, decimal>
                {
                    [agreement.Lines.ElementAt(0).Id] = concrete,
                    [agreement.Lines.ElementAt(1).Id] = steel
                },
                Deductions = deductions.ToList()
            };

        /// <summary>
        /// توصيف الأموال القائمة: رصيد المورد بتعريف الكشف،
        /// وإجمالي فواتير الشراء وعددها، وحركات الخزينة.
        /// </summary>
        private static (decimal SupplierBalance,
            decimal PurchaseTotal, int PurchaseCount,
            decimal TreasuryTotal, int TreasuryCount)
            MoneyCharacterization(
                AppDbContext context, int supplierId)
        {
            var invoices = context.PurchaseInvoices
                .AsNoTracking().ToList();
            var payments = context.SupplierPayments
                .AsNoTracking()
                .Include(p => p.PurchaseInvoice)
                .ToList();
            decimal balance =
                FinancialSummaryService
                    .SupplierRemainingAfterPayment(
                        invoices, payments, supplierId,
                        DateTime.MaxValue.Date, int.MaxValue);
            var treasury = context.TreasuryTransactions
                .AsNoTracking().ToList();
            return (
                balance,
                invoices.Sum(i => i.TotalAmount),
                invoices.Count,
                treasury.Sum(t => t.Amount),
                treasury.Count);
        }

        private static void SeedExistingMoney(
            AppDbContext context, Seed seed)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر أموال قائمة لاختبار التوصيف");
            context.PurchaseInvoices.AddRange(
                new PurchaseInvoice
                {
                    InvoiceNumber = "PI-801",
                    InvoiceDate = new DateTime(2026, 12, 1),
                    SupplierOrContractorId = seed.SupplierId,
                    TotalAmount = 10_000m,
                    Payer = PurchaseInvoicePayer.Office
                },
                new PurchaseInvoice
                {
                    InvoiceNumber = "PI-802",
                    InvoiceDate = new DateTime(2026, 12, 2),
                    SupplierOrContractorId = seed.SupplierId,
                    TotalAmount = 5_000m,
                    Payer = PurchaseInvoicePayer.ClientDirectPaid
                });
            context.SupplierPayments.Add(new SupplierPayment
            {
                SupplierOrContractorId = seed.SupplierId,
                Amount = 3_000m,
                PaymentDate = new DateTime(2026, 12, 3),
                PaymentMethod = "نقدي",
                TransactionNumber = "SP-801"
            });
            context.SaveChanges();
        }

        // ---------- منطق نقي ----------

        [Fact]
        public void Logic_CumulativeCapsAdvanceAndNegativePeriod()
        {
            var lines = new[]
            {
                new BoqMeasureLine(1, 100m, 1_000m, 40m, 100m),
                new BoqMeasureLine(2, 10m, 5_000m, 2m, 10m)
            };
            var calc = BoqCertificateLogic.Calculate(
                lines, 10m, 15_000m, 5_000m,
                20_000m, 10m, 5_000m,
                new[] { 1_000m });
            Assert.Equal(100_000m, calc.GrossPeriodAmount);
            Assert.Equal(150_000m, calc.CumulativeGrossAmount);
            // احتجاز 10% = 10,000 وسقفه الباقي 10,000
            Assert.Equal(10_000m, calc.RetentionAmount);
            Assert.Equal(10_000m, calc.AdvanceRecoveryAmount);
            Assert.Equal(79_000m, calc.NetPayableAmount);
            Assert.False(calc.HasOverContractQuantity);

            // سقف احتجاز مستنفد ومتبقي دفعة أقل من النسبة
            var capped = BoqCertificateLogic.Calculate(
                lines, 10m, 15_000m, 15_000m,
                20_000m, 10m, 19_500m,
                Array.Empty<decimal>());
            Assert.Equal(0m, capped.RetentionAmount);
            Assert.Equal(500m, capped.AdvanceRecoveryAmount);

            // تصحيح قياس سابق: فترة سالبة ظاهرة بلا احتجاز
            var correction = BoqCertificateLogic.Calculate(
                new[] { new BoqMeasureLine(1, 100m, 1_000m, 40m, 35m) },
                10m, null, 4_000m, 20_000m, 10m, 4_000m,
                Array.Empty<decimal>());
            Assert.Equal(-5_000m, correction.GrossPeriodAmount);
            Assert.Equal(0m, correction.RetentionAmount);
            Assert.Equal(0m, correction.AdvanceRecoveryAmount);
            Assert.Equal(-5_000m, correction.NetPayableAmount);

            // تجاوز كمية العقد ونسبة إنجاز فوق 100
            var over = BoqCertificateLogic.CalculateLine(
                new BoqMeasureLine(1, 100m, 1_000m, 0m, 110m));
            Assert.True(over.ExceedsContractQuantity);
            Assert.Equal(110m, over.CompletionPercentage);

            // تقريب قروش بهوية تراكمية دقيقة
            var rounding = BoqCertificateLogic.CalculateLine(
                new BoqMeasureLine(1, 10m, 33.333m, 1m, 2m));
            Assert.Equal(33.33m, rounding.PreviousAmount);
            Assert.Equal(66.67m, rounding.CumulativeAmount);
            Assert.Equal(33.34m, rounding.PeriodAmount);
        }

        // ---------- دورة كاملة وتوصيف أموال ----------

        [Fact]
        public async Task FullCycle_OneObligationRetentionReleaseCreditNote()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            SeedExistingMoney(context, seed);
            var before = MoneyCharacterization(
                context, seed.SupplierId);
            Assert.Equal(7_000m, before.SupplierBalance);
            Assert.Equal(15_000m, before.PurchaseTotal);

            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);
            Assert.Equal(2, agreement.Lines.Count);

            // مستخلص 1: إجمالي فترة 50,000
            var cert1 = await service.CreateDraftAsync(
                agreement.Id,
                Measure(agreement, 40m, 2m, false,
                    new CertificateDeductionInput
                    {
                        Description = "غرامة تأخير موثقة",
                        Amount = 1_000m,
                        DocumentReference = "محضر 1"
                    }),
                seed.Admin);
            Assert.Equal(50_000m, cert1.GrossPeriodAmount);
            Assert.Equal(5_000m, cert1.RetentionAmount);
            Assert.Equal(5_000m, cert1.AdvanceRecoveryAmount);
            Assert.Equal(39_000m, cert1.NetPayableAmount);

            var invoice1 = await service.ApproveAsync(
                cert1.Id, seed.Manager);
            Assert.Equal(
                CertificateInvoiceKinds.CertificateInvoice,
                invoice1.Kind);
            // الفاتورة بالإجمالي قبل الاحتجاز، لا بالصافي
            Assert.Equal(50_000m, invoice1.GrossAmount);

            // اعتماد مكرر: رفض ولا التزام ثانٍ
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ApproveAsync(cert1.Id, seed.Manager));
            Assert.Equal(1, await context
                .ContractorCertificateInvoices.CountAsync());

            var summary1 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(150_000m, summary1.ContractValue);
            Assert.Equal(50_000m, summary1.InvoicedGrossAmount);
            Assert.Equal(5_000m, summary1.RetentionHeldAmount);
            Assert.Equal(44_000m,
                summary1.TotalOwedBeforePayments);
            Assert.Equal(39_000m,
                summary1.PayableNowBeforePayments);
            // توصيف: الأموال القائمة كما هي بعد الاعتماد
            Assert.Equal(before, MoneyCharacterization(
                context, seed.SupplierId));

            // مستخلص 2 ختامي: فترة 100,000 واحتجاز عند السقف
            var cert2 = await service.CreateDraftAsync(
                agreement.Id,
                Measure(agreement, 100m, 10m, isFinal: true),
                seed.Admin);
            Assert.Equal(cert1.Id, cert2.PreviousCertificateId);
            Assert.Equal(100_000m, cert2.GrossPeriodAmount);
            Assert.Equal(10_000m, cert2.RetentionAmount);
            Assert.Equal(80_000m, cert2.NetPayableAmount);
            await service.ApproveAsync(cert2.Id, seed.Manager);
            var closedAgreement = await context
                .ContractorAgreements
                .FirstAsync(a => a.Id == agreement.Id);
            Assert.Equal(ContractorAgreementStates.ClosedFinal,
                closedAgreement.State);
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.CreateDraftAsync(
                    agreement.Id,
                    Measure(agreement, 100m, 10m), seed.Admin));

            // إفراج احتجاز بسقف الباقي
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ReleaseRetentionAsync(
                    agreement.Id, 15_001m, seed.Manager,
                    "استلام ابتدائي"));
            await service.ReleaseRetentionAsync(
                agreement.Id, 6_000m, seed.Manager,
                "استلام ابتدائي بمحضر");
            var summary2 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(9_000m, summary2.RetentionHeldAmount);
            Assert.Equal(6_000m,
                summary2.RetentionReleasedAmount);
            Assert.Equal(134_000m,
                summary2.TotalOwedBeforePayments);
            Assert.Equal(125_000m,
                summary2.PayableNowBeforePayments);
            // هوية بلا ازدواج: صافي معتمد + مفرج = مستحق الآن
            Assert.Equal(
                summary2.NetPayableApprovedAmount
                    + summary2.RetentionReleasedAmount,
                summary2.PayableNowBeforePayments);

            // عكس الأقدم قبل الأحدث مرفوض
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ReverseAsync(
                    cert1.Id, seed.Manager, "خطأ قياس"));
            // عكس الختامي بإشعار دائن: الأصل باقٍ لا يُعدَّل
            var credit2 = await service.ReverseAsync(
                cert2.Id, seed.Manager, "خطأ قياس موثق");
            Assert.Equal(CertificateInvoiceKinds.CreditNote,
                credit2.Kind);
            Assert.Equal(-100_000m, credit2.GrossAmount);
            Assert.Equal(invoice1.Id + 1, credit2.OriginalInvoiceId);
            var original2 = await context
                .ContractorCertificateInvoices
                .FirstAsync(i => i.Id == credit2.OriginalInvoiceId);
            Assert.Equal(100_000m, original2.GrossAmount);
            // عكس مكرر مرفوض ولا إشعار ثانٍ
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ReverseAsync(
                    cert2.Id, seed.Manager, "ثانية"));
            Assert.Equal(1, await context
                .ContractorCertificateInvoices
                .CountAsync(i => i.CertificateId == cert2.Id
                    && i.Kind
                        == CertificateInvoiceKinds.CreditNote));

            var summary3 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(50_000m, summary3.InvoicedGrossAmount);
            Assert.Equal(44_000m,
                summary3.TotalOwedBeforePayments);
            // عكس الاحتجاز بسقف الباقي (حارس ما بعد الإفراج):
            // المحتجَز لا يسلب والمستحق الآن لا يتضخم بالمفرج
            Assert.Equal(0m, summary3.RetentionHeldAmount);
            Assert.Equal(44_000m,
                summary3.PayableNowBeforePayments);
            Assert.Equal(before, MoneyCharacterization(
                context, seed.SupplierId));

            // عكس الأول: الالتزام والمحتجَز والمستحق الآن تصفر؛
            // المفرج قبل العكس مسترد يظهر عند ربط السداد لا
            // مستحقًا إضافيًا
            await service.ReverseAsync(
                cert1.Id, seed.Manager, "إلغاء الاتفاق");
            var summary4 = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(0m, summary4.InvoicedGrossAmount);
            Assert.Equal(0m, summary4.TotalOwedBeforePayments);
            Assert.Equal(0m, summary4.RetentionHeldAmount);
            Assert.Equal(0m,
                summary4.PayableNowBeforePayments);
            Assert.Equal(before, MoneyCharacterization(
                context, seed.SupplierId));
        }

        // ---------- حارس العكس بعد سداد/إفراج ----------

        [Fact]
        public async Task Reverse_BlockedByAllocatedPaymentUntilUnallocated()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 10m, 0m),
                seed.Admin);
            await service.ApproveAsync(cert.Id, seed.Manager);
            Assert.Equal(8_000m, cert.NetPayableAmount);

            int paymentId;
            using (var scope = PermissionService
                       .BeginSystemSaveScope("دفعة على الحساب"))
            {
                var payment = new SupplierPayment
                {
                    SupplierOrContractorId = seed.SupplierId,
                    Amount = 8_000m,
                    PaymentDate = new DateTime(2026, 12, 26),
                    PaymentMethod = "نقدي",
                    TransactionNumber = "SP-BOQ-1"
                };
                context.SupplierPayments.Add(payment);
                context.SaveChanges();
                paymentId = payment.ID;
            }
            var allocation = await service.AllocatePaymentAsync(
                agreement.Id, cert.Id, paymentId, 8_000m,
                CertificatePaymentAllocationKinds.CertificatePayment,
                seed.Admin);

            var ex = await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ReverseAsync(
                    cert.Id, seed.Manager, "خطأ قياس"));
            Assert.Contains("سداد مربوط", ex.Message);
            Assert.Equal(0, await context
                .ContractorCertificateInvoices.CountAsync(
                    i => i.Kind
                        == CertificateInvoiceKinds.CreditNote));

            // عكس الربط أولًا ثم العكس يمر والمحتجَز يصفر
            await service.ReversePaymentAllocationAsync(
                allocation.Id, 8_000m, seed.Manager,
                "سداد سُجّل على مستخلص خاطئ");
            await service.ReverseAsync(
                cert.Id, seed.Manager, "خطأ قياس");
            var summary = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(0m, summary.RetentionHeldAmount);
            Assert.Equal(0m, summary.PayableNowBeforePayments);
        }

        [Fact]
        public async Task Reverse_AfterFullRetentionReleaseNoInflation()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 10m, 0m),
                seed.Admin);
            await service.ApproveAsync(cert.Id, seed.Manager);
            // إفراج الاحتجاز كله (1,000) ثم عكس المستخلص
            await service.ReleaseRetentionAsync(
                agreement.Id, 1_000m, seed.Manager,
                "استلام ابتدائي بمحضر");
            await service.ReverseAsync(
                cert.Id, seed.Manager, "إلغاء الأعمال");

            var summary = await service
                .GetAgreementSummaryAsync(agreement.Id);
            Assert.Equal(0m, summary.TotalOwedBeforePayments);
            // لا محتجَز سالب ولا مستحق الآن متضخم بالمفرج
            Assert.Equal(0m, summary.RetentionHeldAmount);
            Assert.Equal(0m, summary.PayableNowBeforePayments);
            Assert.Equal(1_000m, summary.RetentionReleasedAmount);
        }

        // ---------- اعتماد ذاتي ----------

        [Fact]
        public async Task SelfApproval_RejectedWhenAnotherApproverExists()
        {
            using var context = NewContext();
            var seed = SeedProject(context, withManager: true);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 10m, 0m),
                seed.Admin);
            // معتمِد آخر موجود: يُرفض ولو بسبب مكتوب
            var ex = await Assert.ThrowsAsync<
                ContractorBoqException>(
                () => service.ApproveAsync(
                    cert.Id, seed.Admin, "أنا وحدي اليوم"));
            Assert.Contains("معتمِد آخر", ex.Message);
            Assert.Equal(0, await context
                .ContractorCertificateInvoices.CountAsync());
            // يعتمده الآخر بنجاح وبلا علامة اعتماد ذاتي
            await service.ApproveAsync(cert.Id, seed.Manager);
            var approved = await context.ProgressCertificates
                .FirstAsync(c => c.Id == cert.Id);
            Assert.False(approved.IsSelfApproval);
        }

        [Fact]
        public async Task SelfApproval_AllowedWithReasonAndAuditWhenAlone()
        {
            using var context = NewContext();
            var seed = SeedProject(context, withManager: false);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 10m, 0m),
                seed.Admin);
            // بلا سبب: مرفوض
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ApproveAsync(cert.Id, seed.Admin));
            // بسبب: يمر ويظهر «اعتماد ذاتي» في السجل والتدقيق
            await service.ApproveAsync(
                cert.Id, seed.Admin, "لا معتمِد آخر في المكتب");
            var approved = await context.ProgressCertificates
                .FirstAsync(c => c.Id == cert.Id);
            Assert.True(approved.IsSelfApproval);
            Assert.Equal("لا معتمِد آخر في المكتب",
                approved.SelfApprovalReason);
            Assert.True(await context.CertificateEvents.AnyAsync(
                e => e.CertificateId == cert.Id
                    && e.EventType
                        == CertificateEventTypes.SelfApproved
                    && e.IsSelfApproval));
            Assert.True(await context.AuditEntries.AnyAsync(
                a => a.EntityType == nameof(ProgressCertificate)));
        }

        // ---------- حراس ----------

        [Fact]
        public async Task Guards_OverContractConcurrentDraftPermissions()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);

            // تجاوز كمية العقد: مسودة تحذر واعتماد موقوف
            var over = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 110m, 0m),
                seed.Admin);
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.ApproveAsync(over.Id, seed.Manager));
            Assert.Equal(0, await context
                .ContractorCertificateInvoices.CountAsync());

            // مسودتان على نفس السابق: الثانية تُرفض بعد اعتماد الأولى
            var draftA = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 10m, 0m),
                seed.Admin);
            var draftB = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 20m, 0m),
                seed.Admin);
            await service.ApproveAsync(draftA.Id, seed.Manager);
            var ex = await Assert.ThrowsAsync<
                ContractorBoqException>(
                () => service.ApproveAsync(draftB.Id, seed.Manager));
            Assert.Contains("آخر مستخلص معتمد", ex.Message);

            // صلاحيات: موظف يقيس ولا يعتمد، ومشاهد لا ينشئ
            var employeeDraft = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 15m, 0m),
                seed.Employee);
            await Assert.ThrowsAsync<PermissionDeniedException>(
                () => service.ApproveAsync(
                    employeeDraft.Id, seed.Employee));
            var viewer = new BoqActor(99, "viewer", UserRole.Viewer);
            await Assert.ThrowsAsync<PermissionDeniedException>(
                () => service.CreateAgreementAsync(
                    AgreementInput(seed), viewer));

            // سطر BOQ تجمّد بعد اعتماد مستخلص عليه
            int lineId = agreement.Lines.ElementAt(0).Id;
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.UpdateBoqLineAsync(lineId,
                    new BoqLineInput
                    {
                        Description = "خرسانة بسعر جديد",
                        ContractQuantity = 100m, UnitPrice = 2_000m
                    }, seed.Admin));
        }

        // ---------- هجرة ودمج ----------

        [Fact]
        public async Task Migration_CreatesTablesAndUniqueInvoiceGuard()
        {
            using var context = NewContext();
            var tables = new List<string>();
            using (var cmd = context.Database
                       .GetDbConnection().CreateCommand())
            {
                if (cmd.Connection!.State
                    != System.Data.ConnectionState.Open)
                    cmd.Connection.Open();
                cmd.CommandText =
                    "SELECT name FROM sqlite_master WHERE type='table'";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    tables.Add(reader.GetString(0));
            }
            foreach (string table in new[]
                     {
                         "ContractorAgreements", "BoqLines",
                         "ProgressCertificates", "CertificateLines",
                         "CertificateDeductions",
                         "ContractorCertificateInvoices",
                         "RetentionEvents", "CertificateEvents"
                     })
                Assert.Contains(table, tables);

            // قيد فريد (مستخلص + نوع): فاتورة ثانية لنفس
            // المستخلص يرفضها المخطط نفسه لا الخدمة فقط
            var seed = SeedProject(context);
            var service = new ContractorBoqService(context);
            var agreement = await service.CreateAgreementAsync(
                AgreementInput(seed), seed.Admin);
            var cert = await service.CreateDraftAsync(
                agreement.Id, Measure(agreement, 10m, 0m),
                seed.Admin);
            await service.ApproveAsync(cert.Id, seed.Manager);
            using var scope = PermissionService.BeginSystemSaveScope(
                "اختبار قيد فريد فاتورة مستخلص");
            context.ContractorCertificateInvoices.Add(
                new ContractorCertificateInvoice
                {
                    CertificateId = cert.Id,
                    AgreementId = agreement.Id,
                    ProjectId = seed.ProjectId,
                    SupplierOrContractorId = seed.SupplierId,
                    Kind =
                        CertificateInvoiceKinds.CertificateInvoice,
                    DocumentNumber = "CERT-DUP",
                    GrossAmount = 1m
                });
            await Assert.ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync());
        }

        private string RawBoqDb(
            string name, Action<SqliteConnection> seed)
        {
            string path = Path.Combine(_dir, name);
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE ContractorAgreements (
                    Id INTEGER PRIMARY KEY, ProjectId INTEGER,
                    SupplierOrContractorId INTEGER, Title TEXT,
                    State TEXT);
                CREATE TABLE ProgressCertificates (
                    Id INTEGER PRIMARY KEY, AgreementId INTEGER,
                    Number INTEGER, State TEXT);
                CREATE TABLE CertificateEvents (
                    Id TEXT PRIMARY KEY, CertificateId INTEGER,
                    AgreementId INTEGER, EventType TEXT,
                    OccurredAtUtc TEXT, Reason TEXT);
                CREATE TABLE RetentionEvents (
                    Id TEXT PRIMARY KEY, AgreementId INTEGER,
                    CertificateId INTEGER, Kind TEXT,
                    Amount TEXT, OccurredAtUtc TEXT);
                INSERT INTO ContractorAgreements VALUES
                    (1, 1, 1, 'اتفاق', 'نشط');
                INSERT INTO ProgressCertificates VALUES
                    (1, 1, 1, 'مسودة');";
            cmd.ExecuteNonQuery();
            seed(con);
            return path;
        }

        private static void Exec(SqliteConnection con, string sql)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        [Fact]
        public void Merge_TwoDevicesEventsUnionVisible()
        {
            string basePath = RawBoqDb("boq-base.db", _ => { });
            string localPath = RawBoqDb("boq-local.db", con =>
            {
                Exec(con,
                    "INSERT INTO CertificateEvents VALUES " +
                    "('aaaaaaaa-0000-0000-0000-000000000001', 1, 1, " +
                    "'Approved', '2026-12-26 10:00:00', NULL);");
                Exec(con,
                    "INSERT INTO RetentionEvents VALUES " +
                    "('aaaaaaaa-0000-0000-0000-000000000002', 1, 1, " +
                    "'احتجاز من مستخلص', '5000', " +
                    "'2026-12-26 10:00:00');");
            });
            string cloudPath = RawBoqDb("boq-cloud.db", con =>
                Exec(con,
                    "INSERT INTO CertificateEvents VALUES " +
                    "('aaaaaaaa-0000-0000-0000-000000000003', 1, 1, " +
                    "'SelfApproved', '2026-12-26 10:05:00', " +
                    "'لا معتمِد آخر');"));
            string output = Path.Combine(_dir, "boq-merged.db");
            var result = new ThreeWayMergeService().Merge(
                basePath, localPath, cloudPath, output);
            Assert.True(result.IntegrityOk);
            using var con = new SqliteConnection(
                $"Data Source={output};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText =
                "SELECT COUNT(*) FROM CertificateEvents";
            Assert.Equal(2L, (long)cmd.ExecuteScalar()!);
            cmd.CommandText =
                "SELECT COUNT(*) FROM RetentionEvents";
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        }
    }
}
