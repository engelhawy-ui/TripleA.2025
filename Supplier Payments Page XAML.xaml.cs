using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول SupplierPaymentsContent: يحافظ على نقطة الدخول
    /// الحالية (SupplierPaymentsPage) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class SupplierPaymentsPage : Window, ICompanyInfoContainer
    {
        public SupplierPaymentsContent PageContent { get; }

        public SupplierPaymentsPage()
        {
            InitializeComponent();
            PageContent = new SupplierPaymentsContent();
            Content = PageContent;
        }

        public void RefreshCompanyInfo() => PageContent.RefreshCompanyInfo();
    }
}
