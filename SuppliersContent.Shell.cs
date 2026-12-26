using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using System.Windows;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى SuppliersPage: ضبط الوضع قبل العرض
    /// يخفي chrome المكرر، وRefreshData عند التفعيل، وحارس
    /// المغادرة، والتنظيف عند الإزالة النهائية. الـwrapper
    /// الكلاسيكي SuppliersPage يبقي نقاط الدخول الحالية كما هي.
    /// </summary>
    public partial class SuppliersContent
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
            int? selectedId = SelectedSupplier?.ID;
            LoadSuppliers(SearchTextBox.Text);
            if (selectedId.HasValue)
                SelectedSupplier = Suppliers.FirstOrDefault(s => s.ID == selectedId.Value);
        }

        public Task<bool> ConfirmLeaveAsync()
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, this);

        /// <summary>تنظيف عند إزالة المحتوى نهائيًا من Shell (لا عند مجرد إخفائه).</summary>
        public void Cleanup()
        {
            // السياق مشترك (DbContextManager)؛ لا يُتخلص منه عند إزالة المحتوى من Shell.
        }
    }
}
