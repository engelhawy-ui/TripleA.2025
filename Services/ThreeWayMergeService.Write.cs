// كتابة الناتج والجداول الداخلية والتعارضات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class ThreeWayMergeService
    {
        // ---------------------------------------------------------------
        // كتابة الناتج
        // ---------------------------------------------------------------

        private static void WriteMergedTable(
            SqliteConnection outCon, SqliteTransaction tx, UnionTable table,
            List<MergedRow> mergedRows, MergeResult result)
        {
            if (table.NeedsRecreate)
            {
                RecreateTableWithUnionSchema(outCon, tx, table, result.Warnings);
            }
            else
            {
                using var del = outCon.CreateCommand();
                del.Transaction = tx;
                del.CommandText = $"DELETE FROM {Quote(table.Name)}";
                del.ExecuteNonQuery();
            }

            var insertCols = table.Cols.Where(c => !c.Generated).Select(c => c.Name).ToList();
            string colList = string.Join(", ", insertCols.Select(Quote));
            string placeholders = string.Join(", ", insertCols.Select((_, i) => "@p" + i));
            using var insert = outCon.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = $"INSERT INTO {Quote(table.Name)} ({colList}) VALUES ({placeholders})";
            for (int i = 0; i < insertCols.Count; i++)
            {
                insert.Parameters.Add(new SqliteParameter("@p" + i, DBNull.Value));
            }

            foreach (var row in mergedRows)
            {
                for (int i = 0; i < insertCols.Count; i++)
                {
                    insert.Parameters[i].Value = row.Cells[insertCols[i]].Value ?? DBNull.Value;
                }
                insert.ExecuteNonQuery();
                result.RowsWritten++;
            }

            if (table.NeedsRecreate)
            {
                // فهارس الاتحاد بعد إدخال الصفوف: فشل فهرس فريد بسبب صفوف مدموجة
                // مكررة يرفض الدمج صراحة (يلتقطه Merge) بدل إسقاط الفهرس بصمت
                foreach (string indexSql in table.Indexes.Values)
                {
                    using var indexCmd = outCon.CreateCommand();
                    indexCmd.Transaction = tx;
                    indexCmd.CommandText = indexSql;
                    indexCmd.ExecuteNonQuery();
                }
            }

            // إبقاء عدّادات AUTOINCREMENT متقدمة عن المحتوى المدموج
            if (table.IsIntPk && TableExists(outCon, tx, "sqlite_sequence"))
            {
                using var seq = outCon.CreateCommand();
                seq.Transaction = tx;
                seq.CommandText =
                    $"DELETE FROM sqlite_sequence WHERE name = @name; " +
                    $"INSERT INTO sqlite_sequence (name, seq) " +
                    $"SELECT @name, COALESCE(MAX({Quote(table.PkColumns[0])}), 0) FROM {Quote(table.Name)}";
                seq.Parameters.AddWithValue("@name", table.Name);
                seq.ExecuteNonQuery();
            }
        }

        private static void RecreateTableWithUnionSchema(
            SqliteConnection outCon, SqliteTransaction tx, UnionTable table, List<string> warnings)
        {
            if (table.Cols.Any(c => c.Generated))
            {
                throw new MergeRefusedException(
                    $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{table.Name}» يحمل عموداً مولّداً " +
                    "واختلف مخططه بين النسخ، فلا يمكن إعادة إنشائه بمخطط موحّد دون مخاطرة بفقد تعريف العمود. " +
                    "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
            foreach (var side in new[] { table.Base, table.Local, table.Cloud })
            {
                // قيود CHECK لا ترفض إعادة الإنشاء بعد اليوم:
                // مجموعتها مدموجة ثلاثيًا في BuildUnionTables
                // وتُصدر أدناه كما هي، فلا تسقط صامتًا ولا
                // تكسر أول مزامنة بعد ترقية Plan4
                if (side != null && side.Sql.Contains("COLLATE", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(
                        $"جدول «{table.Name}» أُعيد إنشاؤه بمخطط موحّد وقد لا تنتقل إليه ترتيبات COLLATE " +
                        "المعلنة في إحدى النسخ؛ البيانات نفسها محفوظة كاملة.");
                    break;
                }
            }

            using (var drop = outCon.CreateCommand())
            {
                drop.Transaction = tx;
                drop.CommandText = $"DROP TABLE IF EXISTS {Quote(table.Name)}";
                drop.ExecuteNonQuery();
            }

            var definitions = new List<string>();
            foreach (var col in table.Cols)
            {
                var sb = new StringBuilder(Quote(col.Name));
                if (col.Type.Length > 0)
                {
                    sb.Append(' ').Append(col.Type);
                }
                if (table.PkColumns.Count == 1
                    && string.Equals(col.Name, table.PkColumns[0], StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(" PRIMARY KEY");
                    if (table.Autoincrement && table.IsIntPk)
                    {
                        sb.Append(" AUTOINCREMENT");
                    }
                }
                else if (col.NotNull)
                {
                    sb.Append(" NOT NULL");
                }
                if (!string.IsNullOrWhiteSpace(col.DefaultSql))
                {
                    sb.Append(" DEFAULT ").Append(col.DefaultSql);
                }
                definitions.Add(sb.ToString());
            }
            if (table.PkColumns.Count > 1)
            {
                definitions.Add($"PRIMARY KEY ({string.Join(", ", table.PkColumns.Select(Quote))})");
            }
            foreach (var unique in table.UniqueConstraints)
            {
                definitions.Add($"UNIQUE ({string.Join(", ", unique.Select(Quote))})");
            }
            foreach (string check in table.CheckConstraints)
            {
                definitions.Add($"CHECK ({check})");
            }
            foreach (var fkGroup in table.Fks.GroupBy(f => f.GroupKey))
            {
                var parts = fkGroup.OrderBy(f => f.Seq).ToList();
                string fromCols = string.Join(", ", parts.Select(f => Quote(f.FromColumn)));
                string refTable = parts[0].RefTable;
                // الفعل جزء من تعريف القيد: إسقاطه عند إعادة الإنشاء كان
                // يحوّل CASCADE/RESTRICT/SET NULL إلى NO ACTION بصمت
                string actions =
                    ForeignKeyActionSql("ON DELETE", parts[0].OnDelete, table.Name)
                    + ForeignKeyActionSql("ON UPDATE", parts[0].OnUpdate, table.Name);
                if (parts.All(f => f.RefColumn != null))
                {
                    string refCols = string.Join(", ", parts.Select(f => Quote(f.RefColumn!)));
                    definitions.Add(
                        $"FOREIGN KEY ({fromCols}) REFERENCES {Quote(refTable)} ({refCols}){actions}");
                }
                else
                {
                    definitions.Add(
                        $"FOREIGN KEY ({fromCols}) REFERENCES {Quote(refTable)}{actions}");
                }
            }

            string ddl = $"CREATE TABLE {Quote(table.Name)} ({string.Join(", ", definitions)})"
                         + (table.WithoutRowId && table.PkColumns.Count > 0 ? " WITHOUT ROWID" : string.Empty);
            using var create = outCon.CreateCommand();
            create.Transaction = tx;
            create.CommandText = ddl;
            create.ExecuteNonQuery();
        }

        /// <summary>
        /// نص فعل FK في DDL إعادة الإنشاء. NO ACTION هو الافتراضي فيُحذف،
        /// وغيره يُكتب صراحة. فعل خارج قائمة SQLite المعروفة يرفض الدمج
        /// بدل كتابة نص مخطط غير موثوق في DDL الناتج.
        /// </summary>
        private static string ForeignKeyActionSql(
            string kind, string action, string tableName)
        {
            switch (action)
            {
                case "NO ACTION":
                    return string.Empty;
                case "RESTRICT":
                case "SET NULL":
                case "SET DEFAULT":
                case "CASCADE":
                    return $" {kind} {action}";
                default:
                    throw new MergeRefusedException(
                        $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: جدول «{tableName}» " +
                        $"يحمل فعل مفتاح خارجي غير معروف ({kind} {action})، فلا يمكن إعادة " +
                        "إنشائه دون مخاطرة بتغيير سلوك الحذف/التحديث. " +
                        "حدّث البرنامج على الجهازين إلى نفس الإصدار ثم أعد المزامنة.");
            }
        }

        /// <summary>عروض ومشغلات أي نسخة تنتقل للناتج؛ تعريف مختلف لنفس الاسم يُحذَّر منه.</summary>
        private static void SyncViewsAndTriggers(
            SqliteConnection outCon, SqliteTransaction tx,
            SchemaSnapshot baseSchema, SchemaSnapshot localSchema, SchemaSnapshot cloudSchema,
            List<string> warnings)
        {
            var viewSql = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in new[] { baseSchema, cloudSchema, localSchema })
            {
                foreach (var (name, sql) in snapshot.Views)
                {
                    if (viewSql.TryGetValue(name, out string? existing)
                        && !string.Equals(existing, sql, StringComparison.Ordinal))
                    {
                        warnings.Add(
                            $"العرض «{name}» معرّف بصيغ مختلفة بين النسخ؛ أُبقيت صيغة النسخة المحلية في الناتج.");
                    }
                    viewSql[name] = sql;
                }
            }
            foreach (var (name, sql) in viewSql)
            {
                using var drop = outCon.CreateCommand();
                drop.Transaction = tx;
                drop.CommandText = $"DROP VIEW IF EXISTS {Quote(name)}";
                drop.ExecuteNonQuery();
                using var create = outCon.CreateCommand();
                create.Transaction = tx;
                create.CommandText = sql;
                create.ExecuteNonQuery();
            }

            var triggerSql = new Dictionary<string, (string Table, string Sql)>(StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in new[] { baseSchema, cloudSchema, localSchema })
            {
                foreach (var (name, trigger) in snapshot.Triggers)
                {
                    if (triggerSql.TryGetValue(name, out var existing)
                        && !string.Equals(existing.Sql, trigger.Sql, StringComparison.Ordinal))
                    {
                        warnings.Add(
                            $"المشغل «{name}» معرّف بصيغ مختلفة بين النسخ؛ أُبقيت صيغة النسخة المحلية في الناتج.");
                    }
                    triggerSql[name] = trigger;
                }
            }
            foreach (var (name, trigger) in triggerSql)
            {
                using var drop = outCon.CreateCommand();
                drop.Transaction = tx;
                drop.CommandText = $"DROP TRIGGER IF EXISTS {Quote(name)}";
                drop.ExecuteNonQuery();
                using var create = outCon.CreateCommand();
                create.Transaction = tx;
                create.CommandText = trigger.Sql;
                create.ExecuteNonQuery();
            }
        }

        // ---------------------------------------------------------------
        // جداول داخلية باتحاد الصفوف
        // ---------------------------------------------------------------

        /// <summary>_SyncMeta: اتحاد المفاتيح، المحلي أولوية، وهوية متباينة تُحذَّر.</summary>
        private static void MergeInternalKeyValueTable(
            SqliteConnection outCon, SqliteTransaction tx, string tableName,
            SqliteConnection baseCon, SqliteConnection localCon, SqliteConnection cloudCon,
            List<string> warnings)
        {
            var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            bool anySide = false;
            foreach (var con in new[] { baseCon, cloudCon, localCon })
            {
                if (!TableExists(con, null, tableName))
                {
                    continue;
                }
                anySide = true;
                using var cmd = con.CreateCommand();
                cmd.CommandText = $"SELECT \"Key\", \"Value\" FROM {Quote(tableName)}";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string key = reader.GetString(0);
                    string? value = reader.IsDBNull(1) ? null : reader.GetString(1);
                    merged[key] = value;
                    if (string.Equals(key, "DatabaseId", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(value))
                    {
                        identities.Add(value);
                    }
                }
            }
            if (!anySide)
            {
                return;
            }
            if (identities.Count > 1)
            {
                warnings.Add(
                    "هوية سلالة قاعدة البيانات مختلفة بين النسخ المدموجة؛ أُبقيت هوية النسخة المحلية في الناتج. " +
                    "راجع أن النسخ من نفس قاعدة البيانات قبل اعتماد الناتج.");
            }

            EnsureSimpleTable(outCon, tx, tableName,
                $"CREATE TABLE {Quote(tableName)} (\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)");
            using (var clear = outCon.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = $"DELETE FROM {Quote(tableName)}";
                clear.ExecuteNonQuery();
            }
            using var insert = outCon.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = $"INSERT INTO {Quote(tableName)} (\"Key\", \"Value\") VALUES (@k, @v)";
            var pKey = insert.Parameters.Add(new SqliteParameter("@k", DBNull.Value));
            var pValue = insert.Parameters.Add(new SqliteParameter("@v", DBNull.Value));
            foreach (var (key, value) in merged)
            {
                pKey.Value = key;
                pValue.Value = (object?)value ?? DBNull.Value;
                insert.ExecuteNonQuery();
            }
        }

        /// <summary>__EFMigrationsHistory: اتحاد الترحيلات حتى لا تُعاد ترقية مطبقة أصلاً.</summary>
        private static void MergeMigrationsHistory(
            SqliteConnection outCon, SqliteTransaction tx,
            SqliteConnection baseCon, SqliteConnection localCon, SqliteConnection cloudCon,
            List<string> warnings)
        {
            var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
            bool anySide = false;
            foreach (var con in new[] { baseCon, cloudCon, localCon })
            {
                if (!TableExists(con, null, MigrationsHistoryTable))
                {
                    continue;
                }
                anySide = true;
                using var cmd = con.CreateCommand();
                cmd.CommandText =
                    $"SELECT \"MigrationId\", \"ProductVersion\" FROM {Quote(MigrationsHistoryTable)}";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string migrationId = reader.GetString(0);
                    string? productVersion = reader.IsDBNull(1) ? null : reader.GetString(1);
                    if (!merged.TryGetValue(migrationId, out string? existing)
                        || CompareVersions(productVersion, existing) > 0)
                    {
                        merged[migrationId] = productVersion;
                    }
                }
            }
            if (!anySide)
            {
                return;
            }

            EnsureSimpleTable(outCon, tx, MigrationsHistoryTable,
                $"CREATE TABLE {Quote(MigrationsHistoryTable)} " +
                "(\"MigrationId\" TEXT NOT NULL PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL)");
            using (var clear = outCon.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = $"DELETE FROM {Quote(MigrationsHistoryTable)}";
                clear.ExecuteNonQuery();
            }
            using var insert = outCon.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText =
                $"INSERT INTO {Quote(MigrationsHistoryTable)} (\"MigrationId\", \"ProductVersion\") VALUES (@id, @v)";
            var pId = insert.Parameters.Add(new SqliteParameter("@id", DBNull.Value));
            var pVersion = insert.Parameters.Add(new SqliteParameter("@v", DBNull.Value));
            foreach (var (migrationId, productVersion) in merged.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                pId.Value = migrationId;
                pVersion.Value = (object?)productVersion ?? string.Empty;
                insert.ExecuteNonQuery();
            }
        }

        private static int CompareVersions(string? a, string? b)
        {
            bool aOk = Version.TryParse(a, out var versionA);
            bool bOk = Version.TryParse(b, out var versionB);
            if (aOk && bOk) return versionA!.CompareTo(versionB);
            if (aOk) return 1;
            if (bOk) return -1;
            return string.CompareOrdinal(a, b);
        }

        private static void CopyMigrationsLockIfMissing(
            SqliteConnection outCon, SqliteTransaction tx,
            SqliteConnection baseCon, SqliteConnection localCon, SqliteConnection cloudCon)
        {
            if (TableExists(outCon, tx, MigrationsLockTable))
            {
                return;
            }
            foreach (var con in new[] { localCon, cloudCon, baseCon })
            {
                if (!TableExists(con, null, MigrationsLockTable))
                {
                    continue;
                }
                EnsureSimpleTable(outCon, tx, MigrationsLockTable,
                    $"CREATE TABLE {Quote(MigrationsLockTable)} (\"Id\" INTEGER NOT NULL PRIMARY KEY)");
                using var cmd = con.CreateCommand();
                cmd.CommandText = $"SELECT \"Id\" FROM {Quote(MigrationsLockTable)}";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    using var insert = outCon.CreateCommand();
                    insert.Transaction = tx;
                    insert.CommandText =
                        $"INSERT OR IGNORE INTO {Quote(MigrationsLockTable)} (\"Id\") VALUES (@id)";
                    insert.Parameters.AddWithValue("@id", reader.GetValue(0));
                    insert.ExecuteNonQuery();
                }
                return;
            }
        }

        private static void EnsureSimpleTable(
            SqliteConnection con, SqliteTransaction tx, string tableName, string createSql)
        {
            if (TableExists(con, tx, tableName))
            {
                return;
            }
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = createSql;
            cmd.ExecuteNonQuery();
        }

        private static void WriteConflicts(
            SqliteConnection outCon, SqliteTransaction tx, List<MergeConflictRecord> conflicts)
        {
            string detectedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            using var insertConflict = outCon.CreateCommand();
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
            insertConflict.Parameters.Add(new SqliteParameter("@utc", detectedUtc));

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
    }
}
