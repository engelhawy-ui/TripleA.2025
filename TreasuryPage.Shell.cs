using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// وجه الاستضافة في Shell لصفحة الخزينة (Page أصلًا):
    /// ضبط IsHostedInShell قبل العرض يخفي القائمة الجانبية
    /// وأزرار الرئيسية/الخروج المكررة، وRefreshData القائمة
    /// تُستدعى عند التفعيل، وCleanup عند الإزالة النهائية.
    /// TreasuryWindow يبقى الـwrapper الكلاسيكي.
    /// </summary>
    public partial class TreasuryPage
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

        /// <summary>لا نموذج تحرير في الخزينة؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public Task<bool> ConfirmLeaveAsync()
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, null);

        /// <summary>إيقاف المؤقت وفك الاشتراك عند الإزالة النهائية من Shell.</summary>
        public void Cleanup()
        {
            _timer?.Stop();
            SharedServices.TreasuryEvents.TransactionUpdated -= RefreshData;
        }
    }
}
