using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper توافق رقيق حول <see cref="ClientsPageContent"/> حتى
    /// يبقى كل مستدعٍ قائم (<c>new ClientsPage()</c> في Sidebar/
    /// الرئيسية/ملفات Excel) يعمل كما كان: نفس العنوان والحجم،
    /// وحارس التغييرات والاختصارات ومعلومات الشركة تمرّ للمحتوى.
    /// داخل Shell يُستضاف المحتوى مباشرة بلا هذه النافذة.
    /// </summary>
    public partial class ClientsPage : Window, ICompanyInfoContainer,
        IUnsavedChangesSource, IKeyboardShortcutHost
    {
        private readonly ClientsPageContent _content;

        public ClientsPage() : this(null)
        {
        }

        public ClientsPage(int? preselectedClientId)
        {
            InitializeComponent();
            _content = new ClientsPageContent(preselectedClientId);
            ContentHost.Content = _content;
            // تسجيل الحارس على النافذة بالمصدر الممرِّر نفسه حتى
            // يبقى سلوك الإغلاق/التنقل القديم حرفيًا؛ تسجيل
            // المحتوى عند Loaded يصبح بلا أثر (مرة واحدة لكل نافذة).
            UnsavedChangesGuard.Register(this, this);
        }

        public bool HasUnsavedChanges => _content.HasUnsavedChanges;
        public string UnsavedChangesTitle => _content.UnsavedChangesTitle;
        public Task<bool> SaveUnsavedChangesAsync() =>
            _content.SaveUnsavedChangesAsync();
        public void DiscardUnsavedChanges() =>
            _content.DiscardUnsavedChanges();

        public bool FocusFirstFieldOnOpen => _content.FocusFirstFieldOnOpen;
        public bool TrySaveShortcut() => _content.TrySaveShortcut();
        public bool TryNewShortcut() => _content.TryNewShortcut();
        public bool TryFocusSearchShortcut() =>
            _content.TryFocusSearchShortcut();
        public bool TryPrintShortcut() => _content.TryPrintShortcut();
        public bool TryCancelShortcut() => _content.TryCancelShortcut();

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            WindowStateService.Navigate(this, new HomePage());

        public void RefreshCompanyInfo() => _content.RefreshCompanyInfo();
    }
}
