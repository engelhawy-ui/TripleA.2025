// Plan4 (مسار 5/20): قوالب جاهزة لمعاملات التراخيص الشائعة.
// مدد SLA هنا مهل داخلية للمكتب قابلة للتعديل في القالب، وليست
// مواعيد رسمية. مبالغ الرسوم لا تُخترع: تُمرر من التسعير القائم
// (مدينة × نشاط) بمفتاح كود الرسم، وما لم يُمرر يبقى صفرًا حتى
// يُسعَّر، فلا يظهر رقم رسمي وهمي في أي معاملة.

namespace SimpleAccountingAppNew.Services.Plan4.Licenses
{
    public static class LicenseCaseTemplates
    {
        public const string BuildingLicenseCode = "building-license";
        public const string LicenseAmendmentCode = "license-amendment";
        public const string LicenseRenewalCode = "license-renewal";

        /// <summary>كل القوالب الجاهزة، بمبالغ رسوم محقونة إن وُجدت.</summary>
        public static IReadOnlyList<LicenseCaseTemplate> All(
            IReadOnlyDictionary<string, decimal>? feeAmounts = null) =>
            new[]
            {
                BuildingLicense(feeAmounts),
                LicenseAmendment(feeAmounts),
                LicenseRenewal(feeAmounts),
            };

        public static LicenseCaseTemplate? GetByCode(
            string? code,
            IReadOnlyDictionary<string, decimal>? feeAmounts = null) =>
            All(feeAmounts).FirstOrDefault(t =>
                string.Equals(t.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>رخصة بناء جديدة: مساران متوازيان (تربة/معماري) يلتقيان في الإنشائي.</summary>
        public static LicenseCaseTemplate BuildingLicense(
            IReadOnlyDictionary<string, decimal>? feeAmounts = null) =>
            new(BuildingLicenseCode, "رخصة بناء جديدة", version: 1, steps: new[]
            {
                new LicenseStepTemplate(
                    "intake", "استلام ومراجعة المستندات", order: 1,
                    isMandatory: true, slaDays: 2,
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "office-intake", "أتعاب فتح ملف ومراجعة",
                            LicenseFeeKind.Office, LicenseFeeDueTrigger.OnStepStart),
                    },
                    responsibleRoleAr: "مهندس التراخيص"),
                new LicenseStepTemplate(
                    "site-validity", "بيان صلاحية الموقع", order: 2,
                    isMandatory: true, slaDays: 7,
                    dependsOnCodes: new[] { "intake" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "site-validity-fee", "رسوم بيان صلاحية الموقع",
                            LicenseFeeKind.Official, LicenseFeeDueTrigger.OnStepStart,
                            blocksClosure: true, isWaivable: false),
                    }),
                new LicenseStepTemplate(
                    "soil-report", "تقرير التربة والأساسات", order: 3,
                    isMandatory: true, slaDays: 7,
                    dependsOnCodes: new[] { "intake" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "soil-report-fee", "تكلفة تقرير التربة",
                            LicenseFeeKind.ThirdParty, LicenseFeeDueTrigger.OnStepCompletion),
                    }),
                new LicenseStepTemplate(
                    "architectural", "الرسومات المعمارية", order: 4,
                    isMandatory: true, slaDays: 10,
                    dependsOnCodes: new[] { "site-validity" },
                    responsibleRoleAr: "مهندس معماري"),
                new LicenseStepTemplate(
                    "structural", "الرسومات الإنشائية والحسابات", order: 5,
                    isMandatory: true, slaDays: 10,
                    dependsOnCodes: new[] { "architectural", "soil-report" },
                    responsibleRoleAr: "مهندس إنشائي"),
                new LicenseStepTemplate(
                    "authority-review", "مراجعة الجهة المختصة واعتماد الرسومات", order: 6,
                    isMandatory: true, slaDays: 15,
                    dependsOnCodes: new[] { "structural" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "authority-review-fee", "رسوم مراجعة واعتماد",
                            LicenseFeeKind.Official, LicenseFeeDueTrigger.OnStepStart,
                            blocksClosure: true, isWaivable: false),
                    }),
                new LicenseStepTemplate(
                    "fees-payment", "سداد الرسوم المستحقة", order: 7,
                    isMandatory: true, slaDays: 3,
                    dependsOnCodes: new[] { "authority-review" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "license-fees", "رسوم إصدار الرخصة والدمغات",
                            LicenseFeeKind.Official, LicenseFeeDueTrigger.OnStepStart,
                            blocksClosure: true, isWaivable: false),
                    }),
                new LicenseStepTemplate(
                    "issuance", "إصدار الرخصة", order: 8,
                    isMandatory: true, slaDays: 7,
                    dependsOnCodes: new[] { "fees-payment" }),
                new LicenseStepTemplate(
                    "client-copy", "نسخة إضافية معتمدة للعميل", order: 9,
                    isMandatory: false, slaDays: 3,
                    dependsOnCodes: new[] { "issuance" }),
                new LicenseStepTemplate(
                    "handover", "تسليم الرخصة للعميل", order: 10,
                    isMandatory: true, slaDays: 2,
                    dependsOnCodes: new[] { "issuance" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "office-balance", "باقي أتعاب المكتب",
                            LicenseFeeKind.Office, LicenseFeeDueTrigger.OnStepStart),
                    }),
            });

        /// <summary>تعديل رخصة قائمة.</summary>
        public static LicenseCaseTemplate LicenseAmendment(
            IReadOnlyDictionary<string, decimal>? feeAmounts = null) =>
            new(LicenseAmendmentCode, "تعديل رخصة", version: 1, steps: new[]
            {
                new LicenseStepTemplate(
                    "intake", "استلام الرخصة القائمة وطلب التعديل", order: 1,
                    isMandatory: true, slaDays: 2),
                new LicenseStepTemplate(
                    "amended-drawings", "تعديل الرسومات", order: 2,
                    isMandatory: true, slaDays: 7,
                    dependsOnCodes: new[] { "intake" }),
                new LicenseStepTemplate(
                    "authority-review", "مراجعة الجهة المختصة", order: 3,
                    isMandatory: true, slaDays: 15,
                    dependsOnCodes: new[] { "amended-drawings" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "amendment-review-fee", "رسوم مراجعة التعديل",
                            LicenseFeeKind.Official, LicenseFeeDueTrigger.OnStepStart,
                            blocksClosure: true, isWaivable: false),
                    }),
                new LicenseStepTemplate(
                    "fees-payment", "سداد فروق الرسوم", order: 4,
                    isMandatory: true, slaDays: 3,
                    dependsOnCodes: new[] { "authority-review" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "amendment-fees", "فروق رسوم التعديل",
                            LicenseFeeKind.Official, LicenseFeeDueTrigger.OnStepStart,
                            blocksClosure: true, isWaivable: false),
                    }),
                new LicenseStepTemplate(
                    "issuance", "إصدار الرخصة المعدلة", order: 5,
                    isMandatory: true, slaDays: 7,
                    dependsOnCodes: new[] { "fees-payment" }),
                new LicenseStepTemplate(
                    "handover", "تسليم الرخصة المعدلة للعميل", order: 6,
                    isMandatory: true, slaDays: 2,
                    dependsOnCodes: new[] { "issuance" }),
            });

        /// <summary>تجديد رخصة منتهية الصلاحية.</summary>
        public static LicenseCaseTemplate LicenseRenewal(
            IReadOnlyDictionary<string, decimal>? feeAmounts = null) =>
            new(LicenseRenewalCode, "تجديد رخصة", version: 1, steps: new[]
            {
                new LicenseStepTemplate(
                    "intake", "استلام الرخصة المنتهية ومراجعة حالتها", order: 1,
                    isMandatory: true, slaDays: 2),
                new LicenseStepTemplate(
                    "site-inspection", "معاينة ومطابقة المنفذ", order: 2,
                    isMandatory: true, slaDays: 5,
                    dependsOnCodes: new[] { "intake" }),
                new LicenseStepTemplate(
                    "fees-payment", "سداد رسوم التجديد", order: 3,
                    isMandatory: true, slaDays: 3,
                    dependsOnCodes: new[] { "site-inspection" },
                    linkedFees: new[]
                    {
                        Fee(feeAmounts, "renewal-fees", "رسوم تجديد الرخصة",
                            LicenseFeeKind.Official, LicenseFeeDueTrigger.OnStepStart,
                            blocksClosure: true, isWaivable: false),
                    }),
                new LicenseStepTemplate(
                    "issuance", "إصدار الرخصة المجددة", order: 4,
                    isMandatory: true, slaDays: 7,
                    dependsOnCodes: new[] { "fees-payment" }),
                new LicenseStepTemplate(
                    "handover", "تسليم الرخصة المجددة للعميل", order: 5,
                    isMandatory: true, slaDays: 2,
                    dependsOnCodes: new[] { "issuance" }),
            });

        private static LicenseLinkedFeeTemplate Fee(
            IReadOnlyDictionary<string, decimal>? feeAmounts,
            string code,
            string titleAr,
            LicenseFeeKind kind,
            LicenseFeeDueTrigger dueTrigger,
            bool blocksClosure = false,
            bool isWaivable = true)
        {
            var amount = feeAmounts is not null
                && feeAmounts.TryGetValue(code, out var value)
                    ? value
                    : 0m;
            return new LicenseLinkedFeeTemplate(
                code, titleAr, amount, kind, dueTrigger, blocksClosure, isWaivable);
        }
    }
}
