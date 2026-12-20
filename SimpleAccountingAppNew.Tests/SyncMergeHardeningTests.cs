using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تصليب مجموعة المزامنة/الدمج: مخطط موحّد بالاسم من النسخ الثلاث (جداول
    /// وأعمدة جديدة لا تضيع)، إصلاح الروابط بلا مفتاح أجنبي بعد إعادة الترقيم
    /// أو رفض الدمج بتحذير عربي صريح، وجيل محلي أكبر وحده لا يبرّر الرفع،
    /// وتنزيل مرحّل يتحقق سلالة وبصمة قبل التطبيق وإلا حُجر مع نسخة أمان.
    /// كلها قواعد اصطناعية مؤقتة — لا قاعدة حقيقية ولا Drive حقيقي.
    /// </summary>
    public class SyncMergeHardeningTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-sync-hardening-" + Guid.NewGuid().ToString("N"));

        public SyncMergeHardeningTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        private static void Sql(string path, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static List<string> Query(string path, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<string>();
            while (reader.Read())
            {
                var parts = new List<string>();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    parts.Add(reader.IsDBNull(i)
                        ? "NULL"
                        : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!);
                }
                rows.Add(string.Join("|", parts));
            }
            return rows;
        }

        private static void Copy(string from, string to)
        {
            SqliteConnection.ClearAllPools();
            File.Copy(from, to, true);
        }

        // ===== الدمج: مخطط موحّد وروابط بلا FK =====

        [Fact]
        public void Merge_UnionSchema_NewTableAndColumnSurvive_SoftLinksRemapped()
        {
            string baseDb = P("base.db"), localDb = P("local.db"),
                   cloudDb = P("cloud.db"), outDb = P("out.db");
            Sql(baseDb, @"
                CREATE TABLE Clients(ID INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES(1,'أصل');
                CREATE TABLE SiteProjects(Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO SiteProjects VALUES(1,'مشروع أصل');
                CREATE TABLE TodoItems(Id INTEGER PRIMARY KEY, Title TEXT, ClientId INTEGER,
                    SiteProjectId INTEGER, RecurrenceSourceId INTEGER);
                CREATE TABLE ProfessionalLicenseContracts(ID INTEGER PRIMARY KEY, DownPaymentTransactionId INTEGER);
                CREATE TABLE Transactions(ID INTEGER PRIMARY KEY,
                    ClientId INTEGER REFERENCES Clients(ID), ProfessionalLicenseContractId INTEGER);
                CREATE TABLE TreasuryTransactions(Id INTEGER PRIMARY KEY, Type INTEGER, RelatedAccountId INTEGER);
                CREATE TABLE Notifications(Id INTEGER PRIMARY KEY, Title TEXT, RelatedEntityId INTEGER,
                    RelatedEntityType TEXT, ActionUrl TEXT);
                CREATE TABLE _SyncMeta(Key TEXT PRIMARY KEY, Value TEXT);
                INSERT INTO _SyncMeta VALUES('DatabaseId','lineage-1'),('SyncGeneration','5');
                CREATE TABLE __EFMigrationsHistory(MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL);
                INSERT INTO __EFMigrationsHistory VALUES('20260101_Base','9.0.8');");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);

            // محلي: عميل جديد (2)، مهمة مرتبطة به، عمود وجدول وترحيل جدد
            Sql(localDb, @"
                INSERT INTO Clients VALUES(2,'عميل محلي');
                INSERT INTO TodoItems VALUES(1,'مهمة محلية',2,1,NULL);
                ALTER TABLE Clients ADD COLUMN Notes TEXT DEFAULT 'بدون';
                UPDATE Clients SET Notes='ملحوظة محلية' WHERE ID=2;
                CREATE TABLE PartnerNotes(Id INTEGER PRIMARY KEY, Body TEXT);
                INSERT INTO PartnerNotes VALUES(1,'ملحوظة شريك');
                INSERT INTO __EFMigrationsHistory VALUES('20260201_Local','9.0.8');
                INSERT INTO Notifications VALUES(1,'إشعار محلي',2,'Client','ClientDetails?id=2');");

            // سحابي: عميل جديد بنفس المعرف (تصادم) وكل روابطه بلا FK ومعها
            Sql(cloudDb, @"
                INSERT INTO Clients VALUES(2,'عميل سحابي');
                INSERT INTO TodoItems VALUES(2,'مهمة سحابية',2,NULL,NULL);
                INSERT INTO ProfessionalLicenseContracts VALUES(1,1);
                INSERT INTO Transactions VALUES(1,2,1);
                INSERT INTO TreasuryTransactions VALUES(1,0,1);
                INSERT INTO Notifications VALUES(2,'إشعار سحابي',2,'Client','ClientDetails?id=2');
                INSERT INTO __EFMigrationsHistory VALUES('20260301_Cloud','9.0.8');");

            var result = new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            var clients = Query(outDb, "SELECT ID,Name,Notes FROM Clients ORDER BY ID");
            Assert.Equal(3, clients.Count);
            Assert.Contains(clients, c => c.Contains("ملحوظة محلية"));
            string cloudClientId = clients.Single(c => c.Contains("عميل سحابي")).Split('|')[0];
            Assert.NotEqual("2", cloudClientId);

            var todos = Query(outDb, "SELECT Title,ClientId FROM TodoItems ORDER BY Id");
            Assert.EndsWith("|" + cloudClientId, todos.Single(t => t.Contains("سحابية")));
            Assert.EndsWith("|2", todos.Single(t => t.Contains("محلية")));

            Assert.Equal(cloudClientId + "|1",
                Query(outDb, "SELECT ClientId,ProfessionalLicenseContractId FROM Transactions")[0]);
            Assert.Equal("ملحوظة شريك", Query(outDb, "SELECT Body FROM PartnerNotes")[0]);
            Assert.Equal("3", Query(outDb, "SELECT COUNT(*) FROM __EFMigrationsHistory")[0]);
            Assert.Equal("lineage-1",
                Query(outDb, "SELECT Value FROM _SyncMeta WHERE Key='DatabaseId'")[0]);

            var notifications = Query(outDb,
                "SELECT Title,RelatedEntityId,ActionUrl FROM Notifications ORDER BY Id");
            Assert.Equal(2, notifications.Count);
            Assert.Contains(
                "|" + cloudClientId + "|ClientDetails?id=" + cloudClientId,
                notifications.Single(n => n.Contains("سحابي")));
        }

        [Fact]
        public void Merge_CloudNewColumn_MergedByNameNotPosition()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, "CREATE TABLE T(Id INTEGER PRIMARY KEY, A TEXT, B TEXT); INSERT INTO T VALUES(1,'a1','b1');");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);
            Sql(localDb, "UPDATE T SET A='a-local' WHERE Id=1;");
            Sql(cloudDb, @"
                ALTER TABLE T ADD COLUMN C TEXT DEFAULT 'c-def';
                UPDATE T SET B='b-cloud', C='c-cloud' WHERE Id=1;
                INSERT INTO T VALUES(2,'a2','b2','c2');");

            new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);

            var rows = Query(outDb, "SELECT Id,A,B,C FROM T ORDER BY Id");
            Assert.Equal("1|a-local|b-cloud|c-cloud", rows[0]);
            Assert.Equal("2|a2|b2|c2", rows[1]);
        }

        [Fact]
        public void Merge_ColumnAbsentOnOlderSide_DoesNotWipeValues()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, @"
                CREATE TABLE T(Id INTEGER PRIMARY KEY, A TEXT, Secret TEXT);
                INSERT INTO T VALUES(1,'a1','s1');");
            Copy(baseDb, cloudDb);
            // نسخة محلية أقدم بلا عمود Secret، عدّلت A فقط
            Sql(localDb, "CREATE TABLE T(Id INTEGER PRIMARY KEY, A TEXT); INSERT INTO T VALUES(1,'a-local');");

            new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);

            Assert.Equal("1|a-local|s1", Query(outDb, "SELECT Id,A,Secret FROM T")[0]);
        }

        [Fact]
        public void Merge_UnknownSoftLinkRemapped_RefusesWithArabicWarning()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, @"
                CREATE TABLE Clients(ID INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES(1,'أصل');
                CREATE TABLE Workflows(Id INTEGER PRIMARY KEY, PropertyId INTEGER);");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);
            Sql(localDb, "INSERT INTO Clients VALUES(2,'محلي');");
            Sql(cloudDb, "INSERT INTO Clients VALUES(2,'سحابي'); INSERT INTO Workflows VALUES(1,2);");

            var refused = Assert.Throws<MergeRefusedException>(
                () => new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb));
            Assert.Contains("PropertyId", refused.Message);
            Assert.False(File.Exists(outDb), "لا ناتج نصف مدموج بعد الرفض");
        }

        [Fact]
        public void Merge_ConditionalLinkKnownTypeRemaps_UnknownTypeRefuses()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, @"
                CREATE TABLE PurchaseInvoices(ID INTEGER PRIMARY KEY, Number TEXT);
                INSERT INTO PurchaseInvoices VALUES(1,'أصل');
                CREATE TABLE SupervisionFeeAccruals(Id INTEGER PRIMARY KEY, SourceType INTEGER, SourceId INTEGER);");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);
            Sql(localDb, "INSERT INTO PurchaseInvoices VALUES(2,'محلية');");
            // نوع مصدر معروف (5 = فاتورة شراء): يُصلح الرابط بعد إعادة الترقيم
            Sql(cloudDb, @"
                INSERT INTO PurchaseInvoices VALUES(2,'سحابية');
                INSERT INTO SupervisionFeeAccruals VALUES(1,5,2);");

            new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);
            string cloudInvoiceId = Query(outDb,
                "SELECT ID FROM PurchaseInvoices WHERE Number='سحابية'")[0];
            Assert.Equal(cloudInvoiceId,
                Query(outDb, "SELECT SourceId FROM SupervisionFeeAccruals")[0]);

            // نوع مصدر بلا هدف مؤكد (3 = تسوية يدوية) وقيمة أُعيد ترقيمها: رفض صريح
            Sql(cloudDb, "UPDATE SupervisionFeeAccruals SET SourceType=3;");
            var refused = Assert.Throws<MergeRefusedException>(
                () => new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, P("o2.db")));
            Assert.Contains("SourceId", refused.Message);
        }

        [Fact]
        public void Merge_TableAbsentOnOneSide_IsNotDropped()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, @"
                CREATE TABLE Keep(Id INTEGER PRIMARY KEY, V TEXT);
                INSERT INTO Keep VALUES(1,'بيانات');
                CREATE TABLE Other(Id INTEGER PRIMARY KEY, V TEXT);
                INSERT INTO Other VALUES(1,'أصل');");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);
            Sql(localDb, "DROP TABLE Keep; UPDATE Other SET V='محلي' WHERE Id=1;");
            Sql(cloudDb, "INSERT INTO Keep VALUES(2,'سحابي');");

            var result = new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);

            Assert.Equal("2", Query(outDb, "SELECT COUNT(*) FROM Keep")[0]);
            Assert.Contains(result.Warnings, w => w.Contains("Keep"));
        }

        [Fact]
        public void Merge_TextPkAddAddConflict_NoPkMultiset()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, @"
                CREATE TABLE Settings(Key TEXT PRIMARY KEY, Value TEXT);
                INSERT INTO Settings VALUES('a','1');
                CREATE TABLE Log(V TEXT);
                INSERT INTO Log VALUES('x'),('x');");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);
            Sql(localDb, "INSERT INTO Settings VALUES('b','local'); INSERT INTO Log VALUES('y');");
            Sql(cloudDb, "INSERT INTO Settings VALUES('b','cloud'); INSERT INTO Log VALUES('z');");

            var result = new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);

            Assert.Equal("local", Query(outDb, "SELECT Value FROM Settings WHERE Key='b'")[0]);
            Assert.Contains(result.Conflicts, c => c.TableName == "Settings");
            Assert.Equal("4", Query(outDb, "SELECT COUNT(*) FROM Log")[0]);
        }

        [Fact]
        public void Merge_BothChangedLinkToSameRemappedId_BecomesConflict()
        {
            string baseDb = P("b.db"), localDb = P("l.db"), cloudDb = P("c.db"), outDb = P("o.db");
            Sql(baseDb, @"
                CREATE TABLE Clients(ID INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES(1,'أصل');
                CREATE TABLE Transactions(ID INTEGER PRIMARY KEY,
                    ClientId INTEGER REFERENCES Clients(ID));
                INSERT INTO Transactions VALUES(1,1);");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);
            // الجانبان أضافا عميلاً برقم 2 وربطا المعاملة به: الرقم نفسه يعني عميلين
            Sql(localDb, "INSERT INTO Clients VALUES(2,'محلي'); UPDATE Transactions SET ClientId=2;");
            Sql(cloudDb, "INSERT INTO Clients VALUES(2,'سحابي'); UPDATE Transactions SET ClientId=2;");

            var result = new ThreeWayMergeService().Merge(baseDb, localDb, cloudDb, outDb);

            Assert.Equal("1", Query(outDb, "SELECT ClientId FROM Transactions")[0]);
            Assert.Contains(result.Conflicts,
                c => c.TableName == "Transactions" && c.FieldName == "ClientId");
            Assert.Equal("3", Query(outDb, "SELECT COUNT(*) FROM Clients")[0]);
        }

        // ===== التنزيل المرحّل: سلالة وبصمة قبل التطبيق =====

        private void MakeDb(string path, string marker, string? databaseId, long? generation)
        {
            Sql(path,
                "CREATE TABLE T(Id INTEGER PRIMARY KEY, V TEXT);" +
                $"INSERT INTO T VALUES(1,'{marker}');" +
                "CREATE TABLE _SyncMeta(Key TEXT PRIMARY KEY, Value TEXT);");
            if (databaseId != null)
            {
                Sql(path, $"INSERT INTO _SyncMeta VALUES('DatabaseId','{databaseId}');");
            }
            if (generation != null)
            {
                Sql(path, $"INSERT INTO _SyncMeta VALUES('SyncGeneration','{generation.Value}');");
            }
        }

        private CloudSyncState StagedState(string livePath, string stagedPath, string lineage)
        {
            return new CloudSyncState
            {
                DatabaseId = lineage,
                LastSyncedLocalHash = GoogleDriveSyncService.ComputeContentFingerprint(livePath),
                LastSyncedRemoteMd5 = "remotemd5",
                PendingDownload = new PendingDownloadInfo
                {
                    RemoteFileId = "file-1",
                    RemoteMd5 = "remotemd5",
                    StagedFileHash = GoogleDriveSyncService.ComputeSha256(stagedPath),
                    DatabaseId = lineage,
                    ContentFingerprint = GoogleDriveSyncService.ComputeContentFingerprint(stagedPath),
                    StagedUtc = DateTime.UtcNow
                }
            };
        }

        private GoogleDriveSyncService.PendingApplyResult Apply(
            string stagedPath, string livePath, CloudSyncState state) =>
            GoogleDriveSyncService.ApplyPendingDownloadCore(
                stagedPath, livePath, P("ancestor.db"), P("backup"), P("quarantine"),
                state, encryptBackup: false);

        [Fact]
        public void Pending_ValidLineageAndFingerprint_Applies()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "agreed", "lineage-1", generation: 5);
            MakeDb(staged, "newer", "lineage-1", generation: 6);
            var state = StagedState(live, staged, "lineage-1");

            var result = Apply(staged, live, state);

            Assert.True(result.Applied, result.Warning);
            Assert.Equal("newer", Query(live, "SELECT V FROM T")[0]);
            Assert.Null(state.PendingDownload);
            Assert.True(File.Exists(P("ancestor.db")), "الأصل تقدّم للمطبق");
            Assert.Equal("7", Query(live,
                "SELECT Value FROM _SyncMeta WHERE Key='SyncGeneration'")[0]);
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath));
        }

        [Fact]
        public void Pending_TamperedAfterStaging_QuarantinedWithSafetyBackup()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "agreed", "lineage-1", generation: 5);
            MakeDb(staged, "newer", "lineage-1", generation: 6);
            var state = StagedState(live, staged, "lineage-1");
            Sql(staged, "UPDATE T SET V='tampered' WHERE Id=1;");

            var result = Apply(staged, live, state);

            Assert.False(result.Applied);
            Assert.Equal("agreed", Query(live, "SELECT V FROM T")[0]);
            Assert.NotNull(result.QuarantinePath);
            Assert.True(File.Exists(result.QuarantinePath));
            Assert.False(File.Exists(staged));
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath));
            Assert.Contains("حُفظ الملف المرحّل محجوراً", state.LastWarningMessage);
            Assert.Null(state.PendingDownload);
        }

        [Fact]
        public void Pending_ForeignLineage_Quarantined()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "agreed", "lineage-1", generation: 5);
            MakeDb(staged, "foreign", "lineage-foreign", generation: 6);
            var state = StagedState(live, staged, "lineage-1");

            var result = Apply(staged, live, state);

            Assert.False(result.Applied);
            Assert.Equal("agreed", Query(live, "SELECT V FROM T")[0]);
            Assert.True(File.Exists(result.QuarantinePath));
            Assert.Contains("سلالة", state.LastWarningMessage);
        }

        [Fact]
        public void Pending_OrphanWithoutRecord_QuarantinedNotApplied()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "agreed", "lineage-1", generation: 5);
            MakeDb(staged, "orphan", "lineage-1", generation: 6);
            var state = new CloudSyncState { DatabaseId = "lineage-1" };

            var result = Apply(staged, live, state);

            Assert.False(result.Applied);
            Assert.Equal("agreed", Query(live, "SELECT V FROM T")[0]);
            Assert.True(File.Exists(result.QuarantinePath));
            Assert.NotNull(state.LastWarningMessage);
        }

        [Fact]
        public void Pending_LegacyRecordWithoutFingerprint_Quarantined()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "agreed", "lineage-1", generation: 5);
            MakeDb(staged, "newer", "lineage-1", generation: 6);
            var state = new CloudSyncState
            {
                DatabaseId = "lineage-1",
                LastSyncedLocalHash = GoogleDriveSyncService.ComputeContentFingerprint(live),
                PendingDownload = new PendingDownloadInfo
                {
                    RemoteFileId = "file-1",
                    RemoteMd5 = "remotemd5",
                    StagedUtc = DateTime.UtcNow
                }
            };

            var result = Apply(staged, live, state);

            Assert.False(result.Applied);
            Assert.Equal("agreed", Query(live, "SELECT V FROM T")[0]);
            Assert.True(File.Exists(result.QuarantinePath));
            Assert.Contains("بصمة", state.LastWarningMessage);
        }

        [Fact]
        public void Pending_LiveChangedSinceSync_QuarantinedAndRemoteReevaluated()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "agreed", "lineage-1", generation: 5);
            MakeDb(staged, "newer", "lineage-1", generation: 6);
            var state = StagedState(live, staged, "lineage-1");
            Sql(live, "UPDATE T SET V='session-work' WHERE Id=1;");

            var result = Apply(staged, live, state);

            Assert.False(result.Applied);
            Assert.Equal("session-work", Query(live, "SELECT V FROM T")[0]);
            Assert.True(File.Exists(result.QuarantinePath));
            Assert.Null(state.LastSyncedRemoteMd5);
        }
        [Fact]
        public void Pending_MergedFromDivergedLocal_AppliesWhenLiveUnchangedSinceStaging()
        {
            // حادثة صور 278: محلي متباعد عن آخر اتفاق (جيل 64) دُمج مع
            // سحابة أحدث ورُحّل الناتج، فحجره حارس التطبيق لمقارنته
            // بآخر اتفاق لا بلقطة بناء الدمج، وبقي المحلي قديمًا.
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "local-diverged", "lineage-1", generation: 64);
            MakeDb(staged, "merged", "lineage-1", generation: 68);
            var state = StagedState(live, staged, "lineage-1");
            state.LastSyncedLocalHash = "ancestor-agreed-hash";
            state.PendingDownload!.ExpectedLiveFingerprint =
                GoogleDriveSyncService.ComputeContentFingerprint(live);

            var result = Apply(staged, live, state);

            Assert.True(result.Applied, result.Warning);
            Assert.Equal("merged", Query(live, "SELECT V FROM T")[0]);
        }

        [Fact]
        public void Pending_MergedButLiveChangedAfterStaging_Quarantined()
        {
            string live = P("live.db"), staged = P("pending.db");
            MakeDb(live, "local-diverged", "lineage-1", generation: 64);
            MakeDb(staged, "merged", "lineage-1", generation: 68);
            var state = StagedState(live, staged, "lineage-1");
            state.LastSyncedLocalHash = "ancestor-agreed-hash";
            state.PendingDownload!.ExpectedLiveFingerprint =
                GoogleDriveSyncService.ComputeContentFingerprint(live);
            Sql(live, "UPDATE T SET V='work-after-staging' WHERE Id=1;");

            var result = Apply(staged, live, state);

            Assert.False(result.Applied);
            Assert.Equal("work-after-staging", Query(live, "SELECT V FROM T")[0]);
            Assert.True(File.Exists(result.QuarantinePath));
            Assert.Null(state.LastSyncedRemoteMd5);
        }
    }
}
