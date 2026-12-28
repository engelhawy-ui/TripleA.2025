using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services.Plan4.CodeHealth
{
    /// <summary>
    /// خريطة اعتماد المديولات وكشف الدائري منها.
    /// البناء من المصدر: نوع مُعلن في مديول ومرجَع بالاسم في
    /// ملف مديول آخر = حافة بوزن عدد المراجع (على النص
    /// المُطهَّر فلا مراجع وهمية من تعليق/نص). الاسم المُعلن
    /// في أكثر من مديول غامض فيُتخطى بدل تخمين وجهته.
    /// الكشف: مكوّنات مترابطة بقوة (Kosaraju)؛ حجم &gt; 1 دورة،
    /// وحافة ذاتية دورة وحدها. الناتج مرتب حتميًا بلا اعتماد
    /// على ترتيب المدخل، ومع كل دورة مسار فعلي يعود لبدايته.
    /// </summary>
    public static class ModuleDependencyMap
    {
        public static IReadOnlyList<ModuleDependencyDto> Build(
            IReadOnlyList<SourceFileDto> files) =>
            Build(LogicalUnitMeasurer.Parse(files));

        internal static IReadOnlyList<ModuleDependencyDto> Build(
            IReadOnlyList<LogicalUnitMeasurer.ParsedFile> parsed)
        {
            var owners = new Dictionary<string, HashSet<string>>(
                StringComparer.Ordinal);
            foreach (var f in parsed)
                foreach (var t in f.Types)
                {
                    if (!owners.TryGetValue(t.Name, out var set))
                        owners[t.Name] = set =
                            new HashSet<string>(StringComparer.Ordinal);
                    set.Add(f.Module);
                }
            var unambiguous = owners
                .Where(kv => kv.Value.Count == 1)
                .ToDictionary(kv => kv.Key, kv => kv.Value.Single(),
                    StringComparer.Ordinal);

            var weights = new Dictionary<(string, string), int>();
            foreach (var f in parsed)
                foreach (Match m in Regex.Matches(
                    f.Sanitized, @"[A-Za-z_][A-Za-z0-9_]*"))
                {
                    if (!unambiguous.TryGetValue(m.Value, out var to)
                        || to == f.Module)
                        continue;
                    var key = (f.Module, to);
                    weights[key] = weights.TryGetValue(key, out int w)
                        ? w + 1 : 1;
                }
            return weights
                .Select(kv => new ModuleDependencyDto(
                    kv.Key.Item1, kv.Key.Item2, kv.Value))
                .OrderBy(d => d.FromModule, StringComparer.Ordinal)
                .ThenBy(d => d.ToModule, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>دمج الحواف المكررة بجمع الوزن، مع تحقق صارم.</summary>
        public static IReadOnlyList<ModuleDependencyDto> Merge(
            IEnumerable<ModuleDependencyDto> dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            var weights = new Dictionary<(string, string), int>();
            foreach (ModuleDependencyDto d in dependencies)
            {
                if (d == null
                    || string.IsNullOrWhiteSpace(d.FromModule)
                    || string.IsNullOrWhiteSpace(d.ToModule))
                    throw new ArgumentException(
                        "حافة اعتماد بمديول فارغ", nameof(dependencies));
                if (d.Weight <= 0)
                    throw new ArgumentOutOfRangeException(
                        nameof(dependencies), "وزن الحافة يجب أن يكون موجبًا");
                var key = (d.FromModule.Trim(), d.ToModule.Trim());
                weights[key] = weights.TryGetValue(key, out int w)
                    ? w + d.Weight : d.Weight;
            }
            return weights
                .Select(kv => new ModuleDependencyDto(
                    kv.Key.Item1, kv.Key.Item2, kv.Value))
                .OrderBy(d => d.FromModule, StringComparer.Ordinal)
                .ThenBy(d => d.ToModule, StringComparer.Ordinal)
                .ToList();
        }
    }

    public static class CircularDependencyDetector
    {
        public static IReadOnlyList<CycleDto> FindCycles(
            IEnumerable<ModuleDependencyDto> dependencies)
        {
            IReadOnlyList<ModuleDependencyDto> edges =
                ModuleDependencyMap.Merge(dependencies);
            var nodes = edges
                .SelectMany(d => new[] { d.FromModule, d.ToModule })
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal).ToList();
            var adj = nodes.ToDictionary(n => n,
                n => edges.Where(d => d.FromModule == n)
                    .Select(d => d.ToModule)
                    .OrderBy(t => t, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
            var rev = nodes.ToDictionary(n => n,
                n => edges.Where(d => d.ToModule == n)
                    .Select(d => d.FromModule)
                    .OrderBy(t => t, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
            var selfLoops = new HashSet<string>(
                edges.Where(d => d.FromModule == d.ToModule)
                    .Select(d => d.FromModule), StringComparer.Ordinal);

            // Kosaraju: ترتيب إنهاء ثم تجميع على المعكوس.
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var finish = new List<string>();
            foreach (string start in nodes)
            {
                if (!visited.Add(start)) continue;
                var stack = new Stack<(string Node, int Next)>();
                stack.Push((start, 0));
                while (stack.Count > 0)
                {
                    var (node, next) = stack.Pop();
                    if (next < adj[node].Count)
                    {
                        stack.Push((node, next + 1));
                        string child = adj[node][next];
                        if (visited.Add(child)) stack.Push((child, 0));
                    }
                    else finish.Add(node);
                }
            }

            var assigned = new HashSet<string>(StringComparer.Ordinal);
            var cycles = new List<CycleDto>();
            for (int i = finish.Count - 1; i >= 0; i--)
            {
                string start = finish[i];
                if (!assigned.Add(start)) continue;
                var component = new List<string> { start };
                var stack = new Stack<string>();
                stack.Push(start);
                while (stack.Count > 0)
                {
                    string node = stack.Pop();
                    foreach (string prev in rev[node])
                        if (assigned.Add(prev))
                        {
                            component.Add(prev);
                            stack.Push(prev);
                        }
                }
                component.Sort(StringComparer.Ordinal);
                if (component.Count > 1)
                    cycles.Add(new CycleDto(component,
                        ConcretePath(component, adj), false));
                else if (selfLoops.Contains(component[0]))
                    cycles.Add(new CycleDto(component,
                        new[] { component[0], component[0] }, true));
            }
            return cycles.OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
        }

        /// <summary>مسار فعلي من أصغر مديول في المكوّن عودةً إليه.</summary>
        private static IReadOnlyList<string> ConcretePath(
            List<string> component,
            Dictionary<string, List<string>> adj)
        {
            var inComponent = new HashSet<string>(
                component, StringComparer.Ordinal);
            string start = component[0];
            var path = new List<string> { start };
            var onPath = new HashSet<string>(StringComparer.Ordinal) { start };

            bool Dfs(string node)
            {
                foreach (string next in adj[node])
                {
                    if (!inComponent.Contains(next)) continue;
                    if (next == start && path.Count > 1)
                    {
                        path.Add(start);
                        return true;
                    }
                    if (!onPath.Add(next)) continue;
                    path.Add(next);
                    if (Dfs(next)) return true;
                    path.RemoveAt(path.Count - 1);
                    onPath.Remove(next);
                }
                return false;
            }

            // مكوّن مترابط بقوة بحجم > 1 فيه حتمًا دورة عبر start.
            Dfs(start);
            return path;
        }
    }
}
