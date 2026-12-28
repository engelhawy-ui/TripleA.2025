
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — موجة 3: جسر الترحيل الظلي (Shadow Posting).
    /// يحوّل الحركات التشغيلية القائمة (عميل/مورد/خزينة/مصروف/
    /// مستخلص مقاول) إلى قيود يومية ظلية مسودة متوازنة فوق أساس
    /// GL، لمقارنة المحاسبة المزدوجة بالأرقام التشغيلية قبل أي
    /// تفعيل رسمي. الجسر نقي تمامًا: لا قاعدة بيانات، لا ترحيل
    /// فعلي، لا تعديل على الحركة المصدر ولا على أي رقم قائم،
    /// والمبالغ تُنسخ كما هي بلا تقريب صامت.
    /// التوجيه المحاسبي بقواعد مؤرخة: لكل نوع حركة قاعدة سارية
    /// من تاريخ إلى تاريخ (النهاية غير شاملة)، فتغيير التوجيه
    /// مستقبلًا لا يعيد كتابة قيود الماضي.
    /// </summary>

    /// <summary>أنواع الحركات التشغيلية القابلة للتحويل الظلي.</summary>
    public enum ShadowMovementKind
    {
        ClientFeeAccrual,   // استحقاق أتعاب على عميل (مدين عملاء/دائن إيراد)
        ClientReceipt,      // تحصيل من عميل (مدين خزينة/بنك، دائن عملاء)
        ClientAdvance,      // دفعة مقدمة من عميل (مدين خزينة/بنك، دائن دفعات مقدمة)
        SupplierInvoice,    // فاتورة/استحقاق مورد (مدين تكلفة، دائن موردين)
        SupplierPayment,    // سداد لمورد (مدين موردين، دائن خزينة/بنك)
        TreasuryReceipt,    // قبض خزينة/بنك مقابل حساب مصرّح
        TreasuryPayment,    // صرف خزينة/بنك مقابل حساب مصرّح
        TreasuryTransfer,   // تحويل بين الخزينة والبنك
        ExpensePayment,     // مصروف مدفوع (مدين مصروف، دائن خزينة/بنك)
        ContractorExtract,  // مستخلص مقاول: إجمالي/محتجز/خصومات/استرداد دفعة/صافي
        ClientRecoverableExpense, // مصروف نيابة عن عميل (مدين عملاء، دائن خزينة/بنك)
        SupplierAdvance     // دفعة مقدمة لمورد/مقاول (مدين دفعات مقدمة، دائن خزينة/بنك)
    }

    /// <summary>قناة النقد: الخزينة أو البنك.</summary>
    public enum ShadowCashChannel
    {
        Cash,   // الخزينة
        Bank,   // البنك
        Wallet  // محفظة إلكترونية (حسابها في القاعدة المؤرخة)
    }

    /// <summary>
    /// حركة تشغيلية واحدة كما هي في النظام القائم — مدخل الجسر
    /// فقط، لا تُعدَّل ولا يُعاد حساب مبلغها. <see cref="Amount"/>
    /// هو مبلغ الحركة (وفي المستخلص: إجمالي قيمة الأعمال).
    /// <see cref="CounterAccountCode"/> حساب مقابل اختياري
    /// (إيراد/تكلفة/مصروف) أو إلزامي في قبض/صرف الخزينة،
    /// ولا يجوز أن يكون حسابًا رقابيًا. في التحويل:
    /// <see cref="Channel"/> هي المصدر و
    /// <see cref="DestinationChannel"/> هي الوجهة.
    /// مكونات المستخلص: المحتجز والخصومات وصافي المستحق
    /// الاختياري للتحقق؛ الصافي = الإجمالي − المحتجز − الخصومات
    /// تمامًا بلا أي تقريب.
    /// </summary>
    public sealed record ShadowOperationalMovement(
        string SourceRef,
        DateOnly Date,
        ShadowMovementKind Kind,
        decimal Amount,
        string? ClientRef = null,
        string? SupplierRef = null,
        string? ProjectRef = null,
        string? CostCenterRef = null,
        string? ContractRef = null,
        ShadowCashChannel Channel = ShadowCashChannel.Cash,
        ShadowCashChannel? DestinationChannel = null,
        string? CounterAccountCode = null,
        string? Description = null,
        decimal RetentionAmount = 0m,
        decimal DeductionAmount = 0m,
        decimal? NetPayable = null,
        decimal AdvanceRecoveryAmount = 0m);

    /// <summary>
    /// قاعدة ترحيل مؤرخة لنوع حركة واحد: سارية من
    /// <see cref="EffectiveFrom"/> حتى <see cref="EffectiveTo"/>
    /// (غير شاملة، وغيابها يعني سارية بلا نهاية). الحسابات
    /// المدينة/الدائنة هي توجيه النوع، وحسابا الخزينة والبنك
    /// لقناة النقد، وحسابا المحتجز والخصومات للمستخلص وحده
    /// (المحتجز افتراضيًا على رقابي الموردين نفسه بسطر مستقل
    /// لأنه جزء من مستحق المقاول في دفتره المساعد). جانب النقد
    /// في أنواع القبض والصرف يأتي من قناة الحركة وحسابي
    /// الخزينة/البنك في القاعدة، لا من جانبيها الثابتين.
    /// </summary>
    public sealed record ShadowPostingRule(
        ShadowMovementKind Kind,
        DateOnly EffectiveFrom,
        string DebitAccountCode,
        string CreditAccountCode,
        DateOnly? EffectiveTo = null,
        string CashAccountCode = "1101",
        string BankAccountCode = "1102",
        string? RetentionAccountCode = null,
        string? DeductionAccountCode = null,
        string WalletAccountCode = "1108",
        string? AdvanceRecoveryAccountCode = null);

    /// <summary>نتيجة تحويل دفعة: قيود الناجح وأخطاء كل مرفوض بمرجعه.</summary>
    public sealed record ShadowConversionResult(
        IReadOnlyList<GlJournalEntry> Entries,
        IReadOnlyDictionary<string, IReadOnlyList<string>> ErrorsBySourceRef)
    {
        public bool AllConverted => ErrorsBySourceRef.Count == 0;
    }

    /// <summary>
    /// الجسر نفسه: يُبنى فوق شجرة حسابات وقواعد مؤرخة مُتحقق
    /// منها عند الإنشاء (حسابات موجودة قابلة للترحيل ومفعّلة،
    /// رقابي النوع الصحيح حيث يلزم، لا رقابي حيث لا يلزم،
    /// ولا تداخل بين نسخ قاعدة النوع الواحد). التحويل ينتج
    /// مسودة ظلية برقم مشتق من مرجع المصدر (SH-…) ومرجع
    /// مستند هو الحركة نفسها؛ من يمس رقابيًا يخرج قيد دفتر
    /// مساعد بدفتره، وما عداه قيدًا عاديًا، وكل قيد يمر
    /// بتحقق <see cref="GlJournalEntry.Validate"/> كاملًا قبل
    /// تسليمه. لا شيء هنا يرحّل أو يحفظ أو يغيّر رقمًا قائمًا.
    /// </summary>
    public sealed class ShadowPostingBridge
    {
        private readonly GlChartOfAccounts _chart;
        private readonly IReadOnlyList<ShadowPostingRule> _rules;

        private ShadowPostingBridge(
            GlChartOfAccounts chart, IReadOnlyList<ShadowPostingRule> rules)
        {
            _chart = chart;
            _rules = rules;
        }

        /// <summary>
        /// قواعد افتراضية على الدليل المقترح
        /// (<see cref="GlChartOfAccounts.DefaultProposedChart"/>)
        /// سارية من تاريخ مصرّح: أتعاب تراخيص إيرادًا، ومواد
        /// وخدمات مواقع تكلفةً للمورد والمستخلص، ومصروفات أخرى
        /// للمصروف، وضرائب مستحقة لخصومات المستخلص. مقترح
        /// ظلي فقط، واعتماده قرار منفصل.
        /// </summary>
        public static IReadOnlyList<ShadowPostingRule> DefaultRules(
            DateOnly effectiveFrom) => new[]
        {
            new ShadowPostingRule(ShadowMovementKind.ClientFeeAccrual,
                effectiveFrom, "1103", "4101"),
            new ShadowPostingRule(ShadowMovementKind.ClientReceipt,
                effectiveFrom, "1101", "1103"),
            new ShadowPostingRule(ShadowMovementKind.ClientAdvance,
                effectiveFrom, "1101", "2102"),
            new ShadowPostingRule(ShadowMovementKind.SupplierInvoice,
                effectiveFrom, "5104", "2101"),
            new ShadowPostingRule(ShadowMovementKind.SupplierPayment,
                effectiveFrom, "2101", "1101"),
            new ShadowPostingRule(ShadowMovementKind.TreasuryReceipt,
                effectiveFrom, "1101", "4104"),
            new ShadowPostingRule(ShadowMovementKind.TreasuryPayment,
                effectiveFrom, "5107", "1101"),
            new ShadowPostingRule(ShadowMovementKind.TreasuryTransfer,
                effectiveFrom, "1102", "1101"),
            new ShadowPostingRule(ShadowMovementKind.ExpensePayment,
                effectiveFrom, "5107", "1101"),
            new ShadowPostingRule(ShadowMovementKind.ContractorExtract,
                effectiveFrom, "5104", "2101",
                RetentionAccountCode: "2101", DeductionAccountCode: "2104",
                AdvanceRecoveryAccountCode: "1107"),
            new ShadowPostingRule(ShadowMovementKind.ClientRecoverableExpense,
                effectiveFrom, "1103", "1101"),
            new ShadowPostingRule(ShadowMovementKind.SupplierAdvance,
                effectiveFrom, "1107", "1101"),
        };

        /// <summary>
        /// إنشاء الجسر بعد تحقق كامل من القواعد مقابل الشجرة؛
        /// كل الأخطاء تُجمع دفعة واحدة برسائل عربية صريحة.
        /// </summary>
        public static bool TryCreate(
            GlChartOfAccounts chart,
            IEnumerable<ShadowPostingRule> rules,
            out ShadowPostingBridge? bridge,
            out IReadOnlyList<string> errors)
        {
            bridge = null;
            var problems = new List<string>();
            if (chart is null)
            {
                errors = new[] { "شجرة الحسابات غير موجودة." };
                return false;
            }

            var list = (rules ?? Enumerable.Empty<ShadowPostingRule>()).ToList();
            if (list.Count == 0)
                problems.Add("لا توجد قواعد ترحيل ظلية.");

            foreach (var rule in list)
            {
                var label = $"قاعدة {ArabicKind(rule.Kind)} من {rule.EffectiveFrom:yyyy-MM-dd}";
                if (rule.EffectiveTo is { } to && to <= rule.EffectiveFrom)
                    problems.Add($"{label}: تاريخ الانتهاء لا يسبق تاريخ السريان ولا يساويه.");

                CheckAccount(chart, rule.DebitAccountCode, label + " (المدين)", problems);
                CheckAccount(chart, rule.CreditAccountCode, label + " (الدائن)", problems);
                CheckAccount(chart, rule.CashAccountCode, label + " (الخزينة)", problems);
                CheckAccount(chart, rule.BankAccountCode, label + " (البنك)", problems);
                CheckAccount(chart, rule.WalletAccountCode, label + " (المحفظة)", problems);
                if (rule.AdvanceRecoveryAccountCode is not null)
                    CheckAccount(chart, rule.AdvanceRecoveryAccountCode,
                        label + " (استرداد الدفعة المقدمة)", problems);
                if (rule.RetentionAccountCode is not null)
                    CheckAccount(chart, rule.RetentionAccountCode,
                        label + " (المحتجز)", problems);
                if (rule.DeductionAccountCode is not null)
                    CheckAccount(chart, rule.DeductionAccountCode,
                        label + " (الخصومات)", problems);

                // قناة النقد لا تمس رقابيًا أبدًا.
                foreach (var code in new[]
                         { rule.CashAccountCode, rule.BankAccountCode, rule.WalletAccountCode })
                    if (chart.Find(code)?.IsControl == true)
                        problems.Add($"{label}: حساب النقد {code} رقابي؛ الخزينة والبنك غير رقابيين.");

                // تماسك القاعدة نفسها (موجة 5): لا مدين=دائن،
                // وقنوات النقد ثلاثتها متمايزة، وجانب النقد
                // مصرّح في موضعه حتى لا تُتجاهل قناة المستند
                // صامتًا أو يخرج قيد نقد مقابل نقد.
                var debitCode = rule.DebitAccountCode?.Trim();
                var creditCode = rule.CreditAccountCode?.Trim();
                var cashCodes = new[]
                {
                    rule.CashAccountCode?.Trim(),
                    rule.BankAccountCode?.Trim(),
                    rule.WalletAccountCode?.Trim()
                };
                if (debitCode is not null && debitCode == creditCode)
                    problems.Add($"{label}: المدين والدائن حساب واحد؛ القيد لا يقابل نفسه.");
                if (cashCodes.Distinct(StringComparer.Ordinal).Count() != 3)
                    problems.Add($"{label}: حسابات الخزينة والبنك والمحفظة يجب أن تتمايز.");
                bool hasCashSide = rule.Kind is not (
                    ShadowMovementKind.ClientFeeAccrual or
                    ShadowMovementKind.SupplierInvoice or
                    ShadowMovementKind.ContractorExtract);
                if (rule.Kind == ShadowMovementKind.TreasuryTransfer)
                {
                    if (!cashCodes.Contains(debitCode) ||
                        !cashCodes.Contains(creditCode))
                        problems.Add($"{label}: جانبا التحويل حسابا قناة نقد متمايزان.");
                }
                else if (hasCashSide)
                {
                    int cashSides = (debitCode == cashCodes[0] ? 1 : 0) +
                        (creditCode == cashCodes[0] ? 1 : 0);
                    if (cashSides != 1 ||
                        (debitCode != cashCodes[0] &&
                         cashCodes.Contains(debitCode)) ||
                        (creditCode != cashCodes[0] &&
                         cashCodes.Contains(creditCode)))
                        problems.Add(
                            $"{label}: جانب نقد واحد بعينه هو حساب الخزينة في القاعدة " +
                            "ليُستبدل بقناة المستند، والجانب الآخر ليس حساب نقد.");
                }
                else if (cashCodes.Contains(debitCode) ||
                         cashCodes.Contains(creditCode) ||
                         cashCodes.Contains(rule.RetentionAccountCode?.Trim()) ||
                         cashCodes.Contains(rule.DeductionAccountCode?.Trim()) ||
                         cashCodes.Contains(rule.AdvanceRecoveryAccountCode?.Trim()))
                {
                    problems.Add(
                        $"{label}: نوع بلا جانب نقد لا يمس حساب قناة نقد في أي مكوّن.");
                }

                var expected = ExpectedControl(rule.Kind);
                if (expected is { } module)
                {
                    // النوع الرقابي: جانب واحد بعينه هو رقابي دفتره،
                    // والجانب الآخر غير رقابي حتى لا يختلط دفتران.
                    var controlCode = ControlSideCode(rule);
                    var otherCode = controlCode == rule.DebitAccountCode
                        ? rule.CreditAccountCode
                        : rule.DebitAccountCode;
                    var control = chart.Find(controlCode);
                    if (control is not null &&
                        (!control.IsControl || control.ControlModule != module))
                        problems.Add(
                            $"{label}: الحساب {controlCode} يجب أن يكون الرقابي لدفتر {ArabicModule(module)}.");
                    if (chart.Find(otherCode)?.IsControl == true)
                        problems.Add(
                            $"{label}: الجانب المقابل {otherCode} رقابي؛ القيد الظلي يمس دفترًا مساعدًا واحدًا فقط.");
                    if (rule.Kind == ShadowMovementKind.ContractorExtract)
                    {
                        if (string.IsNullOrWhiteSpace(rule.DeductionAccountCode))
                            problems.Add($"{label}: المستخلص يحتاج حساب خصومات مصرّحًا.");
                        var retention = rule.RetentionAccountCode ?? rule.CreditAccountCode;
                        var retentionAccount = chart.Find(retention);
                        if (retentionAccount is not null && retentionAccount.IsControl &&
                            retentionAccount.ControlModule != GlSubledgerModule.Suppliers)
                            problems.Add(
                                $"{label}: حساب المحتجز {retention} رقابي لدفتر آخر غير الموردين.");
                        if (chart.Find(rule.DeductionAccountCode)?.IsControl == true)
                            problems.Add(
                                $"{label}: حساب الخصومات {rule.DeductionAccountCode} رقابي؛ الخصومات التزام غير رقابي.");
                        if (chart.Find(rule.AdvanceRecoveryAccountCode)?.IsControl == true)
                            problems.Add(
                                $"{label}: حساب استرداد الدفعة المقدمة {rule.AdvanceRecoveryAccountCode} رقابي؛ الدفعة المقدمة أصل غير رقابي بأبعاد مورد/مشروع.");
                    }
                }
                else
                {
                    // الأنواع غير الرقابية لا تمس أي حساب رقابي،
                    // وإلا خرجت من دفتر مساعد بلا دفتر.
                    foreach (var code in new[] { rule.DebitAccountCode, rule.CreditAccountCode })
                        if (chart.Find(code)?.IsControl == true)
                            problems.Add(
                                $"{label}: الحساب {code} رقابي ولا يجوز لهذا النوع مسّه.");
                }
            }

            // لا تداخل بين نسخ قاعدة النوع الواحد: التوجيه في أي
            // تاريخ واحد لا يحتمل قاعدتين.
            foreach (var group in list.GroupBy(r => r.Kind))
            {
                var ordered = group.OrderBy(r => r.EffectiveFrom).ToList();
                for (var i = 1; i < ordered.Count; i++)
                {
                    var previousEnd = ordered[i - 1].EffectiveTo ?? DateOnly.MaxValue;
                    if (ordered[i].EffectiveFrom < previousEnd)
                        problems.Add(
                            $"قاعدتا {ArabicKind(group.Key)} متداخلتان في التاريخ؛ لكل تاريخ قاعدة واحدة.");
                }
            }

            errors = problems;
            if (problems.Count > 0) return false;
            bridge = new ShadowPostingBridge(chart, list);
            return true;
        }

        /// <summary>
        /// تحويل حركة واحدة إلى قيد ظلي مسودة متوازن، أو رفضها
        /// بكل أسباب الرفض. الحركة نفسها لا تتغير، ومبلغها
        /// يُنسخ كما هو: موجب وبمنزلتين كحد أقصى بلا تقريب.
        /// </summary>
        public bool TryConvert(
            ShadowOperationalMovement movement,
            out GlJournalEntry? entry,
            out IReadOnlyList<string> errors)
        {
            entry = null;
            var problems = new List<string>();
            if (movement is null)
            {
                errors = new[] { "لا توجد حركة تشغيلية لتحويلها." };
                return false;
            }

            var sourceRef = movement.SourceRef?.Trim() ?? string.Empty;
            if (sourceRef.Length == 0)
                problems.Add("الحركة التشغيلية بلا مرجع مصدر؛ القيد الظلي يحتاج أثرًا يرجع إليه.");
            // رقم القيد SH-{ref} محفوظ بحد 64 حرفًا؛ مرجع أطول
            // يُرفض هنا بدل قصّ صامت قد يصادم مستندين مختلفين
            // على مفتاح عدم تكرار واحد.
            if (sourceRef.Length > 61)
                problems.Add("مرجع المصدر أطول من 61 حرفًا؛ رقم القيد الظلي لا يتسع له بلا قصّ.");

            CheckMoney(movement.Amount, "مبلغ الحركة", problems, mustBePositive: true);
            if (movement.Kind == ShadowMovementKind.ContractorExtract)
            {
                CheckMoney(movement.RetentionAmount, "المحتجز", problems, mustBePositive: false);
                CheckMoney(movement.DeductionAmount, "الخصومات", problems, mustBePositive: false);
                CheckMoney(movement.AdvanceRecoveryAmount, "استرداد الدفعة المقدمة", problems, mustBePositive: false);
                if (movement.RetentionAmount + movement.DeductionAmount +
                    movement.AdvanceRecoveryAmount > movement.Amount)
                    problems.Add("المحتجز والخصومات واسترداد الدفعة معًا أكبر من إجمالي المستخلص؛ الصافي لا يكون سالبًا.");
                var net = movement.Amount - movement.RetentionAmount -
                    movement.DeductionAmount - movement.AdvanceRecoveryAmount;
                if (movement.NetPayable is { } declared)
                {
                    CheckMoney(declared, "صافي المستخلص المصرّح", problems, mustBePositive: false);
                    if (declared != net)
                        problems.Add(
                            $"صافي المستخلص المصرّح {declared:0.00} لا يساوي الإجمالي ناقص المحتجز والخصومات واسترداد الدفعة {net:0.00}؛ لا تسوية صامتة.");
                }
            }
            else if (movement.RetentionAmount != 0m || movement.DeductionAmount != 0m ||
                     movement.AdvanceRecoveryAmount != 0m ||
                     movement.NetPayable is not null)
            {
                problems.Add("المحتجز والخصومات والصافي مكونات مستخلص فقط؛ لا تُرحَّل على نوع آخر.");
            }

            // أبعاد الطرف إلزامية بحسب النوع قبل النظر في الحسابات.
            switch (movement.Kind)
            {
                case ShadowMovementKind.ClientFeeAccrual:
                case ShadowMovementKind.ClientReceipt:
                case ShadowMovementKind.ClientAdvance:
                case ShadowMovementKind.ClientRecoverableExpense:
                    Require(movement.ClientRef, "العميل", problems);
                    Require(movement.ProjectRef, "المشروع/القطعة", problems);
                    break;
                case ShadowMovementKind.SupplierInvoice:
                case ShadowMovementKind.SupplierPayment:
                case ShadowMovementKind.SupplierAdvance:
                case ShadowMovementKind.ContractorExtract:
                    Require(movement.SupplierRef, "المورد/المقاول", problems);
                    Require(movement.ProjectRef, "المشروع/القطعة", problems);
                    break;
            }

            var rule = RuleFor(movement.Kind, movement.Date);
            if (rule is not null &&
                movement.Kind == ShadowMovementKind.ContractorExtract &&
                movement.AdvanceRecoveryAmount > 0m &&
                string.IsNullOrWhiteSpace(rule.AdvanceRecoveryAccountCode))
                problems.Add("المستخلص فيه استرداد دفعة مقدمة وقاعدته بلا حساب استرداد مصرّح؛ لا توجيه صامت.");
            if (rule is null)
                problems.Add(
                    $"لا توجد قاعدة ترحيل سارية لحركة {ArabicKind(movement.Kind)} بتاريخ {movement.Date:yyyy-MM-dd}.");

            string? counter = null;
            if (!string.IsNullOrWhiteSpace(movement.CounterAccountCode))
            {
                counter = movement.CounterAccountCode.Trim();
                var account = _chart.Find(counter);
                if (account is null)
                    problems.Add($"الحساب المقابل {counter} غير موجود في الشجرة.");
                else if (!account.IsPostable)
                    problems.Add($"الحساب المقابل {counter} ({account.NameAr}) تجميعي لا يقبل الترحيل.");
                else if (!account.IsActive)
                    problems.Add($"الحساب المقابل {counter} ({account.NameAr}) موقوف لا يقبل الترحيل.");
                else if (account.IsControl)
                    problems.Add(
                        $"الحساب المقابل {counter} ({account.NameAr}) رقابي؛ حركته من دفتره المساعد وحده.");
            }
            else if (movement.Kind is ShadowMovementKind.TreasuryReceipt
                     or ShadowMovementKind.TreasuryPayment)
            {
                problems.Add("قبض/صرف الخزينة يحتاج حسابًا مقابلًا مصرّحًا؛ لا توجيه افتراضي صامت.");
            }

            if (movement.Kind == ShadowMovementKind.TreasuryTransfer)
            {
                if (movement.DestinationChannel is null)
                    problems.Add("تحويل الخزينة يحتاج وجهة مصرّحة (خزينة/بنك).");
                else if (movement.DestinationChannel == movement.Channel)
                    problems.Add("تحويل الخزينة من قناة إلى نفسها لا يحرّك شيئًا.");
            }
            else if (movement.DestinationChannel is not null)
            {
                problems.Add("وجهة التحويل للتحويل بين الخزينة والبنك فقط.");
            }

            // لا توجيه صامت (موجة 5): حساب مقابل أو قناة نقد
            // مصرّحان لنوع لا يستخدمهما يُرفضان بدل تجاهلهما،
            // والمقابل ليس حساب نقد أبدًا (إيراد/تكلفة/التزام).
            bool counterAccepted = movement.Kind is
                ShadowMovementKind.ClientFeeAccrual or
                ShadowMovementKind.SupplierInvoice or
                ShadowMovementKind.TreasuryReceipt or
                ShadowMovementKind.TreasuryPayment or
                ShadowMovementKind.ExpensePayment or
                ShadowMovementKind.ContractorExtract;
            if (counter is not null && !counterAccepted)
                problems.Add(
                    $"حساب مقابل مصرّح لحركة {ArabicKind(movement.Kind)} لا تقبله؛ لا تجاهل صامت.");
            bool channelUsed = movement.Kind is not (
                ShadowMovementKind.ClientFeeAccrual or
                ShadowMovementKind.SupplierInvoice or
                ShadowMovementKind.ContractorExtract);
            if (!channelUsed && movement.Channel != ShadowCashChannel.Cash)
                problems.Add(
                    $"قناة نقد مصرّحة لحركة {ArabicKind(movement.Kind)} بلا جانب نقد؛ لا تجاهل صامت.");
            if (counter is not null && rule is not null &&
                (counter == rule.CashAccountCode.Trim() ||
                 counter == rule.BankAccountCode.Trim() ||
                 counter == rule.WalletAccountCode.Trim()))
                problems.Add("الحساب المقابل حساب قناة نقد؛ المقابل إيراد/تكلفة/التزام لا نقد مقابل نقد.");

            errors = problems;
            if (problems.Count > 0 || rule is null) return false;

            var dimensions = new GlDimensions(
                ProjectRef: Clean(movement.ProjectRef),
                ClientRef: Clean(movement.ClientRef),
                SupplierRef: Clean(movement.SupplierRef),
                CostCenterRef: Clean(movement.CostCenterRef),
                ContractRef: Clean(movement.ContractRef));
            var amount = movement.Amount;
            var cash = CashAccount(rule, movement.Channel);
            var lines = new List<GlJournalLine>();

            switch (movement.Kind)
            {
                case ShadowMovementKind.ClientFeeAccrual:
                    lines.Add(GlJournalLine.DebitLine(rule.DebitAccountCode, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(
                        counter ?? rule.CreditAccountCode, amount, dimensions));
                    break;
                case ShadowMovementKind.ClientReceipt:
                case ShadowMovementKind.ClientAdvance:
                    lines.Add(GlJournalLine.DebitLine(cash, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(rule.CreditAccountCode, amount, dimensions));
                    break;
                case ShadowMovementKind.SupplierInvoice:
                    lines.Add(GlJournalLine.DebitLine(
                        counter ?? rule.DebitAccountCode, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(rule.CreditAccountCode, amount, dimensions));
                    break;
                case ShadowMovementKind.SupplierPayment:
                case ShadowMovementKind.SupplierAdvance:
                    lines.Add(GlJournalLine.DebitLine(rule.DebitAccountCode, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(cash, amount, dimensions));
                    break;
                case ShadowMovementKind.ClientRecoverableExpense:
                    lines.Add(GlJournalLine.DebitLine(rule.DebitAccountCode, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(cash, amount, dimensions));
                    break;
                case ShadowMovementKind.TreasuryReceipt:
                    lines.Add(GlJournalLine.DebitLine(cash, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(counter!, amount, dimensions));
                    break;
                case ShadowMovementKind.TreasuryPayment:
                case ShadowMovementKind.ExpensePayment:
                    lines.Add(GlJournalLine.DebitLine(
                        counter ?? rule.DebitAccountCode, amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(cash, amount, dimensions));
                    break;
                case ShadowMovementKind.TreasuryTransfer:
                    lines.Add(GlJournalLine.DebitLine(
                        CashAccount(rule, movement.DestinationChannel!.Value),
                        amount, dimensions));
                    lines.Add(GlJournalLine.CreditLine(cash, amount, dimensions));
                    break;
                case ShadowMovementKind.ContractorExtract:
                {
                    var net = amount - movement.RetentionAmount -
                        movement.DeductionAmount - movement.AdvanceRecoveryAmount;
                    lines.Add(GlJournalLine.DebitLine(
                        counter ?? rule.DebitAccountCode, amount, dimensions,
                        "إجمالي أعمال المستخلص"));
                    if (net > 0m)
                        lines.Add(GlJournalLine.CreditLine(
                            rule.CreditAccountCode, net, dimensions,
                            "صافي مستحق المقاول"));
                    if (movement.RetentionAmount > 0m)
                        lines.Add(GlJournalLine.CreditLine(
                            rule.RetentionAccountCode ?? rule.CreditAccountCode,
                            movement.RetentionAmount, dimensions,
                            "محتجز ضمان أعمال"));
                    if (movement.DeductionAmount > 0m)
                        lines.Add(GlJournalLine.CreditLine(
                            rule.DeductionAccountCode!, movement.DeductionAmount,
                            dimensions, "خصومات المستخلص"));
                    if (movement.AdvanceRecoveryAmount > 0m)
                        lines.Add(GlJournalLine.CreditLine(
                            rule.AdvanceRecoveryAccountCode!,
                            movement.AdvanceRecoveryAmount,
                            dimensions, "استرداد دفعة مقدمة"));
                    // مستخلص صُفّي كله محتجزًا وخصومات: لا سطر
                    // صفري، والتوازن قائم بالمكونات وحدها.
                    break;
                }
            }

            var description = string.IsNullOrWhiteSpace(movement.Description)
                ? $"ظلي: {ArabicKind(movement.Kind)} {sourceRef}"
                : movement.Description.Trim();
            var entryId = "SH-" + sourceRef;

            var module = ExpectedControl(movement.Kind);
            var candidate = module is { } subledger
                ? GlJournalEntry.CreateFromSubledger(
                    entryId, movement.Date, description, subledger,
                    sourceRef, lines)
                : GlJournalEntry.CreateManual(
                    entryId, movement.Date, description, lines);

            // تحقق GL الكامل هو الحكم الأخير: أبعاد الحسابات
            // الإلزامية والتوازن وحدود الرقابي.
            var validation = candidate.Validate(_chart);
            if (validation.Count > 0)
            {
                errors = validation;
                return false;
            }
            if (!candidate.IsBalanced)
            {
                errors = new[] { $"القيد الظلي {entryId} غير متوازن؛ رُفض ولم يُسوَّ." };
                return false;
            }

            entry = candidate;
            errors = Array.Empty<string>();
            return true;
        }

        /// <summary>
        /// تحويل دفعة حركات: كل حركة تنجح أو تُرفض بأسبابها،
        /// وتكرار مرجع المصدر داخل الدفعة مرفوض حتى لا يُرحَّل
        /// ظليًا مرتين. لا ترتيب يُفرض ولا رقم يُغيَّر.
        /// </summary>
        public ShadowConversionResult ConvertBatch(
            IEnumerable<ShadowOperationalMovement> movements)
        {
            var entries = new List<GlJournalEntry>();
            var errors = new Dictionary<string, IReadOnlyList<string>>(
                StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var movement in movements ?? Enumerable.Empty<ShadowOperationalMovement>())
            {
                var key = movement?.SourceRef?.Trim() ?? string.Empty;
                if (key.Length > 0 && !seen.Add(key))
                {
                    errors[key] = new[]
                    {
                        $"مرجع المصدر {key} مكرر في الدفعة؛ الترحيل الظلي المكرر مرفوض."
                    };
                    continue;
                }
                if (TryConvert(movement!, out var entry, out var problems))
                    entries.Add(entry!);
                else
                    errors[key.Length > 0 ? key : "(بلا مرجع)"] = problems;
            }

            return new ShadowConversionResult(entries, errors);
        }

        private ShadowPostingRule? RuleFor(ShadowMovementKind kind, DateOnly date) =>
            _rules.FirstOrDefault(r => r.Kind == kind &&
                r.EffectiveFrom <= date &&
                (r.EffectiveTo is null || date < r.EffectiveTo.Value));

        private static string CashAccount(ShadowPostingRule rule, ShadowCashChannel channel) =>
            channel switch
            {
                ShadowCashChannel.Bank => rule.BankAccountCode,
                ShadowCashChannel.Wallet => rule.WalletAccountCode,
                _ => rule.CashAccountCode
            };

        /// <summary>الدفتر المساعد الذي يجب أن يمسه النوع، إن وجد.</summary>
        private static GlSubledgerModule? ExpectedControl(ShadowMovementKind kind) =>
            kind switch
            {
                ShadowMovementKind.ClientFeeAccrual => GlSubledgerModule.Customers,
                ShadowMovementKind.ClientReceipt => GlSubledgerModule.Customers,
                ShadowMovementKind.ClientRecoverableExpense => GlSubledgerModule.Customers,
                ShadowMovementKind.SupplierInvoice => GlSubledgerModule.Suppliers,
                ShadowMovementKind.SupplierPayment => GlSubledgerModule.Suppliers,
                ShadowMovementKind.ContractorExtract => GlSubledgerModule.Suppliers,
                _ => null
            };

        /// <summary>كود جانب الرقابي في قاعدة النوع الرقابي.</summary>
        private static string ControlSideCode(ShadowPostingRule rule) =>
            rule.Kind switch
            {
                ShadowMovementKind.ClientFeeAccrual => rule.DebitAccountCode,
                ShadowMovementKind.ClientRecoverableExpense => rule.DebitAccountCode,
                ShadowMovementKind.SupplierPayment => rule.DebitAccountCode,
                _ => rule.CreditAccountCode
            };

        private static void CheckAccount(
            GlChartOfAccounts chart, string? code, string label,
            List<string> problems)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                problems.Add($"{label}: بلا حساب مصرّح.");
                return;
            }
            var account = chart.Find(code.Trim());
            if (account is null)
                problems.Add($"{label}: الحساب {code} غير موجود في الشجرة.");
            else if (!account.IsPostable)
                problems.Add($"{label}: الحساب {code} ({account.NameAr}) تجميعي لا يقبل الترحيل.");
            else if (!account.IsActive)
                problems.Add($"{label}: الحساب {code} ({account.NameAr}) موقوف لا يقبل الترحيل.");
        }

        private static void CheckMoney(
            decimal amount, string label, List<string> problems,
            bool mustBePositive)
        {
            if (mustBePositive && amount <= 0m)
                problems.Add($"{label} يجب أن يكون موجبًا؛ الإشارة بالنوع والجانب لا بالمبلغ.");
            if (!mustBePositive && amount < 0m)
                problems.Add($"{label} لا يكون سالبًا.");
            if (decimal.Round(amount, 2) != amount)
                problems.Add($"{label} فيه أكثر من منزلتين عشريتين؛ لا تقريب صامت في الظلي.");
        }

        private static void Require(string? value, string label, List<string> problems)
        {
            if (string.IsNullOrWhiteSpace(value))
                problems.Add($"الحركة بلا بُعد إلزامي: {label}.");
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string ArabicKind(ShadowMovementKind kind) => kind switch
        {
            ShadowMovementKind.ClientFeeAccrual => "استحقاق أتعاب عميل",
            ShadowMovementKind.ClientReceipt => "تحصيل من عميل",
            ShadowMovementKind.ClientAdvance => "دفعة مقدمة من عميل",
            ShadowMovementKind.SupplierInvoice => "استحقاق مورد",
            ShadowMovementKind.SupplierPayment => "سداد لمورد",
            ShadowMovementKind.TreasuryReceipt => "قبض خزينة",
            ShadowMovementKind.TreasuryPayment => "صرف خزينة",
            ShadowMovementKind.TreasuryTransfer => "تحويل خزينة/بنك",
            ShadowMovementKind.ExpensePayment => "مصروف مدفوع",
            ShadowMovementKind.ContractorExtract => "مستخلص مقاول",
            ShadowMovementKind.ClientRecoverableExpense => "مصروف مسترد من عميل",
            ShadowMovementKind.SupplierAdvance => "دفعة مقدمة لمورد/مقاول",
            _ => kind.ToString()
        };

        private static string ArabicModule(GlSubledgerModule module) => module switch
        {
            GlSubledgerModule.Customers => "العملاء",
            GlSubledgerModule.Suppliers => "الموردين والمقاولين",
            GlSubledgerModule.EmployeeCustody => "عهد الموظفين",
            GlSubledgerModule.Inventory => "المخزون",
            GlSubledgerModule.FixedAssets => "الأصول الثابتة",
            GlSubledgerModule.Payroll => "الرواتب",
            GlSubledgerModule.Partners => "الشركاء",
            GlSubledgerModule.OwnersUnion => "اتحاد الملاك",
            _ => module.ToString()
        };
    }
}
