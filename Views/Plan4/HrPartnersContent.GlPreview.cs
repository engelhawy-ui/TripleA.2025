using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.GlLinks;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// خطة 4 — مهام 73/74/75: معاينة قيود GL الظلية من
    /// صفحة HR والشركاء وجدول الساعات ببيانات الصفحة
    /// نفسها: استحقاق رواتب من آخر قسائم محسوبة، إعادة
    /// تصنيف تكلفة عمالة المشروعات من الطاقات والساعات،
    /// وقوائم شركاء من قيود رأس مالهم وجاريهم. معاينة
    /// فقط بلا ترحيل ولا حفظ قيد: تفعيل الاستحقاق مع
    /// مصروف الرواتب النقدي القائم معًا يضاعف المصروف،
    /// واختيار أساس الاعتراف قرار تفعيل لاحق معلن في
    /// نتيجة المعاينة لا يُتخذ صامتًا هنا.
    /// </summary>
    public partial class HrPartnersContent
    {
        private void PreviewGlShadow_Click(
            object sender, RoutedEventArgs e)
        {
            var chart = GlChartOfAccounts
                .DefaultProposedChart();
            var parts = new List<string>();
            var today = DateOnly.FromDateTime(DateTime.Today);

            // 73: استحقاق الرواتب الظلي.
            try
            {
                if (_lastPayslips.Count == 0)
                {
                    parts.Add(
                        "رواتب: لا قسائم محسوبة بعد؛ احسب "
                        + "المسير أولًا.");
                }
                else
                {
                    var period = _lastPayslips[0].PeriodLabel;
                    var entry = HrGlShadow.PayrollAccrualEntry(
                        chart, "PREVIEW-PAYROLL-" + period,
                        today, period, "OFFICE", _lastPayslips);
                    parts.Add(
                        "رواتب ظلية «" + period + "»: قيد "
                        + entry.Lines.Count + " سطرًا بمدين "
                        + Money(entry.Lines.Sum(l => l.Debit))
                        + " = دائن "
                        + Money(entry.Lines.Sum(l => l.Credit))
                        + " (صافي/استقطاعات/تكاليف توظيف "
                        + "مستحقة بموظفها).");
                }
            }
            catch (Exception ex)
            {
                parts.Add("رواتب ظلية مرفوضة: " + ex.Message);
            }

            // 75: تكلفة عمالة المشروعات من الساعات.
            try
            {
                if (_capacities.Count == 0)
                {
                    parts.Add(
                        "ساعات: لا طاقات مهندسين مدخلة بعد.");
                }
                else
                {
                    var from = TimesheetFromPicker.SelectedDate
                        is { } fromDate
                        ? DateOnly.FromDateTime(fromDate)
                        : today;
                    var to = TimesheetToPicker.SelectedDate
                        is { } toDate
                        ? DateOnly.FromDateTime(toDate)
                        : today;
                    var result = TimesheetProjectCostGl
                        .BuildPeriodEntry(
                            chart, "PREVIEW-TIMESHEET",
                            today,
                            from.ToString("yyyy-MM-dd")
                                + ".."
                                + to.ToString("yyyy-MM-dd"),
                            "OFFICE", _capacities,
                            _timesheetEntries, from, to);
                    var projects = result.Entry == null
                        ? "لا ساعات مشروع فلا قيد"
                        : string.Join(
                            "؛ ",
                            TimesheetProjectCostGl.ProjectCosts(
                                    PostPreview(chart, result.Entry))
                                .Select(p =>
                                    p.ProjectId + " "
                                    + Money(p.TotalCost)));
                    parts.Add(
                        "تكلفة مشروعات ظلية: "
                        + Money(result.ProjectLaborCost)
                        + " أُعيد تصنيفها من الرواتب ("
                        + projects + ")، وبقي بلا مشروع "
                        + Money(result.NoProjectCost)
                        + (result.UnallocatedEmployeeIds.Count > 0
                            ? "، وبلا ساعات مسجلة: "
                              + string.Join(
                                  "، ",
                                  result.UnallocatedEmployeeIds)
                            : string.Empty)
                        + ". إجمالي المصروف لا يتغير.");
                }
            }
            catch (Exception ex)
            {
                parts.Add(
                    "تكلفة مشروعات ظلية مرفوضة: " + ex.Message);
            }

            // 74: قوائم الشركاء من قيودهم الظلية.
            try
            {
                if (_partners.Count == 0)
                {
                    parts.Add("شركاء: لا شركاء مدخلين بعد.");
                }
                else
                {
                    var entries = new List<GlJournalEntry>();
                    foreach (var movement in _movements)
                    {
                        entries.Add(
                            PartnerGlShadow.CapitalMovementEntry(
                                chart,
                                "PREVIEW-CAP-" + movement.Id,
                                movement,
                                ShadowCashChannel.Cash));
                    }
                    foreach (var current in _currentEntries)
                    {
                        entries.Add(
                            PartnerGlShadow.CurrentEntry(
                                chart,
                                "PREVIEW-CUR-" + current.Id,
                                current,
                                PartnerGlAppropriationMode
                                    .AppropriationFromProfit,
                                ShadowCashChannel.Cash));
                    }
                    var from = PartnerPeriodFromPicker
                        .SelectedDate is { } fromDate
                        ? DateOnly.FromDateTime(fromDate)
                        : today;
                    var to = PartnerPeriodToPicker.SelectedDate
                        is { } toDate
                        ? DateOnly.FromDateTime(toDate)
                        : today;
                    var ledger = new GlLedger(chart);
                    foreach (var entry in entries)
                    {
                        if (!ledger.TryPost(
                                entry, out _, out var postErrors))
                            throw new InvalidOperationException(
                                "قيد شريك ظلي مرفوض: "
                                + string.Join("؛ ", postErrors));
                    }
                    var statements = PartnerGlShadow
                        .BuildStatements(
                            new Plan4Period(from, to),
                            _partners, ledger.Entries);
                    parts.Add(
                        "شركاء ظليًا (نقدي واعتماد من الربح "
                        + "معاينةً): "
                        + string.Join(
                            "؛ ",
                            statements.Select(s =>
                                s.Name
                                + " رأس مال إقفال "
                                + Money(s.ClosingCapital)
                                + " وجارٍ إقفال "
                                + Money(s.ClosingCurrent)
                                + " وحقوق "
                                + Money(s.TotalEquity)))
                        + ".");
                }
            }
            catch (Exception ex)
            {
                parts.Add("شركاء ظليًا مرفوض: " + ex.Message);
            }

            SetStatus(
                "معاينة GL ظلية فقط — لم يُرحَّل ولم يُحفظ أي "
                + "قيد، وتفعيل استحقاق الرواتب يحتاج قرار "
                + "أساس اعتراف حتى لا يزدوج مع المصروف "
                + "النقدي القائم. "
                + string.Join(" ", parts));
        }

        /// <summary>
        /// موجة 2 (69-75): ترحيل ظلي محفوظ لا معاينة فقط،
        /// بمدخلات صريحة من حقول الصفحة. وضع معاينة
        /// الشركاء مفعّلًا يرفض الحفظ لأن بياناته ذاكرية
        /// معدّلة؛ والمعاينة القائمة تبقى كما هي.
        /// </summary>
        private async void PostGlShadow_Click(
            object sender, RoutedEventArgs e)
        {
            if (PartnerPreviewModeCheck.IsChecked == true)
            {
                SetStatus(
                    "لم يُرحَّل شيء: وضع معاينة الشركاء مفعّل "
                    + "وبياناته ذاكرية معدّلة لا تُحفظ في GL؛ "
                    + "أطفئه وأعد تحميل الحقيقي أولًا.");
                return;
            }
            try
            {
                var input = new HrPartnersTimesheetShadowInput(
                    ShadowDate(
                        ShadowPostingDatePicker,
                        "تاريخ الترحيل الظلي"),
                    ShadowText(
                        ShadowCostCenterBox, "مركز التكلفة"),
                    ShadowEnum<ShadowCashChannel>(
                        ShadowCashChannelCombo,
                        "قناة نقد الشركاء"),
                    ShadowEnum<PartnerGlAppropriationMode>(
                        ShadowAppropriationCombo,
                        "معالجة مقابل عمل/عائد الشريك"),
                    string.IsNullOrWhiteSpace(
                        ShadowCounterAccountBox.Text)
                        ? null
                        : ShadowCounterAccountBox.Text.Trim(),
                    ShadowDate(
                        ShadowPartnerOpeningDatePicker,
                        "تاريخ افتتاحي الشركاء"),
                    ShadowDate(
                        ShadowTimesheetFromPicker,
                        "بداية فترة الساعات"),
                    ShadowDate(
                        ShadowTimesheetToPicker,
                        "نهاية فترة الساعات"),
                    ShadowDate(
                        ShadowPartnerFromPicker,
                        "بداية فترة قوائم الشركاء"),
                    ShadowDate(
                        ShadowPartnerToPicker,
                        "نهاية فترة قوائم الشركاء"),
                    ShadowText(ShadowActorBox, "فاعل الترحيل"));
                var repository = new GlRepository(
                    () => CreateContext());
                var result = await HrPartnersTimesheetShadowPoster
                    .PostAsync(
                        repository, Plan4CompanyId, input,
                        _lastPayslips, _capacities,
                        _timesheetEntries, _partners, _openings,
                        _movements, _currentEntries);
                var parts = new List<string>
                {
                    "ترحيل ظلي محفوظ في GL: جديد "
                    + result.SavedNewEntryIds.Count
                    + " قيدًا ("
                    + string.Join(
                        "، ", result.SavedNewEntryIds)
                    + ")، وموجود مطابق لم يُكرر "
                    + result.AlreadySavedEntryIds.Count
                    + "، وتكلفة مشروعات أُعيد تصنيفها "
                    + Money(result.ProjectLaborCost)
                    + " وبقي بلا مشروع "
                    + Money(result.NoProjectCost)
                    + (result.UnallocatedEmployeeIds.Count > 0
                        ? " وبلا ساعات مسجلة: "
                          + string.Join(
                              "، ",
                              result.UnallocatedEmployeeIds)
                        : string.Empty)
                    + "."
                };
                if (result.PartnerStatements.Count > 0)
                    parts.Add(
                        "قوائم الشركاء من القيود المحفوظة: "
                        + string.Join(
                            "؛ ",
                            result.PartnerStatements.Select(s =>
                                s.Name
                                + " رأس مال إقفال "
                                + Money(s.ClosingCapital)
                                + " وجارٍ إقفال "
                                + Money(s.ClosingCurrent)
                                + " وحقوق "
                                + Money(s.TotalEquity)))
                        + ".");
                if (result.Conflicts.Count > 0)
                    parts.Add(
                        "تعارضات لم تُكتب فوق مرحّل: "
                        + string.Join(
                            " ", result.Conflicts));
                if (result.Rejected.Count > 0)
                    parts.Add(
                        "مرفوض/ناقص: "
                        + string.Join(
                            " ", result.Rejected));
                parts.Add(
                    "يبقى ظليًا موسومًا؛ التفعيل الرسمي وأساس "
                    + "اعتراف الرواتب قرار لاحق حتى لا يزدوج "
                    + "مع المصروف النقدي القائم.");
                SetStatus(string.Join(" ", parts));
            }
            catch (Exception ex)
            {
                SetStatus(
                    "لم يكتمل الترحيل الظلي المحفوظ: "
                    + ex.Message);
            }
        }

        private static DateOnly ShadowDate(
            DatePicker picker, string label) =>
            picker.SelectedDate is { } date
                ? DateOnly.FromDateTime(date)
                : throw new InvalidOperationException(
                    label + " مطلوب صراحة؛ لا يُؤخذ من اليوم.");

        private static string ShadowText(
            TextBox box, string label) =>
            string.IsNullOrWhiteSpace(box.Text)
                ? throw new InvalidOperationException(
                    label + " مطلوب صراحة.")
                : box.Text.Trim();

        private static T ShadowEnum<T>(
            ComboBox combo, string label) where T : struct, Enum =>
            combo.SelectedItem is ComboBoxItem item
            && item.Tag is string tag
            && Enum.TryParse<T>(tag, out var value)
                ? value
                : throw new InvalidOperationException(
                    label + " مطلوب اختيارًا صريحًا.");

        // ترحيل ظلي في دفتر ذاكرة للمعاينة فقط حتى تدخل
        // القيود في القوائم؛ لا حفظ ولا أثر خارج الصفحة.
        private static IReadOnlyList<GlJournalEntry> PostPreview(
            GlChartOfAccounts chart, GlJournalEntry entry)
        {
            var ledger = new GlLedger(chart);
            if (!ledger.TryPost(entry, out _, out var errors))
                throw new InvalidOperationException(
                    "قيد ظلي مرفوض: "
                    + string.Join("؛ ", errors));
            return ledger.Entries;
        }
    }
}
