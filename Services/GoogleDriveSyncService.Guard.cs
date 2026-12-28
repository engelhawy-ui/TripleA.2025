// حارس الرفع والتحذيرات وأجيال المزامنة (منها منطق نقي: NextUploadGeneration وBuildMergeWarningMessage).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using Google.Apis.Drive.v3;
using Microsoft.Data.Sqlite;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        // ---------------------------------------------------------------
        // حارس رفع المزامنة (SyncUploadGuard) — درس حادثة 2026-12-13:
        // رُفعت نسخة كاملة إلى درايف 12:15:32، وبعد 16 ثانية رُفعت فوقها نسخة
        // محلية قديمة ناقصة 25 مصروفاً و26 قيد خزينة، لأن localChanged/
        // remoteChanged المحسوبتين من sync-state بدتا رفعاً عادياً (حالة مشتركة
        // أو قديمة جعلت remoteChanged=false رغم أن السحابة أحدث فعلياً).
        // القاعدة الجديدة: لا رفع أعمى أبداً. إن وُجد ملف سحابي يُنزَّل محتواه
        // الحالي وتُقارن بصمته وجيله بالأصل والمحلي عبر الحارس قبل أي قرار رفع،
        // وقبل الرفع نفسه تُعاد قراءة بيانات ملف درايف لحظياً ومقارنتها بما بُني
        // عليه القرار؛ إن تغيّرت يُعاد التقييم كاملاً (حلقة محدودة) أو تتوقف
        // المزامنة برسالة عربية — لا تُكتب نسخة فوق نسخة أحدث منها أبداً.
        // ---------------------------------------------------------------

        /// <summary>يُرمى عندما يتغيّر ملف درايف بين قرار المزامنة وتنفيذه — يعيد التقييم بدل الكتابة فوق نسخة أحدث.</summary>
        private sealed class RemoteChangedDuringSyncException : Exception
        {
            public RemoteChangedDuringSyncException(string message) : base(message) { }
        }

        /// <summary>لقطة بيانات ملف درايف التي بُني عليها قرار المزامنة، للمقارنة اللحظية قبل أي رفع.</summary>
        private sealed class RemoteFileBasis
        {
            public string Id { get; init; } = string.Empty;
            public string? Md5Checksum { get; init; }
            public string? ModifiedTimeRaw { get; init; }
            public DateTime? ModifiedTime { get; init; }
            public string? HeadRevisionId { get; init; }

            public static RemoteFileBasis From(DriveFile file) => new RemoteFileBasis
            {
                Id = file.Id,
                Md5Checksum = file.Md5Checksum,
                ModifiedTimeRaw = file.ModifiedTimeRaw,
                ModifiedTime = file.ModifiedTime,
                HeadRevisionId = file.HeadRevisionId
            };

            public bool Matches(DriveFile current)
            {
                if (current.Trashed == true)
                {
                    return false;
                }
                if (!string.Equals(Id, current.Id, StringComparison.Ordinal))
                {
                    return false;
                }
                if (!string.Equals(Md5Checksum ?? string.Empty, current.Md5Checksum ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (!string.IsNullOrEmpty(HeadRevisionId) && !string.IsNullOrEmpty(current.HeadRevisionId)
                    && !string.Equals(HeadRevisionId, current.HeadRevisionId, StringComparison.Ordinal))
                {
                    return false;
                }
                if (!string.IsNullOrEmpty(ModifiedTimeRaw) && !string.IsNullOrEmpty(current.ModifiedTimeRaw))
                {
                    return string.Equals(ModifiedTimeRaw, current.ModifiedTimeRaw, StringComparison.Ordinal);
                }
                if (ModifiedTime.HasValue && current.ModifiedTime.HasValue)
                {
                    return ModifiedTime.Value == current.ModifiedTime.Value;
                }
                return true;
            }
        }

        /// <summary>
        /// إعادة قراءة بيانات ملف درايف لحظياً قبل الرفع ومقارنتها بأساس القرار
        /// (id + md5Checksum + modifiedTime + headRevisionId إن توفر). فحص MD5 مقابل
        /// sync-state وحده لا يكفي — هو سبب الحادثة — لأن الحالة قد تكون قديمة أو
        /// كتبتها عملية أخرى. أي اختلاف يرمي RemoteChangedDuringSyncException
        /// فيُعاد تقييم الحارس على المحتوى الحالي بدل الرفع الأعمى.
        /// </summary>
        private static async Task VerifyRemoteUnchangedAsync(
            DriveService service, RemoteFileBasis basis, CancellationToken cancellationToken)
        {
            DriveFile? current;
            try
            {
                var request = service.Files.Get(basis.Id);
                request.Fields = "id,name,md5Checksum,modifiedTime,headRevisionId,trashed";
                current = await request.ExecuteAsync(cancellationToken);
            }
            catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
            {
                throw new RemoteChangedDuringSyncException(
                    "ملف قاعدة البيانات على درايف حُذف أو نُقل أثناء المزامنة.");
            }

            if (current == null || !basis.Matches(current))
            {
                throw new RemoteChangedDuringSyncException(
                    "تغيّرت بيانات ملف درايف (id/md5Checksum/modifiedTime/headRevisionId) عمّا بُني عليه قرار المزامنة.");
            }
        }

        // أنواع التحذير المحفوظ (LastWarningKind) — ثوابت نصية حتى تبقى
        // الحالة المحفوظة مقروءة يدوياً في sync-state.json
        internal const string WarningKindConflict = "Conflict";
        internal const string WarningKindBlockedRemoteNewer = "BlockedRemoteNewer";
        internal const string WarningKindUnrecognized = "Unrecognized";
        internal const string WarningKindMergeConflicts = "MergeConflicts";
        internal const string WarningKindMergeWarnings = "MergeWarnings";
        internal const string WarningKindRestore = "Restore";
        internal const string WarningKindOther = "Other";

        /// <summary>حفظ تحذير مزامنة في الحالة ليعرض في بطاقة الإعدادات وشارة الرئيسية — المزامنة التلقائية لا تبتلعه.</summary>
        private static void SetSyncWarning(CloudSyncState state, string message,
            string kind = WarningKindOther)
        {
            state.LastWarningUtc = DateTime.UtcNow;
            state.LastWarningMessage = message;
            state.LastWarningKind = kind;
        }

        /// <summary>مسح التحذير المحفوظ عند مزامنة نظيفة ناجحة.</summary>
        private static void ClearSyncWarning(CloudSyncState state)
        {
            state.LastWarningUtc = null;
            state.LastWarningMessage = null;
            state.LastWarningKind = null;
        }

        /// <summary>
        /// نص تحذير الدمج الظاهر في بطاقة المزامنة وشارتها ورسالة
        /// النتيجة — تحذيرات محرك الدمج لا تبقى في السجل وحده.
        /// يُعرض أول خمسة تحذيرات مقصوصة ويُصرَّح بالباقي،
        /// والنص الكامل يبقى في السجل. null = دمج نظيف.
        /// </summary>
        internal static string? BuildMergeWarningMessage(
            int conflictCount, IReadOnlyList<string> warnings)
        {
            // تحذيرات محرك الدمج تقنية (أسماء جداول ونحوها): تُسجَّل في
            // السجل الداخلي فقط ولا تصل للمستخدم إطلاقاً. ما يظهر هو
            // فقط ما يحتاج قراره، بصياغة بسيطة.
            _ = warnings;
            if (conflictCount == 0)
                return null;
            return $"فيه {conflictCount} بيانات اتعدلت على هذا الجهاز وعلى السحابة " +
                   "في نفس الوقت ومحتاجة اختيارك. بعد إعادة تشغيل البرنامج " +
                   "هتلاقي تنبيهاً في الصفحة الرئيسية يوصلك لاختيار القيمة الصحيحة.";
        }

        // ---------------------------------------------------------------
        // جيل المزامنة SyncGeneration داخل _SyncMeta (بجانب DatabaseId،
        // والمستبعد أصلاً من بصمة المحتوى ومن الدمج الثلاثي).
        //
        // مخطط الأجيال (مهم لفهم قرارات الحارس):
        // - النسخة المتفق عليها على درايف ونسخة الأصل تحملان الجيل G.
        // - القاعدة الحية تحمل بعد كل اتفاق الجيل G+1 «محجوزاً» لتعديلاتها
        //   القادمة، فيكون أي تعديل محلي لاحق — بما فيه حذف مشروع لصفوف —
        //   سليلاً مؤكداً بجيل أكبر من جيل السحابة فيسمح الحارس برفعه.
        //   بدون الحجز يتساوى الجيلان، وعندها يمنع الحارس (بحق، احتياطاً)
        //   أي نسخة محلية تفتقد صفوفاً من الأصل لأنه لا يميّز الحذف المشروع
        //   من النسخة القديمة الناقصة — أي يُمنع كل حذف مشروع إلى الأبد.
        // - الرفع يختم اللقطة المرفوعة فقط بالجيل الجديد قبل الرفع، ولا يختم
        //   الحي بالجيل المحجوز التالي إلا بعد نجاح الرفع فعلاً: فشل الرفع لا
        //   يخلق جيلاً كاذباً في الحي يمنع مزامنة لاحقة، والبصمة لا تتأثر لأن
        //   _SyncMeta مستبعد منها. إن نجح الرفع على الخادم وضاع الرد، يطابق
        //   المحلي السحابة بالبصمة فيُصلح مسار «محدّثة» حجز الحي.
        // - التنزيل/الدمج المرحّل يحمل جيل السحابة/الناتج مع الملف، وعند
        //   تطبيقه عند بدء التشغيل يُختم الحي بالجيل المحجوز التالي.
        // - Legacy بلا جيل: لا يُؤسَّس جيل إلا عند تطابق مثبت بالبصمة أو رفع
        //   سمح به الحارس بمقارنة الأصل وفحص الصفوف — لا افتراض من الحالة.
        // ---------------------------------------------------------------

        private const string GenerationKey = "SyncGeneration";

        /// <summary>قراءة جيل المزامنة من ملف قاعدة (null عند غياب الجدول/الصف أو قيمة غير صالحة — legacy).</summary>
        private static long? TryReadSyncGeneration(string dbPath)
        {
            try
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
                command.Parameters.AddWithValue("@key", GenerationKey);
                string? raw = command.ExecuteScalar() as string;
                if (raw != null
                    && long.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out long generation)
                    && generation > 0)
                {
                    return generation;
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>كتابة قيمة في _SyncMeta لملف قاعدة (إنشاء الجدول عند الحاجة) — للقطات والنسخ المرحّلة والحي بعد اتفاق فقط.</summary>
        private static void WriteSyncMetaValue(string dbPath, string key, string value)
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

            using var upsert = connection.CreateCommand();
            upsert.CommandText =
                $"INSERT INTO \"{IdentityTableName}\" (\"Key\", \"Value\") VALUES (@key, @value) " +
                "ON CONFLICT(\"Key\") DO UPDATE SET \"Value\" = excluded.\"Value\"";
            upsert.Parameters.AddWithValue("@key", key);
            upsert.Parameters.AddWithValue("@value", value);
            upsert.ExecuteNonQuery();
        }

        /// <summary>ختم جيل مزامنة في ملف قاعدة (لقطة مرفوعة/ناتج دمج/حي بعد اتفاق).</summary>
        private static void StampSyncGeneration(string dbPath, long generation) =>
            WriteSyncMetaValue(dbPath, GenerationKey,
                generation.ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>
        /// جيل النسخة المرفوعة: أكبر من جيل السحابة والأصل يقيناً، ولا يقل عن جيل
        /// المحلي المحجوز. Legacy (كلها null) يبدأ من 1.
        /// </summary>
        private static long NextUploadGeneration(long? localGeneration, long? remoteGeneration, long? ancestorGeneration)
        {
            long candidate = Math.Max((remoteGeneration ?? 0) + 1, (ancestorGeneration ?? 0) + 1);
            return Math.Max(candidate, localGeneration ?? 0);
        }

        /// <summary>
        /// ضمان أن القاعدة الحية تحمل جيلاً محجوزاً أكبر من جيل النسخة المتفق عليها،
        /// حتى تكون تعديلاتها القادمة سليلة مؤكدة. أفضل جهد: الفشل يُسجَّل ولا يُفشل
        /// مزامنة نجحت فعلاً — مسار «محدّثة» القادم يعيد المحاولة.
        /// </summary>
        private static void EnsureLiveReservedGeneration(long agreedGeneration)
        {
            try
            {
                string liveDbPath = ResolveLiveDbPath();
                if (!File.Exists(liveDbPath))
                {
                    return;
                }

                long? liveGeneration = TryReadSyncGeneration(liveDbPath);
                if (liveGeneration == null || liveGeneration.Value <= agreedGeneration)
                {
                    StampSyncGeneration(liveDbPath, agreedGeneration + 1);
                }
            }
            catch (Exception ex)
            {
                LogError($"EnsureLiveReservedGeneration: {ex.Message}");
            }
        }
    }
}
