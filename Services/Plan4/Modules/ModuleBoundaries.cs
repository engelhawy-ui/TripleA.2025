using System.Reflection;

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>
    /// خطة 4 — موجة 3 (مديولات): حدود المديولات وعقود الواجهات بينها
    /// وكشف الاعتماد الدائري على مستوى الأنواع.
    ///
    /// الفرق عن القائم:
    /// - ModuleRegistry يدير مفاتيح المديولات وتفعيلها لكل مكتب، ولا يعرف
    ///   أنواع الكود أصلًا.
    /// - CodeHealth يبني خريطة اعتماد من نص المصدر على مستوى المديول.
    /// - هنا الحدّ مُعلن بالأنواع: كل مديول يملك بادئات namespace، ولا
    ///   يُصدِّر لغيره إلا عقود واجهات (interfaces) مُسمّاة صراحة، وأي
    ///   مرجع عابر للحدود إلى نوع غير مُصدَّر مخالفة، وأي مرجع إلى عقد
    ///   مديول لم يُعلن الاعتماد عليه مخالفة أخرى.
    ///
    /// الدائرية تُكشف على رسم الأنواع نفسه (مكوّنات مترابطة بقوة)، لا على
    /// أسماء المديولات: مديولان يتبادلان عقود الواجهات فقط لا يصنعان دورة
    /// أنواع لأن الواجهة لا تعتمد على التنفيذ، بينما تنفيذان يشير كلٌّ
    /// منهما إلى الآخر دورة صريحة بمسار فعلي يعود لبدايته.
    ///
    /// نطاق الفحص: توقيعات الأنواع المُعلنة (أساس/واجهات/منشئات/دوال/
    /// خصائص/حقول/أحداث ووسائطها العامة). أجسام الدوال لا تُمسح هنا؛
    /// من يحتاجها يغذّي المحلّل بحوافّ من تحليل IL أو مصدر لاحقًا عبر
    /// TypeDependencyEdge مباشرة. الأنواع خارج كل البادئات المُعلنة
    /// تُعامل خارجية (BCL/طرف ثالث) وتُتجاهل؛ لفرض حدّ على مديول يجب
    /// إعلان بادئته. تعريفات نقية (BCL فقط): لا قاعدة بيانات ولا واجهة
    /// ولا ربط بأي قسم قائم.
    /// </summary>

    /// <summary>
    /// حدّ مديول واحد: مفتاحه، بادئات الـ namespace التي يملكها، عقود
    /// الواجهات التي يُصدِّرها لغيره، والمديولات التي يُعلن الاعتماد
    /// عليها. كل ما داخل البادئات وغير مُصدَّر عقدًا فهو داخلي، ولو كان
    /// public في الكود؛ التصدير قرار مُعلن هنا لا نتيجة مستوى الوصول.
    /// غير قابل للتعديل بعد الإنشاء (نسخ دفاعية).
    /// </summary>
    public sealed class ModuleBoundary
    {
        private readonly HashSet<string> _contractTypeNames;

        public ModuleBoundary(
            string moduleKey,
            IEnumerable<string> namespacePrefixes,
            IEnumerable<string>? contractTypeNames = null,
            IEnumerable<string>? allowedDependencies = null)
        {
            ModuleKey = ModuleKeyRules.Normalize(moduleKey, nameof(moduleKey));
            if (ModuleKey.Contains('.'))
                throw new ArgumentException(
                    $"مفتاح المديول بلا نقاط: '{moduleKey}'.", nameof(moduleKey));

            if (namespacePrefixes is null)
                throw new ArgumentNullException(nameof(namespacePrefixes));
            NamespacePrefixes = namespacePrefixes
                .Select(p => NormalizePrefix(p, nameof(namespacePrefixes)))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            if (NamespacePrefixes.Count == 0)
                throw new ArgumentException(
                    "حدّ المديول يحتاج بادئة namespace واحدة على الأقل.",
                    nameof(namespacePrefixes));

            var contracts = (contractTypeNames ?? Enumerable.Empty<string>())
                .Select(name => RequireTypeName(name, nameof(contractTypeNames)))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            foreach (var contract in contracts)
                if (!OwnsType(contract))
                    throw new ArgumentException(
                        $"العقد '{contract}' خارج بادئات مديول '{ModuleKey}': " +
                        "لا يُصدِّر مديول إلا واجهات يملكها.",
                        nameof(contractTypeNames));
            ContractTypeNames = contracts;
            _contractTypeNames = new HashSet<string>(contracts, StringComparer.Ordinal);

            AllowedDependencies = (allowedDependencies ?? Enumerable.Empty<string>())
                .Select(d => ModuleKeyRules.Normalize(d, nameof(allowedDependencies)))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(d => d, StringComparer.Ordinal)
                .ToArray();
            if (AllowedDependencies.Any(d => d.Contains('.')))
                throw new ArgumentException(
                    "الاعتماد المُعلن مفتاح مديول بلا نقاط.",
                    nameof(allowedDependencies));
            if (AllowedDependencies.Contains(ModuleKey, StringComparer.Ordinal))
                throw new ArgumentException(
                    $"المديول '{ModuleKey}' لا يعلن اعتمادًا على نفسه.",
                    nameof(allowedDependencies));
        }

        /// <summary>
        /// بناء الحدّ من أنواع حقيقية: يتحقق أن كل عقد واجهة فعلًا
        /// (interface) ظاهرة (public) داخل بادئات المديول، لا مجرد اسم
        /// مكتوب. هذا هو الطريق المفضّل؛ البناء بالأسماء للحوافّ
        /// الاصطناعية والاختبارات.
        /// </summary>
        public static ModuleBoundary FromTypes(
            string moduleKey,
            IEnumerable<string> namespacePrefixes,
            IEnumerable<Type> contractTypes,
            IEnumerable<string>? allowedDependencies = null)
        {
            if (contractTypes is null)
                throw new ArgumentNullException(nameof(contractTypes));
            var names = new List<string>();
            foreach (var type in contractTypes)
            {
                if (type is null)
                    throw new ArgumentException(
                        "قائمة العقود لا تقبل عناصر فارغة (null).",
                        nameof(contractTypes));
                if (!type.IsInterface)
                    throw new ArgumentException(
                        $"العقد '{TypeDependencyScanner.NameOf(type)}' ليس واجهة: " +
                        "عقود ما بين المديولات واجهات فقط، لا أصناف تنفيذ.",
                        nameof(contractTypes));
                if (!type.IsVisible)
                    throw new ArgumentException(
                        $"العقد '{TypeDependencyScanner.NameOf(type)}' غير ظاهر (public): " +
                        "واجهة داخلية لا تصلح عقدًا عابرًا للحدود.",
                        nameof(contractTypes));
                names.Add(TypeDependencyScanner.NameOf(type));
            }
            return new ModuleBoundary(
                moduleKey, namespacePrefixes, names, allowedDependencies);
        }

        public string ModuleKey { get; }
        public IReadOnlyList<string> NamespacePrefixes { get; }
        /// <summary>أسماء واجهات العقد الكاملة المُصدَّرة لغير هذا المديول.</summary>
        public IReadOnlyList<string> ContractTypeNames { get; }
        /// <summary>مفاتيح مديولات يجوز لهذا المديول مرجع عقودها.</summary>
        public IReadOnlyList<string> AllowedDependencies { get; }

        /// <summary>هل يقع النوع داخل بادئات هذا المديول؟</summary>
        public bool OwnsType(string? fullTypeName)
        {
            if (string.IsNullOrWhiteSpace(fullTypeName)) return false;
            var name = fullTypeName.Trim();
            return NamespacePrefixes.Any(prefix =>
                name.StartsWith(prefix + ".", StringComparison.Ordinal));
        }

        public bool OwnsType(Type type) =>
            type is not null && OwnsType(TypeDependencyScanner.NameOf(type));

        /// <summary>هل النوع عقد واجهة مُصدَّر من هذا المديول؟</summary>
        public bool IsContract(string? fullTypeName) =>
            !string.IsNullOrWhiteSpace(fullTypeName)
            && _contractTypeNames.Contains(fullTypeName.Trim());

        public bool IsContract(Type type) =>
            type is not null && IsContract(TypeDependencyScanner.NameOf(type));

        /// <summary>هل أعلن هذا المديول الاعتماد على مديول آخر؟</summary>
        public bool AllowsDependencyOn(string moduleKey) =>
            AllowedDependencies.Contains(
                ModuleKeyRules.Normalize(moduleKey, nameof(moduleKey)),
                StringComparer.Ordinal);

        private static string NormalizePrefix(string? prefix, string paramName)
        {
            if (string.IsNullOrWhiteSpace(prefix))
                throw new ArgumentException("بادئة namespace فارغة.", paramName);
            var normalized = prefix.Trim().TrimEnd('.');
            foreach (var segment in normalized.Split('.'))
            {
                if (segment.Length == 0
                    || !(char.IsLetter(segment[0]) || segment[0] == '_')
                    || segment.Any(c => !(char.IsLetterOrDigit(c) || c == '_')))
                    throw new ArgumentException(
                        $"بادئة namespace غير صالحة: '{prefix}'. " +
                        "الصورة المطلوبة مقاطع معرفات مفصولة بنقاط مثل " +
                        "'App.Modules.Clients'.", paramName);
            }
            return normalized;
        }

        internal static string RequireTypeName(string? name, string paramName)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("اسم نوع فارغ.", paramName);
            var trimmed = name.Trim();
            if (trimmed.Any(char.IsWhiteSpace))
                throw new ArgumentException(
                    $"اسم نوع غير صالح: '{name}'. المطلوب الاسم الكامل " +
                    "بلا مسافات مثل 'App.Modules.Clients.IClientDirectory'.",
                    paramName);
            return trimmed;
        }
    }

    /// <summary>
    /// حافة اعتماد على مستوى النوع: نوع يشير إلى نوع، واختياريًا العضو
    /// الذي ظهر فيه المرجع. الأسماء كاملة بصورة تعريف النوع (FullName)،
    /// والعام بصورة تعريفه (List`1) لا صورته المركّبة.
    /// </summary>
    public sealed record TypeDependencyEdge
    {
        public TypeDependencyEdge(string fromType, string toType, string? member = null)
        {
            FromType = ModuleBoundary.RequireTypeName(fromType, nameof(fromType));
            ToType = ModuleBoundary.RequireTypeName(toType, nameof(toType));
            Member = string.IsNullOrWhiteSpace(member) ? null : member.Trim();
        }

        public string FromType { get; }
        public string ToType { get; }
        public string? Member { get; }

        public override string ToString() =>
            Member is null
                ? $"{FromType} -> {ToType}"
                : $"{FromType} ({Member}) -> {ToType}";
    }

    /// <summary>نوع مخالفة حدّ اكتشفها المحلّل.</summary>
    public enum ModuleBoundaryViolationKind
    {
        /// <summary>بادئتا مديولين متداخلتان: ملكية الأنواع غامضة.</summary>
        OverlappingNamespace,
        /// <summary>نوع في حافة تملكه حدود أكثر من مديول.</summary>
        AmbiguousTypeOwnership,
        /// <summary>اعتماد مُعلن على مديول غير موجود في مجموعة الحدود.</summary>
        UnknownAllowedDependency,
        /// <summary>مرجع عابر للحدود إلى نوع غير مُصدَّر عقدًا.</summary>
        CrossModuleInternalAccess,
        /// <summary>مرجع إلى عقد مديول لم يُعلن الاعتماد عليه.</summary>
        UndeclaredModuleDependency
    }

    /// <summary>مخالفة واحدة بمديوليها ونوعيها وشرحها.</summary>
    public sealed record ModuleBoundaryViolation(
        ModuleBoundaryViolationKind Kind,
        string? FromModuleKey,
        string? ToModuleKey,
        string? FromType,
        string? ToType,
        string? Member,
        string Message)
    {
        public override string ToString() => $"{Kind}: {Message}";
    }

    /// <summary>
    /// دورة اعتماد على مستوى الأنواع: أنواع المكوّن المترابط مرتبة،
    /// ومسار فعلي يبدأ وينتهي بالنوع نفسه. الحافة الذاتية دورة وحدها.
    /// </summary>
    public sealed record TypeCycle(
        IReadOnlyList<string> Types,
        IReadOnlyList<string> Path,
        bool IsSelfLoop)
    {
        public string Key => string.Join(" -> ", Path);
        public override string ToString() => Key;
    }

    /// <summary>
    /// تقرير فحص الحدود: المخالفات، دورات الأنواع، والحوافّ العابرة
    /// المشروعة (إلى عقود مُعلنة) إثباتًا أن العقد مستعمَل فعلًا.
    /// نظيف = لا مخالفات ولا دورات.
    /// </summary>
    public sealed record ModuleBoundaryReport(
        IReadOnlyList<ModuleBoundaryViolation> Violations,
        IReadOnlyList<TypeCycle> Cycles,
        IReadOnlyList<TypeDependencyEdge> CrossModuleContractEdges,
        int ExaminedEdgeCount)
    {
        public bool IsClean => Violations.Count == 0 && Cycles.Count == 0;
    }

    /// <summary>
    /// محلّل حدود المديولات على حوافّ الأنواع. حتمي: الناتج مرتب ولا
    /// يعتمد على ترتيب المدخل، والحوافّ المكررة تُدمج (يبقى أصغر اسم
    /// عضو) فلا تتكرر المخالفة الواحدة بعدد مواضعها.
    /// </summary>
    public static class ModuleBoundaryAnalyzer
    {
        public static ModuleBoundaryReport Analyze(
            IEnumerable<ModuleBoundary> boundaries,
            IEnumerable<TypeDependencyEdge> edges)
        {
            if (boundaries is null) throw new ArgumentNullException(nameof(boundaries));
            if (edges is null) throw new ArgumentNullException(nameof(edges));

            var modules = boundaries.ToArray();
            if (modules.Any(m => m is null))
                throw new ArgumentException(
                    "قائمة الحدود لا تقبل عناصر فارغة (null).", nameof(boundaries));
            var duplicateKey = modules
                .GroupBy(m => m.ModuleKey, StringComparer.Ordinal)
                .FirstOrDefault(g => g.Count() > 1);
            if (duplicateKey is not null)
                throw new ArgumentException(
                    $"حدّان لنفس المديول '{duplicateKey.Key}': حدّ واحد لكل مديول.",
                    nameof(boundaries));
            modules = modules
                .OrderBy(m => m.ModuleKey, StringComparer.Ordinal).ToArray();
            var knownKeys = new HashSet<string>(
                modules.Select(m => m.ModuleKey), StringComparer.Ordinal);

            var edgeList = edges.ToArray();
            if (edgeList.Any(e => e is null))
                throw new ArgumentException(
                    "قائمة الحوافّ لا تقبل عناصر فارغة (null).", nameof(edges));
            var deduped = edgeList
                .GroupBy(e => (e.FromType, e.ToType))
                .Select(g => g
                    .OrderBy(e => e.Member ?? string.Empty, StringComparer.Ordinal)
                    .First())
                .OrderBy(e => e.FromType, StringComparer.Ordinal)
                .ThenBy(e => e.ToType, StringComparer.Ordinal)
                .ToArray();

            var violations = new List<ModuleBoundaryViolation>();

            // تداخل البادئات بين مديولين يجعل ملكية الأنواع غامضة من الأصل.
            for (var i = 0; i < modules.Length; i++)
                for (var j = i + 1; j < modules.Length; j++)
                    foreach (var left in modules[i].NamespacePrefixes)
                        foreach (var right in modules[j].NamespacePrefixes)
                            if (PrefixesOverlap(left, right))
                                violations.Add(new ModuleBoundaryViolation(
                                    ModuleBoundaryViolationKind.OverlappingNamespace,
                                    modules[i].ModuleKey, modules[j].ModuleKey,
                                    left, right, null,
                                    $"بادئة '{left}' (مديول '{modules[i].ModuleKey}') " +
                                    $"تتداخل مع '{right}' (مديول '{modules[j].ModuleKey}')."));

            foreach (var module in modules)
                foreach (var dependency in module.AllowedDependencies)
                    if (!knownKeys.Contains(dependency))
                        violations.Add(new ModuleBoundaryViolation(
                            ModuleBoundaryViolationKind.UnknownAllowedDependency,
                            module.ModuleKey, dependency, null, null, null,
                            $"المديول '{module.ModuleKey}' يعلن اعتمادًا على " +
                            $"'{dependency}' غير الموجود في مجموعة الحدود."));

            var contractEdges = new List<TypeDependencyEdge>();
            foreach (var edge in deduped)
            {
                var fromOwners = modules.Where(m => m.OwnsType(edge.FromType)).ToArray();
                var toOwners = modules.Where(m => m.OwnsType(edge.ToType)).ToArray();
                // مصدر أو هدف خارج كل الحدود = خارجي (BCL/طرف ثالث) لا يُفحص.
                if (fromOwners.Length == 0 || toOwners.Length == 0) continue;

                if (fromOwners.Length > 1 || toOwners.Length > 1)
                {
                    violations.Add(new ModuleBoundaryViolation(
                        ModuleBoundaryViolationKind.AmbiguousTypeOwnership,
                        fromOwners[0].ModuleKey, toOwners[0].ModuleKey,
                        edge.FromType, edge.ToType, edge.Member,
                        $"الحافة {edge} طرفها مملوك لأكثر من مديول " +
                        $"({string.Join("/", fromOwners.Select(m => m.ModuleKey))} -> " +
                        $"{string.Join("/", toOwners.Select(m => m.ModuleKey))})."));
                    continue;
                }

                var from = fromOwners[0];
                var to = toOwners[0];
                if (from.ModuleKey == to.ModuleKey) continue; // داخل الحدّ: حرّ

                if (!to.IsContract(edge.ToType))
                    violations.Add(new ModuleBoundaryViolation(
                        ModuleBoundaryViolationKind.CrossModuleInternalAccess,
                        from.ModuleKey, to.ModuleKey,
                        edge.FromType, edge.ToType, edge.Member,
                        $"النوع '{edge.FromType}' (مديول '{from.ModuleKey}') يشير إلى " +
                        $"'{edge.ToType}' الداخلي في مديول '{to.ModuleKey}'؛ " +
                        "العبور المشروع عبر عقد واجهة مُصدَّر فقط."));
                else if (!from.AllowsDependencyOn(to.ModuleKey))
                    violations.Add(new ModuleBoundaryViolation(
                        ModuleBoundaryViolationKind.UndeclaredModuleDependency,
                        from.ModuleKey, to.ModuleKey,
                        edge.FromType, edge.ToType, edge.Member,
                        $"النوع '{edge.FromType}' (مديول '{from.ModuleKey}') يستعمل عقد " +
                        $"'{edge.ToType}' من مديول '{to.ModuleKey}' دون إعلان " +
                        "الاعتماد عليه في حدّه."));
                else
                    contractEdges.Add(edge);
            }

            // الدورات على الأنواع المملوكة لحدود مُعلنة فقط؛ الخارجي لا يدخل الرسم.
            var ownedEdges = deduped.Where(e =>
                modules.Any(m => m.OwnsType(e.FromType))
                && modules.Any(m => m.OwnsType(e.ToType)));
            var cycles = FindTypeCycles(ownedEdges);

            var sortedViolations = violations
                .OrderBy(v => v.Kind)
                .ThenBy(v => v.FromModuleKey ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(v => v.ToModuleKey ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(v => v.FromType ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(v => v.ToType ?? string.Empty, StringComparer.Ordinal)
                .ToArray();
            return new ModuleBoundaryReport(
                sortedViolations, cycles, contractEdges, deduped.Length);
        }

        private static bool PrefixesOverlap(string left, string right) =>
            left == right
            || left.StartsWith(right + ".", StringComparison.Ordinal)
            || right.StartsWith(left + ".", StringComparison.Ordinal);

        /// <summary>
        /// دورات الاعتماد على مستوى الأنواع: مكوّنات مترابطة بقوة
        /// (Kosaraju) بحجم أكبر من واحد، والحافة الذاتية دورة وحدها.
        /// مع كل دورة مسار فعلي من أصغر أنواعها عودةً إليه. حتمي الترتيب.
        /// </summary>
        public static IReadOnlyList<TypeCycle> FindTypeCycles(
            IEnumerable<TypeDependencyEdge> edges)
        {
            if (edges is null) throw new ArgumentNullException(nameof(edges));
            var pairs = edges
                .Select(e => e ?? throw new ArgumentException(
                    "قائمة الحوافّ لا تقبل عناصر فارغة (null).", nameof(edges)))
                .Select(e => (e.FromType, e.ToType))
                .Distinct()
                .ToArray();
            var nodes = pairs
                .SelectMany(p => new[] { p.FromType, p.ToType })
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var adjacency = nodes.ToDictionary(
                n => n,
                n => pairs.Where(p => p.FromType == n)
                    .Select(p => p.ToType)
                    .OrderBy(t => t, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
            var reverse = nodes.ToDictionary(
                n => n,
                n => pairs.Where(p => p.ToType == n)
                    .Select(p => p.FromType)
                    .OrderBy(t => t, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
            var selfLoops = new HashSet<string>(
                pairs.Where(p => p.FromType == p.ToType).Select(p => p.FromType),
                StringComparer.Ordinal);

            // Kosaraju: ترتيب إنهاء على الرسم ثم تجميع على المعكوس.
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var finishOrder = new List<string>();
            foreach (var start in nodes)
            {
                if (!visited.Add(start)) continue;
                var stack = new Stack<(string Node, int Next)>();
                stack.Push((start, 0));
                while (stack.Count > 0)
                {
                    var (node, next) = stack.Pop();
                    if (next < adjacency[node].Count)
                    {
                        stack.Push((node, next + 1));
                        var child = adjacency[node][next];
                        if (visited.Add(child)) stack.Push((child, 0));
                    }
                    else finishOrder.Add(node);
                }
            }

            var assigned = new HashSet<string>(StringComparer.Ordinal);
            var cycles = new List<TypeCycle>();
            for (var i = finishOrder.Count - 1; i >= 0; i--)
            {
                var start = finishOrder[i];
                if (!assigned.Add(start)) continue;
                var component = new List<string> { start };
                var stack = new Stack<string>();
                stack.Push(start);
                while (stack.Count > 0)
                {
                    var node = stack.Pop();
                    foreach (var previous in reverse[node])
                        if (assigned.Add(previous))
                        {
                            component.Add(previous);
                            stack.Push(previous);
                        }
                }
                component.Sort(StringComparer.Ordinal);
                if (component.Count > 1)
                    cycles.Add(new TypeCycle(
                        component, ConcretePath(component, adjacency), false));
                else if (selfLoops.Contains(component[0]))
                    cycles.Add(new TypeCycle(
                        component, new[] { component[0], component[0] }, true));
            }
            return cycles
                .OrderBy(c => c.Types[0], StringComparer.Ordinal)
                .ThenBy(c => c.Types.Count)
                .ToArray();
        }

        /// <summary>مسار فعلي من أصغر نوع في المكوّن عودةً إليه (بحث عمقي تكراري بلا recursion).</summary>
        private static IReadOnlyList<string> ConcretePath(
            List<string> component, Dictionary<string, List<string>> adjacency)
        {
            var inComponent = new HashSet<string>(component, StringComparer.Ordinal);
            var start = component[0];
            var parent = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [start] = null
            };
            var stack = new Stack<string>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                foreach (var next in adjacency[node])
                {
                    if (!inComponent.Contains(next)) continue;
                    if (next == start && node != start)
                    {
                        var path = new List<string>();
                        for (string? current = node; current is not null;
                             current = parent[current])
                            path.Add(current);
                        path.Reverse();
                        path.Add(start);
                        return path;
                    }
                    if (!parent.ContainsKey(next))
                    {
                        parent[next] = node;
                        stack.Push(next);
                    }
                }
            }
            // مكوّن مترابط بقوة بحجم أكبر من واحد فيه حتمًا عودة إلى بدايته.
            return new[] { start, start };
        }
    }

    /// <summary>
    /// استخراج حوافّ الاعتماد من توقيعات أنواع حقيقية بالانعكاس:
    /// النوع الأساس والواجهات المنفَّذة وقيود الوسائط العامة ومعاملات
    /// المنشئات والدوال المُعلنة وعوائدها وأنواع الخصائص والحقول
    /// والأحداث، مع فكّ المصفوفات والمراجع والوسائط العامة المركّبة
    /// (List&lt;IContract&gt; حافة إلى IContract أيضًا). الإشارة الذاتية
    /// (دالة تعيد نوعها) ليست اعتمادًا فتُستبعد. أجسام الدوال خارج
    /// النطاق كما في رأس الملف.
    /// </summary>
    public static class TypeDependencyScanner
    {
        private const BindingFlags DeclaredMembers =
            BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.DeclaredOnly;

        /// <summary>الاسم الكامل بصورة تعريف النوع (العام بلا تركيب).</summary>
        public static string NameOf(Type type)
        {
            if (type is null) throw new ArgumentNullException(nameof(type));
            var unwrapped = UnwrapElement(type);
            var definition = unwrapped.IsGenericType && !unwrapped.IsGenericTypeDefinition
                ? unwrapped.GetGenericTypeDefinition()
                : unwrapped;
            return definition.FullName ?? definition.Name;
        }

        public static IReadOnlyList<TypeDependencyEdge> ExtractEdges(
            IEnumerable<Type> types)
        {
            if (types is null) throw new ArgumentNullException(nameof(types));
            var found = new HashSet<(string From, string To, string Member)>();
            foreach (var type in types)
            {
                if (type is null)
                    throw new ArgumentException(
                        "قائمة الأنواع لا تقبل عناصر فارغة (null).", nameof(types));
                var source = UnwrapElement(type);
                if (source.IsGenericParameter) continue;
                var from = NameOf(source);

                void Add(Type? referenced, string member)
                {
                    foreach (var name in ReferencedNames(referenced))
                        if (name != from)
                            found.Add((from, name, member));
                }

                Add(source.BaseType, "BaseType");
                foreach (var implemented in source.GetInterfaces())
                    Add(implemented, "Interface");
                if (source.IsGenericTypeDefinition)
                    foreach (var parameter in source.GetGenericArguments())
                        foreach (var constraint in parameter.GetGenericParameterConstraints())
                            Add(constraint, "GenericConstraint");
                foreach (var constructor in source.GetConstructors(DeclaredMembers))
                    foreach (var parameter in constructor.GetParameters())
                        Add(parameter.ParameterType, "Constructor");
                foreach (var method in source.GetMethods(DeclaredMembers))
                {
                    Add(method.ReturnType, "Method:" + method.Name);
                    foreach (var parameter in method.GetParameters())
                        Add(parameter.ParameterType, "Method:" + method.Name);
                }
                foreach (var property in source.GetProperties(DeclaredMembers))
                {
                    Add(property.PropertyType, "Property:" + property.Name);
                    foreach (var index in property.GetIndexParameters())
                        Add(index.ParameterType, "Property:" + property.Name);
                }
                foreach (var field in source.GetFields(DeclaredMembers))
                    Add(field.FieldType, "Field:" + field.Name);
                foreach (var evt in source.GetEvents(DeclaredMembers))
                    Add(evt.EventHandlerType, "Event:" + evt.Name);
            }
            return found
                .Select(f => new TypeDependencyEdge(f.From, f.To, f.Member))
                .OrderBy(e => e.FromType, StringComparer.Ordinal)
                .ThenBy(e => e.ToType, StringComparer.Ordinal)
                .ThenBy(e => e.Member ?? string.Empty, StringComparer.Ordinal)
                .ToArray();
        }

        private static Type UnwrapElement(Type type)
        {
            var current = type;
            while (current.HasElementType && current.GetElementType() is { } element)
                current = element;
            return current;
        }

        /// <summary>النوع نفسه ووسائطه العامة مركّبةً، بلا void ولا وسائط عامة مجردة.</summary>
        private static IEnumerable<string> ReferencedNames(Type? type)
        {
            if (type is null) yield break;
            var unwrapped = UnwrapElement(type);
            if (unwrapped == typeof(void) || unwrapped.IsGenericParameter)
                yield break;
            yield return NameOf(unwrapped);
            if (unwrapped.IsGenericType && !unwrapped.IsGenericTypeDefinition)
                foreach (var argument in unwrapped.GetGenericArguments())
                    foreach (var name in ReferencedNames(argument))
                        yield return name;
        }
    }
}
