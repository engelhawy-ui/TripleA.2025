// Plan4 — مهمة 41: ربط معاملة الترخيص (workflow) بالمال القائم
// بلا ازدواج. سداد الرسم داخل المعاملة وحركة الخزينة/العميل
// القائمة وجهان لحدث واحد، لا حدثان: هذا الملف يعرّف مفتاح
// الربط الحتمي لكل رسم، ويربط حركة قائمة واحدة برسم واحد فقط
// (الحركة لا تُحتسب لرسمين ولا لمعاملتين)، ويطابق مجموع
// المرتبط بمسدد المعاملة فيُظهر الفرق ولا يعدّل أي رقم.
// حدود صريحة: لا قاعدة بيانات ولا إنشاء حركة ولا ترحيل —
// خطة الترحيل وصف لما يُسجَّل مرة واحدة بمفتاح الربط في
// ملاحظات الحركة، وتنفيذها بمسار الحسابات القائم وحده.
// تصنيف المال: أتعاب المكتب إيراد، والرسم الرسمي/الطرف
// الثالث أمانة عابرة ليست إيرادًا (LicenseFeePassThroughLogic).

namespace SimpleAccountingAppNew.Services.Plan4.Licenses
{
    /// <summary>طبيعة مال الرسم عند ربطه بحركة مالية.</summary>
    public enum LicenseFeeMoneyClass
    {
        /// <summary>أتعاب مكتب: إيراد.</summary>
        OfficeIncome,

        /// <summary>رسم جهة/طرف ثالث: أمانة عابرة، ليست إيراد مكتب.</summary>
        PassThroughTrust,
    }

    /// <summary>
    /// ربط حركة مالية قائمة واحدة برسم واحد في معاملة واحدة.
    /// المبلغ مبلغ الحركة كما هو؛ لا تخصيص جزئي لحركة على
    /// رسمين حتى لا يتضاعف احتسابها.
    /// </summary>
    public sealed record LicenseFeeFinancialLink(
        string SourceKey,
        string CaseReference,
        string FeeCode,
        int TransactionId,
        decimal Amount,
        LicenseFeeMoneyClass MoneyClass,
        int? ProfessionalLicenseContractId);

    /// <summary>نتيجة محاولة ربط: رابط جديد، أو موجود أصلًا، أو رفض بسبب.</summary>
    public sealed record LicenseFeeLinkResult(
        bool Success,
        bool AlreadyLinked,
        LicenseFeeFinancialLink? Link,
        string MessageAr);

    /// <summary>مطابقة رسم واحد: مسدد المعاملة مقابل المرتبط ماليًا.</summary>
    public sealed record LicenseFeeReconciliation(
        string FeeCode,
        string SourceKey,
        LicenseFeeMoneyClass MoneyClass,
        decimal FeeAmount,
        decimal WorkflowPaid,
        decimal LinkedTotal,
        decimal Outstanding)
    {
        /// <summary>مسدد في المعاملة لم يُربط بحركة بعد (موجب) أو مرتبط زائد عن المسدد (سالب).</summary>
        public decimal UnlinkedPaid => WorkflowPaid - LinkedTotal;

        public bool IsBalanced => UnlinkedPaid == 0m;
    }

    /// <summary>
    /// سطر خطة تسجيل مالي لما سُدد في المعاملة ولم يُربط بعد:
    /// يُسجَّل مرة واحدة بمسار الحسابات القائم مع كتابة
    /// SourceKey في ملاحظات الحركة، ثم يُربط هنا برقمها.
    /// </summary>
    public sealed record LicenseFeePostingPlanLine(
        string SourceKey,
        string FeeCode,
        decimal Amount,
        bool IsOfficeIncome,
        string DescriptionAr);

    public sealed record LicenseFinancialReconciliation(
        IReadOnlyList<LicenseFeeReconciliation> Fees,
        IReadOnlyList<LicenseFeePostingPlanLine> PostingPlan,
        IReadOnlyList<string> Issues)
    {
        public bool IsBalanced =>
            Issues.Count == 0 && Fees.All(f => f.IsBalanced);
    }

    public static class LicenseFinancialLink
    {
        /// <summary>مفتاح ربط حتمي لرسم في معاملة؛ يُكتب في ملاحظات الحركة المالية.</summary>
        public static string SourceKeyFor(string caseReference, string feeCode) =>
            "LICFEE:" + (caseReference ?? string.Empty).Trim()
            + ":" + (feeCode ?? string.Empty).Trim().ToLowerInvariant();

        public static LicenseFeeMoneyClass Classify(LicenseFeeKind kind) =>
            kind == LicenseFeeKind.Office
                ? LicenseFeeMoneyClass.OfficeIncome
                : LicenseFeeMoneyClass.PassThroughTrust;

        /// <summary>
        /// ربط حركة قائمة برسم. يرفض: رسمًا غير موجود، حركة
        /// بمبلغ غير موجب، حركة مرتبطة أصلًا برسم/معاملة أخرى
        /// (ازدواج)، تجاوز مجموع المرتبط لمبلغ الرسم، وعدم
        /// تطابق عميل/عقد الحركة مع المتوقع إن حُدّدا. إعادة
        /// ربط الحركة نفسها بالرسم نفسه نجاح بلا نسخة ثانية.
        /// لا يُعدَّل أي مبلغ في المعاملة أو الحركة.
        /// </summary>
        public static LicenseFeeLinkResult TryLink(
            LicenseCaseInstance instance,
            string feeCode,
            Transaction transaction,
            IEnumerable<LicenseFeeFinancialLink>? existingLinks,
            int? expectedClientId = null,
            int? expectedContractId = null)
        {
            if (instance is null)
                return Fail("حدّد معاملة الترخيص أولًا.");
            var fee = instance.FindFee(feeCode);
            if (fee is null)
                return Fail($"لا يوجد رسم بهذا الكود في المعاملة: {feeCode}");
            if (transaction is null || transaction.ID <= 0)
                return Fail("الحركة المالية غير محفوظة بعد؛ اربط حركة قائمة برقمها.");
            if (transaction.Amount <= 0m)
                return Fail("مبلغ الحركة يجب أن يكون موجبًا لربطه برسم.");
            if (expectedClientId.HasValue
                && transaction.ClientId != expectedClientId)
                return Fail("الحركة لعميل آخر غير عميل المعاملة؛ لم تُربط.");
            if (expectedContractId.HasValue
                && transaction.ProfessionalLicenseContractId
                    != expectedContractId)
                return Fail(
                    "الحركة غير مرتبطة بعقد الترخيص المتوقع؛ اربطها بالعقد أولًا من مسار الحسابات.");

            var links = (existingLinks
                ?? Enumerable.Empty<LicenseFeeFinancialLink>()).ToList();
            var sourceKey = SourceKeyFor(instance.CaseReference, fee.Code);
            var same = links.FirstOrDefault(
                l => l.TransactionId == transaction.ID);
            if (same is not null)
            {
                return string.Equals(
                        same.SourceKey, sourceKey,
                        StringComparison.OrdinalIgnoreCase)
                    ? new LicenseFeeLinkResult(
                        true, true, same,
                        "الحركة مرتبطة بهذا الرسم أصلًا؛ لم تُحتسب مرتين.")
                    : Fail(
                        $"الحركة مرتبطة أصلًا بـ«{same.SourceKey}»؛ "
                        + "الحركة الواحدة لا تُحتسب لرسمين.");
            }

            var linkedTotal = links
                .Where(l => string.Equals(
                    l.SourceKey, sourceKey,
                    StringComparison.OrdinalIgnoreCase))
                .Sum(l => l.Amount);
            if (linkedTotal + transaction.Amount > fee.Template.Amount)
                return Fail(
                    $"ربط الحركة ({transaction.Amount:N2}) يتجاوز مبلغ "
                    + $"الرسم «{fee.Template.TitleAr}» "
                    + $"({fee.Template.Amount:N2})؛ راجع المبلغ أو الرسم.");

            var link = new LicenseFeeFinancialLink(
                sourceKey,
                instance.CaseReference,
                fee.Code,
                transaction.ID,
                transaction.Amount,
                Classify(fee.Template.Kind),
                transaction.ProfessionalLicenseContractId);
            return new LicenseFeeLinkResult(
                true, false, link,
                $"رُبطت الحركة {transaction.ID} برسم "
                + $"«{fee.Template.TitleAr}» بمفتاح {sourceKey}.");
        }

        /// <summary>
        /// مطابقة كل رسوم المعاملة بروابطها المالية وخطة تسجيل
        /// ما لم يُربط. روابط لمعاملة/رسم آخر، وحركة مكررة في
        /// أكثر من رابط، وفائض مرتبط عن مسدد المعاملة: كلها
        /// مشاكل معلنة، ولا يُسوّى أي فرق صامتًا.
        /// </summary>
        public static LicenseFinancialReconciliation Reconcile(
            LicenseCaseInstance instance,
            IEnumerable<LicenseFeeFinancialLink>? links)
        {
            if (instance is null)
                throw new ArgumentNullException(nameof(instance));
            var all = (links
                ?? Enumerable.Empty<LicenseFeeFinancialLink>()).ToList();
            var issues = new List<string>();

            foreach (var dup in all
                         .GroupBy(l => l.TransactionId)
                         .Where(g => g.Count() > 1))
                issues.Add(
                    $"الحركة {dup.Key} مرتبطة {dup.Count()} مرات؛ "
                    + "ازدواج احتساب يجب فكّه قبل الاعتماد.");

            var mine = new List<LicenseFeeFinancialLink>();
            foreach (var link in all)
            {
                if (!string.Equals(
                        link.CaseReference, instance.CaseReference,
                        StringComparison.OrdinalIgnoreCase))
                    continue; // رابط معاملة أخرى: ليس من هذه المطابقة
                if (instance.FindFee(link.FeeCode) is null)
                {
                    issues.Add(
                        $"رابط لرسم لا تعرفه المعاملة: {link.FeeCode} "
                        + $"(حركة {link.TransactionId}).");
                    continue;
                }
                mine.Add(link);
            }

            var fees = new List<LicenseFeeReconciliation>();
            var plan = new List<LicenseFeePostingPlanLine>();
            foreach (var fee in instance.Fees)
            {
                var sourceKey = SourceKeyFor(
                    instance.CaseReference, fee.Code);
                var linked = mine
                    .Where(l => string.Equals(
                        l.FeeCode, fee.Code,
                        StringComparison.OrdinalIgnoreCase))
                    .Sum(l => l.Amount);
                var moneyClass = Classify(fee.Template.Kind);
                var row = new LicenseFeeReconciliation(
                    fee.Code, sourceKey, moneyClass,
                    fee.Template.Amount, fee.PaidAmount,
                    linked, fee.Outstanding);
                fees.Add(row);

                if (row.UnlinkedPaid > 0m)
                {
                    plan.Add(new LicenseFeePostingPlanLine(
                        sourceKey, fee.Code, row.UnlinkedPaid,
                        moneyClass == LicenseFeeMoneyClass.OfficeIncome,
                        moneyClass == LicenseFeeMoneyClass.OfficeIncome
                            ? $"أتعاب مكتب — {fee.Template.TitleAr} "
                              + $"({sourceKey})"
                            : $"أمانة رسوم — {fee.Template.TitleAr}، "
                              + $"ليست أتعاب مكتب ({sourceKey})"));
                }
                else if (row.UnlinkedPaid < 0m)
                {
                    issues.Add(
                        $"رسم «{fee.Template.TitleAr}»: المرتبط ماليًا "
                        + $"({linked:N2}) أكبر من مسدد المعاملة "
                        + $"({fee.PaidAmount:N2})؛ سجّل السداد في "
                        + "المعاملة أو فكّ الربط الزائد، ولا يُعدَّل رقم هنا.");
                }
            }

            return new LicenseFinancialReconciliation(
                fees.AsReadOnly(), plan.AsReadOnly(),
                issues.AsReadOnly());
        }

        private static LicenseFeeLinkResult Fail(string messageAr) =>
            new(false, false, null, messageAr);
    }
}
