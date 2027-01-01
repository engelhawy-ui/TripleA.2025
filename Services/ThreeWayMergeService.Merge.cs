// مدخل Merge وبناء المخطط الموحّد.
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
        /// <summary>
        /// تنفيذ الدمج: يبني outputPath من الصفر (نسخة من basePath تُستبدل جداولها
        /// بالمحتوى المدموج بمخطط موحّد من النسخ الثلاث)، ويكتب التعارضات في جدول
        /// _MergeConflicts داخل الناتج. الملفات الثلاثة المدخلة لا تُعدَّل أبداً
        /// (تُفتح للقراءة فقط). عند تعذر الدمج بأمان يُرمى
        /// <see cref="MergeRefusedException"/> برسالة عربية ولا يبقى ملف ناتج.
        /// </summary>
        public MergeResult Merge(string basePath, string localPath, string cloudPath, string outputPath)
        {
            var result = new MergeResult();
            var conflicts = new List<MergeConflictRecord>();

            try
            {
                using var baseCon = OpenReadOnly(basePath);
                using var localCon = OpenReadOnly(localPath);
                using var cloudCon = OpenReadOnly(cloudPath);

                var baseSchema = LoadSchema(baseCon);
                var localSchema = LoadSchema(localCon);
                var cloudSchema = LoadSchema(cloudCon);

                var tables = BuildUnionTables(baseSchema.Tables, localSchema.Tables, cloudSchema.Tables, result.Warnings);

                // تمريرة 1: دمج كل جدول وجمع إعادة الترقيمات
                var mergedAll = new Dictionary<string, List<MergedRow>>(StringComparer.OrdinalIgnoreCase);
                var remaps = new Dictionary<string, Dictionary<long, long>>(StringComparer.OrdinalIgnoreCase);

                foreach (var table in tables)
                {
                    var stats = new TableStats();
                    // سجل تدقيق البيانات إلحاقي صراحة (بند 6):
                    // اتحاد بالـ GUID لا دمج حقول، فلا حذف ولا
                    // تعديل سطر تدقيق يمر عبر المزامنة صامتًا
                    if (AppendOnlyGuidTables.Contains(table.Name))
                    {
                        mergedAll[table.Name] = MergeAppendOnlyGuidTable(
                            table,
                            LoadRows(baseCon, table, table.Base, "الأصل"),
                            LoadRows(localCon, table, table.Local, "المحلية"),
                            LoadRows(cloudCon, table, table.Cloud, "السحابية"),
                            result.Warnings, ref stats);
                        remaps[table.Name] =
                            new Dictionary<long, long>();
                        result.LocalAdds += stats.LocalAdds;
                        result.CloudAdds += stats.CloudAdds;
                        continue;
                    }
                    // جداول Plan4 الإلحاقية بمفتاح INTEGER:
                    // صف الأصل لا يُحذف ولا يُعدَّل عبر
                    // المزامنة صامتًا، وإضافة-إضافة تُرقَّم
                    // وتُصلَّح روابطها (انظر AppendOnlyIntTables)
                    if (AppendOnlyIntTables.Contains(table.Name))
                    {
                        mergedAll[table.Name] =
                            MergeAppendOnlyIntTable(
                                table,
                                LoadRows(baseCon, table, table.Base, "الأصل"),
                                LoadRows(localCon, table, table.Local, "المحلية"),
                                LoadRows(cloudCon, table, table.Cloud, "السحابية"),
                                conflicts, result.Warnings,
                                out var appendRemap, ref stats);
                        remaps[table.Name] = appendRemap;
                        result.LocalAdds += stats.LocalAdds;
                        result.CloudAdds += stats.CloudAdds;
                        result.AddsRemapped += stats.Remapped;
                        result.NaturalKeyDeduplicated +=
                            stats.NaturalKeyDeduplicated;
                        if (appendRemap.Count > 0)
                        {
                            result.RemapsByTable[table.Name] =
                                new Dictionary<long, long>(appendRemap);
                        }
                        continue;
                    }
                    mergedAll[table.Name] = MergeTable(
                        table,
                        LoadRows(baseCon, table, table.Base, "الأصل"),
                        LoadRows(localCon, table, table.Local, "المحلية"),
                        LoadRows(cloudCon, table, table.Cloud, "السحابية"),
                        conflicts, result.Warnings, out var remap, ref stats);
                    remaps[table.Name] = remap;

                    result.LocalAdds += stats.LocalAdds;
                    result.CloudAdds += stats.CloudAdds;
                    result.AddsRemapped += stats.Remapped;
                    result.NaturalKeyDeduplicated +=
                        stats.NaturalKeyDeduplicated;
                    result.RowsDeleted += stats.Deleted;
                    if (remap.Count > 0)
                    {
                        result.RemapsByTable[table.Name] = new Dictionary<long, long>(remap);
                    }
                }

                // تمريرة 2: إصلاح الروابط بعد إعادة الترقيم (FK معلنة + روابط بلا FK)
                FixLinksAfterRemap(tables, mergedAll, remaps, conflicts, result.Warnings);

                // تمريرة 3: إشعار وُلّد على الجهازين بمعرفين مختلفين
                // لا يتكرر في الناتج — إزالة بمفتاح طبيعي بعد إصلاح
                // روابطه حتى تتساوى مفاتيح النسختين
                result.NotificationsDeduplicated =
                    DeduplicateNotifications(tables, mergedAll, result.Warnings);

                // تمريرة 4: تصادم مفتاح طبيعي فريد بين صفين
                // بمعرفين مختلفين (نفس الكود/الرقم/مفتاح عدم
                // التكرار أُنشئ على الجهازين) يُحسم هنا بعد
                // إصلاح الروابط — فمفاتيح الأبناء الفريدة
                // تحمل معرف الأب بعد إعادة ترقيمه — بدل أن
                // تصطدم الكتابة بالقيد فترفض المزامنة كلها
                ResolveUniqueKeyCollisions(
                    tables, mergedAll, conflicts, result);

                // التطبيق: الناتج = نسخة من الأصل تُستبدل فيها الجداول بالمحتوى المدموج
                if (File.Exists(outputPath)) File.Delete(outputPath);
                TryDeleteQuiet(outputPath + "-wal");
                TryDeleteQuiet(outputPath + "-shm");
                // مراجعة سند الثانية (5): ناتج الدمج يبدأ من
                // الأصل بواجهة SQLite Backup API لا File.Copy،
                // فلو رافق الأصل WAL غير مفرّغ لم يضع ما فيه
                using (var baseBackupSource = new SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(basePath)))
                using (var outputBackup = new SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(outputPath)))
                {
                    baseBackupSource.Open();
                    outputBackup.Open();
                    baseBackupSource.BackupDatabase(outputBackup);
                }

                using (var outCon = OpenReadWrite(outputPath))
                {
                    using (var pragma = outCon.CreateCommand())
                    {
                        pragma.CommandText = "PRAGMA foreign_keys=OFF";
                        pragma.ExecuteNonQuery();
                    }

                    using var tx = outCon.BeginTransaction();

                    foreach (var table in tables)
                    {
                        WriteMergedTable(outCon, tx, table, mergedAll[table.Name], result);
                    }

                    // عروض ومشغلات جديدة في أي نسخة لا تضيع مع نسخة الأصل
                    SyncViewsAndTriggers(outCon, tx, baseSchema, localSchema, cloudSchema, result.Warnings);

                    // جداول داخلية باتحاد الصفوف: هوية السلالة وسجل الترقية لا يضيعان
                    MergeInternalKeyValueTable(outCon, tx, SyncMetaTable,
                        baseCon, localCon, cloudCon, result.Warnings);
                    MergeMigrationsHistory(outCon, tx, baseCon, localCon, cloudCon, result.Warnings);
                    CopyMigrationsLockIfMissing(outCon, tx, baseCon, localCon, cloudCon);

                    EnsureConflictsTable(outCon, tx);
                    // جدول التعارضات في الناتج يبدأ فارغاً كل مرة: تعارضات هذه الجولة فقط.
                    using (var clear = outCon.CreateCommand())
                    {
                        clear.Transaction = tx;
                        clear.CommandText = $"DELETE FROM \"{ConflictsTableName}\"";
                        clear.ExecuteNonQuery();
                    }
                    WriteConflicts(outCon, tx, conflicts);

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

                result.TablesProcessed = tables.Count;
                result.Conflicts.AddRange(conflicts);
                return result;
            }
            catch (MergeRefusedException)
            {
                // لا ناتج نصف مدموج يبدو صالحاً: احذف ملف الناتج إن كان قد بدأ
                TryDeleteQuiet(outputPath);
                TryDeleteQuiet(outputPath + "-wal");
                TryDeleteQuiet(outputPath + "-shm");
                throw;
            }
            catch (SqliteException ex)
            {
                TryDeleteQuiet(outputPath);
                TryDeleteQuiet(outputPath + "-wal");
                TryDeleteQuiet(outputPath + "-shm");
                throw new MergeRefusedException(
                    "تعذّر إتمام الدمج الثلاثي بأمان ولم تُستبدل أي نسخة، لأن كتابة الناتج اصطدمت بقيد في قاعدة البيانات " +
                    $"({ex.Message}). راجع النسختين يدوياً أو حدّث البرنامج على الجهازين ثم أعد المزامنة.");
            }
        }

        // ---------------------------------------------------------------
        // بناء المخطط الموحّد
        // ---------------------------------------------------------------

        private static bool IsInternalTable(string table) =>
            table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, ConflictsTableName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, SyncMetaTable, StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, MigrationsHistoryTable, StringComparison.OrdinalIgnoreCase)
            || string.Equals(table, MigrationsLockTable, StringComparison.OrdinalIgnoreCase);

        private static List<UnionTable> BuildUnionTables(
            Dictionary<string, TableMeta> baseSchema,
            Dictionary<string, TableMeta> localSchema,
            Dictionary<string, TableMeta> cloudSchema,
            List<string> warnings)
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in baseSchema.Keys.Concat(localSchema.Keys).Concat(cloudSchema.Keys))
            {
                if (!IsInternalTable(name))
                {
                    names.Add(name);
                }
            }

            var tables = new List<UnionTable>();
            foreach (string name in names)
            {
                baseSchema.TryGetValue(name, out var baseMeta);
                localSchema.TryGetValue(name, out var localMeta);
                cloudSchema.TryGetValue(name, out var cloudMeta);

                var table = new UnionTable
                {
                    Name = (baseMeta ?? localMeta ?? cloudMeta)!.Name,
                    Base = baseMeta,
                    Local = localMeta,
                    Cloud = cloudMeta
                };

                // المفتاح الأساسي يجب أن يتفق عليه كل جانب يملك الجدول، وإلا لا مطابقة آمنة
                var pkSets = new[] { baseMeta, localMeta, cloudMeta }
                    .Where(m => m != null)
                    .Select(m => m!.PkColumns)
                    .ToList();
                var firstPk = pkSets[0];
                foreach (var pk in pkSets.Skip(1))
                {
                    if (!pk.SequenceEqual(firstPk, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new MergeRefusedException(
                            $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: المفتاح الأساسي لجدول «{table.Name}» " +
                            "مختلف بين النسخ، فلا يمكن مطابقة صفوفه بيقين. حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
                    }
                }
                table.PkColumns = firstPk;

                // أعمدة الاتحاد بالاسم: الأصل ثم إضافات المحلي ثم إضافات السحابي
                foreach (var side in new[] { baseMeta, localMeta, cloudMeta })
                {
                    if (side == null) continue;
                    foreach (var col in side.Cols)
                    {
                        var existing = table.FindColumn(col.Name);
                        if (existing == null)
                        {
                            table.Cols.Add(new ColumnMeta
                            {
                                Name = col.Name,
                                Type = col.Type,
                                NotNull = col.NotNull,
                                DefaultSql = col.DefaultSql,
                                PkOrdinal = col.PkOrdinal,
                                Generated = col.Generated
                            });
                        }
                        else
                        {
                            // اختلاف نوع العمود نفسه بين النسخ: بلا نوع (BLOB affinity)
                            // حتى لا تُحوَّل قيم أي نسخة قسراً عند الكتابة
                            if (!string.Equals(existing.Type, col.Type, StringComparison.OrdinalIgnoreCase)
                                && existing.Type.Length > 0 && col.Type.Length > 0)
                            {
                                warnings.Add(
                                    $"العمود «{col.Name}» في جدول «{table.Name}» معرّف بأنواع مختلفة بين النسخ " +
                                    $"({existing.Type} و{col.Type})؛ أُبقي بلا نوع في الناتج حتى لا تُحوَّل قيم أي نسخة قسراً.");
                                existing.Type = string.Empty;
                            }
                            // NOT NULL في نسخة وغياب العمود/قيم فارغة في أخرى:
                            // التخفيف يحفظ الصفوف، والتشديد قد يرفضها أو يخترع قيماً
                            if (existing.NotNull && !col.NotNull)
                            {
                                existing.NotNull = false;
                            }
                            if (existing.DefaultSql == null)
                            {
                                existing.DefaultSql = col.DefaultSql;
                            }
                            else if (col.DefaultSql != null
                                     && !string.Equals(existing.DefaultSql, col.DefaultSql, StringComparison.Ordinal))
                            {
                                warnings.Add(
                                    $"القيمة الافتراضية للعمود «{col.Name}» في جدول «{table.Name}» مختلفة بين النسخ؛ " +
                                    "أُبقيت أول قيمة معلنة في الناتج، والصفوف الحالية محفوظة بقيمها الفعلية.");
                            }
                            existing.Generated = existing.Generated || col.Generated;
                        }
                    }
                }
                // عمود غائب في جانب يملك الجدول: صفوف ذلك الجانب قد تحمل NULL مكانه،
                // فلا يصح NOT NULL في الناتج مهما قال الجانب الذي أضاف العمود
                foreach (var col in table.Cols)
                {
                    bool missingSomewhere = new[] { baseMeta, localMeta, cloudMeta }
                        .Any(m => m != null && m.FindColumn(col.Name) == null);
                    if (missingSomewhere && col.NotNull && col.PkOrdinal == 0)
                    {
                        col.NotNull = false;
                        warnings.Add(
                            $"العمود «{col.Name}» في جدول «{table.Name}» غير موجود في كل النسخ، " +
                            "فخُفّف قيد عدم الفراغ عنه في الناتج حتى لا تضيع صفوف النسخة الأقدم.");
                    }
                }

                if (table.PkColumns.Count == 1)
                {
                    var pkCol = table.FindColumn(table.PkColumns[0])!;
                    table.IsIntPk = string.Equals(pkCol.Type, "INTEGER", StringComparison.OrdinalIgnoreCase);
                }

                // مفاتيح خارجية الاتحاد: هوية القيد بأعمدته وهدفه، وفعله
                // (ON DELETE / ON UPDATE) مدموج ثلاثياً — انظر UnionForeignKeys
                table.Fks.AddRange(UnionForeignKeys(
                    table.Name, baseMeta, localMeta, cloudMeta, warnings));

                // فهارس وقيود UNIQUE الاتحاد (بالاسم/التعريف، دون تكرار)
                foreach (var side in new[] { baseMeta, localMeta, cloudMeta })
                {
                    if (side == null) continue;
                    foreach (var (indexName, indexSql) in side.Indexes)
                    {
                        if (!table.Indexes.TryGetValue(indexName, out string? existingSql))
                        {
                            table.Indexes[indexName] = indexSql;
                        }
                        else if (!string.Equals(existingSql, indexSql, StringComparison.Ordinal))
                        {
                            warnings.Add(
                                $"الفهرس «{indexName}» على جدول «{table.Name}» معرّف بصيغ مختلفة بين النسخ؛ " +
                                "أُبقيت أول صيغة في الناتج والبيانات نفسها محفوظة كاملة.");
                        }
                    }
                    foreach (var unique in side.UniqueConstraints)
                    {
                        if (!table.UniqueConstraints.Any(u =>
                                u.SequenceEqual(unique, StringComparer.OrdinalIgnoreCase)))
                        {
                            table.UniqueConstraints.Add(unique);
                        }
                    }
                    foreach (var uniqueIndex in side.UniqueIndexes)
                    {
                        if (!table.UniqueIndexes.Any(u =>
                                string.Equals(u.Signature,
                                    uniqueIndex.Signature,
                                    StringComparison.Ordinal)))
                        {
                            table.UniqueIndexes.Add(uniqueIndex);
                        }
                    }
                    table.WithoutRowId = table.WithoutRowId || side.WithoutRowId;
                    table.Autoincrement = table.Autoincrement
                        || side.Sql.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase);
                }

                // قيود CHECK تُدمج ثلاثيًا كمجموعة: جانب غيّرها
                // وحده عن الأصل (ترحيل شدّد/خفّف) تُعتمد
                // مجموعته، والجانبان على مجموعة واحدة
                // تُعتمد، وغياب الجدول في جانب لا رأي له.
                // جانبان غيّراها لمجموعتين مختلفتين عن الأصل
                // وعن بعضهما: رفض صريح بدل إسقاط قيد أو
                // تشديد يرفض صفوف جانب صامتًا — وكان مجرد
                // وجود CHECK مع أي اختلاف مخطط يرفض الدمج
                // كله، فيكسر أول مزامنة بعد ترقية تحمل
                // جداول Plan4 المليئة بقيود الفحص
                table.CheckConstraints.AddRange(
                    MergeCheckConstraints(
                        table.Name, baseMeta, localMeta, cloudMeta));

                // إعادة إنشاء إن غاب الجدول عن الأصل أو اختلف مخطط الاتحاد عن
                // مخطط الأصل — ومنه اختلاف المفاتيح الخارجية أو أفعالها وحدها:
                // ترحيل CASCADE ← RESTRICT لا يغيّر عموداً، وبلا إعادة إنشاء
                // يبقى جدول الأصل بفعله القديم فيضيع الترحيل بصمت. واختلاف
                // الفهارس/الفريدة أو قيود CHECK وحده كذلك: ترحيل أضاف فهرسًا
                // فريدًا بلا عمود جديد كان يضيع من الناتج صامتًا لأن نسخة
                // الأصل لا تحمله ولا تُعاد كتابة فهارسها إلا عند إعادة الإنشاء
                table.NeedsRecreate = baseMeta == null
                    || baseMeta.Cols.Count != table.Cols.Count
                    || baseMeta.Cols.Any(c => table.FindColumn(c.Name) == null)
                    || table.Cols.Any(c => baseMeta.FindColumn(c.Name) == null)
                    || !ForeignKeySignatures(baseMeta.Fks)
                        .SetEquals(ForeignKeySignatures(table.Fks))
                    || !IndexSignatures(baseMeta)
                        .SetEquals(IndexSignatures(table))
                    || !CheckSignatures(baseMeta.CheckConstraints)
                        .SetEquals(CheckSignatures(
                            table.CheckConstraints));

                if (baseMeta != null && (localMeta == null || cloudMeta == null))
                {
                    string missingSide = localMeta == null ? "المحلية" : "السحابية";
                    warnings.Add(
                        $"جدول «{table.Name}» موجود في الأصل وغائب في النسخة {missingSide}؛ " +
                        "عومل غيابه كعدم تعديل لا كحذف، حتى لا تضيع بياناته إن كانت تلك النسخة أقدم أو مستعادة.");
                }
                if (baseMeta == null && (localMeta == null) != (cloudMeta == null))
                {
                    string presentSide = localMeta != null ? "المحلية" : "السحابية";
                    warnings.Add(
                        $"جدول «{table.Name}» جديد في النسخة {presentSide} فقط؛ نُقل إلى الناتج بصفوفه كما هو.");
                }

                tables.Add(table);
            }

            return tables;
        }

        /// <summary>
        /// مجموعة قيود CHECK المدموجة ثلاثيًا لجدول: غياب
        /// الجدول في جانب لا رأي له (لا مجموعة فارغة)،
        /// وجانب واحد غيّر المجموعة عن الأصل تُعتمد
        /// مجموعته، والمتفقان تُعتمد مجموعتهما، ومختلفان
        /// عن الأصل وعن بعضهما رفض صريح.
        /// </summary>
        private static List<string> MergeCheckConstraints(
            string tableName, TableMeta? baseMeta,
            TableMeta? localMeta, TableMeta? cloudMeta)
        {
            var baseSet = baseMeta?.CheckConstraints;
            var localSet = localMeta?.CheckConstraints;
            var cloudSet = cloudMeta?.CheckConstraints;

            bool Same(List<string>? a, List<string>? b) =>
                a != null && b != null
                && CheckSignatures(a).SetEquals(CheckSignatures(b));

            if (localSet != null && cloudSet != null)
            {
                if (Same(localSet, cloudSet))
                    return new List<string>(localSet);
                if (Same(localSet, baseSet))
                    return new List<string>(cloudSet);
                if (Same(cloudSet, baseSet))
                    return new List<string>(localSet);
                throw new MergeRefusedException(
                    "تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: " +
                    $"قيود CHECK في جدول «{tableName}» مختلفة بين " +
                    "النسختين المحلية والسحابية وكلتاهما مختلفة عن " +
                    "الأصل، فلا يمكن اعتماد مجموعة دون إسقاط قيد " +
                    "أو رفض صفوف جانب صامتًا. حدّث البرنامج على " +
                    "الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
            var present = localSet ?? cloudSet ?? baseSet;
            return present != null
                ? new List<string>(present)
                : new List<string>();
        }

        /// <summary>بصمات قيود CHECK بلا حساسية مسافات/حالة.</summary>
        private static HashSet<string> CheckSignatures(
            List<string> checks) =>
            checks.Select(c => string.Join(" ",
                    c.Split((char[]?)null,
                        StringSplitOptions.RemoveEmptyEntries))
                .ToUpperInvariant())
                .ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// بصمات فهارس جانب (معلنة بتعريفها وفريدة
        /// بتوقيعها) لمقارنة الاتحاد بالأصل.
        /// </summary>
        private static HashSet<string> IndexSignatures(TableMeta meta)
        {
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, sql) in meta.Indexes)
                signatures.Add("IX|" + name.ToUpperInvariant()
                    + "|" + sql.Trim().ToUpperInvariant());
            foreach (var unique in meta.UniqueIndexes)
                signatures.Add("UX|" + unique.Signature);
            return signatures;
        }

        private static HashSet<string> IndexSignatures(UnionTable table)
        {
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, sql) in table.Indexes)
                signatures.Add("IX|" + name.ToUpperInvariant()
                    + "|" + sql.Trim().ToUpperInvariant());
            foreach (var unique in table.UniqueIndexes)
                signatures.Add("UX|" + unique.Signature);
            return signatures;
        }
    }
}
