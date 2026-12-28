// SiteReportDocumentBuilder.Sections.cs
// جزء من SiteReportDocumentBuilder: جداول المراحل واليوميات والملاحظات والصور والتواريخ المهمة — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class SiteReportDocumentBuilder
    {
        private static TableSection StagesTable(SiteReportData data)
        {
            var table = new TableSection
            {
                Title = "المراحل",
                SheetName = "المراحل",
                EmptyText = "لا توجد مراحل مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("index", "#", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("stage", "المرحلة", ReportValueKind.Text, 30),
                    new("status", "الحالة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("progress", "نسبة الإنجاز", ReportValueKind.Percent, 14, ReportAlignment.Center),
                    new("weight", "الوزن", ReportValueKind.Number, 10, ReportAlignment.Center),
                    new("start", "تاريخ البدء", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("duration", "المدة (يوم)", ReportValueKind.Number, 12, ReportAlignment.Center),
                    new("end", "تاريخ الانتهاء", ReportValueKind.Date, 14, ReportAlignment.Center)
                }
            };

            for (var i = 0; i < data.Stages.Count; i++)
            {
                var stage = data.Stages[i];
                var start = stage.ActualStartDate ?? stage.PlannedStartDate;
                var end = stage.ActualEndDate ?? stage.PlannedEndDate
                    ?? (stage.PlannedStartDate.HasValue && stage.PlannedDurationDays.HasValue
                        ? stage.PlannedStartDate.Value.AddDays(stage.PlannedDurationDays.Value)
                        : (DateTime?)null);

                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(stage.StageName),
                    ReportValue.FromText(stage.Status),
                    ReportValue.FromPercent(stage.ProgressPercentage / 100m),
                    ReportValue.FromNumber(stage.Weight),
                    start.HasValue ? ReportValue.FromDate(start.Value) : ReportValue.Empty,
                    stage.PlannedDurationDays.HasValue
                        ? ReportValue.FromNumber(stage.PlannedDurationDays.Value)
                        : ReportValue.Empty,
                    end.HasValue ? ReportValue.FromDate(end.Value) : ReportValue.Empty));
            }

            return table;
        }

        private static TableSection DailyLogsTable(SiteReportData data)
        {
            var table = new TableSection
            {
                Title = "اليوميات",
                SheetName = "اليوميات",
                EmptyText = "لا توجد يوميات مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("completed", "الأعمال المنجزة", ReportValueKind.Text, 36),
                    new("inProgress", "الأعمال الجارية", ReportValueKind.Text, 36),
                    new("labor", "العمالة", ReportValueKind.Text, 22),
                    new("equipment", "المعدات", ReportValueKind.Text, 22),
                    new("materials", "الخامات", ReportValueKind.Text, 22),
                    new("technical", "ملاحظات فنية", ReportValueKind.Text, 28),
                    new("problems", "مشاكل", ReportValueKind.Text, 28),
                    new("required", "إجراءات مطلوبة", ReportValueKind.Text, 28),
                    new("recordedBy", "سجّلها", ReportValueKind.Text, 18)
                }
            };

            // كل اليوميات بنصها الكامل — لا قصّ عند 60 حرفًا كما في الطباعة القديمة.
            foreach (var log in data.DailyLogs)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(log.LogDate),
                    ReportValue.FromText(log.WorksCompleted),
                    ReportValue.FromText(log.WorksInProgress),
                    ReportValue.FromText(log.LaborTeams),
                    ReportValue.FromText(log.Equipment),
                    ReportValue.FromText(log.Materials),
                    ReportValue.FromText(log.TechnicalNotes),
                    ReportValue.FromText(log.Problems),
                    ReportValue.FromText(log.RequiredActions),
                    ReportValue.FromText(log.RecordedByUser)));
            }

            return table;
        }
    }
}
