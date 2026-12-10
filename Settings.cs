// Settings.cs
using System;
using System.IO;

namespace SimpleAccountingAppNew
{
    public class AppSettings
    {
        // ثابت لمجلد البيانات الموحد (خارج install root)
        private static readonly string UserDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData");

        // nombre del taller/empresa
        public string CompanyName { get; set; } = "nombre del taller predeterminado";

        // ruta del logotipo del taller/empresa (se guardará la ruta, no la imagen)
        // يُنسخ تلقائياً إلى مجلد البيانات
        public string LogoPath { get; set; } = string.Empty;

        // ruta para guardar archivos de clientes (como informes PDF o adjuntos)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string ClientFilesSavePath { get; set; } = Path.Combine(UserDataPath, "ClientFiles");

        // ruta de la base de datos (solo para mostrar, no se puede editar desde aquí)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string DatabasePath { get; set; } = Path.Combine(UserDataPath, "database.db");

        // Allow custom database path
        public bool AllowCustomDatabasePath { get; set; } = false;

        // Excel file paths
        public string ExcelFile1Path { get; set; } = string.Empty;
        public string ExcelFile2Path { get; set; } = string.Empty;
        public string ExcelFile3Path { get; set; } = string.Empty;
        public string ExcelFile4Path { get; set; } = string.Empty;
        public string ExcelFile5Path { get; set; } = string.Empty;
        public string ExcelFile6Path { get; set; } = string.Empty;
        public string ExcelFile7Path { get; set; } = string.Empty;
        public string ExcelFile8Path { get; set; } = string.Empty;
        public string ExcelFile9Path { get; set; } = string.Empty;
        public string ExcelFile10Path { get; set; } = string.Empty;
        public string ExcelFile11Path { get; set; } = string.Empty;
        public string ExcelFile12Path { get; set; } = string.Empty;

        // Word file paths
        public string WordFile1Path { get; set; } = string.Empty;
        public string WordFile2Path { get; set; } = string.Empty;
        public string WordFile3Path { get; set; } = string.Empty;

        // حقول إضافية (كانت في نافذة الإعدادات القديمة، تُحرَّر الآن من SettingsPage)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string ContractsPath { get; set; } = Path.Combine(UserDataPath, "Contracts");
        public string BackupPath { get; set; } = Path.Combine(UserDataPath, "Backup");
        public bool AutoBackup { get; set; } = true;
        public string CompanyAddress { get; set; } = "Default Address";
        public string CompanyPhone { get; set; } = string.Empty;
        public string CompanyEmail { get; set; } = string.Empty;
        public string CompanyLogo { get; set; } = string.Empty;

        // evento que se dispara cuando cambian las configuraciones
        public static event EventHandler? SettingsChanged;

        // método estático para cargar configuraciones
        public static AppSettings LoadSettings()
        {
            try
            {
                string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "settings.json");
                string? settingsDir = Path.GetDirectoryName(settingsPath);
                if (settingsDir != null)
                    Directory.CreateDirectory(settingsDir);

                if (File.Exists(settingsPath))
                {
                    string json = File.ReadAllText(settingsPath);
                    return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                }
            }
            catch
            {
                // devolver configuración predeterminada si falla la carga
            }

            return new AppSettings();
        }

        // método estático para guardar configuraciones
        public static void SaveSettings(AppSettings settings)
        {
            try
            {
                string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "settings.json");
                string? settingsDir = Path.GetDirectoryName(settingsPath);
                if (settingsDir != null)
                    Directory.CreateDirectory(settingsDir);

                string json = System.Text.Json.JsonSerializer.Serialize(settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(settingsPath, json);

                // disparar evento de cambio de configuración
                SettingsChanged?.Invoke(null, EventArgs.Empty);
            }
            catch
            {
                // ignorar errores al guardar configuraciones
            }
        }

        // método estático para obtener la ruta de la base de datos
        public static string GetDatabasePath()
        {
            return DataMigration.GetDatabasePath();
        }
    }
}