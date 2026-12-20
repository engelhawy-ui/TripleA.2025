using System;
using System.Linq;
using System.Text;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// قاعدة اسم المستخدم الواحدة لكل المسارات (أول تشغيل، إدارة
    /// المستخدمين، تسجيل الدخول، حد المحاولات): كانت الإدارة
    /// تمنع التكرار بلا حساسية لحالة الحروف بينما الدخول يطابق
    /// حرفيًا، فحساب «Ahmed» لا يدخل بـ«ahmed» رغم أن إنشاء
    /// الثاني ممنوع كتكرار، وأول تشغيل وحده يمنع المسافات
    /// ويقيّد الطول. الآن: التطبيع واحد (قصّ + FormKC)،
    /// والمقارنة بمفتاح بلا حساسية للحالة، وصلاحية الاسم الجديد
    /// واحدة. حسابات قائمة بأسماء خارج القاعدة (بمسافة مثلًا)
    /// تبقى تدخل كما هي؛ القاعدة تحكم الإنشاء وإعادة التسمية فقط.
    /// </summary>
    public static class UsernameRules
    {
        public const int MinLength = 3;
        public const int MaxLength = 50;

        /// <summary>الصيغة المعروضة/المخزنة: مقصوصة ومطبّعة Unicode.</summary>
        public static string Normalize(string? username) =>
            (username ?? string.Empty).Trim().Normalize(NormalizationForm.FormKC);

        /// <summary>مفتاح المقارنة والتفرد وحد المحاولات.</summary>
        public static string Key(string? username) =>
            Normalize(username).ToUpperInvariant();

        public static bool Equals(string? a, string? b) =>
            string.Equals(Key(a), Key(b), StringComparison.Ordinal);

        /// <summary>صلاحية اسم جديد (إنشاء أو إعادة تسمية).</summary>
        public static bool IsValidNew(string? username)
        {
            string name = Normalize(username);
            return name.Length >= MinLength
                   && name.Length <= MaxLength
                   && !name.Any(char.IsWhiteSpace);
        }

        public const string InvalidNewMessage =
            "اسم المستخدم يجب أن يكون من 3 إلى 50 حرفًا وبدون مسافات.";
    }
}
