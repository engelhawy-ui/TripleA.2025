// ShellRoute.cs — عقد المسارات المركزي للـShell (W1 Foundation).
//
// هذا الملف نقي بلا WPF عمدًا: العقد والبارامترات ودورة الحياة
// قابلة للاختبار على أي منصة، وتنفيذ العرض (WPF) في
// ShellRouteFactory وLegacyWindowAdapter وViews/Shell.
// لا منطق أعمال هنا: الصلاحية تُفحص دائمًا عبر PermissionService،
// والمحتوى يُنشأ في المصنع، والبيانات تبقى في خدماتها القائمة.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.Navigation
{
    /// <summary>
    /// تصنيف وجهة الـShell. التحويل التدريجي: صفحة مستضافة داخل
    /// الـShell، أو نافذة قديمة مؤقتًا عبر المحوّل، أو حوار مركز،
    /// أو إجراء (خروج/تحديث/تواصل) لا محتوى له.
    /// </summary>
    public enum ShellRouteKind
    {
        /// <summary>محتوى Page/UserControl داخل منطقة محتوى الـShell.</summary>
        Hosted,

        /// <summary>
        /// نافذة رئيسية لم يسلّم كاتبها محتوى مستضافًا بعد:
        /// تُفتح نافذة واحدة متعقَّبة عبر LegacyWindowAdapter،
        /// وسبب بقائها مكتوب في LegacyReason إلزاميًا، وتتحول
        /// إلى Hosted بتغيير التصنيف والمصنع فقط عند تسليم
        /// محتواها. الحوارات المركزة ليست من هذا النوع.
        /// </summary>
        LegacyWindow,

        /// <summary>حوار مركز (بحث شامل/مساعدة/حول/تعارضات مزامنة).</summary>
        Dialog,

        /// <summary>إجراء بلا شاشة (خروج/إغلاق/فحص تحديث/نسخة تجريبية/تواصل).</summary>
        Action
    }

    /// <summary>سياسة إعادة استخدام محتوى الوجهة عند العودة إليها.</summary>
    public enum ShellReusePolicy
    {
        /// <summary>
        /// نسخة واحدة تُحفظ وتُعاد (حالة الشاشة تبقى)، وتُحدَّث
        /// عبر دورة الحياة عند التفعيل إن لزم.
        /// </summary>
        Reuse,

        /// <summary>نسخة جديدة كل دخول (بيانات طازجة دائمًا).</summary>
        Recreate,

        /// <summary>
        /// نافذة قديمة واحدة فقط: إعادة الدخول تُظهر القائمة
        /// وتُركّزها ولا تفتح نسخة ثانية.
        /// </summary>
        SingleWindow
    }

    /// <summary>
    /// بارامترات رابط عميق (عميل/مشروع/ترخيص/حساب/تقرير...).
    /// مفاتيح ثابتة موثقة في <see cref="ShellParameterKeys"/>،
    /// والقيم نصية/رقمية بسيطة حتى تصلح للويب لاحقًا بلا تغيير
    /// العقد. المساواة بالقيم كلها: بارامتر مختلف = وجهة مختلفة
    /// لغرض إعادة الاستخدام.
    /// </summary>
    public sealed class NavigationParameters : IEquatable<NavigationParameters>
    {
        private readonly IReadOnlyDictionary<string, string> _values;

        public static readonly NavigationParameters Empty =
            new(new Dictionary<string, string>());

        public NavigationParameters(IDictionary<string, string>? values)
        {
            _values = values == null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(values, StringComparer.Ordinal);
        }

        public IReadOnlyDictionary<string, string> Values => _values;
        public bool IsEmpty => _values.Count == 0;

        public static NavigationParameters Of(string key, int value) =>
            new(new Dictionary<string, string>
            {
                [key] = value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });

        public static NavigationParameters Of(string key, string value) =>
            new(new Dictionary<string, string> { [key] = value });

        public string? GetString(string key) =>
            _values.TryGetValue(key, out string? value) ? value : null;

        public int? GetInt(string key) =>
            _values.TryGetValue(key, out string? value)
            && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : null;

        /// <summary>نسخة بمفتاح إضافي/مستبدل دون تعديل الأصل.</summary>
        public NavigationParameters With(string key, string value)
        {
            var copy = new Dictionary<string, string>(_values, StringComparer.Ordinal)
            {
                [key] = value
            };
            return new NavigationParameters(copy);
        }

        public bool Equals(NavigationParameters? other) =>
            other != null
            && _values.Count == other._values.Count
            && _values.All(pair =>
                other._values.TryGetValue(pair.Key, out string? value)
                && string.Equals(pair.Value, value, StringComparison.Ordinal));

        public override bool Equals(object? obj) =>
            Equals(obj as NavigationParameters);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var pair in _values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                hash.Add(pair.Key, StringComparer.Ordinal);
                hash.Add(pair.Value, StringComparer.Ordinal);
            }
            return hash.ToHashCode();
        }

        public override string ToString() => IsEmpty
            ? "(بلا بارامترات)"
            : string.Join("، ", _values
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => $"{p.Key}={p.Value}"));
    }

    /// <summary>مفاتيح بارامترات الروابط العميقة الثابتة.</summary>
    public static class ShellParameterKeys
    {
        public const string ClientId = "clientId";
        public const string SupplierId = "supplierId";
        public const string EmployeeId = "employeeId";
        public const string ProjectId = "projectId";
        public const string ContractId = "contractId";

        /// <summary>مصدر العقد (ترخيص/إشراف) لأن المعرفات تتكرر بين الجدولين.</summary>
        public const string ContractSource = "contractSource";
        public const string InvoiceId = "invoiceId";
        public const string ExpenseId = "expenseId";
        public const string WorkflowId = "workflowId";
        public const string DocumentId = "documentId";
        public const string QuoteRequestId = "quoteRequestId";
        public const string AssociationId = "associationId";

        /// <summary>نية إجراء عند الفتح (add مثلًا) تنفذها الصفحة المحوَّلة.</summary>
        public const string Intent = "intent";

        /// <summary>تمرير لقسم داخل الصفحة (cloudSync مثلًا في صفحة النسخ الاحتياطي).</summary>
        public const string Section = "section";
    }

    /// <summary>قيم نية الإجراء المعروفة.</summary>
    public static class ShellIntents
    {
        public const string Add = "add";

        /// <summary>تسجيل دفعة عميل عند فتح حسابات العملاء.</summary>
        public const string AddPayment = "add-payment";
    }

    /// <summary>
    /// مجموعة تنقل في الشريط الجانبي (العملاء/المواقع/الحسابات...)
    /// كما في الصورة المعتمدة. المفتاح ثابت، والعنوان عربي.
    /// </summary>
    public sealed record ShellRouteGroup(
        string Key,
        string Title,
        string Icon,
        int Order,
        bool ExpandedByDefault);

    /// <summary>
    /// وجهة واحدة في سجل الـShell المركزي. هذا هو المصدر الوحيد:
    /// الشريط الجانبي والقائمة العلوية والبحث والإشعارات والإجراءات
    /// المثبتة والمساعدة تستهلكه، ولا قوائم تنقل موازية بعده.
    /// المفاتيح القديمة (زر الشريط/بطاقة الرئيسية/نوع النافذة)
    /// جسور توافق مؤقتة تُحذف عند تحويل كل صفحة، ووجودها هنا
    /// يمنع تباعد الصلاحيات بين القوائم القائمة أثناء الانتقال.
    /// </summary>
    public sealed record ShellRoute(
        string Key,
        string Title,
        string GroupKey,
        string Icon,
        AppPermission Permission,
        ShellRouteKind Kind,
        string Keywords,
        int Order,
        bool ShowInSidebar = true,
        bool QuickActionEligible = false,
        bool Pinnable = false,
        ShellReusePolicy Reuse = ShellReusePolicy.Recreate,
        AppPermission? AdditionalPermission = null,
        string? LegacySidebarButton = null,
        string? LegacyHomeKey = null,
        string? LegacyWindowTypeName = null,
        string? HelpKey = null,
        string? LegacyReason = null)
    {
        /// <summary>مفتاح المساعدة الفعلي: الصريح أو مفتاح الرئيسية القديم.</summary>
        public string? EffectiveHelpKey => HelpKey ?? LegacyHomeKey;
    }

    /// <summary>
    /// عقد دورة حياة صفحة مستضافة. الصفحات المحوَّلة في الموجات
    /// التالية تنفذه؛ الصفحات القائمة التي لا تنفذه تعمل كما هي
    /// (المحوّل يغطي حارس التغييرات للنوافذ القديمة).
    /// </summary>
    public interface IShellPageLifecycle
    {
        /// <summary>أول تفعيل، ببارامترات الرابط العميق.</summary>
        void OnShellInitialize(NavigationParameters parameters);

        /// <summary>
        /// إعادة تفعيل بعد غياب: حدّث ما قد يكون تقادم فقط،
        /// ولا تعيد تحميل الثقيل بلا سبب.
        /// </summary>
        void OnShellRefresh(NavigationParameters parameters);

        /// <summary>مغادرة نهائية: إلغاء اشتراكات وموارد.</summary>
        void OnShellDispose();
    }

    /// <summary>
    /// مصدر حالة «تغييرات غير محفوظة» لصفحة مستضافة: نفس عقد
    /// الحارس المركزي القائم (حفظ/تجاهل بمسارات الصفحة نفسها)،
    /// بلا نافذة. المحوّل يعرض حوار الحارس نفسه بمالك هو الـShell.
    /// </summary>
    public interface IShellDirtySource : IUnsavedChangesSource
    {
    }

    /// <summary>نتيجة محاولة تنقل، بسبب عربي جاهز للعرض عند الرفض.</summary>
    public enum NavigationOutcome
    {
        Navigated,
        AlreadyThere,
        UnknownRoute,
        PermissionDenied,
        CancelledByUnsavedGuard,
        Failed
    }

    public sealed record NavigationResult(
        NavigationOutcome Outcome,
        ShellRoute? Route,
        string? ArabicReason = null)
    {
        public bool Succeeded =>
            Outcome is NavigationOutcome.Navigated
                or NavigationOutcome.AlreadyThere;
    }
}
