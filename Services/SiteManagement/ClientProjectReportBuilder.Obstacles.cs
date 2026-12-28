// ClientProjectReportBuilder.Obstacles.cs
// جزء من ClientProjectReportBuilder: الجاري والنظرة القادمة والتوقفات والمعوقات وأوامر التغيير — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        private static GroupSection? CurrentAndLookAhead(
            SiteReportData data, SiteTimelineAnalytics a, DateTime today)
        {
            if (a.ScopeCompleted)
                return null;
            var group = NoExcel(new GroupSection { Title = "الوضع الحالي والنظرة القادمة" });
            var current = new List<string>();
            if (a.CurrentStage != null)
            {
                current.Add($"المرحلة الجارية: {a.CurrentStage.StageName} " +
                            $"بنسبة {PercentText(a.CurrentStage.ProgressPercentage)}، " +
                            $"والمتبقي فيها {PercentText(100m - a.CurrentStage.ProgressPercentage)}.");
                var plannedEnd = SiteTimelineAnalyzer.PlannedEnd(a.CurrentStage);
                if (plannedEnd.HasValue)
                    current.Add($"انتهاؤها المخطط: {SiteTimelineAnalyzer.Fmt(plannedEnd.Value)}.");
            }
            // بلا مرحلة جارية ولا توقف لا سطر «لا مرحلة جارية»:
            // الملخص التنفيذي قال الحالة أصلًا.
            if (a.IsPaused)
            {
                current.Add(a.PauseReasonVisible != null
                    ? $"العمل متوقف حاليًا — السبب: {a.PauseReasonVisible}"
                    : "العمل متوقف حاليًا، وسبب التوقف غير مُعلن في هذا التقرير.");
            }
            if (current.Count > 0)
            {
                group.Children.Add(new TextSection
                {
                    Title = "الوضع الحالي",
                    IncludeInExcel = false,
                    Paragraphs = current
                });
            }

            var upcoming = data.Stages
                .Where(s => s.Status == "لم تبدأ" || s.Status == "قيد التنفيذ"
                            || s.Status == "متوقفة")
                .Take(4)
                .ToList();
            var table = new TableSection
            {
                Title = "أعمال الفترة التالية (نظرة قادمة)",
                IncludeInExcel = false,
                EmptyText = "لا أعمال قادمة مسجلة — المراحل كلها منتهية أو غير مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "العمل/المرحلة", ReportValueKind.Text, 34),
                    new("plannedStart", "بدء مخطط", ReportValueKind.Date, 15, ReportAlignment.Center),
                    new("plannedEnd", "انتهاء مخطط", ReportValueKind.Date, 15, ReportAlignment.Center),
                    new("status", "الحالة", ReportValueKind.Text, 16, ReportAlignment.Center)
                }
            };
            foreach (var s in upcoming)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(s.StageName),
                    DateValue(SiteTimelineAnalyzer.PlannedStart(s)),
                    DateValue(SiteTimelineAnalyzer.PlannedEnd(s)),
                    ReportValue.FromText(s.Status)));
            }
            if (upcoming.Count > 0)
                group.Children.Add(table);
            return group.Children.Count == 0 ? null : group;
        }

        private static GroupSection? PausesAndObstacles(
            SiteReportData data, List<SiteReportNote> visibleNotes, DateTime today)
        {
            var group = NoExcel(new GroupSection { Title = "التوقفات والمعوقات" });

            var pauses = new TableSection
            {
                Title = "سجل التوقفات",
                IncludeInExcel = false,
                EmptyText = "لا توجد توقفات مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "المرحلة", ReportValueKind.Text, 26),
                    new("start", "بدء التوقف", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("resume", "الاستئناف", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("days", "المدة (يوم)", ReportValueKind.Number, 12, ReportAlignment.Center),
                    new("reason", "السبب", ReportValueKind.Text, 44)
                }
            };
            foreach (var pause in data.Pauses)
            {
                var days = Math.Max(0,
                    ((pause.ResumeTime ?? today) - pause.PauseStartTime.Date).Days);
                pauses.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(pause.StageName),
                    ReportValue.FromDate(pause.PauseStartTime.Date),
                    pause.ResumeTime.HasValue
                        ? ReportValue.FromDate(pause.ResumeTime.Value.Date)
                        : ReportValue.FromText("لم يُستأنف بعد"),
                    ReportValue.FromNumber(days),
                    ReportValue.FromText(pause.ShowReasonToClient
                        ? pause.PauseReason +
                          (string.IsNullOrWhiteSpace(pause.AdditionalDescription)
                              ? string.Empty : $" — {pause.AdditionalDescription}")
                        : "سبب غير مُعلن في التقرير")));
            }
            if (data.Pauses.Count > 0)
                group.Children.Add(pauses);

            // قرارات العميل والجودة لهما قسمهما لاحقًا؛ تكرارهما
            // هنا كان يطيل التقرير بلا معلومة جديدة.
            var obstacles = visibleNotes
                .Where(n => n.Category is SiteNoteCategories.Obstacle
                            or SiteNoteCategories.ContractorChange
                            or SiteNoteCategories.Legal)
                .OrderBy(n => n.Status == "مغلقة" ? 1 : 0)
                .ThenBy(n => PriorityRank(n.Priority))
                .ThenBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();
            if (obstacles.Count > 0)
                group.Children.Add(ObstaclesTable("أهم النقاط والمعوقات", obstacles));
            return group.Children.Count == 0 ? null : group;
        }

        private static TableSection ObstaclesTable(string title, List<SiteReportNote> notes)
        {
            var table = new TableSection
            {
                Title = title,
                IncludeInExcel = false,
                EmptyText = "لا توجد نقاط مصنفة ظاهرة للعميل في هذا القسم.",
                Columns = new List<ReportColumn>
                {
                    new("item", "البند", ReportValueKind.Text, 34),
                    new("category", "التصنيف", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("impact", "الأثر", ReportValueKind.Text, 36),
                    new("owner", "المسؤول", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("due", "الموعد المطلوب", ReportValueKind.Date, 15, ReportAlignment.Center),
                    new("status", "الحالة", ReportValueKind.Text, 20, ReportAlignment.Center)
                }
            };
            foreach (var note in notes)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(note.Title +
                        (string.IsNullOrWhiteSpace(note.StageName)
                            ? string.Empty : $" ({note.StageName})")),
                    ReportValue.FromText(note.Category),
                    ReportValue.FromText(ImpactText(note)),
                    ReportValue.FromText(string.IsNullOrWhiteSpace(note.AssignedTo)
                        ? (note.Category == SiteNoteCategories.ClientDecision
                            ? "العميل" : "المكتب")
                        : note.AssignedTo),
                    note.DueDate.HasValue
                        ? ReportValue.FromDate(note.DueDate.Value.Date)
                        : ReportValue.Empty,
                    ReportValue.FromText(note.Status == "مغلقة"
                        ? "حُلّت" + (note.ClosedAt.HasValue
                            ? $" في {SiteTimelineAnalyzer.Fmt(note.ClosedAt.Value)}"
                            : string.Empty)
                        : note.Status)));
            }
            return table;
        }

        private static string ImpactText(SiteReportNote note) => note.Category switch
        {
            SiteNoteCategories.ClientDecision =>
                "تأجيل القرار يؤخر بدء/استمرار العمل المرتبط به ويحرّك موعد التسليم المتوقع.",
            SiteNoteCategories.Legal =>
                "قد يوقف العمل أو يؤخره حتى استيفاء المتطلب القانوني.",
            SiteNoteCategories.ContractorChange =>
                "يؤثر على استمرارية التنفيذ والجدول حتى استقرار المقاول البديل.",
            SiteNoteCategories.Quality =>
                "يؤثر على اعتماد الأعمال وقد يتطلب إعادة تنفيذ قبل المتابعة.",
            _ => "قد يؤثر على الجدول الزمني إن لم يُغلق بموعدِه."
        };

        private static TableSection ChangeOrdersTable(
            List<SiteReportChangeOrder> orders)
        {
            var table = new TableSection
            {
                Title = "أوامر تغيير معتمدة",
                IncludeInExcel = false,
                EmptyText = "لا أوامر تغيير معتمدة مختارة للظهور.",
                Columns = new List<ReportColumn>
                {
                    new("number", "رقم الأمر", ReportValueKind.Text, 14,
                        ReportAlignment.Center),
                    new("title", "التغيير المعتمد", ReportValueKind.Text, 40),
                    new("stage", "المرحلة", ReportValueKind.Text, 18),
                    new("net", "صافي القيمة", ReportValueKind.Money, 16),
                    new("duration", "أثر المدة", ReportValueKind.Text, 16,
                        ReportAlignment.Center),
                    new("approved", "تاريخ الاعتماد", ReportValueKind.Date,
                        16, ReportAlignment.Center),
                    new("state", "الحالة", ReportValueKind.Text, 18,
                        ReportAlignment.Center)
                }
            };
            foreach (var order in orders)
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(order.NumberText),
                    ReportValue.FromText(order.Title),
                    ReportValue.FromText(order.StageName ?? "المشروع كله"),
                    ReportValue.FromMoney(order.NetAmount),
                    ReportValue.FromText(
                        order.DurationEffectDays.HasValue
                            ? order.DurationEffectDays.Value == 0
                                ? "لا أثر"
                                : $"{order.DurationEffectDays.Value:+#;-#;0} يوم"
                            : "—"),
                    order.ApprovedAt.HasValue
                        ? ReportValue.FromDate(order.ApprovedAt.Value.Date)
                        : ReportValue.Empty,
                    ReportValue.FromText(order.State)));
            return table;
        }
    }
}
