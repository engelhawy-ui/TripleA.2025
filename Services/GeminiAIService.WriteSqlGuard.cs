// فحص SQL الكتابة وتحليل WHERE.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        private static string FirstSqlKeyword(string? sql)
        {
            var match = Regex.Match(sql ?? string.Empty, @"^\s*([A-Za-z]+)");
            return match.Success ? match.Groups[1].Value.ToUpperInvariant() : string.Empty;
        }

        /// <summary>
        /// فحص SQL الكتابة قبل أي تنفيذ. الفحوص البنيوية تجري على نص
        /// مُنقّى (بلا تعليقات وبلا محتوى نصوص حرفية) حتى لا يختبئ
        /// WHERE داخل تعليق أو قيمة، ولا تُرفض قيمة تحتوي فاصلة
        /// منقوطة أو كلمة محظورة. UPDATE/DELETE بلا WHERE علوي أو
        /// بشرط تافه (1=1 وأمثاله أو فرع OR تافه) مرفوضان؛ وحد
        /// الصفوف في المعاملة هو الشبكة الأخيرة لأي شرط واسع آخر.
        /// </summary>
        internal static bool IsSafeNonQuery(string sql, out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(sql))
            {
                reason = "الاستعلام فارغ.";
                return false;
            }

            string stripped = StripSqlNoise(sql);

            // السماح بـ INSERT, UPDATE, DELETE
            if (!Regex.IsMatch(stripped, @"^\s*(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase))
            {
                reason = "يُسمح فقط بعمليات INSERT, UPDATE, DELETE.";
                return false;
            }

            // منع عمليات متعددة (الفاصلة داخل قيمة نصية لا تُحسب)
            if (stripped.Contains(";"))
            {
                reason = "يُسمح بعملية واحدة فقط.";
                return false;
            }

            // منع العمليات الخطرة وبنية القاعدة الداخلية
            if (Regex.IsMatch(stripped, @"\b(DROP|ALTER|CREATE|TRUNCATE|VACUUM|REINDEX|ATTACH|DETACH|PRAGMA)\b", RegexOptions.IgnoreCase))
            {
                reason = "عمليات التعديل على الهيكل غير مسموحة.";
                return false;
            }

            // INSERT OR REPLACE يحذف الصف المتعارض ويعيد إدخاله (خطر
            // حذف متسلسل صامت)؛ الإضافة العادية أو التعديل الصريح فقط.
            if (Regex.IsMatch(stripped, @"^\s*INSERT\s+OR\s+REPLACE\b", RegexOptions.IgnoreCase))
            {
                reason = "عملية INSERT OR REPLACE غير مسموحة من المساعد الذكي.";
                return false;
            }

            // RETURNING يجعل عدد الصفوف المتأثرة غير معروف لحدّ المعاملة
            if (Regex.IsMatch(stripped, @"\bRETURNING\b", RegexOptions.IgnoreCase))
            {
                reason = "عبارة RETURNING غير مسموحة في كتابة المساعد الذكي.";
                return false;
            }

            // منع التعديل على جداول حساسة (نفس قائمة الحظر المستخدمة في مسار القراءة IsSafeSelect)
            foreach (var table in SensitiveTables)
            {
                if (Regex.IsMatch(stripped, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"غير مسموح بالتعديل على جدول '{table}'.";
                    return false;
                }
            }

            // جداول الحركات والمرايا: الكتابة من شاشاتها/خدماتها فقط
            foreach (var table in WriteProtectedTables)
            {
                if (Regex.IsMatch(stripped, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"غير مسموح بالتعديل على جدول '{table}' من المحادثة — جداول الحركات ومراياها تُدار من شاشات البرنامج المختصة فقط حتى لا تنفصل الأرصدة عن مراياها.";
                    return false;
                }
            }

            // لا كتابة ولا قراءة ضمنية لأعمدة كلمات المرور/الرقم القومي عبر AI،
            // ولا رواتب/بنكية لغير المدير
            if (AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    stripped, PermissionService.CurrentRole, out var sensitiveReason))
            {
                reason = sensitiveReason;
                return false;
            }

            // هوية الصف لا تُكتب من المساعد: تغيير Id/rowid
            // يكسر الروابط، وSyncId محجوب أصلًا في الحارس
            // الحساس. القراءة في WHERE تبقى مشروعة.
            if (Regex.IsMatch(stripped,
                    @"(?i)\bSET\s+(?:[A-Za-z_][A-Za-z0-9_]*\s*\.\s*)?(Id|rowid)\s*=",
                    RegexOptions.IgnoreCase)
                || Regex.IsMatch(stripped,
                    @"(?i),\s*(?:[A-Za-z_][A-Za-z0-9_]*\s*\.\s*)?(Id|rowid)\s*=",
                    RegexOptions.IgnoreCase)
                || Regex.IsMatch(stripped,
                    @"(?i)^\s*INSERT\s+(?:OR\s+\w+\s+)?INTO\s+(?:[A-Za-z_][A-Za-z0-9_]*\s*\.\s*)?[A-Za-z_][A-Za-z0-9_]*\s*\([^)]*\b(Id|rowid)\b",
                    RegexOptions.IgnoreCase))
            {
                reason = "كتابة هوية الصف (Id) غير مسموحة من المساعد الذكي؛ الهوية تولّدها قاعدة البيانات.";
                return false;
            }
            // INSERT بلا قائمة أعمدة صريحة يكتب الهوية
            // والأعمدة الحساسة موضعيًا بلا تسميتها
            if (Regex.IsMatch(stripped, @"^\s*INSERT\b",
                    RegexOptions.IgnoreCase)
                && !Regex.IsMatch(stripped,
                    @"(?i)^\s*INSERT\s+(?:OR\s+\w+\s+)?INTO\s+(?:[A-Za-z_][A-Za-z0-9_]*\s*\.\s*)?[A-Za-z_][A-Za-z0-9_]*\s*\(",
                    RegexOptions.IgnoreCase))
            {
                reason = "إضافة المساعد الذكي يجب أن تسمي الأعمدة صراحة بين قوسين بعد اسم الجدول.";
                return false;
            }

            // UPDATE وDELETE: شرط WHERE علوي حقيقي غير تافه إلزامي.
            // WHERE داخل استعلام فرعي أو تعليق أو قيمة لا يكفي.
            if (Regex.IsMatch(stripped, @"^\s*(UPDATE|DELETE)\b", RegexOptions.IgnoreCase))
            {
                string? whereClause = ExtractTopLevelWhereClause(stripped);
                if (whereClause == null)
                {
                    reason = "عمليات UPDATE و DELETE تتطلب وجود شرط WHERE يحدد الصفوف المقصودة.";
                    return false;
                }
                if (IsTrivialWhereClause(whereClause))
                {
                    reason = "شرط WHERE تافه (يطابق كل الصفوف تقريبًا مثل 1=1) غير مسموح في كتابة المساعد الذكي؛ حدّد الصفوف بشرط انتقائي صريح.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// تنقية SQL للفحص البنيوي: حذف التعليقات، إفراغ النصوص
        /// الحرفية إلى '' (مع إبقاء نمط LIKE البري كله %/_ كما هو
        /// حتى يُكشف كشرط تافه)، وفك اقتباس أسماء الجداول/الأعمدة
        /// حتى لا يختبئ اسم محظور داخل "…" أو […] أو `…`.
        /// </summary>
        internal static string StripSqlNoise(string sql)
        {
            var sb = new StringBuilder(sql.Length);
            int i = 0;
            while (i < sql.Length)
            {
                char c = sql[i];

                // تعليق سطر -- حتى نهاية السطر
                if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    while (i < sql.Length && sql[i] != '\n') i++;
                    sb.Append(' ');
                    continue;
                }
                // تعليق كتلة /* ... */
                if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/')) i++;
                    i = Math.Min(sql.Length, i + 2);
                    sb.Append(' ');
                    continue;
                }
                // نص حرفي '...' (مع '' مهربّة)
                if (c == '\'')
                {
                    int start = i;
                    i++;
                    var content = new StringBuilder();
                    while (i < sql.Length)
                    {
                        if (sql[i] == '\'')
                        {
                            if (i + 1 < sql.Length && sql[i + 1] == '\'')
                            {
                                content.Append('\'');
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        content.Append(sql[i]);
                        i++;
                    }
                    string literal = content.ToString();
                    bool wildcardOnly = literal.Length > 0
                        && literal.All(ch => ch == '%' || ch == '_');
                    sb.Append(wildcardOnly ? sql.Substring(start, i - start) : "''");
                    continue;
                }
                // اسم مقتبس "..." أو `...` أو [...]: يبقى الاسم مكشوفًا
                if (c == '"' || c == '`' || c == '[')
                {
                    char close = c == '[' ? ']' : c;
                    i++;
                    sb.Append(' ');
                    while (i < sql.Length && sql[i] != close)
                    {
                        sb.Append(sql[i]);
                        i++;
                    }
                    if (i < sql.Length) i++;
                    sb.Append(' ');
                    continue;
                }

                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>
        /// نص شرط WHERE العلوي (عمق أقواس صفر) أو null إن غاب.
        /// يُقتطع ما بعد ORDER BY/LIMIT العلويين حتى لا يفسدا فحص
        /// التفاهة (WHERE 1=1 LIMIT 5 ما زال تافهًا).
        /// </summary>
        internal static string? ExtractTopLevelWhereClause(string strippedSql)
        {
            int whereEnd = FindTopLevelKeywordEnd(strippedSql, "WHERE", 0);
            if (whereEnd < 0) return null;

            string clause = strippedSql.Substring(whereEnd);
            foreach (string tail in new[] { "ORDER", "LIMIT" })
            {
                int tailStart = FindTopLevelKeywordStart(clause, tail, 0);
                if (tailStart >= 0)
                    clause = clause.Substring(0, tailStart);
            }
            return clause.Trim();
        }

        private static int FindTopLevelKeywordStart(string text, string keyword, int from)
        {
            int depth = 0;
            for (int i = from; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
                else if (depth == 0 && IsKeywordAt(text, i, keyword))
                    return i;
            }
            return -1;
        }

        private static int FindTopLevelKeywordEnd(string text, string keyword, int from)
        {
            int start = FindTopLevelKeywordStart(text, keyword, from);
            return start < 0 ? -1 : start + keyword.Length;
        }

        private static bool IsKeywordAt(string text, int index, string keyword)
        {
            if (index + keyword.Length > text.Length) return false;
            if (string.Compare(text, index, keyword, 0, keyword.Length,
                    StringComparison.OrdinalIgnoreCase) != 0)
                return false;
            bool beforeOk = index == 0
                || !(char.IsLetterOrDigit(text[index - 1]) || text[index - 1] == '_');
            int after = index + keyword.Length;
            bool afterOk = after >= text.Length
                || !(char.IsLetterOrDigit(text[after]) || text[after] == '_');
            return beforeOk && afterOk;
        }

        /// <summary>تقسيم شرط على كلمة ربط علوية (OR/AND) دون ما داخل الأقواس.</summary>
        private static List<string> SplitTopLevel(string text, string keyword)
        {
            var parts = new List<string>();
            int depth = 0;
            int partStart = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
                else if (depth == 0 && IsKeywordAt(text, i, keyword))
                {
                    parts.Add(text.Substring(partStart, i - partStart));
                    i += keyword.Length - 1;
                    partStart = i + 1;
                }
            }
            parts.Add(text.Substring(partStart));
            return parts;
        }

        private static string StripOuterParens(string text)
        {
            string t = text.Trim();
            while (t.Length >= 2 && t[0] == '(' && t[t.Length - 1] == ')')
            {
                int depth = 0;
                bool wrapsAll = true;
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i] == '(') depth++;
                    else if (t[i] == ')')
                    {
                        depth--;
                        if (depth == 0 && i < t.Length - 1)
                        {
                            wrapsAll = false;
                            break;
                        }
                    }
                }
                if (!wrapsAll) break;
                t = t.Substring(1, t.Length - 2).Trim();
            }
            return t;
        }

        /// <summary>
        /// هل شرط WHERE تافه انتقائيًا؟ أي فرع OR علوي تافه يجعل
        /// الشرط كله يطابق كل الصفوف. ما لا يُكشف هنا (شرط واسع
        /// بصيغة غير معروفة) يمسكه حد الصفوف مع التراجع في المعاملة.
        /// </summary>
        internal static bool IsTrivialWhereClause(string whereClause)
        {
            string clause = StripOuterParens(whereClause ?? string.Empty);
            if (clause.Length == 0) return true;
            return SplitTopLevel(clause, "OR").Any(IsTrivialCondition);
        }

        private static bool IsTrivialCondition(string condition)
        {
            string c = StripOuterParens(condition ?? string.Empty);
            if (c.Length == 0) return true;

            // AND علوي: تافه فقط إن كانت كل أجزائه تافهة
            // (Id=5 AND 1=1 يبقى انتقائيًا ومسموحًا).
            var andParts = SplitTopLevel(c, "AND");
            if (andParts.Count > 1)
                return andParts.All(IsTrivialCondition);

            string compact = Regex.Replace(c, @"\s+", string.Empty)
                .ToUpperInvariant();

            if (compact is "1" or "TRUE" or "NOTFALSE" or "NOT0")
                return true;

            // مقارنة ثابت بثابت: 1=1، 2>1، 1<>0، ''='' (النصوص مُفرغة)
            var constant = Regex.Match(compact,
                @"^(\d+(?:\.\d+)?|'')(=|<>|!=|>=|<=|>|<)(\d+(?:\.\d+)?|'')$");
            if (constant.Success)
                return EvaluateConstantComparison(
                    constant.Groups[1].Value, constant.Groups[2].Value,
                    constant.Groups[3].Value);

            // العمود بنفسه: Id=Id أو Id>=Id أو Id<=Id
            if (Regex.IsMatch(compact,
                    @"^([A-Z_][A-Z0-9_]*(?:\.[A-Z_][A-Z0-9_]*)?)(=|>=|<=)\1$"))
                return true;

            // عمود IS NOT NULL وحده: المفتاح لا يكون NULL أصلًا
            if (Regex.IsMatch(compact,
                    @"^[A-Z_][A-Z0-9_]*(?:\.[A-Z_][A-Z0-9_]*)?ISNOTNULL$"))
                return true;

            // LIKE بنمط بري فيه % يطابق كل قيمة غير NULL
            var like = Regex.Match(compact,
                @"^[A-Z_][A-Z0-9_]*(?:\.[A-Z_][A-Z0-9_]*)?LIKE'([%_]+)'$");
            if (like.Success && like.Groups[1].Value.Contains('%'))
                return true;

            return false;
        }

        private static bool EvaluateConstantComparison(string left, string op, string right)
        {
            int comparison;
            if (left == "''" && right == "''")
            {
                comparison = 0;
            }
            else if (decimal.TryParse(left, NumberStyles.Number,
                         CultureInfo.InvariantCulture, out decimal l)
                     && decimal.TryParse(right, NumberStyles.Number,
                         CultureInfo.InvariantCulture, out decimal r))
            {
                comparison = l.CompareTo(r);
            }
            else
            {
                return false;
            }

            return op switch
            {
                "=" => comparison == 0,
                "<>" or "!=" => comparison != 0,
                ">" => comparison > 0,
                "<" => comparison < 0,
                ">=" => comparison >= 0,
                "<=" => comparison <= 0,
                _ => false
            };
        }
    }
}
