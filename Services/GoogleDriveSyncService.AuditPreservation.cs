// حفظ أسطر التدقيق المحلية قبل الاستبدال.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        /// <summary>نتيجة حفظ أسطر التدقيق المحلية قبل استبدال القاعدة (إصلاح 7).</summary>
        internal sealed record AuditPreservationResult(
            int Preserved, bool RotationNeeded, string? Warning,
            string? Conflict);

        private static readonly string[] AuditEntryColumns =
        {
            "Id", "DeviceId", "SegmentId", "Sequence", "PrevHash",
            "Hash", "OccurredAtUtc", "LocalOffsetMinutes",
            "CorrelationId", "ActorUsername", "ActorRole",
            "ActorUserKey", "ActorType", "MachineName", "EntityType",
            "TableName", "EntityKey", "Action", "Summary",
            "ChangesJson", "Reason"
        };

        /// <summary>
        /// اتحاد أسطر AuditEntries المحلية داخل النسخة
        /// المرحّلة قبل أن تحل محل المحلية: سطر محلي لم
        /// يصل السحابة بعد لا يضيع باعتماد نسختها، ولا
        /// يُعاد استعمال تسلسله. تعذّر القراءة/غياب الجدول
        /// في المرحّلة (مخطط أقدم) لا يوقف الاعتماد لكنه
        /// يطلب تدوير مقطع ويُعلن أن الأسطر بقيت في نسخة
        /// الأمان وحدها. نفس GUID بمحتوى مختلف تعارض
        /// صريح يوقف الاستبدال (حجر عند المستدعي).
        /// </summary>
        internal static AuditPreservationResult PreserveLocalAuditEntries(
            string liveDbPath, string pendingPath)
        {
            if (!File.Exists(liveDbPath))
                return new AuditPreservationResult(0, false, null, null);

            List<object?[]> localRows;
            try
            {
                using var live = new SqliteConnection(
                    SqliteConnectionStrings.ReadOnlyNoPooling(liveDbPath));
                live.Open();
                if (!TableExists(live, "AuditEntries"))
                    return new AuditPreservationResult(0, false, null, null);
                if (!HasAllAuditColumns(live))
                    return new AuditPreservationResult(0, true,
                        "جدول تدقيق البيانات المحلي ناقص الأعمدة فتعذر " +
                        "حفظ أسطره بالاتحاد؛ بقيت في نسخة الأمان.",
                        null);
                localRows = ReadAuditRows(live);
            }
            catch (Exception ex)
            {
                return new AuditPreservationResult(0, true,
                    "تعذر قراءة أسطر تدقيق البيانات المحلية قبل " +
                    $"اعتماد نسخة السحابة ({ex.Message})؛ بقيت في " +
                    "نسخة الأمان إن أمكن أخذها.",
                    null);
            }
            if (localRows.Count == 0)
                return new AuditPreservationResult(0, false, null, null);

            try
            {
                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = pendingPath,
                    Pooling = false
                };
                using var pending = new SqliteConnection(
                    builder.ConnectionString);
                pending.Open();
                if (!TableExists(pending, "AuditEntries")
                    || !HasAllAuditColumns(pending))
                {
                    return new AuditPreservationResult(0, true,
                        $"نسخة السحابة بمخطط أقدم بلا جدول تدقيق " +
                        $"بيانات كامل، فلم تُحفظ {localRows.Count} " +
                        "سطر تدقيق محلي فيها؛ بقيت في نسخة الأمان " +
                        "قبل الاستبدال.",
                        null);
                }
                var pendingById = ReadAuditRows(pending)
                    .ToDictionary(r => Convert.ToString(r[0]) ?? string.Empty);
                var missing = new List<object?[]>();
                foreach (var row in localRows)
                {
                    string id = Convert.ToString(row[0]) ?? string.Empty;
                    if (!pendingById.TryGetValue(id, out var existing))
                    {
                        missing.Add(row);
                        continue;
                    }
                    for (int i = 0; i < AuditEntryColumns.Length; i++)
                    {
                        string? a = row[i]?.ToString();
                        string? b = existing[i]?.ToString();
                        if (!string.Equals(a, b, StringComparison.Ordinal))
                        {
                            return new AuditPreservationResult(0, true,
                                null,
                                "سطر سجل تدقيق محلي بنفس المعرّف " +
                                "ومحتوى مختلف عن نسخة السحابة — " +
                                "تفرّع أو عبث، فلم يُستبدل شيء.");
                        }
                    }
                }
                if (missing.Count == 0)
                    return new AuditPreservationResult(0, false, null, null);

                using var transaction = pending.BeginTransaction();
                string columns = string.Join(", ",
                    AuditEntryColumns.Select(c => $"\"{c}\""));
                string parameters = string.Join(", ",
                    AuditEntryColumns.Select((_, i) => $"$p{i}"));
                foreach (var row in missing)
                {
                    using var insert = pending.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText =
                        $"INSERT INTO \"AuditEntries\" ({columns}) " +
                        $"VALUES ({parameters});";
                    for (int i = 0; i < row.Length; i++)
                        insert.Parameters.AddWithValue(
                            $"$p{i}", row[i] ?? DBNull.Value);
                    insert.ExecuteNonQuery();
                }
                transaction.Commit();
                // إفراغ WAL المرحّل حتى لا يبقى محتوى خارج ملفه
                using (var checkpoint = pending.CreateCommand())
                {
                    checkpoint.CommandText =
                        "PRAGMA wal_checkpoint(TRUNCATE);";
                    checkpoint.ExecuteNonQuery();
                }
                pending.Close();
                TryDeleteFile(pendingPath + "-wal");
                TryDeleteFile(pendingPath + "-shm");
                return new AuditPreservationResult(
                    missing.Count, true, null, null);
            }
            catch (Exception ex)
            {
                return new AuditPreservationResult(0, true,
                    "تعذر حفظ أسطر تدقيق البيانات المحلية داخل " +
                    $"نسخة السحابة ({ex.Message})؛ بقيت في نسخة " +
                    "الأمان قبل الاستبدال.",
                    null);
            }
        }

        private static bool TableExists(
            SqliteConnection connection, string table)
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_master " +
                "WHERE type='table' AND name=$name;";
            command.Parameters.AddWithValue("$name", table);
            return Convert.ToInt64(command.ExecuteScalar()) > 0;
        }

        private static bool HasAllAuditColumns(SqliteConnection connection)
        {
            var columns = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(\"AuditEntries\");";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
            return AuditEntryColumns.All(columns.Contains);
        }

        private static List<object?[]> ReadAuditRows(
            SqliteConnection connection)
        {
            var rows = new List<object?[]>();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT " + string.Join(", ",
                    AuditEntryColumns.Select(c => $"\"{c}\"")) +
                " FROM \"AuditEntries\";";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new object?[AuditEntryColumns.Length];
                for (int i = 0; i < row.Length; i++)
                    row[i] = reader.IsDBNull(i)
                        ? null
                        : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>حذف الملف المُرحّل وملفيه الجانبيين (-wal/-shm) معاً — ترك الجانبيين وحدهما كان يحدث قبل fix5.</summary>
        private static void DeleteStagedFiles()
        {
            TryDeleteFile(PendingDownloadPath);
            TryDeleteFile(PendingDownloadPath + "-wal");
            TryDeleteFile(PendingDownloadPath + "-shm");
        }

        /// <summary>سجل خطوات تطبيق التنزيلات المُرحّلة — ملف مستقل حتى لا تضيع وسط أخطاء المزامنة.</summary>
        private static void LogApply(string message) =>
            // سجل تشخيصي واحد مدوّر (بند 20) بدل sync-apply.log منفصل
            RotatingLogService.WriteInfo("SyncApply", message);
    }
}
