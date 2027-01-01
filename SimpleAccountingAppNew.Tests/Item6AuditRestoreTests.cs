using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 6 — سجل التدقيق والنسخة مجرّبة الاستعادة، ببيانات
    /// اصطناعية ومسارات مؤقتة فقط: التقاط مالي ذري بقيم قبل/
    /// بعد وحجب أسرار، رفض بلا مستخدم/مسار نظامي، سلسلة لكل
    /// جهاز/مقطع وكشف عبث وفجوة، دمج إلحاقي جهازين باتجاهين
    /// وبوابة مخطط، تجربة استعادة معزولة سليمة/تالفة/مشفرة/
    /// شاملة، وحالة حماية صادقة. لا قاعدة مكتب ولا Drive حي.
    /// </summary>
    [CollectionDefinition("Item6Audit", DisableParallelization = true)]
    public class Item6AuditCollection { }

    [Collection("Item6Audit")]
    public class Item6AuditRestoreTests : IDisposable
    {
        private readonly string _dir;
        private readonly User? _previousUser;
        private readonly IAuditEventSink? _previousSink;

        public Item6AuditRestoreTests()
        {
            _dir = Path.Combine(Path.GetTempPath(),
                "triplea-item6-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _previousUser = CurrentUser.LoggedInUser;
            _previousSink = DeviceAudit.SinkOverride;
            // سجل جهاز معزول للاختبار لا يمس سجل الجهاز الحقيقي
            DeviceAudit.SinkOverride = new DeviceAuditLog(
                Path.Combine(_dir, "device-audit.jsonl"));
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.AuditDirectoryEnvironmentVariable, _dir);
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable,
                "11111111-1111-1111-1111-111111111111");
            DeviceAuditIdentity.ResetCacheForTests();
        }

        public void Dispose()
        {
            CurrentUser.LoggedInUser = _previousUser;
            DeviceAudit.SinkOverride = _previousSink;
            PermissionService.ResetSessionEstablishedForTests();
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.AuditDirectoryEnvironmentVariable, null);
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable, null);
            DeviceAuditIdentity.ResetCacheForTests();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private DbContextOptions<AppDbContext> OptionsFor(string name) =>
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;

        private AppDbContext NewContext(string name = "test.db") =>
            new(OptionsFor(name));

        private void LoginAs(string username = "مدير تجريبي",
            UserRole role = UserRole.Manager)
        {
            CurrentUser.LoggedInUser = new User
            {
                Id = 7,
                Username = username,
                Role = role,
                PasswordHash = "x"
            };
            PermissionService.MarkSessionEstablished();
        }

        private Client SeedClient(AppDbContext context)
        {
            var client = new Client
            {
                ClientCode = "C-900",
                OwnerName = "عميل تجريبي",
                PieceNumber = "900",
                PhoneNumber = "01001234567"
            };
            context.Clients.Add(client);
            context.SaveChanges();
            return client;
        }

        private List<string> KnownMigrations()
        {
            using var context = NewContext("known.db");
            return context.Database.GetMigrations().ToList();
        }

        [Fact]
        public void DataAudit_CreateUpdateDelete_FieldDiffsAndChain()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = SeedClient(context);

            var transaction = new Transaction
            {
                ClientId = client.ID,
                Item = "دفعة تجريبية",
                Amount = 5000m,
                Date = new DateTime(2026, 1, 5),
                Type = TransactionType.Income,
                PaymentCode = "كاش",
                Operation = "كاش"
            };
            context.Transactions.Add(transaction);
            context.SaveChanges();
            Assert.True(transaction.ID > 0);

            transaction.Amount = 6500m;
            context.SaveChanges();

            // نقطة Claude 2: الحذف الفيزيائي محظور افتراضيًا
            // (العكس هو الطريق)؛ هذا الاختبار يفحص التقاط
            // التدقيق للحذف نفسه فيستخدم نطاق الاستثناء
            // النظامي المسمى بسبب صريح.
            using (FinancialDeleteExceptionScope.Begin(
                "اختبار التقاط تدقيق الحذف — بيانات وهمية"))
            {
                context.Transactions.Remove(transaction);
                context.SaveChanges();
            }

            var entries = context.AuditEntries.AsNoTracking()
                .OrderBy(a => a.Sequence).ToList();
            // إنشاء عميل + إنشاء/تعديل/حذف معاملة
            Assert.Equal(4, entries.Count);
            Assert.Equal(new long[] { 1, 2, 3, 4 },
                entries.Select(e => e.Sequence).ToArray());
            Assert.All(entries, e =>
            {
                Assert.Equal("مدير تجريبي", e.ActorUsername);
                Assert.Equal("User", e.ActorType);
            });
            var update = entries[2];
            Assert.Equal("Updated", update.Action);
            Assert.Equal(transaction.ID.ToString(), update.EntityKey);
            Assert.Contains("5000.00", update.ChangesJson);
            Assert.Contains("6500.00", update.ChangesJson);
            Assert.Contains("\"IsMoney\":true", update.ChangesJson);
            var delete = entries[3];
            Assert.Equal("Deleted", delete.Action);
            Assert.Contains("6500.00", delete.ChangesJson);
            // هاتف العميل مقنّع جزئيًا لا كاملًا في السجل
            Assert.DoesNotContain("01001234567",
                string.Join("", entries.Select(e => e.ChangesJson)));
            Assert.Contains("010***67", entries[0].ChangesJson);

            var report = DataAuditService.VerifyChains(entries);
            Assert.True(report.Ok, report.Problem);
        }

        [Fact]
        public void DataAudit_DetachedUpdate_OldValuesFromDatabase()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = SeedClient(context);
            int clientId = client.ID;
            context.ChangeTracker.Clear();

            // نموذج تعديل منفصل يصل بـUpdate(): OriginalValues
            // تساوي الحالية، فالقديم يجب أن يأتي من القاعدة
            var detached = new Client
            {
                ID = clientId,
                ClientCode = "C-900",
                OwnerName = "عميل تجريبي معدّل",
                PieceNumber = "900",
                PhoneNumber = "01001234567"
            };
            context.Clients.Update(detached);
            context.SaveChanges();

            var update = context.AuditEntries.AsNoTracking()
                .Where(a => a.Action == "Updated")
                .OrderByDescending(a => a.Sequence)
                .First();
            Assert.Contains("عميل تجريبي\"", update.ChangesJson);
            Assert.Contains("عميل تجريبي معدّل", update.ChangesJson);
        }

        [Fact]
        public void DataAudit_PasswordHashNeverRecorded()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs(role: UserRole.Admin);
            var user = new User
            {
                Username = "مستخدم تجريبي",
                PasswordHash = "HASH-SECRET-VALUE",
                Role = UserRole.Accountant
            };
            context.Users.Add(user);
            context.SaveChanges();
            user.PasswordHash = "HASH-SECRET-VALUE-2";
            user.Role = UserRole.Manager;
            context.SaveChanges();

            string all = string.Join("",
                context.AuditEntries.AsNoTracking()
                    .Select(a => a.ChangesJson + a.Summary));
            Assert.DoesNotContain("HASH-SECRET", all);
            Assert.Contains("[محجوب]", all);
        }

        [Fact]
        public void DataAudit_NoUserNoSystemScope_AfterSession_Rejected()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = SeedClient(context);

            CurrentUser.LoggedInUser = null;
            client.OwnerName = "تعديل بلا صاحب";
            var ex = Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
            Assert.Contains("بلا مستخدم", ex.Message);
            // لم يُحفظ التعديل ولا سطر تدقيق له
            using var verify = NewContext();
            Assert.Equal("عميل تجريبي",
                verify.Clients.Single(c => c.ID == client.ID).OwnerName);
            Assert.DoesNotContain(verify.AuditEntries.AsNoTracking(),
                a => a.Summary.Contains("بلا صاحب"));

            // مسار نظامي مسبب يمر ويُسجل كمصدر نظامي بسبب
            using (PermissionService.BeginSystemSaveScope(
                       "تسوية نظامية تجريبية"))
            {
                context.SaveChanges();
            }
            var systemEntry = verify.AuditEntries.AsNoTracking()
                .OrderByDescending(a => a.Sequence).First();
            Assert.Equal("System", systemEntry.ActorType);
            Assert.Equal("تسوية نظامية تجريبية", systemEntry.Reason);
        }

        [Fact]
        public void DataAudit_TamperAndGap_DetectedByChainVerify()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            SeedClient(context);
            var entries = context.AuditEntries.AsNoTracking()
                .OrderBy(a => a.Sequence).ToList();
            Assert.True(DataAuditService.VerifyChains(entries).Ok);

            entries[0].Summary = "وصف معدّل بعد التسجيل";
            var tampered = DataAuditService.VerifyChains(entries);
            Assert.False(tampered.Ok);
            Assert.Contains("لا تطابق محتواه", tampered.Problem);

            // فجوة: حذف سطر أوسط من مقطع موجود
            using var context2 = NewContext("gap.db");
            context2.Database.EnsureCreated();
            var client = SeedClient(context2);
            client.OwnerName = "اسم ثانٍ";
            context2.SaveChanges();
            client.OwnerName = "اسم ثالث";
            context2.SaveChanges();
            var gapped = context2.AuditEntries.AsNoTracking()
                .OrderBy(a => a.Sequence).ToList();
            gapped.RemoveAt(1);
            var gapReport = DataAuditService.VerifyChains(gapped);
            Assert.False(gapReport.Ok);
            Assert.Contains("فجوة", gapReport.Problem);
        }

        [Fact]
        public async Task DataAudit_AsyncSave_AlsoCapturedAtomically()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            context.Clients.Add(new Client
            {
                ClientCode = "C-901",
                OwnerName = "عميل غير متزامن"
            });
            await context.SaveChangesAsync();
            var entry = context.AuditEntries.AsNoTracking().Single();
            Assert.Equal("Created", entry.Action);
            Assert.True(DataAuditService.VerifyChains(
                new[] { entry }).Ok);
        }

        [Fact]
        public void DeviceAudit_ChainSegmentsAndGap()
        {
            var log = new DeviceAuditLog(
                Path.Combine(_dir, "device2.jsonl"));
            log.Record(new DeviceAuditEntry
            {
                Category = DeviceAuditCategory.Login,
                EventType = "LoginSucceeded",
                Summary = "دخول تجريبي",
                DeviceId = "device-a",
                SegmentId = "segment-1"
            });
            log.Record(new DeviceAuditEntry
            {
                Category = DeviceAuditCategory.Backup,
                EventType = "BackupCreated",
                Summary = "نسخة تجريبية",
                DeviceId = "device-a",
                SegmentId = "segment-1"
            });
            // مقطع جديد بعد استعادة: تسلسل يبدأ من 1 بلا كسر
            log.Record(new DeviceAuditEntry
            {
                Category = DeviceAuditCategory.Segment,
                EventType = "SegmentStarted",
                Summary = "مقطع جديد بعد استعادة",
                DeviceId = "device-a",
                SegmentId = "segment-2"
            });
            var (ok, checkedCount, problem) = log.VerifyChains();
            Assert.True(ok, problem);
            Assert.Equal(3, checkedCount);

            // عبث بسطر: البصمة تكشفه
            string path = log.FilePath;
            string text = File.ReadAllText(path)
                .Replace("نسخة تجريبية", "نسخة معدّلة");
            File.WriteAllText(path, text);
            var (ok2, _, problem2) = log.VerifyChains();
            Assert.False(ok2);
            Assert.Contains("لا تطابق محتواه", problem2);
        }

        private string CreateDbWithAudit(
            string name, string deviceId, string segmentId,
            string clientName, string code)
        {
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable, deviceId);
            DeviceAuditIdentity.ResetCacheForTests();
            // مقطع محدد: نكتب ملف الحالة مباشرة
            File.WriteAllText(
                Path.Combine(_dir, "device-audit-state.json"),
                $"{{\"DeviceId\":\"{deviceId}\",\"SegmentId\":\"{segmentId}\"}}");
            DeviceAuditIdentity.ResetCacheForTests();
            using var context = NewContext(name);
            context.Database.EnsureCreated();
            LoginAs();
            context.Clients.Add(new Client
            {
                ClientCode = code,
                OwnerName = clientName
            });
            context.SaveChanges();
            return Path.Combine(_dir, name);
        }

        [Fact]
        public void Merge_AuditEntries_AppendOnlyUnionBothDirections()
        {
            // أصل مشترك فارغ التدقيق، وجهازان يضيفان كلٌّ عميلًا
            string basePath = Path.Combine(_dir, "base.db");
            using (var baseContext = NewContext("base.db"))
                baseContext.Database.EnsureCreated();

            string localPath = CreateDbWithAudit("local.db",
                "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                "segment-local", "عميل الجهاز الأول", "C-100");
            // المحلي يبدأ من نسخة الأصل فعليًا في الإنتاج؛ هنا
            // قاعدتان بمخطط واحد وأسطر تدقيق مختلفة الجهاز
            string cloudPath = CreateDbWithAudit("cloud.db",
                "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
                "segment-cloud", "عميل الجهاز الثاني", "C-200");

            string outputPath = Path.Combine(_dir, "merged.db");
            var result = new ThreeWayMergeService()
                .Merge(basePath, localPath, cloudPath, outputPath);
            Assert.True(result.IntegrityOk);

            using var merged = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={outputPath};Pooling=False")
                    .Options);
            var entries = merged.AuditEntries.AsNoTracking().ToList();
            Assert.Equal(2, entries.Count);
            Assert.Contains(entries, e =>
                e.DeviceId.StartsWith("aaaaaaaa"));
            Assert.Contains(entries, e =>
                e.DeviceId.StartsWith("bbbbbbbb"));
            Assert.True(DataAuditService.VerifyChains(entries).Ok);

            // الاتجاه المعاكس: تبديل المحلي والسحابي يعطي الاتحاد نفسه
            string output2 = Path.Combine(_dir, "merged2.db");
            new ThreeWayMergeService()
                .Merge(basePath, cloudPath, localPath, output2);
            using var merged2 = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={output2};Pooling=False")
                    .Options);
            Assert.Equal(
                entries.Select(e => e.Id).OrderBy(x => x),
                merged2.AuditEntries.AsNoTracking()
                    .Select(e => e.Id).OrderBy(x => x));
        }

        [Fact]
        public void Merge_AuditEntries_DeletedRowResurrected_ModifiedRefused()
        {
            string basePath = CreateDbWithAudit("base2.db",
                "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                "segment-1", "عميل أصل", "C-300");
            // محلي = نسخة الأصل بلا سطر التدقيق (حذف/استعادة قديمة)
            string localPath = Path.Combine(_dir, "local2.db");
            File.Copy(basePath, localPath);
            using (var connection = new SqliteConnection(
                       $"Data Source={localPath};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM AuditEntries;";
                command.ExecuteNonQuery();
            }
            string cloudPath = Path.Combine(_dir, "cloud2.db");
            File.Copy(basePath, cloudPath);

            string outputPath = Path.Combine(_dir, "merged3.db");
            new ThreeWayMergeService()
                .Merge(basePath, localPath, cloudPath, outputPath);
            using (var merged = new AppDbContext(
                       new DbContextOptionsBuilder<AppDbContext>()
                           .UseSqlite(
                               $"Data Source={outputPath};Pooling=False")
                           .Options))
            {
                // الحذف لا يمحو سطر تدقيق عبر المزامنة
                Assert.Single(merged.AuditEntries.AsNoTracking());
            }

            // نفس GUID بمحتوى معدّل في نسخة: رفض صريح
            string tamperedPath = Path.Combine(_dir, "tampered.db");
            File.Copy(basePath, tamperedPath);
            using (var connection = new SqliteConnection(
                       $"Data Source={tamperedPath};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "UPDATE AuditEntries SET Summary='معدّل';";
                command.ExecuteNonQuery();
            }
            var ex = Assert.Throws<MergeRefusedException>(() =>
                new ThreeWayMergeService().Merge(
                    basePath, tamperedPath, cloudPath,
                    Path.Combine(_dir, "merged4.db")));
            Assert.Contains("سطر سجل التدقيق", ex.Message);
        }

        private string CreateSyntheticBackupDb(string name = "backup.db")
        {
            string path = Path.Combine(_dir, name);
            using var context = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={path};Pooling=False")
                    .Options);
            context.Database.Migrate();
            LoginAs();
            var client = SeedClient(context);
            context.Transactions.Add(new Transaction
            {
                ClientId = client.ID,
                Item = "دفعة",
                Amount = 1000m,
                Date = new DateTime(2026, 1, 1),
                Type = TransactionType.Income,
                PaymentCode = "كاش",
                Operation = "كاش"
            });
            context.SaveChanges();
            return path;
        }

        [Fact]
        public void RestoreTrial_DatabaseBackup_SucceedsWithCounts()
        {
            string backup = CreateSyntheticBackupDb();
            var known = new List<string>();
            using (var context = NewContext("known.db"))
                known = context.Database.GetMigrations().ToList();

            var report = RestoreTrialService.TrialRestore(
                backup, knownMigrations: known);
            Assert.True(report.Success,
                string.Join("؛ ", report.Checks
                    .Where(c => !c.Passed)
                    .Select(c => c.Name + ": " + c.Detail)));
            Assert.Equal(1, report.Counts["عميل"]);
            Assert.Equal(1, report.Counts["معاملة عميل"]);
            Assert.False(string.IsNullOrWhiteSpace(report.FileSha256));
            Assert.Contains("سليمة وقابلة للاستعادة", report.SummaryText);
        }

        [Fact]
        public void RestoreTrial_CorruptBackup_FailsExplicitly()
        {
            string backup = CreateSyntheticBackupDb("corrupt.db");
            byte[] bytes = File.ReadAllBytes(backup);
            // إتلاف منتصف الملف
            for (int i = bytes.Length / 2; i < bytes.Length / 2 + 64; i++)
                bytes[i] = 0xFF;
            File.WriteAllBytes(backup, bytes);

            var report = RestoreTrialService.TrialRestore(backup);
            Assert.False(report.Success);
            Assert.Contains(report.Checks, c => !c.Passed);
            Assert.Contains("لم تجتز", report.SummaryText);
        }

        [Fact]
        public void RestoreTrial_FullBackup_VerifiesAttachmentHashes()
        {
            string db = CreateSyntheticBackupDb("full-src.db");
            string rootDir = Path.Combine(_dir, "attachments");
            Directory.CreateDirectory(rootDir);
            File.WriteAllText(Path.Combine(rootDir, "صورة.txt"),
                "محتوى مرفق تجريبي");
            string zip = Path.Combine(_dir, "FullBackup_test.zip");
            var info = BackupFileStore.CreateFullBackup(
                db,
                new[]
                {
                    new BackupFileStore.AttachmentRoot("TestRoot", rootDir)
                },
                zip);
            Assert.True(info.IsComplete);

            var report = RestoreTrialService.TrialRestore(
                zip, knownMigrations: KnownMigrations());
            Assert.True(report.Success,
                string.Join("؛ ", report.Checks
                    .Where(c => !c.Passed)
                    .Select(c => c.Name + ": " + c.Detail)));
            Assert.Equal(1, report.AttachmentFileCount);
            Assert.Equal(1, report.Counts["عميل"]);
        }

        [Fact]
        public void RestoreTrial_Encrypted_WrongPasswordFails_RightSucceeds()
        {
            string db = CreateSyntheticBackupDb("enc-src.db");
            string encrypted = Path.Combine(_dir, "Backup_test.db.enc");
            BackupFileEncryption.EncryptFile(
                db, encrypted, "كلمة-سر-تجريبية-قوية");

            var wrong = RestoreTrialService.TrialRestore(
                encrypted, password: "كلمة خاطئة",
                knownMigrations: KnownMigrations());
            Assert.False(wrong.Success);

            var right = RestoreTrialService.TrialRestore(
                encrypted, password: "كلمة-سر-تجريبية-قوية",
                knownMigrations: KnownMigrations());
            Assert.True(right.Success,
                string.Join("؛ ", right.Checks
                    .Where(c => !c.Passed)
                    .Select(c => c.Name + ": " + c.Detail)));
            Assert.Contains("مشفرة", right.KindLabel);
        }

        [Fact]
        public void ProtectionStatus_SameDiskHonestWarnings()
        {
            string live = Path.Combine(_dir, "database.db");
            var report = BackupProtectionStatus.Evaluate(
                live,
                new[]
                {
                    Path.Combine(_dir, "Backup_1.db"),
                    Path.Combine(_dir, "Backup_2.db")
                });
            Assert.False(report.HasCopyOffLiveDisk);
            Assert.Contains(report.Warnings,
                w => w.Contains("نفس قرص البيانات"));
            Assert.Contains(report.Warnings,
                w => w.Contains("ليست نسخة احتياطية"));
            Assert.Contains("ناقصة", report.SummaryText);
        }

        [Fact]
        public void TrialStaleness_NeverAndOld()
        {
            var now = new DateTime(2026, 12, 23, 0, 0, 0,
                DateTimeKind.Utc);
            Assert.True(RestoreTrialService.IsTrialStale(null, now));
            Assert.True(RestoreTrialService.IsTrialStale(
                now.AddDays(-31), now));
            Assert.False(RestoreTrialService.IsTrialStale(
                now.AddDays(-5), now));
            Assert.Contains("لم تُجرَّب",
                RestoreTrialService.TrialStalenessText(null, now));
        }

        [Fact]
        public void TrialReport_DisclosesLimits()
        {
            // شرط سند للنشر: حدود التجربة مصرحة في التقرير —
            // لا مرفق يُفتح بقارئه، ونفس الجهاز لا بيئة منفصلة
            var report = new RestoreTrialReport
            {
                Success = true,
                BackupPath = "backup.db"
            };
            string text = report.ToDetailedText();
            Assert.Contains("لا تفتح أي مرفق ببرنامجه القارئ", text);
            Assert.Contains("نفس الجهاز", text);
            Assert.Contains("لا في بيئة منفصلة", text);
        }


        // ===== إصلاحات مراجعة سند 2026-12-23 (3،4،6،7،8،9) =====

        [Fact]
        public void SaveChanges_False_NoReinsert_RealKey_StatesRestored()
        {
            // إصلاح (3): مرحلتا الحفظ بـfalse كانتا تعيدان
            // إدراج الصف ومفتاحه لا يصل لسطر التدقيق
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = new Client
            {
                ClientCode = "C-910",
                OwnerName = "عميل حفظ بلا قبول"
            };
            context.Clients.Add(client);
            context.SaveChanges(acceptAllChangesOnSuccess: false);

            Assert.True(client.ID > 0);
            // عقد EF محفوظ: الحالة كما قبل الحفظ حتى يقبل المستدعي
            Assert.Equal(EntityState.Added,
                context.Entry(client).State);
            using (var verify = NewContext())
            {
                Assert.Single(verify.Clients.AsNoTracking());
                var audit = Assert.Single(
                    verify.AuditEntries.AsNoTracking());
                Assert.Equal(client.ID.ToString(), audit.EntityKey);
            }
            context.ChangeTracker.AcceptAllChanges();
            Assert.Equal(0, context.SaveChanges());
            using (var verify = NewContext())
            {
                Assert.Single(verify.Clients.AsNoTracking());
                Assert.Single(verify.AuditEntries.AsNoTracking());
            }

            // تعديل بلا قبول: الأصل القديم مستعاد
            client.OwnerName = "اسم بعد تعديل بلا قبول";
            context.SaveChanges(acceptAllChangesOnSuccess: false);
            Assert.Equal(EntityState.Modified,
                context.Entry(client).State);
            Assert.Equal("عميل حفظ بلا قبول",
                context.Entry(client).OriginalValues
                    .GetValue<string>(nameof(Client.OwnerName)));
            context.ChangeTracker.AcceptAllChanges();

            // حذف بلا قبول: الحالة Deleted مستعادة لا منفصلة
            context.Clients.Remove(client);
            context.SaveChanges(acceptAllChangesOnSuccess: false);
            Assert.Equal(EntityState.Deleted,
                context.Entry(client).State);
            context.ChangeTracker.AcceptAllChanges();
            Assert.Equal(EntityState.Detached,
                context.Entry(client).State);
            using var final = NewContext();
            Assert.Empty(final.Clients.AsNoTracking());
            Assert.Equal(3, final.AuditEntries.AsNoTracking().Count());
            Assert.True(DataAuditService.VerifyChains(
                final.AuditEntries.AsNoTracking().ToList()).Ok);
        }

        [Fact]
        public async Task SaveChangesAsync_False_NoReinsert()
        {
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = new Client
            {
                ClientCode = "C-911",
                OwnerName = "عميل غير متزامن بلا قبول"
            };
            context.Clients.Add(client);
            await context.SaveChangesAsync(
                acceptAllChangesOnSuccess: false);
            Assert.True(client.ID > 0);
            Assert.Equal(EntityState.Added,
                context.Entry(client).State);
            context.ChangeTracker.AcceptAllChanges();
            Assert.Equal(0, await context.SaveChangesAsync());
            using var verify = NewContext();
            Assert.Single(verify.Clients.AsNoTracking());
            Assert.Single(verify.AuditEntries.AsNoTracking());
        }

        [Fact]
        public async Task ConcurrentSyncAndAsyncSaves_UniqueSequences()
        {
            // إصلاح (4): قفل واحد للمسارين؛ حفظات متزامنة
            // وغير متزامنة معًا لا تحسب التسلسل نفسه
            using (var setup = NewContext())
                setup.Database.EnsureCreated();
            LoginAs();
            const int count = 8;
            using var start = new ManualResetEventSlim(false);
            var tasks = Enumerable.Range(0, count).Select(i =>
                Task.Run(async () =>
                {
                    start.Wait();
                    using var context = NewContext();
                    context.Clients.Add(new Client
                    {
                        ClientCode = $"C-92{i}",
                        OwnerName = $"عميل متزامن {i}"
                    });
                    if (i % 2 == 0)
                        context.SaveChanges();
                    else
                        await context.SaveChangesAsync();
                })).ToArray();
            start.Set();
            await Task.WhenAll(tasks);

            using var verify = NewContext();
            var entries = verify.AuditEntries.AsNoTracking()
                .OrderBy(a => a.Sequence).ToList();
            Assert.Equal(count, entries.Count);
            Assert.Equal(
                Enumerable.Range(1, count).Select(i => (long)i),
                entries.Select(e => e.Sequence));
            Assert.True(DataAuditService.VerifyChains(entries).Ok);
        }

        [Fact]
        public void StoredChainHead_OldRestoreRollback_Detected()
        {
            // إصلاح (6): مرجع رأس مخزّن خارج القاعدة
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = SeedClient(context);
            client.OwnerName = "اسم ثانٍ قبل الاستعادة القديمة";
            context.SaveChanges();

            var heads = DeviceAuditIdentity.GetDataAuditHeads();
            Assert.Contains(heads.Values, h => h.Sequence == 2);

            // استعادة قديمة: قاعدة بلا أسطر تدقيق أصلًا
            using var rolledBack = NewContext("rolled-back.db");
            rolledBack.Database.EnsureCreated();
            var emptyReport = DataAuditService.VerifyChains(
                rolledBack.AuditEntries.AsNoTracking().ToList(), heads);
            Assert.False(emptyReport.Ok);
            Assert.Contains("رجع للخلف", emptyReport.Problem);

            // قصّ الذيل: حذف أحدث سطر وبقاء سلسلة داخلية سليمة
            var entries = context.AuditEntries.AsNoTracking()
                .OrderBy(a => a.Sequence).ToList();
            Assert.True(DataAuditService.VerifyChains(entries).Ok);
            var truncated = entries.Take(1).ToList();
            Assert.True(DataAuditService.VerifyChains(truncated).Ok);
            var truncatedReport = DataAuditService.VerifyChains(
                truncated, heads);
            Assert.False(truncatedReport.Ok);
            Assert.Contains("رجع للخلف", truncatedReport.Problem);

            // الشاشة/التحقق الموحد يقول فشل لا «سليم»
            var (ok, report) = AuditTrailQueryService.VerifyAllChains(
                rolledBack,
                deviceLog: new DeviceAuditLog(
                    Path.Combine(_dir, "verify-device.jsonl")),
                exportLog: new ExportAuditLog(
                    Path.Combine(_dir, "verify-export.jsonl")));
            Assert.False(ok);
            Assert.Contains("رجع للخلف", report);
        }

        [Fact]
        public void RestoreTrial_NoKnownMigrations_SchemaCheckFails()
        {
            // إصلاح (8): تعذر مقارنة المخطط فشل لا نجاح
            string backup = CreateSyntheticBackupDb("schema.db");

            var noComparison = RestoreTrialService.TrialRestore(backup);
            Assert.False(noComparison.Success);
            Assert.Contains(noComparison.Checks, c =>
                c.Name == "توافق مخطط القاعدة" && !c.Passed
                && c.Detail.Contains("تعذّرت مقارنته"));

            var emptyComparison = RestoreTrialService.TrialRestore(
                backup, knownMigrations: new List<string>());
            Assert.False(emptyComparison.Success);
            Assert.Contains(emptyComparison.Checks, c =>
                c.Name == "توافق مخطط القاعدة" && !c.Passed);

            var compared = RestoreTrialService.TrialRestore(
                backup, knownMigrations: KnownMigrations());
            Assert.True(compared.Success,
                string.Join("؛ ", compared.Checks
                    .Where(c => !c.Passed)
                    .Select(c => c.Name + ": " + c.Detail)));
        }

        [Fact]
        public void AuditQuery_SearchAndDate_BeyondLatestLimit()
        {
            // إصلاح (9): فلترة قبل حد أحدث النتائج لا بعده
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            context.Clients.Add(new Client
            {
                ClientCode = "C-930",
                OwnerName = "عميل زائرقديم وحيد"
            });
            context.SaveChanges();
            for (int i = 1; i <= 5; i++)
            {
                context.Clients.Add(new Client
                {
                    ClientCode = $"C-93{i}",
                    OwnerName = $"عميل حديث رقم {i}"
                });
                context.SaveChanges();
            }

            var found = AuditTrailQueryService.Query(
                context,
                category: AuditTrailQueryService.CategoryData,
                search: "زائرقديم",
                limit: 2,
                deviceLog: new DeviceAuditLog(
                    Path.Combine(_dir, "query-device.jsonl")),
                exportLog: new ExportAuditLog(
                    Path.Combine(_dir, "query-export.jsonl")));
            var row = Assert.Single(found);
            Assert.Contains("زائرقديم", row.Summary);

            // فترة قديمة: أقدم سطر بتاريخ ماضٍ وحده داخلها
            using (var connection = new SqliteConnection(
                       $"Data Source={Path.Combine(_dir, "test.db")};" +
                       "Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "UPDATE AuditEntries SET OccurredAtUtc=" +
                    "'2020-01-02 03:04:05' WHERE Sequence=1;";
                command.ExecuteNonQuery();
            }
            var byDate = AuditTrailQueryService.Query(
                context,
                category: AuditTrailQueryService.CategoryData,
                from: new DateTimeOffset(2020, 1, 1, 0, 0, 0,
                    TimeSpan.Zero),
                to: new DateTimeOffset(2020, 1, 3, 0, 0, 0,
                    TimeSpan.Zero),
                limit: 1,
                deviceLog: new DeviceAuditLog(
                    Path.Combine(_dir, "query-device2.jsonl")),
                exportLog: new ExportAuditLog(
                    Path.Combine(_dir, "query-export2.jsonl")));
            Assert.Contains("زائرقديم",
                Assert.Single(byDate).Summary);
        }

        private void MakeSyncDbWithAudit(
            string path, string marker,
            params (string Id, string Segment, long Sequence,
                string Summary)[] auditRows)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE T(Id INTEGER PRIMARY KEY, V TEXT);" +
                $"INSERT INTO T VALUES(1,'{marker}');" +
                "CREATE TABLE _SyncMeta(Key TEXT PRIMARY KEY, Value TEXT);" +
                "INSERT INTO _SyncMeta VALUES('DatabaseId','lineage-1');" +
                "INSERT INTO _SyncMeta VALUES('SyncGeneration','15');" +
                "CREATE TABLE AuditEntries(" +
                "Id TEXT PRIMARY KEY, DeviceId TEXT, SegmentId TEXT, " +
                "Sequence INTEGER, PrevHash TEXT, Hash TEXT, " +
                "OccurredAtUtc TEXT, LocalOffsetMinutes INTEGER, " +
                "CorrelationId TEXT, ActorUsername TEXT, ActorRole TEXT, " +
                "ActorUserKey INTEGER, ActorType TEXT, MachineName TEXT, " +
                "EntityType TEXT, TableName TEXT, EntityKey TEXT, " +
                "Action TEXT, Summary TEXT, ChangesJson TEXT, Reason TEXT);";
            command.ExecuteNonQuery();
            foreach (var row in auditRows)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText =
                    "INSERT INTO AuditEntries VALUES(" +
                    $"'{row.Id}','device-1','{row.Segment}'," +
                    $"{row.Sequence},'GENESIS','hash-{row.Id}'," +
                    "'2026-12-23 00:00:00',120,'corr-1','مدير'," +
                    "'Manager',7,'User','PC','Client','Clients','1'," +
                    $"'Created','{row.Summary}','[]',NULL);";
                insert.ExecuteNonQuery();
            }
        }

        private CloudSyncState StagedCloudState(
            string livePath, string stagedPath, bool explicitAdopt) =>
            new()
            {
                DatabaseId = "lineage-1",
                LastSyncedLocalHash =
                    GoogleDriveSyncService.ComputeContentFingerprint(
                        livePath),
                LastSyncedRemoteMd5 = "remotemd5",
                PendingDownload = new PendingDownloadInfo
                {
                    RemoteFileId = "file-1",
                    RemoteMd5 = "remotemd5",
                    StagedFileHash =
                        GoogleDriveSyncService.ComputeSha256(stagedPath),
                    DatabaseId = "lineage-1",
                    ContentFingerprint =
                        GoogleDriveSyncService.ComputeContentFingerprint(
                            stagedPath),
                    Generation = 15,
                    ExplicitAdopt = explicitAdopt,
                    StagedUtc = DateTime.UtcNow
                }
            };

        private static List<string> AuditIdsIn(string path)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT Id FROM AuditEntries ORDER BY Id;";
            using var reader = command.ExecuteReader();
            var ids = new List<string>();
            while (reader.Read())
                ids.Add(reader.GetString(0));
            return ids;
        }

        [Theory]
        [InlineData(true)]   // اعتماد صريح لنسخة السحابة
        [InlineData(false)]  // تنزيل عادي يستبدل المحلية
        public void CloudAdopt_PreservesLocalAuditLines_AndRotates(
            bool explicitAdopt)
        {
            // إصلاح (7): المساران يحفظان الأسطر المحلية
            // بالاتحاد ويطلبان تدوير مقطع
            string live = Path.Combine(_dir,
                explicitAdopt ? "live-explicit.db" : "live-normal.db");
            string staged = Path.Combine(_dir,
                explicitAdopt ? "staged-explicit.db" : "staged-normal.db");
            MakeSyncDbWithAudit(live, "local",
                ("audit-local", "segment-1", 5, "سطر محلي لم يزامن"));
            MakeSyncDbWithAudit(staged, "cloud",
                ("audit-cloud", "segment-1", 4, "سطر سحابي"));
            var state = StagedCloudState(live, staged, explicitAdopt);

            var result = GoogleDriveSyncService
                .ApplyPendingDownloadCore(
                    staged, live, Path.Combine(_dir, "ancestor.db"),
                    Path.Combine(_dir, "backup"),
                    Path.Combine(_dir, "quarantine"),
                    state, encryptBackup: false);

            Assert.True(result.Applied, result.Warning);
            Assert.Equal(1, result.AuditLinesPreserved);
            Assert.True(result.AuditSegmentRotationNeeded);
            Assert.Equal(
                new[] { "audit-cloud", "audit-local" },
                AuditIdsIn(live));
        }

        [Fact]
        public void CloudAdopt_LocalLinesAlreadyPresent_NoRotation()
        {
            // ناتج دمج يحمل الأسطر المحلية أصلًا: لا حفظ
            // إضافي ولا تدوير يفتت السلسلة
            string live = Path.Combine(_dir, "live-merged.db");
            string staged = Path.Combine(_dir, "staged-merged.db");
            MakeSyncDbWithAudit(live, "local",
                ("audit-local", "segment-1", 5, "سطر محلي"));
            MakeSyncDbWithAudit(staged, "merged",
                ("audit-cloud", "segment-1", 4, "سطر سحابي"),
                ("audit-local", "segment-1", 5, "سطر محلي"));
            var state = StagedCloudState(live, staged,
                explicitAdopt: false);

            var result = GoogleDriveSyncService
                .ApplyPendingDownloadCore(
                    staged, live, Path.Combine(_dir, "ancestor2.db"),
                    Path.Combine(_dir, "backup2"),
                    Path.Combine(_dir, "quarantine2"),
                    state, encryptBackup: false);

            Assert.True(result.Applied, result.Warning);
            Assert.Equal(0, result.AuditLinesPreserved);
            Assert.False(result.AuditSegmentRotationNeeded);
            Assert.Equal(2, AuditIdsIn(live).Count);
        }

        [Fact]
        public void CloudAdopt_SameAuditGuidDifferentContent_Quarantined()
        {
            string live = Path.Combine(_dir, "live-conflict.db");
            string staged = Path.Combine(_dir, "staged-conflict.db");
            MakeSyncDbWithAudit(live, "local",
                ("audit-same", "segment-1", 5, "محتوى محلي"));
            MakeSyncDbWithAudit(staged, "cloud",
                ("audit-same", "segment-1", 5, "محتوى معدّل"));
            var state = StagedCloudState(live, staged,
                explicitAdopt: true);

            var result = GoogleDriveSyncService
                .ApplyPendingDownloadCore(
                    staged, live, Path.Combine(_dir, "ancestor3.db"),
                    Path.Combine(_dir, "backup3"),
                    Path.Combine(_dir, "quarantine3"),
                    state, encryptBackup: false);

            Assert.False(result.Applied);
            Assert.NotNull(result.QuarantinePath);
            Assert.Contains("سطر سجل تدقيق", result.Warning);
            // المحلية لم تُستبدل
            Assert.Equal(new[] { "audit-same" }, AuditIdsIn(live));
        }


        // ===== مراجعة سند الثانية (1-6) =====

        [Fact]
        public void LegitimateRollback_AfterRestore_AcknowledgedBaselineReset()
        {
            // (1) رجوع مشروع بعد استعادة: اعتراف موثق بحدث
            // مسجل يعيد ضبط خط الأساس فلا يبقى فشلًا للأبد
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = SeedClient(context);
            client.OwnerName = "اسم قبل الاستعادة المشروعة";
            context.SaveChanges();
            Assert.Contains(
                DeviceAuditIdentity.GetDataAuditHeads().Values,
                h => h.Sequence == 2);

            using var rolledBack = NewContext("legit-rolled-back.db");
            rolledBack.Database.EnsureCreated();
            var (okBefore, reportBefore) =
                AuditTrailQueryService.VerifyAllChains(
                    rolledBack,
                    deviceLog: new DeviceAuditLog(
                        Path.Combine(_dir, "ack-device.jsonl")),
                    exportLog: new ExportAuditLog(
                        Path.Combine(_dir, "ack-export.jsonl")));
            Assert.False(okBefore);
            Assert.Contains("رجع للخلف", reportBefore);

            DeviceAudit.StartNewSegmentAfterRestore(
                "بدأ مقطع جديد بعد استعادة مشروعة تجريبية");

            Assert.Empty(DeviceAuditIdentity.GetDataAuditHeads());
            var deviceEntries = new DeviceAuditLog(
                Path.Combine(_dir, "device-audit.jsonl")).ReadAll(out _);
            var ack = Assert.Single(deviceEntries,
                e => e.EventType == "SegmentStarted");
            Assert.Contains("اعتراف موثق", ack.Reference);
            Assert.Contains("التسلسل 2", ack.Reference);
            Assert.Contains("المقطع السابق", ack.Reference);

            var (okAfter, reportAfter) =
                AuditTrailQueryService.VerifyAllChains(
                    rolledBack,
                    deviceLog: new DeviceAuditLog(
                        Path.Combine(_dir, "ack-device.jsonl")),
                    exportLog: new ExportAuditLog(
                        Path.Combine(_dir, "ack-export.jsonl")));
            Assert.True(okAfter, reportAfter);
        }

        [Fact]
        public void HeadStateFile_Corrupt_ExplicitInVerifyReport()
        {
            // (1) تلف ملف حالة الرأس يظهر صراحة ويفشل الحكم
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            SeedClient(context);
            File.WriteAllText(
                Path.Combine(_dir, "device-audit-state.json"),
                "{ليس JSON صالحًا");
            DeviceAuditIdentity.ResetCacheForTests();

            Assert.Contains("تالف",
                DeviceAuditIdentity.GetHeadStateProblem());
            var (ok, report) = AuditTrailQueryService.VerifyAllChains(
                context,
                deviceLog: new DeviceAuditLog(
                    Path.Combine(_dir, "corrupt-device.jsonl")),
                exportLog: new ExportAuditLog(
                    Path.Combine(_dir, "corrupt-export.jsonl")));
            Assert.False(ok);
            Assert.Contains("مرجع رأس سلسلة تدقيق البيانات", report);
            Assert.Contains("تالف", report);

            // الاعتراف الموثق وحده يزيل المشكلة، بحدث مسجل
            Assert.True(DeviceAudit.AcknowledgeHeadBaselineReset(
                "اعتراف موثق بعد تلف ملف حالة الرأس تجريبيًا"));
            Assert.Null(DeviceAuditIdentity.GetHeadStateProblem());
            var (okAfter, reportAfter) =
                AuditTrailQueryService.VerifyAllChains(
                    context,
                    deviceLog: new DeviceAuditLog(
                        Path.Combine(_dir, "corrupt-device.jsonl")),
                    exportLog: new ExportAuditLog(
                        Path.Combine(_dir, "corrupt-export.jsonl")));
            Assert.True(okAfter, reportAfter);
        }

        [Fact]
        public void HeadStateFile_MissingWithDeviceLog_Explicit()
        {
            // (1) ضياع ملف الحالة مع سجل جهاز قائم ليس
            // «أول تشغيل» صامتًا
            Assert.True(DeviceAudit.TryRecord(
                DeviceAuditCategory.Login, "LoginSucceeded",
                "دخول تجريبي قبل ضياع ملف الحالة"));
            string statePath = Path.Combine(
                _dir, "device-audit-state.json");
            Assert.True(File.Exists(statePath));
            File.Delete(statePath);
            DeviceAuditIdentity.ResetCacheForTests();

            Assert.Contains("مفقود",
                DeviceAuditIdentity.GetHeadStateProblem());
        }

        [Fact]
        public void AuditPeriodBounds_EndOfDay_AndQueryFiltersDeviceRows()
        {
            // (2) فترة النافذة: من بداية اليوم إلى نهايته
            var (from, to) = AuditTrailQueryService.PeriodBounds(
                new DateTime(2026, 1, 10, 15, 30, 0),
                new DateTime(2026, 1, 12, 1, 0, 0));
            Assert.Equal(new DateTime(2026, 1, 10), from!.Value.DateTime);
            Assert.Equal(new DateTime(2026, 1, 12, 23, 59, 59),
                to!.Value.DateTime.AddTicks(
                    -(to.Value.DateTime.Ticks % TimeSpan.TicksPerSecond)));
            Assert.Throws<ArgumentException>(() =>
                AuditTrailQueryService.PeriodBounds(
                    new DateTime(2026, 1, 12),
                    new DateTime(2026, 1, 10)));
            var (noFrom, noTo) =
                AuditTrailQueryService.PeriodBounds(null, null);
            Assert.Null(noFrom);
            Assert.Null(noTo);

            var log = new DeviceAuditLog(
                Path.Combine(_dir, "period-device.jsonl"));
            log.Record(new DeviceAuditEntry
            {
                Category = DeviceAuditCategory.Login,
                EventType = "LoginSucceeded",
                Summary = "حدث داخل الفترة",
                Timestamp = new DateTimeOffset(
                    2026, 1, 11, 12, 0, 0, TimeSpan.Zero),
                DeviceId = "device-a",
                SegmentId = "segment-a"
            });
            log.Record(new DeviceAuditEntry
            {
                Category = DeviceAuditCategory.Login,
                EventType = "LoginSucceeded",
                Summary = "حدث خارج الفترة",
                Timestamp = new DateTimeOffset(
                    2026, 2, 1, 12, 0, 0, TimeSpan.Zero),
                DeviceId = "device-a",
                SegmentId = "segment-a"
            });
            var rows = AuditTrailQueryService.Query(
                null,
                category: AuditTrailQueryService.CategoryLogin,
                from: new DateTimeOffset(
                    2026, 1, 10, 0, 0, 0, TimeSpan.Zero),
                to: new DateTimeOffset(
                    2026, 1, 12, 23, 59, 59, TimeSpan.Zero),
                deviceLog: log,
                exportLog: new ExportAuditLog(
                    Path.Combine(_dir, "period-export.jsonl")));
            Assert.Contains("داخل الفترة",
                Assert.Single(rows).Summary);
        }

        [Fact]
        public async Task SaveChanges_ReturnExcludesAuditLines()
        {
            // (3) قيمة الإرجاع عدد تغييرات المستدعي فقط
            using var context = NewContext();
            context.Database.EnsureCreated();
            LoginAs();
            var client = new Client
            {
                ClientCode = "C-940",
                OwnerName = "عميل قيمة إرجاع"
            };
            context.Clients.Add(client);
            Assert.Equal(1, context.SaveChanges());
            Assert.Single(context.AuditEntries.AsNoTracking());

            client.OwnerName = "عميل قيمة إرجاع معدّل";
            Assert.Equal(1, await context.SaveChangesAsync());
            Assert.Equal(2,
                context.AuditEntries.AsNoTracking().Count());
        }

        [Fact]
        public void BackupEntries_NewestByEmbeddedTimestampFirst()
        {
            // (4) زر التجربة يأخذ أول القائمة: الأحدث إنشاءً
            // بطابع الاسم ولو ضلّل وقت تعديل الملف
            string backupDir = Path.Combine(_dir, "ordered-backups");
            Directory.CreateDirectory(backupDir);
            string newer = Path.Combine(backupDir,
                "Backup_20260102_100000.db");
            string older = Path.Combine(backupDir,
                "Backup_20260101_100000.db");
            string noStamp = Path.Combine(backupDir, "Backup_manual.db");
            File.WriteAllText(newer, "newer");
            File.WriteAllText(older, "older");
            File.WriteAllText(noStamp, "manual");
            // وقت ملف مضلّل: القديمة «جُدّدت» بنسخ/تنزيل
            File.SetLastWriteTime(newer, new DateTime(2026, 1, 2));
            File.SetLastWriteTime(older, new DateTime(2026, 6, 1));
            File.SetLastWriteTime(noStamp, new DateTime(2025, 1, 1));

            var entries = BackupFileStore.ListBackupEntries(backupDir);
            Assert.Equal("Backup_20260102_100000.db",
                entries[0].Name);
            Assert.Equal("Backup_20260101_100000.db",
                entries[1].Name);
        }

        private SqliteConnection OpenWalDbWithUncheckpointedRow(
            string path, string marker)
        {
            // الاتصال يبقى مفتوحًا عند المستدعي حتى لا
            // يُفرَّغ الـWAL قبل النسخ/الاستعادة المختبرين
            var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "PRAGMA journal_mode=WAL;" +
                "PRAGMA wal_autocheckpoint=0;" +
                "CREATE TABLE T(Id INTEGER PRIMARY KEY, V TEXT);" +
                $"INSERT INTO T VALUES(1,'{marker}');";
            command.ExecuteNonQuery();
            return connection;
        }

        private static string ReadMarkerRaw(string path)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT V FROM T WHERE Id=1;";
            return (string)command.ExecuteScalar()!;
        }

        [Fact]
        public void RestoreAndAtomicCopy_WalDatabase_NotLost()
        {
            // (5) استعادة ونسخ ذري لقاعدة WAL بلا فقد
            string source = Path.Combine(_dir, "wal-source.db");
            using var walConnection =
                OpenWalDbWithUncheckpointedRow(source, "WAL-ROW");
            Assert.True(File.Exists(source + "-wal")
                        && new FileInfo(source + "-wal").Length > 0,
                "شرط الاختبار: WAL غير مفرّغ فعلًا");
            string target = Path.Combine(_dir, "wal-target.db");
            BackupFileStore.RestoreSqliteBackup(
                source, target, Path.Combine(_dir, "wal-safety"));
            Assert.Equal("WAL-ROW", ReadMarkerRaw(target));

            string copied = Path.Combine(_dir, "wal-copied.db");
            SyncAtomicFile.Copy(source, copied,
                deleteDestinationSidecars: true);
            Assert.Equal("WAL-ROW", ReadMarkerRaw(copied));
        }

        [Fact]
        public async Task CloudSyncCopy_DbWithWal_RefusedExplicitly()
        {
            // (5) نسخة .db يرافقها WAL لا تُنسخ ناقصة بصمت
            string local = Path.Combine(_dir, "cloud-local");
            string cloud = Path.Combine(_dir, "cloud-remote");
            Directory.CreateDirectory(local);
            File.WriteAllText(
                Path.Combine(local, "Backup_20260101_100000.db"),
                "not-complete");
            File.WriteAllText(
                Path.Combine(local, "Backup_20260101_100000.db-wal"),
                "wal-bytes");
            var service = new CloudSyncService(local, cloud);

            // مزامنة SQLite معطلة إنتاجيًا أصلًا لصالح
            // PostgreSQL: رفض صريح قبل أي نسخ، فلا نسخة
            // ناقصة بلا WAL تصل الوجهة ولا المحلي يُلمس
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.SyncToCloudAsync());
            Assert.Contains("معطلة إنتاجيًا", ex.Message);
            Assert.False(File.Exists(Path.Combine(cloud,
                "Backup_20260101_100000.db")));
            Assert.Equal("not-complete", File.ReadAllText(
                Path.Combine(local, "Backup_20260101_100000.db")));
        }

        [Fact]
        public void ProtectionStatus_NetworkPath_DoesNotClaim321()
        {
            // (6) مسار شبكي قد يكون داخل المكتب: لا ادعاء
            // استيفاء 3-2-1 به
            string live = Path.Combine(_dir, "database.db");
            var report = BackupProtectionStatus.Evaluate(
                live,
                new[]
                {
                    Path.Combine(_dir, "Backup_1.db"),
                    @"\\office-nas\backups\Backup_2.db.enc"
                });
            Assert.True(report.HasNetworkCopy);
            Assert.Contains(report.Warnings,
                w => w.Contains("داخله")
                     && w.Contains("لا يُدّعى به استيفاء 3-2-1"));
            Assert.DoesNotContain("تبدو مستوفية",
                report.SummaryText);
            Assert.Contains("غير مثبتة", report.SummaryText);
        }

        [Fact]
        public void Migration_AddAuditEntries_TableCreatedByMigrate()
        {
            // ترحيل حقيقي على قاعدة فارغة: الجدول يُنشأ بالترحيل
            // لا بـEnsureCreated، فيثبت أن الترحيل اليدوي سليم
            using var context = NewContext("migrated.db");
            context.Database.Migrate();
            LoginAs();
            SeedClient(context);
            Assert.Single(context.AuditEntries.AsNoTracking());
            Assert.Contains(context.Database.GetAppliedMigrations(),
                m => m.EndsWith("AddAuditEntries"));
        }

        [Fact]
        public void Migration_OldDatabase_UpgradesPreservingData()
        {
            // بوابة الترحيل: قاعدة بمخطط الإصدار السابق (قبل
            // AddAuditEntries) فيها بيانات، ثم ترقية كاملة
            var migrations = KnownMigrations();
            string auditMigration = migrations.Single(
                m => m.EndsWith("AddAuditEntries"));
            string previous = migrations[
                migrations.IndexOf(auditMigration) - 1];
            string path = Path.Combine(_dir, "old.db");
            using (var old = NewContext("old.db"))
            {
                old.Database.Migrate(previous);
                Assert.DoesNotContain(old.Database
                    .GetAppliedMigrations(),
                    m => m.EndsWith("AddAuditEntries"));
                using var connection = new SqliteConnection(
                    $"Data Source={path};Pooling=False");
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "INSERT INTO Clients (ClientCode, OwnerName, GroundFloor, HasMezzanineFloor, HasWaterTank, UpdatedAtUtc, SyncId) " +
                    "VALUES ('C-OLD','عميل قبل الترقية',1,0,0,'2026-01-01 00:00:00','old-client-sync');";
                command.ExecuteNonQuery();
            }
            using var upgraded = NewContext("old.db");
            upgraded.Database.Migrate();
            Assert.Contains(upgraded.Database.GetAppliedMigrations(),
                m => m.EndsWith("AddAuditEntries"));
            Assert.Contains(upgraded.Clients.AsNoTracking(),
                c => c.ClientCode == "C-OLD");
            LoginAs();
            SeedClient(upgraded);
            Assert.NotEmpty(upgraded.AuditEntries.AsNoTracking());
        }

        [Fact]
        public void Merge_MixedVersions_OldDbWithoutAuditTable()
        {
            // بوابة الإصدارات المختلطة: جهاز قديم بلا جدول
            // AuditEntries يزامن مع جهاز أحدث، بالاتجاهين،
            // دون فقد أسطر التدقيق أو كسر الدمج
            string basePath = CreateDbWithAudit("mix-base.db",
                "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                "segment-mix", "عميل أصل", "C-400");
            string oldPath = Path.Combine(_dir, "mix-old.db");
            File.Copy(basePath, oldPath);
            using (var connection = new SqliteConnection(
                       $"Data Source={oldPath};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
"DROP TABLE AuditEntries;";
                command.ExecuteNonQuery();
            }
            foreach (var (local, cloud, output) in new[]
            {
                (oldPath, basePath, "mix-merged1.db"),
                (basePath, oldPath, "mix-merged2.db")
            })
            {
                string outputPath = Path.Combine(_dir, output);
                var result = new ThreeWayMergeService()
                    .Merge(basePath, local, cloud, outputPath);
                Assert.True(result.IntegrityOk);
                using var merged = new AppDbContext(
                    new DbContextOptionsBuilder<AppDbContext>()
                        .UseSqlite(
                            $"Data Source={outputPath};Pooling=False")
                        .Options);
                Assert.NotEmpty(
                    merged.AuditEntries.AsNoTracking());
                Assert.Contains(merged.Clients.AsNoTracking(),
                    c => c.ClientCode == "C-400");
            }
        }
    }
}
