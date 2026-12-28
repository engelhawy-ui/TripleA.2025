using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Npgsql;
using NpgsqlTypes;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 مهمة 63 — أداة ترحيل تنفّذ فعليًا، لا خطة فقط:
    /// لقطة SQLite متسقة بمعاملة قراءة واحدة، نسخ COPY ثنائي
    /// إلى PostgreSQL بترتيب تبعيات FK وبمفاتيح محفوظة كما
    /// هي، إلى مخطط EF قائم أُنشئ بخط أساس PostgreSQL
    /// إداريًا (وضع ExistingEfSchema؛ إنشاء المخطط من
    /// الناسخ يبقى لبروفات معزولة فقط)، ضبط sequences
    /// على MAX بعد النسخ وقبل
    /// الالتزام، مطابقة عدد/مجاميع فلوس/بصمة محتوى لكل جدول
    /// قبل الالتزام (عبر <see cref="SqliteToPostgresCopier"/>:
    /// أي فرق = تراجع كامل)، ومرفقات تُنسخ لجذر خادم ببصمة
    /// SHA-256 عبر منطقة تجهيز لا تصل مكانها النهائي إلا بعد
    /// التزام قاعدة البيانات.
    ///
    /// بوابات صارمة: تفعيل صريح، تأكيد بكتابة اسم قاعدة
    /// الهدف، تدقيق نموذج بلا موانع، هدف فارغ، مصدر يُفتح
    /// للقراءة فقط فلا يُلمس. PostgreSQL هي قاعدة التشغيل
    /// الأساسية؛ SQLite مصدر استيراد قديم/تجربة معزولة فقط.
    /// مفاتيح أساسية عددية/نصية/Guid مفردة أو مركبة،
    /// ودورات FK تُنسخ على مرحلتين (تفريغ ثم ملء) مع قيود
    /// FK مؤجلة الفحص داخل معاملة النسخ فقط: تُفحص كلها
    /// قبل الالتزام وتُعاد فورية غير قابلة للتأجيل، فلا
    /// يبقى مخطط أضعف بعد الترحيل ولا يمر يتيم. عمود
    /// Version بايتات مرفوض حتى يُحسم xmin مقابل bigint.
    /// </summary>

    public sealed record PostgresMigrationOptions(
        string SourceSqlitePath,
        PostgresDeviceSettings Settings,
        string Secret,
        IReadOnlyList<PgTableDescriptor> Tables,
        string ConfirmDatabaseName,
        int BatchSize = 5000,
        decimal MoneyTolerance = 0m,
        string? AttachmentSourceRoot = null,
        string? AttachmentTargetRoot = null,
        bool ExistingEfSchema = false);

    public sealed record PgAttachmentCopyReport(
        int FilesCopied,
        int FilesSkippedIdentical,
        long BytesCopied,
        string? TargetRoot);

    public sealed record PostgresMigrationResult(
        PgCopyResult Copy,
        IReadOnlyList<string> OrderedTables,
        PgAttachmentCopyReport Attachments,
        TimeSpan Duration);

    /// <summary>
    /// أسماء PostgreSQL تُقتطع صامتًا عند 63 بايت
    /// (NAMEDATALEN-1): اسما قيدين طويلين يختلفان بعد
    /// البايت 63 يتصادمان (كشفته بروفة 64 الأوسع على
    /// جداول النموذج الطويلة: FK على ParentId وآخر على
    /// SelfParentId لنفس الجدول). التقصير هنا حتمي:
    /// بادئة مقروءة + بصمة قصيرة من الاسم الكامل، فلا
    /// تصادم ولا اقتطاع صامت. الأسماء القصيرة لا تُمَس.
    /// </summary>
    internal static class PgIdentifier
    {
        internal const int MaxBytes = 63;

        internal static string Shorten(string name)
        {
            if (Encoding.UTF8.GetByteCount(name) <= MaxBytes)
                return name;
            var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(name)))
                .ToLowerInvariant()[..10];
            // 52 بايت بادئة + "_" + 10 بصمة = 63 كحد أقصى؛
            // القص على حد حرف لا يكسر UTF-8 متعدد البايتات.
            var prefix = name;
            while (Encoding.UTF8.GetByteCount(prefix) > 52)
                prefix = prefix[..^1];
            return prefix + "_" + hash;
        }
    }

    public static class PostgresMigrationExecutor
    {
        public static async Task<PostgresMigrationResult> ExecuteAsync(
            PostgresMigrationOptions options,
            IProgress<PgCopyProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            ValidateOptions(options);
            var ordered = OrderByDependencies(options.Tables);

            var audit = PostgresModelAudit.Audit(ordered);
            if (audit.Blockers > 0)
            {
                var blockers = audit.Findings
                    .Where(f => f.Severity == PgFindingSeverity.Blocker)
                    .Take(10)
                    .Select(f => $"{f.Code} {f.Table}"
                                 + (f.Column is null
                                     ? "" : "." + f.Column));
                throw new InvalidOperationException(
                    $"تدقيق النموذج فيه {audit.Blockers} مانعًا؛ " +
                    "الترحيل مرفوض حتى تُرفع، وأولها: "
                    + string.Join("؛ ", blockers));
            }
            foreach (var table in ordered)
            foreach (var column in table.Columns)
            {
                if (column.IsConcurrencyToken
                    && column.ClrKind == PgClrKind.Bytes)
                    throw new InvalidOperationException(
                        $"عمود التزامن {table.Name}.{column.Name} " +
                        "بايتات (rowversion) لا مقابل له؛ احسم " +
                        "xmin مقابل bigint قبل الترحيل.");
            }

            var started = DateTimeOffset.UtcNow;
            var staging = StageAttachments(options);
            try
            {
                await using var source = new SqliteSnapshotSource(
                    options.SourceSqlitePath);
                await source.OpenAsync(cancellationToken)
                    .ConfigureAwait(false);
                var target = new NpgsqlCopyTarget(
                    options.Settings, options.Secret, ordered,
                    options.ExistingEfSchema);
                var copier = new SqliteToPostgresCopier(
                    source, target,
                    new PgCopyOptions(
                        options.BatchSize, options.MoneyTolerance,
                        RequireEmptyTarget: true,
                        // مخطط الناسخ القديم يؤجل FK داخل
                        // معاملة النسخ؛ مخطط EF قيوده فورية
                        // فيعتمد الترتيب والمرحلتين للدورات.
                        TargetDefersForeignKeyChecks:
                            !options.ExistingEfSchema));
                var copy = await copier.CopyAsync(
                    ordered, progress, cancellationToken)
                    .ConfigureAwait(false);
                if (!copy.Committed)
                {
                    var diffs = copy.Reconciliation.Tables
                        .Where(t => t.Status != PgReconciliationStatus.Match)
                        .Take(10)
                        .Select(t =>
                            $"{t.Table}: صفوف {t.SourceRows}/"
                            + $"{t.TargetRows} بصمة "
                            + (t.ChecksumMatches == true ? "مطابقة" : "مختلفة")
                            + (t.MoneyDifferences.Count == 0
                                ? ""
                                : " فلوس " + string.Join(", ",
                                    t.MoneyDifferences.Select(d =>
                                        $"{d.Column} فرق {d.Difference}"))));
                    throw new InvalidOperationException(
                        "لم تتطابق لقطتا المصدر والهدف فتُراجع عن " +
                        "النسخ كله ولم يبقَ هدف نصف منسوخ. الفروق: "
                        + string.Join("؛ ", diffs));
                }

                var attachments = CommitStagedAttachments(
                    options, staging);
                staging = null;
                return new PostgresMigrationResult(
                    copy,
                    ordered.Select(t => t.Name).ToList(),
                    attachments,
                    DateTimeOffset.UtcNow - started);
            }
            finally
            {
                if (staging is not null)
                    DeleteStagingQuietly(staging);
            }
        }

        private static void ValidateOptions(
            PostgresMigrationOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.SourceSqlitePath)
                || !File.Exists(options.SourceSqlitePath))
                throw new InvalidOperationException(
                    "ملف قاعدة SQLite المصدر غير موجود؛ الترحيل " +
                    "يقرأ لقطة ملف قائم ولا ينشئ مصدرًا فارغًا.");
            if (options.Settings is null || !options.Settings.Enabled)
                throw new InvalidOperationException(
                    "PostgreSQL غير مفعَّل صراحة في إعدادات هذا " +
                    "الجهاز؛ الترحيل لا يفعّله ضمنيًا.");
            var errors = options.Settings.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "إعداد PostgreSQL غير صالح: "
                    + string.Join("؛ ", errors));
            if (string.IsNullOrEmpty(options.Secret))
                throw new InvalidOperationException(
                    "سرّ PostgreSQL لهذا الجهاز غير محفوظ.");
            if (!string.Equals(
                    options.ConfirmDatabaseName?.Trim(),
                    options.Settings.Database.Trim(),
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "تأكيد الترحيل لا يطابق اسم قاعدة الهدف؛ " +
                    "اكتب اسم القاعدة حرفيًا حتى لا يُرحَّل إلى " +
                    "هدف غير مقصود.");
            if (options.Tables is null || options.Tables.Count == 0)
                throw new InvalidOperationException(
                    "لا جداول موصوفة للترحيل.");
            if ((options.AttachmentSourceRoot is null)
                != (options.AttachmentTargetRoot is null))
                throw new InvalidOperationException(
                    "جذرا المرفقات (المصدر والهدف) يُعطيان معًا " +
                    "أو يُتركان معًا.");
            if (options.AttachmentSourceRoot is not null
                && !Directory.Exists(options.AttachmentSourceRoot))
                throw new InvalidOperationException(
                    "جذر مرفقات المصدر غير موجود.");
        }

        /// <summary>
        /// ترتيب نسخ بتبعيات FK: المُشار إليه قبل المُشير،
        /// ودورة FK مجموعة واحدة بترتيب إدخالها تُنسخ على
        /// مرحلتين (لا خطأ يوقف الترحيل كما قبل 63/64).
        /// تبعية خارج القائمة تُترك (موجودة في الهدف سلفًا).
        /// </summary>
        public static IReadOnlyList<PgTableDescriptor>
            OrderByDependencies(
                IReadOnlyList<PgTableDescriptor> tables)
        {
            ArgumentNullException.ThrowIfNull(tables);
            return PgCopyPlanner.Order(tables);
        }

        // ---------- المرفقات: تجهيز ببصمة ثم نقل بعد الالتزام ----------

        private sealed record StagedAttachments(
            string StagingRoot,
            IReadOnlyList<(string Relative, string Hash, long Bytes)>
                Files);

        private static StagedAttachments? StageAttachments(
            PostgresMigrationOptions options)
        {
            if (options.AttachmentSourceRoot is null)
                return null;
            var sourceRoot = Path.GetFullPath(
                options.AttachmentSourceRoot);
            var targetRoot = Path.GetFullPath(
                options.AttachmentTargetRoot!);
            Directory.CreateDirectory(targetRoot);
            var stagingRoot = Path.Combine(
                targetRoot, ".triplea-staging-"
                            + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingRoot);
            var files =
                new List<(string, string, long)>();
            foreach (var file in Directory.EnumerateFiles(
                         sourceRoot, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(sourceRoot, file);
                var staged = Path.Combine(stagingRoot, relative);
                Directory.CreateDirectory(
                    Path.GetDirectoryName(staged)!);
                File.Copy(file, staged, overwrite: false);
                var sourceHash = Sha256Hex(file);
                if (!string.Equals(
                        sourceHash, Sha256Hex(staged),
                        StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"بصمة المرفق {relative} بعد النسخ لا " +
                        "تطابق المصدر؛ الترحيل توقف قبل قاعدة " +
                        "البيانات.");
                files.Add((relative, sourceHash,
                    new FileInfo(file).Length));
            }
            return new StagedAttachments(stagingRoot, files);
        }

        private static PgAttachmentCopyReport CommitStagedAttachments(
            PostgresMigrationOptions options,
            StagedAttachments? staging)
        {
            if (staging is null)
                return new PgAttachmentCopyReport(0, 0, 0, null);
            var targetRoot = Path.GetFullPath(
                options.AttachmentTargetRoot!);
            var copied = 0;
            var skipped = 0;
            long bytes = 0;
            foreach (var (relative, hash, size) in staging.Files)
            {
                var destination = Path.Combine(targetRoot, relative);
                if (File.Exists(destination)
                    && string.Equals(
                        Sha256Hex(destination), hash,
                        StringComparison.Ordinal))
                {
                    skipped++;
                    continue;
                }
                Directory.CreateDirectory(
                    Path.GetDirectoryName(destination)!);
                File.Move(
                    Path.Combine(staging.StagingRoot, relative),
                    destination, overwrite: true);
                if (!string.Equals(
                        Sha256Hex(destination), hash,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"بصمة المرفق {relative} في جذر الخادم " +
                        "لا تطابق المصدر بعد النقل.");
                copied++;
                bytes += size;
            }
            DeleteStagingQuietly(staging);
            return new PgAttachmentCopyReport(
                copied, skipped, bytes, targetRoot);
        }

        private static void DeleteStagingQuietly(
            StagedAttachments staging)
        {
            try
            {
                if (Directory.Exists(staging.StagingRoot))
                    Directory.Delete(staging.StagingRoot, true);
            }
            catch
            {
                // بقايا تجهيز موسومة بالاسم لا تصل مكانًا نهائيًا.
            }
        }

        private static string Sha256Hex(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(
                SHA256.HashData(stream));
        }
    }

    /// <summary>
    /// مصدر لقطة SQLite متسقة: فتح للقراءة فقط ومعاملة قراءة
    /// واحدة تثبّت اللقطة طوال النسخ (WAL)، فلا تُقرأ جداول
    /// من لحظات مختلفة. التواريخ تُطبَّع لقيمة حائط بلا نوع
    /// منطقة حتى تقارن بصمتها ببصمة الهدف عدلًا، و
    /// DateTimeOffset إلى UTC.
    /// </summary>
    public sealed class SqliteSnapshotSource
        : IPgCopySource, IAsyncDisposable
    {
        private readonly string _path;
        private SqliteConnection? _connection;
        private SqliteTransaction? _transaction;

        public SqliteSnapshotSource(string path) =>
            _path = path ?? throw new ArgumentNullException(nameof(path));

        public async Task OpenAsync(
            CancellationToken cancellationToken = default)
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = _path,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private,
                Pooling = false
            };
            _connection = new SqliteConnection(builder.ConnectionString);
            await _connection.OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            _transaction = _connection.BeginTransaction(deferred: true);
            // قراءة أولى تثبّت لقطة WAL عند هذه اللحظة.
            await using var pin = _connection.CreateCommand();
            pin.Transaction = _transaction;
            pin.CommandText = "SELECT count(*) FROM sqlite_master";
            await pin.ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<PgCopyRow>> ReadBatchAsync(
            PgTableDescriptor table, PgCopyKey? afterKey,
            int batchSize, CancellationToken cancellationToken)
        {
            if (_connection is null)
                throw new InvalidOperationException(
                    "مصدر لقطة SQLite لم يُفتح بعد.");
            var keyColumns = table.PrimaryKeyColumns;
            if (keyColumns.Count == 0)
                throw new InvalidOperationException(
                    $"الجدول {table.Name} بلا مفتاح أساسي في الوصف.");
            var columns = string.Join(", ",
                table.Columns.Select(c => QuoteSqlite(c.Name)));
            // ترتيب قانوني واحد لكل مكوّن مفتاح: نص BINARY
            // (بايتات UTF-8) وGuid بنصه الصغير الأحرف، حتى
            // يطابق مقارنة PgCopyKey وبصمة الهدف.
            var orderBy = string.Join(", ",
                keyColumns.Select(KeyOrderExpression));
            await using var command = _connection.CreateCommand();
            command.Transaction = _transaction;
            var where = "";
            if (afterKey is not null)
            {
                if (afterKey.Values.Count != keyColumns.Count)
                    throw new InvalidOperationException(
                        $"مفتاح ترقيم الجدول {table.Name} بعدد " +
                        "مكوّنات لا يطابق مفتاحه الأساسي.");
                // مقارنة صف قيم للمركب: (a, b) > (?, ?) بترتيب
                // المفتاح نفسه، لا شروط OR متداخلة تُخطئ حدود
                // الدفعات عند تساوي مكوّن أول.
                where = " WHERE (" + orderBy + ") > ("
                    + string.Join(", ", keyColumns.Select(
                        (_, i) => "$k" + i)) + ")";
                for (var i = 0; i < keyColumns.Count; i++)
                {
                    command.Parameters.AddWithValue(
                        "$k" + i,
                        KeyParameterValue(
                            keyColumns[i], afterKey.Values[i]!));
                }
            }
            command.CommandText =
                $"SELECT {columns} FROM {QuoteSqlite(table.Name)}"
                + where
                + $" ORDER BY {orderBy} ASC"
                + " LIMIT $limit";
            command.Parameters.AddWithValue("$limit", batchSize);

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
                    var raw = reader.IsDBNull(i)
                        ? null
                        : reader.GetValue(i);
                    values[column.Name] =
                        NormalizeSourceValue(column, raw);
                }
                rows.Add(new PgCopyRow(
                    KeyFromValues(table, values), values));
            }
            return rows;
        }

        /// <summary>تعبير ترتيب/مقارنة مكوّن مفتاح في SQLite.</summary>
        internal static string KeyOrderExpression(
            PgColumnDescriptor column) => column.ClrKind switch
        {
            PgClrKind.Text =>
                QuoteSqlite(column.Name) + " COLLATE BINARY",
            // Guid مخزن نصًا: الصغير الأحرف هو القانوني،
            // فالمقارنة على lower() لا على شكل التخزين.
            PgClrKind.Guid =>
                "lower(" + QuoteSqlite(column.Name) + ")",
            _ => QuoteSqlite(column.Name)
        };

        private static object KeyParameterValue(
            PgColumnDescriptor column, object value) =>
            column.ClrKind switch
            {
                PgClrKind.Guid when value is Guid id =>
                    id.ToString("D"),
                PgClrKind.Guid when value is string text
                    && Guid.TryParse(text, out var parsed) =>
                    parsed.ToString("D"),
                PgClrKind.Int32 or PgClrKind.Int64 =>
                    Convert.ToInt64(
                        value, CultureInfo.InvariantCulture),
                _ => value
            };

        /// <summary>مفتاح صف من قيم أعمدة مفتاحه بترتيب المفتاح.</summary>
        internal static PgCopyKey KeyFromValues(
            PgTableDescriptor table,
            IReadOnlyDictionary<string, object?> values) =>
            new(table.PrimaryKeyColumns
                .Select(column => values[column.Name])
                .ToList());

        private static object? NormalizeSourceValue(
            PgColumnDescriptor column, object? raw)
        {
            if (raw is null or DBNull)
                return null;
            switch (column.ClrKind)
            {
                case PgClrKind.DateTime when raw is string text
                    && DateTime.TryParse(
                        text, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var moment):
                    // قيمة الحائط كما هي بلا منطقة: الهدف يحفظها
                    // ويعيدها بنفس الأرقام فتتطابق البصمة.
                    return DateTime.SpecifyKind(
                        moment, DateTimeKind.Unspecified);
                case PgClrKind.DateTimeOffset when raw is string text
                    && DateTimeOffset.TryParse(
                        text, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var offset):
                    return offset.ToUniversalTime();
                default:
                    return raw;
            }
        }

        internal static string QuoteSqlite(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";

        public async ValueTask DisposeAsync()
        {
            if (_transaction is not null)
                await _transaction.DisposeAsync().ConfigureAwait(false);
            if (_connection is not null)
                await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// وصف جداول من مخطط SQLite نفسه (لأداة الترحيل على ملف
    /// وهمي/مستقل): أنواع معلنة ومفاتيح وتبعيات FK وقيود
    /// فريدة. وصف نموذج EF أدق للبرنامج الحي (فلوس/دلالات
    /// تاريخ) وهو ما تستعمله الصفحة؛ هذا لا يخترع فلوسًا.
    /// </summary>
    public static class SqliteSchemaDescriptorBuilder
    {
        public static IReadOnlyList<PgTableDescriptor> Build(
            string sqlitePath)
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = sqlitePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            using var connection =
                new SqliteConnection(builder.ConnectionString);
            connection.Open();
            var tables = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT name FROM sqlite_master WHERE type='table'"
                    + " AND name NOT LIKE 'sqlite_%' ORDER BY name";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    tables.Add(reader.GetString(0));
            }
            return tables
                .Select(name => BuildTable(connection, name))
                .ToList();
        }

        private static PgTableDescriptor BuildTable(
            SqliteConnection connection, string table)
        {
            var columns = ReadColumns(connection, table);
            // هوية مولّدة لمفتاح عددي مفرد فقط: مركب فيه عمود
            // INTEGER ليس identity ولا sequence له.
            if (columns.Count(c => c.IsPrimaryKey) != 1)
            {
                columns = columns
                    .Select(c => c.IsIdentity
                        ? c with { IsIdentity = false }
                        : c)
                    .ToList();
            }

            var dependencies = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var foreignKeyGroups =
                new Dictionary<long, (string Principal,
                    List<(long Seq, string From, string? To)> Parts)>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    $"PRAGMA foreign_key_list({SqliteSnapshotSource.QuoteSqlite(table)})";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var id = reader.GetInt64(0);
                    var seq = reader.GetInt64(1);
                    var principal = reader.GetString(2);
                    var from = reader.GetString(3);
                    var to = reader.IsDBNull(4)
                        ? null : reader.GetString(4);
                    if (!foreignKeyGroups.TryGetValue(
                            id, out var group))
                        group = (principal,
                            new List<(long, string, string?)>());
                    group.Parts.Add((seq, from, to));
                    foreignKeyGroups[id] = group;
                    if (!string.Equals(
                            principal, table,
                            StringComparison.OrdinalIgnoreCase))
                        dependencies.Add(principal);
                }
            }
            var foreignKeys = new List<PgForeignKeyDescriptor>();
            foreach (var pair in foreignKeyGroups
                         .OrderBy(pair => pair.Key))
            {
                var parts = pair.Value.Parts
                    .OrderBy(part => part.Seq).ToList();
                // عمود مُشار إليه غائب في SQLite يعني مفتاح
                // الجدول المُشار إليه نفسه بترتيبه — لا "Id"
                // مفترضًا يكسر مفتاحًا نصيًا/مركبًا.
                var principalPk = parts.Any(part => part.To is null)
                    ? ReadColumns(connection, pair.Value.Principal)
                        .Where(c => c.IsPrimaryKey)
                        .OrderBy(c => c.PrimaryKeyOrdinal)
                        .Select(c => c.Name)
                        .ToList()
                    : null;
                var toColumns = parts
                    .Select((part, i) => part.To
                        ?? (principalPk is not null
                            && i < principalPk.Count
                            ? principalPk[i]
                            : throw new InvalidOperationException(
                                $"مفتاح خارجي في {table} يشير إلى " +
                                $"{pair.Value.Principal} بلا أعمدة " +
                                "مُشار إليها ولا مفتاح أساسي لها.")))
                    .ToList();
                foreignKeys.Add(new PgForeignKeyDescriptor(
                    PgIdentifier.Shorten(
                        $"FK_{table}_{pair.Value.Principal}_"
                        + string.Join(
                            "_", parts.Select(part => part.From))),
                    parts.Select(part => part.From).ToList(),
                    pair.Value.Principal,
                    toColumns));
            }

            var uniques = new List<PgUniqueConstraint>();
            var indexNames = new List<(string Name, bool Unique)>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    $"PRAGMA index_list({SqliteSnapshotSource.QuoteSqlite(table)})";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    // origin='pk' فهرس المفتاح الأساسي نفسه
                    // (نصي/مركب): قيد فريد مكرر فوقه عبث.
                    var origin = reader.FieldCount > 3
                        && !reader.IsDBNull(3)
                        ? reader.GetString(3)
                        : "c";
                    if (!string.Equals(
                            origin, "pk",
                            StringComparison.OrdinalIgnoreCase))
                        indexNames.Add((reader.GetString(1),
                            reader.GetInt64(2) != 0));
                }
            }
            foreach (var (indexName, unique) in indexNames.Where(
                         i => i.Unique))
            {
                var indexColumns = new List<string>();
                using var command = connection.CreateCommand();
                command.CommandText =
                    $"PRAGMA index_info({SqliteSnapshotSource.QuoteSqlite(indexName)})";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    if (!reader.IsDBNull(2))
                        indexColumns.Add(reader.GetString(2));
                if (indexColumns.Count > 0)
                    uniques.Add(new PgUniqueConstraint(
                        indexName, indexColumns));
            }

            return new PgTableDescriptor(
                table, columns, uniques,
                dependencies.OrderBy(
                    d => d, StringComparer.OrdinalIgnoreCase).ToList(),
                ForeignKeyList: foreignKeys);
        }

        private static List<PgColumnDescriptor> ReadColumns(
            SqliteConnection connection, string table)
        {
            var columns = new List<PgColumnDescriptor>();
            using var command = connection.CreateCommand();
            command.CommandText =
                $"PRAGMA table_info({SqliteSnapshotSource.QuoteSqlite(table)})";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(1);
                var declared = reader.IsDBNull(2)
                    ? "" : reader.GetString(2);
                var notNull = reader.GetInt64(3) != 0;
                // pk في table_info موضع العمود داخل المفتاح
                // (1-أساسي) لا مجرد علم: ترتيب المركب منه.
                var pkOrdinal = (int)reader.GetInt64(5);
                var pk = pkOrdinal > 0;
                var kind = KindFor(declared, pk);
                columns.Add(new PgColumnDescriptor(
                    name, kind,
                    StoreType: declared,
                    IsNullable: !notNull && !pk,
                    IsPrimaryKey: pk,
                    IsIdentity: pk
                        && declared.Contains(
                            "INT", StringComparison.OrdinalIgnoreCase),
                    DateSemantics: kind == PgClrKind.DateTime
                        ? PgDateSemantics.Unknown
                        : PgDateSemantics.None,
                    PrimaryKeyOrdinal: pkOrdinal));
            }
            return columns;
        }

        private static PgClrKind KindFor(string declared, bool isPk)
        {
            var type = declared.ToUpperInvariant();
            if (type.Contains("BOOL")) return PgClrKind.Boolean;
            if (type.Contains("INT")) return PgClrKind.Int64;
            if (type.Contains("DECIMAL") || type.Contains("NUMERIC"))
                return PgClrKind.Decimal;
            if (type.Contains("REAL") || type.Contains("DOUB")
                || type.Contains("FLOA"))
                return PgClrKind.Double;
            if (type.Contains("BLOB")) return PgClrKind.Bytes;
            if (type.Contains("DATETIME") || type.Contains("TIMESTAMP"))
                return PgClrKind.DateTime;
            if (type.Contains("DATE")) return PgClrKind.DateOnly;
            if (type.Contains("GUID") || type.Contains("UUID"))
                return PgClrKind.Guid;
            return PgClrKind.Text;
        }
    }

    /// <summary>
    /// هدف PostgreSQL فعلي: COPY ثنائي وsequences في
    /// معاملة واحدة. قيود FK تُنشأ DEFERRABLE INITIALLY
    /// DEFERRED داخل معاملة النسخ فقط (دورات وFK ذاتي
    /// بترتيب أيٍّ كان)، وقبل الالتزام تُفحص كلها
    /// SET CONSTRAINTS IMMEDIATE ثم تُعاد NOT DEFERRABLE
    /// فالمخطط النهائي فوري الفحص كالمعتاد. الالتزام لا
    /// يحدث إلا من الناسخ بعد مطابقة كاملة، وقبله تُضبط
    /// sequences على MAX.
    /// </summary>
    public sealed class NpgsqlCopyTarget : IPgCopyTarget
    {
        private readonly PostgresDeviceSettings _settings;
        private readonly string _secret;
        private readonly IReadOnlyList<PgTableDescriptor> _tables;
        private readonly bool _existingEfSchema;
        private readonly List<(string Table, string Constraint)>
            _createdForeignKeys = new();
        private NpgsqlConnection? _connection;
        private NpgsqlTransaction? _transaction;

        public NpgsqlCopyTarget(
            PostgresDeviceSettings settings, string secret,
            IReadOnlyList<PgTableDescriptor> tables,
            bool existingEfSchema = false)
        {
            _settings = settings
                ?? throw new ArgumentNullException(nameof(settings));
            _secret = secret
                ?? throw new ArgumentNullException(nameof(secret));
            _tables = tables
                ?? throw new ArgumentNullException(nameof(tables));
            _existingEfSchema = existingEfSchema;
        }

        public async Task<IPgCopyTransaction> BeginTransactionAsync(
            CancellationToken cancellationToken)
        {
            _connection = PostgresRuntimeProvider.CreateConnection(
                _settings, _secret);
            await _connection.OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            _transaction = await _connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);
            // إن كان حساب الترحيل عضوًا في triplea_owner
            // (نموذج أدوار 62) تُنشأ الجداول بملكية المالك
            // فتعمل الصلاحيات الافتراضية لأجهزة التطبيق؛
            // غير العضو يكمل بهويته ولا يُخفى ذلك: ملكية
            // جداوله له وحده ومراجعة المنح قبل القطع واجبة.
            // فحص عضوية قبل التنفيذ: فشل SET ROLE داخل
            // المعاملة يسممها (25P02) فلا يُجرَّب ويُبتلع.
            var isOwnerMember = await ScalarAsync(
                "SELECT CASE WHEN EXISTS (SELECT 1 FROM pg_roles "
                + "WHERE rolname = 'triplea_owner') "
                + "THEN pg_has_role(current_user, "
                + "'triplea_owner', 'member') ELSE false END",
                cancellationToken).ConfigureAwait(false);
            if (isOwnerMember is true)
                await ExecuteAsync(
                    "SET LOCAL ROLE triplea_owner",
                    cancellationToken).ConfigureAwait(false);
            if (_existingEfSchema)
            {
                // بيانات فقط إلى مخطط EF الرسمي في triplea:
                // لا إنشاء جداول/فهارس/FK من الناسخ، وغياب
                // أي جدول نموذج يرفض قبل نسخ أي صف. الهدف
                // يجب أن يكون فارغًا (بذور خط الأساس تُزال
                // في تجهيز قاعدة جديدة إداريًا قبل النسخ).
                await ExecuteAsync(
                    "SET LOCAL search_path = triplea, public",
                    cancellationToken).ConfigureAwait(false);
                var present = new HashSet<string>(
                    StringComparer.Ordinal);
                await using (var command = new NpgsqlCommand(
                    "SELECT table_name FROM "
                    + "information_schema.tables WHERE "
                    + "table_schema = 'triplea' AND "
                    + "table_type = 'BASE TABLE'",
                    _connection, _transaction))
                await using (var reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(
                               cancellationToken)
                           .ConfigureAwait(false))
                        present.Add(reader.GetString(0));
                }
                var missing = _tables
                    .Where(t => !present.Contains(t.Name))
                    .Select(t => t.Name).ToList();
                if (missing.Count > 0)
                    throw new InvalidOperationException(
                        "مخطط EF في triplea ناقص؛ رحّله إداريًا "
                        + "بخط أساس PostgreSQL أولًا. جداول "
                        + "غائبة: "
                        + string.Join("، ", missing.Take(10)));
                return new TargetTransaction(this);
            }
            // إنشاء المخطط داخل المعاملة: التراجع يزيله مع
            // البيانات فلا يبقى نصف مخطط من محاولة فاشلة.
            foreach (var table in _tables)
                await ExecuteAsync(
                    BuildCreateTableSql(table), cancellationToken)
                    .ConfigureAwait(false);
            foreach (var table in _tables)
            foreach (var unique in table.Uniques)
                await ExecuteAsync(
                    BuildCreateUniqueIndexSql(table, unique),
                    cancellationToken).ConfigureAwait(false);
            // قيود FK بعد وجود كل الجداول وقبل أي COPY، مؤجلة
            // الفحص لنهاية المعاملة: دورة FK وFK ذاتي أبوه
            // بعده يمران، وأي يتيم يكشفه فحص ما قبل الالتزام
            // فيتراجع الترحيل كله بدل قطع بسلامة مكسورة.
            foreach (var table in _tables)
            foreach (var foreignKey in table.ForeignKeys)
            {
                await ExecuteAsync(
                    BuildCreateForeignKeySql(table, foreignKey),
                    cancellationToken).ConfigureAwait(false);
                _createdForeignKeys.Add((
                    table.Name,
                    PgIdentifier.Shorten(foreignKey.Name)));
            }
            return new TargetTransaction(this);
        }

        public async Task<long> CountRowsAsync(
            PgTableDescriptor table,
            CancellationToken cancellationToken)
        {
            var value = await ScalarAsync(
                $"SELECT count(*) FROM {Quote(table.Name)}",
                cancellationToken).ConfigureAwait(false);
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        public async Task WriteBatchAsync(
            PgTableDescriptor table,
            IReadOnlyList<PgCopyRow> rows,
            CancellationToken cancellationToken)
        {
            if (_connection is null)
                throw new InvalidOperationException(
                    "هدف PostgreSQL بلا معاملة مفتوحة.");
            if (rows.Count == 0)
                return;
            var columns = string.Join(", ",
                table.Columns.Select(c => Quote(c.Name)));
            // مفاتيح محفوظة: عمود المفتاح داخل COPY صراحة،
            // وGENERATED BY DEFAULT يقبل القيم الصريحة.
            var sql = $"COPY {Quote(table.Name)} ({columns}) "
                      + "FROM STDIN (FORMAT BINARY)";
            await using var importer = await _connection
                .BeginBinaryImportAsync(sql, cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows)
            {
                await importer.StartRowAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var column in table.Columns)
                {
                    row.Values.TryGetValue(column.Name, out var value);
                    if (value is null)
                    {
                        await importer.WriteNullAsync(cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }
                    await WriteValueAsync(
                        importer, column, value, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            var written = await importer
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);
            if (written != (ulong)rows.Count)
                throw new InvalidOperationException(
                    $"COPY الجدول {table.Name} كتب {written} صفًا "
                    + $"من {rows.Count}.");
        }

        /// <summary>
        /// مرحلة ثانية لدورة FK: UPDATE أعمدة FK الدورية
        /// بالمفتاح الأساسي الكامل (مركبًا كان أو مفردًا).
        /// كل صف يجب أن يصيب صفًا واحدًا بالضبط؛ صفر يعني
        /// مرحلة أولى ناقصة فيوقف النسخ ويتراجع به.
        /// </summary>
        public async Task UpdateBatchAsync(
            PgTableDescriptor table,
            IReadOnlyList<PgCopyRow> rows,
            CancellationToken cancellationToken)
        {
            if (_connection is null)
                throw new InvalidOperationException(
                    "هدف PostgreSQL بلا معاملة مفتوحة.");
            if (rows.Count == 0)
                return;
            var keyColumns = table.PrimaryKeyColumns;
            var setColumns = table.Columns
                .Where(c => !c.IsPrimaryKey
                    && rows[0].Values.ContainsKey(c.Name))
                .ToList();
            if (setColumns.Count == 0)
                throw new InvalidOperationException(
                    $"تحديث مرحلة ثانية للجدول {table.Name} بلا " +
                    "أعمدة FK لضبطها.");
            var sql = $"UPDATE {Quote(table.Name)} SET "
                + string.Join(", ", setColumns.Select(
                    (c, i) => $"{Quote(c.Name)} = @s{i}"))
                + " WHERE " + string.Join(" AND ",
                    keyColumns.Select(
                        (c, i) => $"{Quote(c.Name)} = @k{i}"));
            await using var command = new NpgsqlCommand(
                sql, _connection, _transaction);
            foreach (var (column, i) in setColumns
                         .Select((c, i) => (c, i)))
                command.Parameters.Add(
                    new NpgsqlParameter(
                        "s" + i, DbTypeFor(column)));
            foreach (var (column, i) in keyColumns
                         .Select((c, i) => (c, i)))
                command.Parameters.Add(
                    new NpgsqlParameter(
                        "k" + i, DbTypeFor(column)));
            await command.PrepareAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows)
            {
                for (var i = 0; i < setColumns.Count; i++)
                {
                    row.Values.TryGetValue(
                        setColumns[i].Name, out var value);
                    command.Parameters[i].Value =
                        value is DateTime moment
                        && setColumns[i].ClrKind
                            == PgClrKind.DateTime
                            ? setColumns[i].DateSemantics
                                == PgDateSemantics.UtcInstant
                                ? DateTime.SpecifyKind(
                                    moment, DateTimeKind.Utc)
                                : setColumns[i].DateSemantics
                                    == PgDateSemantics.CalendarDate
                                    ? DateOnly.FromDateTime(moment)
                                    : DateTime.SpecifyKind(
                                        moment,
                                        DateTimeKind.Unspecified)
                            : value ?? DBNull.Value;
                }
                for (var i = 0; i < keyColumns.Count; i++)
                {
                    row.Values.TryGetValue(
                        keyColumns[i].Name, out var value);
                    command.Parameters[setColumns.Count + i].Value =
                        value ?? throw new InvalidOperationException(
                            $"صف مرحلة ثانية في {table.Name} بلا " +
                            $"قيمة مفتاح {keyColumns[i].Name}.");
                }
                var affected = await command
                    .ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (affected != 1)
                    throw new InvalidOperationException(
                        $"ملء FK الدوري في {table.Name} بالمفتاح " +
                        $"{row.Key} أصاب {affected} صفًا لا " +
                        "واحدًا؛ المرحلة الأولى ناقصة.");
            }
        }

        private static NpgsqlDbType DbTypeFor(
            PgColumnDescriptor column) => column.ClrKind switch
        {
            PgClrKind.Boolean => NpgsqlDbType.Boolean,
            PgClrKind.Int32 or PgClrKind.EnumInt32 =>
                NpgsqlDbType.Integer,
            PgClrKind.Int64 => NpgsqlDbType.Bigint,
            PgClrKind.Decimal => NpgsqlDbType.Numeric,
            PgClrKind.Double => NpgsqlDbType.Double,
            PgClrKind.Single => NpgsqlDbType.Real,
            PgClrKind.Bytes => NpgsqlDbType.Bytea,
            PgClrKind.Guid => NpgsqlDbType.Uuid,
            PgClrKind.DateTime =>
                column.DateSemantics == PgDateSemantics.UtcInstant
                    ? NpgsqlDbType.TimestampTz
                    : column.DateSemantics
                        == PgDateSemantics.CalendarDate
                        ? NpgsqlDbType.Date
                        : NpgsqlDbType.Timestamp,
            PgClrKind.DateTimeOffset => NpgsqlDbType.TimestampTz,
            PgClrKind.DateOnly => NpgsqlDbType.Date,
            PgClrKind.TimeOnly => NpgsqlDbType.Time,
            _ => NpgsqlDbType.Text
        };

        private static async Task WriteValueAsync(
            NpgsqlBinaryImporter importer,
            PgColumnDescriptor column, object value,
            CancellationToken cancellationToken)
        {
            switch (column.ClrKind)
            {
                case PgClrKind.Boolean:
                    await importer.WriteAsync(
                        (bool)value, NpgsqlDbType.Boolean,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.Int32:
                case PgClrKind.EnumInt32:
                    await importer.WriteAsync(
                        Convert.ToInt32(
                            value, CultureInfo.InvariantCulture),
                        NpgsqlDbType.Integer, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                case PgClrKind.Int64:
                    await importer.WriteAsync(
                        Convert.ToInt64(
                            value, CultureInfo.InvariantCulture),
                        NpgsqlDbType.Bigint, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                case PgClrKind.Decimal:
                    await importer.WriteAsync(
                        (decimal)value, NpgsqlDbType.Numeric,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.Double:
                    await importer.WriteAsync(
                        (double)value, NpgsqlDbType.Double,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.Single:
                    await importer.WriteAsync(
                        (float)value, NpgsqlDbType.Real,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.Text:
                    await importer.WriteAsync(
                        (string)value, NpgsqlDbType.Text,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.Bytes:
                    await importer.WriteAsync(
                        (byte[])value, NpgsqlDbType.Bytea,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.Guid:
                    await importer.WriteAsync(
                        (Guid)value, NpgsqlDbType.Uuid,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.DateTime:
                {
                    var moment = (DateTime)value;
                    if (column.DateSemantics
                        == PgDateSemantics.CalendarDate)
                    {
                        await importer.WriteAsync(
                            DateOnly.FromDateTime(moment),
                            NpgsqlDbType.Date, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else if (column.DateSemantics
                             == PgDateSemantics.UtcInstant)
                    {
                        await importer.WriteAsync(
                            DateTime.SpecifyKind(
                                moment, DateTimeKind.Utc),
                            NpgsqlDbType.TimestampTz,
                            cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await importer.WriteAsync(
                            DateTime.SpecifyKind(
                                moment, DateTimeKind.Unspecified),
                            NpgsqlDbType.Timestamp,
                            cancellationToken).ConfigureAwait(false);
                    }
                    break;
                }
                case PgClrKind.DateTimeOffset:
                    await importer.WriteAsync(
                        ((DateTimeOffset)value).ToUniversalTime(),
                        NpgsqlDbType.TimestampTz, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                case PgClrKind.DateOnly:
                    await importer.WriteAsync(
                        (DateOnly)value, NpgsqlDbType.Date,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case PgClrKind.TimeOnly:
                    await importer.WriteAsync(
                        (TimeOnly)value, NpgsqlDbType.Time,
                        cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"نوع عمود غير معروف {column.Name}؛ "
                        + "لا COPY بلا نوع معلن.");
            }
        }

        public async Task<PgTableSnapshot> ReadSnapshotAsync(
            PgTableDescriptor table,
            CancellationToken cancellationToken)
        {
            if (_connection is null)
                throw new InvalidOperationException(
                    "هدف PostgreSQL بلا معاملة مفتوحة.");
            var money = table.Columns.Where(c => c.IsMoney).ToList();
            var sums = money.ToDictionary(
                c => c.Name, _ => 0m, StringComparer.OrdinalIgnoreCase);
            var checksum = new PgCopyChecksumBuilder(table);
            long rows = 0;
            PgCopyKey? minKey = null;
            PgCopyKey? maxKey = null;
            var columns = string.Join(", ",
                table.Columns.Select(c => Quote(c.Name)));
            // ترتيب قانوني يطابق المصدر: نص ببايتات UTF-8
            // لا Collation قاعدة البيانات، وuuid ببايتاته
            // (ترتيب نصه القانوني)، ومركب بمكوّناته تباعًا.
            var orderBy = string.Join(", ",
                table.PrimaryKeyColumns.Select(KeyOrderExpression));
            await using var command = new NpgsqlCommand(
                $"SELECT {columns} FROM {Quote(table.Name)} "
                + $"ORDER BY {orderBy} ASC",
                _connection, _transaction);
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
                        : NormalizeTargetValue(
                            column, reader.GetValue(i));
                }
                var key = SqliteSnapshotSource.KeyFromValues(
                    table, values);
                checksum.Add(new PgCopyRow(key, values));
                foreach (var column in money)
                    if (values[column.Name] is decimal amount)
                        sums[column.Name] += amount;
                minKey ??= key;
                maxKey = key;
                rows++;
            }
            return new PgTableSnapshot(
                table.Name, rows, sums, checksum.Digest(),
                minKey?.AsSingleLong, maxKey?.AsSingleLong,
                minKey?.ToCanonicalString(),
                maxKey?.ToCanonicalString());
        }

        /// <summary>تعبير ترتيب مكوّن مفتاح في PostgreSQL.</summary>
        internal static string KeyOrderExpression(
            PgColumnDescriptor column) => column.ClrKind switch
        {
            PgClrKind.Text =>
                $"convert_to({Quote(column.Name)}, 'UTF8')",
            _ => Quote(column.Name)
        };

        private static object NormalizeTargetValue(
            PgColumnDescriptor column, object raw)
        {
            switch (column.ClrKind)
            {
                case PgClrKind.DateTime when raw is DateTime moment:
                    // timestamptz يعود من Npgsql بوقت محلي؛
                    // يُردّ إلى UTC قبل نزع المنطقة حتى تقارن
                    // أرقام الحائط بأرقام المصدر لا مزاحة.
                    return DateTime.SpecifyKind(
                        moment.Kind == DateTimeKind.Local
                            ? moment.ToUniversalTime()
                            : moment,
                        DateTimeKind.Unspecified);
                case PgClrKind.DateTime when raw is DateOnly day:
                    return day.ToDateTime(TimeOnly.MinValue);
                case PgClrKind.DateTimeOffset
                    when raw is DateTimeOffset offset:
                    return offset.ToUniversalTime();
                case PgClrKind.DateOnly when raw is DateTime day:
                    return DateOnly.FromDateTime(day);
                case PgClrKind.TimeOnly when raw is TimeSpan span:
                    return TimeOnly.FromTimeSpan(span);
                case PgClrKind.Int32 or PgClrKind.EnumInt32
                    when raw is long wide:
                    return (int)wide;
                default:
                    return raw;
            }
        }

        /// <summary>
        /// sequences على MAX قبل الالتزام: أول إدخال بعد
        /// الترحيل لا يصطدم بمفتاح منسوخ، والجدول الفارغ
        /// يبدأ من 1.
        /// </summary>
        internal async Task ResetSequencesAsync(
            CancellationToken cancellationToken)
        {
            foreach (var table in _tables)
            {
                // sequence لمفتاح عددي مفرد مولّد فقط؛ نصي/
                // Guid/مركب قيمه صريحة محفوظة بلا sequence.
                var keyColumns = table.PrimaryKeyColumns;
                var key = keyColumns.Count == 1
                    && keyColumns[0].IsIdentity
                    && keyColumns[0].ClrKind is PgClrKind.Int32
                        or PgClrKind.Int64
                    ? keyColumns[0]
                    : null;
                if (key is null)
                    continue;
                await ExecuteAsync(
                    "SELECT setval("
                    // الاقتباس داخل النص حتى لا يطوي PostgreSQL
                    // حالة أحرف أسماء EF المختلطة إلى صغيرة.
                    + $"pg_get_serial_sequence('{EscapeLiteral(Quote(table.Name))}',"
                    + $"'{EscapeLiteral(key.Name)}'), "
                    + $"COALESCE((SELECT MAX({Quote(key.Name)}) "
                    + $"FROM {Quote(table.Name)}), 1), "
                    + $"(SELECT MAX({Quote(key.Name)}) "
                    + $"FROM {Quote(table.Name)}) IS NOT NULL)",
                    cancellationToken).ConfigureAwait(false);
            }
        }

        internal static string BuildCreateTableSql(
            PgTableDescriptor table)
        {
            var keyColumns = table.PrimaryKeyColumns;
            var definitions = new List<string>();
            foreach (var column in table.Columns)
            {
                var type = PostgresModelAudit
                    .RecommendPostgresType(column);
                if (type is "unknown" or "xid (xmin)")
                    throw new InvalidOperationException(
                        $"لا نوع PostgreSQL قابل للإنشاء للعمود "
                        + $"{table.Name}.{column.Name} ({type}).");
                var definition = $"{Quote(column.Name)} {type}";
                if (column.IsPrimaryKey && keyColumns.Count == 1)
                    definition += " PRIMARY KEY";
                else if (column.IsPrimaryKey || !column.IsNullable)
                    definition += " NOT NULL";
                definitions.Add(definition);
            }
            // مفتاح مركب قيد جدول بترتيب المفتاح نفسه، لا
            // PRIMARY KEY مكررة على كل عمود.
            if (keyColumns.Count > 1)
                definitions.Add(
                    "PRIMARY KEY ("
                    + string.Join(", ",
                        keyColumns.Select(c => Quote(c.Name)))
                    + ")");
            return $"CREATE TABLE IF NOT EXISTS {Quote(table.Name)} "
                   + $"({string.Join(", ", definitions)})";
        }

        internal static string BuildCreateUniqueIndexSql(
            PgTableDescriptor table, PgUniqueConstraint unique)
        {
            var columns = string.Join(", ",
                unique.Columns.Select(Quote));
            var nulls = unique.NullsNotDistinct
                ? " NULLS NOT DISTINCT" : "";
            return $"CREATE UNIQUE{nulls} INDEX IF NOT EXISTS "
                   + $"{Quote(PgIdentifier.Shorten(unique.Name))} "
                   + $"ON {Quote(table.Name)}"
                   + $" ({columns})";
        }

        internal static string BuildCreateForeignKeySql(
            PgTableDescriptor table,
            PgForeignKeyDescriptor foreignKey)
        {
            var columns = string.Join(", ",
                foreignKey.Columns.Select(Quote));
            var principalColumns = string.Join(", ",
                foreignKey.PrincipalColumns.Select(Quote));
            // مؤجل داخل معاملة النسخ فقط؛ يُفحص ويُعاد فوريًا
            // قبل الالتزام (ValidateForeignKeysAsync).
            return $"ALTER TABLE {Quote(table.Name)} "
                   + "ADD CONSTRAINT "
                   + $"{Quote(PgIdentifier.Shorten(foreignKey.Name))} "
                   + $"FOREIGN KEY ({columns}) REFERENCES "
                   + $"{Quote(foreignKey.PrincipalTable)} "
                   + $"({principalColumns}) "
                   + "DEFERRABLE INITIALLY DEFERRED";
        }

        /// <summary>
        /// قبل الالتزام: فحص كل قيود FK المؤجلة الآن (يتيم
        /// واحد يفشل المعاملة كلها) ثم إعادتها فورية غير
        /// قابلة للتأجيل حتى لا يرث التشغيل مخططًا أضعف.
        /// </summary>
        internal async Task ValidateForeignKeysAsync(
            CancellationToken cancellationToken)
        {
            if (_createdForeignKeys.Count == 0)
                return;
            await ExecuteAsync(
                "SET CONSTRAINTS ALL IMMEDIATE",
                cancellationToken).ConfigureAwait(false);
            foreach (var (table, constraint)
                     in _createdForeignKeys)
            {
                await ExecuteAsync(
                    $"ALTER TABLE {Quote(table)} "
                    + $"ALTER CONSTRAINT {Quote(constraint)} "
                    + "NOT DEFERRABLE INITIALLY IMMEDIATE",
                    cancellationToken).ConfigureAwait(false);
            }
        }

        internal static string Quote(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static string EscapeLiteral(string value) =>
            value.Replace("'", "''");

        private async Task ExecuteAsync(
            string sql, CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                sql, _connection, _transaction);
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task<object?> ScalarAsync(
            string sql, CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                sql, _connection, _transaction);
            return await command.ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        private sealed class TargetTransaction : IPgCopyTransaction
        {
            private readonly NpgsqlCopyTarget _owner;
            private bool _finished;

            public TargetTransaction(NpgsqlCopyTarget owner) =>
                _owner = owner;

            public async Task CommitAsync(
                CancellationToken cancellationToken)
            {
                if (_finished) return;
                // فحص FK المؤجلة وإعادتها فورية، ثم sequences،
                // كلها قبل الالتزام داخل المعاملة نفسها: يتيم
                // واحد يمنع الالتزام ويتراجع بالنسخ كله.
                await _owner.ValidateForeignKeysAsync(
                        cancellationToken)
                    .ConfigureAwait(false);
                await _owner.ResetSequencesAsync(cancellationToken)
                    .ConfigureAwait(false);
                await _owner._transaction!
                    .CommitAsync(cancellationToken)
                    .ConfigureAwait(false);
                _finished = true;
            }

            public async Task RollbackAsync(
                CancellationToken cancellationToken)
            {
                if (_finished) return;
                await _owner._transaction!
                    .RollbackAsync(cancellationToken)
                    .ConfigureAwait(false);
                _finished = true;
            }

            public async ValueTask DisposeAsync()
            {
                if (_owner._transaction is not null)
                    await _owner._transaction.DisposeAsync()
                        .ConfigureAwait(false);
                if (_owner._connection is not null)
                    await _owner._connection.DisposeAsync()
                        .ConfigureAwait(false);
                _owner._transaction = null;
                _owner._connection = null;
            }
        }
    }
}
