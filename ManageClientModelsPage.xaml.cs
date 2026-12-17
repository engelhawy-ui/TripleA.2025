// ManageClientModelsPage.xaml.cs
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic; // لـ List
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class ManageClientModelsPage : Page, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private ObservableCollection<ClientModelConfiguration> _clientModelConfigurations = new();
        private ClientModelConfiguration _selectedClientModelConfiguration = new();
        private bool _isAddingNewItem = false;
        private bool _copyHasMezzanineFloor = false;

        public ObservableCollection<ClientModelConfiguration> ClientModelConfigurations
        {
            get => _clientModelConfigurations;
            set
            {
                _clientModelConfigurations = value;
                OnPropertyChanged(nameof(ClientModelConfigurations));
            }
        }

        public ClientModelConfiguration SelectedClientModelConfiguration
        {
            get => _selectedClientModelConfiguration;
            set
            {
                _selectedClientModelConfiguration = value;
                OnPropertyChanged(nameof(SelectedClientModelConfiguration));
                UpdateClientModelDetailsUI();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public ManageClientModelsPage()
        {
            InitializeComponent();
            // صفحة إعدادات فرعية: Admin/Manager فقط ولو فُتحت مباشرة
            PermissionService.GuardPageOnLoad(this, AppPermission.ManageSettings);
            _context = DbContextManager.GetSharedContext();
            LoadClientModelConfigurations();
            if (!ClientModelConfigurations.Any())
            {
                SelectedClientModelConfiguration = new ClientModelConfiguration();
            }
            else
            {
                if (SelectedClientModelConfiguration == null)
                {
                    SelectedClientModelConfiguration = ClientModelConfigurations.First();
                }
            }
            DataContext = this;
            SetInputFieldsReadOnly(true);

            this.Unloaded += (sender, e) => DbContextManager.DisposeSharedContext();
        }

        private void LoadClientModelConfigurations()
        {
            ClientModelConfigurations.Clear();
            foreach (var item in _context.ClientModelConfigurations.ToList())
            {
                ClientModelConfigurations.Add(item);
            }
            if (ClientModelConfigurations.Any())
            {
                SelectedClientModelConfiguration = ClientModelConfigurations.First();
            }
            else
            {
                SelectedClientModelConfiguration = new ClientModelConfiguration();
            }
        }

        private void UpdateClientModelDetailsUI()
        {
            ModelNameTextBox.Text = SelectedClientModelConfiguration?.ModelName ?? string.Empty;
            GroundFloorAreaTextBox.Text = SelectedClientModelConfiguration?.DefaultGroundFloorArea.ToString("N2") ?? string.Empty;
            RepeatedFloorAreaTextBox.Text = SelectedClientModelConfiguration?.DefaultRepeatedFloorArea.ToString("N2") ?? string.Empty;
            MezzanineAreaTextBox.Text = SelectedClientModelConfiguration?.DefaultMezzanineArea.ToString("N2") ?? string.Empty;
            BasementAreaTextBox.Text = SelectedClientModelConfiguration?.DefaultBasementArea.ToString("N2") ?? string.Empty;
            RoofRoomsAreaTextBox.Text = SelectedClientModelConfiguration?.DefaultRoofRoomsArea.ToString("N2") ?? string.Empty;
            WaterTankAreaTextBox.Text = SelectedClientModelConfiguration?.DefaultWaterTankArea.ToString("N2") ?? string.Empty;
            FenceLengthTextBox.Text = SelectedClientModelConfiguration?.DefaultFenceLength.ToString("N2") ?? string.Empty;

            SetInputFieldsReadOnly(!_isAddingNewItem && SelectedClientModelConfiguration?.Id != 0);
        }

        private void AddClientModel_Click(object sender, RoutedEventArgs e)
        {
            SelectedClientModelConfiguration = new ClientModelConfiguration();
            _isAddingNewItem = true;
            SetInputFieldsReadOnly(false);
            ModelNameTextBox.Text = string.Empty;
            GroundFloorAreaTextBox.Text = string.Empty;
            RepeatedFloorAreaTextBox.Text = string.Empty;
            MezzanineAreaTextBox.Text = string.Empty;
            BasementAreaTextBox.Text = string.Empty;
            RoofRoomsAreaTextBox.Text = string.Empty;
            WaterTankAreaTextBox.Text = string.Empty;
            FenceLengthTextBox.Text = string.Empty;
        }

        private void CopyClientModel_Click(object sender, RoutedEventArgs e)
        {
            var source = SelectedClientModelConfiguration;
            if (source == null || source.Id == 0)
            {
                MessageBox.Show("الرجاء تحديد نموذج قائم لنسخه.", "لا يوجد تحديد",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // نسخ بكل المساحات والسور إلى نموذج جديد قابل للتعديل
            // قبل الحفظ، باسم مقترح لا يصادم موجودًا.
            string suggested = ClientModelService.SuggestCopyName(
                source, ClientModelConfigurations.ToList());
            var copy = ClientModelService.CopyModel(source, suggested);
            _copyHasMezzanineFloor = copy.HasMezzanineFloor;
            SelectedClientModelConfiguration = copy;
            _isAddingNewItem = true;
            SetInputFieldsReadOnly(false);
            ModelNameTextBox.Text = copy.ModelName;
            GroundFloorAreaTextBox.Text = copy.DefaultGroundFloorArea.ToString("N2");
            RepeatedFloorAreaTextBox.Text = copy.DefaultRepeatedFloorArea.ToString("N2");
            MezzanineAreaTextBox.Text = copy.DefaultMezzanineArea.ToString("N2");
            BasementAreaTextBox.Text = copy.DefaultBasementArea.ToString("N2");
            RoofRoomsAreaTextBox.Text = copy.DefaultRoofRoomsArea.ToString("N2");
            WaterTankAreaTextBox.Text = copy.DefaultWaterTankArea.ToString("N2");
            FenceLengthTextBox.Text = copy.DefaultFenceLength.ToString("N2");
            ModelNameTextBox.Focus();
            ModelNameTextBox.SelectAll();
        }

        private void EditClientModel_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedClientModelConfiguration != null && SelectedClientModelConfiguration.Id != 0)
            {
                _isAddingNewItem = false;
                SetInputFieldsReadOnly(false);
            }
            else
            {
                MessageBox.Show("الرجاء تحديد نموذج عميل لتعديله.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteClientModel_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedClientModelConfiguration != null && SelectedClientModelConfiguration.Id != 0)
            {
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف النموذج '{SelectedClientModelConfiguration.ModelName}'؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        var itemToDelete = _context.ClientModelConfigurations.Find(SelectedClientModelConfiguration.Id);
                        if (itemToDelete != null)
                        {
                            _context.ClientModelConfigurations.Remove(itemToDelete);
                            _context.SaveChanges();
                            MessageBox.Show("تم حذف النموذج بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                            LoadClientModelConfigurations();
                            ResetForm();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف النموذج: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد نموذج عميل لحذفه.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SaveClientModel_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(ModelNameTextBox.Text) ||
                string.IsNullOrWhiteSpace(GroundFloorAreaTextBox.Text) ||
                string.IsNullOrWhiteSpace(RepeatedFloorAreaTextBox.Text) ||
                string.IsNullOrWhiteSpace(MezzanineAreaTextBox.Text) ||
                string.IsNullOrWhiteSpace(BasementAreaTextBox.Text) ||
                string.IsNullOrWhiteSpace(RoofRoomsAreaTextBox.Text) ||
                string.IsNullOrWhiteSpace(WaterTankAreaTextBox.Text) ||
                string.IsNullOrWhiteSpace(FenceLengthTextBox.Text))
            {
                MessageBox.Show("الرجاء إدخال جميع البيانات المطلوبة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(GroundFloorAreaTextBox.Text, out decimal groundFloorArea) ||
                !decimal.TryParse(RepeatedFloorAreaTextBox.Text, out decimal repeatedFloorArea) ||
                !decimal.TryParse(MezzanineAreaTextBox.Text, out decimal mezzanineArea) ||
                !decimal.TryParse(BasementAreaTextBox.Text, out decimal basementArea) ||
                !decimal.TryParse(RoofRoomsAreaTextBox.Text, out decimal roofRoomsArea) ||
                !decimal.TryParse(WaterTankAreaTextBox.Text, out decimal waterTankArea) ||
                !decimal.TryParse(FenceLengthTextBox.Text, out decimal fenceLength))
            {
                MessageBox.Show("الرجاء إدخال قيم رقمية صحيحة للمساحات والأطوال.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (groundFloorArea <= 0 || repeatedFloorArea < 0 || mezzanineArea < 0 ||
                basementArea < 0 || roofRoomsArea < 0 || waterTankArea < 0 || fenceLength < 0)
            {
                MessageBox.Show("المساحات والأطوال لا يمكن أن تكون سالبة، ومساحة الأرضي يجب أن تكون أكبر من صفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string modelName = ModelNameTextBox.Text.Trim();

            if (!_isAddingNewItem && (SelectedClientModelConfiguration == null || SelectedClientModelConfiguration.Id == 0))
            {
                MessageBox.Show("الرجاء تحديد نموذج لتعديله أو الضغط على إضافة نموذج جديد.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                if (_isAddingNewItem)
                {
                    if (_context.ClientModelConfigurations.Any(item => item.ModelName == modelName))
                    {
                        MessageBox.Show("اسم النموذج هذا موجود بالفعل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    var newItem = new ClientModelConfiguration
                    {
                        ModelName = modelName,
                        DefaultGroundFloorArea = groundFloorArea,
                        DefaultRepeatedFloorArea = repeatedFloorArea,
                        DefaultMezzanineArea = mezzanineArea,
                        DefaultBasementArea = basementArea,
                        DefaultRoofRoomsArea = roofRoomsArea,
                        DefaultWaterTankArea = waterTankArea,
                        DefaultFenceLength = fenceLength,
                        HasMezzanineFloor = _copyHasMezzanineFloor
                            || mezzanineArea > 0,
                        LastUpdated = DateTime.Now
                    };
                    _context.ClientModelConfigurations.Add(newItem);
                    ClientModelConfigurations.Add(newItem);
                }
                else
                {
                    var itemToUpdate = _context.ClientModelConfigurations.Find(SelectedClientModelConfiguration.Id);
                    if (itemToUpdate != null)
                    {
                        if (itemToUpdate.ModelName != modelName && _context.ClientModelConfigurations.Any(item => item.ModelName == modelName && item.Id != itemToUpdate.Id))
                        {
                            MessageBox.Show("اسم النموذج هذا موجود بالفعل لنموذج آخر.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }

                        itemToUpdate.ModelName = modelName;
                        itemToUpdate.DefaultGroundFloorArea = groundFloorArea;
                        itemToUpdate.DefaultRepeatedFloorArea = repeatedFloorArea;
                        itemToUpdate.DefaultMezzanineArea = mezzanineArea;
                        itemToUpdate.DefaultBasementArea = basementArea;
                        itemToUpdate.DefaultRoofRoomsArea = roofRoomsArea;
                        itemToUpdate.DefaultWaterTankArea = waterTankArea;
                        itemToUpdate.DefaultFenceLength = fenceLength;
                        itemToUpdate.LastUpdated = DateTime.Now;
                        _context.ClientModelConfigurations.Update(itemToUpdate);
                    }
                }

                _context.SaveChanges();
                MessageBox.Show("تم حفظ بيانات النموذج بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadClientModelConfigurations();
                ResetForm();
            }
            catch (DbUpdateException ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ النموذج: {ex.InnerException?.Message ?? ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ غير متوقع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            ModelNameTextBox.IsReadOnly = isReadOnly;
            GroundFloorAreaTextBox.IsReadOnly = isReadOnly;
            RepeatedFloorAreaTextBox.IsReadOnly = isReadOnly;
            MezzanineAreaTextBox.IsReadOnly = isReadOnly;
            BasementAreaTextBox.IsReadOnly = isReadOnly;
            RoofRoomsAreaTextBox.IsReadOnly = isReadOnly;
            WaterTankAreaTextBox.IsReadOnly = isReadOnly;
            FenceLengthTextBox.IsReadOnly = isReadOnly;

            SaveClientModelButton.IsEnabled = !isReadOnly;
            CancelEditButton.IsEnabled = !isReadOnly;
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            ResetForm();
        }

        private void ResetForm()
        {
            SelectedClientModelConfiguration = new ClientModelConfiguration();
            ModelNameTextBox.Text = string.Empty;
            GroundFloorAreaTextBox.Text = string.Empty;
            RepeatedFloorAreaTextBox.Text = string.Empty;
            MezzanineAreaTextBox.Text = string.Empty;
            BasementAreaTextBox.Text = string.Empty;
            RoofRoomsAreaTextBox.Text = string.Empty;
            WaterTankAreaTextBox.Text = string.Empty;
            FenceLengthTextBox.Text = string.Empty;
            ClientModelsDataGrid.SelectedItem = null;
            _isAddingNewItem = false;
            SetInputFieldsReadOnly(true);
        }

        private void DecimalTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(c => char.IsDigit(c) || (c == '.' && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)));
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isAddingNewItem || !IsFormUnchanged())
            {
                var result = MessageBox.Show(
                    "هل تريد حفظ التغييرات قبل العودة إلى الصفحة الرئيسية؟",
                    "تغييرات غير محفوظة",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question, MessageBoxResult.Cancel);

                if (result == MessageBoxResult.Yes)
                {
                    SaveClientModel_Click(sender, e);
                    if (_isAddingNewItem || !IsFormUnchanged())
                    {
                        return;
                    }
                }
                else if (result == MessageBoxResult.Cancel)
                {
                    return;
                }
            }

            // الانتقال المباشر للوحة القيادة في الصفحة الرئيسية
            var homePage = Application.Current.Windows.OfType<HomePage>().FirstOrDefault();
            if (homePage != null)
            {
                homePage.ShowDashboard();
            }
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

        private bool IsFormUnchanged()
        {
            if (SelectedClientModelConfiguration == null) return true;

            return ModelNameTextBox.Text == (SelectedClientModelConfiguration.ModelName ?? string.Empty) &&
                   GroundFloorAreaTextBox.Text == (SelectedClientModelConfiguration.DefaultGroundFloorArea.ToString("N2") ?? string.Empty) &&
                   RepeatedFloorAreaTextBox.Text == (SelectedClientModelConfiguration.DefaultRepeatedFloorArea.ToString("N2") ?? string.Empty) &&
                   MezzanineAreaTextBox.Text == (SelectedClientModelConfiguration.DefaultMezzanineArea.ToString("N2") ?? string.Empty) &&
                   BasementAreaTextBox.Text == (SelectedClientModelConfiguration.DefaultBasementArea.ToString("N2") ?? string.Empty) &&
                   RoofRoomsAreaTextBox.Text == (SelectedClientModelConfiguration.DefaultRoofRoomsArea.ToString("N2") ?? string.Empty) &&
                   WaterTankAreaTextBox.Text == (SelectedClientModelConfiguration.DefaultWaterTankArea.ToString("N2") ?? string.Empty) &&
                   FenceLengthTextBox.Text == (SelectedClientModelConfiguration.DefaultFenceLength.ToString("N2") ?? string.Empty);
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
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