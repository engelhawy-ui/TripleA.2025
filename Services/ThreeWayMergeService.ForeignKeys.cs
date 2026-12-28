// قيود المفاتيح الخارجية وقراءة الصفوف.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class ThreeWayMergeService
    {
        /// <summary>قيود FK مجمّعة: كل قيد قائمة أجزائه مرتبة بـ Seq (مركب أو مفرد).</summary>
        private static List<List<ForeignKeyMeta>> GroupForeignKeys(List<ForeignKeyMeta> fks)
        {
            var groups = new List<List<ForeignKeyMeta>>();
            var byKey = new Dictionary<string, List<ForeignKeyMeta>>(StringComparer.Ordinal);
            foreach (var fk in fks)
            {
                if (!byKey.TryGetValue(fk.GroupKey, out var group))
                {
                    group = new List<ForeignKeyMeta>();
                    byKey[fk.GroupKey] = group;
                    groups.Add(group);
                }
                group.Add(fk);
            }
            foreach (var group in groups)
            {
                group.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            }
            return groups;
        }

        /// <summary>هوية قيد FK: أعمدته مرتبة وجدول هدفه وأعمدته، بلا فعل.</summary>
        private static string ForeignKeyIdentity(List<ForeignKeyMeta> group) =>
            string.Join(",", group.Select(f => f.FromColumn.ToUpperInvariant()))
            + "->" + group[0].RefTable.ToUpperInvariant()
            + "(" + string.Join(",", group.Select(
                f => (f.RefColumn ?? string.Empty).ToUpperInvariant())) + ")";

        /// <summary>بصمات قيود FK بهويتها وفعليها — لمقارنة الاتحاد بالأصل.</summary>
        private static HashSet<string> ForeignKeySignatures(List<ForeignKeyMeta> fks) =>
            GroupForeignKeys(fks)
                .Select(g => ForeignKeyIdentity(g)
                             + "|" + g[0].OnDelete + "|" + g[0].OnUpdate)
                .ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// مفاتيح خارجية الاتحاد من النسخ الثلاث: القيد الموجود في أي نسخة
        /// يبقى (اتحاد لا حذف صامت)، وفعله يُدمج ثلاثياً كقيمة بيانات:
        /// جانب واحد غيّره عن الأصل (ترحيل CASCADE ← RESTRICT) يُعتمد
        /// تغييره، والجانبان على قيمة واحدة تُعتمد، وجانبان غيّراه لقيمتين
        /// مختلفتين (أو أضافا القيد نفسه بفعلين مختلفين بلا أصل) يُعتمد
        /// الأكثر تقييداً — RESTRICT ثم NO ACTION ثم SET NULL ثم SET DEFAULT
        /// ثم CASCADE — مع تحذير صريح، فلا يُختار فعل يمسح صفوفاً أو يفك
        /// رابطها تخميناً. غياب القيد أو الجدول في جانب = لا رأي لذلك
        /// الجانب، لا حذف للقيد.
        /// </summary>
        private static List<ForeignKeyMeta> UnionForeignKeys(
            string tableName, TableMeta? baseMeta, TableMeta? localMeta,
            TableMeta? cloudMeta, List<string> warnings)
        {
            var sides = new[] { baseMeta, localMeta, cloudMeta };
            var groupsBySide = sides
                .Select(m => m == null
                    ? new Dictionary<string, List<ForeignKeyMeta>>(StringComparer.Ordinal)
                    : GroupForeignKeys(m.Fks).ToDictionary(
                        ForeignKeyIdentity, g => g, StringComparer.Ordinal))
                .ToList();

            var identities = new List<string>();
            foreach (var sideGroups in groupsBySide)
            {
                foreach (string identity in sideGroups.Keys)
                {
                    if (!identities.Contains(identity))
                    {
                        identities.Add(identity);
                    }
                }
            }

            var union = new List<ForeignKeyMeta>();
            foreach (string identity in identities)
            {
                var present = groupsBySide
                    .Select(d => d.TryGetValue(identity, out var g) ? g : null)
                    .ToList();
                // قالب الأسماء من أول نسخة تملك القيد (الأصل ثم المحلي ثم السحابي)
                var template = present.First(g => g != null)!;
                string description =
                    $"«{tableName}.{string.Join(", ", template.Select(f => f.FromColumn))}»" +
                    $" ← «{template[0].RefTable}»";
                string onDelete = ResolveForeignKeyAction(
                    present.Select(g => g?[0].OnDelete).ToList(),
                    description, "ON DELETE", warnings);
                string onUpdate = ResolveForeignKeyAction(
                    present.Select(g => g?[0].OnUpdate).ToList(),
                    description, "ON UPDATE", warnings);

                foreach (var part in template)
                {
                    union.Add(new ForeignKeyMeta
                    {
                        FromColumn = part.FromColumn,
                        RefTable = part.RefTable,
                        RefColumn = part.RefColumn,
                        Composite = template.Count > 1,
                        GroupKey = "union#" + identity,
                        Seq = part.Seq,
                        OnDelete = onDelete,
                        OnUpdate = onUpdate
                    });
                }
            }
            return union;
        }

        /// <summary>
        /// فعل FK واحد مدموج ثلاثياً من [الأصل، المحلي، السحابي]؛ null =
        /// القيد غائب في تلك النسخة فلا رأي لها. تغيّر الفعل عن الأصل
        /// باعتماد جانب واحد يُسجَّل تحذيراً (قرار مخطط لا يمر صامتاً)،
        /// وتعارض الجانبين يُحسم بالأكثر تقييداً مع تحذير صريح.
        /// </summary>
        private static string ResolveForeignKeyAction(
            List<string?> actions, string description, string kind,
            List<string> warnings)
        {
            string? baseAction = actions[0];
            string? localAction = actions[1];
            string? cloudAction = actions[2];

            string resolved;
            if (localAction != null && cloudAction != null
                && !string.Equals(localAction, cloudAction, StringComparison.Ordinal))
            {
                if (baseAction != null
                    && string.Equals(localAction, baseAction, StringComparison.Ordinal))
                {
                    resolved = cloudAction;
                }
                else if (baseAction != null
                         && string.Equals(cloudAction, baseAction, StringComparison.Ordinal))
                {
                    resolved = localAction;
                }
                else
                {
                    resolved = ForeignKeyActionRank(localAction)
                               >= ForeignKeyActionRank(cloudAction)
                        ? localAction
                        : cloudAction;
                    warnings.Add(
                        $"قيد المفتاح الخارجي {description} معرّف بـ {kind} مختلف بين النسختين " +
                        $"({localAction} محلياً و{cloudAction} سحابياً" +
                        (baseAction != null ? $" والأصل {baseAction}" : " وبلا أصل مشترك") +
                        $")؛ اعتُمد الأكثر تقييداً {resolved} في الناتج حتى لا تُحذف صفوف " +
                        "أو تُفك روابطها تخميناً، وراجع القيد بعد تحديث الجهازين لنفس الإصدار.");
                    return resolved;
                }
            }
            else
            {
                resolved = localAction ?? cloudAction ?? baseAction ?? "NO ACTION";
            }

            if (baseAction != null
                && !string.Equals(resolved, baseAction, StringComparison.Ordinal))
            {
                warnings.Add(
                    $"قيد المفتاح الخارجي {description} تغيّر {kind} فيه من {baseAction} " +
                    $"في الأصل إلى {resolved} في إحدى النسخ (ترحيل)؛ اعتُمد {resolved} " +
                    "في الناتج وأُعيد إنشاء الجدول به حتى لا يضيع الترحيل بصمت.");
            }
            return resolved;
        }

        /// <summary>فعل FK بصيغة موحدة للمقارنة والكتابة (فارغ = NO ACTION).</summary>
        private static string NormalizeForeignKeyAction(string? action) =>
            string.IsNullOrWhiteSpace(action)
                ? "NO ACTION"
                : action.Trim().ToUpperInvariant();

        /// <summary>ترتيب تقييد أفعال FK: الأعلى يحفظ الصفوف والروابط أكثر.</summary>
        private static int ForeignKeyActionRank(string action) => action switch
        {
            "RESTRICT" => 5,
            "NO ACTION" => 4,
            "SET NULL" => 3,
            "SET DEFAULT" => 2,
            "CASCADE" => 1,
            _ => 0
        };

        // ---------------------------------------------------------------
        // قراءة الصفوف بالأسماء (لا موضعياً أبداً)
        // ---------------------------------------------------------------

        /// <summary>
        /// صفوف جدول من نسخة واحدة مفهرسة بمفتاحها المسلسل، أو null إن غاب الجدول
        /// عن تلك النسخة. الأعمدة تُختار بالاسم من مخطط الاتحاد؛ عمود غائب في هذه
        /// النسخة يُملأ بقيمته الافتراضية المعلنة (كما فعلت الترقية بصفوفها) أو NULL.
        /// </summary>
        private static Dictionary<string, List<Dictionary<string, object?>>>? LoadRows(
            SqliteConnection con, UnionTable table, TableMeta? sideMeta, string sideName)
        {
            if (sideMeta == null)
            {
                return null;
            }

            var presentCols = table.Cols
                .Where(c => sideMeta.FindColumn(c.Name) != null)
                .Select(c => c.Name)
                .ToList();
            string colList = string.Join(", ", presentCols.Select(Quote));

            var rows = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.Ordinal);
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT {colList} FROM {Quote(sideMeta.Name)}";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var col in table.Cols)
                {
                    row[col.Name] = ParseDefaultLiteral(col.DefaultSql);
                }
                for (int i = 0; i < presentCols.Count; i++)
                {
                    row[presentCols[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                }

                string key = RowKey(table, row);
                if (!rows.TryGetValue(key, out var bucket))
                {
                    bucket = new List<Dictionary<string, object?>>();
                    rows[key] = bucket;
                }
                bucket.Add(row);
            }

            if (table.PkColumns.Count > 0)
            {
                var duplicate = rows.FirstOrDefault(kv => kv.Value.Count > 1);
                if (duplicate.Value != null)
                {
                    throw new MergeRefusedException(
                        $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{table.Name}» في النسخة {sideName} " +
                        "يحمل أكثر من صف بنفس المفتاح الأساسي، فلا يمكن مطابقة صفوفه بيقين. راجع تلك النسخة يدوياً.");
                }
            }

            return rows;
        }

        /// <summary>مفتاح صف مسلسل بوسم نوع وطول حتى لا تتصادم قيم مختلفة الشكل.</summary>
        private static string RowKey(UnionTable table, Dictionary<string, object?> row)
        {
            var sb = new StringBuilder();
            var keyCols = table.PkColumns.Count > 0
                ? table.PkColumns
                : table.Cols.Select(c => c.Name).ToList();
            foreach (string col in keyCols)
            {
                AppendKeyPart(sb, row[col]);
            }
            return sb.ToString();
        }

        private static void AppendKeyPart(StringBuilder sb, object? value)
        {
            switch (value)
            {
                case null:
                    sb.Append("N;");
                    break;
                case long l:
                    sb.Append('I').Append(l.ToString(CultureInfo.InvariantCulture)).Append(';');
                    break;
                case double d:
                    sb.Append('R')
                      .Append(BitConverter.DoubleToInt64Bits(d).ToString(CultureInfo.InvariantCulture))
                      .Append(';');
                    break;
                case string s:
                    sb.Append('T').Append(s.Length.ToString(CultureInfo.InvariantCulture))
                      .Append(':').Append(s).Append(';');
                    break;
                case byte[] blob:
                    sb.Append('B').Append(Convert.ToHexString(blob)).Append(';');
                    break;
                default:
                    string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                    sb.Append('T').Append(text.Length.ToString(CultureInfo.InvariantCulture))
                      .Append(':').Append(text).Append(';');
                    break;
            }
        }

        /// <summary>قيمة افتراضية معلنة بسيطة (عدد/نص مقتبس/NULL) كقيمة فعلية، وغيرها NULL.</summary>
        private static object? ParseDefaultLiteral(string? defaultSql)
        {
            if (string.IsNullOrWhiteSpace(defaultSql))
            {
                return null;
            }
            string sql = defaultSql.Trim();
            if (string.Equals(sql, "NULL", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (sql.Length >= 2 && sql[0] == '\'' && sql[^1] == '\'')
            {
                return sql[1..^1].Replace("''", "'");
            }
            if (long.TryParse(sql, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
            {
                return l;
            }
            if (double.TryParse(sql, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            {
                return d;
            }
            return null;
        }
    }
}
