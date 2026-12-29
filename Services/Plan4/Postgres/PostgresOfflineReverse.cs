using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 مهمة 67 — أوفلاين ومصدر عكسي ينفّذان فعليًا:
    /// لقطة SQLite مختومة (manifest بعدّ ومجاميع فلوس وبصمة
    /// محتوى لكل جدول + ختم HMAC بمفتاح جهاز) تُفتح للقراءة
    /// فقط، وحارس يمنع أي ترحيل مالي أوفلاين منعًا صريحًا
    /// (لا حجز أرقام ولا قيود معلقة تُرحَّل لاحقًا بلا قرار)،
    /// ونسخ عكسي PostgreSQL ← SQLite بمفاتيح محفوظة وترتيب FK
    /// ومطابقة كاملة قبل أن يصل الملف مكانه النهائي، وبوابة
    /// فترة تثبيت/نقطة لاعودة لا تُعلن إلا بشروطها.
    ///
    /// حدود معلنة: مفتاح الختم يأتي من مخزن جهاز محمي (DPAPI
    /// على ويندوز) ولا يُولَّد ولا يُحفظ هنا؛ اللقطة قراءة
    /// وتقارير فقط، وأي كتابة عمل تعود للخادم أو تنتظر.
    /// </summary>

    public enum PgOperatingMode
    {
        Online,
        OfflineReadOnly
    }

    public static class PgOfflineGuard
    {
        /// <summary>القراءة والتقارير مسموحة أوفلاين دائمًا.</summary>
        public static bool CanRead(PgOperatingMode mode) => true;

        /// <summary>
        /// أي ترحيل/حجز مالي أوفلاين مرفوض بصوت عالٍ: الرقم
        /// المحجوز محليًا قد يصطدم بجهاز آخر عند العودة،
        /// والقيد المعلق يغيّر أرصدة بلا خادم يشهد.
        /// </summary>
        public static void RequireOnlineForFinancialPosting(
            PgOperatingMode mode, string operation)
        {
            if (mode == PgOperatingMode.OfflineReadOnly)
                throw new InvalidOperationException(
                    $"«{operation}» ترحيل مالي لا يتم أوفلاين: "
                    + "اللقطة المختومة للقراءة والتقارير فقط، "
                    + "ولا تُحجز أرقام قيود/إيصالات محليًا. "
                    + "أعد الاتصال بالخادم ثم رحّل.");
        }
    }

    public sealed record PgReverseCopyOptions(
        PostgresDeviceSettings Settings,
        string Secret,
        IReadOnlyList<PgTableDescriptor> Tables,
        string TargetSqlitePath,
        bool SealedSnapshot = false,
        byte[]? SealKey = null,
        bool OverwriteExisting = false);

    public sealed record PgReverseTableOutcome(
        string Table,
        long Rows,
        IReadOnlyDictionary<string, decimal> MoneySums,
        string Checksum,
        long? MinKey,
        long? MaxKey,
        string? MinKeyText = null,
        string? MaxKeyText = null);

    public sealed record PgReverseCopyResult(
        string SqlitePath,
        string? ManifestPath,
        IReadOnlyList<PgReverseTableOutcome> Tables,
        DateTimeOffset CreatedUtc,
        TimeSpan Duration)
    {
        public long TotalRows => Tables.Sum(t => t.Rows);
    }

    /// <summary>
    /// بوابة نقطة اللاعودة: لا تُسمى إلا بعد فترة تثبيت كاملة
    /// ونسخة مجربة الاستعادة ومصدر عكسي مجرب، وباسم صريح.
    /// </summary>
    public sealed record PgCutoverGate(
        string? NoReturnPointName,
        DateTimeOffset? StabilizationStartedUtc,
        int RequiredStabilizationDays = 14,
        bool BackupRestoreProven = false,
        bool ReverseSourceProven = false)
    {
        /// <summary>أرضية فترة التثبيت: لا تُختصر بتمرير
        /// قيمة أصغر (مهمة 67: أسبوعان كاملان).</summary>
        public const int MinimumStabilizationDays = 14;

        public IReadOnlyList<string> Blockers(
            DateTimeOffset nowUtc)
        {
            var blockers = new List<string>();
            if (string.IsNullOrWhiteSpace(NoReturnPointName))
                blockers.Add(
                    "نقطة اللاعودة غير مسماة باسم صريح.");
            if (RequiredStabilizationDays
                < MinimumStabilizationDays)
                blockers.Add(
                    $"فترة التثبيت المطلوبة "
                    + $"({RequiredStabilizationDays} يومًا) دون "
                    + $"الأرضية {MinimumStabilizationDays} يومًا؛ "
                    + "لا تُختصر فترة التثبيت.");
            if (StabilizationStartedUtc is null)
                blockers.Add("فترة التثبيت لم تبدأ بعد.");
            else if (StabilizationStartedUtc.Value > nowUtc)
                blockers.Add(
                    "بداية فترة التثبيت في المستقبل؛ "
                    + "تاريخها غير موثوق.");
            else if (nowUtc - StabilizationStartedUtc.Value
                     < TimeSpan.FromDays(Math.Max(
                         RequiredStabilizationDays,
                         MinimumStabilizationDays)))
                blockers.Add(
                    $"فترة التثبيت لم تكتمل "
                    + $"({RequiredStabilizationDays} يومًا مطلوبة).");
            if (!BackupRestoreProven)
                blockers.Add(
                    "استعادة نسخة PostgreSQL غير مجربة بعد.");
            if (!ReverseSourceProven)
                blockers.Add(
                    "المصدر العكسي PG←SQLite غير مجرب بعد.");
            return blockers;
        }

        public bool CanDeclareNoReturn(DateTimeOffset nowUtc) =>
            Blockers(nowUtc).Count == 0;
    }

    public static class PostgresOfflineReverse
    {
        // ---------- نسخ عكسي / لقطة مختومة ----------

        public static async Task<PgReverseCopyResult> CopyToSqliteAsync(
            PgReverseCopyOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            ValidateOptions(options);
            var ordered = PostgresMigrationExecutor
                .OrderByDependencies(options.Tables);
            var started = DateTimeOffset.UtcNow;
            var targetPath = Path.GetFullPath(
                options.TargetSqlitePath);
            var directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            if (File.Exists(targetPath)
                && !options.OverwriteExisting)
                throw new InvalidOperationException(
                    "ملف SQLite الهدف موجود؛ المصدر العكسي لا "
                    + "يكتب فوق قاعدة قائمة بلا تأكيد استبدال "
                    + "صريح: " + targetPath);
            var tempPath = targetPath + ".tmp-"
                           + Guid.NewGuid().ToString("N");
            try
            {
                var outcomes = await CopyCoreAsync(
                    options, ordered, tempPath, cancellationToken)
                    .ConfigureAwait(false);
                // المطابقة داخل CopyCore قبل الوصول هنا؛ النقل
                // للمكان النهائي آخر خطوة حتى لا يبقى نصف ملف.
                if (File.Exists(targetPath))
                {
                    File.SetAttributes(
                        targetPath, FileAttributes.Normal);
                    File.Delete(targetPath);
                }
                File.Move(tempPath, targetPath);

                string? manifestPath = null;
                if (options.SealedSnapshot)
                {
                    manifestPath = targetPath + ".seal.json";
                    WriteSealedManifest(
                        options, ordered, outcomes, started,
                        manifestPath);
                    File.SetAttributes(
                        targetPath, FileAttributes.ReadOnly);
                }
                return new PgReverseCopyResult(
                    targetPath, manifestPath, outcomes, started,
                    DateTimeOffset.UtcNow - started);
            }
            finally
            {
                TryDelete(tempPath);
                TryDelete(tempPath + "-wal");
                TryDelete(tempPath + "-shm");
            }
        }

        private static async Task<
            IReadOnlyList<PgReverseTableOutcome>> CopyCoreAsync(
            PgReverseCopyOptions options,
            IReadOnlyList<PgTableDescriptor> ordered,
            string tempPath,
            CancellationToken cancellationToken)
        {
            var outcomes = new List<PgReverseTableOutcome>();
            await using var pg = PostgresRuntimeProvider
                .CreateConnection(options.Settings, options.Secret);
            await pg.OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var pgTx = await pg.BeginTransactionAsync(
                System.Data.IsolationLevel.RepeatableRead,
                cancellationToken).ConfigureAwait(false);

            var sqliteBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = tempPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            };
            await using var sqlite = new SqliteConnection(
                sqliteBuilder.ConnectionString);
            await sqlite.OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var sqliteTx =
                sqlite.BeginTransaction();

            foreach (var table in ordered)
            {
                await RunSqliteAsync(
                    sqlite, sqliteTx, BuildCreateSqliteTable(table),
                    cancellationToken).ConfigureAwait(false);
                var outcome = await CopyTableAsync(
                    pg, pgTx, sqlite, sqliteTx, table,
                    cancellationToken).ConfigureAwait(false);
                outcomes.Add(outcome);
            }
            await sqliteTx.CommitAsync(cancellationToken)
                .ConfigureAwait(false);
            await pgTx.RollbackAsync(cancellationToken)
                .ConfigureAwait(false);
            return outcomes;
        }

        private static async Task<PgReverseTableOutcome>
            CopyTableAsync(
                NpgsqlConnection pg, NpgsqlTransaction pgTx,
                SqliteConnection sqlite,
                SqliteTransaction sqliteTx,
                PgTableDescriptor table,
                CancellationToken cancellationToken)
        {
            var columns = string.Join(", ",
                table.Columns.Select(c => Quote(c.Name)));
            var rows = new List<PgCopyRow>();
            await using (var command = new NpgsqlCommand(
                             $"SELECT {columns} FROM "
                             + $"{Quote(table.Name)} ORDER BY "
                             + string.Join(", ", table
                                 .PrimaryKeyColumns.Select(
                                     NpgsqlCopyTarget
                                         .KeyOrderExpression))
                             + " ASC",
                             pg, pgTx))
            await using (var reader = await command
                             .ExecuteReaderAsync(cancellationToken)
                             .ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken)
                           .ConfigureAwait(false))
                {
                    var values =
                        new Dictionary<string, object?>(
                            StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < table.Columns.Count; i++)
                    {
                        var column = table.Columns[i];
                        values[column.Name] = reader.IsDBNull(i)
                            ? null
                            : NormalizePgValue(
                                column, reader.GetValue(i));
                    }
                    rows.Add(new PgCopyRow(
                        SqliteSnapshotSource.KeyFromValues(
                            table, values),
                        values));
                }
            }

            var insertSql =
                $"INSERT INTO {Quote(table.Name)} ({columns}) "
                + "VALUES ("
                + string.Join(", ", table.Columns.Select(
                    (_, i) => "$p" + i)) + ")";
            foreach (var row in rows)
            {
                await using var insert = sqlite.CreateCommand();
                insert.Transaction = sqliteTx;
                insert.CommandText = insertSql;
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var column = table.Columns[i];
                    row.Values.TryGetValue(
                        column.Name, out var value);
                    insert.Parameters.AddWithValue(
                        "$p" + i,
                        ToSqliteValue(column, value)
                        ?? DBNull.Value);
                }
                await insert.ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            // مطابقة فورية: بصمة/عدد/مجاميع من PG مقابل قراءة
            // SQLite المكتوبة توًا، قبل التزام أي شيء.
            var sourceOutcome = SnapshotOf(table, rows);
            var readBack = await ReadSqliteRowsAsync(
                sqlite, sqliteTx, table, cancellationToken)
                .ConfigureAwait(false);
            var targetOutcome = SnapshotOf(table, readBack);
            if (sourceOutcome.Rows != targetOutcome.Rows
                || sourceOutcome.Checksum
                    != targetOutcome.Checksum
                || sourceOutcome.MoneySums.Any(pair =>
                    targetOutcome.MoneySums[pair.Key]
                    != pair.Value))
                throw new InvalidOperationException(
                    $"المصدر العكسي للجدول {table.Name} لم "
                    + "يتطابق (صفوف "
                    + $"{sourceOutcome.Rows}/"
                    + $"{targetOutcome.Rows}، بصمة "
                    + (sourceOutcome.Checksum
                       == targetOutcome.Checksum
                        ? "مطابقة" : "مختلفة")
                    + ")؛ لا ملف نهائي من نسخ غير مطابق.");
            return sourceOutcome;
        }

        private static PgReverseTableOutcome SnapshotOf(
            PgTableDescriptor table, IReadOnlyList<PgCopyRow> rows)
        {
            var checksum = new PgCopyChecksumBuilder(table);
            var sums = table.Columns.Where(c => c.IsMoney)
                .ToDictionary(
                    c => c.Name, _ => 0m,
                    StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows.OrderBy(r => r.Key))
            {
                checksum.Add(row);
                foreach (var column in table.Columns
                             .Where(c => c.IsMoney))
                    if (row.Values[column.Name] is decimal amount)
                        sums[column.Name] += amount;
            }
            var ordered = rows.OrderBy(r => r.Key).ToList();
            return new PgReverseTableOutcome(
                table.Name, rows.Count, sums, checksum.Digest(),
                ordered.Count == 0
                    ? null : ordered[0].Key.AsSingleLong,
                ordered.Count == 0
                    ? null : ordered[^1].Key.AsSingleLong,
                ordered.Count == 0
                    ? null : ordered[0].Key.ToCanonicalString(),
                ordered.Count == 0
                    ? null
                    : ordered[^1].Key.ToCanonicalString());
        }

        private static async Task<IReadOnlyList<PgCopyRow>>
            ReadSqliteRowsAsync(
                SqliteConnection sqlite,
                SqliteTransaction? transaction,
                PgTableDescriptor table,
                CancellationToken cancellationToken)
        {
            var columns = string.Join(", ",
                table.Columns.Select(c => Quote(c.Name)));
            await using var command = sqlite.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                $"SELECT {columns} FROM {Quote(table.Name)} "
                + "ORDER BY " + string.Join(", ", table
                    .PrimaryKeyColumns.Select(
                        SqliteSnapshotSource.KeyOrderExpression))
                + " ASC";
            var rows = new List<PgCopyRow>();
            await using var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken)
                       .ConfigureAwait(false))
            {
                var values = new Dictionary<string, object?>(
                    StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var column = table.Columns[i];
                    values[column.Name] = reader.IsDBNull(i)
                        ? null
                        : NormalizeSqliteValue(
                            column, reader.GetValue(i));
                }
                rows.Add(new PgCopyRow(
                    SqliteSnapshotSource.KeyFromValues(
                        table, values),
                    values));
            }
            return rows;
        }

        // ---------- ختم اللقطة والتحقق منه ----------

        private static void WriteSealedManifest(
            PgReverseCopyOptions options,
            IReadOnlyList<PgTableDescriptor> ordered,
            IReadOnlyList<PgReverseTableOutcome> outcomes,
            DateTimeOffset createdUtc, string manifestPath)
        {
            var body = ManifestBody(
                options.Settings.Database.Trim(), createdUtc,
                ordered, outcomes);
            var seal = Seal(body, options.SealKey!);
            // الجسم نص حرفي مختوم كما هو: إعادة تنسيق JSON
            // عند الكتابة/القراءة كانت ستغيّر البايتات وتكسر
            // الختم على لقطة سليمة (كشفته بروفة 67).
            var document = new Dictionary<string, object?>
            {
                ["format"] = "triplea-offline-snapshot-v1",
                ["bodyJson"] = body,
                ["sealHmacSha256"] = seal
            };
            File.WriteAllText(
                manifestPath,
                JsonSerializer.Serialize(document,
                    new JsonSerializerOptions
                    { WriteIndented = true }),
                Encoding.UTF8);
        }

        private static string ManifestBody(
            string database, DateTimeOffset createdUtc,
            IReadOnlyList<PgTableDescriptor> ordered,
            IReadOnlyList<PgReverseTableOutcome> outcomes)
        {
            var byName = outcomes.ToDictionary(
                o => o.Table, StringComparer.OrdinalIgnoreCase);
            var body = new
            {
                sourceDatabase = database,
                createdUtc = createdUtc.ToString(
                    "o", CultureInfo.InvariantCulture),
                mode = "offline-read-only",
                tables = ordered.Select(table =>
                {
                    var outcome = byName[table.Name];
                    return new
                    {
                        name = table.Name,
                        rows = outcome.Rows,
                        checksum = outcome.Checksum,
                        minKey = outcome.MinKey,
                        maxKey = outcome.MaxKey,
                        minKeyText = outcome.MinKeyText,
                        maxKeyText = outcome.MaxKeyText,
                        moneySums = outcome.MoneySums
                            .OrderBy(p => p.Key,
                                StringComparer.Ordinal)
                            .ToDictionary(
                                p => p.Key,
                                p => p.Value.ToString(
                                    CultureInfo.InvariantCulture)),
                        columns = table.Columns.Select(c => new
                        {
                            name = c.Name,
                            kind = c.ClrKind.ToString(),
                            isPrimaryKey = c.IsPrimaryKey,
                            primaryKeyOrdinal =
                                c.PrimaryKeyOrdinal,
                            isMoney = c.IsMoney,
                            isNullable = c.IsNullable,
                            dateSemantics =
                                c.DateSemantics.ToString()
                        }).ToList(),
                        dependsOn = table.Dependencies
                    };
                }).ToList()
            };
            return JsonSerializer.Serialize(body);
        }

        internal static string Seal(string body, byte[] key)
        {
            using var hmac = new HMACSHA256(key);
            return Convert.ToHexString(
                hmac.ComputeHash(Encoding.UTF8.GetBytes(body)))
                .ToLowerInvariant();
        }

        /// <summary>
        /// تحقق ختم لقطة أوفلاين قبل أي قراءة عمل منها: ختم
        /// HMAC ثم إعادة حساب عدّ/بصمة/مجاميع كل جدول من ملف
        /// SQLite نفسه (قراءة فقط)، وتاريخ إنشاء داخل البيان
        /// المختوم لا مستقبلي ولا أقدم من maxAge إن مُرّر،
        /// ولا جدول في الملف خارج البيان ولا جدول مكرر فيه.
        /// أي عبث/تلف = قائمة أخطاء عربية لا استثناء منهار.
        /// </summary>
        public static async Task<IReadOnlyList<string>>
            VerifySealedSnapshotAsync(
                string sqlitePath, byte[] sealKey,
                CancellationToken cancellationToken = default,
                DateTimeOffset? nowUtc = null,
                TimeSpan? maxAge = null)
        {
            var errors = new List<string>();
            var manifestPath = sqlitePath + ".seal.json";
            if (!File.Exists(sqlitePath)
                || !File.Exists(manifestPath))
                return new[]
                {
                    "اللقطة المختومة أو بيان ختمها غير موجود."
                };
            if (sealKey is null || sealKey.Length < 32)
                return new[]
                {
                    "مفتاح ختم اللقطة قصير؛ 32 بايت على الأقل "
                    + "من مخزن الجهاز المحمي."
                };
            JsonDocument doc;
            JsonDocument bodyDoc;
            string bodyText;
            JsonElement sealElement;
            try
            {
                doc = JsonDocument.Parse(File.ReadAllText(
                    manifestPath, Encoding.UTF8));
                var root = doc.RootElement;
                if (!root.TryGetProperty(
                        "bodyJson", out var bodyJson)
                    || !root.TryGetProperty(
                        "sealHmacSha256", out sealElement)
                    || bodyJson.ValueKind != JsonValueKind.String
                    || sealElement.ValueKind
                        != JsonValueKind.String)
                {
                    doc.Dispose();
                    return new[]
                    {
                        "بيان ختم اللقطة ناقص البنية."
                    };
                }
                bodyText = bodyJson.GetString() ?? "";
                bodyDoc = JsonDocument.Parse(bodyText);
            }
            catch (Exception ex) when (
                ex is JsonException or IOException
                    or UnauthorizedAccessException)
            {
                return new[]
                {
                    "بيان ختم اللقطة تالف أو غير مقروء: "
                    + ex.Message
                };
            }
            using var docOwned = doc;
            using var bodyDocOwned = bodyDoc;
            var body = bodyDoc.RootElement;
            var expectedSeal = Seal(bodyText, sealKey);
            // تاريخ اللقطة جزء من البيان المختوم: مستقبلي
            // (بهامش انحراف ساعة 5 دقائق) أو أقدم من الحد
            // الممرر = لقطة لا تُقرأ كأنها حالية.
            var now = nowUtc ?? DateTimeOffset.UtcNow;
            if (!body.TryGetProperty(
                    "createdUtc", out var createdElement)
                || !DateTimeOffset.TryParse(
                    createdElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var createdUtc))
                errors.Add(
                    "تاريخ إنشاء اللقطة غائب أو غير مقروء "
                    + "في بيان الختم.");
            else if (createdUtc > now.AddMinutes(5))
                errors.Add(
                    "تاريخ إنشاء اللقطة في المستقبل؛ "
                    + "لا يُوثق بها.");
            else if (maxAge is not null
                     && now - createdUtc > maxAge.Value)
                errors.Add(
                    "اللقطة أقدم من الحد المسموح "
                    + $"({maxAge.Value.TotalHours:0.#} ساعة)؛ "
                    + "حدّثها من الخادم قبل القراءة منها.");
            if (!body.TryGetProperty("tables", out var tablesElement)
                || tablesElement.ValueKind
                    != JsonValueKind.Array)
                return new[]
                {
                    "بيان ختم اللقطة بلا قائمة جداول."
                };
            var actualSeal = sealElement.GetString() ?? "";
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(expectedSeal),
                    Encoding.ASCII.GetBytes(
                        actualSeal.ToLowerInvariant())))
                errors.Add(
                    "ختم اللقطة لا يطابق بيانها؛ عُبث بالبيان "
                    + "أو المفتاح غير مفتاح الجهاز.");

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = sqlitePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            await using var sqlite = new SqliteConnection(
                builder.ConnectionString);
            await sqlite.OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            var manifestTables = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var tableElement in tablesElement
                         .EnumerateArray())
            {
                PgTableDescriptor descriptor;
                try
                {
                    descriptor = DescriptorFromManifest(
                        tableElement);
                }
                catch (Exception ex) when (
                    ex is JsonException or KeyNotFoundException
                        or InvalidOperationException
                        or FormatException)
                {
                    errors.Add(
                        "وصف جدول في بيان الختم تالف: "
                        + ex.Message);
                    continue;
                }
                if (!manifestTables.Add(descriptor.Name))
                {
                    errors.Add(
                        $"جدول {descriptor.Name} مكرر في "
                        + "بيان الختم.");
                    continue;
                }
                IReadOnlyList<PgCopyRow> rows;
                try
                {
                    rows = await ReadSqliteRowsAsync(
                        sqlite, null, descriptor,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add(
                        $"جدول اللقطة {descriptor.Name} لا "
                        + "يُقرأ: " + ex.Message);
                    continue;
                }
                var outcome = SnapshotOf(descriptor, rows);
                if (outcome.Rows != tableElement
                        .GetProperty("rows").GetInt64())
                    errors.Add(
                        $"عدد صفوف {descriptor.Name} في اللقطة "
                        + "لا يطابق بيان الختم.");
                if (!string.Equals(
                        outcome.Checksum,
                        tableElement.GetProperty("checksum")
                            .GetString(),
                        StringComparison.OrdinalIgnoreCase))
                    errors.Add(
                        $"بصمة محتوى {descriptor.Name} في اللقطة "
                        + "لا تطابق بيان الختم؛ عُبث بالبيانات.");
                foreach (var sum in tableElement
                             .GetProperty("moneySums")
                             .EnumerateObject())
                {
                    var expected = decimal.Parse(
                        sum.Value.GetString()!,
                        CultureInfo.InvariantCulture);
                    if (!outcome.MoneySums.TryGetValue(
                            sum.Name, out var actual)
                        || actual != expected)
                        errors.Add(
                            $"مجموع فلوس {descriptor.Name}."
                            + $"{sum.Name} في اللقطة لا يطابق "
                            + "بيان الختم.");
                }
            }
            // جدول في الملف خارج البيان = بيانات غير مختومة
            // لا يجوز أن تُقرأ ضمن لقطة موثقة.
            await using (var listCommand = sqlite.CreateCommand())
            {
                listCommand.CommandText =
                    "SELECT name FROM sqlite_master "
                    + "WHERE type = 'table' "
                    + "AND name NOT LIKE 'sqlite_%'";
                await using var reader = await listCommand
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken)
                           .ConfigureAwait(false))
                {
                    var name = reader.GetString(0);
                    if (!manifestTables.Contains(name))
                        errors.Add(
                            $"جدول {name} في ملف اللقطة خارج "
                            + "بيان الختم؛ بيانات غير مختومة.");
                }
            }
            return errors;
        }

        private static PgTableDescriptor DescriptorFromManifest(
            JsonElement tableElement)
        {
            var columns = tableElement.GetProperty("columns")
                .EnumerateArray()
                .Select(c => new PgColumnDescriptor(
                    c.GetProperty("name").GetString()!,
                    Enum.Parse<PgClrKind>(
                        c.GetProperty("kind").GetString()!),
                    IsNullable: c.GetProperty("isNullable")
                        .GetBoolean(),
                    IsPrimaryKey: c.GetProperty("isPrimaryKey")
                        .GetBoolean(),
                    PrimaryKeyOrdinal: c.TryGetProperty(
                            "primaryKeyOrdinal", out var ordinal)
                        ? ordinal.GetInt32()
                        : 0,
                    IsMoney: c.GetProperty("isMoney")
                        .GetBoolean(),
                    DateSemantics: Enum.Parse<PgDateSemantics>(
                        c.GetProperty("dateSemantics")
                            .GetString()!)))
                .ToList();
            var dependsOn = tableElement
                .GetProperty("dependsOn").EnumerateArray()
                .Select(d => d.GetString()!).ToList();
            return new PgTableDescriptor(
                tableElement.GetProperty("name").GetString()!,
                columns, DependsOn: dependsOn);
        }

        // ---------- تحويلات قيم ----------

        private static object NormalizePgValue(
            PgColumnDescriptor column, object raw) =>
            column.ClrKind switch
            {
                PgClrKind.DateTime when raw is DateTime moment =>
                    DateTime.SpecifyKind(
                        moment.Kind == DateTimeKind.Local
                            ? moment.ToUniversalTime()
                            : moment,
                        DateTimeKind.Unspecified),
                PgClrKind.DateTime when raw is DateOnly day =>
                    day.ToDateTime(TimeOnly.MinValue),
                PgClrKind.DateTimeOffset
                    when raw is DateTimeOffset offset =>
                    offset.ToUniversalTime(),
                PgClrKind.DateOnly when raw is DateTime day =>
                    DateOnly.FromDateTime(day),
                PgClrKind.TimeOnly when raw is TimeSpan span =>
                    TimeOnly.FromTimeSpan(span),
                PgClrKind.Int32 or PgClrKind.EnumInt32
                    when raw is long wide => (int)wide,
                _ => raw
            };

        private static object? ToSqliteValue(
            PgColumnDescriptor column, object? value)
        {
            if (value is null)
                return null;
            return column.ClrKind switch
            {
                PgClrKind.Boolean => (bool)value ? 1L : 0L,
                PgClrKind.Decimal => ((decimal)value).ToString(
                    CultureInfo.InvariantCulture),
                PgClrKind.Guid => ((Guid)value).ToString("D"),
                PgClrKind.DateTime => ((DateTime)value).ToString(
                    "o", CultureInfo.InvariantCulture),
                PgClrKind.DateTimeOffset =>
                    ((DateTimeOffset)value).ToUniversalTime()
                    .ToString("o", CultureInfo.InvariantCulture),
                PgClrKind.DateOnly => ((DateOnly)value).ToString(
                    "o", CultureInfo.InvariantCulture),
                PgClrKind.TimeOnly => ((TimeOnly)value).ToString(
                    "o", CultureInfo.InvariantCulture),
                PgClrKind.Single => (double)(float)value,
                _ => value
            };
        }

        private static object NormalizeSqliteValue(
            PgColumnDescriptor column, object raw) =>
            column.ClrKind switch
            {
                PgClrKind.Boolean => Convert.ToInt64(
                    raw, CultureInfo.InvariantCulture) != 0,
                PgClrKind.Decimal => decimal.Parse(
                    Convert.ToString(
                        raw, CultureInfo.InvariantCulture)!,
                    CultureInfo.InvariantCulture),
                PgClrKind.Guid => Guid.Parse(
                    Convert.ToString(
                        raw, CultureInfo.InvariantCulture)!),
                PgClrKind.DateTime => DateTime.SpecifyKind(
                    DateTime.Parse(
                        Convert.ToString(
                            raw, CultureInfo.InvariantCulture)!,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind),
                    DateTimeKind.Unspecified),
                PgClrKind.DateTimeOffset => DateTimeOffset.Parse(
                    Convert.ToString(
                        raw, CultureInfo.InvariantCulture)!,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind)
                    .ToUniversalTime(),
                PgClrKind.DateOnly => DateOnly.Parse(
                    Convert.ToString(
                        raw, CultureInfo.InvariantCulture)!,
                    CultureInfo.InvariantCulture),
                PgClrKind.TimeOnly => TimeOnly.Parse(
                    Convert.ToString(
                        raw, CultureInfo.InvariantCulture)!,
                    CultureInfo.InvariantCulture),
                PgClrKind.Int32 or PgClrKind.EnumInt32 =>
                    Convert.ToInt32(
                        raw, CultureInfo.InvariantCulture),
                PgClrKind.Int64 => Convert.ToInt64(
                    raw, CultureInfo.InvariantCulture),
                PgClrKind.Single => (float)Convert.ToDouble(
                    raw, CultureInfo.InvariantCulture),
                PgClrKind.Double => Convert.ToDouble(
                    raw, CultureInfo.InvariantCulture),
                _ => raw
            };

        internal static string BuildCreateSqliteTable(
            PgTableDescriptor table)
        {
            var keyColumns = table.PrimaryKeyColumns;
            var definitions = table.Columns.Select(column =>
            {
                var type = column.ClrKind switch
                {
                    PgClrKind.Boolean or PgClrKind.Int32
                        or PgClrKind.Int64
                        or PgClrKind.EnumInt32 => "INTEGER",
                    PgClrKind.Double or PgClrKind.Single => "REAL",
                    PgClrKind.Bytes => "BLOB",
                    _ => "TEXT"
                };
                var definition =
                    $"{Quote(column.Name)} {type}";
                if (column.IsPrimaryKey && keyColumns.Count == 1)
                    // NOT NULL صراحة: مفتاح نصي مفرد في SQLite
                    // يقبل NULL تاريخيًا بلا هذا القيد.
                    definition += " NOT NULL PRIMARY KEY";
                else if (column.IsPrimaryKey || !column.IsNullable)
                    definition += " NOT NULL";
                return definition;
            }).ToList();
            if (keyColumns.Count > 1)
                definitions.Add(
                    "PRIMARY KEY ("
                    + string.Join(", ",
                        keyColumns.Select(c => Quote(c.Name)))
                    + ")");
            return $"CREATE TABLE {Quote(table.Name)} "
                   + $"({string.Join(", ", definitions)})";
        }

        private static async Task RunSqliteAsync(
            SqliteConnection sqlite, SqliteTransaction tx,
            string sql, CancellationToken cancellationToken)
        {
            await using var command = sqlite.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        private static void ValidateOptions(
            PgReverseCopyOptions options)
        {
            ArgumentNullException.ThrowIfNull(options.Settings);
            if (!options.Settings.Enabled)
                throw new InvalidOperationException(
                    "PostgreSQL غير مفعَّل صراحة؛ المصدر العكسي "
                    + "لا يفعّله ضمنيًا.");
            var errors = options.Settings.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "إعداد PostgreSQL غير صالح: "
                    + string.Join("؛ ", errors));
            if (string.IsNullOrEmpty(options.Secret))
                throw new InvalidOperationException(
                    "سرّ PostgreSQL لهذا الجهاز غير محفوظ.");
            if (options.Tables is null
                || options.Tables.Count == 0)
                throw new InvalidOperationException(
                    "لا جداول موصوفة للمصدر العكسي.");
            if (string.IsNullOrWhiteSpace(
                    options.TargetSqlitePath))
                throw new InvalidOperationException(
                    "مسار ملف SQLite الهدف غير محدد.");
            if (options.SealedSnapshot
                && (options.SealKey is null
                    || options.SealKey.Length < 32))
                throw new InvalidOperationException(
                    "لقطة مختومة بلا مفتاح ختم كافٍ (32 بايت "
                    + "على الأقل من مخزن الجهاز المحمي) مرفوضة؛ "
                    + "لا ختم شكليًا.");
        }

        private static string Quote(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.SetAttributes(
                        path, FileAttributes.Normal);
                    File.Delete(path);
                }
            }
            catch
            {
                // بقايا مؤقتة موسومة؛ لا تحجب النتيجة.
            }
        }
    }
}
