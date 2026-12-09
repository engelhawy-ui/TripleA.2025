using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using SimpleAccountingAppNew.Models;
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
    /// Interaction logic for EmployeeCommitmentWindow.xaml
    /// </summary>
    public partial class EmployeeCommitmentWindow : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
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

                foreach (var employee in employees)
                {
                    // حساب إجمالي العهدة لكل موظف
                    var totalIn = await _context.TreasuryTransactions
                        .Where(t => t.ToAccount != null && t.ToAccount.Contains($"عهدة {employee.Name}"))
                        .SumAsync(t => t.Amount);

                    var totalOut = await _context.TreasuryTransactions
                        .Where(t => t.FromAccount != null && t.FromAccount.Contains($"عهدة {employee.Name}"))
                        .SumAsync(t => t.Amount);

                    var commitment = totalIn - totalOut;

                    _employeeCommitmentList.Add(new EmployeeCommitmentViewModel
                    {
                        EmployeeName = employee.Name,
                        TotalCommitment = commitment
                    });
                }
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
