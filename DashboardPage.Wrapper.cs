// DashboardPage.Wrapper.cs
// [W2 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is DashboardPageContent (hostable inside the Shell); this
// wrapper keeps every existing entry point working unchanged
// (new DashboardPage() + Show/ShowDialog/Owner, WindowStateService
// transitions, title/size). HostedContent is the explicit typed
// entry the Shell interception reads (ReadyContentOf) so the ready
// instance is hosted as-is instead of rebuilt. The board is
// read-only, so no leave-guard registration is needed here.
using System.Windows;

namespace SimpleAccountingAppNew
{
    public partial class DashboardPage : Window
    {
        public DashboardPageContent HostedContent { get; }

        public DashboardPage()
        {
            InitializeComponent();
            HostedContent = new DashboardPageContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}
