// TimelinePng.cs
// شريط زمني PNG مولّد برمجيًا: المراحل المرسومة والمحور والرسم. الحروف والترميز في TimelinePng.Drawing.cs — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// شريط زمني PNG مولّد برمجيًا بلا مكتبة صور: صف مرقم لكل
    /// مرحلة، مخطط رمادي وفعلي ملون، محور تواريخ سنة-شهر أعلى
    /// الرسم وخط تاريخ التقرير. الأرقام والتواريخ لاتينية تُرسم
    /// نقطيًا؛ أسماء المراحل ومفتاح الألوان في تعليق الصورة
    /// بنفس ترتيب الصفوف حتى لا تنكسر العربية داخل PNG.
    /// </summary>
    public static partial class TimelinePng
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
            var step = months <= 12 ? 1 : months <= 24 ? 3 : 12;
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
            var stageMax = stages.SelectMany(s => new[]
                {
                    SiteTimelineAnalyzer.PlannedEnd(s),
                    s.ActualEndDate
                })
                .Where(d => d.HasValue).Select(d => d!.Value.Date).Max();
            // محور ينتهي بعد آخر مرحلة بهامش قصير، لا عند تاريخ
            // إصدار بعدها بشهور فينحصر الرسم في نصف الصفحة.
            // تاريخ اليوم يمد المحور فقط إن كان عمل جارٍ/متبقٍ.
            var allCompleted = stages.All(st => st.Status == "مكتملة");
            var max = allCompleted
                ? stageMax.AddDays(14)
                : new[] { stageMax, today.Date }.Max();
            if (max <= min) max = min.AddDays(30);

            const int width = 1200;
            const int rowHeight = 44;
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
                    10, y + 15, scale: 2, 44, 62, 80);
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
                    Fill(pixels, width, X(plannedStart.Value), y + 6,
                        Math.Max(X(plannedStart.Value) + 8, X(plannedEnd.Value)), y + 18,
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
                    Fill(pixels, width, X(stage.ActualStartDate.Value), y + 22,
                        Math.Max(X(stage.ActualStartDate.Value) + 8, X(actualEnd)), y + 34,
                        r, g, b);
                }
            }
            // خط تاريخ التقرير إن وقع داخل محور الرسم فقط؛
            // بعده بشهور لا يلتصق بالحافة موهمًا بعمل قائم.
            if (today.Date >= min && today.Date <= max)
            {
                var todayX = Math.Clamp(X(today), left, width - right - 2);
                Fill(pixels, width, todayX, top - 14, todayX + 2, height - 8, 44, 62, 80);
            }

            return (pixels, width, height);
        }
    }
}
