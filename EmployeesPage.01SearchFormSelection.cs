// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من EmployeesPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class EmployeesPageContent
    {
        private void ApplyEmployeeSearch()
        {
            if (EmployeesListBox == null) return;
            var previouslySelected = EmployeesListBox.SelectedItem as Employee;
            var filtered = FilterEmployees(
                _allEmployees, SearchEmployeesTextBox?.Text);
            bool previouslyVisible = previouslySelected != null &&
                filtered.Contains(previouslySelected);

            bool wasSuppressed = _suppressEmployeeSelectionChanged;
            _suppressEmployeeSelectionChanged = true;
            try
            {
                EmployeesListBox.ItemsSource = filtered;
                EmployeesListBox.SelectedItem =
                    previouslyVisible ? previouslySelected : null;
            }
            finally { _suppressEmployeeSelectionChanged = wasSuppressed; }

            if (EmployeeSearchCountText != null)
                EmployeeSearchCountText.Text = GlobalSearchService.ResultCountText(
                    filtered.Count, _allEmployees.Count);
            if (NoEmployeesText != null)
            {
                NoEmployeesText.Text =
                    string.IsNullOrWhiteSpace(SearchEmployeesTextBox?.Text)
                        ? "لا يوجد موظفون ضمن هذا الفلتر"
                        : "لا موظفون مطابقون للبحث";
                NoEmployeesText.Visibility = filtered.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            // المحدد خرج من النتائج: لا تبقَ تفاصيله/مرفقاته معروضة
            // بلا تحديد — إلا أثناء إضافة/تعديل غير محفوظ (النموذج
            // مفعّل) فلا تُمسح كتابة المستخدم بسبب بحث في القائمة
            if (previouslySelected != null && !previouslyVisible &&
                NameTextBox?.IsEnabled != true)
            {
                ClearForm();
                EnableForm(false);
            }
        }

        private void SearchEmployeesTextBox_TextChanged(
            object sender, TextChangedEventArgs e) =>
            ApplyEmployeeSearch();

        private void EmployeeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EmployeesListBox != null)
                LoadEmployees();
        }

        private void LoadCompanyLogo()
        {
            if (SettingsManager.CurrentSettings is not null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.LogoPath))
            {
                string logoPath = SettingsManager.CurrentSettings.LogoPath;
                if (File.Exists(logoPath))
                {
                    try
                    {
                        BitmapImage bitmap = new();
                        using (FileStream stream = File.OpenRead(logoPath))
                        {
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = stream;
                            bitmap.EndInit();
                        }
                        CompanyLogoImage.Source = bitmap;
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "تحميل صورة الشعار", ex.InnerException ?? ex, "خطأ في الصورة");
                    }
                }
            }
        }

        private void EnableForm(bool enable)
        {
            _isEditingOrAdding = enable;
            // القائمة والبحث والفلتر وأزرار الإجراءات معطلة أثناء
            // الإضافة/التعديل حتى لا تغيّر التحديد فتدمر تعديلًا
            // غير محفوظ؛ الحفظ وحده مفعّل في هذا الوضع
            if (EmployeesListBox != null)
                EmployeesListBox.IsEnabled = !enable;
            if (SearchEmployeesTextBox != null)
                SearchEmployeesTextBox.IsEnabled = !enable;
            if (EmployeeFilterComboBox != null)
                EmployeeFilterComboBox.IsEnabled = !enable;
            AddEmployeeButton.IsEnabled = _canManageEmployees && !enable;
            EditEmployeeButton.IsEnabled = _canManageEmployees && !enable;
            EndServiceButton.IsEnabled = _canManageEmployees && !enable;
            ReactivateButton.IsEnabled = _canManageEmployees && !enable;
            DeleteEmployeeButton.IsEnabled = _canManageEmployees && !enable;
            SaveButton.IsEnabled = _canManageEmployees && enable;
            RefreshButton.IsEnabled = !enable;
            NameTextBox.IsEnabled = enable;
            JobTitleTextBox.IsEnabled = enable;
            BaseSalaryTextBox.IsEnabled = enable;
            HireDateTextBox.IsEnabled = enable;
            NetSalaryTextBox.IsEnabled = enable;
            PhoneNumberTextBox.IsEnabled = enable;
            EmailTextBox.IsEnabled = enable;
            InsuranceNumberTextBox.IsEnabled = enable;
            BankAccountNumberTextBox.IsEnabled = enable;
            IdCardNumberTextBox.IsEnabled = enable;
            AddressTextBox.IsEnabled = enable;
            NotesTextBox.IsEnabled = enable;
            OrganizationalStructureTextBox.IsEnabled = enable;
            PermissionsTextBox.IsEnabled = enable;
        }

        private void ClearForm()
        {
            // مسح برمجي للنموذج لا يُوسّخ الحارس ولا التتبع.
            using var suspension = SuspendDirtyTracking();
            NameTextBox.Text = string.Empty;
            JobTitleTextBox.Text = string.Empty;
            BaseSalaryTextBox.Text = string.Empty;
            HireDateTextBox.Text = string.Empty;
            NetSalaryTextBox.Text = string.Empty;
            PhoneNumberTextBox.Text = string.Empty;
            EmailTextBox.Text = string.Empty;
            InsuranceNumberTextBox.Text = string.Empty;
            BankAccountNumberTextBox.Text = string.Empty;
            IdCardNumberTextBox.Text = string.Empty;
            AddressTextBox.Text = string.Empty;
            NotesTextBox.Text = string.Empty;
            OrganizationalStructureTextBox.Text = string.Empty;
            PermissionsTextBox.Text = string.Empty;
            StatusTextBox.Text = string.Empty;
            EndDateTextBox.Text = string.Empty;
            EndReasonTextBox.Text = string.Empty;
            StatusBadgeText.Text = "نشط";
            StatusBadgeBorder.Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush");
            EmployeesListBox.SelectedItem = null;
            _currentEmployee = null;
            _pendingPhoto = null;
            EmployeePhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
            _employeeFiles.Clear();
            LoadEmployeeFiles();
        }

        private void EmployeesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEmployeeSelectionChanged) return;
            // تبديل التحديد أثناء تعديل غير محفوظ لا يفقده صامتًا:
            // تجاهل/بقاء، والبقاء يعيد التحديد السابق كما كان.
            if (_dirty.IsDirty
                && !SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                    HostWindow,
                    "توجد بيانات موظف معدّلة لم تُحفظ. تجاهلها والانتقال للموظف المحدد؟",
                    "تغييرات غير محفوظة",
                    yesText: "نعم، تجاهل", noText: "لا، البقاء"))
            {
                _suppressEmployeeSelectionChanged = true;
                try
                {
                    EmployeesListBox.SelectedItem =
                        e.RemovedItems.Count > 0 ? e.RemovedItems[0] : null;
                }
                finally
                {
                    _suppressEmployeeSelectionChanged = false;
                }
                return;
            }
            DisarmDirty();
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                _currentEmployee = selectedEmployee;
                _pendingPhoto = null;
                EnableForm(false);
                NameTextBox.Text = selectedEmployee.Name;
                JobTitleTextBox.Text = selectedEmployee.JobTitle;
                // وضع المرفقات (المحاسب): الرواتب والتأمين والبنك
                // ورقم البطاقة لا تظهر — ليست جزءًا من صلاحيته
                BaseSalaryTextBox.Text = _canManageEmployees
                    ? selectedEmployee.BaseSalary.ToString() : "—";
                HireDateTextBox.Text = selectedEmployee.HireDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                NetSalaryTextBox.Text = _canManageEmployees
                    ? selectedEmployee.NetSalary.ToString() : "—";
                PhoneNumberTextBox.Text = selectedEmployee.PhoneNumber;
                EmailTextBox.Text = selectedEmployee.Email;
                InsuranceNumberTextBox.Text = _canManageEmployees
                    ? selectedEmployee.InsuranceNumber : "—";
                BankAccountNumberTextBox.Text = _canManageEmployees
                    ? selectedEmployee.BankAccountNumber : "—";
                IdCardNumberTextBox.Text = _canManageEmployees
                    ? selectedEmployee.IdCardNumber : "—";
                AddressTextBox.Text = selectedEmployee.Address;
                NotesTextBox.Text = selectedEmployee.Notes;
                OrganizationalStructureTextBox.Text = selectedEmployee.OrganizationalStructure;
                PermissionsTextBox.Text = selectedEmployee.Permissions;
                StatusTextBox.Text = selectedEmployee.StatusDisplay;
                EndDateTextBox.Text = selectedEmployee.EndDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                EndReasonTextBox.Text = selectedEmployee.EndReason;
                StatusBadgeText.Text = selectedEmployee.StatusDisplay;
                StatusBadgeBorder.Background = ThemeService.Brush(
                    selectedEmployee.IsCurrentEmployee
                        ? "UiSuccessBrush"
                        : "UiNeutralButtonBrush");
                LoadEmployeePhoto(selectedEmployee.Id);
                LoadEmployeeFiles(selectedEmployee.Id);
            }
            else
            {
                ClearForm();
                EnableForm(false);
            }
        }

        private void AddEmployee_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            ClearForm();
            EnableForm(true);
            _currentEmployee = new Employee();
            ArmDirty();
            NameTextBox.Focus();
        }

        private void EditEmployee_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                _currentEmployee = selectedEmployee;
                EnableForm(true);
                ArmDirty();
                NameTextBox.Focus();
            }
            else
            {
                AppDialogs.Show("الرجاء تحديد موظف لتعديل بياناته.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e) =>
            SaveEmployee();
    }
}
