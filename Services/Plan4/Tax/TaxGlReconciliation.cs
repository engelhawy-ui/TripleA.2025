using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.Tax
{
    /// <summary>
    /// خطة 4 — مهمة 70: مطابقة الضرائب التشغيلية مع GL.
    /// تقرير الفترة الضريبي (أكواد مؤرخة بنسب مدخلة صراحة،
    /// بلا أي نسبة مخترعة هنا أيضًا) يُقارن بحركة حسابات GL
    /// المرحّلة داخل الفترة نفسها، دلوًا بدلو. ربط كل دلو
    /// بحسابه قرار محاسب صريح يمرّره المستدعي؛ لا كود حساب
    /// افتراضي ولا تخمين من اسم الحساب.
    ///
    /// قيود التسوية/السداد داخل الفترة (دفع مستحق فترة سابقة
    /// مثلًا) ليست استحقاق الفترة، فتُستبعد بمعرّفات صريحة
    /// وتظهر منفصلة؛ بلا استبعادها ستظهر فروق كاذبة. المسودات
    /// لا تدخل GL أصلًا: تُستبعد من المبالغ وتُذكر، ووجودها
    /// يمنع «المطابقة الكاملة» ولو تساوت المبالغ المرحّلة.
    /// الأصل المعكوس وقيد عكسه يدخلان معًا فيصفران داخل
    /// الفترة، وعكس في فترة لاحقة يظهر في فترته هو.
    /// المطابقة على مستوى الدلو لا الكود الضريبي، لأن سطر GL
    /// لا يحمل كودًا ضريبيًا؛ ادّعاء مطابقة بالكود بلا بُعد
    /// ضريبي على السطر سيكون اختراعًا.
    /// </summary>
    public enum TaxGlBucket
    {
        VatOutput = 0,
        VatInputRecoverable = 1,
        VatInputNonRecoverable = 2,
        Withholding = 3
    }

    /// <summary>
    /// ربط صريح من المحاسب: حساب GL لكل دلو ضريبي. الفراغ
    /// يعني «غير مربوط»؛ إن كان مبلغ الدلو في التقرير غير
    /// صفري والربط غائب فالمطابقة محجوبة بسبب ظاهر، وإن كان
    /// صفريًا مرّ الدلو بلا حساب مع وسمه غير مربوط.
    /// </summary>
    public sealed record TaxGlAccountMapping(
        string? VatOutputAccountCode = null,
        string? VatInputRecoverableAccountCode = null,
        string? VatInputNonRecoverableAccountCode = null,
        string? WithholdingAccountCode = null)
    {
        public string? AccountCodeOf(TaxGlBucket bucket) => bucket switch
        {
            TaxGlBucket.VatOutput => Clean(VatOutputAccountCode),
            TaxGlBucket.VatInputRecoverable =>
                Clean(VatInputRecoverableAccountCode),
            TaxGlBucket.VatInputNonRecoverable =>
                Clean(VatInputNonRecoverableAccountCode),
            TaxGlBucket.Withholding => Clean(WithholdingAccountCode),
            _ => null
        };

        private static string? Clean(string? code) =>
            string.IsNullOrWhiteSpace(code) ? null : code.Trim();
    }

    /// <summary>نتيجة دلو واحد: التقرير مقابل حركة GL والفرق.</summary>
    public sealed record TaxGlBucketResult(
        TaxGlBucket Bucket,
        string BucketNameArabic,
        string? AccountCode,
        decimal ReportAmount,
        decimal GlMovement,
        decimal Variance,
        IReadOnlyList<string> ContributingEntryIds,
        IReadOnlyList<string> SettlementEntryIds,
        decimal SettlementMovement)
    {
        public bool IsMapped => AccountCode != null;
        public bool IsMatched => IsMapped || ReportAmount == 0m
            ? Variance == 0m
            : false;
    }

    /// <summary>
    /// حصيلة مطابقة فترة كاملة. IsAmountMatched تساوي
    /// المبالغ دلوًا بدلو؛ IsFullyReconciled تضيف غياب
    /// الموانع ومسودات معلّقة تمس حسابات مربوطة.
    /// NetVatGlMovement مشتق من دلوَي المخرجات والمدخلات
    /// القابلة للخصم في GL لمقارنته بصافي التقرير.
    /// </summary>
    public sealed record TaxGlReconciliationResult(
        DateOnly From,
        DateOnly To,
        IReadOnlyList<TaxGlBucketResult> Buckets,
        IReadOnlyList<string> Blockers,
        IReadOnlyList<string> PendingDraftEntryIds,
        int ExcludedOutsidePeriodCount,
        decimal NetVatReport,
        decimal NetVatGlMovement,
        decimal NetVatVariance)
    {
        public bool IsAmountMatched =>
            Blockers.Count == 0 && Buckets.All(b => b.IsMatched);

        public bool IsFullyReconciled =>
            IsAmountMatched && PendingDraftEntryIds.Count == 0;
    }

    public static class TaxGlReconciliation
    {
        /// <summary>
        /// ربط الدليل المقترح المعلن في شجرة الحسابات نفسها:
        /// مخرجات 2109، مدخلات قابلة للخصم 1112، خصم منبع
        /// 2110. المدخلات غير القابلة للخصم تبقى بلا ربط
        /// عمدًا: حسابها مصروف يختاره المحاسب، وغياب الربط
        /// مع مبلغ غير صفري مانع ظاهر لا مطابقة مخترعة.
        /// </summary>
        public static TaxGlAccountMapping DefaultChartMapping =>
            new TaxGlAccountMapping(
                VatOutputAccountCode: "2109",
                VatInputRecoverableAccountCode: "1112",
                VatInputNonRecoverableAccountCode: null,
                WithholdingAccountCode: "2110");

        public static string BucketNameArabic(TaxGlBucket bucket) =>
            bucket switch
            {
                TaxGlBucket.VatOutput => "قيمة مضافة — مخرجات",
                TaxGlBucket.VatInputRecoverable =>
                    "قيمة مضافة — مدخلات قابلة للخصم",
                TaxGlBucket.VatInputNonRecoverable =>
                    "قيمة مضافة — مدخلات غير قابلة للخصم",
                TaxGlBucket.Withholding => "خصم من المنبع",
                _ => "دلو ضريبي غير معروف"
            };

        /// <summary>
        /// الجانب الطبيعي لحركة الاستحقاق: المخرجات وخصم
        /// المنبع التزام دائن، والمدخلات بنوعيها أصل/مصروف
        /// مدين. الإشعار الدائن السالب في التقرير يقابله في
        /// GL حركة عكس الجانب الطبيعي بنفس الإشارة.
        /// </summary>
        public static GlBalanceSide AccrualSide(TaxGlBucket bucket) =>
            bucket is TaxGlBucket.VatOutput or TaxGlBucket.Withholding
                ? GlBalanceSide.Credit
                : GlBalanceSide.Debit;

        /// <summary>
        /// موجة 2 (69-75): معرّفات قيود التسوية/السداد
        /// المستبعدة من استحقاق الفترة كما يدخلها المحاسب
        /// صراحة (فواصل/أسطر/مسافات)؛ الفراغ يعني لا
        /// استبعاد، والتكرار يُدمج بلا ازدواج.
        /// </summary>
        public static IReadOnlyList<string>
            ParseSettlementEntryIds(string? text) =>
            (text ?? string.Empty)
                .Split(
                    new[] { ',', '،', ';', '؛', '\n', '\r', '\t', ' ' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Select(id => id.Trim())
                .Where(id => id.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();

        public static TaxGlReconciliationResult Reconcile(
            TaxPeriodReport report,
            IReadOnlyList<GlJournalEntry> glEntries,
            TaxGlAccountMapping mapping,
            IReadOnlyCollection<string>? settlementEntryIds = null,
            GlChartOfAccounts? chart = null)
        {
            if (report == null)
                throw new ArgumentNullException(nameof(report));
            if (glEntries == null)
                throw new ArgumentNullException(nameof(glEntries));
            if (mapping == null)
                throw new ArgumentNullException(nameof(mapping));

            var blockers = new List<string>();
            if (!report.IsValid)
                blockers.Add(
                    "تقرير الفترة الضريبي غير صالح فلا يُطابَق: "
                    + string.Join(" ", report.Errors));

            var buckets = Enum.GetValues<TaxGlBucket>();
            var accountOf = buckets.ToDictionary(
                b => b, b => mapping.AccountCodeOf(b));

            // حساب واحد لدلوين يخفي الفرق بالتصفية بينهما.
            foreach (var group in accountOf
                         .Where(p => p.Value != null)
                         .GroupBy(p => p.Value!, StringComparer.Ordinal)
                         .Where(g => g.Count() > 1))
                blockers.Add(
                    $"الحساب {group.Key} مربوط بأكثر من دلو ضريبي ("
                    + string.Join("، ", group.Select(
                        p => BucketNameArabic(p.Key)))
                    + ")؛ التصفيّة بين الدلاء تخفي الفروق.");

            foreach (var bucket in buckets)
            {
                decimal amount = ReportAmount(report, bucket);
                string? code = accountOf[bucket];
                if (code == null && amount != 0m)
                    blockers.Add(
                        $"دلو «{BucketNameArabic(bucket)}» بمبلغ "
                        + $"{amount:0.00} في التقرير وبلا حساب GL "
                        + "مربوط صراحة؛ لا تُخترع مطابقة.");
                if (code != null && chart != null)
                {
                    var account = chart.Find(code);
                    if (account == null)
                        blockers.Add(
                            $"حساب دلو «{BucketNameArabic(bucket)}» "
                            + $"({code}) غير موجود في شجرة الحسابات.");
                    else if (!account.IsPostable || !account.IsActive)
                        blockers.Add(
                            $"حساب دلو «{BucketNameArabic(bucket)}» "
                            + $"({code}) تجميعي أو موقوف؛ الربط يجب "
                            + "أن يكون بحساب ورقة نشط.");
                    else if (bucket
                             == TaxGlBucket.VatInputNonRecoverable
                             && account.Type != GlAccountType.Expense)
                        // موجة 2 (69-75): غير القابلة للخصم
                        // مصروف؛ اختيار حساب أصل/التزام لها
                        // خطأ ربط ظاهر لا مطابقة صامتة.
                        blockers.Add(
                            $"حساب دلو «{BucketNameArabic(bucket)}» "
                            + $"({code}) ليس حساب مصروف؛ اختر "
                            + "حساب مصروف ورقة نشطًا صراحة.");
                }
            }

            var settlementIds = new HashSet<string>(
                (settlementEntryIds ?? Array.Empty<string>())
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id.Trim()),
                StringComparer.Ordinal);

            var inPeriod = new List<GlJournalEntry>();
            int outside = 0;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in glEntries)
            {
                if (entry == null)
                {
                    blockers.Add("يوجد قيد GL فارغ في مدخلات المطابقة.");
                    continue;
                }
                if (!seenIds.Add(entry.Id))
                    blockers.Add(
                        $"قيد GL مكرر المعرّف في المدخلات: {entry.Id}؛ "
                        + "تكراره يضاعف الحركة.");
                if (entry.Date < report.From || entry.Date > report.To)
                {
                    outside++;
                    continue;
                }
                inPeriod.Add(entry);
                if (entry.Status != GlEntryStatus.Draft
                    && !entry.IsBalanced)
                    blockers.Add(
                        $"قيد GL المرحّل {entry.Id} غير متوازن؛ "
                        + "لا مطابقة فوق دفتر مختل.");
            }

            foreach (string id in settlementIds)
                if (!inPeriod.Any(e =>
                        e.Status != GlEntryStatus.Draft
                        && string.Equals(e.Id, id,
                            StringComparison.Ordinal)))
                    blockers.Add(
                        $"قيد التسوية المستبعد {id} ليس قيدًا "
                        + "مرحّلًا داخل الفترة في قيود GL المعطاة؛ "
                        + "الاستبعاد بلا قيد خطأ إدخال لا يُبتلع.");

            var mappedCodes = new HashSet<string>(
                accountOf.Values.Where(c => c != null)!,
                StringComparer.Ordinal);
            var pendingDrafts = inPeriod
                .Where(e => e.Status == GlEntryStatus.Draft
                    && e.Lines.Any(l => mappedCodes.Contains(
                        l.AccountCode.Trim())))
                .Select(e => e.Id)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

            var posted = inPeriod
                .Where(e => e.Status != GlEntryStatus.Draft)
                .ToList();

            var results = new List<TaxGlBucketResult>();
            foreach (var bucket in buckets)
            {
                string? code = accountOf[bucket];
                decimal reportAmount = ReportAmount(report, bucket);
                decimal movement = 0m;
                decimal settlementMovement = 0m;
                var contributing = new List<string>();
                var settlements = new List<string>();
                if (code != null)
                {
                    foreach (var entry in posted
                                 .OrderBy(e => e.Date)
                                 .ThenBy(e => e.Id,
                                     StringComparer.Ordinal))
                    {
                        decimal signed = entry.Lines
                            .Where(l => string.Equals(
                                l.AccountCode.Trim(), code,
                                StringComparison.Ordinal))
                            .Sum(l => AccrualSide(bucket)
                                      == GlBalanceSide.Credit
                                ? l.Credit - l.Debit
                                : l.Debit - l.Credit);
                        if (signed == 0m
                            && !entry.Lines.Any(l => string.Equals(
                                l.AccountCode.Trim(), code,
                                StringComparison.Ordinal)))
                            continue;
                        if (settlementIds.Contains(entry.Id))
                        {
                            settlementMovement += signed;
                            settlements.Add(entry.Id);
                        }
                        else
                        {
                            movement += signed;
                            contributing.Add(entry.Id);
                        }
                    }
                }
                movement = Plan4TaxMoney.Round2(movement);
                settlementMovement =
                    Plan4TaxMoney.Round2(settlementMovement);
                results.Add(new TaxGlBucketResult(
                    bucket, BucketNameArabic(bucket), code,
                    Plan4TaxMoney.Round2(reportAmount), movement,
                    Plan4TaxMoney.Round2(movement - reportAmount),
                    contributing, settlements, settlementMovement));
            }

            decimal netGl = Plan4TaxMoney.Round2(
                results.Single(b => b.Bucket == TaxGlBucket.VatOutput)
                    .GlMovement
                - results.Single(b =>
                        b.Bucket == TaxGlBucket.VatInputRecoverable)
                    .GlMovement);

            return new TaxGlReconciliationResult(
                report.From, report.To, results, blockers,
                pendingDrafts, outside,
                Plan4TaxMoney.Round2(report.NetVat), netGl,
                Plan4TaxMoney.Round2(netGl - report.NetVat));
        }

        private static decimal ReportAmount(
            TaxPeriodReport report, TaxGlBucket bucket) => bucket switch
        {
            TaxGlBucket.VatOutput => report.VatOutputTax,
            TaxGlBucket.VatInputRecoverable =>
                report.VatInputTaxRecoverable,
            TaxGlBucket.VatInputNonRecoverable =>
                report.VatInputTaxNonRecoverable,
            TaxGlBucket.Withholding => report.WithholdingTotal,
            _ => 0m
        };
    }
}
