using System;
using System.Globalization;
using System.Windows.Data;

namespace SimpleAccountingAppNew.Converters
{
    public class ObjectToBooleanConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // 1. لو لم يوجد بارامتر، يتحقق فقط إذا كان الكائن موجوداً أم لا (للأزرار والـ IsEnabled)
            if (parameter == null)
            {
                return value != null;
            }

            // 2. التعامل مع الأرقام والأرصدة إذا تم تمرير بارامتر (positive, negative, zero)
            string param = parameter.ToString()?.ToLower() ?? string.Empty;

            decimal number = 0;
            if (value is decimal decVal) number = decVal;
            else if (value is double dblVal) number = (decimal)dblVal;
            else if (value is int intVal) number = intVal;
            else if (value != null && decimal.TryParse(value.ToString(), out decimal parsed)) number = parsed;
            else
            {
                // لو القيمة غير رقمية وتم طلب شرط معين
                if (param == "positive") return value != null;
                return false;
            }

            if (param == "positive")
                return number > 0;
            if (param == "negative")
                return number < 0;
            if (param == "zero")
                return number == 0;

            return value != null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}