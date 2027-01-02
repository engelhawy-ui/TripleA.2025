using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4 + 63/64: ناسخ SQLite ← PostgreSQL عبر
    /// واجهات مجردة. مصدر وهدف وهميان في الذاكرة يحاكيان
    /// عقدي الترقيم المفتاحي (عددي/نصي/Guid/مركب) والمعاملة
    /// (التزام/تراجع) وفرض FK فوريًا، فتُختبر قواعد النسخ
    /// على مرحلتين لدورات FK والمطابقة (صفوف ومجاميع فلوس
    /// وبصمة) بلا قاعدة بيانات وبلا حزم.
    /// </summary>
    public class Plan4PgCopierTests
    {
        // ---------- أوصاف وصفوف ----------

        private static PgTableDescriptor Clients() => new(
            "Clients",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "Name", PgClrKind.Text, "TEXT"),
                new PgColumnDescriptor(
                    "Balance", PgClrKind.Decimal, "TEXT",
                    IsMoney: true),
                new PgColumnDescriptor(
                    "IsActive", PgClrKind.Boolean, "INTEGER")
            });

        private static PgTableDescriptor Payments() => new(
            "Payments",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "ClientId", PgClrKind.Int64, "INTEGER"),
                new PgColumnDescriptor(
                    "Amount", PgClrKind.Decimal, "TEXT",
                    IsNullable: true, IsMoney: true)
            },
            DependsOn: new[] { "Clients" });

        private static PgCopyRow Client(
            long id, string name, object balance, object active) =>
            new(id, new Dictionary<string, object?>
            {
                ["Id"] = id,
                ["Name"] = name,
                ["Balance"] = balance,
                ["IsActive"] = active
            });

        private static PgCopyRow Payment(
            long id, long clientId, object? amount) =>
            new(id, new Dictionary<string, object?>
            {
                ["Id"] = id,
                ["ClientId"] = clientId,
                ["Amount"] = amount
            });

        // ---------- وهميات ----------

        private sealed class FakeSource : IPgCopySource
        {
            public Dictionary<string, List<PgCopyRow>> Data { get; } =
                new(StringComparer.OrdinalIgnoreCase);

            public List<PgCopyKey?> AfterKeys { get; } = new();

            /// <summary>تجاوز كامل للقراءة لاختبار كسر العقد.</summary>
            public Func<PgTableDescriptor, PgCopyKey?, int,
                IReadOnlyList<PgCopyRow>>? Handler { get; set; }

            public Task<IReadOnlyList<PgCopyRow>> ReadBatchAsync(
                PgTableDescriptor table, PgCopyKey? afterKey,
                int batchSize, CancellationToken cancellationToken)
            {
                AfterKeys.Add(afterKey);
                if (Handler is not null)
                    return Task.FromResult(
                        Handler(table, afterKey, batchSize));
                var rows = Data.TryGetValue(table.Name, out var all)
                    ? all.Where(r => afterKey is null ||
                                     r.Key > afterKey)
                         .Take(batchSize)
                         .ToList()
                    : new List<PgCopyRow>();
                return Task.FromResult<IReadOnlyList<PgCopyRow>>(rows);
            }
        }

        private sealed class FakeTarget : IPgCopyTarget
        {
            private Dictionary<string, List<PgCopyRow>> _committed =
                new(StringComparer.OrdinalIgnoreCase);
            private Dictionary<string, List<PgCopyRow>>? _staging;

            public bool Begun { get; private set; }
            public bool Committed { get; private set; }
            public bool RolledBack { get; private set; }
            public int WriteCalls { get; private set; }
            public int UpdateCalls { get; private set; }

            /// <summary>كل صف كُتب كما وصل، لإثبات تفريغ المرحلة الأولى.</summary>
            public List<(string Table, PgCopyRow Row)> WrittenLog
            { get; } = new();

            /// <summary>
            /// أوصاف تُفرض مفاتيحها الخارجية فورًا عند كل كتابة/
            /// تحديث كما يفعل PostgreSQL بقيد فوري؛ دورة بلا
            /// مرحلتين تفشل هنا فعلًا.
            /// </summary>
            public IReadOnlyList<PgTableDescriptor>?
                EnforceForeignKeysOf { get; set; }

            /// <summary>عبث بالصفوف قبل تخزينها لمحاكاة فقد/تحريف.</summary>
            public Func<string, IReadOnlyList<PgCopyRow>,
                IReadOnlyList<PgCopyRow>>? Sabotage { get; set; }

            public void Seed(string table, params PgCopyRow[] rows) =>
                _committed[table] = rows.ToList();

            public IReadOnlyList<PgCopyRow> CommittedRows(
                string table) =>
                _committed.TryGetValue(table, out var rows)
                    ? rows
                    : Array.Empty<PgCopyRow>();

            private Dictionary<string, List<PgCopyRow>> Store =>
                _staging ?? _committed;

            public Task<IPgCopyTransaction> BeginTransactionAsync(
                CancellationToken cancellationToken)
            {
                Begun = true;
                _staging = _committed.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.ToList(),
                    StringComparer.OrdinalIgnoreCase);
                return Task.FromResult<IPgCopyTransaction>(
                    new FakeTransaction(this));
            }

            public Task<long> CountRowsAsync(
                PgTableDescriptor table,
                CancellationToken cancellationToken) =>
                Task.FromResult(
                    (long)(Store.TryGetValue(table.Name, out var rows)
                        ? rows.Count
                        : 0));

            public Task WriteBatchAsync(
                PgTableDescriptor table,
                IReadOnlyList<PgCopyRow> rows,
                CancellationToken cancellationToken)
            {
                WriteCalls++;
                var stored = Sabotage?.Invoke(table.Name, rows)
                    ?? rows;
                if (!Store.TryGetValue(table.Name, out var list))
                    Store[table.Name] = list = new List<PgCopyRow>();
                list.AddRange(stored);
                foreach (var row in stored)
                    WrittenLog.Add((table.Name, row));
                EnforceForeignKeys(table);
                return Task.CompletedTask;
            }

            public Task UpdateBatchAsync(
                PgTableDescriptor table,
                IReadOnlyList<PgCopyRow> rows,
                CancellationToken cancellationToken)
            {
                UpdateCalls++;
                if (!Store.TryGetValue(table.Name, out var list))
                    throw new InvalidOperationException(
                        "تحديث جدول غير مكتوب: " + table.Name);
                foreach (var update in rows)
                {
                    var index = list.FindIndex(
                        r => r.Key.Equals(update.Key));
                    if (index < 0)
                        throw new InvalidOperationException(
                            "تحديث صف غائب: " + update.Key);
                    var values = new Dictionary<string, object?>(
                        list[index].Values,
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in update.Values)
                        values[pair.Key] = pair.Value;
                    list[index] = new PgCopyRow(
                        update.Key, values);
                }
                EnforceForeignKeys(table);
                return Task.CompletedTask;
            }

            private void EnforceForeignKeys(PgTableDescriptor table)
            {
                var descriptor = EnforceForeignKeysOf?
                    .FirstOrDefault(t => string.Equals(
                        t.Name, table.Name,
                        StringComparison.OrdinalIgnoreCase));
                if (descriptor is null)
                    return;
                foreach (var foreignKey in descriptor.ForeignKeys)
                {
                    var principalRows = Store.TryGetValue(
                            foreignKey.PrincipalTable, out var found)
                        ? found
                        : new List<PgCopyRow>();
                    foreach (var row in Store[table.Name])
                    {
                        var values = foreignKey.Columns
                            .Select(c => row.Values[c])
                            .ToList();
                        // MATCH SIMPLE: أي مكوّن فارغ يمر.
                        if (values.Any(v => v is null))
                            continue;
                        var exists = principalRows.Any(principal =>
                            foreignKey.PrincipalColumns
                                .Select((c, i) => Equals(
                                    principal.Values[c], values[i]))
                                .All(match => match));
                        if (!exists)
                            throw new InvalidOperationException(
                                $"FK يتيم {foreignKey.Name} في " +
                                $"{table.Name} بالمفتاح {row.Key}.");
                    }
                }
            }

            public Task<PgTableSnapshot> ReadSnapshotAsync(
                PgTableDescriptor table,
                CancellationToken cancellationToken)
            {
                var rows = (Store.TryGetValue(
                        table.Name, out var stored)
                    ? stored
                    : new List<PgCopyRow>())
                    .OrderBy(r => r.Key).ToList();
                var sums = table.Columns.Where(c => c.IsMoney)
                    .ToDictionary(
                        c => c.Name,
                        c => rows.Sum(r =>
                            r.Values[c.Name] is decimal value
                                ? value
                                : 0m),
                        StringComparer.OrdinalIgnoreCase);
                var checksum = new PgCopyChecksumBuilder(table);
                foreach (var row in rows)
                    checksum.Add(row);
                return Task.FromResult(new PgTableSnapshot(
                    table.Name,
                    rows.Count,
                    sums,
                    checksum.Digest(),
                    rows.Count == 0
                        ? null : rows[0].Key.AsSingleLong,
                    rows.Count == 0
                        ? null : rows[^1].Key.AsSingleLong,
                    rows.Count == 0
                        ? null
                        : rows[0].Key.ToCanonicalString(),
                    rows.Count == 0
                        ? null
                        : rows[^1].Key.ToCanonicalString()));
            }

            private sealed class FakeTransaction : IPgCopyTransaction
            {
                private readonly FakeTarget _target;
                private bool _done;

                public FakeTransaction(FakeTarget target) =>
                    _target = target;

                public Task CommitAsync(
                    CancellationToken cancellationToken)
                {
                    _done = true;
                    _target.Committed = true;
                    if (_target._staging is not null)
                        _target._committed = _target._staging;
                    _target._staging = null;
                    return Task.CompletedTask;
                }

                public Task RollbackAsync(
                    CancellationToken cancellationToken)
                {
                    _done = true;
                    _target.RolledBack = true;
                    _target._staging = null;
                    return Task.CompletedTask;
                }

                public ValueTask DisposeAsync()
                {
                    if (!_done)
                    {
                        _target.RolledBack = true;
                        _target._staging = null;
                    }
                    return ValueTask.CompletedTask;
                }
            }
        }

        private sealed class SyncProgress : IProgress<PgCopyProgress>
        {
            public List<PgCopyProgress> Reports { get; } = new();
            public void Report(PgCopyProgress value) =>
                Reports.Add(value);
        }

        private static FakeSource StandardSource()
        {
            var source = new FakeSource();
            source.Data["Clients"] = new List<PgCopyRow>
            {
                // تمثيلات تخزين SQLite: decimal نصًا وbool عددًا.
                Client(1, "أحمد", "1500.50", 1L),
                Client(2, "سارة", -200m, 0L),
                Client(5, "منى", "0", true)
            };
            source.Data["Payments"] = new List<PgCopyRow>
            {
                Payment(10, 1, "100.25"),
                Payment(11, 1, null),
                Payment(12, 2, 50m)
            };
            return source;
        }

        // ---------- نسخ ناجح ومطابقة ----------

        [Fact]
        public async Task Copy_CommitsOnlyWhenRowsAndSumsMatch()
        {
            var target = new FakeTarget();
            var progress = new SyncProgress();
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target,
                new PgCopyOptions(BatchSize: 2));

            var result = await copier.CopyAsync(
                new[] { Clients(), Payments() }, progress);

            Assert.True(result.Committed);
            Assert.True(result.IsReconciled);
            Assert.True(target.Committed);
            Assert.False(target.RolledBack);
            Assert.Equal(6, result.TotalRows);

            var clients = result.Tables.Single(
                t => t.Table == "Clients");
            Assert.Equal(3, clients.RowsRead);
            Assert.Equal(2, clients.Batches);
            Assert.Equal(1300.50m,
                clients.SourceSnapshot.Sums["Balance"]);
            Assert.Equal(1300.50m,
                clients.TargetSnapshot!.Sums["Balance"]);
            Assert.Equal(1, clients.SourceSnapshot.MinKey);
            Assert.Equal(5, clients.SourceSnapshot.MaxKey);
            Assert.Equal(
                clients.SourceSnapshot.Checksum,
                clients.TargetSnapshot.Checksum);

            // null في عمود فلوس لا يدخل المجموع.
            var payments = result.Tables.Single(
                t => t.Table == "Payments");
            Assert.Equal(150.25m,
                payments.SourceSnapshot.Sums["Amount"]);

            // القيم وصلت مطبَّعة بأنواع قانونية.
            var stored = target.CommittedRows("Clients");
            Assert.Equal(1500.50m, stored[0].Values["Balance"]);
            Assert.Equal(true, stored[0].Values["IsActive"]);
            Assert.Equal(false, stored[1].Values["IsActive"]);

            Assert.Equal(6,
                progress.Reports[^1].RowsCopiedTotal);
            Assert.Equal(2,
                progress.Reports[^1].TablesCompleted);
        }

        [Fact]
        public async Task Copy_UsesKeysetPagination()
        {
            var source = StandardSource();
            var copier = new SqliteToPostgresCopier(
                source, new FakeTarget(),
                new PgCopyOptions(BatchSize: 2));

            await copier.CopyAsync(new[] { Clients() });

            // بداية، ثم بعد آخر مفتاح في كل دفعة، حتى دفعة فارغة.
            Assert.Equal(
                new[] { null, "n:2", "n:5" },
                source.AfterKeys.Select(
                    k => k?.ToCanonicalString()));
        }

        [Fact]
        public async Task Copy_EmptyTable_MatchesWithZeroSums()
        {
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                new FakeSource(), target);

            var result = await copier.CopyAsync(
                new[] { Clients() });

            Assert.True(result.Committed);
            var outcome = Assert.Single(result.Tables);
            Assert.Equal(0, outcome.RowsRead);
            Assert.Equal(0m,
                outcome.SourceSnapshot.Sums["Balance"]);
            Assert.Null(outcome.SourceSnapshot.MinKey);
            Assert.Equal(
                outcome.SourceSnapshot.Checksum,
                outcome.TargetSnapshot!.Checksum);
        }

        // ---------- فرق يعني تراجعًا لا التزامًا ----------

        [Fact]
        public async Task Copy_LostRow_RollsBackAndReportsMismatch()
        {
            var target = new FakeTarget
            {
                Sabotage = (table, rows) => table == "Payments"
                    ? rows.Skip(1).ToList()
                    : rows
            };
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target);

            var result = await copier.CopyAsync(
                new[] { Clients(), Payments() });

            Assert.False(result.Committed);
            Assert.False(result.IsReconciled);
            Assert.True(target.RolledBack);
            Assert.False(target.Committed);
            // لا أثر لأي جدول بعد التراجع، حتى المطابق منها.
            Assert.Empty(target.CommittedRows("Clients"));
            Assert.Empty(target.CommittedRows("Payments"));

            var payments = result.Reconciliation.Tables.Single(
                t => t.Table == "Payments");
            Assert.Equal(
                PgReconciliationStatus.Mismatch, payments.Status);
            Assert.Equal(3, payments.SourceRows);
            Assert.Equal(2, payments.TargetRows);
            var difference = Assert.Single(
                payments.MoneyDifferences);
            Assert.Equal("Amount", difference.Column);
            Assert.Equal(-100.25m, difference.Difference);
        }

        [Fact]
        public async Task Copy_AlteredTextSameSums_CaughtByChecksum()
        {
            var target = new FakeTarget
            {
                Sabotage = (table, rows) => table == "Clients"
                    ? rows.Select(r => r.Key.AsSingleLong == 2
                        ? new PgCopyRow(r.Key,
                            new Dictionary<string, object?>(
                                r.Values)
                            {
                                ["Name"] = "اسم محرّف"
                            })
                        : r).ToList()
                    : rows
            };
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target);

            var result = await copier.CopyAsync(
                new[] { Clients() });

            Assert.False(result.Committed);
            Assert.True(target.RolledBack);
            var clients = Assert.Single(
                result.Reconciliation.Tables);
            Assert.Equal(clients.SourceRows, clients.TargetRows);
            Assert.Empty(clients.MoneyDifferences);
            Assert.Equal(false, clients.ChecksumMatches);
        }

        [Fact]
        public async Task Copy_MoneyWithinTolerance_StillBlockedByChecksum()
        {
            var target = new FakeTarget
            {
                Sabotage = (table, rows) => rows.Select(r =>
                    r.Key.AsSingleLong == 1
                        ? new PgCopyRow(r.Key,
                            new Dictionary<string, object?>(
                                r.Values)
                            {
                                ["Balance"] = 1500.51m
                            })
                        : r).ToList()
            };
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target,
                new PgCopyOptions(MoneyTolerance: 0.01m));

            var result = await copier.CopyAsync(
                new[] { Clients() });

            // التفاوت المعلن يمرّر المجموع، لكن البصمة تظل
            // شاهدة على اختلاف المحتوى فلا التزام.
            Assert.False(result.Committed);
            Assert.True(target.RolledBack);
        }

        // ---------- حراس قبل/أثناء النسخ ----------

        [Fact]
        public async Task Copy_NonEmptyTarget_RefusedBeforeAnyWrite()
        {
            var target = new FakeTarget();
            target.Seed("Clients",
                Client(99, "قديم", 1m, true));
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target);

            var error = await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { Clients() }));

            Assert.Equal("Clients", error.Table);
            Assert.Equal(0, target.WriteCalls);
            Assert.True(target.RolledBack);
            Assert.Single(target.CommittedRows("Clients"));
        }

        [Fact]
        public async Task Copy_FloatMoney_RefusedBeforeTransaction()
        {
            var table = new PgTableDescriptor(
                "Legacy",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true),
                    new PgColumnDescriptor(
                        "Amount", PgClrKind.Double, "REAL",
                        IsMoney: true)
                });
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                new FakeSource(), target);

            await Assert.ThrowsAsync<ArgumentException>(
                () => copier.CopyAsync(new[] { table }));

            Assert.False(target.Begun);
        }

        [Fact]
        public async Task Copy_DependencyAfterDependent_Reordered()
        {
            // ترتيب الإدخال لا يُوثق به: التابع قبل المُشار
            // إليه يُعاد ترتيبه بدل كسر FK أو رفض النسخ.
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target);

            var result = await copier.CopyAsync(
                new[] { Payments(), Clients() });

            Assert.True(result.Committed);
            Assert.Equal(
                new[] { "Clients", "Payments" },
                result.Tables.Select(t => t.Table));
        }

        [Fact]
        public async Task Copy_DuplicateKeyFromSource_RollsBack()
        {
            var source = new FakeSource
            {
                Handler = (table, afterKey, batchSize) =>
                    afterKey is null
                        ? new[]
                        {
                            Client(1, "أ", 1m, true),
                            Client(2, "ب", 2m, true)
                        }
                        : new[] { Client(2, "ب مكرر", 2m, true) }
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target, new PgCopyOptions(BatchSize: 2));

            var error = await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { Clients() }));

            Assert.Equal("Clients", error.Table);
            Assert.True(target.RolledBack);
            Assert.Empty(target.CommittedRows("Clients"));
        }

        [Fact]
        public async Task Copy_NullInRequiredColumn_RollsBack()
        {
            var source = new FakeSource();
            source.Data["Clients"] = new List<PgCopyRow>
            {
                new(1, new Dictionary<string, object?>
                {
                    ["Id"] = 1L,
                    ["Name"] = null,
                    ["Balance"] = 1m,
                    ["IsActive"] = true
                })
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target);

            await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { Clients() }));

            Assert.True(target.RolledBack);
            Assert.Equal(0, target.WriteCalls);
        }

        [Fact]
        public async Task Copy_SourceFailure_WrappedWithTableContext()
        {
            var source = new FakeSource
            {
                Handler = (table, afterKey, batchSize) =>
                    throw new InvalidOperationException("انقطع")
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target);

            var error = await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { Clients() }));

            Assert.Equal("Clients", error.Table);
            Assert.IsType<InvalidOperationException>(
                error.InnerException);
            Assert.True(target.RolledBack);
        }

        [Fact]
        public async Task Copy_Cancelled_RollsBackUnwrapped()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                StandardSource(), target);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => copier.CopyAsync(
                    new[] { Clients() }, null,
                    cancellation.Token));

            Assert.True(target.RolledBack);
            Assert.False(target.Committed);
        }

        // ---------- مفاتيح نصية/Guid/مركبة (63/64) ----------

        private static PgTableDescriptor Codes() => new(
            "Codes",
            new[]
            {
                new PgColumnDescriptor(
                    "Code", PgClrKind.Text, "TEXT",
                    IsPrimaryKey: true),
                new PgColumnDescriptor(
                    "Amount", PgClrKind.Decimal, "TEXT",
                    IsMoney: true)
            });

        private static PgCopyRow CodeRow(string code, object amount) =>
            new(PgCopyKey.Of(code), new Dictionary<string, object?>
            {
                ["Code"] = code,
                ["Amount"] = amount
            });

        [Fact]
        public async Task Copy_TextKey_KeysetBatchesAndRange()
        {
            var source = new FakeSource();
            // ترتيب BINARY: ‏A قبل a10 قبل a2 قبل العربية.
            source.Data["Codes"] = new List<PgCopyRow>
            {
                CodeRow("A-1", "10.00"),
                CodeRow("a10", "20.00"),
                CodeRow("a2", "30.00"),
                CodeRow("عميل-1", "40.00")
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target, new PgCopyOptions(BatchSize: 3));

            var result = await copier.CopyAsync(new[] { Codes() });

            Assert.True(result.Committed);
            var outcome = Assert.Single(result.Tables);
            Assert.Equal(2, outcome.Batches);
            Assert.Equal(100m, outcome.SourceSnapshot.Sums["Amount"]);
            Assert.Equal(
                "s:3:A-1", outcome.SourceSnapshot.MinKeyText);
            Assert.Equal(
                "s:6:عميل-1", outcome.SourceSnapshot.MaxKeyText);
            Assert.Null(outcome.SourceSnapshot.MinKey);
            Assert.Equal(
                new[] { null, "s:2:a2", "s:6:عميل-1" },
                source.AfterKeys.Select(
                    k => k?.ToCanonicalString()));
        }

        [Fact]
        public async Task Copy_TextKeyOutOfOrder_RollsBack()
        {
            var source = new FakeSource();
            source.Data["Codes"] = new List<PgCopyRow>
            {
                CodeRow("a2", 1m),
                CodeRow("a10", 2m)
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target);

            await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { Codes() }));

            Assert.True(target.RolledBack);
            Assert.Empty(target.CommittedRows("Codes"));
        }

        [Fact]
        public async Task Copy_GuidKey_CanonicalOrderAndTextStorage()
        {
            var low = Guid.Parse(
                "7fffffff-0000-0000-0000-000000000001");
            var high = Guid.Parse(
                "80000000-0000-0000-0000-000000000002");
            // الترتيب القانوني في PgCopyKey (نص صغير
            // الأحرف = بايتات uuid): low قبل high، بلا
            // اعتماد على ترتيب Guid.CompareTo كمقدمة.
            Assert.True(
                PgCopyKey.Of(low).CompareTo(
                    PgCopyKey.Of(high)) < 0);
            Assert.True(
                PgCopyKey.Of(high).CompareTo(
                    PgCopyKey.Of(low)) > 0);
            var table = new PgTableDescriptor(
                "Devices",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Guid, "TEXT",
                        IsPrimaryKey: true),
                    new PgColumnDescriptor(
                        "Name", PgClrKind.Text, "TEXT")
                });
            var source = new FakeSource();
            source.Data["Devices"] = new List<PgCopyRow>
            {
                // مخزن نصًا بأحرف كبيرة كما قد يأتي من SQLite.
                new(PgCopyKey.Of(low),
                    new Dictionary<string, object?>
                    {
                        ["Id"] = low.ToString("D").ToUpperInvariant(),
                        ["Name"] = "أول"
                    }),
                new(PgCopyKey.Of(high),
                    new Dictionary<string, object?>
                    {
                        ["Id"] = high,
                        ["Name"] = "ثانٍ"
                    })
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target, new PgCopyOptions(BatchSize: 1));

            var result = await copier.CopyAsync(new[] { table });

            Assert.True(result.Committed);
            var outcome = Assert.Single(result.Tables);
            Assert.Equal(
                "g:" + low.ToString("D"),
                outcome.SourceSnapshot.MinKeyText);
            Assert.Equal(
                "g:" + high.ToString("D"),
                outcome.SourceSnapshot.MaxKeyText);
            Assert.Equal(
                low, target.CommittedRows("Devices")[0].Values["Id"]);
        }

        [Fact]
        public async Task Copy_CompositeKey_PkOrdinalWins()
        {
            // إعلان الأعمدة Seq قبل Code، لكن ترتيب المفتاح
            // Code ثم Seq: الترقيم والبصمة بهذا الترتيب.
            var table = new PgTableDescriptor(
                "Lines",
                new[]
                {
                    new PgColumnDescriptor(
                        "Seq", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true, PrimaryKeyOrdinal: 2),
                    new PgColumnDescriptor(
                        "Code", PgClrKind.Text, "TEXT",
                        IsPrimaryKey: true, PrimaryKeyOrdinal: 1),
                    new PgColumnDescriptor(
                        "Amount", PgClrKind.Decimal, "TEXT",
                        IsMoney: true)
                });
            PgCopyRow Line(string code, long seq, object amount) =>
                new(PgCopyKey.Of(code, seq),
                    new Dictionary<string, object?>
                    {
                        ["Seq"] = seq,
                        ["Code"] = code,
                        ["Amount"] = amount
                    });
            var source = new FakeSource();
            source.Data["Lines"] = new List<PgCopyRow>
            {
                Line("A", 2, "1.00"),
                Line("A", 10, "2.00"),
                Line("B", 1, "4.00")
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target, new PgCopyOptions(BatchSize: 2));

            var result = await copier.CopyAsync(new[] { table });

            Assert.True(result.Committed);
            var outcome = Assert.Single(result.Tables);
            Assert.Equal(7m, outcome.SourceSnapshot.Sums["Amount"]);
            Assert.Equal(
                "s:1:A|n:2", outcome.SourceSnapshot.MinKeyText);
            Assert.Equal(
                "s:1:B|n:1", outcome.SourceSnapshot.MaxKeyText);
            Assert.Equal(
                new[] { null, "s:1:A|n:10", "s:1:B|n:1" },
                source.AfterKeys.Select(
                    k => k?.ToCanonicalString()));
        }

        [Fact]
        public async Task Copy_CompositeDuplicateKey_RollsBack()
        {
            var table = new PgTableDescriptor(
                "Lines",
                new[]
                {
                    new PgColumnDescriptor(
                        "Code", PgClrKind.Text, "TEXT",
                        IsPrimaryKey: true, PrimaryKeyOrdinal: 1),
                    new PgColumnDescriptor(
                        "Seq", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true, PrimaryKeyOrdinal: 2)
                });
            PgCopyRow Line(long seq) => new(
                PgCopyKey.Of("A", seq),
                new Dictionary<string, object?>
                {
                    ["Code"] = "A",
                    ["Seq"] = seq
                });
            var source = new FakeSource();
            source.Data["Lines"] = new List<PgCopyRow>
            {
                Line(1), Line(1)
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target);

            await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { table }));

            Assert.True(target.RolledBack);
        }

        [Fact]
        public async Task Copy_NullTextPrimaryKey_RollsBack()
        {
            var source = new FakeSource();
            source.Data["Codes"] = new List<PgCopyRow>
            {
                new(PgCopyKey.Of("x"),
                    new Dictionary<string, object?>
                    {
                        ["Code"] = null,
                        ["Amount"] = 1m
                    })
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                source, target);

            await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(new[] { Codes() }));

            Assert.True(target.RolledBack);
            Assert.Equal(0, target.WriteCalls);
        }

        // ---------- دورات FK على مرحلتين (63/64) ----------

        private static PgTableDescriptor Departments(
            bool managerNullable = true) => new(
            "Departments",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "ManagerId", PgClrKind.Int64, "INTEGER",
                    IsNullable: managerNullable)
            },
            DependsOn: new[] { "Employees" },
            ForeignKeyList: new[]
            {
                new PgForeignKeyDescriptor(
                    "FK_Departments_Employees",
                    new[] { "ManagerId" }, "Employees",
                    new[] { "Id" })
            });

        private static PgTableDescriptor Employees(
            bool departmentNullable = true) => new(
            "Employees",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "DepartmentId", PgClrKind.Int64, "INTEGER",
                    IsNullable: departmentNullable),
                new PgColumnDescriptor(
                    "ManagerId", PgClrKind.Int64, "INTEGER",
                    IsNullable: true)
            },
            DependsOn: new[] { "Departments" },
            ForeignKeyList: new[]
            {
                new PgForeignKeyDescriptor(
                    "FK_Employees_Departments",
                    new[] { "DepartmentId" }, "Departments",
                    new[] { "Id" }),
                new PgForeignKeyDescriptor(
                    "FK_Employees_Employees",
                    new[] { "ManagerId" }, "Employees",
                    new[] { "Id" })
            });

        private static FakeSource CycleSource()
        {
            var source = new FakeSource();
            source.Data["Departments"] = new List<PgCopyRow>
            {
                new(1, new Dictionary<string, object?>
                {
                    ["Id"] = 1L, ["ManagerId"] = 10L
                })
            };
            source.Data["Employees"] = new List<PgCopyRow>
            {
                // مدير 10 هو 11 الآتي بعده: FK ذاتي عكس الترتيب.
                new(10, new Dictionary<string, object?>
                {
                    ["Id"] = 10L,
                    ["DepartmentId"] = 1L,
                    ["ManagerId"] = 11L
                }),
                new(11, new Dictionary<string, object?>
                {
                    ["Id"] = 11L,
                    ["DepartmentId"] = 1L,
                    ["ManagerId"] = null
                })
            };
            return source;
        }

        [Fact]
        public async Task Copy_ForeignKeyCycle_TwoPhasesCommits()
        {
            var tables = new[] { Employees(), Departments() };
            var target = new FakeTarget
            {
                EnforceForeignKeysOf = tables
            };
            var copier = new SqliteToPostgresCopier(
                CycleSource(), target,
                new PgCopyOptions(BatchSize: 1));

            var result = await copier.CopyAsync(tables);

            Assert.True(result.Committed);
            Assert.True(result.IsReconciled);
            // المرحلة الأولى كتبت FK الدورية فارغة فعلًا،
            // وإلا لرفضها فرض FK الفوري في الهدف الوهمي.
            Assert.Contains(target.WrittenLog, entry =>
                entry.Table == "Departments"
                && entry.Row.Values["ManagerId"] is null);
            Assert.Contains(target.WrittenLog, entry =>
                entry.Table == "Employees"
                && entry.Row.Key.AsSingleLong == 10
                && entry.Row.Values["DepartmentId"] is null
                && entry.Row.Values["ManagerId"] is null);
            // والمرحلة الثانية ملأتها بالقيم الأصلية.
            Assert.Equal(
                10L,
                target.CommittedRows("Departments")[0]
                    .Values["ManagerId"]);
            var employees = target.CommittedRows("Employees");
            Assert.Equal(1L, employees[0].Values["DepartmentId"]);
            Assert.Equal(11L, employees[0].Values["ManagerId"]);
            Assert.Equal(1L, employees[1].Values["DepartmentId"]);
            Assert.Null(employees[1].Values["ManagerId"]);
            Assert.True(target.UpdateCalls >= 2);
            Assert.Equal(
                1, result.Tables.Single(
                    t => t.Table == "Departments")
                    .DeferredForeignKeyUpdates);
            Assert.Equal(
                2, result.Tables.Single(
                    t => t.Table == "Employees")
                    .DeferredForeignKeyUpdates);
        }

        [Fact]
        public async Task Copy_SelfForeignKeyParentAfterChild_Commits()
        {
            var table = new PgTableDescriptor(
                "Nodes",
                new[]
                {
                    new PgColumnDescriptor(
                        "Code", PgClrKind.Text, "TEXT",
                        IsPrimaryKey: true),
                    new PgColumnDescriptor(
                        "ParentCode", PgClrKind.Text, "TEXT",
                        IsNullable: true)
                },
                ForeignKeyList: new[]
                {
                    new PgForeignKeyDescriptor(
                        "FK_Nodes_Nodes",
                        new[] { "ParentCode" }, "Nodes",
                        new[] { "Code" })
                });
            var source = new FakeSource();
            source.Data["Nodes"] = new List<PgCopyRow>
            {
                new(PgCopyKey.Of("a-child"),
                    new Dictionary<string, object?>
                    {
                        ["Code"] = "a-child",
                        ["ParentCode"] = "z-parent"
                    }),
                new(PgCopyKey.Of("z-parent"),
                    new Dictionary<string, object?>
                    {
                        ["Code"] = "z-parent",
                        ["ParentCode"] = null
                    })
            };
            var target = new FakeTarget
            {
                EnforceForeignKeysOf = new[] { table }
            };
            var copier = new SqliteToPostgresCopier(
                source, target);

            var result = await copier.CopyAsync(new[] { table });

            Assert.True(result.Committed);
            Assert.Equal(
                "z-parent",
                target.CommittedRows("Nodes")[0]
                    .Values["ParentCode"]);
            Assert.Equal(
                1, Assert.Single(result.Tables)
                    .DeferredForeignKeyUpdates);
        }

        [Fact]
        public async Task Copy_NotNullCycle_RefusedBeforeTransaction()
        {
            var tables = new[]
            {
                Departments(managerNullable: false),
                Employees(departmentNullable: false)
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                CycleSource(), target);

            var error = await Assert.ThrowsAsync<ArgumentException>(
                () => copier.CopyAsync(tables));

            Assert.Contains("دورة", error.Message);
            Assert.False(target.Begun);
        }

        [Fact]
        public async Task Copy_NotNullCycle_DeferredTargetCommits()
        {
            // هدف يؤجل فحص FK لنهاية المعاملة: قيم الدورة
            // NOT NULL تمر كما هي بلا تفريغ (Departments
            // صفر)، والفحص مسؤولية الهدف قبل التزامه. لكن
            // FK الذاتي القابل للإلغاء في Employees
            // ‏(ManagerId لصف 10 يشير لصف 11 الآتي بعده)
            // يبقى على مرحلتين: تحديث مؤجل واحد.
            var tables = new[]
            {
                Departments(managerNullable: false),
                Employees(departmentNullable: false)
            };
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                CycleSource(), target,
                new PgCopyOptions(
                    TargetDefersForeignKeyChecks: true));

            var result = await copier.CopyAsync(tables);

            Assert.True(result.Committed);
            Assert.Equal(
                10L,
                target.CommittedRows("Departments")[0]
                    .Values["ManagerId"]);
            Assert.Equal(
                0, result.Tables.Single(
                    t => t.Table == "Departments")
                    .DeferredForeignKeyUpdates);
            Assert.Equal(
                1, result.Tables.Single(
                    t => t.Table == "Employees")
                    .DeferredForeignKeyUpdates);
        }

        [Fact]
        public async Task Copy_CycleWithoutFkColumns_Refused()
        {
            var a = new PgTableDescriptor(
                "A",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true)
                },
                DependsOn: new[] { "B" });
            var b = new PgTableDescriptor(
                "B",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true)
                },
                DependsOn: new[] { "A" });
            var target = new FakeTarget();
            var copier = new SqliteToPostgresCopier(
                new FakeSource(), target);

            await Assert.ThrowsAsync<ArgumentException>(
                () => copier.CopyAsync(new[] { a, b }));

            Assert.False(target.Begun);
        }

        [Fact]
        public async Task Copy_SourceChangesBetweenPhases_RollsBack()
        {
            var tables = new[] { Departments(), Employees() };
            var reads = new Dictionary<string, int>();
            var inner = CycleSource();
            var source = new FakeSource
            {
                Handler = (table, afterKey, batchSize) =>
                {
                    reads.TryGetValue(table.Name, out var count);
                    reads[table.Name] = count + 1;
                    var rows = inner.Data[table.Name]
                        .Where(r => afterKey is null
                                    || r.Key > afterKey)
                        .Take(batchSize)
                        .ToList();
                    // إعادة قراءة Departments للمرحلة الثانية
                    // (بعد دفعة فارغة أولى) بقيمة مختلفة.
                    if (table.Name == "Departments" && count >= 2)
                    {
                        rows = rows.Select(r => new PgCopyRow(
                            r.Key,
                            new Dictionary<string, object?>(
                                r.Values)
                            {
                                ["ManagerId"] = 11L
                            })).ToList();
                    }
                    return rows;
                }
            };
            var target = new FakeTarget
            {
                EnforceForeignKeysOf = tables
            };
            var copier = new SqliteToPostgresCopier(
                source, target);

            var error = await Assert.ThrowsAsync<PgCopyException>(
                () => copier.CopyAsync(tables));

            Assert.Contains("بين مرحلتي", error.Message);
            Assert.True(target.RolledBack);
            Assert.Empty(target.CommittedRows("Departments"));
            Assert.Empty(target.CommittedRows("Employees"));
        }

        [Fact]
        public void OrderByDependencies_CycleDoesNotThrow()
        {
            var ordered = PostgresMigrationExecutor
                .OrderByDependencies(
                    new[] { Employees(), Departments() });

            Assert.Equal(2, ordered.Count);
        }

    }
}
