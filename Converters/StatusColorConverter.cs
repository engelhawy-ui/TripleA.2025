using System;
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
            if (value is string status)
            {
                return status switch
                {
                    "مكتملة" => new SolidColorBrush(Color.FromRgb(39, 174, 96)),    // #27AE60
                    "قيد التنفيذ" => new SolidColorBrush(Color.FromRgb(243, 156, 18)), // #F39C12
                    "تم التقديم" => new SolidColorBrush(Color.FromRgb(52, 152, 219)),   // #3498DB
                    "قيد المراجعة" => new SolidColorBrush(Color.FromRgb(155, 89, 182)), // #9B59B6
                    "مطلوب استيفاء" => new SolidColorBrush(Color.FromRgb(230, 126, 34)), // #E67E22
                    "متوقفة" => new SolidColorBrush(Color.FromRgb(231, 76, 60)),      // #E74C3C
                    "ملغاة" => new SolidColorBrush(Color.FromRgb(149, 165, 166)),    // #95A5A6
                    "متخطاة" => new SolidColorBrush(Color.FromRgb(149, 165, 166)),    // #95A5A6
                    "لم تبدأ" => new SolidColorBrush(Color.FromRgb(189, 195, 200)),   // #BDC3C7
                    _ => new SolidColorBrush(Color.FromRgb(189, 195, 200))             // #BDC3C7
                };
            }
            return new SolidColorBrush(Color.FromRgb(189, 195, 200)); // #BDC3C7
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
