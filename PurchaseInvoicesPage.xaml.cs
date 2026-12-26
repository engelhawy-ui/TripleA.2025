using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول PurchaseInvoicesContent: يحافظ على نقطة الدخول
    /// الحالية (PurchaseInvoicesPage) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class PurchaseInvoicesPage : Window, IUnsavedChangesSource, IKeyboardShortcutHost
    {
        public PurchaseInvoicesContent PageContent { get; }

        public PurchaseInvoicesPage(int? preselectedClientId = null, bool clientDirect = false, int? preselectedInvoiceId = null)
        {
            InitializeComponent();
            PageContent = new PurchaseInvoicesContent(preselectedClientId, clientDirect, preselectedInvoiceId);
            Content = PageContent;
        }

        public bool HasUnsavedChanges => PageContent.HasUnsavedChanges;
        public string UnsavedChangesTitle => PageContent.UnsavedChangesTitle;
        public System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
            => PageContent.SaveUnsavedChangesAsync();
        public void DiscardUnsavedChanges() => PageContent.DiscardUnsavedChanges();

        public bool TrySaveShortcut() => PageContent.TrySaveShortcut();
        public bool TryNewShortcut() => PageContent.TryNewShortcut();
        public bool TryFocusSearchShortcut() => PageContent.TryFocusSearchShortcut();
        public bool TryPrintShortcut() => PageContent.TryPrintShortcut();
        public bool TryCancelShortcut() => PageContent.TryCancelShortcut();
        public bool EnterSavesForm => PageContent.EnterSavesForm;
        public bool FocusFirstFieldOnOpen => PageContent.FocusFirstFieldOnOpen;
    }
}
