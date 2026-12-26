// TreasuryReportsPage.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is TreasuryReportsPageContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new TreasuryReportsPage(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class TreasuryReportsPage : Window
    {
        public TreasuryReportsPageContent HostedContent { get; }

        public TreasuryReportsPage()
        {
            InitializeComponent();
            HostedContent = new TreasuryReportsPageContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }
    }
}
