using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views.Workflow
{
    /// <summary>
    /// غلاف كلاسيكي رفيع حول <see cref="WorkflowDashboardContent"/>:
    /// يحفظ اسم النوع ونقاط الدخول الحالية حتى يربط W1 مسار Shell.
    /// لا منطق معاملات هنا.
    /// </summary>
    public partial class WorkflowDashboard : Window
    {
        public WorkflowDashboard()
        {
            InitializeComponent();
        }

        /// <summary>المحتوى القابل للاستضافة نفسه (للمضيف/الاختبارات).</summary>
        public WorkflowDashboardContent ShellContent => HostedContent;

        protected override void OnClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            HostedContent.OnHostWindowClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            HostedContent.DisposeContent();
            base.OnClosed(e);
        }
    }
}
