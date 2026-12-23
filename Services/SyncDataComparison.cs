using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مقارنة بيانات المستخدم بين الأصل المشترك والنسخة المحلية مع تجاهل
    /// فروق المخطط وحدها (ترحيلات EF عند أول فتح بعد تحديث البرنامج):
    /// جدول جديد فارغ، أو عمود جديد قيمه كلها فارغة/افتراضية، أو ختم جيل
    /// في _SyncMeta — كلها لا تعني أن المستخدم غيّر بيانات على هذا الجهاز.
    /// بهذا لا يبدو الطرفان «متغيرين» لمجرد فتح نسخة أحدث من البرنامج
    /// بينما تقدّمت السحابة بقيود سُجلت من مكان آخر، فيُنزَّل الأحدث
    /// تلقائيًا بدل تعارض يدوي متكرر. أي فرق بيانات حقيقي (صف أُضيف/
    /// حُذف/عُدّل في أعمدة مشتركة، جدول جديد به صفوف، عمود جديد بقيم
    /// غير افتراضية) يُعيد true فيسلك القرار مسار الدمج/الحسم الآمن.
    /// قراءة فقط تمامًا، وفشل المقارنة يُعيد true (فشل آمن: لا تنزيل أعمى).
    /// </summary>
    public static class SyncDataComparison
    {
        private static readonly HashSet<string> ExcludedTables =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "__EFMigrationsHistory", "__EFMigrationsLock", "Notifications",
                "SiteAuditLogs", "AuditEntries", "_SyncMeta", "_MergeConflicts",
                // علامات حالة داخلية يزرعها البرنامج/الترحيل نفسه (علامة
                // زرع القوالب الافتراضية) — كسجل الترحيلات: ظهورها أو
                // تغيّرها وحده ليس تغيير بيانات مستخدم، وإلا بدا الجهاز
                // الذي فتح نسخة أحدث «معدِّلاً» فيتعارض مع سحابة تقدّمت
                "AppMetaEntries"
            };

        public static bool HasUserDataChanges(string ancestorPath, string localPath)
        {
            try
            {
                if (!File.Exists(ancestorPath) || !File.Exists(localPath))
                    return true;

                using var ancestor = OpenReadOnly(ancestorPath);
                using var local = OpenReadOnly(localPath);

                var ancestorTables = GetUserTables(ancestor);
                var localTables = GetUserTables(local);

                foreach (string table in ancestorTables.Union(localTables, StringComparer.OrdinalIgnoreCase))
                {
                    bool inAncestor = ancestorTables.Contains(table);
                    bool inLocal = localTables.Contains(table);

                    // جدول ظهر/اختفى بالترحيل: فارغًا لا يعد تغيير بيانات،
                    // وبصفوف يعني بيانات حقيقية لا تُمحى بتنزيل تلقائي.
                    if (!inAncestor || !inLocal)
                    {
                        long rows = CountRows(inAncestor ? ancestor : local, table);
                        if (rows > 0)
                            return true;
                        continue;
                    }

                    var ancestorColumns = GetColumns(ancestor, table);
                    var localColumns = GetColumns(local, table);
                    var common = ancestorColumns.Keys
                        .Intersect(localColumns.Keys, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (common.Count == 0)
                    {
                        if (CountRows(ancestor, table) > 0 || CountRows(local, table) > 0)
                            return true;
                        continue;
                    }

                    // أعمدة جديدة محليًا بقيم غير افتراضية = بيانات أدخلها
                    // المستخدم في حقول جديدة، لا أثر ترحيل.
                    foreach (string added in localColumns.Keys.Except(
                                 ancestorColumns.Keys, StringComparer.OrdinalIgnoreCase))
                    {
                        if (HasNonDefaultValues(local, table, added, localColumns[added]))
                            return true;
                    }
                    // عمود حُذف بالترحيل وكانت به قيم: لا نفترض أنها بلا قيمة.
                    foreach (string removed in ancestorColumns.Keys.Except(
                                 localColumns.Keys, StringComparer.OrdinalIgnoreCase))
                    {
                        if (HasNonDefaultValues(ancestor, table, removed, ancestorColumns[removed]))
                            return true;
                    }

                    var ancestorRows = LoadRows(ancestor, table, common);
                    var localRows = LoadRows(local, table, common);
                    if (!ancestorRows.SequenceEqual(localRows))
                        return true;
                }

                return false;
            }
            catch
            {
                return true;
            }
        }

        private static SqliteConnection OpenReadOnly(string path)
        {
            var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadOnlyNoPooling(path));
            connection.Open();
            return connection;
        }

        private static HashSet<string> GetUserTables(SqliteConnection connection)
        {
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table' " +
                "AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\';";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string name = reader.GetString(0);
                if (!ExcludedTables.Contains(name))
                    tables.Add(name);
            }
            return tables;
        }

        /// <summary>اسم العمود ← نص قيمته الافتراضية في المخطط (قد يكون null).</summary>
        private static Dictionary<string, string?> GetColumns(SqliteConnection connection, string table)
        {
            var columns = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({Quote(table)});";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                columns[reader.GetString(1)] =
                    reader.IsDBNull(4) ? null : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
            return columns;
        }

        private static long CountRows(SqliteConnection connection, string table)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {Quote(table)};";
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static bool HasNonDefaultValues(
            SqliteConnection connection, string table, string column, string? defaultSql)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT DISTINCT {Quote(column)} FROM {Quote(table)} LIMIT 5;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0))
                    continue;
                string value = SerializeValue(reader.GetValue(0));
                if (!IsDefaultValue(value, defaultSql))
                    return true;
            }
            return false;
        }

        private static bool IsDefaultValue(string serializedValue, string? defaultSql)
        {
            if (string.IsNullOrWhiteSpace(defaultSql))
                return false;
            string d = defaultSql.Trim().Trim('(', ')').Trim();
            // قيم افتراضية شائعة في ترحيلات EF: 0 / 0.0 / '' / نص مقتبس
            if (d is "0" or "0.0" or "FALSE" or "false")
                return serializedValue is "I0;" or "R0;" or "T0:;";
            if (d == "''")
                return serializedValue == "T0:;";
            if (d.Length >= 2 && d[0] == '\'' && d[^1] == '\'')
            {
                string text = d[1..^1].Replace("''", "'");
                return serializedValue == $"T{text.Length}:{text};";
            }
            if (long.TryParse(d, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
                return serializedValue == $"I{n.ToString(CultureInfo.InvariantCulture)};";
            return false;
        }

        /// <summary>صفوف الجدول في الأعمدة المشتركة مرتبة تسلسليًا للمقارنة كمجموعة.</summary>
        private static List<string> LoadRows(
            SqliteConnection connection, string table, IReadOnlyList<string> columns)
        {
            string columnList = string.Join(", ", columns.Select(Quote));
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT {columnList} FROM {Quote(table)};";
            var rows = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var sb = new StringBuilder();
                for (int i = 0; i < columns.Count; i++)
                    sb.Append(reader.IsDBNull(i) ? "N;" : SerializeValue(reader.GetValue(i)));
                rows.Add(sb.ToString());
            }
            rows.Sort(StringComparer.Ordinal);
            return rows;
        }

        private static string SerializeValue(object value) => value switch
        {
            long l => "I" + l.ToString(CultureInfo.InvariantCulture) + ";",
            double d => "R" + BitConverter.DoubleToInt64Bits(d)
                .ToString(CultureInfo.InvariantCulture) + ";",
            string s => $"T{s.Length}:{s};",
            byte[] b => "B" + Convert.ToHexString(b) + ";",
            _ => "T" + (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty) + ";"
        };

        private static string Quote(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }
}
