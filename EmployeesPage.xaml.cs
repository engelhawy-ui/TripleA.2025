using System;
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
            using (var context = new AppDbContext())
            {
                EmployeesListBox.ItemsSource = context.Employees.OrderBy(e => e.Name).ToList();
            }
            EnableForm(false);
            ClearForm();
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

            try
            {
                _currentEmployee.Name = NameTextBox.Text;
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
                if (decimal.TryParse(BaseSalaryTextBox.Text, out decimal baseSalary))
                {
                    _currentEmployee.BaseSalary = baseSalary;
                }
                else
                {
                    MessageBox.Show("الرجاء إدخال قيمة صحيحة للراتب الأساسي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (decimal.TryParse(NetSalaryTextBox.Text, out decimal netSalary))
                {
                    _currentEmployee.NetSalary = netSalary;
                }
                else
                {
                    MessageBox.Show("الرجاء إدخال قيمة صحيحة للراتب الصافي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (DateTime.TryParse(HireDateTextBox.Text, out DateTime hireDate))
                {
                    _currentEmployee.HireDate = hireDate;
                }
                else
                {
                    MessageBox.Show("الرجاء إدخال تاريخ صحيح (مثال: 2023-10-26).", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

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
                            MessageBox.Show("تم تعديل بيانات الموظف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                    }
                    else
                    {
                        // إضافة موظف جديد
                        context.Employees.Add(_currentEmployee);
                        MessageBox.Show("تم حفظ الموظف الجديد بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }

                    context.SaveChanges();
                }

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
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                if (MessageBox.Show($"هل أنت متأكد من حذف الموظف {selectedEmployee.Name}؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    _dbContext.Employees.Remove(selectedEmployee);
                    _dbContext.SaveChanges();
                    LoadEmployees();
                    ClearForm();
                    MessageBox.Show("تم حذف الموظف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد موظف لحذفه.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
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
            this.Hide();
            HomePage homePage = new();
            homePage.Show();
            Close();
        }

        private void PreviousPage_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            HomePage homePage = new();
            homePage.Show();
            Close();
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            App.ShutdownApplication();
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
            if (!string.IsNullOrEmpty(_currentPhotoPath) && File.Exists(_currentPhotoPath))
            {
                try
                {
                    File.Delete(_currentPhotoPath);
                }
                catch { }
            }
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
            var homePage = new HomePage();
            homePage.Show();
            this.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }
    }
}