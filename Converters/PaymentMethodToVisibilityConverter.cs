using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SimpleAccountingAppNew.Converters
{
    public class PaymentMethodToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string paymentMethod && parameter is string targetMethod)
            {
                return paymentMethod == targetMethod ? Visibility.Visible : Visibility.Collapsed;
            }
            return Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}