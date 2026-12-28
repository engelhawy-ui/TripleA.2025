// SiteTimelineAnalyzer.cs
// تحليلات الجدول الزمني المشتقة من المراحل والتوقفات — نُقلت حرفيًا من ClientProjectReportBuilder.cs في تفكيك معماري بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using SimpleAccountingAppNew.Models.SiteManagement;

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
        /// <summary>كل مراحل النطاق المسجل مكتملة، ولو كان المشروع متوقفًا بعده.</summary>
        public bool ScopeCompleted { get; set; }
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
            result.ScopeCompleted = stages.Count > 0
                && stages.All(s => s.Status == "مكتملة");
            // الخطة تواريخ مسجلة لا استنتاج من الإنجاز: مرحلة مكتملة
            // بلا تواريخ مخططة لا تصنع نسبة مخططة تساوي الفعلية.
            var plannedStages = stages.Where(s =>
                PlannedStart(s).HasValue && PlannedEnd(s).HasValue).ToList();
            result.HasPlannedSchedule = plannedStages.Count > 0
                || (data.PlannedStartDate.HasValue && data.PlannedEndDate.HasValue);
            if (result.ScopeCompleted)
            {
                // اكتمل النطاق المسجل كله؛ مقارنة تقويمية لاحقة
                // (مثل 14/18 مرحلة حلّ موعدها) توهم بعمل متبقٍ.
                result.PlannedProgress = 100m;
            }
            else if (plannedStages.Count > 0)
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
            result.PlannedDelivery = result.ScopeCompleted
                ? null
                : data.PlannedEndDate
                  ?? (stageEnds.Count > 0 ? stageEnds.Max() : (DateTime?)null);

            // التأخير الحالي: أكبر تجاوز لنهاية مخططة لمرحلة غير منتهية،
            // أو تجاوز التسليم المخطط للمشروع كله.
            var delay = 0;
            foreach (var stage in stages.Where(s => s.Status != "مكتملة"))
            {
                var plannedEnd = SiteTimelineAnalyzer.PlannedEnd(stage);
                if (plannedEnd.HasValue && today > plannedEnd.Value.Date
                    && (stage.ActualStartDate.HasValue || stage.Status != "لم تبدأ"
                        || SiteTimelineAnalyzer.PlannedStart(stage) is { } ps && today > ps.Date))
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
            result.StatusText = completed ? "مكتمل النطاق المسجل"
                : result.IsPaused && allStagesCompleted
                    ? "مكتمل النطاق المسجل — العمل متوقف بعده"
                : result.IsPaused ? "متوقف"
                : stages.Any(s => s.Status == "قيد التنفيذ") || started ? "جارٍ"
                : string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;

            var openUrgent = data.Notes.Any(n => n.IsClientVisible && !n.IsSnag
                && n.Status != "مغلقة"
                && (n.Priority == "عالية" || n.Priority == "عاجلة")
                && n.Category != SiteNoteCategories.General);
            result.StatusIndicator = allStagesCompleted
                    ? "● مكتمل النطاق المسجل"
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
                          ? "اكتمل نطاق العمل المسجل كله، والعمل متوقف بعده؛ " +
                            "لا أعمال متبقية ضمن هذا النطاق ولا تسليم مستقبلي له"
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
            var plannedEnd = SiteTimelineAnalyzer.PlannedEnd(stage);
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
            var start = SiteTimelineAnalyzer.PlannedStart(stage);
            var end = SiteTimelineAnalyzer.PlannedEnd(stage);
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
}
