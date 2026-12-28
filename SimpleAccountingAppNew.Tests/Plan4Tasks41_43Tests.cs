// Plan4 — مهام 41/42/43: ربط التراخيص ماليًا بلا ازدواج،
// سلسلة رسم/RFI/أمر تغيير/BOQ/مستخلص، وحصر CAD حتى مسودة
// BOQ مربوطة بدفتر الأسعار. بيانات اصطناعية بالكامل، بلا
// قاعدة بيانات ولا حفظ ولا تعديل أرقام.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4Tasks41_43Tests
    {
        private static readonly DateTimeOffset T0 =
            new(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(2));

        // ---------- 41: تراخيص مربوطة ماليًا ----------

        private static LicenseCaseInstance LicenseCase()
        {
            var template = new LicenseCaseTemplate(
                "test-41", "قالب اختبار", 1, new[]
                {
                    new LicenseStepTemplate(
                        "submit", "تقديم", 1, true, 3,
                        linkedFees: new[]
                        {
                            new LicenseLinkedFeeTemplate(
                                "authority", "رسم جهة", 1000m,
                                LicenseFeeKind.Official,
                                blocksClosure: true, isWaivable: false),
                            new LicenseLinkedFeeTemplate(
                                "office", "أتعاب مكتب", 500m,
                                LicenseFeeKind.Office),
                        }),
                });
            return new LicenseCaseInstance(template, "CASE-41", T0);
        }

        private static Transaction Tx(
            int id, decimal amount, int? clientId = 7,
            int? contractId = 9) => new()
            {
                ID = id,
                Amount = amount,
                ClientId = clientId,
                ProfessionalLicenseContractId = contractId,
            };

        [Fact]
        public void Task41_SourceKeyIsDeterministicAndClassified()
        {
            Assert.Equal(
                "LICFEE:CASE-41:authority",
                LicenseFinancialLink.SourceKeyFor(" CASE-41 ", "Authority"));
            Assert.Equal(
                LicenseFeeMoneyClass.PassThroughTrust,
                LicenseFinancialLink.Classify(LicenseFeeKind.Official));
            Assert.Equal(
                LicenseFeeMoneyClass.PassThroughTrust,
                LicenseFinancialLink.Classify(LicenseFeeKind.ThirdParty));
            Assert.Equal(
                LicenseFeeMoneyClass.OfficeIncome,
                LicenseFinancialLink.Classify(LicenseFeeKind.Office));
        }

        [Fact]
        public void Task41_LinkOnce_IdempotentForSameFee_RejectedForAnother()
        {
            var instance = LicenseCase();
            var first = LicenseFinancialLink.TryLink(
                instance, "authority", Tx(1, 400m), null, 7, 9);
            Assert.True(first.Success);
            Assert.False(first.AlreadyLinked);

            var again = LicenseFinancialLink.TryLink(
                instance, "authority", Tx(1, 400m),
                new[] { first.Link! }, 7, 9);
            Assert.True(again.Success);
            Assert.True(again.AlreadyLinked);

            var doubled = LicenseFinancialLink.TryLink(
                instance, "office", Tx(1, 400m),
                new[] { first.Link! }, 7, 9);
            Assert.False(doubled.Success);
            Assert.Contains("لا تُحتسب لرسمين", doubled.MessageAr);
        }

        [Fact]
        public void Task41_LinkRejectsOverFeeAmountAndWrongClientOrContract()
        {
            var instance = LicenseCase();
            Assert.False(LicenseFinancialLink.TryLink(
                instance, "authority", Tx(2, 1000.01m), null).Success);
            Assert.False(LicenseFinancialLink.TryLink(
                instance, "authority", Tx(3, 10m, clientId: 8),
                null, expectedClientId: 7).Success);
            Assert.False(LicenseFinancialLink.TryLink(
                instance, "authority", Tx(4, 10m, contractId: null),
                null, expectedContractId: 9).Success);
            Assert.False(LicenseFinancialLink.TryLink(
                instance, "missing", Tx(5, 10m), null).Success);
        }

        [Fact]
        public void Task41_ReconcilePlansUnlinkedPaid_TrustIsNotIncome()
        {
            var instance = LicenseCase();
            Assert.True(instance.StartStep("submit", T0).Success);
            Assert.True(instance.RecordFeePayment(
                "authority", 400m, T0).Success);
            Assert.True(instance.RecordFeePayment(
                "office", 500m, T0).Success);
            var link = LicenseFinancialLink.TryLink(
                instance, "authority", Tx(1, 400m), null).Link!;

            var result = LicenseFinancialLink.Reconcile(
                instance, new[] { link });
            var authority = result.Fees.Single(
                f => f.FeeCode == "authority");
            Assert.True(authority.IsBalanced);
            Assert.Equal(600m, authority.Outstanding);
            var plan = Assert.Single(result.PostingPlan);
            Assert.Equal("office", plan.FeeCode);
            Assert.Equal(500m, plan.Amount);
            Assert.True(plan.IsOfficeIncome);
            Assert.False(result.IsBalanced); // أتعاب لم تُربط بعد
        }

        [Fact]
        public void Task41_ReconcileFlagsLinkedOverWorkflowPaidAndDuplicates()
        {
            var instance = LicenseCase();
            var link = LicenseFinancialLink.TryLink(
                instance, "authority", Tx(1, 400m), null).Link!;
            // لم يُسجل سداد في المعاملة بعد، والرابط مكرر:
            var result = LicenseFinancialLink.Reconcile(
                instance, new[] { link, link });
            Assert.Contains(result.Issues,
                i => i.Contains("أكبر من مسدد المعاملة"));
            Assert.Contains(result.Issues,
                i => i.Contains("ازدواج احتساب"));
            Assert.Empty(result.PostingPlan);
            // لا رقم تغيّر:
            Assert.Equal(0m, instance.FindFee("authority")!.PaidAmount);
        }

        // ---------- 42: رسم/RFI/أمر تغيير/مستخلص ----------

        private static ControlledRevisionSnapshot Drawing(
            ControlledRevisionStatus status =
                ControlledRevisionStatus.Approved,
            bool current = true) => new(
                Guid.NewGuid(), "S-101", "مسقط إنشائي",
                ControlledDocumentKind.Drawing, 2, "R2",
                status, current,
                new string('a', 64), 1024, "مهندس", T0);

        private static SiteControlItem Rfi(
            SiteItemStatus status = SiteItemStatus.Closed,
            string projectRef = "SITE-5") => new()
            {
                Id = Guid.NewGuid(),
                Code = "RFI-0001",
                Kind = SiteItemKind.Rfi,
                ProjectRef = projectRef,
                Title = "توضيح تسليح",
                RaisedBy = "موقع",
                Responsible = "مكتب",
                Verifier = "مهندس",
                DueDate = new DateOnly(2026, 12, 30),
                Status = status,
                CreatedAt = T0,
            };

        private static ChangeOrder Order(
            string state = ChangeOrderStates.Approved) => new()
            {
                Id = 3,
                Number = 2,
                ProjectId = 5,
                Title = "زيادة تسليح",
                State = state,
                DrawingReference = "S-101",
            };

        private static ChangeOrderLine OrderLine(
            int id = 11, string kind = ChangeOrderLogic.Addition,
            decimal qty = 120m, decimal price = 45.50m) => new()
            {
                Id = id,
                ChangeOrderId = 3,
                SortOrder = id,
                Description = "حديد إضافي",
                Unit = "كجم",
                Quantity = qty,
                UnitPrice = price,
                LineKind = kind,
            };

        [Fact]
        public void Task42_ApprovedOrderBuildsBoqDraftsWithSameNumbersAndTrace()
        {
            var result = SiteChainLink.BuildBoqDrafts(
                Order(), new[] { OrderLine() }, null, Drawing(), Rfi());
            var draft = Assert.Single(result.Drafts);
            Assert.Equal("CO3-L11", draft.Code);
            Assert.Equal(120m, draft.ContractQuantity);
            Assert.Equal(45.50m, draft.UnitPrice);
            Assert.Equal(BoqLineSources.ChangeOrder, draft.SourceKind);
            Assert.Equal(3, draft.ChangeOrderId);
            Assert.Contains("أمر تغيير معتمد 2", draft.PriceSource);
            Assert.Contains("رسم S-101 إصدار R2", draft.PriceSource);
            Assert.Contains("RFI RFI-0001", draft.PriceSource);
            Assert.Empty(result.Issues);
        }

        [Fact]
        public void Task42_UnapprovedOrderSupersededDrawingOpenRfiBuildNothing()
        {
            Assert.Empty(SiteChainLink.BuildBoqDrafts(
                Order(ChangeOrderStates.Proposed),
                new[] { OrderLine() }, null).Drafts);
            var superseded = SiteChainLink.BuildBoqDrafts(
                Order(), new[] { OrderLine() }, null,
                Drawing(ControlledRevisionStatus.Superseded, false),
                Rfi());
            Assert.Empty(superseded.Drafts);
            Assert.Contains(superseded.Issues,
                i => i.Contains("ليس الحالي المعتمد"));
            var openRfi = SiteChainLink.BuildBoqDrafts(
                Order(), new[] { OrderLine() }, null, Drawing(),
                Rfi(SiteItemStatus.InProgress));
            Assert.Empty(openRfi.Drafts);
            Assert.Contains(openRfi.Issues,
                i => i.Contains("غير مغلق"));
            var wrongProject = SiteChainLink.BuildBoqDrafts(
                Order(), new[] { OrderLine() }, null, Drawing(),
                Rfi(projectRef: "SITE-9"));
            Assert.Empty(wrongProject.Drafts);
        }

        [Fact]
        public void Task42_ExistingBoqLineIsNotDuplicated_DeductionNotFlipped()
        {
            var existing = new[]
            {
                new BoqLine
                {
                    Id = 21, AgreementId = 1, Code = "CO3-L11",
                    Description = "حديد إضافي", Unit = "كجم",
                    ContractQuantity = 120m, UnitPrice = 45.50m,
                    SourceKind = BoqLineSources.ChangeOrder,
                    ChangeOrderId = 3,
                },
            };
            var result = SiteChainLink.BuildBoqDrafts(
                Order(),
                new[]
                {
                    OrderLine(),
                    OrderLine(12, ChangeOrderLogic.Deduction, 10m, 45.50m),
                },
                existing, Drawing(), Rfi());
            Assert.Empty(result.Drafts);
            Assert.Contains("CO3-L11", result.SkippedCodes);
            Assert.Contains("CO3-L12", result.SkippedCodes);
            Assert.Contains(result.Issues,
                i => i.Contains("لا تُقلب إشارته"));
        }

        [Fact]
        public void Task42_TraceReachesApprovedCertificate_AndFlagsOverMeasure()
        {
            var boq = new[]
            {
                new BoqLine
                {
                    Id = 21, AgreementId = 1, Code = "CO3-L11",
                    Description = "حديد إضافي", Unit = "كجم",
                    ContractQuantity = 120m, UnitPrice = 45.50m,
                    SourceKind = BoqLineSources.ChangeOrder,
                    ChangeOrderId = 3,
                },
            };
            var certs = new[]
            {
                new ProgressCertificate
                {
                    Id = 31, AgreementId = 1, Number = 4,
                    State = ProgressCertificateStates.Approved,
                },
            };
            var lines = new[]
            {
                new CertificateLine
                {
                    Id = 41, CertificateId = 31, BoqLineId = 21,
                    CumulativeQuantity = 120m,
                },
            };
            var trace = SiteChainLink.Trace(
                Order(), boq, certs, lines, Drawing(), Rfi());
            Assert.True(trace.IsComplete);
            Assert.Equal(new[] { 31 }, trace.ApprovedCertificateIds);

            lines[0].CumulativeQuantity = 121m;
            var over = SiteChainLink.Trace(
                Order(), boq, certs, lines, Drawing(), Rfi());
            Assert.False(over.IsComplete);
            Assert.Contains(over.Issues,
                i => i.Contains("فوق كميته التعاقدية"));
            Assert.Equal(121m, lines[0].CumulativeQuantity);
        }

        [Fact]
        public void Task42_DraftCertificateDoesNotCompleteChain()
        {
            var boq = new[]
            {
                new BoqLine
                {
                    Id = 21, AgreementId = 1, Code = "CO3-L11",
                    Description = "حديد إضافي", Unit = "كجم",
                    ContractQuantity = 120m, UnitPrice = 45.50m,
                    ChangeOrderId = 3,
                },
            };
            var trace = SiteChainLink.Trace(
                Order(), boq,
                new[]
                {
                    new ProgressCertificate
                    {
                        Id = 31, AgreementId = 1, Number = 4,
                        State = ProgressCertificateStates.Draft,
                    },
                },
                new[]
                {
                    new CertificateLine
                    {
                        Id = 41, CertificateId = 31, BoqLineId = 21,
                        CumulativeQuantity = 50m,
                    },
                },
                Drawing(), Rfi());
            Assert.False(trace.IsComplete);
            Assert.Empty(trace.ApprovedCertificateIds);
            Assert.Contains(trace.Issues, i => i.Contains("مسودة"));
        }

        // ---------- 43: حصر CAD حتى BOQ ودفتر أسعار ----------

        private static PriceBookService.PriceBookItem BookItem(
            string key = "steel_kg", double price = 45.50,
            string unit = "كجم") => new()
            {
                Key = key,
                NameAr = "حديد تسليح",
                UnitAr = unit,
                LastPrice = price,
                Source = "فاتورة مورد",
                UpdatedAt = new DateTime(2026, 12, 20),
            };

        private static QuantityCalculatorService.EstimateLine Estimate(
            string? priceKey = "steel_kg", double qty = 120,
            double price = 45.50, string unit = "كجم",
            string description = "حديد تسليح أعمدة") => new()
            {
                Description = description,
                Unit = unit,
                Quantity = qty,
                UnitPrice = price,
                PriceKey = priceKey,
            };

        [Fact]
        public void Task43_CadLineBuildsTraceableBoqDraftWithSameNumbers()
        {
            var result = CadBoqDraftLink.Build(
                new[] { Estimate() }, new[] { BookItem() }, null,
                Drawing());
            var draft = Assert.Single(result.Drafts);
            Assert.StartsWith("CAD-steel_kg-", draft.Code);
            Assert.Equal(120m, draft.ContractQuantity);
            Assert.Equal(45.50m, draft.UnitPrice);
            // مصدر مخصص لا «عقد/اتفاق أصلي»، ويدخل عمود
            // SourceKind القائم بحد 50 بلا Migration.
            Assert.Equal(BoqLineSources.Cad, draft.SourceKind);
            Assert.Equal("حصر CAD", draft.SourceKind);
            Assert.Contains(
                BoqLineSources.Cad, BoqLineSources.All);
            Assert.True(draft.SourceKind.Length <= 50);
            Assert.Null(draft.ChangeOrderId);
            Assert.Contains("دفتر أسعار steel_kg", draft.PriceSource);
            Assert.Contains("فاتورة مورد", draft.PriceSource);
            Assert.Contains("رسم S-101 إصدار R2", draft.PriceSource);
            Assert.Equal(5460m, result.DraftsTotal);
            Assert.True(result.IsFullyTraceable);
        }

        [Fact]
        public void Task43_RebuildSkipsExistingCode_NoDuplicate()
        {
            var first = CadBoqDraftLink.Build(
                new[] { Estimate() }, new[] { BookItem() }, null,
                Drawing());
            var code = first.Drafts[0].Code;
            var second = CadBoqDraftLink.Build(
                new[] { Estimate() }, new[] { BookItem() },
                new[]
                {
                    new BoqLine
                    {
                        Id = 21, AgreementId = 1, Code = code,
                        Description = "حديد تسليح أعمدة",
                        ContractQuantity = 120m, UnitPrice = 45.50m,
                    },
                },
                Drawing());
            Assert.Empty(second.Drafts);
            Assert.Contains(code, second.SkippedCodes);
        }

        [Fact]
        public void Task43_MissingKeyOrBookItemSkips_StalePriceFlaggedNotChanged()
        {
            var noKey = CadBoqDraftLink.Build(
                new[] { Estimate(priceKey: null) },
                new[] { BookItem() }, null, Drawing());
            Assert.Empty(noKey.Drafts);
            Assert.Contains(noKey.Issues,
                i => i.Contains("بلا مفتاح دفتر أسعار"));

            var stale = CadBoqDraftLink.Build(
                new[] { Estimate(price: 40) },
                new[] { BookItem(price: 45.50) }, null, Drawing());
            var draft = Assert.Single(stale.Drafts);
            Assert.Equal(40m, draft.UnitPrice); // لم يُستبدل صامتًا
            Assert.Contains(stale.Issues,
                i => i.Contains("بقي سعر الحصر كما هو"));
            Assert.False(stale.IsFullyTraceable);
        }

        [Fact]
        public void Task43_SupersededDrawingStopsBuild_NoDrawingFlagged()
        {
            var stopped = CadBoqDraftLink.Build(
                new[] { Estimate() }, new[] { BookItem() }, null,
                Drawing(ControlledRevisionStatus.Superseded, false));
            Assert.Empty(stopped.Drafts);

            var untraced = CadBoqDraftLink.Build(
                new[] { Estimate() }, new[] { BookItem() }, null);
            Assert.Single(untraced.Drafts);
            Assert.False(untraced.IsFullyTraceable);
            Assert.Contains(untraced.Issues,
                i => i.Contains("بلا رسم مضبوط"));
        }

        [Fact]
        public void Task43_CalculatorsCarryPriceBookKeys()
        {
            var brick = QuantityCalculatorService.Brick(
                10, 3, 1, 0, 1, 25, 12, 6, 1, 5, 4, 1.30,
                2, 300, 250);
            Assert.Equal(
                new[]
                {
                    PriceBookService.Keys.BrickUnit,
                    PriceBookService.Keys.CementBag,
                    PriceBookService.Keys.SandM3,
                },
                brick.Lines.Select(l => l.PriceKey ?? string.Empty).ToArray());
        }
    }
}
