
namespace SimpleAccountingAppNew.Services.Plan4.Finance
{
    /// <summary>
    /// التزام مالي قبل الفاتورة (عقد/أمر شراء/مستخلص متوقع):
    /// مبلغ ملتزم به لم يتحول كله بعد إلى فواتير. المدخلات
    /// مجاميع مرحّلة من المستندات الفعلية — هذه الطبقة تحسب
    /// ولا تقرأ قاعدة بيانات ولا تنشئ قيودًا.
    /// </summary>
    public sealed class Plan4CommitmentInput
    {
        public string Id { get; init; } = string.Empty;
        public string PartyId { get; init; } = string.Empty;
        public string PartyName { get; init; } = string.Empty;
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;

        /// <summary>إجمالي الالتزام التعاقدي.</summary>
        public decimal CommittedAmount { get; init; }

        /// <summary>ما صُدرت به فواتير/مستخلصات حتى الآن.</summary>
        public decimal InvoicedAmount { get; init; }

        /// <summary>ما سُدد/حُصّل فعلًا، شاملًا أي دفعة مقدمة.</summary>
        public decimal PaidAmount { get; init; }
    }

    /// <summary>حالة الالتزام الأساسية، بأولوية من الأشد للأخف.</summary>
    public enum Plan4CommitmentStatus
    {
        Empty = 0,
        Open = 1,
        PartiallyInvoiced = 2,
        FullyInvoicedUnpaid = 3,
        PartiallyPaid = 4,
        AdvancePaid = 5,
        OverInvoiced = 6,
        Settled = 7
    }

    /// <summary>
    /// علامات مركّبة لا يخفيها وصف الحالة الواحد: التزام قد
    /// يكون مفوترًا بالكامل ومدفوعًا جزئيًا في وقت واحد.
    /// </summary>
    [Flags]
    public enum Plan4CommitmentFlags
    {
        None = 0,
        FullyInvoiced = 1,
        OverInvoiced = 2,
        PaidAheadOfInvoice = 4,
        Settled = 8
    }

    /// <summary>
    /// سطر التزام محسوب. الهوية الحاكمة:
    /// RemainingObligation = max(0, max(Committed, Invoiced) - Paid)
    /// لأن الفوترة الزائدة عن الالتزام ترفع السقف الفعلي،
    /// والدفعة المقدمة تخفض المتبقي قبل صدور فاتورتها.
    /// </summary>
    public sealed class Plan4CommitmentLine
    {
        public string Id { get; init; } = string.Empty;
        public string PartyId { get; init; } = string.Empty;
        public string PartyName { get; init; } = string.Empty;
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal CommittedAmount { get; init; }
        public decimal InvoicedAmount { get; init; }
        public decimal PaidAmount { get; init; }

        /// <summary>الملتزم به ولم يُفوتر بعد: max(0, Committed-Invoiced).</summary>
        public decimal UninvoicedRemaining { get; init; }

        /// <summary>المفوتر ولم يُسدد بعد (يدخل أعمار AR/AP).</summary>
        public decimal InvoicedOutstanding { get; init; }

        /// <summary>المدفوع فوق المفوتر: دفعة مقدمة أو سداد مبكر.</summary>
        public decimal AdvanceAmount { get; init; }

        /// <summary>المفوتر فوق الالتزام التعاقدي.</summary>
        public decimal OverInvoicedAmount { get; init; }

        /// <summary>المدفوع فوق أكبر الالتزام والمفوتر.</summary>
        public decimal OverPaidAmount { get; init; }

        /// <summary>كل ما تبقى لتسوية الالتزام، مفوترًا أو لا.</summary>
        public decimal RemainingObligation { get; init; }

        /// <summary>نسبة المفوتر من الالتزام، null إذا الالتزام صفر.</summary>
        public decimal? InvoicedPercent { get; init; }

        /// <summary>نسبة المدفوع من الالتزام، null إذا الالتزام صفر.</summary>
        public decimal? PaidPercent { get; init; }

        public Plan4CommitmentStatus Status { get; init; }
        public Plan4CommitmentFlags Flags { get; init; }
    }

    /// <summary>مجاميع اتجاه واحد وعملة واحدة — لا خلط بينهما.</summary>
    public sealed class Plan4CommitmentSummary
    {
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public int Count { get; init; }
        public decimal TotalCommitted { get; init; }
        public decimal TotalInvoiced { get; init; }
        public decimal TotalPaid { get; init; }
        public decimal TotalUninvoicedRemaining { get; init; }
        public decimal TotalInvoicedOutstanding { get; init; }
        public decimal TotalAdvance { get; init; }
        public decimal TotalOverInvoiced { get; init; }
        public decimal TotalOverPaid { get; init; }
        public decimal TotalRemainingObligation { get; init; }
        public IReadOnlyList<Plan4CommitmentLine> Lines { get; init; }
            = Array.Empty<Plan4CommitmentLine>();
    }

    /// <summary>
    /// نتيجة حساب الالتزامات: ملخص لكل (اتجاه، عملة) مرتب
    /// حتميًا، وتنبيهات عربية صريحة للشذوذ المحاسبي بدل
    /// ابتلاعه في الأرقام.
    /// </summary>
    public sealed class Plan4CommitmentResult
    {
        public IReadOnlyList<Plan4CommitmentSummary> Summaries { get; init; }
            = Array.Empty<Plan4CommitmentSummary>();
        public IReadOnlyList<string> Warnings { get; init; }
            = Array.Empty<string>();
    }

    /// <summary>
    /// منطق نقي للالتزامات قبل الفاتورة: التزام/مفوتر/مدفوع/
    /// متبقٍ. المدخلات السالبة أو المعرّفات المكررة داخل
    /// الاتجاه الواحد خطأ صريح، أما الفوترة الزائدة والدفعة
    /// المقدمة فواقع مشروع يظهر رقمًا وتنبيهًا لا رفضًا.
    /// </summary>
    public static class Plan4CommitmentLedger
    {
        public static Plan4CommitmentLine Calculate(Plan4CommitmentInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var id = Plan4FinanceGuard.RequireId(input.Id, nameof(input.Id));
            var currency = Plan4FinanceGuard.RequireCurrency(input.Currency);
            Plan4FinanceGuard.RequireNonNegative(
                input.CommittedAmount, nameof(input.CommittedAmount));
            Plan4FinanceGuard.RequireNonNegative(
                input.InvoicedAmount, nameof(input.InvoicedAmount));
            Plan4FinanceGuard.RequireNonNegative(
                input.PaidAmount, nameof(input.PaidAmount));

            var committed = input.CommittedAmount;
            var invoiced = input.InvoicedAmount;
            var paid = input.PaidAmount;
            var ceiling = Math.Max(committed, invoiced);

            var flags = Plan4CommitmentFlags.None;
            if (committed > 0m && invoiced >= committed)
                flags |= Plan4CommitmentFlags.FullyInvoiced;
            if (invoiced > committed)
                flags |= Plan4CommitmentFlags.OverInvoiced;
            if (paid > invoiced)
                flags |= Plan4CommitmentFlags.PaidAheadOfInvoice;
            if (ceiling > 0m && paid >= ceiling)
                flags |= Plan4CommitmentFlags.Settled;

            return new Plan4CommitmentLine
            {
                Id = id,
                PartyId = (input.PartyId ?? string.Empty).Trim(),
                PartyName = (input.PartyName ?? string.Empty).Trim(),
                Direction = input.Direction,
                Currency = currency,
                CommittedAmount = committed,
                InvoicedAmount = invoiced,
                PaidAmount = paid,
                UninvoicedRemaining = Math.Max(0m, committed - invoiced),
                InvoicedOutstanding = Math.Max(0m, invoiced - paid),
                AdvanceAmount = Math.Max(0m, paid - invoiced),
                OverInvoicedAmount = Math.Max(0m, invoiced - committed),
                OverPaidAmount = Math.Max(0m, paid - ceiling),
                RemainingObligation = Math.Max(0m, ceiling - paid),
                InvoicedPercent =
                    Plan4FinanceGuard.Percent(invoiced, committed),
                PaidPercent = Plan4FinanceGuard.Percent(paid, committed),
                Status = DeriveStatus(committed, invoiced, paid, ceiling),
                Flags = flags
            };
        }

        public static Plan4CommitmentResult Summarize(
            IEnumerable<Plan4CommitmentInput> inputs)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            var lines = inputs.Select(Calculate).ToList();

            var duplicate = lines
                .GroupBy(l => (l.Direction, l.Id))
                .FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                throw new ArgumentException(
                    $"معرّف التزام مكرر داخل الاتجاه الواحد: {duplicate.Key.Id}",
                    nameof(inputs));

            var warnings = new List<string>();
            foreach (var line in lines)
            {
                if (line.OverInvoicedAmount > 0m)
                    warnings.Add(
                        $"الالتزام {line.Id}: المفوتر يتجاوز الالتزام " +
                        $"بمبلغ {line.OverInvoicedAmount:0.00} {line.Currency}.");
                if (line.OverPaidAmount > 0m)
                    warnings.Add(
                        $"الالتزام {line.Id}: المدفوع يتجاوز الالتزام " +
                        $"والمفوتر بمبلغ {line.OverPaidAmount:0.00} {line.Currency}.");
                if (line.Status == Plan4CommitmentStatus.Empty)
                    warnings.Add(
                        $"الالتزام {line.Id}: كل المبالغ صفر، لا التزام فعليًا.");
            }

            var summaries = lines
                .GroupBy(l => (l.Direction, l.Currency))
                .OrderBy(g => g.Key.Direction)
                .ThenBy(g => g.Key.Currency, StringComparer.Ordinal)
                .Select(g => new Plan4CommitmentSummary
                {
                    Direction = g.Key.Direction,
                    Currency = g.Key.Currency,
                    Count = g.Count(),
                    TotalCommitted = g.Sum(l => l.CommittedAmount),
                    TotalInvoiced = g.Sum(l => l.InvoicedAmount),
                    TotalPaid = g.Sum(l => l.PaidAmount),
                    TotalUninvoicedRemaining =
                        g.Sum(l => l.UninvoicedRemaining),
                    TotalInvoicedOutstanding =
                        g.Sum(l => l.InvoicedOutstanding),
                    TotalAdvance = g.Sum(l => l.AdvanceAmount),
                    TotalOverInvoiced = g.Sum(l => l.OverInvoicedAmount),
                    TotalOverPaid = g.Sum(l => l.OverPaidAmount),
                    TotalRemainingObligation =
                        g.Sum(l => l.RemainingObligation),
                    Lines = g.OrderBy(l => l.Id, StringComparer.Ordinal)
                        .ToList()
                })
                .ToList();

            return new Plan4CommitmentResult
            {
                Summaries = summaries,
                Warnings = warnings
            };
        }

        private static Plan4CommitmentStatus DeriveStatus(
            decimal committed, decimal invoiced, decimal paid, decimal ceiling)
        {
            if (committed == 0m && invoiced == 0m && paid == 0m)
                return Plan4CommitmentStatus.Empty;
            if (ceiling > 0m && paid >= ceiling)
                return Plan4CommitmentStatus.Settled;
            if (invoiced > committed)
                return Plan4CommitmentStatus.OverInvoiced;
            if (paid > invoiced)
                return Plan4CommitmentStatus.AdvancePaid;
            if (paid > 0m)
                return Plan4CommitmentStatus.PartiallyPaid;
            if (committed > 0m && invoiced >= committed)
                return Plan4CommitmentStatus.FullyInvoicedUnpaid;
            if (invoiced > 0m)
                return Plan4CommitmentStatus.PartiallyInvoiced;
            return Plan4CommitmentStatus.Open;
        }
    }
}
