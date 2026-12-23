using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>عدّ ما على هذا الجهاز من تسليم ليس في نسخة السحابة.</summary>
    public sealed record SnagRecoveryCounts(
        int Events, int Reports, int Signatures,
        int ChangeOrderEvents = 0)
    {
        public int Total =>
            Events + Reports + Signatures + ChangeOrderEvents;
        public string ArabicText =>
            $"{Events} حدث تسليم، {Reports} تقرير تسليم محفوظ، " +
            $"{Signatures} مسح توقيع، " +
            $"{ChangeOrderEvents} حدث أمر تغيير";
    }

    /// <summary>
    /// ملف استرجاع تسليم وأوامر تغيير قبل اعتماد نسخة
    /// السحابة صراحةً: أحداث وتقارير ومسوح هذا الجهاز
    /// وأحداث أوامر تغييره بمستنداتها المجمّدة غير الموجودة
    /// في السحابة
    /// تُحفظ ملف JSON بجانب نسخة الأمان، وعدّها ظاهر في تأكيد
    /// المستخدم قبل التنفيذ. بلا أي استيراد: رقم البند عدد
    /// صحيح يتغير بعد الدمج، فإلصاق حدث محلي ببند سحابة قد
    /// يربطه ببند آخر — الاسترجاع يدوي واعٍ من الملف ونسخة
    /// الأمان، لا تلقائي.
    /// </summary>
    public static class SnagRecoveryExport
    {
        /// <summary>سقف ملف الاسترجاع الكامل: 10 ميجابايت.</summary>
        internal const int MaxRecoveryFileBytes = 10 * 1024 * 1024;

        private static readonly string[] Tables =
            { "SiteNoteEvents", "SnagReports", "SnagReportSignatures",
              "ChangeOrderEvents" };

        public static SnagRecoveryCounts Compare(
            string localDbPath, string cloudDbPath)
        {
            var local = ReadIds(localDbPath);
            var cloud = ReadIds(cloudDbPath);
            return new SnagRecoveryCounts(
                CountMissing(local, cloud, Tables[0]),
                CountMissing(local, cloud, Tables[1]),
                CountMissing(local, cloud, Tables[2]),
                CountMissing(local, cloud, Tables[3]));
        }

        private static int CountMissing(
            Dictionary<string, HashSet<string>> local,
            Dictionary<string, HashSet<string>> cloud, string table) =>
            local.TryGetValue(table, out var ids)
                ? ids.Count(id => !cloud.TryGetValue(table, out var c)
                                   || !c.Contains(id))
                : 0;

        /// <summary>
        /// كتابة ملف الاسترجاع بالصفوف المحلية الغائبة عن
        /// السحابة كاملة (PDF/المسح Base64). يعيد العدّ، ولا
        /// يكتب ملفًا إن لم يوجد غائب.
        /// </summary>
        public static SnagRecoveryCounts WriteRecoveryFile(
            string localDbPath, string cloudDbPath, string outputPath)
        {
            var cloud = ReadIds(cloudDbPath);
            var payload = new Dictionary<string, object?>
            {
                ["ExportedAtUtc"] = DateTime.UtcNow.ToString("o"),
                ["MachineName"] = Environment.MachineName,
                ["Note"] = "استرجاع يدوي فقط — لا استيراد تلقائي؛ " +
                           "أرقام البنود قد تختلف عن نسخة السحابة."
            };
            var counts = new int[Tables.Length];
            using var connection = OpenReadOnly(localDbPath);
            for (int t = 0; t < Tables.Length; t++)
            {
                var rows = new List<Dictionary<string, object?>>();
                if (TableExists(connection, Tables[t]))
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = $"SELECT * FROM \"{Tables[t]}\"";
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        string id = Convert.ToString(reader["Id"]) ?? "";
                        if (cloud.TryGetValue(Tables[t], out var ids)
                            && ids.Contains(id))
                            continue;
                        var row = new Dictionary<string, object?>();
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            object value = reader.GetValue(i);
                            // البايتات تبقى بايتات حتى قرار السقف:
                            // لا يُبنى نص Base64 كامل في الذاكرة
                            // قبل معرفة أنه فوق الحد أصلًا
                            row[reader.GetName(i)] =
                                value is DBNull ? null : value;
                        }
                        rows.Add(row);
                    }
                }
                counts[t] = rows.Count;
                payload[Tables[t]] = rows;
            }
            var result = new SnagRecoveryCounts(
                counts[0], counts[1], counts[2], counts[3]);
            if (result.Total > 0)
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(outputPath)!);
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web
                        .JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                // سقف ملف الاسترجاع 10 ميجابايت يُقاس من أطوال
                // Base64 المحسوبة قبل أي تسلسل: فوقه ملخص بلا
                // Base64 (عدّ وبيانات أحداث وتقارير) والمحتوى
                // الكامل في نسخة الأمان، حتى لا يتعطل مخرج
                // الطوارئ وقت الحاجة؛ لا يتوقف الاعتماد إلا لو
                // فشلت كتابة الملخص نفسه. التسلسل مرة واحدة.
                long base64Length = 0;
                foreach (string table in Tables)
                    if (payload[table] is
                        List<Dictionary<string, object?>> rows)
                        foreach (var row in rows)
                            foreach (string blob in
                                     new[] { "PdfBytes", "FileBytes",
                                     "EvidenceBytes",
                                     "DocumentPdfBytes" })
                                if (row.TryGetValue(blob, out var v)
                                    && v is byte[] bytes)
                                    base64Length +=
                                        4L * ((bytes.Length + 2) / 3);
                bool summaryOnly = base64Length > MaxRecoveryFileBytes;
                foreach (string table in Tables)
                    if (payload[table] is
                        List<Dictionary<string, object?>> rows)
                        foreach (var row in rows)
                            foreach (string blob in
                                     new[] { "PdfBytes", "FileBytes",
                                     "EvidenceBytes",
                                     "DocumentPdfBytes" })
                                if (row.TryGetValue(blob, out var v)
                                    && v is byte[] bytes)
                                    row[blob] = summaryOnly
                                        ? $"[محذوف من الملخص: " +
                                          $"{4L * ((bytes.Length + 2) / 3)} " +
                                          "حرف Base64 — المحتوى الكامل " +
                                          "في نسخة الأمان قبل الاعتماد]"
                                        : Convert.ToBase64String(bytes);
                if (summaryOnly)
                {
                    payload["SummaryOnly"] = true;
                    payload["Note"] =
                        "ملخص بلا محتوى Base64 لتجاوز سقف 10 ميجابايت؛ " +
                        "المحتوى الكامل في نسخة الأمان قبل الاعتماد. " +
                        "استرجاع يدوي فقط — لا استيراد تلقائي.";
                }
                File.WriteAllText(outputPath,
                    JsonSerializer.Serialize(payload, options));
            }
            return result;
        }

        private static Dictionary<string, HashSet<string>> ReadIds(
            string dbPath)
        {
            var result = new Dictionary<string, HashSet<string>>();
            if (!File.Exists(dbPath))
                return result;
            using var connection = OpenReadOnly(dbPath);
            foreach (string table in Tables)
            {
                if (!TableExists(connection, table))
                    continue;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT Id FROM \"{table}\"";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    ids.Add(Convert.ToString(reader.GetValue(0)) ?? "");
                result[table] = ids;
            }
            return result;
        }

        private static SqliteConnection OpenReadOnly(string dbPath)
        {
            var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = dbPath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false
                }.ToString());
            connection.Open();
            return connection;
        }

        private static bool TableExists(
            SqliteConnection connection, string table)
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_master " +
                "WHERE type='table' AND name=$name";
            command.Parameters.AddWithValue("$name", table);
            return Convert.ToInt64(command.ExecuteScalar()) > 0;
        }
    }
}
