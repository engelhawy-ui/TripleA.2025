using SimpleAccountingAppNew.Models;
using PeriodEntity = SimpleAccountingAppNew.Models.AccountingPeriod;

namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>
    /// صف فترة واحد في شاشة إدارة الفترات: شهر من السنة
    /// المعروضة بحالته الفعلية (غياب صف قفل = مفتوحة كما
    /// في الخدمة) وبيانات قفله وإعادة فتحه، وما يجوز عليه
    /// من إجراءات بحسب حالته وحدها — الصلاحية تفرضها
    /// الشاشة والخدمة والحارس المركزي فوق ذلك.
    /// </summary>
    public sealed record PeriodScreenRow(
        PeriodKey Period,
        AccountingPeriodState State,
        string StateLabel,
        string? ClosedByUsername,
        DateTime? ClosedAtUtc,
        int ReopenCount,
        string? LastReopenReason)
    {
        public string PeriodLabel => Period.ToString();
        public string ClosedByText => ClosedByUsername ?? "—";
        public string ClosedAtText => ClosedAtUtc.HasValue
            ? ClosedAtUtc.Value.ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm")
            : "—";
        public string LastReopenReasonText =>
            string.IsNullOrWhiteSpace(LastReopenReason)
                ? "—" : LastReopenReason;

        /// <summary>الإقفال المبدئي من المفتوحة فقط.</summary>
        public bool CanSoftClose =>
            State == AccountingPeriodState.Open;

        /// <summary>الإقفال النهائي من المبدئي فقط (بمطابقة وتسلسل في الخدمة).</summary>
        public bool CanClose =>
            State == AccountingPeriodState.SoftClosed;

        /// <summary>إعادة الفتح من المبدئي أو النهائي بسبب ومعتمِد آخر.</summary>
        public bool CanReopen =>
            State != AccountingPeriodState.Open;
    }

    /// <summary>
    /// إقرار مطابقة ما قبل الإقفال النهائي كما يجمعه
    /// المسؤول في الشاشة: لا مجمّع تلقائي لمجاميع المطابقة
    /// من القاعدة بعد (PreCloseReconciliationLogic يقيّم
    /// مجاميع يمررها مستدعٍ)، فالإقرار الصريح ببنوده
    /// الأربعة هو ما يمرَّر للخدمة، ويُكتب نصه في سبب حدث
    /// الإقفال فيبقى من أقرّ وبماذا في سجل الأحداث — لا
    /// «نجحت المطابقة» صامتة بلا صاحب.
    /// </summary>
    public sealed record PreCloseAttestation(
        bool TreasuryCountedMatches,
        bool BankStatementMatchesOrNotApplicable,
        bool SubledgersMatchControl,
        bool NoUnpostedOrFutureEntries)
    {
        public bool CanClose =>
            TreasuryCountedMatches
            && BankStatementMatchesOrNotApplicable
            && SubledgersMatchControl
            && NoUnpostedOrFutureEntries;

        /// <summary>نص الإقرار لسبب حدث الإقفال النهائي.</summary>
        public string ReasonText(string? extraReason)
        {
            string attestation =
                "إقرار مطابقة ما قبل الإقفال: جرد الخزينة مطابق، " +
                "وكشف البنك مطابق أو غير منطبق، وأستاذا العملاء/" +
                "الموردين المساعدان مطابقان للرقابي، ولا مسودات " +
                "غير مرحّلة ولا قيود مستقبلية التاريخ داخل الفترة.";
            return string.IsNullOrWhiteSpace(extraReason)
                ? attestation
                : attestation + " " + extraReason.Trim();
        }
    }

    /// <summary>
    /// منطق شاشة إدارة الفترات النقي (بلا واجهة ولا قاعدة):
    /// صفوف سنة كاملة من صفوف القفل المسجلة، وتسميات
    /// الحالات بالعربية. الانتقالات نفسها في
    /// AccountingPeriodService والحارس المركزي.
    /// </summary>
    public static class PeriodScreenLogic
    {
        public static string StateLabel(AccountingPeriodState state) =>
            state switch
            {
                AccountingPeriodState.Open => "مفتوحة",
                AccountingPeriodState.SoftClosed => "إقفال مبدئي",
                AccountingPeriodState.Closed => "مقفلة نهائيًا",
                _ => state.ToString()
            };

        /// <summary>
        /// شهور سنة معروضة الاثنا عشر بترتيبها، من صفوف
        /// القفل المسجلة (ما لا صف له مفتوح). صفوف سنوات
        /// أخرى تُتجاهل هنا ولا تُخفى من الخدمة.
        /// </summary>
        public static IReadOnlyList<PeriodScreenRow> BuildYearRows(
            int year, IEnumerable<PeriodEntity> recorded)
        {
            ArgumentNullException.ThrowIfNull(recorded);
            var byMonth = recorded
                .Where(p => p.Year == year)
                .GroupBy(p => p.Month)
                .ToDictionary(g => g.Key, g => g.First());
            var rows = new List<PeriodScreenRow>(12);
            for (int month = 1; month <= 12; month++)
            {
                byMonth.TryGetValue(month, out var row);
                var state = row?.Status
                    ?? AccountingPeriodState.Open;
                rows.Add(new PeriodScreenRow(
                    new PeriodKey(year, month),
                    state,
                    StateLabel(state),
                    row?.ClosedByUsername,
                    row?.ClosedAtUtc,
                    row?.ReopenCount ?? 0,
                    row?.LastReopenReason));
            }
            return rows;
        }
    }
}
