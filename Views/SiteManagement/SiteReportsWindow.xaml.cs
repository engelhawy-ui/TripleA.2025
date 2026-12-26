using System;
using System.Windows;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// غلاف كلاسيكي رفيع حول <see cref="SiteReportsContent"/> بنفس
    /// التوقيعات الثلاثة الحالية، حتى يربط W1 مسار Shell.
    /// لا منطق تقارير/تصدير/طباعة هنا.
    /// </summary>
    public partial class SiteReportsWindow : Window
    {
        private readonly SiteReportsContent _content;

        public SiteReportsWindow() : this((int?)null)
        {
        }

        public SiteReportsWindow(SiteProject? project) : this(project?.Id)
        {
        }

        public SiteReportsWindow(int preselectedProjectId)
            : this((int?)preselectedProjectId)
        {
        }

        private SiteReportsWindow(int? preselectedProjectId)
        {
            InitializeComponent();
            _content = preselectedProjectId.HasValue
                ? new SiteReportsContent(preselectedProjectId.Value)
                : new SiteReportsContent();
            Content = _content;
        }

        /// <summary>المحتوى القابل للاستضافة نفسه (للمضيف/الاختبارات).</summary>
        public SiteReportsContent ShellContent => _content;

        protected override void OnClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            _content.OnHostWindowClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _content.DisposeContent();
            base.OnClosed(e);
        }
    }
}
