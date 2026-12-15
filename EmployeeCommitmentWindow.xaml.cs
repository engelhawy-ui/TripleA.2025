using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Views
{
    // نموذج بيانات بسيط يربط الموظف بإجمالي عهدته
    public class EmployeeCommitmentViewModel
    {
        public string EmployeeName { get; set; } = string.Empty;
        public decimal TotalCommitment { get; set; }
    }

    /// <summary>
    /// نافذة العهد بتعريفها الكامل (تعريف الخزينة الرسمي في
    /// TreasuryBalanceService): كل حساب عهدة — أي اسم يحمل
    /// «عهدة» («عهدة» وحدها، «عهدة &lt;اسم&gt;»، عهدة غير موظف) —
    /// رصيده (إلى − من) من حركات الخزينة، ومرآة أتعاب الإشراف
    /// مستبعدة. الإجمالي هنا هو مكوّن «عهد لدى الأفراد» داخل
    /// رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) لا فوقه،
    /// فيطابق بطاقة العهد في الخزينة والتقارير. موظف سابق
    /// بعهدة غير مصفاة يظهر، وحساب عهدة بلا موظف مطابق يظهر
    /// باسمه كما هو مسجل حتى لا تختفي عهدة من النافذة.
    /// </summary>
    public partial class EmployeeCommitmentWindow : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private decimal _totalCustody;
        /// <summary>إجمالي العهد — مكوّن رصيد الخزينة الرسمي.</summary>
        public decimal TotalCustody
        {
            get => _totalCustody;
            set
            {
                _totalCustody = value;
                OnPropertyChanged();
            }
        }

        private ObservableCollection<EmployeeCommitmentViewModel> _employeeCommitmentList = new();
        public ObservableCollection<EmployeeCommitmentViewModel> EmployeeCommitmentList
        {
            get => _employeeCommitmentList;
            set
            {
                _employeeCommitmentList = value;
                OnPropertyChanged();
            }
        }

        public EmployeeCommitmentWindow()
        {
            InitializeComponent();
            _context = new AppDbContext();
            this.DataContext = this;
            LoadAllEmployeeCommitments();
        }

        private async void LoadAllEmployeeCommitments()
        {
            try
            {
                _employeeCommitmentList.Clear();
                var employees = await _context.Employees.ToListAsync();
                var transactions = await _context.TreasuryTransactions
                    .AsNoTracking().ToListAsync();
                // التعريف الكامل من مصدره الواحد: كل حسابات العهد
                // بأسمائها كما هي مسجلة وإجماليها الرسمي.
                var breakdown = TreasuryBalanceService.GetBreakdown(transactions);
                TotalCustody = breakdown.Custody;

                var shownAccounts = new HashSet<string>();
                foreach (var employee in employees)
                {
                    // مطابقة تامة لاسم حساب العهدة حتى لا تختلط أسماء متشابهة
                    string accountName =
                        $"{TreasuryBalanceService.CustodyMarker} {employee.Name}";
                    var commitment =
                        breakdown.CustodyByPerson.GetValueOrDefault(accountName);
                    // السابق يظهر فقط لو لسه عليه عهدة غير مصفاة
                    if (employee.IsCurrentEmployee || commitment != 0)
                    {
                        shownAccounts.Add(accountName);
                        _employeeCommitmentList.Add(new EmployeeCommitmentViewModel
                        {
                            EmployeeName = employee.IsCurrentEmployee ? employee.Name : $"{employee.Name} ({employee.StatusDisplay})",
                            TotalCommitment = commitment
                        });
                    }
                }
                // حسابات عهدة بلا موظف مطابق («عهدة» وحدها أو
                // عهدة لغير موظف أو اسم مختلف): تظهر باسمه
                // المسجل حتى يطابق مجموع الصفوف الإجمالي الرسمي.
                foreach (var (account, balance) in breakdown.CustodyByPerson)
                {
                    if (shownAccounts.Contains(account) || balance == 0)
                        continue;
                    _employeeCommitmentList.Add(new EmployeeCommitmentViewModel
                    {
                        EmployeeName = $"{account} (حساب عهدة بلا موظف مطابق)",
                        TotalCommitment = balance
                    });
                }

                var sorted = _employeeCommitmentList.OrderByDescending(e => e.TotalCommitment).ToList();
                _employeeCommitmentList.Clear();
                foreach (var item in sorted) _employeeCommitmentList.Add(item);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل بيانات العهد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ✅ هذه الدالة تمت إضافتها لحل المشكلة
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
