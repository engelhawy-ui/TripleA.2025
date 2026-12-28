// قراءة/حفظ حالة المزامنة وأدوات الحذف والسجل.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        private static CloudSyncState? LoadState() => LoadStateFrom(SyncStatePath);

        /// <summary>
        /// قراءة حالة المزامنة من مسار صريح (قابل للاختبار). ملف
        /// رئيسي تالف/مقطوع لا يعني «لا حالة» صامتًا — ذلك كان
        /// يمحو هوية السلالة وبصمات الاتفاق فيبدو كل شيء جديدًا —
        /// بل تُقرأ النسخة الاحتياطية sync-state.json.bak (آخر حالة
        /// سليمة قبل الحفظ الأخير) ويُسجَّل التلف. غياب الاثنين
        /// وحده يعني لا حالة محفوظة.
        /// </summary>
        internal static CloudSyncState? LoadStateFrom(string statePath)
        {
            CloudSyncState? TryParse(string path, out string? error)
            {
                error = null;
                try
                {
                    if (!File.Exists(path))
                        return null;
                    string json = File.ReadAllText(path);
                    return System.Text.Json.JsonSerializer.Deserialize<CloudSyncState>(json)
                           ?? throw new InvalidDataException("حالة مزامنة فارغة");
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return null;
                }
            }

            CloudSyncState? state = TryParse(statePath, out string? mainError);
            if (state != null)
                return state;
            if (mainError == null && !File.Exists(statePath + ".bak"))
                return null;

            CloudSyncState? backup = TryParse(statePath + ".bak", out string? backupError);
            if (backup != null)
            {
                LogError($"LoadState: sync-state unreadable ({mainError ?? "missing"}); " +
                         "recovered last good state from sync-state.json.bak");
                return backup;
            }
            LogError($"LoadState: sync-state and its backup unreadable " +
                     $"(main: {mainError ?? "missing"}, bak: {backupError ?? "missing"}); " +
                     "treating as no saved state");
            return null;
        }

        private static void SaveState(CloudSyncState state)
        {
            try
            {
                SaveStateTo(state, SyncStatePath);
            }
            catch (Exception ex)
            {
                LogError($"SaveState: {ex.Message}");
            }
        }

        /// <summary>
        /// حفظ حالة المزامنة ذريًا إلى مسار صريح (قابل للاختبار):
        /// الحالة السليمة القائمة تُنسخ أولًا إلى .bak ذريًا، ثم
        /// تُكتب الجديدة في مؤقت وتُنقل فوق الرئيسية بـrename واحد.
        /// انقطاع في أي لحظة يترك حالة كاملة قابلة للقراءة (جديدة
        /// أو سابقة) لا JSON مقطوعًا يبتلعه LoadState كـ«لا حالة».
        /// </summary>
        internal static void SaveStateTo(CloudSyncState state, string statePath)
        {
            string full = Path.GetFullPath(statePath);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(full))
            {
                // لا ننسخ تالفًا فوق .bak سليم: الرئيسية تُنسخ فقط
                // إن كانت قابلة للتحليل أصلًا
                try
                {
                    System.Text.Json.JsonSerializer.Deserialize<CloudSyncState>(
                        File.ReadAllText(full));
                    SyncAtomicFile.Copy(full, full + ".bak");
                }
                catch
                {
                    // رئيسية تالفة: .bak القائم أثمن منها، يُترك كما هو
                }
            }

            string json = System.Text.Json.JsonSerializer.Serialize(state,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            SyncAtomicFile.WriteAllText(full, json);
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // تجاهل أخطاء الحذف للملفات المؤقتة
            }
        }

        private static void LogError(string message) =>
            // سجل تشخيصي واحد مدوّر (بند 20) بدل sync-errors.log منفصل
            RotatingLogService.WriteError("Sync", message);
    }
}
