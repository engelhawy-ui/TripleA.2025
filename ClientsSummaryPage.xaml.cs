using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper توافق رقيق حول <see cref="ClientsSummaryPageContent"/>
    /// حتى يبقى كل مستدعٍ قائم (<c>new ClientsSummaryPage()</c>)
    /// يعمل كما كان: نفس العنوان والحجم، وتنظيف السياق المشترك
    /// عند الإغلاق كما كان. داخل Shell يُستضاف المحتوى مباشرة.
    /// </summary>
    public partial class ClientsSummaryPage : Window, ICompanyInfoContainer
    {
        private readonly ClientsSummaryPageContent _content;

        public ClientsSummaryPage() : this(null)
        {
        }

        public ClientsSummaryPage(int? preselectedClientId)
        {
            InitializeComponent();
            _content = new ClientsSummaryPageContent(preselectedClientId);
            ContentHost.Content = _content;
            Closing += (_, _) => _content.OnHostLeaving();
            // عنوان النافذة باسم الشركة كما كان يُضبط في المحتوى
            _content.RefreshCompanyInfo();
        }

        public void RefreshCompanyInfo() => _content.RefreshCompanyInfo();
    }
}
