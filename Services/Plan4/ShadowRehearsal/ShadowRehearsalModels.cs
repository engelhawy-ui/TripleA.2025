using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.ShadowRehearsal
{
    /// <summary>
    /// خطة 4 — نقطة 2: محاكاة إقفالات ظلية متتالية
    /// (Shadow Rehearsal / Parallel-Run Rehearsal).
    ///
    /// ما هذا وما ليس هذا — بصراحة كاملة:
    /// - هذا «تمرين» (rehearsal) على بيانات وهمية مولّدة
    ///   حتميًا بأحجام واقعية، يمرّرها في نفس مسار الظلي
    ///   الحقيقي (ShadowPostingBridge +
    ///   ExtendedShadowPostingRules + ShadowLedgerRunner)
    ///   ويقفل شهرًا بعد شهر مقابل «دفاتر تشغيلية» وهمية
    ///   مستقلة التجميع، ثم يحكم ببوابة خروج كمية ويجهّز
    ///   حزمة قطع افتتاحي جاهزة للتوقيع.
    /// - هذا ليس شهورًا حقيقية ولا يختصر زمن التشغيل
    ///   المتوازي الحقيقي: الشركات العالمية (SAP/Oracle/
    ///   NetSuite/Odoo — انظر docs/PLAN4-SHADOW-REHEARSAL.md)
    ///   تخرج من الـparallel run بعد إقفالات شهرية حقيقية
    ///   متتالية على بيانات حية، لا بعد محاكاة. قيمة
    ///   التمرين أنه يكشف عيوب التوجيه/الإقفال/المطابقة
    ///   قبل أن تبدأ الشهور الحقيقية، فيقضي زمنها في
    ///   الإثبات لا في اكتشاف أخطاء كان يمكن صيدها هنا.
    /// - لا بيانات حقيقية، لا قاعدة بيانات، لا تفعيل رسمي،
    ///   ولا توقيع يُخترع: حزمة القطع تخرج غير موقّعة
    ///   صراحة، وبناؤها الموقّع يمر ببوابات
    ///   <see cref="OpeningCutover"/> القائمة كما هي.
    /// </summary>

    /// <summary>
    /// حقن عطل مقصود لاختبار أن بوابة الخروج قادرة على
    /// قول «لا» — بوابة لا ترفض أبدًا ليست بوابة.
    /// الافتراضي <see cref="None"/> دائمًا.
    /// </summary>
    public enum ShadowRehearsalFault
    {
        None = 0,

        /// <summary>مستند تحصيل في آخر شهر يدخل الدفاتر التشغيلية ولا يصل الظلي.</summary>
        DropShadowDocumentInLastMonth = 1,

        /// <summary>انحراف مصرّح في لقطة آخر شهر التشغيلية (خزينة +1,250.00).</summary>
        OperationalSnapshotDriftInLastMonth = 2
    }

    /// <summary>
    /// خيارات التمرين. البذرة تجعل التشغيل حتميًا قابلًا
    /// لإعادة الإنتاج رقمًا برقم؛ تغييرها يغيّر البيانات
    /// الوهمية لا الحكم المتوقع. الحجم الافتراضي مكتب
    /// هندسي متوسط: عشرات العملاء/الموردين ومئات
    /// المستندات شهريًا بمبالغ بملايين الجنيهات إجمالًا.
    /// </summary>
    public sealed record ShadowRehearsalOptions(
        int Seed = 20261228,
        int StartYear = 2026,
        int StartMonth = 10,
        int Months = 3,
        int ScalePercent = 100,
        ShadowRehearsalFault Fault = ShadowRehearsalFault.None)
    {
        public static ShadowRehearsalOptions Default { get; } = new();

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (StartMonth is < 1 or > 12)
                errors.Add("شهر بداية التمرين غير صالح.");
            if (StartYear is < 2000 or > 2100)
                errors.Add("سنة بداية التمرين غير صالحة.");
            if (Months is < 1 or > 24)
                errors.Add(
                    "عدد شهور التمرين يجب أن يكون بين 1 و24؛ " +
                    "الخروج الحقيقي يحتاج إقفالات متتالية لا شهرًا واحدًا.");
            if (ScalePercent is < 10 or > 1000)
                errors.Add("نسبة حجم البيانات الوهمية بين 10% و1000%.");
            return errors;
        }
    }

    /// <summary>
    /// معايير خروج كمية مكتوبة قبل التشغيل — كما تشترط
    /// ممارسة الـparallel run العالمية: معايير خروج
    /// موقّعة سلفًا لا انطباع بعد النتيجة. الافتراضي
    /// صارم: فرق صفري تمامًا لكل حساب رقابي وخزينة
    /// (أشد من سماحيات النسب الشائعة 0.01%–0.1% لأن
    /// الظلي هنا يقرأ نفس المستندات؛ أي فرق عيب توجيه
    /// لا «فرق توقيت» مشروع)، وثلاثة إقفالات متتالية
    /// (الحد الأدنى العالمي إقفالان، والثالث يثبت أن
    /// الإصلاح صمد — وهو أيضًا حد
    /// <see cref="OfficialActivationGate.MinimumShadowMonths"/>
    /// زائد شهر إثبات).
    /// </summary>
    public sealed record ShadowRehearsalCriteria(
        int MinConsecutiveCloses = 3,
        decimal MaxAbsDifferencePerAccount = 0m,
        decimal MaxDifferencePercentOfTrialBalance = 0m,
        int MinDocumentsPerMonth = 400,
        decimal MinKindCoveragePercent = 100m,
        bool RequireSuspenseZero = true,
        bool RequireUnclassifiedZero = true,
        bool RequirePartyTieOutZero = true,
        bool RequireIdempotentRerun = true,
        bool RequireLatePostingRejected = true,
        bool RequireTreasuryNonNegative = true,
        bool RequireCutoverPackBalanced = true)
    {
        public static ShadowRehearsalCriteria Default { get; } = new();
    }

    /// <summary>حكم التمرين وحده — لا حكم تفعيل رسمي أبدًا.</summary>
    public enum ShadowRehearsalVerdict
    {
        /// <summary>التمرين ناجح: جاهز لبدء تشغيل متوازٍ حقيقي على بيانات حية.</summary>
        ReadyForRealParallelRun,

        /// <summary>التمرين كشف ما يمنع البدء؛ تُصلح الأسباب ويُعاد التمرين.</summary>
        NotReady,

        /// <summary>خيارات غير صالحة؛ لا تمرين أصلًا.</summary>
        InvalidOptions
    }

    /// <summary>
    /// سطر فرق لحساب واحد عند إقفال شهر: الظلي مقابل
    /// التشغيلي الوهمي، مع تصنيف الحساب (رقابي/خزينة/
    /// غيره) حتى يُقرأ التقرير بعيون المحاسب لا المبرمج.
    /// الفرق = الظلي − التشغيلي، موجب مدين.
    /// </summary>
    public sealed record ShadowRehearsalDifferenceLine(
        string AccountCode,
        string AccountNameAr,
        bool IsControl,
        GlSubledgerModule ControlModule,
        bool IsTreasury,
        decimal ShadowBalance,
        decimal OperationalBalance,
        decimal Difference)
    {
        public bool IsMatch => Difference == 0m;

        /// <summary>الفرق كنسبة من الرصيد التشغيلي؛ غائب عند صفر تشغيلي.</summary>
        public decimal? DifferencePercentOfOperational =>
            OperationalBalance == 0m
                ? null
                : Math.Abs(Difference) / Math.Abs(OperationalBalance) * 100m;
    }

    /// <summary>
    /// مطابقة دفتر مساعد برقابيّه (Subledger-to-GL tie-out):
    /// مجموع أرصدة الأطراف في الدفاتر التشغيلية الوهمية
    /// مقابل رصيد الحساب الرقابي في الظلي. هذه المطابقة
    /// التي توقّع عليها الشركات عند كل إقفال متوازٍ،
    /// لا مجرد تساوي إجمالي الحساب.
    /// </summary>
    public sealed record ShadowRehearsalPartyTieOut(
        string AccountCode,
        string AccountNameAr,
        int LegacyPartyCount,
        int ShadowPartyCount,
        decimal LegacyPartyTotal,
        decimal ShadowControlBalance,
        decimal Difference)
    {
        public bool IsMatch => Difference == 0m;
    }

    /// <summary>نتيجة شهر تمرين واحد كاملة بأرقامها.</summary>
    public sealed record ShadowRehearsalMonthResult(
        int Year,
        int Month,
        int DocumentsGenerated,
        int EntriesPosted,
        int ConversionErrors,
        int IngestConflicts,
        int IngestRejected,
        IReadOnlyDictionary<string, int> DocumentsByKind,
        ShadowMonthClose Close,
        IReadOnlyList<ShadowRehearsalDifferenceLine> Differences,
        IReadOnlyList<ShadowRehearsalPartyTieOut> PartyTieOuts,
        decimal TrialBalanceDebitTotal,
        decimal TrialBalanceNet,
        decimal TreasuryCash,
        decimal TreasuryBank,
        decimal TreasuryWallet)
    {
        public string Label =>
            Year.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "-" + Month.ToString("00",
                System.Globalization.CultureInfo.InvariantCulture);

        public int DifferenceCount =>
            Differences.Count(d => !d.IsMatch);

        public decimal MaxAbsDifference => Differences.Count == 0
            ? 0m
            : Differences.Max(d => Math.Abs(d.Difference));

        public decimal MaxAbsPartyTieOutDifference =>
            PartyTieOuts.Count == 0
                ? 0m
                : PartyTieOuts.Max(t => Math.Abs(t.Difference));
    }

    /// <summary>
    /// سطر بوابة خروج واحد: معيار مكتوب، حدّه، فعليّه،
    /// وحكمه ودليله. البوابة كلها هذه السطور؛ لا حكم
    /// إجمالي بلا تفصيل قابل للمراجعة والتوقيع.
    /// </summary>
    public sealed record ShadowRehearsalGateCheck(
        string Code,
        string LabelAr,
        string Threshold,
        string Actual,
        bool Passed,
        string EvidenceAr);

    /// <summary>بند قائمة قطع (cutover checklist) بحالته الصريحة.</summary>
    public sealed record ShadowRehearsalChecklistItem(
        string Code,
        string LabelAr,
        string OwnerAr,
        string StatusAr,
        string EvidenceAr);

    /// <summary>
    /// حزمة قطع افتتاحي جاهزة للتوقيع — وغير موقّعة.
    /// الأرصدة بعد ترحيل نتيجة الفترة لأرباح مرحّلة
    /// (Balance Carryforward على طريقة SAP: حسابات
    /// الميزانية كما هي، وقوائم الدخل تُصفَّر في
    /// الأرباح المرحّلة)، لكل رصيد مستند مصدره وبُعد
    /// طرفه، والوسيط 3107 صفر، والمجموع متوازن.
    /// التوقيع والمراجعة وحسم الخزينة الحقيقية بوابات
    /// بشرية تبقى مفتوحة في <see cref="RealCutoverBlockers"/>.
    /// </summary>
    public sealed record ShadowRehearsalCutoverPack(
        DateOnly CutoverDate,
        IReadOnlyList<OpeningBalanceLine> OpeningBalances,
        decimal TotalDebit,
        decimal TotalCredit,
        decimal SuspenseAfter,
        decimal PeriodResultCarriedToRetained,
        string Fingerprint,
        IReadOnlyList<ShadowRehearsalChecklistItem> Checklist,
        IReadOnlyList<string> RealCutoverBlockers,
        bool IsSigned)
    {
        public bool IsBalanced =>
            TotalDebit == TotalCredit && TotalDebit > 0m
            && SuspenseAfter == 0m;
    }

    /// <summary>نتيجة التمرين كاملة.</summary>
    public sealed record ShadowRehearsalResult(
        ShadowRehearsalOptions Options,
        ShadowRehearsalCriteria Criteria,
        ShadowRehearsalVerdict Verdict,
        IReadOnlyList<string> OptionErrors,
        IReadOnlyList<OpeningBalanceLine> OpeningBalances,
        IReadOnlyList<ShadowRehearsalMonthResult> Months,
        IReadOnlyList<ShadowRehearsalGateCheck> GateChecks,
        ShadowRehearsalCutoverPack? CutoverPack,
        int TotalDocuments,
        int TotalEntriesPosted,
        decimal TotalTurnover,
        int KindsExercised,
        int KindsTotal,
        int IdempotentRerunSkipped,
        int IdempotentRerunPosted,
        bool LatePostingRejected,
        string? FaultInjectedAr,
        string Fingerprint)
    {
        /// <summary>
        /// تسمية إلزامية لا تُحذف من أي عرض للنتيجة:
        /// تمرين وهمي، لا شهور حقيقية.
        /// </summary>
        public const string RehearsalLabelAr =
            "تمرين محاكاة (REHEARSAL) على بيانات وهمية مولّدة — " +
            "ليس شهورًا حقيقية ولا بديلًا عن التشغيل المتوازي " +
            "على بيانات المكتب الحية.";

        public int ConsecutiveCloses
        {
            get
            {
                int count = 0;
                foreach (var month in Months)
                {
                    if (!month.Close.IsClosed) break;
                    count++;
                }
                return count;
            }
        }

        public bool IsReady =>
            Verdict == ShadowRehearsalVerdict.ReadyForRealParallelRun;
    }
}
