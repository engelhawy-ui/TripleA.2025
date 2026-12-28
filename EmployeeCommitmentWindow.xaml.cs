using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.ViewModels;

namespace SimpleAccountingAppNew.Views
{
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
    ///
    /// أول شاشة MVVM: الحالة وتحويل الصفوف في
    /// EmployeeCommitmentsViewModel، وهذه النافذة مضيف فقط —
    /// جلب البيانات بمصنع السياق، وحوار الخطأ، والإغلاق.
    /// </summary>
    public partial class EmployeeCommitmentWindow : Window
    {
        private readonly EmployeeCommitmentsViewModel _viewModel;

        public EmployeeCommitmentWindow()
        {
            InitializeComponent();
            _viewModel = new EmployeeCommitmentsViewModel(LoadDataAsync);
            DataContext = _viewModel;
            LoadAllEmployeeCommitments();
        }

        private async Task<EmployeeCommitmentsData> LoadDataAsync()
        {
            using var context =
                AppDbContextFactory.Default.CreateDbContext();
            var employees = await context.Employees.ToListAsync();
            var transactions = await context.TreasuryTransactions
                .AsNoTracking().ToListAsync();
            // التعريف الكامل من مصدره الواحد: كل حسابات العهد
            // بأسمائها كما هي مسجلة وإجماليها الرسمي.
            return new EmployeeCommitmentsData(
                employees,
                TreasuryBalanceService.GetBreakdown(transactions));
        }

        private async void LoadAllEmployeeCommitments()
        {
            try
            {
                await _viewModel.LoadAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل بيانات العهد", ex);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
