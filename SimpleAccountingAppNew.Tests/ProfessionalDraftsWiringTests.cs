using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.CommercialOperations;
using SimpleAccountingAppNew.Services.FinanceCompliance;
using SimpleAccountingAppNew.Services.ProfessionalDrafts;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OfficeOperations;
using SimpleAccountingAppNew.Services.SiteOperations;
using SimpleAccountingAppNew.Views.ProfessionalDrafts;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// ربط الأسس المهنية ومسوداتها (قيد مزدوج/دفتر، ETA،
    /// مطابقة بنك، ضرائب، CRM، مخزن، HR، RFI) بواجهة
    /// قراءة/مسودة آمنة فقط: تحويلات التجميع، ومسار مخفي
    /// بصلاحيتين، ومسح مصدر يمنع الحفظ/الإرسال من الشاشة.
    /// بيانات اصطناعية فقط — لا قاعدة حية ولا أرقام رسمية.
    /// </summary>
    public class ProfessionalDraftsWiringTests
    {
        private static string Root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Source(string relative) =>
            File.ReadAllText(Path.Combine(Root(), relative));

        private static TreasuryTransaction Move(
            int id, TransactionType type, decimal amount,
            string? from, string? to, DateTime? date = null) => new()
            {
                Id = id, Type = type, Amount = amount,
                FromAccount = from, ToAccount = to,
                Date = date ?? new DateTime(2026, 1, 15),
                Description = $"حركة {id}",
            };

        [Fact]
        public void Catalog_CoversAllEightFoundations_WithBoundaries()
        {
            var catalog = ProfessionalDraftScreenLogic.Catalog;
            Assert.Equal(8, catalog.Count);
            foreach (string feature in new[]
                     {
                         "قيد مزدوج", "ETA", "مطابقة بنك", "ضرائب",
                         "CRM", "مخزن", "HR", "RFI"
                     })
                Assert.Contains(catalog,
                    row => row.Feature.Contains(feature));
            Assert.All(catalog, row =>
            {
                Assert.False(string.IsNullOrWhiteSpace(row.Wiring));
                Assert.False(string.IsNullOrWhiteSpace(row.SafetyBoundary));
            });
        }

        [Fact]
        public void BankLedger_SignedFromBankAccountOnly_SkipsAccrualAndSelf()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 10_000m,
                    "عميل", TreasuryBalanceService.BankAccount),
                Move(2, TransactionType.OfficeExpense, 2_500m,
                    TreasuryBalanceService.BankAccount, "مصروف"),
                Move(3, TransactionType.CustomerPayment, 700m,
                    "عميل", TreasuryBalanceService.CashAccount),
                Move(4, TransactionType.SupervisionFeeAccrual, 900m,
                    "عميل", TreasuryBalanceService.BankAccount),
                Move(5, TransactionType.Transfer, 400m,
                    TreasuryBalanceService.BankAccount,
                    TreasuryBalanceService.BankAccount),
                Move(6, TransactionType.CustomerPayment, 600m,
                    "عميل", TreasuryBalanceService.BankAccount,
                    new DateTime(2026, 2, 1)),
            };
            var ledger = ProfessionalDraftScreenLogic.BankLedgerFromTreasury(
                movements, 2026, 1);
            Assert.Equal(2, ledger.Count);
            Assert.Equal(10_000m, ledger[0].SignedAmount);
            Assert.Equal(-2_500m, ledger[1].SignedAmount);
            Assert.All(ledger, entry => Assert.Null(entry.Reference));

            var parsed = BankStatementCsvParser.Parse(
                "Date,Description,Debit,Credit\n" +
                "2026-01-15,وارد,,10000\n" +
                "2026-01-15,منصرف,2500,\n");
            Assert.Empty(parsed.Errors);
            var result = BankReconciliationLogic.Reconcile(
                parsed.Lines, ledger);
            Assert.True(result.IsFullyMatched);
        }

        [Fact]
        public void TaxDraftLines_ParseExplicitRates_AndReport()
        {
            var period = TaxPeriodRange.ForMonth(2026, 1);
            var (vatEntries, vatErrors) =
                ProfessionalDraftScreenLogic.ParseVatDraftLines(
                    "مخرجات|100000|14\nمدخلات|40000|14\nسطر خاطئ", period);
            Assert.Equal(2, vatEntries.Count);
            Assert.Single(vatErrors);
            var vat = TaxReportLogic.BuildVatReport(vatEntries, period);
            Assert.True(vat.IsValid);
            Assert.Equal(14_000m, vat.OutputVat);
            Assert.Equal(5_600m, vat.InputVatRecoverable);
            Assert.Equal(8_400m, vat.VatPayable);

            var (whtEntries, whtErrors) =
                ProfessionalDraftScreenLogic.ParseWithholdingDraftLines(
                    "مورد أ|50000|1|123456789", period);
            Assert.Empty(whtErrors);
            var form41 = TaxReportLogic.BuildForm41Report(
                whtEntries, period);
            Assert.True(form41.IsValid);
            Assert.Equal(500m, form41.GrandWithheld);
        }

        [Fact]
        public void PayrollBrackets_ParseExplicitTable_BlankMeansUnconfigured()
        {
            var (brackets, errors) =
                ProfessionalDraftScreenLogic.ParsePayrollBrackets(
                    "0-40000:0؛ 40000-:10");
            Assert.Empty(errors);
            Assert.Equal(2, brackets.Count);
            Assert.Null(brackets[1].ToAnnual);

            var (none, noneErrors) =
                ProfessionalDraftScreenLogic.ParsePayrollBrackets("  ");
            Assert.Empty(none);
            Assert.Empty(noneErrors);
            var blocked = EgyptianHrLogic.CalculatePayroll(
                new EgyptianPayrollConfig(null, null, null, none),
                new PayrollInput(10_000m,
                    Array.Empty<PayrollAmountLine>(), 10_000m,
                    Array.Empty<PayrollAmountLine>()));
            Assert.False(blocked.IsValid);
        }

        [Fact]
        public void WarehousePositions_DerivedWeightedAverage_WithWarnings()
        {
            var reservations = new[]
            {
                new ReservationStockInput("أسمنت", "طن", new[]
                {
                    new ReservationMovementInput(
                        MaterialMovementType.Receipt,
                        new DateTime(2026, 1, 2), 1, 10m, 4_000m),
                    new ReservationMovementInput(
                        MaterialMovementType.Receipt,
                        new DateTime(2026, 1, 3), 2, 10m, 5_000m),
                    new ReservationMovementInput(
                        MaterialMovementType.Consumption,
                        new DateTime(2026, 1, 4), 3, 5m, 0m),
                    new ReservationMovementInput(
                        MaterialMovementType.CancelReservation,
                        new DateTime(2026, 1, 5), 4, 3m, 0m),
                    new ReservationMovementInput(
                        MaterialMovementType.Consumption,
                        new DateTime(2026, 1, 6), 5, 99m, 0m),
                }),
            };
            var row = Assert.Single(
                ProfessionalDraftScreenLogic.WarehousePositions(reservations));
            Assert.Equal(15m, row.Quantity);
            Assert.Equal(67_500m, row.Value);
            Assert.Equal(4_500m, row.AverageCost);
            Assert.Contains("أكبر من الرصيد", row.Warnings);
        }

        [Fact]
        public void EmployeeRows_ShowRecordedFiguresUnchanged()
        {
            var rows = ProfessionalDraftScreenLogic.EmployeeRows(new[]
            {
                new Employee
                {
                    Name = "موظف اختبار", Status = EmployeeStatus.Active,
                    HireDate = new DateTime(2024, 3, 1),
                    BaseSalary = 12_000m, NetSalary = 11_000m,
                },
            });
            var row = Assert.Single(rows);
            Assert.Equal("12,000.00", row.BaseSalaryText);
            Assert.Equal("11,000.00", row.RecordedNetSalaryText);
        }

        [Fact]
        public void DraftFoundations_CrmRfiEta_UsableInMemoryOnly()
        {
            var today = new DateOnly(2026, 1, 15);
            var opportunity = new CrmOpportunity(
                "CRM-1", "عميل محتمل", "ترخيص", OpportunityStage.Proposal,
                200_000m, NextFollowUpDate: today.AddDays(-2));
            Assert.Empty(CrmOpportunityLogic.Validate(opportunity));
            var pipeline = CrmOpportunityLogic.Summarize(
                new[] { opportunity }, today);
            Assert.Equal(100_000m, pipeline.WeightedOpenValue);
            Assert.Single(pipeline.OverdueFollowUps);

            var rfi = new RfiItem(
                "RFI-1", "تفصيلة", "ما سمك البلاطة؟", "مهندس موقع",
                "استشاري", today, today.AddDays(3), RfiState.Draft);
            Assert.True(RfiLogic.ValidateCreate(rfi).Allowed);
            Assert.True(RfiLogic.IsTransitionAllowed(
                RfiState.Draft, RfiState.Submitted));

            var draft = EtaInvoiceStateMachine.CreateDraft(
                "ETA-DRAFT-1", EtaDocumentKind.Invoice, 1_140m);
            Assert.True(draft.Success);
            Assert.True(draft.State!.CanEdit);
        }

        [Fact]
        public void Route_HiddenDualPermission_FactoryWired()
        {
            var route = ShellRouteRegistry.Find(ShellRoutes.ProfessionalDrafts);
            Assert.NotNull(route);
            Assert.False(route!.ShowInSidebar);
            Assert.Equal(AppPermission.ViewReports, route.Permission);
            Assert.Equal(AppPermission.ViewFinancialRecords,
                route.AdditionalPermission);

            string factory = Source(
                "Services/Navigation/ShellRouteFactory.cs");
            Assert.Contains("new ProfessionalDraftsContent()", factory);
            Assert.Contains(
                "ProfessionalDraftsContent => ShellRoutes.ProfessionalDrafts", factory);
        }

        [Fact]
        public void Screen_ReadOnlyDraft_NoSaveNoExternalSend()
        {
            string screen = Source(
                "Views/ProfessionalDrafts/ProfessionalDraftsContent.xaml.cs");
            Assert.Contains("AsNoTracking()", screen);
            Assert.Contains("CanViewProfessionalDrafts", screen);
            Assert.DoesNotContain("SaveChanges", screen);
            Assert.DoesNotContain("HttpClient", screen);
            Assert.DoesNotContain("context.Add", screen);
            Assert.DoesNotContain("context.Remove", screen);
            Assert.DoesNotContain("context.Update", screen);

            string logic = Source(
                "Services/ProfessionalDrafts/ProfessionalDraftScreenLogic.cs");
            Assert.DoesNotContain("SaveChanges", logic);
            Assert.DoesNotContain("HttpClient", logic);
            Assert.DoesNotContain("DbContext", logic);

            string xaml = Source(
                "Views/ProfessionalDrafts/ProfessionalDraftsContent.xaml");
            Assert.Contains("قراءة ومسودات فقط", xaml);
            Assert.Contains("لا إرسال خارجي", xaml);
            Assert.DoesNotContain("Content=\"حفظ\"", xaml);
            Assert.DoesNotContain("Content=\"ترحيل\"", xaml);
        }

        [Fact]
        public void PermissionGate_RequiresBothPermissions()
        {
            Assert.False(ProfessionalDraftsContent.CanViewProfessionalDrafts(null));
            foreach (UserRole role in Enum.GetValues<UserRole>())
            {
                bool expected =
                    PermissionService.Can(role, AppPermission.ViewReports)
                    && PermissionService.Can(
                        role, AppPermission.ViewFinancialRecords);
                Assert.Equal(expected,
                    ProfessionalDraftsContent.CanViewProfessionalDrafts(role));
            }
        }
    }
}
