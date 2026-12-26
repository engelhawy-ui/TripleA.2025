using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول SuppliersContent: يحافظ على نقطة الدخول
    /// الحالية (SuppliersPage) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class SuppliersPage : Window, IUnsavedChangesSource
    {
        public SuppliersContent PageContent { get; }

        public SuppliersPage(int? preselectedSupplierId = null)
        {
            InitializeComponent();
            PageContent = new SuppliersContent(preselectedSupplierId);
            Content = PageContent;
        }

        public bool HasUnsavedChanges => PageContent.HasUnsavedChanges;
        public string UnsavedChangesTitle => PageContent.UnsavedChangesTitle;
        public System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
            => PageContent.SaveUnsavedChangesAsync();
        public void DiscardUnsavedChanges() => PageContent.DiscardUnsavedChanges();
    }
}
