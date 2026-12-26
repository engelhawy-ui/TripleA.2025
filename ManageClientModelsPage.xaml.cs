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
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class ManageClientModelsPage : Page, INotifyPropertyChanged
    {
        private AppDbContext _context => DbContextManager.GetSharedContext();
        private ObservableCollection<ClientModelConfiguration> _clientModelConfigurations = new();
        private ClientModelConfiguration _selectedClientModelConfiguration = new();
        private bool _isAddingNewItem = false;
        // كتم حارس التحديد أثناء إعادة التحديد برمجيًا بعد رفض التخلي
        private bool _suppressSelectionGuard = false;

        private static string AreaText(decimal value) =>
            DecimalText.FormatLossless(value);
        private static string AreaText(decimal? value) =>
            value.HasValue ? DecimalText.FormatLossless(value.Value) : string.Empty;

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
                // حارس التحديد: نقر صف آخر أثناء إضافة/تعديل متسخ
                // لا يسرق النموذج ويفقد التعديل صامتًا — تأكيد
                // التخلي أو بقاء التحديد على صف التعديل.
                if (!_suppressSelectionGuard
                    && IsAddingOrEditingDirty()
                    && value != null
                    && !ReferenceEquals(value, _selectedClientModelConfiguration))
                {
                    if (!ConfirmDiscardModelChanges())
                    {
                        _suppressSelectionGuard = true;
                        try
                        {
                            ClientModelsDataGrid.SelectedItem =
                                _selectedClientModelConfiguration;
                        }
                        finally { _suppressSelectionGuard = false; }
                        return;
                    }
                    _isAddingNewItem = false;
                }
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

        private bool IsEditingExistingModel =>
            !_isAddingNewItem
            && SelectedClientModelConfiguration is { Id: not 0 }
            && ModelNameTextBox != null && !ModelNameTextBox.IsReadOnly;

        private bool IsAddingOrEditingDirty() =>
            (_isAddingNewItem || IsEditingExistingModel)
            && !IsFormUnchanged();

        /// <summary>تأكيد التخلي عن إضافة/تعديل نموذج غير محفوظ.</summary>
        private bool ConfirmDiscardModelChanges()
        {
            if (!IsAddingOrEditingDirty()) return true;
            return SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                "عندك تعديل غير محفوظ في نموذج العميل. المتابعة ستفقد هذا التعديل.\n\nهل تتابع دون حفظ؟",
                "تعديل غير محفوظ", yesText: "نعم، تابع دون حفظ");
        }

        public ManageClientModelsPage()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
            // صفحة إعدادات فرعية: Admin/Manager فقط ولو فُتحت مباشرة
            GuardPagePermissionOnLoad(AppPermission.ManageSettings);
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
            ConfigureShellHosting(
                unsavedTitle: "نموذج العميل",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: () =>
                    System.Threading.Tasks.Task.FromResult(SaveClientModel()),
                discardUnsavedChanges: ResetForm,
                refreshOnActivate: RefreshOnActivate);
        }

        public bool HasUnsavedChanges => IsAddingOrEditingDirty();

        public void RefreshOnActivate()
        {
            if (!HasUnsavedChanges)
                LoadClientModelConfigurations();
        }

        /// <summary>صلاحية إدارة الإعدادات لأزرار الصفوف.</summary>
        public bool CanManageSettings =>
            PermissionService.CanCurrentUser(AppPermission.ManageSettings);

        private bool RequireManageSettings() =>
            PermissionService.RequireOrWarn(
                AppPermission.ManageSettings, Window.GetWindow(this));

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
            GroundFloorAreaTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultGroundFloorArea);
            RepeatedFloorAreaTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultRepeatedFloorArea);
            MezzanineAreaTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultMezzanineArea);
            BasementAreaTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultBasementArea);
            RoofRoomsAreaTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultRoofRoomsArea);
            WaterTankAreaTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultWaterTankArea);
            FenceLengthTextBox.Text = AreaText(SelectedClientModelConfiguration?.DefaultFenceLength);

            SetInputFieldsReadOnly(!_isAddingNewItem && SelectedClientModelConfiguration?.Id != 0);
        }

        private void AddClientModel_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (!ConfirmDiscardModelChanges()) return;
            _suppressSelectionGuard = true;
            try { SelectedClientModelConfiguration = new ClientModelConfiguration(); }
            finally { _suppressSelectionGuard = false; }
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
            if (!RequireManageSettings()) return;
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
            if (!ConfirmDiscardModelChanges()) return;
            var copy = ClientModelService.CopyModel(source, suggested);
            _suppressSelectionGuard = true;
            try { SelectedClientModelConfiguration = copy; }
            finally { _suppressSelectionGuard = false; }
            _isAddingNewItem = true;
            SetInputFieldsReadOnly(false);
            ModelNameTextBox.Text = copy.ModelName;
            GroundFloorAreaTextBox.Text = AreaText(copy.DefaultGroundFloorArea);
            RepeatedFloorAreaTextBox.Text = AreaText(copy.DefaultRepeatedFloorArea);
            MezzanineAreaTextBox.Text = AreaText(copy.DefaultMezzanineArea);
            BasementAreaTextBox.Text = AreaText(copy.DefaultBasementArea);
            RoofRoomsAreaTextBox.Text = AreaText(copy.DefaultRoofRoomsArea);
            WaterTankAreaTextBox.Text = AreaText(copy.DefaultWaterTankArea);
            FenceLengthTextBox.Text = AreaText(copy.DefaultFenceLength);
            ModelNameTextBox.Focus();
            ModelNameTextBox.SelectAll();
        }

        private void EditClientModel_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (_isAddingNewItem && !ConfirmDiscardModelChanges()) return;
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
            if (!RequireManageSettings()) return;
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
                            SaveFailureCleanup.SaveChangesOrClear(_context);
                            MessageBox.Show("تم حذف النموذج بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                            LoadClientModelConfigurations();
                            ResetForm();
                        }
                    }
                    catch (Exception ex)
                    {
                        _context.ChangeTracker.Clear();
                        MessageBox.Show(ArabicError.Format("حذف النموذج", ex.InnerException ?? ex), "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
            SaveClientModel();
        }

        private bool SaveClientModel()
        {
            if (!RequireManageSettings()) return false;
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
                return false;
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
                return false;
            }

            if (groundFloorArea <= 0 || repeatedFloorArea < 0 || mezzanineArea < 0 ||
                basementArea < 0 || roofRoomsArea < 0 || waterTankArea < 0 || fenceLength < 0)
            {
                MessageBox.Show("المساحات والأطوال لا يمكن أن تكون سالبة، ومساحة الأرضي يجب أن تكون أكبر من صفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string modelName = ModelNameTextBox.Text.Trim();

            if (!_isAddingNewItem && (SelectedClientModelConfiguration == null || SelectedClientModelConfiguration.Id == 0))
            {
                MessageBox.Show("الرجاء تحديد نموذج لتعديله أو الضغط على إضافة نموذج جديد.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            try
            {
                if (_isAddingNewItem)
                {
                    if (_context.ClientModelConfigurations.Any(item => item.ModelName == modelName))
                    {
                        MessageBox.Show("اسم النموذج هذا موجود بالفعل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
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
                        HasMezzanineFloor =
                            ClientModelService.DeriveHasMezzanine(mezzanineArea),
                        LastUpdated = DateTime.Now
                    };
                    _context.ClientModelConfigurations.Add(newItem);
                }
                else
                {
                    var itemToUpdate = _context.ClientModelConfigurations.Find(SelectedClientModelConfiguration.Id);
                    if (itemToUpdate != null)
                    {
                        if (itemToUpdate.ModelName != modelName && _context.ClientModelConfigurations.Any(item => item.ModelName == modelName && item.Id != itemToUpdate.Id))
                        {
                            MessageBox.Show("اسم النموذج هذا موجود بالفعل لنموذج آخر.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return false;
                        }

                        itemToUpdate.ModelName = modelName;
                        itemToUpdate.DefaultGroundFloorArea = groundFloorArea;
                        itemToUpdate.DefaultRepeatedFloorArea = repeatedFloorArea;
                        itemToUpdate.DefaultMezzanineArea = mezzanineArea;
                        itemToUpdate.DefaultBasementArea = basementArea;
                        itemToUpdate.DefaultRoofRoomsArea = roofRoomsArea;
                        itemToUpdate.DefaultWaterTankArea = waterTankArea;
                        itemToUpdate.DefaultFenceLength = fenceLength;
                        itemToUpdate.HasMezzanineFloor =
                            ClientModelService.DeriveHasMezzanine(mezzanineArea);
                        itemToUpdate.LastUpdated = DateTime.Now;
                        _context.ClientModelConfigurations.Update(itemToUpdate);
                    }
                }

                SaveFailureCleanup.SaveChangesOrClear(_context);
                MessageBox.Show("تم حفظ بيانات النموذج بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadClientModelConfigurations();
                ResetForm();
                return true;
            }
            catch (DbUpdateException ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("حفظ النموذج", ex.InnerException ?? ex), "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("حفظ النموذج", ex.InnerException ?? ex), "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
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

            SaveClientModelButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.ManageSettings)
                && !isReadOnly;
            CancelEditButton.IsEnabled = !isReadOnly;
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            ResetForm();
        }

        private void ResetForm()
        {
            _suppressSelectionGuard = true;
            try { SelectedClientModelConfiguration = new ClientModelConfiguration(); }
            finally { _suppressSelectionGuard = false; }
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

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس رجوع كحارس الرئيسية: لا فقد صامت لتعديل نموذج
            if (!ConfirmDiscardModelChanges()) return;
            if (TryRequestRoute(
                    SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Settings))
                return;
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
            var model = SelectedClientModelConfiguration;
            // خانة فارغة عند الإضافة تعادل صفر النموذج الجديد،
            // فلا يُحسب فتح الإضافة تعديلًا متسخًا
            static bool SameArea(string text, decimal value) =>
                text == AreaText(value)
                || (string.IsNullOrWhiteSpace(text) && value == 0);
            return ModelNameTextBox.Text == (model.ModelName ?? string.Empty)
                && SameArea(GroundFloorAreaTextBox.Text, model.DefaultGroundFloorArea)
                && SameArea(RepeatedFloorAreaTextBox.Text, model.DefaultRepeatedFloorArea)
                && SameArea(MezzanineAreaTextBox.Text, model.DefaultMezzanineArea)
                && SameArea(BasementAreaTextBox.Text, model.DefaultBasementArea)
                && SameArea(RoofRoomsAreaTextBox.Text, model.DefaultRoofRoomsArea)
                && SameArea(WaterTankAreaTextBox.Text, model.DefaultWaterTankArea)
                && SameArea(FenceLengthTextBox.Text, model.DefaultFenceLength);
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