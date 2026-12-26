using System;
using System.Linq;
using System.Media;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class LoginPage : Window
    {
        // بادئة القيم المشفرة بـ DPAPI في الريجستري (لتمييزها عن القيم القديمة المحفوظة بنص صريح)
        private const string DpapiPrefix = "DPAPI:";

        private bool _isPasswordVisible = false;

        // قفل خمول الجلسة (بند 22): نفس شاشة الدخول، لكن بلا تعبئة
        // كلمة سر محفوظة، ولا يفتح إلا نفس المستخدم، ونجاحه يعيد
        // النوافذ المخفية كما هي بدل فتح الرئيسية من جديد.
        private readonly bool _idleLock;
        private readonly string? _lockedUsername;
        private bool _unlocking;
        private readonly LoginAttemptLimiter _attemptLimiter = new();

        public LoginPage() : this(idleLock: false, lockedUsername: null)
        {
        }

        public LoginPage(bool idleLock, string? lockedUsername)
        {
            _idleLock = idleLock;
            _lockedUsername = lockedUsername;
            InitializeComponent();
            LoadCompanyInfo();
            LoadLoginCredentials();
            if (_idleLock)
            {
                if (!string.IsNullOrEmpty(_lockedUsername))
                    UsernameTextBox.Text = _lockedUsername;
                // لا كلمة سر معبأة في القفل أبدًا، حتى مع «تذكرني»
                PasswordBox.Clear();
                VisiblePasswordTextBox.Text = string.Empty;
                ShowError("قُفلت الجلسة لعدم النشاط. أدخل كلمة مرورك للمتابعة من حيث توقفت — عملك كما هو لم يُغلق.");
                PasswordBox.Focus();
            }
        }

        private int MaxLoginAttempts =>
            SettingsManager.CurrentSettings?.MaxFailedLoginAttempts
            ?? LoginAttemptLimiter.DefaultMaxAttempts;

        private static string FormatLockRemaining(TimeSpan remaining)
        {
            if (remaining.TotalMinutes >= 1)
                return $"{Math.Ceiling(remaining.TotalMinutes):0} دقيقة";
            return $"{Math.Max(1, Math.Ceiling(remaining.TotalSeconds)):0} ثانية";
        }

        /// <summary>تسجيل فشل دخول وعرض رسالة عامة + حالة الحد.</summary>
        private void RegisterLoginFailure(string username)
        {
            LoginLockState state = _attemptLimiter.RecordFailure(username, MaxLoginAttempts);
            // حدث جهاز (بند 6): فشل/قفل دخول بلا كلمة مرور أبدًا
            DeviceAudit.TryRecord(DeviceAuditCategory.Login,
                state.IsLocked ? "LoginLocked" : "LoginFailed",
                state.IsLocked
                    ? $"قُفل حساب «{username}» مؤقتًا بعد محاولات دخول فاشلة"
                    : $"محاولة دخول فاشلة للحساب «{username}»",
                outcome: "Failure", username: username);
            string message = "اسم المستخدم أو كلمة المرور غير صحيحة.";
            if (state.IsLocked)
                message += $" قُفل هذا الحساب مؤقتًا بعد محاولات فاشلة متكررة — حاول بعد {FormatLockRemaining(state.RemainingLock)}.";
            else if (state.AttemptsRemainingBeforeLock != int.MaxValue &&
                     state.AttemptsRemainingBeforeLock <= 2)
                message += $" تبقّى {state.AttemptsRemainingBeforeLock} محاولة قبل قفل مؤقت.";
            ShowError(message);
            PasswordBox.Clear();
            PasswordBox.Focus();
        }

        private void LoadCompanyInfo()
        {
            try
            {
                // تحميل اسم الشركة من الإعدادات
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    var titleTextBlock = this.FindName("SystemTitleTextBlock") as TextBlock;
                    if (titleTextBlock != null)
                    {
                        titleTextBlock.Text = $"نظام {SettingsManager.CurrentSettings.CompanyName} المحاسبي";
                    }
                }

                // تحميل شعار الشركة من الإعدادات
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.LogoPath) && System.IO.File.Exists(SettingsManager.CurrentSettings.LogoPath))
                {
                    try
                    {
                        var companyLogo = this.FindName("LoginCompanyLogo") as Image;
                        if (companyLogo != null)
                        {
                            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                            using (var stream = System.IO.File.OpenRead(SettingsManager.CurrentSettings.LogoPath))
                            {
                                bitmap.BeginInit();
                                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                bitmap.StreamSource = stream;
                                bitmap.EndInit();
                            }
                            companyLogo.Source = bitmap;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error loading company logo in login: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading company info in login: {ex.Message}");
            }
        }

        private void TogglePasswordButton_Click(object sender, RoutedEventArgs e)
        {
            _isPasswordVisible = !_isPasswordVisible;

            if (_isPasswordVisible)
            {
                // إظهار النص الصريح وإخفاء الـ PasswordBox
                VisiblePasswordTextBox.Text = PasswordBox.Password;
                PasswordBox.Visibility = Visibility.Collapsed;
                VisiblePasswordTextBox.Visibility = Visibility.Visible;
                EyeIconTextBlock.Text = "👁‍🗨"; // تغيير شكل الأيقونة للإشارة إلى أن النص مرئي
                VisiblePasswordTextBox.Focus();
                VisiblePasswordTextBox.CaretIndex = VisiblePasswordTextBox.Text.Length;
            }
            else
            {
                // إعادة إخفاء النص وإظهار الـ PasswordBox
                PasswordBox.Password = VisiblePasswordTextBox.Text;
                VisiblePasswordTextBox.Visibility = Visibility.Collapsed;
                PasswordBox.Visibility = Visibility.Visible;
                EyeIconTextBlock.Text = "👁"; // شكل العين العادية
                PasswordBox.Focus();
            }
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            // التحقق من أن الـ VisiblePasswordTextBox تم إنشاؤه لتجنب الـ NullReferenceException أثناء بدء التشغيل
            if (!_isPasswordVisible && VisiblePasswordTextBox != null)
            {
                VisiblePasswordTextBox.Text = PasswordBox.Password;
            }
        }

        private void VisiblePasswordTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isPasswordVisible && PasswordBox != null)
            {
                PasswordBox.Password = VisiblePasswordTextBox.Text;
            }
        }

        private void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            string username = UsernameRules.Normalize(UsernameTextBox.Text);
            string password = PasswordBox.Password.Trim();

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                MessageBox.Show("الرجاء إدخال اسم المستخدم وكلمة المرور.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // قفل مؤقت قائم: لا تُفحص كلمة المرور أصلًا حتى ينتهي
            LoginLockState lockState = _attemptLimiter.Check(username, MaxLoginAttempts);
            if (lockState.IsLocked)
            {
                DeviceAudit.TryRecord(DeviceAuditCategory.Login,
                    "LoginBlockedWhileLocked",
                    $"محاولة دخول لحساب مقفل مؤقتًا «{username}»",
                    outcome: "Failure", username: username);
                ShowError("هذا الحساب مقفل مؤقتًا بعد محاولات دخول فاشلة متكررة. " +
                          $"حاول بعد {FormatLockRemaining(lockState.RemainingLock)}.");
                PasswordBox.Clear();
                PasswordBox.Focus();
                return;
            }

            try
            {
                using (var dbContext = new AppDbContext())
                {
                    // مقارنة بمفتاح موحد بلا حساسية لحالة الحروف
                    // كقاعدة منع التكرار نفسها؛ جدول المستخدمين
                    // صغير فالمقارنة في الذاكرة مقصودة وآمنة
                    var user = dbContext.Users.AsEnumerable()
                        .FirstOrDefault(u => UsernameRules.Equals(u.Username, username));

                    if (user != null)
                    {
                        try
                        {
                            if (PasswordHasher.VerifyPassword(password, user.PasswordHash))
                            {
                                // قفل الخمول لا يفتحه إلا صاحب الجلسة
                                // نفسه؛ دخول غيره هنا لا يُحسب فشلًا
                                // ولا يفتح نوافذ عمل غيره.
                                if (_idleLock &&
                                    !UsernameRules.Equals(username, _lockedUsername))
                                {
                                    ShowError("الجلسة المقفلة تخص مستخدمًا آخر. يجب أن يدخل صاحب الجلسة نفسه لفتحها، أو اخرج من البرنامج.");
                                    PasswordBox.Clear();
                                    PasswordBox.Focus();
                                    return;
                                }

                                // كلمة صحيحة: تصفير حد المحاولات وتدرجه
                                _attemptLimiter.RecordSuccess(username);

                                // حساب معطَّل (منها الافتراضية المعروفة): لا دخول
                                // حتى يعيّن المدير كلمة مرور جديدة من إدارة المستخدمين.
                                // يُكشف التعطيل بعد نجاح التحقق فقط.
                                if (!user.IsActive)
                                {
                                    DeviceAudit.TryRecord(
                                        DeviceAuditCategory.Login,
                                        "LoginDisabledAccount",
                                        $"محاولة دخول لحساب معطَّل «{username}»",
                                        outcome: "Failure",
                                        username: username,
                                        userRole: user.Role.ToString());
                                    ShowError("هذا الحساب معطَّل. اطلب من المدير تعيين كلمة مرور جديدة له من صفحة إدارة المستخدمين.");
                                    PasswordBox.Clear();
                                    PasswordBox.Focus();
                                    return;
                                }

                                // فرض تغيير كلمة المرور: علم صريح، أو هاش افتراضي
                                // معروف، أو حساب مزروع الاسم بهاش قديم التنسيق.
                                if (DefaultAccountGuard.MustForcePasswordChange(user))
                                {
                                    string? newPassword = null;
                                    for (int attempt = 0; attempt < 3 && newPassword == null; attempt++)
                                    {
                                        var changeWindow = new ForceChangePasswordWindow(username);
                                        changeWindow.Owner = this;
                                        if (changeWindow.ShowDialog() != true
                                            || string.IsNullOrEmpty(changeWindow.NewPassword))
                                        {
                                            break;
                                        }
                                        if (changeWindow.NewPassword == password)
                                        {
                                            MessageBox.Show("كلمة المرور الجديدة يجب أن تختلف عن الحالية.",
                                                "تغيير كلمة المرور", MessageBoxButton.OK, MessageBoxImage.Warning);
                                            continue;
                                        }
                                        newPassword = changeWindow.NewPassword;
                                    }

                                    if (newPassword == null)
                                    {
                                        ShowError("يجب تغيير كلمة المرور الحالية للمتابعة.");
                                        PasswordBox.Clear();
                                        PasswordBox.Focus();
                                        return;
                                    }

                                    user.PasswordHash = PasswordHasher.HashPassword(newPassword);
                                    user.MustChangePassword = false;
                                    user.IsActive = true;
                                    using (PermissionService.BeginSystemSaveScope(
                                        "تغيير كلمة مرور مفروض عند الدخول"))
                                        dbContext.SaveChanges();
                                    DeviceAudit.TryRecord(
                                        DeviceAuditCategory.Login,
                                        "ForcedPasswordChanged",
                                        $"غيّر «{username}» كلمة مروره المفروضة عند الدخول",
                                        username: username,
                                        userRole: user.Role.ToString());
                                    password = newPassword;

                                    // بعد تأمين هذا الحساب قد يصبح تعطيل باقي
                                    // الحسابات الافتراضية آمناً الآن.
                                    DefaultAccountGuard.AuditAndSecure(dbContext);
                                }
                                else if (PasswordHasher.NeedsRehash(user.PasswordHash))
                                {
                                    // ترقية شفافة للهاشات القديمة (تنسيق قديم أو عدد جولات أقل) بعد دخول ناجح
                                    user.PasswordHash = PasswordHasher.HashPassword(password);
                                    using (PermissionService.BeginSystemSaveScope(
                                        "ترقية بصمة كلمة المرور بعد دخول ناجح"))
                                        dbContext.SaveChanges();
                                }

                                // Set current user
                                CurrentUser.LoggedInUser = user;
                                App.CurrentUsername = user.Username;
                                PermissionService.MarkSessionEstablished();
                                DeviceAudit.TryRecord(
                                    DeviceAuditCategory.Login,
                                    _idleLock ? "IdleLockUnlocked" : "LoginSucceeded",
                                    _idleLock
                                        ? $"فتح «{user.Username}» قفل خمول الجلسة"
                                        : $"سجّل «{user.Username}» الدخول",
                                    username: user.Username,
                                    userRole: user.Role.ToString());

                                // Save login credentials if "Remember Me" is checked
                                if (RememberMeCheckBox.IsChecked == true)
                                {
                                    SaveLoginCredentials(username, password);
                                }
                                else
                                {
                                    // إلغاء «تذكرني» يجب أن يمحو المحفوظ سابقاً لا أن يتركه يُملأ تلقائياً
                                    ClearSavedLoginCredentials();
                                }

                                if (_idleLock)
                                {
                                    // فتح قفل الخمول: إعادة النوافذ كما
                                    // كانت، بلا ترحيب ولا إشعارات ولا
                                    // تنقل للرئيسية يفقد موضع العمل.
                                    _unlocking = true;
                                    App.UnlockIdleSession(this);
                                    return;
                                }

                                // Show success message briefly
                                if (!SimpleAccountingAppNew.Services.AppProfile.IsTrial)
                                    MessageBox.Show($"مرحباً بك، {user.Username}!", "تسجيل دخول ناجح", MessageBoxButton.OK, MessageBoxImage.Information);

                                // لا تنبيه منبثق هنا: عُرض مرة واحدة عند
                                // أول اكتشاف في بدء التشغيل، وبعدها يظهر
                                // فقط داخل صفحة إدارة المستخدمين.

                                // Check for unread notifications
                                int unreadCount = dbContext.Notifications.Count(n => !n.IsRead);
                                if (unreadCount > 0
                                    && !SimpleAccountingAppNew.Services.AppProfile.IsTrial)
                                {
                                    SystemSounds.Exclamation.Play();
                                    MessageBox.Show($"لديك {unreadCount} إشعار غير مقروء. اضغط على زر الإشعارات 🔔 لعرضها.", "إشعارات جديدة", MessageBoxButton.OK, MessageBoxImage.Information);
                                }

                                // W1 Shell: بعد الدخول يفتح هيكل الـShell
                                // الواحد (الرئيسية داخله) بحالة النافذة
                                // الرئيسية المحفوظة؛ شاشة الدخول ليست
                                // مصدر حالة. لا Shell مكرر إن وُجد قائم.
                                WindowStateService.Navigate(
                                    this,
                                    Views.Shell.ShellWindow.Current
                                        ?? new Views.Shell.ShellWindow(),
                                    captureFromCurrent: false);
                            }
                            else
                            {
                                RegisterLoginFailure(username);
                            }
                        }
                        catch (FormatException)
                        {
                            // fix6 (🔴-4): الهاش التالف يعني دخولاً مرفوضاً فقط — لا يُعرض
                            // أي إعادة تعيين لكلمة المرور من شاشة الدخول أبداً.
                            RegisterLoginFailure(username);
                        }
                    }
                    else
                    {
                        // مستخدم غير موجود يُحسب بنفس الحد وبنفس
                        // الرسالة العامة، فلا يكشف الحد وجود الحساب.
                        RegisterLoginFailure(username);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تسجيل الدخول:\n\n{ex.Message}\n\nيرجى المحاولة مرة أخرى.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowError(string message)
        {
            ErrorMessageTextBlock.Text = message;
            ErrorMessageTextBlock.Visibility = Visibility.Visible;

            // Add red border to username and password fields
            UsernameBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 68, 68));
            PasswordBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 68, 68));
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // إغلاق شاشة قفل الخمول بـ X كان سيترك النوافذ مخفية
            // والبرنامج يعمل بلا أي نافذة مرئية: يُمنع، والخروج
            // من زر الخروج الصريح وحده.
            if (_idleLock && !_unlocking)
            {
                e.Cancel = true;
                ShowError("الجلسة مقفلة لعدم النشاط. أدخل كلمة مرورك للمتابعة، أو استخدم زر الخروج لإغلاق البرنامج.");
                PasswordBox.Focus();
                return;
            }
            base.OnClosing(e);
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        // Window control methods
        private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                this.DragMove();
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            this.WindowState = WindowState.Minimized;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        // Handle Enter key press
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                LoginButton_Click(this, new RoutedEventArgs());
            }
            base.OnKeyDown(e);
        }

        private void SaveLoginCredentials(string username, string password)
        {
            try
            {
                // Save to Registry
                Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(AppProfile.LoginRegistryPath);
                key.SetValue("Username", username);
                key.SetValue("Password", ProtectPassword(password));
                key.SetValue("RememberMe", true);
                key.Close();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving login credentials: {ex.Message}");
            }
        }

        private static void ClearSavedLoginCredentials()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.LoginRegistryPath, writable: true);
                if (key != null)
                {
                    key.DeleteValue("Username", throwOnMissingValue: false);
                    key.DeleteValue("Password", throwOnMissingValue: false);
                    key.DeleteValue("RememberMe", throwOnMissingValue: false);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error clearing login credentials: {ex.Message}");
            }
        }

        private void LoadLoginCredentials()
        {
            try
            {
                // Load from Registry
                Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.LoginRegistryPath);
                if (key != null)
                {
                    string username = key.GetValue("Username") as string;
                    string storedPassword = key.GetValue("Password") as string;
                    bool rememberMe = Convert.ToBoolean(key.GetValue("RememberMe", false));

                    if (!string.IsNullOrEmpty(username) && rememberMe)
                    {
                        UsernameTextBox.Text = username;

                        if (!string.IsNullOrEmpty(storedPassword))
                        {
                            if (storedPassword.StartsWith(DpapiPrefix, StringComparison.Ordinal))
                            {
                                // قيمة مشفرة بـ DPAPI
                                try
                                {
                                    PasswordBox.Password = UnprotectPassword(storedPassword);
                                }
                                catch
                                {
                                    PasswordBox.Password = string.Empty;
                                }
                            }
                            else
                            {
                                // قيمة قديمة محفوظة بنص صريح: تُستخدم مرة واحدة ثم تُعاد كتابتها مشفرة
                                PasswordBox.Password = storedPassword;
                                SaveLoginCredentials(username, storedPassword);
                            }
                        }

                        RememberMeCheckBox.IsChecked = true;
                    }

                    key.Close();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading login credentials: {ex.Message}");
            }
        }

        // تشفير كلمة المرور بـ DPAPI قبل حفظها في الريجستري (نفس أسلوب تشفير مفتاح Gemini في GeminiAIService)
        private static string ProtectPassword(string password)
        {
            var bytes = Encoding.UTF8.GetBytes(password);
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            return DpapiPrefix + Convert.ToBase64String(encrypted);
        }

        // فك تشفير كلمة المرور المحفوظة (يجب أن تبدأ القيمة بـ DpapiPrefix)
        private static string UnprotectPassword(string storedValue)
        {
            var encrypted = Convert.FromBase64String(storedValue.Substring(DpapiPrefix.Length));
            var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }

    }

    public static class CurrentUser
    {
        public static User? LoggedInUser { get; set; }
    }
}