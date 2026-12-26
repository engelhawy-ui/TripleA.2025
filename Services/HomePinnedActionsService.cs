using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// إجراء قابل للتثبيت في الرئيسية أو للإضافة السريعة: مفتاح
    /// ثابت، عنوان عربي، وجهة Shell (HomeRouteKeys)، صلاحية،
    /// ومعامل intent اختياري (add/add-payment لفتح نموذج الإضافة مباشرة).
    /// باب عميل واحد فقط: «إضافة عميل» يفتح إدارة العملاء بنية
    /// الإضافة، ولا باب ثانٍ مكرر للعملاء.
    /// </summary>
    public sealed record HomeAction(
        string Key,
        string Title,
        string Glyph,
        string RouteKey,
        AppPermission Permission,
        string? IntentParameter = null)
    {
        public HomeRouteRequest ToRouteRequest() =>
            IntentParameter == null
                ? new HomeRouteRequest(RouteKey)
                : new HomeRouteRequest(RouteKey, new Dictionary<string, string>
                    { [HomeRouteKeys.ParamIntent] = IntentParameter });
    }

    /// <summary>
    /// كتالوج إجراءات الرئيسية: الافتراضي المثبت كما في الصورة
    /// (إضافة عميل، تسجيل دفعة، فاتورة شراء، متابعة موقع)،
    /// وقائمة إضافة سريعة لزر الترويسة عند W1. الصلاحية تُفحص
    /// دائمًا عبر PermissionService وحده.
    /// </summary>
    public static class HomeActionCatalog
    {
        public const int PinnedVisibleMax = 4;

        public static readonly IReadOnlyList<HomeAction> All = new[]
        {
            new HomeAction("add-client", "إضافة عميل", "👤",
                HomeRouteKeys.Clients, AppPermission.Create, "add"),
            new HomeAction("record-payment", "تسجيل دفعة", "💵",
                HomeRouteKeys.ClientAccounts, AppPermission.Create, "add-payment"),
            new HomeAction("purchase-invoice", "فاتورة شراء", "🧾",
                HomeRouteKeys.PurchaseInvoices, AppPermission.Create, "add"),
            new HomeAction("site-followup", "متابعة موقع", "📍",
                HomeRouteKeys.Sites, AppPermission.Create),
            new HomeAction("treasury", "الخزينة", "🏦",
                HomeRouteKeys.Treasury, AppPermission.ViewFinancialRecords),
            new HomeAction("suppliers", "الموردون والمقاولون", "🏢",
                HomeRouteKeys.Suppliers, AppPermission.ViewFinancialRecords),
            new HomeAction("supplier-payment", "دفع لمورد", "💳",
                HomeRouteKeys.SupplierPayments, AppPermission.Create, "add"),
            new HomeAction("contracts", "العقود المهنية", "📄",
                HomeRouteKeys.Contracts, AppPermission.ViewFinancialRecords),
            new HomeAction("licenses", "متابعة التراخيص", "📋",
                HomeRouteKeys.LicensesWorkflow, AppPermission.ViewFinancialRecords),
            new HomeAction("todo", "قائمة المهام", "✅",
                HomeRouteKeys.Todo, AppPermission.View),
            new HomeAction("notifications", "الإشعارات", "🔔",
                HomeRouteKeys.Notifications, AppPermission.View),
            new HomeAction("reports", "التقارير", "📊",
                HomeRouteKeys.Reports, AppPermission.ViewReports),
        };

        /// <summary>الأربعة الافتراضية كما في الصورة المعتمدة بالترتيب.</summary>
        public static readonly IReadOnlyList<string> DefaultPinnedKeys = new[]
        {
            "add-client", "record-payment", "purchase-invoice", "site-followup"
        };

        /// <summary>
        /// إجراءات «إضافة سريعة» لزر الترويسة: إنشاءات فقط،
        /// بصلاحية Create، بلا أبواب مكررة.
        /// </summary>
        public static IReadOnlyList<HomeAction> QuickAddFor(UserRole? role) =>
            All.Where(a => a.IntentParameter != null
                           && PermissionService.Can(role, a.Permission))
               .ToList();

        public static HomeAction? Find(string? key) =>
            All.FirstOrDefault(a => string.Equals(
                a.Key, key, StringComparison.Ordinal));

        /// <summary>
        /// تطبيع اختيار مثبت محفوظ: مفاتيح معروفة فقط، بلا تكرار،
        /// بحد أقصى 4 ظاهرة، وبصلاحية الدور. التمييز مقصود:
        /// لا اختيار أصلًا (null: مستخدم جديد أو ملف تالف) أو
        /// مفاتيح كلها غير معروفة (تلف) = افتراضي الصورة؛ أما
        /// اختيار فارغ محفوظ عمدًا (قائمة خالية غير null) فيُحترم
        /// حالةَ فراغ ظاهرة، ولا عودة صامتة للافتراضي بعد أن
        /// ألغى المستخدم الكل بنفسه.
        /// </summary>
        public static IReadOnlyList<HomeAction> ResolvePinned(
            IEnumerable<string>? savedKeys, UserRole? role)
        {
            if (savedKeys == null)
                return ResolvePinned(DefaultPinnedKeys, role);
            var saved = savedKeys.ToList();
            if (saved.Count == 0)
                return Array.Empty<HomeAction>();
            var keys = saved
                .Where(k => Find(k) != null)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (keys.Count == 0)
                keys = DefaultPinnedKeys.ToList();
            return keys
                .Select(k => Find(k)!)
                .Where(a => PermissionService.Can(role, a.Permission))
                .Take(PinnedVisibleMax)
                .ToList();
        }
    }

    /// <summary>
    /// حفظ التثبيت لكل مستخدم على هذا الجهاز في ملف خاص
    /// بالرئيسية داخل جذر بيانات البرنامج المحلي (AppProfile) —
    /// لا لمس لملفات إعدادات مشتركة، ولا مزامنة لقاعدة البيانات:
    /// تفضيل عرض شخصي لا بيانات مكتب. قراءة/كتابة متزامنة صغيرة
    /// تُستدعى من خيط خلفي في المحتوى المستضاف.
    /// </summary>
    public sealed class HomePinnedActionsStore
    {
        private readonly string _filePath;

        public HomePinnedActionsStore(string? filePath = null)
        {
            _filePath = filePath ?? AppProfile.LocalPath("home-pinned-actions.json");
        }

        private sealed class StoreData
        {
            public Dictionary<string, List<string>> ByUser { get; set; } = new();
        }

        private StoreData LoadData()
        {
            try
            {
                if (!File.Exists(_filePath))
                    return new StoreData();
                return JsonSerializer.Deserialize<StoreData>(
                           File.ReadAllText(_filePath)) ?? new StoreData();
            }
            catch
            {
                // ملف تالف لا يكسر الرئيسية: افتراضي الصورة.
                return new StoreData();
            }
        }

        /// <summary>
        /// مفاتيح مثبتة لمستخدم: null إن لم يخصّص بعد أو الملف
        /// تالف (افتراضي الصورة)، وقائمة خالية إن حفظ إلغاء الكل
        /// عمدًا (حالة فراغ محترمة لا افتراضي).
        /// </summary>
        public IReadOnlyList<string>? LoadKeys(string? username)
        {
            if (string.IsNullOrWhiteSpace(username))
                return null;
            return LoadData().ByUser.TryGetValue(username, out var keys)
                ? keys
                : null;
        }

        public void SaveKeys(string? username, IEnumerable<string> keys)
        {
            if (string.IsNullOrWhiteSpace(username))
                return;
            var data = LoadData();
            data.ByUser[username] = keys
                .Where(k => HomeActionCatalog.Find(k) != null)
                .Distinct(StringComparer.Ordinal)
                .Take(HomeActionCatalog.PinnedVisibleMax)
                .ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            string temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data));
            File.Move(temp, _filePath, overwrite: true);
        }
    }
}
