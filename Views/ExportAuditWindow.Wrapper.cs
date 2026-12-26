// ExportAuditWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is ExportAuditWindowContent (hostable inside the Shell); this wrapper
// keeps every existing entry point working unchanged.
using System.Windows;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Views
{
    public partial class ExportAuditWindow : Window
    {
        public ExportAuditWindowContent HostedContent { get; }

        public ExportAuditWindow()
        {
            InitializeComponent();
            HostedContent = new ExportAuditWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.Cleanup();
        }

        // يبقى متاحًا على الاسم الأصلي كما تستخدمه الشاشات والاختبارات.
        public static bool CanViewAuditLog(UserRole? role) =>
            ExportAuditWindowContent.CanViewAuditLog(role);

    }
}
