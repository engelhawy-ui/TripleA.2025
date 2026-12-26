using System;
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
            RefreshCompanyInfo();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            WindowStateService.Navigate(this, new HomePage());

        /// <summary>
        /// عنوان نافذة التوافق باسم الشركة كما كان قبل التحويل؛
        /// المحتوى المستضاف نفسه لا يلمس عنوان مضيفه أبدًا.
        /// </summary>
        public void RefreshCompanyInfo()
        {
            try
            {
                if (SettingsManager.CurrentSettings != null
                    && !string.IsNullOrEmpty(
                        SettingsManager.CurrentSettings.CompanyName))
                {
                    Title = $"ملخص العملاء - {SettingsManager.CurrentSettings.CompanyName}";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Error refreshing company info: {ex.Message}");
            }
        }
    }
}
