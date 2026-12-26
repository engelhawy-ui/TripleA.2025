using Microsoft.EntityFrameworkCore;
// تم تعديل هذا الـ using ليتوافق مع تغيير الـ namespace في User و UserRole
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System;
using SimpleAccountingAppNew.Views;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew
{
    public partial class UserManagementPageContent : ReportsAdminContentBase, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private ObservableCollection<User> _users = new();

        // تهيئة SelectedUser بقيم غير null لتجنب تحذيرات Nullability
        private User _selectedUser = new() { Role = UserRole.Viewer, Username = string.Empty, PasswordHash = string.Empty };
        private bool _isAddingNewUser = false;

        public ObservableCollection<User> Users
        {
            get => _users;
            set
            {
                _users = value;
                OnPropertyChanged(nameof(Users));
            }
        }

        public User SelectedUser
        {
            get => _selectedUser;
            set
            {
                if (_selectedUser != value)
                {
                    _selectedUser = value;
                    OnPropertyChanged(nameof(SelectedUser));
                    PasswordBox.Clear();
                    ConfirmPasswordBox.Clear();
                    UpdateUserDetailsUI();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public UserManagementPageContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton, ShellSidebar);
            _context = DbContextManager.GetSharedContext();
            DataContext = this;

            // تعيين مصدر البيانات لـ RoleComboBox
            RoleComboBox.ItemsSource = Enum.GetValues(typeof(UserRole)).Cast<UserRole>().ToList();

            LoadUsers();
            RefreshDefaultAccountNotice();

            if (!Users.Any())
            {
                SelectedUser = new() { Role = UserRole.Viewer, Username = string.Empty, PasswordHash = string.Empty }; // تبسيط تعبير new
                _isAddingNewUser = true;
            }
            else
            {
                if (SelectedUser is null || SelectedUser.Id == 0) // استخدام is null بدلاً من == null
                {
                    SelectedUser = Users.First();
                }
            }

            // إدارة المستخدمين Admin/Manager فقط مهما كان مسار الفتح
            GuardWindowPermissionOnLoad(AppPermission.ManageUsers);

            // كشف تعديل غير محفوظ للمضيف فقط؛ لا يغيّر الحفظ/الإلغاء.
            EnableDirtyTracking();
            ResetTrackedDirty();
        }

        // كان في Closing للنافذة المستقلة؛ الآن عند Closed عبر
        // الـwrapper، وداخل Shell عند التخلص الصريح فقط.
        public override void OnHostClosing()
        {
            DbContextManager.DisposeSharedContext();
        }

        public override void RefreshOnActivate()
        {
            if (!HasUnsavedChanges)
                LoadUsers();
        }

        private void UpdateUserDetailsUI()
        {
            UsernameTextBox.Text = SelectedUser?.Username ?? string.Empty; // استخدام null-coalescing operator
            if (SelectedUser != null)
            {
                RoleComboBox.SelectedValue = SelectedUser.Role;
            }
            else
            {
                RoleComboBox.SelectedValue = UserRole.Viewer;
            }

            PasswordBox.Clear();
            ConfirmPasswordBox.Clear();

            // منطق تحديث حالة الأزرار وحقول الإدخال
            if (_isAddingNewUser)
            {
                SetInputFieldsReadOnly(false); // تمكين الكل لوضع الإضافة
            }
            else if (SelectedUser?.Id != 0)
            {
                SetInputFieldsReadOnly(true); // جعل الكل للقراءة فقط عند التحديد (حتى يتم الضغط على تعديل)
            }
            else
            {
                SetInputFieldsReadOnly(true); // لا يوجد مستخدم محدد، جعل الكل للقراءة فقط
            }
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            UsernameTextBox.IsReadOnly = isReadOnly;
            PasswordBox.IsEnabled = !isReadOnly;
            ConfirmPasswordBox.IsEnabled = !isReadOnly;
            RoleComboBox.IsEnabled = !isReadOnly;

            SaveButton.IsEnabled = !isReadOnly;
            CancelButton.IsEnabled = !isReadOnly;
            NewButton.IsEnabled = isReadOnly;
            // تم إزالة هذه الأسطر لأن EditButton و DeleteButton لا يمكن الوصول إليهما مباشرةً
            // EditButton.IsEnabled = isReadOnly && SelectedUser?.Id != 0;
            // DeleteButton.IsEnabled = isReadOnly && SelectedUser?.Id != 0;
        }

        private void SaveUser_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers, HostWindow))
                return;
            string username = UsernameRules.Normalize(UsernameTextBox.Text);
            string password = PasswordBox.Password.Trim();
            string confirmPassword = ConfirmPasswordBox.Password.Trim();

            if (string.IsNullOrWhiteSpace(username))
            {
                MessageBox.Show("الرجاء إدخال اسم المستخدم.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // قاعدة الاسم الجديد الواحدة (كأول تشغيل): تحكم
            // الإنشاء وإعادة التسمية، لا حسابًا قائمًا لم يتغير اسمه
            bool usernameChanged = _isAddingNewUser
                || !UsernameRules.Equals(SelectedUser?.Username, username);
            if (usernameChanged && !UsernameRules.IsValidNew(username))
            {
                MessageBox.Show(UsernameRules.InvalidNewMessage, "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_isAddingNewUser || (!string.IsNullOrEmpty(password) || !string.IsNullOrEmpty(confirmPassword)))
            {
                if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(confirmPassword))
                {
                    MessageBox.Show("الرجاء إدخال وتأكيد كلمة المرور.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (password.Length < 8)
                {
                    MessageBox.Show("كلمة المرور يجب أن تكون 8 أحرف على الأقل.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (password != confirmPassword)
                {
                    MessageBox.Show("كلمة المرور وتأكيدها غير متطابقين.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            try
            {
                if (_isAddingNewUser)
                {
                    if (_context.Users.AsEnumerable().Any(u => UsernameRules.Equals(u.Username, username)))
                    {
                        MessageBox.Show("اسم المستخدم هذا موجود بالفعل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    var newUser = new User // تبسيط تعبير new
                    {
                        Username = username,
                        PasswordHash = PasswordHasher.HashPassword(password),
                        Role = (UserRole)RoleComboBox.SelectedValue,
                        IsActive = true,
                        MustChangePassword = false
                    };
                    _context.Users.Add(newUser);
                }
                else
                {
                    var userToUpdate = _context.Users.Find(SelectedUser.Id);
                    if (userToUpdate != null)
                    {
                        var newRole = (UserRole)RoleComboBox.SelectedValue;
                        // آخر مدير صالح مفعَّل (Admin/Manager، والمعطَّلون
                        // والافتراضيون لا يُحسبون) لا يُخفَّض لغير مدير
                        if (DefaultAccountGuard.IsManagerRole(userToUpdate.Role)
                            && !DefaultAccountGuard.IsManagerRole(newRole)
                            && DefaultAccountGuard.IsLastUsableManager(
                                _context.Users.ToList(), userToUpdate))
                        {
                            MessageBox.Show("لا يمكن تخفيض صلاحية آخر مدير نظام — أنشئ مديراً آخر أولاً حتى لا تُقفل الإدارة.", "حماية الإدارة", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }

                        if (!UsernameRules.Equals(userToUpdate.Username, username) && _context.Users.AsEnumerable().Any(u => UsernameRules.Equals(u.Username, username) && u.Id != userToUpdate.Id))
                        {
                            MessageBox.Show("اسم المستخدم هذا موجود بالفعل لمستخدم آخر.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }

                        userToUpdate.Username = username;
                        if (!string.IsNullOrEmpty(password))
                        {
                            userToUpdate.PasswordHash = PasswordHasher.HashPassword(password);
                            // تعيين كلمة مرور جديدة هو مسار إعادة تفعيل
                            // الحسابات المعطَّلة (منها الافتراضية المعروفة)
                            userToUpdate.IsActive = true;
                            userToUpdate.MustChangePassword = false;
                        }
                        userToUpdate.Role = newRole;
                        _context.Users.Update(userToUpdate);
                    }
                }

                _context.SaveChanges();
                MessageBox.Show("تم حفظ بيانات المستخدم بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadUsers();
                ResetForm();
            }
            catch (DbUpdateException ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ المستخدم: {ex.InnerException?.Message ?? ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ غير متوقع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void EditUser_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers, HostWindow))
                return;
            if (sender is Button button && button.DataContext is User userToEdit)
            {
                SelectedUser = userToEdit;
                _isAddingNewUser = false;
                SetInputFieldsReadOnly(false);
            }
            else if (UsersDataGrid.SelectedItem is User selectedUserFromGrid)
            {
                SelectedUser = selectedUserFromGrid;
                _isAddingNewUser = false;
                SetInputFieldsReadOnly(false);
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مستخدم لتعديل بياناته.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteUser_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers, HostWindow))
                return;
            // زر الحذف داخل الصف يجب أن يحذف مستخدم الصف نفسه لا المحدد في الجدول
            if (sender is Button rowButton && rowButton.DataContext is User rowUser)
                SelectedUser = rowUser;

            if (SelectedUser != null && SelectedUser.Id != 0)
            {
                if (CurrentUser.LoggedInUser != null && SelectedUser.Id == CurrentUser.LoggedInUser.Id)
                {
                    MessageBox.Show("لا يمكنك حذف حسابك الذي سجلت الدخول به.", "حماية الحساب", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (DefaultAccountGuard.IsLastUsableManager(
                        _context.Users.ToList(), SelectedUser))
                {
                    MessageBox.Show("لا يمكن حذف آخر مدير نظام — أنشئ مديراً آخر أولاً حتى لا تُقفل الإدارة.", "حماية الإدارة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            if (SelectedUser != null && SelectedUser.Id != 0)
            {
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف المستخدم {SelectedUser.Username}؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        var userToDelete = _context.Users.Find(SelectedUser.Id);
                        if (userToDelete != null)
                        {
                            _context.Users.Remove(userToDelete);
                            _context.SaveChanges();
                            MessageBox.Show("تم حذف المستخدم بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                            LoadUsers();
                            ResetForm();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف المستخدم: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مستخدم لحذفه.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }


        private void ToggleActiveUser_Click(object sender, RoutedEventArgs e)
        {
            // ككل أزرار الإدارة: صلاحية ManageUsers صراحة، لا
            // الاكتفاء بحارس فتح النافذة (جلسة تبدّلت صلاحيتها
            // أو نافذة باقية بعد قفل الخمول لا تعيد الفحص)
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers, HostWindow))
                return;
            if (sender is Button rowButton && rowButton.DataContext is User rowUser)
                SelectedUser = rowUser;

            if (SelectedUser == null || SelectedUser.Id == 0)
            {
                MessageBox.Show("الرجاء تحديد مستخدم.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var user = _context.Users.Find(SelectedUser.Id);
            if (user == null) return;

            if (user.IsActive)
            {
                // لا تعطيل لحسابك الحالي ولا لآخر مدير مفعَّل بكلمة مرور خاصة
                if (CurrentUser.LoggedInUser != null && user.Id == CurrentUser.LoggedInUser.Id)
                {
                    MessageBox.Show("لا يمكنك تعطيل حسابك الذي سجلت الدخول به.", "حماية الحساب", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (DefaultAccountGuard.IsLastUsableManager(
                        _context.Users.ToList(), user))
                {
                    MessageBox.Show("لا يمكن تعطيل آخر مدير مفعَّل حتى لا تُقفل خارج البرنامج. أنشئ مديراً آخر أولاً.",
                        "حماية الإدارة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                user.IsActive = false;
            }
            else
            {
                // تفعيل حساب ما زال بكلمة مرور افتراضية معروفة ممنوع:
                // عيّن له كلمة مرور جديدة أولاً (وهي تعيد تفعيله تلقائياً).
                if (DefaultAccountGuard.IsKnownDefaultHash(user.PasswordHash))
                {
                    MessageBox.Show("هذا الحساب ما زال بكلمة مرور افتراضية معروفة. عيّن له كلمة مرور جديدة من زر تعديل وسيُفعَّل تلقائياً.",
                        "تنبيه أمان", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                user.IsActive = true;
            }

            _context.SaveChanges();
            LoadUsers();
            ResetForm();
        }

        private void NewUser_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers, HostWindow))
                return;
            _isAddingNewUser = true;
            ResetForm();
            SetInputFieldsReadOnly(false);
            ResetTrackedDirty();
            UsernameTextBox.Focus();
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            _isAddingNewUser = false;
            ResetForm();
            LoadUsers();
            SetInputFieldsReadOnly(true);
            if (Users.Any())
            {
                SelectedUser = Users.First();
            }
            else
            {
                SelectedUser = new() { Role = UserRole.Viewer, Username = string.Empty, PasswordHash = string.Empty }; // تبسيط تعبير new
            }
        }

        private void ResetForm()
        {
            SelectedUser = new() { Role = UserRole.Viewer, Username = string.Empty, PasswordHash = string.Empty }; // تبسيط تعبير new
            UsernameTextBox.Text = string.Empty;
            PasswordBox.Clear();
            ConfirmPasswordBox.Clear();
            RoleComboBox.SelectedItem = UserRole.Viewer;
            UsersDataGrid.SelectedItem = null;
        }
        /// <summary>
        /// تنبيه الحسابات الافتراضية داخل إدارة المستخدمين فقط (بعد
        /// عرضه منبثقًا مرة واحدة عند أول اكتشاف): يظهر ما دامت
        /// حسابات بهاش افتراضي معروف موجودة، ويختفي بتغيير كلمات
        /// مرورها أو حذفها.
        /// </summary>
        private void RefreshDefaultAccountNotice()
        {
            try
            {
                int defaults = _context.Users.AsEnumerable()
                    .Count(u => DefaultAccountGuard.IsKnownDefaultHash(u.PasswordHash));
                if (defaults > 0)
                {
                    DefaultAccountNoticeText.Text =
                        $"⚠️ يوجد {defaults} حساب ما زال بكلمة مرور افتراضية معروفة تاريخياً وهو معطَّل. " +
                        "عيّن له كلمة مرور جديدة من هنا لتفعيله، أو احذفه إن لم تكن تحتاجه.";
                    DefaultAccountNoticeBanner.Visibility = Visibility.Visible;
                }
                else
                {
                    DefaultAccountNoticeBanner.Visibility = Visibility.Collapsed;
                }
            }
            catch
            {
                DefaultAccountNoticeBanner.Visibility = Visibility.Collapsed;
            }
        }


        private void LoadUsers()
        {
            Users.Clear();
            foreach (var user in _context.Users.ToList())
            {
                Users.Add(user);
            }
            RefreshDefaultAccountNotice();
            ResetTrackedDirty();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToWindow(new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        private void UsersDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (UsersDataGrid.SelectedItem is User selectedUser)
            {
                SelectedUser = selectedUser;
                _isAddingNewUser = false;
                SetInputFieldsReadOnly(true);
            }
            else
            {
                ResetForm();
                SetInputFieldsReadOnly(true);
            }
            // تعبئة الحقول برمجيًا عند التحديد ليست تعديلًا.
            ResetTrackedDirty();
        }
    }
}
