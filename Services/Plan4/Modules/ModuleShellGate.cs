// خطة 4 — مهمة 34: بوابة إنفاذ تفعيل المديولات على تنقّل
// الـShell وصلاحياته لكل مكتب.
//
// قبل هذه البوابة كان التفعيل محفوظًا في AppMetaEntries ولا
// يغيّر شيئًا فعليًا. الآن ShellRouteRegistry.CanAccess
// وSearch يمرّان من هنا: وجهة مديول معطّل لهذا المكتب
// تُرفض تنقّلًا (شريط جانبي/قائمة/بحث/رابط عميق/بطاقات
// رئيسية — كلها تستهلك CanAccess) وسبب الرفض عربي صريح،
// وصلاحية لا تخدم إلا وجهات معطّلة تصبح غير متاحة لهذا
// المكتب. صلاحية الدور نفسها باقية في PermissionService؛
// البوابة تضيف شرط المديول فوقها ولا تستبدلها.
//
// قواعد لا تُكسر:
// - مديول النواة (shell) ووجهات الإجراء (خروج/إغلاق) مفعّلة
//   دائمًا ببذر الكتالوج، فلا تعطيل يحبس المستخدم داخل
//   البرنامج.
// - وجهة إدارة المديولات نفسها (plan4-modules) مستثناة من
//   تعطيل مديولها: من عطّل «خطة 4» يجب أن يجد طريق العودة
//   لإعادة التفعيل بلا تعديل قاعدة بيانات يدويًا. صلاحية
//   الدور (ManageSettings) ما زالت تحرسها كما هي.
// - لا حالة محفوظة = افتراضيات الكتالوج (الكل مفعّل كما
//   اليوم)، وفشل قراءة الحالة لا يقفل البرنامج: تبقى
//   الافتراضيات ويُسجَّل الفشل في LastLoadError، وصفحة
//   المديولات تعلن فشلها بنفسها عند الفتح.
// - التحميل التلقائي من القاعدة يحدث مرة واحدة لكل مكتب
//   وفقط بعد قيام جلسة دخول (الشريط يُبنى بعد الدخول)،
//   ففحوص الصلاحية النقية في الاختبارات بلا جلسة لا تلمس
//   قاعدة بيانات أبدًا. التبديل من الصفحة يطبّق الحالة
//   فورًا في العملية نفسها عبر ApplyState بعد حفظ ناجح.
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    public static class ModuleShellGate
    {
        /// <summary>معرّف المكتب الافتراضي لقاعدة هذا الجهاز.</summary>
        public const string DefaultOfficeId = "office-1";

        /// <summary>وجهة إدارة المديولات: مستثناة من تعطيل مديولها.</summary>
        public const string ManagementRouteKey = ShellRoutes.Plan4Modules;

        private static readonly object Gate = new();
        private static ModuleRegistry? _registry;
        private static string _currentOfficeId = DefaultOfficeId;
        private static readonly HashSet<string> LoadedOffices =
            new(StringComparer.OrdinalIgnoreCase);
        private static string? _lastLoadError;

        /// <summary>يُطلق بعد أي تغيير حالة مطبّق في العملية.</summary>
        public static event Action? Changed;

        /// <summary>المكتب الذي يتبعه تنقّل الـShell الآن.</summary>
        public static string CurrentOfficeId
        {
            get { lock (Gate) return _currentOfficeId; }
        }

        /// <summary>آخر فشل تحميل حالة محفوظة، أو null إن لا فشل.</summary>
        public static string? LastLoadError
        {
            get { lock (Gate) return _lastLoadError; }
        }

        private static ModuleRegistry RegistryLocked() =>
            _registry ??= ModuleCatalogSeed.CreateRegistry();

        private static string RequireOffice(string? officeId) =>
            string.IsNullOrWhiteSpace(officeId)
                ? throw new ArgumentException(
                    "معرّف المكتب مطلوب غير فارغ.", nameof(officeId))
                : officeId.Trim();

        /// <summary>
        /// يجعل مكتبًا هو مكتب الـShell الحالي ويحمّل حالته
        /// المحفوظة إن لم تُحمَّل بعد في هذه العملية.
        /// </summary>
        public static void SetCurrentOffice(string officeId)
        {
            var office = RequireOffice(officeId);
            bool changed;
            lock (Gate)
            {
                changed = !string.Equals(
                    _currentOfficeId, office,
                    StringComparison.OrdinalIgnoreCase);
                _currentOfficeId = office;
            }
            EnsureLoaded(office);
            if (changed) Changed?.Invoke();
        }

        /// <summary>
        /// تحميل حالة مكتب المحفوظة مرة واحدة في العملية.
        /// بلا جلسة دخول لا يلمس القاعدة (فحص نقي/اختبار)،
        /// وفشل القراءة يبقي الافتراضيات ويُسجَّل ولا يرمي.
        /// </summary>
        public static void EnsureLoaded(string officeId)
        {
            var office = RequireOffice(officeId);
            lock (Gate)
            {
                if (LoadedOffices.Contains(office)) return;
                if (PermissionService.CurrentRole is null) return;
                // علّم قبل القراءة: فشل واحد لا يعيد المحاولة
                // مع كل فحص تنقّل؛ الصفحة تعيد التحميل صراحة.
                LoadedOffices.Add(office);
            }
            try
            {
                using var db = AppDbContextFactory.Default.CreateDbContext();
                lock (Gate)
                {
                    var result = ModuleStateStore.Load(
                        db, office, RegistryLocked());
                    _lastLoadError = result.Problems.Count == 0
                        ? null
                        : string.Join("؛ ", result.Problems);
                }
            }
            catch (Exception ex)
            {
                lock (Gate) _lastLoadError = ex.GetType().Name;
            }
        }

        /// <summary>
        /// إعادة قراءة حالة مكتب من القاعدة صراحة (بعد حفظ من
        /// مسار آخر أو عند فتح صفحة المديولات). يعيد نتيجة
        /// التحميل أو null عند فشل القراءة نفسه.
        /// </summary>
        public static ModuleStateLoadResult? Reload(string officeId)
        {
            var office = RequireOffice(officeId);
            try
            {
                using var db = AppDbContextFactory.Default.CreateDbContext();
                ModuleStateLoadResult result;
                lock (Gate)
                {
                    result = ModuleStateStore.Load(
                        db, office, RegistryLocked());
                    LoadedOffices.Add(office);
                    _lastLoadError = result.Problems.Count == 0
                        ? null
                        : string.Join("؛ ", result.Problems);
                }
                Changed?.Invoke();
                return result;
            }
            catch (Exception ex)
            {
                lock (Gate) _lastLoadError = ex.GetType().Name;
                return null;
            }
        }

        /// <summary>
        /// تطبيق حالة مكتب صريحة في العملية فورًا (بعد حفظ
        /// ناجح من صفحة المديولات، أو حقن اختبار). الاستيراد
        /// ذرّي بحارس السجلّ نفسه؛ الرفض لا يغيّر شيئًا.
        /// </summary>
        public static ModuleEnablementResult ApplyState(
            string officeId, IReadOnlyDictionary<string, bool> state)
        {
            var office = RequireOffice(officeId);
            ArgumentNullException.ThrowIfNull(state);
            ModuleEnablementResult result;
            lock (Gate)
            {
                result = RegistryLocked().ImportOfficeState(office, state);
                if (result.Success) LoadedOffices.Add(office);
            }
            if (result.Success) Changed?.Invoke();
            return result;
        }

        /// <summary>هل المديول مفعّل لمكتب بعينه؟</summary>
        public static bool IsModuleEnabled(string officeId, string moduleKey)
        {
            var office = RequireOffice(officeId);
            EnsureLoaded(office);
            lock (Gate)
                return RegistryLocked().IsEnabled(office, moduleKey);
        }

        /// <summary>هل المديول مفعّل لمكتب الـShell الحالي؟</summary>
        public static bool IsModuleEnabledForCurrentOffice(string moduleKey) =>
            IsModuleEnabled(CurrentOfficeId, moduleKey);

        // خريطة وجهة ← مديول مالك تُبنى مرة واحدة: وجهات
        // الـShell ثابتة في العملية، وCanAccess يُنادى كثيرًا.
        private static readonly Lazy<IReadOnlyDictionary<string, string>>
            RouteOwners = new(() => ModuleCatalogSeed.RouteMap()
                .ToDictionary(r => r.ShellRouteKey, r => r.ModuleKey,
                    StringComparer.Ordinal));

        /// <summary>المديول المالك لوجهة Shell، أو null لوجهة مجهولة.</summary>
        public static string? OwnerModuleKeyOf(string? routeKey)
        {
            if (string.IsNullOrWhiteSpace(routeKey)) return null;
            return RouteOwners.Value.TryGetValue(
                routeKey.Trim(), out var owner) ? owner : null;
        }

        /// <summary>
        /// هل وجهة Shell متاحة من جهة المديول لمكتب بعينه؟
        /// وجهة مجهولة = مغلقة، ووجهة الإدارة مستثناة،
        /// ومالكها النواة متاح دائمًا.
        /// </summary>
        public static bool IsRouteEnabled(string officeId, string? routeKey)
        {
            var office = RequireOffice(officeId);
            if (string.Equals(routeKey?.Trim(), ManagementRouteKey,
                    StringComparison.Ordinal))
                return true;
            var owner = OwnerModuleKeyOf(routeKey);
            if (owner is null) return false;
            return IsModuleEnabled(office, owner);
        }

        /// <summary>هل الوجهة متاحة مديوليًا لمكتب الـShell الحالي؟</summary>
        public static bool IsRouteEnabledForCurrentOffice(string? routeKey) =>
            IsRouteEnabled(CurrentOfficeId, routeKey);

        /// <summary>
        /// هل صلاحية البرنامج متاحة لهذا المكتب من جهة
        /// المديولات: تخدم وجهة واحدة مفعّلة على الأقل
        /// (أساسية أو إضافية). صلاحية لا تخدم إلا وجهات
        /// معطّلة تصبح غير متاحة لهذا المكتب وحده.
        /// </summary>
        public static bool IsPermissionEnabled(
            string officeId, AppPermission permission)
        {
            var office = RequireOffice(officeId);
            return ModuleCatalogSeed.RouteMap()
                .Where(r => r.Permission == permission
                            || r.AdditionalPermission == permission)
                .Any(r => IsRouteEnabled(office, r.ShellRouteKey));
        }

        /// <summary>سبب رفض مديولي عربي جاهز للعرض، أو فارغ إن متاحة.</summary>
        public static string DeniedReason(string officeId, string? routeKey)
        {
            var office = RequireOffice(officeId);
            if (IsRouteEnabled(office, routeKey)) return string.Empty;
            var owner = OwnerModuleKeyOf(routeKey);
            string moduleName = owner ?? routeKey ?? string.Empty;
            lock (Gate)
            {
                if (owner is not null
                    && RegistryLocked().TryGetModule(owner, out var module)
                    && module is not null)
                    moduleName = module.DisplayName;
            }
            return $"قسم «{moduleName}» معطّل لهذا المكتب من إدارة " +
                   "المديولات، فلا يظهر في التنقّل ولا تُفتح وجهاته. " +
                   "لإعادة تفعيله: خطة 4 ← المديولات والطرف الموحد.";
        }

        /// <summary>سبب الرفض المدبولي لمكتب الـShell الحالي.</summary>
        public static string DeniedReasonForCurrentOffice(string? routeKey) =>
            DeniedReason(CurrentOfficeId, routeKey);

        /// <summary>
        /// تصفير حالة البوابة للاختبارات وحدها: سجلّ جديد
        /// بافتراضيات الكتالوج ومكتب افتراضي بلا تحميل قاعدة.
        /// </summary>
        internal static void ResetForTests()
        {
            lock (Gate)
            {
                _registry = null;
                _currentOfficeId = DefaultOfficeId;
                LoadedOffices.Clear();
                _lastLoadError = null;
            }
        }
    }
}
