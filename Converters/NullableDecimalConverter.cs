using System;
using System.Globalization;
using System.Windows.Data;

namespace SimpleAccountingAppNew.Converters
{
    public class NullableDecimalConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is decimal decimalValue)
            {
                return decimalValue.ToString();
            }
            else if (value == null)
            {
                return string.Empty;
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string stringValue)
            {
                if (string.IsNullOrWhiteSpace(stringValue))
                    return null!;

                if (decimal.TryParse(stringValue, out decimal result))
                    return (decimal?)result;
            }
            return null!;
        }
    }
}
