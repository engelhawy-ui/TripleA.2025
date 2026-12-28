// المطالبات والمخطط وتنفيذ الاستعلام الآمن.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using System.Data.Common;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        private string BuildSystemInstruction()
        {
            // القواعد هنا مرة واحدة فقط — لا تُكرر في نص الطلب
            if (!AppProfile.IsTrial)
                return @"You are an expert PostgreSQL analyst for an Egyptian engineering accounting system.
- If the question can be answered from the database, reply with ONE read-only PostgreSQL SELECT query and nothing else (no explanation, no markdown fences).
- Tables live in schema triplea; search_path is already set. Use only tables and columns in the schema provided. Quote every identifier with double quotes (names are PascalCase).
- Money is numeric, booleans are boolean (use NOT ""Col"" / ""Col"", never =0/=1), dates are timestamp/date: use CURRENT_DATE, date_trunc, to_char. Never use strftime, julianday, CAST AS REAL, or SQLite functions.
- For 'biggest/top/highest' use ORDER BY ... DESC LIMIT. Never return more than 100 rows.
- Prefer readable names (JOIN) over bare IDs.
- Sensitive credential and national-identity columns are unavailable and must never be requested; reply NO_SQL for such requests.
- If the message is a greeting, general chat, or cannot be answered from the data, reply with exactly: NO_SQL
- For Arabic names use LIKE with wildcards when searching text fields.";
            return @"You are an expert SQLite analyst for an Egyptian engineering accounting system.
- If the question can be answered from the database, reply with ONE read-only SQLite SELECT query and nothing else (no explanation, no markdown fences).
- Use only tables and columns in the schema provided. Quote identifiers with double quotes.
- Money/decimal and date columns may be stored as TEXT: use CAST(column AS REAL) when sorting, comparing, or summing.
- For 'biggest/top/highest' use ORDER BY ... DESC LIMIT. Never return more than 100 rows.
- Prefer readable names (JOIN) over bare IDs.
- Sensitive credential and national-identity columns are unavailable and must never be requested; reply NO_SQL for such requests.
- If the message is a greeting, general chat, or cannot be answered from the data, reply with exactly: NO_SQL
- For Arabic names use LIKE with wildcards when searching text fields.";
        }

        private string BuildSqlPrompt(string relevantSchema, string question)
        {
            // سياق مقلص: ملاحظات وأمثلة وسجل حسب موضوع السؤال فقط
            var notes = AiSpeedPolicy.SelectBusinessNotes(BusinessNotes, question);
            var learned = GetRelevantExamples(question);
            var fewShot = AiSpeedPolicy.SelectFewShotExamples(
                AiAccountingNotes.FewShotExamples, question);
            // الأمثلة المولّدة من الثوابت نفسها (AiAccountingNotes)
            // تُلحق دائمًا حتى لو وُجدت أمثلة متعلمة: مثال متعلم
            // قديم بصيغة رصيد متقادمة لا يجوز أن يحل محل التعريف
            // الحالي أو يناقضه؛ عند التعارض المولّدة هي المرجع.
            var examples = string.IsNullOrWhiteSpace(learned)
                ? fewShot
                : $"Learned examples:\n{learned}\n" +
                  $"Authoritative accounting examples (override any conflicting learned example above):\n{fewShot}";
            var history = AiSpeedPolicy.FormatHistory(_history, question);

            var sb = new StringBuilder();
            sb.AppendLine("Business context: " + notes);
            sb.AppendLine();
            sb.AppendLine(AppProfile.IsTrial ? "Database schema (SQLite tables and columns):" : "Database schema (PostgreSQL schema triplea; quote identifiers):");
            sb.AppendLine(relevantSchema);
            if (history.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Recent conversation:");
                sb.AppendLine(history);
            }
            sb.AppendLine();
            sb.AppendLine(examples);
            sb.AppendLine();
            sb.AppendLine("User question (in Arabic): " + question);
            sb.Append("Reply with one SELECT query only, or exactly NO_SQL.");
            return sb.ToString();
        }

        private string BuildAnswerPrompt(
            string question, string sql, string data,
            string? contextPrompt = null)
        {
            return $@"أنت مساعد ذكي متخصص لنظام محاسبة هندسي مصري. حلّل نتيجة الاستعلام التالية إجابةً عن سؤال المستخدم.

السؤال: {question}
{(string.IsNullOrEmpty(contextPrompt) ? string.Empty : "\n" + contextPrompt + "\n")}
النتيجة:
{AiSpeedPolicy.CapDataForPrompt(data)}

التعليمات:
- اعتمد على أرقام النتيجة فقط ولا تخترع بيانات غير موجودة فيها، وإن لم تكفِ للإجابة قل ذلك صراحة.
- أجب بالعربية الفصحى البسيطة باختصار، بنص عادي بدون Markdown، والأرقام المالية مع «ج.م».";
        }

        private string BuildChatPrompt(string question, bool includeExtraction)
        {
            var sb = new StringBuilder();
            sb.AppendLine("أنت مساعد ذكي متخصص لنظام محاسبة هندسي مصري. أجب بالعربية الفصحى البسيطة باختصار ووضوح، بنص عادي بدون Markdown، ولا تكتب استعلامات SQL.");
            // المحادثة الصغيرة لا تحمل ملاحظات المحاسبة كلها؛
            // ما يخص موضوع السؤال فقط عند الحاجة
            if (!IsSmallTalk(question))
                sb.AppendLine(AiSpeedPolicy.SelectBusinessNotes(BusinessNotes, question));
            var history = AiSpeedPolicy.FormatHistory(_history, question);
            if (history.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("المحادثة السابقة:");
                sb.AppendLine(history);
            }
            sb.AppendLine();
            sb.AppendLine("رسالة المستخدم: " + question);
            if (includeExtraction)
            {
                sb.AppendLine(@"
إذا كانت المرفقات تحتوي على مستندات مثل محضر استلام أو كارت وصف أو بطاقة، استخرج البيانات التالية بصيغة JSON فقط بعد إجابتك:
{
  ""اسم_العميل"": """",
  ""رقم_العميل"": """",
  ""العنوان"": """",
  ""رقم_الهاتف"": """",
  ""رقم_البطاقة"": """"
}");
            }
            return sb.ToString();
        }

        private static async Task SetQueryOnlyAsync(
            SqliteConnection connection)
        {
            using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA query_only = ON;";
            await pragma.ExecuteNonQueryAsync();
        }

        private static (DbConnection Connection, AppDbContext? Owner)
            CreateReadConnection()
        {
            if (AppProfile.IsTrial)
                return (new SqliteConnection(
                    SqliteConnectionStrings.ReadOnlyNoPooling(
                        DataMigration.GetDatabasePath())), null);
            var context = AppDbContextFactory.Default.CreateDbContext();
            return (context.Database.GetDbConnection(), context);
        }

        private static async Task BeginReadOnlyAsync(DbConnection connection)
        {
            if (connection is SqliteConnection sqlite)
            {
                await SetQueryOnlyAsync(sqlite);
                return;
            }
            // PostgreSQL إنتاجيًا: معاملة قراءة فقط + مهلة + مخطط
            // triplea، وتُلغى/تُغلق قبل عودة الاتصال للمجمّع.
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "BEGIN TRANSACTION READ ONLY; "
                + "SET LOCAL search_path = triplea, public; "
                + "SET LOCAL statement_timeout = '15s'";
            await cmd.ExecuteNonQueryAsync();
        }

        private static async Task EndReadOnlyAsync(DbConnection connection)
        {
            if (connection is SqliteConnection) return;
            try
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ROLLBACK";
                await cmd.ExecuteNonQueryAsync();
            }
            catch { /* إغلاق السياق يعيد الاتصال نظيفًا */ }
        }

        // ترجمة SQL الجاهز/المخزن بصيغة SQLite إلى PostgreSQL:
        // اقتباس معرفات النموذج، CAST REAL→NUMERIC، دوال التاريخ،
        // ومقارنات boolean الرقمية. النصوص المقتبسة لا تُلمس.
        internal static string TranslateToPostgres(
            string sql, IReadOnlyCollection<string> identifiers,
            IReadOnlyCollection<string> booleanColumns)
        {
            string result = sql;
            result = Regex.Replace(result,
                @"date\(\s*'now'\s*,\s*'localtime'\s*,\s*'\+3 months'\s*\)",
                "(CURRENT_DATE + INTERVAL '3 months')::date",
                RegexOptions.IgnoreCase);
            result = Regex.Replace(result,
                @"date\(\s*'now'\s*,\s*'localtime'\s*\)",
                "CURRENT_DATE", RegexOptions.IgnoreCase);
            result = Regex.Replace(result,
                @"strftime\(\s*'%Y-%m'\s*,\s*'now'\s*,\s*'localtime'\s*\)",
                "to_char(CURRENT_DATE, 'YYYY-MM')",
                RegexOptions.IgnoreCase);
            result = Regex.Replace(result,
                @"strftime\(\s*'%Y-%m'\s*,\s*([A-Za-z_][A-Za-z0-9_.]*)\s*\)",
                "to_char($1, 'YYYY-MM')", RegexOptions.IgnoreCase);
            result = Regex.Replace(result,
                @"\bdate\(\s*([A-Za-z_][A-Za-z0-9_.]*)\s*\)",
                "($1)::date", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"AS\s+REAL\b",
                "AS NUMERIC", RegexOptions.IgnoreCase);
            foreach (string col in booleanColumns.OrderByDescending(c => c.Length))
            {
                result = Regex.Replace(result,
                    $@"\b{Regex.Escape(col)}\s*=\s*0\b",
                    $"NOT \"{col}\"", RegexOptions.IgnoreCase);
                result = Regex.Replace(result,
                    $@"\b{Regex.Escape(col)}\s*=\s*1\b",
                    $"\"{col}\"", RegexOptions.IgnoreCase);
            }
            // اقتباس المعرفات خارج النصوص المفردة والمقتبسة أصلًا
            var parts = Regex.Split(result, @"('(?:[^']|'')*'|""[^""]*"")");
            for (int i = 0; i < parts.Length; i += 2)
            {
                foreach (string id in identifiers.OrderByDescending(x => x.Length))
                    parts[i] = Regex.Replace(parts[i],
                        $@"(?<![A-Za-z0-9_.]){Regex.Escape(id)}(?![A-Za-z0-9_])",
                        $"\"{id}\"", RegexOptions.IgnoreCase);
            }
            return string.Concat(parts);
        }

        private async Task<string> GetSchemaAsync()
        {
            bool canSeePayroll = AiSensitiveDataGuard.CanSeeEmployeePayroll(
                PermissionService.CurrentRole);
            if (_schemaCache != null && _schemaCacheCanSeePayroll == canSeePayroll)
                return _schemaCache;

            // قراءة فقط فعليًا: SQLite تجريبيًا بوضع ReadOnly،
            // وPostgreSQL إنتاجيًا بمعاملة READ ONLY على السيرفر.
            var (conn, owner) = CreateReadConnection();
            using var ownerScope = owner;
            using var connScope = AppProfile.IsTrial ? conn : null;
            await conn.OpenAsync();
            await BeginReadOnlyAsync(conn);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = AppProfile.IsTrial
                ? @"SELECT m.name, p.name, p.type
                                FROM sqlite_master m, pragma_table_info(m.name) p
                                WHERE m.type='table' AND m.name NOT LIKE 'sqlite_%' AND m.name NOT LIKE '\_\_EF%' ESCAPE '\'
                                ORDER BY m.name, p.cid"
                : @"SELECT table_name, column_name, data_type
                                FROM information_schema.columns
                                WHERE table_schema='triplea'
                                  AND table_name NOT LIKE '\_\_EF%' ESCAPE '\'
                                ORDER BY table_name, ordinal_position";
            var tables = new Dictionary<string, List<string>>();
            using (var r = await cmd.ExecuteReaderAsync())
                while (await r.ReadAsync())
                {
                    var t = r.GetString(0);
                    if (!AiSensitiveDataGuard.IsAllowedAiTable(t)) continue;
                    // أعمدة كلمات المرور/الرقم القومي لا تظهر في المخطط أصلاً،
                    // وأعمدة الرواتب/البنكية لا تظهر لغير المدير
                    if (AiSensitiveDataGuard.IsSensitiveColumnForRole(
                            r.GetString(1), PermissionService.CurrentRole)) continue;
                    if (!tables.TryGetValue(t, out var cols)) tables[t] = cols = new List<string>();
                    cols.Add($"{r.GetString(1)} {r.GetString(2)}");
                }

            await EndReadOnlyAsync(conn);
            _schemaCache = string.Join("\n", tables.Select(kv => $"{kv.Key}({string.Join(", ", kv.Value)})"));
            _schemaCacheCanSeePayroll = canSeePayroll;
            return _schemaCache;
        }

        private async Task<(string data, string? error, DataTable? table)> RunQueryAsync(string sql, string question = "")
        {
            try
            {
                // اتصال قراءة فقط فعليًا بثلاث طبقات: وضع فتح
                // ReadOnly (يرفض SQLite أي كتابة ولو تجاوز SQL
                // مولّد حراس النص، ومنه REPLACE INTO وANALYZE)،
                // وquery_only داخل الجلسة، وبلا تجميع حتى لا
                // يعود اتصال query_only إلى مجمّع EF فيعطّل
                // كتابات البرنامج أو يتسرب أثره لغيره.
                var (connection, owner) = CreateReadConnection();
                using var ownerScope = owner;
                using var connScope = AppProfile.IsTrial ? connection : null;
                await connection.OpenAsync();
                await BeginReadOnlyAsync(connection);
                string effectiveSql = sql;
                if (!AppProfile.IsTrial && owner != null)
                {
                    var identifiers = owner.Model.GetEntityTypes()
                        .SelectMany(e => new[] { e.GetTableName() }
                            .Concat(e.GetProperties()
                                .Select(pr => pr.GetColumnName())))
                        .Where(x => !string.IsNullOrEmpty(x))
                        .Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var booleans = owner.Model.GetEntityTypes()
                        .SelectMany(e => e.GetProperties())
                        .Where(pr => pr.ClrType == typeof(bool)
                            || pr.ClrType == typeof(bool?))
                        .Select(pr => pr.GetColumnName())
                        .Where(x => !string.IsNullOrEmpty(x))
                        .Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    effectiveSql = TranslateToPostgres(sql, identifiers, booleans);
                }

                using var command = connection.CreateCommand();
                command.CommandText = effectiveSql;
                command.CommandTimeout = 15;

                using var reader = await command.ExecuteReaderAsync();

                // حارس النتائج: أعمدة حساسة (مثلاً من SELECT *) تُحذف قبل
                // بناء الجدول أو النص المرسل للنموذج.
                var keptIndexes = Enumerable.Range(0, reader.FieldCount)
                    .Where(i => !AiSensitiveDataGuard.IsSensitiveColumnForRole(
                        reader.GetName(i), PermissionService.CurrentRole))
                    .ToList();

                var table = new DataTable();
                foreach (int i in keptIndexes)
                {
                    table.Columns.Add(reader.GetName(i));
                }

                var sb = new StringBuilder();
                var headers = keptIndexes.Select(i => reader.GetName(i)).ToList();
                sb.AppendLine(string.Join(" | ", headers));

                int rows = 0;
                while (await reader.ReadAsync())
                {
                    if (rows >= MaxRows)
                    {
                        sb.AppendLine("... (تم اقتطاع باقي النتائج)");
                        break;
                    }

                    var row = table.NewRow();
                    var values = new List<string>();
                    for (int k = 0; k < keptIndexes.Count; k++)
                    {
                        int i = keptIndexes[k];
                        object rawValue = reader.IsDBNull(i)
                            ? "NULL" : reader.GetValue(i);
                        // ثنائيات لا تخرج أبدًا، ونص خلية واحد
                        // بسقف معلن حتى لا يضخم استعلام واحد
                        // الذاكرة أو ما يُرسل للنموذج
                        var value = rawValue is byte[]
                            ? "[بيانات ثنائية محجوبة]"
                            : Convert.ToString(rawValue,
                                CultureInfo.InvariantCulture)
                              ?? string.Empty;
                        if (value.Length > 4000)
                            value = value[..4000] + "…[مقتطع]";
                        values.Add(value);
                        row[k] = FormatValue(value, question);
                    }
                    table.Rows.Add(row);
                    sb.AppendLine(string.Join(" | ", values));
                    rows++;
                }

                reader.Dispose();
                await EndReadOnlyAsync(connection);
                if (rows == 0) return ("(لا توجد نتائج)", null, table);
                return (sb.ToString(), null, table);
            }
            catch (Exception ex)
            {
                return (null!, ex.Message, null);
            }
        }

        private static string FormatValue(string value, string question)
        {
            if (value == "NULL") return value;

            var isFinancial = ContainsFinancialKeywords(question);

            // الأعداد الصحيحة والأكواد زي ما هي
            if (value.Contains('.') && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d))
                return d.ToString("N2", CultureInfo.InvariantCulture) + (isFinancial ? " ج.م" : "");

            return value;
        }

        private static string CleanSql(string raw)
        {
            var s = (raw ?? "").Trim();
            s = Regex.Replace(s, @"^```(?:sql)?\s*", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*```$", "");
            return s.Trim().TrimEnd(';').Trim();
        }

        private static bool IsSafeSelect(string sql, out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(sql) || !Regex.IsMatch(sql, @"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase))
            {
                reason = "الاستعلام يجب أن يبدأ بـ SELECT أو WITH.";
                return false;
            }
            if (sql.Contains(";"))
            {
                reason = "يُسمح باستعلام واحد فقط بلا فواصل منقوطة.";
                return false;
            }
            if (Regex.IsMatch(sql, @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|ATTACH|DETACH|PRAGMA|VACUUM|REINDEX|ANALYZE|SAVEPOINT)\b|\bREPLACE\s+INTO\b", RegexOptions.IgnoreCase))
            {
                reason = "يُسمح بالاستعلامات للقراءة فقط.";
                return false;
            }

            // منع الاستعلام من جداول حساسة فعلياً
            foreach (var table in SensitiveTables)
            {
                if (Regex.IsMatch(sql, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"الوصول إلى جدول '{table}' غير مسموح من المساعد.";
                    return false;
                }
            }

            // أعمدة كلمات المرور/الرقم القومي وبنية القاعدة الداخلية محظورة
            // حتى لو طُلبت صراحة أو باسم مستعار أو داخل دالة،
            // ورواتب الموظفين وبنكيتهم محظورة لغير المدير.
            if (AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    sql, PermissionService.CurrentRole, out var sensitiveReason))
            {
                reason = sensitiveReason;
                return false;
            }

            return true;
        }
    }
}
