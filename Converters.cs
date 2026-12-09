using System;
using System.Globalization;
using System.Windows.Data;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    public class SupervisionFeeTypeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is SupervisionFeeType feeType)
            {
                return feeType == SupervisionFeeType.FixedAmount ? "مبلغ ثابت" : "نسبة مئوية";
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class ContractTypeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ContractType contractType)
            {
                return contractType == ContractType.LandLicenseContract ? "ترخيص قطعة أرض" : "إشراف على التنفيذ";
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
