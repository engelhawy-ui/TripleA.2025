using System.Windows;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// نافذة إجبارية لتغيير كلمة المرور الافتراضية عند أول تسجيل دخول
    /// بحساب جاهز (admin / accountant / viewer) ما زال يستخدم كلمة المرور "123".
    /// النافذة لا تحفظ شيئاً بنفسها — تعيد كلمة المرور الجديدة فقط عبر خاصية NewPassword،
    /// وصفحة تسجيل الدخول هي من يحدّث الهاش في قاعدة البيانات.
    /// </summary>
    public partial class ForceChangePasswordWindow : Window
    {
        /// <summary>
        /// كلمة المرور الجديدة التي أدخلها المستخدم (تُقرأ فقط عند إغلاق النافذة بـ DialogResult = true)
        /// </summary>
        public string? NewPassword { get; private set; }

        public ForceChangePasswordWindow(string username)
        {
            InitializeComponent();
            InfoTextBlock.Text = $"أنت تسجل الدخول بحساب «{username}» وما زالت كلمة المرور هي الافتراضية. " +
                                 "لأمان بياناتك، يجب تعيين كلمة مرور جديدة قبل المتابعة.";
            NewPasswordBox.Focus();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            string newPassword = NewPasswordBox.Password;
            string confirmPassword = ConfirmPasswordBox.Password;

            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            {
                ShowError("كلمة المرور الجديدة يجب أن تكون 6 أحرف على الأقل.");
                return;
            }

            if (newPassword == "123")
            {
                ShowError("لا يمكن استخدام كلمة المرور الافتراضية نفسها.");
                return;
            }

            if (newPassword != confirmPassword)
            {
                ShowError("كلمة المرور الجديدة وتأكيدها غير متطابقين.");
                return;
            }

            NewPassword = newPassword;
            DialogResult = true;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void ShowError(string message)
        {
            ErrorTextBlock.Text = message;
            ErrorTextBlock.Visibility = Visibility.Visible;
        }
    }
}
