using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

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
        
        public static BitmapSource LogoImage
        {
            get
            {
                try
                {
                    if (HasLogo)
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.UriSource = new Uri(LogoPath);
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        return bitmap;
                    }
                }
                catch (Exception)
                {
                    System.Diagnostics.Debug.WriteLine($"Error loading logo: ");
                }
                return null!;
            }
        }
        
        // دالة لتحديث معلومات الشركة في جميع النوافذ المفتوحة
        public static void RefreshCompanyInfoAllWindows()
        {
            // يمكن استدعاء هذه الدالة عند تغيير الإعدادات
            // لتحديث جميع النوافذ المفتوحة بمعلومات الشركة الجديدة
            foreach (Window window in Application.Current.Windows)
            {
                if (window is ICompanyInfoContainer container)
                {
                    container.RefreshCompanyInfo();
                }
            }
        }
    }
    
    // Interface للنوافذ التي تحتوي على معلومات الشركة
    public interface ICompanyInfoContainer
    {
        void RefreshCompanyInfo();
    }
}
