using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول AccountsContent: يحافظ على نقطة الدخول
    /// الحالية (AccountsForm) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class AccountsForm : Window, ICompanyInfoContainer
    {
        public AccountsContent PageContent { get; }

        public AccountsForm(int? preselectedClientId = null)
        {
            InitializeComponent();
            PageContent = new AccountsContent(preselectedClientId);
            Content = PageContent;
        }

        public void RefreshCompanyInfo() => PageContent.RefreshCompanyInfo();
    }
}
