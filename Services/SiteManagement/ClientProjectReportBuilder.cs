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

        /// <summary>
        /// توجد خطة زمنية مسجلة فعلًا (تواريخ مخططة لمرحلة أو
        /// للمشروع). غيابها يعني: لا نسبة مخططة مشتقة من الفعلي،
        /// ولا «وفق الخطة»، ولا تسليم متوقع مخترع.
        /// </summary>
        public bool HasPlannedSchedule { get; set; }

        /// <summary>ذات معنى فقط عند <see cref="HasPlannedSchedule"/>.</summary>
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
            // الخطة تواريخ مسجلة لا استنتاج من الإنجاز: مرحلة مكتملة
            // بلا تواريخ مخططة لا تصنع نسبة مخططة تساوي الفعلية.
            var plannedStages = stages.Where(s =>
                PlannedStart(s).HasValue && PlannedEnd(s).HasValue).ToList();
            result.HasPlannedSchedule = plannedStages.Count > 0
                || (data.PlannedStartDate.HasValue && data.PlannedEndDate.HasValue);
            if (plannedStages.Count > 0)
            {
                // النسبة المخططة على المراحل المخططة وحدها بأوزانها،
                // حتى لا تُخفَّض بمراحل لا خطة لها ولا تُرفع بها.
                result.PlannedProgress = Weighted(plannedStages,
                    s => PlannedFraction(s, today) * 100m);
            }
            else if (result.HasPlannedSchedule)
            {
                result.PlannedProgress = ProjectPlannedFraction(data, today) * 100m;
            }
            if (stages.Count == 0)
                result.ActualProgress = Clamp(data.ProgressPercentage);

            result.CurrentStage = stages.FirstOrDefault(s => s.Status == "قيد التنفيذ")
                                  ?? stages.FirstOrDefault(s => s.Status == "متوقفة");
            result.NextStage = stages.FirstOrDefault(s => s.Status == "لم تبدأ");
            // مرحلة جارية وأخرى متوقفة = العمل جارٍ كالقائمة،
            // لا «متوقف»؛ التوقف الكلي بلا مرحلة جارية.
            result.IsPaused = !stages.Any(s => s.Status == "قيد التنفيذ")
                              && (stages.Any(s => s.Status == "متوقفة")
                                  || data.Status == "متوقفة");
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
            // بلا تسليم مخطط مسجل لا تسليم متوقع: مدد مراحل بلا
            // تواريخ بدء لا تصنع موعدًا يُقدَّم للعميل كتقدير.
            result.ExpectedDelivery = result.PlannedDelivery?.Date
                .AddDays(Math.Max(result.PauseDays, delay));

            // اكتمال المراحل المسجلة لا يلغي توقف المشروع الصريح:
            // مشروع متوقف ومراحله مكتملة كلها يُعرض «متوقف» في
            // الحالة والمؤشر والجملة، لا «مكتمل».
            var allStagesCompleted = stages.Count > 0
                                     && stages.All(s => s.Status == "مكتملة");
            var completed = !result.IsPaused && allStagesCompleted;
            var lag = result.PlannedProgress - result.ActualProgress;
            // إنجاز قائم أو مرحلة مكتملة يعني المشروع بدأ فعلًا،
            // فلا يعود لحالة مخزنة «لم تبدأ» تناقض القائمة/التفاصيل.
            var started = result.ActualProgress > 0m
                          || stages.Any(s => s.Status == "مكتملة"
                                             || s.ProgressPercentage > 0m
                                             || s.ActualStartDate.HasValue);
            result.StatusText = completed ? "مكتمل"
                : result.IsPaused ? "متوقف"
                : stages.Any(s => s.Status == "قيد التنفيذ") || started ? "جارٍ"
                : string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;

            var openUrgent = data.Notes.Any(n => n.IsClientVisible
                && n.Status != "مغلقة"
                && (n.Priority == "عالية" || n.Priority == "عاجلة")
                && n.Category != SiteNoteCategories.General);
            result.StatusIndicator = completed ? "● مكتمل"
                : result.IsPaused ? "● متوقف"
                : !result.HasPlannedSchedule
                    ? openUrgent
                        ? "● يحتاج انتباه"
                        : "● لا توجد خطة زمنية مسجلة"
                : delay > 7 || lag > 10m ? "● متأخر"
                : delay > 0 || lag > 3m || openUrgent
                    ? "● يحتاج انتباه"
                    : "● وفق الخطة";

            result.ScheduleSentence = completed
                ? result.HasPlannedSchedule
                    ? "المشروع مكتمل المراحل المسجلة."
                    : "المشروع مكتمل المراحل المسجلة، ولا توجد خطة زمنية مسجلة للمقارنة بها."
                : result.IsPaused
                    // التوقف يفسر الجدول بنفسه: لا فروع تأخير
                    // فوقه توحي بأن العمل جارٍ ومتأخر.
                    ? (allStagesCompleted
                          ? "مراحل المشروع المسجلة مكتملة، لكن حالة " +
                            "المشروع متوقفة حاليًا"
                          : "العمل متوقف حاليًا") +
                      (result.PauseDays > 0
                          ? $"، والتوقفات المسجلة {result.PauseDays} يومًا."
                          : ".")
                : !result.HasPlannedSchedule
                    ? "لا توجد خطة زمنية مسجلة، فلا تُحسب نسبة إنجاز مخططة " +
                      "ولا يُقارن الإنجاز الفعلي بمخطط."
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
                return 0m;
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
            string caption =
                "مفتاح الألوان: الرمادي هو المخطط، والملون هو الفعلي " +
                "(أخضر مكتملة، أزرق جارية، أحمر متوقفة)، والخط " +
                "العمودي الداكن تاريخ التقرير، والمحور العلوي " +
                "تواريخ بصيغة سنة-شهر. صفوف الرسم مرقمة بترتيب " +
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
                ? data.Notes.Where(n => n.IsClientVisible).ToList()
                : new List<SiteReportNote>();
            var decisions = visibleNotes
                .Where(n => n.Category == SiteNoteCategories.ClientDecision
                            && n.Status != "مغلقة")
                .OrderBy(n => n.DueDate ?? DateTime.MaxValue)
                .ToList();

            document.Header.Title = "تقرير متابعة مشروع";
            document.Header.ReportType = "تقرير_متابعة_مشروع";
            // الفترة مرة واحدة في ترويسة المخرَج، ورقم التقرير مرة
            // واحدة في الغلاف: لا تكرارهما في أسطر الترويسة ولا
            // أسطر خيارات تضمين داخلية تصل للعميل.
            document.Header.PeriodText =
                $"{SiteTimelineAnalyzer.Fmt(periodStart)} إلى {SiteTimelineAnalyzer.Fmt(periodEnd)}";
            document.Header.AppliedFilters = new List<string>();

            document.Sections.Add(Cover(data, issuedAt));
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
            // قسم فارغ أو كله «غير محدد» لا يدخل المستند أصلًا،
            // فلا يصنع صفحة أو فراغًا في أي صيغة.
            AddIfPresent(document, ProjectData(data));
            AddIfPresent(document, TimelineTable(data, today, analytics));
            var timelinePng = analytics.HasPlannedSchedule
                ? TimelinePng.Render(data, today) : null;
            if (timelinePng != null)
            {
                document.Sections.Add(new ImageSection
                {
                    Title = "الشريط الزمني: مخطط مقابل فعلي",
                    IncludeInExcel = false,
                    KeepWithNext = true,
                    PngBytes = timelinePng,
                    Caption = TimelineCaption(data, today),
                    EmptyText = "لا توجد تواريخ مخططة كافية لرسم الشريط الزمني.",
                    DataTableNote = "الشريط الزمني يظهر صورة في PDF وHTML وWord؛ بياناته جدول «الجدول الزمني للمراحل»."
                });
            }
            AddIfPresent(document, Achieved(data, options, periodStart));
            AddIfPresent(document, CurrentAndLookAhead(data, analytics, today));
            AddIfPresent(document, PausesAndObstacles(data, visibleNotes, today));

            var changeOrders = visibleNotes.Where(n =>
                (n.Title?.Contains("أمر تغيير") ?? false)
                || (n.Details?.Contains("أمر تغيير") ?? false)).ToList();
            if (changeOrders.Count > 0)
                document.Sections.Add(ChangeOrders(changeOrders));

            // خيار عدم التضمين يعني غياب القسم، لا قسمًا يشرح غيابه.
            if (options.IncludeFinancial)
                AddAccounts(document, data);

            if (options.IncludeAttachments)
                AddIfPresent(document, Photos(data));

            AddIfPresent(document, DecisionsRisksQuality(visibleNotes, data, decisions));
            AddIfPresent(document,
                Comparison(data, analytics, issuedAt, options.IncludeFinancial));
            document.Sections.Add(Closing(data, analytics, options.IncludeFinancial));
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

        // ----- الأقسام -----

        private static SummarySection Cover(SiteReportData data, DateTime issuedAt)
        {
            // معنى الحقول كما في شاشة إدخال العميل (ClientPieceLogic):
            // خانة «رقم الحي» DistrictNumber وخانة «رقم المجاور»
            // NeighborhoodNumber — لا يُقلب أيٌّ منهما هنا.
            // الفترة وتاريخ الإصدار في ترويسة المخرَج مرة واحدة،
            // فلا يُكرَّران في الغلاف، والفارغ يُحذف لا «غير محدد».
            var metrics = new List<SummaryMetric>();
            AddText(metrics, "المشروع", data.ProjectName);
            AddText(metrics, "العميل", data.Client?.OwnerName);
            AddText(metrics, "رقم القطعة",
                data.Client?.PieceNumber ?? data.PieceNumber);
            AddText(metrics, "الحي", data.Client?.DistrictNumber);
            AddText(metrics, "المجاورة", data.Client?.NeighborhoodNumber);
            AddText(metrics, "رقم التقرير", ReportNumber(data, issuedAt));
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
                new("الإنجاز الفعلي",
                    ReportValue.FromPercent(a.ActualProgress / 100m), SummaryEmphasis.Total)
            };
            if (a.HasPlannedSchedule)
            {
                metrics.Add(new SummaryMetric("الإنجاز المخطط حتى اليوم",
                    ReportValue.FromPercent(a.PlannedProgress / 100m)));
            }
            else
            {
                // لا نسبة مخططة مخترعة من الفعلي عند غياب التواريخ.
                metrics.Add(Text("الخطة الزمنية", "لا توجد خطة زمنية مسجلة"));
            }
            metrics.Add(Text("أين نحن من الجدول الزمني", a.ScheduleSentence));
            if (a.CurrentStage != null)
            {
                metrics.Add(Text("المرحلة الحالية",
                    $"{a.CurrentStage.StageName} — {PercentText(a.CurrentStage.ProgressPercentage)}"));
            }
            if (a.PlannedDelivery.HasValue)
            {
                metrics.Add(new SummaryMetric("التسليم المخطط",
                    ReportValue.FromDate(a.PlannedDelivery.Value.Date)));
            }
            if (a.ExpectedDelivery.HasValue)
            {
                metrics.Add(Text("التسليم المتوقع (تقديري)",
                    $"{SiteTimelineAnalyzer.Fmt(a.ExpectedDelivery.Value)} — تقدير مبني على المخطط والتوقفات والتأخير الحالي"));
            }
            if (decisions.Count > 0)
            {
                metrics.Add(Text("أهم قرار مطلوب من العميل",
                    decisions[0].Title + (decisions[0].DueDate.HasValue
                        ? $" — قبل {SiteTimelineAnalyzer.Fmt(decisions[0].DueDate.Value)}"
                        : string.Empty)));
            }
            metrics.Add(Text("موعد التقرير التالي", NextReportText(data, issuedAt)));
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

        private static SummarySection? ProjectData(SiteReportData data)
        {
            // القيم الحقيقية فقط: حقل فارغ يُحذف سطره، وقسم كله
            // فارغ يُحذف كله بدل صفوف «غير محدد» تصنع فراغًا.
            var metrics = new List<SummaryMetric>();
            AddText(metrics, "نوع المشروع", data.ProjectTypeName);
            AddText(metrics, "طبيعة العمل", data.WorkNature);
            AddText(metrics, "عنوان الموقع", data.SiteAddress);
            AddText(metrics, "المدينة", data.City ?? data.Client?.PieceCity);
            AddText(metrics, "النموذج", data.Client?.Model);
            AddText(metrics, "الأدوار", data.Client?.FloorsText);
            if (data.Client?.LandArea is { } area && area > 0)
            {
                metrics.Add(new SummaryMetric("مساحة الأرض (م²)",
                    ReportValue.FromQuantity(area)));
            }
            AddText(metrics, "عقد الإشراف",
                data.Contract?.ContractNumber ?? data.Fees?.ContractNumber);
            AddText(metrics, "نوع الأتعاب", data.Fees?.KindText);
            AddText(metrics, "المهندس المسؤول",
                data.ResponsibleEngineerName ?? data.Contract?.EngineerName);
            AddText(metrics, "المقاول الحالي",
                data.ContractorName ?? data.ContractorContact?.Name
                ?? data.Stages.LastOrDefault(
                    s => !string.IsNullOrWhiteSpace(s.Contractor))?.Contractor);
            AddText(metrics, "حالة الترخيص", data.LicenseStatusText);
            return metrics.Count == 0 ? null
                : NoExcel(new SummarySection
                    { Title = "بيانات المشروع", Metrics = metrics });
        }

        private static TableSection? TimelineTable(
            SiteReportData data, DateTime today, SiteTimelineAnalytics a)
        {
            if (data.Stages.Count == 0)
                return null;
            // ستة أعمدة حتى يبقى التقرير طوليًا؛ المخطط والفعلي مديان
            // منفصلان لا مخلوطان في عمود واحد كما كان. عمود الإنجاز
            // أوسع حتى لا تلتف النسبة وعلامتها على سطرين.
            var table = new TableSection
            {
                Title = "الجدول الزمني للمراحل",
                SheetName = "المراحل",
                EmptyText = "لا توجد مراحل مسجلة لهذا المشروع.",
                Columns = new List<ReportColumn>
                {
                    new("stage", "المرحلة", ReportValueKind.Text, 30),
                    new("status", "الحالة", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("progress", "الإنجاز", ReportValueKind.Percent, 16, ReportAlignment.Center),
                    new("planned", "المخطط (من – إلى)", ReportValueKind.Text, 27, ReportAlignment.Center),
                    new("actual", "الفعلي (من – إلى)", ReportValueKind.Text, 27, ReportAlignment.Center),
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
                        SiteTimelineAnalyzer.PlannedEnd(s),
                        emptyText: "لا خطة مسجلة")),
                    ReportValue.FromText(RangeText(
                        s.ActualStartDate, s.ActualEndDate, emptyText: "—")),
                    deviation.HasValue
                        ? ReportValue.FromNumber(deviation.Value)
                        : ReportValue.Empty));
            }
            table.Rows.Add(ReportRow.Note(a.HasPlannedSchedule
                ? $"أيام التوقف الإجمالية المسجلة: {a.PauseDays} يومًا. " +
                  $"التأخير الحالي: {a.DelayDays} يومًا. " +
                  (a.ExpectedDelivery.HasValue
                      ? $"التسليم المتوقع تقديريًا: {SiteTimelineAnalyzer.Fmt(a.ExpectedDelivery.Value)} " +
                        "(المخطط + الأكبر من أيام التوقف أو التأخير الحالي، دون جمعهما حتى لا يُحسب التوقف مرتين)."
                      : "لا تسليم متوقع محسوب لعدم اكتمال التواريخ المخططة.")
                : "لا توجد خطة زمنية مسجلة، فلا انحراف ولا تسليم متوقع محسوب." +
                  (a.PauseDays > 0
                      ? $" أيام التوقف الإجمالية المسجلة: {a.PauseDays} يومًا."
                      : string.Empty)));
            return table;
        }

        private static GroupSection? Achieved(
            SiteReportData data, SiteReportOptions options, DateTime periodStart)
        {
            var group = NoExcel(new GroupSection { Title = "ما تم إنجازه" });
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
            if (done.Count > 0)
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

        private static GroupSection? CurrentAndLookAhead(
            SiteReportData data, SiteTimelineAnalytics a, DateTime today)
        {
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

        private static TableSection ChangeOrders(List<SiteReportNote> notes)
            => ObstaclesTable("تغييرات وأوامر تغيير", notes);

        // القسم المالي عرضٌ فقط بلا أي تغيير محاسبي: الصفر الذي
        // يعني «لا شيء مسجل بعد» يُشرح بجملة أو يُحذف سطره، ولا
        // تُعرض أصفار متتالية تبدو متناقضة مع إنجاز قائم.
        /// <summary>
        /// هل سيعرض قسم «رصيد العميل» صافيًا محسوبًا فعلًا؟
        /// أسطر منع الازدواج في قسمي الأتعاب والنيابة تستند
        /// إليه فلا تدّعي صافيًا غير معروض.
        /// </summary>
        internal static bool NetIsComputed(SiteReportData data)
            => data.Client != null
               && data.ProjectCosts is { FeesLoadFailed: false } costs
               && (costs.ProjectCosts != 0m || costs.AccruedFees != 0m
                   || costs.PassThroughPaidByOffice != 0m
                   || costs.ClientDirectCosts != 0m
                   || costs.ClientDirectPayableCosts != 0m
                   || costs.CostsOnClientAccount != 0m);

        /// <summary>
        /// وسم مكونات «إجمالي تحمل العميل» بنطاقه الفعلي: تكاليف
        /// هذا المشروع + نيابة هذا المشروع وحده + الأتعاب
        /// المستحقة، بالمكونات الحاضرة فقط حتى يطابق الوسم الرقم.
        /// </summary>
        internal static string TotalClientBorneLabel(
            SiteReportProjectCosts costs)
        {
            var parts = new List<string>();
            if (costs.ProjectCosts != 0m)
                parts.Add("تكاليف المشروع");
            if (costs.PassThroughPaidByOffice != 0m)
                parts.Add("ما دفعه المكتب نيابةً عنه في هذا المشروع");
            if (costs.AccruedFees != 0m)
                parts.Add("الأتعاب المستحقة");
            if (parts.Count == 0)
                parts.Add("تكاليف المشروع المسجلة");
            return "إجمالي تحمل العميل (" + string.Join(" + ", parts) + ")";
        }

        /// <summary>
        /// سطر منع الازدواج تحت «المتبقي» في قسم الأتعاب: المتبقي
        /// داخل تسوية الصافي أصلًا فلا يُضاف إليه. بلا صافي
        /// محسوب (تقرير مشروع داخلي) يُعرَّف المتبقي فقط ولا
        /// يُدّعى صافي غير معروض.
        /// </summary>
        internal static SummaryMetric RemainingFeesNote(bool netComputed)
            => Text(
                netComputed ? "المتبقي والصافي" : "تعريف المتبقي",
                netComputed
                    ? "المتبقي أعلاه داخل تسوية «الصافي» في قسم " +
                      "«رصيد العميل» أصلًا: الأتعاب المستحقة مخصومة " +
                      "في الصافي والمحصّل ضمن مقبوضات حساب العميل، " +
                      "فلا يُضاف المتبقي إلى الصافي ولا يُخصم منه " +
                      "مرة أخرى."
                    : "المتبقي = إجمالي الأتعاب المستحقة − المحصّل " +
                      "المخصَّص مقابل أتعاب هذا العقد.");

        /// <summary>
        /// وسم نطاق قسم النيابة ومنع ازدواج متبقيه مع الصافي:
        /// القسم إجمالي عقد الإشراف كله، والصافي يحتسب نيابة
        /// هذا المشروع وحده (والمسترد وفواتير شراء المكتب
        /// المسندة لبند في حساب العميل أصلًا).
        /// </summary>
        internal static SummaryMetric RecoverableScopeNote(bool netComputed)
            => Text(
                netComputed ? "نطاق هذا القسم والصافي" : "نطاق هذا القسم",
                "أرقام هذا القسم إجمالي عقد الإشراف كله (كل " +
                "مشاريعه وفواتير شراء المكتب المسندة لبند أتعاب)، " +
                "لا هذا المشروع وحده" +
                (netComputed
                    ? "؛ «الصافي» أعلاه يحتسب نيابة هذا المشروع فقط، " +
                      "والمسترد وارد في حساب العميل أصلًا وفواتير " +
                      "شراء المكتب المسندة لبند داخل تكاليف المشروع " +
                      "ومقابلة بقيودها على حسابه، فلا يُضاف " +
                      "«المتبقي» هنا إلى الصافي مرة أخرى."
                    : "؛ نيابة هذا المشروع وحدها هي ما يدخل تسوية " +
                      "رصيد العميل."));

        /// <summary>
        /// تسوية رصيد العميل بتعريف واحد يطابق أرقام التقرير نفسه:
        /// مقبوضات حسابه ومصروفاته ومرايا أتعابه المسجلة عليه
        /// تعطي رصيد حسابه، ثم تُخصم تكاليف هذا المشروع (بعد
        /// إضافة ما دفعه العميل مباشرة للموردين لمقبوضاته،
        /// ومقابلة ما سيدفعه مباشرة غير المسدد بعد الداخل في
        /// التكاليف حتى لا يظهر مستحقًا للمكتب، ومقابلة ما سُجل
        /// من التكاليف والنيابة أصلًا على حسابه بقيود
        /// CostOfPurchase/Expense حتى لا تُخصم مرتين) وأتعاب
        /// إشرافه غير المسجلة على حسابه بعد، فيخرج صافي واحد
        /// لا واردٌ وحده يوهم بفائض قبل خصم التكاليف والأتعاب.
        /// عرض فقط: لا قيد يُنشأ ولا يُعدَّل.
        /// </summary>
        internal static SummarySection ClientBalanceSection(SiteReportData data)
        {
            var client = data.Client!;
            var costs = data.ProjectCosts;
            var metrics = new List<SummaryMetric>();
            var hasBreakdown = client.IncomeTotal != 0m
                               || client.ExpenseTotal != 0m
                               || client.FeeAccrualMirrorTotal != 0m;
            if (hasBreakdown)
            {
                metrics.Add(new SummaryMetric("مقبوضات العميل (وارد حسابه)",
                    ReportValue.FromMoney(client.IncomeTotal),
                    SummaryEmphasis.Income));
                if (client.ExpenseTotal != 0m)
                {
                    metrics.Add(new SummaryMetric(
                        "مصروفات ومشتريات مسجلة على حساب العميل",
                        ReportValue.FromMoney(-client.ExpenseTotal),
                        SummaryEmphasis.Expense));
                }
                if (client.FeeAccrualMirrorTotal != 0m)
                {
                    metrics.Add(new SummaryMetric(
                        "أتعاب إشراف مسجلة على حساب العميل (مخصومة أصلًا)",
                        ReportValue.FromMoney(-client.FeeAccrualMirrorTotal),
                        SummaryEmphasis.Expense));
                }
            }
            metrics.Add(client.Balance == 0m && !hasBreakdown
                ? Text("رصيد حساب العميل",
                    "لا رصيد قائم للعميل أو عليه حتى تاريخ التقرير")
                : new SummaryMetric(
                    "رصيد حساب العميل (قبل تكاليف هذا المشروع وأتعابه غير المسجلة عليه)",
                    ReportValue.FromMoney(client.Balance),
                    SummaryEmphasis.Total));

            if (costs != null
                && (costs.ProjectCosts != 0m || costs.AccruedFees != 0m
                    || costs.PassThroughPaidByOffice != 0m
                    || costs.ClientDirectCosts != 0m
                    || costs.ClientDirectPayableCosts != 0m
                    || costs.CostsOnClientAccount != 0m
                    || costs.FeesLoadFailed))
            {
                if (costs.ClientDirectCosts != 0m)
                {
                    metrics.Add(new SummaryMetric(
                        "دفعها العميل مباشرة ضمن تكاليف المشروع (تُضاف لمقبوضاته)",
                        ReportValue.FromMoney(costs.ClientDirectCosts),
                        SummaryEmphasis.Income));
                }
                if (costs.ClientDirectPayableCosts != 0m)
                {
                    // غير مسددة بعد: ليست مقبوضات ولا «دفعها»،
                    // لكنها داخل تكاليف المشروع أدناه فتُقابل هنا
                    // حتى لا تظهر مستحقة للمكتب وهي للمورد.
                    metrics.Add(new SummaryMetric(
                        "سيدفعها العميل مباشرة للمورد — غير مسددة بعد " +
                        "(ضمن تكاليف المشروع؛ تُقابل في التسوية فلا " +
                        "تظهر مستحقة للمكتب)",
                        ReportValue.FromMoney(costs.ClientDirectPayableCosts)));
                }
                if (costs.ProjectCosts != 0m)
                {
                    metrics.Add(new SummaryMetric("تكاليف هذا المشروع",
                        ReportValue.FromMoney(-costs.ProjectCosts),
                        SummaryEmphasis.Expense));
                }
                if (costs.PassThroughPaidByOffice != 0m)
                {
                    metrics.Add(new SummaryMetric(
                        "دفعها المكتب نيابةً عن العميل في هذا المشروع (قابلة للاسترداد)",
                        ReportValue.FromMoney(-costs.PassThroughPaidByOffice),
                        SummaryEmphasis.Expense));
                }
                if (costs.CostsOnClientAccount != 0m)
                {
                    // مسجلة بقيود على حسابه فخصمت رصيده أصلًا:
                    // تُرد هنا مقابلةً لخصم التكاليف والنيابة
                    // أعلاه حتى لا تُخصم التكلفة مرتين.
                    metrics.Add(new SummaryMetric(
                        "تكاليف مسجلة على حساب العميل أصلًا (مقابلةً " +
                        "لخصمها في رصيد حسابه حتى لا تُخصم مرتين)",
                        ReportValue.FromMoney(costs.CostsOnClientAccount),
                        SummaryEmphasis.Income));
                }
                if (costs.FeesLoadFailed)
                {
                    metrics.Add(Text("الصافي",
                        "لا يُحسب صافي نهائي في هذا التقرير لأن أتعاب " +
                        "الإشراف تعذّر تحميلها؛ راجع عقد الإشراف وأعد إصدار التقرير."));
                }
                else
                {
                    var unrecordedFees = costs.AccruedFees - costs.FeesOnClientAccount;
                    if (unrecordedFees > 0m)
                    {
                        metrics.Add(new SummaryMetric(
                            costs.FeesOnClientAccount != 0m
                                ? "أتعاب إشراف مستحقة غير مسجلة على حساب العميل بعد (الباقي من إجمالي الأتعاب)"
                                : "أتعاب إشراف مستحقة لهذا المشروع",
                            ReportValue.FromMoney(-unrecordedFees),
                            SummaryEmphasis.Expense));
                    }
                    else if (unrecordedFees < 0m)
                    {
                        metrics.Add(new SummaryMetric(
                            "أتعاب مسجلة على حساب العميل تزيد عن مستحق هذا المشروع (تُرد للصافي)",
                            ReportValue.FromMoney(-unrecordedFees),
                            SummaryEmphasis.Income));
                    }
                    // غير المسددة تُضاف مقابلةً لدخولها في تكاليف
                    // المشروع: أثرها محايد والصافي كما كان قبل
                    // فصلها عن المدفوعة فعلًا. والمسجل على حساب
                    // العميل بقيود يُضاف مقابلةً لخصمه في رصيد
                    // حسابه أصلًا حتى لا تُخصم التكلفة مرتين.
                    var net = client.Balance + costs.ClientDirectCosts
                              + costs.ClientDirectPayableCosts
                              + costs.CostsOnClientAccount
                              - costs.ProjectCosts
                              - costs.PassThroughPaidByOffice
                              - unrecordedFees;
                    metrics.Add(new SummaryMetric(
                        net >= 0m
                            ? "الصافي (لصالح العميل بعد تكاليف المشروع وأتعابه)"
                            : "الصافي (مستحق على العميل بعد تكاليف المشروع وأتعابه)",
                        ReportValue.FromMoney(net),
                        SummaryEmphasis.Total));
                    metrics.Add(Text("تعريف الصافي",
                        "رصيد حساب العميل العام + ما دفعه مباشرة ضمن تكاليف " +
                        "المشروع" +
                        (costs.ClientDirectPayableCosts != 0m
                            ? " + ما سيدفعه مباشرة للمورد غير المسدد بعد " +
                              "(مقابلةً لدخوله في تكاليف المشروع حتى لا " +
                              "يظهر مستحقًا للمكتب)"
                            : string.Empty) +
                        (costs.CostsOnClientAccount != 0m
                            ? " + تكاليف المشروع والنيابة المسجلة على " +
                              "حسابه أصلًا بقيود (مقابلةً لخصمها في " +
                              "رصيد حسابه حتى لا تُخصم مرتين)"
                            : string.Empty) +
                        " − تكاليف المشروع − ما دفعه المكتب نيابةً عنه " +
                        "فيه − أتعاب الإشراف المستحقة غير المسجلة على حسابه؛ " +
                        "الأتعاب المسجلة على حسابه أصلًا لا تُخصم مرتين، " +
                        "والمسترد من المدفوع نيابةً وارد في حسابه أصلًا." +
                        (client.HasOtherSiteProjects
                            ? " تنبيه: للعميل مشاريع أخرى، ورصيد حسابه العام " +
                              "يشمل قيودها كلها لا هذا المشروع وحده، فالصافي " +
                              "تسوية حساب عام مقابل تكاليف هذا المشروع."
                            : string.Empty) +
                        (data.Fees?.SharedContract == true
                            ? " وعقد الإشراف مشترك بين أكثر من مشروع، فالأتعاب " +
                              "المخصومة هنا إجمالي العقد كله لا هذا المشروع وحده."
                            : string.Empty)));
                }
            }
            return new SummarySection
            {
                Title = "رصيد العميل",
                SheetName = "الحسابات",
                Metrics = metrics
            };
        }

        private static void AddAccounts(ReportDocument document, SiteReportData data)
        {
            if (data.Client != null)
                document.Sections.Add(ClientBalanceSection(data));

            if (data.ProjectCosts != null)
            {
                var costs = data.ProjectCosts;
                var metrics = new List<SummaryMetric>();
                if (!costs.FeesLoadFailed
                    && costs.ProjectCosts == 0m && costs.ClientDirectCosts == 0m
                    && costs.ClientDirectPayableCosts == 0m
                    && costs.PassThroughPaidByOffice == 0m
                    && costs.AccruedFees == 0m)
                {
                    metrics.Add(Text("تكاليف المشروع وأتعاب الإشراف",
                        "لا توجد تكاليف مشروع أو مبالغ مدفوعة نيابةً أو " +
                        "أتعاب إشراف مستحقة مسجلة حتى تاريخ التقرير، " +
                        "فلا إجمالي لتحمل العميل بعد."));
                }
                else
                {
                    if (costs.ProjectCosts != 0m)
                    {
                        metrics.Add(new SummaryMetric("تكاليف المشروع",
                            ReportValue.FromMoney(costs.ProjectCosts),
                            SummaryEmphasis.Expense));
                    }
                    else
                    {
                        metrics.Add(Text("تكاليف المشروع",
                            "لا تكاليف مشروع مسجلة حتى تاريخ التقرير"));
                    }
                    if (costs.ClientDirectCosts != 0m)
                    {
                        metrics.Add(new SummaryMetric("منها دفعها العميل مباشرة",
                            ReportValue.FromMoney(costs.ClientDirectCosts)));
                    }
                    if (costs.ClientDirectPayableCosts != 0m)
                    {
                        metrics.Add(new SummaryMetric(
                            "منها سيدفعها العميل مباشرة للمورد — غير مسددة بعد",
                            ReportValue.FromMoney(costs.ClientDirectPayableCosts)));
                    }
                    if (costs.OfficePurchaseCosts != 0m)
                    {
                        metrics.Add(new SummaryMetric(
                            "منها مشتريات مكتب نيابةً عن العميل",
                            ReportValue.FromMoney(costs.OfficePurchaseCosts)));
                    }
                    if (costs.PassThroughPaidByOffice != 0m)
                    {
                        // خارج تكاليف المشروع لا «منها»: يتحملها
                        // العميل استردادًا فتدخل إجمالي تحمله.
                        metrics.Add(new SummaryMetric(
                            "دفعها المكتب نيابةً عن العميل في هذا المشروع " +
                            "(خارج تكاليف المشروع، قابلة للاسترداد)",
                            ReportValue.FromMoney(costs.PassThroughPaidByOffice)));
                    }
                    if (costs.FeesLoadFailed)
                    {
                        metrics.Add(new SummaryMetric("أتعاب إشراف مستحقة",
                            ReportValue.FromText("تعذّر تحميلها — راجع عقد الإشراف")));
                    }
                    else if (costs.AccruedFees != 0m)
                    {
                        metrics.Add(new SummaryMetric("أتعاب إشراف مستحقة",
                            ReportValue.FromMoney(costs.AccruedFees)));
                        metrics.Add(new SummaryMetric(
                            TotalClientBorneLabel(costs),
                            ReportValue.FromMoney(costs.TotalClientBorne),
                            SummaryEmphasis.Total));
                    }
                    else
                    {
                        metrics.Add(Text("أتعاب إشراف مستحقة",
                            "لا أتعاب إشراف مستحقة مسجلة حتى تاريخ التقرير"));
                        metrics.Add(new SummaryMetric(
                            TotalClientBorneLabel(costs),
                            ReportValue.FromMoney(costs.TotalClientBorne),
                            SummaryEmphasis.Total));
                    }
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "تكاليف المشروع وتحمل العميل",
                    SheetName = "الحسابات",
                    Metrics = metrics
                });

                AddBreakdown(document, "تكاليف المشروع بالفئة", costs.ByCategory);
                // كل التكاليف بلا فئة مسجلة: يُقال ذلك صراحة بدل
                // جدول «أخرى» واحد يوهم بتصنيف، والتفصيل المتاح
                // فعلًا هو بالمرحلة أدناه.
                var categoryRows = costs.ByCategory.Where(r => r.Amount != 0m).ToList();
                if (categoryRows.Count > 0
                    && categoryRows.All(r => r.Label is "أخرى" or "غير مصنفة"))
                {
                    document.Sections.Add(new TextSection
                    {
                        Title = "تصنيف تكاليف المشروع",
                        SheetName = "الحسابات",
                        Paragraphs = new List<string>
                        {
                            "تكاليف المشروع مسجلة دون تصنيف فئة (خامات/مصنعيات/…)، " +
                            "فتظهر مجمعة في جدول الفئة؛ التفصيل المتاح من البيانات " +
                            "المسجلة هو جدول التكاليف بالمرحلة التالي."
                        }
                    });
                }
                AddBreakdown(document, "تكاليف المشروع بالمرحلة", costs.ByStage);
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
                var metrics = new List<SummaryMetric>();
                AddText(metrics, "عقد الإشراف", fees.ContractNumber);
                AddText(metrics, "نوع الأتعاب", fees.KindText);
                if (fees.AccruedFees == 0m && fees.CollectedFees == 0m
                    && fees.RemainingFees == 0m)
                {
                    metrics.Add(Text("أتعاب الإشراف",
                        "لا أتعاب إشراف مستحقة أو محصّلة مسجلة حتى تاريخ التقرير."));
                }
                else
                {
                    metrics.Add(new SummaryMetric("إجمالي الأتعاب المستحقة",
                        ReportValue.FromMoney(fees.AccruedFees), SummaryEmphasis.Total));
                    if (fees.CollectedFees != 0m)
                    {
                        metrics.Add(new SummaryMetric("المحصّل",
                            ReportValue.FromMoney(fees.CollectedFees),
                            SummaryEmphasis.Income));
                    }
                    else
                    {
                        metrics.Add(Text("المحصّل",
                            "لا أتعاب محصّلة مسجلة حتى تاريخ التقرير"));
                    }
                    metrics.Add(new SummaryMetric("المتبقي",
                        ReportValue.FromMoney(fees.RemainingFees),
                        SummaryEmphasis.Total));
                    metrics.Add(RemainingFeesNote(NetIsComputed(data)));
                    // تحصيل صفر مع مقبوضات قائمة لا يعني أن العميل
                    // لم يدفع: دفعاته على حسابه العام ولم تُخصَّص
                    // مقابل أتعاب هذا العقد، فالمتبقي قبل التخصيص
                    // والصافي أعلاه يحتسب مقبوضاته كلها. لا تخصيص
                    // يُنشأ من التقرير.
                    var income = data.Client?.IncomeTotal ?? 0m;
                    if (fees.CollectedFees == 0m && fees.AccruedFees != 0m
                        && income != 0m)
                    {
                        metrics.Add(Text("لماذا المحصّل صفر؟",
                            $"مقبوضات العميل المسجلة على حسابه العام " +
                            $"{income:N2} ج.م ولم تُخصَّص منها دفعة مقابل " +
                            "أتعاب عقد الإشراف، فالمحصّل هنا صفر والمتبقي " +
                            "قبل أي تخصيص؛ صافي قسم «رصيد العميل» يحتسب " +
                            "المقبوضات كلها مقابل التكاليف والأتعاب."));
                    }
                    else if (fees.CollectedFees != 0m && income != 0m
                             && income != fees.CollectedFees)
                    {
                        metrics.Add(Text("المحصّل والمقبوضات",
                            $"المحصّل أعلاه هو المخصَّص مقابل أتعاب هذا " +
                            $"العقد فقط؛ إجمالي مقبوضات العميل على حسابه " +
                            $"العام {income:N2} ج.م وتسويتها في قسم «رصيد العميل»."));
                    }
                }
                if (fees.SharedContract)
                {
                    metrics.Add(Text("تنبيه",
                        "عقد الإشراف مشترك بين أكثر من مشروع؛ أرقام الأتعاب أعلاه إجمالي العقد كله لا هذا المشروع وحده."));
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "أتعاب الإشراف",
                    SheetName = "الحسابات",
                    Metrics = metrics
                });

                var stageRows = fees.StageRows.Where(r => r.Accrued != 0m).ToList();
                if (stageRows.Count > 0)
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
                    foreach (var row in stageRows)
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
                var itemRows = fees.ItemRows.Where(r =>
                    r.Accrued != 0m || r.Collected != 0m || r.Remaining != 0m).ToList();
                if (itemRows.Count > 0)
                {
                    var itemTable = new TableSection
                    {
                        Title = "الأتعاب مفصّلة ببنودها",
                        SheetName = "الحسابات",
                        EmptyText = "لا بنود أتعاب بعد.",
                        Columns = new List<ReportColumn>
                        {
                            new("item", "بند الأتعاب", ReportValueKind.Text, 30),
                            new("pct", "النسبة %", ReportValueKind.Number, 16,
                                ReportAlignment.Center),
                            new("accrued", "مستحق", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true),
                            new("collected", "محصّل", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true),
                            new("remaining", "متبقٍّ", ReportValueKind.Money, 20,
                                ReportAlignment.Center, isSummable: true)
                        }
                    };
                    foreach (var row in itemRows)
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
                if (fees.HasRecoverable
                    && (fees.RecoverablePaid != 0m
                        || fees.RecoverableCollected != 0m
                        || fees.RecoverableRemaining != 0m))
                {
                    document.Sections.Add(new SummarySection
                    {
                        Title = "مبالغ مدفوعة نيابةً عن العميل (إجمالي عقد الإشراف)",
                        SheetName = "الحسابات",
                        Metrics = new List<SummaryMetric>
                        {
                            new("مدفوع نيابةً عن العميل (إجمالي العقد)",
                                ReportValue.FromMoney(fees.RecoverablePaid)),
                            new("المسترد", ReportValue.FromMoney(fees.RecoverableCollected),
                                SummaryEmphasis.Income),
                            new("المتبقي (إجمالي العقد)",
                                ReportValue.FromMoney(fees.RecoverableRemaining),
                                SummaryEmphasis.Total),
                            RecoverableScopeNote(NetIsComputed(data))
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

        private static void AddBreakdown(
            ReportDocument document, string title,
            List<(string Label, decimal Amount)> rows)
        {
            var present = rows.Where(r => r.Amount != 0m).ToList();
            if (present.Count > 0)
                document.Sections.Add(BreakdownTable(title, present));
        }

        /// <summary>صياغة تنبيهات التكاليف بلغة عميل بلا تعليمات داخلية.</summary>
        private static string ClientSafeWarning(string warning)
        {
            if (warning.Contains("سيدفعها العميل مباشرة"))
                return "توجد فاتورة خامات سيدفعها العميل مباشرة وهي غير مسددة بعد ولم تُعتمد بعد، ولم تُحسب في تكاليف المشروع حتى اعتمادها.";
            if (warning.Contains("غير معتمدة") || warning.Contains("تُعتمد"))
                return "توجد فاتورة خامات لم تُعتمد بعد، ولم تُحسب في تكاليف المشروع حتى اعتمادها.";
            if (warning.Contains("عميل آخر") || warning.Contains("عميل مختلف")
                || warning.Contains("عميلها مختلف"))
                return "توجد فاتورة مرتبطة بالعقد لعميل آخر، ولم تُحسب في هذا المشروع.";
            if (warning.Contains("مشترك"))
                return "توجد فاتورة مرتبطة بعقد مشترك دون تحديد مشروعها، ولم تُحسب هنا حتى تحديدها.";
            if (warning.Contains("مطابقة غامضة"))
                return "توجد مصروفات موقع متطابقة التاريخ والمبلغ قيد مراجعة المكتب لمطابقتها بقيود حساب العميل.";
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
        /// التلقائية لا يُطبع (قد يحمل ملاحظة داخلية). بلا سقف
        /// عددي: كل المختارة تظهر بترتيب مراحلها ثم تاريخها،
        /// فلا تختفي أحدث مرحلة (الأعمدة المتكررة/الأسقف الجارية)
        /// خلف سقف 12 كما حدث في المشروع التجريبي.
        /// </summary>
        public static List<SiteReportPhoto> SelectPhotos(SiteReportData data)
        {
            var stageOrder = data.Stages
                .Select((stage, index) => (stage.StageName, index))
                .GroupBy(x => x.StageName)
                .ToDictionary(g => g.Key, g => g.First().index);
            return data.Photos.Where(p =>
                p.ShowInClientReport == true
                || (p.ShowInClientReport == null
                    && p.StageStatus is "مكتملة" or "قيد التنفيذ"))
                .OrderBy(p => p.StageName != null
                              && stageOrder.TryGetValue(p.StageName, out var order)
                    ? order : int.MaxValue)
                .ThenBy(p => p.CapturedAt ?? p.UploadedAt)
                .ThenBy(p => p.UploadedAt)
                .ToList();
        }

        private static GroupSection? Photos(SiteReportData data)
        {
            var selected = SelectPhotos(data);
            // صفر صورة مختارة = لا قسم صور أصلًا، ولا تعليمات
            // داخلية (كيف تُعلَّم الصور) تصل إلى العميل.
            if (selected.Count == 0)
                return null;
            var stageGroups = selected
                .GroupBy(p => p.StageName ?? "صور عامة").ToList();
            var group = NoExcel(new GroupSection
            {
                Title = "صور مراحل المشروع",
                KeepWithNext = true,
                Subtitle = $"صور مختارة: {selected.Count} صورة في " +
                           $"{stageGroups.Count} مرحلة" +
                           (selected.Count < data.Photos.Count
                               ? $" من أصل {data.Photos.Count} صورة مرفقة " +
                                 "(الباقي غير مختار للعرض على العميل)"
                               : " — كل الصور المرفقة المختارة")
            });

            foreach (var stageGroup in stageGroups)
            {
                var stageSection = new GroupSection
                {
                    Title = $"صور مرحلة: {stageGroup.Key} ({stageGroup.Count()})",
                    IncludeInExcel = false,
                    KeepWithNext = true
                };
                var photos = stageGroup.ToList();
                for (var i = 0; i < photos.Count; i++)
                {
                    var photo = photos[i];
                    var label = photos.Count > 1 && i == 0 ? "قبل — "
                        : photos.Count > 1 && i == photos.Count - 1 ? "بعد — "
                        : string.Empty;
                    // تاريخ الالتقاط من EXIF إن وُجد باسمه، وإلا
                    // تاريخ الرفع باسمه الصريح — لا تاريخ مخترع.
                    var dateText = photo.CapturedAt.HasValue
                        ? $"تاريخ الالتقاط: {SiteTimelineAnalyzer.Fmt(photo.CapturedAt.Value)}"
                        : $"تاريخ الرفع: {SiteTimelineAnalyzer.Fmt(photo.UploadedAt)}";
                    // الوصف نص حر قد يحمل ملاحظة داخلية: لا يظهر إلا
                    // لصورة اختيرت صراحة لتقرير العميل، لا للتلقائية.
                    var caption = $"{label}{stageGroup.Key} — {dateText}" +
                                  (photo.ShowInClientReport == true
                                   && !string.IsNullOrWhiteSpace(photo.Description)
                                      ? $" — {photo.Description.Trim()}" : string.Empty);
                    stageSection.Children.Add(new ImageSection
                    {
                        // العنوان وحده بلا تعليق مكرر أسفل الصورة،
                        // ومرتبط بها عند كسر الصفحة فلا يتيتم،
                        // وارتفاع أقصى أصغر فلا نصف صفحة لكل صورة.
                        Title = caption,
                        IncludeInExcel = false,
                        KeepWithNext = true,
                        MaxHeightPt = 240,
                        PngBytes = photo.ImageBytes is { Length: > 0 }
                            ? photo.ImageBytes : null,
                        Caption = null,
                        EmptyText = "صورة مختارة غير متوفرة على هذا الجهاز (ملفها غير موجود).",
                        DataTableNote = "صورة مرحلة — تظهر مضمّنة في PDF وHTML وWord فقط."
                    });
                }
                group.Children.Add(stageSection);
            }
            return group;
        }

        private static GroupSection? DecisionsRisksQuality(
            List<SiteReportNote> visibleNotes, SiteReportData data,
            List<SiteReportNote> decisions)
        {
            var group = NoExcel(new GroupSection
            {
                Title = "قرارات ومخاطر وجودة"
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

        private static TextSection Closing(
            SiteReportData data, SiteTimelineAnalytics a, bool includeFinancial)
        {
            var engineer = data.ResponsibleEngineerName ?? data.Contract?.EngineerName;
            return NoExcel(new TextSection
            {
                Title = "ملاحظات ختامية وتوقيع",
                Paragraphs = new List<string>
                {
                    "هذا التقرير ملخص متابعة حتى تاريخ إصداره" +
                    (includeFinancial
                        ? "، والأرقام المالية فيه بنفس تعريفات كشف حساب العميل"
                        : string.Empty) +
                    (a.ExpectedDelivery.HasValue
                        ? "، وموعد التسليم المتوقع تقديري قابل للتحديث بحسب سير العمل والقرارات المطلوبة."
                        : "."),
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

    /// <summary>
    /// شريط زمني PNG مولّد برمجيًا بلا مكتبة صور: صف مرقم لكل
    /// مرحلة، مخطط رمادي وفعلي ملون، محور تواريخ سنة-شهر أعلى
    /// الرسم وخط تاريخ التقرير. الأرقام والتواريخ لاتينية تُرسم
    /// نقطيًا؛ أسماء المراحل ومفتاح الألوان في تعليق الصورة
    /// بنفس ترتيب الصفوف حتى لا تنكسر العربية داخل PNG.
    /// </summary>
    public static class TimelinePng
    {
        /// <summary>المراحل المرسومة فعلًا بترتيب صفوفها في الرسم.</summary>
        internal static List<SiteReportStage> RenderedStages(SiteReportData data)
            => data.Stages.Where(s =>
                SiteTimelineAnalyzer.PlannedStart(s).HasValue
                || s.ActualStartDate.HasValue).ToList();

        /// <summary>
        /// علامات محور التواريخ: شهرية حتى نصف سنة، ربع سنوية
        /// حتى سنة ونصف، ثم سنوية — أول الشهر دائمًا.
        /// </summary>
        internal static List<DateTime> AxisTickDates(DateTime min, DateTime max)
        {
            var months = (max.Year - min.Year) * 12 + max.Month - min.Month;
            var step = months <= 6 ? 1 : months <= 18 ? 3 : 12;
            var ticks = new List<DateTime>();
            var tick = new DateTime(min.Year, min.Month, 1);
            if (tick < min.Date) tick = tick.AddMonths(1);
            // محاذاة ربع/سنة على يناير حتى لا تنزاح العلامات
            while (step > 1 && (tick.Month - 1) % step != 0)
                tick = tick.AddMonths(1);
            for (; tick <= max.Date; tick = tick.AddMonths(step))
                ticks.Add(tick);
            return ticks;
        }

        /// <summary>
        /// نهاية مخططة قبل البداية (أو مدة مخططة سالبة): بيانات
        /// تحتاج مراجعة، فلا يُرسم لها شريط — كان يُرسم شريط
        /// 3 بكسل عند البداية يوهم بمرحلة قصيرة قائمة.
        /// </summary>
        internal static bool HasInvertedPlanned(SiteReportStage stage)
        {
            var start = SiteTimelineAnalyzer.PlannedStart(stage);
            var end = SiteTimelineAnalyzer.PlannedEnd(stage);
            return start.HasValue && end.HasValue &&
                   end.Value.Date < start.Value.Date;
        }

        /// <summary>
        /// نهاية فعلية قبل البداية الفعلية، أو بداية فعلية في
        /// المستقبل بلا نهاية (النهاية الفعالة تاريخ التقرير
        /// قبلها): لا شريط فعلي مضلل، وتنبيه في التعليق.
        /// </summary>
        internal static bool HasInvertedActual(
            SiteReportStage stage, DateTime today)
        {
            if (!stage.ActualStartDate.HasValue)
                return false;
            var end = stage.ActualEndDate ?? today;
            return end.Date < stage.ActualStartDate.Value.Date;
        }

        /// <summary>
        /// موضع تسمية محور «yyyy-MM» (عرضها 54 بكسل بمقياس 2)
        /// متمركزة على علامتها ومثبتة داخل عرض الرسم حتى لا
        /// تُقص التسمية الأخيرة عند الحافة اليمنى ولا الأولى
        /// عند اليسرى.
        /// </summary>
        internal static int AxisLabelX(int tickX, int width, int labelWidth = 54)
            => Math.Clamp(tickX - labelWidth / 2, 0,
                          Math.Max(0, width - labelWidth));

        public static byte[]? Render(SiteReportData data, DateTime today)
        {
            var rendered = RenderPixels(data, today);
            return rendered == null
                ? null
                : EncodePng(rendered.Value.Width, rendered.Value.Height,
                            rendered.Value.Pixels);
        }

        internal static (byte[] Pixels, int Width, int Height)?
            RenderPixels(SiteReportData data, DateTime today)
        {
            var stages = RenderedStages(data);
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
            // أعلى لمحور التواريخ، ويسار لأرقام الصفوف (أسماؤها
            // في تعليق الصورة بنفس الترتيب).
            const int top = 46;
            const int bottom = 18;
            const int left = 52;
            const int right = 30;
            var height = top + bottom + stages.Count * rowHeight;
            var pixels = new byte[width * height * 3];
            Fill(pixels, width, 0, 0, width, height, 255, 255, 255);

            int X(DateTime date) => left + (int)((width - left - right)
                * (double)(date.Date - min).Days / Math.Max(1, (max - min).Days));

            // محور التواريخ: خطوط شبكة رأسية وعلامة سنة-شهر أعلى كل خط
            foreach (var tick in AxisTickDates(min, max))
            {
                var x = X(tick);
                Fill(pixels, width, x, top - 8, x + 1, height - bottom,
                    220, 226, 232);
                DrawText(pixels, width,
                    tick.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    AxisLabelX(x, width), 10, scale: 2, 90, 100, 110);
            }
            // خط المحور الأفقي
            Fill(pixels, width, left, top - 8, width - right, top - 7,
                160, 170, 180);

            for (var i = 0; i < stages.Count; i++)
            {
                var stage = stages[i];
                var y = top + i * rowHeight;
                // رقم الصف = ترتيب المرحلة في التعليق والجدول
                DrawText(pixels, width,
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    10, y + 10, scale: 2, 44, 62, 80);
                // خط فاصل خفيف
                Fill(pixels, width, left, y + rowHeight - 2, width - right, y + rowHeight - 1,
                    230, 235, 240);
                var plannedStart = SiteTimelineAnalyzer.PlannedStart(stage);
                var plannedEnd = SiteTimelineAnalyzer.PlannedEnd(stage);
                // نهاية قبل بداية: لا شريط (التعليق ينبّه أنها
                // بيانات تحتاج مراجعة) بدل شريط 3 بكسل مضلل
                if (plannedStart.HasValue && plannedEnd.HasValue &&
                    !HasInvertedPlanned(stage))
                {
                    Fill(pixels, width, X(plannedStart.Value), y + 4,
                        Math.Max(X(plannedStart.Value) + 3, X(plannedEnd.Value)), y + 13,
                        189, 195, 199);
                }
                if (stage.ActualStartDate.HasValue &&
                    !HasInvertedActual(stage, today))
                {
                    var actualEnd = stage.ActualEndDate ?? today;
                    var (r, g, b) = stage.Status switch
                    {
                        "مكتملة" => ((byte)39, (byte)174, (byte)96),
                        "متوقفة" => ((byte)231, (byte)76, (byte)60),
                        "قيد التنفيذ" => ((byte)52, (byte)152, (byte)219),
                        _ => ((byte)149, (byte)165, (byte)166)
                    };
                    Fill(pixels, width, X(stage.ActualStartDate.Value), y + 16,
                        Math.Max(X(stage.ActualStartDate.Value) + 3, X(actualEnd)), y + 26,
                        r, g, b);
                }
            }
            // خط تاريخ التقرير مقصوصًا داخل منطقة الرسم
            var todayX = Math.Clamp(X(today), left, width - right - 2);
            Fill(pixels, width, todayX, top - 14, todayX + 2, height - 8, 44, 62, 80);

            return (pixels, width, height);
        }

        // خط نقطي 3×5 للأرقام والشرطة فقط — محور التواريخ وأرقام
        // الصفوف لاتينية، والنص العربي في تعليق الصورة لا داخلها.
        private static readonly Dictionary<char, string[]> Glyphs = new()
        {
            ['0'] = new[] { "111", "101", "101", "101", "111" },
            ['1'] = new[] { "010", "110", "010", "010", "111" },
            ['2'] = new[] { "111", "001", "111", "100", "111" },
            ['3'] = new[] { "111", "001", "111", "001", "111" },
            ['4'] = new[] { "101", "101", "111", "001", "001" },
            ['5'] = new[] { "111", "100", "111", "001", "111" },
            ['6'] = new[] { "111", "100", "111", "101", "111" },
            ['7'] = new[] { "111", "001", "010", "010", "010" },
            ['8'] = new[] { "111", "101", "111", "101", "111" },
            ['9'] = new[] { "111", "101", "111", "001", "111" },
            ['-'] = new[] { "000", "000", "111", "000", "000" }
        };

        private static void DrawText(byte[] pixels, int width, string text,
            int x, int y, int scale, byte r, byte g, byte b)
        {
            var cursor = x;
            foreach (var ch in text)
            {
                if (Glyphs.TryGetValue(ch, out var glyph))
                {
                    for (var row = 0; row < glyph.Length; row++)
                    for (var col = 0; col < glyph[row].Length; col++)
                    {
                        if (glyph[row][col] != '1') continue;
                        Fill(pixels, width,
                            cursor + col * scale, y + row * scale,
                            cursor + (col + 1) * scale, y + (row + 1) * scale,
                            r, g, b);
                    }
                }
                cursor += 4 * scale;
            }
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
