using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using SimpleAccountingAppNew.Services.OfficeOperations;
using SimpleAccountingAppNew.Services.Plan4.Activities;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Procurement;
using SimpleAccountingAppNew.Services.Plan4.Reconciliation;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 70/71/72: مطابقة ضرائب تشغيلية مع GL،
    /// فرصة CRM حتى عقد بلا إعادة إدخال مع أنشطة، وسلسلة
    /// مشتريات طلب/أمر/استلام/فاتورة/دفع مع دفتر مخزون
    /// وتسوية بنك محفوظة. كل النسب هنا مدخلات اختبار
    /// اعتباطية صريحة في الكتالوج/الأسطر، ليست نسبًا قانونية.
    /// </summary>
    public class Plan4Tasks70_72Tests
    {
        private static DateOnly D(int month, int day) =>
            new(2027, month, day);

        // ================= 70: ضرائب × GL =================

        private static TaxPeriodReport TaxReport()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("VAT-T", "قيمة مضافة اختبارية",
                    Plan4TaxKind.Vat, 10m, D(1, 1),
                    SourceReference: "إدخال اختبار"),
                new DatedTaxCode("WHT-T", "خصم منبع اختباري",
                    Plan4TaxKind.Withholding, 5m, D(1, 1),
                    SourceReference: "إدخال اختبار")
            });
            var report = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new[]
                {
                    new TaxPeriodEntry("T1", D(1, 5),
                        TaxEntryDirection.VatOutput, "VAT-T", 10_000m),
                    new TaxPeriodEntry("T2", D(1, 6),
                        TaxEntryDirection.VatInput, "VAT-T", 4_000m),
                    new TaxPeriodEntry("T3", D(1, 7),
                        TaxEntryDirection.VatInput, "VAT-T", 1_000m,
                        InputVatRecoverable: false),
                    new TaxPeriodEntry("T4", D(1, 8),
                        TaxEntryDirection.Withholding, "WHT-T", 2_000m)
                },
                D(1, 1), D(1, 31));
            Assert.True(report.IsValid,
                string.Join(";", report.Errors));
            return report;
        }

        private static GlChartOfAccounts Chart()
        {
            Assert.True(GlChartOfAccounts.TryCreate(new[]
            {
                new GlAccount("1001", "نقدية", GlAccountType.Asset),
                new GlAccount("1105", "قيمة مضافة مدخلات",
                    GlAccountType.Asset),
                new GlAccount("2101", "قيمة مضافة مخرجات",
                    GlAccountType.Liability),
                new GlAccount("2102", "خصم منبع مستحق",
                    GlAccountType.Liability),
                new GlAccount("4001", "إيرادات", GlAccountType.Revenue),
                new GlAccount("5001", "مصروفات", GlAccountType.Expense),
                new GlAccount("5109", "ضريبة غير قابلة للخصم",
                    GlAccountType.Expense)
            }, out var chart, out var errors),
                string.Join(";", errors));
            return chart!;
        }

        private static GlJournalEntry Post(
            GlLedger ledger, string id, DateOnly date,
            params GlJournalLine[] lines)
        {
            Assert.True(ledger.TryPost(
                GlJournalEntry.CreateManual(id, date, "قيد اختبار",
                    lines),
                out var posted, out var errors),
                string.Join(";", errors));
            return posted!;
        }

        private static List<GlJournalEntry> GlEntries(
            bool includeWithholding = true)
        {
            var ledger = new GlLedger(Chart());
            var entries = new List<GlJournalEntry>
            {
                Post(ledger, "JE1", D(1, 5),
                    GlJournalLine.DebitLine("1001", 11_000m),
                    GlJournalLine.CreditLine("4001", 10_000m),
                    GlJournalLine.CreditLine("2101", 1_000m)),
                Post(ledger, "JE2", D(1, 6),
                    GlJournalLine.DebitLine("5001", 4_000m),
                    GlJournalLine.DebitLine("1105", 400m),
                    GlJournalLine.CreditLine("1001", 4_400m)),
                Post(ledger, "JE3", D(1, 7),
                    GlJournalLine.DebitLine("5001", 1_000m),
                    GlJournalLine.DebitLine("5109", 100m),
                    GlJournalLine.CreditLine("1001", 1_100m)),
                // سداد مستحق فترة سابقة: ليس استحقاق الفترة.
                Post(ledger, "JE-SETTLE", D(1, 20),
                    GlJournalLine.DebitLine("2101", 300m),
                    GlJournalLine.CreditLine("1001", 300m))
            };
            if (includeWithholding)
                entries.Add(Post(ledger, "JE4", D(1, 8),
                    GlJournalLine.DebitLine("5001", 2_000m),
                    GlJournalLine.CreditLine("1001", 1_900m),
                    GlJournalLine.CreditLine("2102", 100m)));
            return entries;
        }

        private static TaxGlAccountMapping Mapping() => new(
            VatOutputAccountCode: "2101",
            VatInputRecoverableAccountCode: "1105",
            VatInputNonRecoverableAccountCode: "5109",
            WithholdingAccountCode: "2102");

        [Fact]
        public void Tax70_ReportMatchesGlBuckets_SettlementExcluded()
        {
            var result = TaxGlReconciliation.Reconcile(
                TaxReport(), GlEntries(), Mapping(),
                settlementEntryIds: new[] { "JE-SETTLE" },
                chart: Chart());

            Assert.Empty(result.Blockers);
            Assert.True(result.IsAmountMatched);
            Assert.True(result.IsFullyReconciled);
            Assert.Equal(600m, result.NetVatReport);
            Assert.Equal(600m, result.NetVatGlMovement);
            Assert.Equal(0m, result.NetVatVariance);
            var output = result.Buckets.Single(
                b => b.Bucket == TaxGlBucket.VatOutput);
            Assert.Equal(1_000m, output.GlMovement);
            Assert.Equal(-300m, output.SettlementMovement);
            Assert.Equal(new[] { "JE1" }, output.ContributingEntryIds);
            Assert.All(result.Buckets,
                b => Assert.Equal(0m, b.Variance));
        }

        [Fact]
        public void Tax70_MissingGlMovement_ShowsBucketVariance()
        {
            var result = TaxGlReconciliation.Reconcile(
                TaxReport(), GlEntries(includeWithholding: false),
                Mapping(), new[] { "JE-SETTLE" }, Chart());

            Assert.False(result.IsAmountMatched);
            var withholding = result.Buckets.Single(
                b => b.Bucket == TaxGlBucket.Withholding);
            Assert.Equal(100m, withholding.ReportAmount);
            Assert.Equal(0m, withholding.GlMovement);
            Assert.Equal(-100m, withholding.Variance);
        }

        [Fact]
        public void Tax70_DraftTouchingMappedAccount_BlocksFullMatch()
        {
            var entries = GlEntries();
            entries.Add(GlJournalEntry.CreateManual(
                "JE-DRAFT", D(1, 25), "مسودة ضريبة",
                new[]
                {
                    GlJournalLine.DebitLine("1001", 50m),
                    GlJournalLine.CreditLine("2101", 50m)
                }));

            var result = TaxGlReconciliation.Reconcile(
                TaxReport(), entries, Mapping(),
                new[] { "JE-SETTLE" }, Chart());

            // المبالغ المرحّلة متساوية، لكن المسودة المعلّقة
            // تمنع ادّعاء مطابقة كاملة.
            Assert.True(result.IsAmountMatched);
            Assert.False(result.IsFullyReconciled);
            Assert.Equal(new[] { "JE-DRAFT" },
                result.PendingDraftEntryIds);
        }

        [Fact]
        public void Tax70_UnmappedOrSharedAccount_IsBlockerNotGuess()
        {
            var unmapped = TaxGlReconciliation.Reconcile(
                TaxReport(), GlEntries(),
                new TaxGlAccountMapping(
                    VatOutputAccountCode: "2101"),
                new[] { "JE-SETTLE" }, Chart());
            Assert.False(unmapped.IsAmountMatched);
            Assert.Contains(unmapped.Blockers,
                b => b.Contains("بلا حساب GL"));

            var shared = TaxGlReconciliation.Reconcile(
                TaxReport(), GlEntries(),
                Mapping() with
                {
                    VatInputRecoverableAccountCode = "2101"
                },
                new[] { "JE-SETTLE" }, Chart());
            Assert.Contains(shared.Blockers,
                b => b.Contains("أكثر من دلو"));
        }

        // ================= 71: CRM حتى عقد =================

        private static CrmOpportunity Opportunity(
            CrmStage stage = CrmStage.Negotiation) => new(
                "OPP-1", "عميل اختباري", "ترخيص اختباري", stage,
                EstimatedValue: 50_000m, Currency: "EGP",
                NextFollowUpDate: D(1, 10),
                LastActivityDate: D(1, 2));

        private static CrmOffer AcceptedOffer(
            CrmOfferStatus status = CrmOfferStatus.Accepted) => new(
                "OFF-1", "Q-1", null, status,
                new[]
                {
                    new CrmOfferLine("بند أول", 2m, "خدمة", 10_000m),
                    new CrmOfferLine("بند ثانٍ", 1m, "خدمة", 5_000m)
                },
                OpportunityId: null, Currency: null,
                DiscountPercent: 0m, TaxPercent: 0m,
                Terms: "شروط اختبارية");

        [Fact]
        public void Crm71_AcceptedOfferToContract_NoReentry_Activities()
        {
            var followUp = new CrmFollowUp(
                "FU-1", "OPP-1", "متابعة مفتوحة", D(1, 12));
            var result = CrmContractConversionFlow.ConvertToContract(
                Opportunity(), AcceptedOffer(), "CON-1", D(2, 1),
                actor: "مسؤول اختباري",
                occurredAtUtc: new DateTime(
                    2027, 1, 15, 10, 0, 0, DateTimeKind.Utc),
                followUps: new[] { followUp });

            Assert.True(result.IsComplete,
                string.Join(";", result.Reasons.Concat(
                    result.MissingFields)));
            Assert.False(result.AlreadyConverted);
            // العميل والعملة استُكملا من الفرصة، والبنود منسوخة.
            Assert.Equal("عميل اختباري", result.Draft!.ClientName);
            Assert.Equal("EGP", result.Draft.Currency);
            Assert.Equal("OPP-1", result.Draft.OpportunityId);
            Assert.Equal(25_000m, result.Draft.TotalAmount);
            Assert.Equal(2, result.Draft.Lines.Count);
            Assert.Equal(CrmStage.Won, result.Opportunity.Stage);
            Assert.Null(result.Opportunity.NextFollowUpDate);
            Assert.Equal(CrmOfferStatus.Converted, result.Offer.Status);
            // أنشطة الفرصة والعرض والعقد بمعرّفات حتمية.
            Assert.Equal(3, result.Activities.Count);
            Assert.Equal(
                new[]
                {
                    "crm:OPP-1:won:OFF-1",
                    "crm:OFF-1:converted:CON-1",
                    "crm:contract:CON-1:created-from:OFF-1"
                },
                result.Activities.Select(a => a.Id).ToArray());
            Assert.All(result.Activities,
                a => Assert.Equal("OFF-1", a.CorrelationId));
            // المتابعة المفتوحة لا تُغلق صامتًا.
            Assert.Equal(new[] { followUp },
                result.OpenFollowUpsToReview);
            Assert.False(result.OpenFollowUpsToReview[0].IsCompleted);
        }

        [Fact]
        public void Crm71_IncompleteContract_LeavesRecordsUnchanged()
        {
            var opportunity = Opportunity();
            var offer = AcceptedOffer();
            var result = CrmContractConversionFlow.ConvertToContract(
                opportunity, offer, contractNumber: null,
                startDate: null, actor: "مسؤول",
                occurredAtUtc: DateTime.UtcNow);

            Assert.False(result.IsComplete);
            Assert.NotNull(result.Draft);
            Assert.Contains("رقم العقد", result.MissingFields);
            Assert.Equal(opportunity, result.Opportunity);
            Assert.Equal(offer, result.Offer);
            Assert.Empty(result.Activities);
        }

        [Fact]
        public void Crm71_AlreadyConverted_NoSecondContractOrActivities()
        {
            var converted = AcceptedOffer(CrmOfferStatus.Converted);
            var known = CrmContractConversionFlow.ConvertToContract(
                Opportunity(CrmStage.Won), converted, "CON-1",
                D(2, 1), "مسؤول", DateTime.UtcNow,
                alreadyConvertedContractRef: "CON-1");
            Assert.True(known.IsComplete);
            Assert.True(known.AlreadyConverted);
            Assert.Empty(known.Activities);

            var unknown = CrmContractConversionFlow.ConvertToContract(
                Opportunity(CrmStage.Won), converted, "CON-2",
                D(2, 1), "مسؤول", DateTime.UtcNow);
            Assert.False(unknown.IsComplete);
            Assert.NotEmpty(unknown.Reasons);

            var lost = CrmContractConversionFlow.ConvertToContract(
                Opportunity(CrmStage.Lost), AcceptedOffer(), "CON-3",
                D(2, 1), "مسؤول", DateTime.UtcNow);
            Assert.False(lost.IsComplete);
            Assert.Contains(lost.Reasons, r => r.Contains("خسارة"));
        }

        [Fact]
        public void Crm71_StageChangeProducesActivity_ClosedGuarded()
        {
            var at = new DateTime(
                2027, 1, 3, 9, 0, 0, DateTimeKind.Utc);
            var moved = CrmContractConversionFlow.ChangeStage(
                Opportunity(CrmStage.Proposal), CrmStage.Negotiation,
                reopen: false, actor: "مسؤول", occurredAtUtc: at,
                reason: "اجتماع اختباري");
            Assert.True(moved.Success);
            Assert.Equal(CrmStage.Negotiation, moved.Opportunity.Stage);
            Assert.NotNull(moved.Activity);
            Assert.Equal(RecordActivityKind.StatusChanged,
                moved.Activity!.Kind);
            Assert.Equal("CrmOpportunity:OPP-1",
                moved.Activity.Record.ToString());

            var blocked = CrmContractConversionFlow.ChangeStage(
                Opportunity(CrmStage.Won), CrmStage.Proposal,
                reopen: false, actor: "مسؤول", occurredAtUtc: at);
            Assert.False(blocked.Success);
            Assert.Null(blocked.Activity);
        }

        // ================= 72: مشتريات ومخزون وبنك =================

        private static ProcurementChain ChainThroughOrder()
        {
            var chain = new ProcurementChain();
            var requisition = new PurchaseRequisition(
                "PR-1", "طالب اختباري", D(1, 2),
                new[]
                {
                    // نسب اختبارية مدخلة على السطر.
                    new ProcurementLine("A", 10m, 100m,
                        DiscountPercent: 10m, TaxPercent: 10m),
                    new ProcurementLine("B", 5m, 20m)
                });
            Assert.True(chain.AddRequisition(requisition).IsValid);
            // التحويل قبل الاعتماد ممنوع.
            Assert.False(chain.ConvertRequisitionToOrder(
                "PR-1", "PO-1", "SUP-1", D(1, 3)).Item1.IsValid);
            Assert.True(chain.TransitionRequisition(
                "PR-1", PurchaseRequisitionStatus.Approved)
                .Item1.IsValid);
            var (converted, order) = chain.ConvertRequisitionToOrder(
                "PR-1", "PO-1", "SUP-1", D(1, 3));
            Assert.True(converted.IsValid,
                string.Join(";", converted.Errors));
            // الأسطر منسوخة من الطلب بلا إعادة إدخال.
            Assert.Equal(requisition.Lines, order!.Lines);
            Assert.Equal("PR-1", order.RequisitionId);
            Assert.True(chain.TransitionOrder(
                "PO-1", PurchaseOrderStatus.Approved).Item1.IsValid);
            return chain;
        }

        [Fact]
        public void Proc72_FullChain_RequestOrderReceiptInvoicePayment()
        {
            var chain = ChainThroughOrder();

            var (received, movements) = chain.Receive(
                new GoodsReceipt("GR-1", "PO-1", D(1, 5),
                    new[]
                    {
                        new GoodsReceiptLine("A", 7m, 6m),
                        new GoodsReceiptLine("B", 5m, 5m)
                    }),
                "WH-1", InventoryCostBasis.NetExcludingTax);
            Assert.True(received.IsValid,
                string.Join(";", received.Errors));
            Assert.Equal(2, movements.Count);
            // A: صافي السطر 900 على 10 = 90 للوحدة × 6 مقبولة.
            Assert.Equal(new StockPosition(6m, 540m),
                chain.Position("WH-1", "A"));
            Assert.Equal(new StockPosition(5m, 100m),
                chain.Position("WH-1", "B"));
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived,
                chain.Orders.Single().Status);
            // إعادة الاستلام نفسه مرفوضة.
            Assert.False(chain.Receive(
                new GoodsReceipt("GR-1", "PO-1", D(1, 5),
                    new[] { new GoodsReceiptLine("A", 1m, 1m) }),
                "WH-1", InventoryCostBasis.NetExcludingTax)
                .Item1.IsValid);

            var (invoiced, invoice) = chain.RegisterInvoice(
                "INV-1", "PO-1", D(1, 6),
                new[]
                {
                    new SupplierInvoiceLine("A", 6m, 100m,
                        TaxPercent: 10m)
                },
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.True(invoiced.IsValid,
                string.Join(";", invoiced.Errors));
            Assert.Equal(SupplierInvoiceStatus.MatchedUnpaid,
                invoice!.Status);
            Assert.Equal("SUP-1", invoice.SupplierCode);
            Assert.Equal(660m, invoice.PayableAmount);
            Assert.Equal(660m, chain.Outstanding("INV-1"));

            var (paid1, _, ledger1) = chain.PayInvoice(
                "PAY-1", "INV-1", D(1, 7), 260m, "تحويل بنكي",
                reference: "REF-1", bankScopeId: "BANK-1");
            Assert.True(paid1.IsValid, string.Join(";", paid1.Errors));
            Assert.Equal(-260m, ledger1!.SignedAmount);
            Assert.Equal(SupplierInvoiceStatus.PartiallyPaid,
                chain.Invoices.Single().Status);
            // تجاوز المتبقي وتكرار الدفعة ممنوعان.
            Assert.False(chain.PayInvoice(
                "PAY-X", "INV-1", D(1, 8), 401m, "تحويل").Item1
                .IsValid);
            Assert.False(chain.PayInvoice(
                "PAY-1", "INV-1", D(1, 8), 1m, "تحويل").Item1
                .IsValid);
            var (paid2, _, ledger2) = chain.PayInvoice(
                "PAY-2", "INV-1", D(1, 8), 400m, "تحويل بنكي",
                reference: "REF-2", bankScopeId: "BANK-1");
            Assert.True(paid2.IsValid);
            Assert.Equal(0m, chain.Outstanding("INV-1"));
            Assert.Equal(SupplierInvoiceStatus.Paid,
                chain.Invoices.Single(i => i.Id == "INV-1").Status);

            // استلام الباقي ثم فاتورة تتجاوز المقبول تُحجب ولا تُدفع.
            Assert.True(chain.Receive(
                new GoodsReceipt("GR-2", "PO-1", D(1, 9),
                    new[] { new GoodsReceiptLine("A", 4m, 4m) }),
                "WH-1", InventoryCostBasis.NetExcludingTax)
                .Item1.IsValid);
            Assert.Equal(PurchaseOrderStatus.FullyReceived,
                chain.Orders.Single().Status);
            Assert.Equal(new StockPosition(10m, 900m),
                chain.Position("WH-1", "A"));

            var (_, blocked) = chain.RegisterInvoice(
                "INV-2", "PO-1", D(1, 10),
                new[]
                {
                    new SupplierInvoiceLine("A", 5m, 100m,
                        TaxPercent: 10m)
                },
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.Equal(SupplierInvoiceStatus.Blocked,
                blocked!.Status);
            Assert.Equal(0m, blocked.PayableAmount);
            Assert.NotEmpty(blocked.MatchIssues);
            Assert.False(chain.PayInvoice(
                "PAY-3", "INV-2", D(1, 11), 1m, "تحويل").Item1
                .IsValid);

            // صرف من دفتر المخزون بمتوسط التكلفة.
            var (issued, issue) = chain.IssueStock(
                "ISS-1", D(1, 11), "WH-1", "A", 3m, "مشروع اختباري");
            Assert.True(issued.IsValid,
                string.Join(";", issued.Errors));
            Assert.Equal(270m, issue!.MovementValue);
            Assert.Equal(new StockPosition(7m, 630m),
                chain.Position("WH-1", "A"));

            // تسوية بنك محفوظة من دفعتي السلسلة نفسها.
            var request = new ScopeReconciliationRequest(
                new ReconciliationScope(
                    ReconciliationScopeKind.Bank, "BANK-1"),
                D(1, 1), D(1, 31),
                LedgerEntries: new[] { ledger1, ledger2! },
                ExternalEntries: new[]
                {
                    new ReconciliationEntry("EXT-1", D(1, 7),
                        -260m, "REF-1", "كشف بنك"),
                    new ReconciliationEntry("EXT-2", D(1, 8),
                        -400m, "REF-2", "كشف بنك")
                },
                ExternalEvidencePresent: true,
                OpeningBalance: 10_000m,
                DeclaredClosingBalance: 9_340m);
            var snapshot = ProcurementChain.CaptureBankReconciliation(
                "BREC-1", "محاسب اختباري",
                new DateTime(2027, 2, 1, 8, 0, 0,
                    DateTimeKind.Utc),
                request, new ReconciliationOptions());
            Assert.True(snapshot.IsReconciled);
            Assert.Empty(ProcurementChain.VerifyBankReconciliation(
                snapshot));
            Assert.True(chain.SaveBankReconciliation(snapshot)
                .IsValid);
            Assert.False(chain.SaveBankReconciliation(snapshot)
                .IsValid);

            // الحفظ والتحميل يعيدان الحالة والتحقق كاملًا.
            string json = chain.SerializeState();
            Assert.True(ProcurementChain.TryDeserializeState(
                json, out var restored, out var errors),
                string.Join(";", errors));
            Assert.Equal(new StockPosition(7m, 630m),
                restored!.Position("WH-1", "A"));
            Assert.Equal(0m, restored.Outstanding("INV-1"));
            Assert.Single(restored.BankReconciliations);
            // استلامان (3 حركات وارد) وصرف واحد.
            Assert.Equal(4, restored.InventoryLedger.Count);
        }

        [Fact]
        public void Proc72_TamperedSavedStateOrSnapshot_IsRejected()
        {
            var chain = ChainThroughOrder();
            Assert.True(chain.Receive(
                new GoodsReceipt("GR-1", "PO-1", D(1, 5),
                    new[] { new GoodsReceiptLine("B", 5m, 5m) }),
                "WH-1", InventoryCostBasis.NetExcludingTax)
                .Item1.IsValid);

            // رصيد مخزون محفوظ لا يساوي إعادة تشغيل دفتره.
            var state = chain.ExportState();
            var tamperedLedger = state.InventoryLedger
                .Select(e => e with { BalanceValue = 999m }).ToList();
            Assert.Throws<InvalidOperationException>(() =>
                new ProcurementChain(state with
                {
                    InventoryLedger = tamperedLedger
                }));

            var request = new ScopeReconciliationRequest(
                new ReconciliationScope(
                    ReconciliationScopeKind.Bank, "BANK-1"),
                D(1, 1), D(1, 31),
                Array.Empty<ReconciliationEntry>(),
                Array.Empty<ReconciliationEntry>(),
                ExternalEvidencePresent: true,
                OpeningBalance: 100m,
                DeclaredClosingBalance: 100m,
                EmptyPeriodConfirmed: true);
            var snapshot = ProcurementChain.CaptureBankReconciliation(
                "BREC-9", "محاسب", DateTime.UtcNow,
                request, new ReconciliationOptions());
            Assert.Empty(ProcurementChain.VerifyBankReconciliation(
                snapshot));
            var tampered = snapshot with { Difference = 5m };
            Assert.NotEmpty(ProcurementChain.VerifyBankReconciliation(
                tampered));
            Assert.False(chain.SaveBankReconciliation(tampered)
                .IsValid);
        }
    }
}
