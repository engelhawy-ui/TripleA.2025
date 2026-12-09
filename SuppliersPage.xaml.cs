using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class SuppliersPage : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private ObservableCollection<SupplierOrContractor> _suppliers = new();
        private SupplierOrContractor _selectedSupplier = new();
        private bool _isEditingOrAdding = false; // متغير واحد يجمع الإضافة والتعديل

        public ObservableCollection<SupplierOrContractor> Suppliers
        {
            get => _suppliers;
            set
            {
                _suppliers = value;
                OnPropertyChanged();
            }
        }

        public SupplierOrContractor SelectedSupplier
        {
            get => _selectedSupplier;
            set
            {
                _selectedSupplier = value;
                OnPropertyChanged();
                UpdateSupplierDetailsUI();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public SuppliersPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            DataContext = this;
            TypeComboBox.ItemsSource = Enum.GetValues(typeof(SupplierType)).Cast<SupplierType>().ToList();
            TypeComboBox.SelectedIndex = 0;
            LoadSuppliers();
            SetInputFieldsReadOnly(true);

            // Subscribe to window closing event
            this.Closing += SuppliersPage_Closing;
        }

        private void SuppliersPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Dispose the shared context when window closes
            DbContextManager.DisposeSharedContext();
        }

        private void LoadSuppliers()
        {
            LoadSuppliers(null);
        }

        private void LoadSuppliers(string? searchText)
        {
            Suppliers.Clear();
            var query = _context.SuppliersOrContractors.AsQueryable();
            
            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var searchLower = searchText.Trim().ToLower();
                query = query.Where(s => 
                    (s.Name != null && s.Name.ToLower().Contains(searchLower)) ||
                    (s.PhoneNumber != null && s.PhoneNumber.ToLower().Contains(searchLower)) ||
                    (s.Address != null && s.Address.ToLower().Contains(searchLower)) ||
                    (s.Email != null && s.Email.ToLower().Contains(searchLower)) ||
                    s.ID.ToString().Contains(searchLower));
            }
            
            foreach (var supplier in query.OrderBy(s => s.Name).ToList())
            {
                Suppliers.Add(supplier);
            }
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            var searchTextBox = sender as TextBox;
            LoadSuppliers(searchTextBox?.Text);
        }

        private void SuppliersDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // لما نختار مورد جديد، نوقف وضع التعديل/الإضافة تلقائيًا
            _isEditingOrAdding = false;
            UpdateSupplierDetailsUI();
        }

        private void AddNewSupplier_Click(object sender, RoutedEventArgs e)
        {
            _isEditingOrAdding = true;
            SelectedSupplier = new SupplierOrContractor();
            SetInputFieldsReadOnly(false);
        }

        private void EditSupplier_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplier != null && SelectedSupplier.ID != 0)
            {
                _isEditingOrAdding = true;
                SetInputFieldsReadOnly(false);
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مورد لتعديله.", "تعديل مورد", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void DeleteSupplier_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplier != null && SelectedSupplier.ID != 0)
            {
                if (MessageBox.Show($"هل أنت متأكد أنك تريد حذف المورد {SelectedSupplier.Name}؟",
                    "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    try
                    {
                        _context.SuppliersOrContractors.Remove(SelectedSupplier);
                        _context.SaveChanges();
                        LoadSuppliers();
                        SelectedSupplier = new SupplierOrContractor(); // إعادة تهيئة
                        _isEditingOrAdding = false;
                        SetInputFieldsReadOnly(true);
                        MessageBox.Show("تم حذف المورد بنجاح.", "حذف", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف المورد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مورد لحذفه.", "حذف مورد", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void SaveSupplier_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplier == null || string.IsNullOrWhiteSpace(SelectedSupplier.Name) || string.IsNullOrWhiteSpace(SelectedSupplier.Type))
            {
                MessageBox.Show("اسم المورد ونوعه مطلوبان.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                if (SelectedSupplier.ID == 0) // إضافة جديد
                {
                    SelectedSupplier.CreatedDate = DateTime.Now;
                    SelectedSupplier.LastModifiedDate = DateTime.Now;
                    _context.SuppliersOrContractors.Add(SelectedSupplier);
                }
                else // تعديل
                {
                    SelectedSupplier.LastModifiedDate = DateTime.Now;
                    _context.SuppliersOrContractors.Update(SelectedSupplier);
                }

                _context.SaveChanges();
                LoadSuppliers();
                _isEditingOrAdding = false;
                SetInputFieldsReadOnly(true);
                MessageBox.Show("تم حفظ بيانات المورد بنجاح.", "حفظ", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ بيانات المورد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            _isEditingOrAdding = false;
            LoadSuppliers(); // إعادة تحميل البيانات الأصلية
            SelectedSupplier = new SupplierOrContractor();
            SetInputFieldsReadOnly(true);
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            NameTextBox.IsReadOnly = isReadOnly;
            TypeComboBox.IsEnabled = !isReadOnly;
            PhoneNumberTextBox.IsReadOnly = isReadOnly;
            AddressTextBox.IsReadOnly = isReadOnly;
            EmailTextBox.IsReadOnly = isReadOnly;
            TaxNumberTextBox.IsReadOnly = isReadOnly;
            BankDetailsTextBox.IsReadOnly = isReadOnly;
            NotesTextBox.IsReadOnly = isReadOnly;

            SaveSupplierButton.IsEnabled = !isReadOnly;
            CancelEditButton.IsEnabled = !isReadOnly;

            AddNewSupplierButton.IsEnabled = isReadOnly;
            EditSupplierButton.IsEnabled = isReadOnly && SelectedSupplier?.ID != 0;
            DeleteSupplierButton.IsEnabled = isReadOnly && SelectedSupplier?.ID != 0;
        }

        private void UpdateSupplierDetailsUI()
        {
            // تحديث حالة الأزرار فقط
            EditSupplierButton.IsEnabled = SelectedSupplier?.ID != 0;
            DeleteSupplierButton.IsEnabled = SelectedSupplier?.ID != 0;

            // الحقول تبقى للقراءة إلا لو في وضع تعديل/إضافة
            SetInputFieldsReadOnly(!_isEditingOrAdding);
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new HomePage().Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟",
                "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }
    }
}