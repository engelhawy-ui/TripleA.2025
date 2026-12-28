// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierAccountStatementContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>لقطة بيانات كشف حساب مورد لحظة التصدير/الطباعة (بيانات صرفة قابلة للاختبار).</summary>
    public sealed class SupplierStatementSnapshot
    {
        public string OfficeName { get; set; } = string.Empty;
        public string? LogoPath { get; set; }
        public string SupplierName { get; set; } = string.Empty;

        /// <summary>اسم العميل المفلتر به، أو null يعني كل العملاء.</summary>
        public string? ClientFilterName { get; set; }

        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }

        /// <summary>الرصيد قبل الفترة (فواتير سابقة − مدفوعات سابقة، بنفس فلتر العميل).</summary>
        public decimal OpeningBalance { get; set; }

        /// <summary>كل فواتير الفترة بالفلاتر؛ الباني يفصل فواتير المكتب
        /// (المدين) عن فواتير العميل المباشرة (توثيقية خارج الرصيد).</summary>
        public List<PurchaseInvoice> Invoices { get; set; } = new();
        public List<SupplierPayment> Payments { get; set; } = new();

        /// <summary>حركات فواتير مستخلصات المقاول بدافع المكتب
        /// في الفترة (مدين إجمالي/دائن خصومات وإشعارات).</summary>
        public IReadOnlyList<FinancialSummaryService
            .SupplierCertificateLedgerMovement>
            CertificateMovements { get; set; } =
            Array.Empty<FinancialSummaryService
                .SupplierCertificateLedgerMovement>();
        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? UserName { get; set; }
    }

    public class AccountEntry : INotifyPropertyChanged
    {
        private decimal? _debit;
        private decimal? _credit;
        private decimal? _balance;

        /// <summary>تاريخ الحركة؛ null لصفوف العناوين التوثيقية
        /// والتنبيهات حتى لا يظهر تاريخ مضلل لصف ليس حركة.</summary>
        public DateTime? Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? InvoiceNumber { get; set; }
        public string? ClientName { get; set; }

        /// <summary>مدين الصف؛ null يعني خلية فارغة (عنوان/دفعة/توثيقي)
        /// لا صفرًا يوهم بحركة.</summary>
        public decimal? Debit
        {
            get => _debit;
            set
            {
                if (_debit != value)
                {
                    _debit = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal? Credit
        {
            get => _credit;
            set
            {
                if (_credit != value)
                {
                    _credit = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal? Balance
        {
            get => _balance;
            set
            {
                if (_balance != value)
                {
                    _balance = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Type { get; set; } = string.Empty;

        /// <summary>
        /// مبلغ توثيقي لصفوف فواتير العميل المباشرة فقط — لا يدخل
        /// المدين/الدائن/الرصيد، ويظهر في البيان حتى يقرأ في الشاشة.
        /// </summary>
        public decimal DocumentaryAmount { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
