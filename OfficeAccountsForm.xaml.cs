using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول OfficeAccountsContent: يحافظ على نقطة الدخول
    /// الحالية (OfficeAccountsForm) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class OfficeAccountsForm : Window
    {
        public OfficeAccountsContent PageContent { get; }

        public OfficeAccountsForm(int? preselectedExpenseId = null)
        {
            InitializeComponent();
            PageContent = new OfficeAccountsContent(preselectedExpenseId);
            Content = PageContent;
        }
    }
}
