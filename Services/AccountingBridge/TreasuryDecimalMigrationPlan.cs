using SimpleAccountingAppNew.Services.PlatformReliability;

namespace SimpleAccountingAppNew.Services.AccountingBridge
{
    /// <summary>حكم جاهزية ترحيل عمود خزينة REAL إلى decimal مضبوط.</summary>
    public enum TreasuryDecimalVerdict
    {
        /// <summary>كل القيم بقرشين تمامًا: التحويل لا يغيّر أي رقم.</summary>
        ExactNoChange,
        /// <summary>كسور دون القرش موجودة وفرق التقريب مفسَّر ومحدود.</summary>
        ExplainedRoundingDelta,
        /// <summary>مانع: صفوف غير رقمية أو فرق غير مفسَّر — لا ترحيل.</summary>
        Blocked
    }

    /// <summary>مبلغ خزينة واحد بوسم حسابه كما هو مسجل.</summary>
    public sealed record TreasuryAmountSample(string AccountLabel, decimal Amount);

    /// <summary>تفصيل حساب واحد قبل التحويل وبعده (تقريب قرشين AwayFromZero).</summary>
    public sealed record TreasuryAccountDecimalDelta(
        string AccountLabel,
        int RowCount,
        int SubPiastreRowCount,
        decimal TotalBefore,
        decimal TotalAfterRounding,
        decimal Delta);

    /// <summary>تحليل ما قبل الترحيل: قراءة فقط، لا تحويل ولا كتابة.</summary>
    public sealed record TreasuryDecimalAnalysis(
        TreasuryDecimalVerdict Verdict,
        int RowCount,
        int SubPiastreRowCount,
        decimal MaxSubPiastreDrift,
        decimal TotalBefore,
        decimal TotalAfterRounding,
        decimal TotalDelta,
        decimal ExplainedDeltaBound,
        IReadOnlyList<TreasuryAccountDecimalDelta> ByAccount,
        IReadOnlyList<string> ReasonsArabic);

    /// <summary>
    /// بوابات تنفيذ خطة decimal للخزينة. كلها قرارات/تحققات
    /// خارجية لا يملكها الكود: نسخة احتياطية موثقة ومجرَّبة
    /// الاستعادة، تحديث الجهازين معًا قبل أي مزامنة، إيقاف
    /// المزامنة أثناء الترحيل، نظافة بوابة الصفوف غير الرقمية
    /// (MoneyColumnAuditService)، مراجعة سند، واعتماد
    /// الباشمهندس على نافذة التنفيذ.
    /// </summary>
    public sealed record TreasuryDecimalGates(
        bool BackupVerifiedAndRestoreTested,
        bool BothDevicesOnSameVersion,
        bool SyncPausedDuringMigration,
        bool MoneyColumnAuditClean,
        bool SanadReviewedPlan,
        bool OwnerApprovedWindow);

    public sealed record TreasuryDecimalPlanDecision(
        bool Allowed,
        IReadOnlyList<string> BlockersArabic,
        IReadOnlyList<string> OrderedStepsArabic);

    /// <summary>
    /// خطة آمنة لترحيل TreasuryTransaction.Amount من REAL إلى
    /// تخزين decimal مضبوط — تحليل وبوابات وخطوات فقط. لا SQL،
    /// لا migration، لا تعديل كيان في هذه الطبقة: التنفيذ نفسه
    /// قرار خارجي لاحق بمراجعة سند (docs/ACCOUNTING-BRIDGE-9.md)،
    /// لأن نسخة برنامج قديمة على جهاز ثانٍ قد تعيد كتابة العمود
    /// REAL أو تفسّر النص خطأ، ولأن دمج المزامنة الثلاثي يقارن
    /// تمثيل الخلايا.
    /// </summary>
    public static class TreasuryDecimalMigrationPlan
    {
        /// <summary>حكم التخزين الحالي لعمود مبلغ الخزينة بمصنّف موجة 4.</summary>
        public static MoneyColumnFinding CurrentStorageFinding() =>
            DecimalMoneyColumnLogic.Classify(new MoneyColumnDescriptor(
                "TreasuryTransactions", "Amount",
                "decimal", "REAL", IsNullable: false));

        /// <summary>
        /// تحليل قيم مقروءة من نسخة/قاعدة (المستدعي يقرأ، هنا
        /// حساب فقط): عدّ كسور دون القرش، أكبر انحراف، وفرق
        /// التقريب لكل حساب وإجمالًا. الفرق «مفسَّر» فقط إن لم
        /// يتجاوز حدّ صفوف الكسر × نصف قرش — غير ذلك مانع.
        /// invalidRowCount من بوابة MoneyColumnAuditService.
        /// </summary>
        public static TreasuryDecimalAnalysis Analyze(
            IEnumerable<TreasuryAmountSample> samples,
            int invalidRowCount = 0)
        {
            var list = (samples ?? Array.Empty<TreasuryAmountSample>())
                .ToList();
            var reasons = new List<string>();

            static decimal Round2(decimal v) =>
                Math.Round(v, 2, MidpointRounding.AwayFromZero);
            static bool IsSubPiastre(decimal v) => Round2(v) != v;

            var byAccount = list
                .GroupBy(s => s.AccountLabel ?? string.Empty,
                    StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    decimal before = g.Sum(s => s.Amount);
                    decimal after = g.Sum(s => Round2(s.Amount));
                    return new TreasuryAccountDecimalDelta(
                        g.Key, g.Count(),
                        g.Count(s => IsSubPiastre(s.Amount)),
                        before, after, after - before);
                })
                .ToList();

            int subPiastre = list.Count(s => IsSubPiastre(s.Amount));
            decimal maxDrift = subPiastre == 0
                ? 0m
                : list.Where(s => IsSubPiastre(s.Amount))
                    .Max(s => Math.Abs(s.Amount - Round2(s.Amount)));
            decimal totalBefore = list.Sum(s => s.Amount);
            decimal totalAfter = list.Sum(s => Round2(s.Amount));
            decimal totalDelta = totalAfter - totalBefore;
            decimal bound = subPiastre * 0.005m;

            TreasuryDecimalVerdict verdict;
            if (invalidRowCount > 0)
            {
                verdict = TreasuryDecimalVerdict.Blocked;
                reasons.Add(
                    $"بوابة الصفوف غير الرقمية بها {invalidRowCount} صفًا — يُصلح من مصدره قبل أي ترحيل، لا تحويل صامت لصفر.");
            }
            else if (subPiastre == 0)
            {
                verdict = TreasuryDecimalVerdict.ExactNoChange;
                reasons.Add(
                    "كل المبالغ بقرشين تمامًا — التحويل لتخزين decimal لا يغيّر أي رقم.");
            }
            else if (Math.Abs(totalDelta) <= bound)
            {
                verdict = TreasuryDecimalVerdict.ExplainedRoundingDelta;
                reasons.Add(
                    $"{subPiastre} صفًا بكسر دون القرش (انحراف REAL)، أكبر انحراف {maxDrift:0.000000}، وفرق التقريب الإجمالي {totalDelta:0.00} داخل حدّ التفسير {bound:0.00} — يُعرض على الباشمهندس/سند قبل التنفيذ ولا يُبتلع صامتًا.");
            }
            else
            {
                verdict = TreasuryDecimalVerdict.Blocked;
                reasons.Add(
                    $"فرق التقريب {totalDelta:0.00} يتجاوز حدّ تفسير كسور دون القرش {bound:0.00} — بيانات مشكوك فيها، لا ترحيل.");
            }

            return new TreasuryDecimalAnalysis(
                verdict, list.Count, subPiastre, maxDrift,
                totalBefore, totalAfter, totalDelta, bound,
                byAccount, reasons);
        }

        /// <summary>خطوات التنفيذ المرتبة عند فتح البوابات (توثيق لا تنفيذ).</summary>
        public static IReadOnlyList<string> OrderedSteps { get; } = new[]
        {
            "1) تحليل قراءة فقط على نسخة: كسور دون القرش وفروق كل حساب (Analyze) وبوابة الصفوف غير الرقمية.",
            "2) نسخة احتياطية موثقة وتجربة استعادتها فعليًا قبل أي تعديل.",
            "3) إيقاف مزامنة Drive على الجهازين وتحديثهما معًا لنفس الإصدار الحامل للترحيل — لا جهاز قديم يقرأ العمود الجديد.",
            "4) migration إعادة بناء جدول الخزينة بعمود TEXT (افتراضي EF لـdecimal في SQLite — لا decimal(18,2) فألفته NUMERIC وتخزينه REAL فعليًا) وتحويل بتقريب قرشين AwayFromZero، في معاملة واحدة. numeric(18,2) هدف PostgreSQL فقط.",
            "5) تحقق بعدي: رصيد الخزينة الرسمي وتفصيل العهد قبل/بعد متطابقان أو الفرق هو المفسَّر في الخطوة 1 حرفيًا.",
            "6) اختبار دمج مزامنة ثلاثي بصفوف خزينة معدّلة على الطرفين قبل إعادة تشغيل المزامنة الحية.",
            "7) راتبا الموظف (decimal في الكود، REAL في التخزين) ترحيل منفصل بقرار سند — لا خلط صامت في نفس الخطوة.",
            "8) رجوع عند أي فشل: استعادة نسخة ما قبل الترحيل كاملة، لا إصلاح جزئي على قاعدة حية.",
        };

        /// <summary>قرار التنفيذ: تحليل غير محظور + كل البوابات مفتوحة.</summary>
        public static TreasuryDecimalPlanDecision Evaluate(
            TreasuryDecimalAnalysis analysis,
            TreasuryDecimalGates gates)
        {
            ArgumentNullException.ThrowIfNull(analysis);
            ArgumentNullException.ThrowIfNull(gates);
            var blockers = new List<string>();

            if (analysis.Verdict == TreasuryDecimalVerdict.Blocked)
                blockers.AddRange(analysis.ReasonsArabic);
            if (!gates.BackupVerifiedAndRestoreTested)
                blockers.Add("لا نسخة احتياطية موثقة مجرَّبة الاستعادة بعد.");
            if (!gates.BothDevicesOnSameVersion)
                blockers.Add("الجهازان ليسا على نفس الإصدار — نسخة قديمة قد تعيد كتابة العمود REAL.");
            if (!gates.SyncPausedDuringMigration)
                blockers.Add("المزامنة غير موقوفة أثناء الترحيل.");
            if (!gates.MoneyColumnAuditClean)
                blockers.Add("بوابة الصفوف غير الرقمية غير نظيفة أو لم تُشغَّل.");
            if (!gates.SanadReviewedPlan)
                blockers.Add("مراجعة سند على الخطة لم تتم.");
            if (!gates.OwnerApprovedWindow)
                blockers.Add("اعتماد الباشمهندس على نافذة التنفيذ لم يصدر.");

            return new TreasuryDecimalPlanDecision(
                blockers.Count == 0, blockers, OrderedSteps);
        }
    }
}
