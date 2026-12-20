using System;
using System.Globalization;
using System.Windows.Data;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Converters
{
    /// <summary>
    /// عرض عشري بلا تقريب فاقد في الجداول والخانات: N2 كان
    /// يخفي كسورًا بعد منزلتين فيظهر السعر/المساحة مقربًا،
    /// وحفظ النموذج بعدها يثبّت التقريب صامتًا.
    /// </summary>
    public sealed class LosslessDecimalConverter : IValueConverter
    {
        public object Convert(object value, Type targetType,
            object parameter, CultureInfo culture) =>
            value is decimal number
                ? DecimalText.FormatLossless(number)
                : value?.ToString() ?? string.Empty;

        public object ConvertBack(object value, Type targetType,
            object parameter, CultureInfo culture) =>
            decimal.TryParse(value?.ToString(),
                NumberStyles.Number, CultureInfo.InvariantCulture,
                out decimal number)
                ? number
                : Binding.DoNothing;
    }
}
