using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات حارس الرفع وقفل المزامنة — وُلدت من حادثة 2026-12-13:
    /// رُفعت نسخة كاملة إلى Drive ثم بعد 16 ثانية رُفعت فوقها نسخة محلية قديمة
    /// لأن قرار الرفع وثق بحالة sync-state بدل المحتوى الفعلي.
    /// </summary>
    public class SyncUploadGuardTests : IDisposable
    {
        private readonly string _testDir;

        public SyncUploadGuardTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "TripleA_GuardTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_testDir, recursive: true); }
            catch { /* ملفات مؤقتة؛ فشل التنظيف لا يُفشل اختبارًا */ }
        }

        private static SyncGuardInput Input(
            string? local = "LOCAL",
            string? remote = "REMOTE",
            string? ancestor = "ANCESTOR",
            string? lastSynced = null,
            long? localGen = null,
            long? remoteGen = null,
            long? ancestorGen = null,
            bool remoteKnown = true,
            bool missingRows = false) => new()
            {
                LocalHash = local,
                RemoteHash = remote,
                AncestorHash = ancestor,
                LastSyncedLocalHash = lastSynced,
                LocalGeneration = localGen,
                RemoteGeneration = remoteGen,
                AncestorGeneration = ancestorGen,
                RemoteKnown = remoteKnown,
                LocalMissingAncestorRows = missingRows,
            };

        private static void AssertDecision(SyncGuardDecision expected, SyncGuardInput input)
        {
            SyncGuardResult result = SyncUploadGuard.Evaluate(input);
            Assert.Equal(expected, result.Decision);
            Assert.False(string.IsNullOrWhiteSpace(result.Reason), "كل قرار يجب أن يحمل سببًا عربيًا.");
            Assert.Equal(expected == SyncGuardDecision.AllowUpload, result.IsUploadAllowed);
        }

        // ===== قواعد أساسية =====

        [Fact]
        public void NoRemote_AllowsUpload()
        {
            AssertDecision(SyncGuardDecision.AllowUpload, Input(remote: null));
            AssertDecision(SyncGuardDecision.AllowUpload, Input(remote: ""));
            // حتى لو بدا المحلي ناقصًا: لا شيء على السحابة يُمحى.
            AssertDecision(SyncGuardDecision.AllowUpload, Input(remote: null, missingRows: true));
        }

        [Fact]
        public void NoLocalNoRemote_UpToDate_AndNoLocalWithRemote_Downloads()
        {
            AssertDecision(SyncGuardDecision.UpToDate, Input(local: null, remote: null));
            AssertDecision(SyncGuardDecision.DownloadRemote, Input(local: null, remote: "REMOTE"));
        }

        [Fact]
        public void IdenticalHashes_UpToDate_RegardlessOfStateAndGenerations()
        {
            AssertDecision(SyncGuardDecision.UpToDate,
                Input(local: "SAME", remote: "SAME", ancestor: "OTHER", missingRows: true));
            // البصمات لا حساسية فيها لحالة الأحرف.
            AssertDecision(SyncGuardDecision.UpToDate, Input(local: "abc123", remote: "ABC123"));
            AssertDecision(SyncGuardDecision.UpToDate,
                Input(local: "SAME", remote: "SAME", localGen: 1, remoteGen: 99));
        }

        // ===== أجيال معروفة =====

        [Fact]
        public void Generations_LocalOlderThanRemote_AlwaysBlocked()
        {
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(localGen: 5, remoteGen: 6, ancestorGen: 5));
            // حتى لو طابقت السحابة الأصل ظاهريًا أو بدا المحلي كامل الصفوف.
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(remote: "ANCESTOR", localGen: 5, remoteGen: 6, missingRows: false));
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(localGen: 5, remoteGen: 6, remoteKnown: false));
        }

        [Fact]
        public void Generations_LocalNewerThanRemote_RemoteEqualsAncestor_AllowsUploadAsDescendant()
        {
            // الإثبات ليس الجيل الأكبر وحده بل بصمة السحابة المطابقة للأصل:
            // السحابة لم تتغير منذ الاتفاق والمحلي تعديل لاحق لها.
            AssertDecision(SyncGuardDecision.AllowUpload,
                Input(remote: "ANCESTOR", localGen: 7, remoteGen: 6, ancestorGen: 6));
            // حذف صفوف في سليل مؤكد حذف مشروع، لا يمنعه فحص الاحتواء.
            AssertDecision(SyncGuardDecision.AllowUpload,
                Input(remote: "ANCESTOR", localGen: 7, remoteGen: 6, ancestorGen: 6, missingRows: true));
        }

        [Fact]
        public void Generations_LocalNewerThanRemote_AloneNeverAllowsUpload()
        {
            // جيل محلي أكبر والسحابة مختلفة عن الأصل: قد يكون المحلي فرعًا
            // متباعدًا أو نسخة مستعادة بأجيال محجوزة، ورفعه يمحو درايف الحالية.
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(localGen: 7, remoteGen: 6, ancestorGen: 6));
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(localGen: 99, remoteGen: 6, ancestorGen: 6, missingRows: false));
            // بلا أصل معروف لا إثبات أصلًا مهما كبر الجيل.
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(ancestor: null, localGen: 99, remoteGen: 6));
            // المحلي هو الأصل نفسه والسحابة تحركت: تنزيل، لا رفع بالجيل المحجوز.
            AssertDecision(SyncGuardDecision.DownloadRemote,
                Input(local: "ANCESTOR", localGen: 7, remoteGen: 6, ancestorGen: 6));
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(local: "ANCESTOR", localGen: 7, remoteGen: 6, ancestorGen: 6, remoteKnown: false));
        }

        [Fact]
        public void Generations_LocalOlderThanAncestor_Blocked()
        {
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(localGen: 3, remoteGen: 3, ancestorGen: 5));
        }

        [Fact]
        public void Generations_Equal_RemoteEqualsAncestor_LocalChanged_Allows()
        {
            AssertDecision(SyncGuardDecision.AllowUpload,
                Input(remote: "ANCESTOR", localGen: 6, remoteGen: 6, ancestorGen: 6));
        }

        [Fact]
        public void Generations_Equal_RemoteEqualsAncestor_LocalMissingRows_Blocked()
        {
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(remote: "ANCESTOR", localGen: 6, remoteGen: 6, ancestorGen: 6, missingRows: true));
        }

        [Fact]
        public void Generations_Equal_LocalEqualsAncestor_RemoteChanged_Downloads()
        {
            AssertDecision(SyncGuardDecision.DownloadRemote,
                Input(local: "ANCESTOR", localGen: 6, remoteGen: 6, ancestorGen: 6));
        }

        [Fact]
        public void Generations_Equal_LocalEqualsAncestor_RemoteUnknown_ConflictNotBlindDownload()
        {
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(local: "ANCESTOR", localGen: 6, remoteGen: 6, ancestorGen: 6, remoteKnown: false));
        }

        [Fact]
        public void Generations_Equal_BothDifferFromAncestor_Conflict()
        {
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(localGen: 6, remoteGen: 6, ancestorGen: 5));
        }

        [Fact]
        public void Generations_Equal_NoAncestor_Conflict()
        {
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(ancestor: null, localGen: 6, remoteGen: 6));
        }

        // ===== مسار legacy: أجيال غير معروفة =====

        [Fact]
        public void Legacy_RemoteUnknown_DiffersFromAncestorAndLocal_NeverAllows()
        {
            // تباعد ظاهري مع محتوى سحابة غير متحقق منه.
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(remoteKnown: false));
            // حتى لو كان المحلي مطابقًا للأصل: لا تنزيل أعمى لمحتوى مجهول ولا رفع فوقه.
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(local: "ANCESTOR", remoteKnown: false));
        }

        [Fact]
        public void Legacy_RemoteEqualsAncestor_LocalChangedComplete_Allows()
        {
            AssertDecision(SyncGuardDecision.AllowUpload,
                Input(remote: "ANCESTOR", missingRows: false));
            // بصمة السحابة المطابقة للأصل تثبت محتواها يقينًا ولو قال العلم غير ذلك.
            AssertDecision(SyncGuardDecision.AllowUpload,
                Input(remote: "ANCESTOR", remoteKnown: false, missingRows: false));
        }

        [Fact]
        public void Legacy_RemoteEqualsAncestor_LocalMissingAncestorRows_Blocked()
        {
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(remote: "ANCESTOR", missingRows: true));
        }

        [Fact]
        public void Legacy_LocalEqualsAncestor_RemoteChangedKnown_Downloads()
        {
            AssertDecision(SyncGuardDecision.DownloadRemote, Input(local: "ANCESTOR"));
        }

        [Fact]
        public void Legacy_BothDifferFromAncestor_Conflict()
        {
            AssertDecision(SyncGuardDecision.MergeOrConflict, Input());
        }

        [Fact]
        public void Legacy_NoAncestor_RemoteDiffersFromLocal_Conflict()
        {
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(ancestor: null, remoteKnown: true));
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(ancestor: null, remoteKnown: false));
        }

        [Fact]
        public void Legacy_NoAncestor_StaleSyncStateClaimingRemoteUnchanged_StillNeverAllows()
        {
            // قلب الحادثة: sync-state تقول إن آخر بصمة مزامنة هي بصمة السحابة الحالية
            // وإن المحلي تغيّر، فيبدو الرفع «طبيعيًا» — لكن بلا أصل وفحص صفوف لا رفع.
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(ancestor: null, local: "OLD_LOCAL", remote: "FULL_REMOTE",
                      lastSynced: "FULL_REMOTE"));
        }

        [Fact]
        public void Legacy_NoAncestor_LocalUnchangedSinceLastSync_DownloadsSafely()
        {
            AssertDecision(SyncGuardDecision.DownloadRemote,
                Input(ancestor: null, local: "LAST_SYNCED", remote: "NEWER_REMOTE",
                      lastSynced: "LAST_SYNCED"));
        }

        [Fact]
        public void PartialGenerations_FallBackToLegacyRules()
        {
            // جيل واحد معروف فقط لا يكفي للحسم بالأجيال.
            AssertDecision(SyncGuardDecision.BlockRemoteNewer,
                Input(remote: "ANCESTOR", localGen: 99, remoteGen: null, missingRows: true));
            AssertDecision(SyncGuardDecision.MergeOrConflict,
                Input(ancestor: null, localGen: null, remoteGen: 99));
        }

        // ===== الحادثة حرفيًا =====

        [Fact]
        public void Incident20261213_FullRemote_OldIncompleteLocal_ApparentlyKnown_Blocked()
        {
            // أصل/سحابة كاملة، محلي قديم ناقص صفوف، وRemoteKnown=true ظاهريًا
            // كما بدا للحارس القديم المعتمد على sync-state.
            var input = Input(
                local: "OLD_INCOMPLETE_LOCAL",
                remote: "FULL_COMPLETE",
                ancestor: "FULL_COMPLETE",
                lastSynced: "FULL_COMPLETE",
                remoteKnown: true,
                missingRows: true);

            SyncGuardResult result = SyncUploadGuard.Evaluate(input);
            Assert.Equal(SyncGuardDecision.BlockRemoteNewer, result.Decision);
            Assert.False(result.IsUploadAllowed);
        }

        [Fact]
        public void Incident20261213_EndToEnd_WithRealSqliteContainmentCheck_Blocked()
        {
            string ancestorPath = CreateDb("ancestor.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'عميل أ'), (2, 'عميل ب'), (3, 'عميل ج');
                CREATE TABLE Transactions (Id INTEGER PRIMARY KEY, Amount REAL);
                INSERT INTO Transactions VALUES (10, 100), (11, 200);");
            // النسخة المحلية القديمة: ينقصها العميل 3 والمعاملة 11 (عمل آخر 16 ثانية وأكثر).
            string localPath = CreateDb("local.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'عميل أ'), (2, 'عميل ب');
                CREATE TABLE Transactions (Id INTEGER PRIMARY KEY, Amount REAL);
                INSERT INTO Transactions VALUES (10, 100);");

            bool missing = SyncUploadGuard.HasMissingAncestorRows(ancestorPath, localPath);
            Assert.True(missing);

            var result = SyncUploadGuard.Evaluate(Input(
                local: "OLD_INCOMPLETE_LOCAL", remote: "FULL_COMPLETE",
                ancestor: "FULL_COMPLETE", remoteKnown: true, missingRows: missing));
            Assert.Equal(SyncGuardDecision.BlockRemoteNewer, result.Decision);
        }

        // ===== فحص احتواء الصفوف =====

        private string CreateDb(string fileName, string script)
        {
            string path = Path.Combine(_testDir, fileName);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = script;
            cmd.ExecuteNonQuery();
            return path;
        }

        [Fact]
        public void Containment_IdenticalOrSupersetLocal_NoMissing()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ'), (2, 'ب');");
            string identical = CreateDb("identical.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ'), (2, 'ب');");
            string superset = CreateDb("superset.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ'), (2, 'ب'), (3, 'ج جديد');");

            Assert.False(SyncUploadGuard.HasMissingAncestorRows(ancestor, identical));
            Assert.False(SyncUploadGuard.HasMissingAncestorRows(ancestor, superset));
            Assert.Empty(SyncUploadGuard.FindMissingAncestorRows(ancestor, superset));
        }

        [Fact]
        public void Containment_MissingRow_DetectedWithDetail()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ'), (2, 'ب'), (3, 'ج');");
            string local = CreateDb("l.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ'), (3, 'ج');");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));
            var detail = SyncUploadGuard.FindMissingAncestorRows(ancestor, local);
            var entry = Assert.Single(detail);
            Assert.Equal("Clients", entry.TableName);
            Assert.Equal(1, entry.MissingRowCount);
        }

        [Fact]
        public void Containment_InternalTablesExcluded()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT);
                INSERT INTO Clients (Name) VALUES ('أ'), ('ب');
                CREATE TABLE _SyncMeta (Key TEXT PRIMARY KEY, Value TEXT);
                INSERT INTO _SyncMeta VALUES ('generation', '10'), ('lineage', 'guid-1');
                CREATE TABLE _MergeConflicts (Id INTEGER PRIMARY KEY, Detail TEXT);
                INSERT INTO _MergeConflicts VALUES (1, 'تعارض');");
            string local = CreateDb("l.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT);
                INSERT INTO Clients (Name) VALUES ('أ'), ('ب');
                CREATE TABLE _SyncMeta (Key TEXT PRIMARY KEY, Value TEXT);
                INSERT INTO _SyncMeta VALUES ('generation', '3');
                CREATE TABLE _MergeConflicts (Id INTEGER PRIMARY KEY, Detail TEXT);");

            // اختلاف _SyncMeta/_MergeConflicts/sqlite_sequence لا يُعد صفوفًا مفقودة.
            Assert.False(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));
        }

        [Fact]
        public void Containment_TableMissingLocally_WithRows_Detected_EmptyTableIgnored()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY);
                INSERT INTO Clients VALUES (1);
                CREATE TABLE EmptyTable (Id INTEGER PRIMARY KEY);");
            string local = CreateDb("l.db", @"
                CREATE TABLE SomethingElse (Id INTEGER PRIMARY KEY);");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));
            var detail = SyncUploadGuard.FindMissingAncestorRows(ancestor, local);
            Assert.Single(detail);
            Assert.Equal("Clients", detail[0].TableName);
        }

        [Fact]
        public void Containment_TableWithoutPk_ComparedByCountOnly()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Notes (Body TEXT);
                INSERT INTO Notes VALUES ('أ'), ('ب'), ('ج');");
            string fewer = CreateDb("fewer.db", @"
                CREATE TABLE Notes (Body TEXT);
                INSERT INTO Notes VALUES ('أ'), ('ب');");
            string sameCountDifferentContent = CreateDb("same.db", @"
                CREATE TABLE Notes (Body TEXT);
                INSERT INTO Notes VALUES ('أ'), ('ب'), ('مختلف');");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, fewer));
            // قيد موثق: بلا PK المقارنة بالعدد فقط.
            Assert.False(SyncUploadGuard.HasMissingAncestorRows(ancestor, sameCountDifferentContent));
        }

        [Fact]
        public void Containment_CompositeAndTextPrimaryKeys()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Items (InvoiceId INTEGER, LineNo INTEGER, Code TEXT,
                                    PRIMARY KEY (InvoiceId, LineNo));
                INSERT INTO Items VALUES (1, 1, 'x'), (1, 2, 'y'), (2, 1, 'z');
                CREATE TABLE Tags (Code TEXT PRIMARY KEY);
                INSERT INTO Tags VALUES ('T1:a;'), ('a');");
            string local = CreateDb("l.db", @"
                CREATE TABLE Items (InvoiceId INTEGER, LineNo INTEGER, Code TEXT,
                                    PRIMARY KEY (InvoiceId, LineNo));
                INSERT INTO Items VALUES (1, 1, 'x'), (2, 1, 'z');
                CREATE TABLE Tags (Code TEXT PRIMARY KEY);
                INSERT INTO Tags VALUES ('T1:a;'), ('a');");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));
            var detail = SyncUploadGuard.FindMissingAncestorRows(ancestor, local);
            Assert.Single(detail);
            Assert.Equal("Items", detail[0].TableName);
            Assert.Equal(1, detail[0].MissingRowCount);
        }

        [Fact]
        public void Containment_NullPrimaryKeyComponents_ComparedByCount()
        {
            // SQLite يسمح بـ NULL في مكوّن PK مركب؛ المطابقة بالمفتاح مستحيلة فتُقارن بالعدد.
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Links (A INTEGER, B INTEGER, PRIMARY KEY (A, B));
                INSERT INTO Links VALUES (1, NULL), (2, NULL), (3, 3);");
            string local = CreateDb("l.db", @"
                CREATE TABLE Links (A INTEGER, B INTEGER, PRIMARY KEY (A, B));
                INSERT INTO Links VALUES (1, NULL), (3, 3);");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));
        }

        [Fact]
        public void Containment_SchemaDrift_PkColumnMissingLocally_FailsSafe()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ');");
            string local = CreateDb("l.db", @"
                CREATE TABLE Clients (ClientId INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ');");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));
        }

        [Fact]
        public void Containment_MissingFiles_FailSafeTrue_AndEmptyPathsThrow()
        {
            string existing = CreateDb("exists.db", "CREATE TABLE T (Id INTEGER PRIMARY KEY);");
            string absent = Path.Combine(_testDir, "absent.db");

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(absent, existing));
            Assert.True(SyncUploadGuard.HasMissingAncestorRows(existing, absent));
            Assert.Throws<ArgumentException>(() => SyncUploadGuard.HasMissingAncestorRows("", existing));
            Assert.Throws<ArgumentException>(() => SyncUploadGuard.HasMissingAncestorRows(existing, " "));
        }

        [Fact]
        public void Containment_IsReadOnly_FilesUnchanged()
        {
            string ancestor = CreateDb("a.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ'), (2, 'ب');");
            string local = CreateDb("l.db", @"
                CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES (1, 'أ');");

            byte[] ancestorBefore = File.ReadAllBytes(ancestor);
            byte[] localBefore = File.ReadAllBytes(local);

            Assert.True(SyncUploadGuard.HasMissingAncestorRows(ancestor, local));

            Assert.Equal(ancestorBefore, File.ReadAllBytes(ancestor));
            Assert.Equal(localBefore, File.ReadAllBytes(local));
            Assert.False(File.Exists(ancestor + "-wal"));
            Assert.False(File.Exists(local + "-journal"));
        }

        // ===== قفل العمليات =====

        private string LockPath(string name = "sync.lock") => Path.Combine(_testDir, name);

        [Fact]
        public void Lock_SecondAcquireFailsWhileHeld_ThenSucceedsAfterRelease()
        {
            string path = LockPath();
            using SyncProcessLockHandle? first = SyncProcessLock.TryAcquire(path);
            Assert.NotNull(first);

            // محاولة فورية ثانية أثناء الاحتجاز: فشل نظيف بـ null لا استثناء.
            Assert.Null(SyncProcessLock.TryAcquire(path));
            Assert.Null(SyncProcessLock.TryAcquire(path, TimeSpan.FromMilliseconds(150)));

            first!.Dispose();

            using SyncProcessLockHandle? second = SyncProcessLock.TryAcquire(path);
            Assert.NotNull(second);
        }

        [Fact]
        public async Task Lock_WaitingAcquire_SucceedsAfterHolderReleases()
        {
            string path = LockPath();
            SyncProcessLockHandle? first = SyncProcessLock.TryAcquire(path);
            Assert.NotNull(first);

            var releaser = Task.Run(() =>
            {
                Thread.Sleep(300);
                first!.Dispose();
            });

            var stopwatch = Stopwatch.StartNew();
            using SyncProcessLockHandle? second =
                SyncProcessLock.TryAcquire(path, TimeSpan.FromSeconds(10));
            stopwatch.Stop();

            Assert.NotNull(second);
            Assert.True(stopwatch.ElapsedMilliseconds >= 250,
                $"كان يجب أن ينتظر تحرير القفل، لكنه عاد بعد {stopwatch.ElapsedMilliseconds}ms.");
            await releaser;
        }

        [Fact]
        public void Lock_TimeoutReturnsNullAfterWaiting()
        {
            string path = LockPath();
            using SyncProcessLockHandle? first = SyncProcessLock.TryAcquire(path);
            Assert.NotNull(first);

            var stopwatch = Stopwatch.StartNew();
            SyncProcessLockHandle? second =
                SyncProcessLock.TryAcquire(path, TimeSpan.FromMilliseconds(300));
            stopwatch.Stop();

            Assert.Null(second);
            Assert.True(stopwatch.ElapsedMilliseconds >= 280,
                $"عاد قبل انقضاء المهلة: {stopwatch.ElapsedMilliseconds}ms.");
            Assert.True(stopwatch.ElapsedMilliseconds < 5000,
                $"تجاوز المهلة بكثير: {stopwatch.ElapsedMilliseconds}ms.");
        }

        [Fact]
        public void Lock_DisposeIsIdempotent_AndLockFileIsNotDeleted()
        {
            string path = LockPath();
            SyncProcessLockHandle? handle = SyncProcessLock.TryAcquire(path);
            Assert.NotNull(handle);
            Assert.True(File.Exists(path));

            handle!.Dispose();
            handle.Dispose(); // لا استثناء عند التكرار

            // الملف يبقى (حذفه يفتح سباق قفلين متوازيين) والقفل نفسه محرَّر.
            Assert.True(File.Exists(path));
            using SyncProcessLockHandle? again = SyncProcessLock.TryAcquire(path);
            Assert.NotNull(again);
            Assert.Equal(Path.GetFullPath(path), again!.LockFilePath);
        }

        [Fact]
        public void Lock_CreatesParentDirectory_AndValidatesArguments()
        {
            string nested = Path.Combine(_testDir, "deep", "deeper", "sync.lock");
            using (SyncProcessLockHandle? handle = SyncProcessLock.TryAcquire(nested))
            {
                Assert.NotNull(handle);
                Assert.True(File.Exists(nested));
            }

            Assert.Throws<ArgumentException>(() => SyncProcessLock.TryAcquire(""));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => SyncProcessLock.TryAcquire(LockPath(), TimeSpan.FromMilliseconds(-5)));
        }

        [Fact]
        public void Lock_DifferentPathsDoNotBlockEachOther()
        {
            using SyncProcessLockHandle? a = SyncProcessLock.TryAcquire(LockPath("a.lock"));
            using SyncProcessLockHandle? b = SyncProcessLock.TryAcquire(LockPath("b.lock"));
            Assert.NotNull(a);
            Assert.NotNull(b);
        }
    }
}
