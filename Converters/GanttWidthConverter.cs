using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SimpleAccountingAppNew.Converters
{
    public class GanttWidthConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length >= 2 && values[0] is decimal progress && values[1] is double containerWidth)
            {
                // حساب العرض بناءً على النسبة (0-100%)
                var width = (double)(progress / 100m) * (containerWidth - 85); // 85 = 80 (نص) + 5 (هامش)
                return Math.Max(width, 20); // حد أدنى 20 بكسل
            }
            return 20.0;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
