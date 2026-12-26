// ReportsCenterWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is ReportsCenterWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new ReportsCenterWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class ReportsCenterWindow : Window
    {
        public ReportsCenterWindowContent HostedContent { get; }

        public ReportsCenterWindow()
        {
            InitializeComponent();
            HostedContent = new ReportsCenterWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }
    }
}
