using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// غلاف كلاسيكي رفيع حول <see cref="SiteManagementContent"/>:
    /// يحفظ اسم النوع ونقطة الدخول الحالية (Sidebar/Home والتنقل
    /// بحالة النافذة) حتى يربط W1 مسار Shell. لا منطق مواقع هنا.
    /// </summary>
    public partial class SiteManagementPage : Window
    {
        public SiteManagementPage()
        {
            InitializeComponent();
        }

        /// <summary>المحتوى القابل للاستضافة نفسه (للمضيف/الاختبارات).</summary>
        public SiteManagementContent ShellContent => HostedContent;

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
