using System;
using System.Reflection;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مصدر عرض إصدار البرنامج الواحد: رقم الإصدار يُكتب مرة
    /// واحدة في SimpleAccountingAppNew.csproj ‏(Version) ويولّد
    /// منه SDK سمات التجميع، وكل الشاشات (القائمة الجانبية،
    /// حول، الرئيسية الكلاسيكية، فحص التحديثات) تقرأ من هنا —
    /// لا أرقام مكتوبة يدويًا في الشاشات ولا قراءة version.json
    /// للعرض، فلا يتجمد الرقم ولا يختلف بين مكان وآخر.
    /// version.json يبقى ملف حزمة التحديث الجزئي الذي ينتجه
    /// سكربت الإصدار من نفس الرقم، لا مصدر عرض.
    /// </summary>
    public static class AppVersion
    {
        private static readonly Version CurrentVersion = ReadAssemblyVersion();

        /// <summary>الرقم الرقمي ثلاثيًا مثل 3.0.0 (للمقارنة).</summary>
        public static string Numeric =>
            $"{CurrentVersion.Major}.{CurrentVersion.Minor}." +
            $"{Math.Max(0, CurrentVersion.Build)}";

        /// <summary>صيغة العرض للمستخدم مثل v3.0.0.</summary>
        public static string Display => "v" + Numeric;

        private static Version ReadAssemblyVersion()
        {
            Assembly assembly = typeof(AppVersion).Assembly;
            string? informational = assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (TryParse(informational, out Version parsed))
                return parsed;
            return assembly.GetName().Version ?? new Version(0, 0, 0);
        }

        /// <summary>
        /// v3.0.0 أو 3.0.0 أو 3.0.0+بصمة بناء ← Version ثلاثي.
        /// </summary>
        internal static bool TryParse(string? text, out Version version)
        {
            version = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(text))
                return false;
            string clean = text.Trim().TrimStart('v', 'V');
            int plus = clean.IndexOf('+');
            if (plus >= 0)
                clean = clean[..plus];
            int dash = clean.IndexOf('-');
            if (dash >= 0)
                clean = clean[..dash];
            if (!Version.TryParse(clean, out Version? parsed)
                || parsed == null)
                return false;
            version = new Version(
                parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
            return true;
        }
    }
}
