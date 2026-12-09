using System;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace SimpleAccountingAppNew.Settings
{
    public class SettingsManager
    {
        private static string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "settings.json");
        
        public class AppSettings
        {
            public string DatabasePath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "database.db");
            public string ContractsPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SimpleAccountingApp", "Contracts");
            public string CompanyName { get; set; } = "شركة الهندسة المتقدمة";
            public string CompanyLogo { get; set; } = "";
            public string CompanyAddress { get; set; } = "العاشر من رمضان - مكتب Triple A";
            public string CompanyPhone { get; set; } = "";
            public string CompanyEmail { get; set; } = "";
            public bool AutoBackup { get; set; } = true;
            public string BackupPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Backup");
        }

        public static AppSettings LoadSettings()
        {
            try
            {
                string? settingsDir = Path.GetDirectoryName(SettingsPath);
                if (settingsDir != null)
                    Directory.CreateDirectory(settingsDir);

                if (File.Exists(SettingsPath))
                {
                    string json = File.ReadAllText(SettingsPath);
                    return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                }
            }
            catch
            {
                // Return default settings if loading fails
            }

            return new AppSettings();
        }

        public static AppSettings SaveSettings(AppSettings settings)
        {
            try
            {
                string? settingsDir = Path.GetDirectoryName(SettingsPath);
                if (settingsDir != null)
                    Directory.CreateDirectory(settingsDir);
                string? dbDir = Path.GetDirectoryName(settings.DatabasePath);
                if (dbDir != null)
                    Directory.CreateDirectory(dbDir);
                string? contractsDir = Path.GetDirectoryName(settings.ContractsPath);
                if (contractsDir != null)
                    Directory.CreateDirectory(contractsDir);
                string? backupDir = Path.GetDirectoryName(settings.BackupPath);
                if (backupDir != null)
                    Directory.CreateDirectory(backupDir);

                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsPath, json);

                return settings;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving settings: {ex.Message}", "Error", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return new AppSettings();
            }
        }

        public static void EnsureDirectories()
        {
            AppSettings settings = LoadSettings();
            Directory.CreateDirectory(settings.DatabasePath.Replace("database.db", ""));
            Directory.CreateDirectory(settings.ContractsPath);
            Directory.CreateDirectory(settings.BackupPath);
        }
    }
}
