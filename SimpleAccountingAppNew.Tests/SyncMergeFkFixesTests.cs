using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات دمج المزامنة: فعل المفتاح الخارجي (ON DELETE / ON UPDATE)
    /// يُحمل في الدمج الثلاثي ويُكتب في DDL إعادة الإنشاء، واختلافه وحده
    /// سبب لإعادة إنشاء الجدول — فدمج عبر ترحيل CASCADE ← RESTRICT في
    /// طرف واحد يحفظ RESTRICT ولا يكسر CASCADE مقصودًا في قيد آخر
    /// (مهندس). وAppMetaEntries مستبعدة من مقارنة بيانات المزامنة ومن
    /// بصمة المحتوى كسجل الترحيلات، واستعادة نسخة تأخذ بوابة المزامنة
    /// برفض انشغال فوري. كلها قواعد اصطناعية مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class SyncMergeFkFixesTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(),
                "triplea-sync-merge-fk-" + Guid.NewGuid().ToString("N"));

        public SyncMergeFkFixesTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        private static void Sql(string path, string sql)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static List<string> Query(string path, string sql)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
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
                        : Convert.ToString(reader.GetValue(i),
                            System.Globalization.CultureInfo.InvariantCulture)!);
                }
                rows.Add(string.Join("|", parts));
            }
            return rows;
        }

        private static void Copy(string from, string to)
        {
            SqliteConnection.ClearAllPools();
            File.Copy(from, to, overwrite: true);
        }

        /// <summary>عمود FK ← (on_delete, on_update) من PRAGMA foreign_key_list.</summary>
        private static Dictionary<string, (string OnDelete, string OnUpdate)>
            FkActions(string path, string table)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA foreign_key_list(\"{table}\")";
            using var reader = command.ExecuteReader();
            var actions = new Dictionary<string, (string, string)>(
                StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                // id, seq, table, from, to, on_update, on_delete, match
                actions[reader.GetString(3)] =
                    (reader.GetString(6), reader.GetString(5));
            }
            return actions;
        }

        // أصل: عقد يتبع العميل CASCADE ويتبع المهندس CASCADE
        private string CreateAncestor(string clientOnDelete = "CASCADE")
        {
            string baseDb = P("base.db");
            Sql(baseDb, $@"
                CREATE TABLE Clients(Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES(1,'عميل أصل');
                CREATE TABLE Engineers(Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Engineers VALUES(1,'مهندس أصل');
                CREATE TABLE Contracts(
                    Id INTEGER PRIMARY KEY,
                    ClientId INTEGER REFERENCES Clients(Id) ON DELETE {clientOnDelete},
                    EngineerId INTEGER REFERENCES Engineers(Id) ON DELETE CASCADE,
                    Title TEXT);
                INSERT INTO Contracts VALUES(1,1,1,'عقد أصل');");
            return baseDb;
        }

        // ترحيل طرف واحد: إعادة إنشاء Contracts بفعل حذف جديد لقيد
        // العميل وحده، بنفس الأعمدة تمامًا، وCASCADE المهندس كما هو
        private static void MigrateClientFk(string path, string clientOnDelete)
        {
            Sql(path, $@"
                PRAGMA foreign_keys=OFF;
                CREATE TABLE Contracts_new(
                    Id INTEGER PRIMARY KEY,
                    ClientId INTEGER REFERENCES Clients(Id) ON DELETE {clientOnDelete},
                    EngineerId INTEGER REFERENCES Engineers(Id) ON DELETE CASCADE,
                    Title TEXT);
                INSERT INTO Contracts_new SELECT Id, ClientId, EngineerId, Title
                    FROM Contracts;
                DROP TABLE Contracts;
                ALTER TABLE Contracts_new RENAME TO Contracts;");
        }

        // ===== دمج عبر ترحيل RESTRICT =====

        [Theory]
        [InlineData(true)]   // الترحيل في المحلي
        [InlineData(false)]  // الترحيل في السحابي
        public void Merge_AncestorCascade_OneSideRestrict_PreservesRestrictAndEngineerCascade(
            bool localMigrated)
        {
            string baseDb = CreateAncestor();
            string localDb = P("local.db"), cloudDb = P("cloud.db"),
                   outDb = P("out.db");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);

            // الطرف المرحَّل: RESTRICT + عقد جديد، والآخر عقد جديد فقط
            // بمخطط الأصل CASCADE — الأعمدة متماثلة في النسخ الثلاث
            MigrateClientFk(localMigrated ? localDb : cloudDb, "RESTRICT");
            Sql(localDb, "INSERT INTO Contracts VALUES(2,1,1,'عقد محلي');");
            Sql(cloudDb, "INSERT INTO Contracts VALUES(3,1,1,'عقد سحابي');");

            var result = new ThreeWayMergeService()
                .Merge(baseDb, localDb, cloudDb, outDb);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.Equal(3,
                Query(outDb, "SELECT Title FROM Contracts ORDER BY Id").Count);
            Assert.Contains(result.Warnings, w => w.Contains("RESTRICT"));

            var actions = FkActions(outDb, "Contracts");
            Assert.Equal("RESTRICT", actions["ClientId"].OnDelete);
            // CASCADE المهندس المقصود لا ينكسر بإعادة الإنشاء
            Assert.Equal("CASCADE", actions["EngineerId"].OnDelete);

            // سلوك فعلي على نسخة من الناتج: حذف العميل ممنوع بـ RESTRICT،
            // وحذف المهندس يمسح عقوده بـ CASCADE
            string behaviorDb = P("behavior.db");
            Copy(outDb, behaviorDb);
            using (var connection = new SqliteConnection(
                       $"Data Source={behaviorDb};Pooling=False"))
            {
                connection.Open();
                using (var pragma = connection.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA foreign_keys=ON";
                    pragma.ExecuteNonQuery();
                }
                using (var deleteClient = connection.CreateCommand())
                {
                    deleteClient.CommandText = "DELETE FROM Clients WHERE Id=1";
                    Assert.Throws<SqliteException>(
                        () => deleteClient.ExecuteNonQuery());
                }
                using (var deleteEngineer = connection.CreateCommand())
                {
                    deleteEngineer.CommandText =
                        "DELETE FROM Engineers WHERE Id=1";
                    deleteEngineer.ExecuteNonQuery();
                }
            }
            Assert.Equal("0",
                Query(behaviorDb, "SELECT COUNT(*) FROM Contracts")[0]);
            Assert.Equal("1",
                Query(behaviorDb, "SELECT COUNT(*) FROM Clients")[0]);
        }

        [Fact]
        public void Merge_BothSidesChangeFkActionDifferently_MostRestrictiveWinsWithWarning()
        {
            string baseDb = CreateAncestor();
            string localDb = P("local.db"), cloudDb = P("cloud.db"),
                   outDb = P("out.db");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);

            MigrateClientFk(localDb, "RESTRICT");
            MigrateClientFk(cloudDb, "SET NULL");
            Sql(localDb, "INSERT INTO Contracts VALUES(2,1,1,'عقد محلي');");
            Sql(cloudDb, "INSERT INTO Contracts VALUES(3,1,1,'عقد سحابي');");

            var result = new ThreeWayMergeService()
                .Merge(baseDb, localDb, cloudDb, outDb);

            Assert.True(result.IntegrityOk);
            var actions = FkActions(outDb, "Contracts");
            Assert.Equal("RESTRICT", actions["ClientId"].OnDelete);
            Assert.Equal("CASCADE", actions["EngineerId"].OnDelete);
            Assert.Contains(result.Warnings,
                w => w.Contains("الأكثر تقييداً"));
        }

        [Fact]
        public void Merge_RecreateForNewColumn_KeepsSetNullAndCascadeActions()
        {
            // بلا تغيير فعل: إعادة الإنشاء لعمود جديد وحدها كانت تكتب
            // القيدين بلا فعل فيسقط SET NULL وCASCADE إلى NO ACTION
            string baseDb = CreateAncestor(clientOnDelete: "SET NULL");
            string localDb = P("local.db"), cloudDb = P("cloud.db"),
                   outDb = P("out.db");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);

            Sql(localDb, @"
                ALTER TABLE Contracts ADD COLUMN Notes TEXT;
                INSERT INTO Contracts VALUES(2,1,1,'عقد محلي','ملحوظة');");
            Sql(cloudDb, "INSERT INTO Contracts VALUES(3,1,1,'عقد سحابي');");

            var result = new ThreeWayMergeService()
                .Merge(baseDb, localDb, cloudDb, outDb);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            var actions = FkActions(outDb, "Contracts");
            Assert.Equal("SET NULL", actions["ClientId"].OnDelete);
            Assert.Equal("CASCADE", actions["EngineerId"].OnDelete);
            Assert.Contains(
                Query(outDb, "SELECT Title,Notes FROM Contracts ORDER BY Id"),
                r => r.Contains("ملحوظة"));
        }

        [Fact]
        public void Merge_CompositeFk_OneSideRestrict_PreservesRestrictAsOneConstraint()
        {
            string baseDb = P("base.db"), localDb = P("local.db"),
                   cloudDb = P("cloud.db"), outDb = P("out.db");
            Sql(baseDb, @"
                CREATE TABLE Parents(A INTEGER, B INTEGER, PRIMARY KEY(A,B));
                INSERT INTO Parents VALUES(1,1);
                CREATE TABLE Children(
                    Id INTEGER PRIMARY KEY, PA INTEGER, PB INTEGER, Title TEXT,
                    FOREIGN KEY(PA,PB) REFERENCES Parents(A,B)
                        ON DELETE CASCADE ON UPDATE CASCADE);
                INSERT INTO Children VALUES(1,1,1,'ابن أصل');");
            Copy(baseDb, localDb);
            Copy(baseDb, cloudDb);

            Sql(localDb, @"
                PRAGMA foreign_keys=OFF;
                CREATE TABLE Children_new(
                    Id INTEGER PRIMARY KEY, PA INTEGER, PB INTEGER, Title TEXT,
                    FOREIGN KEY(PA,PB) REFERENCES Parents(A,B)
                        ON DELETE RESTRICT ON UPDATE CASCADE);
                INSERT INTO Children_new SELECT Id, PA, PB, Title FROM Children;
                DROP TABLE Children;
                ALTER TABLE Children_new RENAME TO Children;
                INSERT INTO Children VALUES(2,1,1,'ابن محلي');");
            Sql(cloudDb, "INSERT INTO Children VALUES(3,1,1,'ابن سحابي');");

            var result = new ThreeWayMergeService()
                .Merge(baseDb, localDb, cloudDb, outDb);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.Equal(3,
                Query(outDb, "SELECT Title FROM Children ORDER BY Id").Count);
            // قيد مركب واحد بجزأين مرتبين، لا قيدان منفصلان
            var fkRows = Query(outDb,
                "SELECT id, seq, \"from\", on_delete, on_update " +
                "FROM pragma_foreign_key_list('Children') ORDER BY seq");
            Assert.Equal(2, fkRows.Count);
            Assert.All(fkRows, r => Assert.EndsWith("|RESTRICT|CASCADE", r));
            Assert.Equal(
                fkRows[0].Split('|')[0], fkRows[1].Split('|')[0]);
        }

        // ===== AppMetaEntries: لا مقارنة ولا بصمة =====

        private string CreateClientsDb(string name, string extraSql = "")
        {
            string path = P(name);
            Sql(path, @"
                CREATE TABLE Clients(Id INTEGER PRIMARY KEY, Name TEXT);
                INSERT INTO Clients VALUES(1,'عميل');" + extraSql);
            return path;
        }

        private const string AppMetaSql = @"
            CREATE TABLE AppMetaEntries(
                Key TEXT NOT NULL PRIMARY KEY,
                Value TEXT NOT NULL,
                LastUpdated TEXT NOT NULL);
            INSERT INTO AppMetaEntries VALUES
                ('TemplatePlaceholdersSeededV1','migration','2026-12-20 00:00:00');";

        [Fact]
        public void AppMetaEntries_ExcludedFromSyncDataComparison()
        {
            string ancestor = CreateClientsDb("ancestor.db");
            // جدول العلامات ظهر بالترحيل وبه صف الزرع: ليس تغيير بيانات
            string local = CreateClientsDb("local.db", AppMetaSql);
            Assert.False(
                SyncDataComparison.HasUserDataChanges(ancestor, local));

            // وتغيّر قيمة علامة قائمة وحده ليس تغيير بيانات أيضًا
            string ancestorWithMeta = CreateClientsDb(
                "ancestor-meta.db", AppMetaSql);
            string localMetaChanged = CreateClientsDb("local-meta.db", @"
                CREATE TABLE AppMetaEntries(
                    Key TEXT NOT NULL PRIMARY KEY,
                    Value TEXT NOT NULL,
                    LastUpdated TEXT NOT NULL);
                INSERT INTO AppMetaEntries VALUES
                    ('TemplatePlaceholdersSeededV1','seeded','2026-12-21 00:00:00'),
                    ('AnotherMarker','1','2026-12-21 00:00:00');");
            Assert.False(SyncDataComparison.HasUserDataChanges(
                ancestorWithMeta, localMetaChanged));

            // ضابط: تعديل بيانات حقيقي ما زال تغييرًا
            string edited = CreateClientsDb("edited.db",
                "UPDATE Clients SET Name='عميل معدّل' WHERE Id=1;" + AppMetaSql);
            Assert.True(
                SyncDataComparison.HasUserDataChanges(ancestor, edited));
        }

        [Fact]
        public void AppMetaEntries_ExcludedFromContentFingerprint()
        {
            string plain = CreateClientsDb("plain.db");
            string withMeta = CreateClientsDb("with-meta.db", AppMetaSql + @"
                CREATE TABLE __EFMigrationsHistory(
                    MigrationId TEXT NOT NULL PRIMARY KEY,
                    ProductVersion TEXT NOT NULL);
                INSERT INTO __EFMigrationsHistory VALUES
                    ('20261220040000_AddAppMetaSeedMarker','9.0.8');");

            Assert.Equal(
                GoogleDriveSyncService.ComputeContentFingerprint(plain),
                GoogleDriveSyncService.ComputeContentFingerprint(withMeta));

            // ضابط: تغيير بيانات حقيقي يحرّك البصمة
            string edited = CreateClientsDb("edited-fp.db",
                "UPDATE Clients SET Name='عميل معدّل' WHERE Id=1;" + AppMetaSql);
            Assert.NotEqual(
                GoogleDriveSyncService.ComputeContentFingerprint(plain),
                GoogleDriveSyncService.ComputeContentFingerprint(edited));
        }

        // ===== استعادة تحت بوابة المزامنة برفض انشغال =====

        [Fact]
        public async Task Restore_WhileSyncGateHeld_RejectedBusyAndLiveUntouched_ThenSucceeds()
        {
            string live = P("live.db"), backup = P("backup.db");
            Sql(live, "CREATE TABLE T(V TEXT); INSERT INTO T VALUES('live');");
            Sql(backup,
                "CREATE TABLE T(V TEXT); INSERT INTO T VALUES('restored');");
            var service = new BackupService(null, P("backups"), live);

            // الحماية المقصودة أولًا: تشفير مفعَّل بلا كلمة سر
            // يرفض الاستعادة قبل مساس بالحية (نسخة الأمان لا
            // تُكتب صريحة بديلة)؛ انشغال لحظي من اختبار موازٍ
            // يُعاد حتى يظهر الرفض نفسه.
            using (BackupEncryptionPolicy.UseEncryptionForTests(true, null))
            {
                bool refused = false;
                for (int i = 0; i < 50 && !refused; i++)
                {
                    try
                    {
                        await service.RestoreBackupAsync(backup);
                    }
                    catch (BackupPasswordMissingException)
                    {
                        refused = true;
                    }
                    catch (InvalidOperationException ex) when (
                        ex.Message ==
                            GoogleDriveSyncService.SyncBusyMessage)
                    {
                        await Task.Delay(100);
                    }
                }
                Assert.True(refused);
                Assert.Equal("live", Query(live, "SELECT V FROM T")[0]);
            }

            // بقية الاختبار بلا تشفير معزولًا عن إعدادات الجهاز
            // (تثبيت جديد: مفعَّل بلا كلمة سر) حتى يثبت موضوعه:
            // بوابة المزامنة وحدها.
            using var plainBackup =
                BackupEncryptionPolicy.UseEncryptionForTests(false, null);

            // احتجاز بوابة المزامنة كما تفعل مزامنة جارية؛ انتظار قصير
            // إن كانت استعادة اختبار موازٍ تحتجزها لحظتها
            IDisposable? gate = null;
            for (int i = 0; i < 600 && gate == null; i++)
            {
                if (!BackupService.IsBackupOperationRunning)
                    gate = GoogleDriveSyncService
                        .TryEnterSyncGateBusyReject();
                if (gate == null)
                    await Task.Delay(100);
            }
            Assert.NotNull(gate);

            using (gate)
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => service.RestoreBackupAsync(backup));
                Assert.Equal(
                    GoogleDriveSyncService.SyncBusyMessage, ex.Message);
                Assert.Equal("live", Query(live, "SELECT V FROM T")[0]);
            }

            // بعد تحرير البوابة تنجح الاستعادة نفسها (إعادة محاولة عند
            // انشغال لحظي من استعادة اختبار موازٍ)
            bool restored = false;
            for (int i = 0; i < 50 && !restored; i++)
            {
                try
                {
                    restored = await service.RestoreBackupAsync(backup);
                }
                catch (InvalidOperationException ex) when (
                    ex.Message == GoogleDriveSyncService.SyncBusyMessage)
                {
                    await Task.Delay(100);
                }
            }
            Assert.True(restored);
            Assert.Equal("restored", Query(live, "SELECT V FROM T")[0]);
        }

        [Fact]
        public void AllRestoreEntries_UnderRestoreGates()
        {
            // المسارات الثلاثة (قاعدة/مسار مخصص/شاملة) تمر بالبوابتين
            // معًا، والنواة الداخلية وحدها لا تعيد الدخول
            string backup = Read("Services", "BackupService.cs");
            Assert.Contains("TryEnterSyncGateBusyReject", backup);
            Assert.Contains("SyncBusyMessage", backup);
            foreach (string entry in new[]
                     {
                         "RestoreBackupAsync(", "RestoreFromDbFileToCustomPathAsync(",
                         "RestoreFullBackupAsync("
                     })
            {
                int at = backup.IndexOf(entry, StringComparison.Ordinal);
                int gates = backup.IndexOf(
                    "WithRestoreGatesAsync", at, StringComparison.Ordinal);
                Assert.True(at >= 0 && gates > at && gates - at < 300,
                    $"مسار الاستعادة {entry} يجب أن يدخل بوابتي الاستعادة");
            }
        }

        private static string Read(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                {
                    return File.ReadAllText(Path.Combine(
                        new[] { dir.FullName }.Concat(parts).ToArray())).Replace("\r\n", "\n");
                }
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
