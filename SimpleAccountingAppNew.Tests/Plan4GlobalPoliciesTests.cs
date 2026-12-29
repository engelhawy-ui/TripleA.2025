using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Policies;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة ٤ نقطة ١: حزمة سياسات افتراضية عالمية (محاسبة/ضرائب/
    /// اتحاد) versioned/effective-dated بمصدر لكل افتراض، بلا
    /// نسبة ضريبية مصرية مخترعة وبلا توقيع محاسب مُدّعى.
    /// منطق نقي: لا قاعدة حقيقية ولا شبكة.
    /// </summary>
    public class Plan4GlobalPoliciesTests
    {
        private static readonly DateOnly Start = new(2027, 1, 1);

        [Fact]
        public void DefaultPack_IsValid_AndEveryDecisionHasHttpsSource()
        {
            var catalog = GlobalPolicyDefaults.CreateCatalog(Start);
            Assert.True(catalog.IsValid, string.Join(" ", catalog.Errors));
            var pack = catalog.Resolve(Start);
            Assert.NotNull(pack);
            Assert.All(pack!.Decisions, d =>
            {
                Assert.StartsWith("https://", d.SourceUrl);
                Assert.False(string.IsNullOrWhiteSpace(d.SourceName));
                Assert.Contains(d.DefaultChoice, d.AllowedChoices);
            });
            // تغطية المجالات الثلاثة لمهام ٣/٤/٥
            Assert.Contains(pack.Decisions, d => d.Area == GlobalPolicyArea.Accounting);
            Assert.Contains(pack.Decisions, d => d.Area == GlobalPolicyArea.Tax);
            Assert.Contains(pack.Decisions, d => d.Area == GlobalPolicyArea.OwnersUnion);
        }

        [Fact]
        public void DefaultPack_CountsArePinned()
        {
            // عدّ فعلي في الكود (تصحيح 2026-12-29: وثائق
            // سابقة قالت 31/اتحاد 9). أي إضافة/حذف سياسة
            // قرار واعٍ يحدّث هذا الاختبار والمستندات معًا.
            var pack = GlobalPolicyDefaults.CreateCatalog(Start).Resolve(Start)!;
            Assert.Equal(32, pack.Decisions.Count);
            Assert.Equal(15, pack.Decisions.Count(
                d => d.Area == GlobalPolicyArea.Accounting));
            Assert.Equal(7, pack.Decisions.Count(
                d => d.Area == GlobalPolicyArea.Tax));
            Assert.Equal(10, pack.Decisions.Count(
                d => d.Area == GlobalPolicyArea.OwnersUnion));
            Assert.Equal(11, pack.RequiredInputs.Count);
            Assert.Equal(pack.Decisions.Count,
                pack.Decisions.Select(d => d.Key).Distinct().Count());
            Assert.Equal(pack.RequiredInputs.Count,
                pack.RequiredInputs.Select(i => i.Key).Distinct().Count());
        }

        [Fact]
        public void AccountingDefaults_FollowGlobalPractice()
        {
            var pack = GlobalPolicyDefaults.CreateCatalog(Start).Resolve(Start)!;
            Assert.Equal("accrual", pack.ChoiceOf("acc.basis"));
            Assert.Equal("performance-obligation", pack.ChoiceOf("acc.revenue-recognition"));
            Assert.Equal("contract-liability", pack.ChoiceOf("acc.advance-payment"));
            Assert.Equal("separate", pack.ChoiceOf("acc.contract-asset-vs-receivable"));
            Assert.Equal("agency-liability", pack.ChoiceOf("acc.pass-through"));
            Assert.Equal("control-test-per-activity", pack.ChoiceOf("acc.principal-agent.per-activity"));
            Assert.Equal("monthly-soft-then-hard-lock", pack.ChoiceOf("acc.period-close"));
            Assert.Equal("reject-in-locked-post-in-open", pack.ChoiceOf("acc.late-entry"));
            Assert.Equal("maker-checker-manual-only", pack.ChoiceOf("acc.approval"));
            Assert.Equal("linked-reversal-only", pack.ChoiceOf("acc.reversal"));
            Assert.Equal("gapless-at-posting", pack.ChoiceOf("acc.numbering"));
            Assert.Equal("dimensions-not-per-party-accounts", pack.ChoiceOf("acc.chart-dimensions"));
        }

        [Fact]
        public void TaxDefaults_AreStructureOnly_NoInventedEgyptianRate()
        {
            var pack = GlobalPolicyDefaults.CreateCatalog(Start).Resolve(Start)!;
            Assert.Equal("per-line-code", pack.ChoiceOf("tax.code-per-line"));
            Assert.Equal("effective-dated-snapshot", pack.ChoiceOf("tax.effective-dated-snapshot"));
            Assert.Equal("separate-asset-and-liability", pack.ChoiceOf("tax.withholding-two-directions"));
            Assert.Equal("per-code-flag", pack.ChoiceOf("tax.input-recoverability-per-code"));
            // النسب والانطباق مدخل محاسب مطلوب، لا قيمة في الحزمة
            Assert.Contains(pack.RequiredInputs,
                i => i.Key == "tax.egypt-rates-applicability");
            Assert.Contains(pack.RequiredInputs,
                i => i.Key == "tax.withholding-rates-limits");
            Assert.Contains(pack.RequiredInputs,
                i => i.Key == "tax.eta-seal-owner");
            Assert.DoesNotContain(pack.Decisions,
                d => d.DefaultChoice.Contains('%'));
        }

        [Fact]
        public void OwnersUnionDefaults_FundAccountingAndSegregation()
        {
            var pack = GlobalPolicyDefaults.CreateCatalog(Start).Resolve(Start)!;
            Assert.Equal("separate-self-balancing-funds", pack.ChoiceOf("hoa.fund-accounting"));
            Assert.Equal("interfund-transfer-not-revenue", pack.ChoiceOf("hoa.interfund-transfer"));
            Assert.Equal("accrual-on-billing", pack.ChoiceOf("hoa.assessment-accrual"));
            Assert.Equal("per-component-versioned-plan", pack.ChoiceOf("hoa.fee-allocation-basis"));
            Assert.Equal("oldest-charge-first", pack.ChoiceOf("hoa.payment-allocation"));
            Assert.Equal("segregated-liability", pack.ChoiceOf("hoa.deposit-liability"));
            Assert.Equal("seller-until-transfer-date", pack.ChoiceOf("hoa.unit-transfer-arrears"));
            Assert.Equal("management-fee-only-bridge", pack.ChoiceOf("hoa.management-fee-bridge"));
            Assert.Contains(pack.RequiredInputs, i => i.Key == "hoa.late-fee-values");
            Assert.Contains(pack.RequiredInputs, i => i.Key == "hoa.first-union-opening-signed");
        }

        [Fact]
        public void Resolve_BeforeEffectiveFrom_ReturnsNull_NoNearestFallback()
        {
            var catalog = GlobalPolicyDefaults.CreateCatalog(Start);
            Assert.Null(catalog.Resolve(Start.AddDays(-1)));
            Assert.NotNull(catalog.Resolve(Start));
        }

        [Fact]
        public void Successor_IsNewEffectiveDatedVersion_HistoryUntouched()
        {
            var catalog = GlobalPolicyDefaults.CreateCatalog(Start);
            var next = catalog.CreateSuccessor(
                new DateOnly(2027, 7, 1),
                new Dictionary<string, string>
                {
                    ["hoa.payment-allocation"] = "principal-first"
                },
                "قرار مجلس بتغيير ترتيب السداد",
                "tester");

            Assert.True(next.IsValid, string.Join(" ", next.Errors));
            // قبل السريان الجديد: الافتراض القديم كما كان
            Assert.Equal("oldest-charge-first",
                next.Resolve(new DateOnly(2027, 6, 30))!.ChoiceOf("hoa.payment-allocation"));
            Assert.Equal("principal-first",
                next.Resolve(new DateOnly(2027, 7, 1))!.ChoiceOf("hoa.payment-allocation"));
            Assert.Equal(2, next.Resolve(new DateOnly(2027, 7, 1))!.Version);
            // الكتالوج الأصلي لم يتغير
            Assert.Single(catalog.Versions);
            Assert.Equal("oldest-charge-first",
                catalog.Resolve(new DateOnly(2027, 7, 1))!.ChoiceOf("hoa.payment-allocation"));
        }

        [Fact]
        public void Successor_RejectsUnknownKeyAndDisallowedChoice()
        {
            var catalog = GlobalPolicyDefaults.CreateCatalog(Start);
            Assert.Throws<ArgumentException>(() => catalog.CreateSuccessor(
                Start.AddMonths(1),
                new Dictionary<string, string> { ["no.such.key"] = "x" },
                "سبب"));
            Assert.Throws<ArgumentException>(() => catalog.CreateSuccessor(
                Start.AddMonths(1),
                new Dictionary<string, string> { ["acc.basis"] = "whatever" },
                "سبب"));
            Assert.Throws<ArgumentException>(() => catalog.CreateSuccessor(
                Start,
                new Dictionary<string, string>(),
                "سبب"));
        }

        [Fact]
        public void Gates_BlockOfficialActivation_UntilHumanInputsSupplied()
        {
            var catalog = GlobalPolicyDefaults.CreateCatalog(Start);
            var none = catalog.CheckGates(Start, Array.Empty<string>());
            Assert.False(none.CanActivateOfficially);
            Assert.NotEmpty(none.MissingInputs);

            var allKeys = catalog.Resolve(Start)!.RequiredInputs
                .Select(i => i.Key).ToList();
            var full = catalog.CheckGates(Start, allKeys);
            Assert.True(full.CanActivateOfficially);
            Assert.Empty(full.MissingInputs);

            // إدخال الضرائب وحدها لا يفتح بوابة الاتحاد/الافتتاحي
            var taxOnly = catalog.CheckGates(Start,
                allKeys.Where(k => k.StartsWith("tax.")).ToList());
            Assert.False(taxOnly.CanActivateOfficially);
            Assert.Contains(taxOnly.MissingInputs,
                i => i.Key == "hoa.first-union-opening-signed");
        }
    }
}
