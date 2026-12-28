using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.CodeHealth
{
    /// <summary>
    /// تقرير صافي الأسطر: إجمالي/فارغ/تعليق فقط/صافي كود،
    /// أكبر الملفات والكلاسات المنطقية، ملخص كل مديول
    /// (ملفات/أنواع/صافي/اعتماد صادر ووارد)، والدورات.
    /// خريطة الاعتماد إما DTO من المستدعي أو مبنية من المصدر.
    /// الترتيب حتمي: الحجم تنازليًا ثم المفتاح تصاعديًا.
    /// </summary>
    public static class CodeHealthReportBuilder
    {
        public static CodeHealthReportDto Build(
            IReadOnlyList<SourceFileDto> files,
            IEnumerable<ModuleDependencyDto>? dependencies = null,
            int topCount = 10)
        {
            if (topCount < 0)
                throw new ArgumentOutOfRangeException(nameof(topCount));
            var parsed = LogicalUnitMeasurer.Parse(files);
            IReadOnlyList<LogicalFileDto> logicalFiles =
                LogicalUnitMeasurer.MeasureFiles(parsed);
            IReadOnlyList<LogicalClassDto> logicalClasses =
                LogicalUnitMeasurer.MeasureClasses(parsed);
            IReadOnlyList<ModuleDependencyDto> edges = dependencies == null
                ? ModuleDependencyMap.Build(parsed)
                : ModuleDependencyMap.Merge(dependencies);

            var modules = parsed
                .GroupBy(f => f.Module, StringComparer.Ordinal)
                .Select(g => new ModuleSummaryDto(
                    g.Key, g.Count(), g.Sum(f => f.Types.Count),
                    g.Aggregate(LineCountsDto.Zero,
                        (acc, f) => acc.Plus(f.Lines)),
                    edges.Where(d => d.FromModule == g.Key
                            && d.ToModule != g.Key)
                        .Select(d => d.ToModule)
                        .Distinct(StringComparer.Ordinal).Count(),
                    edges.Where(d => d.ToModule == g.Key
                            && d.FromModule != g.Key)
                        .Select(d => d.FromModule)
                        .Distinct(StringComparer.Ordinal).Count()))
                .OrderBy(m => m.Module, StringComparer.Ordinal).ToList();

            return new CodeHealthReportDto(
                parsed.Count, logicalFiles, logicalClasses,
                parsed.Aggregate(LineCountsDto.Zero,
                    (acc, f) => acc.Plus(f.Lines)),
                modules, edges,
                CircularDependencyDetector.FindCycles(edges),
                logicalFiles
                    .OrderByDescending(f => f.Lines.NetCode)
                    .ThenBy(f => f.Key, StringComparer.Ordinal)
                    .Take(topCount).ToList(),
                logicalClasses
                    .OrderByDescending(c => c.NetCodeLines)
                    .ThenBy(c => c.FullName, StringComparer.Ordinal)
                    .Take(topCount).ToList());
        }

        /// <summary>
        /// نص تقرير ثابت الصيغة؛ مع خط أساس يظهر فرق الصافي
        /// عنه (+نمو/−تقليل) حتى يُقرأ أثر أي موجة تقليل فورًا.
        /// </summary>
        public static string RenderText(
            CodeHealthReportDto report, RatchetBaselineDto? baseline = null)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            var sb = new StringBuilder();
            string N(int v) => v.ToString("N0", CultureInfo.InvariantCulture);
            sb.AppendLine("تقرير صحة الكود — صافي الأسطر");
            sb.AppendLine(
                $"الملفات: {N(report.FileCount)} | ملفات منطقية: "
                + $"{N(report.LogicalFiles.Count)} | كلاسات منطقية: "
                + N(report.LogicalClasses.Count));
            sb.AppendLine(
                $"إجمالي الأسطر: {N(report.Lines.Gross)} | فارغ: "
                + $"{N(report.Lines.Blank)} | تعليق فقط: "
                + $"{N(report.Lines.CommentOnly)} | صافي أسطر الكود: "
                + N(report.Lines.NetCode));
            if (baseline != null
                && baseline.TotalNetCodeLines != int.MaxValue)
            {
                int delta = report.Lines.NetCode
                    - baseline.TotalNetCodeLines;
                sb.AppendLine(
                    $"فرق الصافي عن خط الأساس "
                    + $"({N(baseline.TotalNetCodeLines)}): "
                    + (delta > 0 ? "+" : "") + N(delta));
            }
            sb.AppendLine("أكبر الملفات المنطقية (صافي):");
            foreach (LogicalFileDto f in report.LargestLogicalFiles)
                sb.AppendLine(
                    $"  {N(f.Lines.NetCode)}  {f.Key} "
                    + $"({N(f.Files.Count)} ملف)");
            sb.AppendLine("أكبر الكلاسات المنطقية (صافي):");
            foreach (LogicalClassDto c in report.LargestLogicalClasses)
                sb.AppendLine(
                    $"  {N(c.NetCodeLines)}  {c.FullName} "
                    + $"({N(c.Files.Count)} ملف، "
                    + $"{N(c.DeclarationCount)} إعلان)");
            sb.AppendLine("المديولات (صافي | ملفات | أنواع | صادر←وارد):");
            foreach (ModuleSummaryDto m in report.Modules)
                sb.AppendLine(
                    $"  {m.Module}: {N(m.Lines.NetCode)} | "
                    + $"{N(m.FileCount)} | {N(m.DeclaredTypeCount)} | "
                    + $"{N(m.OutgoingModules)}←{N(m.IncomingModules)}");
            sb.AppendLine(report.Cycles.Count == 0
                ? "اعتماد دائري: لا شيء"
                : $"اعتماد دائري: {N(report.Cycles.Count)} دورة");
            foreach (CycleDto cycle in report.Cycles)
                sb.AppendLine("  " + string.Join(" ← ", cycle.Path));
            return sb.ToString();
        }
    }
}
