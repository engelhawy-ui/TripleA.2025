// حل تصادم المفاتيح الطبيعية الفريدة قبل كتابة الناتج.
// خطة 4 مهمتا 31/32: جداول Plan4 مليئة بفهارس فريدة على
// مفاتيح طبيعية (كود حساب، رقم إيصال/عرض، مفتاح عدم تكرار،
// نطاق تسلسل ترقيم...)، وجهازان ينشئان نفس المفتاح بمعرفين
// مختلفين كانا يصطدمان بالقيد عند الكتابة فيُرفض الدمج
// والمزامنة كلها. هذه التمريرة تحسم التصادم في الذاكرة
// بعد إصلاح الروابط وقبل الكتابة، بلا فقد صامت ولا ازدواج:
//   * محتوى متماثل (عدا المعرف والطوابع وتوكن التزامن):
//     نفس الكيان أُنشئ مرتين — صف واحد وروابط المزال تتبعه.
//   * عدّاد تسلسل ترقيم: صف واحد بأكبر NextValue، فلا
//     يُعاد إصدار رقم صدر على أي جهاز.
//   * تعديل صف أصلي صدم إضافة/صفًا آخر: يرجع التعديل
//     لقيمة الأصل بتعارض حقل مسجل فيبقى الصفان حيين.
//   * إضافة-إضافة مختلفة المحتوى: يبقى المحلي، ويُحفظ
//     السحابي كاملًا في تعارض __ROW__ ليحسمه المستخدم،
//     وتُعاد روابط أبنائه للصف الباقي فلا روابط يتيمة
//     ترفضها المزامنة بفحص المفاتيح الخارجية.
//   * جداول التدقيق الإلحاقية GUID وحدها تبقى رفضًا
//     صريحًا عند اختلاف المحتوى: إسقاط سطر منها يكسر
//     سلسلة البصمات، فلا يُحسم صامتًا ولا بتعارض.
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class ThreeWayMergeService
    {
        private static void ResolveUniqueKeyCollisions(
            List<UnionTable> tables,
            Dictionary<string, List<MergedRow>> mergedAll,
            List<MergeConflictRecord> conflicts,
            MergeResult result)
        {
            var tableByName = tables.ToDictionary(
                t => t.Name, StringComparer.OrdinalIgnoreCase);
            var warned = new HashSet<string>(StringComparer.Ordinal);

            // كل حسم يزيل صفًا أو يرجع خلية لقيمة أصلها
            // (مرة واحدة لكل خلية)، فالتقدم مضمون والحد
            // التالي حارس أمان لا مسار متوقع
            for (int iteration = 0; iteration < 100000; iteration++)
            {
                var found = FindUniqueCollision(
                    tables, mergedAll, result.Warnings, warned);
                if (found == null)
                {
                    return;
                }
                var (table, unique, group) = found.Value;
                ResolveUniqueCollisionGroup(
                    table, unique, group, tables, tableByName,
                    mergedAll, conflicts, result);
            }
            result.Warnings.Add(
                "توقفت تمريرة حل تصادمات المفاتيح الطبيعية عند حد " +
                "الأمان؛ أي تصادم متبقٍّ سيرفض الكتابة صراحة بدل " +
                "إسقاط بيانات صامتًا.");
        }

        private static (UnionTable Table, UniqueIndexMeta Unique,
            List<MergedRow> Group)? FindUniqueCollision(
            List<UnionTable> tables,
            Dictionary<string, List<MergedRow>> mergedAll,
            List<string> warnings,
            HashSet<string> warned)
        {
            foreach (var table in tables)
            {
                var rows = mergedAll[table.Name];
                if (rows.Count < 2 || table.UniqueIndexes.Count == 0)
                {
                    continue;
                }
                foreach (var unique in table.UniqueIndexes)
                {
                    if (unique.HasExpression
                        || unique.Columns.Any(c =>
                            table.FindColumn(c) == null))
                    {
                        if (warned.Add(table.Name + "|" + unique.Name))
                        {
                            warnings.Add(
                                $"الفهرس الفريد «{unique.Name}» على جدول " +
                                $"«{table.Name}» يحمل عمود تعبير لا يمكن " +
                                "تقييم مفتاحه من قيم الصفوف؛ تصادمه إن " +
                                "حدث سيرفض الدمج صراحة عند الكتابة.");
                        }
                        continue;
                    }
                    var applicable = ApplicableRows(
                        table, rows, unique, warnings, warned);
                    var groups = new Dictionary<string, List<MergedRow>>(
                        StringComparer.Ordinal);
                    foreach (var row in rows)
                    {
                        if (applicable != null
                            && !applicable.Contains(row))
                        {
                            continue;
                        }
                        string? key = UniqueKeyText(table, unique, row);
                        if (key == null)
                        {
                            continue; // مكوّن فارغ: متميز في SQLite
                        }
                        if (!groups.TryGetValue(key, out var group))
                        {
                            group = new List<MergedRow>();
                            groups[key] = group;
                        }
                        group.Add(row);
                    }
                    var collision = groups.Values
                        .Where(g => g.Count > 1)
                        .OrderBy(g => g[0].KeyText, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (collision != null)
                    {
                        return (table, unique, collision);
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// صفوف ينطبق عليها شرط فهرس جزئي، مقيّمة بمحرك
        /// SQLite نفسه على جدول مؤقت في الذاكرة حتى لا
        /// يُخمَّن معنى الشرط. null = كل الصفوف (فهرس
        /// كامل، أو شرط تعذّر تقييمه فالأشدّ هو الكل).
        /// </summary>
        private static HashSet<MergedRow>? ApplicableRows(
            UnionTable table, List<MergedRow> rows,
            UniqueIndexMeta unique, List<string> warnings,
            HashSet<string> warned)
        {
            if (unique.PredicateSql == null)
            {
                return null;
            }
            // شرط بسيط (مقارنات وIS NULL مربوطة بـAND، وهو
            // كل شروط مخطط البرنامج) يُقيَّم في الذاكرة حتى
            // لا يُبنى جدول مؤقت بكل صفوف جدول كبير في كل
            // مزامنة؛ غيره يقع لمحرك SQLite نفسه أدناه
            var simple = TryApplicableBySimplePredicate(
                table, rows, unique.PredicateSql);
            if (simple != null)
            {
                return simple;
            }
            try
            {
                using var con = new SqliteConnection(
                    "Data Source=:memory:;Pooling=False");
                con.Open();
                string colDefs = string.Join(", ",
                    table.Cols.Select(c => Quote(c.Name)));
                using (var create = con.CreateCommand())
                {
                    create.CommandText =
                        $"CREATE TABLE \"t\" ({colDefs})";
                    create.ExecuteNonQuery();
                }
                string placeholders = string.Join(", ",
                    table.Cols.Select((_, i) => "@p" + i));
                using (var insert = con.CreateCommand())
                {
                    insert.CommandText =
                        $"INSERT INTO \"t\" (rowid, {colDefs}) " +
                        $"VALUES (@rowid, {placeholders})";
                    insert.Parameters.Add(
                        new SqliteParameter("@rowid", DBNull.Value));
                    for (int i = 0; i < table.Cols.Count; i++)
                    {
                        insert.Parameters.Add(new SqliteParameter(
                            "@p" + i, DBNull.Value));
                    }
                    for (int r = 0; r < rows.Count; r++)
                    {
                        insert.Parameters[0].Value = (long)(r + 1);
                        for (int i = 0; i < table.Cols.Count; i++)
                        {
                            insert.Parameters[i + 1].Value =
                                rows[r].Cells[table.Cols[i].Name].Value
                                ?? DBNull.Value;
                        }
                        insert.ExecuteNonQuery();
                    }
                }
                var applicable = new HashSet<MergedRow>();
                using var select = con.CreateCommand();
                select.CommandText =
                    $"SELECT rowid FROM \"t\" WHERE ({unique.PredicateSql})";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                {
                    applicable.Add(rows[(int)reader.GetInt64(0) - 1]);
                }
                return applicable;
            }
            catch (SqliteException ex)
            {
                if (warned.Add("predicate|" + table.Name + "|"
                               + unique.Name))
                {
                    warnings.Add(
                        $"تعذّر تقييم شرط الفهرس الجزئي «{unique.Name}» " +
                        $"على جدول «{table.Name}» ({ex.Message})؛ " +
                        "عومل كفهرس كامل في حل التصادم حتى لا يمر " +
                        "تصادم حقيقي صامتًا.");
                }
                return null;
            }
        }

        /// <summary>
        /// تقييم شرط جزئي بسيط في الذاكرة: حدود مربوطة
        /// بـAND وحدها، كل حد «عمود IS [NOT] NULL» أو
        /// «عمود مقارنة قيمة حرفية». null إن خرج الشرط
        /// عن هذا الشكل فيُقيَّم بمحرك SQLite نفسه.
        /// </summary>
        private static HashSet<MergedRow>? TryApplicableBySimplePredicate(
            UnionTable table, List<MergedRow> rows, string predicate)
        {
            var terms = SplitTopLevelAnd(predicate);
            if (terms == null)
            {
                return null;
            }
            var checks = new List<Func<MergedRow, bool>>();
            foreach (string rawTerm in terms)
            {
                string term = rawTerm.Trim().Trim('(', ')').Trim();
                var match = System.Text.RegularExpressions.Regex.Match(
                    term,
                    "^\"?(?<col>[A-Za-z_][A-Za-z0-9_]*)\"?\\s+" +
                    "IS\\s+(?<not>NOT\\s+)?NULL$",
                    System.Text.RegularExpressions.RegexOptions
                        .IgnoreCase);
                if (match.Success)
                {
                    string col = match.Groups["col"].Value;
                    if (table.FindColumn(col) == null)
                    {
                        return null;
                    }
                    bool notNull = match.Groups["not"].Success;
                    checks.Add(row =>
                        (row.Cells[col].Value != null) == notNull);
                    continue;
                }
                match = System.Text.RegularExpressions.Regex.Match(
                    term,
                    "^\"?(?<col>[A-Za-z_][A-Za-z0-9_]*)\"?\\s*" +
                    "(?<op><>|!=|>=|<=|=|>|<)\\s*" +
                    "(?<lit>'(?:[^']|'')*'|-?\\d+(?:\\.\\d+)?)$",
                    System.Text.RegularExpressions.RegexOptions
                        .IgnoreCase);
                if (!match.Success)
                {
                    return null;
                }
                string column = match.Groups["col"].Value;
                if (table.FindColumn(column) == null)
                {
                    return null;
                }
                string op = match.Groups["op"].Value;
                string literal = match.Groups["lit"].Value;
                checks.Add(row => ComparePredicateValue(
                    row.Cells[column].Value, op, literal));
            }
            return rows.Where(r => checks.All(c => c(r)))
                .ToHashSet();
        }

        private static bool ComparePredicateValue(
            object? value, string op, string literal)
        {
            if (value == null)
            {
                return false; // مقارنة مع NULL ليست صحيحة أبدًا
            }
            int comparison;
            if (literal.StartsWith("'", StringComparison.Ordinal))
            {
                string text = literal[1..^1].Replace("''", "'");
                comparison = string.CompareOrdinal(
                    ValueToText(value), text);
            }
            else if (value is long or double or float)
            {
                double left = Convert.ToDouble(
                    value, CultureInfo.InvariantCulture);
                double right = double.Parse(
                    literal, CultureInfo.InvariantCulture);
                comparison = left.CompareTo(right);
            }
            else
            {
                comparison = string.CompareOrdinal(
                    ValueToText(value), literal);
            }
            return op switch
            {
                "=" => comparison == 0,
                "<>" or "!=" => comparison != 0,
                ">" => comparison > 0,
                ">=" => comparison >= 0,
                "<" => comparison < 0,
                "<=" => comparison <= 0,
                _ => false
            };
        }

        /// <summary>تقسيم على AND العليا وحدها؛ OR تعيد null.</summary>
        private static List<string>? SplitTopLevelAnd(string predicate)
        {
            var terms = new List<string>();
            int depth = 0;
            int start = 0;
            int i = 0;
            while (i < predicate.Length)
            {
                char c = predicate[i];
                if (c == '\'')
                {
                    i++;
                    while (i < predicate.Length)
                    {
                        if (predicate[i] == '\'')
                        {
                            if (i + 1 < predicate.Length
                                && predicate[i + 1] == '\'')
                            {
                                i += 2;
                                continue;
                            }
                            break;
                        }
                        i++;
                    }
                }
                else if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                }
                else if (depth == 0
                         && IsKeywordAt(predicate, i, "OR"))
                {
                    return null;
                }
                else if (depth == 0
                         && IsKeywordAt(predicate, i, "AND"))
                {
                    terms.Add(predicate[start..i]);
                    i += "AND".Length;
                    start = i;
                    continue;
                }
                i++;
            }
            terms.Add(predicate[start..]);
            return terms;
        }

        /// <summary>
        /// نص مفتاح فريد لصف، أو null إن كان أي مكوّن
        /// فارغًا (NULL متميز دائمًا في فهارس SQLite).
        /// </summary>
        private static string? UniqueKeyText(
            UnionTable table, UniqueIndexMeta unique, MergedRow row)
        {
            var parts = new List<string>();
            for (int i = 0; i < unique.Columns.Count; i++)
            {
                object? value = row.Cells[unique.Columns[i]].Value;
                if (value == null)
                {
                    return null;
                }
                string collation = i < unique.Collations.Count
                    ? unique.Collations[i] : "BINARY";
                parts.Add(UniqueKeyPart(value, collation));
            }
            return string.Join("\u001f", parts);
        }

        private static string UniqueKeyPart(object value, string collation)
        {
            switch (value)
            {
                case long l:
                    return "n:" + l.ToString(CultureInfo.InvariantCulture);
                case double d when d == Math.Truncate(d)
                                   && Math.Abs(d) < 9.0e15:
                    return "n:" + ((long)d)
                        .ToString(CultureInfo.InvariantCulture);
                case double d:
                    return "n:" + d.ToString("R",
                        CultureInfo.InvariantCulture);
                case float f:
                    return UniqueKeyPart((double)f, collation);
                case byte[] blob:
                    return "b:" + Convert.ToBase64String(blob);
                case string s:
                    // NOCASE في SQLite يطوي ASCII وحده
                    return "s:" + (string.Equals(collation, "NOCASE",
                        StringComparison.OrdinalIgnoreCase)
                        ? AsciiUpper(s) : s);
                default:
                    return "s:" + (ValueToText(value) ?? string.Empty);
            }
        }

        private static string AsciiUpper(string value)
        {
            char[] chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] >= 'a' && chars[i] <= 'z')
                {
                    chars[i] = (char)(chars[i] - ('a' - 'A'));
                }
            }
            return new string(chars);
        }

        /// <summary>
        /// هل يحمل الصف مفتاحًا طبيعيًا فريدًا مكتملًا (فهرس
        /// فريد غير المفتاح الأساسي وحده وكل مكوّناته غير
        /// فارغة)؟ إضافة-إضافة متماثلة بنفس المعرف تُدمج
        /// قبل تمريرة التصادم، فبلا هذا لا تُحسب إزالة
        /// ازدواجها في النتيجة رغم أنها وقعت فعلًا.
        /// </summary>
        private static bool HasCompleteNaturalKey(
            UnionTable table, Dictionary<string, object?> row) =>
            table.UniqueIndexes.Any(unique =>
                unique.Columns.Count > 0
                && !unique.Columns.All(c => table.PkColumns
                    .Contains(c, StringComparer.OrdinalIgnoreCase))
                && unique.Columns.All(c =>
                    row.TryGetValue(c, out var value)
                    && value != null));

        private static string RowOrigin(UnionTable table, MergedRow row)
        {
            if (table.PkColumns.Count > 0
                && row.Cells.TryGetValue(table.PkColumns[0], out var pk))
            {
                return pk.Source;
            }
            return row.Cells.Values.FirstOrDefault()?.Source ?? "base";
        }

        private static int OriginRank(string origin, bool localFirst) =>
            origin switch
            {
                "base" => localFirst ? 1 : 0,
                "local" => localFirst ? 0 : 1,
                _ => 2
            };

        /// <summary>
        /// محتوى متماثل عدا المعرف وطوابع الكتابة/الإنشاء
        /// وتوكن التزامن: نفس الكيان أُنشئ على الجهازين.
        /// </summary>
        private static bool SameNaturalContent(
            UnionTable table, MergedRow a, MergedRow b)
        {
            foreach (var col in table.Cols)
            {
                if (col.Generated
                    || table.PkColumns.Contains(col.Name,
                        StringComparer.OrdinalIgnoreCase)
                    || StampColumns.Contains(col.Name)
                    || string.Equals(col.Name, "RowVersion",
                        StringComparison.OrdinalIgnoreCase)
                    || col.Name is "CreatedAtUtc" or "CreatedAt"
                        or "CreatedDate" or "AddedAtUtc"
                        or "UploadedAtUtc")
                {
                    continue;
                }
                if (!ValuesEqual(a.Cells[col.Name].Value,
                        b.Cells[col.Name].Value))
                {
                    return false;
                }
            }
            return true;
        }

        private static void ResolveUniqueCollisionGroup(
            UnionTable table, UniqueIndexMeta unique,
            List<MergedRow> group, List<UnionTable> tables,
            Dictionary<string, UnionTable> tableByName,
            Dictionary<string, List<MergedRow>> mergedAll,
            List<MergeConflictRecord> conflicts, MergeResult result)
        {
            string keyDescription = string.Join("، ",
                unique.Columns.Select(c =>
                    $"{c}={ValueToText(group[0].Cells[c].Value)}"));
            var ordered = group
                .OrderBy(r => OriginRank(RowOrigin(table, r),
                    localFirst: false))
                .ThenBy(r => r.KeyText, StringComparer.Ordinal)
                .ToList();

            // 1) محتوى متماثل: كيان واحد أُنشئ مرتين
            if (ordered.All(r => SameNaturalContent(table, ordered[0], r)))
            {
                var keeper = ordered[0];
                foreach (var loser in ordered.Skip(1))
                {
                    int repointed = RemoveLoserRow(
                        table, keeper, loser, tables, tableByName,
                        mergedAll);
                    result.NaturalKeyDeduplicated++;
                    result.Warnings.Add(
                        $"صف مكرر المحتوى في جدول «{table.Name}» على " +
                        $"المفتاح الطبيعي الفريد ({keyDescription}): " +
                        $"أُبقي الصف {keeper.KeyText} وأُزيل المكرر " +
                        $"{loser.KeyText} وأُعيد توجيه {repointed} " +
                        "رابطًا إليه، فلا ازدواج ولا فقد.");
                }
                return;
            }

            // 2) عدّاد تسلسل ترقيم: الأكبر يكسب دائمًا
            if (string.Equals(table.Name, "Plan4NumberSequences",
                    StringComparison.OrdinalIgnoreCase)
                && table.FindColumn("NextValue") != null)
            {
                var keeper = group
                    .OrderBy(r => OriginRank(RowOrigin(table, r),
                        localFirst: true))
                    .ThenBy(r => r.KeyText, StringComparer.Ordinal)
                    .First();
                long nextValue = group
                    .Select(r => r.Cells["NextValue"].Value)
                    .OfType<long>().DefaultIfEmpty(1).Max();
                keeper.Cells["NextValue"].Value = nextValue;
                if (table.FindColumn("RowVersion") != null)
                {
                    keeper.Cells["RowVersion"].Value = group
                        .Select(r => r.Cells["RowVersion"].Value)
                        .OfType<long>().DefaultIfEmpty(0).Max();
                }
                foreach (var loser in group.Where(r => r != keeper))
                {
                    RemoveLoserRow(table, keeper, loser, tables,
                        tableByName, mergedAll);
                    result.NaturalKeyDeduplicated++;
                }
                result.Warnings.Add(
                    $"تسلسل ترقيم أُنشئ على الجهازين ({keyDescription}): " +
                    $"أُبقي صف واحد بأكبر قيمة تالية ({nextValue}) " +
                    "حتى لا يُعاد إصدار رقم صدر على أي جهاز.");
                return;
            }

            // 3) تعديل صف أصلي صدم غيره: يرجع لقيمة الأصل
            // بتعارض مسجل ويبقى الصفان حيين
            var revertible = group.Where(r =>
                RowOrigin(table, r) == "base"
                && unique.Columns.Any(c =>
                {
                    var cell = r.Cells[c];
                    return cell.Source != "base"
                        && !ValuesEqual(cell.Value, cell.BaseValue);
                })).ToList();
            if (revertible.Count > 0)
            {
                foreach (var row in revertible)
                {
                    foreach (string column in unique.Columns)
                    {
                        var cell = row.Cells[column];
                        if (cell.Source == "base"
                            || ValuesEqual(cell.Value, cell.BaseValue))
                        {
                            continue;
                        }
                        conflicts.Add(new MergeConflictRecord
                        {
                            TableName = table.Name,
                            RowKey = row.KeyText,
                            FieldName = column,
                            BaseValue = ValueToText(cell.BaseValue),
                            LocalValue = ValueToText(
                                cell.Source == "local"
                                    || cell.BothChangedSame
                                    ? cell.Value : cell.BaseValue),
                            CloudValue = ValueToText(
                                cell.Source == "cloud"
                                    || cell.BothChangedSame
                                    ? cell.Value : cell.BaseValue)
                        });
                        cell.Value = cell.BaseValue;
                        cell.Source = "base";
                        cell.BothChangedSame = false;
                    }
                }
                result.NaturalKeyConflicts++;
                result.Warnings.Add(
                    $"تعديل مفتاح طبيعي فريد في جدول «{table.Name}» " +
                    $"({keyDescription}) صدم صفًا آخر يحمل القيمة " +
                    "نفسها؛ أُبقيت قيمة الأصل في الصف المعدَّل " +
                    "وسُجّل التعارض ليحسمه المستخدم، وبقي الصفان.");
                return;
            }

            // 4) سجل تدقيق إلحاقي: لا إسقاط سطر يكسر السلسلة
            if (AppendOnlyGuidTables.Contains(table.Name))
            {
                throw new MergeRefusedException(
                    "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                    $"سطرا سجل إلحاقي في «{table.Name}» تصادما على " +
                    $"المفتاح الفريد ({keyDescription}) بمحتوى مختلف، " +
                    "وإسقاط أيٍّ منهما يكسر سلسلة التدقيق. راجع " +
                    "النسختين يدويًا.");
            }

            // 5) إضافة-إضافة مختلفة: المحلي/الأصلي يبقى،
            // والآخر كاملًا في تعارض وروابطه تتبع الباقي
            var winner = ordered[0];
            foreach (var loser in ordered.Skip(1))
            {
                string loserOrigin = RowOrigin(table, loser);
                string winnerOrigin = RowOrigin(table, winner);
                string winnerJson = RowToJson(
                    RowValues(winner), table.Cols);
                // لقطة الخاسر بمعرف الباقي: حسم المستخدم
                // لصالحها يكتب محتواها فوق الصف الباقي
                // نفسه فتبقى روابط الأبناء المعاد توجيهها
                // صالحة، بدل تغيير معرف الصف وكسرها
                var loserValues = RowValues(loser);
                if (table.PkColumns.Count == 1)
                {
                    loserValues[table.PkColumns[0]] =
                        winner.Cells[table.PkColumns[0]].Value;
                }
                string loserJson = RowToJson(loserValues, table.Cols);
                conflicts.Add(new MergeConflictRecord
                {
                    TableName = table.Name,
                    RowKey = winner.KeyText,
                    FieldName = RowConflictFieldName,
                    BaseValue = null,
                    LocalValue = loserOrigin == "local"
                        ? loserJson
                        : winnerOrigin == "cloud"
                            ? loserJson : winnerJson,
                    CloudValue = loserOrigin == "cloud"
                        ? loserJson
                        : winnerOrigin == "local"
                            ? loserJson : winnerJson
                });
                int repointed = RemoveLoserRow(
                    table, winner, loser, tables, tableByName,
                    mergedAll);
                result.NaturalKeyConflicts++;
                result.Warnings.Add(
                    $"تصادم مفتاح طبيعي فريد في جدول «{table.Name}» " +
                    $"({keyDescription}) بمحتوى مختلف بين الجهازين: " +
                    $"أُبقي الصف {winner.KeyText} في الجدول وحُفظ " +
                    $"الصف {loser.KeyText} كاملًا في تعارضات الدمج " +
                    $"ليحسمه المستخدم، وأُعيد توجيه {repointed} " +
                    "رابطًا من أبنائه إلى الصف الباقي فلا فقد صامت " +
                    "ولا روابط يتيمة، ولم تُرفض المزامنة كلها.");
            }
        }

        /// <summary>
        /// إزالة صف خاسر تصادم وإعادة توجيه روابط أبنائه
        /// (من جانب الخاسر نفسه) إلى الصف الباقي، بأي نوع
        /// معرف: عددي أو نصي/GUID، عبر FK معلنة وروابط
        /// ناعمة مسجلة واصطلاح التسمية. يعيد عدد الروابط.
        /// </summary>
        private static int RemoveLoserRow(
            UnionTable table, MergedRow keeper, MergedRow loser,
            List<UnionTable> tables,
            Dictionary<string, UnionTable> tableByName,
            Dictionary<string, List<MergedRow>> mergedAll)
        {
            mergedAll[table.Name].Remove(loser);
            if (table.PkColumns.Count != 1)
            {
                return 0;
            }
            string pk = table.PkColumns[0];
            object? loserId = loser.Cells[pk].Value;
            object? keeperId = keeper.Cells[pk].Value;
            if (loserId == null || keeperId == null
                || ValuesEqual(loserId, keeperId))
            {
                return 0;
            }
            string loserOrigin = RowOrigin(table, loser);
            int repointed = 0;

            foreach (var childTable in tables)
            {
                foreach (var row in mergedAll[childTable.Name])
                {
                    foreach (var col in childTable.Cols)
                    {
                        if (col.Generated
                            || childTable.PkColumns.Contains(col.Name,
                                StringComparer.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        var cell = row.Cells[col.Name];
                        // أبناء الخاسر من جانبه وحده؛ خاسر أصلي
                        // (تسلسل ترقيم) أبناؤه من أي جانب
                        if (loserOrigin != "base"
                            && cell.Source != loserOrigin)
                        {
                            continue;
                        }
                        if (string.Equals(childTable.Name, "Notifications",
                                StringComparison.OrdinalIgnoreCase)
                            && string.Equals(col.Name, "ActionUrl",
                                StringComparison.OrdinalIgnoreCase)
                            && cell.Value is string url
                            && loserId is long loserLong
                            && keeperId is long keeperLong)
                        {
                            var remap = new Dictionary<string,
                                Dictionary<long, long>>(
                                StringComparer.OrdinalIgnoreCase)
                            {
                                [table.Name] = new Dictionary<long, long>
                                {
                                    [loserLong] = keeperLong
                                }
                            };
                            string before = url;
                            FixNotificationActionUrl(
                                childTable, row, cell, url, remap,
                                new List<MergeConflictRecord>(),
                                new List<string>());
                            if (!string.Equals(before,
                                    cell.Value as string,
                                    StringComparison.Ordinal))
                            {
                                repointed++;
                            }
                            continue;
                        }
                        if (!IdValuesEqual(cell.Value, loserId))
                        {
                            continue;
                        }
                        var (targetTable, _) = ResolveLinkTarget(
                            childTable, col.Name, row, tableByName);
                        if (!string.Equals(targetTable, table.Name,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        cell.Value = keeperId;
                        repointed++;
                    }
                }
            }
            return repointed;
        }

        private static bool IdValuesEqual(object? a, object? b)
        {
            if (ValuesEqual(a, b))
            {
                return true;
            }
            // معرف GUID نصي قد يختلف في حالة الأحرف بين
            // جهازين وهو الصف نفسه
            return a is string sa && b is string sb
                && string.Equals(sa, sb,
                    StringComparison.OrdinalIgnoreCase);
        }
    }
}
