// ShellNavigationService.cs — آلة حالة التنقل داخل الـShell (W1).
//
// نقي بلا WPF: التاريخ والحراس وإعادة الاستخدام منطق قابل
// للاختبار، والعرض الفعلي (محتوى مستضاف/نافذة قديمة) عبر
// مفوَّضات يزودها ShellWindow. خيط الواجهة فقط، كسائر التنقل
// القائم في البرنامج.
//
// ترتيب الحراس مقصود: وجهة مجهولة، ثم صلاحية، ثم «أنت هنا»،
// ثم حارس التغييرات غير المحفوظة، ثم التفعيل. فشل أي خطوة
// يبقي الوجهة الحالية والتاريخ كما هما تمامًا.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.Navigation
{
    /// <summary>إدخال تاريخ واحد: وجهة وبارامترات رابطها العميق.</summary>
    public sealed record NavigationEntry(
        string RouteKey,
        NavigationParameters Parameters);

    /// <summary>
    /// خدمة تنقل الـShell: تنقل/رجوع/تقدم/رئيسية، حارس صلاحية،
    /// حارس تغييرات غير محفوظة، إعادة استخدام آمنة، ومنع تكرار
    /// النوافذ القديمة. الحوارات والإجراءات لا تدخل التاريخ
    /// ويعالجها ShellWindow قبل استدعاء هذه الخدمة.
    /// </summary>
    public sealed class ShellNavigationService
    {
        private readonly Func<ShellRoute, bool> _canAccess;
        private readonly Func<ShellRoute, string> _deniedReason;
        private readonly Func<Task<bool>> _confirmLeaveCurrent;
        private readonly Func<ShellRoute, NavigationParameters, object?, Task<object?>>
            _activate;
        private readonly Action<ShellRoute, object?> _disposeContent;

        private readonly List<NavigationEntry> _history = new();
        private int _historyIndex = -1;

        // محتوى محفوظ لإعادة الاستخدام بمفتاح الوجهة وبارامتراتها
        private readonly Dictionary<string, object?> _contentCache = new(
            StringComparer.Ordinal);

        /// <param name="canAccess">فحص صلاحية الوجهة للدور الحالي.</param>
        /// <param name="deniedReason">سبب الرفض العربي للوجهة.</param>
        /// <param name="confirmLeaveCurrent">
        /// حارس المغادرة: true يعني امضِ (لا تغييرات أو حُفظت أو
        /// تُجاهلت)، وfalse يعني ابقَ.
        /// </param>
        /// <param name="activate">
        /// إظهار الوجهة فعليًا: يستلم المحتوى المحفوظ إن وُجد
        /// ويعيد المحتوى المعروض (صفحة/نافذة) ليُحفظ عند الحاجة.
        /// رمي استثناء = فشل تنقل بلا تغيير حالة.
        /// </param>
        /// <param name="disposeContent">
        /// التخلص من محتوى وجهة لا يُعاد استخدامها عند مغادرتها.
        /// </param>
        public ShellNavigationService(
            Func<ShellRoute, bool> canAccess,
            Func<ShellRoute, string> deniedReason,
            Func<Task<bool>> confirmLeaveCurrent,
            Func<ShellRoute, NavigationParameters, object?, Task<object?>> activate,
            Action<ShellRoute, object?> disposeContent)
        {
            _canAccess = canAccess;
            _deniedReason = deniedReason;
            _confirmLeaveCurrent = confirmLeaveCurrent;
            _activate = activate;
            _disposeContent = disposeContent;
        }

        public ShellRoute? Current { get; private set; }
        public NavigationParameters CurrentParameters { get; private set; } =
            NavigationParameters.Empty;
        public object? CurrentContent { get; private set; }

        public bool CanGoBack => _historyIndex > 0;
        public bool CanGoForward => _historyIndex < _history.Count - 1;
        public IReadOnlyList<NavigationEntry> History => _history;
        public int HistoryIndex => _historyIndex;

        /// <summary>بعد كل تنقل ناجح أو «أنت هنا» (لتركيز النافذة).</summary>
        public event Action<ShellRoute, NavigationParameters, bool>? Navigated;

        public Task<NavigationResult> NavigateAsync(
            string routeKey,
            NavigationParameters? parameters = null) =>
            NavigateCoreAsync(
                routeKey,
                parameters ?? NavigationParameters.Empty,
                historyMove: 0);

        public Task<NavigationResult> GoHomeAsync() =>
            NavigateAsync(ShellRoutes.Home);

        public async Task<NavigationResult> GoBackAsync()
        {
            if (!CanGoBack)
                return new NavigationResult(
                    NavigationOutcome.Failed, Current,
                    "لا توجد صفحة سابقة للرجوع إليها.");
            NavigationEntry target = _history[_historyIndex - 1];
            return await NavigateCoreAsync(
                target.RouteKey, target.Parameters, historyMove: -1);
        }

        public async Task<NavigationResult> GoForwardAsync()
        {
            if (!CanGoForward)
                return new NavigationResult(
                    NavigationOutcome.Failed, Current,
                    "لا توجد صفحة تالية للتقدم إليها.");
            NavigationEntry target = _history[_historyIndex + 1];
            return await NavigateCoreAsync(
                target.RouteKey, target.Parameters, historyMove: +1);
        }

        private async Task<NavigationResult> NavigateCoreAsync(
            string routeKey,
            NavigationParameters parameters,
            int historyMove)
        {
            ShellRoute? route = ShellRouteRegistry.Find(routeKey);
            if (route == null
                || route.Kind is ShellRouteKind.Dialog or ShellRouteKind.Action)
            {
                return new NavigationResult(
                    NavigationOutcome.UnknownRoute, null,
                    "هذه الوجهة غير متاحة في البرنامج.");
            }

            if (!_canAccess(route))
            {
                return new NavigationResult(
                    NavigationOutcome.PermissionDenied, route,
                    _deniedReason(route));
            }

            bool alreadyThere = Current?.Key == route.Key
                && CurrentParameters.Equals(parameters)
                && historyMove == 0;
            if (alreadyThere)
            {
                // إعادة الضغط على الوجهة الحالية: تركيز/إظهار فقط،
                // بلا تاريخ جديد وبلا سؤال تغييرات.
                Navigated?.Invoke(route, parameters, true);
                return new NavigationResult(
                    NavigationOutcome.AlreadyThere, route);
            }

            if (Current != null && !await _confirmLeaveCurrent())
            {
                return new NavigationResult(
                    NavigationOutcome.CancelledByUnsavedGuard, Current,
                    "بقيت في الصفحة الحالية حتى تحسم تغييراتك غير المحفوظة.");
            }

            string cacheKey = CacheKey(route, parameters);
            _contentCache.TryGetValue(cacheKey, out object? cached);

            object? content;
            try
            {
                content = await _activate(route, parameters, cached);
            }
            catch (Exception)
            {
                // التفاصيل التقنية يسجلها المفعِّل؛ هنا رسالة عربية
                // بسيطة وحالة لم تتغير.
                return new NavigationResult(
                    NavigationOutcome.Failed, route,
                    $"تعذّر فتح «{route.Title}». حاول مرة أخرى، وإن تكرر الأمر فأبلغ المسؤول.");
            }

            // مغادرة وجهة لا تُعاد: تخلّص من محتواها القديم الآن
            // فقط بعد نجاح تفعيل الوجهة الجديدة.
            if (Current != null
                && Current.Reuse == ShellReusePolicy.Recreate
                && CurrentContent != null
                && !ReferenceEquals(CurrentContent, content))
            {
                _disposeContent(Current, CurrentContent);
            }

            if (route.Reuse != ShellReusePolicy.Recreate)
                _contentCache[cacheKey] = content;
            else
                _contentCache.Remove(cacheKey);

            Current = route;
            CurrentParameters = parameters;
            CurrentContent = content;

            if (historyMove == 0)
            {
                // تنقل جديد يقطع أي «تقدم» قائم
                if (_historyIndex < _history.Count - 1)
                    _history.RemoveRange(
                        _historyIndex + 1,
                        _history.Count - _historyIndex - 1);
                _history.Add(new NavigationEntry(route.Key, parameters));
                _historyIndex = _history.Count - 1;
            }
            else
            {
                _historyIndex += historyMove;
            }

            Navigated?.Invoke(route, parameters, false);
            return new NavigationResult(NavigationOutcome.Navigated, route);
        }

        /// <summary>
        /// نسيان محتوى محفوظ (أُغلقت نافذته القديمة يدويًا مثلًا)
        /// حتى لا تعيد الخدمة إظهار نسخة ميتة. إن كان الحالي،
        /// تُصفَّر الوجهة الحالية دون مسّ التاريخ.
        /// </summary>
        public void ForgetContent(string routeKey)
        {
            var stale = new List<string>();
            foreach (string key in _contentCache.Keys)
            {
                if (key.StartsWith(routeKey + "|", StringComparison.Ordinal))
                    stale.Add(key);
            }
            foreach (string key in stale)
                _contentCache.Remove(key);

            if (Current?.Key == routeKey)
            {
                Current = null;
                CurrentContent = null;
                CurrentParameters = NavigationParameters.Empty;
            }
        }

        private static string CacheKey(
            ShellRoute route, NavigationParameters parameters) =>
            route.Key + "|" + parameters;
    }
}
