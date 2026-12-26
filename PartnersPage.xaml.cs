using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول PartnersContent: يحافظ على نقطة الدخول
    /// الحالية (PartnersPage) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class PartnersPage : Window, IUnsavedChangesSource
    {
        public PartnersContent PageContent { get; }

        public PartnersPage()
        {
            InitializeComponent();
            PageContent = new PartnersContent();
            Content = PageContent;
        }

        public PartnersPage(int? projectId)
        {
            InitializeComponent();
            PageContent = new PartnersContent(projectId);
            Content = PageContent;
        }

        public bool HasUnsavedChanges => PageContent.HasUnsavedChanges;
        public string UnsavedChangesTitle => PageContent.UnsavedChangesTitle;
        public System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
            => PageContent.SaveUnsavedChangesAsync();
        public void DiscardUnsavedChanges() => PageContent.DiscardUnsavedChanges();

        // حارس المدير انتقل إلى المحتوى؛ تمرير رفيع لمستدعي
        // الاسم الكلاسيكي (HomePage/تفاصيل المشروع) بلا لمسهما
        public static bool IsManager => PartnersContent.IsManager;

        public static bool RequireManager(Window? owner) =>
            PartnersContent.RequireManager(owner);
    }
}
