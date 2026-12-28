// ClientProjectReportBuilder.Timeline.cs
// جزء من ClientProjectReportBuilder: المراحل المحورية والجدول الزمني وملخص التنفيذ وما تم إنجازه — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        /// <summary>
        /// أهم محطات الأساسي: حتى 8 مراحل موزعة على النطاق
        /// (الأولى والأخيرة والجارية ضمنها) بدل 18 مرحلة بانحراف
        /// صفر تملأ صفحتين؛ الجدول الكامل بتواريخه في الملحق.
        /// </summary>
        internal static List<SiteReportStage> MilestoneStages(SiteReportData data)
        {
            var stages = data.Stages;
            if (stages.Count <= 8)
                return stages.ToList();
            var indexes = new SortedSet<int>();
            for (var i = 0; i < 8; i++)
                indexes.Add((int)Math.Round(i * (stages.Count - 1) / 7.0));
            var current = stages.FindIndex(st =>
                st.Status is "قيد التنفيذ" or "متوقفة");
            if (current >= 0 && !indexes.Contains(current))
            {
                // الجارية أهم من أقرب محطة موزعة إليها
                var nearest = indexes
                    .Where(i => i != 0 && i != stages.Count - 1)
                    .OrderBy(i => Math.Abs(i - current)).First();
                indexes.Remove(nearest);
                indexes.Add(current);
            }
            return indexes.Select(i => stages[i]).ToList();
        }

        private static TableSection? MilestonesTable(
            SiteReportData data, SiteTimelineAnalytics a)
        {
            if (data.Stages.Count == 0)
                return null;
            var milestones = MilestoneStages(data);
            var table = new TableSection
            {
                Title = "الموقف التنفيذي والزمني — أهم المحطات",
                IncludeInExcel = false,
                EmptyText = "لا توجد مراحل مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "المحطة/المرحلة", ReportValueKind.Text, 34),
                    new("status", "الحالة", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("progress", "الإنجاز", ReportValueKind.Percent, 14, ReportAlignment.Center),
                    new("actual", "التنفيذ الفعلي (من – إلى)", ReportValueKind.Text, 30, ReportAlignment.Center)
                }
            };
            foreach (var stage in milestones)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(stage.StageName),
                    ReportValue.FromText(stage.Status),
                    ReportValue.FromPercent(
                        (stage.Status == "مكتملة" ? 100m : stage.ProgressPercentage) / 100m),
                    ReportValue.FromText(RangeText(
                        stage.ActualStartDate, stage.ActualEndDate, emptyText: "—"))));
            }
            table.Rows.Add(ReportRow.Note(
                $"المراحل المسجلة {data.Stages.Count}، المكتملة " +
                $"{data.Stages.Count(st => st.Status == "مكتملة")}، " +
                $"الجارية {data.Stages.Count(st => st.Status == "قيد التنفيذ")}، " +
                $"المتوقفة {data.Stages.Count(st => st.Status == "متوقفة")}. " +
                (milestones.Count < data.Stages.Count
                    ? "تفاصيل المراحل كلها بتواريخها المخططة والفعلية في الملحق الفني والتوثيقي. "
                    : string.Empty) +
                a.ScheduleSentence));
            return table;
        }

        private static TableSection? TimelineTable(
            SiteReportData data, DateTime today, SiteTimelineAnalytics a)
        {
            if (data.Stages.Count == 0)
                return null;
            // عمود الانحراف لا يظهر حشوًا: إن طابق المخطط الفعلي
            // في المراحل كلها (أو غاب المخطط) يُحذف العمود ويُذكر
            // التطابق في الملاحظة، ويظهر فقط عند انحراف حقيقي.
            var deviations = data.Stages
                .Select(st => SiteTimelineAnalyzer.StageDeviationDays(st, today))
                .ToList();
            var plannedEqualsActual = data.Stages.Count > 0
                && data.Stages.All(st =>
                    SiteTimelineAnalyzer.PlannedStart(st)?.Date == st.ActualStartDate?.Date
                    && SiteTimelineAnalyzer.PlannedEnd(st)?.Date == st.ActualEndDate?.Date);
            var showDeviation = !plannedEqualsActual
                && deviations.Any(d => d.HasValue);
            var table = new TableSection
            {
                Title = "الجدول الزمني للمراحل",
                SheetName = "المراحل",
                EmptyText = "لا توجد مراحل مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "المرحلة", ReportValueKind.Text, 32),
                    new("status", "الحالة", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("progress", "الإنجاز", ReportValueKind.Percent, 14, ReportAlignment.Center),
                    new("planned", "المخطط (من – إلى)", ReportValueKind.Text, 30, ReportAlignment.Center),
                    new("actual", "الفعلي (من – إلى)", ReportValueKind.Text, 30, ReportAlignment.Center)
                }
            };
            if (showDeviation)
                table.Columns.Add(new ReportColumn(
                    "deviation", "الانحراف (يوم)", ReportValueKind.Number, 14,
                    ReportAlignment.Center));
            for (var i = 0; i < data.Stages.Count; i++)
            {
                var stage = data.Stages[i];
                var cells = new List<ReportValue>
                {
                    ReportValue.FromText(stage.StageName),
                    ReportValue.FromText(stage.Status),
                    ReportValue.FromPercent(
                        (stage.Status == "مكتملة" ? 100m : stage.ProgressPercentage) / 100m),
                    ReportValue.FromText(RangeText(
                        SiteTimelineAnalyzer.PlannedStart(stage), SiteTimelineAnalyzer.PlannedEnd(stage),
                        emptyText: "لا خطة مسجلة")),
                    ReportValue.FromText(RangeText(
                        stage.ActualStartDate, stage.ActualEndDate, emptyText: "—"))
                };
                if (showDeviation)
                {
                    cells.Add(deviations[i].HasValue
                        ? ReportValue.FromNumber(deviations[i]!.Value)
                        : ReportValue.Empty);
                }
                table.Rows.Add(new ReportRow(ReportRowKind.Data, cells.ToArray()));
            }
            table.Rows.Add(ReportRow.Note(
                (plannedEqualsActual
                    ? "التواريخ المخططة مطابقة للفعلية في المراحل كلها كما هي مسجلة، فلا عمود انحراف. "
                    : string.Empty) +
                (a.ScopeCompleted
                ? "كل مراحل النطاق المسجل مكتملة؛ لا عمل متبقٍ ضمنه."
                : a.HasPlannedSchedule
                ? $"أيام التوقف الإجمالية المسجلة: {a.PauseDays} يومًا. " +
                  $"التأخير الحالي: {a.DelayDays} يومًا. " +
                  (a.ExpectedDelivery.HasValue
                      ? $"التسليم المتوقع تقديريًا: {SiteTimelineAnalyzer.Fmt(a.ExpectedDelivery.Value)} " +
                        "(المخطط + الأكبر من أيام التوقف أو التأخير الحالي، دون جمعهما حتى لا يُحسب التوقف مرتين)."
                      : "لا تسليم متوقع محسوب لعدم اكتمال التواريخ المخططة.")
                : "لا توجد خطة زمنية مسجلة، فلا انحراف ولا تسليم متوقع محسوب." +
                  (a.PauseDays > 0
                      ? $" أيام التوقف الإجمالية المسجلة: {a.PauseDays} يومًا."
                      : string.Empty))));
            return table;
        }

        /// <summary>مؤشرات الموقف التنفيذي والزمني بلا تكرار جدول المراحل.</summary>
        private static SummarySection? ExecutionSummary(
            SiteReportData data, SiteTimelineAnalytics a)
        {
            if (data.Stages.Count == 0)
                return null;
            var metrics = new List<SummaryMetric>
            {
                Text("حالة النطاق المسجل", a.StatusText),
                Text("المراحل",
                    $"{data.Stages.Count(st => st.Status == "مكتملة")} مكتملة، " +
                    $"{data.Stages.Count(st => st.Status == "قيد التنفيذ")} جارية، " +
                    $"{data.Stages.Count(st => st.Status == "متوقفة")} متوقفة، " +
                    $"{data.Stages.Count(st => st.Status == "لم تبدأ")} لم تبدأ")
            };
            var first = data.Stages.Where(st => st.ActualStartDate.HasValue)
                .OrderBy(st => st.ActualStartDate).FirstOrDefault();
            var last = data.Stages.Where(st => st.ActualEndDate.HasValue)
                .OrderByDescending(st => st.ActualEndDate).FirstOrDefault();
            if (first?.ActualStartDate is { } firstStart
                && last?.ActualEndDate is { } lastEnd)
            {
                metrics.Add(Text("فترة التنفيذ المسجلة",
                    $"{SiteTimelineAnalyzer.Fmt(firstStart)} إلى " +
                    $"{SiteTimelineAnalyzer.Fmt(lastEnd)} " +
                    $"({Math.Max(0, (lastEnd.Date - firstStart.Date).Days + 1)} يومًا تقويميًا)"));
                metrics.Add(Text("آخر مرحلة منفذة",
                    $"{last.StageName} — انتهت {SiteTimelineAnalyzer.Fmt(lastEnd)}"));
            }
            var plannedEqualsActual = data.Stages.All(st =>
                SiteTimelineAnalyzer.PlannedStart(st)?.Date == st.ActualStartDate?.Date
                && SiteTimelineAnalyzer.PlannedEnd(st)?.Date == st.ActualEndDate?.Date);
            metrics.Add(Text("المخطط مقابل الفعلي",
                plannedEqualsActual
                    ? "التواريخ المخططة مطابقة للفعلية في المراحل كلها كما هي مسجلة."
                    : a.ScheduleSentence));
            metrics.Add(Text("التوقفات المسجلة",
                data.Pauses.Count == 0
                    ? "لا توقفات مسجلة في بيانات هذا التقرير."
                    : $"{data.Pauses.Count} توقف، بإجمالي {a.PauseDays} يومًا."));
            if (a.CurrentStage != null)
                metrics.Add(Text("المرحلة الجارية",
                    $"{a.CurrentStage.StageName} — {PercentText(a.CurrentStage.ProgressPercentage)}"));
            else if (a.ScopeCompleted)
                metrics.Add(Text("الخطوة التالية",
                    "لا مرحلة تالية ضمن النطاق المسجل؛ أي عمل لاحق خارج هذا النطاق يحتاج اتفاقًا ونطاقًا جديدًا."));
            else if (a.NextStage != null)
                metrics.Add(Text("المرحلة التالية", a.NextStage.StageName));
            return NoExcel(new SummarySection
            {
                Title = "ملخص الموقف التنفيذي والزمني",
                Metrics = metrics
            });
        }

        private static GroupSection? Achieved(
            SiteReportData data, SiteReportOptions options, DateTime periodStart)
        {
            var group = NoExcel(new GroupSection { Title = "ما تم إنجازه" });
            // أعمال الفترة: منجزة وجارية فقط من يوميات معتمدة — المشاكل
            // والملاحظات الفنية والإجراءات لا تخرج هنا أبدًا.
            var works = new List<string>();
            if (options.IncludeDailyLogs)
            {
                foreach (var log in data.DailyLogs
                             .Where(l => l.LogStatus == "معتمدة" && l.LogDate.Date >= periodStart)
                             .OrderBy(l => l.LogDate))
                {
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(log.WorksCompleted))
                        parts.Add($"أُنجز: {ClientSafeWorkText(log.WorksCompleted, completed: true)}");
                    if (!string.IsNullOrWhiteSpace(log.WorksInProgress))
                        parts.Add($"جارٍ: {ClientSafeWorkText(log.WorksInProgress, completed: false)}");
                    if (parts.Count == 0) continue;
                    works.Add($"{SiteTimelineAnalyzer.Fmt(log.LogDate)}" +
                              (string.IsNullOrWhiteSpace(log.StageName)
                                  ? string.Empty : $" — {log.StageName}") +
                              ": " + string.Join("؛ ", parts));
                }
            }
            if (works.Count > 0)
            {
                group.Children.Add(new TextSection
                {
                    Title = "أعمال الفترة (ملخص اليوميات المعتمدة)",
                    IncludeInExcel = false,
                    Paragraphs = works
                });
            }
            return group.Children.Count == 0 ? null : group;
        }
    }
}
