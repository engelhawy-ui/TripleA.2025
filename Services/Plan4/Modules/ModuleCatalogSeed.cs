using System.Text;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>
    /// خطة 4 — موجة 4 (مديولات): بذر كتالوج المديولات من مسارات
    /// الـShell الحالية وحدودها.
    ///
    /// مصدر الحقيقة الوحيد هو ShellRouteRegistry القائم: البذر يُشتق
    /// منه وقت النداء (مجموعات ووجهات وصلاحيات) ولا ينسخ قائمة
    /// موازية، فأي وجهة تُضاف للـShell تدخل الكتالوج تلقائيًا ولا
    /// يتباعد البذر عن الشاشة. المستهلِك هو ModuleShellGate
    /// (مهمة 34): خريطة الوجهات هنا تحدد مديول كل وجهة،
    /// والبوابة تفرض تفعيله لكل مكتب داخل
    /// ShellRouteRegistry.CanAccess فوق صلاحية الدور في
    /// PermissionService كما هي.
    ///
    /// قرارات البذر:
    /// - مديول لكل مجموعة Shell بمفتاحها (clients/sites/accounts/
    ///   reports/admin/settings/plan4)، ومجموعة الرئيسية هي مديول
    ///   النواة "shell" الأساسي (isCore) الذي يعتمد عليه الباقون
    ///   اعتماد استضافة فقط؛ تبعيات البيانات بين الأقسام لا تُعلن
    ///   حتى توجد عقود واجهات حقيقية تحملها.
    /// - وجهات الإجراء (ShellRouteKind.Action: خروج/إغلاق/تحديث...)
    ///   بملكية النواة لا مجموعتها الظاهرة، حتى لا يحجب تعطيل مديول
    ///   لمكتبٍ ما الخروجَ من البرنامج مع إنفاذ التفعيل (مهمة 34).
    ///   المجموعة الأصلية محفوظة في RouteMap فلا معلومة تضيع.
    /// - كل الصلاحيات المستعملة في الوجهات (أساسية وإضافية) تُعرَّف
    ///   مرة واحدة على النواة بمفتاح "permission.&lt;kebab&gt;"،
    ///   لأن الصلاحية الواحدة تخدم أقسامًا عدة وتعريفها في كل مديول
    ///   تعارض مفاتيح. ModuleRoute يحمل الأساسية فقط؛ الإضافية
    ///   محفوظة في RouteMap وإنفاذها المزدوج باقٍ في الـShell.
    /// - الكل مفعّل افتراضيًا كما اليوم تمامًا؛ التعطيل لكل مكتب
    ///   قرار لكل مكتب من صفحة المديولات، وبلا اختيار محفوظ لا أثر على مكتب قائم.
    /// - لا مساهمات بحث مُخترعة: البحث الشامل وجهة نواة قائمة،
    ///   وتقسيمه مصادرَ لكل مديول خطوة لاحقة عند ربطه فعليًا.
    /// </summary>
    public static class ModuleCatalogSeed
    {
        /// <summary>مفتاح مديول النواة (مجموعة الرئيسية + الإجراءات).</summary>
        public const string CoreModuleKey = "shell";

        /// <summary>مفتاح مديول مجموعة Shell؛ الرئيسية هي النواة.</summary>
        public static string ModuleKeyForGroup(string groupKey)
        {
            if (string.IsNullOrWhiteSpace(groupKey))
                throw new ArgumentException("مفتاح مجموعة مطلوب غير فارغ.", nameof(groupKey));
            var group = groupKey.Trim().ToLowerInvariant();
            return group == ShellGroups.Home ? CoreModuleKey : group;
        }

        /// <summary>مفتاح صلاحية الكتالوج المقابل لصلاحية البرنامج.</summary>
        public static string PermissionKeyFor(AppPermission permission) =>
            "permission." + ToKebab(permission.ToString());

        /// <summary>مفتاح مسار الكتالوج: مديوله المالك + مفتاح وجهة الـShell.</summary>
        public static string RouteKeyFor(string moduleKey, string shellRouteKey) =>
            ModuleKeyRules.Normalize(moduleKey, nameof(moduleKey))
            + "." + ModuleKeyRules.Normalize(shellRouteKey, nameof(shellRouteKey));

        private static string OwnerModuleKey(ShellRoute route) =>
            route.Kind == ShellRouteKind.Action
                ? CoreModuleKey
                : ModuleKeyForGroup(route.GroupKey);

        /// <summary>
        /// خريطة كل وجهة Shell إلى مديولها المالك بكل ما لا يحمله
        /// ModuleRoute (النوع/المجموعة الأصلية/الصلاحية الإضافية/
        /// الظهور في الشريط)، بترتيب المجموعات ثم ترتيب الوجهة.
        /// </summary>
        public static IReadOnlyList<ModuleSeedRoute> RouteMap() =>
            ShellRouteRegistry.All
                .OrderBy(r => ShellRouteRegistry.FindGroup(r.GroupKey)?.Order ?? int.MaxValue)
                .ThenBy(r => r.Order)
                .ThenBy(r => r.Key, StringComparer.Ordinal)
                .Select(r => new ModuleSeedRoute(
                    r.Key,
                    OwnerModuleKey(r),
                    RouteKeyFor(OwnerModuleKey(r), r.Key),
                    r.GroupKey,
                    r.Kind,
                    r.Permission,
                    r.AdditionalPermission,
                    r.ShowInSidebar))
                .ToArray();

        /// <summary>
        /// تعريفات المديولات بترتيب مجموعات الـShell، النواة أولًا.
        /// كل نداء يبني نسخًا جديدة؛ لا حالة مشتركة بين سجلّين.
        /// </summary>
        public static IReadOnlyList<ModuleDefinition> Definitions()
        {
            var routesByModule = ShellRouteRegistry.All
                .GroupBy(OwnerModuleKey)
                .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

            return ShellRouteRegistry.Groups
                .OrderBy(g => g.Order)
                .Select(group =>
                {
                    var moduleKey = ModuleKeyForGroup(group.Key);
                    var isCore = moduleKey == CoreModuleKey;
                    var routes = (routesByModule.TryGetValue(moduleKey, out var owned)
                            ? owned
                            : Array.Empty<ShellRoute>())
                        .OrderBy(r => ShellRouteRegistry.FindGroup(r.GroupKey)?.Order ?? int.MaxValue)
                        .ThenBy(r => r.Order)
                        .ThenBy(r => r.Key, StringComparer.Ordinal)
                        .Select(r => new ModuleRoute(
                            RouteKeyFor(moduleKey, r.Key),
                            r.Key,
                            r.Title,
                            PermissionKeyFor(r.Permission),
                            (ShellRouteRegistry.FindGroup(r.GroupKey)?.Order ?? 0) * 1000 + r.Order))
                        .ToArray();
                    return new ModuleDefinition(
                        moduleKey,
                        group.Title,
                        isCore: isCore,
                        enabledByDefault: true,
                        dependencies: isCore ? null : new[] { CoreModuleKey },
                        routes: routes,
                        permissions: isCore ? CorePermissions() : null);
                })
                .ToArray();
        }

        /// <summary>
        /// كل صلاحية تستعملها وجهة Shell (أساسية أو إضافية) معرّفة
        /// مرة واحدة على النواة؛ العنوان اسم الصلاحية نفسه كما في
        /// AppPermission بلا ترجمة مخترعة، والمنح باقٍ لنظام
        /// الصلاحيات القائم.
        /// </summary>
        private static ModulePermission[] CorePermissions() =>
            ShellRouteRegistry.All
                .SelectMany(r => r.AdditionalPermission is { } extra
                    ? new[] { r.Permission, extra }
                    : new[] { r.Permission })
                .Distinct()
                .OrderBy(p => (int)p)
                .Select(p => new ModulePermission(
                    PermissionKeyFor(p),
                    p.ToString(),
                    $"صلاحية البرنامج القائمة AppPermission.{p}؛ " +
                    "تعريف كتالوج فقط والإنفاذ في PermissionService."))
                .ToArray();

        /// <summary>
        /// حدود المديولات: بادئة الهدف "Modules.&lt;Group&gt;" لكل
        /// مديول، مضافًا إليها ما يملكه فعلًا اليوم حيث وُجد بلا
        /// تداخل (Navigation للنواة وPlan4 لمديول خطة 4). كود
        /// الأقسام القديم في جذر SimpleAccountingAppNew وServices
        /// المشترك لا يدّعيه أي حدّ: يبقى خارجيًا عند المحلّل حتى
        /// يُنقل فعلًا، فلا ملكية وهمية ولا بادئات متداخلة.
        /// لا عقود واجهات مُصدَّرة بعد؛ الاعتماد المسموح هو اعتماد
        /// الاستضافة المعلن في التعريف نفسه.
        /// </summary>
        public static IReadOnlyList<ModuleBoundary> Boundaries() =>
            Definitions()
                .Select(module => new ModuleBoundary(
                    module.Key,
                    NamespacePrefixesFor(module.Key),
                    contractTypeNames: null,
                    allowedDependencies: module.Dependencies))
                .ToArray();

        private static string[] NamespacePrefixesFor(string moduleKey)
        {
            var target = "SimpleAccountingAppNew.Modules."
                         + char.ToUpperInvariant(moduleKey[0]) + moduleKey.Substring(1);
            return moduleKey switch
            {
                CoreModuleKey => new[] { target, "SimpleAccountingAppNew.Services.Navigation" },
                ShellGroups.Plan4 => new[] { target, "SimpleAccountingAppNew.Services.Plan4" },
                _ => new[] { target },
            };
        }

        /// <summary>
        /// سجلّ مبذور جاهز للبوابة والفحص/المعاينة: تسجيل الكل ذرّيًا، وأي
        /// تعارض مفاتيح مستقبلي في وجهات الـShell يرمي هنا بصوت
        /// عالٍ بدل أن يمرّ صامتًا. تستهلكه ModuleShellGate وصفحة المديولات.
        /// </summary>
        public static ModuleRegistry CreateRegistry()
        {
            var registry = new ModuleRegistry();
            foreach (var module in Definitions()) registry.Register(module);
            return registry;
        }

        private static string ToKebab(string name)
        {
            var builder = new StringBuilder(name.Length + 4);
            for (var i = 0; i < name.Length; i++)
            {
                if (char.IsUpper(name[i]) && i > 0) builder.Append('-');
                builder.Append(char.ToLowerInvariant(name[i]));
            }
            return builder.ToString();
        }
    }

    /// <summary>
    /// وجهة Shell واحدة كما بذرها الكتالوج: مالكها ومفتاح مسارها،
    /// وما لا يحمله ModuleRoute من نوعها ومجموعتها الأصلية
    /// وصلاحيتها الإضافية وظهورها في الشريط الجانبي.
    /// </summary>
    public sealed record ModuleSeedRoute(
        string ShellRouteKey,
        string ModuleKey,
        string ModuleRouteKey,
        string GroupKey,
        ShellRouteKind Kind,
        AppPermission Permission,
        AppPermission? AdditionalPermission,
        bool ShowInSidebar);
}
