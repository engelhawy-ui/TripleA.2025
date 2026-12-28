// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من EmployeesPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class EmployeesPageContent
    {
        /// <summary>
        /// حفظ بمسار الزر نفسه؛ true فقط إن حُفظ فعلًا. كل التحقق
        /// (الاسم/البريد/الراتبان/تاريخ التعيين) يتم على قيم
        /// محلية قبل إسناد أي حقل للموظف، ففشل تحقق لا يترك
        /// كائن القائمة معدّلًا جزئيًا يظهر ببيانات لم تُحفظ.
        /// </summary>
        private bool SaveEmployee()
        {
            if (!RequireManageEmployees()) return false;
            if (_currentEmployee is null)
            {
                AppDialogs.Show("الرجاء الضغط على 'إضافة موظف' أو تحديد موظف لتعديله أولًا.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string name = NameTextBox.Text.Trim();
            if (name.Length == 0)
            {
                AppDialogs.Show("الرجاء إدخال اسم الموظف.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            string email = EmailTextBox.Text.Trim();
            if (email.Length > 0 &&
                !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            {
                AppDialogs.Show("البريد الإلكتروني غير صحيح.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (!decimal.TryParse(BaseSalaryTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal baseSalary) || baseSalary < 0)
            {
                AppDialogs.Show("الرجاء إدخال قيمة صحيحة للراتب الأساسي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!decimal.TryParse(NetSalaryTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal netSalary) || netSalary < 0)
            {
                AppDialogs.Show("الرجاء إدخال قيمة صحيحة للراتب الصافي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!DateTime.TryParse(HireDateTextBox.Text, out DateTime hireDate) || hireDate.Date > DateTime.Today)
            {
                AppDialogs.Show("الرجاء إدخال تاريخ تعيين صحيح لا يتجاوز اليوم (مثال: 2023-10-26).", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (netSalary > baseSalary &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("الراتب الصافي أكبر من الراتب الأساسي. هل تريد المتابعة؟", "تأكيد"))
            {
                return false;
            }

            // التحقق اكتمل: الآن فقط تُسند القيم للموظف
            _currentEmployee.Name = name;
            _currentEmployee.JobTitle = JobTitleTextBox.Text;
            _currentEmployee.PhoneNumber = PhoneNumberTextBox.Text;
            _currentEmployee.Email = email;
            _currentEmployee.InsuranceNumber = InsuranceNumberTextBox.Text;
            _currentEmployee.BankAccountNumber = BankAccountNumberTextBox.Text;
            _currentEmployee.IdCardNumber = IdCardNumberTextBox.Text;
            _currentEmployee.Address = AddressTextBox.Text;
            _currentEmployee.Notes = NotesTextBox.Text;
            _currentEmployee.OrganizationalStructure = OrganizationalStructureTextBox.Text;
            _currentEmployee.Permissions = PermissionsTextBox.Text;
            _currentEmployee.BaseSalary = baseSalary;
            _currentEmployee.NetSalary = netSalary;
            _currentEmployee.HireDate = hireDate;

            try
            {
                bool isNewEmployee = _currentEmployee.Id <= 0;
                using (var context = new AppDbContext())
                {
                    if (_currentEmployee.Id > 0)
                    {
                        var existingEmployee = context.Employees.Find(_currentEmployee.Id);
                        if (existingEmployee == null)
                        {
                            AppDialogs.Show("لم يتم العثور على الموظف في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return false;
                        }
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
                        context.Employees.Update(existingEmployee);
                    }
                    else
                    {
                        context.Employees.Add(_currentEmployee);
                    }
                    context.SaveChanges();
                }
                int savedEmployeeId = _currentEmployee.Id;

                // صورة مختارة قبل حفظ موظف جديد: تدخل القاعدة الآن.
                // فشلها لا يمسحها: تبقى معلقة ويبقى النموذج في وضع
                // التعديل حتى يعيد الحفظ محاولتها بدل ضياعها صامتًا
                bool photoFailed = false;
                if (_pendingPhoto is { } pending && savedEmployeeId > 0)
                {
                    try
                    {
                        using var photoContext = new AppDbContext();
                        EmployeeAttachmentService.SetPersonalPhoto(
                            photoContext, savedEmployeeId,
                            pending.FileName, pending.Bytes);
                        _pendingPhoto = null;
                    }
                    catch (Exception photoEx)
                    {
                        photoFailed = true;
                        AppDialogs.Show(
                            "حُفظت بيانات الموظف لكن تعذر حفظ الصورة داخل القاعدة.\n" +
                            "الصورة ما زالت مختارة؛ اضغط «حفظ البيانات» مرة أخرى لإعادة محاولة حفظها، أو غيّرها من «تغيير الصورة».\n\n" +
                            ArabicError.Format("حفظ الصورة", photoEx),
                            "الصورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }

                if (!photoFailed)
                    AppDialogs.Show(isNewEmployee ? "تم حفظ الموظف الجديد بنجاح." : "تم تعديل بيانات الموظف بنجاح.",
                        "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);

                var pendingPhoto = _pendingPhoto;
                DisarmDirty();
                LoadEmployees();
                // إعادة تحديد الموظف المحفوظ حتى لا تبقى الواجهة
                // بلا تحديد أو على كائن قديم منفصل؛ بحث قائم يخفيه
                // يُمسح حتى يظهر ويُحدَّد
                SelectEmployeeById(savedEmployeeId);
                if (EmployeesListBox.SelectedItem is not Employee selected
                    || selected.Id != savedEmployeeId)
                {
                    if (!string.IsNullOrEmpty(SearchEmployeesTextBox.Text))
                    {
                        SearchEmployeesTextBox.Text = string.Empty;
                        SelectEmployeeById(savedEmployeeId);
                    }
                }
                if (photoFailed)
                {
                    // الصورة المعلقة نجت من إعادة التحميل/التحديد،
                    // والنموذج يعود لوضع التعديل لإعادة المحاولة
                    _pendingPhoto = pendingPhoto;
                    if (_pendingPhoto is { } kept)
                        ShowPhotoBytes(kept.Bytes);
                    EnableForm(true);
                    ArmDirty();
                    MarkDirtyBoth();
                    return false;
                }
                EnableForm(false);
                return true;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ بيانات الموظف", ex.InnerException ?? ex);
                return false;
            }
        }

        private void DeleteEmployee_Click(object sender, RoutedEventArgs e)
        {
            // مطابقة الزر والمعالج: الزر معطّل بلا إدارة موظفين،
            // فالمعالج يطلبها مع صلاحية الحذف القائمة.
            if (!RequireManageEmployees()) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف الموظف {selectedEmployee.Name}؟", "تأكيد الحذف", yesText: "نعم، احذف"))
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
                                AppDialogs.Show(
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
                        AppDialogs.Show("تم حذف الموظف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "حذف الموظف", ex.InnerException ?? ex);
                    }
                }
            }
            else
            {
                AppDialogs.Show("الرجاء تحديد موظف لحذفه.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ===== دورة حياة الموظف: إنهاء الخدمة / إعادة التفعيل =====
        private void EndService_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (EmployeesListBox.SelectedItem is not Employee selected)
            {
                AppDialogs.Show("الرجاء تحديد موظف أولًا.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!selected.IsCurrentEmployee)
            {
                AppDialogs.Show("هذا الموظف سابق بالفعل. استخدم «إعادة تفعيل» إذا رجع للعمل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Window
            {
                Title = $"إنهاء خدمة: {selected.Name}",
                Width = 420, Height = 340,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = HostWindow,
                FlowDirection = FlowDirection.RightToLeft,
                ResizeMode = ResizeMode.NoResize,
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiHeaderBrush")
            };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "نوع إنهاء الخدمة:", Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"), FontSize = 14, Margin = new Thickness(0, 0, 0, 6) });
            var typeCombo = new ComboBox { Height = 34, FontSize = 14 };
            typeCombo.Items.Add("مستقيل");
            typeCombo.Items.Add("منتهي خدمته");
            typeCombo.Items.Add("متقاعد");
            typeCombo.Items.Add("إجازة");
            typeCombo.SelectedIndex = 0;
            panel.Children.Add(typeCombo);
            panel.Children.Add(new TextBlock { Text = "تاريخ الانتهاء:", Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"), FontSize = 14, Margin = new Thickness(0, 14, 0, 6) });
            var datePicker = new DatePicker { SelectedDate = DateTime.Today, Height = 34, FontSize = 14 };
            panel.Children.Add(datePicker);
            panel.Children.Add(new TextBlock { Text = "السبب (اختياري):", Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"), FontSize = 14, Margin = new Thickness(0, 14, 0, 6) });
            var reasonBox = new TextBox { Height = 34, FontSize = 14 };
            panel.Children.Add(reasonBox);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            var okButton = new Button { Content = "تأكيد", Width = 110, Height = 38, Margin = new Thickness(6), Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPurpleBrush"), Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"), FontWeight = FontWeights.Bold };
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
                ArabicError.Show(HostWindow, "تغيير حالة الموظف", ex.InnerException ?? ex);
                return;
            }
            AppDialogs.Show(newStatus == EmployeeStatus.OnLeave
                ? "تم تسجيل الموظف في إجازة."
                : "تم إنهاء خدمة الموظف. بياناته وتاريخه محفوظان، ولن يظهر في النشطين أو قوائم العهد.",
                "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            LoadEmployees();
        }

        private void Reactivate_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (EmployeesListBox.SelectedItem is not Employee selected)
            {
                AppDialogs.Show("الرجاء تحديد موظف أولًا (من فلتر «السابقون» أو «الكل»).", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selected.Status == EmployeeStatus.Active)
            {
                AppDialogs.Show("هذا الموظف نشط بالفعل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"إعادة تفعيل {selected.Name} كموظف نشط؟\nسيبقى تاريخ انتهاء خدمته السابق وسببه محفوظين في ملفه.", "تأكيد إعادة التفعيل"))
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
                ArabicError.Show(HostWindow, "إعادة تفعيل الموظف", ex.InnerException ?? ex);
                return;
            }
            AppDialogs.Show("تمت إعادة تفعيل الموظف.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            LoadEmployees();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            LoadEmployees();
            ClearForm();
            EnableForm(false);
            AppDialogs.Show("تم تحديث قائمة الموظفين بنجاح.", "تحديث", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void PreviousPage_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home);
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}
