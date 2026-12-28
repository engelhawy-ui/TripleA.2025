using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Hr;

namespace SimpleAccountingAppNew.Services.Plan4.GlLinks
{
    /// <summary>
    /// نتيجة بناء قيد تكلفة عمالة المشروعات لفترة: القيد
    /// الظلي (null إن لم توجد ساعات مشروع أصلًا)، وتكلفة
    /// المشروعات المعاد تصنيفها، وتكلفة الساعات بلا مشروع
    /// الباقية في رواتب وأجور، ومهندسون بلا ساعات مسجلة
    /// بقيت تكلفتهم غير موزعة معلنة لا مخفية.
    /// </summary>
    public sealed record TimesheetCostGlResult(
        GlJournalEntry? Entry,
        decimal ProjectLaborCost,
        decimal NoProjectCost,
        IReadOnlyList<string> UnallocatedEmployeeIds,
        IReadOnlyList<ProjectCostAllocation> Allocations);

    /// <summary>تكلفة عمالة مشروع من GL: إجمالي وبكل مهندس.</summary>
    public sealed record ProjectLaborCostLine(
        string ProjectId,
        decimal TotalCost,
        IReadOnlyList<(string EmployeeId, decimal Cost)> ByEmployee);

    /// <summary>
    /// خطة 4 — مهمة 75: Timesheet مربوط بتكلفة المشروع
    /// في GL إعادةَ تصنيف لا مصروفًا جديدًا. تكلفة توظيف
    /// المهندس (من قسيمته: إجمالي + تكاليف مكتب مدخلة)
    /// موزعة بساعاته على المشاريع عبر
    /// <see cref="HrTimesheetLogic.AllocateEmploymentCost"/>
    /// بتسوية قرش تجعل المجموع مساويًا التكلفة تمامًا،
    /// ثم قيد ظلي: مدين تكلفة عمالة مشروعات 5108 ببُعدي
    /// مشروع وموظف، ودائن رواتب وأجور 5101 بمركز تكلفته
    /// وبُعد موظفه. إجمالي المصروف لا يتغير؛ حصة الساعات
    /// بلا مشروع تبقى في 5101 معلنة في النتيجة.
    ///
    /// شرط عدم الازدواج: القيد يفترض أن استحقاق الرواتب
    /// (مهمة 73) رحّل التكلفة مدينًا في 5101 أصلًا؛ بلا
    /// استحقاق يصير 5101 دائنًا. فحص
    /// <see cref="ValidateAgainstPayroll"/> يكشف ذلك قبل
    /// الترحيل الظلي، ولا يُبنى قيد تكلفة من ساعات وحدها
    /// بسعر مخترع: التكلفة مدخلة من القسيمة دائمًا.
    /// </summary>
    public static class TimesheetProjectCostGl
    {
        /// <summary>
        /// قيد إعادة تصنيف فترة لمهندسين دفعة واحدة من
        /// طاقاتهم المدخلة وسجلات ساعاتهم داخل الفترة.
        /// تحقق Timesheet الكامل أولًا (طاقة موجبة، ساعات
        /// يوم لا تتجاوز 24، قابل فوترة بمشروع...) وأي خطأ
        /// يوقف البناء. مهندس بلا ساعات: تكلفته غير موزعة
        /// ومعلنة في النتيجة، ولا سطر له.
        /// </summary>
        public static TimesheetCostGlResult BuildPeriodEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string periodLabel, string costCenterRef,
            IReadOnlyList<EngineerCapacity> capacities,
            IReadOnlyList<HrTimesheetEntry> entries,
            DateOnly periodFrom, DateOnly periodTo)
        {
            var period = GlLinkCommon.RequireText(
                periodLabel, "فترة جدول الساعات");
            var costCenter = GlLinkCommon.RequireText(
                costCenterRef, "مركز تكلفة الرواتب");
            if (periodTo < periodFrom)
                throw new ArgumentException(
                    "فترة جدول الساعات مقلوبة.");
            if (capacities is null || capacities.Count == 0)
                throw new ArgumentException(
                    "لا مهندسين لبناء قيد تكلفة عمالة المشروعات.");
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.ProjectLaborCost, null);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.SalariesExpense, null);

            var inPeriod = HrTimesheetLogic.InPeriod(
                entries ?? Array.Empty<HrTimesheetEntry>(),
                periodFrom, periodTo);
            var errors = HrTimesheetLogic.Validate(capacities, inPeriod);
            if (errors.Count > 0)
                throw new ArgumentException(
                    "جدول الساعات مرفوض: " + string.Join("؛ ", errors));

            var lines = new List<GlJournalLine>();
            var allAllocations = new List<ProjectCostAllocation>();
            var unallocated = new List<string>();
            decimal projectCost = 0m;
            decimal noProjectCost = 0m;

            foreach (var capacity in capacities
                         .OrderBy(c => c.EmployeeId, StringComparer.Ordinal))
            {
                var allocations = HrTimesheetLogic
                    .AllocateEmploymentCost(capacity, inPeriod);
                if (allocations.Count == 0)
                {
                    if (capacity.EmploymentCost > 0m)
                        unallocated.Add(capacity.EmployeeId);
                    continue;
                }
                var allocatedTotal = allocations.Sum(a => a.AllocatedCost);
                if (allocatedTotal
                    != decimal.Round(capacity.EmploymentCost, 2))
                    throw new ArgumentException(
                        $"توزيع تكلفة المهندس {capacity.EmployeeId} "
                        + "لا يساوي تكلفة توظيفه بالقرش؛ قيد مرفوض.");

                decimal engineerProjectCost = 0m;
                foreach (var allocation in allocations)
                {
                    GlLinkCommon.RequireNonNegativePenny(
                        allocation.AllocatedCost,
                        $"حصة مشروع {allocation.ProjectId}");
                    if (allocation.ProjectId
                        == HrTimesheetLogic.NoProjectKey)
                    {
                        noProjectCost += allocation.AllocatedCost;
                        continue;
                    }
                    allAllocations.Add(allocation);
                    if (allocation.AllocatedCost == 0m) continue;
                    engineerProjectCost += allocation.AllocatedCost;
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.ProjectLaborCost,
                        allocation.AllocatedCost,
                        new GlDimensions(
                            ProjectRef: allocation.ProjectId,
                            EmployeeRef: capacity.EmployeeId),
                        $"عمالة مشروع {period} — {capacity.EmployeeId}"));
                }
                if (engineerProjectCost > 0m)
                {
                    projectCost += engineerProjectCost;
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.SalariesExpense,
                        engineerProjectCost,
                        new GlDimensions(
                            EmployeeRef: capacity.EmployeeId,
                            CostCenterRef: costCenter),
                        $"إعادة تصنيف عمالة مشروعات {period} "
                        + $"— {capacity.EmployeeId}"));
                }
            }

            GlJournalEntry? entry = null;
            if (lines.Count >= 2)
            {
                // قيد يدوي المصدر: إعادة تصنيف بين مصروفين
                // غير رقابيين، لا حركة دفتر مساعد.
                entry = GlLinkCommon.Finish(chart,
                    GlJournalEntry.CreateManual(
                        GlLinkCommon.RequireText(entryId, "رقم القيد"),
                        date,
                        $"ظلي: تكلفة عمالة مشروعات {period} "
                        + "(إعادة تصنيف من الرواتب)",
                        lines));
            }
            return new TimesheetCostGlResult(
                entry, projectCost, noProjectCost,
                unallocated, allAllocations);
        }

        /// <summary>
        /// فحص عدم ازدواج/سلبية قبل ترحيل قيد إعادة
        /// التصنيف: رصيد 5101 المدين في القيود المرحّلة
        /// الممررة (استحقاق الرواتب عادة) يجب أن يغطي
        /// مبلغ إعادة التصنيف، وإلا صار حساب الرواتب
        /// دائنًا بعدها. أخطاء معلنة، وفارغة تعني تغطية.
        /// </summary>
        public static IReadOnlyList<string> ValidateAgainstPayroll(
            IEnumerable<GlJournalEntry>? postedEntries,
            GlJournalEntry reclassification)
        {
            if (reclassification is null)
                throw new ArgumentNullException(nameof(reclassification));
            var reclassified = reclassification.Lines
                .Where(l => l.AccountCode
                    == GlLinkAccounts.ProjectLaborCost)
                .Sum(l => l.Debit - l.Credit);
            var salariesDebit = GlLinkCommon.Counted(postedEntries)
                .SelectMany(e => e.Lines)
                .Where(l => l.AccountCode
                    == GlLinkAccounts.SalariesExpense)
                .Sum(l => l.Debit - l.Credit);
            var errors = new List<string>();
            if (reclassified > salariesDebit)
                errors.Add(
                    $"إعادة تصنيف عمالة المشروعات {reclassified:0.00} "
                    + $"تتجاوز رصيد رواتب وأجور المدين "
                    + $"{salariesDebit:0.00} في القيود المرحّلة؛ "
                    + "استحقاق الرواتب (مهمة 73) لم يُرحَّل ظليًا "
                    + "أو رُحّل جزئيًا، وترحيل إعادة التصنيف وحده "
                    + "يجعل حساب الرواتب دائنًا.");
            return errors;
        }

        /// <summary>
        /// تكلفة عمالة كل مشروع من قيود GL المرحّلة على
        /// 5108 (مدين ناقص دائن، فالعكس يلغي أصله)،
        /// مرتبة بالأعلى تكلفة، وبكل مهندس داخل المشروع.
        /// سطر 5108 بلا مشروع (لا يبنيه هذا الربط) يُجمع
        /// تحت «(بلا مشروع)» معلنًا.
        /// </summary>
        public static IReadOnlyList<ProjectLaborCostLine> ProjectCosts(
            IEnumerable<GlJournalEntry>? entries)
        {
            var byProject = new Dictionary<string,
                Dictionary<string, decimal>>(StringComparer.Ordinal);
            foreach (var entry in GlLinkCommon.Counted(entries))
            foreach (var line in entry.Lines)
            {
                if (line.AccountCode != GlLinkAccounts.ProjectLaborCost)
                    continue;
                var project = string.IsNullOrWhiteSpace(
                        line.EffectiveDimensions.ProjectRef)
                    ? HrTimesheetLogic.NoProjectKey
                    : line.EffectiveDimensions.ProjectRef!.Trim();
                var employee = string.IsNullOrWhiteSpace(
                        line.EffectiveDimensions.EmployeeRef)
                    ? "(بلا موظف)"
                    : line.EffectiveDimensions.EmployeeRef!.Trim();
                if (!byProject.TryGetValue(project, out var byEmployee))
                    byProject[project] = byEmployee =
                        new Dictionary<string, decimal>(
                            StringComparer.Ordinal);
                byEmployee.TryGetValue(employee, out var current);
                byEmployee[employee] =
                    current + line.Debit - line.Credit;
            }
            return byProject
                .Select(kv => new ProjectLaborCostLine(
                    kv.Key,
                    kv.Value.Values.Sum(),
                    kv.Value
                        .OrderByDescending(e => e.Value)
                        .ThenBy(e => e.Key, StringComparer.Ordinal)
                        .Select(e => (e.Key, e.Value))
                        .ToList()))
                .OrderByDescending(p => p.TotalCost)
                .ThenBy(p => p.ProjectId, StringComparer.Ordinal)
                .ToList();
        }
    }
}
