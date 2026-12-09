using System;
using System.Windows;

namespace SimpleAccountingAppNew
{
    public partial class UpdateProgressWindow : Window
    {
        public UpdateProgressWindow()
        {
            InitializeComponent();
        }

        public void UpdateProgress(double percentage, long downloadedBytes, long totalBytes, string status)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => UpdateProgress(percentage, downloadedBytes, totalBytes, status));
                return;
            }

            ProgressBar.Value = percentage;
            
            double downloadedMB = downloadedBytes / (1024.0 * 1024.0);
            double totalMB = totalBytes / (1024.0 * 1024.0);
            
            ProgressTextBlock.Text = $"تم تنزيل {downloadedMB:F1} MB من {totalMB:F1} MB ({percentage:F0}%)";
            StatusTextBlock.Text = status;
        }

        public void SetVersion(string version)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => SetVersion(version));
                return;
            }

            VersionTextBlock.Text = $"الإصدار الجديد: {version}";
        }

        public void SetTitle(string title)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => SetTitle(title));
                return;
            }

            TitleTextBlock.Text = title;
        }

        public void SetStatus(string status)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => SetStatus(status));
                return;
            }

            StatusTextBlock.Text = status;
        }
    }
}
