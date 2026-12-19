using System;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace SimpleAccountingAppNew.Converters
{
    /// <summary>
    /// تحميل صورة من مسار دون قفل ملفها: البث يُفتح ويُغلق داخل
    /// التحويل مع CacheOption.OnLoad، فالصورة المعروضة نسخة في
    /// الذاكرة ولا يبقى مقبض على القرص يمنع حذف الملف أو
    /// استبداله أثناء عرضها (على عكس ربط Image.Source بمسار
    /// نصي مباشرة، الذي يبقي الملف مفتوحًا). ConverterParameter
    /// اختياري: عرض فك ترميز أقصى بالبكسل للبطاقات المصغرة حتى
    /// لا تُفك صورة كاملة الحجم لعرض 200 بكسل.
    /// </summary>
    public class FilePathToImageSourceConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // الامتدادات القابلة للمعاينة من القائمة المشتركة
            // (ImagePreviewSupport): ما يفكّه WIC المدمج فعلًا
            // شاملًا TIFF الذي كان يُفرَّغ رغم دعمه، وبلا WebP
            // التي مرمّزها اختياري فتفرغ صامتة على جهاز بلا إضافة.
            if (value is string imagePath &&
                ImagePreviewSupport.IsPreviewableImage(imagePath) &&
                File.Exists(imagePath))
            {
                try
                {
                    BitmapImage bitmap = new();
                    using (FileStream stream = File.OpenRead(imagePath))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        if (parameter != null &&
                            int.TryParse(parameter.ToString(),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int decodeWidth) &&
                            decodeWidth > 0)
                        {
                            bitmap.DecodePixelWidth = decodeWidth;
                        }
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                    }
                    if (bitmap.CanFreeze)
                        bitmap.Freeze();
                    return bitmap;
                }
                catch (Exception)
                {
                    return null!;
                }
            }
            return null!;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
