using System;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.Workflow
{
    /// <summary>
    /// غلاف كلاسيكي رفيع حول <see cref="WorkflowDetailsContent"/>
    /// بنفس التوقيع الحالي، ويسجّل المحتوى في حارس التعديلات غير
    /// المحفوظة القائم (حقول رخصة/خطوة). لا منطق معاملة هنا.
    /// </summary>
    public partial class WorkflowDetailsWindow : Window
    {
        private readonly WorkflowDetailsContent _content;

        public WorkflowDetailsWindow(int workflowId)
        {
            InitializeComponent();
            _content = new WorkflowDetailsContent(workflowId);
            Content = _content;
            UnsavedChangesGuard.Register(this, _content);
        }

        /// <summary>المحتوى القابل للاستضافة نفسه (للمضيف/الاختبارات).</summary>
        public WorkflowDetailsContent ShellContent => _content;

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
