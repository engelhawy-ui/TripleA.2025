// MergeConflictsWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is MergeConflictsWindowContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new MergeConflictsWindow(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class MergeConflictsWindow : Window
    {
        public MergeConflictsWindowContent HostedContent { get; }

        public MergeConflictsWindow(string dbPath)
        {
            InitializeComponent();
            HostedContent = new MergeConflictsWindowContent(dbPath);
            Content = HostedContent;
            Closed += (_, _) => HostedContent.OnHostClosing();
        }

        // يبقى متاحًا على الاسم الأصلي كما تستخدمه الاختبارات القائمة.
        internal static string FormatDisplayValue(string? value, string? fieldName = null) =>
            MergeConflictsWindowContent.FormatDisplayValue(value, fieldName);
    }
}
