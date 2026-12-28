using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 موجة 4 + مهمتا 63/64 — ناسخ بيانات SQLite ←
    /// PostgreSQL عبر واجهات مجردة فقط (BCL، بلا أي حزمة
    /// PostgreSQL/SQLite): المصدر يقرأ دفعات بترقيم مفتاحي
    /// (keyset) على مفتاح أساسي عددي أو نصي أو Guid، مفردًا
    /// أو مركبًا من أي خليط منها، والهدف يكتب داخل معاملة
    /// واحدة. دورات المفاتيح الخارجية (جدولان يشير كل منهما
    /// للآخر، أو جدول يشير لنفسه) تُنسخ على مرحلتين: إدخال
    /// بأعمدة FK الدورية القابلة للإلغاء فارغة، ثم تحديثها
    /// بقيمها الأصلية بعد وجود كل الصفوف؛ وFK دوري غير قابل
    /// للإلغاء لا يمر إلا إذا أعلن الهدف تأجيل فحص قيوده
    /// لنهاية المعاملة (<see cref="PgCopyOptions"/>).
    /// القيم تُطبَّع من تمثيلات تخزين SQLite الشائعة (bool
    /// كـ 0/1، decimal كنص، Guid/تاريخ كنص) إلى أنواع CLR
    /// قانونية قبل الكتابة. لا التزام (commit) إلا بعد
    /// مطابقة كل جدول عبر
    /// <see cref="PostgresReconciliation"/>: عدد الصفوف
    /// ومجاميع أعمدة الفلوس ونطاق المفتاح وبصمة المحتوى؛
    /// أي فرق أو خطأ يعني تراجعًا (rollback) كاملًا فلا
    /// يبقى هدف نصف منسوخ.
    /// </summary>

    /// <summary>
    /// مفتاح صف بترتيب أعمدة المفتاح الأساسي: مكوّن واحد
    /// للمفرد وأكثر للمركب، وكل مكوّن عدد صحيح (يُوحَّد
    /// long) أو نص أو Guid. المقارنة هي الترتيب القانوني
    /// الواحد الذي يجب أن يسلّم به المصدر والهدف معًا:
    /// العدد عدديًا، والنص ببايتات UTF-8 (BINARY في SQLite
    /// وconvert_to في PostgreSQL — لا Collation محلية
    /// تختلف بين الجهتين)، وGuid بنصه القانوني الصغير
    /// الأحرف (يطابق ترتيب بايتات uuid في PostgreSQL
    /// ونصّه المخزن في SQLite، بخلاف Guid.CompareTo).
    /// </summary>
    public sealed class PgCopyKey
        : IComparable<PgCopyKey>, IEquatable<PgCopyKey>
    {
        public PgCopyKey(IReadOnlyList<object?> values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (values.Count == 0)
                throw new ArgumentException(
                    "مفتاح بلا مكوّنات.", nameof(values));
            var canonical = new object?[values.Count];
            for (var i = 0; i < values.Count; i++)
            {
                canonical[i] = values[i] switch
                {
                    long value => value,
                    int value => (long)value,
                    string value => value,
                    Guid value => value,
                    null => throw new ArgumentException(
                        "مكوّن مفتاح فارغ؛ المفتاح الأساسي " +
                        "لا يقبل NULL.", nameof(values)),
                    var other => throw new ArgumentException(
                        $"مكوّن مفتاح من نوع {other.GetType().Name} " +
                        "غير مدعوم؛ المدعوم عدد صحيح/نص/Guid.",
                        nameof(values))
                };
            }
            Values = canonical;
        }

        public IReadOnlyList<object?> Values { get; }

        public static PgCopyKey Of(params object?[] values) =>
            new(values);

        /// <summary>القيمة إن كان مفتاحًا عدديًا مفردًا.</summary>
        public long? AsSingleLong =>
            Values.Count == 1 && Values[0] is long value
                ? value
                : null;

        /// <summary>
        /// تمثيل قانوني وحيد لكل مفتاح (نوع وطول لكل مكوّن)
        /// لنطاق المفتاح في اللقطات ورسائل الخطأ: لا يتصادم
        /// مركبان اختلفت حدود مكوّناتهما.
        /// </summary>
        public string ToCanonicalString()
        {
            var builder = new StringBuilder();
            foreach (var value in Values)
            {
                if (builder.Length > 0)
                    builder.Append('|');
                switch (value)
                {
                    case long number:
                        builder.Append("n:")
                            .Append(number.ToString(
                                CultureInfo.InvariantCulture));
                        break;
                    case string text:
                        builder.Append("s:")
                            .Append(text.Length).Append(':')
                            .Append(text);
                        break;
                    case Guid id:
                        builder.Append("g:")
                            .Append(id.ToString("D"));
                        break;
                }
            }
            return builder.ToString();
        }

        public int CompareTo(PgCopyKey? other)
        {
            if (other is null)
                return 1;
            var shared = Math.Min(Values.Count, other.Values.Count);
            for (var i = 0; i < shared; i++)
            {
                var compared = CompareComponent(
                    Values[i]!, other.Values[i]!);
                if (compared != 0)
                    return compared;
            }
            return Values.Count.CompareTo(other.Values.Count);
        }

        private static int CompareComponent(object left, object right)
        {
            switch (left, right)
            {
                case (long a, long b):
                    return a.CompareTo(b);
                case (string a, string b):
                    // بايتات UTF-8 كما يقارن SQLite بـ BINARY،
                    // لا ترتيب UTF-16 الذي يختلف خارج BMP.
                    return Encoding.UTF8.GetBytes(a).AsSpan()
                        .SequenceCompareTo(
                            Encoding.UTF8.GetBytes(b));
                case (Guid a, Guid b):
                    return string.CompareOrdinal(
                        a.ToString("D"), b.ToString("D"));
                default:
                    // أنواع مختلفة في الموضع نفسه لا تحدث داخل
                    // جدول واحد؛ ترتيب ثابت بدل استثناء حتى
                    // يبقى الفرز حتميًا أينما استُعمل.
                    return Rank(left).CompareTo(Rank(right));
            }

            static int Rank(object value) => value switch
            {
                long => 0,
                string => 1,
                Guid => 2,
                _ => 3
            };
        }

        public bool Equals(PgCopyKey? other) =>
            other is not null
            && Values.Count == other.Values.Count
            && Values.Zip(other.Values).All(pair =>
                Equals(pair.First, pair.Second));

        public override bool Equals(object? obj) =>
            Equals(obj as PgCopyKey);

        public override int GetHashCode() =>
            ToCanonicalString().GetHashCode(
                StringComparison.Ordinal);

        public override string ToString() => ToCanonicalString();

        public static bool operator ==(PgCopyKey? a, PgCopyKey? b) =>
            a is null ? b is null : a.Equals(b);
        public static bool operator !=(PgCopyKey? a, PgCopyKey? b) =>
            !(a == b);
        public static bool operator <(PgCopyKey a, PgCopyKey b) =>
            a.CompareTo(b) < 0;
        public static bool operator >(PgCopyKey a, PgCopyKey b) =>
            a.CompareTo(b) > 0;
        public static bool operator <=(PgCopyKey a, PgCopyKey b) =>
            a.CompareTo(b) <= 0;
        public static bool operator >=(PgCopyKey a, PgCopyKey b) =>
            a.CompareTo(b) >= 0;
    }

    /// <summary>صف واحد بقيم مسماة بأسماء الأعمدة.</summary>
    public sealed record PgCopyRow(
        PgCopyKey Key,
        IReadOnlyDictionary<string, object?> Values)
    {
        /// <summary>اختصار المفتاح العددي المفرد الشائع.</summary>
        public PgCopyRow(
            long key,
            IReadOnlyDictionary<string, object?> values)
            : this(new PgCopyKey(new object?[] { key }), values)
        {
        }
    }

    /// <summary>
    /// مصدر القراءة (SQLite). العقد: صفوف مفتاحها أكبر قطعًا
    /// من <paramref name="afterKey"/> بمقارنة
    /// <see cref="PgCopyKey"/> القانونية (أو من البداية عند
    /// null)، مرتبة تصاعديًا بالمفتاح، ولا تتجاوز حجم
    /// الدفعة؛ دفعة فارغة تعني انتهاء الجدول. المصدر قابل
    /// لإعادة القراءة من البداية: المرحلة الثانية لدورة FK
    /// تقرأ الجدول نفسه مجددًا داخل لقطة المصدر ذاتها.
    /// </summary>
    public interface IPgCopySource
    {
        Task<IReadOnlyList<PgCopyRow>> ReadBatchAsync(
            PgTableDescriptor table,
            PgCopyKey? afterKey,
            int batchSize,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// معاملة الهدف: الالتزام صراحة بعد المطابقة، والتراجع عند
    /// أي فشل. التخلص دون التزام يجب أن يتراجع ضمنيًا.
    /// </summary>
    public interface IPgCopyTransaction : IAsyncDisposable
    {
        Task CommitAsync(CancellationToken cancellationToken);
        Task RollbackAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// هدف الكتابة (PostgreSQL). لقطة ما بعد النسخ يحسبها المنفذ
    /// من الهدف نفسه (عدد/مجاميع فلوس/نطاق مفتاح)، وبصمتها إن
    /// حُسبت يجب أن تكون بـ <see cref="PgCopyChecksumBuilder"/>
    /// على الصفوف المطبَّعة مرتبة بالمفتاح حتى تقارن ببصمة المصدر.
    /// </summary>
    public interface IPgCopyTarget
    {
        Task<IPgCopyTransaction> BeginTransactionAsync(
            CancellationToken cancellationToken);

        Task<long> CountRowsAsync(
            PgTableDescriptor table,
            CancellationToken cancellationToken);

        Task WriteBatchAsync(
            PgTableDescriptor table,
            IReadOnlyList<PgCopyRow> rows,
            CancellationToken cancellationToken);

        /// <summary>
        /// المرحلة الثانية لدورة FK: تحديث أعمدة FK الدورية
        /// فقط لصفوف أُدخلت فارغة في المرحلة الأولى. قيم كل
        /// صف تحمل أعمدة المفتاح الأساسي وأعمدة FK المراد
        /// ضبطها لا غير؛ غياب صف الهدف خطأ يوقف النسخ كله
        /// (لا تحديث صامت لصفر صفوف).
        /// </summary>
        Task UpdateBatchAsync(
            PgTableDescriptor table,
            IReadOnlyList<PgCopyRow> rows,
            CancellationToken cancellationToken);

        Task<PgTableSnapshot> ReadSnapshotAsync(
            PgTableDescriptor table,
            CancellationToken cancellationToken);
    }

    /// <param name="TargetDefersForeignKeyChecks">
    /// الهدف يؤجل فحص قيود FK لنهاية المعاملة ويفحصها
    /// حتمًا قبل الالتزام (DEFERRABLE INITIALLY DEFERRED
    /// ثم SET CONSTRAINTS IMMEDIATE في منفذ PostgreSQL).
    /// عندها فقط يُسمح بـ FK دوري غير قابل للإلغاء أو
    /// دورة بلا وصف أعمدة FK؛ بدونه تُرفض قبل فتح أي
    /// معاملة بدل كسر قيد في منتصف النسخ.
    /// </param>
    public sealed record PgCopyOptions(
        int BatchSize = 5000,
        decimal MoneyTolerance = 0m,
        bool RequireEmptyTarget = true,
        bool TargetDefersForeignKeyChecks = false);

    /// <summary>تقدّم النسخ بعد كل دفعة مكتوبة.</summary>
    public sealed record PgCopyProgress(
        string Table,
        long RowsCopiedInTable,
        long RowsCopiedTotal,
        int TablesCompleted,
        int TablesTotal);

    /// <summary>حصيلة جدول واحد: ما قُرئ وكُتب ولقطتا الجهتين.</summary>
    public sealed record PgTableCopyOutcome(
        string Table,
        long RowsRead,
        long RowsWritten,
        int Batches,
        PgTableSnapshot SourceSnapshot,
        PgTableSnapshot? TargetSnapshot,
        // صفوف المرحلة الثانية (ملء FK دوري) ودفعاتها؛
        // صفر لجدول بلا دورة.
        long DeferredForeignKeyUpdates = 0,
        int DeferredBatches = 0);

    /// <summary>
    /// نتيجة النسخ كله. Committed لا تكون true إلا بمطابقة كاملة
    /// لكل الجداول؛ عند أي فرق تُرجَع النتيجة بالمطابقة المفصلة
    /// بعد التراجع بدل رمي استثناء يخفي موضع الفرق.
    /// </summary>
    public sealed record PgCopyResult(
        IReadOnlyList<PgTableCopyOutcome> Tables,
        PgReconciliationResult Reconciliation,
        bool Committed)
    {
        public long TotalRows => Tables.Sum(t => t.RowsWritten);
        public bool IsReconciled => Reconciliation.IsReconciled;
    }

    /// <summary>فشل نسخ أثناء التنفيذ، بسياق الجدول إن عُرف.</summary>
    public sealed class PgCopyException : Exception
    {
        public PgCopyException(
            string message, string? table = null,
            Exception? inner = null)
            : base(message, inner)
        {
            Table = table;
        }

        public string? Table { get; }
    }

    /// <summary>
    /// بصمة محتوى حتمية (SHA-256) لصفوف جدول مطبَّعة مرتبة
    /// بالمفتاح. التمثيل القانوني يوحّد ما يختلف شكليًا بين
    /// الجهتين (مقياس decimal مثلًا) ويطوّل كل قيمة بطولها حتى
    /// لا تتصادم حدود الحقول. يستخدمها الناسخ للمصدر ومنفذ
    /// الهدف للقطته، فتكون المقارنة عادلة.
    /// </summary>
    public sealed class PgCopyChecksumBuilder
    {
        private readonly PgTableDescriptor _table;
        private readonly IncrementalHash _hash =
            IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private bool _finished;

        public PgCopyChecksumBuilder(PgTableDescriptor table)
        {
            _table = table
                ?? throw new ArgumentNullException(nameof(table));
            Append("table:" + table.Name + "\n");
        }

        public void Add(PgCopyRow row)
        {
            if (_finished)
                throw new InvalidOperationException(
                    "لا إضافة بعد إنهاء البصمة.");
            ArgumentNullException.ThrowIfNull(row);

            var builder = new StringBuilder();
            // مفتاح عددي مفرد بصيغته التاريخية نفسها حتى لا
            // تتغير بصمات جداول قائمة (لقطات مختومة)؛ غيره
            // بتمثيله القانوني الموسوم النوع والطول.
            if (row.Key.AsSingleLong is long single)
                builder.Append(single.ToString(
                    CultureInfo.InvariantCulture));
            else
                builder.Append("key:")
                    .Append(row.Key.ToCanonicalString());
            foreach (var column in _table.Columns)
            {
                row.Values.TryGetValue(column.Name, out var value);
                var text = Canonical(value);
                builder.Append('|')
                    .Append(column.Name.Length)
                    .Append(':').Append(column.Name)
                    .Append('=')
                    .Append(text.Length)
                    .Append(':').Append(text);
            }
            builder.Append('\n');
            Append(builder.ToString());
        }

        public string Digest()
        {
            _finished = true;
            return Convert.ToHexString(_hash.GetHashAndReset());
        }

        private void Append(string text) =>
            _hash.AppendData(Encoding.UTF8.GetBytes(text));

        private static string Canonical(object? value) => value switch
        {
            null => "<null>",
            bool flag => flag ? "1" : "0",
            decimal money => money.ToString(
                "0.############################",
                CultureInfo.InvariantCulture),
            double number => number.ToString(
                "R", CultureInfo.InvariantCulture),
            float number => number.ToString(
                "R", CultureInfo.InvariantCulture),
            DateTime moment => moment.ToString(
                "o", CultureInfo.InvariantCulture),
            DateTimeOffset moment => moment.ToString(
                "o", CultureInfo.InvariantCulture),
            DateOnly day => day.ToString(
                "o", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString(
                "o", CultureInfo.InvariantCulture),
            Guid id => id.ToString("D"),
            byte[] bytes => Convert.ToHexString(bytes),
            IFormattable formattable => formattable.ToString(
                null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
    }

    public sealed class SqliteToPostgresCopier
    {
        private readonly IPgCopySource _source;
        private readonly IPgCopyTarget _target;
        private readonly PgCopyOptions _options;

        public SqliteToPostgresCopier(
            IPgCopySource source,
            IPgCopyTarget target,
            PgCopyOptions? options = null)
        {
            _source = source
                ?? throw new ArgumentNullException(nameof(source));
            _target = target
                ?? throw new ArgumentNullException(nameof(target));
            _options = options ?? new PgCopyOptions();
            if (_options.BatchSize <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(options), "حجم الدفعة يجب أن يكون موجبًا.");
            if (_options.MoneyTolerance < 0m)
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "التفاوت المالي لا يكون سالبًا.");
        }

        /// <summary>
        /// نسخ الجداول داخل معاملة هدف واحدة بترتيب تبعيات
        /// محسوب هنا (المُشار إليه قبل المُشير، والدورة
        /// مجموعة واحدة تُنسخ على مرحلتين)، ثم مطابقة، ثم
        /// التزام عند المطابقة الكاملة فقط. ترتيب الإدخال
        /// لا يُوثق به: جدول تابع قبل مُشيره يُعاد ترتيبه
        /// بدل كسر FK في منتصف النسخ.
        /// </summary>
        public async Task<PgCopyResult> CopyAsync(
            IReadOnlyList<PgTableDescriptor> tables,
            IProgress<PgCopyProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(tables);
            ValidateSpecs(tables);
            // خطة الدورات قبل فتح أي معاملة: دورة لا تُحل
            // بمرحلتين ولا بتأجيل هدف تُرفض هنا لا بعد كتابة
            // نصف الجداول.
            var plans = PgCopyPlanner.Plan(
                tables, _options.TargetDefersForeignKeyChecks);

            var outcomes = new List<PgTableCopyOutcome>();
            IPgCopyTransaction? transaction = null;
            try
            {
                transaction = await _target.BeginTransactionAsync(
                    cancellationToken).ConfigureAwait(false);

                if (_options.RequireEmptyTarget)
                {
                    foreach (var plan in plans)
                    {
                        var existing = await _target.CountRowsAsync(
                            plan.Table, cancellationToken)
                            .ConfigureAwait(false);
                        if (existing != 0)
                            throw new PgCopyException(
                                $"جدول الهدف {plan.Table.Name} غير فارغ " +
                                $"({existing} صف)؛ النسخ فوق بيانات " +
                                "قائمة ممنوع حتى لا تتكرر الصفوف.",
                                plan.Table.Name);
                    }
                }

                // المرحلة الأولى: إدخال كل الجداول، وأعمدة FK
                // الدورية القابلة للإلغاء فارغة مؤقتًا.
                var states = new List<TableCopyState>();
                long totalCopied = 0;
                for (var index = 0; index < plans.Count; index++)
                {
                    var plan = plans[index];
                    var state = await CopyTablePhaseOneAsync(
                        plan,
                        copiedInTable => progress?.Report(
                            new PgCopyProgress(
                                plan.Table.Name,
                                copiedInTable,
                                totalCopied + copiedInTable,
                                index,
                                plans.Count)),
                        cancellationToken).ConfigureAwait(false);
                    states.Add(state);
                    totalCopied += state.Rows;
                    progress?.Report(new PgCopyProgress(
                        plan.Table.Name,
                        state.Rows,
                        totalCopied,
                        index + 1,
                        plans.Count));
                }

                // المرحلة الثانية: ملء أعمدة FK الدورية بقيمها
                // الأصلية بعد وجود كل الصفوف المُشار إليها.
                foreach (var state in states)
                {
                    if (state.Plan.NullThenUpdateColumns.Count == 0)
                        continue;
                    var (updates, updateBatches) =
                        await FillDeferredForeignKeysAsync(
                            state, cancellationToken)
                            .ConfigureAwait(false);
                    state.DeferredUpdates = updates;
                    state.DeferredBatches = updateBatches;
                }

                // اللقطات بعد المرحلتين معًا: لقطة بينهما كانت
                // سترى FK فارغة مؤقتًا فتحكم بفرق كاذب.
                foreach (var state in states)
                {
                    var targetSnapshot = await ReadTargetSnapshotAsync(
                        state.Plan.Table, cancellationToken)
                        .ConfigureAwait(false);
                    outcomes.Add(new PgTableCopyOutcome(
                        state.Plan.Table.Name,
                        state.Rows,
                        state.Rows,
                        state.Batches,
                        state.SourceSnapshot,
                        targetSnapshot,
                        state.DeferredUpdates,
                        state.DeferredBatches));
                }

                var reconciliation = PostgresReconciliation.Compare(
                    outcomes.Select(o => o.SourceSnapshot).ToList(),
                    outcomes.Select(o => o.TargetSnapshot!)
                        .ToList(),
                    _options.MoneyTolerance);

                if (!reconciliation.IsReconciled)
                {
                    await RollbackQuietlyAsync(transaction)
                        .ConfigureAwait(false);
                    transaction = null;
                    return new PgCopyResult(
                        outcomes, reconciliation, Committed: false);
                }

                await transaction.CommitAsync(cancellationToken)
                    .ConfigureAwait(false);
                transaction = null;
                return new PgCopyResult(
                    outcomes, reconciliation, Committed: true);
            }
            catch (OperationCanceledException)
            {
                if (transaction is not null)
                    await RollbackQuietlyAsync(transaction)
                        .ConfigureAwait(false);
                throw;
            }
            catch (PgCopyException)
            {
                if (transaction is not null)
                    await RollbackQuietlyAsync(transaction)
                        .ConfigureAwait(false);
                throw;
            }
            catch (Exception ex)
            {
                if (transaction is not null)
                    await RollbackQuietlyAsync(transaction)
                        .ConfigureAwait(false);
                throw new PgCopyException(
                    "فشل النسخ وتُراجع عنه بالكامل: " + ex.Message,
                    inner: ex);
            }
            finally
            {
                if (transaction is not null)
                    await transaction.DisposeAsync()
                        .ConfigureAwait(false);
            }
        }

        /// <summary>حصيلة مرحلة أولى لجدول قبل مرحلته الثانية ولقطته.</summary>
        private sealed class TableCopyState
        {
            public required PgTableCopyPlan Plan { get; init; }
            public required long Rows { get; init; }
            public required int Batches { get; init; }
            public required PgTableSnapshot SourceSnapshot { get; init; }
            public long DeferredUpdates { get; set; }
            public int DeferredBatches { get; set; }
        }

        private async Task<TableCopyState> CopyTablePhaseOneAsync(
            PgTableCopyPlan plan,
            Action<long> reportProgress,
            CancellationToken cancellationToken)
        {
            var table = plan.Table;
            var moneyColumns = table.Columns
                .Where(c => c.IsMoney).ToList();
            var sums = moneyColumns.ToDictionary(
                c => c.Name, _ => 0m,
                StringComparer.OrdinalIgnoreCase);
            var checksum = new PgCopyChecksumBuilder(table);

            long rows = 0;
            PgCopyKey? minKey = null;
            PgCopyKey? maxKey = null;
            PgCopyKey? afterKey = null;
            var batches = 0;

            while (true)
            {
                var batch = await ReadBatchCheckedAsync(
                    table, afterKey, cancellationToken)
                    .ConfigureAwait(false);
                if (batch.Count == 0)
                    break;

                var toWrite = new List<PgCopyRow>(batch.Count);
                foreach (var row in batch)
                {
                    var clean = NormalizeRow(table, row);
                    // التزايد يُفحص على المفتاح المطبَّع لا
                    // الخام: Guid نصًا بأحرف كبيرة وآخر صغيرة
                    // ترتيبهما الخام عكس القانوني.
                    if (afterKey is not null
                        && clean.Key <= afterKey)
                        throw new PgCopyException(
                            $"مفتاح غير متزايد في الجدول {table.Name}: " +
                            $"{clean.Key} بعد {afterKey}؛ ترقيم " +
                            "المفتاح يشترط تزايدًا قطعًا وإلا تكررت " +
                            "الصفوف أو فُقدت.",
                            table.Name);
                    afterKey = clean.Key;

                    // البصمة والمجاميع على القيم الأصلية دائمًا،
                    // لا على صف المرحلة الأولى المفرَّغ FK.
                    checksum.Add(clean);
                    foreach (var column in moneyColumns)
                    {
                        // null في عمود فلوس قابل للإلغاء لا يدخل
                        // المجموع، كما في SUM بقاعدتي البيانات.
                        if (clean.Values[column.Name] is decimal value)
                            sums[column.Name] += value;
                    }
                    minKey ??= clean.Key;
                    maxKey = clean.Key;
                    rows++;
                    toWrite.Add(plan.NullThenUpdateColumns.Count == 0
                        ? clean
                        : WithNulledColumns(
                            clean, plan.NullThenUpdateColumns));
                }

                try
                {
                    await _target.WriteBatchAsync(
                        table, toWrite, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new PgCopyException(
                        $"فشلت كتابة دفعة في الجدول {table.Name} " +
                        $"حتى المفتاح {afterKey}: {ex.Message}",
                        table.Name, ex);
                }

                batches++;
                reportProgress(rows);
            }

            return new TableCopyState
            {
                Plan = plan,
                Rows = rows,
                Batches = batches,
                SourceSnapshot = new PgTableSnapshot(
                    table.Name, rows, sums, checksum.Digest(),
                    minKey?.AsSingleLong, maxKey?.AsSingleLong,
                    minKey?.ToCanonicalString(),
                    maxKey?.ToCanonicalString())
            };
        }

        /// <summary>
        /// المرحلة الثانية لجدول دوري: إعادة قراءة المصدر
        /// (لقطته ثابتة) وتحديث أعمدة FK الدورية بقيمها
        /// الأصلية. بصمة الإعادة يجب أن تطابق بصمة المرحلة
        /// الأولى وإلا تغيّر المصدر بين المرحلتين فلا نسخ
        /// يُوثق به.
        /// </summary>
        private async Task<(long Updates, int Batches)>
            FillDeferredForeignKeysAsync(
                TableCopyState state,
                CancellationToken cancellationToken)
        {
            var plan = state.Plan;
            var table = plan.Table;
            var checksum = new PgCopyChecksumBuilder(table);
            long rows = 0;
            long updates = 0;
            var batches = 0;
            PgCopyKey? afterKey = null;

            while (true)
            {
                var batch = await ReadBatchCheckedAsync(
                    table, afterKey, cancellationToken)
                    .ConfigureAwait(false);
                if (batch.Count == 0)
                    break;

                var toUpdate = new List<PgCopyRow>();
                foreach (var row in batch)
                {
                    var clean = NormalizeRow(table, row);
                    if (afterKey is not null
                        && clean.Key <= afterKey)
                        throw new PgCopyException(
                            $"مفتاح غير متزايد في إعادة قراءة " +
                            $"الجدول {table.Name} للمرحلة الثانية: " +
                            $"{clean.Key} بعد {afterKey}.",
                            table.Name);
                    afterKey = clean.Key;
                    checksum.Add(clean);
                    rows++;

                    // صف FK الدوري فارغ أصلًا لا يحتاج تحديثًا.
                    if (plan.NullThenUpdateColumns.All(column =>
                            clean.Values[column] is null))
                        continue;
                    var values = new Dictionary<string, object?>(
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var column in table.PrimaryKeyColumns)
                        values[column.Name] =
                            clean.Values[column.Name];
                    foreach (var column in plan.NullThenUpdateColumns)
                        values[column] = clean.Values[column];
                    toUpdate.Add(new PgCopyRow(clean.Key, values));
                }

                if (toUpdate.Count == 0)
                    continue;
                try
                {
                    await _target.UpdateBatchAsync(
                        table, toUpdate, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new PgCopyException(
                        $"فشل ملء المفاتيح الخارجية الدورية في " +
                        $"الجدول {table.Name} حتى المفتاح " +
                        $"{afterKey}: {ex.Message}",
                        table.Name, ex);
                }
                updates += toUpdate.Count;
                batches++;
            }

            if (rows != state.Rows
                || !string.Equals(
                    checksum.Digest(),
                    state.SourceSnapshot.Checksum,
                    StringComparison.Ordinal))
                throw new PgCopyException(
                    $"تغيّر مصدر الجدول {table.Name} بين مرحلتي " +
                    $"النسخ ({state.Rows} صفًا ثم {rows})؛ " +
                    "المرحلة الثانية لا تُبنى على مصدر متحرك.",
                    table.Name);
            return (updates, batches);
        }

        private async Task<IReadOnlyList<PgCopyRow>>
            ReadBatchCheckedAsync(
                PgTableDescriptor table,
                PgCopyKey? afterKey,
                CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<PgCopyRow> batch;
            try
            {
                batch = await _source.ReadBatchAsync(
                    table, afterKey, _options.BatchSize,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new PgCopyException(
                    $"فشلت قراءة الجدول {table.Name} بعد " +
                    $"المفتاح {afterKey?.ToString() ?? "البداية"}: " +
                    ex.Message,
                    table.Name, ex);
            }
            if (batch is null)
                throw new PgCopyException(
                    $"مصدر الجدول {table.Name} أعاد دفعة فارغة " +
                    "المرجع؛ الدفعة الفارغة قائمة فارغة لا null.",
                    table.Name);
            if (batch.Count > _options.BatchSize)
                throw new PgCopyException(
                    $"المصدر أعاد {batch.Count} صفًا للجدول " +
                    $"{table.Name} متجاوزًا حجم الدفعة " +
                    $"{_options.BatchSize}.",
                    table.Name);
            return batch;
        }

        private static PgCopyRow WithNulledColumns(
            PgCopyRow row, IReadOnlyList<string> columns)
        {
            var values = new Dictionary<string, object?>(
                row.Values, StringComparer.OrdinalIgnoreCase);
            foreach (var column in columns)
                values[column] = null;
            return new PgCopyRow(row.Key, values);
        }

        private async Task<PgTableSnapshot> ReadTargetSnapshotAsync(
            PgTableDescriptor table,
            CancellationToken cancellationToken)
        {
            PgTableSnapshot targetSnapshot;
            try
            {
                targetSnapshot = await _target.ReadSnapshotAsync(
                    table, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new PgCopyException(
                    $"فشلت لقطة هدف الجدول {table.Name}: " +
                    ex.Message,
                    table.Name, ex);
            }

            if (targetSnapshot is null ||
                !string.Equals(targetSnapshot.Table, table.Name,
                    StringComparison.OrdinalIgnoreCase))
                throw new PgCopyException(
                    $"لقطة الهدف لا تخص الجدول {table.Name}.",
                    table.Name);
            return targetSnapshot;
        }

        /// <summary>
        /// تطبيع صف واحد والتحقق منه: أعمدة مطابقة للوصف تمامًا،
        /// مفتاح مطابق لقيمة عمود المفتاح، لا null في عمود غير
        /// قابل، وقيم بأنواع قانونية. أي خلل يوقف النسخ كله:
        /// صف فاسد واحد يعني أن المصدر أو الوصف غير موثوق.
        /// </summary>
        private static PgCopyRow NormalizeRow(
            PgTableDescriptor table, PgCopyRow row)
        {
            if (row.Values is null)
                throw new PgCopyException(
                    $"صف بلا قيم في الجدول {table.Name} " +
                    $"بالمفتاح {row.Key}.",
                    table.Name);

            var byName = new Dictionary<string, object?>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var pair in row.Values)
            {
                if (!byName.TryAdd(pair.Key, pair.Value))
                    throw new PgCopyException(
                        $"عمود مكرر {pair.Key} في صف الجدول " +
                        $"{table.Name} بالمفتاح {row.Key}.",
                        table.Name);
            }

            foreach (var name in byName.Keys)
            {
                if (!table.Columns.Any(c => string.Equals(
                        c.Name, name,
                        StringComparison.OrdinalIgnoreCase)))
                    throw new PgCopyException(
                        $"عمود {name} غير موجود في وصف الجدول " +
                        $"{table.Name} (المفتاح {row.Key}).",
                        table.Name);
            }

            var values = new Dictionary<string, object?>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var column in table.Columns)
            {
                if (!byName.TryGetValue(column.Name, out var raw))
                    throw new PgCopyException(
                        $"قيمة العمود {column.Name} غائبة من صف " +
                        $"الجدول {table.Name} بالمفتاح {row.Key}.",
                        table.Name);
                if (raw is null || raw is DBNull)
                {
                    // عمود مفتاح أساسي فارغ مرفوض حتى لو وُصف
                    // قابلًا للإلغاء خطأ: SQLite يسمح به تاريخيًا
                    // في مفتاح نصي، وPostgreSQL يرفضه.
                    if (!column.IsNullable || column.IsPrimaryKey)
                        throw new PgCopyException(
                            $"قيمة فارغة في عمود غير قابل للإلغاء " +
                            $"{table.Name}.{column.Name} " +
                            $"(المفتاح {row.Key}).",
                            table.Name);
                    values[column.Name] = null;
                    continue;
                }
                values[column.Name] = NormalizeValue(
                    table, column, row.Key.ToString(), raw);
            }

            var keyColumns = table.PrimaryKeyColumns;
            var derivedKey = new PgCopyKey(keyColumns
                .Select(c => values[c.Name]).ToList());
            // مفتاح المصدر المعلن يُطبَّع مكوّنًا مكوّنًا قبل
            // المقارنة (Guid نصًا، int مقابل long) ثم يجب أن
            // يطابق قيم أعمدة المفتاح نفسها.
            if (row.Key is null
                || row.Key.Values.Count != keyColumns.Count)
                throw new PgCopyException(
                    $"مفتاح صف الجدول {table.Name} بعدد مكوّنات " +
                    $"لا يطابق مفتاحه الأساسي ({keyColumns.Count}).",
                    table.Name);
            var declaredKey = new PgCopyKey(keyColumns
                .Select((column, index) => (object?)NormalizeValue(
                    table, column, row.Key.ToString(),
                    row.Key.Values[index]!))
                .ToList());
            if (!declaredKey.Equals(derivedKey))
                throw new PgCopyException(
                    $"مفتاح الصف {row.Key} لا يطابق قيم أعمدة " +
                    $"المفتاح {derivedKey} في الجدول {table.Name}.",
                    table.Name);

            return new PgCopyRow(derivedKey, values);
        }

        private static object NormalizeValue(
            PgTableDescriptor table, PgColumnDescriptor column,
            string key, object raw)
        {
            PgCopyException Bad(string expected) => new(
                $"قيمة {table.Name}.{column.Name} بالمفتاح {key} " +
                $"من نوع {raw.GetType().Name} لا تصلح {expected}.",
                table.Name);

            switch (column.ClrKind)
            {
                case PgClrKind.Boolean:
                    return raw switch
                    {
                        bool value => value,
                        long value when value is 0 or 1 =>
                            value == 1,
                        int value when value is 0 or 1 =>
                            value == 1,
                        _ => throw Bad("bool أو 0/1")
                    };
                case PgClrKind.Int32:
                case PgClrKind.EnumInt32:
                    return raw switch
                    {
                        int value => value,
                        long value when value is >= int.MinValue
                            and <= int.MaxValue => (int)value,
                        _ => throw Bad("عددًا صحيحًا 32 بت")
                    };
                case PgClrKind.Int64:
                    return raw switch
                    {
                        long value => value,
                        int value => (long)value,
                        _ => throw Bad("عددًا صحيحًا 64 بت")
                    };
                case PgClrKind.Decimal:
                    // فلوس REAL/double مرفوضة في التحقق المسبق؛
                    // وهنا تُرفض أي قيمة عائمة حتى لغير الفلوس
                    // لأن تحويلها decimal يخترع دقة غير موجودة.
                    return raw switch
                    {
                        decimal value => value,
                        long value => (decimal)value,
                        int value => (decimal)value,
                        string text when decimal.TryParse(
                            text, NumberStyles.Number,
                            CultureInfo.InvariantCulture,
                            out var parsed) => parsed,
                        _ => throw Bad("decimal أو نصًا عدديًا")
                    };
                case PgClrKind.Double:
                    return raw switch
                    {
                        double value => value,
                        float value => (double)value,
                        long value => (double)value,
                        int value => (double)value,
                        _ => throw Bad("double")
                    };
                case PgClrKind.Single:
                    return raw switch
                    {
                        float value => value,
                        double value => (float)value,
                        long value => (float)value,
                        int value => (float)value,
                        _ => throw Bad("float")
                    };
                case PgClrKind.Text:
                    return raw as string ?? throw Bad("نصًا");
                case PgClrKind.Bytes:
                    return raw as byte[] ?? throw Bad("بايتات");
                case PgClrKind.Guid:
                    return raw switch
                    {
                        Guid value => value,
                        string text when Guid.TryParse(
                            text, out var parsed) => parsed,
                        _ => throw Bad("Guid أو نصه")
                    };
                case PgClrKind.DateTime:
                    return raw switch
                    {
                        DateTime value => value,
                        string text when DateTime.TryParse(
                            text, CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind,
                            out var parsed) => parsed,
                        _ => throw Bad("DateTime أو نصه")
                    };
                case PgClrKind.DateTimeOffset:
                    return raw switch
                    {
                        DateTimeOffset value => value,
                        string text when DateTimeOffset.TryParse(
                            text, CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind,
                            out var parsed) => parsed,
                        _ => throw Bad("DateTimeOffset أو نصه")
                    };
                case PgClrKind.DateOnly:
                    return raw switch
                    {
                        DateOnly value => value,
                        string text when DateOnly.TryParse(
                            text, CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var parsed) => parsed,
                        _ => throw Bad("DateOnly أو نصه")
                    };
                case PgClrKind.TimeOnly:
                    return raw switch
                    {
                        TimeOnly value => value,
                        string text when TimeOnly.TryParse(
                            text, CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var parsed) => parsed,
                        _ => throw Bad("TimeOnly أو نصه")
                    };
                default:
                    throw new PgCopyException(
                        $"نوع عمود غير معروف {table.Name}." +
                        $"{column.Name}؛ لا نسخ بلا نوع معلن.",
                        table.Name);
            }
        }

        /// <summary>
        /// تحقق مسبق قبل فتح أي معاملة: أسماء فريدة، أعمدة فريدة،
        /// مفتاح أساسي صحيح/نصي/Guid مفرد أو مركب (شرط الترقيم
        /// المفتاحي)، لا فلوس عائمة، وأوصاف FK مكتملة الأعمدة.
        /// </summary>
        private static void ValidateSpecs(
            IReadOnlyList<PgTableDescriptor> tables)
        {
            if (tables.Count == 0)
                throw new ArgumentException(
                    "لا جداول للنسخ.", nameof(tables));

            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var table in tables)
            {
                if (table is null ||
                    string.IsNullOrWhiteSpace(table.Name))
                    throw new ArgumentException(
                        "جدول بلا اسم في قائمة النسخ.",
                        nameof(tables));
                if (!seen.Add(table.Name))
                    throw new ArgumentException(
                        $"الجدول {table.Name} مكرر في قائمة النسخ.",
                        nameof(tables));
                if (table.Columns is null ||
                    table.Columns.Count == 0)
                    throw new ArgumentException(
                        $"الجدول {table.Name} بلا أعمدة في الوصف.",
                        nameof(tables));

                var columns = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var column in table.Columns)
                {
                    if (string.IsNullOrWhiteSpace(column.Name) ||
                        !columns.Add(column.Name))
                        throw new ArgumentException(
                            $"عمود بلا اسم أو مكرر في الجدول " +
                            $"{table.Name}.",
                            nameof(tables));
                    if (column.ClrKind == PgClrKind.Unknown)
                        throw new ArgumentException(
                            $"نوع العمود {table.Name}.{column.Name} " +
                            "غير معلن؛ لا نسخ بلا نوع.",
                            nameof(tables));
                    if (column.IsMoney &&
                        column.ClrKind is PgClrKind.Double
                            or PgClrKind.Single)
                        throw new ArgumentException(
                            $"عمود الفلوس {table.Name}.{column.Name} " +
                            "عائم (REAL/double)؛ تحويله أثناء النسخ " +
                            "يخفي فرق تقريب — يُصلَح النوع أولًا.",
                            nameof(tables));
                    // decimal معلن decimal(p,s)/NUMERIC/REAL في
                    // SQLite مخزّن REAL فعليًا (ألفة NUMERIC):
                    // ارفض قبل بدء النسخ لا في منتصف الصفوف.
                    if (column.ClrKind == PgClrKind.Decimal &&
                        PostgresModelAudit.SqliteAffinity(
                            column.StoreType) is "REAL" or "NUMERIC")
                        throw new ArgumentException(
                            $"عمود decimal {table.Name}." +
                            $"{column.Name} معلن «{column.StoreType}» " +
                            "في SQLite فتخزينه الفعلي REAL (ألفة " +
                            "NUMERIC)؛ قرّر تقريبه ووثّق الفرق أو " +
                            "حوّل تخزينه إلى TEXT قبل النسخ.",
                            nameof(tables));
                }

                var keys = table.PrimaryKeyColumns;
                if (keys.Count == 0)
                    throw new ArgumentException(
                        $"الجدول {table.Name} بلا مفتاح أساسي " +
                        "للترقيم المفتاحي.",
                        nameof(tables));
                foreach (var key in keys)
                {
                    if (key.ClrKind is not (PgClrKind.Int64
                            or PgClrKind.Int32 or PgClrKind.Text
                            or PgClrKind.Guid))
                        throw new ArgumentException(
                            $"مفتاح الجدول {table.Name}.{key.Name} " +
                            $"من نوع {key.ClrKind} لا يدعمه الترقيم " +
                            "المفتاحي؛ المدعوم عدد صحيح/نص/Guid " +
                            "مفردًا أو مركبًا.",
                            nameof(tables));
                    if (key.IsNullable)
                        throw new ArgumentException(
                            $"عمود المفتاح {table.Name}.{key.Name} " +
                            "موصوف قابلًا للإلغاء؛ المفتاح الأساسي " +
                            "لا يقبل NULL في PostgreSQL.",
                            nameof(tables));
                    if (key.ClrKind == PgClrKind.Text
                        && !string.IsNullOrWhiteSpace(key.Collation)
                        && !string.Equals(key.Collation, "BINARY",
                            StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException(
                            $"مفتاح نصي {table.Name}.{key.Name} بـ " +
                            $"Collation «{key.Collation}» ترتيبه " +
                            "يختلف بين الجهتين؛ BINARY فقط.",
                            nameof(tables));
                    if (key.IsIdentity
                        && (keys.Count != 1
                            || key.ClrKind is not (PgClrKind.Int32
                                or PgClrKind.Int64)))
                        throw new ArgumentException(
                            $"هوية مولّدة على مفتاح {table.Name}." +
                            $"{key.Name} غير العددي المفرد؛ لا " +
                            "sequence يقابلها.",
                            nameof(tables));
                }
                var ordinals = keys
                    .Where(k => k.PrimaryKeyOrdinal > 0)
                    .Select(k => k.PrimaryKeyOrdinal).ToList();
                if (ordinals.Count != ordinals.Distinct().Count()
                    || (ordinals.Count > 0
                        && ordinals.Count != keys.Count))
                    throw new ArgumentException(
                        $"ترتيب أعمدة مفتاح الجدول {table.Name} " +
                        "المركب ناقص أو مكرر؛ يُعلن لكل عمود " +
                        "مفتاح أو لا يُعلن أصلًا.",
                        nameof(tables));

                // أوصاف FK بأعمدتها تُفحص هنا؛ ترتيب التبعيات
                // والدورات يخططهما PgCopyPlanner بعدها.
                foreach (var foreignKey in table.ForeignKeys)
                {
                    if (foreignKey.Columns is null
                        || foreignKey.Columns.Count == 0
                        || foreignKey.PrincipalColumns is null
                        || foreignKey.PrincipalColumns.Count
                            != foreignKey.Columns.Count
                        || string.IsNullOrWhiteSpace(
                            foreignKey.PrincipalTable))
                        throw new ArgumentException(
                            $"وصف مفتاح خارجي ناقص في الجدول " +
                            $"{table.Name} ({foreignKey.Name}).",
                            nameof(tables));
                    foreach (var columnName in foreignKey.Columns)
                    {
                        if (!columns.Contains(columnName))
                            throw new ArgumentException(
                                $"عمود FK {columnName} غير موجود " +
                                $"في وصف الجدول {table.Name}.",
                                nameof(tables));
                    }
                }
            }
        }

        private static async Task RollbackQuietlyAsync(
            IPgCopyTransaction transaction)
        {
            try
            {
                await transaction.RollbackAsync(
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // التراجع الفاشل لا يحجب سبب الفشل الأصلي؛
                // التخلص من المعاملة يتراجع ضمنيًا بحسب العقد.
            }
            await transaction.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>خطة نسخ جدول: أعمدة FK دورية تُفرَّغ ثم تُملأ.</summary>
    internal sealed record PgTableCopyPlan(
        PgTableDescriptor Table,
        IReadOnlyList<string> NullThenUpdateColumns);

    /// <summary>
    /// تخطيط ترتيب النسخ ودورات FK: المكوّنات المترابطة
    /// بقوة (SCC) في رسم التبعيات هي الدورات؛ بين المكوّنات
    /// ترتيب طوبولوجي (المُشار إليه قبل المُشير) وداخل
    /// المكوّن الدوري نسخ مرحلتين. FK داخل دورة أعمدته
    /// قابلة للإلغاء يُفرَّغ في المرحلة الأولى ويُملأ في
    /// الثانية؛ غير القابل (NOT NULL أو جزء من المفتاح
    /// أو قيد فريد NULLS NOT DISTINCT) لا يمر إلا بهدف
    /// يؤجل فحص قيوده لنهاية المعاملة ويفحصها قبل
    /// الالتزام، وإلا رُفض قبل فتح أي معاملة.
    /// </summary>
    internal static class PgCopyPlanner
    {
        /// <summary>ترتيب نسخ آمن وحده، بلا حكم على الدورات.</summary>
        public static IReadOnlyList<PgTableDescriptor> Order(
            IReadOnlyList<PgTableDescriptor> tables) =>
            ComponentsInCopyOrder(tables)
                .SelectMany(component => component)
                .ToList();

        public static IReadOnlyList<PgTableCopyPlan> Plan(
            IReadOnlyList<PgTableDescriptor> tables,
            bool targetDefersForeignKeyChecks)
        {
            var components = ComponentsInCopyOrder(tables);
            var componentOf = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < components.Count; i++)
            foreach (var table in components[i])
                componentOf[table.Name] = i;

            var plans = new List<PgTableCopyPlan>();
            foreach (var component in components)
            foreach (var table in component)
            {
                var nulled = new List<string>();
                foreach (var foreignKey in table.ForeignKeys)
                {
                    if (!componentOf.TryGetValue(
                            foreignKey.PrincipalTable,
                            out var principalComponent)
                        || principalComponent
                            != componentOf[table.Name])
                        continue;
                    // FK داخل دورة (أو ذاتي): مرحلتان إن أمكن.
                    var reason = CannotNullReason(table, foreignKey);
                    if (reason is null)
                    {
                        foreach (var column in foreignKey.Columns)
                        {
                            if (!nulled.Contains(
                                    column,
                                    StringComparer.OrdinalIgnoreCase))
                                nulled.Add(column);
                        }
                    }
                    else if (!targetDefersForeignKeyChecks)
                    {
                        throw new ArgumentException(
                            $"المفتاح الخارجي {foreignKey.Name} في " +
                            $"الجدول {table.Name} داخل دورة مع " +
                            $"{foreignKey.PrincipalTable} ولا يمكن " +
                            $"نسخه على مرحلتين: {reason}. يلزم هدف " +
                            "يؤجل فحص قيود FK لنهاية المعاملة " +
                            "ويفحصها قبل الالتزام.",
                            nameof(tables));
                    }
                }

                // حافة دورة معلنة اسمًا فقط (Dependencies) بلا
                // وصف FK بأعمدة: لا أعمدة تُفرَّغ، فإما تأجيل
                // هدف أو رفض صريح بدل كسر قيد أثناء النسخ.
                foreach (var dependency in table.Dependencies)
                {
                    if (!componentOf.TryGetValue(
                            dependency, out var depComponent)
                        || depComponent != componentOf[table.Name])
                        continue;
                    var covered = table.ForeignKeys.Any(fk =>
                        string.Equals(
                            fk.PrincipalTable, dependency,
                            StringComparison.OrdinalIgnoreCase));
                    if (!covered
                        && !targetDefersForeignKeyChecks)
                        throw new ArgumentException(
                            $"دورة تبعيات بين {table.Name} و" +
                            $"{dependency} بلا وصف مفتاح خارجي " +
                            "بأعمدته؛ النسخ على مرحلتين يحتاج " +
                            "أعمدة FK معلنة، أو هدفًا يؤجل فحص " +
                            "قيوده لنهاية المعاملة.",
                            nameof(tables));
                }

                // ترتيب الأعمدة المفرَّغة بترتيب الوصف حتميًا.
                var orderedNulled = table.Columns
                    .Where(c => nulled.Contains(
                        c.Name, StringComparer.OrdinalIgnoreCase))
                    .Select(c => c.Name)
                    .ToList();
                plans.Add(new PgTableCopyPlan(
                    table, orderedNulled));
            }
            return plans;
        }

        private static string? CannotNullReason(
            PgTableDescriptor table,
            PgForeignKeyDescriptor foreignKey)
        {
            foreach (var columnName in foreignKey.Columns)
            {
                var column = table.Columns.First(c =>
                    string.Equals(
                        c.Name, columnName,
                        StringComparison.OrdinalIgnoreCase));
                if (column.IsPrimaryKey)
                    return $"العمود {column.Name} جزء من " +
                           "المفتاح الأساسي فلا يُفرَّغ";
                if (!column.IsNullable)
                    return $"العمود {column.Name} غير قابل " +
                           "للإلغاء (NOT NULL)";
            }
            var nullsNotDistinct = table.Uniques.FirstOrDefault(
                unique => unique.NullsNotDistinct
                    && unique.Columns.Any(column =>
                        foreignKey.Columns.Contains(
                            column,
                            StringComparer.OrdinalIgnoreCase)));
            if (nullsNotDistinct is not null)
                return $"القيد الفريد {nullsNotDistinct.Name} " +
                       "NULLS NOT DISTINCT فيصطدم التفريغ " +
                       "المؤقت بصف آخر";
            return null;
        }

        /// <summary>
        /// مكوّنات مترابطة بقوة بترتيب نسخ: مكوّن المُشار
        /// إليه قبل مكوّن المُشير، وثبات بترتيب الإدخال عند
        /// التعادل حتى لا يتغير الترتيب بين تشغيلين.
        /// </summary>
        private static List<List<PgTableDescriptor>>
            ComponentsInCopyOrder(
                IReadOnlyList<PgTableDescriptor> tables)
        {
            var byName = tables.ToDictionary(
                t => t.Name, StringComparer.OrdinalIgnoreCase);
            var inputIndex = tables
                .Select((table, index) => (table.Name, index))
                .ToDictionary(
                    pair => pair.Name, pair => pair.index,
                    StringComparer.OrdinalIgnoreCase);

            // حواف تابع ← مُشار إليه من الأسماء وأوصاف FK معًا.
            var edges = tables.ToDictionary(
                table => table.Name,
                table => table.Dependencies
                    .Concat(table.ForeignKeys.Select(
                        fk => fk.PrincipalTable))
                    .Where(name => byName.ContainsKey(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

            // Tarjan: كل مكوّن دورة أو جدول وحيد بلا دورة.
            var indexOf = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            var lowLink = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            var onStack = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<string>();
            var components = new List<List<PgTableDescriptor>>();
            var counter = 0;

            foreach (var table in tables)
            {
                if (!indexOf.ContainsKey(table.Name))
                    Visit(table.Name);
            }

            void Visit(string name)
            {
                indexOf[name] = lowLink[name] = counter++;
                stack.Push(name);
                onStack.Add(name);
                foreach (var next in edges[name])
                {
                    if (!indexOf.ContainsKey(next))
                    {
                        Visit(next);
                        lowLink[name] = Math.Min(
                            lowLink[name], lowLink[next]);
                    }
                    else if (onStack.Contains(next))
                    {
                        lowLink[name] = Math.Min(
                            lowLink[name], indexOf[next]);
                    }
                }
                if (lowLink[name] != indexOf[name])
                    return;
                var component = new List<PgTableDescriptor>();
                string member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    component.Add(byName[member]);
                }
                while (!string.Equals(
                    member, name, StringComparison.OrdinalIgnoreCase));
                component.Sort((a, b) =>
                    inputIndex[a.Name].CompareTo(inputIndex[b.Name]));
                components.Add(component);
            }

            // ترتيب المكوّنات: لا يُنسخ مكوّن قبل مكوّنات
            // المُشار إليهم خارجه؛ الأسبق إدخالًا عند التعادل.
            var componentOf = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < components.Count; i++)
            foreach (var table in components[i])
                componentOf[table.Name] = i;
            var prerequisites = components
                .Select((component, i) => component
                    .SelectMany(table => edges[table.Name])
                    .Select(name => componentOf[name])
                    .Where(other => other != i)
                    .ToHashSet())
                .ToList();
            var emitted = new bool[components.Count];
            var ordered = new List<List<PgTableDescriptor>>();
            while (ordered.Count < components.Count)
            {
                var next = Enumerable.Range(0, components.Count)
                    .Where(i => !emitted[i]
                        && prerequisites[i].All(p => emitted[p]))
                    .OrderBy(i => components[i]
                        .Min(t => inputIndex[t.Name]))
                    .First();
                emitted[next] = true;
                ordered.Add(components[next]);
            }
            return ordered;
        }
    }
}
