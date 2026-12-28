using System.IO;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نسخة ما قبل الترحيل الواحدة لكل مسارات الترقية
    /// (بدء التشغيل الرئيسي وتهيئة قاعدة شركة): نسخة SQLite
    /// عبر Backup API (لا File.Copy مع WAL)، باسم فريد لا
    /// يكتب فوق نسخة سابقة في نفس الثانية، تُفحص سلامتها
    /// (integrity_check) قبل اعتمادها، وتُشفَّر إن كان تشفير
    /// النسخ مفعَّلًا. أي فشل في أي خطوة يرمي بعد حذف
    /// الجزئي — المستدعي يوقف الترحيل (fail-closed) ولا
    /// يوجد خيار «تابع دون نسخة» في أي مسار.
    /// </summary>
    internal static class PreMigrationBackup
    {
        /// <param name="fileNamePrefix">
        /// بادئة اسم الملف بلا امتداد، مثل
        /// backup_v3.1.5_to_pending_ — يُلحق بها التاريخ
        /// ومعرّف فريد قصير ثم .db (أو .db.enc مشفرة).
        /// </param>
        /// <returns>المسار الفعلي للنسخة المعتمدة.</returns>
        internal static string CreateVerified(
            string sourceDatabasePath,
            string backupDirectory,
            string fileNamePrefix)
        {
            if (string.IsNullOrWhiteSpace(sourceDatabasePath)
                || !File.Exists(sourceDatabasePath))
                throw new InvalidOperationException(
                    "قاعدة البيانات المطلوب نسخها قبل الترحيل غير موجودة: "
                    + sourceDatabasePath);
            if (string.IsNullOrWhiteSpace(backupDirectory))
                throw new InvalidOperationException(
                    "مجلد نسخة ما قبل الترحيل غير محدد.");
            if (string.IsNullOrWhiteSpace(fileNamePrefix)
                || fileNamePrefix.IndexOfAny(
                    Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidOperationException(
                    "بادئة اسم نسخة ما قبل الترحيل غير صالحة: "
                    + fileNamePrefix);

            Directory.CreateDirectory(backupDirectory);
            string backupPath = Path.Combine(
                backupDirectory,
                fileNamePrefix
                + DateTime.Now.ToString("yyyyMMdd_HHmmss")
                + "_" + Guid.NewGuid().ToString("N")[..8]
                + ".db");
            if (File.Exists(backupPath)
                || File.Exists(
                    BackupFileEncryption.EncryptedPathFor(backupPath)))
                throw new InvalidOperationException(
                    "نسخة ما قبل ترحيل بنفس الاسم موجودة أصلًا ولن "
                    + "تُكتب فوقها: " + backupPath);

            try
            {
                using (var source = new SqliteConnection(
                           SqliteConnectionStrings
                               .ReadWriteNoPooling(sourceDatabasePath)))
                using (var destination = new SqliteConnection(
                           SqliteConnectionStrings
                               .ReadWriteNoPooling(backupPath)))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination);
                }

                VerifyIntegrity(backupPath);

                // نسخة ما قبل الترحيل نسخة احتياطية كاملة:
                // مشفرة إن كان التشفير مفعَّلًا، وفشل تشفيرها
                // فشل نسخ كامل لا رجوع لنسخة صريحة.
                return BackupEncryptionPolicy
                    .EncryptInPlaceIfEnabled(backupPath);
            }
            catch (Exception ex)
            {
                // جزئي لا يُترك في مجلد النسخ حتى لا يُستعاد
                // يدويًا بالخطأ ظنًا أنه نسخة سليمة.
                TryDelete(backupPath);
                TryDelete(
                    BackupFileEncryption.EncryptedPathFor(backupPath));
                if (ex is InvalidOperationException)
                    throw;
                throw new InvalidOperationException(
                    "فشل إنشاء نسخة احتياطية سليمة قبل تحديث "
                    + "قاعدة البيانات: " + ex.Message, ex);
            }
        }

        private static void VerifyIntegrity(string backupPath)
        {
            if (!File.Exists(backupPath)
                || new FileInfo(backupPath).Length == 0)
                throw new InvalidOperationException(
                    "نسخة ما قبل الترحيل فارغة أو مفقودة بعد إنشائها: "
                    + backupPath);
            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadOnlyNoPooling(backupPath));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            string? result = command.ExecuteScalar() as string;
            if (!string.Equals(result, "ok",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "فحص سلامة نسخة ما قبل الترحيل فشل ("
                    + (result ?? "بلا نتيجة")
                    + ")، فلن يُرحَّل فوق قاعدة بلا نسخة سليمة.");
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch { /* جزئي يتيم لا يوقف الإبلاغ عن الفشل */ }
        }
    }
}
