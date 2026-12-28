// ClientProjectReportBuilder.cs
// v02.15.00 — تقرير متابعة مشروع كامل للعميل بمراحله الثلاث:
// غلاف وملخص تنفيذي بمؤشر حالة مكتوب وإنجاز فعلي مقابل مخطط،
// جدول زمني بشريط بصري وانحرافات وتسليم متوقع، ما تم إنجازه من
// يوميات معتمدة ملخصة (لا خامًا أبدًا — سد تسريب المشاكل والملاحظات
// الفنية)، نظرة قادمة، توقفات ومعوقات وقرارات مصنفة بالأثر
// والمسؤول والموعد، حسابات بالفئة والمرحلة بنفس رصيد كشف العميل،
// صور مختارة مجمعة بالمرحلة، مقارنة بالتقرير السابق، وملخص واتساب.
// قلب نقي بلا EF/WPF: يُختبر ببيانات اصطناعية، وكل الصيغ من مستند
// واحد؛ Excel يأخذ جداول المراحل والحسابات فقط (IncludeInExcel).
// التفكيك المعماري: التحليلات الزمنية في SiteTimelineAnalyzer.cs، وأقسام
// الباني في ClientProjectReportBuilder.*.cs (Summary/Timeline/ClientSafeText/
// Obstacles/Financial/Photos/Closing/Appendix)، والشريط الزمني في
// TimelinePng*.cs — نقل حرفي للأعضاء بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// باني تقرير متابعة العميل وملخص واتساب من اللقطة نفسها.
    /// </summary>
    public static partial class ClientProjectReportBuilder
    {
        /// <summary>
        /// تعليق الشريط الزمني: مفتاح الألوان ومحور التواريخ
        /// وأسماء المراحل بأرقام صفوفها في الرسم (النص العربي لا
        /// يُرسم داخل PNG بلا مكتبة تشكيل، فالأرقام داخل الرسم
        /// والأسماء هنا بنفس الترتيب).
        /// </summary>
        internal static string TimelineCaption(SiteReportData data, DateTime today)
        {
            var rows = TimelinePng.RenderedStages(data);
            var names = string.Join("، ",
                rows.Select((s, i) => $"{i + 1} {s.StageName}"));
            var plannedEqualsActual = rows.Count > 0 && rows.All(st =>
                SiteTimelineAnalyzer.PlannedStart(st)?.Date == st.ActualStartDate?.Date
                && SiteTimelineAnalyzer.PlannedEnd(st)?.Date == st.ActualEndDate?.Date);
            var axisDates = rows.SelectMany(st => new[]
                {
                    SiteTimelineAnalyzer.PlannedStart(st),
                    SiteTimelineAnalyzer.PlannedEnd(st),
                    st.ActualStartDate,
                    st.ActualEndDate
                }).Where(d => d.HasValue).Select(d => d!.Value.Date).ToList();
            var todayInAxis = axisDates.Count > 0
                && today.Date >= axisDates.Min()
                && (rows.Any(st => st.Status != "مكتملة")
                    || today.Date <= axisDates.Max().AddDays(14));
            string caption =
                (plannedEqualsActual
                    ? "التواريخ المخططة مطابقة للفعلية في المراحل كلها كما هي مسجلة، فلا انحراف معروض. "
                    : string.Empty) +
                "مفتاح الألوان: الرمادي هو المخطط، والملون هو الفعلي " +
                "(أخضر مكتملة، أزرق جارية، أحمر متوقفة)" +
                (todayInAxis
                    ? "، والخط العمودي الداكن تاريخ التقرير"
                    : "، وينتهي المحور بعد آخر مرحلة مسجلة") +
                "، والمحور العلوي تواريخ بصيغة سنة-شهر. " +
                "صفوف الرسم مرقمة بترتيب " +
                $"المراحل: {names}. جدول المراحل أعلاه هو بيانات الرسم.";
            // مرحلة نهايتها قبل بدايتها لا تُرسم شريطًا مضللًا،
            // ويُعلن في التعليق أن بياناتها تحتاج مراجعة برقم صفها
            var inverted = rows
                .Select((s, i) => (Stage: s, Row: i + 1))
                .Where(x => TimelinePng.HasInvertedPlanned(x.Stage) ||
                            TimelinePng.HasInvertedActual(x.Stage, today))
                .Select(x => x.Row.ToString(CultureInfo.InvariantCulture))
                .ToList();
            if (inverted.Count > 0)
                caption += " تنبيه: الصفوف " +
                           string.Join("، ", inverted) +
                           " لم يُرسم لها شريط لعدم اتساق تواريخها " +
                           "(نهاية قبل بداية) — بيانات تحتاج مراجعة.";
            return caption;
        }

        public static string ReportNumber(SiteReportData data, DateTime issuedAt)
            => $"{(string.IsNullOrWhiteSpace(data.ProjectCode) ? "مشروع" : data.ProjectCode.Trim())}" +
               $"-{issuedAt:yyyyMMdd}";

        public static (DateTime Start, DateTime End) Period(SiteReportData data, DateTime issuedAt)
        {
            var start = data.LastClientReportIssuedAt
                        ?? data.PlannedStartDate
                        ?? data.ContractDate
                        ?? issuedAt.Date.AddDays(-30);
            return (start.Date, issuedAt.Date);
        }

        public static void Build(
            ReportDocument document, SiteReportData data,
            SiteReportOptions options, DateTime issuedAt)
        {
            var today = issuedAt.Date;
            var analytics = SiteTimelineAnalyzer.Analyze(data, today);
            var (periodStart, periodEnd) = Period(data, issuedAt);
            // خيار الملاحظات يحكم الباني نفسه لا المحمّل فقط:
            // بلا تضمين لا تصل ملاحظة لأي قسم (معوقات/قرارات/
            // مخاطر/جودة/أوامر تغيير) حتى لو حملتها اللقطة.
            var visibleNotes = options.IncludeNotes
                ? data.Notes.Where(n => n.IsClientVisible && !n.IsSnag).ToList()
                : new List<SiteReportNote>();
            var decisions = visibleNotes
                .Where(n => n.Category == SiteNoteCategories.ClientDecision
                            && n.Status != "مغلقة")
                .OrderBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();

            document.Header.Title = "تقرير متابعة مشروع";
            document.Header.ReportType = "تقرير_متابعة_مشروع";
            document.FooterText = ReportTheme.FooterText;
            // الفترة مرة واحدة في ترويسة المخرَج، ورقم التقرير مرة
            // واحدة في الغلاف: لا تكرارهما في أسطر الترويسة ولا
            // أسطر خيارات تضمين داخلية تصل للعميل. نهاية الفترة هي
            // تاريخ الإصدار/الإقفال، وآخر مرحلة منفذة تُذكر صراحة
            // في الملخص حتى لا تُقرأ الفترة كأن عملًا جرى لآخرها.
            document.Header.PeriodText =
                $"{SiteTimelineAnalyzer.Fmt(periodStart)} إلى {SiteTimelineAnalyzer.Fmt(periodEnd)}";
            document.Header.AppliedFilters = new List<string>();

            // نسخة رسمية واحدة من سبع صفحات أساسية وملحق كامل:
            // 1 غلاف، 2 ملخص تنفيذي، 3 موقف تنفيذي، 4 حسابات،
            // 5 و6 سجل صور، 7 ملاحظات واعتماد. كسر الصفحة قبل
            // كل صفحة أساسية حتى لا تنزلق الأقسام وتختلط؛ قسم
            // غائب لخيار إخفاء لا يصنع صفحة فارغة.
            document.Sections.Add(Cover(data, issuedAt));
            // إطفاء الصور/المرفقات يطفئ صورة الغلاف أيضًا: لا
            // صورة تتسلل من الغلاف وخيار الصور مطفأ.
            if (options.IncludeAttachments)
            {
                var coverPhoto = CoverPhoto(data, periodStart);
                if (coverPhoto != null)
                    document.Sections.Add(coverPhoto);
            }

            var executive = ExecutiveSummary(
                data, analytics, decisions, issuedAt, options.IncludeFinancial);
            executive.PageBreakBefore = true;
            document.Sections.Add(executive);
            AddIfPresent(document, ProjectData(data));

            var milestones = MilestonesTable(data, analytics);
            if (milestones != null)
            {
                milestones.PageBreakBefore = true;
                document.Sections.Add(milestones);
            }
            AddIfPresent(document, ExecutionSummary(data, analytics));
            AddIfPresent(document, Achieved(data, options, periodStart));
            AddIfPresent(document, CurrentAndLookAhead(data, analytics, today));
            AddIfPresent(document, PausesAndObstacles(data, visibleNotes, today));

            // أوامر التغيير المعتمدة المختارة للظهور لكل أمر
            // (بند 7 بمراجعة سند): استبدال قسم الملاحظات النصي
            // القديم لا إضافة بجانبه، والتوقيع لا يظهر أبدًا.
            var changeOrders = data.ChangeOrders
                .Where(o => o.ShowInClientReport
                    && ChangeOrderStates.CountsInAdjustedEstimate(
                        o.State))
                .ToList();
            if (changeOrders.Count > 0)
                document.Sections.Add(ChangeOrdersTable(changeOrders));

            // خيار عدم التضمين يعني غياب القسم، لا قسمًا يشرح غيابه.
            if (options.IncludeFinancial)
                AddAccounts(document, data, issuedAt, pageBreakBefore: true);

            if (options.IncludeAttachments)
            {
                foreach (var photoPage in RepresentativePhotoPages(data, periodStart))
                    document.Sections.Add(photoPage);
            }

            var openItems = DecisionsRisksQuality(visibleNotes, data, decisions);
            if (openItems != null)
            {
                openItems.PageBreakBefore = true;
                document.Sections.Add(openItems);
            }
            var comparison = Comparison(
                data, analytics, issuedAt, options.IncludeFinancial);
            if (openItems == null && comparison != null)
                comparison.PageBreakBefore = true;
            AddIfPresent(document, comparison);
            var closing = Closing(data, analytics, options.IncludeFinancial);
            if (openItems == null && comparison == null)
                closing.PageBreakBefore = true;
            document.Sections.Add(closing);

            AddAppendix(document, data, options, analytics, today, periodStart);
        }

        /// <summary>ملخص واتساب قصير من اللقطة نفسها — بلا إرسال تلقائي.</summary>
        public static string BuildWhatsAppSummary(SiteReportData data, DateTime issuedAt)
        {
            var analytics = SiteTimelineAnalyzer.Analyze(data, issuedAt.Date);
            var decision = data.Notes
                .Where(n => n.IsClientVisible && !n.IsSnag
                            && n.Category == SiteNoteCategories.ClientDecision
                            && n.Status != "مغلقة")
                .OrderBy(n => n.DueDate ?? DateTime.MaxValue)
                .FirstOrDefault();
            var lines = new List<string>
            {
                $"تقرير متابعة مشروع: {data.ProjectName}",
                $"الحالة: {analytics.StatusIndicator} — {analytics.StatusText}",
                analytics.HasPlannedSchedule
                    ? $"نسبة الإنجاز: فعلي {analytics.ActualProgress:F1}% مقابل مخطط {analytics.PlannedProgress:F1}%"
                    : $"نسبة الإنجاز الفعلية: {analytics.ActualProgress:F1}% — لا توجد خطة زمنية مسجلة",
                analytics.CurrentStage != null
                    ? $"المرحلة الحالية: {analytics.CurrentStage.StageName} ({analytics.CurrentStage.ProgressPercentage:F0}%)"
                    : "المرحلة الحالية: لا مرحلة جارية مسجلة",
                analytics.NextStage != null
                    ? $"الخطوة التالية: {analytics.NextStage.StageName}" +
                      (SiteTimelineAnalyzer.PlannedStart(analytics.NextStage) is { } start
                          ? $" — مخطط بدئها {SiteTimelineAnalyzer.Fmt(start)}"
                          : string.Empty)
                    : "الخطوة التالية: لا مرحلة تالية مسجلة",
                analytics.ScheduleSentence,
                decision != null
                    ? $"قرار مطلوب منكم: {decision.Title}" +
                      (decision.DueDate.HasValue
                          ? $" قبل {SiteTimelineAnalyzer.Fmt(decision.DueDate.Value)}"
                          : string.Empty)
                    : "لا قرار مطلوب منكم حاليًا.",
                "التقرير الكامل PDF يُرفق مع هذه الرسالة."
            };
            return string.Join("\n", lines);
        }

        // ----- مساعدات -----

        private static T NoExcel<T>(T section) where T : ReportSection
        {
            section.IncludeInExcel = false;
            return section;
        }

        private static int PriorityRank(string? priority) => priority switch
        {
            "عاجلة" => 0,
            "عالية" => 1,
            "متوسطة" => 2,
            _ => 3
        };

        private static SummaryMetric Text(string label, string? value)
            => new(label, ReportValue.FromText(
                string.IsNullOrWhiteSpace(value) ? "غير محدد" : value));

        private static void AddIfPresent(
            ReportDocument document, ReportSection? section)
        {
            if (section != null)
                document.Sections.Add(section);
        }

        /// <summary>سطر ملخص بقيمة حقيقية فقط؛ الفارغ يُحذف لا «غير محدد».</summary>
        private static void AddText(
            List<SummaryMetric> metrics, string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                metrics.Add(Text(label, value.Trim()));
        }

        /// <summary>
        /// نسبة نصية لا تنكسر بين الرقم وعلامة ٪ عند التفاف السطر
        /// (رابط كلمة U+2060 بينهما).
        /// </summary>
        private static string PercentText(decimal value)
            => $"{value:F0}\u2060%";

        private static string RangeText(
            DateTime? from, DateTime? to, string emptyText = "غير محدد")
        {
            if (!from.HasValue && !to.HasValue) return emptyText;
            var fromText = from.HasValue ? SiteTimelineAnalyzer.Fmt(from.Value) : "—";
            var toText = to.HasValue ? SiteTimelineAnalyzer.Fmt(to.Value) : "جارٍ";
            return $"{fromText} – {toText}";
        }

        private static ReportValue DateValue(DateTime? value)
            => value.HasValue ? ReportValue.FromDate(value.Value.Date) : ReportValue.Empty;
    }
}
