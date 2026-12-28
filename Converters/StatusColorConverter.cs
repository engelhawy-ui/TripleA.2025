using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace SimpleAccountingAppNew.Converters
{
    public class StatusColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // رموز نص الحالة الدلالية: تُستعمل لنص الحالة ونقطتها،
            // فتبقى مقروءة على السطح في الفاتح والداكن معًا.
            string key = value is string status ? status switch
            {
                "مكتملة" => "UiSuccessTextBrush",
                "قيد التنفيذ" => "UiWarningTextBrush",
                "تم التقديم" => "UiPrimaryTextBrush",
                "قيد المراجعة" => "UiPurpleTextBrush",
                "مطلوب استيفاء" => "UiWarningTextBrush",
                "متوقفة" => "UiDangerTextBrush",
                "ملغاة" => "UiTextSecondaryBrush",
                "متخطاة" => "UiTextSecondaryBrush",
                _ => "UiTextMutedBrush"
            } : "UiTextMutedBrush";
            return SimpleAccountingAppNew.Services.ThemeService.Brush(key);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
