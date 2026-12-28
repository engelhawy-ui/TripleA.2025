// هوية السلالة وشارة المزامنة (منطق نقي: EvaluateSyncBadge).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        // ---------------------------------------------------------------
        // هوية سلالة قاعدة البيانات (_SyncMeta) — إصدار 1.2
        // ---------------------------------------------------------------

        internal const string IdentityTableName = "_SyncMeta";
        private const string IdentityKey = "DatabaseId";

        /// <summary>قراءة هوية السلالة من ملف قاعدة بيانات (null إن غاب الجدول أو الصف).</summary>
        private static string? TryReadDatabaseIdentity(string dbPath)
        {
            if (!File.Exists(dbPath))
            {
                return null;
            }

            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbPath));
            connection.Open();

            using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                check.Parameters.AddWithValue("@name", IdentityTableName);
                if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                {
                    return null;
                }
            }

            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT \"Value\" FROM \"{IdentityTableName}\" WHERE \"Key\" = @key";
            command.Parameters.AddWithValue("@key", IdentityKey);
            return command.ExecuteScalar() as string;
        }

        /// <summary>
        /// إنشاء جدول الهوية في قاعدة البيانات الحية وكتابة GUID جديد فيه (مرة واحدة عند
        /// الاعتماد الأولي). كتابة صغيرة ومقصودة في الملف الحي — جدول _SyncMeta مستبعد
        /// من بصمة المحتوى ومن الدمج، فلا يولّد تغييرات وهمية.
        /// </summary>
        private static string CreateDatabaseIdentity(string dbPath)
        {
            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(dbPath));
            connection.Open();

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA busy_timeout=5000";
                pragma.ExecuteNonQuery();
            }

            using (var create = connection.CreateCommand())
            {
                create.CommandText =
                    $"CREATE TABLE IF NOT EXISTS \"{IdentityTableName}\" (\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)";
                create.ExecuteNonQuery();
            }

            string id = Guid.NewGuid().ToString("D");
            using (var insert = connection.CreateCommand())
            {
                insert.CommandText = $"INSERT OR IGNORE INTO \"{IdentityTableName}\" (\"Key\", \"Value\") VALUES (@key, @value)";
                insert.Parameters.AddWithValue("@key", IdentityKey);
                insert.Parameters.AddWithValue("@value", id);
                insert.ExecuteNonQuery();
            }

            // قراءة ما استقر فعلياً (سباق نادر بين نسختين) — القيمة المخزونة هي الحقيقة
            return TryReadDatabaseIdentity(dbPath) ?? id;
        }

        /// <summary>مسار القاعدة الحية الذي تقرأ منه المزامنة والواجهة (مصدر الحقيقة نفسه).</summary>
        public static string GetLiveDatabasePath() => ResolveLiveDbPath();

        /// <summary>عدد تعارضات الدمج غير المحسومة في القاعدة الحية الحالية (0 عند أي خطأ).</summary>
        public static int CountUnresolvedMergeConflicts()
        {
            try
            {
                string dbPath = ResolveLiveDbPath();
                if (!File.Exists(dbPath))
                {
                    return 0;
                }

                using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbPath));
                connection.Open();

                using (var check = connection.CreateCommand())
                {
                    check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                    check.Parameters.AddWithValue("@name", ThreeWayMergeService.ConflictsTableName);
                    if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                    {
                        return 0;
                    }
                }

                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT COUNT(*) FROM \"{ThreeWayMergeService.ConflictsTableName}\" WHERE Resolved = 0";
                return Convert.ToInt32(command.ExecuteScalar());
            }
            catch
            {
                return 0;
            }
        }

        // ---------------------------------------------------------------
        // شارة حالة المزامنة في الرئيسية + مصالحة الاستعادة + مزامنة الإغلاق
        // (بند 7: تنبيه مزامنة فوري ومصالحة)
        // ---------------------------------------------------------------

        /// <summary>
        /// تقييم شارة حالة المزامنة من الحالة المحفوظة فقط — منطق نقي بلا
        /// قرص أو شبكة. الشارة تظهر عند: تعارض/منع رفع، استعادة بانتظار
        /// مصالحة، تحذير محفوظ، تعارضات دمج غير محسومة، أو تنزيل معلّق
        /// بانتظار إعادة التشغيل. النص لأخطر حالة قائمة، والتفصيل يجمع
        /// كل الحالات القائمة لتلميح الشارة. تعارض قديم حُلّ بمزامنة نظيفة
        /// لا يُظهر الشارة: الحكم لنوع التحذير المحفوظ الحالي لا لتوقيت
        /// آخر تعارض (الذي لا يُمسح أبداً).
        /// </summary>
        public static SyncBadgeInfo EvaluateSyncBadge(
            CloudSyncState? state, bool hasPendingDownload,
            int unresolvedMergeConflicts, bool restoreReconciliationPending)
        {
            var details = new List<string>();
            string? text = null;
            var severity = SyncBadgeSeverity.None;

            void Consider(SyncBadgeSeverity candidateSeverity, string candidateText, string detail)
            {
                details.Add(detail);
                if (candidateSeverity > severity)
                {
                    severity = candidateSeverity;
                    text = candidateText;
                }
            }

            string? warning = state?.LastWarningMessage;
            string? warningKind = state?.LastWarningKind;
            bool hasWarning = !string.IsNullOrEmpty(warning);

            // حالات محفوظة قبل حقل النوع: تعارض كان آخر ما حدث إن تطابق
            // توقيتا التعارض والتحذير تقريباً (يُكتبان معاً في HandleConflict)
            bool legacyConflict = hasWarning && warningKind == null
                && state!.LastConflictUtc.HasValue && state.LastWarningUtc.HasValue
                && Math.Abs((state.LastWarningUtc.Value - state.LastConflictUtc.Value).TotalMinutes) < 1;

            bool conflictWarning = hasWarning && (warningKind == WarningKindConflict
                || warningKind == WarningKindBlockedRemoteNewer || legacyConflict);
            if (conflictWarning)
            {
                Consider(SyncBadgeSeverity.Conflict,
                    "⚠ تعارض مزامنة يحتاج مراجعة",
                    "تعارض مزامنة: " + warning);
            }
            // التحذير العام مؤجل لما بعد «بيانات محتاجة اختيارك»
            // (انظر أسفل): بنفس الخطورة كان يسبقها فيفوز بنص
            // الشارة ويخفي أن الحسم المطلوب اختيار قيم بعينها.

            // تكرار ملفات/مجلدات درايف: تحذير قائم حتى يزول التكرار فعلًا
            foreach (string? duplicateWarning in new[]
                     { state?.DuplicateFolderWarning, state?.DuplicateFileWarning })
            {
                if (!string.IsNullOrEmpty(duplicateWarning))
                {
                    Consider(SyncBadgeSeverity.Warning,
                        "⚠ ملفات مكررة على جوجل درايف",
                        duplicateWarning);
                }
            }

            if (restoreReconciliationPending)
            {
                Consider(SyncBadgeSeverity.Warning,
                    "⚠ استعادة بانتظار مصالحة المزامنة",
                    "استُعيدت نسخة احتياطية ولم تُصالَح حالة المزامنة بعد — " +
                    "من صفحة النسخ الاحتياطي اختر «اعتبار المستعادة هي الأساس» أو زامِن يدوياً. " +
                    "المزامنة التلقائية متوقفة حتى تقرر.");
            }
            // بقايا تحذير الاستعادة (بلا علامة مصالحة) مؤجلة
            // هي الأخرى لما بعد «بيانات محتاجة اختيارك».

            if (unresolvedMergeConflicts > 0)
            {
                Consider(SyncBadgeSeverity.Warning,
                    $"⚠ بيانات محتاجة اختيارك ({unresolvedMergeConflicts})",
                    $"فيه {unresolvedMergeConflicts} بيانات اتعدلت على هذا الجهاز وعلى السحابة " +
                    "في نفس الوقت. اضغط هنا واختار القيمة الصحيحة لكل واحدة.");
            }
            // تحذير دمج محفوظ بلا بيانات معلّقة فعلياً: إما حُسمت أو
            // تقني بحت — لا يظهر للمستخدم.

            if (!restoreReconciliationPending && hasWarning
                && warningKind == WarningKindRestore)
            {
                // تحذير استعادة بلا علامة (حُلّت العلامة وبقي النص): يظهر
                // تحذيراً عادياً حتى تمسحه مزامنة نظيفة
                Consider(SyncBadgeSeverity.Warning,
                    "⚠ تحذير مزامنة",
                    "تحذير مزامنة محفوظ: " + warning);
            }
            else if (!conflictWarning && hasWarning
                && warningKind != WarningKindRestore
                && warningKind != WarningKindMergeConflicts
                && warningKind != WarningKindMergeWarnings)
            {
                Consider(SyncBadgeSeverity.Warning,
                    "⚠ تحذير مزامنة",
                    "تحذير مزامنة محفوظ: " + warning);
            }

            if (hasPendingDownload)
            {
                Consider(SyncBadgeSeverity.Info,
                    "⬇ نسخة سحابية بانتظار إعادة التشغيل",
                    "تم تنزيل نسخة أحدث من جوجل درايف وتجهيزها — يلزم إعادة تشغيل البرنامج لتطبيقها.");
            }

            if (text == null)
            {
                return new SyncBadgeInfo(false, SyncBadgeSeverity.None, string.Empty, string.Empty);
            }

            return new SyncBadgeInfo(true, severity, text,
                string.Join("\n", details) + "\nاضغط لفتح الإعدادات.");
        }

        /// <summary>شارة حالة المزامنة الحالية من القرص المحلي فقط (لا شبكة).</summary>
     }
}
