using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.DoubleEntry;

namespace SimpleAccountingAppNew.Services.AccountingBridge
{
    /// <summary>
    /// ربط ظلّي (Shadow) بين حركات الخزينة القائمة وأساس القيد
    /// المزدوج — قراءة فقط بالكامل: لا قاعدة بيانات، لا حفظ، لا
    /// ترحيل إنتاجي، ولا مساس بأي رقم معروض. الناتج قيود مسودة
    /// في الذاكرة تثبت أن الدفتر يستطيع إعادة إنتاج رصيد الخزينة
    /// الرسمي حرفيًا (انظر ShadowReconciliation)، قبل أي قرار
    /// بتخزين قيود أو جعل الدفتر مصدر تقارير.
    ///
    /// قواعد لا تُخترق:
    /// - الحساب الرسمي معروف بالاسم القائم نفسه (كاش/حساب بنكي/
    ///   محفظة/عهدة…) كما في TreasuryBalanceService.
    /// - الطرف الخارجي لا يُخمَّن: مقابله المحاسبي يأتي من خريطة
    ///   صريحة يمررها المستدعي، وما لا مقابل له يُبلَّغ «غير
    ///   مربوط» بسببه ولا يتحول لقيد مخترع.
    /// - مبلغ بأكثر من منزلتين عشريتين (انحراف REAL) يُبلَّغ ولا
    ///   يُقرَّب صامتًا — وهو دليل خطة decimal للخزينة.
    /// - مرآة استحقاق أتعاب الإشراف غير نقدية: تُتخطى كما في
    ///   الرصيد الرسمي تمامًا.
    /// </summary>
    public static class BridgeChart
    {
        /// <summary>كود المحفظة الإلكترونية المقترح إضافته للدليل.</summary>
        public const string WalletCode = "1108";
        public const string CashCode = "1101";
        public const string BankCode = "1102";
        public const string ClientsCode = "1103";
        public const string CustodyCode = "1104";
        public const string InventoryCode = "1106";
        public const string SuppliersCode = "2101";
        public const string RetainedEarningsCode = "3102";

        /// <summary>
        /// الدليل الافتراضي المقترح + حساب محفظة (الخزينة الرسمية
        /// تشمل المحفظة ولا حساب لها في الدليل الأصلي). الإضافة
        /// مقترح يحتاج اعتماد الباشمهندس/سند كالدليل نفسه، ولا
        /// تُزرع في أي قاعدة.
        /// </summary>
        public static ChartOfAccounts Create()
        {
            var accounts = ChartOfAccounts.DefaultEgyptianOfficeChart()
                .Accounts
                .Concat(new[]
                {
                    new Account(WalletCode, "محفظة إلكترونية",
                        AccountType.Asset, "11")
                })
                .ToList();
            if (!ChartOfAccounts.TryCreate(accounts, out var chart, out var errors)
                || chart is null)
                throw new InvalidOperationException(
                    "دليل الربط غير صالح: " + string.Join("؛ ", errors));
            return chart;
        }
    }

    /// <summary>
    /// خريطة المقابل المحاسبي للطرف الخارجي حسب نوع الحركة.
    /// غياب النوع = غير مربوط حتى يُقرَّر، لا افتراض صامت.
    /// </summary>
    public sealed record CounterpartMap(
        IReadOnlyDictionary<TransactionType, string> ByType)
    {
        public string? For(TransactionType type) =>
            ByType.TryGetValue(type, out var code) ? code : null;

        /// <summary>
        /// مقابلات مقترحة للأنواع شبه المؤكدة محاسبيًا فقط.
        /// وارد/إيداع/سحب/إصدار التزام/صندوق عهدة/أخرى بلا
        /// مقابل عمدًا: معناها (دفعة مقدمة؟ إيراد؟ مسحوبات؟
        /// رأس مال؟) قرار خارجي موثق في docs/ACCOUNTING-BRIDGE-9.md
        /// ولا يُحسم هنا. استعمال هذه الخريطة نفسه قرار مستدعٍ.
        /// </summary>
        public static CounterpartMap ProposedDefaults() => new(
            new Dictionary<TransactionType, string>
            {
                // تحصيل من عميل يطفئ مديونيته لا إيرادًا جديدًا.
                [TransactionType.CustomerPayment] = BridgeChart.ClientsCode,
                // دفع مورد يطفئ دائنيته.
                [TransactionType.PaySupplier] = BridgeChart.SuppliersCode,
                // مصروفات تشغيلية عامة حتى تُصنَّف أدق بقرار.
                [TransactionType.OfficeExpense] = "5107",
                [TransactionType.Expense] = "5107",
                // مواد مواقع مباشرة (لا مخزون) كما هو العمل الحالي.
                [TransactionType.CostOfPurchase] = "5104",
            });

        public static CounterpartMap Empty() => new(
            new Dictionary<TransactionType, string>());
    }

    /// <summary>
    /// حركة لم تتحول لقيد، بسببها العربي الصريح، وتاريخها
    /// وأثرها الرسمي مفصَّلًا لكل حساب خزينة (كاش/بنك/محفظة/
    /// عهد) — حتى تُفسَّر فروق كل حساب على حدة لا الإجمالي
    /// وحده، فلا يلغي فرق كاش موجب فرق بنك سالبًا صامتًا.
    /// </summary>
    public sealed record UnmappedMovement(
        int TreasuryTransactionId,
        TransactionType Type,
        decimal Amount,
        decimal OfficialDelta,
        string ReasonArabic,
        DateTime Date,
        string? FromAccount,
        string? ToAccount,
        decimal CashDelta,
        decimal BankDelta,
        decimal WalletDelta,
        decimal CustodyDelta);

    /// <summary>حصيلة الربط الظلّي: مسودات + غير مربوط + متخطًّى + افتراضات.</summary>
    public sealed record ShadowMappingResult(
        IReadOnlyList<JournalEntry> DraftEntries,
        IReadOnlyList<UnmappedMovement> Unmapped,
        IReadOnlyList<UnmappedMovement> Skipped,
        IReadOnlyList<string> AssumptionsUsedArabic);

    public static class ShadowJournalMapper
    {
        /// <summary>
        /// كود الحساب لاسم قائم، أو null لطرف خارجي غير معروف.
        /// أسماء إضافية (مورد بعينه مثلًا) يمررها المستدعي صراحة.
        /// العهد كلها في حساب واحد 1104 واسم الشخص في بيان السطر؛
        /// حساب فرعي لكل شخص قرار لاحق موثق.
        /// </summary>
        public static string? CodeForAccountName(
            string? accountName,
            IReadOnlyDictionary<string, string>? extraNameMap = null)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return null;
            string name = accountName.Trim();
            if (extraNameMap is not null &&
                extraNameMap.TryGetValue(name, out var extra))
                return extra;
            if (name == TreasuryBalanceService.CashAccount)
                return BridgeChart.CashCode;
            if (name == TreasuryBalanceService.BankAccount)
                return BridgeChart.BankCode;
            if (name == TreasuryBalanceService.WalletAccount)
                return BridgeChart.WalletCode;
            if (TreasuryBalanceService.IsCustodyAccount(name))
                return BridgeChart.CustodyCode;
            return null;
        }

        /// <summary>
        /// تحويل حركات خزينة لقيود مسودة متوازنة: مدين الطرف
        /// الوارد إليه المال (ToAccount) ودائن الصادر منه
        /// (FromAccount) — نفس اتجاه الرصيد الرسمي (إلى − من).
        /// المبلغ السالب يعكس الاتجاه كما يفعل في الرصيد الرسمي
        /// حرفيًا، فيبقى الأثر مطابقًا بلا تغيير رقم.
        /// </summary>
        public static ShadowMappingResult Map(
            IEnumerable<TreasuryTransaction> movements,
            ChartOfAccounts chart,
            CounterpartMap counterparts,
            IReadOnlyDictionary<string, string>? extraNameMap = null)
        {
            ArgumentNullException.ThrowIfNull(movements);
            ArgumentNullException.ThrowIfNull(chart);
            ArgumentNullException.ThrowIfNull(counterparts);

            var drafts = new List<JournalEntry>();
            var unmapped = new List<UnmappedMovement>();
            var skipped = new List<UnmappedMovement>();
            var assumptions = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var movement in movements)
            {
                decimal officialDelta =
                    TreasuryBalanceService.OfficialDelta(movement);

                decimal AccountDelta(Func<string?, bool> matches) =>
                    movement.Type == TransactionType.SupervisionFeeAccrual
                        ? 0m
                        : (matches(movement.ToAccount)
                                ? movement.Amount : 0m)
                          - (matches(movement.FromAccount)
                                ? movement.Amount : 0m);

                UnmappedMovement Report(string reason) => new(
                    movement.Id, movement.Type, movement.Amount,
                    officialDelta, reason, movement.Date,
                    movement.FromAccount, movement.ToAccount,
                    AccountDelta(a =>
                        a == TreasuryBalanceService.CashAccount),
                    AccountDelta(a =>
                        a == TreasuryBalanceService.BankAccount),
                    AccountDelta(a =>
                        a == TreasuryBalanceService.WalletAccount),
                    AccountDelta(TreasuryBalanceService.IsCustodyAccount));

                if (movement.Type == TransactionType.SupervisionFeeAccrual)
                {
                    skipped.Add(Report(
                        "مرآة استحقاق أتعاب إشراف غير نقدية — خارج الخزينة والدفتر النقدي كما في الرصيد الرسمي."));
                    continue;
                }
                if (movement.Amount == 0m)
                {
                    skipped.Add(Report("مبلغ صفري — لا قيد."));
                    continue;
                }
                if (decimal.Round(movement.Amount, 2) != movement.Amount)
                {
                    unmapped.Add(Report(
                        "مبلغ بأكثر من منزلتين عشريتين (انحراف تخزين REAL) — لا تقريب صامت؛ يُحسم بخطة decimal."));
                    continue;
                }

                string? fromCode = CodeForAccountName(
                    movement.FromAccount, extraNameMap);
                string? toCode = CodeForAccountName(
                    movement.ToAccount, extraNameMap);

                if (fromCode is null && toCode is null)
                {
                    unmapped.Add(Report(
                        "طرفا الحركة خارج الحسابات الرسمية ولا خريطة أسماء لهما — لا قيد مخترع."));
                    continue;
                }
                if (fromCode is null || toCode is null)
                {
                    string? counterpart = counterparts.For(movement.Type);
                    if (counterpart is null)
                    {
                        unmapped.Add(Report(
                            $"نوع الحركة {movement.Type} بلا مقابل محاسبي مقرَّر للطرف الخارجي — قرار خارجي قبل الربط."));
                        continue;
                    }
                    assumptions.Add(
                        $"مقابل نوع {movement.Type} = حساب {counterpart} (خريطة المستدعي، يحتاج اعتمادًا).");
                    fromCode ??= counterpart;
                    toCode ??= counterpart;
                }
                if (fromCode == toCode)
                {
                    skipped.Add(Report(
                        "تحويل داخل الحساب نفسه (ومنها عهدة لعهدة في حساب العهد الموحّد) — أثره الرسمي صفر ولا قيد."));
                    continue;
                }

                decimal magnitude = Math.Abs(movement.Amount);
                string debitCode = movement.Amount > 0m ? toCode! : fromCode!;
                string creditCode = movement.Amount > 0m ? fromCode! : toCode!;
                string description = string.IsNullOrWhiteSpace(movement.Description)
                    ? $"حركة خزينة {movement.Id} ({movement.Type})"
                    : movement.Description.Trim();

                var draft = new JournalEntry(
                    $"SHADOW-T{movement.Id}",
                    movement.Date,
                    description,
                    new[]
                    {
                        // بيان كل سطر اسم حساب جانبه فعلًا؛ عند
                        // المبلغ السالب ينعكس الجانبان والبيانان معًا.
                        JournalLine.DebitLine(debitCode, magnitude,
                            movement.Amount > 0m
                                ? movement.ToAccount
                                : movement.FromAccount),
                        JournalLine.CreditLine(creditCode, magnitude,
                            movement.Amount > 0m
                                ? movement.FromAccount
                                : movement.ToAccount),
                    },
                    Reference: movement.SyncId);

                var errors = JournalEntryLogic.Validate(draft, chart);
                if (errors.Count > 0)
                {
                    unmapped.Add(Report(
                        "قيد ظلّي غير صالح: " + string.Join("؛ ", errors)));
                    continue;
                }
                drafts.Add(draft);
            }

            return new ShadowMappingResult(
                drafts, unmapped, skipped, assumptions.ToList());
        }
    }

    /// <summary>
    /// إثبات المطابقة: ترحيل المسودات في الذاكرة فقط وبناء دفتر
    /// حسابات الخزينة، ومقارنته بالرصيد الرسمي القائم. الفرق إن
    /// وُجد يجب أن يساوي حرفيًا أثر الحركات غير المربوطة — فرق
    /// مفسَّر بالكامل أو عيب يُعلن، لا تسوية صامتة أبدًا.
    /// </summary>
    public sealed record ShadowReconciliation(
        decimal OfficialBalance,
        decimal ShadowLedgerBalance,
        decimal Difference,
        decimal UnmappedOfficialDelta,
        bool IsExactMatch,
        bool IsFullyExplained,
        decimal CashDifference,
        decimal BankDifference,
        decimal WalletDifference,
        decimal CustodyDifference,
        bool TrialBalanceIsBalanced,
        IReadOnlyList<string> PostingErrorsArabic,
        decimal UnmappedCashDelta,
        decimal UnmappedBankDelta,
        decimal UnmappedWalletDelta,
        decimal UnmappedCustodyDelta,
        bool IsPerAccountFullyExplained);

    public static class ShadowReconciliationLogic
    {
        public static ShadowReconciliation Reconcile(
            IEnumerable<TreasuryTransaction> movements,
            ChartOfAccounts chart,
            ShadowMappingResult mapping,
            DateTime asOf)
        {
            var movementList = movements.ToList();
            var breakdown = TreasuryBalanceService.GetBreakdown(
                movementList.Where(m => m.Date.Date <= asOf.Date));

            var posted = new List<JournalEntry>();
            var postingErrors = new List<string>();
            foreach (var draft in mapping.DraftEntries
                         .Where(e => e.Date.Date <= asOf.Date))
            {
                if (JournalEntryLogic.TryPost(draft, chart,
                        out var entry, out var errors) && entry is not null)
                    posted.Add(entry);
                else
                    postingErrors.Add(
                        $"{draft.Id}: " + string.Join("؛ ", errors));
            }

            decimal LedgerBalance(string code) =>
                GeneralLedgerLogic.BuildLedger(
                    chart, posted, code,
                    DateTime.MinValue.AddYears(2000), asOf).ClosingBalance;

            decimal cash = LedgerBalance(BridgeChart.CashCode);
            decimal bank = LedgerBalance(BridgeChart.BankCode);
            decimal wallet = LedgerBalance(BridgeChart.WalletCode);
            decimal custody = LedgerBalance(BridgeChart.CustodyCode);
            decimal shadowTotal = cash + bank + wallet + custody;
            decimal difference = breakdown.Total - shadowTotal;
            // غير المربوط حتى تاريخ اللقطة فقط: حركة مستقبلية
            // غير مربوطة لا تفسّر فرقًا في لقطة أقدم منها.
            var unmappedAsOf = mapping.Unmapped
                .Where(u => u.Date.Date <= asOf.Date).ToList();
            decimal unmappedDelta = unmappedAsOf
                .Sum(u => u.OfficialDelta);
            decimal unmappedCash = unmappedAsOf.Sum(u => u.CashDelta);
            decimal unmappedBank = unmappedAsOf.Sum(u => u.BankDelta);
            decimal unmappedWallet = unmappedAsOf
                .Sum(u => u.WalletDelta);
            decimal unmappedCustody = unmappedAsOf
                .Sum(u => u.CustodyDelta);
            decimal cashDiff = breakdown.Cash - cash;
            decimal bankDiff = breakdown.Bank - bank;
            decimal walletDiff = breakdown.Wallet - wallet;
            decimal custodyDiff = breakdown.Custody - custody;
            // التفسير لكل حساب على حدة: إجمالي مفسَّر بفروق
            // حسابات متعاكسة تلغي بعضها ليس تفسيرًا مقبولًا.
            bool perAccountExplained =
                cashDiff == unmappedCash
                && bankDiff == unmappedBank
                && walletDiff == unmappedWallet
                && custodyDiff == unmappedCustody;

            var trial = GeneralLedgerLogic.BuildTrialBalance(
                chart, posted, asOf);

            return new ShadowReconciliation(
                breakdown.Total,
                shadowTotal,
                difference,
                unmappedDelta,
                IsExactMatch: difference == 0m
                    && cashDiff == 0m && bankDiff == 0m
                    && walletDiff == 0m && custodyDiff == 0m
                    && postingErrors.Count == 0,
                IsFullyExplained: difference == unmappedDelta
                    && perAccountExplained
                    && postingErrors.Count == 0,
                CashDifference: cashDiff,
                BankDifference: bankDiff,
                WalletDifference: walletDiff,
                CustodyDifference: custodyDiff,
                TrialBalanceIsBalanced: trial.IsBalanced,
                PostingErrorsArabic: postingErrors,
                UnmappedCashDelta: unmappedCash,
                UnmappedBankDelta: unmappedBank,
                UnmappedWalletDelta: unmappedWallet,
                UnmappedCustodyDelta: unmappedCustody,
                IsPerAccountFullyExplained: perAccountExplained);
        }
    }
}
