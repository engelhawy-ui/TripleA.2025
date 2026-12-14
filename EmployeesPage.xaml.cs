using System;
using SimpleAccountingAppNew.Services;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    public partial class EmployeesPage : Window
    {
        private readonly AppDbContext _dbContext;
        private Employee? _currentEmployee;
        private string? _currentPhotoPath;
        private List<EmployeeFile> _employeeFiles = new List<EmployeeFile>();

        public EmployeesPage()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            LoadEmployees();
            LoadCompanyLogo();
            EnableForm(false);
        }

        private void LoadEmployees()
        {
            // الافتراضي: النشطون فقط (نشط/إجازة) — السابقون من فلتر «السابقون/الكل»
            int filter = EmployeeFilterComboBox?.SelectedIndex ?? 0;
            using (var context = new AppDbContext())
            {
                var query = context.Employees.AsQueryable();
                if (filter == 0)
                    query = query.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave);
                else if (filter == 1)
                    query = query.Where(e => e.Status != EmployeeStatus.Active && e.Status != EmployeeStatus.OnLeave);
                EmployeesListBox.ItemsSource = query.OrderBy(e => e.Name).ToList();
            }
            EnableForm(false);
            ClearForm();
        }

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
                        MessageBox.Show($"حدث خطأ أثناء تحميل صورة الشعار: {ex.Message}", "خطأ في الصورة", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void EnableForm(bool enable)
        {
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
            StatusBadgeBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60));
            EmployeesListBox.SelectedItem = null;
            _currentEmployee = null;
            _currentPhotoPath = null;
            EmployeePhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
            _employeeFiles.Clear();
            LoadEmployeeFiles();
        }

        private void EmployeesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                _currentEmployee = selectedEmployee;
                EnableForm(false);
                NameTextBox.Text = selectedEmployee.Name;
                JobTitleTextBox.Text = selectedEmployee.JobTitle;
                BaseSalaryTextBox.Text = selectedEmployee.BaseSalary.ToString();
                HireDateTextBox.Text = selectedEmployee.HireDate.ToShortDateString();
                NetSalaryTextBox.Text = selectedEmployee.NetSalary.ToString();
                PhoneNumberTextBox.Text = selectedEmployee.PhoneNumber;
                EmailTextBox.Text = selectedEmployee.Email;
                InsuranceNumberTextBox.Text = selectedEmployee.InsuranceNumber;
                BankAccountNumberTextBox.Text = selectedEmployee.BankAccountNumber;
                IdCardNumberTextBox.Text = selectedEmployee.IdCardNumber;
                AddressTextBox.Text = selectedEmployee.Address;
                NotesTextBox.Text = selectedEmployee.Notes;
                OrganizationalStructureTextBox.Text = selectedEmployee.OrganizationalStructure;
                PermissionsTextBox.Text = selectedEmployee.Permissions;
                StatusTextBox.Text = selectedEmployee.StatusDisplay;
                EndDateTextBox.Text = selectedEmployee.EndDate?.ToShortDateString() ?? string.Empty;
                EndReasonTextBox.Text = selectedEmployee.EndReason;
                StatusBadgeText.Text = selectedEmployee.StatusDisplay;
                StatusBadgeBorder.Background = new System.Windows.Media.SolidColorBrush(
                    selectedEmployee.IsCurrentEmployee
                        ? System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60)
                        : System.Windows.Media.Color.FromRgb(0x7F, 0x8C, 0x8D));
                _currentPhotoPath = selectedEmployee.PhotoPath;
                LoadEmployeePhoto(selectedEmployee.PhotoPath);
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
            ClearForm();
            EnableForm(true);
            _currentEmployee = new Employee();
        }

        private void EditEmployee_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                _currentEmployee = selectedEmployee;
                EnableForm(true);
            }
            else
            {
                MessageBox.Show("الرجاء تحديد موظف لتعديل بياناته.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_currentEmployee is null)
            {
                MessageBox.Show("الرجاء الضغط على 'إضافة موظف' أو تحديد موظف لتعديله أولًا.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(NameTextBox.Text))
            {
                MessageBox.Show("الرجاء إدخال اسم الموظف.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                _currentEmployee.Name = NameTextBox.Text.Trim();
                _currentEmployee.JobTitle = JobTitleTextBox.Text;
                _currentEmployee.PhoneNumber = PhoneNumberTextBox.Text;
                _currentEmployee.Email = EmailTextBox.Text;
                _currentEmployee.InsuranceNumber = InsuranceNumberTextBox.Text;
                _currentEmployee.BankAccountNumber = BankAccountNumberTextBox.Text;
                _currentEmployee.IdCardNumber = IdCardNumberTextBox.Text;
                _currentEmployee.Address = AddressTextBox.Text;
                _currentEmployee.Notes = NotesTextBox.Text;
                _currentEmployee.OrganizationalStructure = OrganizationalStructureTextBox.Text;
                _currentEmployee.Permissions = PermissionsTextBox.Text;
                _currentEmployee.PhotoPath = _currentPhotoPath;

                // هنا تم التعديل باستخدام TryParse للتحقق من صحة المدخلات
                if (decimal.TryParse(BaseSalaryTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal baseSalary) && baseSalary >= 0)
                {
                    _currentEmployee.BaseSalary = baseSalary;
                }
                else
                {
                    MessageBox.Show("الرجاء إدخال قيمة صحيحة للراتب الأساسي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (decimal.TryParse(NetSalaryTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal netSalary) && netSalary >= 0)
                {
                    _currentEmployee.NetSalary = netSalary;
                }
                else
                {
                    MessageBox.Show("الرجاء إدخال قيمة صحيحة للراتب الصافي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (DateTime.TryParse(HireDateTextBox.Text, out DateTime hireDate) && hireDate.Date <= DateTime.Today)
                {
                    _currentEmployee.HireDate = hireDate;
                }
                else
                {
                    MessageBox.Show("الرجاء إدخال تاريخ تعيين صحيح لا يتجاوز اليوم (مثال: 2023-10-26).", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (netSalary > baseSalary &&
                    MessageBox.Show("الراتب الصافي أكبر من الراتب الأساسي. هل تريد المتابعة؟", "تأكيد",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    return;
                }

                bool isNewEmployee = _currentEmployee.Id <= 0;
                // استخدام DbContext جديد لتجنب مشكلة tracking
                using (var context = new AppDbContext())
                {
                    if (_currentEmployee.Id > 0)
                    {
                        // تحديث موظف موجود
                        var existingEmployee = context.Employees.Find(_currentEmployee.Id);
                        if (existingEmployee != null)
                        {
                            existingEmployee.Name = _currentEmployee.Name;
                            existingEmployee.JobTitle = _currentEmployee.JobTitle;
                            existingEmployee.PhoneNumber = _currentEmployee.PhoneNumber;
                            existingEmployee.Email = _currentEmployee.Email;
                            existingEmployee.InsuranceNumber = _currentEmployee.InsuranceNumber;
                            existingEmployee.BankAccountNumber = _currentEmployee.BankAccountNumber;
                            existingEmployee.IdCardNumber = _currentEmployee.IdCardNumber;
                            existingEmployee.Address = _currentEmployee.Address;
                            existingEmployee.Notes = _currentEmployee.Notes;
                            existingEmployee.OrganizationalStructure = _currentEmployee.OrganizationalStructure;
                            existingEmployee.Permissions = _currentEmployee.Permissions;
                            existingEmployee.BaseSalary = _currentEmployee.BaseSalary;
                            existingEmployee.NetSalary = _currentEmployee.NetSalary;
                            existingEmployee.HireDate = _currentEmployee.HireDate;
                            existingEmployee.PhotoPath = _currentEmployee.PhotoPath;
                            
                            context.Employees.Update(existingEmployee);
                        }
                    }
                    else
                    {
                        // إضافة موظف جديد
                        context.Employees.Add(_currentEmployee);
                    }

                    context.SaveChanges();
                }

                MessageBox.Show(isNewEmployee ? "تم حفظ الموظف الجديد بنجاح." : "تم تعديل بيانات الموظف بنجاح.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadEmployees();
                ClearForm();
                EnableForm(false);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DeleteEmployee_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, this))
                return;
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                if (MessageBox.Show($"هل أنت متأكد من حذف الموظف {selectedEmployee.Name}؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    try
                    {
                        using (var context = new AppDbContext())
                        {
                            int treasuryCount = context.TreasuryTransactions.Count(t => t.EmployeeId == selectedEmployee.Id);
                            int transactionsCount = context.Transactions.Count(t => t.EmployeeId == selectedEmployee.Id);
                            int supplierPaymentsCount = context.SupplierPayments.Count(sp => sp.EmployeeId == selectedEmployee.Id);
                            int filesCount = context.EmployeeFiles.Count(f => f.EmployeeId == selectedEmployee.Id);
                            int usersCount = context.Users.Count(u => u.EmployeeId == selectedEmployee.Id);
                            if (treasuryCount > 0 || transactionsCount > 0 || supplierPaymentsCount > 0 || filesCount > 0 || usersCount > 0)
                            {
                                MessageBox.Show(
                                    $"لا يمكن حذف الموظف نهائيًا لوجود تاريخ مرتبط به: {treasuryCount} حركة خزينة، {transactionsCount} حركة حسابات، {supplierPaymentsCount} دفعة موردين (عهدة)، {filesCount} ملف، {usersCount} حساب مستخدم.\nاستخدم زر «إنهاء الخدمة» بدل الحذف: بياناته وتاريخه يفضلان محفوظين، ولن يظهر في قوائم الموظفين النشطين أو العهد.",
                                    "حذف غير ممكن", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }

                            var employee = context.Employees.Find(selectedEmployee.Id);
                            if (employee != null)
                            {
                                context.Employees.Remove(employee);
                                context.SaveChanges();
                            }
                        }
                        LoadEmployees();
                        ClearForm();
                        MessageBox.Show("تم حذف الموظف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف الموظف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد موظف لحذفه.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }


        // ===== دورة حياة الموظف: إنهاء الخدمة / إعادة التفعيل =====
        private void EndService_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeesListBox.SelectedItem is not Employee selected)
            {
                MessageBox.Show("الرجاء تحديد موظف أولًا.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!selected.IsCurrentEmployee)
            {
                MessageBox.Show("هذا الموظف سابق بالفعل. استخدم «إعادة تفعيل» إذا رجع للعمل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Window
            {
                Title = $"إنهاء خدمة: {selected.Name}",
                Width = 420, Height = 340,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                FlowDirection = FlowDirection.RightToLeft,
                ResizeMode = ResizeMode.NoResize,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2C, 0x3E, 0x50))
            };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "نوع إنهاء الخدمة:", Foreground = System.Windows.Media.Brushes.White, FontSize = 14, Margin = new Thickness(0, 0, 0, 6) });
            var typeCombo = new ComboBox { Height = 34, FontSize = 14 };
            typeCombo.Items.Add("مستقيل");
            typeCombo.Items.Add("منتهي خدمته");
            typeCombo.Items.Add("متقاعد");
            typeCombo.Items.Add("إجازة");
            typeCombo.SelectedIndex = 0;
            panel.Children.Add(typeCombo);
            panel.Children.Add(new TextBlock { Text = "تاريخ الانتهاء:", Foreground = System.Windows.Media.Brushes.White, FontSize = 14, Margin = new Thickness(0, 14, 0, 6) });
            var datePicker = new DatePicker { SelectedDate = DateTime.Today, Height = 34, FontSize = 14 };
            panel.Children.Add(datePicker);
            panel.Children.Add(new TextBlock { Text = "السبب (اختياري):", Foreground = System.Windows.Media.Brushes.White, FontSize = 14, Margin = new Thickness(0, 14, 0, 6) });
            var reasonBox = new TextBox { Height = 34, FontSize = 14 };
            panel.Children.Add(reasonBox);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            var okButton = new Button { Content = "تأكيد", Width = 110, Height = 38, Margin = new Thickness(6), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8E, 0x44, 0xAD)), Foreground = System.Windows.Media.Brushes.White, FontWeight = FontWeights.Bold };
            var cancelButton = new Button { Content = "إلغاء", Width = 110, Height = 38, Margin = new Thickness(6) };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);
            panel.Children.Add(buttons);
            dialog.Content = panel;

            bool confirmed = false;
            okButton.Click += (_, _) => { confirmed = true; dialog.Close(); };
            cancelButton.Click += (_, _) => dialog.Close();
            dialog.ShowDialog();
            if (!confirmed) return;

            var newStatus = typeCombo.SelectedIndex switch
            {
                0 => EmployeeStatus.Resigned,
                1 => EmployeeStatus.Terminated,
                2 => EmployeeStatus.Retired,
                _ => EmployeeStatus.OnLeave
            };
            try
            {
                using var context = new AppDbContext();
                var employee = context.Employees.Find(selected.Id);
                if (employee == null) return;
                employee.Status = newStatus;
                if (newStatus != EmployeeStatus.OnLeave)
                {
                    employee.EndDate = datePicker.SelectedDate ?? DateTime.Today;
                    employee.EndReason = string.IsNullOrWhiteSpace(reasonBox.Text) ? null : reasonBox.Text.Trim();
                }
                context.SaveChanges();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show(newStatus == EmployeeStatus.OnLeave
                ? "تم تسجيل الموظف في إجازة."
                : "تم إنهاء خدمة الموظف. بياناته وتاريخه محفوظان، ولن يظهر في النشطين أو قوائم العهد.",
                "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            LoadEmployees();
        }

        private void Reactivate_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeesListBox.SelectedItem is not Employee selected)
            {
                MessageBox.Show("الرجاء تحديد موظف أولًا (من فلتر «السابقون» أو «الكل»).", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selected.Status == EmployeeStatus.Active)
            {
                MessageBox.Show("هذا الموظف نشط بالفعل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show($"إعادة تفعيل {selected.Name} كموظف نشط؟\nسيبقى تاريخ انتهاء خدمته السابق وسببه محفوظين في ملفه.",
                    "تأكيد إعادة التفعيل", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                using var context = new AppDbContext();
                var employee = context.Employees.Find(selected.Id);
                if (employee == null) return;
                employee.Status = EmployeeStatus.Active; // EndDate/EndReason يبقيان كسجل تاريخي
                context.SaveChanges();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("تمت إعادة تفعيل الموظف.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            LoadEmployees();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            LoadEmployees();
            ClearForm();
            EnableForm(false);
            MessageBox.Show("تم تحديث قائمة الموظفين بنجاح.", "تحديث", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void HomePage_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(this, new HomePage());
        }

        private void PreviousPage_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(this, new HomePage());
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        // دوال الصور
        private void ChangePhoto_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "ملفات الصور|*.jpg;*.jpeg;*.png;*.bmp|جميع الملفات|*.*",
                Title = "اختر صورة الموظف"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    // حفظ الصورة في مجلد الصور
                    string appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "EmployeePhotos");
                    if (!Directory.Exists(appDataPath))
                        Directory.CreateDirectory(appDataPath);

                    string fileName = $"{Guid.NewGuid()}_{Path.GetFileName(openFileDialog.FileName)}";
                    string filePath = Path.Combine(appDataPath, fileName);
                    File.Copy(openFileDialog.FileName, filePath, true);

                    _currentPhotoPath = filePath;
                    LoadEmployeePhoto(filePath);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء تحميل الصورة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void RemovePhoto_Click(object sender, RoutedEventArgs e)
        {
            // لا نحذف الملف من القرص قبل الحفظ حتى لا تضيع الصورة عند إلغاء التعديل
            _currentPhotoPath = null;
            EmployeePhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
        }

        private void LoadEmployeePhoto(string? photoPath)
        {
            if (!string.IsNullOrEmpty(photoPath) && File.Exists(photoPath))
            {
                try
                {
                    BitmapImage bitmap = new();
                    using (FileStream stream = File.OpenRead(photoPath))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                    }
                    EmployeePhotoImage.Source = bitmap;
                    NoPhotoText.Visibility = Visibility.Collapsed;
                }
                catch
                {
                    EmployeePhotoImage.Source = null;
                    NoPhotoText.Visibility = Visibility.Visible;
                }
            }
            else
            {
                EmployeePhotoImage.Source = null;
                NoPhotoText.Visibility = Visibility.Visible;
            }
        }

        // دوال الملفات
        private void LoadEmployeeFiles(int employeeId = 0)
        {
            using (var context = new AppDbContext())
            {
                if (employeeId > 0)
                {
                    _employeeFiles = context.EmployeeFiles.Where(f => f.EmployeeId == employeeId).ToList();
                }
                else
                {
                    _employeeFiles = new List<EmployeeFile>();
                }
            }

            EmployeeFilesListView.ItemsSource = _employeeFiles.Select(f => new
            {
                FileName = f.FileName,
                Category = f.Category ?? "غير محدد",
                FilePath = f.FilePath,
                Icon = GetFileIcon(f.FileName)
            }).ToList();

            NoFilesText.Visibility = _employeeFiles.Any() ? Visibility.Collapsed : Visibility.Visible;
        }

        private string GetFileIcon(string fileName)
        {
            string extension = Path.GetExtension(fileName).ToLower();
            return extension switch
            {
                ".pdf" => "📄",
                ".doc" or ".docx" => "📝",
                ".xls" or ".xlsx" => "📊",
                ".jpg" or ".jpeg" or ".png" or ".bmp" => "🖼️",
                _ => "📎"
            };
        }

        private void UploadIdCard_Click(object sender, RoutedEventArgs e)
        {
            UploadFile("البطاقة");
        }

        private void UploadCertificate_Click(object sender, RoutedEventArgs e)
        {
            UploadFile("المؤهل");
        }

        private void UploadContract_Click(object sender, RoutedEventArgs e)
        {
            UploadFile("عقد العمل");
        }

        private void UploadOtherFile_Click(object sender, RoutedEventArgs e)
        {
            UploadFile("ملف آخر");
        }

        private void UploadFile(string category)
        {
            if (_currentEmployee == null || _currentEmployee.Id == 0)
            {
                MessageBox.Show("الرجاء إضافة أو تحديد موظف أولاً.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "جميع الملفات|*.*",
                Title = $"اختر ملف {category}"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    // حفظ الملف في مجلد الملفات
                    string appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "EmployeeFiles");
                    if (!Directory.Exists(appDataPath))
                        Directory.CreateDirectory(appDataPath);

                    string fileName = $"{Guid.NewGuid()}_{Path.GetFileName(openFileDialog.FileName)}";
                    string filePath = Path.Combine(appDataPath, fileName);
                    File.Copy(openFileDialog.FileName, filePath, true);

                    using (var context = new AppDbContext())
                    {
                        var employeeFile = new EmployeeFile
                        {
                            EmployeeId = _currentEmployee.Id,
                            FileName = Path.GetFileName(openFileDialog.FileName),
                            FilePath = filePath,
                            Category = category,
                            FileSizeBytes = new FileInfo(filePath).Length,
                            UploadedAt = DateTime.UtcNow
                        };

                        context.EmployeeFiles.Add(employeeFile);
                        context.SaveChanges();
                    }

                    LoadEmployeeFiles(_currentEmployee.Id);
                    MessageBox.Show($"تم رفع ملف {category} بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء رفع الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ViewFile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string filePath && File.Exists(filePath))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = filePath,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء فتح الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void DeleteFile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string filePath)
            {
                if (MessageBox.Show("هل أنت متأكد من حذف هذا الملف؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    try
                    {
                        if (File.Exists(filePath))
                            File.Delete(filePath);

                        using (var context = new AppDbContext())
                        {
                            var file = context.EmployeeFiles.FirstOrDefault(f => f.FilePath == filePath);
                            if (file != null)
                            {
                                context.EmployeeFiles.Remove(file);
                                context.SaveChanges();
                            }
                        }

                        if (_currentEmployee != null)
                            LoadEmployeeFiles(_currentEmployee.Id);

                        MessageBox.Show("تم حذف الملف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(this, new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }
    }
}