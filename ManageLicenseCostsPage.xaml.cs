// ManageLicenseCostsPage.xaml.cs
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions; // لاستخدام Regex
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input; // لـ TextCompositionEventArgs
using System.Collections.Generic; // لـ List
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class ManageLicenseCostsPage : Page, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        // تم تهيئة _licenseCostItems مباشرة لتجنب تحذير Non-nullable field
        private ObservableCollection<LicenseCostItem> _licenseCostItems = new();
        // تم تهيئة _selectedLicenseCostItem مباشرة لتجنب تحذير Non-nullable field
        private LicenseCostItem _selectedLicenseCostItem = new();
        private bool _isAddingNewItem = false;

        public ObservableCollection<LicenseCostItem> LicenseCostItems
        {
            get => _licenseCostItems;
            set
            {
                _licenseCostItems = value;
                OnPropertyChanged(nameof(LicenseCostItems));
            }
        }

        public LicenseCostItem SelectedLicenseCostItem
        {
            get => _selectedLicenseCostItem;
            set
            {
                _selectedLicenseCostItem = value;
                OnPropertyChanged(nameof(SelectedLicenseCostItem));
                UpdateCostItemDetailsUI();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public ManageLicenseCostsPage()
        {
            InitializeComponent();
            // صفحة إعدادات فرعية: Admin/Manager فقط ولو فُتحت مباشرة
            PermissionService.GuardPageOnLoad(this, AppPermission.ManageSettings);
            _context = DbContextManager.GetSharedContext();
            LoadLicenseCostItems();
            // تأكد من أن SelectedLicenseCostItem ليس null بعد التحميل
            if (!LicenseCostItems.Any())
            {
                SelectedLicenseCostItem = new LicenseCostItem();
            }
            else
            {
                if (SelectedLicenseCostItem == null) // هذا الشرط قد لا يكون ضروريًا إذا تم تهيئة _selectedLicenseCostItem دائمًا
                {
                    SelectedLicenseCostItem = LicenseCostItems.First();
                }
            }
            DataContext = this;
            SetInputFieldsReadOnly(true); // في البداية, الحقول للقراءة فقط

            this.Unloaded += (sender, e) => DbContextManager.DisposeSharedContext();
        }

        private void LoadLicenseCostItems()
        {
            LicenseCostItems.Clear();
            foreach (var item in _context.LicenseCostItems.ToList())
            {
                LicenseCostItems.Add(item);
            }
            if (LicenseCostItems.Any())
            {
                SelectedLicenseCostItem = LicenseCostItems.First();
            }
            else
            {
                SelectedLicenseCostItem = new LicenseCostItem();
            }
        }

        private void UpdateCostItemDetailsUI()
        {
            ItemNameTextBox.Text = SelectedLicenseCostItem?.ItemName ?? string.Empty;
            UnitPriceTextBox.Text = SelectedLicenseCostItem?.UnitPrice.ToString("N2") ?? string.Empty;
            SetInputFieldsReadOnly(!_isAddingNewItem && SelectedLicenseCostItem?.Id != 0);
        }

        private void AddCostItem_Click(object sender, RoutedEventArgs e)
        {
            SelectedLicenseCostItem = new LicenseCostItem(); // تهيئة عنصر جديد فارغ
            _isAddingNewItem = true;
            SetInputFieldsReadOnly(false); // تمكين الحقول للإدخال
            ItemNameTextBox.Text = string.Empty;
            UnitPriceTextBox.Text = string.Empty;
        }

        private void EditCostItem_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedLicenseCostItem != null && SelectedLicenseCostItem.Id != 0)
            {
                _isAddingNewItem = false;
                SetInputFieldsReadOnly(false); // تمكين الحقول للتعديل
            }
            else
            {
                MessageBox.Show("الرجاء تحديد بند تكلفة لتعديله.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteCostItem_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedLicenseCostItem != null && SelectedLicenseCostItem.Id != 0)
            {
                if (MessageBox.Show($"هل أنت متأكد من حذف البند '{SelectedLicenseCostItem.ItemName}'؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    try
                    {
                        var itemToDelete = _context.LicenseCostItems.Find(SelectedLicenseCostItem.Id);
                        if (itemToDelete != null)
                        {
                            _context.LicenseCostItems.Remove(itemToDelete);
                            _context.SaveChanges();
                            MessageBox.Show("تم حذف البند بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                            LoadLicenseCostItems();
                            ResetForm();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف البند: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد بند تكلفة لحذفه.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SaveCostItem_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(ItemNameTextBox.Text) || string.IsNullOrWhiteSpace(UnitPriceTextBox.Text))
            {
                MessageBox.Show("الرجاء إدخال اسم البند وسعر الوحدة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(UnitPriceTextBox.Text, out decimal unitPrice) || unitPrice < 0)
            {
                MessageBox.Show("الرجاء إدخال سعر وحدة صحيح غير سالب.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ItemNameTextBox.Text = ItemNameTextBox.Text.Trim();

            try
            {
                if (_isAddingNewItem)
                {
                    if (_context.LicenseCostItems.Any(item => item.ItemName == ItemNameTextBox.Text))
                    {
                        MessageBox.Show("اسم البند هذا موجود بالفعل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    var newItem = new LicenseCostItem // استخدام new()
                    {
                        ItemName = ItemNameTextBox.Text,
                        UnitPrice = unitPrice,
                        LastUpdated = DateTime.Now
                    };
                    _context.LicenseCostItems.Add(newItem);
                    LicenseCostItems.Add(newItem); // إضافة إلى ObservableCollection
                }
                else // تعديل بند موجود
                {
                    var itemToUpdate = _context.LicenseCostItems.Find(SelectedLicenseCostItem.Id);
                    if (itemToUpdate != null)
                    {
                        if (itemToUpdate.ItemName != ItemNameTextBox.Text && _context.LicenseCostItems.Any(item => item.ItemName == ItemNameTextBox.Text && item.Id != itemToUpdate.Id))
                        {
                            MessageBox.Show("اسم البند هذا موجود بالفعل لبند آخر.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }

                        itemToUpdate.ItemName = ItemNameTextBox.Text;
                        itemToUpdate.UnitPrice = unitPrice;
                        itemToUpdate.LastUpdated = DateTime.Now;
                        _context.LicenseCostItems.Update(itemToUpdate);
                    }
                }

                _context.SaveChanges();
                MessageBox.Show("تم حفظ بيانات البند بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadLicenseCostItems();
                ResetForm();
            }
            catch (DbUpdateException ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ البند: {ex.InnerException?.Message ?? ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ غير متوقع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            ItemNameTextBox.IsReadOnly = isReadOnly;
            UnitPriceTextBox.IsReadOnly = isReadOnly;
            SaveCostItemButton.IsEnabled = !isReadOnly;
            CancelEditButton.IsEnabled = !isReadOnly;
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            ResetForm();
        }

        private void ResetForm()
        {
            SelectedLicenseCostItem = new LicenseCostItem(); // إعادة تعيين لبند فارغ
            ItemNameTextBox.Text = string.Empty;
            UnitPriceTextBox.Text = string.Empty;
            LicenseCostsDataGrid.SelectedItem = null; // إلغاء تحديد أي صف في DataGrid
            _isAddingNewItem = false;
            SetInputFieldsReadOnly(true); // إعادة الحقول لوضع القراءة فقط
        }

        private void UnitPriceTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // السماح بالأرقام والنقطة العشرية فقط
            e.Handled = !e.Text.All(c => char.IsDigit(c) || (c == '.' && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)));
        }

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var settingsPage = FindVisualParent<SettingsPage>(this);
            if (settingsPage != null)
            {
                settingsPage.SettingsTitleTextBlock.Visibility = Visibility.Visible;
                settingsPage.SettingsScrollViewer.Visibility = Visibility.Visible;
                settingsPage.SettingsActionButtonsPanel.Visibility = Visibility.Visible;
                settingsPage.SettingsFrame.Visibility = Visibility.Collapsed;
                settingsPage.SettingsFrame.Navigate(null);
                settingsPage.BackToSettingsButton.Visibility = Visibility.Collapsed;
            }
            else if (NavigationService != null && NavigationService.CanGoBack)
            {
                NavigationService.GoBack();
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var homePage = Application.Current.Windows.OfType<HomePage>().FirstOrDefault();
            if (homePage != null)
            {
                homePage.ShowDashboard();
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        // دالة مساعدة للبحث عن العنصر الأب في شجرة الواجهة (Visual Tree)
        private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject parentObject = System.Windows.Media.VisualTreeHelper.GetParent(child);
            if (parentObject == null) return null;
            if (parentObject is T parent) return parent;
            return FindVisualParent<T>(parentObject);
        }
    }
}