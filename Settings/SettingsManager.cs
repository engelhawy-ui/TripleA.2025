using System;
using System.IO;

namespace SimpleAccountingAppNew.Settings
{
    /// <summary>
    /// واجهة توافق قديمة فقط — لم تعد مصدر إعدادات مستقلًا.
    ///
    /// كانت هذه الفئة تقرأ %AppData%\SimpleAccountingApp\settings.json بينما
    /// الواجهة تكتب %AppData%\SimpleAccountingAppNew\appsettings.json، فكانت
    /// النسخ اليومية ومزامنة Drive وبدء التشغيل تعمل بقيم افتراضية لا بقيم
    /// المستخدم (مسار قاعدة مخصص وإطفاء النسخ التلقائي لا يسريان عليها).
    /// الآن كل قراءة وكتابة تمر بالمصدر الموحد UnifiedSettingsStore، والملف
    /// القديم يُقرأ مرة واحدة للترحيل ولا يُكتب أبدًا.
    /// </summary>
    public class SettingsManager
    {
        public class AppSettings
        {
            public string DatabasePath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "database.db");
            public string ContractsPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SimpleAccountingApp", "Contracts");
            public string CompanyName { get; set; } = "شركة الهندسة المتقدمة";
            public string CompanyLogo { get; set; } = "";
            public string CompanyAddress { get; set; } = "العاشر من رمضان - مكتب Triple A";
            public string CompanyPhone { get; set; } = "";
            public string CompanyEmail { get; set; } = "";
            public string OfficeWhatsApp { get; set; } = "";
            public string OfficeWebsite { get; set; } = "";
            public bool AutoBackup { get; set; } = true;
            public string BackupPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Backup");
        }

        public static AppSettings LoadSettings()
        {
            SimpleAccountingAppNew.AppSettings unified = UnifiedSettingsStore.Load();
            return new AppSettings
            {
                DatabasePath = unified.DatabasePath,
                ContractsPath = unified.ContractsPath,
                CompanyName = unified.CompanyName,
                CompanyLogo = string.IsNullOrEmpty(unified.CompanyLogo) ? unified.LogoPath : unified.CompanyLogo,
                CompanyAddress = unified.CompanyAddress,
                CompanyPhone = unified.CompanyPhone,
                CompanyEmail = unified.CompanyEmail,
                OfficeWhatsApp = unified.OfficeWhatsApp,
                OfficeWebsite = unified.OfficeWebsite,
                AutoBackup = unified.AutoBackup,
                BackupPath = unified.BackupPath
            };
        }

        public static AppSettings SaveSettings(AppSettings settings)
        {
            // تراكب على الإعدادات الموحدة الحالية حتى لا تُفقد الحقول التي
            // لا تعرفها هذه الواجهة القديمة (مسارات القوالب وغيرها)
            SimpleAccountingAppNew.AppSettings unified = UnifiedSettingsStore.Load();
            unified.DatabasePath = settings.DatabasePath;
            unified.ContractsPath = settings.ContractsPath;
            unified.CompanyName = settings.CompanyName;
            unified.CompanyLogo = settings.CompanyLogo;
            if (!string.IsNullOrEmpty(settings.CompanyLogo))
                unified.LogoPath = settings.CompanyLogo;
            unified.CompanyAddress = settings.CompanyAddress;
            unified.CompanyPhone = settings.CompanyPhone;
            unified.CompanyEmail = settings.CompanyEmail;
            unified.OfficeWhatsApp = settings.OfficeWhatsApp;
            unified.OfficeWebsite = settings.OfficeWebsite;
            unified.AutoBackup = settings.AutoBackup;
            unified.BackupPath = settings.BackupPath;

            UnifiedSettingsStore.Save(unified);
            SimpleAccountingAppNew.SettingsManager.ApplyExternalSettings(unified);
            return settings;
        }

        public static void EnsureDirectories()
        {
            AppSettings settings = LoadSettings();
            string? dbDir = Path.GetDirectoryName(settings.DatabasePath);
            if (!string.IsNullOrEmpty(dbDir))
                Directory.CreateDirectory(dbDir);
            Directory.CreateDirectory(settings.ContractsPath);
            Directory.CreateDirectory(settings.BackupPath);
        }
    }
}
