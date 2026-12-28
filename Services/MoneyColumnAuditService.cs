using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// بوابة سند قبل أي ترحيل يمس أعمدة الفلوس (ليلة مسار
    /// الفلوس 2026-12-26): عدّ الصفوف غير الصالحة في كل أعمدة
    /// الفلوس قبل الترحيل، والترحيل يرفض لو فيه صف مش رقم.
    /// الأعمدة تُكتشف من نموذج EF نفسه (كل خاصية decimal/double
    /// مخزنة — تشمل أعمدة الفلوس الـ53 التي عدّها سند وأي عمود
    /// أُضيف بعدها، فلا قائمة يدوية تتقادم). الصف غير الصالح:
    /// قيمة مخزنة ليست رقمًا (نص لا يُقرأ decimal أو BLOB)، أو
    /// NULL في عمود غير قابل له. قراءة فقط: لا تعديل ولا حذف،
    /// والرفض برسالة عربية بعدّ لكل عمود حتى يُصلح الصف من
    /// مصدره لا يُحوَّل صامتًا لصفر.
    /// </summary>
    public static class MoneyColumnAuditService
    {
        public sealed record MoneyColumn(
            string Table, string Column, bool IsNullable);

        public sealed record InvalidMoneyRows(
            string Table, string Column, long Count);

        public sealed record AuditResult(
            IReadOnlyList<MoneyColumn> Columns,
            IReadOnlyList<InvalidMoneyRows> Invalid)
        {
            public long TotalInvalid => Invalid.Sum(i => i.Count);
            public bool IsClean => TotalInvalid == 0;
        }

        public sealed class InvalidMoneyDataException : Exception
        {
            public AuditResult Result { get; }

            public InvalidMoneyDataException(AuditResult result)
                : base(BuildMessage(result)) => Result = result;

            private static string BuildMessage(AuditResult result) =>
                "توقف تحديث قاعدة البيانات: توجد قيم غير رقمية في " +
                "أعمدة فلوس (" + result.TotalInvalid + " صفًا في " +
                result.Invalid.Count + " عمودًا: " +
                string.Join("، ", result.Invalid.Take(10).Select(
                    i => $"{i.Table}.{i.Column} = {i.Count}")) +
                (result.Invalid.Count > 10 ? "…" : string.Empty) +
                "). لم يُرحَّل شيء ولم تتغير بياناتك؛ أصلح هذه " +
                "القيم من مصدرها ثم أعد التشغيل.";
        }

        /// <summary>أعمدة الفلوس من نموذج EF: decimal/double مخزنة.</summary>
        public static IReadOnlyList<MoneyColumn> DiscoverColumns(
            IModel model)
        {
            var columns = new List<MoneyColumn>();
            foreach (var entity in model.GetEntityTypes())
            {
                string? table = entity.GetTableName();
                if (string.IsNullOrEmpty(table))
                    continue;
                foreach (var property in entity.GetProperties())
                {
                    Type clr = Nullable.GetUnderlyingType(
                        property.ClrType) ?? property.ClrType;
                    if (clr != typeof(decimal) && clr != typeof(double)
                        && clr != typeof(float))
                        continue;
                    string? column = property.GetColumnName();
                    if (string.IsNullOrEmpty(column))
                        continue;
                    columns.Add(new MoneyColumn(
                        table, column, property.IsNullable));
                }
            }
            return columns
                .GroupBy(c => (c.Table, c.Column))
                .Select(g => g.First())
                .OrderBy(c => c.Table).ThenBy(c => c.Column)
                .ToList();
        }

        /// <summary>
        /// عدّ الصفوف غير الصالحة في قاعدة قائمة. جدول/عمود غير
        /// موجود بعد (ترحيل لم يُطبق) يُتخطى: الترحيل نفسه ينشئه
        /// فارغًا فلا صفوف غير صالحة فيه.
        /// </summary>
        public static AuditResult Audit(
            SqliteConnection connection, IModel model)
        {
            var columns = DiscoverColumns(model);
            var existing = ExistingColumns(connection);
            var invalid = new List<InvalidMoneyRows>();
            foreach (var column in columns)
            {
                if (!existing.TryGetValue(column.Table, out var cols)
                    || !cols.Contains(column.Column))
                    continue;
                long count = CountInvalid(connection, column);
                if (count > 0)
                    invalid.Add(new InvalidMoneyRows(
                        column.Table, column.Column, count));
            }
            return new AuditResult(columns, invalid);
        }

        /// <summary>البوابة: ارفض قبل الترحيل عند أي صف غير صالح.</summary>
        public static AuditResult RequireCleanBeforeMigration(
            AppDbContext context)
        {
            // PostgreSQL: أعمدة الفلوس numeric في المخطط نفسه،
            // فقيمة غير رقمية مستحيلة بنيويًا وNULL في غير
            // القابل له مرفوض بالقيد؛ بوابة typeof هذه خاصة
            // بملف SQLite القديم وحده.
            if (context.Database.ProviderName?.Contains(
                    "Npgsql", StringComparison.Ordinal) == true)
                return new AuditResult(
                    DiscoverColumns(context.Model),
                    Array.Empty<InvalidMoneyRows>());
            var connection = (SqliteConnection)context.Database
                .GetDbConnection();
            bool wasOpen = connection.State
                == System.Data.ConnectionState.Open;
            if (!wasOpen)
                connection.Open();
            try
            {
                var result = Audit(connection, context.Model);
                if (!result.IsClean)
                    throw new InvalidMoneyDataException(result);
                return result;
            }
            finally
            {
                if (!wasOpen)
                    connection.Close();
            }
        }

        private static Dictionary<string, HashSet<string>>
            ExistingColumns(SqliteConnection connection)
        {
            var map = new Dictionary<string, HashSet<string>>(
                StringComparer.OrdinalIgnoreCase);
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table'";
            var tables = new List<string>();
            using (var reader = cmd.ExecuteReader())
                while (reader.Read())
                    tables.Add(reader.GetString(0));
            foreach (string table in tables)
            {
                var cols = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                using var pragma = connection.CreateCommand();
                pragma.CommandText =
                    $"PRAGMA table_info({QuoteLiteral(table)})";
                using var reader = pragma.ExecuteReader();
                while (reader.Read())
                    cols.Add(reader.GetString(1));
                map[table] = cols;
            }
            return map;
        }

        private static long CountInvalid(
            SqliteConnection connection, MoneyColumn column)
        {
            // typeof في SQLite يكشف التخزين الفعلي: decimal يُخزن
            // نصًا رقميًا وREAL رقمًا؛ غير الرقمي نص لا يُقرأ أو
            // BLOB. القراءة في الذاكرة بقواعد decimal صارمة حتى
            // لا يمر "1,000" أو "abc" كرقم عند CAST المتساهل.
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                $"SELECT typeof({Quote(column.Column)}), " +
                $"{Quote(column.Column)} FROM {Quote(column.Table)} " +
                $"WHERE {Quote(column.Column)} IS NOT NULL " +
                $"AND typeof({Quote(column.Column)}) NOT IN " +
                "('integer','real')";
            long count = 0;
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    string type = reader.GetString(0);
                    if (type == "blob")
                    {
                        count++;
                        continue;
                    }
                    string text = reader.GetString(1);
                    if (!decimal.TryParse(
                            text,
                            NumberStyles.AllowLeadingSign
                                | NumberStyles.AllowDecimalPoint
                                | NumberStyles.AllowExponent,
                            CultureInfo.InvariantCulture,
                            out _))
                        count++;
                }
            }
            if (!column.IsNullable)
            {
                using var nullCmd = connection.CreateCommand();
                nullCmd.CommandText =
                    $"SELECT COUNT(*) FROM {Quote(column.Table)} " +
                    $"WHERE {Quote(column.Column)} IS NULL";
                count += (long)(nullCmd.ExecuteScalar() ?? 0L);
            }
            return count;
        }

        private static string Quote(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static string QuoteLiteral(string value) =>
            "'" + value.Replace("'", "''") + "'";
    }
}
