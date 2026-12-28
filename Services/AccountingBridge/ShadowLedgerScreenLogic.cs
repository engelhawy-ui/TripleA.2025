// ShadowLedgerScreenLogic.cs
// نموذج عرض شاشة الدفتر الظلّي والإقفال (قراءة فقط): يجمع
// الربط الظلّي القائم (حركات خزينة → مسودات متوازنة في
// الذاكرة) والمطابقة مع الرصيد الرسمي وميزان المراجعة
// ودفتر كل حساب والقوائم ومعاينة قيد الإقفال في لقطة
// واحدة جاهزة للعرض. لا قاعدة بيانات هنا ولا حفظ ولا
// ترحيل إنتاجي: «المرحّل» في هذه اللقطة مرحّل في الذاكرة
// لغرض الحساب فقط، وقيد الإقفال مسودة معاينة لا تُحفظ
// ولا تُرحَّل، فلا رقم قائم يتغير بفتح الشاشة أو إغلاقها.
//
// صدق النطاق: القوائم هنا مشتقة من القيود الظلّية
// المربوطة وحدها (مقابلات خريطة المستدعي المقترحة)، فهي
// جزئية ما دامت حركات غير مربوطة أو مقابلات غير معتمدة،
// ويُعلن ذلك في التحذيرات بدل تقديمها قوائم رسمية.
using System.Globalization;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.DoubleEntry;

namespace SimpleAccountingAppNew.Services.AccountingBridge
{
    /// <summary>سطر عرض عام بجداول الشاشة (نصوص جاهزة، بلا تحويل في XAML).</summary>
    public sealed record ShadowScreenRow(
        string Code,
        string Name,
        string DebitText,
        string CreditText,
        string BalanceText,
        string Note);

    /// <summary>سطر دفتر حساب للعرض.</summary>
    public sealed record ShadowLedgerLineRow(
        string DateText,
        string EntryId,
        string Description,
        string DebitText,
        string CreditText,
        string RunningText);

    /// <summary>
    /// لقطة شاشة الدفتر الظلّي كاملة حتى تاريخ: مطابقة،
    /// ميزان، أرصدة حسابات، قوائم جزئية معلنة، معاينة
    /// إقفال، وغير مربوط/متخطًّى وافتراضات وموانع إقفال.
    /// </summary>
    public sealed record ShadowLedgerScreenModel(
        DateTime AsOf,
        ShadowReconciliation Reconciliation,
        IReadOnlyList<ShadowScreenRow> TrialBalanceRows,
        string TrialBalanceTotalsText,
        IReadOnlyList<ShadowScreenRow> AccountBalanceRows,
        IReadOnlyList<ShadowScreenRow> IncomeRows,
        string IncomeTotalsText,
        IReadOnlyList<ShadowScreenRow> BalanceSheetRows,
        string BalanceSheetTotalsText,
        IReadOnlyList<ShadowScreenRow> ClosingPreviewRows,
        IReadOnlyList<string> ClosingBlockersArabic,
        IReadOnlyList<string> UnmappedArabic,
        IReadOnlyList<string> SkippedArabic,
        IReadOnlyList<string> AssumptionsArabic,
        IReadOnlyList<string> WarningsArabic,
        int DraftEntryCount,
        int PostedInMemoryCount,
        ShadowGuardReport GuardReport,
        IReadOnlyList<ShadowScreenRow> CustodyByPersonRows);

    public static class ShadowLedgerScreenLogic
    {
        public static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string Side(decimal signed) =>
            signed > 0m ? "مدين" : signed < 0m ? "دائن" : "صفر";

        /// <summary>
        /// بناء اللقطة من حركات خزينة مقروءة فقط. الخريطة
        /// المقترحة هي الافتراضية المعلنة في الربط الظلّي،
        /// وافتراضاتها تظهر في النموذج كما هي.
        /// </summary>
        public static ShadowLedgerScreenModel Build(
            IEnumerable<TreasuryTransaction> movements,
            DateTime asOf,
            CounterpartMap? counterparts = null)
        {
            ArgumentNullException.ThrowIfNull(movements);
            var chart = BridgeChart.Create();
            var allMovements = movements.ToList();
            var movementList = allMovements
                .Where(m => m.Date.Date <= asOf.Date)
                .ToList();
            var mapping = ShadowJournalMapper.Map(
                movementList, chart,
                counterparts ?? CounterpartMap.ProposedDefaults());
            var reconciliation = ShadowReconciliationLogic.Reconcile(
                movementList, chart, mapping, asOf);

            // ترحيل ذاكري فقط لحساب الدفتر/الميزان/القوائم؛
            // المسودات الأصلية لا تُحفظ ولا تتغير حالتها.
            var posted = new List<JournalEntry>();
            foreach (var draft in mapping.DraftEntries)
                if (JournalEntryLogic.TryPost(
                        draft, chart, out var entry, out _)
                    && entry is not null)
                    posted.Add(entry);

            var trial = GeneralLedgerLogic.BuildTrialBalance(
                chart, posted, asOf);
            var trialRows = trial.Rows.Select(r => new ShadowScreenRow(
                r.Account.Code, r.Account.NameAr,
                Money(r.TotalDebit), Money(r.TotalCredit),
                Money(r.DebitBalance - r.CreditBalance) + " " +
                    Side(r.DebitBalance - r.CreditBalance),
                r.DebitBalance > 0m && r.CreditBalance > 0m
                    ? "رصيدان؟ لا يحدث بقيود متوازنة"
                    : string.Empty)).ToList();

            var accountRows = new List<ShadowScreenRow>();
            foreach (var account in chart.Accounts
                         .Where(a => a.IsPostable)
                         .OrderBy(a => a.Code, StringComparer.Ordinal))
            {
                var ledger = GeneralLedgerLogic.BuildLedger(
                    chart, posted, account.Code,
                    DateTime.MinValue.AddYears(2000), asOf);
                if (ledger.Lines.Count == 0)
                    continue;
                accountRows.Add(new ShadowScreenRow(
                    account.Code, account.NameAr,
                    Money(ledger.TotalDebit), Money(ledger.TotalCredit),
                    Money(ledger.ClosingBalance) + " " +
                        Side(ledger.ClosingBalance),
                    ledger.HasAbnormalBalance
                        ? "⚠ رصيد عكس طبيعة الحساب"
                        : string.Empty));
            }

            var income = FinancialStatementsLogic.BuildIncomeStatement(
                chart, posted, DateTime.MinValue.AddYears(2000), asOf);
            var incomeRows = income.Revenues
                .Select(l => new ShadowScreenRow(
                    l.Account.Code, l.Account.NameAr, string.Empty,
                    Money(l.Amount), Money(l.Amount), "إيراد"))
                .Concat(income.Expenses.Select(l => new ShadowScreenRow(
                    l.Account.Code, l.Account.NameAr, Money(l.Amount),
                    string.Empty, Money(l.Amount), "مصروف")))
                .ToList();

            var sheet = FinancialStatementsLogic.BuildBalanceSheet(
                chart, posted, asOf);
            var sheetRows = sheet.Assets
                .Select(l => new ShadowScreenRow(
                    l.Account.Code, l.Account.NameAr, Money(l.Amount),
                    string.Empty, Money(l.Amount), "أصول"))
                .Concat(sheet.Liabilities.Select(l => new ShadowScreenRow(
                    l.Account.Code, l.Account.NameAr, string.Empty,
                    Money(l.Amount), Money(l.Amount), "التزامات")))
                .Concat(sheet.Equity.Select(l => new ShadowScreenRow(
                    l.Account.Code, l.Account.NameAr, string.Empty,
                    Money(l.Amount), Money(l.Amount), "حقوق ملكية")))
                .ToList();

            // معاينة إقفال: مسودة في الذاكرة فقط، لا حفظ ولا
            // ترحيل ولا قفل فترة — الاعتماد قرار لاحق ببوابته.
            var closingRows = new List<ShadowScreenRow>();
            var closingErrors = new List<string>();
            if (FinancialStatementsLogic.TryBuildClosingEntry(
                    chart, posted, "SHADOW-CLOSE-PREVIEW", asOf,
                    BridgeChart.RetainedEarningsCode,
                    out var closing, out var errors)
                && closing is not null)
            {
                closingRows = closing.Lines.Select(l =>
                    new ShadowScreenRow(
                        l.AccountCode,
                        chart.Find(l.AccountCode)?.NameAr ?? l.AccountCode,
                        l.Debit > 0m ? Money(l.Debit) : string.Empty,
                        l.Credit > 0m ? Money(l.Credit) : string.Empty,
                        string.Empty, l.Memo ?? string.Empty)).ToList();
            }
            else
            {
                closingErrors.AddRange(errors);
            }

            var blockers = new List<string>();
            if (!trial.IsBalanced)
                blockers.Add(
                    $"ميزان المراجعة غير متوازن بفرق {Money(trial.Difference)} — لا إقفال.");
            if (mapping.Unmapped.Count > 0)
                blockers.Add(
                    $"{mapping.Unmapped.Count} حركة غير مربوطة بمقابل مقرَّر — الإقفال ناقص حتى تُحسم.");
            if (!reconciliation.IsFullyExplained)
                blockers.Add(
                    "فرق المطابقة مع الرصيد الرسمي غير مفسَّر بالكامل — لا إقفال.");
            if (reconciliation.PostingErrorsArabic.Count > 0)
                blockers.Add(
                    $"{reconciliation.PostingErrorsArabic.Count} قيد ظلّي لم يُرحَّل ذاكريًا.");
            blockers.AddRange(closingErrors);
            if (blockers.Count == 0)
                blockers.Add(
                    "لا موانع حسابية في اللقطة الظلّية — لكن الإقفال الفعلي ما زال قرارًا ببوابة اعتماد وفترة وتخزين، ولم يُنفَّذ هنا.");

            var warnings = new List<string>
            {
                "دفتر ظلّي للقراءة والمطابقة فقط: لا حفظ، لا ترحيل إنتاجي، لا قفل فترة، ولا تغيير أي رقم قائم.",
                "القوائم ومعاينة الإقفال جزئية بقدر القيود المربوطة ومقابلاتها المقترحة، وليست قوائم رسمية معتمدة.",
            };
            if (accountRows.Any(r => r.Note.Length > 0))
                warnings.Add(
                    "توجد حسابات برصيد عكس طبيعتها (معلّمة ⚠) — تُراجع ولا تُخفى.");

            // حراس تحقق + خطة decimal ببوابات مغلقة (فتحها
            // قرار سند/باشمهندس) + عهد كل شخص من الرسمي كما
            // هي — كلها قراءة، لا رقم يتغير بعرضها.
            var guardReport = ShadowGuardLogic.Evaluate(
                allMovements, asOf, mapping, reconciliation,
                accountRows.Where(r => r.Note.Length > 0)
                    .Select(r => r.Code));
            if (guardReport.HasBlockers
                && !blockers.Any(b => b.Contains("حراس")))
                blockers.Insert(0,
                    $"حراس التحقق بها {guardReport.BlockerCount} مانعًا — راجع تبويب التحقق والحراس قبل أي إقفال.");
            var custodyRows = TreasuryBalanceService
                .GetBreakdown(movementList).CustodyByPerson
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new ShadowScreenRow(
                    BridgeChart.CustodyCode, p.Key,
                    p.Value > 0m ? Money(p.Value) : string.Empty,
                    p.Value < 0m ? Money(-p.Value) : string.Empty,
                    Money(p.Value) + " " + Side(p.Value),
                    p.Value < 0m ? "⚠ عهدة سالبة" : string.Empty))
                .ToList();

            return new ShadowLedgerScreenModel(
                asOf.Date, reconciliation, trialRows,
                $"إجمالي أرصدة المدين {Money(trial.TotalDebitBalances)} = " +
                $"إجمالي أرصدة الدائن {Money(trial.TotalCreditBalances)}" +
                (trial.IsBalanced ? " ✓ متوازن" : $" ✗ فرق {Money(trial.Difference)}"),
                accountRows, incomeRows,
                $"إيرادات {Money(income.TotalRevenue)} − مصروفات " +
                $"{Money(income.TotalExpense)} = " +
                (income.IsProfit ? "صافي ربح " : "صافي خسارة ") +
                Money(Math.Abs(income.NetProfit)) + " (ظلّي جزئي)",
                sheetRows,
                $"أصول {Money(sheet.TotalAssets)} | التزامات وحقوق ملكية " +
                $"ونتيجة غير مقفلة {Money(sheet.TotalLiabilitiesAndEquity)}" +
                (sheet.IsBalanced ? " ✓ متوازنة" : $" ✗ فرق {Money(sheet.Difference)}"),
                closingRows, blockers,
                mapping.Unmapped.Select(u =>
                    $"حركة {u.TreasuryTransactionId} ({u.Type}) بمبلغ " +
                    $"{Money(u.Amount)}: {u.ReasonArabic}").ToList(),
                mapping.Skipped.Select(u =>
                    $"حركة {u.TreasuryTransactionId} ({u.Type}): {u.ReasonArabic}")
                    .ToList(),
                mapping.AssumptionsUsedArabic, warnings,
                mapping.DraftEntries.Count, posted.Count,
                guardReport, custodyRows);
        }

        /// <summary>
        /// أسطر دفتر حساب واحد للعرض (نفس الربط والترحيل
        /// الذاكري)، بلا أي كتابة. حساب غير موجود = قائمة
        /// فارغة مع سبب في أول سطر؟ لا: خطأ صريح للمستدعي
        /// عبر <see cref="ArgumentException"/> من الدفتر.
        /// </summary>
        public static IReadOnlyList<ShadowLedgerLineRow> LedgerLines(
            IEnumerable<TreasuryTransaction> movements,
            string accountCode, DateTime asOf,
            CounterpartMap? counterparts = null)
        {
            ArgumentNullException.ThrowIfNull(movements);
            var chart = BridgeChart.Create();
            var movementList = movements
                .Where(m => m.Date.Date <= asOf.Date).ToList();
            var mapping = ShadowJournalMapper.Map(
                movementList, chart,
                counterparts ?? CounterpartMap.ProposedDefaults());
            var posted = new List<JournalEntry>();
            foreach (var draft in mapping.DraftEntries)
                if (JournalEntryLogic.TryPost(
                        draft, chart, out var entry, out _)
                    && entry is not null)
                    posted.Add(entry);
            var ledger = GeneralLedgerLogic.BuildLedger(
                chart, posted, accountCode,
                DateTime.MinValue.AddYears(2000), asOf);
            return ledger.Lines.Select(l => new ShadowLedgerLineRow(
                l.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                l.EntryId, l.Description,
                l.Debit > 0m ? Money(l.Debit) : string.Empty,
                l.Credit > 0m ? Money(l.Credit) : string.Empty,
                Money(l.RunningBalance) + " " + Side(l.RunningBalance)))
                .ToList();
        }
    }
}
