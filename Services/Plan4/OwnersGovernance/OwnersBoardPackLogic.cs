using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// خطة 4 — مهمة 58 (حزمة مجلس اتحاد الملاك): تجميع
    /// شهري واحد يعرضه المجلس كما هو — صناديق وتحصيل
    /// ومتأخرات وميزانية وفواتير مورد ومطابقة بنكية
    /// وإقفال واجتماعات وأوامر شغل — من لقطات صريحة
    /// يجهّزها المستدعي من بياناته المحفوظة. منطق نقي
    /// BCL فقط بلا اعتماد على طبقة الصناديق: الأرقام
    /// تدخل جاهزة بمسمياتها، والحزمة لا تحسب مالًا جديدًا
    /// ولا تخفي بندًا ناقصًا — الغائب يُكتب غائبًا.
    /// </summary>
    public sealed record OwnersBoardPackFundLine(
        string FundName, decimal Balance);

    public sealed record OwnersBoardPackArrearsLine(
        string UnitLabel, decimal OverdueAmount,
        int MaxDaysOverdue, string StageName);

    public sealed record OwnersBoardPackBudgetLine(
        string Category, string FundName,
        decimal PlannedAmount, decimal ActualAmount,
        bool IsOverBudget);

    public sealed record OwnersBoardPackInput(
        string AssociationName,
        int Year,
        int Month,
        DateOnly AsOf,
        IReadOnlyList<OwnersBoardPackFundLine> Funds,
        decimal TotalCharged,
        decimal TotalCollected,
        decimal? CollectionRatePercent,
        decimal TotalArrears,
        decimal AdvanceHeld,
        IReadOnlyList<OwnersBoardPackArrearsLine> TopArrears,
        IReadOnlyList<OwnersBoardPackBudgetLine> BudgetLines,
        int PendingVendorInvoices,
        decimal PendingVendorInvoicesAmount,
        int OverdueVendorInvoices,
        decimal? BankDifference,
        int UnmatchedBankLines,
        string PeriodCloseStatusText,
        int MeetingsHeldInMonth,
        int ResolutionsAdoptedInMonth,
        int OpenWorkOrders,
        int OverdueWorkOrders);

    public static class OwnersBoardPackLogic
    {
        private static readonly string[] MonthNames =
        {
            "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
            "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر",
            "ديسمبر"
        };

        /// <summary>نص حزمة المجلس كاملًا بترتيب ثابت قابل للطباعة.</summary>
        public static string Build(OwnersBoardPackInput input)
        {
            if (input == null)
                throw new OwnersGovernanceException(
                    "بيانات حزمة المجلس مطلوبة.");
            if (string.IsNullOrWhiteSpace(input.AssociationName))
                throw new OwnersGovernanceException(
                    "اسم الاتحاد مطلوب لحزمة المجلس.");
            if (input.Month < 1 || input.Month > 12
                || input.Year < 2000 || input.Year > 2100)
                throw new OwnersGovernanceException(
                    "شهر حزمة المجلس غير صالح.");
            if (input.Funds == null || input.TopArrears == null
                || input.BudgetLines == null)
                throw new OwnersGovernanceException(
                    "قوائم حزمة المجلس مطلوبة — مرّر فارغة " +
                    "لما لا يوجد، لا قيمة غائبة.");

            var text = new StringBuilder();
            text.AppendLine(
                $"حزمة مجلس اتحاد الملاك — {input.AssociationName.Trim()}");
            text.AppendLine(
                $"شهر {MonthNames[input.Month - 1]} {input.Year} " +
                $"| بتاريخ {input.AsOf:yyyy-MM-dd}");
            text.AppendLine(new string('=', 56));

            text.AppendLine("أرصدة الصناديق:");
            if (input.Funds.Count == 0)
                text.AppendLine("  لا صناديق مسجلة بعد.");
            foreach (var fund in input.Funds)
                text.AppendLine(
                    $"  {fund.FundName}: {Money(fund.Balance)} جنيه");
            text.AppendLine(
                $"  دفع مقدم محفوظ للوحدات: " +
                $"{Money(input.AdvanceHeld)} جنيه");

            text.AppendLine("التحصيل والمتأخرات:");
            text.AppendLine(
                $"  مطالب {Money(input.TotalCharged)} جنيه، " +
                $"محصّل {Money(input.TotalCollected)} جنيه، " +
                (input.CollectionRatePercent is { } rate
                    ? $"نسبة التحصيل {rate:0.00}%."
                    : "نسبة التحصيل غير معرّفة (لا مطالبات)."));
            text.AppendLine(
                $"  إجمالي المتأخرات: {Money(input.TotalArrears)} جنيه.");
            if (input.TopArrears.Count == 0)
                text.AppendLine("  لا وحدات عليها متأخرات.");
            foreach (var arrears in input.TopArrears
                         .OrderByDescending(a => a.OverdueAmount)
                         .ThenByDescending(a => a.MaxDaysOverdue))
                text.AppendLine(
                    $"  {arrears.UnitLabel}: متأخر " +
                    $"{Money(arrears.OverdueAmount)} جنيه، أقصى " +
                    $"تأخر {arrears.MaxDaysOverdue} يومًا — " +
                    arrears.StageName + ".");

            text.AppendLine("الميزانية (فعلي/موازنة):");
            if (input.BudgetLines.Count == 0)
                text.AppendLine(
                    "  لا ميزانية مسجلة لهذه السنة بعد.");
            foreach (var line in input.BudgetLines)
                text.AppendLine(
                    $"  {line.Category} ({line.FundName}): مخطط " +
                    $"{Money(line.PlannedAmount)}، فعلي " +
                    $"{Money(line.ActualAmount)} جنيه" +
                    (line.IsOverBudget ? " — تجاوز الموازنة." : "."));

            text.AppendLine("موردون ومطابقة وإقفال:");
            text.AppendLine(
                $"  فواتير مورد بانتظار الاعتماد/السداد: " +
                $"{input.PendingVendorInvoices} بإجمالي " +
                $"{Money(input.PendingVendorInvoicesAmount)} جنيه، " +
                $"منها فائتة الاستحقاق {input.OverdueVendorInvoices}.");
            text.AppendLine(input.BankDifference is { } difference
                ? $"  فرق المطابقة البنكية: {Money(difference)} جنيه، " +
                  $"سطور كشف غير مطابَقة {input.UnmatchedBankLines}."
                : "  لا حساب بنكي مسجل بعد — لا مطابقة بنكية.");
            text.AppendLine(
                $"  حالة إقفال الشهر: {input.PeriodCloseStatusText}");

            text.AppendLine("حوكمة وصيانة:");
            text.AppendLine(
                $"  اجتماعات منعقدة في الشهر: " +
                $"{input.MeetingsHeldInMonth}، قرارات معتمدة فيه: " +
                $"{input.ResolutionsAdoptedInMonth}.");
            text.AppendLine(
                $"  أوامر شغل مفتوحة: {input.OpenWorkOrders}، " +
                $"منها متأخرة {input.OverdueWorkOrders}.");
            return text.ToString().TrimEnd();
        }

        private static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);
    }
}
