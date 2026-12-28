
namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>
    /// خطة 4 — مسار 1/20: سجلّ مديولات Modular Monolith.
    /// تعريفات نقية (BCL فقط): لا قاعدة بيانات، لا واجهة، لا ربط بأي قسم قائم.
    /// المديول يعلن مساراته وصلاحياته ومساهمات بحثه، والسجلّ (ModuleRegistry)
    /// هو من يكشف تعارض المفاتيح ويتحكم في التفعيل لكل مكتب.
    /// </summary>

    /// <summary>
    /// قواعد مفاتيح المديولات والمسارات والصلاحيات والبحث.
    /// المفتاح يُطبَّع (قصّ + حروف صغيرة) قبل أي مقارنة، فـ "Clients.List"
    /// و"clients.list" مفتاح واحد. لا نفرض بادئة اسم المديول لأن مفاتيح
    /// الأقسام القائمة قديمة وغير مسبوقة؛ التوصية أن تكون المفاتيح الجديدة
    /// على صورة "module.thing"، وكشف التعارض في السجلّ هو الضمان الفعلي.
    /// </summary>
    public static class ModuleKeyRules
    {
        /// <summary>يُطبّع المفتاح أو يرمي ArgumentException إن كان شكله غير صالح.</summary>
        public static string Normalize(string key, string paramName)
        {
            if (key is null) throw new ArgumentNullException(paramName);
            var normalized = key.Trim().ToLowerInvariant();
            if (!IsValid(normalized))
                throw new ArgumentException(
                    $"مفتاح غير صالح: '{key}'. الصورة المطلوبة: يبدأ بحرف لاتيني صغير، " +
                    "ثم حروف صغيرة أو أرقام أو '.' أو '-' أو '_'، دون نقاط متتالية " +
                    "ودون انتهاء بفاصل.", paramName);
            return normalized;
        }

        public static bool IsValid(string? normalizedKey)
        {
            if (string.IsNullOrEmpty(normalizedKey)) return false;
            if (normalizedKey[0] < 'a' || normalizedKey[0] > 'z') return false;
            var last = normalizedKey[normalizedKey.Length - 1];
            if (last == '.' || last == '-' || last == '_') return false;
            for (var i = 1; i < normalizedKey.Length; i++)
            {
                var c = normalizedKey[i];
                var ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                         || c == '.' || c == '-' || c == '_';
                if (!ok) return false;
                if (c == '.' && normalizedKey[i - 1] == '.') return false;
            }
            return true;
        }

        /// <summary>مسار تنقّل داخل الشل: يُطبَّع بقصّ '/' من الطرفين وحروف صغيرة.</summary>
        public static string NormalizePath(string path, string paramName)
        {
            if (path is null) throw new ArgumentNullException(paramName);
            var normalized = path.Trim().Trim('/').ToLowerInvariant();
            if (normalized.Length == 0 || normalized.Any(char.IsWhiteSpace))
                throw new ArgumentException(
                    $"مسار غير صالح: '{path}'. المطلوب مسار بلا مسافات مثل 'clients/list'.",
                    paramName);
            return normalized;
        }
    }

    /// <summary>مسار تنقّل يعلنه المديول داخل الشل.</summary>
    public sealed record ModuleRoute
    {
        public ModuleRoute(string key, string path, string title,
            string? requiredPermissionKey = null, int order = 0)
        {
            Key = ModuleKeyRules.Normalize(key, nameof(key));
            Path = ModuleKeyRules.NormalizePath(path, nameof(path));
            Title = RequireText(title, nameof(title));
            RequiredPermissionKey = requiredPermissionKey is null
                ? null
                : ModuleKeyRules.Normalize(requiredPermissionKey, nameof(requiredPermissionKey));
            Order = order;
        }

        public string Key { get; }
        public string Path { get; }
        public string Title { get; }
        /// <summary>صلاحية لازمة لفتح المسار (قد تكون من مديول آخر) أو null.</summary>
        public string? RequiredPermissionKey { get; }
        public int Order { get; }

        internal static string RequireText(string? value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("قيمة نصية مطلوبة غير فارغة.", paramName);
            return value.Trim();
        }
    }

    /// <summary>صلاحية يعرّفها المديول؛ منحها للمستخدمين خارج هذا السجلّ.</summary>
    public sealed record ModulePermission
    {
        public ModulePermission(string key, string title, string? description = null)
        {
            Key = ModuleKeyRules.Normalize(key, nameof(key));
            Title = ModuleRoute.RequireText(title, nameof(title));
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        }

        public string Key { get; }
        public string Title { get; }
        public string? Description { get; }
    }

    /// <summary>مساهمة بحث شامل: مصدر نتائج يفتح مسارًا من مديوله نفسه.</summary>
    public sealed record ModuleSearchProvider
    {
        public ModuleSearchProvider(string key, string title, string routeKey, int order = 0)
        {
            Key = ModuleKeyRules.Normalize(key, nameof(key));
            Title = ModuleRoute.RequireText(title, nameof(title));
            RouteKey = ModuleKeyRules.Normalize(routeKey, nameof(routeKey));
            Order = order;
        }

        public string Key { get; }
        public string Title { get; }
        /// <summary>المسار الذي تفتحه نتيجة البحث؛ يجب أن يكون من المديول نفسه.</summary>
        public string RouteKey { get; }
        public int Order { get; }
    }

    /// <summary>
    /// تعريف مديول واحد: هوية + تبعيات + ما يعلنه من مسارات/صلاحيات/بحث.
    /// التعريف غير قابل للتعديل بعد الإنشاء (نسخ دفاعية للقوائم).
    /// التكرار داخل القوائم لا يُرفض هنا بل في السجلّ، حتى يمرّ كل تعارض
    /// — داخل المديول أو بين مديولين — من بوابة كشف واحدة.
    /// </summary>
    public sealed class ModuleDefinition
    {
        public ModuleDefinition(
            string key,
            string displayName,
            string version = "1.0",
            bool isCore = false,
            bool enabledByDefault = true,
            IEnumerable<string>? dependencies = null,
            IEnumerable<ModuleRoute>? routes = null,
            IEnumerable<ModulePermission>? permissions = null,
            IEnumerable<ModuleSearchProvider>? searchProviders = null)
        {
            Key = ModuleKeyRules.Normalize(key, nameof(key));
            if (Key.Contains('.'))
                throw new ArgumentException(
                    $"مفتاح المديول بلا نقاط: '{key}' (النقاط لمفاتيح ما يعلنه المديول).",
                    nameof(key));
            DisplayName = ModuleRoute.RequireText(displayName, nameof(displayName));
            Version = ModuleRoute.RequireText(version, nameof(version));
            IsCore = isCore;
            // المديول الأساسي مفعّل دائمًا ولا يُعطَّل لأي مكتب.
            EnabledByDefault = isCore || enabledByDefault;
            Dependencies = (dependencies ?? Enumerable.Empty<string>())
                .Select(d => ModuleKeyRules.Normalize(d, nameof(dependencies)))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (Dependencies.Contains(Key, StringComparer.Ordinal))
                throw new ArgumentException(
                    $"المديول '{Key}' لا يعتمد على نفسه.", nameof(dependencies));
            Routes = (routes ?? Enumerable.Empty<ModuleRoute>()).ToArray();
            Permissions = (permissions ?? Enumerable.Empty<ModulePermission>()).ToArray();
            SearchProviders = (searchProviders ?? Enumerable.Empty<ModuleSearchProvider>()).ToArray();
            if (Routes.Any(r => r is null) || Permissions.Any(p => p is null)
                || SearchProviders.Any(s => s is null))
                throw new ArgumentException("قوائم المديول لا تقبل عناصر فارغة (null).");
        }

        public string Key { get; }
        public string DisplayName { get; }
        public string Version { get; }
        /// <summary>أساسي: مفعّل لكل مكتب دائمًا ولا يقبل التعطيل.</summary>
        public bool IsCore { get; }
        /// <summary>حالته لمكتب لم يُضبط له اختيار صريح بعد.</summary>
        public bool EnabledByDefault { get; }
        /// <summary>مفاتيح مديولات يجب أن تكون مسجلة ومفعّلة قبل تفعيله.</summary>
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyList<ModuleRoute> Routes { get; }
        public IReadOnlyList<ModulePermission> Permissions { get; }
        public IReadOnlyList<ModuleSearchProvider> SearchProviders { get; }
    }
}
