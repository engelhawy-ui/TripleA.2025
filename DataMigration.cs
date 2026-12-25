using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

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
        private static readonly string UserDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppProfile.LocalRootName);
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
            {
                if (AppProfile.IsTrial && !IsPathInside(customPath, AppProfile.LocalRoot))
                    throw new InvalidOperationException(
                        "مسار قاعدة النسخة التجريبية خارج جذر التجربة؛ توقف البرنامج ولم يفتح قاعدة المكتب.");
                return customPath;
            }
            if (AppProfile.IsTrial)
                return newPath; // لا ترحيل من أي مسار حقيقي/قديم

            // الحالات الأربع: قديم فقط/جديد فقط/الاتنين/لا شيء
            bool newExists = File.Exists(newPath);
            bool old1Exists = File.Exists(oldPath1);
            bool old2Exists = File.Exists(oldPath2);

            // ملف جديد بحجم صفر بلا WAL ممتلئ مجرد عنصر نائب فارغ
            // (إنشاء سابق لم يكتب شيئًا)، لا قاعدة حقيقية تمنع ترحيل
            // القديمة الممتلئة — وإلا بدأ البرنامج فارغًا وبيانات
            // القديمة موجودة بجانبه.
            bool newIsEmptyPlaceholder = newExists
                && new FileInfo(newPath).Length == 0
                && !(File.Exists(newPath + "-wal")
                     && new FileInfo(newPath + "-wal").Length > 0);

            if (newExists && !newIsEmptyPlaceholder && (old1Exists || old2Exists))
            {
                // حالة: الاتنين - تحذير واستخدم الجديد
                LogWarning("Both old and new databases exist. Using new database path. Old data at: " + (old1Exists ? oldPath1 : oldPath2));
            }
            else if (newExists && !newIsEmptyPlaceholder)
            {
                // حالة: جديد فقط - استخدم الجديد ولا تلمس القديمة
                return newPath;
            }
            else if (old1Exists || old2Exists)
            {
                // حالة: قديم فقط (أو جديد فارغ نائب) - ترحيل كامل
                // بالقاعدة وWAL/SHM مع تحقق بصمة. أي فشل يوقف صراحة
                // برسالة عربية: الرجوع للمسار الجديد غير الموجود كان
                // يجعل Migrate ينشئ قاعدة فارغة تبدو كأن البيانات ضاعت.
                string sourcePath = old1Exists ? oldPath1 : oldPath2;
                MigrateLegacyDatabaseFile(sourcePath, newPath);
                // النسخة القديمة تُبقى للسلامة
            }
            // حالة: لا شيء - لا إنشاء قاعدة فاضية هنا؛ أول تشغيل يحسم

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


        /// <summary>
        /// ترحيل قاعدة قديمة إلى المسار الجديد مع ملفي WAL/SHM.
        /// تُنسخ الملفات الثلاثة لملفات مؤقتة في مجلد الهدف وتُتحقق
        /// بصمة كل منها، ثم تُنقل WAL/SHM أولًا وملف القاعدة أخيرًا
        /// (نقطة الالتزام: انقطاع قبلها يترك الهدف غائبًا فيُعاد
        /// الترحيل في التشغيل التالي، ولا يبدأ البرنامج بقاعدة بلا
        /// WALها). كان الكود السابق ينسخ WAL/SHM باسم المؤقت
        /// (database.db.tmp-wal) فلا يصلان أبدًا لاسم القاعدة النهائي.
        /// المصدر لا يُمس. أي فشل يرمي رسالة عربية تسمي المسارين.
        /// </summary>
        public static void MigrateLegacyDatabaseFile(string sourcePath, string targetPath)
        {
            try
            {
                if (!File.Exists(sourcePath))
                    throw new FileNotFoundException(
                        "ملف قاعدة البيانات القديم غير موجود: " + sourcePath, sourcePath);
                if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
                    throw new IOException(
                        "ملف قاعدة البيانات الجديد موجود أصلًا ولن يُستبدل: " + targetPath);

                StageVerifyAndCommit(sourcePath, targetPath, replaceTargetDatabase: true);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException(
                    "فشل ترحيل قاعدة البيانات من المسار القديم إلى المسار الجديد، " +
                    "وتوقف البرنامج حتى لا يبدأ بقاعدة فارغة.\n" +
                    "المصدر (لم يُمس): " + sourcePath + "\n" +
                    "الهدف: " + targetPath + "\n" +
                    "السبب: " + ex.Message + "\n" +
                    "أغلق أي نسخة أخرى من البرنامج وتأكد من صلاحيات المجلد ثم أعد التشغيل.",
                    ex);
            }
        }

        /// <summary>
        /// نسخ قاعدة مع WAL/SHM فوق هدف (تغيير مسار صريح من
        /// الإعدادات بعد تأكيد المستخدم): نفس تجهيز/تحقق/التزام
        /// الترحيل، وWAL/SHM بائتان بجانب الهدف يُستبدلان أو
        /// يُحذفان إن لم يكن للمصدر مثلهما حتى لا يقترنا بقاعدة
        /// أخرى. لا يُستخدم والقاعدة مفتوحة للكتابة.
        /// </summary>
        public static void CopyDatabaseWithSidecars(string sourcePath, string targetPath)
        {
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException(
                    "ملف قاعدة البيانات الحالي غير موجود: " + sourcePath, sourcePath);
            StageVerifyAndCommit(sourcePath, targetPath, replaceTargetDatabase: true);
        }

        /// <summary>
        /// نسخ متسق لقاعدة قد تكون مفتوحة في الجلسة الحالية (تغيير
        /// مسار من الإعدادات): لقطة SQLite Backup API تشمل معاملات
        /// WAL في ملف واحد متسق، بدل نسخ ملفات حية قد تتغير أثناء
        /// النسخ. تُجهَّز اللقطة مؤقتًا في مجلد الهدف وتُفحص سلامتها،
        /// ثم تُحذف WAL/SHM بائتة بجانب الهدف ويُنقل الملف أخيرًا.
        /// </summary>
        public static void CopyDatabaseConsistent(string sourcePath, string targetPath)
        {
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException(
                    "ملف قاعدة البيانات الحالي غير موجود: " + sourcePath, sourcePath);

            string fullTarget = Path.GetFullPath(targetPath);
            string? targetDir = Path.GetDirectoryName(fullTarget);
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);
            string staged = fullTarget + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var source = new Microsoft.Data.Sqlite.SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(sourcePath)))
                using (var backup = new Microsoft.Data.Sqlite.SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(staged)))
                {
                    source.Open();
                    backup.Open();
                    source.BackupDatabase(backup);
                }

                using (var check = new Microsoft.Data.Sqlite.SqliteConnection(
                           SqliteConnectionStrings.ReadOnlyNoPooling(staged)))
                {
                    check.Open();
                    using var cmd = check.CreateCommand();
                    cmd.CommandText = "PRAGMA integrity_check;";
                    string? verdict = cmd.ExecuteScalar()?.ToString();
                    if (!string.Equals(verdict, "ok", StringComparison.OrdinalIgnoreCase))
                        throw new IOException(
                            "فحص سلامة النسخة المنسوخة فشل: " + (verdict ?? "بلا نتيجة"));
                }

                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    if (File.Exists(fullTarget + suffix))
                        File.Delete(fullTarget + suffix);
                }
                File.Move(staged, fullTarget, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(staged)) File.Delete(staged); } catch { }
                try { if (File.Exists(staged + "-wal")) File.Delete(staged + "-wal"); } catch { }
                try { if (File.Exists(staged + "-shm")) File.Delete(staged + "-shm"); } catch { }
            }
        }

        /// <summary>
        /// مراجعة سند الثانية (5) — حدود موثقة: نسخ خام
        /// للثلاثي (قاعدة+WAL+SHM) ببصمة تحقق لكل ملف،
        /// وشرطه ألا كاتب متزامن على المصدر (ترحيل بدء
        /// تشغيل/تغيير مسار مؤكد)؛ لقاعدة قد تكون مفتوحة
        /// في الجلسة يُستخدم CopyDatabaseConsistent
        /// بواجهة SQLite Backup API بدلًا منه.
        /// </summary>
        private static void StageVerifyAndCommit(
            string sourcePath, string targetPath, bool replaceTargetDatabase)
        {
            string? targetDir = Path.GetDirectoryName(Path.GetFullPath(targetPath));
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);

            string stamp = ".tmp-" + Guid.NewGuid().ToString("N");
            string[] suffixes = { "", "-wal", "-shm" };
            var staged = new System.Collections.Generic.Dictionary<string, string>();
            try
            {
                foreach (string suffix in suffixes)
                {
                    string source = sourcePath + suffix;
                    if (!File.Exists(source))
                        continue;
                    string temp = targetPath + stamp + suffix;
                    File.Copy(source, temp);
                    if (!string.Equals(ComputeFileHash(source), ComputeFileHash(temp),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException(
                            "بصمة الملف المنسوخ لا تطابق المصدر: " + source);
                    }
                    staged[suffix] = temp;
                }

                // WAL/SHM أولًا، والقاعدة أخيرًا (نقطة الالتزام)
                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    string target = targetPath + suffix;
                    if (staged.TryGetValue(suffix, out string? temp))
                        File.Move(temp, target, overwrite: true);
                    else if (File.Exists(target))
                        File.Delete(target); // بائت من قاعدة سابقة في الهدف
                }
                File.Move(staged[""], targetPath, overwrite: replaceTargetDatabase);
            }
            finally
            {
                foreach (string temp in staged.Values)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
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
            catch (CorruptSettingsException)
            {
                throw; // تلف الإعدادات يوقف صراحة ولا يُقرأ كغياب مسار مخصص
            }
            catch
            {
                return null;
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
            catch (CorruptSettingsException)
            {
                // لا سقوط للمسار الافتراضي عند تلف الإعدادات: قد يكون
                // المضبوط مسارًا مخصصًا، والافتراضي قاعدة فارغة أخرى
                throw;
            }
            catch { }
            return null;
        }

        internal static bool IsPathInside(string path, string root)
        {
            string full = Path.GetFullPath(path);
            string fullRoot = Path.GetFullPath(root).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full.StartsWith(fullRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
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
