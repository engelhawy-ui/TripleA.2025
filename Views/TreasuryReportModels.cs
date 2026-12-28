// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من TreasuryReportsPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    // Supporting classes
    public class TreasuryReportTransaction
    {
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal Balance { get; set; }
    }

    public class BalanceHistoryItem
    {
        public string Date { get; set; } = string.Empty;
        public decimal Balance { get; set; }
    }

    // Value Converter for NetToday color
    public class NetTodayColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is decimal netValue)
            {
                if (netValue > 0) return SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessTextBrush");
                if (netValue < 0) return SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush");
                return SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush");
            }
            return SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush");
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
