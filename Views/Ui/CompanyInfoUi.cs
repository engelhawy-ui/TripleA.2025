// CompanyInfoUi.cs
// طبقة الواجهة: جزء WPF الذي كان داخل
// Services/CompanyInfoService (صورة الشعار كـBitmapSource
// وتحديث النوافذ المفتوحة) — نُقل حرفيًا في موجة حدود
// الطبقات 2026-12-26، وبقيت الخدمة بيانات فقط.
// لا مستدعي حاليًا لصورة الشعار ولا لتحديث النوافذ
// (الشريط الجانبي يحمّل الشعار بنفسه من LogoPath)،
// لكن ICompanyInfoContainer منفَّذة في أربع شاشات محتوى
// (حسابات/عملاء/ملخص عملاء/مدفوعات موردين) تستورد
// Services — ففضاء الاسم باقٍ كما كان قبل النقل مؤقتًا
// كسائر محولات Views/Ui المنقولة، حتى لا تنكسر نقاط
// النداء؛ الحدّ بالمجلد لا بالاسم (مراجعة المشرف ب).
using System.Windows;
using System.Windows.Media.Imaging;

namespace SimpleAccountingAppNew.Services
{
    public static class CompanyInfoUi
    {
        public static BitmapSource LogoImage
        {
            get
            {
                try
                {
                    if (CompanyInfoService.HasLogo)
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.UriSource = new Uri(
                            CompanyInfoService.LogoPath);
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        return bitmap;
                    }
                }
                catch (Exception)
                {
                    System.Diagnostics.Debug.WriteLine(
                        "Error loading logo: ");
                }
                return null!;
            }
        }

        // تحديث معلومات الشركة في جميع النوافذ المفتوحة
     }

    // واجهة النوافذ التي تحتوي على معلومات الشركة
    public interface ICompanyInfoContainer
    {
        void RefreshCompanyInfo();
    }
}
