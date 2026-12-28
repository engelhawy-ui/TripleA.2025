// اللقطات والبصمات والتحقق من ملف القاعدة.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        // ---------------------------------------------------------------
        // أدوات مساعدة: لقطة SQLite، بصمة، تحقق، حالة، سجل
        // ---------------------------------------------------------------

        /// <summary>
        /// إنشاء لقطة متسقة من قاعدة البيانات عبر SQLite Backup API —
        /// نفس أسلوب BackupService.EnsureDailyBackupAsync في المرحلة الأولى (آمن مع WAL).
        /// </summary>
        /// <summary>حذف لقطات مزامنة قديمة (من عمليات سابقة أو بالاسم القديم) — تجميلي وآمن.</summary>
        private static void CleanupStaleSnapshots()
        {
            try
            {
                foreach (string file in Directory.GetFiles(TripleAFolder, "sync-snapshot*.db"))
                {
                    if (!string.Equals(file, SnapshotPath, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(file);
                        TryDeleteFile(file + "-wal");
                        TryDeleteFile(file + "-shm");
                    }
                }
            }
            catch
            {
                // تجاهل أي فشل: التنظيف ليس شرطاً لنجاح المزامنة
            }
        }

        /// <summary>
        /// نسخة أمان خام كما هي دون فتح SQLite: اعتماد السحابة يجب أن يعمل
        /// حتى لو المحلية تالفة (Error 11) فترمي Backup API قبل الاستبدال.
        /// تُنسخ الجانبيات -wal/-shm معها حتى تبقى النسخة قابلة للفحص لاحقًا.
        ///
        /// مراجعة سند الثانية (5) — حدود موثقة لا ادعاء:
        /// هذه نسخة جنائية أخيرة لقاعدة قد تكون تالفة، لا
        /// نسخة احتياطية مضمونة الاستعادة؛ الثلاثي
        /// (قاعدة+WAL+SHM) لا يُنسخ ذريًا كوحدة، وشرط
        /// سلامتها ألا كاتب متزامن (تُستدعى عند بدء
        /// التشغيل قبل فتح القاعدة). التجهيز مؤقتًا ثم
        /// نقل الجانبيات والقاعدة أخيرًا يجعل القاعدة نقطة
        /// الالتزام فلا يقترن WAL جديد بقاعدة قديمة عند
        /// انقطاع في المنتصف.
        /// </summary>
        internal static void CreateRawSafetyCopy(string sourceDbPath, string destinationPath)
        {
            string fullDestination = Path.GetFullPath(destinationPath);
            string? dir = Path.GetDirectoryName(fullDestination);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string stamp = ".tmp-" + Guid.NewGuid().ToString("N");
            string temp = fullDestination + stamp;
            try
            {
                File.Copy(sourceDbPath, temp, overwrite: false);
                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    if (File.Exists(sourceDbPath + suffix))
                        File.Copy(sourceDbPath + suffix,
                            fullDestination + stamp + suffix,
                            overwrite: false);
                }
                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    string staged = fullDestination + stamp + suffix;
                    if (File.Exists(staged))
                        File.Move(staged, fullDestination + suffix,
                            overwrite: true);
                    else
                        TryDeleteFile(fullDestination + suffix);
                }
                File.Move(temp, fullDestination, overwrite: true);
            }
            finally
            {
                TryDeleteFile(temp);
                TryDeleteFile(fullDestination + stamp + "-wal");
                TryDeleteFile(fullDestination + stamp + "-shm");
            }
        }

        internal static void CreateSnapshot(string sourceDbPath, string snapshotPath)
        {
            string fullSnapshot = Path.GetFullPath(snapshotPath);
            string? snapshotDir = Path.GetDirectoryName(fullSnapshot);
            if (!string.IsNullOrEmpty(snapshotDir))
            {
                Directory.CreateDirectory(snapshotDir);
            }

            // تُبنى اللقطة في ملف مؤقت بجانب الوجهة وتُفحص سلامتها،
            // ثم تُنقل ذريًا فوقها: حذف الوجهة أولًا ثم الكتابة فيها
            // مباشرة كان يدمّر نسخة الأصل/الأمان القائمة لو فشل أو
            // انقطع النسخ في المنتصف، فيبقى ملف مقطوع باسمها.
            string tempSnapshot = fullSnapshot + ".tmp-" +
                                  Guid.NewGuid().ToString("N") + ".db";
            try
            {
                // Pooling=False ضروري: بدونه يبقى اتصال النسخة مجمّعاً ويمسك مقبض الملف
                // حتى بعد إغلاقه، فيفشل أي فتح لاحق للملف (حساب البصمة أو الرفع) داخل نفس العملية
                using (var sourceConnection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(sourceDbPath)))
                using (var backupConnection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(tempSnapshot)))
                {
                    sourceConnection.Open();
                    backupConnection.Open();
                    sourceConnection.BackupDatabase(backupConnection);
                }

                if (!ValidateDatabaseFile(tempSnapshot, out string snapshotError))
                {
                    throw new InvalidDataException(
                        "لقطة قاعدة البيانات المنشأة لم تجتز فحص السلامة، " +
                        "ولم تُمس النسخة القائمة في الوجهة: " + snapshotError);
                }

                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    TryDeleteFile(fullSnapshot + suffix);
                }
                File.Move(tempSnapshot, fullSnapshot, overwrite: true);
            }
            finally
            {
                TryDeleteFile(tempSnapshot);
                TryDeleteFile(tempSnapshot + "-wal");
                TryDeleteFile(tempSnapshot + "-shm");
            }
        }

        // جداول صيانة/مشتقة تتغير من تشغيل البرنامج نفسه دون تغيير حقيقي في بيانات الشغل،
        // فتُستبعد من بصمة المحتوى حتى لا تولّد "تغييرات" وهمية وتعاظمات كاذبة
        private static readonly HashSet<string> FingerprintExcludedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "__EFMigrationsHistory", "__EFMigrationsLock", "Notifications", "SiteAuditLogs", "AuditEntries",
            // إصدار 1.2: جدولا المزامنة الداخليان — هوية السلالة ثابتة بطبيعتها، وحسم
            // تعارض دمج لا يجب أن يبدو «تغييراً في البيانات» وحده
            "_SyncMeta", "_MergeConflicts",
            // علامات حالة داخلية يزرعها البرنامج/الترحيل نفسه (علامة زرع
            // القوالب الافتراضية) — كسجل الترحيلات تماماً: ظهورها عند أول
            // فتح بعد تحديث لا يحرّك البصمة، وإلا بدا الجهاز معدِّلاً
            // لبيانات لم يمسّها فيتعارض وهمياً مع سحابة تقدّمت من جهاز آخر
            "AppMetaEntries"
        };

        /// <summary>
        /// بصمة محتوى قاعدة البيانات: تجزئة SHA-256 فوق بيانات الجداول الفعلية صفاً بصف
        /// (بترتيب rowid) بدلاً من بايتات الملف. بايتات ملف SQLite تتغير بلا تغيير حقيقي
        /// (عداد التغييرات الداخلي، دمج WAL، صفحات حرة) فكانت بصمة الملف تولّد تعارضات
        /// وهمية؛ بصمة المحتوى لا تتحرك إلا إذا تغير بيان فعلي.
        /// </summary>
        internal static string ComputeContentFingerprint(string dbFilePath)
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            void AppendBytes(byte[] bytes)
            {
                hasher.AppendData(BitConverter.GetBytes(bytes.Length));
                hasher.AppendData(bytes);
            }

            void AppendText(string text) => AppendBytes(Encoding.UTF8.GetBytes(text));

            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbFilePath));
            connection.Open();

            var tables = new List<string>();
            using (var tablesCommand = connection.CreateCommand())
            {
                tablesCommand.CommandText =
                    "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
                using var tablesReader = tablesCommand.ExecuteReader();
                while (tablesReader.Read())
                {
                    string tableName = tablesReader.GetString(0);
                    if (!FingerprintExcludedTables.Contains(tableName))
                    {
                        tables.Add(tableName);
                    }
                }
            }

            foreach (string tableName in tables)
            {
                AppendText("TABLE:" + tableName);
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT * FROM \"{tableName}\" ORDER BY rowid";
                using var reader = command.ExecuteReader();
                int fieldCount = reader.FieldCount;
                while (reader.Read())
                {
                    for (int i = 0; i < fieldCount; i++)
                    {
                        if (reader.IsDBNull(i))
                        {
                            hasher.AppendData(new byte[] { 0 });
                            continue;
                        }

                        object value = reader.GetValue(i);
                        switch (value)
                        {
                            case long longValue:
                                hasher.AppendData(new byte[] { 1 });
                                hasher.AppendData(BitConverter.GetBytes(longValue));
                                break;
                            case double doubleValue:
                                hasher.AppendData(new byte[] { 2 });
                                hasher.AppendData(BitConverter.GetBytes(BitConverter.DoubleToInt64Bits(doubleValue)));
                                break;
                            case string stringValue:
                                hasher.AppendData(new byte[] { 3 });
                                AppendText(stringValue);
                                break;
                            case byte[] blobValue:
                                hasher.AppendData(new byte[] { 4 });
                                AppendBytes(blobValue);
                                break;
                            default:
                                hasher.AppendData(new byte[] { 5 });
                                AppendText(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                                break;
                        }
                    }
                }
            }

            return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }

        internal static string ComputeSha256(string filePath)
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>
        /// التحقق من أن الملف قاعدة SQLite سليمة: الترويسة + PRAGMA integrity_check بفتح قراءة فقط.
        /// </summary>
        internal static bool ValidateDatabaseFile(string filePath, out string error)
        {
            error = string.Empty;
            try
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 100)
                {
                    error = "الملف غير موجود أو أصغر من أن يكون قاعدة بيانات.";
                    return false;
                }

                byte[] header = new byte[16];
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(header, 0, header.Length);
                    if (read < header.Length)
                    {
                        error = "تعذرت قراءة ترويسة الملف.";
                        return false;
                    }
                }

                string magic = Encoding.ASCII.GetString(header, 0, 15);
                if (magic != "SQLite format 3" || header[15] != 0)
                {
                    error = "ترويسة الملف ليست ترويسة قاعدة SQLite.";
                    return false;
                }

                using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(filePath));
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA integrity_check;";
                string? result = command.ExecuteScalar() as string;
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    error = $"فشل فحص السلامة: {result}";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
