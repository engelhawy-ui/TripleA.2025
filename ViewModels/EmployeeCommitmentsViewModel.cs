using System.Collections.ObjectModel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.ViewModels
{
    /// <summary>صف عهدة واحد في شاشة عهد الموظفين.</summary>
    public sealed class EmployeeCommitmentRow : ViewModelBase
    {
        private string _employeeName = string.Empty;
        public string EmployeeName
        {
            get => _employeeName;
            set => SetProperty(ref _employeeName, value);
        }

        private decimal _totalCommitment;
        public decimal TotalCommitment
        {
            get => _totalCommitment;
            set => SetProperty(ref _totalCommitment, value);
        }
    }

    /// <summary>
    /// بيانات شاشة العهد كما يجلبها المضيف (نافذة اليوم، عقد ويب
    /// لاحقًا): الموظفون وتفصيل الخزينة الرسمي. نموذج العرض لا
    /// يعرف قاعدة بيانات ولا سياقًا ولا WPF.
    /// </summary>
    public sealed record EmployeeCommitmentsData(
        IReadOnlyList<Employee> Employees,
        TreasuryBalanceBreakdown Breakdown);

    /// <summary>
    /// نموذج عرض شاشة عهد الموظفين (أول شاشة MVVM): الحالة
    /// وتحويل البيانات لصفوف مرتبة هنا، والجلب مفوَّض للمضيف
    /// بدالة تحميل، والعرض/الحوار/الإغلاق في النافذة وحدها.
    /// تعريف العهدة نفسه لا يتكرر هنا: تفصيل
    /// TreasuryBalanceService الرسمي هو المصدر الوحيد،
    /// والإجمالي مكوّن رصيد الخزينة الرسمي لا فوقه.
    /// </summary>
    public sealed class EmployeeCommitmentsViewModel : ViewModelBase
    {
        private readonly Func<Task<EmployeeCommitmentsData>> _load;

        public EmployeeCommitmentsViewModel(
            Func<Task<EmployeeCommitmentsData>> load)
        {
            _load = load
                ?? throw new ArgumentNullException(nameof(load));
        }

        public ObservableCollection<EmployeeCommitmentRow>
            EmployeeCommitmentList { get; } = new();

        private decimal _totalCustody;
        /// <summary>إجمالي العهد — مكوّن رصيد الخزينة الرسمي.</summary>
        public decimal TotalCustody
        {
            get => _totalCustody;
            private set => SetProperty(ref _totalCustody, value);
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        /// <summary>
        /// تحميل ثم تطبيق. الفشل يصعد للمضيف ليعرضه بحواره —
        /// نموذج العرض لا يعرض شيئًا بنفسه.
        /// </summary>
        public async Task LoadAsync()
        {
            IsLoading = true;
            try
            {
                Apply(await _load());
            }
            finally
            {
                IsLoading = false;
            }
        }

        /// <summary>
        /// تحويل البيانات لصفوف العرض بنفس قواعد الشاشة الأصلية:
        /// مطابقة تامة لاسم حساب العهدة، السابق يظهر فقط بعهدة
        /// غير مصفاة، وحساب عهدة بلا موظف مطابق يظهر باسمه
        /// المسجل حتى يطابق مجموع الصفوف الإجمالي الرسمي،
        /// والترتيب تنازلي بالعهدة.
        /// </summary>
        public void Apply(EmployeeCommitmentsData data)
        {
            ArgumentNullException.ThrowIfNull(data);
            var breakdown = data.Breakdown;
            TotalCustody = breakdown.Custody;

            var rows = new List<EmployeeCommitmentRow>();
            var shownAccounts = new HashSet<string>();
            foreach (var employee in data.Employees)
            {
                string accountName =
                    $"{TreasuryBalanceService.CustodyMarker} {employee.Name}";
                var commitment =
                    breakdown.CustodyByPerson.GetValueOrDefault(accountName);
                if (employee.IsCurrentEmployee || commitment != 0)
                {
                    shownAccounts.Add(accountName);
                    rows.Add(new EmployeeCommitmentRow
                    {
                        EmployeeName = employee.IsCurrentEmployee
                            ? employee.Name
                            : $"{employee.Name} ({employee.StatusDisplay})",
                        TotalCommitment = commitment
                    });
                }
            }
            foreach (var (account, balance) in breakdown.CustodyByPerson)
            {
                if (shownAccounts.Contains(account) || balance == 0)
                    continue;
                rows.Add(new EmployeeCommitmentRow
                {
                    EmployeeName =
                        $"{account} (حساب عهدة بلا موظف مطابق)",
                    TotalCommitment = balance
                });
            }

            EmployeeCommitmentList.Clear();
            foreach (var row in rows
                         .OrderByDescending(r => r.TotalCommitment))
                EmployeeCommitmentList.Add(row);
        }
    }
}
