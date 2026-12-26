// BackupRestoreWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is BackupRestoreWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new BackupRestoreWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class BackupRestoreWindow : Window
    {
        public BackupRestoreWindowContent HostedContent { get; }

        public BackupRestoreWindow(bool scrollToCloudSync = false)
        {
            InitializeComponent();
            HostedContent = new BackupRestoreWindowContent(
                scrollToCloudSync);
            Content = HostedContent;
            // إغلاق النافذة الكلاسيكية لا يفقد تعديل إعدادات
            // النسخ/التشفير غير المحفوظ صامتًا
            HostedContent.RegisterStandaloneLeaveGuard(this);
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}
