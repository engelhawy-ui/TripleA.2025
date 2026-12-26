// ManageEngineersPage.xaml.cs
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32; // لـ OpenFileDialog
using System.Windows.Media.Imaging; // لـ BitmapImage
using System.Collections.Generic; // لـ List
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class ManageEngineersPage : Page, INotifyPropertyChanged
    {
        // السياق المشترك يُقرأ عند كل استعمال ولا يُصرَّف عند
        // Unloaded حتى لا يُكسر عمل الصفحة التالية.
        private AppDbContext _context => DbContextManager.GetSharedContext();
        private ObservableCollection<Engineer> _engineers = new();
        private Engineer _selectedEngineer = new();
        private bool _isAddingNewEngineer = false;

        public ObservableCollection<Engineer> Engineers
        {
            get => _engineers;
            set
            {
                _engineers = value;
                OnPropertyChanged(nameof(Engineers));
            }
        }

        public Engineer SelectedEngineer
        {
            get => _selectedEngineer;
            set
            {
                _selectedEngineer = value;
                OnPropertyChanged(nameof(SelectedEngineer));
                UpdateEngineerDetailsUI();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public ManageEngineersPage()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
            // صفحة إعدادات فرعية: Admin/Manager فقط ولو فُتحت مباشرة
            GuardPagePermissionOnLoad(AppPermission.ManageSettings);
            DataContext = this;

            LoadEngineers();
            SetInputFieldsReadOnly(true);
            AddNewEngineerButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.ManageSettings);
            ConfigureShellHosting(
                unsavedTitle: "بيانات المهندس",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: () =>
                    System.Threading.Tasks.Task.FromResult(SaveEngineer()),
                discardUnsavedChanges: () =>
                {
                    RevertUnsavedEdits();
                    ResetForm();
                },
                refreshOnActivate: RefreshOnActivate);
        }

        public bool HasUnsavedChanges =>
            _context.ChangeTracker.Entries<Engineer>()
                .Any(en => en.State == EntityState.Modified)
            || (_isAddingNewEngineer
                && !string.IsNullOrWhiteSpace(SelectedEngineer?.Name));

        public void RefreshOnActivate()
        {
            if (!HasUnsavedChanges)
                LoadEngineers();
        }

        private bool RequireManageSettings() =>
            PermissionService.RequireOrWarn(
                AppPermission.ManageSettings, Window.GetWindow(this));

        private void LoadEngineers()
        {
            Engineers.Clear();
            foreach (var engineer in _context.Engineers.OrderBy(e => e.Name).ToList())
            {
                Engineers.Add(engineer);
            }
        }

        private void EngineersDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RevertUnsavedEdits();
            _isAddingNewEngineer = false;
            SetInputFieldsReadOnly(true);
        }

        // الحقول مربوطة مباشرة بكيان متتبَّع في سياق مشترك: أي تعديل غير محفوظ
        // كان يبقى في الذاكرة ويُحفظ لاحقًا مع أي عملية حفظ أخرى في البرنامج.
        private void RevertUnsavedEdits()
        {
            foreach (var entry in _context.ChangeTracker.Entries<Engineer>()
                         .Where(en => en.State == EntityState.Modified).ToList())
            {
                entry.Reload();
            }
        }

        private void AddNewEngineer_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            _isAddingNewEngineer = true;
            SelectedEngineer = new Engineer();
            SetInputFieldsReadOnly(false);
        }

        private void EditEngineer_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (SelectedEngineer != null && SelectedEngineer.Id != 0)
            {
                _isAddingNewEngineer = false;
                SetInputFieldsReadOnly(false);
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مهندس لتعديله.", "تعديل مهندس", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void DeleteEngineer_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (SelectedEngineer != null && SelectedEngineer.Id != 0)
            {
                int inUse = _context.Workflows.Count(w => w.AssignedTo == SelectedEngineer.Id)
                          + _context.WorkflowSteps.Count(s => s.AssignedTo == SelectedEngineer.Id)
                          + _context.LandLicenseContracts.Count(c => c.EngineerId == SelectedEngineer.Id)
                          + _context.Clients.Count(c => c.EngineerId == SelectedEngineer.Id
                              || c.SoilConsultantEngineerId == SelectedEngineer.Id);
                if (inUse > 0)
                {
                    MessageBox.Show($"لا يمكن حذف المهندس {SelectedEngineer.Name}: مرتبط بـ {inUse} معاملة/خطوة/عقد. أعد إسنادها لمهندس آخر أولًا.",
                        "المهندس مستخدم", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد أنك تريد حذف المهندس {SelectedEngineer.Name}؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        _context.Engineers.Remove(SelectedEngineer);
                        _context.SaveChanges();
                        LoadEngineers();
                        ResetForm();
                        MessageBox.Show("تم حذف المهندس بنجاح.", "حذف", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ArabicError.Format("حذف المهندس", ex.InnerException ?? ex), "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مهندس لحذفه.", "حذف مهندس", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void SaveEngineer_Click(object sender, RoutedEventArgs e)
        {
            SaveEngineer();
        }

        private bool SaveEngineer()
        {
            if (!RequireManageSettings()) return false;
            if (string.IsNullOrWhiteSpace(SelectedEngineer.Name))
            {
                MessageBox.Show("اسم المهندس مطلوب.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            SelectedEngineer.Name = SelectedEngineer.Name.Trim();

            SelectedEngineer.Email = string.IsNullOrWhiteSpace(SelectedEngineer.Email)
                ? null
                : SelectedEngineer.Email.Trim();
            if (SelectedEngineer.Email != null &&
                !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(SelectedEngineer.Email))
            {
                MessageBox.Show("صيغة البريد الإلكتروني غير صحيحة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (_context.Engineers.Any(en => en.Name == SelectedEngineer.Name && en.Id != SelectedEngineer.Id) &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("يوجد مهندس آخر بنفس الاسم. هل تريد الحفظ على أي حال؟", "اسم مكرر"))
            {
                return false;
            }

            try
            {
                if (_isAddingNewEngineer)
                {
                    _context.Engineers.Add(SelectedEngineer);
                }
                else
                {
                    _context.Engineers.Update(SelectedEngineer);
                }
                _context.SaveChanges();
                LoadEngineers();
                ResetForm();
                MessageBox.Show("تم حفظ بيانات المهندس بنجاح.", "حفظ", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ArabicError.Format("حفظ بيانات المهندس", ex.InnerException ?? ex), "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            RevertUnsavedEdits();
            ResetForm();
        }

        private void ResetForm()
        {
            SelectedEngineer = new Engineer();
            _isAddingNewEngineer = false;
            EngineersDataGrid.SelectedItem = null;
            SetInputFieldsReadOnly(true);
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            NameTextBox.IsReadOnly = isReadOnly;
            EngineeringRegistryTextBox.IsReadOnly = isReadOnly;
            SyndicateRegistrationTextBox.IsReadOnly = isReadOnly;
            ConsultantNumberTextBox.IsReadOnly = isReadOnly;
            IDCardNumberTextBox.IsReadOnly = isReadOnly;
            AddressTextBox.IsReadOnly = isReadOnly;
            CityAndGovernorateTextBox.IsReadOnly = isReadOnly;
            PhoneNumberTextBox.IsReadOnly = isReadOnly;
            EmailTextBox.IsReadOnly = isReadOnly;
            TaxCardNumberTextBox.IsReadOnly = isReadOnly;

            StampImagePathTextBox.IsReadOnly = isReadOnly;
            SignatureImagePathTextBox.IsReadOnly = isReadOnly;
            bool canManage = PermissionService.CanCurrentUser(
                AppPermission.ManageSettings);
            BrowseStampButton.IsEnabled = canManage && !isReadOnly;
            BrowseSignatureButton.IsEnabled = canManage && !isReadOnly;
            SaveEngineerButton.IsEnabled = canManage && !isReadOnly;
            CancelEditButton.IsEnabled = !isReadOnly;
        }

        private void BrowseStampButton_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            OpenFileDialog openFileDialog = new()
            {
                Filter = "Image files (*.png;*.jpeg;*.jpg;*.gif;*.bmp)|*.png;*.jpeg;*.jpg;*.gif;*.bmp|All files (*.*)|*.*"
            };
            if (openFileDialog.ShowDialog() == true)
            {
                SelectedEngineer.StampImagePath = openFileDialog.FileName;
                UpdateImagePreview(StampImagePreview, SelectedEngineer.StampImagePath);
                OnPropertyChanged(nameof(SelectedEngineer));
            }
        }

        private void BrowseSignatureButton_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            OpenFileDialog openFileDialog = new()
            {
                Filter = "Image files (*.png;*.jpeg;*.jpg;*.gif;*.bmp)|*.png;*.jpeg;*.jpg;*.gif;*.bmp|All files (*.*)|*.*"
            };
            if (openFileDialog.ShowDialog() == true)
            {
                SelectedEngineer.SignatureImagePath = openFileDialog.FileName;
                UpdateImagePreview(SignatureImagePreview, SelectedEngineer.SignatureImagePath);
                OnPropertyChanged(nameof(SelectedEngineer));
            }
        }

        private void UpdateEngineerDetailsUI()
        {
            UpdateImagePreview(StampImagePreview, SelectedEngineer?.StampImagePath);
            UpdateImagePreview(SignatureImagePreview, SelectedEngineer?.SignatureImagePath);

            bool canManage = PermissionService.CanCurrentUser(
                AppPermission.ManageSettings);
            EditEngineerButton.IsEnabled = canManage && SelectedEngineer != null && SelectedEngineer.Id != 0;
            DeleteEngineerButton.IsEnabled = canManage && SelectedEngineer != null && SelectedEngineer.Id != 0;
        }

        private static void UpdateImagePreview(Image imgControl, string? imagePath)
        {
            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    BitmapImage bitmap = new();
                    using (FileStream stream = File.OpenRead(imagePath))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                    }
                    imgControl.Source = bitmap;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ArabicError.Format("تحميل معاينة الصورة", ex.InnerException ?? ex), "خطأ في الصورة", MessageBoxButton.OK, MessageBoxImage.Error);
                    imgControl.Source = null;
                }
            }
            else
            {
                imgControl.Source = null;
            }
        }

        // --- التعديلات الخاصة بأزرار التنقل والخروج ---

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (HasUnsavedChanges && !ConfirmDiscardIfDirtyClassic())
                return;
            if (TryRequestRoute(
                    SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Settings))
                return;
            // البحث عن صفحة الإعادة الأب (SettingsPage) وإعادة إظهار محتواها وإخفاء الـ Frame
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