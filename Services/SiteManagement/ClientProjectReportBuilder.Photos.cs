// ClientProjectReportBuilder.Photos.cs
// جزء من ClientProjectReportBuilder: اختيار صور التقرير وتجميعها وملحقها — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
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

        /// <summary>
        /// صورة سابقة لفترة التقرير (كحفر 2019 أو صور 2025 قبل
        /// فترة تبدأ ديسمبر 2025): توثيق تاريخي للموقع بتاريخه
        /// الفعلي، لا يُخلط بصور الفترة ولا يُحذف ولا يُغيَّر
        /// تاريخه. بلا بداية فترة معروفة يُستعمل فارق واضح عن
        /// أبكر مرحلة مسجلة.
        /// </summary>
        internal static bool IsHistoricalPhoto(
            SiteReportData data, SiteReportPhoto photo,
            DateTime? periodStart = null)
        {
            var captured = (photo.CapturedAt ?? photo.UploadedAt).Date;
            if (periodStart.HasValue)
                return captured < periodStart.Value.Date;
            var starts = data.Stages
                .SelectMany(st => new[]
                    { SiteTimelineAnalyzer.PlannedStart(st), st.ActualStartDate })
                .Where(d => d.HasValue).Select(d => d!.Value.Date).ToList();
            return starts.Count > 0 && captured < starts.Min().AddDays(-180);
        }

        /// <summary>
        /// صور الأساسي الممثلة: بحد أقصى صورتين لكل مرحلة
        /// (واحدة إن لم توجد إلا واحدة) وبحد أقصى <paramref
        /// name="max"/> صورة إجمالًا حتى يبقى السجل الأساسي
        /// صفحتين خفيفتين على العميل، والسجل الكامل بالملحق
        /// فلا يضيع دليل. الاختيار متوازن: صورة أولى لكل مرحلة
        /// قبل أي صورة ثانية، والثانية موزعة على امتداد
        /// المراحل لا مكدسة في أولها، ومن المرحلة الواحدة
        /// أبكر صورة وأحدثها فيظهر تقدمها. إن زادت المراحل عن
        /// السقف اختيرت مراحل موزعة على الخط الزمني كله
        /// (الأولى والأخيرة ضمنها) بصورة واحدة لكل منها.
        /// التاريخية لا تدخل الأساسي؛ مكانها قسمها المنفصل
        /// بالملحق.
        /// </summary>
        internal static List<SiteReportPhoto> SelectRepresentativePhotos(
            SiteReportData data, DateTime? periodStart = null, int max = 12)
        {
            var selected = SelectPhotos(data)
                .Where(ph => !IsHistoricalPhoto(data, ph, periodStart)).ToList();
            if (selected.Count == 0 || max <= 0)
                return new List<SiteReportPhoto>();
            // المجموعات بترتيب المراحل، وداخلها بترتيب التاريخ
            // كما رتبتها SelectPhotos.
            var groups = selected
                .GroupBy(ph => ph.StageName ?? "صور عامة")
                .Select(g => g.ToList()).ToList();
            var picks = new List<SiteReportPhoto>();

            // مؤشرات موزعة بالتساوي على قائمة، شاملة الطرفين
            // عند الإمكان، بلا تكرار.
            static List<int> EvenlySpaced(int count, int take)
            {
                if (take >= count)
                    return Enumerable.Range(0, count).ToList();
                var indexes = new List<int>();
                for (var i = 0; i < take; i++)
                {
                    var index = take == 1 ? count - 1
                        : (int)Math.Round(
                            i * (count - 1) / (double)(take - 1));
                    if (!indexes.Contains(index))
                        indexes.Add(index);
                }
                return indexes;
            }

            // الجولة الأولى: أبكر صورة من كل مرحلة مختارة.
            var firstRound = EvenlySpaced(groups.Count, max);
            foreach (var index in firstRound)
                picks.Add(groups[index][0]);

            // الجولة الثانية: أحدث صورة من مراحل لها أكثر من
            // صورة، موزعة على امتدادها، حتى يمتلئ السقف.
            // لا جولة ثالثة أبدًا: صورتان للمرحلة حد أقصى.
            var remaining = max - picks.Count;
            if (remaining > 0)
            {
                var eligible = firstRound
                    .Where(index => groups[index].Count > 1).ToList();
                foreach (var slot in EvenlySpaced(eligible.Count, remaining))
                {
                    var group = groups[eligible[slot]];
                    var latest = group[group.Count - 1];
                    if (!picks.Contains(latest))
                        picks.Add(latest);
                }
            }
            return selected.Where(picks.Contains).ToList();
        }

        private static ImageSection PhotoImage(
            SiteReportPhoto photo, bool historical, double maxHeightPt)
        {
            var captured = photo.CapturedAt ?? photo.UploadedAt;
            // عنوان قصير واحد: مرحلة وتاريخ فقط؛ التأكيد
            // التاريخي في عنوان القسم. وصف الصورة يظهر تعليقًا
            // فقط إن اختيرت صراحة للإظهار للعميل — وصف
            // التلقائية قد يحمل ملاحظة داخلية فلا يُطبع أبدًا.
            var caption = $"{photo.StageName ?? "صور عامة"} — " +
                          SiteTimelineAnalyzer.Fmt(captured) +
                          (photo.CapturedAt.HasValue ? string.Empty : " (رفع)");
            if (historical)
                caption = "تاريخي — " + caption;
            return new ImageSection
            {
                Title = caption,
                IncludeInExcel = false,
                KeepWithNext = true,
                MaxHeightPt = maxHeightPt,
                TitleFontSizePt = 8.5,
                PngBytes = photo.ImageBytes is { Length: > 0 }
                    ? photo.ImageBytes : null,
                Caption = photo.ShowInClientReport == true
                          && !string.IsNullOrWhiteSpace(photo.Description)
                    ? photo.Description.Trim()
                    : null,
                EmptyText = "صورة مختارة غير متوفرة على هذا الجهاز (ملفها غير موجود).",
                DataTableNote = "صورة مرحلة — تظهر مضمّنة في PDF وHTML وWord فقط."
            };
        }

        private static GroupSection PhotoGrid(
            string title, string subtitle,
            List<SiteReportPhoto> photos, bool historical,
            double maxHeightPt = 150)
        {
            var group = NoExcel(new GroupSection
            {
                Title = title,
                Subtitle = subtitle,
                KeepWithNext = true,
                Columns = 2
            });
            foreach (var photo in photos)
                group.Children.Add(PhotoImage(photo, historical, maxHeightPt));
            return group;
        }

        /// <summary>صفحتا السجل المصور الأساسي، كل واحدة شبكة عمودين.</summary>
        private static List<GroupSection> RepresentativePhotoPages(
            SiteReportData data, DateTime periodStart)
        {
            var picks = SelectRepresentativePhotos(data, periodStart);
            if (picks.Count == 0)
                return new List<GroupSection>();
            var all = SelectPhotos(data).Count;
            var firstCount = (picks.Count + 1) / 2;
            var pages = new List<GroupSection>();
            var first = PhotoGrid(
                "سجل الصور — الأول",
                $"{picks.Count} صورة ممثلة لمراحل التنفيذ داخل فترة التقرير" +
                "، بحد أقصى صورتين لكل مرحلة" +
                (all > picks.Count
                    ? $"، والسجل المصور الكامل ({all} صورة مصنفة) في الملحق."
                    : "."),
                picks.Take(firstCount).ToList(), historical: false);
            first.PageBreakBefore = true;
            pages.Add(first);
            if (picks.Count > firstCount)
            {
                var second = PhotoGrid(
                    "سجل الصور — الثاني",
                    "استكمال الصور الممثلة لمراحل التنفيذ داخل فترة التقرير.",
                    picks.Skip(firstCount).ToList(), historical: false);
                second.PageBreakBefore = true;
                pages.Add(second);
            }
            return pages;
        }

        /// <summary>
        /// أقسام صور الملحق: التاريخية أولًا منفصلة وموسومة،
        /// ثم صور فترة التقرير، وكلها شبكة عمودين بصور أكبر
        /// وتعليقات قصيرة. لا صورة مصنفة تُحذف.
        /// </summary>
        private static List<GroupSection> AppendixPhotoSections(
            SiteReportData data, DateTime periodStart)
        {
            var all = SelectPhotos(data);
            if (all.Count == 0)
                return new List<GroupSection>();
            var historical = all
                .Where(ph => IsHistoricalPhoto(data, ph, periodStart)).ToList();
            var current = all.Except(historical).ToList();
            var sections = new List<GroupSection>();
            if (historical.Count > 0)
            {
                var confirmed = historical.Any(ph =>
                    (ph.Description ?? string.Empty).Contains("أكد")
                    || (ph.Description ?? string.Empty).Contains("تأكيد")
                    || (ph.Description ?? string.Empty).Contains("مؤكدة"));
                var historicalSection = PhotoGrid(
                    "السجل التاريخي للموقع — صور سابقة لفترة التقرير",
                    $"{historical.Count} صورة بتاريخها الفعلي قبل " +
                    $"{SiteTimelineAnalyzer.Fmt(periodStart)}، معروضة للتوثيق " +
                    "التاريخي لا كصور من فترة التقرير" +
                    (confirmed
                        ? "، ونسبها لهذا الموقع مؤكد."
                        : "."),
                    historical, historical: true, maxHeightPt: 150);
                historicalSection.PageBreakBefore = true;
                sections.Add(historicalSection);
            }
            if (current.Count > 0)
            {
                var currentSection = PhotoGrid(
                    "صور مراحل المشروع — فترة التقرير",
                    $"السجل المصور الكامل داخل الفترة: {current.Count} صورة " +
                    "مصنفة بمراحلها وتواريخ التقاطها" +
                    (all.Count < data.Photos.Count
                        ? $"، من أصل {data.Photos.Count} صورة مرفقة " +
                          "(الباقي غير مختار للعرض على العميل)."
                        : "."),
                    current, historical: false, maxHeightPt: 150);
                currentSection.PageBreakBefore = true;
                sections.Add(currentSection);
            }
            return sections;
        }
    }
}
