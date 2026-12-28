using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.OfficeOperations;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.GlLinks;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Procurement;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 69-75 موجة ثانية: إدخال مشتريات كامل
    /// من نصوص الواجهة، عقد CRM تشغيلي بأنشطة AuditEntries
    /// داخل قاعدة مؤقتة، حساب مصروف ضريبة غير قابلة للخصم
    /// واستبعاد تسويات، وترحيل HR/شركاء/Timesheet ظلي
    /// محفوظ في GL ذاكرة. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Tasks69_75Wave2Tests
    {
        private static DateOnly D(int month, int day) =>
            new(2027, month, day);

        // ---------- 72: إدخال المشتريات ----------

        [Fact]
        public void ProcurementParser_ArabicDigits_AndExplicitFields()
        {
            var lines = ProcurementInputParser
                .ParseProcurementLines("ITEM-1|١٠|٢٥٫٥٠|٥|١٤");
            var line = Assert.Single(lines);
            Assert.Equal(10m, line.Quantity);
            Assert.Equal(25.50m, line.UnitPrice);
            Assert.Equal(5m, line.DiscountPercent);
            Assert.Equal(14m, line.TaxPercent);

            // غياب الخصم/الضريبة لا يُفترض صفرًا.
            Assert.Throws<FormatException>(() =>
                ProcurementInputParser.ParseProcurementLines(
                    "ITEM-1|10|25.50"));
            Assert.Throws<FormatException>(() =>
                ProcurementInputParser.ParseInvoiceLines(
                    "ITEM-1|10|25.50"));
            Assert.Throws<FormatException>(() =>
                ProcurementInputParser.ParseReceiptLines(
                    "ITEM-1|10"));
        }

        [Fact]
        public void ProcurementChain_FullEntryFromUiText()
        {
            var chain = new ProcurementChain();
            Assert.True(chain.AddRequisition(
                new PurchaseRequisition(
                    "REQ-1", "طالب اختباري", D(1, 2),
                    ProcurementInputParser.ParseProcurementLines(
                        "ITEM-1|10|100|0|10"))).IsValid);
            Assert.True(chain.TransitionRequisition(
                "REQ-1", PurchaseRequisitionStatus.Approved)
                .Item1.IsValid);
            var (convert, order) = chain.ConvertRequisitionToOrder(
                "REQ-1", "PO-1", "SUP-1", D(1, 3));
            Assert.True(convert.IsValid,
                string.Join("؛", convert.Errors));
            Assert.NotNull(order);
            Assert.True(chain.TransitionOrder(
                "PO-1", PurchaseOrderStatus.Approved)
                .Item1.IsValid);
            var (receive, ledger) = chain.Receive(
                new GoodsReceipt(
                    "GRN-1", "PO-1", D(1, 4),
                    ProcurementInputParser.ParseReceiptLines(
                        "ITEM-1|10|10")),
                "WH-1", InventoryCostBasis.NetExcludingTax, 0m);
            Assert.True(receive.IsValid,
                string.Join("؛", receive.Errors));
            Assert.Single(ledger);
            Assert.Equal(10m, chain.Position("WH-1", "ITEM-1")
                .Quantity);

            var (register, invoice) = chain.RegisterInvoice(
                "INV-1", "PO-1", D(1, 5),
                ProcurementInputParser.ParseInvoiceLines(
                    "ITEM-1|10|100|10"),
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.True(register.IsValid,
                string.Join("؛", register.Errors));
            Assert.Equal(SupplierInvoiceStatus.MatchedUnpaid,
                invoice!.Status);
            Assert.Equal(1_100m, chain.Outstanding("INV-1"));

            var (pay, payment, _) = chain.PayInvoice(
                "PAY-1", "INV-1", D(1, 6), 1_100m,
                "تحويل اختباري", "REF-1", "BANK-1");
            Assert.True(pay.IsValid, string.Join("؛", pay.Errors));
            Assert.NotNull(payment);
            Assert.Equal(0m, chain.Outstanding("INV-1"));
            Assert.Equal(SupplierInvoiceStatus.Paid,
                chain.Invoices.Single().Status);
        }

        // ---------- 70: ضريبة غير قابلة للخصم ----------

        [Fact]
        public void Tax70_SettlementIdsParsed_AndExpenseAccountEnforced()
        {
            Assert.Equal(
                new[] { "JE-1", "JE-2" },
                TaxGlReconciliation.ParseSettlementEntryIds(
                    "JE-1، JE-2\nJE-1;"));
            Assert.Empty(TaxGlReconciliation
                .ParseSettlementEntryIds("  "));

            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("VAT-T", "قيمة مضافة اختبارية",
                    Plan4TaxKind.Vat, 10m, D(1, 1),
                    SourceReference: "إدخال اختبار")
            });
            var report = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new[]
                {
                    new TaxPeriodEntry("T1", D(1, 5),
                        TaxEntryDirection.VatInput, "VAT-T",
                        1_000m, InputVatRecoverable: false)
                },
                D(1, 1), D(1, 31));
            var chart = GlChartOfAccounts
                .DefaultProposedChart();

            var asset = TaxGlReconciliation.Reconcile(
                report, Array.Empty<GlJournalEntry>(),
                TaxGlReconciliation.DefaultChartMapping with
                {
                    VatInputNonRecoverableAccountCode = "1101"
                },
                chart: chart);
            Assert.Contains(asset.Blockers,
                b => b.Contains("حساب مصروف"));

            var expense = TaxGlReconciliation.Reconcile(
                report, Array.Empty<GlJournalEntry>(),
                TaxGlReconciliation.DefaultChartMapping with
                {
                    VatInputNonRecoverableAccountCode = "5102"
                },
                chart: chart);
            Assert.DoesNotContain(expense.Blockers,
                b => b.Contains("حساب مصروف"));
        }

        // ---------- 71: عقد CRM تشغيلي ----------

        private sealed class CrmDb : IDisposable
        {
            private readonly string _dir = Path.Combine(
                Path.GetTempPath(),
                "triplea-crm-wave2-" + Guid.NewGuid()
                    .ToString("N"));

            public CrmDb() => Directory.CreateDirectory(_dir);

            public AppDbContext NewContext()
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

            public void Dispose()
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(_dir, true); }
                catch { }
            }
        }

        private static IDisposable AsAdmin()
        {
            var previous = CurrentUser.LoggedInUser;
            CurrentUser.LoggedInUser = new User
            {
                Id = 99, Username = "wave2-test",
                Role = UserRole.Admin
            };
            return new Restore(previous);
        }

        private sealed class Restore(User? previous) : IDisposable
        {
            public void Dispose() =>
                CurrentUser.LoggedInUser = previous;
        }

        private static (int ClientId, int EngineerId) SeedCrm(
            AppDbContext db, bool legacyConverted)
        {
            var client = new Client
            {
                ClientCode = "C-T", OwnerName = "عميل اختباري"
            };
            var engineer = new Engineer
            {
                Name = "مهندس اختباري",
                SyndicateRegistration = "REG-T"
            };
            db.Clients.Add(client);
            db.Engineers.Add(engineer);
            db.SaveChanges();
            var now = new DateTime(2027, 1, 1, 0, 0, 0,
                DateTimeKind.Utc);
            var opportunity = new Plan4CrmOpportunityEntity
            {
                CompanyId = 1, OpportunityId = "OPP-T",
                ClientName = "عميل اختباري",
                Title = "فرصة اختبارية",
                Stage = (int)(legacyConverted
                    ? CrmStage.Won : CrmStage.Negotiation),
                Currency = "EGP",
                CreatedAtUtc = now, UpdatedAtUtc = now
            };
            opportunity.Offers.Add(new Plan4CrmOfferEntity
            {
                CompanyId = 1, OfferId = "OFF-T",
                Number = "Q-T", ClientName = "عميل اختباري",
                Status = (int)(legacyConverted
                    ? CrmOfferStatus.Converted
                    : CrmOfferStatus.Accepted),
                Currency = "EGP", IssueDate = D(1, 2),
                DiscountPercent = 0m, TaxPercent = 0m,
                Terms = "شروط اختبارية",
                ConvertedContractRef = legacyConverted
                    ? "LIC-T" : null,
                ConvertedAtUtc = legacyConverted ? now : null,
                CreatedAtUtc = now, UpdatedAtUtc = now,
                Lines = new List<Plan4CrmOfferLineEntity>
                {
                    new()
                    {
                        LineNumber = 1,
                        Description = "خدمة اختبارية",
                        Quantity = 2m, Unit = "خدمة",
                        UnitPrice = 5_000m
                    }
                }
            });
            db.Set<Plan4CrmOpportunityEntity>().Add(opportunity);
            db.SaveChanges();
            return (client.ID, engineer.Id);
        }

        private static CrmOperationalContractInput ContractInput(
            CrmOperationalContractKind kind, int clientId,
            int engineerId, bool confirmMismatch = false) =>
            new(kind, clientId, engineerId, "LIC-T", D(1, 10),
                D(2, 10), "فاعل اختباري", "مكتب اختباري",
                "عنوان اختباري", "01000000000", null, null,
                "1", "100", "موقع اختباري", null, null,
                "نطاق اختباري", "تحويل", null, null,
                confirmMismatch, true);

        [Fact]
        public async Task Crm71_LicenseContractAndDbActivities()
        {
            using var _ = AsAdmin();
            using var fixture = new CrmDb();
            int clientId, engineerId;
            await using (var seed = fixture.NewContext())
                (clientId, engineerId) = SeedCrm(seed, false);

            // اختلاف اسم العميل بلا تأكيد: رفض بلا تغيير.
            await using (var db = fixture.NewContext())
            {
                var other = new Client
                {
                    ClientCode = "C-X",
                    OwnerName = "عميل آخر اختباري"
                };
                db.Clients.Add(other);
                await db.SaveChangesAsync();
                var refused = await CrmOperationalConversionService
                    .ConvertAsync(db, 1, "OPP-T",
                        ContractInput(
                            CrmOperationalContractKind.License,
                            other.ID, engineerId),
                        DateTime.UtcNow);
                Assert.False(refused.Success);
                Assert.Empty(db.ProfessionalLicenseContracts);
            }

            CrmOperationalConversionResult result;
            await using (var db = fixture.NewContext())
                result = await CrmOperationalConversionService
                    .ConvertAsync(db, 1, "OPP-T",
                        ContractInput(
                            CrmOperationalContractKind.License,
                            clientId, engineerId),
                        DateTime.UtcNow);
            Assert.True(result.Success,
                string.Join("؛", result.Errors));
            Assert.True(result.ActivitiesSaved >= 4);

            await using (var db = fixture.NewContext())
            {
                var contract = await db
                    .ProfessionalLicenseContracts.SingleAsync();
                Assert.Equal("LIC-T", contract.ContractNumber);
                Assert.Equal(10_000m, contract.TotalFees);
                Assert.Contains("خدمة اختبارية", contract.Notes);
                var opportunity = await db
                    .Set<Plan4CrmOpportunityEntity>()
                    .Include(o => o.Offers).SingleAsync();
                Assert.Equal((int)CrmStage.Won,
                    opportunity.Stage);
                Assert.Equal(
                    (int)CrmOfferStatus.Converted,
                    opportunity.Offers.Single().Status);
                Assert.Equal("LIC-T", opportunity.Offers
                    .Single().ConvertedContractRef);
                var audits = await db.AuditEntries
                    .Where(a => a.Reason != null
                        && a.Reason.Contains("فاعل تحويل CRM"))
                    .ToListAsync();
                Assert.Contains(audits, a =>
                    a.EntityType
                    == nameof(ProfessionalLicenseContract));
                Assert.Contains(audits, a =>
                    a.EntityType
                    == nameof(Plan4CrmOpportunityEntity));
                Assert.Contains(audits, a =>
                    a.EntityType
                    == nameof(Plan4CrmOfferEntity));
                Assert.Contains(audits, a =>
                    a.EntityType == nameof(
                        Plan4CrmOpportunityStageChangeEntity));
            }

            // إعادة التحويل: موجود، لا عقد ثانٍ.
            await using (var db = fixture.NewContext())
            {
                var again = await CrmOperationalConversionService
                    .ConvertAsync(db, 1, "OPP-T",
                        ContractInput(
                            CrmOperationalContractKind.License,
                            clientId, engineerId),
                        DateTime.UtcNow);
                Assert.True(again.Success);
                Assert.True(again.AlreadyConverted);
                Assert.Equal(1, await db
                    .ProfessionalLicenseContracts.CountAsync());
            }
        }

        [Fact]
        public async Task Crm71_LegacyConvertedOffer_CompletesSupervision()
        {
            using var _ = AsAdmin();
            using var fixture = new CrmDb();
            int clientId, engineerId;
            await using (var seed = fixture.NewContext())
                (clientId, engineerId) = SeedCrm(seed, true);

            await using var db = fixture.NewContext();
            var result = await CrmOperationalConversionService
                .ConvertAsync(db, 1, "OPP-T",
                    ContractInput(
                        CrmOperationalContractKind.Supervision,
                        clientId, engineerId),
                    DateTime.UtcNow);
            Assert.True(result.Success,
                string.Join("؛", result.Errors));
            var contract = await db
                .ProfessionalSupervisionContracts.SingleAsync();
            Assert.Equal("LIC-T", contract.ContractNumber);
            Assert.Equal(10_000m, contract.TotalFees);
            Assert.Equal("مبلغ ثابت", contract.FeesType);
        }

        // ---------- 73-75: ترحيل ظلي محفوظ ----------

        private sealed class GlTestDbContext : DbContext
        {
            public GlTestDbContext(
                DbContextOptions<GlTestDbContext> options)
                : base(options) { }

            protected override void OnModelCreating(
                ModelBuilder modelBuilder) =>
                modelBuilder.ConfigurePlan4GlEntities();
        }

        private static Payslip Slip(decimal gross = 10_000m) =>
            new("EMP-1", "موظف اختباري", "2027-01", gross,
                Array.Empty<PayrollLine>(), 0m, gross, 1_000m,
                gross - 1_000m, 500m, gross + 500m, false);

        [Fact]
        public async Task HrPartnersTimesheet_ShadowPostedSaved_Idempotent()
        {
            using var connection = new SqliteConnection(
                "Data Source=:memory:");
            connection.Open();
            var options =
                new DbContextOptionsBuilder<GlTestDbContext>()
                    .UseSqlite(connection).Options;
            using (var context = new GlTestDbContext(options))
                context.Database.EnsureCreated();
            var repository = new GlRepository(
                () => new GlTestDbContext(options));
            var input = new HrPartnersTimesheetShadowInput(
                D(1, 31), "OFFICE", ShadowCashChannel.Bank,
                PartnerGlAppropriationMode
                    .AppropriationFromProfit,
                null, new DateOnly(2026, 12, 31),
                D(1, 1), D(1, 31), D(1, 1), D(1, 31),
                "فاعل اختباري");
            var capacities = new[]
            {
                new EngineerCapacity(
                    "EMP-1", "موظف اختباري", 100m, 10_500m)
            };
            var timesheet = new[]
            {
                new HrTimesheetEntry("TS-1", "EMP-1", D(1, 5),
                    "P-1", HrTimeCategory.Billable, 50m),
                new HrTimesheetEntry("TS-2", "EMP-1", D(1, 6),
                    null, HrTimeCategory.Internal, 50m)
            };
            var partners = new[]
                { new Plan4Partner(1, "شريك اختباري") };
            var openings = new[]
            {
                new Plan4OpeningBalances(1, 100_000m, -5_000m)
            };
            var movements = new[]
            {
                new Plan4CapitalMovement(
                    "CAP-1", 1, D(1, 10),
                    Plan4CapitalMovementKind.Contribution,
                    10_000m)
            };
            var currents = new[]
            {
                new Plan4CurrentEntry(
                    "CUR-1", 1, D(1, 15),
                    Plan4CurrentEntryKind.ProfitShare, 20_000m),
                new Plan4CurrentEntry(
                    "CUR-2", 1, D(1, 20),
                    Plan4CurrentEntryKind.Drawings, 3_000m)
            };

            Task<HrPartnersTimesheetShadowResult> Run(
                Payslip slip) =>
                HrPartnersTimesheetShadowPoster.PostAsync(
                    repository, 1, input, new[] { slip },
                    capacities, timesheet, partners, openings,
                    movements, currents);

            var first = await Run(Slip());
            Assert.Empty(first.Conflicts);
            Assert.Empty(first.Rejected);
            Assert.Equal(6, first.SavedNewEntryIds.Count);
            Assert.Equal(5_250m, first.ProjectLaborCost);
            var statement = Assert.Single(
                first.PartnerStatements);
            Assert.Equal(100_000m, statement.OpeningCapital);
            Assert.Equal(110_000m, statement.ClosingCapital);
            Assert.Equal(-5_000m, statement.OpeningCurrent);
            Assert.Equal(12_000m, statement.ClosingCurrent);
            Assert.Equal(122_000m, statement.TotalEquity);

            var stored = await repository.ListEntriesAsync(1);
            Assert.Equal(6, stored.Count);
            Assert.All(stored, e => Assert.Equal(
                GlEntryStatus.Posted, e.Status));

            var second = await Run(Slip());
            Assert.Empty(second.SavedNewEntryIds);
            Assert.Equal(6, second.AlreadySavedEntryIds.Count);
            Assert.Equal(6,
                (await repository.ListEntriesAsync(1)).Count);

            // تغيّر القسيمة بعد الترحيل: تعارض لا كتابة فوقه.
            var changed = await Run(Slip(11_000m));
            Assert.Contains(changed.Conflicts,
                c => c.Contains("SHADOW-HR-PAYROLL-2027-01"));
            Assert.Equal(6,
                (await repository.ListEntriesAsync(1)).Count);
        }
    }
}
