// AboutWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is AboutWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new AboutWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class AboutWindow : Window
    {
        public AboutWindowContent HostedContent { get; }

        public AboutWindow()
        {
            InitializeComponent();
            HostedContent = new AboutWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }

        public string Version
        {
            get => HostedContent.Version;
            set => HostedContent.Version = value;
        }
    }
}
