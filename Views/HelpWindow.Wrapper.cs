// HelpWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is HelpWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new HelpWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class HelpWindow : Window
    {
        public HelpWindowContent HostedContent { get; }

        public HelpWindow(Action<string> openScreen)
        {
            InitializeComponent();
            HostedContent = new HelpWindowContent(openScreen);
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }
    }
}
