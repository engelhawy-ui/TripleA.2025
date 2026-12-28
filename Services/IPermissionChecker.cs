using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عقد فحص الصلاحية لخدمات النواة القابلة للحقن: قراءة
    /// فقط فوق مصفوفة الصلاحيات الواحدة القائمة
    /// (PermissionService) وجلسة سطح المكتب الحالية، بلا
    /// حوارات ولا تحذيرات عرض — العرض مسؤولية المضيف.
    ///
    /// مكانه بجانب تنفيذه لا في Services/Contracts لأن
    /// AppPermission نفسه معرّف في فضاء الخدمات اليوم؛ نقله
    /// لطبقة العقود موجة ميكانيكية لاحقة عند فصل المصفوفة
    /// النقية عن جلسة سطح المكتب (docs/ARCHITECTURE-LAYERS.md)،
    /// ولا تُبنى مصفوفة ثانية للويب أو لغيره.
    /// المحوّل: Services/Composition/CoreServiceAdapters.cs.
    /// </summary>
    public interface IPermissionChecker
    {
        /// <summary>هل يملك الدور الصلاحية؟ دور فارغ = لا.</summary>
        bool Can(UserRole? role, AppPermission permission);

        /// <summary>دور جلسة سطح المكتب الحالية أو null بلا دخول.</summary>
        UserRole? CurrentRole { get; }

        /// <summary>هل يملك مستخدم الجلسة الحالية الصلاحية؟</summary>
        bool CanCurrentUser(AppPermission permission);

        /// <summary>
        /// رفض خدمة: مستخدم مسجل فعلًا ولا يملك الصلاحية.
        /// غياب الجلسة (اختبارات/مسارات داخلية) ليس رفضًا هنا؛
        /// حراس الواجهة يرفضونه كما هو قائم.
        /// </summary>
        bool IsDeniedForLoggedInUser(AppPermission permission);
    }
}
