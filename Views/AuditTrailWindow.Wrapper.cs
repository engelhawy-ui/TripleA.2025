// AuditTrailWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is AuditTrailWindowContent (hostable inside the Shell); this wrapper
// keeps every existing entry point working unchanged.
using System.Windows;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Views
{
    public partial class AuditTrailWindow : Window
    {
        public AuditTrailWindowContent HostedContent { get; }

        public AuditTrailWindow()
        {
            InitializeComponent();
            HostedContent = new AuditTrailWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.Cleanup();
        }

        public static bool CanViewAuditTrail(UserRole? role) =>
            AuditTrailWindowContent.CanViewAuditTrail(role);

    }
}
