// CustomReportWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is CustomReportWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new CustomReportWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class CustomReportWindow : Window
    {
        public CustomReportWindowContent HostedContent { get; }

        public CustomReportWindow()
        {
            InitializeComponent();
            HostedContent = new CustomReportWindowContent();
            Content = HostedContent;
            HostedContent.RegisterStandaloneLeaveGuard(this);
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}
