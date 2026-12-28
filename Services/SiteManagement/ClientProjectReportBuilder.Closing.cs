// ClientProjectReportBuilder.Closing.cs
// جزء من ClientProjectReportBuilder: القرارات والمخاطر والجودة والمقارنة والختام — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        private static GroupSection? DecisionsRisksQuality(
            List<SiteReportNote> visibleNotes, SiteReportData data,
            List<SiteReportNote> decisions)
        {
            var group = NoExcel(new GroupSection
            {
                Title = "بنود مفتوحة وملاحظات فنية"
            });
            if (decisions.Count > 0)
            {
                group.Children.Add(ObstaclesTable(
                    "قرارات ومطلوب من العميل", decisions));
            }

            // مخاطر عاجلة لا قسم آخر لها (العامة): المعوقات
            // والقانوني وتغيير المقاول ظهرت في قسمها، والقرارات
            // والجودة هنا، فلا تكرار للبند نفسه مرتين.
            var risks = visibleNotes
                .Where(n => n.Status != "مغلقة"
                            && (n.Priority == "عالية" || n.Priority == "عاجلة")
                            && n.Category == SiteNoteCategories.General)
                .OrderBy(n => PriorityRank(n.Priority))
                .ThenBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();
            if (risks.Count > 0)
                group.Children.Add(ObstaclesTable("مخاطر قادمة", risks));

            var quality = visibleNotes
                .Where(n => n.Category == SiteNoteCategories.Quality)
                .ToList();
            var approvedLogs = data.DailyLogs.Count(l => l.LogStatus == "معتمدة");
            var completedStages = data.Stages.Count(s => s.Status == "مكتملة");
            var paragraphs = new List<string>();
            if (data.Stages.Count > 0 && completedStages > 0)
            {
                paragraphs.Add(
                    $"مراحل منتهية ومستلمة: {completedStages} من {data.Stages.Count} مرحلة مسجلة.");
            }
            if (approvedLogs > 0)
                paragraphs.Add($"يوميات معتمدة في ملف المشروع: {approvedLogs} يومية.");
            foreach (var note in quality)
            {
                paragraphs.Add($"{note.Title} — الحالة: {note.Status}" +
                    (note.Status == "مغلقة" && note.ClosedAt.HasValue
                        ? $" (أُغلقت في {SiteTimelineAnalyzer.Fmt(note.ClosedAt.Value)})"
                        : string.Empty));
            }
            if (decisions.Count == 0 && risks.Count == 0
                && data.Stages.Count > 0
                && data.Stages.All(st => st.Status == "مكتملة"))
            {
                paragraphs.Insert(0,
                    "لا بنود مفتوحة مسجلة ضمن نطاق هذا التقرير: " +
                    "لا قرار مطلوب من العميل ولا ملاحظة فنية مفتوحة " +
                    "في بيانات التقرير حتى تاريخ إصداره.");
            }
            if (paragraphs.Count > 0)
            {
                group.Children.Add(new TextSection
                {
                    Title = "السلامة والجودة والاعتمادات",
                    IncludeInExcel = false,
                    Paragraphs = paragraphs
                });
            }
            return group.Children.Count == 0 ? null : group;
        }

        private static SummarySection? Comparison(
            SiteReportData data, SiteTimelineAnalytics a, DateTime issuedAt,
            bool includeFinancial)
        {
            // أول تقرير: لا قسم مقارنة يشرح غياب المقارنة.
            if (!data.LastClientReportIssuedAt.HasValue)
                return null;
            var metrics = new List<SummaryMetric>();
            {
                var since = data.LastClientReportIssuedAt.Value;
                metrics.Add(new SummaryMetric("تاريخ التقرير السابق",
                    ReportValue.FromDate(since.Date)));
                var completedSince = data.Stages.Count(s =>
                    s.Status == "مكتملة" && s.ActualEndDate.HasValue
                    && s.ActualEndDate.Value > since);
                if (completedSince > 0)
                {
                    metrics.Add(new SummaryMetric("مراحل اكتملت منذ التقرير السابق",
                        ReportValue.FromNumber(completedSince)));
                }
                metrics.Add(new SummaryMetric("الإنجاز الفعلي الآن",
                    ReportValue.FromPercent(a.ActualProgress / 100m),
                    SummaryEmphasis.Total));
                if (includeFinancial && data.ProjectCosts?.CostsSinceLastReport is { } costsSince
                    && costsSince != 0m)
                {
                    metrics.Add(new SummaryMetric("تكاليف المشروع منذ التقرير السابق",
                        ReportValue.FromMoney(costsSince), SummaryEmphasis.Expense));
                }
                if (includeFinancial && data.ProjectCosts?.FeesAccruedSinceLastReport is { } feesSince
                    && feesSince != 0m)
                {
                    metrics.Add(new SummaryMetric("أتعاب مستحقة منذ التقرير السابق",
                        ReportValue.FromMoney(feesSince)));
                }
            }
            return NoExcel(new SummarySection
            {
                Title = "المقارنة بالتقرير السابق",
                Metrics = metrics
            });
        }

        private static GroupSection Closing(
            SiteReportData data, SiteTimelineAnalytics a, bool includeFinancial)
        {
            var engineer = data.ResponsibleEngineerName ?? data.Contract?.EngineerName;
            var group = NoExcel(new GroupSection
            {
                Title = "ملاحظات ختامية واعتماد"
            });
            group.Children.Add(NoExcel(new TextSection
            {
                Title = "الخلاصة الختامية",
                Paragraphs = new List<string>
                {
                    ClosingSummary(data, a, includeFinancial),
                    "هذا التقرير ملخص متابعة حتى تاريخ إصداره" +
                    (includeFinancial
                        ? "، والأرقام المالية فيه بنفس تعريفات كشف حساب العميل"
                        : string.Empty) +
                    (a.ExpectedDelivery.HasValue
                        ? "، وموعد التسليم المتوقع تقديري قابل للتحديث بحسب سير العمل والقرارات المطلوبة."
                        : "."),
                    a.ScopeCompleted
                        ? "اعتماد الموقف: النطاق المسجل في هذا التقرير مكتمل، ولا مرحلة تالية ضمنه. أي أعمال لاحقة خارج هذا النطاق تُنفذ باتفاق ونطاق جديدين."
                        : "اعتماد الموقف: يستمر العمل وفق المراحل والقرارات والمواعيد الموضحة في هذا التقرير، ويُحدَّث الموقف في التقرير التالي.",
                    "إقرار الاستلام: يفيد توقيع العميل أو من يمثله أدناه باستلام هذا التقرير وملحقه، ولا يغيّر وحده أي التزام مالي أو تعاقدي قائم."
                }
            }));
            group.Children.Add(NoExcel(new SignatureSection
            {
                Title = "التوقيع والختم",
                SignatureLabel = string.IsNullOrWhiteSpace(engineer)
                    ? "توقيع المهندس المسؤول"
                    : $"توقيع المهندس المسؤول: {engineer}",
                StampLabel = "ختم المكتب"
            }));
            return group;
        }

        /// <summary>ملخص ختامي من المهندس المسؤول في أسطر قليلة.</summary>
        private static string ClosingSummary(
            SiteReportData data, SiteTimelineAnalytics a, bool includeFinancial)
        {
            var completed = data.Stages.Count(st => st.Status == "مكتملة");
            var summary =
                $"خلاصة المهندس المسؤول: أُنجز {completed} من " +
                $"{data.Stages.Count} مرحلة مسجلة بنسبة إنجاز فعلية " +
                $"{a.ActualProgress:F1}% من نطاق الأعمال المسجل، " +
                $"والموقف الحالي «{a.StatusText}». " +
                "نسبة الإنجاز تخص هذا النطاق وحده ولا تعني اكتمال " +
                "المبنى أو تشطيباته.";
            if (includeFinancial && data.Client != null)
            {
                summary += " الموقف المالي مفصّل في قسم «حسابات " +
                           "المشروع» بالمقبوضات والتكاليف والأتعاب " +
                           "والرصيد واتجاهه وتاريخ إقفاله، وتفاصيل " +
                           "المراحل والصور كاملة في الملحق.";
            }
            return summary;
        }
    }
}
