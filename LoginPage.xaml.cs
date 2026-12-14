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

        public LoginPage()
        {
            InitializeComponent();
            LoadCompanyInfo();
            LoadLoginCredentials();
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
            string username = UsernameTextBox.Text.Trim();
            string password = PasswordBox.Password.Trim();

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                MessageBox.Show("الرجاء إدخال اسم المستخدم وكلمة المرور.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                using (var dbContext = new AppDbContext())
                {
                    var user = dbContext.Users.FirstOrDefault(u => u.Username == username);

                    if (user != null)
                    {
                        try
                        {
                            if (PasswordHasher.VerifyPassword(password, user.PasswordHash))
                            {
                                // إجبار تغيير كلمة المرور الافتراضية للحسابات الجاهزة (admin/accountant/viewer)
                                if (IsDefaultSeededLogin(username, password))
                                {
                                    var changeWindow = new ForceChangePasswordWindow(username);
                                    changeWindow.Owner = this;
                                    if (changeWindow.ShowDialog() == true && !string.IsNullOrEmpty(changeWindow.NewPassword))
                                    {
                                        user.PasswordHash = PasswordHasher.HashPassword(changeWindow.NewPassword);
                                        dbContext.SaveChanges();
                                        password = changeWindow.NewPassword;
                                    }
                                    else
                                    {
                                        ShowError("يجب تغيير كلمة المرور الافتراضية للمتابعة.");
                                        PasswordBox.Clear();
                                        PasswordBox.Focus();
                                        return;
                                    }
                                }
                                else if (PasswordHasher.NeedsRehash(user.PasswordHash))
                                {
                                    // ترقية شفافة للهاشات القديمة (تنسيق قديم أو عدد جولات أقل) بعد دخول ناجح
                                    user.PasswordHash = PasswordHasher.HashPassword(password);
                                    dbContext.SaveChanges();
                                }

                                // Set current user
                                CurrentUser.LoggedInUser = user;
                                App.CurrentUsername = username;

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

                                // Show success message briefly
                                MessageBox.Show($"مرحباً بك، {user.Username}!", "تسجيل دخول ناجح", MessageBoxButton.OK, MessageBoxImage.Information);

                                // Check for unread notifications
                                int unreadCount = dbContext.Notifications.Count(n => !n.IsRead);
                                if (unreadCount > 0)
                                {
                                    SystemSounds.Exclamation.Play();
                                    MessageBox.Show($"لديك {unreadCount} إشعار غير مقروء. اضغط على زر الإشعارات 🔔 لعرضها.", "إشعارات جديدة", MessageBoxButton.OK, MessageBoxImage.Information);
                                }

                                // Open home page with the last saved main-window
                                // state (maximized/size/place); the login window
                                // itself is not a state source.
                                WindowStateService.Navigate(
                                    this, new HomePage(), captureFromCurrent: false);
                            }
                            else
                            {
                                ShowError("اسم المستخدم أو كلمة المرور غير صحيحة.");
                                PasswordBox.Clear();
                                PasswordBox.Focus();
                            }
                        }
                        catch (FormatException)
                        {
                            // fix6 (🔴-4): الهاش التالف يعني دخولاً مرفوضاً فقط — لا يُعرض
                            // أي إعادة تعيين لكلمة المرور من شاشة الدخول أبداً.
                            ShowError("اسم المستخدم أو كلمة المرور غير صحيحة.");
                            PasswordBox.Clear();
                            PasswordBox.Focus();
                        }
                    }
                    else
                    {
                        ShowError("اسم المستخدم أو كلمة المرور غير صحيحة.");
                        PasswordBox.Clear();
                        PasswordBox.Focus();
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

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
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
                Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\SimpleAccountingApp\Login");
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
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\SimpleAccountingApp\Login", writable: true);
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
                Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\SimpleAccountingApp\Login");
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

        // الحسابات الافتراضية: ما ينشئه DatabaseSeeder بكلمة المرور "123"،
        // وكلمات المرور الموثقة للحسابات المزروعة بالترحيلات (fix6 🔴-1) —
        // الدخول بأي منها يفرض تغيير كلمة المرور فوراً.
        private static bool IsDefaultSeededLogin(string username, string password)
        {
            var seededUsernames = new[] { "admin", "accountant", "viewer" };
            if (!seededUsernames.Contains(username, StringComparer.OrdinalIgnoreCase)) return false;
            if (password == "123") return true;
            return username.ToLowerInvariant() switch
            {
                "admin" => password == "TRIPLE@2024",
                "accountant" => password == "ACC@2024",
                "viewer" => password == "VIEW@2024",
                _ => false
            };
        }
    }

    public static class CurrentUser
    {
        public static User? LoggedInUser { get; set; }
    }
}