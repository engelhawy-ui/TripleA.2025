
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 47 (تكملة): قواعد ترحيل مؤرخة النسخة
    /// للمستندات التي لم يغطها جسر الحركات الأساسي
    /// (<see cref="ShadowPostingBridge"/>): تمريري/أمانة،
    /// عهدة موظف (صرف/تسوية/رد)، رواتب (استحقاق ملخص/سداد)،
    /// شركاء (مساهمة/مسحوبات/نصيب ربح)، واتحاد ملاك
    /// (مطالبة/إيصال/مصروف صندوق/أتعاب إدارة الجسر الوحيد
    /// لإيراد المكتب). الأتعاب والمقدم وBOQ والاحتجاز في
    /// الجسر الأساسي أصلًا ولا تُكرر هنا.
    ///
    /// كل قاعدة مؤرخة (من/إلى غير شاملة) فتغيير التوجيه
    /// مستقبلًا لا يعيد كتابة الماضي، ورقم القيد ومفتاح عدم
    /// التكرار مشتقان من مرجع المستند (SH-…) فإعادة
    /// التشغيل بنفس المدخلات تنتج نفس القيد بلا ازدواج
    /// (يحرسه ShadowRerunPlanner ومستودع الحفظ). ظلي فقط:
    /// لا تفعيل رسمي ولا مساس برقم تشغيلي، واعتماد معالجة
    /// التمريري/العهدة قرار محاسبي موقّع (مهمة 3) قبل أن
    /// يقرأ المحول التشغيلي مصادرهما تلقائيًا.
    /// </summary>
    public enum ExtendedShadowKind
    {
        PassThroughReceipt,     // قبض تمريري: مدين نقد/دائن أمانات 2106
        PassThroughPayment,     // صرف تمريري: مدين أمانات/دائن نقد
        CustodyIssue,           // صرف عهدة: مدين عهد رقابي 1104/دائن نقد
        CustodySettlement,      // تسوية عهدة بمصروف: مدين مصروف/دائن عهد
        CustodyReturn,          // رد عهدة نقدًا: مدين نقد/دائن عهد
        PayrollAccrual,         // استحقاق: مدين رواتب/دائن مستحقات
        PayrollPayment,         // سداد صافي/استقطاع: مدين مستحق/دائن نقد
        PartnerContribution,    // مساهمة: مدين نقد/دائن رأس مال رقابي
        PartnerDrawings,        // مسحوبات: مدين جارٍ رقابي/دائن نقد
        PartnerProfitShare,     // نصيب ربح: مدين توزيعات/دائن جارٍ
        OwnersUnionCharge,      // مطالبة: مدين مطالبات رقابي/دائن التزام صناديق
        OwnersUnionReceipt,     // إيصال: مدين نقد صناديق رقابي/دائن مطالبات
        OwnersUnionExpense,     // مصروف صندوق: مدين التزام صناديق/دائن نقد صناديق
        OwnersManagementFee     // أتعاب إدارة: مدين التزام صناديق/دائن إيراد 4105
    }

    /// <summary>
    /// قاعدة مؤرخة لنوع مستند واحد. حسابات قناة النقد
    /// واستقطاعات الرواتب جزء من نسخة القاعدة نفسها، فتغيير
    /// أي توجيه مستقبلًا نسخة مؤرخة جديدة لا ثابت مخفي في
    /// كود التحويل يعيد كتابة الماضي.
    /// </summary>
    public sealed record ExtendedShadowRule(
        ExtendedShadowKind Kind,
        DateOnly EffectiveFrom,
        string DebitAccountCode,
        string CreditAccountCode,
        DateOnly? EffectiveTo = null,
        string CashAccountCode = "1101",
        string BankAccountCode = "1102",
        string WalletAccountCode = "1108",
        string? PayrollDeductionsAccountCode = null)
    {
        public bool IsEffectiveOn(DateOnly date) =>
            date >= EffectiveFrom
            && (!EffectiveTo.HasValue || date < EffectiveTo.Value);
    }

    /// <summary>
    /// مستند واحد للتحويل: مرجع مصدره هو هوية القيد،
    /// والمبلغ الأساسي، ومكونات الرواتب عند الاستحقاق
    /// (إجمالي = صافي + استقطاعات تمامًا)، وقناة النقد،
    /// ومراجع الأبعاد التي تفرضها حسابات القاعدة.
    /// </summary>
    public sealed record ExtendedShadowDocument(
        ExtendedShadowKind Kind,
        string SourceRef,
        DateOnly Date,
        decimal Amount,
        ShadowCashChannel Channel = ShadowCashChannel.Cash,
        GlDimensions? Dimensions = null,
        decimal? PayrollNet = null,
        decimal? PayrollDeductions = null,
        string? CounterAccountCode = null,
        string? Description = null);

    public sealed record ExtendedShadowResult(
        GlJournalEntry? Entry,
        string IdempotencyKey,
        IReadOnlyList<string> Errors)
    {
        public bool Success => Entry is not null && Errors.Count == 0;
    }

    public sealed class ExtendedShadowPostingRules
    {
        private readonly GlChartOfAccounts _chart;
        private readonly IReadOnlyList<ExtendedShadowRule> _rules;

        private ExtendedShadowPostingRules(
            GlChartOfAccounts chart,
            IReadOnlyList<ExtendedShadowRule> rules)
        {
            _chart = chart;
            _rules = rules;
        }

        /// <summary>قواعد مقترحة على الدليل المقترح من تاريخ مصرّح.</summary>
        public static ExtendedShadowPostingRules DefaultProposed(
            DateOnly effectiveFrom) =>
            Create(GlChartOfAccounts.DefaultProposedChart(),
                DefaultRules(effectiveFrom));

        public static IReadOnlyList<ExtendedShadowRule> DefaultRules(
            DateOnly from) => new[]
        {
            Rule(ExtendedShadowKind.PassThroughReceipt, from, "1101", "2106"),
            Rule(ExtendedShadowKind.PassThroughPayment, from, "2106", "1101"),
            Rule(ExtendedShadowKind.CustodyIssue, from, "1104", "1101"),
            Rule(ExtendedShadowKind.CustodySettlement, from, "5107", "1104"),
            Rule(ExtendedShadowKind.CustodyReturn, from, "1101", "1104"),
            new ExtendedShadowRule(
                ExtendedShadowKind.PayrollAccrual, from,
                "5101", "2103",
                PayrollDeductionsAccountCode: "2107"),
            Rule(ExtendedShadowKind.PayrollPayment, from, "2103", "1101"),
            Rule(ExtendedShadowKind.PartnerContribution, from, "1101", "3104"),
            Rule(ExtendedShadowKind.PartnerDrawings, from, "3105", "1101"),
            Rule(ExtendedShadowKind.PartnerProfitShare, from, "3106", "3105"),
            Rule(ExtendedShadowKind.OwnersUnionCharge, from, "1110", "2105"),
            Rule(ExtendedShadowKind.OwnersUnionReceipt, from, "1111", "1110"),
            Rule(ExtendedShadowKind.OwnersUnionExpense, from, "2105", "1111"),
            Rule(ExtendedShadowKind.OwnersManagementFee, from, "2105", "4105"),
        };

        private static ExtendedShadowRule Rule(
            ExtendedShadowKind kind, DateOnly from,
            string debit, string credit) =>
            new(kind, from, debit, credit);

        /// <summary>
        /// إنشاء بمجموعة قواعد مُتحقق منها: حسابات موجودة
        /// قابلة للترحيل، لا تداخل نسخ النوع الواحد،
        /// ونهاية بعد بداية.
        /// </summary>
        public static ExtendedShadowPostingRules Create(
            GlChartOfAccounts chart,
            IEnumerable<ExtendedShadowRule> rules)
        {
            if (chart is null)
                throw new ArgumentNullException(nameof(chart));
            var list = (rules
                ?? Enumerable.Empty<ExtendedShadowRule>()).ToList();
            var errors = new List<string>();
            foreach (var rule in list)
            {
                if (rule.EffectiveTo.HasValue
                    && rule.EffectiveTo.Value <= rule.EffectiveFrom)
                    errors.Add(
                        $"{rule.Kind}: نهاية السريان لا تلي بدايته.");
                if (string.Equals(
                        rule.DebitAccountCode?.Trim(),
                        rule.CreditAccountCode?.Trim(),
                        StringComparison.Ordinal))
                    errors.Add(
                        $"{rule.Kind}: المدين والدائن حساب واحد؛ " +
                        "القيد لا يقابل نفسه.");
                var module = ModuleOf(rule.Kind);
                foreach (string? code in new string?[]
                         {
                             rule.DebitAccountCode,
                             rule.CreditAccountCode,
                             rule.CashAccountCode,
                             rule.BankAccountCode,
                             rule.WalletAccountCode,
                             rule.PayrollDeductionsAccountCode
                         })
                {
                    if (code is null) continue;
                    var account = chart.Find(code.Trim());
                    if (account is null || !account.IsPostable
                        || !account.IsActive)
                        errors.Add(
                            $"{rule.Kind}: حساب {code} غير موجود " +
                            "أو غير قابل للترحيل/مفعّل.");
                }
                // الرقابي لدفتر نوعه وحده؛ ونوع بلا دفتر مساعد
                // (تمريري) لا يمس رقابيًا أصلًا.
                foreach (string code in new[]
                         {
                             rule.DebitAccountCode,
                             rule.CreditAccountCode,
                             rule.PayrollDeductionsAccountCode
                                 ?? string.Empty
                         })
                {
                    var account = chart.Find(code.Trim());
                    if (account is { IsControl: true }
                        && account.ControlModule != module)
                        errors.Add(
                            $"{rule.Kind}: الحساب {code} رقابي " +
                            "لدفتر آخر غير دفتر هذا النوع.");
                }
                foreach (string code in new[]
                         {
                             rule.CashAccountCode,
                             rule.BankAccountCode,
                             rule.WalletAccountCode
                         })
                {
                    if (chart.Find(code.Trim())
                        is { IsControl: true })
                        errors.Add(
                            $"{rule.Kind}: حساب قناة النقد {code} " +
                            "رقابي؛ القناة نقد مكتب لا دفتر مساعد.");
                }
                if (new[]
                    {
                        rule.CashAccountCode,
                        rule.BankAccountCode,
                        rule.WalletAccountCode
                    }.Distinct(StringComparer.Ordinal).Count() != 3)
                    errors.Add(
                        $"{rule.Kind}: حسابات الخزينة والبنك " +
                        "والمحفظة يجب أن تتمايز.");
                // تماسك جانب النقد (موجة 5): نوع بجانب نقد
                // مكتب جانب واحد بعينه هو خزينة القاعدة ليُستبدل
                // بقناة المستند، ونوع بلا نقد مكتب لا يمس أي
                // حساب قناة نقد — وإلا تُتجاهل القناة صامتًا أو
                // يخرج نقد مقابل نقد. نقد صناديق الاتحاد 1111
                // رقابي اتحاد لا قناة مكتب فلا يدخل هنا.
                var cashCodes = new[]
                {
                    rule.CashAccountCode?.Trim(),
                    rule.BankAccountCode?.Trim(),
                    rule.WalletAccountCode?.Trim()
                };
                bool hasCashSide = rule.Kind is
                    ExtendedShadowKind.PassThroughReceipt or
                    ExtendedShadowKind.PassThroughPayment or
                    ExtendedShadowKind.CustodyIssue or
                    ExtendedShadowKind.CustodyReturn or
                    ExtendedShadowKind.PayrollPayment or
                    ExtendedShadowKind.PartnerContribution or
                    ExtendedShadowKind.PartnerDrawings;
                string? debitCode = rule.DebitAccountCode?.Trim();
                string? creditCode = rule.CreditAccountCode?.Trim();
                if (hasCashSide)
                {
                    int cashSides =
                        (debitCode == cashCodes[0] ? 1 : 0) +
                        (creditCode == cashCodes[0] ? 1 : 0);
                    if (cashSides != 1 ||
                        (debitCode != cashCodes[0] &&
                         cashCodes.Contains(debitCode)) ||
                        (creditCode != cashCodes[0] &&
                         cashCodes.Contains(creditCode)))
                        errors.Add(
                            $"{rule.Kind}: جانب نقد واحد بعينه هو " +
                            "خزينة القاعدة، والآخر ليس حساب نقد.");
                }
                else if (cashCodes.Contains(debitCode) ||
                         cashCodes.Contains(creditCode))
                {
                    errors.Add(
                        $"{rule.Kind}: نوع بلا جانب نقد مكتب لا " +
                        "يمس حساب قناة نقد.");
                }
                if (rule.Kind == ExtendedShadowKind.PayrollAccrual
                    && string.IsNullOrWhiteSpace(
                        rule.PayrollDeductionsAccountCode))
                    errors.Add(
                        "استحقاق الرواتب يحتاج حساب استقطاعات " +
                        "مصرّحًا في قاعدته المؤرخة.");
                if (rule.Kind != ExtendedShadowKind.PayrollAccrual
                    && rule.PayrollDeductionsAccountCode is not null)
                    errors.Add(
                        $"{rule.Kind}: حساب الاستقطاعات لاستحقاق " +
                        "الرواتب وحده.");
            }
            foreach (var group in list.GroupBy(r => r.Kind))
            {
                var ordered = group
                    .OrderBy(r => r.EffectiveFrom).ToList();
                for (int i = 1; i < ordered.Count; i++)
                {
                    var previous = ordered[i - 1];
                    if (!previous.EffectiveTo.HasValue
                        || ordered[i].EffectiveFrom
                            < previous.EffectiveTo.Value)
                        errors.Add(
                            $"{group.Key}: نسختا قاعدة متداخلتان " +
                            "حول " + ordered[i].EffectiveFrom
                                .ToString("yyyy-MM-dd") + ".");
                }
            }
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "قواعد ترحيل غير صالحة: "
                    + string.Join("؛ ", errors));
            return new ExtendedShadowPostingRules(chart, list);
        }

        /// <summary>مفتاح عدم التكرار الثابت لمستند.</summary>
        public static string IdempotencyKeyOf(
            ExtendedShadowKind kind, string sourceRef) =>
            "SH-" + kind + "-"
            + (sourceRef ?? string.Empty).Trim();

        public ExtendedShadowResult Convert(
            ExtendedShadowDocument document)
        {
            var errors = new List<string>();
            if (document is null)
                return new ExtendedShadowResult(
                    null, string.Empty,
                    new[] { "مستند فارغ." });
            string sourceRef = (document.SourceRef
                ?? string.Empty).Trim();
            string key = IdempotencyKeyOf(document.Kind, sourceRef);
            if (sourceRef.Length == 0)
                errors.Add("مرجع مصدر فارغ؛ لا قيد بلا هوية مستند.");
            // مفتاح عدم التكرار هو رقم القيد المحفوظ بحد 64
            // حرفًا؛ الأطول يُرفض بدل قصّ قد يصادم مستندين.
            if (key.Length > 64)
                errors.Add(
                    "مرجع المصدر طويل؛ مفتاح عدم التكرار " +
                    "يتجاوز 64 حرفًا ولا يُقصّ صامتًا.");
            if (document.Amount <= 0m)
                errors.Add("مبلغ المستند يجب أن يكون موجبًا.");
            if (document.Amount != Math.Round(document.Amount, 2))
                errors.Add(
                    "مبلغ بأكثر من منزلتين عشريتين؛ لا تقريب صامت.");

            var rule = _rules.FirstOrDefault(r =>
                r.Kind == document.Kind
                && r.IsEffectiveOn(document.Date));
            if (rule is null)
                errors.Add(
                    $"لا قاعدة سارية لـ{document.Kind} في " +
                    document.Date.ToString("yyyy-MM-dd")
                    + "؛ لا توجيه بالتخمين.");
            if (errors.Count > 0 || rule is null)
                return new ExtendedShadowResult(null, key, errors);
            bool hasCashSide = document.Kind is
                ExtendedShadowKind.PassThroughReceipt
                or ExtendedShadowKind.PassThroughPayment
                or ExtendedShadowKind.CustodyIssue
                or ExtendedShadowKind.CustodyReturn
                or ExtendedShadowKind.PayrollPayment
                or ExtendedShadowKind.PartnerContribution
                or ExtendedShadowKind.PartnerDrawings;
            if (!hasCashSide
                && document.Channel != ShadowCashChannel.Cash)
            {
                errors.Add(
                    "قناة نقد مصرّحة لمستند بلا جانب نقد مكتب؛ " +
                    "لا تجاهل صامت لقناة المستدعي.");
                return new ExtendedShadowResult(null, key, errors);
            }

            string cash = document.Channel switch
            {
                ShadowCashChannel.Bank => rule.BankAccountCode,
                ShadowCashChannel.Wallet => rule.WalletAccountCode,
                _ => rule.CashAccountCode
            };
            string debit = SwapCash(
                rule.DebitAccountCode, rule.CashAccountCode, cash);
            string credit = SwapCash(
                rule.CreditAccountCode, rule.CashAccountCode, cash);
            // تسوية عهدة/سداد مستحق: الحساب المقابل مصرّح
            // من المستدعي (مصروف بعينه/استقطاع بعينه). لغير
            // هذين النوعين يُرفض صراحة بدل تجاهله صامتًا،
            // والرقابي منه لدفتر النوع وحده.
            if (!string.IsNullOrWhiteSpace(document.CounterAccountCode))
            {
                string counter = document.CounterAccountCode.Trim();
                if (document.Kind is not (
                        ExtendedShadowKind.CustodySettlement
                        or ExtendedShadowKind.PayrollPayment))
                {
                    errors.Add(
                        "حساب مقابل مصرّح لنوع لا يقبله؛ " +
                        "لا تجاهل صامت لتوجيه المستدعي.");
                    return new ExtendedShadowResult(null, key, errors);
                }
                var counterAccount = _chart.Find(counter);
                if (counterAccount is null
                    || !counterAccount.IsPostable
                    || !counterAccount.IsActive)
                {
                    errors.Add(
                        $"الحساب المقابل {counter} غير موجود " +
                        "أو غير قابل للترحيل/مفعّل.");
                    return new ExtendedShadowResult(null, key, errors);
                }
                if (counterAccount.IsControl
                    && counterAccount.ControlModule
                        != ModuleOf(document.Kind))
                {
                    errors.Add(
                        $"الحساب المقابل {counter} رقابي لدفتر " +
                        "آخر غير دفتر هذا المستند.");
                    return new ExtendedShadowResult(null, key, errors);
                }
                if (counter == credit)
                {
                    errors.Add(
                        "الحساب المقابل هو الدائن نفسه؛ " +
                        "المستند لا يقابل نفسه.");
                    return new ExtendedShadowResult(null, key, errors);
                }
                if (counter == rule.CashAccountCode.Trim() ||
                    counter == rule.BankAccountCode.Trim() ||
                    counter == rule.WalletAccountCode.Trim())
                {
                    errors.Add(
                        "الحساب المقابل حساب قناة نقد؛ تسوية " +
                        "العهدة/سداد المستحق مقابلها مصروف/" +
                        "التزام لا نقد مقابل نقد.");
                    return new ExtendedShadowResult(null, key, errors);
                }
                debit = counter;
            }

            var dims = document.Dimensions ?? GlDimensions.Empty;
            var lines = new List<GlJournalLine>();
            if (document.Kind == ExtendedShadowKind.PayrollAccrual)
            {
                // إجمالي الرواتب مدينًا، وصافٍ واستقطاعات
                // دائنًا على رقابيَّيهما ببُعد الموظف.
                decimal net = document.PayrollNet ?? 0m;
                decimal deductions =
                    document.PayrollDeductions ?? 0m;
                if (net < 0m || deductions < 0m
                    || net != Math.Round(net, 2)
                    || deductions != Math.Round(deductions, 2)
                    || net + deductions != document.Amount)
                {
                    errors.Add(
                        "استحقاق رواتب غير متوازن: الإجمالي " +
                        "يجب أن يساوي الصافي + الاستقطاعات تمامًا " +
                        "بمنزلتين كحد أقصى لكل مكوّن.");
                    return new ExtendedShadowResult(null, key, errors);
                }
                lines.Add(GlJournalLine.DebitLine(
                    debit, document.Amount, dims));
                if (net > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        credit, net, dims));
                if (deductions > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        rule.PayrollDeductionsAccountCode!,
                        deductions, dims));
            }
            else
            {
                lines.Add(GlJournalLine.DebitLine(
                    debit, document.Amount, dims));
                lines.Add(GlJournalLine.CreditLine(
                    credit, document.Amount, dims));
            }

            var module = ModuleOf(document.Kind);
            string description = string.IsNullOrWhiteSpace(
                    document.Description)
                ? ArabicName(document.Kind) + " — " + sourceRef
                : document.Description.Trim();
            var entry = module == GlSubledgerModule.None
                ? GlJournalEntry.CreateManual(
                    key, document.Date, description, lines)
                : GlJournalEntry.CreateFromSubledger(
                    key, document.Date, description, module,
                    sourceRef, lines);

            var validation = entry.Validate(_chart);
            if (validation.Count > 0)
                return new ExtendedShadowResult(
                    null, key, validation);
            return new ExtendedShadowResult(
                entry, key, Array.Empty<string>());
        }

        /// <summary>
        /// تحويل دفعة: كل مستند ناجح أو مرفوض بمرجعه،
        /// وتكرار نفس المستند داخل الدفعة يُرفض ثانيه حتى
        /// لا ازدواج حتى قبل الحفظ.
        /// </summary>
        public (IReadOnlyList<GlJournalEntry> Entries,
            IReadOnlyDictionary<string, IReadOnlyList<string>> Errors)
            ConvertBatch(IEnumerable<ExtendedShadowDocument> documents)
        {
            var entries = new List<GlJournalEntry>();
            var errors =
                new Dictionary<string, IReadOnlyList<string>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var document in documents
                ?? Enumerable.Empty<ExtendedShadowDocument>())
            {
                var result = Convert(document);
                if (!seen.Add(result.IdempotencyKey))
                {
                    errors[result.IdempotencyKey] = new[]
                    {
                        "مستند مكرر داخل الدفعة بنفس مفتاح " +
                        "عدم التكرار؛ الثاني مرفوض."
                    };
                    continue;
                }
                if (result.Success)
                    entries.Add(result.Entry!);
                else
                    errors[result.IdempotencyKey] = result.Errors;
            }
            return (entries, errors);
        }

        private static string SwapCash(
            string code, string ruleCash, string channelCash) =>
            code == ruleCash ? channelCash : code;

        private static GlSubledgerModule ModuleOf(
            ExtendedShadowKind kind) => kind switch
        {
            ExtendedShadowKind.CustodyIssue
                or ExtendedShadowKind.CustodySettlement
                or ExtendedShadowKind.CustodyReturn =>
                GlSubledgerModule.EmployeeCustody,
            ExtendedShadowKind.PayrollAccrual
                or ExtendedShadowKind.PayrollPayment =>
                GlSubledgerModule.Payroll,
            ExtendedShadowKind.PartnerContribution
                or ExtendedShadowKind.PartnerDrawings
                or ExtendedShadowKind.PartnerProfitShare =>
                GlSubledgerModule.Partners,
            ExtendedShadowKind.OwnersUnionCharge
                or ExtendedShadowKind.OwnersUnionReceipt
                or ExtendedShadowKind.OwnersUnionExpense
                or ExtendedShadowKind.OwnersManagementFee =>
                GlSubledgerModule.OwnersUnion,
            _ => GlSubledgerModule.None
        };

        private static string ArabicName(ExtendedShadowKind kind) =>
            kind switch
            {
                ExtendedShadowKind.PassThroughReceipt =>
                    "قبض مبلغ تمريري أمانة",
                ExtendedShadowKind.PassThroughPayment =>
                    "صرف مبلغ تمريري لصاحبه",
                ExtendedShadowKind.CustodyIssue => "صرف عهدة موظف",
                ExtendedShadowKind.CustodySettlement =>
                    "تسوية عهدة بمصروف",
                ExtendedShadowKind.CustodyReturn => "رد عهدة نقدًا",
                ExtendedShadowKind.PayrollAccrual =>
                    "استحقاق رواتب",
                ExtendedShadowKind.PayrollPayment =>
                    "سداد مستحق رواتب",
                ExtendedShadowKind.PartnerContribution =>
                    "مساهمة شريك",
                ExtendedShadowKind.PartnerDrawings =>
                    "مسحوبات شريك",
                ExtendedShadowKind.PartnerProfitShare =>
                    "نصيب شريك من الربح",
                ExtendedShadowKind.OwnersUnionCharge =>
                    "مطالبة اتحاد ملاك",
                ExtendedShadowKind.OwnersUnionReceipt =>
                    "إيصال اتحاد ملاك",
                ExtendedShadowKind.OwnersUnionExpense =>
                    "مصروف صندوق اتحاد",
                ExtendedShadowKind.OwnersManagementFee =>
                    "أتعاب إدارة اتحاد ملاك",
                _ => kind.ToString()
            };
    }
}
