// AdvancedReportsWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is AdvancedReportsWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new AdvancedReportsWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class AdvancedReportsWindow : Window
    {
        public AdvancedReportsWindowContent HostedContent { get; }

        public AdvancedReportsWindow()
        {
            InitializeComponent();
            HostedContent = new AdvancedReportsWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }
    }
}
