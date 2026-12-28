using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// المخزن والشركاء واعتماد الحركات — أساس نقي فقط: مخزن بمتوسط مرجح،
    /// اعتماد حركات صانع/مراجع، شركاء بترجيح زمني، وعاء استثماري
    /// بوحدات، ضريبة بلقطة على الحركة. بيانات اصطناعية، بلا قاعدة
    /// ولا ملف حي، ولا يمس أي رقم قائم.
    /// </summary>
    public class InventoryAndPartnersTests
    {
        // ---------- نقود مشتركة ----------

        [Fact]
        public void Allocate_SumsExactlyToTotal_WithRemainderPennies()
        {
            var shares = SharedMoney.AllocateByWeights(
                100m, new decimal[] { 1m, 1m, 1m });
            Assert.Equal(100m, shares.Sum());
            Assert.Equal(new decimal[] { 33.34m, 33.33m, 33.33m }, shares);
        }

        [Fact]
        public void Allocate_NegativeTotal_KeepsSignAndSum()
        {
            var shares = SharedMoney.AllocateByWeights(
                -10m, new decimal[] { 2m, 1m });
            Assert.Equal(-10m, shares.Sum());
            Assert.All(shares, s => Assert.True(s <= 0m));
        }

        // ---------- مخزن ----------

        [Fact]
        public void Warehouse_WeightedAverage_ReceiptThenIssue()
        {
            var pos = StockPosition.Empty;
            pos = WarehouseLogic.Apply(pos, new StockMovementInput(
                StockMovementKind.Receipt, 10m, 100m)).Position;
            pos = WarehouseLogic.Apply(pos, new StockMovementInput(
                StockMovementKind.Receipt, 10m, 120m)).Position;
            Assert.Equal(20m, pos.Quantity);
            Assert.Equal(110m, pos.AverageCost);

            var issue = WarehouseLogic.Apply(pos, new StockMovementInput(
                StockMovementKind.Issue, 5m));
            Assert.True(issue.IsValid);
            Assert.Equal(550m, issue.MovementValue);
            Assert.Equal(15m, issue.Position.Quantity);
            Assert.Equal(1650m, issue.Position.Value);
        }

        [Fact]
        public void Warehouse_IssueAll_ZeroesValueExactly()
        {
            var pos = new StockPosition(3m, 100m); // متوسط كسري
            var issue = WarehouseLogic.Apply(pos, new StockMovementInput(
                StockMovementKind.Issue, 3m));
            Assert.Equal(100m, issue.MovementValue);
            Assert.Equal(0m, issue.Position.Value);
            Assert.Equal(0m, issue.Position.Quantity);
        }

        [Fact]
        public void Warehouse_NegativeStock_BlockedByDefault()
        {
            var pos = new StockPosition(2m, 200m);
            var issue = WarehouseLogic.Apply(pos, new StockMovementInput(
                StockMovementKind.Issue, 5m));
            Assert.False(issue.IsValid);
            Assert.Equal(pos, issue.Position);

            var allowed = WarehouseLogic.Apply(
                pos, new StockMovementInput(StockMovementKind.Issue, 5m),
                allowNegativeStock: true);
            Assert.True(allowed.IsValid);
            Assert.Equal(-3m, allowed.Position.Quantity);
        }

        [Fact]
        public void Warehouse_ReceiptWithoutUnitCost_Rejected()
        {
            var result = WarehouseLogic.Apply(
                StockPosition.Empty,
                new StockMovementInput(StockMovementKind.Receipt, 1m));
            Assert.False(result.IsValid);
        }

        [Fact]
        public void Warehouse_Transfer_PreservesTotalValue()
        {
            var source = new StockPosition(10m, 1000m);
            var dest = new StockPosition(4m, 600m);
            var (src, dst) = WarehouseLogic.Transfer(source, dest, 3m);
            Assert.True(src.IsValid);
            Assert.Equal(300m, src.MovementValue);
            Assert.Equal(300m, dst.MovementValue);
            Assert.Equal(
                1600m,
                WarehouseLogic.TotalValue(new[] { src.Position, dst.Position }));
        }

        [Fact]
        public void Warehouse_StocktakeVariance_AndReorder()
        {
            var pos = new StockPosition(10m, 1000m);
            var (qtyVar, valVar) = WarehouseLogic.StocktakeVariance(pos, 8m);
            Assert.Equal(-2m, qtyVar);
            Assert.Equal(-200m, valVar);
            Assert.Equal(ReorderState.Low, WarehouseLogic.ReorderStatus(5m, 5m));
            Assert.Equal(ReorderState.Out, WarehouseLogic.ReorderStatus(0m, 5m));
            Assert.Equal(ReorderState.Ok, WarehouseLogic.ReorderStatus(6m, 5m));
        }

        // ---------- اعتماد حركات ----------

        private static ApprovalRequest Pending(
            string creator = "accountant1", decimal amount = 5000m) =>
            new(creator, amount, ApprovalState.Pending);

        [Fact]
        public void Approval_CreatorCannotApproveOwn_EvenAsAdmin()
        {
            var result = MovementApprovalLogic.CanApprove(
                Pending(creator: "boss"), "boss", UserRole.Admin);
            Assert.False(result.IsValid);
        }

        [Fact]
        public void Approval_ManagerApprovesOthers_AccountantCannot()
        {
            Assert.True(MovementApprovalLogic.CanApprove(
                Pending(), "manager1", UserRole.Manager).IsValid);
            Assert.False(MovementApprovalLogic.CanApprove(
                Pending(), "accountant2", UserRole.Accountant).IsValid);
            Assert.False(MovementApprovalLogic.CanApprove(
                Pending(), "viewer1", UserRole.Viewer).IsValid);
        }

        [Fact]
        public void Approval_AboveThreshold_AdminOnly_ByAbsoluteAmount()
        {
            var big = Pending(amount: -50000m);
            Assert.False(MovementApprovalLogic.CanApprove(
                big, "manager1", UserRole.Manager,
                adminOnlyAboveAmount: 10000m).IsValid);
            Assert.True(MovementApprovalLogic.CanApprove(
                big, "boss", UserRole.Admin,
                adminOnlyAboveAmount: 10000m).IsValid);
        }

        [Fact]
        public void Approval_RejectAndReverse_RequireReason()
        {
            Assert.False(MovementApprovalLogic.CanReject(
                Pending(), "manager1", UserRole.Manager, " ").IsValid);
            Assert.True(MovementApprovalLogic.CanReject(
                Pending(), "manager1", UserRole.Manager, "مستند ناقص").IsValid);

            var approved = new ApprovalRequest(
                "accountant1", 100m, ApprovalState.Approved);
            Assert.False(MovementApprovalLogic.CanReverse(
                approved, "boss", UserRole.Admin, null).IsValid);
            Assert.True(MovementApprovalLogic.CanReverse(
                approved, "boss", UserRole.Admin, "قيد مكرر").IsValid);
        }

        [Fact]
        public void Approval_StateMachine_AndBalanceEffect()
        {
            Assert.Equal(ApprovalState.Pending,
                MovementApprovalLogic.NextState(ApprovalState.Draft, "submit"));
            Assert.Equal(ApprovalState.Approved,
                MovementApprovalLogic.NextState(ApprovalState.Pending, "approve"));
            Assert.Null(
                MovementApprovalLogic.NextState(ApprovalState.Approved, "approve"));
            Assert.True(MovementApprovalLogic.AffectsBalances(ApprovalState.Approved));
            Assert.False(MovementApprovalLogic.AffectsBalances(ApprovalState.Pending));
            Assert.True(MovementApprovalLogic.IsEditable(ApprovalState.Rejected));
            Assert.False(MovementApprovalLogic.IsEditable(ApprovalState.Approved));
        }

        [Fact]
        public void Approval_Submit_ZeroAmountRejected()
        {
            var draft = new ApprovalRequest("a", 0m, ApprovalState.Draft);
            Assert.False(MovementApprovalLogic.CanSubmit(draft).IsValid);
        }

        // ---------- شركاء ----------

        [Fact]
        public void Partners_TimeWeighted_MidPeriodEntryCountsLess()
        {
            var from = new DateTime(2026, 1, 1);
            var to = new DateTime(2026, 1, 31); // 31 يومًا
            var slices = new[]
            {
                new PartnerShareSlice(1, 50m, from, null),
                // دخل في منتصف الفترة: من 16 يناير = 16 يومًا
                new PartnerShareSlice(2, 50m, new DateTime(2026, 1, 16), null)
            };
            var weights = PartnerShareLogic.TimeWeightedShares(slices, from, to);
            Assert.Equal(50m * 31m, weights.Single(w => w.PartnerId == 1).ShareDays);
            Assert.Equal(50m * 16m, weights.Single(w => w.PartnerId == 2).ShareDays);

            var allocation = PartnerShareLogic.Allocate(4700m, weights);
            Assert.Equal(4700m, allocation.Sum(a => a.Amount));
            Assert.True(
                allocation.Single(a => a.PartnerId == 1).Amount
                > allocation.Single(a => a.PartnerId == 2).Amount);
        }

        [Fact]
        public void Partners_ShareChangeInsidePeriod_ClippedToWindow()
        {
            var from = new DateTime(2026, 3, 1);
            var to = new DateTime(2026, 3, 10); // 10 أيام
            var slices = new[]
            {
                new PartnerShareSlice(1, 10m,
                    new DateTime(2026, 1, 1), new DateTime(2026, 3, 6)),
                new PartnerShareSlice(1, 20m, new DateTime(2026, 3, 6), null)
            };
            var weights = PartnerShareLogic.TimeWeightedShares(slices, from, to);
            // 5 أيام × 10 + 5 أيام × 20
            Assert.Equal(150m, weights.Single().ShareDays);
        }

        [Fact]
        public void Partners_Withdrawal_BeyondBalanceBlockedUnlessAllowed()
        {
            var blocked = PartnerShareLogic.CheckWithdrawal(1000m, 1500m);
            Assert.False(blocked.Validation.IsValid);

            var allowed = PartnerShareLogic.CheckWithdrawal(
                1000m, 1500m, allowOverdraw: true);
            Assert.True(allowed.Validation.IsValid);
            Assert.Equal(-500m, allowed.BalanceAfter);
            Assert.NotNull(allowed.Warning);
        }

        [Fact]
        public void Partners_WorkCompensation_ProratedByActualMonthDays()
        {
            Assert.Equal(1500m,
                PartnerShareLogic.ProratedWorkCompensation(3100m, 15, 31));
            Assert.Equal(3100m,
                PartnerShareLogic.ProratedWorkCompensation(3100m, 31, 31));
        }

        // ---------- وعاء استثماري ----------

        [Fact]
        public void Pool_FirstSubscription_NeedsExplicitInitialPrice()
        {
            var empty = new PoolState(0m, 0m);
            Assert.False(InvestmentPoolLogic.Subscribe(empty, 10000m).IsValid);

            var first = InvestmentPoolLogic.Subscribe(
                empty, 10000m, initialUnitPrice: 100m);
            Assert.True(first.IsValid);
            Assert.Equal(100m, first.UnitsMoved);
            Assert.Equal(100m, first.State.UnitPrice);
        }

        [Fact]
        public void Pool_LateEntrant_BuysAtCurrentPrice_NotOldProfit()
        {
            var state = new PoolState(100m, 10000m);
            var (revalued, change) = InvestmentPoolLogic.Revalue(state, 12000m);
            Assert.Equal(20m, change);
            Assert.Equal(120m, revalued.UnitPrice);

            var late = InvestmentPoolLogic.Subscribe(revalued, 12000m);
            Assert.Equal(100m, late.UnitsMoved); // لا وحدات مجانية من ربح سابق
            Assert.Equal(120m, late.State.UnitPrice);
        }

        [Fact]
        public void Pool_Redeem_CannotExceedHolding_AndLastUnitTakesAll()
        {
            var state = new PoolState(10m, 1234.56m);
            Assert.False(InvestmentPoolLogic.Redeem(state, 5m, 4m).IsValid);

            var all = InvestmentPoolLogic.Redeem(state, 10m, 10m);
            Assert.True(all.IsValid);
            Assert.Equal(1234.56m, all.CashMoved);
            Assert.Equal(0m, all.State.TotalValue);
        }

        [Fact]
        public void Pool_AllocateProfit_SumsExactly()
        {
            var holdings = new[]
            {
                new PoolHolding(1, 1m, 100m),
                new PoolHolding(2, 1m, 100m),
                new PoolHolding(3, 1m, 100m)
            };
            var allocation = InvestmentPoolLogic.AllocateProfit(100m, holdings);
            Assert.Equal(100m, allocation.Sum(a => a.Amount));
        }

        [Fact]
        public void Pool_HoldingValuation_ReturnPercent()
        {
            var state = new PoolState(200m, 24000m); // وحدة بـ120
            var (value, ret) = InvestmentPoolLogic.HoldingValuation(
                state, new PoolHolding(1, 100m, 10000m));
            Assert.Equal(12000m, value);
            Assert.Equal(20m, ret);
        }

        // ---------- ضريبة بالحركة ----------

        [Fact]
        public void Tax_VatAdded_WithholdingDeducted_Reconciles()
        {
            var result = MovementTaxLogic.Compute(10000m, new[]
            {
                new TaxLineInput(MovementTaxKind.Vat, 14m,
                    TaxLineDirection.AddedToPayable),
                new TaxLineInput(MovementTaxKind.Withholding, 1m,
                    TaxLineDirection.DeductedFromPayable)
            });
            Assert.True(result.IsValid);
            Assert.Equal(1400m, result.AddedTotal);
            Assert.Equal(100m, result.DeductedTotal);
            Assert.Equal(11400m, result.GrossAmount);
            Assert.Equal(11300m, result.NetPayable);
            Assert.Equal(result.BaseAmount,
                result.NetPayable + result.DeductedTotal - result.AddedTotal);
        }

        [Fact]
        public void Tax_ExtractFromInclusive_SumsExactly()
        {
            var (net, tax) = MovementTaxLogic.ExtractFromInclusive(11400m, 14m);
            Assert.Equal(10000m, net);
            Assert.Equal(1400m, tax);
            Assert.Equal(11400m, net + tax);

            var (net2, tax2) = MovementTaxLogic.ExtractFromInclusive(100m, 14m);
            Assert.Equal(100m, net2 + tax2);
        }

        [Fact]
        public void Tax_InvalidRate_Rejected_InformationalLineDoesNotMoveNet()
        {
            Assert.False(MovementTaxLogic.Compute(1000m, new[]
            {
                new TaxLineInput(MovementTaxKind.Vat, 140m,
                    TaxLineDirection.AddedToPayable)
            }).IsValid);

            var info = MovementTaxLogic.Compute(1000m, new[]
            {
                new TaxLineInput(MovementTaxKind.StampDuty, 0.5m,
                    TaxLineDirection.Informational)
            });
            Assert.True(info.IsValid);
            Assert.Equal(1000m, info.NetPayable);
            Assert.Equal(5m, info.Lines.Single().TaxAmount);
        }

        [Fact]
        public void Tax_PeriodSummary_GroupsByKindAndDirection()
        {
            var movements = new[]
            {
                MovementTaxLogic.Compute(10000m, new[]
                {
                    new TaxLineInput(MovementTaxKind.Vat, 14m,
                        TaxLineDirection.AddedToPayable)
                }),
                MovementTaxLogic.Compute(5000m, new[]
                {
                    new TaxLineInput(MovementTaxKind.Vat, 14m,
                        TaxLineDirection.AddedToPayable),
                    new TaxLineInput(MovementTaxKind.Withholding, 3m,
                        TaxLineDirection.DeductedFromPayable)
                })
            };
            var summary = MovementTaxLogic.PeriodSummary(movements);
            var vat = summary.Single(s => s.Kind == MovementTaxKind.Vat);
            Assert.Equal(2, vat.LineCount);
            Assert.Equal(15000m, vat.BaseTotal);
            Assert.Equal(2100m, vat.TaxTotal);
            Assert.Equal(150m,
                summary.Single(s => s.Kind == MovementTaxKind.Withholding).TaxTotal);
        }

        [Fact]
        public void Tax_LineOwnBase_OverridesMovementBase()
        {
            var result = MovementTaxLogic.Compute(10000m, new[]
            {
                new TaxLineInput(MovementTaxKind.Withholding, 1m,
                    TaxLineDirection.DeductedFromPayable, BaseAmount: 8000m)
            });
            Assert.Equal(80m, result.DeductedTotal);
        }
    }
}
