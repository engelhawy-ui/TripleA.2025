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
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>تحليلات الجدول الزمني المشتقة من المراحل والتوقفات.</summary>
    public sealed class SiteTimelineAnalytics
    {
        public decimal ActualProgress { get; set; }
        public decimal PlannedProgress { get; set; }
        public string StatusText { get; set; } = string.Empty;
        public string StatusIndicator { get; set; } = string.Empty;
        public string ScheduleSentence { get; set; } = string.Empty;
        public int DelayDays { get; set; }
        public int PauseDays { get; set; }
        public DateTime? PlannedDelivery { get; set; }
        public DateTime? ExpectedDelivery { get; set; }
        public SiteReportStage? CurrentStage { get; set; }
        public SiteReportStage? NextStage { get; set; }
        public bool IsPaused { get; set; }
        public string? PauseReasonVisible { get; set; }
    }

    public static class SiteTimelineAnalyzer
    {
        public static SiteTimelineAnalytics Analyze(SiteReportData data, DateTime today)
        {
            today = today.Date;
            var stages = data.Stages;
            var result = new SiteTimelineAnalytics();

            result.ActualProgress = Weighted(stages, s =>
                s.Status == "مكتملة" ? 100m : Clamp(s.ProgressPercentage));
            result.PlannedProgress = Weighted(stages, s => PlannedFraction(s, today) * 100m);
            if (stages.Count == 0)
            {
                result.ActualProgress = Clamp(data.ProgressPercentage);
                result.PlannedProgress = ProjectPlannedFraction(data, today) * 100m;
            }

            result.CurrentStage = stages.FirstOrDefault(s => s.Status == "قيد التنفيذ")
                                  ?? stages.FirstOrDefault(s => s.Status == "متوقفة");
            result.NextStage = stages.FirstOrDefault(s => s.Status == "لم تبدأ");
            result.IsPaused = stages.Any(s => s.Status == "متوقفة")
                              || data.Status == "متوقفة";
            var openPause = data.Pauses.LastOrDefault(p => p.ResumeTime == null);
            if (openPause != null && openPause.ShowReasonToClient)
                result.PauseReasonVisible = openPause.PauseReason;

            result.PauseDays = PauseUnionDays(data.Pauses, today);
            var stageEnds = stages.Where(s => PlannedEnd(s).HasValue)
                .Select(s => PlannedEnd(s)!.Value).ToList();
            result.PlannedDelivery = data.PlannedEndDate
                                     ?? (stageEnds.Count > 0 ? stageEnds.Max() : (DateTime?)null);

            // التأخير الحالي: أكبر تجاوز لنهاية مخططة لمرحلة غير منتهية،
            // أو تجاوز التسليم المخطط للمشروع كله.
            var delay = 0;
            foreach (var stage in stages.Where(s => s.Status != "مكتملة"))
            {
                var plannedEnd = PlannedEnd(stage);
                if (plannedEnd.HasValue && today > plannedEnd.Value.Date
                    && (stage.ActualStartDate.HasValue || stage.Status != "لم تبدأ"
                        || PlannedStart(stage) is { } ps && today > ps.Date))
                {
                    delay = Math.Max(delay, (today - plannedEnd.Value.Date).Days);
                }
            }
            if (result.PlannedDelivery.HasValue && today > result.PlannedDelivery.Value.Date
                && !stages.All(s => s.Status == "مكتملة") && stages.Count > 0)
            {
                delay = Math.Max(delay, (today - result.PlannedDelivery.Value.Date).Days);
            }
            result.DelayDays = delay;

            // التسليم المتوقع: التوقف سببٌ داخل التأخير الحالي أصلًا،
            // فجمعهما يحسب التوقف مرتين. الانزلاق هو الأكبر منهما:
            // تأخيرٌ قائم يشمل أثر التوقفات، أو توقفات لم تتحول بعد
            // إلى تجاوز موعد مرحلة فتُرحّل التسليم بمقدارها.
            result.ExpectedDelivery = result.PlannedDelivery?.Date
                .AddDays(Math.Max(result.PauseDays, delay));
            if (result.ExpectedDelivery == null && stages.Any(s => s.Status != "مكتملة"))
            {
                var remaining = stages.Where(s => s.Status != "مكتملة")
                    .Sum(s => s.PlannedDurationDays ?? 0);
                if (remaining > 0)
                    result.ExpectedDelivery = today.AddDays(remaining);
            }

            var completed = stages.Count > 0 && stages.All(s => s.Status == "مكتملة");
            var lag = result.PlannedProgress - result.ActualProgress;
            result.StatusText = completed ? "مكتمل"
                : result.IsPaused ? "متوقف"
                : stages.Any(s => s.Status == "قيد التنفيذ") ? "جارٍ"
                : string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;

            var openUrgent = data.Notes.Any(n => n.IsClientVisible
                && n.Status != "مغلقة"
                && (n.Priority == "عالية" || n.Priority == "عاجلة")
                && n.Category != SiteNoteCategories.General);
            result.StatusIndicator = completed ? "● مكتمل"
                : delay > 7 || lag > 10m ? "● متأخر"
                : result.IsPaused || delay > 0 || lag > 3m || openUrgent
                    ? "● يحتاج انتباه"
                    : "● وفق الخطة";

            result.ScheduleSentence = completed
                ? "المشروع مكتمل المراحل المسجلة."
                : delay > 0
                    ? $"متأخرون {delay} يومًا عن الجدول المخطط" +
                      (result.PauseDays > 0 ? $"، والتوقفات المسجلة {result.PauseDays} يومًا" : string.Empty) +
                      (result.ExpectedDelivery.HasValue
                          ? $"، والتسليم المتوقع تقديريًا {Fmt(result.ExpectedDelivery.Value)}."
                          : ".")
                    : lag > 3m
                        ? $"الإنجاز الفعلي أقل من المخطط حتى اليوم بمقدار {lag:F1} نقطة مئوية، دون تجاوز موعد مرحلة بعد."
                        : result.ActualProgress > result.PlannedProgress + 3m
                            ? "الإنجاز الفعلي متقدم على المخطط حتى اليوم."
                            : "المشروع على الجدول المخطط حتى اليوم.";
            return result;
        }

        /// <summary>
        /// أيام التوقف باتحاد فتراتها لا بجمعها: توقفا مرحلتين في
        /// الفترة نفسها لا يُحسبان مرتين، والتوقف المستثنى من المدة
        /// (IsExcludedFromDuration) لا يُرحّل التسليم المتوقع.
        /// </summary>
        internal static int PauseUnionDays(List<SiteReportPause> pauses, DateTime today)
        {
            var intervals = pauses
                .Where(p => !p.IsExcludedFromDuration)
                .Select(p => (Start: p.PauseStartTime.Date,
                              End: (p.ResumeTime ?? today).Date))
                .Where(i => i.End > i.Start)
                .OrderBy(i => i.Start)
                .ToList();
            var days = 0;
            DateTime? mergedStart = null, mergedEnd = null;
            foreach (var interval in intervals)
            {
                if (mergedStart == null)
                {
                    mergedStart = interval.Start;
                    mergedEnd = interval.End;
                }
                else if (interval.Start <= mergedEnd!.Value)
                {
                    if (interval.End > mergedEnd.Value)
                        mergedEnd = interval.End;
                }
                else
                {
                    days += (mergedEnd!.Value - mergedStart.Value).Days;
                    mergedStart = interval.Start;
                    mergedEnd = interval.End;
                }
            }
            if (mergedStart != null)
                days += (mergedEnd!.Value - mergedStart.Value).Days;
            return days;
        }

        public static DateTime? PlannedStart(SiteReportStage stage) => stage.PlannedStartDate;

        public static DateTime? PlannedEnd(SiteReportStage stage)
            => stage.PlannedEndDate
               ?? (stage.PlannedStartDate.HasValue && stage.PlannedDurationDays.HasValue
                   ? stage.PlannedStartDate.Value.AddDays(stage.PlannedDurationDays.Value)
                   : (DateTime?)null);

        /// <summary>انحراف مرحلة بالأيام: موجب = تأخير، سالب = تقدم.</summary>
        public static int? StageDeviationDays(SiteReportStage stage, DateTime today)
        {
            var plannedEnd = PlannedEnd(stage);
            if (!plannedEnd.HasValue) return null;
            if (stage.Status == "مكتملة" && stage.ActualEndDate.HasValue)
                return (stage.ActualEndDate.Value.Date - plannedEnd.Value.Date).Days;
            if (stage.Status != "مكتملة" && today.Date > plannedEnd.Value.Date
                && stage.Status != "لم تبدأ")
                return (today.Date - plannedEnd.Value.Date).Days;
            return null;
        }

        private static decimal Weighted(
            List<SiteReportStage> stages, Func<SiteReportStage, decimal> value)
        {
            if (stages.Count == 0) return 0m;
            var totalWeight = stages.Sum(s => s.Weight);
            return totalWeight > 0
                ? stages.Sum(s => s.Weight * value(s)) / totalWeight
                : stages.Average(value);
        }

        private static decimal PlannedFraction(SiteReportStage stage, DateTime today)
        {
            var start = PlannedStart(stage);
            var end = PlannedEnd(stage);
            if (!start.HasValue || !end.HasValue || end.Value <= start.Value)
                return stage.Status == "مكتملة" ? 1m : 0m;
            if (today <= start.Value.Date) return 0m;
            if (today >= end.Value.Date) return 1m;
            return (decimal)(today - start.Value.Date).Days
                   / Math.Max(1, (end.Value.Date - start.Value.Date).Days);
        }

        private static decimal ProjectPlannedFraction(SiteReportData data, DateTime today)
        {
            if (!data.PlannedStartDate.HasValue || !data.PlannedEndDate.HasValue
                || data.PlannedEndDate.Value <= data.PlannedStartDate.Value)
                return 0m;
            if (today <= data.PlannedStartDate.Value.Date) return 0m;
            if (today >= data.PlannedEndDate.Value.Date) return 1m;
            return (decimal)(today - data.PlannedStartDate.Value.Date).Days
                   / Math.Max(1, (data.PlannedEndDate.Value.Date
                                  - data.PlannedStartDate.Value.Date).Days);
        }

        private static decimal Clamp(decimal value)
            => Math.Max(0m, Math.Min(100m, value));

        internal static string Fmt(DateTime date)
            => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// باني تقرير متابعة العميل وملخص واتساب من اللقطة نفسها.
    /// </summary>
    public static class ClientProjectReportBuilder
    {
        private const int MaxPhotos = 12;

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
                ? data.Notes.Where(n => n.IsClientVisible).ToList()
                : new List<SiteReportNote>();
            var decisions = visibleNotes
                .Where(n => n.Category == SiteNoteCategories.ClientDecision
                            && n.Status != "مغلقة")
                .OrderBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();

            document.Header.Title = "تقرير متابعة مشروع";
            document.Header.ReportType = "تقرير_متابعة_مشروع";
            document.Header.PeriodText =
                $"{SiteTimelineAnalyzer.Fmt(periodStart)} إلى {SiteTimelineAnalyzer.Fmt(periodEnd)}";
            document.Header.AppliedFilters = new List<string>
            {
                $"رقم التقرير: {ReportNumber(data, issuedAt)}",
                $"فترة التقرير: {document.Header.PeriodText}",
                $"الصور المختارة: {(options.IncludeAttachments ? "مضمّنة" : "غير مضمّنة")}",
                $"الحسابات: {(options.IncludeFinancial ? "مضمّنة" : "غير مضمّنة")}"
            };

            document.Sections.Add(Cover(data, issuedAt, periodStart, periodEnd));
            if (data.CoverImageBytes is { Length: > 0 })
            {
                document.Sections.Add(new ImageSection
                {
                    Title = "صورة المشروع",
                    IncludeInExcel = false,
                    PngBytes = data.CoverImageBytes,
                    Caption = $"{data.ProjectName} — صورة غلاف المشروع",
                    EmptyText = "صورة غلاف المشروع غير متوفرة على هذا الجهاز.",
                    DataTableNote = "صورة غلاف — تظهر في PDF وHTML وWord فقط."
                });
            }
            document.Sections.Add(ExecutiveSummary(data, analytics, decisions, issuedAt));
            document.Sections.Add(ProjectData(data));
            document.Sections.Add(TimelineTable(data, today));
            var timelinePng = TimelinePng.Render(data, today);
            if (timelinePng != null)
            {
                document.Sections.Add(new ImageSection
                {
                    Title = "الشريط الزمني: مخطط مقابل فعلي",
                    IncludeInExcel = false,
                    PngBytes = timelinePng,
                    Caption = "كل صف مرحلة بترتيبها: الشريط الرمادي هو المخطط، " +
                              "والملون هو الفعلي (أخضر مكتملة، أزرق جارية، أحمر متوقفة)، " +
                              "والخط العمودي تاريخ التقرير. جدول المراحل أعلاه هو بيانات الرسم.",
                    EmptyText = "لا توجد تواريخ مخططة كافية لرسم الشريط الزمني.",
                    DataTableNote = "الشريط الزمني يظهر صورة في PDF وHTML وWord؛ بياناته جدول «الجدول الزمني للمراحل»."
                });
            }
            document.Sections.Add(Achieved(data, options, periodStart));
            document.Sections.Add(CurrentAndLookAhead(data, analytics, today));
            document.Sections.Add(PausesAndObstacles(data, visibleNotes, today));

            var changeOrders = visibleNotes.Where(n =>
                (n.Title?.Contains("أمر تغيير") ?? false)
                || (n.Details?.Contains("أمر تغيير") ?? false)).ToList();
            if (changeOrders.Count > 0)
                document.Sections.Add(ChangeOrders(changeOrders));

            if (options.IncludeFinancial)
                AddAccounts(document, data);
            else
            {
                document.Sections.Add(NoExcel(new TextSection
                {
                    Title = "الحسابات",
                    Paragraphs = new List<string>
                    {
                        "قسم الحسابات غير مضمّن في هذا الإصدار بناءً على خيار التصدير."
                    }
                }));
            }

            if (options.IncludeAttachments)
                document.Sections.Add(Photos(data));

            document.Sections.Add(DecisionsRisksQuality(visibleNotes, data, decisions));
            document.Sections.Add(Comparison(data, analytics, issuedAt, options.IncludeFinancial));
            document.Sections.Add(Closing(data, issuedAt));
        }

        /// <summary>ملخص واتساب قصير من اللقطة نفسها — بلا إرسال تلقائي.</summary>
        public static string BuildWhatsAppSummary(SiteReportData data, DateTime issuedAt)
        {
            var analytics = SiteTimelineAnalyzer.Analyze(data, issuedAt.Date);
            var decision = data.Notes
                .Where(n => n.IsClientVisible
                            && n.Category == SiteNoteCategories.ClientDecision
                            && n.Status != "مغلقة")
                .OrderBy(n => n.DueDate ?? DateTime.MaxValue)
                .FirstOrDefault();
            var lines = new List<string>
            {
                $"تقرير متابعة مشروع: {data.ProjectName}",
                $"الحالة: {analytics.StatusIndicator} — {analytics.StatusText}",
                $"نسبة الإنجاز: فعلي {analytics.ActualProgress:F1}% مقابل مخطط {analytics.PlannedProgress:F1}%",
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

        // ----- الأقسام -----

        private static SummarySection Cover(
            SiteReportData data, DateTime issuedAt, DateTime periodStart, DateTime periodEnd)
        {
            var metrics = new List<SummaryMetric>
            {
                Text("المشروع", data.ProjectName),
                Text("العميل", data.Client?.OwnerName),
                Text("رقم القطعة", data.Client?.PieceNumber ?? data.PieceNumber),
                Text("الحي", data.Client?.NeighborhoodNumber),
                Text("المجاورة", data.Client?.DistrictNumber),
                Text("رقم التقرير", ReportNumber(data, issuedAt)),
                new("تاريخ الإصدار", ReportValue.FromDate(issuedAt.Date)),
                Text("فترة التقرير",
                    $"{SiteTimelineAnalyzer.Fmt(periodStart)} إلى {SiteTimelineAnalyzer.Fmt(periodEnd)}")
            };
            return NoExcel(new SummarySection { Title = "غلاف التقرير", Metrics = metrics });
        }

        private static SummarySection ExecutiveSummary(
            SiteReportData data, SiteTimelineAnalytics a,
            List<SiteReportNote> decisions, DateTime issuedAt)
        {
            var metrics = new List<SummaryMetric>
            {
                Text("مؤشر الحالة العام", a.StatusIndicator),
                Text("الحالة", a.IsPaused && a.PauseReasonVisible != null
                    ? $"{a.StatusText} — السبب: {a.PauseReasonVisible}"
                    : a.StatusText),
                new("نسبة الإنجاز الفعلية",
                    ReportValue.FromPercent(a.ActualProgress / 100m), SummaryEmphasis.Total),
                new("نسبة الإنجاز المخططة حتى اليوم",
                    ReportValue.FromPercent(a.PlannedProgress / 100m)),
                Text("أين نحن من الجدول الزمني", a.ScheduleSentence),
                Text("المرحلة الحالية", a.CurrentStage == null
                    ? "لا مرحلة جارية مسجلة"
                    : $"{a.CurrentStage.StageName} — {a.CurrentStage.ProgressPercentage:F0}%"),
                DateOrText("التسليم المخطط", a.PlannedDelivery),
                Text("التسليم المتوقع (تقديري)", a.ExpectedDelivery.HasValue
                    ? $"{SiteTimelineAnalyzer.Fmt(a.ExpectedDelivery.Value)} — تقدير مبني على المخطط والتوقفات والتأخير الحالي"
                    : "غير محدد لعدم كفاية التواريخ المخططة"),
                Text("أهم قرار مطلوب من العميل", decisions.Count == 0
                    ? "لا قرار مطلوب حاليًا"
                    : decisions[0].Title + (decisions[0].DueDate.HasValue
                        ? $" — قبل {SiteTimelineAnalyzer.Fmt(decisions[0].DueDate.Value)}"
                        : string.Empty)),
                Text("موعد التقرير التالي", NextReportText(data, issuedAt))
            };
            if (a.DelayDays > 0)
            {
                metrics.Add(Text("خطة معالجة التأخير",
                    a.NextStage != null
                        ? $"تقديم بدء «{a.NextStage.StageName}» فور إنهاء المرحلة الحالية ومتابعة المعوقات المفتوحة أدناه؛ " +
                          "أي قرار مطلوب من العميل مذكور بموعدِه حتى لا يزيد التأخير."
                        : "متابعة المعوقات المفتوحة أدناه وإغلاقها بمواعيدها؛ أي قرار مطلوب من العميل مذكور بموعدِه."));
            }
            return NoExcel(new SummarySection { Title = "الملخص التنفيذي", Metrics = metrics });
        }

        private static string NextReportText(SiteReportData data, DateTime issuedAt)
        {
            if (data.LastClientReportIssuedAt.HasValue)
            {
                var interval = Math.Max(1, (issuedAt.Date - data.LastClientReportIssuedAt.Value.Date).Days);
                return $"{SiteTimelineAnalyzer.Fmt(issuedAt.Date.AddDays(interval))} " +
                       $"(بنفس فاصل التقرير السابق: {interval} يومًا)";
            }
            return $"{SiteTimelineAnalyzer.Fmt(issuedAt.Date.AddDays(14))} " +
                   "(مقترح بعد أسبوعين ما لم يُتفق على غيره)";
        }

        private static SummarySection ProjectData(SiteReportData data)
        {
            var metrics = new List<SummaryMetric>
            {
                Text("نوع المشروع", data.ProjectTypeName),
                Text("طبيعة العمل", data.WorkNature),
                Text("عنوان الموقع", data.SiteAddress),
                Text("المدينة", data.City ?? data.Client?.PieceCity),
                Text("النموذج", data.Client?.Model),
                Text("الأدوار", data.Client?.FloorsText),
                data.Client?.LandArea is { } area
                    ? new SummaryMetric("مساحة الأرض (م²)", ReportValue.FromQuantity(area))
                    : Text("مساحة الأرض", null),
                Text("عقد الإشراف", data.Contract?.ContractNumber
                                     ?? data.Fees?.ContractNumber),
                Text("نوع الأتعاب", data.Fees?.KindText),
                Text("المهندس المسؤول",
                    data.ResponsibleEngineerName ?? data.Contract?.EngineerName),
                Text("المقاول الحالي",
                    data.ContractorName ?? data.ContractorContact?.Name
                    ?? data.Stages.LastOrDefault(s => !string.IsNullOrWhiteSpace(s.Contractor))?.Contractor)
            };
            if (!string.IsNullOrWhiteSpace(data.LicenseStatusText))
                metrics.Add(Text("حالة الترخيص", data.LicenseStatusText));
            return NoExcel(new SummarySection { Title = "بيانات المشروع", Metrics = metrics });
        }

        private static TableSection TimelineTable(SiteReportData data, DateTime today)
        {
            // ستة أعمدة حتى يبقى التقرير طوليًا؛ المخطط والفعلي مديان
            // منفصلان لا مخلوطان في عمود واحد كما كان.
            var table = new TableSection
            {
                Title = "الجدول الزمني للمراحل",
                SheetName = "المراحل",
                EmptyText = "لا توجد مراحل مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "المرحلة", ReportValueKind.Text, 30),
                    new("status", "الحالة", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("progress", "الإنجاز", ReportValueKind.Percent, 12, ReportAlignment.Center),
                    new("planned", "المخطط (من – إلى)", ReportValueKind.Text, 30, ReportAlignment.Center),
                    new("actual", "الفعلي (من – إلى)", ReportValueKind.Text, 30, ReportAlignment.Center),
                    new("deviation", "الانحراف (يوم)", ReportValueKind.Number, 14, ReportAlignment.Center)
                }
            };
            foreach (var s in data.Stages)
            {
                var deviation = SiteTimelineAnalyzer.StageDeviationDays(s, today);
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(s.StageName),
                    ReportValue.FromText(s.Status),
                    ReportValue.FromPercent(
                        (s.Status == "مكتملة" ? 100m : s.ProgressPercentage) / 100m),
                    ReportValue.FromText(RangeText(
                        SiteTimelineAnalyzer.PlannedStart(s),
                        SiteTimelineAnalyzer.PlannedEnd(s))),
                    ReportValue.FromText(RangeText(s.ActualStartDate, s.ActualEndDate)),
                    deviation.HasValue
                        ? ReportValue.FromNumber(deviation.Value)
                        : ReportValue.Empty));
            }
            var a = SiteTimelineAnalyzer.Analyze(data, today);
            table.Rows.Add(ReportRow.Note(
                $"أيام التوقف الإجمالية المسجلة: {a.PauseDays} يومًا. " +
                $"التأخير الحالي: {a.DelayDays} يومًا. " +
                (a.ExpectedDelivery.HasValue
                    ? $"التسليم المتوقع تقديريًا: {SiteTimelineAnalyzer.Fmt(a.ExpectedDelivery.Value)} " +
                      "(المخطط + الأكبر من أيام التوقف أو التأخير الحالي، دون جمعهما حتى لا يُحسب التوقف مرتين)."
                    : "التسليم المتوقع غير محدد لعدم كفاية التواريخ المخططة.")));
            return table;
        }

        private static GroupSection Achieved(
            SiteReportData data, SiteReportOptions options, DateTime periodStart)
        {
            var group = NoExcel(new GroupSection
            {
                Title = "ما تم إنجازه",
                Subtitle = "مراحل منتهية بتواريخها، وأعمال الفترة ملخصة من اليوميات المعتمدة فقط"
            });
            var done = data.Stages.Where(s => s.Status == "مكتملة").ToList();
            var table = new TableSection
            {
                Title = "المراحل المنتهية",
                IncludeInExcel = false,
                EmptyText = "لا توجد مراحل منتهية بعد.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "المرحلة", ReportValueKind.Text, 34),
                    new("actualStart", "بدء فعلي", ReportValueKind.Date, 15, ReportAlignment.Center),
                    new("actualEnd", "انتهاء فعلي", ReportValueKind.Date, 15, ReportAlignment.Center),
                    new("plannedEnd", "انتهاء مخطط", ReportValueKind.Date, 15, ReportAlignment.Center)
                }
            };
            foreach (var s in done)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(s.StageName),
                    DateValue(s.ActualStartDate),
                    DateValue(s.ActualEndDate),
                    DateValue(SiteTimelineAnalyzer.PlannedEnd(s))));
            }
            group.Children.Add(table);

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
            group.Children.Add(new TextSection
            {
                Title = "أعمال الفترة (ملخص اليوميات المعتمدة)",
                IncludeInExcel = false,
                Paragraphs = works.Count > 0
                    ? works
                    : new List<string>
                    {
                        options.IncludeDailyLogs
                            ? "لا توجد أعمال مسجلة في يوميات معتمدة خلال فترة التقرير."
                            : "ملخص الأعمال غير مضمّن في هذا الإصدار بناءً على خيار التصدير."
                    }
            });
            return group;
        }

        // جذور كلمات تجعل جملة اليومية غير صالحة للنقل الحرفي للعميل:
        // مشاكل وعيوب وخلافات ومبالغ داخلية. الفلترة على الجملة لا
        // اليومية كلها، فتبقى الأعمال السليمة مذكورة كما هي.
        private static readonly string[] SensitiveWorkMarkers =
        {
            "مشكل", "عطل", "تسريب", "تسرب", "شرخ", "شروخ", "كسر", "مكسور",
            "رفض", "مرفوض", "عيب", "تقصير", "اهمال", "متغيب", "غياب العمال",
            "خلاف", "نزاع", "شكوي", "سرقه", "حادث", "اصابه", "انهيار",
            "سقوط", "مخالفه", "غرامه", "ايقاف", "توقف العمل", "متوقف",
            "تاخير", "تأخير", "تكلفه", "جنيه", "ج.م", "مستحقات", "رواتب",
            "اجور", "داخلي"
        };

        /// <summary>
        /// نص أعمال يومية معتمدة بصيغة آمنة للعميل: لا يُطبع حرفيًا
        /// إن حمل مشاكل — تُحذف الجمل الحساسة (مشكلة/عيب/مبلغ/هاتف)
        /// ويبقى السليم، وإن لم يبقَ شيء يُستبدل النص بتلخيص عام
        /// لا يكشف تفاصيل داخلية.
        /// </summary>
        internal static string ClientSafeWorkText(string? text, bool completed)
        {
            var fallback = completed
                ? "أعمال مسجلة في اليومية المعتمدة لهذا اليوم"
                : "أعمال جارية مسجلة في اليومية المعتمدة لهذا اليوم";
            if (string.IsNullOrWhiteSpace(text))
                return fallback;

            var kept = new List<string>();
            var dropped = false;
            foreach (var rawSentence in text.Split(
                         new[] { '.', '؟', '!', '؛', '\n', '\r' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                var sentence = rawSentence.Trim(' ', '،', ',', '-');
                if (sentence.Length == 0)
                    continue;
                var normalized = NormalizeForFilter(sentence);
                if (SensitiveWorkMarkers.Any(m => normalized.Contains(m)))
                {
                    dropped = true;
                    continue;
                }
                // رقم هاتف أو مبلغ طويل داخل الجملة: لا يخرج للعميل
                if (System.Text.RegularExpressions.Regex.IsMatch(
                        sentence, @"\d[\d\s\-]{8,}\d"))
                {
                    dropped = true;
                    continue;
                }
                kept.Add(sentence);
            }
            if (kept.Count == 0)
                return fallback;
            // نص سليم كليًا يبقى كما كُتب حرفيًا
            var result = dropped ? string.Join("؛ ", kept) : text.Trim();
            return result.Length > 400 ? result[..400].TrimEnd() + "…" : result;
        }

        private static string NormalizeForFilter(string text)
        {
            var builder = new System.Text.StringBuilder(text.Length);
            foreach (var ch in text)
            {
                builder.Append(ch switch
                {
                    'إ' or 'أ' or 'آ' => 'ا',
                    'ة' => 'ه',
                    'ى' => 'ي',
                    'ؤ' => 'و',
                    'ئ' => 'ي',
                    'ـ' => '\0',
                    >= 'ً' and <= 'ٟ' => '\0',
                    _ => ch
                });
            }
            return builder.ToString().Replace("\0", string.Empty);
        }

        private static GroupSection CurrentAndLookAhead(
            SiteReportData data, SiteTimelineAnalytics a, DateTime today)
        {
            var group = NoExcel(new GroupSection { Title = "الوضع الحالي والنظرة القادمة" });
            var current = new List<string>();
            if (a.CurrentStage != null)
            {
                current.Add($"المرحلة الجارية: {a.CurrentStage.StageName} " +
                            $"بنسبة {a.CurrentStage.ProgressPercentage:F0}%، " +
                            $"والمتبقي فيها {100m - a.CurrentStage.ProgressPercentage:F0}%.");
                var plannedEnd = SiteTimelineAnalyzer.PlannedEnd(a.CurrentStage);
                if (plannedEnd.HasValue)
                    current.Add($"انتهاؤها المخطط: {SiteTimelineAnalyzer.Fmt(plannedEnd.Value)}.");
            }
            else
            {
                current.Add("لا مرحلة جارية مسجلة حاليًا.");
            }
            if (a.IsPaused)
            {
                current.Add(a.PauseReasonVisible != null
                    ? $"العمل متوقف حاليًا — السبب: {a.PauseReasonVisible}"
                    : "العمل متوقف حاليًا، وسبب التوقف غير مُعلن في هذا التقرير.");
            }
            group.Children.Add(new TextSection
            {
                Title = "الوضع الحالي",
                IncludeInExcel = false,
                Paragraphs = current
            });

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
            group.Children.Add(table);
            return group;
        }

        private static GroupSection PausesAndObstacles(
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
            group.Children.Add(pauses);

            var obstacles = visibleNotes
                .Where(n => n.Category is SiteNoteCategories.Obstacle
                            or SiteNoteCategories.ContractorChange
                            or SiteNoteCategories.Legal
                            or SiteNoteCategories.ClientDecision
                            or SiteNoteCategories.Quality)
                .OrderBy(n => n.Status == "مغلقة" ? 1 : 0)
                .ThenBy(n => PriorityRank(n.Priority))
                .ThenBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();
            group.Children.Add(ObstaclesTable("أهم النقاط والمعوقات", obstacles));
            return group;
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

        private static TableSection ChangeOrders(List<SiteReportNote> notes)
            => ObstaclesTable("تغييرات وأوامر تغيير", notes);

        private static void AddAccounts(ReportDocument document, SiteReportData data)
        {
            if (data.Client != null)
            {
                document.Sections.Add(new SummarySection
                {
                    Title = "رصيد العميل",
                    SheetName = "الحسابات",
                    Metrics = new List<SummaryMetric>
                    {
                        new("رصيد العميل (بنفس تعريف كشف الحساب: وارد − مصروفات ومشتريات وأتعاب خامات دفعها العميل مباشرة)",
                            ReportValue.FromMoney(data.Client.Balance),
                            SummaryEmphasis.Total)
                    }
                });
            }

            if (data.ProjectCosts != null)
            {
                var costs = data.ProjectCosts;
                var metrics = new List<SummaryMetric>
                {
                    new("تكاليف المشروع", ReportValue.FromMoney(costs.ProjectCosts),
                        SummaryEmphasis.Expense),
                    new("منها دفعها العميل مباشرة",
                        ReportValue.FromMoney(costs.ClientDirectCosts))
                };
                if (costs.FeesLoadFailed)
                {
                    metrics.Add(new SummaryMetric("أتعاب إشراف مستحقة",
                        ReportValue.FromText("تعذّر تحميلها — راجع عقد الإشراف")));
                }
                else
                {
                    metrics.Add(new SummaryMetric("أتعاب إشراف مستحقة",
                        ReportValue.FromMoney(costs.AccruedFees)));
                    metrics.Add(new SummaryMetric(
                        "إجمالي تحمل العميل (تكاليف المشروع + الأتعاب المستحقة)",
                        ReportValue.FromMoney(costs.TotalClientBorne),
                        SummaryEmphasis.Total));
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "تكاليف المشروع وتحمل العميل",
                    SheetName = "الحسابات",
                    Metrics = metrics
                });

                if (costs.ByCategory.Count > 0)
                    document.Sections.Add(BreakdownTable(
                        "تكاليف المشروع بالفئة", costs.ByCategory));
                if (costs.ByStage.Count > 0)
                    document.Sections.Add(BreakdownTable(
                        "تكاليف المشروع بالمرحلة", costs.ByStage));
                if (costs.Warnings.Count > 0)
                {
                    document.Sections.Add(new TextSection
                    {
                        Title = "تنبيهات تكاليف المشروع",
                        SheetName = "الحسابات",
                        Paragraphs = costs.Warnings.Select(ClientSafeWarning).Distinct().ToList()
                    });
                }
            }

            if (data.Fees != null)
            {
                var fees = data.Fees;
                document.Sections.Add(new SummarySection
                {
                    Title = "أتعاب الإشراف",
                    SheetName = "الحسابات",
                    Metrics = new List<SummaryMetric>
                    {
                        Text("عقد الإشراف", fees.ContractNumber),
                        Text("نوع الأتعاب", fees.KindText),
                        new("إجمالي الأتعاب المستحقة",
                            ReportValue.FromMoney(fees.AccruedFees), SummaryEmphasis.Total),
                        new("المحصّل", ReportValue.FromMoney(fees.CollectedFees),
                            SummaryEmphasis.Income),
                        new("المتبقي", ReportValue.FromMoney(fees.RemainingFees),
                            SummaryEmphasis.Total)
                    }.Concat(fees.SharedContract
                        ? new[] { Text("تنبيه", "عقد الإشراف مشترك بين أكثر من مشروع؛ أرقام الأتعاب أعلاه إجمالي العقد كله لا هذا المشروع وحده.") }
                        : Array.Empty<SummaryMetric>()).ToList()
                });
                if (fees.StageRows.Count > 0)
                {
                    var table = new TableSection
                    {
                        Title = "الأتعاب المستحقة لكل مرحلة",
                        SheetName = "الحسابات",
                        EmptyText = "لا توجد أتعاب مستحقة لمراحل بعد.",
                        Columns = new List<ReportColumn>
                        {
                            new("stage", "المرحلة", ReportValueKind.Text, 38),
                            new("accrued", "أتعاب مستحقة", ReportValueKind.Money, 22,
                                ReportAlignment.Center, isSummable: true)
                        }
                    };
                    foreach (var row in fees.StageRows)
                    {
                        table.Rows.Add(ReportRow.Data(
                            ReportValue.FromText(row.StageName),
                            ReportValue.FromMoney(row.Accrued)));
                    }
                    table.Rows.Add(ReportRow.Total(
                        ReportValue.FromText("إجمالي الأتعاب المستحقة"),
                        ReportValue.Empty));
                    document.Sections.Add(table);
                }
                if (fees.ItemRows.Count > 0)
                {
                    var itemTable = new TableSection
                    {
                        Title = "الأتعاب مفصّلة ببنودها",
                        SheetName = "الحسابات",
                        EmptyText = "لا بنود أتعاب بعد.",
                        Columns = new List<ReportColumn>
                        {
                            new("item", "بند الأتعاب", ReportValueKind.Text, 30),
                            new("pct", "النسبة %", ReportValueKind.Number, 14,
                                ReportAlignment.Center),
                            new("accrued", "مستحق", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true),
                            new("collected", "محصّل", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true),
                            new("remaining", "متبقٍّ", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true)
                        }
                    };
                    foreach (var row in fees.ItemRows)
                    {
                        itemTable.Rows.Add(ReportRow.Data(
                            ReportValue.FromText(row.Name),
                            ReportValue.FromNumber(row.Percentage),
                            ReportValue.FromMoney(row.Accrued),
                            ReportValue.FromMoney(row.Collected),
                            ReportValue.FromMoney(row.Remaining)));
                    }
                    itemTable.Rows.Add(ReportRow.Total(
                        ReportValue.FromText("إجمالي الأتعاب المستحقة"),
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.Empty, ReportValue.Empty));
                    document.Sections.Add(itemTable);
                }
                if (fees.HasRecoverable)
                {
                    document.Sections.Add(new SummarySection
                    {
                        Title = "مبالغ مدفوعة نيابةً عن العميل",
                        SheetName = "الحسابات",
                        Metrics = new List<SummaryMetric>
                        {
                            new("مدفوع نيابةً عن العميل",
                                ReportValue.FromMoney(fees.RecoverablePaid)),
                            new("المسترد", ReportValue.FromMoney(fees.RecoverableCollected),
                                SummaryEmphasis.Income),
                            new("المتبقي", ReportValue.FromMoney(fees.RecoverableRemaining),
                                SummaryEmphasis.Total)
                        }
                    });
                }
            }
            else if (data.FeesLoadFailed)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "أتعاب الإشراف",
                    SheetName = "الحسابات",
                    Paragraphs = new List<string>
                    {
                        "تعذّر تحميل بيانات أتعاب الإشراف لهذا التقرير — راجع عقد الإشراف وحاول مجددًا."
                    }
                });
            }
        }

        /// <summary>صياغة تنبيهات التكاليف بلغة عميل بلا تعليمات داخلية.</summary>
        private static string ClientSafeWarning(string warning)
        {
            if (warning.Contains("غير معتمدة"))
                return "توجد فاتورة خامات لم تُعتمد بعد، ولم تُحسب في تكاليف المشروع حتى اعتمادها.";
            if (warning.Contains("عميل آخر") || warning.Contains("عميل مختلف"))
                return "توجد فاتورة مرتبطة بالعقد لعميل آخر، ولم تُحسب في هذا المشروع.";
            if (warning.Contains("مشترك"))
                return "توجد فاتورة مرتبطة بعقد مشترك دون تحديد مشروعها، ولم تُحسب هنا حتى تحديدها.";
            if (warning.Contains("مصروف موقع") || warning.Contains("ازدواج"))
                return "رُصد احتمال ازدواج بين فاتورة ومصروف موقع بالمبلغ والتاريخ نفسهما، فحُسب مرة واحدة فقط.";
            return "توجد ملحوظة على تكاليف المشروع قيد المراجعة لدى المكتب.";
        }

        private static TableSection BreakdownTable(
            string title, List<(string Label, decimal Amount)> rows)
        {
            var table = new TableSection
            {
                Title = title,
                SheetName = "الحسابات",
                EmptyText = "لا توجد تكاليف مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("label", "البند", ReportValueKind.Text, 40),
                    new("amount", "المبلغ", ReportValueKind.Money, 22,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var row in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(row.Label),
                    ReportValue.FromMoney(row.Amount)));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.FromText("الإجمالي"), ReportValue.Empty));
            return table;
        }

        /// <summary>
        /// صور مختارة بحذر رؤية: صريح الإظهار دائمًا، أو تلقائي
        /// لمراحل منتهية/جارية فقط — صورة مرحلة متوقفة قد تُظهر
        /// سبب التوقف فلا تدخل إلا باختيار صريح، ووصف الصورة
        /// التلقائية لا يُطبع (قد يحمل ملاحظة داخلية).
        /// </summary>
        public static List<SiteReportPhoto> SelectPhotos(SiteReportData data)
        {
            var selected = data.Photos.Where(p =>
                p.ShowInClientReport == true
                || (p.ShowInClientReport == null
                    && p.StageStatus is "مكتملة" or "قيد التنفيذ"))
                .OrderBy(p => p.UploadedAt)
                .ToList();
            if (selected.Count <= MaxPhotos)
                return selected;
            // قبل/بعد: أقدم وأحدث صورة لكل مرحلة أولًا، ثم الأحدث عمومًا.
            var picked = new List<SiteReportPhoto>();
            foreach (var group in selected.GroupBy(p => p.StageName ?? string.Empty))
            {
                picked.Add(group.First());
                if (group.Count() > 1)
                    picked.Add(group.Last());
            }
            foreach (var photo in selected.OrderByDescending(p => p.UploadedAt))
            {
                if (picked.Count >= MaxPhotos) break;
                if (!picked.Contains(photo))
                    picked.Add(photo);
            }
            return picked.Take(MaxPhotos).OrderBy(p => p.UploadedAt).ToList();
        }

        private static GroupSection Photos(SiteReportData data)
        {
            var selected = SelectPhotos(data);
            var group = NoExcel(new GroupSection
            {
                Title = "صور مراحل المشروع",
                Subtitle = $"صور مختارة: {selected.Count} من {data.Photos.Count} صورة مرفقة" +
                           (selected.Count < data.Photos.Count
                               ? " (الأرشيف الكامل في ملف المشروع بالمكتب)"
                               : string.Empty)
            });
            if (selected.Count == 0)
            {
                group.Children.Add(new TextSection
                {
                    Title = "الصور",
                    IncludeInExcel = false,
                    Paragraphs = new List<string>
                    {
                        "لا توجد صور مختارة لتقرير العميل بعد — علّم الصور المطلوبة " +
                        "«تظهر في تقرير العميل» أو اربطها بمرحلة منتهية أو جارية."
                    }
                });
                return group;
            }

            foreach (var stageGroup in selected.GroupBy(p => p.StageName ?? "صور عامة"))
            {
                var stageSection = new GroupSection
                {
                    Title = $"صور مرحلة: {stageGroup.Key}",
                    IncludeInExcel = false
                };
                var photos = stageGroup.OrderBy(p => p.UploadedAt).ToList();
                for (var i = 0; i < photos.Count; i++)
                {
                    var photo = photos[i];
                    var label = photos.Count > 1 && i == 0 ? "قبل — "
                        : photos.Count > 1 && i == photos.Count - 1 ? "بعد — "
                        : string.Empty;
                    // الوصف نص حر قد يحمل ملاحظة داخلية: لا يظهر إلا
                    // لصورة اختيرت صراحة لتقرير العميل، لا للتلقائية.
                    var caption = $"{label}{stageGroup.Key} — " +
                                  $"{SiteTimelineAnalyzer.Fmt(photo.UploadedAt)}" +
                                  (photo.ShowInClientReport == true
                                   && !string.IsNullOrWhiteSpace(photo.Description)
                                      ? $" — {photo.Description.Trim()}" : string.Empty);
                    stageSection.Children.Add(new ImageSection
                    {
                        Title = caption,
                        IncludeInExcel = false,
                        PngBytes = photo.ImageBytes is { Length: > 0 }
                            ? photo.ImageBytes : null,
                        Caption = caption,
                        EmptyText = "صورة مختارة غير متوفرة على هذا الجهاز (ملفها غير موجود).",
                        DataTableNote = "صورة مرحلة — تظهر مضمّنة في PDF وHTML وWord فقط."
                    });
                }
                group.Children.Add(stageSection);
            }
            return group;
        }

        private static GroupSection DecisionsRisksQuality(
            List<SiteReportNote> visibleNotes, SiteReportData data,
            List<SiteReportNote> decisions)
        {
            var group = NoExcel(new GroupSection
            {
                Title = "قرارات ومخاطر وجودة"
            });
            group.Children.Add(ObstaclesTable(
                "قرارات ومطلوب من العميل", decisions));

            var risks = visibleNotes
                .Where(n => n.Status != "مغلقة"
                            && (n.Priority == "عالية" || n.Priority == "عاجلة")
                            && n.Category != SiteNoteCategories.ClientDecision)
                .OrderBy(n => PriorityRank(n.Priority))
                .ThenBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();
            group.Children.Add(ObstaclesTable("مخاطر قادمة", risks));

            var quality = visibleNotes
                .Where(n => n.Category == SiteNoteCategories.Quality)
                .ToList();
            var approvedLogs = data.DailyLogs.Count(l => l.LogStatus == "معتمدة");
            var completedStages = data.Stages.Count(s => s.Status == "مكتملة");
            var paragraphs = new List<string>
            {
                $"مراحل منتهية ومستلمة: {completedStages} من {data.Stages.Count} مرحلة مسجلة.",
                $"يوميات معتمدة في ملف المشروع: {approvedLogs} يومية."
            };
            if (quality.Count == 0)
            {
                paragraphs.Add("لا توجد ملاحظات جودة أو سلامة مصنفة ظاهرة للعميل مفتوحة حاليًا.");
            }
            else
            {
                foreach (var note in quality)
                {
                    paragraphs.Add($"{note.Title} — الحالة: {note.Status}" +
                        (note.Status == "مغلقة" && note.ClosedAt.HasValue
                            ? $" (أُغلقت في {SiteTimelineAnalyzer.Fmt(note.ClosedAt.Value)})"
                            : string.Empty));
                }
            }
            group.Children.Add(new TextSection
            {
                Title = "السلامة والجودة والاعتمادات",
                IncludeInExcel = false,
                Paragraphs = paragraphs
            });
            return group;
        }

        private static SummarySection Comparison(
            SiteReportData data, SiteTimelineAnalytics a, DateTime issuedAt,
            bool includeFinancial)
        {
            var metrics = new List<SummaryMetric>();
            if (!data.LastClientReportIssuedAt.HasValue)
            {
                metrics.Add(Text("المقارنة بالتقرير السابق",
                    "هذا أول تقرير متابعة مُصدَّر من البرنامج لهذا المشروع، فلا مقارنة سابقة."));
            }
            else
            {
                var since = data.LastClientReportIssuedAt.Value;
                metrics.Add(new SummaryMetric("تاريخ التقرير السابق",
                    ReportValue.FromDate(since.Date)));
                var completedSince = data.Stages.Count(s =>
                    s.Status == "مكتملة" && s.ActualEndDate.HasValue
                    && s.ActualEndDate.Value > since);
                metrics.Add(new SummaryMetric("مراحل اكتملت منذ التقرير السابق",
                    ReportValue.FromNumber(completedSince)));
                metrics.Add(new SummaryMetric("نسبة الإنجاز الفعلية الآن",
                    ReportValue.FromPercent(a.ActualProgress / 100m),
                    SummaryEmphasis.Total));
                if (includeFinancial && data.ProjectCosts?.CostsSinceLastReport is { } costsSince)
                {
                    metrics.Add(new SummaryMetric("تكاليف المشروع منذ التقرير السابق",
                        ReportValue.FromMoney(costsSince), SummaryEmphasis.Expense));
                }
                if (includeFinancial && data.ProjectCosts?.FeesAccruedSinceLastReport is { } feesSince)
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

        private static TextSection Closing(SiteReportData data, DateTime issuedAt)
        {
            var engineer = data.ResponsibleEngineerName ?? data.Contract?.EngineerName;
            return NoExcel(new TextSection
            {
                Title = "ملاحظات ختامية وتوقيع",
                Paragraphs = new List<string>
                {
                    "هذا التقرير ملخص متابعة حتى تاريخ إصداره، والأرقام المالية فيه " +
                    "بنفس تعريفات كشف حساب العميل، وموعد التسليم المتوقع تقديري " +
                    "قابل للتحديث بحسب سير العمل والقرارات المطلوبة.",
                    string.IsNullOrWhiteSpace(engineer)
                        ? "المهندس المسؤول: ........................    التوقيع: ........................"
                        : $"المهندس المسؤول: {engineer}    التوقيع: ........................",
                    "ختم المكتب: ........................"
                }
            });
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

        private static SummaryMetric DateOrText(string label, DateTime? value)
            => value.HasValue
                ? new SummaryMetric(label, ReportValue.FromDate(value.Value.Date))
                : Text(label, null);

        private static string RangeText(DateTime? from, DateTime? to)
        {
            if (!from.HasValue && !to.HasValue) return "غير محدد";
            var fromText = from.HasValue ? SiteTimelineAnalyzer.Fmt(from.Value) : "—";
            var toText = to.HasValue ? SiteTimelineAnalyzer.Fmt(to.Value) : "جارٍ";
            return $"{fromText} – {toText}";
        }

        private static ReportValue DateValue(DateTime? value)
            => value.HasValue ? ReportValue.FromDate(value.Value.Date) : ReportValue.Empty;
    }

    /// <summary>
    /// شريط زمني PNG مولّد برمجيًا بلا مكتبة صور: صف لكل مرحلة،
    /// مخطط رمادي وفعلي ملون وخط تاريخ التقرير. بلا نص داخل الصورة
    /// (التعليق والجدول يشرحانها) حتى لا تنكسر العربية.
    /// </summary>
    public static class TimelinePng
    {
        public static byte[]? Render(SiteReportData data, DateTime today)
        {
            var stages = data.Stages.Where(s =>
                SiteTimelineAnalyzer.PlannedStart(s).HasValue
                || s.ActualStartDate.HasValue).ToList();
            if (stages.Count == 0)
                return null;

            var min = stages.SelectMany(s => new[]
                {
                    SiteTimelineAnalyzer.PlannedStart(s),
                    s.ActualStartDate
                })
                .Where(d => d.HasValue).Select(d => d!.Value.Date).Min();
            var max = stages.SelectMany(s => new[]
                {
                    SiteTimelineAnalyzer.PlannedEnd(s),
                    s.ActualEndDate,
                    (DateTime?)today.Date
                })
                .Where(d => d.HasValue).Select(d => d!.Value.Date).Max();
            if (max <= min) max = min.AddDays(30);

            const int width = 1200;
            const int rowHeight = 34;
            const int top = 24;
            const int left = 30;
            const int right = 30;
            var height = top * 2 + stages.Count * rowHeight;
            var pixels = new byte[width * height * 3];
            Fill(pixels, width, 0, 0, width, height, 255, 255, 255);

            int X(DateTime date) => left + (int)((width - left - right)
                * (double)(date.Date - min).Days / Math.Max(1, (max - min).Days));

            for (var i = 0; i < stages.Count; i++)
            {
                var stage = stages[i];
                var y = top + i * rowHeight;
                // خط فاصل خفيف
                Fill(pixels, width, left, y + rowHeight - 2, width - right, y + rowHeight - 1,
                    230, 235, 240);
                var plannedStart = SiteTimelineAnalyzer.PlannedStart(stage);
                var plannedEnd = SiteTimelineAnalyzer.PlannedEnd(stage);
                if (plannedStart.HasValue && plannedEnd.HasValue)
                {
                    Fill(pixels, width, X(plannedStart.Value), y + 4,
                        Math.Max(X(plannedStart.Value) + 3, X(plannedEnd.Value)), y + 13,
                        189, 195, 199);
                }
                if (stage.ActualStartDate.HasValue)
                {
                    var actualEnd = stage.ActualEndDate ?? today;
                    var (r, g, b) = stage.Status switch
                    {
                        "مكتملة" => ((byte)39, (byte)174, (byte)96),
                        "متوقفة" => ((byte)231, (byte)76, (byte)60),
                        _ => ((byte)52, (byte)152, (byte)219)
                    };
                    Fill(pixels, width, X(stage.ActualStartDate.Value), y + 16,
                        Math.Max(X(stage.ActualStartDate.Value) + 3, X(actualEnd)), y + 26,
                        r, g, b);
                }
            }
            // خط تاريخ التقرير
            var todayX = X(today);
            Fill(pixels, width, todayX, 8, todayX + 2, height - 8, 44, 62, 80);

            return EncodePng(width, height, pixels);
        }

        private static void Fill(byte[] pixels, int width,
            int x1, int y1, int x2, int y2, byte r, byte g, byte b)
        {
            x1 = Math.Max(0, x1); y1 = Math.Max(0, y1);
            x2 = Math.Min(width, x2);
            var height = pixels.Length / (width * 3);
            y2 = Math.Min(height, y2);
            for (var y = y1; y < y2; y++)
            for (var x = x1; x < x2; x++)
            {
                var offset = (y * width + x) * 3;
                pixels[offset] = r;
                pixels[offset + 1] = g;
                pixels[offset + 2] = b;
            }
        }

        private static byte[] EncodePng(int width, int height, byte[] rgb)
        {
            using var output = new MemoryStream();
            output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var ihdr = new byte[13];
            WriteBigEndian(ihdr, 0, width);
            WriteBigEndian(ihdr, 4, height);
            ihdr[8] = 8;  // bit depth
            ihdr[9] = 2;  // truecolor
            WriteChunk(output, "IHDR", ihdr);

            using var raw = new MemoryStream();
            for (var y = 0; y < height; y++)
            {
                raw.WriteByte(0);
                raw.Write(rgb, y * width * 3, width * 3);
            }
            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                var bytes = raw.ToArray();
                zlib.Write(bytes, 0, bytes.Length);
            }
            WriteChunk(output, "IDAT", compressed.ToArray());
            WriteChunk(output, "IEND", Array.Empty<byte>());
            return output.ToArray();
        }

        private static void WriteChunk(Stream output, string type, byte[] data)
        {
            var length = new byte[4];
            WriteBigEndian(length, 0, data.Length);
            output.Write(length);
            var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            output.Write(typeBytes);
            output.Write(data);
            var crcData = typeBytes.Concat(data).ToArray();
            var crc = new byte[4];
            WriteBigEndian(crc, 0, (int)Crc32(crcData));
            output.Write(crc);
        }

        private static void WriteBigEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static uint Crc32(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++)
                    crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
            return crc ^ 0xFFFFFFFFu;
        }
    }
}
