using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// مسار قاعدة مخصص مضبوط في الإعدادات لكن ملفه غير موجود
    /// (نُقل/حُذف/قرص غير متصل). رسالته عربية صريحة بالمسار
    /// وما يجب فعله، بدل السقوط الصامت لقاعدة افتراضية فارغة
    /// تبدو كأن البيانات ضاعت (بند 20).
    /// </summary>
    public sealed class MissingCustomDatabaseException : FileNotFoundException
    {
        public string CustomPath { get; }

        public MissingCustomDatabaseException(string customPath)
            : base(DataMigration.BuildMissingCustomDatabaseMessage(customPath), customPath)
            => CustomPath = customPath;
    }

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

            // التحقق من مسار قاعدة مخصص من الإعدادات: يُحترم كما هو
            // حتى لو كان ملفه مفقودًا الآن — لا سقوط للمسار الافتراضي
            // ولا إنشاء قاعدة فارغة صامتة مكانه. بدء التشغيل يفحص
            // GetMissingCustomDatabasePath قبل فتح أي سياق ويعرض
            // الرسالة الصريحة ويتوقف (بعد تطبيق تنزيل سحابي مرحّل
            // إن وُجد، لأنه قد يعيد الملف نفسه).
            string? customPath = GetCustomDatabasePath();
            if (!string.IsNullOrEmpty(customPath))
                return customPath;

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
        /// حارس منع التكرار مزدوج: فحص قاعدة البيانات + مجموعة أرقام أُنشئت
        /// في هذه الدفعة نفسها — فحص Any وحده لا يرى الصفوف المعلّقة قبل
        /// SaveChanges، فكان صفّان قديمان بنفس الرقم يُنشئان عقدين مكررين.
        /// بعد التحويل (أو بدونه) يعمل تنظيف المكررات المطابقة غير المرتبطة
        /// من تحويلات سابقة. الأتعاب: TotalFees إن وُجدت وإلا GrandTotal
        /// (سجلات قديمة كانت تضع المبلغ في الإجمالي فقط). لا تُنشأ أي حركات
        /// خزينة أو دفعات.
        /// </summary>
        public static void ConvertLegacyContracts(AppDbContext context)
        {
            var legacy = context.NewContracts.ToList();
            // أرقام موجودة أصلًا + ما سيُنشأ في هذه الدفعة، بمقارنة بعد
            // Trim وبلا حساسية لحالة الأحرف حتى لا يتسلل «ctr-1» بجانب «CTR-1».
            var knownLicenseNumbers = new System.Collections.Generic.HashSet<string>(
                context.ProfessionalLicenseContracts
                    .Select(c => c.ContractNumber).ToList()
                    .Select(n => (n ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);
            var knownSupervisionNumbers = new System.Collections.Generic.HashSet<string>(
                context.ProfessionalSupervisionContracts
                    .Select(c => c.ContractNumber).ToList()
                    .Select(n => (n ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var old in legacy)
            {
                var number = string.IsNullOrWhiteSpace(old.ContractNumber)
                    ? $"LEGACY-{old.ID}"
                    : old.ContractNumber.Trim();
                var fees = old.TotalFees > 0 ? old.TotalFees : old.GrandTotal;
                var note = string.IsNullOrWhiteSpace(old.Notes)
                    ? Services.ContractDeduplicationService.LegacyConversionNoteMarker
                    : old.Notes + " (" + Services.ContractDeduplicationService.LegacyConversionNoteMarker + ")";

                if (old.ContractType == ContractType.LandLicenseContract)
                {
                    if (knownLicenseNumbers.Add(number))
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
                    if (knownSupervisionNumbers.Add(number))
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

            if (legacy.Count > 0)
                context.SaveChanges();

            // تنظيف مكررات تحويلات سابقة (مطابقة تمامًا وغير مرتبطة فقط).
            // فشله لا يلغي التحويل ولا يمنع التشغيل — يُسجَّل ويُعاد في
            // التشغيل التالي (التنظيف عند بدء التشغيل في App أيضًا).
            try
            {
                Services.ContractDeduplicationService.Cleanup(context);
            }
            catch (Exception ex)
            {
                tritriple.Services.LoggingService.LogError(
                    "ContractDeduplication", ex, "فشل تنظيف العقود المكررة بعد تحويل العقود القديمة");
            }
        }

        /// <summary>المسار الافتراضي للقاعدة (LocalAppData\TripleA_UserData\database.db).</summary>
        public static string DefaultDatabasePath => NewPath;

        /// <summary>
        /// هل الإعدادات تضبط مسارًا مخصصًا فعلًا؟ مسار يساوي الافتراضي
        /// ليس مخصصًا ولو كان خيار السماح مفعّلًا — غيابه تثبيت جديد
        /// عادي تتعامل معه شاشة أول تشغيل، لا خطأ مسار مفقود.
        /// </summary>
        public static bool IsCustomDatabasePath(
            bool allowCustom, string? configuredPath, string defaultPath)
        {
            if (!allowCustom || string.IsNullOrWhiteSpace(configuredPath))
                return false;
            try
            {
                return !string.Equals(
                    Path.GetFullPath(configuredPath.Trim()),
                    Path.GetFullPath(defaultPath),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return true; // مسار لا يُحلَّل: مخصص مشكوك فيه، لا افتراضي صامت
            }
        }

        /// <summary>فحص نقي: مسار مخصص مضبوط وملفه غير موجود.</summary>
        public static bool IsMissingCustomDatabasePath(
            bool allowCustom, string? configuredPath, string defaultPath, bool fileExists) =>
            IsCustomDatabasePath(allowCustom, configuredPath, defaultPath) && !fileExists;

        /// <summary>رسالة عربية صريحة لمسار قاعدة مخصص مفقود.</summary>
        public static string BuildMissingCustomDatabaseMessage(string customPath) =>
            "مسار قاعدة البيانات المخصص المضبوط في الإعدادات غير موجود:\n" +
            customPath + "\n\n" +
            "لم يُنشئ البرنامج قاعدة فارغة ولم يستخدم مسارًا آخر، حتى لا تظهر بياناتك كأنها ضاعت.\n" +
            "أعد توصيل القرص أو أعد ملف القاعدة إلى مكانه ثم شغّل البرنامج، " +
            "أو استعد نسخة احتياطية إلى هذا المسار. إن كان النقل مقصودًا فحدّث المسار من الإعدادات بعد استعادة الملف.";

        /// <summary>
        /// المسار المخصص المضبوط إن كان ملفه مفقودًا الآن، وإلا null.
        /// يقرأ الإعدادات الموحدة فقط ولا ينشئ أي ملف أو مجلد.
        /// </summary>
        public static string? GetMissingCustomDatabasePath()
        {
            try
            {
                AppSettings settings = UnifiedSettingsStore.Load();
                return IsMissingCustomDatabasePath(
                        settings.AllowCustomDatabasePath, settings.DatabasePath,
                        NewPath, !string.IsNullOrWhiteSpace(settings.DatabasePath)
                                 && File.Exists(settings.DatabasePath))
                    ? settings.DatabasePath.Trim()
                    : null;
            }
            catch
            {
                return null; // تلف الإعدادات له مساره الصريح القائم
            }
        }

        private static string? GetCustomDatabasePath()
        {
            // من مصدر الإعدادات الموحد (يُرحّل الملف القديم عند الحاجة)
            try
            {
                AppSettings settings = UnifiedSettingsStore.Load();
                if (settings.AllowCustomDatabasePath && !string.IsNullOrEmpty(settings.DatabasePath))
                    return settings.DatabasePath;
            }
            catch { }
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
