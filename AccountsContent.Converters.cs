// محوّلا نوع الحركة والعملة الأجنبية للعرض.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{

    // تحويل نوع المعاملة إلى اسم عربي للعرض والطباعة بدل اسم الـ enum الإنجليزي
    public class TransactionTypeArabicConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return value is TransactionType type ? type switch
            {
                TransactionType.Income => "وارد",
                TransactionType.Expense => "مصروف",
                TransactionType.CostOfPurchase => "تكلفة مشتريات",
                TransactionType.TreasuryTransfer => "تحويل خزينة",
                TransactionType.PettyCash => "عهدة",
                TransactionType.Deposit => "إيداع",
                TransactionType.Withdrawal => "سحب",
                TransactionType.Transfer => "تحويل",
                TransactionType.IssueCommitment => "التزام",
                TransactionType.PaySupplier => "دفع مورد",
                TransactionType.CustomerPayment => "دفعة عميل",
                TransactionType.OfficeExpense => "مصروف مكتب",
                TransactionType.SupervisionFeeAccrual => "أتعاب إشراف مستحقة",
                _ => "أخرى"
            } : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotImplementedException();
    }

    // عمود «عملة الدفع» في سجل الحركات: وصف الدفعة الأجنبية
    // الصريح، و«جنيه مصري» لغيرها حتى لا يبدو الفراغ نقصًا.
    public class ForeignCurrencyDisplayConverter
        : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => value is Transaction transaction
                ? ForeignCurrencyPaymentLogic.Describe(transaction)
                  ?? "جنيه مصري (EGP)"
                : string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotImplementedException();
    }
}
