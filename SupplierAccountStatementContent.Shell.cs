using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using System.Windows;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى SupplierAccountStatementPage: ضبط الوضع قبل العرض
    /// يخفي chrome المكرر، وRefreshData عند التفعيل، وحارس
    /// المغادرة، والتنظيف عند الإزالة النهائية. الـwrapper
    /// الكلاسيكي SupplierAccountStatementPage يبقي نقاط الدخول الحالية كما هي.
    /// </summary>
    public partial class SupplierAccountStatementContent
    {
        private bool _isHostedInShell;

        public bool IsHostedInShell
        {
            get => _isHostedInShell;
            set
            {
                _isHostedInShell = value;
                AccountsShellHosting.ApplyChrome(
                    this, value, "ShellSidebar", "HomeButton", "ExitButton");
            }
        }

        /// <summary>لا نموذج تحرير محمي في هذه الصفحة؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        /// <summary>تحديث البيانات مع حفظ الفلاتر/الاختيار الحاليين قدر ما يفعله التحميل القائم.</summary>
        public void RefreshData()
        {
            LoadSuppliers();
            LoadClients();
            LoadAccountStatement();
        }

        public Task<bool> ConfirmLeaveAsync()
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, null);

        /// <summary>تنظيف عند إزالة المحتوى نهائيًا من Shell (لا عند مجرد إخفائه).</summary>
        public void Cleanup()
        {
            _context.Dispose();
        }
    }
}
