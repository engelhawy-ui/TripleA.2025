// كتابة/نسخ ذري لملفات المزامنة (خدمة فرعية مستقلة كما كانت).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// كتابة/نسخ ذري لملفات المزامنة: يُكتب المحتوى كاملًا في ملف
    /// مؤقت بجانب الوجهة (نفس القرص) ويُفرَّغ على القرص، ثم يُنقل
    /// فوق الوجهة بـrename واحد. انقطاع الكهرباء/انهيار العملية في
    /// أي لحظة يترك إما القديم كاملًا أو الجديد كاملًا — لا ملف
    /// حالة/أصل/مرحّل/حي مقطوع في المنتصف كما كان File.WriteAllText
    /// وFile.Copy فوق الوجهة مباشرة يفعلان.
    /// </summary>
    internal static class SyncAtomicFile
    {
        public static void WriteAllBytes(string path, byte[] bytes)
        {
            string full = Path.GetFullPath(path);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew,
                           FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, full, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"SyncAtomicFile temp cleanup: {ex.Message}"); }
            }
        }

        public static void WriteAllText(string path, string text) =>
            WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

        /// <summary>
        /// نسخ ذري فوق الوجهة. deleteDestinationSidecars لقواعد
        /// SQLite: ملفا -wal/-shm الباليان للوجهة القديمة يُحذفان
        /// قبل النقل مباشرة حتى لا يُطبَّقا على المحتوى الجديد.
        /// </summary>
        public static void Copy(string sourcePath, string destinationPath,
            bool deleteDestinationSidecars = false)
        {
            string fullDest = Path.GetFullPath(destinationPath);
            string? dir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string temp = fullDest + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                // مراجعة سند الثانية (5): مصدر .db يرافقه WAL
                // غير فارغ لا يُنسخ ملفه وحده (يضيع ما في
                // الـWAL بصمت — كأسطر تدقيق حُفظت في المرحّلة
                // قبل تطبيقها)؛ Backup API تدمجه في المؤقت.
                // المصادر هنا ملفات مرحّلة/لقطات داخلية لا
                // قاعدة حية، ففتحها قراءة/كتابة للاسترداد آمن.
                string walPath = sourcePath + "-wal";
                bool sourceHasWal =
                    sourcePath.EndsWith(".db",
                        StringComparison.OrdinalIgnoreCase)
                    && File.Exists(walPath)
                    && new FileInfo(walPath).Length > 0;
                if (sourceHasWal)
                {
                    using var sourceConnection = new SqliteConnection(
                        SqliteConnectionStrings.ReadWriteNoPooling(sourcePath));
                    using var destConnection = new SqliteConnection(
                        SqliteConnectionStrings.ReadWriteNoPooling(temp));
                    sourceConnection.Open();
                    destConnection.Open();
                    sourceConnection.BackupDatabase(destConnection);
                }
                else
                {
                    using var input = new FileStream(sourcePath, FileMode.Open,
                               FileAccess.Read, FileShare.ReadWrite);
                    using var output = new FileStream(temp, FileMode.CreateNew,
                               FileAccess.Write, FileShare.None);
                    input.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }
                if (deleteDestinationSidecars)
                {
                    foreach (string suffix in new[] { "-wal", "-shm" })
                    {
                        try { if (File.Exists(fullDest + suffix)) File.Delete(fullDest + suffix); }
                        catch { }
                    }
                }
                File.Move(temp, fullDest, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"SyncAtomicFile temp cleanup: {ex.Message}"); }
            }
        }
    }
}
