
namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>حالة فترة محاسبية شهرية.</summary>
    public enum AccountingPeriodState
    {
        /// <summary>مفتوحة: إدخال وتعديل عادي.</summary>
        Open,
        /// <summary>إقفال مبدئي: قيود تسوية معتمدة فقط، بانتظار المطابقة النهائية.</summary>
        SoftClosed,
        /// <summary>مقفلة نهائيًا: لا ترحيل ولا تعديل ولا حذف.</summary>
        Closed
    }

    /// <summary>هوية فترة شهرية قابلة للمقارنة والترتيب.</summary>
    public readonly record struct PeriodKey(int Year, int Month)
        : IComparable<PeriodKey>
    {
        public static PeriodKey FromDate(DateOnly date) => new(date.Year, date.Month);
        public static PeriodKey FromDate(DateTime date) => new(date.Year, date.Month);

        public bool IsValid => Year is >= 2000 and <= 2100 && Month is >= 1 and <= 12;
        public DateOnly FirstDay => new(Year, Month, 1);
        public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);
        public PeriodKey Next => Month == 12 ? new(Year + 1, 1) : new(Year, Month + 1);
        public PeriodKey Previous => Month == 1 ? new(Year - 1, 12) : new(Year, Month - 1);
        public bool Contains(DateOnly date) => FromDate(date) == this;
        public int CompareTo(PeriodKey other) =>
            Year != other.Year ? Year.CompareTo(other.Year)
                               : Month.CompareTo(other.Month);
        public override string ToString() => $"{Year:0000}-{Month:00}";
        public static bool operator <(PeriodKey a, PeriodKey b) => a.CompareTo(b) < 0;
        public static bool operator >(PeriodKey a, PeriodKey b) => a.CompareTo(b) > 0;
        public static bool operator <=(PeriodKey a, PeriodKey b) => a.CompareTo(b) <= 0;
        public static bool operator >=(PeriodKey a, PeriodKey b) => a.CompareTo(b) >= 0;
    }

    /// <summary>قرار إقفال/إعادة فتح مع أسباب الرفض بالعربية.</summary>
    public sealed record PeriodDecision(bool Allowed, IReadOnlyList<string> Reasons)
    {
        public static PeriodDecision Allow() => new(true, Array.Empty<string>());
    }

    /// <summary>
    /// منطق إقفال الفترات النقي بلا قاعدة ولا واجهة:
    /// إقفال متسلسل (لا يُقفل شهر قبل سابقه)، إقفال مبدئي ثم نهائي،
    /// النهائي مشروط بنجاح مطابقة ما قبل القفل، وإعادة الفتح بسبب
    /// مكتوب واعتماد شخص آخر (لا اعتماد ذاتي) وبشرط ألا تكون فترة
    /// لاحقة مقفلة. الحارس هنا قرار فقط؛ فرضه على كل مسارات الحفظ
    /// خطوة ربط لاحقة موثقة في وثيقة الربط.
    /// </summary>
    public static class PeriodClosingLogic
    {
        /// <summary>انتقالات الحالة المسموحة بلا قرار خاص.</summary>
        public static bool IsTransitionAllowed(
            AccountingPeriodState from, AccountingPeriodState to) =>
            (from, to) switch
            {
                (AccountingPeriodState.Open, AccountingPeriodState.SoftClosed) => true,
                (AccountingPeriodState.SoftClosed, AccountingPeriodState.Open) => true,
                (AccountingPeriodState.SoftClosed, AccountingPeriodState.Closed) => true,
                // إعادة فتح المقفلة نهائيًا لا تمر من هنا: EvaluateReopen فقط.
                _ => false
            };

        /// <summary>
        /// هل يُقبل ترحيل/تعديل بتاريخ داخل فترة بهذه الحالة؟
        /// المبدئية تقبل قيود التسوية المعتمدة فقط.
        /// </summary>
        public static bool CanPost(
            AccountingPeriodState state, bool isApprovedAdjustment = false) =>
            state switch
            {
                AccountingPeriodState.Open => true,
                AccountingPeriodState.SoftClosed => isApprovedAdjustment,
                _ => false
            };

        /// <summary>سبب عربي لرفض الترحيل، أو فارغ إن كان مسموحًا.</summary>
        public static string PostRejectionReason(
            PeriodKey period, AccountingPeriodState state,
            bool isApprovedAdjustment = false)
        {
            if (CanPost(state, isApprovedAdjustment)) return string.Empty;
            return state == AccountingPeriodState.Closed
                ? $"الفترة {period} مقفلة نهائيًا — سجّل القيد في فترة مفتوحة أو اطلب إعادة فتح معتمدة."
                : $"الفترة {period} في إقفال مبدئي — قيود التسوية المعتمدة فقط.";
        }

        /// <summary>
        /// تقييم الإقفال النهائي. previousState = null تعني أول فترة
        /// في النظام (لا سابق لها). reconciliationCanClose تأتي من
        /// PreCloseReconciliationLogic ولا تُحسب هنا.
        /// </summary>
        public static PeriodDecision EvaluateClose(
            PeriodKey period,
            AccountingPeriodState state,
            AccountingPeriodState? previousState,
            bool reconciliationCanClose,
            int reconciliationBlockers = 0)
        {
            var reasons = new List<string>();
            if (!period.IsValid)
                reasons.Add("الفترة غير صالحة.");
            if (state == AccountingPeriodState.Closed)
                reasons.Add($"الفترة {period} مقفلة نهائيًا بالفعل.");
            else if (state == AccountingPeriodState.Open)
                reasons.Add(
                    $"الفترة {period} ما زالت مفتوحة — الإقفال المبدئي أولًا ثم المطابقة ثم النهائي.");
            if (previousState.HasValue
                && previousState.Value != AccountingPeriodState.Closed)
                reasons.Add(
                    $"الفترة السابقة {period.Previous} غير مقفلة نهائيًا — الإقفال بالتسلسل.");
            if (!reconciliationCanClose)
                reasons.Add(reconciliationBlockers > 0
                    ? $"مطابقة ما قبل القفل بها {reconciliationBlockers} مانع لم يُحل."
                    : "مطابقة ما قبل القفل لم تنجح بعد.");
            return reasons.Count == 0
                ? PeriodDecision.Allow()
                : new PeriodDecision(false, reasons);
        }

        /// <summary>
        /// تقييم إعادة فتح فترة مقفلة (مبدئيًا أو نهائيًا): سبب مكتوب،
        /// معتمِد غير الطالب، ولا فترة لاحقة مقفلة نهائيًا.
        /// </summary>
        public static PeriodDecision EvaluateReopen(
            PeriodKey period,
            AccountingPeriodState state,
            bool laterPeriodClosed,
            string? reason,
            string? requestedBy,
            string? approvedBy)
        {
            var reasons = new List<string>();
            if (state == AccountingPeriodState.Open)
                reasons.Add($"الفترة {period} مفتوحة بالفعل.");
            if (laterPeriodClosed)
                reasons.Add(
                    "توجد فترة لاحقة مقفلة نهائيًا — أعد فتح الفترات بترتيب عكسي.");
            if (string.IsNullOrWhiteSpace(reason))
                reasons.Add("إعادة الفتح تتطلب سببًا مكتوبًا يُحفظ في سجل التدقيق.");
            string req = (requestedBy ?? string.Empty).Trim();
            string app = (approvedBy ?? string.Empty).Trim();
            if (req.Length == 0 || app.Length == 0)
                reasons.Add("إعادة الفتح تتطلب طالبًا ومعتمِدًا معروفين.");
            else if (string.Equals(req, app, StringComparison.OrdinalIgnoreCase))
                reasons.Add("لا اعتماد ذاتي: معتمِد إعادة الفتح يجب أن يكون شخصًا آخر.");
            return reasons.Count == 0
                ? PeriodDecision.Allow()
                : new PeriodDecision(false, reasons);
        }
    }
}
