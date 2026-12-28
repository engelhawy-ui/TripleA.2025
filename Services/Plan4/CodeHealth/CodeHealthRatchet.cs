
namespace SimpleAccountingAppNew.Services.Plan4.CodeHealth
{
    /// <summary>
    /// راتشت صحة الكود: سقوف على الصافي المنطقي لا الفيزيائي،
    /// فتقسيم ملف ضخم إلى partials لا يمرّره، ونقل منطق لخدمة
    /// يخفض الكلاس المنطقي فعلًا. ثلاث عمليات:
    /// Evaluate يبلّغ المخالفات وفرص التضييق (سقف أعلى من
    /// المقاس = مكسب غير مقفل)، وSuggestTightenedBaseline
    /// يقترح خطًا لا يرتفع أبدًا عن الحالي، وValidateNoLoosening
    /// يرفض أي خط مقترح يرخي سقفًا أو يحذف سقف وحدة أو يسمح
    /// بدورة جديدة — رفع سقف يحتاج مبررًا ومراجعة خارج الأداة.
    /// </summary>
    public static class CodeHealthRatchet
    {
        public static RatchetResultDto Evaluate(
            CodeHealthReportDto report, RatchetBaselineDto baseline)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (baseline == null)
                throw new ArgumentNullException(nameof(baseline));
            var violations = new List<RatchetViolationDto>();
            var opportunities = new List<string>();

            Check(violations, opportunities,
                RatchetViolationKind.TotalNetCodeLines, "الإجمالي",
                report.Lines.NetCode, baseline.TotalNetCodeLines);
            foreach (LogicalFileDto f in report.LogicalFiles)
            {
                int ceiling = baseline.MaxLogicalFileNetCodeLines;
                if (baseline.PerLogicalFileCeilings.TryGetValue(
                        f.Key, out int own))
                    ceiling = Math.Min(ceiling, own);
                Check(violations, opportunities,
                    RatchetViolationKind.LogicalFileNetCodeLines, f.Key,
                    f.Lines.NetCode, ceiling, reportOpportunity: false);
            }
            foreach (LogicalClassDto c in report.LogicalClasses)
            {
                int ceiling = baseline.MaxLogicalClassNetCodeLines;
                if (baseline.PerLogicalClassCeilings.TryGetValue(
                        c.FullName, out int own))
                    ceiling = Math.Min(ceiling, own);
                Check(violations, opportunities,
                    RatchetViolationKind.LogicalClassNetCodeLines, c.FullName,
                    c.NetCodeLines, ceiling, reportOpportunity: false);
                Check(violations, opportunities,
                    RatchetViolationKind.FilesPerLogicalClass, c.FullName,
                    c.Files.Count, baseline.MaxFilesPerLogicalClass,
                    reportOpportunity: false);
            }
            // فرص تضييق السقوف العامة للمقاس الفعلي الأقصى.
            Opportunity(opportunities, "أكبر ملف منطقي",
                report.LogicalFiles.Count == 0 ? 0
                    : report.LogicalFiles.Max(f => f.Lines.NetCode),
                baseline.MaxLogicalFileNetCodeLines);
            Opportunity(opportunities, "أكبر كلاس منطقي",
                report.LogicalClasses.Count == 0 ? 0
                    : report.LogicalClasses.Max(c => c.NetCodeLines),
                baseline.MaxLogicalClassNetCodeLines);
            Opportunity(opportunities, "أكثر ملفات لكلاس منطقي",
                report.LogicalClasses.Count == 0 ? 0
                    : report.LogicalClasses.Max(c => c.Files.Count),
                baseline.MaxFilesPerLogicalClass);
            foreach (var kv in baseline.PerLogicalFileCeilings)
            {
                LogicalFileDto? f = report.LogicalFiles
                    .FirstOrDefault(x => x.Key == kv.Key);
                if (f == null)
                    opportunities.Add(
                        $"سقف ملف زال: {kv.Key} — احذفه لقفل المكسب");
                else Opportunity(opportunities, "سقف ملف " + kv.Key,
                    f.Lines.NetCode, kv.Value);
            }
            foreach (var kv in baseline.PerLogicalClassCeilings)
            {
                LogicalClassDto? c = report.LogicalClasses
                    .FirstOrDefault(x => x.FullName == kv.Key);
                if (c == null)
                    opportunities.Add(
                        $"سقف كلاس زال: {kv.Key} — احذفه لقفل المكسب");
                else Opportunity(opportunities, "سقف كلاس " + kv.Key,
                    c.NetCodeLines, kv.Value);
            }

            var allowed = new HashSet<string>(
                baseline.AllowedCycleKeys, StringComparer.Ordinal);
            foreach (CycleDto cycle in report.Cycles)
                if (!allowed.Contains(cycle.Key))
                    violations.Add(new RatchetViolationDto(
                        RatchetViolationKind.CircularDependency, cycle.Key,
                        cycle.Modules.Count, 0,
                        "اعتماد دائري غير مسموح: "
                            + string.Join(" ← ", cycle.Path)));
            var present = new HashSet<string>(
                report.Cycles.Select(c => c.Key), StringComparer.Ordinal);
            foreach (string key in allowed.OrderBy(k => k, StringComparer.Ordinal))
                if (!present.Contains(key))
                    opportunities.Add(
                        $"دورة مسموحة زالت: {key} — احذف سماحها لقفل المكسب");

            return new RatchetResultDto(
                violations
                    .OrderBy(v => v.Kind)
                    .ThenBy(v => v.Key, StringComparer.Ordinal).ToList(),
                opportunities
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(o => o, StringComparer.Ordinal).ToList());
        }

        /// <summary>خط مقترح لا يتجاوز الحالي في أي سقف أبدًا.</summary>
        public static RatchetBaselineDto SuggestTightenedBaseline(
            CodeHealthReportDto report, RatchetBaselineDto current)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (current == null) throw new ArgumentNullException(nameof(current));
            var presentCycles = new HashSet<string>(
                report.Cycles.Select(c => c.Key), StringComparer.Ordinal);
            return new RatchetBaselineDto
            {
                TotalNetCodeLines = Math.Min(
                    current.TotalNetCodeLines, report.Lines.NetCode),
                MaxLogicalFileNetCodeLines = Math.Min(
                    current.MaxLogicalFileNetCodeLines,
                    report.LogicalFiles.Count == 0 ? 0
                        : report.LogicalFiles.Max(f => f.Lines.NetCode)),
                MaxLogicalClassNetCodeLines = Math.Min(
                    current.MaxLogicalClassNetCodeLines,
                    report.LogicalClasses.Count == 0 ? 0
                        : report.LogicalClasses.Max(c => c.NetCodeLines)),
                MaxFilesPerLogicalClass = Math.Min(
                    current.MaxFilesPerLogicalClass,
                    report.LogicalClasses.Count == 0 ? 0
                        : report.LogicalClasses.Max(c => c.Files.Count)),
                AllowedCycleKeys = current.AllowedCycleKeys
                    .Where(presentCycles.Contains)
                    .OrderBy(k => k, StringComparer.Ordinal).ToList(),
                // سقوف الوحدات الزائلة تبقى كما هي: حذفها إرخاء
                // عند ValidateNoLoosening، وحذفها قرار مراجعة.
                PerLogicalFileCeilings = TightenUnits(
                    current.PerLogicalFileCeilings,
                    report.LogicalFiles.Select(
                        f => (f.Key, f.Lines.NetCode))),
                PerLogicalClassCeilings = TightenUnits(
                    current.PerLogicalClassCeilings,
                    report.LogicalClasses.Select(
                        c => (c.FullName, c.NetCodeLines))),
            };
        }

        /// <summary>أي إرخاء في المقترح عن الحالي مخالفة مسماة.</summary>
        public static IReadOnlyList<RatchetViolationDto> ValidateNoLoosening(
            RatchetBaselineDto current, RatchetBaselineDto proposed)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (proposed == null)
                throw new ArgumentNullException(nameof(proposed));
            var violations = new List<RatchetViolationDto>();
            void Scalar(string key, int cur, int prop)
            {
                if (prop > cur)
                    violations.Add(new RatchetViolationDto(
                        RatchetViolationKind.Loosening, key, prop, cur,
                        $"إرخاء سقف {key}: {cur} ← {prop}"));
            }
            Scalar("TotalNetCodeLines",
                current.TotalNetCodeLines, proposed.TotalNetCodeLines);
            Scalar("MaxLogicalFileNetCodeLines",
                current.MaxLogicalFileNetCodeLines,
                proposed.MaxLogicalFileNetCodeLines);
            Scalar("MaxLogicalClassNetCodeLines",
                current.MaxLogicalClassNetCodeLines,
                proposed.MaxLogicalClassNetCodeLines);
            Scalar("MaxFilesPerLogicalClass",
                current.MaxFilesPerLogicalClass,
                proposed.MaxFilesPerLogicalClass);
            void PerUnit(string label,
                IReadOnlyDictionary<string, int> cur,
                IReadOnlyDictionary<string, int> prop)
            {
                foreach (var kv in cur)
                {
                    if (!prop.TryGetValue(kv.Key, out int value))
                        violations.Add(new RatchetViolationDto(
                            RatchetViolationKind.Loosening, kv.Key,
                            int.MaxValue, kv.Value,
                            $"حذف سقف {label} {kv.Key} إرخاء"));
                    else Scalar(label + " " + kv.Key, kv.Value, value);
                }
            }
            PerUnit("ملف", current.PerLogicalFileCeilings,
                proposed.PerLogicalFileCeilings);
            PerUnit("كلاس", current.PerLogicalClassCeilings,
                proposed.PerLogicalClassCeilings);
            var allowedNow = new HashSet<string>(
                current.AllowedCycleKeys, StringComparer.Ordinal);
            foreach (string key in proposed.AllowedCycleKeys)
                if (!allowedNow.Contains(key))
                    violations.Add(new RatchetViolationDto(
                        RatchetViolationKind.Loosening, key, 1, 0,
                        "السماح بدورة جديدة إرخاء: " + key));
            return violations
                .OrderBy(v => v.Key, StringComparer.Ordinal).ToList();
        }

        private static IReadOnlyDictionary<string, int> TightenUnits(
            IReadOnlyDictionary<string, int> current,
            IEnumerable<(string Key, int Actual)> measured)
        {
            var result = new Dictionary<string, int>(
                current, StringComparer.Ordinal);
            foreach ((string key, int actual) in measured)
                result[key] = result.TryGetValue(key, out int own)
                    ? Math.Min(own, actual) : actual;
            return result;
        }

        private static void Check(
            List<RatchetViolationDto> violations,
            List<string> opportunities, RatchetViolationKind kind,
            string key, int actual, int ceiling,
            bool reportOpportunity = true)
        {
            if (actual > ceiling)
                violations.Add(new RatchetViolationDto(kind, key, actual,
                    ceiling,
                    $"{key}: الحالي {actual} تجاوز السقف {ceiling} "
                    + $"بـ{actual - ceiling}. لا ترفع السقف؛ قلّل أو انقل."));
            else if (reportOpportunity)
                Opportunity(opportunities, key, actual, ceiling);
        }

        private static void Opportunity(
            List<string> opportunities, string label, int actual, int ceiling)
        {
            if (ceiling != int.MaxValue && actual < ceiling)
                opportunities.Add(
                    $"{label}: المقاس {actual} دون السقف {ceiling} "
                    + "— ضيّق السقف لقفل المكسب");
        }
    }
}
