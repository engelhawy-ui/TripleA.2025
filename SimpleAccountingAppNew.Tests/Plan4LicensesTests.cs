// Plan4 (مسار 5/20): قوالب معاملات التراخيص — خطوات واعتماديات
// وSLA ورسوم مرتبطة ومنع إغلاق بخطوة إلزامية مفتوحة.
// بيانات اصطناعية بالكامل، بلا قاعدة بيانات ولا واجهة.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4LicensesTests
    {
        private static readonly DateTimeOffset T0 =
            new(2026, 12, 27, 9, 0, 0, TimeSpan.FromHours(2));

        private static LicenseStepTemplate Step(
            string code,
            int order,
            bool mandatory = true,
            int slaDays = 3,
            string[]? dependsOn = null,
            LicenseLinkedFeeTemplate[]? fees = null) =>
            new(code, "خطوة " + code, order, mandatory, slaDays, dependsOn, fees);

        private static LicenseCaseTemplate SimpleTemplate() =>
            new("test", "قالب اختبار", 1, new[]
            {
                Step("a", 1, slaDays: 2, fees: new[]
                {
                    new LicenseLinkedFeeTemplate(
                        "fee-a", "رسم أ", 1000m, LicenseFeeKind.Official,
                        LicenseFeeDueTrigger.OnStepStart,
                        blocksClosure: true, isWaivable: false),
                }),
                Step("b", 2, slaDays: 5, dependsOn: new[] { "a" }),
                Step("optional", 3, mandatory: false, dependsOn: new[] { "a" }),
                Step("c", 4, dependsOn: new[] { "b", "optional" }),
            });

        private static void RunStep(LicenseCaseInstance instance, string code, DateTimeOffset now)
        {
            Assert.True(instance.StartStep(code, now).Success, code);
            Assert.True(instance.CompleteStep(code, now).Success, code);
        }

        [Fact]
        public void Template_RejectsDuplicateStepCodes()
        {
            Assert.Throws<ArgumentException>(() => new LicenseCaseTemplate(
                "x", "x", 1, new[] { Step("a", 1), Step("A", 2) }));
        }

        [Fact]
        public void Template_RejectsUnknownDependency()
        {
            Assert.Throws<ArgumentException>(() => new LicenseCaseTemplate(
                "x", "x", 1, new[] { Step("a", 1, dependsOn: new[] { "missing" }) }));
        }

        [Fact]
        public void Template_RejectsDependencyCycle()
        {
            Assert.Throws<ArgumentException>(() => new LicenseCaseTemplate(
                "x", "x", 1, new[]
                {
                    Step("a", 1, dependsOn: new[] { "b" }),
                    Step("b", 2, dependsOn: new[] { "a" }),
                }));
        }

        [Fact]
        public void Template_RejectsDuplicateFeeCodesAndNegativeAmounts()
        {
            var fee = new LicenseLinkedFeeTemplate("f", "رسم", 10m, LicenseFeeKind.Office);
            Assert.Throws<ArgumentException>(() => new LicenseCaseTemplate(
                "x", "x", 1, new[]
                {
                    Step("a", 1, fees: new[] { fee }),
                    Step("b", 2, fees: new[] { fee }),
                }));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new LicenseLinkedFeeTemplate("f", "رسم", -1m, LicenseFeeKind.Office));
            Assert.Throws<ArgumentOutOfRangeException>(() => Step("a", 1, slaDays: 0));
        }

        [Fact]
        public void Template_CriticalPathFollowsLongestDependencyChain()
        {
            // a(2) ثم b(5) ثم c(3) = 10، ومسار optional أقصر.
            Assert.Equal(10, SimpleTemplate().CriticalPathSlaDays);
            Assert.Equal(1000m, SimpleTemplate().TotalLinkedFees);
            Assert.Equal(1000m, SimpleTemplate().TotalLinkedFeesOfKind(LicenseFeeKind.Official));
            Assert.Equal(0m, SimpleTemplate().TotalLinkedFeesOfKind(LicenseFeeKind.Office));
        }

        [Fact]
        public void StartStep_BlockedUntilDependenciesComplete()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-1", T0);

            var early = instance.StartStep("b", T0);
            Assert.False(early.Success);
            Assert.Equal("dependencies-unmet", early.ErrorCode);
            Assert.Equal(new[] { "a" }, early.BlockingStepCodes);
            Assert.Equal(
                new[] { "a" },
                instance.NextAvailableSteps().Select(s => s.Code).ToArray());

            RunStep(instance, "a", T0);
            Assert.Equal(
                new[] { "b", "optional" },
                instance.NextAvailableSteps().Select(s => s.Code).ToArray());
        }

        [Fact]
        public void MandatoryStep_CannotBeSkipped_OptionalSkipUnblocksDependents()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-2", T0);
            RunStep(instance, "a", T0);
            RunStep(instance, "b", T0);

            var mandatory = instance.SkipStep("c", "سبب", T0);
            Assert.False(mandatory.Success);
            Assert.Equal("mandatory-step", mandatory.ErrorCode);

            Assert.False(instance.SkipStep("optional", "  ", T0).Success);
            Assert.True(instance.SkipStep("optional", "لا حاجة لها", T0).Success);
            Assert.True(instance.StartStep("c", T0).Success);
        }

        [Fact]
        public void Sla_CountsFromActivation_AndOverdueIsReported()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-3", T0);
            var a = instance.FindStep("a")!;
            Assert.Equal(T0, a.ActivatedAt);
            Assert.Equal(T0.AddDays(2), a.DueAt);
            Assert.Empty(instance.OverdueSteps(T0.AddDays(2)));
            Assert.Equal(
                new[] { "a" },
                instance.OverdueSteps(T0.AddDays(3)).Select(s => s.Code).ToArray());

            // b تُفعَّل لحظة اكتمال a، فمهلتها من هناك لا من بداية المعاملة.
            RunStep(instance, "a", T0.AddDays(4));
            Assert.Equal(T0.AddDays(4), instance.FindStep("b")!.ActivatedAt);
            Assert.Equal(T0.AddDays(9), instance.FindStep("b")!.DueAt);
        }

        [Fact]
        public void Fees_BecomeDueOnTrigger_AndTrackPartialPayments()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-4", T0);
            var fee = instance.FindFee("fee-a")!;
            Assert.Equal(LicenseFeeStatus.Pending, fee.Status);

            Assert.True(instance.StartStep("a", T0).Success);
            Assert.Equal(LicenseFeeStatus.Due, fee.Status);
            Assert.Equal(1000m, instance.FeeSummary().DueOutstanding);

            Assert.True(instance.RecordFeePayment("fee-a", 400m, T0).Success);
            Assert.Equal(LicenseFeeStatus.PartiallyPaid, fee.Status);
            Assert.Equal(600m, fee.Outstanding);

            var overpay = instance.RecordFeePayment("fee-a", 601m, T0);
            Assert.False(overpay.Success);
            Assert.Equal("payment-exceeds-outstanding", overpay.ErrorCode);

            Assert.True(instance.RecordFeePayment("fee-a", 600m, T0).Success);
            Assert.Equal(LicenseFeeStatus.Paid, fee.Status);
            Assert.Equal(0m, instance.FeeSummary().Outstanding);
            Assert.False(instance.RecordFeePayment("fee-a", 1m, T0).Success);
        }

        [Fact]
        public void Fees_NonWaivableOfficialFeeCannotBeWaived()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-5", T0);
            var result = instance.WaiveFee("fee-a", T0);
            Assert.False(result.Success);
            Assert.Equal("fee-not-waivable", result.ErrorCode);
        }

        [Fact]
        public void Close_BlockedWhileMandatoryStepOpen()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-6", T0);
            RunStep(instance, "a", T0);
            Assert.True(instance.RecordFeePayment("fee-a", 1000m, T0).Success);

            var readiness = instance.AssessClose(T0);
            Assert.False(readiness.CanClose);
            Assert.Equal(new[] { "b", "c" }, readiness.BlockingMandatoryStepCodes);
            Assert.Equal(new[] { "optional" }, readiness.OpenOptionalStepCodes);

            var close = instance.TryClose(T0);
            Assert.False(close.Success);
            Assert.Equal("mandatory-steps-open", close.ErrorCode);
            Assert.Equal(new[] { "b", "c" }, close.BlockingStepCodes);
            Assert.Equal(LicenseCaseStatus.Open, instance.Status);
        }

        [Fact]
        public void Close_BlockedByOutstandingBlockingFee_EvenWhenStepsDone()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-7", T0);
            RunStep(instance, "a", T0);
            RunStep(instance, "b", T0);
            Assert.True(instance.SkipStep("optional", "لا حاجة", T0).Success);
            RunStep(instance, "c", T0);
            Assert.Equal(100m, instance.MandatoryProgressPercent);

            var close = instance.TryClose(T0);
            Assert.False(close.Success);
            Assert.Equal("blocking-fees-outstanding", close.ErrorCode);
            Assert.Equal(
                new[] { "fee-a" },
                instance.AssessClose(T0).OutstandingBlockingFeeCodes);

            Assert.True(instance.RecordFeePayment("fee-a", 1000m, T0).Success);
            Assert.True(instance.TryClose(T0).Success);
            Assert.Equal(LicenseCaseStatus.Closed, instance.Status);
        }

        [Fact]
        public void Close_AllowedWithOptionalStepStillOpen_ButReported()
        {
            var template = new LicenseCaseTemplate("t", "t", 1, new[]
            {
                Step("a", 1),
                Step("extra", 2, mandatory: false, dependsOn: new[] { "a" }),
            });
            var instance = new LicenseCaseInstance(template, "CASE-8", T0);
            RunStep(instance, "a", T0);

            var readiness = instance.AssessClose(T0);
            Assert.True(readiness.CanClose);
            Assert.Equal(new[] { "extra" }, readiness.OpenOptionalStepCodes);
            Assert.True(instance.TryClose(T0).Success);
            // بعد الإغلاق لا انتقالات.
            Assert.False(instance.StartStep("extra", T0).Success);
        }

        [Fact]
        public void BlockedStep_KeepsReason_AndUnblockResumes()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-9", T0);
            Assert.True(instance.StartStep("a", T0).Success);
            Assert.True(instance.BlockStep("a", "بانتظار مستند من العميل").Success);
            Assert.Equal(LicenseStepStatus.Blocked, instance.FindStep("a")!.Status);
            Assert.False(instance.CompleteStep("a", T0).Success);

            Assert.True(instance.UnblockStep("a", T0).Success);
            Assert.Equal(LicenseStepStatus.InProgress, instance.FindStep("a")!.Status);
            Assert.Null(instance.FindStep("a")!.BlockReasonAr);
        }

        [Fact]
        public void Cancel_RequiresReason_AndFreezesCase()
        {
            var instance = new LicenseCaseInstance(SimpleTemplate(), "CASE-10", T0);
            Assert.False(instance.Cancel("", T0).Success);
            Assert.True(instance.Cancel("انسحب العميل", T0).Success);
            Assert.Equal(LicenseCaseStatus.Cancelled, instance.Status);
            Assert.False(instance.StartStep("a", T0).Success);
            Assert.False(instance.TryClose(T0).Success);
        }

        [Fact]
        public void Catalog_TemplatesAreValid_WithUniqueCodes()
        {
            var all = LicenseCaseTemplates.All();
            Assert.Equal(3, all.Count);
            Assert.Equal(3, all.Select(t => t.Code).Distinct().Count());
            foreach (var template in all)
            {
                Assert.NotEmpty(template.MandatorySteps);
                Assert.True(template.CriticalPathSlaDays > 0);
                // بلا حقن أسعار لا تُخترع مبالغ رسمية.
                Assert.Equal(0m, template.TotalLinkedFees);
            }
            Assert.NotNull(LicenseCaseTemplates.GetByCode("BUILDING-LICENSE"));
            Assert.Null(LicenseCaseTemplates.GetByCode("nope"));
        }

        [Fact]
        public void Catalog_BuildingLicense_ParallelBranchesAndInjectedFees()
        {
            var amounts = new Dictionary<string, decimal>
            {
                ["license-fees"] = 5000m,
                ["soil-report-fee"] = 1500m,
            };
            var template = LicenseCaseTemplates.BuildingLicense(amounts);
            Assert.Equal(6500m, template.TotalLinkedFees);
            // intake2 + صلاحية7 + معماري10 + إنشائي10 + مراجعة15
            // + سداد3 + إصدار7 + تسليم2 = 56.
            Assert.Equal(56, template.CriticalPathSlaDays);

            var instance = new LicenseCaseInstance(template, "CASE-11", T0);
            RunStep(instance, "intake", T0);
            // بعد الاستلام يتفرع المساران معًا.
            Assert.Equal(
                new[] { "site-validity", "soil-report" },
                instance.NextAvailableSteps().Select(s => s.Code).ToArray());

            // الإنشائي ينتظر المعماري والتربة معًا.
            var early = instance.StartStep("structural", T0);
            Assert.False(early.Success);
            Assert.Equal(
                new[] { "architectural", "soil-report" },
                early.BlockingStepCodes.OrderBy(c => c).ToArray());
        }

        [Fact]
        public void Catalog_BuildingLicense_FullRunClosesOnlyAfterHandover()
        {
            var template = LicenseCaseTemplates.BuildingLicense();
            var instance = new LicenseCaseInstance(template, "CASE-12", T0);
            foreach (var code in new[]
            {
                "intake", "site-validity", "soil-report", "architectural",
                "structural", "authority-review", "fees-payment", "issuance",
            })
            {
                RunStep(instance, code, T0);
            }

            // التسليم إلزامي ومفتوح: الإغلاق ممنوع رغم صدور الرخصة.
            var close = instance.TryClose(T0);
            Assert.False(close.Success);
            Assert.Equal(new[] { "handover" }, close.BlockingStepCodes);

            RunStep(instance, "handover", T0);
            Assert.True(instance.TryClose(T0).Success);
        }
    }
}
