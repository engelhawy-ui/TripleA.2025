// النواة: إنشاء نسخة SQLite والتحقق والاستعادة والقائمة والتدوير.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عمليات ملفات النسخ الاحتياطي الصادقة والقابلة للاختبار دون واجهة.
    ///
    /// القواعد:
    /// - النسخة ملف SQLite حقيقي بامتداد .db دائمًا (امتداد = محتوى).
    ///   صيغة .abk القديمة أُلغي إنشاؤها: كانت إما تفشل دائمًا أو تكتب
    ///   قاعدة خامًا بامتداد مضغوط، واستعادتها النصية كانت جزئية وخطيرة.
    /// - الإنشاء بواجهة SQLite Backup API (آمنة مع WAL) إلى ملف مؤقت،
    ///   ثم فحص سلامة، ثم نقل ذري — لا ملف ناقص باسم نسخة صالحة أبدًا.
    /// - الاستعادة تتحقق من السلامة قبل لمس الحالية، وتنشئ نسخة أمان
    ///   من الحالية قبل الاستبدال، وتستبدل ذريًا؛ ملف تالف يُرفض دون مساس.
    /// - التنظيف التلقائي يمس أنماطه فقط: AutoBackup_*.db وDailyBackup_*.db.
    ///   النسخ اليدوية Backup_*.db وأي ملف آخر لا تُحذف أبدًا تلقائيًا.
    /// </summary>
    public static partial class BackupFileStore
    {
        public const string AutoPrefix = "AutoBackup_";
        public const string DailyPrefix = "DailyBackup_";
        public const string ManualPrefix = "Backup_";
        public const string FullManualPrefix = "FullBackup_";
        /// <summary>نسخ شاملة مجدولة تلقائيًا — وحدها ما يدور تلقائيًا من .zip.</summary>
        public const string FullAutoPrefix = "FullAutoBackup_";
        public const string FullPreRestorePrefix = "PreRestoreFull_";
        /// <summary>نسخة إغلاق البرنامج التلقائية — تدور كالتلقائية.</summary>
        public const string ExitPrefix = "ExitBackup_";

        /// <summary>إنشاء نسخة SQLite سليمة من المصدر إلى الوجهة (.db فقط).</summary>
        public static void CreateSqliteBackup(string sourceDbPath, string destinationDbPath)
        {
            if (!destinationDbPath.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "امتداد النسخة الاحتياطية يجب أن يكون .db حتى يطابق المحتوى.", nameof(destinationDbPath));
            if (!File.Exists(sourceDbPath))
                throw new FileNotFoundException("ملف قاعدة البيانات المصدر غير موجود.", sourceDbPath);

            string? destDir = Path.GetDirectoryName(Path.GetFullPath(destinationDbPath));
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);

            string tempPath = destinationDbPath + ".tmp-" + Guid.NewGuid().ToString("N") + ".db";
            try
            {
                using (var source = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(sourceDbPath)))
                using (var dest = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(tempPath)))
                {
                    source.Open();
                    dest.Open();
                    source.BackupDatabase(dest);
                }

                if (!ValidateSqliteFile(tempPath, out string error))
                    throw new InvalidDataException("النسخة المنشأة لم تجتز فحص السلامة: " + error);

                // وجهة قائمة بملفي WAL/SHM باليين: حذفهما قبل النقل
                // حتى لا يُطبَّقا على النسخة الجديدة عند أول فتح
                DeleteQuietly(destinationDbPath + "-wal");
                DeleteQuietly(destinationDbPath + "-shm");
                File.Move(tempPath, destinationDbPath, overwrite: true);
            }
            finally
            {
                DeleteQuietly(tempPath);
                DeleteQuietly(tempPath + "-wal");
                DeleteQuietly(tempPath + "-shm");
            }
        }

        /// <summary>فحص ترويسة SQLite وسلامة القاعدة (integrity_check).</summary>
        public static bool ValidateSqliteFile(string filePath, out string error)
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
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Read(header, 0, header.Length) < header.Length)
                    {
                        error = "تعذرت قراءة ترويسة الملف.";
                        return false;
                    }
                }

                if (System.Text.Encoding.ASCII.GetString(header, 0, 15) != "SQLite format 3" || header[15] != 0)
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
                    error = "فشل فحص السلامة: " + result;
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

        /// <summary>
        /// استعادة نسخة فوق الهدف بأمان: تحقق أولًا، نسخة أمان من الهدف
        /// الحالي في مجلد الأمان، حذف WAL/SHM البالية، ثم استبدال ذري.
        /// يعيد مسار نسخة الأمان أو null إن لم يوجد هدف سابق.
        /// </summary>
        public static string? RestoreSqliteBackup(string backupDbPath, string targetDbPath,
            string safetyDirectory, string? safetyEncryptionPassword = null)
        {
            if (!ValidateSqliteFile(backupDbPath, out string error))
                throw new InvalidDataException("ملف النسخة غير سليم، ولم يتم استبدال أي شيء: " + error);

            string? targetDir = Path.GetDirectoryName(Path.GetFullPath(targetDbPath));
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);
            Directory.CreateDirectory(safetyDirectory);

            string? safetyPath = null;
            if (File.Exists(targetDbPath))
            {
                safetyPath = Path.Combine(safetyDirectory,
                    "PreRestore_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                CreateSqliteBackup(targetDbPath, safetyPath);
                // نسخة الأمان نسخة احتياطية كاملة المعنى: إن كان
                // التشفير مفعَّلًا تُشفَّر هي أيضًا ولا تبقى صريحة
                // في مجلد النسخ تنقض الغرض من التشفير.
                if (!string.IsNullOrEmpty(safetyEncryptionPassword))
                {
                    string encryptedSafety = BackupFileEncryption.EncryptedPathFor(safetyPath);
                    BackupFileEncryption.EncryptFile(
                        safetyPath, encryptedSafety, safetyEncryptionPassword);
                    File.Delete(safetyPath);
                    safetyPath = encryptedSafety;
                }
            }

            string tempPath = targetDbPath + ".restore-" + Guid.NewGuid().ToString("N") + ".db";
            try
            {
                // مراجعة سند الثانية (5): لا File.Copy لقاعدة
                // قد يرافقها WAL غير مفرّغ (نسخة اختارها
                // المستخدم من مجلد حي مثلًا) فيضيع ما في
                // الـWAL بصمت؛ Backup API تشمله في ملف واحد
                CreateSqliteBackup(backupDbPath, tempPath);
                if (!ValidateSqliteFile(tempPath, out error))
                    throw new InvalidDataException("نسخة الاستعادة المؤقتة غير سليمة: " + error);

                DeleteQuietly(targetDbPath + "-wal");
                DeleteQuietly(targetDbPath + "-shm");
                File.Move(tempPath, targetDbPath, overwrite: true);
            }
            finally
            {
                DeleteQuietly(tempPath);
            }

            return safetyPath;
        }

        /// <summary>
        /// كل النسخ المرئية في المجلد: .db (قاعدة فقط) و.zip الشاملة،
        /// الأحدث أولًا. (كانت القائمة تعرض .abk فقط فتختفي النسخ
        /// اليدوية واليومية الحقيقية عن المستخدم.)
        /// </summary>
        public static List<string> ListBackupFiles(string backupDirectory)
        {
            if (!Directory.Exists(backupDirectory))
                return new List<string>();

            return ListBackupEntries(backupDirectory).Select(e => e.Name).ToList();
        }

        /// <summary>تدوير نمط تلقائي واحد فقط؛ لا يمس اليدوية أبدًا.</summary>
        public static int CleanupPattern(string backupDirectory, string prefix, int keep) =>
            CleanupPattern(backupDirectory, prefix, keep, ".db");

        /// <summary>
        /// تدوير نمط بامتداد محدد. للنسخ الشاملة المجدولة يُستدعى
        /// بـFullAutoPrefix و.zip فقط، فلا تُمس اليدوية FullBackup_
        /// ولا نسخ الأمان PreRestoreFull_ أبدًا.
        /// </summary>
        public static int CleanupPattern(
            string backupDirectory, string prefix, int keep, string extension)
        {
            if (!Directory.Exists(backupDirectory) || keep < 0)
                return 0;

            // النسخ المشفرة (.db.enc/.zip.enc) تدور مع نمطها نفسه
            // وبنفس عدد الاحتفاظ، حتى لا تتراكم عند تفعيل التشفير
            // ولا تُحذف نسخ ما قبل التفعيل خارج العدد.
            // صارم: بادئة + طابع زمني صالح التاريخ فعلًا + امتداد
            // فقط — ملف مستخدم سمّاه AutoBackup_ملاحظات.db أو
            // AutoBackup_99999999_999999.db في المجلد نفسه ليس
            // نسخة تلقائية ولا يحذفه التدوير أبدًا
            return DeleteBeyondKeep(
                Directory.GetFiles(backupDirectory, prefix + "*")
                    .Where(f => IsStrictRotationFileName(
                        Path.GetFileName(f), prefix, extension)),
                keep);
        }
    }
}
