// UserManagementPage.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is UserManagementPageContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new UserManagementPage(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class UserManagementPage : Window
    {
        public UserManagementPageContent HostedContent { get; }

        public UserManagementPage()
        {
            InitializeComponent();
            HostedContent = new UserManagementPageContent();
            Content = HostedContent;
            HostedContent.RegisterStandaloneLeaveGuard(this);
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}
