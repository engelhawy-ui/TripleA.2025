// قراءة المخطط وقيم المقارنة وJSON والاتصالات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class ThreeWayMergeService
    {
        // ---------------------------------------------------------------
        // قراءة المخطط
        // ---------------------------------------------------------------

        private static SchemaSnapshot LoadSchema(SqliteConnection con)
        {
            var snapshot = new SchemaSnapshot();
            var tableSql = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT type, name, tbl_name, sql FROM sqlite_master " +
                    "WHERE sql IS NOT NULL ORDER BY name";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string type = reader.GetString(0);
                    string name = reader.GetString(1);
                    string tblName = reader.GetString(2);
                    string sql = reader.GetString(3);
                    switch (type)
                    {
                        case "table":
                            tableSql[name] = sql;
                            break;
                        case "view":
                            snapshot.Views[name] = sql;
                            break;
                        case "trigger":
                            snapshot.Triggers[name] = (tblName, sql);
                            break;
                    }
                }
            }

            foreach (var (table, sql) in tableSql)
            {
                var meta = new TableMeta
                {
                    Name = table,
                    Sql = sql,
                    WithoutRowId = sql.Contains("WITHOUT ROWID", StringComparison.OrdinalIgnoreCase)
                };

                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA table_xinfo({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        meta.Cols.Add(new ColumnMeta
                        {
                            Name = reader.GetString(1),
                            Type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            NotNull = reader.GetInt64(3) != 0,
                            DefaultSql = reader.IsDBNull(4) ? null : reader.GetString(4),
                            PkOrdinal = (int)reader.GetInt64(5),
                            Generated = reader.GetInt64(6) is 2 or 3
                        });
                    }
                }

                using (var cmd = con.CreateCommand())
                {
                    // foreign_key_list: id, seq, table, from, to, on_update,
                    // on_delete, match — الفعلان جزء من تعريف القيد لا زخرفة
                    cmd.CommandText = $"PRAGMA foreign_key_list({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    var groupSizes = new Dictionary<long, int>();
                    var rawFks = new List<(long Id, int Seq, string RefTable, string From,
                        string? To, string OnUpdate, string OnDelete)>();
                    while (reader.Read())
                    {
                        long id = reader.GetInt64(0);
                        rawFks.Add((
                            id,
                            (int)reader.GetInt64(1),
                            reader.GetString(2),
                            reader.GetString(3),
                            reader.IsDBNull(4) ? null : reader.GetString(4),
                            NormalizeForeignKeyAction(
                                reader.IsDBNull(5) ? null : reader.GetString(5)),
                            NormalizeForeignKeyAction(
                                reader.IsDBNull(6) ? null : reader.GetString(6))));
                        groupSizes[id] = groupSizes.TryGetValue(id, out int count) ? count + 1 : 1;
                    }
                    foreach (var fk in rawFks)
                    {
                        meta.Fks.Add(new ForeignKeyMeta
                        {
                            FromColumn = fk.From,
                            RefTable = fk.RefTable,
                            RefColumn = fk.To,
                            Composite = groupSizes[fk.Id] > 1,
                            GroupKey = table + "#" + fk.Id.ToString(CultureInfo.InvariantCulture),
                            Seq = fk.Seq,
                            OnDelete = fk.OnDelete,
                            OnUpdate = fk.OnUpdate
                        });
                    }
                }

                // فهارس معلنة وقيود UNIQUE: الفريد منها
                // (origin='c' بـunique=1 أو قيد origin='u')
                // يُحفظ بوصفه الكامل — أعمدة وCOLLATE وشرط
                // جزئي — حتى تُحسم تصادمات مفتاحه الطبيعي
                // قبل الكتابة بدل رفض المزامنة كلها عندها
                var indexRows = new List<(
                    string Name, bool Unique, string Origin,
                    bool Partial)>();
                using (var cmd = con.CreateCommand())
                {
                    // index_list: seq, name, unique, origin, partial
                    cmd.CommandText = $"PRAGMA index_list({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        indexRows.Add((
                            reader.GetString(1),
                            reader.GetInt64(2) != 0,
                            reader.GetString(3),
                            reader.FieldCount > 4
                                && !reader.IsDBNull(4)
                                && reader.GetInt64(4) != 0));
                    }
                }
                foreach (var (indexName, unique, origin, partial)
                         in indexRows)
                {
                    string? indexSql = null;
                    if (origin == "c")
                    {
                        using var cmd = con.CreateCommand();
                        cmd.CommandText =
                            "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = @name";
                        cmd.Parameters.AddWithValue("@name", indexName);
                        if (cmd.ExecuteScalar() is string foundSql)
                        {
                            indexSql = foundSql;
                            meta.Indexes[indexName] = foundSql;
                        }
                    }
                    if (!unique || origin == "pk")
                    {
                        continue;
                    }
                    var uniqueMeta = new UniqueIndexMeta
                    {
                        Name = indexName,
                        PredicateSql = partial && indexSql != null
                            ? ExtractIndexPredicate(indexSql)
                            : null
                    };
                    using (var cmd = con.CreateCommand())
                    {
                        // index_xinfo: seqno, cid, name, desc,
                        // coll, key — cid=-2 تعبير و-1 rowid
                        cmd.CommandText =
                            $"PRAGMA index_xinfo({Quote(indexName)})";
                        using var reader = cmd.ExecuteReader();
                        while (reader.Read())
                        {
                            if (reader.FieldCount > 5
                                && !reader.IsDBNull(5)
                                && reader.GetInt64(5) == 0)
                            {
                                continue; // عمود INCLUDE لا مفتاح
                            }
                            long cid = reader.GetInt64(1);
                            if (cid < 0 || reader.IsDBNull(2))
                            {
                                uniqueMeta.HasExpression = true;
                                continue;
                            }
                            uniqueMeta.Columns.Add(reader.GetString(2));
                            uniqueMeta.Collations.Add(
                                reader.FieldCount > 4
                                    && !reader.IsDBNull(4)
                                    ? reader.GetString(4)
                                    : "BINARY");
                        }
                    }
                    if (uniqueMeta.Columns.Count > 0
                        || uniqueMeta.HasExpression)
                    {
                        meta.UniqueIndexes.Add(uniqueMeta);
                    }
                    if (origin == "u"
                        && uniqueMeta.Columns.Count > 0
                        && !uniqueMeta.HasExpression)
                    {
                        meta.UniqueConstraints.Add(
                            new List<string>(uniqueMeta.Columns));
                    }
                }

                // قيود CHECK المعلنة: تُحمل لإعادة الإنشاء
                // بدل رفض الدمج عند اختلاف المخطط عن الأصل
                meta.CheckConstraints.AddRange(
                    ExtractCheckConstraints(sql));

                snapshot.Tables[table] = meta;
            }

            return snapshot;
        }

        /// <summary>
        /// شرط WHERE من نص CREATE INDEX جزئي: ما بعد قوس
        /// قائمة الأعمدة المطابق. null إن لم يوجد شرط
        /// مقروء — عندها يُعامل الفهرس كاملًا في حل
        /// التصادم (أشدّ، فلا يمر تصادم حقيقي صامتًا).
        /// </summary>
        private static string? ExtractIndexPredicate(string indexSql)
        {
            int open = indexSql.IndexOf('(');
            if (open < 0)
            {
                return null;
            }
            int close = MatchingParen(indexSql, open);
            if (close < 0)
            {
                return null;
            }
            string tail = indexSql[(close + 1)..].Trim();
            if (!tail.StartsWith("WHERE", StringComparison.OrdinalIgnoreCase)
                || (tail.Length > 5 && char.IsLetterOrDigit(tail[5])))
            {
                return null;
            }
            string predicate = tail[5..].Trim().TrimEnd(';').Trim();
            return predicate.Length > 0 ? predicate : null;
        }

        /// <summary>
        /// تعابير CHECK(...) من نص CREATE TABLE، عمودية
        /// كانت أو قيد جدول، بمسح واعٍ بالاقتباس حتى لا
        /// تُقرأ كلمة CHECK داخل قيمة نصية قيدًا. التعبير
        /// يُحفظ كما هو ليُعاد إصداره عند إعادة الإنشاء.
        /// </summary>
        private static List<string> ExtractCheckConstraints(string tableSql)
        {
            var checks = new List<string>();
            int i = 0;
            while (i < tableSql.Length)
            {
                char c = tableSql[i];
                if (c is '\'' or '"' or '`' or '[')
                {
                    i = SkipQuoted(tableSql, i);
                    continue;
                }
                if (IsKeywordAt(tableSql, i, "CHECK"))
                {
                    int j = i + "CHECK".Length;
                    while (j < tableSql.Length
                           && char.IsWhiteSpace(tableSql[j]))
                    {
                        j++;
                    }
                    if (j < tableSql.Length && tableSql[j] == '(')
                    {
                        int close = MatchingParen(tableSql, j);
                        if (close > j)
                        {
                            string expr = tableSql[(j + 1)..close].Trim();
                            if (expr.Length > 0
                                && !checks.Contains(expr))
                            {
                                checks.Add(expr);
                            }
                            i = close + 1;
                            continue;
                        }
                    }
                }
                i++;
            }
            return checks;
        }

        private static bool IsKeywordAt(string sql, int index, string keyword)
        {
            if (index + keyword.Length > sql.Length
                || string.Compare(sql, index, keyword, 0,
                       keyword.Length,
                       StringComparison.OrdinalIgnoreCase) != 0)
            {
                return false;
            }
            bool beforeOk = index == 0
                || !(char.IsLetterOrDigit(sql[index - 1])
                     || sql[index - 1] == '_');
            int after = index + keyword.Length;
            bool afterOk = after >= sql.Length
                || !(char.IsLetterOrDigit(sql[after])
                     || sql[after] == '_');
            return beforeOk && afterOk;
        }

        /// <summary>موضع القوس المغلق المطابق، واعٍ بالاقتباس.</summary>
        private static int MatchingParen(string sql, int open)
        {
            int depth = 0;
            int i = open;
            while (i < sql.Length)
            {
                char c = sql[i];
                if (c is '\'' or '"' or '`' or '[')
                {
                    i = SkipQuoted(sql, i);
                    continue;
                }
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
                i++;
            }
            return -1;
        }

        /// <summary>تخطي مقتبس بدءًا من علامته؛ يعيد ما بعد نهايته.</summary>
        private static int SkipQuoted(string sql, int start)
        {
            char quote = sql[start];
            char close = quote == '[' ? ']' : quote;
            int i = start + 1;
            while (i < sql.Length)
            {
                if (sql[i] == close)
                {
                    // اقتباس مضاعف داخل النص هروب لا نهاية
                    if (quote != '[' && i + 1 < sql.Length
                        && sql[i + 1] == quote)
                    {
                        i += 2;
                        continue;
                    }
                    return i + 1;
                }
                i++;
            }
            return sql.Length;
        }

        private static bool TableExists(SqliteConnection con, SqliteTransaction? tx, string name)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
            cmd.Parameters.AddWithValue("@name", name);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }

        private static void EnsureConflictsTable(SqliteConnection con, SqliteTransaction tx)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                $"CREATE TABLE IF NOT EXISTS \"{ConflictsTableName}\" (" +
                "Id INTEGER PRIMARY KEY, " +
                "TableName TEXT, RowKey TEXT, FieldName TEXT, " +
                "BaseValue TEXT, LocalValue TEXT, CloudValue TEXT, " +
                "DetectedUtc TEXT, Resolved INTEGER DEFAULT 0)";
            cmd.ExecuteNonQuery();
        }

        // ---------------------------------------------------------------
        // مقارنة القيم وتحويلها
        // ---------------------------------------------------------------

        internal static bool ValuesEqual(object? a, object? b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;

            if (a is byte[] blobA && b is byte[] blobB)
            {
                return blobA.SequenceEqual(blobB);
            }

            bool aNumeric = a is long or double or float;
            bool bNumeric = b is long or double or float;
            if (aNumeric && bNumeric)
            {
                if (a is long la && b is long lb)
                {
                    return la == lb;
                }
                // عدد صحيح مقابل REAL: لا مرور بـdouble —
                // Convert.ToDouble يساوي 9007199254740993
                // بـ9007199254740992 (فوق 2^53) فيبتلع الدمج
                // تغييرًا حقيقيًا صامتًا. المساواة مضبوطة فقط
                // إن كان العائم عددًا صحيحًا داخل نطاق long
                // ومساويًا له حرفيًا؛ غير ذلك غير متساويين.
                if (a is long li && b is double or float)
                    return FloatingEqualsLong(b, li);
                if (b is long lj && a is double or float)
                    return FloatingEqualsLong(a, lj);
                // double/float معًا: التوسيع float→double
                // مضبوط، والمقارنة الثنائية كما كانت.
                return Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture);
            }

            if (a is string sa && b is string sb)
            {
                return string.Equals(sa, sb, StringComparison.Ordinal);
            }

            return a.Equals(b);
        }

        /// <summary>
        /// مساواة مضبوطة بين قيمة عائمة (REAL من SQLite)
        /// وعدد صحيح: العائم يجب أن يكون منتهيًا وصحيحًا
        /// وداخل نطاق long ومساويًا له بعد التحويل المضبوط.
        /// NaN/اللانهاية/الكسر/خارج النطاق = غير مساوٍ أبدًا.
        /// </summary>
        private static bool FloatingEqualsLong(object floating, long value)
        {
            double d = floating is float f ? f : (double)floating;
            return double.IsFinite(d)
                && d == Math.Truncate(d)
                && d >= -9223372036854775808.0
                && d < 9223372036854775808.0
                && (long)d == value;
        }

        /// <summary>تحويل قيمة إلى نص بثقافة ثابتة لحفظها في جدول التعارضات (BLOB ← base64).</summary>
        internal static string? ValueToText(object? value)
        {
            return value switch
            {
                null => null,
                byte[] blob => Convert.ToBase64String(blob),
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                float f => f.ToString("R", CultureInfo.InvariantCulture),
                long l => l.ToString(CultureInfo.InvariantCulture),
                string s => s,
                _ => Convert.ToString(value, CultureInfo.InvariantCulture)
            };
        }

        /// <summary>لقطة JSON لصف كامل (تُستخدم في تعارضات __ROW__).</summary>
        private static string RowToJson(Dictionary<string, object?> row, List<ColumnMeta> cols)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
            {
                writer.WriteStartObject();
                foreach (var col in cols)
                {
                    writer.WritePropertyName(col.Name);
                    WriteJsonValue(writer, row[col.Name]);
                }
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void WriteJsonValue(Utf8JsonWriter writer, object? value)
        {
            switch (value)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case long l:
                    writer.WriteNumberValue(l);
                    break;
                case double d when double.IsNaN(d) || double.IsInfinity(d):
                    writer.WriteStringValue(d.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case double d:
                    writer.WriteNumberValue(d);
                    break;
                case float f:
                    writer.WriteNumberValue(f);
                    break;
                case string s:
                    writer.WriteStringValue(s);
                    break;
                case byte[] blob:
                    writer.WriteStringValue(Convert.ToBase64String(blob));
                    break;
                case bool boolean:
                    writer.WriteBooleanValue(boolean);
                    break;
                default:
                    writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
            }
        }

        // ---------------------------------------------------------------
        // اتصالات
        // ---------------------------------------------------------------

        private static SqliteConnection OpenReadOnly(string path)
        {
            var con = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(path));
            con.Open();
            return con;
        }

        private static SqliteConnection OpenReadWrite(string path)
        {
            var con = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(path));
            con.Open();
            return con;
        }

        private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static void TryDeleteQuiet(string path)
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
                // تجاهل — التنظيف لا يجب أن يوقف الدمج
            }
        }
    }
}
