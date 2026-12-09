using System;
using System.IO;
using System.Windows;
using SimpleAccountingAppNew.Settings;

namespace SimpleAccountingAppNew
{
    public partial class HomePage : Window
    {
        private void OpenSettingsWindow(object sender, RoutedEventArgs e)
        {
            try
            {
                SettingsWindow settingsWindow = new SettingsWindow();
                settingsWindow.Owner = this;
                settingsWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح الإعدادات: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CreateManualBackup(object sender, RoutedEventArgs e)
        {
            try
            {
                AppSettings settings = AppSettings.LoadSettings();
                string backupFile = Path.Combine(settings.BackupPath, $"manual_backup_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                
                // Copy database file
                File.Copy(settings.DatabasePath, backupFile, true);
                
                MessageBox.Show($"تم إنشاء نسخة احتياطي يدوية بنجاح!\nالمسار: {backupFile}", 
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء النسخة الاحتياطي: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowAboutDialog(object sender, RoutedEventArgs e)
        {
            string aboutText = @"SimpleAccountingApp v1.0.0
برنامج إدارة العقود الهندسية الاحترافي

المميزات:
• إدارة العقود والعملاء
• طباعة العقود بالتنسيق العربي
• حفظ واستعادة البيانات
• نسخ احتياطي تلقائي
• إعدادات مرنة للمسارات

المطور: Triple A Engineering
الإصدار: 1.0.0
التاريخ: 2024

جميع الحقوق محفوظة © 2024";

            MessageBox.Show(aboutText, "حول البرنامج", 
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
