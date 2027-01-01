// دمج جدول واحد وجداول التدقيق GUID.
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
        // دمج جدول واحد
        // ---------------------------------------------------------------

        private static List<MergedRow> MergeTable(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>>? baseRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? localRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? cloudRowsOrNull,
            List<MergeConflictRecord> conflicts,
            List<string> warnings,
            out Dictionary<long, long> remap,
            ref TableStats stats)
        {
            remap = new Dictionary<long, long>();
            var empty = new Dictionary<string, List<Dictionary<string, object?>>>();
            var baseRows = baseRowsOrNull ?? empty;
            // جدول غائب في جانب: ذلك الجانب لم يعدّله (لا حذف جماعي صامت)
            var localRows = localRowsOrNull ?? baseRows;
            var cloudRows = cloudRowsOrNull ?? baseRows;

            // عمود غائب في جانب يملك الجدول (نسخة أقدم/مستعادة): ذلك الجانب لا رأي
            // له في العمود، فقيم صفوف الأصل عنده هي قيم الأصل نفسها — لا قيمة
            // افتراضية تبدو تعديلاً يمسح العمود من الناتج بصمت. الصفوف المضافة
            // في ذلك الجانب تبقى بقيمتها الافتراضية فلا أصل لها.
            NormalizeAbsentColumns(table, baseRows, localRows, table.Local);
            NormalizeAbsentColumns(table, baseRows, cloudRows, table.Cloud);

            if (table.PkColumns.Count == 0)
            {
                return MergeTableWithoutPk(table, baseRows, localRows, cloudRows, warnings, ref stats);
            }

            string pk = table.PkColumns.Count == 1 ? table.PkColumns[0] : string.Empty;
            var cmpCols = table.Cols
                .Where(c => !table.PkColumns.Contains(c.Name, StringComparer.OrdinalIgnoreCase)
                            && !StampColumns.Contains(c.Name)
                            // RowVersion توكن تزامن خطة 4 لا محتوى:
                            // زيادته وحدها ليست تعديلًا، وقيمته
                            // المدموجة تُحسب أدناه لا تُقارن كحقل
                            && !string.Equals(c.Name, "RowVersion",
                                StringComparison.OrdinalIgnoreCase)
                            && !c.Generated)
                .Select(c => c.Name)
                .ToList();

            MergedRow Wrap(Dictionary<string, object?> row, string source)
            {
                var merged = new MergedRow { KeyText = KeyText(table, row) };
                foreach (var col in table.Cols)
                {
                    merged.Cells[col.Name] = new Cell { Value = row[col.Name], Source = source };
                }
                return merged;
            }

            bool Changed(Dictionary<string, object?> a, Dictionary<string, object?> b)
            {
                foreach (string c in cmpCols)
                {
                    if (!ValuesEqual(a[c], b[c]))
                    {
                        return true;
                    }
                }
                return false;
            }

            var mergedByKey = new Dictionary<string, MergedRow>(StringComparer.Ordinal);

            // --- صفوف موجودة في الأصل ---
            foreach (string key in baseRows.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var brow = baseRows[key][0];
                bool inLocal = localRows.TryGetValue(key, out var localBucket);
                bool inCloud = cloudRows.TryGetValue(key, out var cloudBucket);
                var lrow = inLocal ? localBucket![0] : null;
                var crow = inCloud ? cloudBucket![0] : null;

                if (inLocal && inCloud)
                {
                    bool localChanged = Changed(lrow!, brow);
                    bool cloudChanged = Changed(crow!, brow);
                    var outRow = new MergedRow { KeyText = KeyText(table, brow) };
                    foreach (var col in table.Cols)
                    {
                        string c = col.Name;
                        if (table.PkColumns.Contains(c, StringComparer.OrdinalIgnoreCase) || col.Generated)
                        {
                            outRow.Cells[c] = new Cell { Value = brow[c], Source = "base" };
                            continue;
                        }
                        if (string.Equals(c, "RowVersion",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            // أكبر توكن من النسخ الثلاث، و+1 إن
                            // عدّل الجانبان المحتوى: الناتج محتوى
                            // لم يره أي جهاز، فلا يبقى توكن أيٍّ
                            // منهما صالحًا للكتابة فوقه صامتًا
                            long mergedVersion = new[]
                                { brow[c], lrow![c], crow![c] }
                                .OfType<long>().DefaultIfEmpty(0).Max();
                            if (localChanged && cloudChanged)
                                mergedVersion++;
                            outRow.Cells[c] = new Cell
                            {
                                Value = mergedVersion,
                                Source = "base"
                            };
                            continue;
                        }
                        if (StampColumns.Contains(c))
                        {
                            // أحدث طابع من الجانبين، لا طابع الأصل القديم
                            outRow.Cells[c] = new Cell
                            {
                                Value = LaterStamp(lrow![c], crow![c]) ?? brow[c],
                                Source = "base"
                            };
                            continue;
                        }
                        object? b = brow[c], l = lrow![c], v = crow![c];
                        if (ValuesEqual(l, v))
                        {
                            bool bothChanged = !ValuesEqual(l, b);
                            outRow.Cells[c] = new Cell
                            {
                                Value = l,
                                Source = bothChanged ? "local" : "base",
                                BothChangedSame = bothChanged,
                                BaseValue = b
                            };
                        }
                        else if (ValuesEqual(l, b))
                        {
                            outRow.Cells[c] = new Cell { Value = v, Source = "cloud", BaseValue = b };
                        }
                        else if (ValuesEqual(v, b))
                        {
                            outRow.Cells[c] = new Cell { Value = l, Source = "local", BaseValue = b };
                        }
                        else
                        {
                            conflicts.Add(new MergeConflictRecord
                            {
                                TableName = table.Name,
                                RowKey = KeyText(table, brow),
                                FieldName = c,
                                BaseValue = ValueToText(b),
                                LocalValue = ValueToText(l),
                                CloudValue = ValueToText(v)
                            });
                            outRow.Cells[c] = new Cell { Value = b, Source = "base", BaseValue = b };
                        }
                    }
                    mergedByKey[key] = outRow;
                }
                else if (inLocal) // حُذف في السحابة
                {
                    if (Changed(lrow!, brow))
                    {
                        conflicts.Add(new MergeConflictRecord
                        {
                            TableName = table.Name,
                            RowKey = KeyText(table, brow),
                            FieldName = RowConflictFieldName,
                            BaseValue = RowToJson(brow, table.Cols),
                            LocalValue = RowToJson(lrow!, table.Cols),
                            CloudValue = DeletedMarker
                        });
                        mergedByKey[key] = Wrap(brow, "base");
                    }
                    else
                    {
                        stats.Deleted++; // لم يُمس محلياً ← الحذف يكسب، الصف يسقط
                    }
                }
                else if (inCloud) // حُذف محلياً
                {
                    if (Changed(crow!, brow))
                    {
                        conflicts.Add(new MergeConflictRecord
                        {
                            TableName = table.Name,
                            RowKey = KeyText(table, brow),
                            FieldName = RowConflictFieldName,
                            BaseValue = RowToJson(brow, table.Cols),
                            LocalValue = DeletedMarker,
                            CloudValue = RowToJson(crow!, table.Cols)
                        });
                        mergedByKey[key] = Wrap(brow, "base");
                    }
                    else
                    {
                        stats.Deleted++;
                    }
                }
                else
                {
                    stats.Deleted++; // حُذف في الجانبين
                }
            }

            // --- صفوف أُضيفت بعد الأصل ---
            var localAdds = localRows.Keys.Where(k => !baseRows.ContainsKey(k))
                .OrderBy(k => k, StringComparer.Ordinal).ToList();
            var cloudAdds = cloudRows.Keys.Where(k => !baseRows.ContainsKey(k))
                .OrderBy(k => k, StringComparer.Ordinal).ToList();

            foreach (string key in localAdds)
            {
                mergedByKey[key] = Wrap(localRows[key][0], "local");
                stats.LocalAdds++;
            }

            var usedIds = new HashSet<long>();
            if (table.IsIntPk)
            {
                foreach (var row in mergedByKey.Values)
                {
                    if (row.Cells[pk].Value is long id)
                    {
                        usedIds.Add(id);
                    }
                }
            }
            long nextFresh = usedIds.Count > 0 ? usedIds.Max() + 1 : 1;

            foreach (string key in cloudAdds)
            {
                stats.CloudAdds++;
                var cloudRow = cloudRows[key][0];
                if (!mergedByKey.TryGetValue(key, out var existing))
                {
                    mergedByKey[key] = Wrap(cloudRow, "cloud");
                    if (table.IsIntPk && cloudRow[pk] is long addedId)
                    {
                        usedIds.Add(addedId);
                    }
                    continue;
                }

                // إضافة-إضافة بنفس المفتاح
                if (!Changed(cloudRow, RowValues(existing)) && !Changed(RowValues(existing), cloudRow))
                {
                    // الصف نفسه أُضيف في الجانبين: نسخة واحدة
                    // تكفي، وإن حمل مفتاحًا طبيعيًا فريدًا فهي
                    // إزالة ازدواج تُحسب وتُعلن لا تمر صامتة
                    if (HasCompleteNaturalKey(table, cloudRow))
                    {
                        stats.NaturalKeyDeduplicated++;
                        warnings.Add(
                            $"صف مكرر المحتوى في جدول «{table.Name}» " +
                            "أُنشئ على الجهازين بنفس المعرف والمفتاح " +
                            "الطبيعي الفريد: أُبقيت نسخة واحدة فلا " +
                            "ازدواج ولا فقد.");
                    }
                    continue;
                }

                if (table.IsIntPk && cloudRow[pk] is long collidedId)
                {
                    // تصادم معرفات: المحلي يحتفظ بالمعرف والسحابي يُعاد ترقيمه
                    while (usedIds.Contains(nextFresh))
                    {
                        nextFresh++;
                    }
                    remap[collidedId] = nextFresh;
                    var row = Wrap(cloudRow, "cloud");
                    row.Cells[pk] = new Cell { Value = nextFresh, Source = "cloud" };
                    row.KeyText = nextFresh.ToString(CultureInfo.InvariantCulture);
                    mergedByKey[RowKey(table, RowValues(row))] = row;
                    usedIds.Add(nextFresh);
                    nextFresh++;
                    stats.Remapped++;
                }
                else
                {
                    // مفتاح نصي/مركب لا يُعاد ترقيمه: يبقى المحلي ويُسجَّل السحابي
                    // كاملاً في تعارض ليحسمه المستخدم — لا فقد صامت
                    conflicts.Add(new MergeConflictRecord
                    {
                        TableName = table.Name,
                        RowKey = KeyText(table, cloudRow),
                        FieldName = RowConflictFieldName,
                        BaseValue = null,
                        LocalValue = RowToJson(RowValues(existing), table.Cols),
                        CloudValue = RowToJson(cloudRow, table.Cols)
                    });
                }
            }

            return mergedByKey.Values
                .OrderBy(r => r.KeyText, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// دمج سجل تدقيق البيانات إلحاقيًا صريحًا (بند 6،
        /// توصية سند: GUID وحده لا يكفي):
        /// - بوابة مخطط: جدول موجود بلا أعمدة السلسلة المطلوبة
        ///   (Id/DeviceId/SegmentId/Sequence/PrevHash/Hash)
        ///   يرفض الدمج كله صراحة بدل اتحاد أعمى.
        /// - الاتحاد بالـ GUID من النسخ الثلاث: سطر في أي نسخة
        ///   يبقى، وحذفه من نسخة (استعادة قديمة/عبث) لا يمحوه.
        /// - نفس GUID بمحتوى مختلف في نسختين = تعديل سطر
        ///   تدقيق: رفض صريح، لا اختيار صامت لأي نسخة.
        /// - نفس جهاز/مقطع/تسلسل بـ GUIDين مختلفين = تفرع
        ///   سلسلة: رفض صريح.
        /// - غياب الجدول في نسخة (إصدار أقدم) = لا أسطر منها،
        ///   مع تحذير، لا حذف لأسطر النسخ الأخرى.
        /// </summary>
        private static List<MergedRow> MergeAppendOnlyGuidTable(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>>? baseRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? localRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? cloudRowsOrNull,
            List<string> warnings,
            ref TableStats stats)
        {
            bool isAudit = string.Equals(table.Name, AuditEntriesTable,
                StringComparison.OrdinalIgnoreCase);
            string[] required = isAudit
                ? new[] { "Id", "DeviceId", "SegmentId", "Sequence", "PrevHash", "Hash" }
                : new[] { "Id" };
            foreach (string column in required)
            {
                if (table.FindColumn(column) == null)
                    throw new MergeRefusedException(
                        "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                        $"جدول إلحاقي «{table.Name}» ينقصه عمود " +
                        $"«{column}» اللازم لدمج إلحاقي موثوق (بوابة مخطط). " +
                        "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
            if (baseRowsOrNull == null || localRowsOrNull == null
                || cloudRowsOrNull == null)
                warnings.Add(
                    $"جدول «{table.Name}» الإلحاقي غائب في إحدى النسخ (إصدار أقدم غالبًا)؛ " +
                    "دُمجت أسطر النسخ الموجودة اتحادًا ولم يُحذف أي سطر.");

            int localAdds = 0, cloudAdds = 0;
            var byId = new Dictionary<string, (Dictionary<string, object?> Row, string Source)>(
                StringComparer.OrdinalIgnoreCase);
            void Absorb(
                Dictionary<string, List<Dictionary<string, object?>>>? rows,
                string source, bool countAdds)
            {
                if (rows == null)
                    return;
                foreach (var bucket in rows.Values)
                {
                    foreach (var row in bucket)
                    {
                        string id = ValueToText(row["Id"]) ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(id))
                            throw new MergeRefusedException(
                                "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                                $"سطر في «{table.Name}» بلا معرّف GUID، فلا يمكن دمجه " +
                                "إلحاقيًا بيقين.");
                        if (!byId.TryGetValue(id, out var existing))
                        {
                            byId[id] = (row, source);
                            if (countAdds && source == "local")
                                localAdds++;
                            if (countAdds && source == "cloud")
                                cloudAdds++;
                            continue;
                        }
                        foreach (var col in table.Cols)
                        {
                            if (col.Generated)
                                continue;
                            if (!ValuesEqual(existing.Row[col.Name], row[col.Name]))
                                throw new MergeRefusedException(
                                    "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                                    (isAudit
                                        ? $"سطر سجل التدقيق {id} موجود بمحتوى مختلف "
                                        : $"سطر «{table.Name}» {id} موجود بمحتوى مختلف ") +
                                    $"في عمود «{col.Name}» بين النسخ — سطر تدقيق " +
                                    "عُدّل بعد تسجيله، ولا يُختار أي محتوى صامتًا. " +
                                    "راجع النسختين يدويًا.");
                        }
                    }
                }
            }
            Absorb(baseRowsOrNull, "base", countAdds: false);
            int baseCount = byId.Count;
            Absorb(localRowsOrNull, "local", countAdds: true);
            Absorb(cloudRowsOrNull, "cloud", countAdds: true);
            _ = baseCount;
            stats.LocalAdds += localAdds;
            stats.CloudAdds += cloudAdds;

            // تفرع سلسلة التدقيق فقط: نفس جهاز/مقطع/تسلسل بسطرين مختلفين
            if (isAudit)
            {
            var sequenceOwners = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var (id, (row, _)) in byId)
            {
                string slot = string.Join("|",
                    ValueToText(row["DeviceId"]) ?? string.Empty,
                    ValueToText(row["SegmentId"]) ?? string.Empty,
                    ValueToText(row["Sequence"]) ?? string.Empty);
                if (sequenceOwners.TryGetValue(slot, out string? owner)
                    && !string.Equals(owner, id,
                        StringComparison.OrdinalIgnoreCase))
                    throw new MergeRefusedException(
                        "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                        "تفرّعت سلسلة سجل تدقيق جهاز واحد عند التسلسل " +
                        $"{ValueToText(row["Sequence"])} بسطرين مختلفين " +
                        $"({owner} و{id})، فلا يمكن اعتماد أي فرع صامتًا.");
                sequenceOwners[slot] = id;
            }

            }
            return byId.Values
                .Select(v =>
                {
                    var merged = new MergedRow
                    {
                        KeyText = ValueToText(v.Row["Id"]) ?? string.Empty
                    };
                    foreach (var col in table.Cols)
                        merged.Cells[col.Name] = new Cell
                        {
                            Value = v.Row[col.Name],
                            Source = v.Source
                        };
                    return merged;
                })
                .OrderBy(r => r.KeyText, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// دمج جدول Plan4 إلحاقي بمفتاح INTEGER
        /// (<see cref="AppendOnlyIntTables"/>): تاريخ مالي/
        /// سجل انتقالات يُضاف ولا يُعدَّل ولا يُحذف.
        /// - صف في الأصل: يبقى بقيم الأصل دائمًا؛ حذفه أو
        ///   تعديله في أي جانب تعارض مسجل بلقطات كاملة،
        ///   لا حذف ولا تعديل صامت عبر المزامنة.
        /// - جدول غائب في جانب (إصدار أقدم): ذلك الجانب لم
        ///   يعدّله، فلا تعارضات حذف جماعية وهمية.
        /// - إضافات الجانبين: تدخل كلها؛ تصادم معرف بمحتوى
        ///   مختلف يُعاد ترقيم السحابي وتُصلَّح روابطه في
        ///   تمريرة الروابط، والمتماثل تمامًا نسخة واحدة.
        /// </summary>
        private static List<MergedRow> MergeAppendOnlyIntTable(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>>? baseRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? localRowsOrNull,
            Dictionary<string, List<Dictionary<string, object?>>>? cloudRowsOrNull,
            List<MergeConflictRecord> conflicts,
            List<string> warnings,
            out Dictionary<long, long> remap,
            ref TableStats stats)
        {
            remap = new Dictionary<long, long>();
            var empty = new Dictionary<string, List<Dictionary<string, object?>>>();
            var baseRows = baseRowsOrNull ?? empty;
            var localRows = localRowsOrNull ?? baseRows;
            var cloudRows = cloudRowsOrNull ?? baseRows;
            if (baseRowsOrNull == null || localRowsOrNull == null
                || cloudRowsOrNull == null)
                warnings.Add(
                    $"جدول «{table.Name}» الإلحاقي غائب في إحدى النسخ (إصدار أقدم غالبًا)؛ " +
                    "دُمجت صفوف النسخ الموجودة ولم يُحذف أي صف تاريخي.");

            NormalizeAbsentColumns(table, baseRows, localRows, table.Local);
            NormalizeAbsentColumns(table, baseRows, cloudRows, table.Cloud);

            string pk = table.PkColumns.Count == 1
                ? table.PkColumns[0] : string.Empty;
            var cmpCols = table.Cols
                .Where(c => !table.PkColumns.Contains(
                                c.Name, StringComparer.OrdinalIgnoreCase)
                            && !StampColumns.Contains(c.Name)
                            && !string.Equals(c.Name, "RowVersion",
                                StringComparison.OrdinalIgnoreCase)
                            && !c.Generated)
                .Select(c => c.Name)
                .ToList();

            MergedRow Wrap(Dictionary<string, object?> row, string source)
            {
                var merged = new MergedRow { KeyText = KeyText(table, row) };
                foreach (var col in table.Cols)
                    merged.Cells[col.Name] = new Cell
                    {
                        Value = row[col.Name],
                        Source = source
                    };
                return merged;
            }

            bool SameContent(
                Dictionary<string, object?> a,
                Dictionary<string, object?> b) =>
                cmpCols.All(c => ValuesEqual(a[c], b[c]));

            var mergedByKey = new Dictionary<string, MergedRow>(
                StringComparer.Ordinal);

            // صفوف الأصل: تبقى بقيمه؛ حذف/تعديل أي جانب تعارض
            foreach (string key in baseRows.Keys
                         .OrderBy(k => k, StringComparer.Ordinal))
            {
                var brow = baseRows[key][0];
                bool inLocal = localRows.TryGetValue(key, out var localBucket);
                bool inCloud = cloudRows.TryGetValue(key, out var cloudBucket);
                var lrow = inLocal ? localBucket![0] : null;
                var crow = inCloud ? cloudBucket![0] : null;
                bool localViolated = !inLocal || !SameContent(lrow!, brow);
                bool cloudViolated = !inCloud || !SameContent(crow!, brow);
                if (localViolated || cloudViolated)
                {
                    conflicts.Add(new MergeConflictRecord
                    {
                        TableName = table.Name,
                        RowKey = KeyText(table, brow),
                        FieldName = RowConflictFieldName,
                        BaseValue = RowToJson(brow, table.Cols),
                        LocalValue = inLocal
                            ? RowToJson(lrow!, table.Cols)
                            : DeletedMarker,
                        CloudValue = inCloud
                            ? RowToJson(crow!, table.Cols)
                            : DeletedMarker
                    });
                }
                mergedByKey[key] = Wrap(brow, "base");
            }

            // إضافات المحلي ثم السحابي مع إعادة ترقيم التصادم
            foreach (string key in localRows.Keys
                         .Where(k => !baseRows.ContainsKey(k))
                         .OrderBy(k => k, StringComparer.Ordinal))
            {
                mergedByKey[key] = Wrap(localRows[key][0], "local");
                stats.LocalAdds++;
            }

            var usedIds = new HashSet<long>();
            foreach (var row in mergedByKey.Values)
                if (pk.Length > 0 && row.Cells[pk].Value is long id)
                    usedIds.Add(id);
            long nextFresh = usedIds.Count > 0 ? usedIds.Max() + 1 : 1;

            foreach (string key in cloudRows.Keys
                         .Where(k => !baseRows.ContainsKey(k))
                         .OrderBy(k => k, StringComparer.Ordinal))
            {
                stats.CloudAdds++;
                var cloudRow = cloudRows[key][0];
                if (!mergedByKey.TryGetValue(key, out var existing))
                {
                    mergedByKey[key] = Wrap(cloudRow, "cloud");
                    if (pk.Length > 0 && cloudRow[pk] is long addedId)
                        usedIds.Add(addedId);
                    continue;
                }
                if (SameContent(cloudRow, RowValues(existing)))
                {
                    if (HasCompleteNaturalKey(table, cloudRow))
                        stats.NaturalKeyDeduplicated++;
                    continue; // الصف نفسه أُضيف في الجانبين
                }
                if (table.IsIntPk && cloudRow[pk] is long collidedId)
                {
                    while (usedIds.Contains(nextFresh))
                        nextFresh++;
                    remap[collidedId] = nextFresh;
                    var row = Wrap(cloudRow, "cloud");
                    row.Cells[pk] = new Cell
                    {
                        Value = nextFresh,
                        Source = "cloud"
                    };
                    row.KeyText = nextFresh.ToString(
                        CultureInfo.InvariantCulture);
                    mergedByKey[RowKey(table, RowValues(row))] = row;
                    usedIds.Add(nextFresh);
                    nextFresh++;
                    stats.Remapped++;
                }
                else
                {
                    conflicts.Add(new MergeConflictRecord
                    {
                        TableName = table.Name,
                        RowKey = KeyText(table, cloudRow),
                        FieldName = RowConflictFieldName,
                        BaseValue = null,
                        LocalValue = RowToJson(
                            RowValues(existing), table.Cols),
                        CloudValue = RowToJson(cloudRow, table.Cols)
                    });
                }
            }

            return mergedByKey.Values
                .OrderBy(r => r.KeyText, StringComparer.Ordinal)
                .ToList();
        }
    }
}
