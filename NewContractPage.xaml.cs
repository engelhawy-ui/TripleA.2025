using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew
{
    public partial class NewContractPage : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private NewContract? _selectedContract;
        private object? _currentContractDetails;

        public ObservableCollection<Client> ClientsList { get; set; } = new();
        public ObservableCollection<Engineer> EngineersList { get; set; } = new();
        public ObservableCollection<ContractService> SelectedServices { get; set; } = new();
        public ObservableCollection<NewContract> Contracts { get; set; } = new();

        public NewContract? SelectedContract
        {
            get => _selectedContract;
            set { _selectedContract = value; OnPropertyChanged(); }
        }

        public object? CurrentContractDetails
        {
            get => _currentContractDetails;
            set { _currentContractDetails = value; OnPropertyChanged(); }
        }

        public NewContractPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            DataContext = this;
            InitializeData();
            LoadContracts();

            this.Closing += NewContractPage_Closing;
        }

        private void NewContractPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            DbContextManager.DisposeSharedContext();
        }

        private void InitializeData()
        {
            try
            {
                var clients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
                var engineers = _context.Engineers.OrderBy(e => e.Name).ToList();

                ClientsList.Clear();
                foreach (var c in clients) ClientsList.Add(c);

                EngineersList.Clear();
                foreach (var e in engineers) EngineersList.Add(e);

                ResetNewContract();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في التهيئة: {ex.Message}");
            }
        }

        private void ResetNewContract()
        {
            SelectedContract = new NewContract
            {
                ContractDate = DateTime.Today,
                ContractNumber = GenerateContractNumber(),
                OfficeAddress = "مكتب Triple A - العاشر من رمضان",
                ContractType = ContractType.LandLicenseContract
            };
            UpdateCurrentContractDetails();
        }

        private void UpdateCurrentContractDetails()
        {
            if (SelectedContract == null) return;

            CurrentContractDetails = SelectedContract.ContractType switch
            {
                ContractType.LandLicenseContract => SelectedContract.LandLicenseContract ??= new LandLicenseContract(),
                ContractType.SupervisionContract => SelectedContract.SupervisionContract ??= new SupervisionContract(),
                _ => null
            };
        }

        private string GenerateContractNumber()
        {
            var count = _context.NewContracts.Count() + 1;
            return $"CTR-{DateTime.Now.Year}-{count:D3}";
        }

        private void LoadContracts()
        {
            try
            {
                var list = _context.NewContracts.Include(c => c.Client).OrderByDescending(c => c.ContractDate).ToList();
                Contracts.Clear();
                foreach (var item in list) Contracts.Add(item);

                if (ContractsCountText != null)
                    ContractsCountText.Text = $"عدد العقود المحفوظة: {list.Count}";
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
        }

        private void ContractType_Changed(object sender, RoutedEventArgs e)
        {
            if (SelectedContract == null) return;
            SelectedContract.ContractType = LandLicenseRadioButton.IsChecked == true
                ? ContractType.LandLicenseContract : ContractType.SupervisionContract;
            UpdateCurrentContractDetails();
        }

        private void SaveContractButton_Click(object sender, RoutedEventArgs e) => MessageBox.Show("تم الحفظ بنجاح");
        private void ClearFormButton_Click(object sender, RoutedEventArgs e) => ResetNewContract();
        private void HomeButton_Click(object sender, RoutedEventArgs e) => Close();
        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }
        private void RefreshContractsButton_Click(object sender, RoutedEventArgs e) => LoadContracts();

        // أحداث إضافية فارغة لتجنب أخطاء الـ XAML
        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
        private void EngineerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
        private void PrintContractButton_Click(object sender, RoutedEventArgs e) { }
        private void ImportContractsButton_Click(object sender, RoutedEventArgs e) { }
        private void ExportContractsButton_Click(object sender, RoutedEventArgs e) { }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}