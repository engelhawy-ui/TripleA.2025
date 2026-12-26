using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// غلاف كلاسيكي رفيع حول <see cref="SiteTemplatesContent"/>:
    /// يحفظ نقطة الدخول الحالية (ShowDialog من قائمة المواقع)
    /// حتى يربط W1 مسار Shell. لا منطق قوالب هنا.
    /// </summary>
    public partial class SiteTemplatesWindow : Window
    {
        public SiteTemplatesWindow()
        {
            InitializeComponent();
        }

        /// <summary>المحتوى القابل للاستضافة نفسه (للمضيف/الاختبارات).</summary>
        public SiteTemplatesContent ShellContent => HostedContent;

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
