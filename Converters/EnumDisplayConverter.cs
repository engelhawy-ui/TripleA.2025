// EnumDisplayConverter.cs
using System;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Windows.Data;

namespace SimpleAccountingAppNew.Converters
{
    /// <summary>
    /// Converter لعرض الاسم العربي من Display attribute في Enum
    /// </summary>
    public class EnumDisplayConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null)
                return string.Empty;

            var enumType = value.GetType();
            if (!enumType.IsEnum)
                return value.ToString() ?? string.Empty;

            // الحصول على الاسم من Display attribute
            var fieldName = value.ToString();
            var field = enumType.GetField(fieldName ?? string.Empty);
            if (field == null)
                return value.ToString() ?? string.Empty;

            var displayAttribute = field.GetCustomAttribute<DisplayAttribute>();
            return displayAttribute?.GetName() ?? value.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
