// AISettingsWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is AISettingsWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new AISettingsWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views.Settings
{
    public partial class AISettingsWindow : Window
    {
        public AISettingsWindowContent HostedContent { get; }

        public AISettingsWindow()
        {
            InitializeComponent();
            HostedContent = new AISettingsWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }
    }
}
