
namespace SimpleAccountingAppNew.Services.DoubleEntry
{
    /// <summary>حالة القيد: مسودة قابلة للتعديل، مرحّل نهائي، أو معكوس بقيد عكسي.</summary>
    public enum JournalEntryStatus
    {
        Draft,    // مسودة — لا تدخل الدفتر ولا القوائم
        Posted,   // مرحّل — نهائي، تصحيحه بقيد عكسي فقط
        Reversed  // عُكس بقيد عكسي مرحّل (يبقى في الدفتر ويقابله العكسي)
    }

    /// <summary>
    /// سطر قيد: جانب واحد فقط (مدين أو دائن) بمبلغ موجب.
    /// <see cref="ProjectRef"/> بُعد اختياري للمشروع/القطعة (مركز تكلفة)
    /// بلا أي ربط بجداول قائمة في هذه المرحلة.
    /// </summary>
    public sealed record JournalLine(
        string AccountCode,
        decimal Debit,
        decimal Credit,
        string? Memo = null,
        string? ProjectRef = null)
    {
        public static JournalLine DebitLine(string accountCode, decimal amount,
            string? memo = null, string? projectRef = null) =>
            new(accountCode, amount, 0m, memo, projectRef);

        public static JournalLine CreditLine(string accountCode, decimal amount,
            string? memo = null, string? projectRef = null) =>
            new(accountCode, 0m, amount, memo, projectRef);
    }

    /// <summary>
    /// قيد يومية مزدوج. المبالغ decimal بالجنيه والقروش (منزلتان عشريتان
    /// كحد أقصى — لا تقريب صامت أبدًا). التوازن مدين = دائن مساواة تامة.
    /// </summary>
    public sealed record JournalEntry(
        string Id,
        DateTime Date,
        string Description,
        IReadOnlyList<JournalLine> Lines,
        string? Reference = null,
        JournalEntryStatus Status = JournalEntryStatus.Draft,
        string? ReversesEntryId = null,
        string? ReversedByEntryId = null)
    {
        public decimal TotalDebit => Lines.Sum(l => l.Debit);
        public decimal TotalCredit => Lines.Sum(l => l.Credit);
        public bool IsBalanced => TotalDebit == TotalCredit && TotalDebit > 0m;
    }

    /// <summary>
    /// التحقق والترحيل والعكس — منطق نقي بلا حالة. الترحيل لا يعدّل
    /// القيد الأصلي؛ ينتج نسخة مرحّلة، والتصحيح الوحيد بعد الترحيل
    /// هو قيد عكسي مرحّل يقابل الأصل في الدفتر (أثر تدقيق كامل).
    /// </summary>
    public static class JournalEntryLogic
    {
        /// <summary>كل أخطاء القيد بالعربية؛ قائمة فارغة = صالح للترحيل.</summary>
        public static IReadOnlyList<string> Validate(
            JournalEntry entry, ChartOfAccounts chart)
        {
            var errors = new List<string>();
            if (entry is null) { errors.Add("القيد غير موجود."); return errors; }
            if (chart is null) { errors.Add("شجرة الحسابات غير موجودة."); return errors; }

            if (string.IsNullOrWhiteSpace(entry.Id))
                errors.Add("القيد بلا رقم/معرّف.");
            if (entry.Date == default)
                errors.Add("القيد بلا تاريخ.");
            if (string.IsNullOrWhiteSpace(entry.Description))
                errors.Add("القيد بلا بيان.");
            if (entry.Lines is null || entry.Lines.Count < 2)
                errors.Add("القيد المزدوج يحتاج سطرين على الأقل (مدين ودائن).");

            foreach (var line in entry.Lines ?? Array.Empty<JournalLine>())
            {
                var account = chart.Find(line.AccountCode);
                if (account is null)
                    errors.Add($"الحساب {line.AccountCode} غير موجود في الشجرة.");
                else
                {
                    if (!account.IsPostable)
                        errors.Add($"الحساب {account.Code} ({account.NameAr}) تجميعي؛ الترحيل على حساب فرعي فقط.");
                    if (!account.IsActive)
                        errors.Add($"الحساب {account.Code} ({account.NameAr}) موقوف.");
                }

                if (line.Debit < 0m || line.Credit < 0m)
                    errors.Add($"سطر الحساب {line.AccountCode}: مبلغ سالب غير مقبول؛ اعكس الجانب بدلًا من السالب.");
                if (line.Debit > 0m && line.Credit > 0m)
                    errors.Add($"سطر الحساب {line.AccountCode}: مدين ودائن معًا في سطر واحد.");
                if (line.Debit == 0m && line.Credit == 0m)
                    errors.Add($"سطر الحساب {line.AccountCode}: مبلغ صفري.");
                if (HasMoreThanTwoDecimals(line.Debit) ||
                    HasMoreThanTwoDecimals(line.Credit))
                    errors.Add($"سطر الحساب {line.AccountCode}: مبلغ بأكثر من منزلتين عشريتين (قروش)؛ لا تقريب صامت.");
            }

            if (entry.Lines is { Count: >= 2 } &&
                entry.TotalDebit != entry.TotalCredit)
                errors.Add(
                    $"القيد غير متوازن: المدين {entry.TotalDebit:0.00} لا يساوي الدائن {entry.TotalCredit:0.00} " +
                    $"(الفرق {Math.Abs(entry.TotalDebit - entry.TotalCredit):0.00}).");

            return errors;
        }

        private static bool HasMoreThanTwoDecimals(decimal value) =>
            decimal.Round(value, 2) != value;

        /// <summary>ترحيل مسودة صالحة؛ أي خطأ يوقف الترحيل ويُعاد كما هو.</summary>
        public static bool TryPost(
            JournalEntry entry, ChartOfAccounts chart,
            out JournalEntry? posted, out IReadOnlyList<string> errors)
        {
            posted = null;
            if (entry is not null && entry.Status != JournalEntryStatus.Draft)
            {
                errors = new[] { "لا يُرحَّل إلا قيد مسودة." };
                return false;
            }
            errors = Validate(entry!, chart);
            if (errors.Count > 0) return false;
            posted = entry! with { Status = JournalEntryStatus.Posted };
            return true;
        }

        /// <summary>
        /// عكس قيد مرحّل: ينتج (الأصل بحالة معكوس، قيد عكسي مرحّل
        /// بتبديل المدين/الدائن). المسودة تُحذف لا تُعكس، والمعكوس
        /// لا يُعكس ثانية، والقيد العكسي نفسه لا يُعكس (يُصحَّح بقيد جديد).
        /// </summary>
        public static bool TryReverse(
            JournalEntry entry, ChartOfAccounts chart,
            string reversalId, DateTime reversalDate, string? reason,
            out JournalEntry? reversedOriginal,
            out JournalEntry? reversalEntry,
            out IReadOnlyList<string> errors)
        {
            reversedOriginal = null;
            reversalEntry = null;

            if (entry is null || entry.Status != JournalEntryStatus.Posted)
            {
                errors = new[] { "لا يُعكس إلا قيد مرحّل (المسودة تُعدَّل أو تُحذف)." };
                return false;
            }
            if (entry.ReversesEntryId is not null)
            {
                errors = new[] { "هذا قيد عكسي أصلًا؛ تصحيحه يكون بقيد جديد لا بعكسه." };
                return false;
            }
            if (string.IsNullOrWhiteSpace(reversalId) || reversalId == entry.Id)
            {
                errors = new[] { "القيد العكسي يحتاج معرّفًا جديدًا مختلفًا عن الأصل." };
                return false;
            }

            var mirror = entry.Lines
                .Select(l => new JournalLine(l.AccountCode, l.Credit, l.Debit,
                    l.Memo, l.ProjectRef))
                .ToList();
            var candidate = new JournalEntry(
                reversalId, reversalDate,
                "قيد عكسي للقيد " + entry.Id +
                    (string.IsNullOrWhiteSpace(reason) ? "" : " — " + reason.Trim()),
                mirror, entry.Reference,
                JournalEntryStatus.Draft, ReversesEntryId: entry.Id);

            if (!TryPost(candidate, chart, out reversalEntry, out errors))
                return false;

            reversedOriginal = entry with
            {
                Status = JournalEntryStatus.Reversed,
                ReversedByEntryId = reversalId
            };
            errors = Array.Empty<string>();
            return true;
        }
    }
}
