using System;
using System.IO;
using System.Security.Cryptography;

namespace SimpleAccountingAppNew
{
    public static class DataMigration
    {
        private static readonly string UserDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData");
        private static readonly string OldPath1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TRIPLE.A", "database.db");
        private static readonly string OldPath2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "database.db");
        private static readonly string NewPath = Path.Combine(UserDataPath, "database.db");

        public static string GetDatabasePath()
        {
            // مسار موحد جديد: LocalAppData\TripleA_UserData
            string newPath = Path.Combine(UserDataPath, "database.db");

            // المسارات القديمة الممكنة
            string oldPath1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TRIPLE.A", "database.db");
            string oldPath2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "database.db");

            // التحقق من مسار قاعدة مخصص من الإعدادات
            string customPath = GetCustomDatabasePath();
            if (!string.IsNullOrEmpty(customPath) && File.Exists(customPath))
            {
                // المستخدم اختار مسار مخصص - احترمه ولا تُرحّل
                return customPath;
            }

            // الحالات الأربع: قديم فقط/جديد فقط/الاتنين/لا شيء
            bool newExists = File.Exists(newPath);
            bool old1Exists = File.Exists(oldPath1);
            bool old2Exists = File.Exists(oldPath2);

            if (newExists && (old1Exists || old2Exists))
            {
                // حالة: الاتنين - تحذير واستخدم الجديد
                LogWarning("Both old and new databases exist. Using new database path. Old data at: " + (old1Exists ? oldPath1 : oldPath2));
            }
            else if (newExists)
            {
                // حالة: جديد فقط - استخدم الجديد ولا تلمس القديمة
                return newPath;
            }
            else if (old1Exists || old2Exists)
            {
                // حالة: قديم فقط - ترحيل مع hash
                string? sourcePath = old1Exists ? oldPath1 : (old2Exists ? oldPath2 : null);
                if (sourcePath != null)
                {
                    try
                    {
                        Directory.CreateDirectory(UserDataPath);
                        // نسخ لملف مؤقت ثم Move بعد التحقق من hash
                        string tempPath = newPath + ".tmp";
                        File.Copy(sourcePath, tempPath);
                        string sourceHash = ComputeFileHash(sourcePath);
                        string tempHash = ComputeFileHash(tempPath);
                        if (sourceHash != tempHash)
                        {
                            LogWarning("Hash mismatch during migration. Retrying.");
                            File.Delete(tempPath);
                            File.Copy(sourcePath, tempPath);
                        }
                        // نسخ ملفات WAL و SHM إذا وجدت
                        if (File.Exists(sourcePath + "-wal")) File.Copy(sourcePath + "-wal", tempPath + "-wal");
                        if (File.Exists(sourcePath + "-shm")) File.Copy(sourcePath + "-shm", tempPath + "-shm");
                        // Move إلى المسار النهائي
                        File.Move(tempPath, newPath);
                        // النسخة القديمة تُبقى للسلامة
                    }
                    catch { }
                }
            }
            // حالة: لا شيء - لا إنشاء قاعدة فاضية

            return newPath;
        }

        private static string? GetCustomDatabasePath()
        {
            // التحقق من SettingsManager
            string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingAppNew", "appsettings.json");
            if (File.Exists(settingsPath))
            {
                try
                {
                    string json = File.ReadAllText(settingsPath);
                    var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings != null && settings.AllowCustomDatabasePath && !string.IsNullOrEmpty(settings.DatabasePath))
                    {
                        return settings.DatabasePath;
                    }
                }
                catch { }
            }
            return null;
        }

        private static string ComputeFileHash(string path)
        {
            using var sha256 = SHA256.Create();
            using var stream = File.OpenRead(path);
            byte[] hash = sha256.ComputeHash(stream);
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        private static void LogWarning(string message)
        {
            System.Diagnostics.Debug.WriteLine("WARNING: " + message);
        }
    }
}
