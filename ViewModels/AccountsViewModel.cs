using System.Collections.ObjectModel;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.ViewModels
{
    /// <summary>
    /// نموذج عرض شاشة حسابات العملاء (موجة الشاشات الكبيرة
    /// 2026-12-26): حالة الشاشة القابلة للاختبار هنا — قائمة
    /// العملاء، سجل حركات العميل المحدد كاملًا ومعروضًا بعد
    /// بحث السجل، أرصدة العميل المعروضة وملاحظة أتعاب
    /// الإشراف، وعلما انشغال الإضافة وتصدير الكشف — بينما
    /// الاستعلامات والعرض والحوارات والطباعة في المضيف وحده.
    /// لا اعتماد على واجهة ولا قاعدة بيانات: الجلب من المضيف
    /// والحساب من AccountsPageLogic النقي كما كان، فلا يتغير
    /// أي رقم ولا سلوك؛ النقل فصل مسؤولية فقط.
    /// </summary>
    public sealed class AccountsViewModel : ViewModelBase
    {
        /// <summary>كل عملاء قائمة البحث كما حُمّلوا عند الفتح.</summary>
        private List<Client> _allClients = new();
        public List<Client> AllClients
        {
            get => _allClients;
            set => SetProperty(ref _allClients, value);
        }

        /// <summary>
        /// كل حركات العميل المحدد؛ المعروضة في
        /// <see cref="CurrentClientTransactions"/> هي المفلترة
        /// بخانة بحث السجل (بند 11). الأرصدة والكشف يُحسبان
        /// من كل الحركات في قاعدة البيانات ولا يتأثران بالفلترة.
        /// </summary>
        public List<Transaction> AllClientTransactions { get; } = new();

        /// <summary>حركات العميل المعروضة في الجدول بعد البحث.</summary>
        public ObservableCollection<Transaction>
            CurrentClientTransactions { get; } = new();

        private bool _isStatementExportBusy;
        /// <summary>حارس انشغال تصدير/رابط الكشف والبوابة.</summary>
        public bool IsStatementExportBusy
        {
            get => _isStatementExportBusy;
            set => SetProperty(ref _isStatementExportBusy, value);
        }

        private bool _isAddTransactionBusy;
        /// <summary>حارس انشغال إضافة حركة حتى لا تُحفظ مرتين.</summary>
        public bool IsAddTransactionBusy
        {
            get => _isAddTransactionBusy;
            set => SetProperty(ref _isAddTransactionBusy, value);
        }

        private decimal _totalIncome;
        /// <summary>وارد العميل المعروض.</summary>
        public decimal TotalIncome
        {
            get => _totalIncome;
            private set => SetProperty(ref _totalIncome, value);
        }

        private decimal _totalExpense;
        /// <summary>
        /// منصرف العميل المعروض: مصروفات/تكاليف المكتب + أتعاب
        /// الإشراف المستحقة عن خامات دفعها العميل مباشرة.
        /// </summary>
        public decimal TotalExpense
        {
            get => _totalExpense;
            private set => SetProperty(ref _totalExpense, value);
        }

        private decimal _remainingBalance;
        /// <summary>المتبقي = الوارد − المنصرف.</summary>
        public decimal RemainingBalance
        {
            get => _remainingBalance;
            private set => SetProperty(ref _remainingBalance, value);
        }

        private string? _supervisionFeesNote;
        /// <summary>
        /// ملاحظة الأتعاب تحت الأرصدة، أو null إن لا أتعاب
        /// مستحقة فتُخفى الملاحظة.
        /// </summary>
        public string? SupervisionFeesNote
        {
            get => _supervisionFeesNote;
            private set
            {
                if (SetProperty(ref _supervisionFeesNote, value))
                    OnPropertyChanged(nameof(HasSupervisionFeesNote));
            }
        }

        public bool HasSupervisionFeesNote =>
            SupervisionFeesNote != null;

        /// <summary>
        /// تطبيق مجاميع الأرصدة الثلاثة كما جلبها المضيف من
        /// قاعدة البيانات: الجمع والطرح ونص الملاحظة من
        /// AccountsPageLogic وحده، بنفس أرقام الشاشة الأصلية.
        /// </summary>
        public void ApplyBalances(
            decimal totalIncome, decimal officeExpense,
            decimal supervisionFees)
        {
            var totals = AccountsPageLogic.ComputeBalanceTotals(
                totalIncome, officeExpense, supervisionFees);
            TotalIncome = totals.TotalIncome;
            TotalExpense = totals.TotalExpense;
            RemainingBalance = totals.RemainingBalance;
            SupervisionFeesNote =
                AccountsPageLogic.SupervisionFeesNoteText(
                    supervisionFees, officeExpense);
        }

        /// <summary>
        /// زوال اختيار العميل (بحث بلا تطابق): لا تبقَ حركات
        /// ولا أرصدة العميل السابق معروضة كأنها للبحث الحالي.
        /// </summary>
        public void ClearClientData()
        {
            AllClientTransactions.Clear();
            CurrentClientTransactions.Clear();
            TotalIncome = 0m;
            TotalExpense = 0m;
            RemainingBalance = 0m;
            SupervisionFeesNote = null;
        }

        /// <summary>
        /// فلترة سجل الحركات بخانة البحث (بند 11) بنفس مطابقة
        /// البحث الشامل وحقول البحث الأصلية؛ اسم النوع العربي
        /// يمرّره المضيف من محوّله حتى يبقى مصدر التسمية
        /// واحدًا. يعيد عدد المعروض لعدّاد «X نتيجة» في المضيف.
        /// البحث عرض فقط — لا يمس الأرصدة ولا الكشف.
        /// </summary>
        public int ApplyTransactionSearch(
            string? query, Func<Transaction, string?> typeLabel)
        {
            ArgumentNullException.ThrowIfNull(typeLabel);
            var filtered = AllClientTransactions
                .Where(t => GlobalSearchService.MatchesListQuery(
                    AccountsPageLogic.TransactionSearchFields(
                        t, typeLabel(t)),
                    query))
                .ToList();
            CurrentClientTransactions.Clear();
            foreach (var transaction in filtered)
                CurrentClientTransactions.Add(transaction);
            return filtered.Count;
        }
    }
}
