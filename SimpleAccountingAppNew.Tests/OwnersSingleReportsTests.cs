using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تقارير اتحاد مفردة مفصلة: إيصال مرقّم واحد وكشف وحدة
    /// واحدة فوق محرك ReportDocument الموحد. بيانات اصطناعية
    /// ومنطق نقي فقط — لا قاعدة ولا طباعة فعلية.
    /// </summary>
    public class OwnersSingleReportsTests
    {
        private static readonly DateTime Issued =
            new(2026, 12, 29, 10, 0, 0);

        private static OwnersReceiptSnapshot Receipt(
            bool reversed = false) => new(
            "OU-2026-0007", 7, "U-3", 1500m, new DateTime(2026, 12, 20),
            "تحويل", "REF-9", OwnersFundKind.Operating,
            AdvanceOriginalAmount: 500m, AdvanceRemaining: 200m,
            Allocations: new[]
            {
                new OwnersReceiptAllocation(
                    "C-1", "صيانة ديسمبر", OwnersFundKind.Operating,
                    1000m, OwnersAllocationSource.ReceiptCash,
                    new DateTime(2026, 12, 20), reversed),
                new OwnersReceiptAllocation(
                    "C-2", "صيانة يناير", OwnersFundKind.Operating,
                    300m, OwnersAllocationSource.Advance,
                    new DateTime(2026, 12, 28), reversed)
            },
            reversed ? OwnersReceiptStatus.Reversed
                : OwnersReceiptStatus.Posted,
            reversed ? "OU-REV-2026-0002" : null,
            reversed ? new DateTime(2026, 12, 29) : null,
            reversed ? "سداد مكرر" : null,
            IdempotencyKey: null);

        [Fact]
        public void ReceiptDocument_NumberedAllocationsAndAdvance()
        {
            var doc = OwnersSingleReportBuilder.BuildReceiptDocument(
                Receipt(), "اتحاد النور", "3 — مالك اصطناعي",
                "مكتب اصطناعي", "user", Issued);

            Assert.Contains("OU-2026-0007", doc.Header.Title);
            Assert.Equal("OU-2026-0007", doc.Header.EntityCode);
            Assert.Empty(doc.Validate());
            var table = doc.Sections.OfType<TableSection>().Single();
            Assert.Equal(1300m, table.SumDataRows(4));
            Assert.Equal(ReportRowKind.Total, table.Rows[^1].Kind);
            var summary = doc.Sections.OfType<SummarySection>().Single();
            Assert.Equal(1500m, summary.Metrics[0].Value.Number);
            Assert.Contains(doc.Sections.OfType<TextSection>()
                    .SelectMany(s => s.Paragraphs),
                p => p.Contains("لا ازدواج تحصيل"));
            Assert.Contains(doc.Sections,
                s => s is SignatureSection);
        }

        [Fact]
        public void ReceiptDocument_ReversedAndStampAreExplicit()
        {
            var doc = OwnersSingleReportBuilder.BuildReceiptDocument(
                Receipt(reversed: true), "اتحاد النور", "3",
                "مكتب", "user", Issued,
                stamp: "بيانات تجريبية موسومة");

            Assert.Contains("(معكوس)", doc.Header.Title);
            Assert.Contains(doc.Header.AppliedFilters,
                f => f.Contains("OU-REV-2026-0002")
                    && f.Contains("سداد مكرر"));
            Assert.Contains(doc.Header.AppliedFilters,
                f => f.Contains("تجريبية"));
        }

        [Fact]
        public void ReceiptDocument_BlankNumberOrZeroAmountThrows()
        {
            var blank = Receipt() with { Number = " " };
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersSingleReportBuilder.BuildReceiptDocument(
                    blank, "اتحاد", "3", "مكتب", "user", Issued));
            var zero = Receipt() with { Amount = 0m };
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersSingleReportBuilder.BuildReceiptDocument(
                    zero, "اتحاد", "3", "مكتب", "user", Issued));
        }

        private static OwnersUnitStatement Statement()
        {
            var association = new OwnersAssociation
            {
                Id = 1, Name = "اتحاد النور"
            };
            var unit = new OwnersUnit
            {
                Id = 3, AssociationId = 1, UnitCode = "3",
                OwnerName = "مالك اصطناعي", AreaSqm = 100m,
                Coefficient = 1m,
                Status = OwnersUnionConstants.UnitOwned
            };
            OwnersCharge Charge(int id, string title, string status,
                DateTime due, decimal amount,
                params OwnersPayment[] payments) => new()
            {
                Id = id, AssociationId = 1, Title = title,
                PeriodLabel = title, DueDate = due, Status = status,
                Lines = new List<OwnersChargeLine>
                {
                    new()
                    {
                        Id = id * 10, ChargeId = id, UnitId = 3,
                        Amount = amount,
                        Payments = payments.ToList()
                    }
                }
            };
            var charges = new[]
            {
                Charge(1, "صيانة نوفمبر",
                    OwnersUnionConstants.ChargeIssued,
                    new DateTime(2026, 11, 1), 1000m,
                    new OwnersPayment
                    {
                        Id = 1, Amount = 400m,
                        PaidAt = new DateTime(2026, 11, 5),
                        Method = "نقدي"
                    },
                    new OwnersPayment
                    {
                        Id = 2, Amount = 100m,
                        PaidAt = new DateTime(2026, 11, 6),
                        IsReversed = true,
                        ReversalReason = "سداد مكرر"
                    }),
                Charge(2, "صيانة ديسمبر",
                    OwnersUnionConstants.ChargeIssued,
                    new DateTime(2027, 1, 1), 1000m),
                Charge(3, "مطالبة ملغاة",
                    OwnersUnionConstants.ChargeCancelled,
                    new DateTime(2026, 10, 1), 500m,
                    new OwnersPayment
                    {
                        Id = 3, Amount = 500m,
                        PaidAt = new DateTime(2026, 10, 2)
                    })
            };
            return OwnersUnionLogic.BuildUnitStatement(
                association, unit, charges, new DateTime(2026, 12, 29));
        }

        [Fact]
        public void UnitStatement_BalanceExcludesCancelledAndReversed()
        {
            var statement = Statement();
            Assert.Equal(2000m, statement.Balance.TotalCharged);
            Assert.Equal(400m, statement.Balance.TotalPaid);
            Assert.Equal(1600m, statement.Balance.Remaining);
            Assert.Equal(600m, statement.Balance.OverdueAmount);
            Assert.Equal(3, statement.Lines.Count);
            Assert.Single(statement.Lines, l => l.IsCancelled);
            Assert.Equal(3, statement.Payments.Count);
            Assert.Single(statement.Payments, p => p.IsReversed);
            Assert.Single(statement.Payments,
                p => p.OnCancelledCharge);
        }

        [Fact]
        public void UnitStatementDocument_TotalsMatchBalance()
        {
            var statement = Statement();
            var doc = OwnersSingleReportBuilder
                .BuildUnitStatementDocument(
                    statement, "مكتب اصطناعي", "user", Issued);

            Assert.Empty(doc.Validate());
            Assert.Contains("اتحاد النور", doc.Header.EntityName);
            var tables = doc.Sections.OfType<TableSection>().ToList();
            // مطالبات قائمة، ملغاة، سدادات قائمة، خارج المسدد
            Assert.Equal(4, tables.Count);
            Assert.Equal(statement.Balance.TotalCharged,
                tables[0].SumDataRows(3));
            Assert.Equal(statement.Balance.TotalPaid,
                tables[0].SumDataRows(4));
            Assert.Equal(statement.Balance.Remaining,
                tables[0].SumDataRows(5));
            Assert.Equal(statement.Balance.TotalPaid,
                tables[2].SumDataRows(4));
            Assert.Contains("ملغاة", tables[1].Title);
            Assert.Contains("خارج المسدد", tables[3].Title);
        }

        [Fact]
        public void UnitStatement_UnitOfOtherAssociationThrows()
        {
            var association = new OwnersAssociation
            {
                Id = 2, Name = "اتحاد آخر"
            };
            var unit = new OwnersUnit
            {
                Id = 3, AssociationId = 1, UnitCode = "3"
            };
            Assert.Throws<OwnersUnionException>(() =>
                OwnersUnionLogic.BuildUnitStatement(
                    association, unit,
                    Array.Empty<OwnersCharge>(), Issued));
        }
    }
}
