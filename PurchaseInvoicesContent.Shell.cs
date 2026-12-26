using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using System.Windows;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى PurchaseInvoicesPage: ضبط الوضع قبل العرض
    /// يخفي chrome المكرر، وRefreshData عند التفعيل، وحارس
    /// المغادرة، والتنظيف عند الإزالة النهائية. الـwrapper
    /// الكلاسيكي PurchaseInvoicesPage يبقي نقاط الدخول الحالية كما هي.
    /// </summary>
    public partial class PurchaseInvoicesContent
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

        /// <summary>تحديث البيانات مع حفظ الفلاتر/الاختيار الحاليين قدر ما يفعله التحميل القائم.</summary>
        public void RefreshData()
        {
            LoadData();
        }

        public Task<bool> ConfirmLeaveAsync()
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, this);

        /// <summary>تنظيف عند إزالة المحتوى نهائيًا من Shell (لا عند مجرد إخفائه).</summary>
        public void Cleanup()
        {
            // سياق الصفحة static مشترك؛ لا يُتخلص منه عند إزالة المحتوى من Shell.
        }
    }
}
