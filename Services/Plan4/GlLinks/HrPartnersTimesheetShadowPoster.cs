using System.Globalization;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.Plan4.GlLinks
{
    /// <summary>
    /// مدخلات الترحيل الظلي المحفوظ الصريحة: تاريخ الترحيل
    /// ومركز التكلفة وقناة نقد الشركاء ومعالجة مقابل
    /// العمل/العائد والحساب المقابل للعيني/التسويات
    /// وتاريخ افتتاحي الشركاء وفترتا الساعات وقوائم
    /// الشركاء والفاعل. لا تاريخ يوم ولا مركز ولا قناة
    /// ولا معالجة تُفترض.
    /// </summary>
    public sealed record HrPartnersTimesheetShadowInput(
        DateOnly PostingDate,
        string CostCenterRef,
        ShadowCashChannel CashChannel,
        PartnerGlAppropriationMode AppropriationMode,
        string? CounterAccountCode,
        DateOnly PartnerOpeningDate,
        DateOnly TimesheetFrom,
        DateOnly TimesheetTo,
        DateOnly PartnerPeriodFrom,
        DateOnly PartnerPeriodTo,
        string Actor);

    public sealed record HrPartnersTimesheetShadowResult(
        IReadOnlyList<string> SavedNewEntryIds,
        IReadOnlyList<string> AlreadySavedEntryIds,
        IReadOnlyList<string> Conflicts,
        IReadOnlyList<string> Rejected,
        IReadOnlyList<PartnerGlStatement> PartnerStatements,
        decimal ProjectLaborCost,
        decimal NoProjectCost,
        IReadOnlyList<string> UnallocatedEmployeeIds);

    /// <summary>
    /// خطة 4 — مهام 73/74/75 (موجة 2): ترحيل ظلي محفوظ
    /// لا معاينة فقط. يبني استحقاق الرواتب وإعادة تصنيف
    /// تكلفة عمالة المشروعات وقيود الشركاء (افتتاحي من
    /// الأرصدة الافتتاحية عبر وسيط القطع 3107، وحركات
    /// رأس مال، وقيود جارٍ) بمعرفات حتمية، يرحّلها في
    /// دفتر GL ويحفظها مرحّلة عبر GlRepository بمفاتيح
    /// عدم تكرار. إعادة التشغيل بالمطابق لا تكرر،
    /// والمتغير بعد الترحيل تعارض معلن لا يُكتب فوقه،
    /// والفشل الجزئي يُستكمل بإعادة المحاولة بلا ازدواج.
    /// يبقى ظليًا موسومًا: تفعيله رسميًا وأساس اعتراف
    /// الرواتب قرار لاحق حتى لا يزدوج مع المصروف النقدي.
    /// </summary>
    public static class HrPartnersTimesheetShadowPoster
    {
        public static async Task<HrPartnersTimesheetShadowResult>
            PostAsync(
                GlRepository repository, long companyId,
                HrPartnersTimesheetShadowInput input,
                IReadOnlyList<Payslip> payslips,
                IReadOnlyList<EngineerCapacity> capacities,
                IReadOnlyList<HrTimesheetEntry> timesheetEntries,
                IReadOnlyList<Plan4Partner> partners,
                IReadOnlyList<Plan4OpeningBalances> openings,
                IReadOnlyList<Plan4CapitalMovement> movements,
                IReadOnlyList<Plan4CurrentEntry> currentEntries,
                CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(input);
            var rejected = new List<string>();
            var conflicts = new List<string>();
            var savedNew = new List<string>();
            var alreadySaved = new List<string>();
            decimal projectLaborCost = 0m;
            decimal noProjectCost = 0m;
            IReadOnlyList<string> unallocated =
                Array.Empty<string>();

            if (string.IsNullOrWhiteSpace(input.CostCenterRef))
                rejected.Add(
                    "مركز التكلفة مطلوب صراحة للترحيل الظلي.");
            if (string.IsNullOrWhiteSpace(input.Actor))
                rejected.Add(
                    "فاعل الترحيل الظلي مطلوب صراحة.");
            if (!Enum.IsDefined(input.CashChannel))
                rejected.Add("قناة نقد الشركاء غير معروفة.");
            if (!Enum.IsDefined(input.AppropriationMode))
                rejected.Add(
                    "معالجة مقابل عمل/عائد الشريك غير معروفة.");
            if (input.TimesheetTo < input.TimesheetFrom)
                rejected.Add("فترة جدول الساعات مقلوبة.");
            if (input.PartnerPeriodTo < input.PartnerPeriodFrom)
                rejected.Add("فترة قوائم الشركاء مقلوبة.");
            if (input.PartnerOpeningDate
                >= input.PartnerPeriodFrom)
                rejected.Add(
                    "تاريخ افتتاحي الشركاء يجب أن يسبق فترة "
                    + "قوائمهم حتى يكون افتتاحيًا لا حركة فترة.");
            if (rejected.Count > 0)
                return Result();

            var chart = await repository.LoadChartAsync(
                    companyId, cancellationToken)
                ?? GlChartOfAccounts.DefaultProposedChart();
            await repository.SaveChartAsync(
                companyId, chart, cancellationToken);
            var existing = (await repository.ListEntriesAsync(
                    companyId,
                    cancellationToken: cancellationToken))
                .ToDictionary(e => e.Id, StringComparer.Ordinal);
            var ledger = new GlLedger(chart);
            var countedForTimesheet = existing.Values
                .Where(e => e.Status != GlEntryStatus.Draft)
                .ToList();

            async Task ProcessAsync(GlJournalEntry draft)
            {
                if (existing.TryGetValue(draft.Id, out var stored))
                {
                    if (stored.Status == GlEntryStatus.Posted
                        && SameContent(stored, draft))
                    {
                        alreadySaved.Add(draft.Id);
                        countedForTimesheet.RemoveAll(
                            e => e.Id == draft.Id);
                        countedForTimesheet.Add(stored);
                    }
                    else
                        conflicts.Add(
                            "القيد «" + draft.Id
                            + "» محفوظ أصلًا بحالة/محتوى مختلف "
                            + "عن المبني الآن؛ المرحّل نهائي ولا "
                            + "يُكتب فوقه، وتصحيحه قيد عكسي "
                            + "مرتبط به.");
                    return;
                }
                if (!ledger.TryPost(
                        draft, out var posted, out var errors)
                    || posted == null)
                {
                    rejected.Add(
                        "القيد «" + draft.Id + "» مرفوض: "
                        + string.Join("؛ ", errors));
                    return;
                }
                try
                {
                    await repository.SaveEntryAsync(
                        companyId, posted,
                        "plan4-hr-partners-timesheet:" + posted.Id,
                        input.Actor.Trim(), cancellationToken);
                    savedNew.Add(posted.Id);
                    existing[posted.Id] = posted;
                    countedForTimesheet.Add(posted);
                }
                catch (Exception ex)
                {
                    rejected.Add(
                        "حفظ القيد «" + posted.Id + "» فشل: "
                        + ex.Message
                        + " إعادة المحاولة تستكمل الناقص "
                        + "بلا ازدواج بفضل المعرفات الحتمية.");
                }
            }

            // 73: استحقاق الرواتب.
            if (payslips.Count == 0)
                rejected.Add(
                    "رواتب: لا قسائم محسوبة؛ احسب المسير أولًا.");
            else
            {
                try
                {
                    string period = payslips[0].PeriodLabel;
                    await ProcessAsync(
                        HrGlShadow.PayrollAccrualEntry(
                            chart,
                            "SHADOW-HR-PAYROLL-"
                            + Sanitize(period),
                            input.PostingDate, period,
                            input.CostCenterRef.Trim(), payslips));
                }
                catch (Exception ex)
                {
                    rejected.Add("رواتب ظلية مرفوضة: " + ex.Message);
                }
            }

            // 75: إعادة تصنيف تكلفة عمالة المشروعات، ولا
            // تُحفظ إلا مغطاة باستحقاق رواتب مرحّل محفوظ.
            if (capacities.Count == 0)
                rejected.Add(
                    "ساعات: لا طاقات مهندسين مدخلة بعد.");
            else
            {
                try
                {
                    var built = TimesheetProjectCostGl
                        .BuildPeriodEntry(
                            chart,
                            "SHADOW-TIMESHEET-"
                            + input.TimesheetFrom.ToString(
                                "yyyyMMdd",
                                CultureInfo.InvariantCulture)
                            + "-"
                            + input.TimesheetTo.ToString(
                                "yyyyMMdd",
                                CultureInfo.InvariantCulture),
                            input.PostingDate,
                            input.TimesheetFrom.ToString(
                                "yyyy-MM-dd",
                                CultureInfo.InvariantCulture)
                            + ".."
                            + input.TimesheetTo.ToString(
                                "yyyy-MM-dd",
                                CultureInfo.InvariantCulture),
                            input.CostCenterRef.Trim(),
                            capacities, timesheetEntries,
                            input.TimesheetFrom, input.TimesheetTo);
                    projectLaborCost = built.ProjectLaborCost;
                    noProjectCost = built.NoProjectCost;
                    unallocated = built.UnallocatedEmployeeIds;
                    if (built.Entry == null)
                        rejected.Add(
                            "ساعات: لا ساعات مشروع في الفترة "
                            + "فلا قيد إعادة تصنيف يُحفظ.");
                    else
                    {
                        var coverage = TimesheetProjectCostGl
                            .ValidateAgainstPayroll(
                                countedForTimesheet, built.Entry);
                        if (coverage.Count > 0)
                            rejected.AddRange(coverage);
                        else
                            await ProcessAsync(built.Entry);
                    }
                }
                catch (Exception ex)
                {
                    rejected.Add(
                        "تكلفة مشروعات ظلية مرفوضة: "
                        + ex.Message);
                }
            }

            // 74: الشركاء افتتاحيًا وحركات وجاريًا. البناء
            // كله أولًا: خطأ واحد يرفض مسار الشركاء قبل
            // حفظ أي قيد منه.
            if (partners.Count == 0)
                rejected.Add("شركاء: لا شركاء مدخلين بعد.");
            else
            {
                try
                {
                    var drafts = BuildPartnerDrafts(
                        chart, input, partners, openings,
                        movements, currentEntries);
                    foreach (var group in drafts
                                 .GroupBy(d => d.Id)
                                 .Where(g => g.Count() > 1))
                        throw new InvalidOperationException(
                            "معرف قيد شريك مكرر في الدفعة: "
                            + group.Key);
                    foreach (var draft in drafts)
                        await ProcessAsync(draft);
                }
                catch (Exception ex)
                {
                    rejected.Add(
                        "شركاء ظليًا مرفوض: " + ex.Message);
                }
            }

            IReadOnlyList<PartnerGlStatement> statements =
                Array.Empty<PartnerGlStatement>();
            if (partners.Count > 0)
            {
                try
                {
                    var stored = await repository
                        .ListEntriesAsync(
                            companyId,
                            cancellationToken: cancellationToken);
                    statements = PartnerGlShadow.BuildStatements(
                        new Plan4Period(
                            input.PartnerPeriodFrom,
                            input.PartnerPeriodTo),
                        partners, stored);
                }
                catch (Exception ex)
                {
                    rejected.Add(
                        "قوائم الشركاء من القيود المحفوظة "
                        + "مرفوضة: " + ex.Message);
                }
            }
            return Result(statements);

            HrPartnersTimesheetShadowResult Result(
                IReadOnlyList<PartnerGlStatement>? built = null) =>
                new(savedNew, alreadySaved, conflicts, rejected,
                    built ?? Array.Empty<PartnerGlStatement>(),
                    projectLaborCost, noProjectCost, unallocated);
        }

        private static List<GlJournalEntry> BuildPartnerDrafts(
            GlChartOfAccounts chart,
            HrPartnersTimesheetShadowInput input,
            IReadOnlyList<Plan4Partner> partners,
            IReadOnlyList<Plan4OpeningBalances> openings,
            IReadOnlyList<Plan4CapitalMovement> movements,
            IReadOnlyList<Plan4CurrentEntry> currentEntries)
        {
            var drafts = new List<GlJournalEntry>();
            var known = partners.Select(p => p.PartnerId)
                .ToHashSet();
            foreach (var opening in openings
                         .OrderBy(o => o.PartnerId))
            {
                if (!known.Contains(opening.PartnerId))
                    throw new InvalidOperationException(
                        "افتتاحي لشريك غير معروف "
                        + opening.PartnerId + ".");
                if (opening.Capital < 0m
                    || decimal.Round(opening.Capital, 2)
                        != opening.Capital
                    || decimal.Round(opening.Current, 2)
                        != opening.Current)
                    throw new InvalidOperationException(
                        "افتتاحي الشريك " + opening.PartnerId
                        + " رأس ماله سالب أو مبالغه ليست "
                        + "بالقرش؛ لا تقريب صامت.");
                if (opening.Capital == 0m
                    && opening.Current == 0m)
                    continue;
                var dims = new GlDimensions(
                    PartnerRef: PartnerGlShadow.PartnerRefOf(
                        opening.PartnerId));
                var lines = new List<GlJournalLine>();
                if (opening.Capital > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerCapital,
                        opening.Capital, dims, "OpeningCapital"));
                if (opening.Current > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerCurrent,
                        opening.Current, dims, "OpeningCurrent"));
                else if (opening.Current < 0m)
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerCurrent,
                        -opening.Current, dims,
                        "OpeningCurrent"));
                decimal equity =
                    opening.Capital + opening.Current;
                if (equity > 0m)
                    lines.Insert(0, GlJournalLine.DebitLine(
                        "3107", equity, dims, "OpeningCutover"));
                else if (equity < 0m)
                    lines.Insert(0, GlJournalLine.CreditLine(
                        "3107", -equity, dims,
                        "OpeningCutover"));
                string id = "SHADOW-PARTNER-OPENING-"
                    + opening.PartnerId + "-"
                    + input.PartnerOpeningDate.ToString(
                        "yyyyMMdd", CultureInfo.InvariantCulture);
                var entry = GlJournalEntry.CreateFromSubledger(
                    id, input.PartnerOpeningDate,
                    "ظلي: افتتاحي شريك " + opening.PartnerId
                    + " عبر وسيط القطع 3107",
                    GlSubledgerModule.Partners, id, lines);
                var errors = entry.Validate(chart);
                if (errors.Count > 0)
                    throw new InvalidOperationException(
                        "افتتاحي الشريك " + opening.PartnerId
                        + " مرفوض: "
                        + string.Join("؛ ", errors));
                drafts.Add(entry);
            }
            foreach (var movement in movements)
                drafts.Add(PartnerGlShadow.CapitalMovementEntry(
                    chart,
                    "SHADOW-PARTNER-CAP-" + Sanitize(movement.Id),
                    movement, input.CashChannel));
            var counterDims = new GlDimensions(
                CostCenterRef: input.CostCenterRef.Trim());
            foreach (var current in currentEntries)
                drafts.Add(PartnerGlShadow.CurrentEntry(
                    chart,
                    "SHADOW-PARTNER-CUR-" + Sanitize(current.Id),
                    current, input.AppropriationMode,
                    input.CashChannel,
                    string.IsNullOrWhiteSpace(
                        input.CounterAccountCode)
                        ? null
                        : input.CounterAccountCode.Trim(),
                    counterDims));
            return drafts;
        }

        private static bool SameContent(
            GlJournalEntry stored, GlJournalEntry draft) =>
            stored.Date == draft.Date
            && stored.Description == draft.Description
            && stored.Source == draft.Source
            && stored.SourceModule == draft.SourceModule
            && stored.SourceDocumentRef
                == draft.SourceDocumentRef
            && stored.Lines.Count == draft.Lines.Count
            && stored.Lines.Zip(draft.Lines).All(pair =>
                pair.First.AccountCode
                    == pair.Second.AccountCode
                && pair.First.Debit == pair.Second.Debit
                && pair.First.Credit == pair.Second.Credit
                && pair.First.Memo == pair.Second.Memo
                && SameDimensions(
                    pair.First.EffectiveDimensions,
                    pair.Second.EffectiveDimensions));

        private static bool SameDimensions(
            GlDimensions left, GlDimensions right) =>
            Clean(left.ProjectRef) == Clean(right.ProjectRef)
            && Clean(left.ClientRef) == Clean(right.ClientRef)
            && Clean(left.SupplierRef) == Clean(right.SupplierRef)
            && Clean(left.EmployeeRef) == Clean(right.EmployeeRef)
            && Clean(left.CostCenterRef)
                == Clean(right.CostCenterRef)
            && Clean(left.ContractRef) == Clean(right.ContractRef)
            && Clean(left.PartnerRef) == Clean(right.PartnerRef)
            && Clean(left.AssociationRef)
                == Clean(right.AssociationRef)
            && Clean(left.FundRef) == Clean(right.FundRef);

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string Sanitize(string? value)
        {
            string text = (value ?? string.Empty).Trim();
            var chars = text.Select(c =>
                char.IsLetterOrDigit(c) || c is '-' or '_' or '.'
                    ? c : '-').ToArray();
            string result = new string(chars).Trim('-');
            return result.Length == 0 ? "UNSPECIFIED" : result;
        }
    }
}
