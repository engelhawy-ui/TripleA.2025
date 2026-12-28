using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public static class CompanyInfoService
    {
        public static string CompanyName => SettingsManager.CurrentSettings?.CompanyName ?? "اسم المكتب الافتراضي";
        
        public static string LogoPath => SettingsManager.CurrentSettings?.LogoPath ?? string.Empty;

        // واتساب وموقع المكتب من الإعدادات الموحدة؛ فارغان إن لم
        // يعبّئهما المستخدم — لا قيمة مخترعة أبدًا. تُدفع القيمتان
        // هنا عند تحميل/حفظ الإعدادات (SettingsManager) بدل قراءة
        // الإعدادات عند كل تصدير، حتى لا يلمس توليد التقارير ملف
        // إعدادات الجهاز في الاختبارات أو خارج واجهة المستخدم.
        private static string _officeWhatsApp = string.Empty;
        private static string _officeWebsite = string.Empty;

        public static string OfficeWhatsApp => _officeWhatsApp;

        public static string OfficeWebsite => _officeWebsite;

        internal static void SetOfficeContact(string? whatsApp, string? website)
        {
            _officeWhatsApp = whatsApp?.Trim() ?? string.Empty;
            _officeWebsite = website?.Trim() ?? string.Empty;
        }
        
        public static bool HasLogo => !string.IsNullOrEmpty(LogoPath) && File.Exists(LogoPath);
        // صورة الشعار وتحديث النوافذ المفتوحة طبقة واجهة:
        // Views/Ui/CompanyInfoUi.cs (فصل حدود 2026-12-26) —
        // هذه الخدمة بيانات فقط فيستهلكها أي مضيف (ويب لاحقًا).
    }
}
