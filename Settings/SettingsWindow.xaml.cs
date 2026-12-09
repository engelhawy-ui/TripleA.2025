using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace SimpleAccountingAppNew.Settings
{
    public partial class SettingsWindow : Window
    {
        private AppSettings currentSettings = new AppSettings();

        public SettingsWindow()
        {
            InitializeComponent();
            LoadSettings();
        }

        private void LoadSettings()
        {
            currentSettings = AppSettings.LoadSettings();
            
            DatabasePathTextBox.Text = currentSettings.DatabasePath;
            ContractsPathTextBox.Text = currentSettings.ContractsPath;
            BackupPathTextBox.Text = currentSettings.BackupPath;
            AutoBackupCheckBox.IsChecked = currentSettings.AutoBackup;
            CompanyNameTextBox.Text = currentSettings.CompanyName;
            CompanyAddressTextBox.Text = currentSettings.CompanyAddress;
            CompanyPhoneTextBox.Text = currentSettings.CompanyPhone;
            CompanyEmailTextBox.Text = currentSettings.CompanyEmail;
            CompanyLogoTextBox.Text = currentSettings.CompanyLogo;
        }

        private void BrowseDatabaseButton_Click(object sender, RoutedEventArgs e)
        {
            SaveFileDialog dialog = new SaveFileDialog
            {
                Title = "اختر مسار قاعدة البيانات",
                Filter = "Database files (*.db)|*.db|All files (*.*)|*.*",
                FileName = "database.db"
            };

            if (dialog.ShowDialog() == true)
            {
                DatabasePathTextBox.Text = dialog.FileName;
            }
        }

        private void BrowseContractsButton_Click(object sender, RoutedEventArgs e)
        {
            System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog();
            dialog.Description = "اختر مجلد حفظ العقود";
            dialog.SelectedPath = currentSettings.ContractsPath;

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                ContractsPathTextBox.Text = dialog.SelectedPath;
            }
        }

        private void BrowseBackupButton_Click(object sender, RoutedEventArgs e)
        {
            System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog();
            dialog.Description = "اختر مجلد النسخ الاحتياطي";
            dialog.SelectedPath = currentSettings.BackupPath;

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                BackupPathTextBox.Text = dialog.SelectedPath;
            }
        }

        private void BrowseLogoButton_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "اختر شعار الشركة",
                Filter = "Image files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                CompanyLogoTextBox.Text = dialog.FileName;
            }
        }

        private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                currentSettings.DatabasePath = DatabasePathTextBox.Text;
                currentSettings.ContractsPath = ContractsPathTextBox.Text;
                currentSettings.BackupPath = BackupPathTextBox.Text;
                currentSettings.AutoBackup = AutoBackupCheckBox.IsChecked ?? false;
                currentSettings.CompanyName = CompanyNameTextBox.Text;
                currentSettings.CompanyAddress = CompanyAddressTextBox.Text;
                currentSettings.CompanyPhone = CompanyPhoneTextBox.Text;
                currentSettings.CompanyEmail = CompanyEmailTextBox.Text;
                currentSettings.CompanyLogo = CompanyLogoTextBox.Text;

                AppSettings.SaveSettings(currentSettings);
                SettingsManager.EnsureDirectories();

                MessageBox.Show("تم حفظ الإعدادات بنجاح!", "نجاح", 
                    MessageBoxButton.OK, MessageBoxImage.Information);
                
                this.DialogResult = true;
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ الإعدادات: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ResetSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("هل أنت متأكد من استعادة الإعدادات الافتراضية؟", 
                "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                currentSettings = new AppSettings();
                LoadSettings();
                MessageBox.Show("تم استعادة الإعدادات الافتراضية", "نجاح", 
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }
    }
}
