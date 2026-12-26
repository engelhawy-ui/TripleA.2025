using System.Windows;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول TreasuryHistoryContent: يحافظ على نقطة الدخول
    /// الحالية (TreasuryHistoryWindow) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class TreasuryHistoryWindow : Window
    {
        public TreasuryHistoryContent PageContent { get; }

        public TreasuryHistoryWindow()
        {
            InitializeComponent();
            PageContent = new TreasuryHistoryContent();
            Content = PageContent;
        }
    }
}
