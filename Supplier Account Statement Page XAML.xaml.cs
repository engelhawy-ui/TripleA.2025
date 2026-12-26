using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول SupplierAccountStatementContent: يحافظ على نقطة الدخول
    /// الحالية (SupplierAccountStatementPage) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class SupplierAccountStatementPage : Window
    {
        public SupplierAccountStatementContent PageContent { get; }

        public SupplierAccountStatementPage()
        {
            InitializeComponent();
            PageContent = new SupplierAccountStatementContent();
            Content = PageContent;
        }
    }
}
