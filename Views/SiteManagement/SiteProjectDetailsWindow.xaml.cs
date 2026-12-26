using System;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// غلاف كلاسيكي رفيع حول <see cref="SiteProjectDetailsContent"/>
    /// بنفس التوقيع الحالي، ويسجّل المحتوى في حارس التعديلات غير
    /// المحفوظة القائم (تحرير خلية جارٍ). لا منطق مشروع هنا.
    /// </summary>
    public partial class SiteProjectDetailsWindow : Window
    {
        private readonly SiteProjectDetailsContent _content;

        public SiteProjectDetailsWindow(int projectId)
        {
            InitializeComponent();
            _content = new SiteProjectDetailsContent(projectId);
            Content = _content;
            UnsavedChangesGuard.Register(this, _content);
        }

        /// <summary>المحتوى القابل للاستضافة نفسه (للمضيف/الاختبارات).</summary>
        public SiteProjectDetailsContent ShellContent => _content;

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
