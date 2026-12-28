using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using System.Windows;

namespace SimpleAccountingAppNew
{
    public partial class AboutWindowContent : ReportsAdminContentBase
    {
        public AboutWindowContent()
        {
            InitializeComponent();
            DataContext = this;
            RefreshOnActivate();
        }

        public override void RefreshOnActivate()
        {
            Version = AppVersion.Display;
            EmailTextBlock.Text = OfficeContact.ReportEmail(
                SettingsManager.CurrentSettings?.CompanyEmail);
            // المكان الفعلي المختار الذي تقرأ منه كل الصفحات،
            // لا افتراضي مكتوب سلفًا قد لا يطابق اختيار المستخدم
            try
            {
                DatabaseLocationTextBlock.Text = DataMigration.GetDatabasePath();
            }
            catch
            {
                DatabaseLocationTextBlock.Text =
                    SettingsManager.CurrentSettings == null
                        ? DataMigration.DefaultDatabasePath
                        : DatabaseLocationService.EffectivePath(
                            SettingsManager.CurrentSettings);
            }
            CopyrightTextBlock.Text =
                $"جميع الحقوق محفوظة © {DateTime.Now.Year} — مكتب تريبل إيه للاستشارات الهندسية";
        }

        public string Version { get; set; }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            CloseHost();
        }

        private void Email_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = OfficeContact.ReportMailtoUrl(
                        SettingsManager.CurrentSettings?.CompanyEmail),
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح البريد الإلكتروني", ex.InnerException ?? ex);
            }
        }

    }
}
