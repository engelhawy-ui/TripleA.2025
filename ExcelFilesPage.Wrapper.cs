// ExcelFilesPage.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is ExcelFilesPageContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new ExcelFilesPage(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Windows;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class ExcelFilesPage : Window
    {
        public ExcelFilesPageContent HostedContent { get; }

        public ExcelFilesPage(int clientId)
        {
            InitializeComponent();
            HostedContent = new ExcelFilesPageContent(clientId);
            Content = HostedContent;
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}

namespace SimpleAccountingAppNew
{
    public partial class ExcelFilesPageContent
    {
        // إعادة تفعيل داخل Shell: إعادة قراءة أسماء القوالب واسم
        // العميل كما عند الفتح، بلا مساس بأي قالب أو طباعة.
        public override void RefreshOnActivate()
        {
            LoadExcelFileNames();
            LoadClientNameHeader();
            LoadPrinters();
        }
    }
}
