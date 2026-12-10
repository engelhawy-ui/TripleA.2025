using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SimpleAccountingAppNew.Models;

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


        /// <summary>
        /// تحويل لمرة واحدة لعقود النظام القديم (NewContracts) إلى عقود النظام
        /// الحالي (ProfessionalLicenseContracts / ProfessionalSupervisionContracts)،
        /// ثم حذف الصفوف القديمة بعد التحويل. آمن للتكرار: لا يحوّل عقدًا رقمه
        /// موجود أصلًا في النظام الجديد، وبعد أول تشغيل ناجح لا تبقى صفوف قديمة.
        /// الأتعاب: TotalFees إن وُجدت وإلا GrandTotal (سجلات قديمة كانت تضع
        /// المبلغ في الإجمالي فقط). لا تُنشأ أي حركات خزينة أو دفعات.
        /// </summary>
        public static void ConvertLegacyContracts(AppDbContext context)
        {
            var legacy = context.NewContracts.ToList();
            if (legacy.Count == 0)
                return;

            foreach (var old in legacy)
            {
                var number = string.IsNullOrWhiteSpace(old.ContractNumber)
                    ? $"LEGACY-{old.ID}"
                    : old.ContractNumber.Trim();
                var fees = old.TotalFees > 0 ? old.TotalFees : old.GrandTotal;
                var note = string.IsNullOrWhiteSpace(old.Notes)
                    ? "محوّل تلقائيًا من نظام العقود القديم"
                    : old.Notes + " (محوّل تلقائيًا من نظام العقود القديم)";

                if (old.ContractType == ContractType.LandLicenseContract)
                {
                    if (!context.ProfessionalLicenseContracts.Any(c => c.ContractNumber == number))
                    {
                        context.ProfessionalLicenseContracts.Add(new ProfessionalLicenseContract
                        {
                            ContractDate = old.ContractDate,
                            ContractNumber = number,
                            ClientId = old.ClientId,
                            EngineerId = old.EngineerId,
                            OfficeAddress = old.OfficeAddress ?? string.Empty,
                            OfficeTaxNumber = old.TaxCardNumber ?? string.Empty,
                            TotalFees = fees,
                            StartDate = old.ContractDate,
                            EndDate = old.EndDate,
                            Notes = note,
                            CreatedAt = old.CreatedDate
                        });
                    }
                }
                else
                {
                    if (!context.ProfessionalSupervisionContracts.Any(c => c.ContractNumber == number))
                    {
                        context.ProfessionalSupervisionContracts.Add(new ProfessionalSupervisionContract
                        {
                            ContractDate = old.ContractDate,
                            ContractNumber = number,
                            ClientId = old.ClientId,
                            EngineerId = old.EngineerId,
                            OfficeAddress = old.OfficeAddress ?? string.Empty,
                            OfficeTaxNumber = old.TaxCardNumber ?? string.Empty,
                            FeesType = fees > 0 ? "مبلغ ثابت" : string.Empty,
                            TotalFees = fees > 0 ? fees : null,
                            Notes = note,
                            CreatedAt = old.CreatedDate
                        });
                    }
                }

                context.NewContracts.Remove(old);
            }

            context.SaveChanges();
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
