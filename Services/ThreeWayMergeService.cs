using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// سجل تعارض واحد اكتشفه الدمج الثلاثي — يُكتب في جدول _MergeConflicts داخل قاعدة
    /// البيانات الناتجة عن الدمج، ويُعرض لاحقاً على المستخدم ليحسمه بنفسه.
    /// </summary>
    public sealed class MergeConflictRecord
    {
        public string TableName { get; set; } = string.Empty;
        /// <summary>المفتاح الأساسي للصف (كنص بثقافة ثابتة).</summary>
        public string RowKey { get; set; } = string.Empty;
        /// <summary>اسم الحقل المتعارض، أو "__ROW__" لتعارض حذف-مقابل-تعديل على الصف كله.</summary>
        public string FieldName { get; set; } = string.Empty;
        /// <summary>القيمة في نسخة الأصل (الأب المشترك). لتعارض __ROW__: لقطة JSON للصف كاملاً.</summary>
        public string? BaseValue { get; set; }
        /// <summary>القيمة في النسخة المحلية، أو "DELETED" إذا حُذف الصف محلياً.</summary>
        public string? LocalValue { get; set; }
        /// <summary>القيمة في النسخة السحابية، أو "DELETED" إذا حُذف الصف سحابياً.</summary>
        public string? CloudValue { get; set; }
    }

    /// <summary>نتيجة عملية الدمج الثلاثي: عدّادات + سجلات التعارض + نتيجة فحوص السلامة.</summary>
    public sealed class MergeResult
    {
        public int TablesProcessed { get; set; }
        public int RowsWritten { get; set; }
        public int LocalAdds { get; set; }
        public int CloudAdds { get; set; }
        /// <summary>عدد صفوف السحابة التي أُعيد ترقيمها بسبب تصادم المعرفات.</summary>
        public int AddsRemapped { get; set; }
        /// <summary>عدد صفوف الأصل التي سقطت (حذف نظيف من جانب واحد أو من الجانبين).</summary>
        public int RowsDeleted { get; set; }
        public List<MergeConflictRecord> Conflicts { get; } = new List<MergeConflictRecord>();
        /// <summary>إعادة الترقيم لكل جدول: معرف سحابي قديم ← معرف جديد.</summary>
        public Dictionary<string, Dictionary<long, long>> RemapsByTable { get; } = new Dictionary<string, Dictionary<long, long>>();
        public bool IntegrityOk { get; set; }
        public int ForeignKeyViolations { get; set; }
    }

    /// <summary>
    /// محرك الدمج الثلاثي على مستوى الحقل (إصدار 1.2) — نقل حرفي لمنطق النموذج الأولي
    /// المُتحقق منه (triple-a-merge-proto/merge_proto.py، انظر TEST-PACK.md):
    ///
    ///   merged = three_way_merge(base, local, cloud)
    ///
    /// لكل جدول له مفتاح أساسي INTEGER من عمود واحد، تُطابَق الصفوف بالمفتاح عبر النسخ
    /// الثلاث وتُدمج خلية خلية:
    ///   * حقل تغيّر في جانب واحد فقط            ← قيمة ذلك الجانب
    ///   * حقل تغيّر في الجانبين للقيمة نفسها     ← تلك القيمة
    ///   * حقل تغيّر في الجانبين لقيمتين مختلفتين ← تعارض حقيقي: لا تخمين؛ تبقى قيمة
    ///     الأصل في الناتج ويُسجَّل التعارض في جدول _MergeConflicts
    ///   * صف أُضيف في جانب واحد                 ← يدخل كما هو
    ///   * صف أُضيف في الجانبين بنفس المعرف الجديد (تصادم) ← المحلي يحتفظ بالمعرف،
    ///     والسحابي يُعاد ترقيمه لمعرف جديد وتُصلَّح المفاتيح الخارجية التي تشير إليه
    ///   * صف حُذف في جانب ولم يُمس في الآخر     ← يُحذف
    ///   * صف حُذف في جانب وعُدّل في الآخر       ← تعارض (حذف-مقابل-تعديل): يبقى الصف
    ///     بقيم الأصل ويُسجَّل بلقطات كاملة للصف
    ///
    /// جداول الصيانة تُتجاهل (لا تُدمج، تُنسخ كما هي من الأصل لأن الناتج يبدأ كنسخة منه):
    /// __EFMigrationsHistory، __EFMigrationsLock، Notifications، SiteAuditLogs،
    /// _MergeConflicts، _SyncMeta، وأي جدول sqlite_*.
    /// أعمدة الطوابع الكتابية تُستبعد من المقارنة لأن البرنامج يحدّثها مع كل كتابة
    /// فتصنع تعارضات وهمية: LastModifiedDate، UpdatedAt، LastUpdated، LastUpdatedAt.
    /// (طوابع الإنشاء CreatedDate / CreatedAt تُقارن عادياً.)
    ///
    /// كل الاتصالات Pooling=False حتى لا تبقى مقابض ملفات مفتوحة بعد الإغلاق.
    /// </summary>
    public sealed class ThreeWayMergeService
    {
        private static readonly HashSet<string> IgnoredTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "__EFMigrationsHistory", "__EFMigrationsLock", "Notifications", "SiteAuditLogs",
            "_MergeConflicts", "_SyncMeta"
        };

        private static readonly HashSet<string> StampColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LastModifiedDate", "UpdatedAt", "LastUpdated", "LastUpdatedAt"
        };

        public const string ConflictsTableName = "_MergeConflicts";
        public const string RowConflictFieldName = "__ROW__";
        public const string DeletedMarker = "DELETED";

        private sealed class TableMeta
        {
            public string Name = string.Empty;
            public List<string> Cols = new List<string>();
            public string? Pk;
            public string? PkType;
            // اسم عمود المفتاح الخارجي ← (الجدول المرجعي، عمود الهدف أو null إن كان ضمنياً)
            public Dictionary<string, (string RefTable, string? RefCol)> Fks =
                new Dictionary<string, (string RefTable, string? RefCol)>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class Cell
        {
            public object? Value;
            // "base" أو "local" أو "cloud" — مصدر القيمة الفائزة؛ يقرر إصلاح المفاتيح الخارجية
            public string Source = "base";
        }

        private struct TableStats
        {
            public int LocalAdds;
            public int CloudAdds;
            public int Remapped;
            public int Deleted;
        }

        /// <summary>
        /// تنفيذ الدمج: يبني outputPath من الصفر (نسخة من basePath تُستبدل جداولها
        /// المعالجة بالمحتوى المدموج)، ويكتب التعارضات في جدول _MergeConflicts داخل الناتج.
        /// الملفات الثلاثة المدخلة لا تُعدَّل أبداً (تُفتح للقراءة فقط).
        /// </summary>
        public MergeResult Merge(string basePath, string localPath, string cloudPath, string outputPath)
        {
            var result = new MergeResult();
            var conflicts = new List<MergeConflictRecord>();

            using var baseCon = OpenReadOnly(basePath);
            using var localCon = OpenReadOnly(localPath);
            using var cloudCon = OpenReadOnly(cloudPath);

            var schema = LoadSchema(baseCon);
            var processable = new List<TableMeta>();
            foreach (var meta in schema)
            {
                if (IsIgnored(meta.Name))
                {
                    continue;
                }
                if (meta.Pk == null || !string.Equals(meta.PkType, "INTEGER", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                processable.Add(meta);
            }

            // تمريرة 1: دمج كل جدول وجمع إعادة الترقيمات
            var mergedAll = new Dictionary<string, Dictionary<long, Dictionary<string, Cell>>>(StringComparer.OrdinalIgnoreCase);
            var remaps = new Dictionary<string, Dictionary<long, long>>(StringComparer.OrdinalIgnoreCase);

            foreach (var meta in processable)
            {
                var sides = new Dictionary<string, Dictionary<long, Dictionary<string, object?>>>
                {
                    ["base"] = LoadRows(baseCon, meta),
                    ["local"] = LoadRows(localCon, meta),
                    ["cloud"] = LoadRows(cloudCon, meta)
                };

                var stats = new TableStats();
                mergedAll[meta.Name] = MergeTable(meta, sides["base"], sides["local"], sides["cloud"], conflicts, out var remap, ref stats);
                remaps[meta.Name] = remap;

                result.LocalAdds += stats.LocalAdds;
                result.CloudAdds += stats.CloudAdds;
                result.AddsRemapped += stats.Remapped;
                result.RowsDeleted += stats.Deleted;
                if (remap.Count > 0)
                {
                    result.RemapsByTable[meta.Name] = new Dictionary<long, long>(remap);
                }
            }

            // حل أهداف المفاتيح الخارجية الضمنية (to = null ← مفتاح الجدول المرجعي)
            var metaByName = schema.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var meta in processable)
            {
                foreach (var col in meta.Fks.Keys.ToList())
                {
                    var (refTable, refCol) = meta.Fks[col];
                    if (refCol == null && metaByName.TryGetValue(refTable, out var refMeta) && refMeta.Pk != null)
                    {
                        meta.Fks[col] = (refTable, refMeta.Pk);
                    }
                }
            }

            // تمريرة 2: إصلاح المفاتيح الخارجية — خلية فازت من جانب السحابة وتشير إلى صف
            // سحابي أُعيد ترقيمه يجب أن تتبع إعادة الترقيم. خلايا المحلي/الأصل تحتفظ بقيمتها
            // (تشير إلى صفوف احتفظت بمعرفاتها).
            foreach (var meta in processable)
            {
                foreach (var (col, fk) in meta.Fks)
                {
                    if (!remaps.TryGetValue(fk.RefTable, out var rmap) || rmap.Count == 0)
                    {
                        continue;
                    }
                    foreach (var row in mergedAll[meta.Name].Values)
                    {
                        var cell = row[col];
                        if (cell.Source == "cloud" && cell.Value is long fkValue && rmap.TryGetValue(fkValue, out long newValue))
                        {
                            cell.Value = newValue;
                        }
                    }
                }
            }

            // التطبيق: الناتج = نسخة من الأصل تُستبدل فيها الجداول المعالجة
            if (File.Exists(outputPath)) File.Delete(outputPath);
            TryDeleteQuiet(outputPath + "-wal");
            TryDeleteQuiet(outputPath + "-shm");
            File.Copy(basePath, outputPath);

            using (var outCon = OpenReadWrite(outputPath))
            {
                using (var pragma = outCon.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA foreign_keys=OFF";
                    pragma.ExecuteNonQuery();
                }

                using var tx = outCon.BeginTransaction();

                EnsureConflictsTable(outCon, tx);
                // جدول التعارضات في الناتج يبدأ فارغاً كل مرة: تعارضات هذه الجولة فقط.
                // (الحلول التي يختارها المستخدم تُكتب في القاعدة الحية بعد التطبيق،
                //  والأصل يتقدم إلى الناتج المدموج فقط بعد رفعه وتطبيقه.)
                using (var clear = outCon.CreateCommand())
                {
                    clear.Transaction = tx;
                    clear.CommandText = $"DELETE FROM \"{ConflictsTableName}\"";
                    clear.ExecuteNonQuery();
                }

                foreach (var meta in processable)
                {
                    var cols = meta.Cols;
                    using (var del = outCon.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = $"DELETE FROM {Quote(meta.Name)}";
                        del.ExecuteNonQuery();
                    }

                    string colList = string.Join(", ", cols.Select(Quote));
                    string placeholders = string.Join(", ", cols.Select((_, i) => "@p" + i));
                    using var insert = outCon.CreateCommand();
                    insert.Transaction = tx;
                    insert.CommandText = $"INSERT INTO {Quote(meta.Name)} ({colList}) VALUES ({placeholders})";
                    for (int i = 0; i < cols.Count; i++)
                    {
                        insert.Parameters.Add(new SqliteParameter("@p" + i, DBNull.Value));
                    }

                    var merged = mergedAll[meta.Name];
                    foreach (long rid in merged.Keys.OrderBy(k => k))
                    {
                        var row = merged[rid];
                        for (int i = 0; i < cols.Count; i++)
                        {
                            insert.Parameters[i].Value = row[cols[i]].Value ?? DBNull.Value;
                        }
                        insert.ExecuteNonQuery();
                        result.RowsWritten++;
                    }

                    // إبقاء عدّادات AUTOINCREMENT متقدمة عن المحتوى المدموج
                    if (TableExists(outCon, tx, "sqlite_sequence"))
                    {
                        using var seq = outCon.CreateCommand();
                        seq.Transaction = tx;
                        seq.CommandText =
                            $"UPDATE sqlite_sequence SET seq = (SELECT COALESCE(MAX({Quote(meta.Pk!)}), 0) FROM {Quote(meta.Name)}) WHERE name = @name";
                        seq.Parameters.AddWithValue("@name", meta.Name);
                        seq.ExecuteNonQuery();
                    }
                }

                string detectedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                using (var insertConflict = outCon.CreateCommand())
                {
                    insertConflict.Transaction = tx;
                    insertConflict.CommandText =
                        $"INSERT INTO \"{ConflictsTableName}\" (TableName, RowKey, FieldName, BaseValue, LocalValue, CloudValue, DetectedUtc, Resolved) " +
                        "VALUES (@table, @key, @field, @base, @local, @cloud, @utc, 0)";
                    var pTable = insertConflict.Parameters.Add(new SqliteParameter("@table", DBNull.Value));
                    var pKey = insertConflict.Parameters.Add(new SqliteParameter("@key", DBNull.Value));
                    var pField = insertConflict.Parameters.Add(new SqliteParameter("@field", DBNull.Value));
                    var pBase = insertConflict.Parameters.Add(new SqliteParameter("@base", DBNull.Value));
                    var pLocal = insertConflict.Parameters.Add(new SqliteParameter("@local", DBNull.Value));
                    var pCloud = insertConflict.Parameters.Add(new SqliteParameter("@cloud", DBNull.Value));
                    var pUtc = insertConflict.Parameters.Add(new SqliteParameter("@utc", detectedUtc));

                    foreach (var conflict in conflicts)
                    {
                        pTable.Value = conflict.TableName;
                        pKey.Value = conflict.RowKey;
                        pField.Value = conflict.FieldName;
                        pBase.Value = (object?)conflict.BaseValue ?? DBNull.Value;
                        pLocal.Value = (object?)conflict.LocalValue ?? DBNull.Value;
                        pCloud.Value = (object?)conflict.CloudValue ?? DBNull.Value;
                        insertConflict.ExecuteNonQuery();
                    }
                }

                tx.Commit();

                using var integrityCmd = outCon.CreateCommand();
                integrityCmd.CommandText = "PRAGMA integrity_check";
                string? integrity = integrityCmd.ExecuteScalar() as string;
                result.IntegrityOk = string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase);

                using var fkCmd = outCon.CreateCommand();
                fkCmd.CommandText = "PRAGMA foreign_key_check";
                using var fkReader = fkCmd.ExecuteReader();
                int violations = 0;
                while (fkReader.Read())
                {
                    violations++;
                }
                result.ForeignKeyViolations = violations;
            }

            result.TablesProcessed = processable.Count;
            result.Conflicts.AddRange(conflicts);
            return result;
        }

        // ---------------------------------------------------------------
        // دمج جدول واحد (نقل حرفي لخوارزمية النموذج الأولي)
        // ---------------------------------------------------------------

        private Dictionary<long, Dictionary<string, Cell>> MergeTable(
            TableMeta meta,
            Dictionary<long, Dictionary<string, object?>> baseRows,
            Dictionary<long, Dictionary<string, object?>> localRows,
            Dictionary<long, Dictionary<string, object?>> cloudRows,
            List<MergeConflictRecord> conflicts,
            out Dictionary<long, long> remap,
            ref TableStats stats)
        {
            string pk = meta.Pk!;
            var cmpCols = meta.Cols.Where(c => c != pk && !StampColumns.Contains(c)).ToList();

            Dictionary<string, Cell> Wrap(Dictionary<string, object?> row, string source)
            {
                var wrapped = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
                foreach (string c in meta.Cols)
                {
                    wrapped[c] = new Cell { Value = row[c], Source = source };
                }
                return wrapped;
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

            var merged = new Dictionary<long, Dictionary<string, Cell>>();
            remap = new Dictionary<long, long>();

            // --- صفوف موجودة في الأصل ---
            foreach (long rid in baseRows.Keys.OrderBy(k => k))
            {
                var brow = baseRows[rid];
                bool inLocal = localRows.TryGetValue(rid, out var lrow);
                bool inCloud = cloudRows.TryGetValue(rid, out var crow);

                if (inLocal && inCloud)
                {
                    var outRow = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase)
                    {
                        [pk] = new Cell { Value = rid, Source = "base" }
                    };
                    foreach (string c in meta.Cols)
                    {
                        if (c == pk)
                        {
                            continue;
                        }
                        if (StampColumns.Contains(c))
                        {
                            outRow[c] = new Cell { Value = brow[c], Source = "base" };
                            continue;
                        }
                        object? b = brow[c], l = lrow![c], v = crow![c];
                        if (ValuesEqual(l, v))
                        {
                            outRow[c] = new Cell { Value = l, Source = ValuesEqual(l, b) ? "base" : "local" };
                        }
                        else if (ValuesEqual(l, b))
                        {
                            outRow[c] = new Cell { Value = v, Source = "cloud" };
                        }
                        else if (ValuesEqual(v, b))
                        {
                            outRow[c] = new Cell { Value = l, Source = "local" };
                        }
                        else
                        {
                            conflicts.Add(new MergeConflictRecord
                            {
                                TableName = meta.Name,
                                RowKey = rid.ToString(CultureInfo.InvariantCulture),
                                FieldName = c,
                                BaseValue = ValueToText(b),
                                LocalValue = ValueToText(l),
                                CloudValue = ValueToText(v)
                            });
                            outRow[c] = new Cell { Value = b, Source = "base" };
                        }
                    }
                    merged[rid] = outRow;
                }
                else if (inLocal) // حُذف في السحابة
                {
                    if (Changed(lrow!, brow))
                    {
                        conflicts.Add(new MergeConflictRecord
                        {
                            TableName = meta.Name,
                            RowKey = rid.ToString(CultureInfo.InvariantCulture),
                            FieldName = RowConflictFieldName,
                            BaseValue = RowToJson(brow, meta.Cols),
                            LocalValue = RowToJson(lrow!, meta.Cols),
                            CloudValue = DeletedMarker
                        });
                        merged[rid] = Wrap(brow, "base");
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
                            TableName = meta.Name,
                            RowKey = rid.ToString(CultureInfo.InvariantCulture),
                            FieldName = RowConflictFieldName,
                            BaseValue = RowToJson(brow, meta.Cols),
                            LocalValue = DeletedMarker,
                            CloudValue = RowToJson(crow!, meta.Cols)
                        });
                        merged[rid] = Wrap(brow, "base");
                    }
                    else
                    {
                        stats.Deleted++;
                    }
                }
                else
                {
                    stats.Deleted++; // حُذف في الجانبين ← يسقط بصمت
                }
            }

            // --- صفوف أُضيفت بعد الأصل ---
            var localAdds = localRows.Keys.Where(id => !baseRows.ContainsKey(id)).OrderBy(k => k).ToList();
            var cloudAdds = cloudRows.Keys.Where(id => !baseRows.ContainsKey(id)).OrderBy(k => k).ToList();

            foreach (long rid in localAdds)
            {
                merged[rid] = Wrap(localRows[rid], "local");
                stats.LocalAdds++;
            }

            var used = new HashSet<long>(merged.Keys);
            long nextFresh = used.Count > 0 ? used.Max() + 1 : 1;
            foreach (long rid in cloudAdds)
            {
                stats.CloudAdds++;
                if (!used.Contains(rid))
                {
                    merged[rid] = Wrap(cloudRows[rid], "cloud");
                    used.Add(rid);
                }
                else
                {
                    // تصادم معرفات: المحلي (أو الأصل) يحتفظ بالمعرف والصف السحابي يُعاد ترقيمه
                    while (used.Contains(nextFresh))
                    {
                        nextFresh++;
                    }
                    remap[rid] = nextFresh;
                    var row = Wrap(cloudRows[rid], "cloud");
                    row[pk] = new Cell { Value = nextFresh, Source = "cloud" };
                    merged[nextFresh] = row;
                    used.Add(nextFresh);
                    nextFresh++;
                    stats.Remapped++;
                }
            }

            return merged;
        }

        // ---------------------------------------------------------------
        // قراءة المخطط والصفوف
        // ---------------------------------------------------------------

        private static bool IsIgnored(string table) =>
            IgnoredTables.Contains(table) || table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase);

        private static List<TableMeta> LoadSchema(SqliteConnection con)
        {
            var schema = new List<TableMeta>();
            var tableNames = new List<string>();
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    tableNames.Add(reader.GetString(0));
                }
            }

            foreach (string table in tableNames)
            {
                var meta = new TableMeta { Name = table };

                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA table_info({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    var pkCols = new List<(string Name, string Type)>();
                    while (reader.Read())
                    {
                        string colName = reader.GetString(1);
                        string colType = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                        long pkIndex = reader.GetInt64(5);
                        meta.Cols.Add(colName);
                        if (pkIndex > 0)
                        {
                            pkCols.Add((colName, colType));
                        }
                    }
                    if (pkCols.Count == 1)
                    {
                        meta.Pk = pkCols[0].Name;
                        meta.PkType = pkCols[0].Type.ToUpperInvariant();
                    }
                }

                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA foreign_key_list({Quote(table)})";
                    using var reader = cmd.ExecuteReader();
                    var groups = new Dictionary<long, List<(string From, string RefTable, string? To)>>();
                    while (reader.Read())
                    {
                        long id = reader.GetInt64(0);
                        string refTable = reader.GetString(2);
                        string from = reader.GetString(3);
                        string? to = reader.IsDBNull(4) ? null : reader.GetString(4);
                        if (!groups.TryGetValue(id, out var group))
                        {
                            group = new List<(string From, string RefTable, string? To)>();
                            groups[id] = group;
                        }
                        group.Add((from, refTable, to));
                    }
                    foreach (var group in groups.Values)
                    {
                        if (group.Count == 1) // مفاتيح خارجية أحادية العمود فقط
                        {
                            meta.Fks[group[0].From] = (group[0].RefTable, group[0].To);
                        }
                    }
                }

                schema.Add(meta);
            }

            return schema;
        }

        private static Dictionary<long, Dictionary<string, object?>> LoadRows(SqliteConnection con, TableMeta meta)
        {
            var rows = new Dictionary<long, Dictionary<string, object?>>();
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT * FROM {Quote(meta.Name)}";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < meta.Cols.Count; i++)
                {
                    row[meta.Cols[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                }
                long key = Convert.ToInt64(row[meta.Pk!], CultureInfo.InvariantCulture);
                rows[key] = row;
            }
            return rows;
        }

        private static bool TableExists(SqliteConnection con, SqliteTransaction tx, string name)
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
        // مقارنة القيم وتحويلها (نفس دلالات النموذج الأولي)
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
                return Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture);
            }

            if (a is string sa && b is string sb)
            {
                return string.Equals(sa, sb, StringComparison.Ordinal);
            }

            return a.Equals(b);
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

        /// <summary>لقطة JSON لصف كامل (تُستخدم في تعارضات __ROW__) — بنفس شكل النموذج الأولي.</summary>
        private static string RowToJson(Dictionary<string, object?> row, List<string> cols)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
            {
                writer.WriteStartObject();
                foreach (string c in cols)
                {
                    writer.WritePropertyName(c);
                    WriteJsonValue(writer, row[c]);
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
            var con = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            con.Open();
            return con;
        }

        private static SqliteConnection OpenReadWrite(string path)
        {
            var con = new SqliteConnection($"Data Source={path};Pooling=False");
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
