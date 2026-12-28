
namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>نوع تعارض مفتاح اكتشفه السجلّ عند تسجيل مديول.</summary>
    public enum ModuleConflictKind
    {
        ModuleKey,          // مفتاح مديول مسجل أصلًا
        RouteKey,           // مفتاح مسار مكرر (داخل المديول أو مع مديول آخر)
        RoutePath,          // مسار تنقّل واحد يعلنه مديولان
        PermissionKey,      // مفتاح صلاحية مكرر
        SearchKey,          // مفتاح مصدر بحث مكرر
        SearchRouteMissing  // مصدر بحث يفتح مسارًا ليس من مديوله
    }

    /// <summary>تعارض واحد: المفتاح المتنازع عليه ومن يملكه ومن حاول أخذه.</summary>
    public sealed record ModuleConflict(
        ModuleConflictKind Kind, string Key, string OwnerModuleKey, string AttemptedByModuleKey)
    {
        public override string ToString() =>
            $"{Kind}: '{Key}' يملكه '{OwnerModuleKey}' وحاول '{AttemptedByModuleKey}' تسجيله.";
    }

    /// <summary>نتيجة محاولة تسجيل: نجاح، أو قائمة التعارضات كاملة بلا تسجيل جزئي.</summary>
    public sealed record ModuleRegistrationResult(
        bool Success, string ModuleKey, IReadOnlyList<ModuleConflict> Conflicts);

    /// <summary>يُرمى من Register عند أي تعارض؛ يحمل التعارضات كلها.</summary>
    public sealed class ModuleConflictException : InvalidOperationException
    {
        public ModuleConflictException(IReadOnlyList<ModuleConflict> conflicts)
            : base("تعارض مفاتيح مديولات: " + string.Join(" | ", conflicts))
        {
            Conflicts = conflicts;
        }

        public IReadOnlyList<ModuleConflict> Conflicts { get; }
    }

    /// <summary>سبب رفض تفعيل/تعطيل مديول لمكتب.</summary>
    public enum ModuleEnablementError
    {
        UnknownModule,
        CoreModuleCannotBeDisabled,
        DependencyNotRegistered,
        DependencyNotEnabled,
        DependencyCycle,
        HasEnabledDependents
    }

    /// <summary>نتيجة تفعيل/تعطيل: عند الرفض تبقى الحالة كما هي دون تغيير.</summary>
    public sealed record ModuleEnablementResult(
        bool Success,
        string OfficeId,
        string ModuleKey,
        bool Enabled,
        IReadOnlyList<(ModuleEnablementError Error, string RelatedModuleKey)> Problems);

    /// <summary>مسار مع مديوله المالك، كما يراه مكتب بعينه.</summary>
    public sealed record ResolvedModuleRoute(string ModuleKey, ModuleRoute Route);

    /// <summary>صلاحية مع مديولها المالك.</summary>
    public sealed record ResolvedModulePermission(string ModuleKey, ModulePermission Permission);

    /// <summary>مصدر بحث مع مديوله المالك.</summary>
    public sealed record ResolvedModuleSearchProvider(string ModuleKey, ModuleSearchProvider Provider);

    /// <summary>
    /// سجلّ مديولات الـ Modular Monolith.
    ///
    /// - التسجيل ذرّي: أي تعارض مفتاح (مديول/مسار/مسار تنقّل/صلاحية/بحث)
    ///   يرفض المديول كله ولا يحجز أي مفتاح منه، فيمكن إصلاحه وإعادة تسجيله.
    /// - التفعيل لكل مكتب على حدة: اختيار صريح لكل مكتب، وإلا EnabledByDefault.
    ///   الأساسي (IsCore) مفعّل دائمًا. التفعيل يشترط تبعيات مسجلة ومفعّلة
    ///   لنفس المكتب وبلا دورة؛ التعطيل يُرفض ما دام معتمِد مفعّل يعتمد عليه.
    /// - الاستعلامات (مسارات/صلاحيات/بحث) ترجع ما يعلنه المفعّل فقط لمكتب بعينه.
    /// - حالة المكتب تُصدَّر/تُستورد قاموسًا بسيطًا ليحفظها المستدعي أين شاء؛
    ///   السجلّ نفسه لا يلمس قرصًا ولا قاعدة بيانات.
    /// آمن للخيوط المتعددة (قفل واحد حول كل عملية).
    /// </summary>
    public sealed class ModuleRegistry
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, ModuleDefinition> _modules = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _routeOwners = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _pathOwners = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _permissionOwners = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _searchOwners = new(StringComparer.Ordinal);
        // اختيارات صريحة فقط: مكتب -> (مديول -> مفعّل؟). غياب الاختيار = الافتراضي.
        private readonly Dictionary<string, Dictionary<string, bool>> _officeChoices =
            new(StringComparer.OrdinalIgnoreCase);

        // ---------- التسجيل وكشف التعارض ----------

        /// <summary>يسجل مديولًا أو يرمي ModuleConflictException بكل التعارضات.</summary>
        public void Register(ModuleDefinition module)
        {
            var result = TryRegister(module);
            if (!result.Success) throw new ModuleConflictException(result.Conflicts);
        }

        /// <summary>محاولة تسجيل ذرّية: عند أي تعارض لا يُسجَّل شيء.</summary>
        public ModuleRegistrationResult TryRegister(ModuleDefinition module)
        {
            if (module is null) throw new ArgumentNullException(nameof(module));
            lock (_gate)
            {
                var conflicts = new List<ModuleConflict>();
                if (_modules.ContainsKey(module.Key))
                    conflicts.Add(new ModuleConflict(
                        ModuleConflictKind.ModuleKey, module.Key, module.Key, module.Key));

                CollectConflicts(module, module.Routes.Select(r => r.Key),
                    _routeOwners, ModuleConflictKind.RouteKey, conflicts);
                CollectConflicts(module, module.Routes.Select(r => r.Path),
                    _pathOwners, ModuleConflictKind.RoutePath, conflicts);
                CollectConflicts(module, module.Permissions.Select(p => p.Key),
                    _permissionOwners, ModuleConflictKind.PermissionKey, conflicts);
                CollectConflicts(module, module.SearchProviders.Select(s => s.Key),
                    _searchOwners, ModuleConflictKind.SearchKey, conflicts);

                // مصدر البحث يفتح مسارًا من مديوله نفسه حصرًا، حتى لا ينكسر
                // البحث عند تعطيل مديول آخر يملك المسار.
                var ownRouteKeys = new HashSet<string>(
                    module.Routes.Select(r => r.Key), StringComparer.Ordinal);
                foreach (var provider in module.SearchProviders)
                    if (!ownRouteKeys.Contains(provider.RouteKey))
                        conflicts.Add(new ModuleConflict(
                            ModuleConflictKind.SearchRouteMissing,
                            provider.RouteKey, module.Key, module.Key));

                if (conflicts.Count > 0)
                    return new ModuleRegistrationResult(false, module.Key, conflicts);

                _modules.Add(module.Key, module);
                foreach (var r in module.Routes)
                {
                    _routeOwners.Add(r.Key, module.Key);
                    _pathOwners.Add(r.Path, module.Key);
                }
                foreach (var p in module.Permissions) _permissionOwners.Add(p.Key, module.Key);
                foreach (var s in module.SearchProviders) _searchOwners.Add(s.Key, module.Key);
                return new ModuleRegistrationResult(true, module.Key, Array.Empty<ModuleConflict>());
            }
        }

        private static void CollectConflicts(
            ModuleDefinition module, IEnumerable<string> keys,
            Dictionary<string, string> owners, ModuleConflictKind kind,
            List<ModuleConflict> conflicts)
        {
            var seenInModule = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (!seenInModule.Add(key))
                    conflicts.Add(new ModuleConflict(kind, key, module.Key, module.Key));
                else if (owners.TryGetValue(key, out var owner))
                    conflicts.Add(new ModuleConflict(kind, key, owner, module.Key));
            }
        }

        public IReadOnlyList<ModuleDefinition> Modules
        {
            get
            {
                lock (_gate)
                    return _modules.Values.OrderBy(m => m.Key, StringComparer.Ordinal).ToArray();
            }
        }

        public bool TryGetModule(string moduleKey, out ModuleDefinition? module)
        {
            var key = ModuleKeyRules.Normalize(moduleKey, nameof(moduleKey));
            lock (_gate) return _modules.TryGetValue(key, out module);
        }

        // ---------- التفعيل لكل مكتب ----------

        private static string RequireOfficeId(string officeId)
        {
            if (string.IsNullOrWhiteSpace(officeId))
                throw new ArgumentException("معرّف المكتب مطلوب غير فارغ.", nameof(officeId));
            return officeId.Trim();
        }

        private bool IsEnabledLocked(string officeId, ModuleDefinition module)
        {
            if (module.IsCore) return true;
            if (_officeChoices.TryGetValue(officeId, out var choices)
                && choices.TryGetValue(module.Key, out var enabled))
                return enabled;
            return module.EnabledByDefault;
        }

        public bool IsEnabled(string officeId, string moduleKey)
        {
            var office = RequireOfficeId(officeId);
            var key = ModuleKeyRules.Normalize(moduleKey, nameof(moduleKey));
            lock (_gate)
                return _modules.TryGetValue(key, out var module)
                       && IsEnabledLocked(office, module);
        }

        public IReadOnlyList<ModuleDefinition> GetEnabledModules(string officeId)
        {
            var office = RequireOfficeId(officeId);
            lock (_gate)
                return _modules.Values
                    .Where(m => IsEnabledLocked(office, m))
                    .OrderBy(m => m.Key, StringComparer.Ordinal)
                    .ToArray();
        }

        /// <summary>
        /// يفعّل أو يعطّل مديولًا لمكتب واحد. الرفض لا يغيّر شيئًا ويشرح السبب:
        /// تبعية غير مسجلة/غير مفعّلة/دورة تبعيات عند التفعيل، ومديول أساسي
        /// أو معتمِدون مفعّلون عند التعطيل.
        /// </summary>
        public ModuleEnablementResult SetEnabled(string officeId, string moduleKey, bool enabled)
        {
            var office = RequireOfficeId(officeId);
            var key = ModuleKeyRules.Normalize(moduleKey, nameof(moduleKey));
            lock (_gate)
            {
                var problems = new List<(ModuleEnablementError, string)>();
                if (!_modules.TryGetValue(key, out var module))
                {
                    problems.Add((ModuleEnablementError.UnknownModule, key));
                    return new ModuleEnablementResult(false, office, key, enabled, problems);
                }

                if (enabled)
                {
                    foreach (var dep in module.Dependencies)
                    {
                        if (!_modules.TryGetValue(dep, out var depModule))
                            problems.Add((ModuleEnablementError.DependencyNotRegistered, dep));
                        else if (!IsEnabledLocked(office, depModule))
                            problems.Add((ModuleEnablementError.DependencyNotEnabled, dep));
                    }
                    if (FindCycleLocked(key) is { } cycleMember)
                        problems.Add((ModuleEnablementError.DependencyCycle, cycleMember));
                }
                else
                {
                    if (module.IsCore)
                        problems.Add((ModuleEnablementError.CoreModuleCannotBeDisabled, key));
                    foreach (var other in _modules.Values)
                        if (other.Key != key
                            && other.Dependencies.Contains(key, StringComparer.Ordinal)
                            && IsEnabledLocked(office, other))
                            problems.Add((ModuleEnablementError.HasEnabledDependents, other.Key));
                }

                if (problems.Count > 0)
                    return new ModuleEnablementResult(false, office, key, enabled, problems);

                if (!_officeChoices.TryGetValue(office, out var choices))
                    _officeChoices[office] = choices = new Dictionary<string, bool>(StringComparer.Ordinal);
                choices[key] = enabled;
                return new ModuleEnablementResult(true, office, key, enabled, problems);
            }
        }

        /// <summary>يرجع عضوًا في دورة تبعيات تبدأ من المديول، أو null إن لا دورة.</summary>
        private string? FindCycleLocked(string startKey)
        {
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var done = new HashSet<string>(StringComparer.Ordinal);

            string? Visit(string key)
            {
                if (done.Contains(key)) return null;
                if (!visiting.Add(key)) return key;
                if (_modules.TryGetValue(key, out var module))
                    foreach (var dep in module.Dependencies)
                        if (Visit(dep) is { } hit) return hit;
                visiting.Remove(key);
                done.Add(key);
                return null;
            }

            return Visit(startKey);
        }

        // ---------- حالة المكتب: تصدير/استيراد للحفظ الخارجي ----------

        /// <summary>الاختيارات الصريحة لمكتب (مديول -> مفعّل؟) لحفظها خارج السجلّ.</summary>
        public IReadOnlyDictionary<string, bool> ExportOfficeState(string officeId)
        {
            var office = RequireOfficeId(officeId);
            lock (_gate)
                return _officeChoices.TryGetValue(office, out var choices)
                    ? new Dictionary<string, bool>(choices, StringComparer.Ordinal)
                    : new Dictionary<string, bool>(StringComparer.Ordinal);
        }

        /// <summary>
        /// يستورد حالة مكتب ذرّيًا: مفتاح غير مسجل أو تعطيل أساسي أو تفعيل
        /// بتبعية معطّلة/غائبة يرفض الاستيراد كله ويبقي الحالة السابقة.
        /// </summary>
        public ModuleEnablementResult ImportOfficeState(
            string officeId, IReadOnlyDictionary<string, bool> state)
        {
            var office = RequireOfficeId(officeId);
            if (state is null) throw new ArgumentNullException(nameof(state));
            lock (_gate)
            {
                var problems = new List<(ModuleEnablementError, string)>();
                var normalized = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var pair in state)
                {
                    var key = ModuleKeyRules.Normalize(pair.Key, nameof(state));
                    if (!_modules.TryGetValue(key, out var module))
                        problems.Add((ModuleEnablementError.UnknownModule, key));
                    else if (module.IsCore && !pair.Value)
                        problems.Add((ModuleEnablementError.CoreModuleCannotBeDisabled, key));
                    else
                        normalized[key] = pair.Value;
                }

                if (problems.Count == 0)
                {
                    bool EffectiveEnabled(ModuleDefinition m) =>
                        m.IsCore || (normalized.TryGetValue(m.Key, out var v) ? v : m.EnabledByDefault);
                    foreach (var module in _modules.Values.Where(EffectiveEnabled))
                        foreach (var dep in module.Dependencies)
                        {
                            if (!_modules.TryGetValue(dep, out var depModule))
                                problems.Add((ModuleEnablementError.DependencyNotRegistered, dep));
                            else if (!EffectiveEnabled(depModule))
                                problems.Add((ModuleEnablementError.DependencyNotEnabled, dep));
                        }
                }

                if (problems.Count > 0)
                    return new ModuleEnablementResult(false, office, string.Empty, false, problems);

                _officeChoices[office] = normalized;
                return new ModuleEnablementResult(
                    true, office, string.Empty, true,
                    Array.Empty<(ModuleEnablementError, string)>());
            }
        }

        // ---------- استعلامات ما يعلنه المفعّل لمكتب ----------

        public IReadOnlyList<ResolvedModuleRoute> GetRoutes(string officeId)
        {
            var office = RequireOfficeId(officeId);
            lock (_gate)
                return _modules.Values
                    .Where(m => IsEnabledLocked(office, m))
                    .SelectMany(m => m.Routes.Select(r => new ResolvedModuleRoute(m.Key, r)))
                    .OrderBy(x => x.Route.Order)
                    .ThenBy(x => x.Route.Key, StringComparer.Ordinal)
                    .ToArray();
        }

        /// <summary>يحلّ مفتاح مسار لمكتب؛ مسار مديول معطّل لهذا المكتب لا يُحلّ.</summary>
        public bool TryResolveRoute(string officeId, string routeKey, out ResolvedModuleRoute? resolved)
        {
            var office = RequireOfficeId(officeId);
            var key = ModuleKeyRules.Normalize(routeKey, nameof(routeKey));
            lock (_gate)
            {
                resolved = null;
                if (!_routeOwners.TryGetValue(key, out var ownerKey)) return false;
                var owner = _modules[ownerKey];
                if (!IsEnabledLocked(office, owner)) return false;
                resolved = new ResolvedModuleRoute(
                    ownerKey, owner.Routes.First(r => r.Key == key));
                return true;
            }
        }

        public IReadOnlyList<ResolvedModulePermission> GetPermissions(string officeId)
        {
            var office = RequireOfficeId(officeId);
            lock (_gate)
                return _modules.Values
                    .Where(m => IsEnabledLocked(office, m))
                    .SelectMany(m => m.Permissions.Select(
                        p => new ResolvedModulePermission(m.Key, p)))
                    .OrderBy(x => x.Permission.Key, StringComparer.Ordinal)
                    .ToArray();
        }

        /// <summary>
        /// هل الصلاحية معرّفة ومديولها مفعّل لهذا المكتب؟ هذا توفّر التعريف
        /// فقط؛ منحها لمستخدم بعينه مسؤولية نظام الصلاحيات القائم.
        /// </summary>
        public bool IsPermissionAvailable(string officeId, string permissionKey)
        {
            var office = RequireOfficeId(officeId);
            var key = ModuleKeyRules.Normalize(permissionKey, nameof(permissionKey));
            lock (_gate)
                return _permissionOwners.TryGetValue(key, out var ownerKey)
                       && IsEnabledLocked(office, _modules[ownerKey]);
        }

        public IReadOnlyList<ResolvedModuleSearchProvider> GetSearchProviders(string officeId)
        {
            var office = RequireOfficeId(officeId);
            lock (_gate)
                return _modules.Values
                    .Where(m => IsEnabledLocked(office, m))
                    .SelectMany(m => m.SearchProviders.Select(
                        s => new ResolvedModuleSearchProvider(m.Key, s)))
                    .OrderBy(x => x.Provider.Order)
                    .ThenBy(x => x.Provider.Key, StringComparer.Ordinal)
                    .ToArray();
        }

        // ---------- فحص سلامة شامل (للتشخيص قبل الربط) ----------

        /// <summary>
        /// مشاكل لا يمنعها التسجيل لأن ترتيب تسجيل المديولات حرّ: تبعية غير
        /// مسجلة، دورة تبعيات، مسار يشترط صلاحية غير معرّفة في أي مديول.
        /// قائمة فارغة = السجلّ متماسك.
        /// </summary>
        public IReadOnlyList<string> Validate()
        {
            lock (_gate)
            {
                var issues = new List<string>();
                foreach (var module in _modules.Values.OrderBy(m => m.Key, StringComparer.Ordinal))
                {
                    foreach (var dep in module.Dependencies)
                        if (!_modules.ContainsKey(dep))
                            issues.Add($"المديول '{module.Key}' يعتمد على '{dep}' غير المسجل.");
                    if (FindCycleLocked(module.Key) is { } cycleMember)
                        issues.Add($"دورة تبعيات تشمل '{cycleMember}' (عند فحص '{module.Key}').");
                    foreach (var route in module.Routes)
                        if (route.RequiredPermissionKey is { } permission
                            && !_permissionOwners.ContainsKey(permission))
                            issues.Add(
                                $"المسار '{route.Key}' يشترط الصلاحية '{permission}' غير المعرّفة.");
                }
                return issues.Distinct(StringComparer.Ordinal).ToArray();
            }
        }
    }
}
