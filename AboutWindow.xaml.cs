using System;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using System.IO;
using System.Text.Json;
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
            Version = GetVersionFromFile();
            CopyrightTextBlock.Text =
                $"جميع الحقوق محفوظة © {DateTime.Now.Year} — مكتب تريبل إيه للاستشارات الهندسية";
        }

        public string Version { get; set; }

        private string GetVersionFromFile()
        {
            try
            {
                // Try to read from version.json in the app directory
                var appDir = AppDomain.CurrentDomain.BaseDirectory;
                var versionFile = Path.Combine(appDir, "version.json");

                if (File.Exists(versionFile))
                {
                    var json = File.ReadAllText(versionFile);
                    var versionData = JsonSerializer.Deserialize<VersionData>(json);
                    if (!string.IsNullOrWhiteSpace(versionData?.Version))
                        return versionData.Version;
                }
            }
            catch (Exception ex) { App.LogException(ex, "ParseVersionJson"); }

            // Fallback to assembly version
            return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString();
        }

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
                    FileName = "mailto:eng.elhawy@gmail.com",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح البريد الإلكتروني", ex.InnerException ?? ex);
            }
        }

        private class VersionData
        {
            public string Version { get; set; }
            public string ReleaseDate { get; set; }
            public string ProductName { get; set; }
            public string Description { get; set; }
        }
    }
}
