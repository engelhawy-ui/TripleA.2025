using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهمتا 31 و32: النسخ الاحتياطي/الاستعادة
    /// (قاعدة فقط وشامل بالمرفقات) والمزامنة/الدمج الثلاثي
    /// على جداول Plan4 الـ83 — كلها على قواعد وهمية مؤقتة
    /// بترحيلات البرنامج نفسها، بلا بيانات حقيقية.
    /// النسخ والدمج عامّان على مستوى المخطط، فالإثبات هنا
    /// أن جداول Plan4 وصفوفها وروابطها تعبر فعلًا: تصادم
    /// معرفات إضافة-إضافة مع إعادة ترقيم وإصلاح روابط
    /// (FK معلنة وSourceReferenceId متعدد الأشكال)،
    /// CompanyId=1 ومعرّفات المجال الرقمية لا ترفض الدمج،
    /// الجداول الإلحاقية لا تُحذف ولا تُعدَّل صامتًا،
    /// RowVersion لا يصنع تعارضًا، وتصادم مفتاح طبيعي
    /// فريد يُحسم بلا رفض المزامنة كلها وبلا فقد/ازدواج:
    /// المتماثل يُدمج، والمختلف يُحفظ كاملًا في تعارض،
    /// والتعديل الصادم يرجع للأصل، وعدّاد الترقيم يأخذ
    /// الأكبر. وقيود CHECK والفهارس الفريدة الجديدة
    /// تعبر إعادة إنشاء الجدول عند اختلاف مخطط الأصل.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4BackupRestoreSyncTests : IDisposable
    {
        private static readonly DateTime Stamp =
            new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-backup-sync-" + Guid.NewGuid().ToString("N"));

        public Plan4BackupRestoreSyncTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        private static AppDbContext Context(string path) =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False")
                .Options);

        private static void SetDevice(string id)
        {
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable, id);
            DeviceAuditIdentity.ResetCacheForTests();
        }

        private string CreateDb(string name)
        {
            string path = P(name);
            using var ctx = Context(path);
            ctx.Database.Migrate();
            return path;
        }

        private static void CopyDb(string from, string to)
        {
            SqliteConnection.ClearAllPools();
            File.Copy(from, to, overwrite: true);
        }

        /// <summary>عدد صفوف كل جدول Plan4 في ملف قاعدة.</summary>
        private static Dictionary<string, long> Plan4Counts(string path)
        {
            var counts = new Dictionary<string, long>(
                StringComparer.OrdinalIgnoreCase);
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            var present = Plan4TablesInFile(path);
            foreach (string table in ThreeWayMergeService.Plan4Tables)
            {
                // جدول في النموذج بانتظار Migration إنشائه
                // (بوابة 76/77): غيابه المؤقت -1 في الطرفين،
                // أما فقد جدول قائم فيظهر اختلافًا صريحًا
                if (!present.Contains(table))
                {
                    counts[table] = -1;
                    continue;
                }
                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
                counts[table] = Convert.ToInt64(cmd.ExecuteScalar());
            }
            return counts;
        }

        private static HashSet<string> Plan4TablesInFile(string path)
        {
            var tables = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table' " +
                "AND name LIKE 'Plan4%'";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));
            return tables;
        }

        /// <summary>
        /// بذر وهمي ممثل: اتحاد ووحدة ومصروف صندوق إلحاقي
        /// وحساب GL وفرصة CRM ووثيقة ETA بمفتاح GUID.
        /// </summary>
        private static void SeedPlan4(string path, string suffix)
        {
            using var ctx = Context(path);
            var association = new Plan4OwnersAssociation
            {
                CompanyId = 1,
                AssociationKey = "ASSOC-" + suffix,
                Name = "اتحاد وهمي " + suffix,
                ReceiptPrefix = "R",
                FirstReceiptSequence = 1,
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };
            ctx.Plan4OwnersAssociations.Add(association);
            ctx.SaveChanges();

            ctx.Plan4OwnersUnits.Add(new Plan4OwnersUnit
            {
                AssociationId = association.Id,
                UnitCode = "U-" + suffix,
                OwnerName = "مالك وهمي " + suffix,
                VotingWeight = 1m,
                IsEligibleToVote = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4OwnersFundExpenses.Add(new Plan4OwnersFundExpense
            {
                AssociationId = association.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Amount = 100m,
                ExpenseDate = new DateOnly(2026, 12, 28),
                Title = "مصروف وهمي " + suffix,
                CreatedAtUtc = Stamp
            });
            ctx.Plan4GlAccounts.Add(new GlAccountEntity
            {
                CompanyId = 1,
                Code = "1101",
                NameAr = "الخزينة " + suffix,
                AccountType = Plan4GlAccountType.Asset,
                IsPostable = true,
                IsActive = true,
                RowVersion = 5,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4CrmOpportunities.Add(new Plan4CrmOpportunityEntity
            {
                CompanyId = 1,
                // معرّف مجال رقمي الشكل عمدًا: لا رابط صفّي
                OpportunityId = "1",
                ClientName = "عميل وهمي " + suffix,
                Title = "فرصة وهمية " + suffix,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4EtaDocuments.Add(new Plan4EtaDocumentEntity
            {
                Id = Guid.NewGuid(),
                CompanyId = 1,
                InternalId = "1",
                Kind = 0,
                TotalAmount = 250m,
                PayloadHash = "hash-" + suffix,
                Status = 0,
                Version = 1,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            // جداول 54–60 بلا FK معلنة: صفوفها تعبر النسخ
            // والدمج كغيرها، وبطاقة ضريبية رقمية الشكل
            ctx.Plan4OwnersVendors.Add(new Plan4OwnersVendor
            {
                AssociationId = association.Id,
                Name = "مورد وهمي " + suffix,
                TaxId = "1",
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4OwnersBankAccounts.Add(
                new Plan4OwnersBankAccount
                {
                    AssociationId = association.Id,
                    Name = "حساب وهمي " + suffix,
                    FundKind = Plan4OwnersFundKind.Operating,
                    OpeningBalance = 500m,
                    OpeningDate = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    RowVersion = 1,
                    CreatedAtUtc = Stamp,
                    UpdatedAtUtc = Stamp
                });
            ctx.Plan4OwnersPeople.Add(new Plan4OwnersPerson
            {
                AssociationId = association.Id,
                FullName = "شخص وهمي " + suffix,
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4OwnersAssets.Add(new Plan4OwnersAsset
            {
                AssociationId = association.Id,
                Code = "AST-" + suffix,
                Name = "أصل وهمي " + suffix,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4OwnersFeePlans.Add(new Plan4OwnersFeePlan
            {
                AssociationId = association.Id,
                Title = "خطة رسوم وهمية " + suffix,
                FundKind = Plan4OwnersFundKind.Operating,
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            // جدولا ما بعد سجل الـ81: تسلسل ترقيم بمفتاح
            // طبيعي فريد وإعلان بوابة بمعرف نصي
            ctx.Plan4NumberSequences.Add(new Plan4NumberSequenceEntity
            {
                CompanyId = 1,
                Scope = "owners-receipt",
                SequenceYear = 2026,
                NextValue = 5,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            });
            ctx.Plan4PortalAnnouncements.Add(
                new Plan4PortalAnnouncementEntity
                {
                    Id = "ann-" + suffix,
                    TenantKey = "office",
                    // معرّف مجال رقمي الشكل عمدًا
                    UnionId = "1",
                    Title = "إعلان وهمي " + suffix,
                    Body = "نص إعلان وهمي",
                    PublishedAtUtc = Stamp,
                    RowVersion = 1
                });
            ctx.SaveChanges();
        }


        private static void AssertCountsEqual(
            Dictionary<string, long> expected,
            Dictionary<string, long> actual)
        {
            Assert.Equal(expected.Count, actual.Count);
            foreach (var (table, count) in expected)
                Assert.Equal(count, actual[table]);
        }

        // ---------- حارس التصنيف ----------

        [Fact]
        public void Plan4Registry_MatchesModelTables_AndAppendOnlySubset()
        {
            string db = CreateDb("registry.db");
            using var ctx = Context(db);
            var modelTables = ctx.Model.GetEntityTypes()
                .Select(e => e.GetTableName())
                .Where(n => n != null &&
                    n.StartsWith("Plan4", StringComparison.Ordinal))
                .Select(n => n!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.Equal(83, ThreeWayMergeService.Plan4Tables.Length);
            Assert.True(modelTables.SetEquals(
                ThreeWayMergeService.Plan4Tables));
            Assert.All(ThreeWayMergeService.AppendOnlyIntTables,
                t => Assert.Contains(t, modelTables));
            // الملف المرحّل يحمل الجداول الـ83 كلها بعد
            // ترحيلي البوابة وتسلسلات الترقيم
            var inFile = Plan4TablesInFile(db);
            Assert.True(modelTables.SetEquals(inFile));
        }

        // ---------- مهمة 31: نسخ واستعادة ----------

        [Fact]
        public void DbBackupRestore_Plan4TablesAndRowsSurvive()
        {
            string db = CreateDb("source.db");
            SeedPlan4(db, "أ");
            var before = Plan4Counts(db);
            Assert.True(before.Values.Sum() >= 6);

            string backup = P("Backup_plan4.db");
            BackupFileStore.CreateSqliteBackup(db, backup);
            AssertCountsEqual(before, Plan4Counts(backup));
            Assert.Equal(83, Plan4TablesInFile(backup).Count);

            // عبث بعد النسخ: تعديل وحذف وإضافة في جداول Plan4
            using (var ctx = Context(db))
            {
                ctx.Plan4GlAccounts.Single().NameAr = "معدّلة بعد النسخ";
                ctx.Plan4OwnersFundExpenses.Remove(
                    ctx.Plan4OwnersFundExpenses.Single());
                ctx.Plan4CrmOpportunities.Add(
                    new Plan4CrmOpportunityEntity
                    {
                        CompanyId = 1,
                        OpportunityId = "2",
                        ClientName = "زائدة",
                        Title = "زائدة",
                        RowVersion = 1,
                        CreatedAtUtc = Stamp,
                        UpdatedAtUtc = Stamp
                    });
                ctx.SaveChanges();
            }
            Assert.False(before.All(kv =>
                Plan4Counts(db)[kv.Key] == kv.Value));

            string safetyDir = P("safety");
            string? safety = BackupFileStore.RestoreSqliteBackup(
                backup, db, safetyDir);

            Assert.NotNull(safety);
            Assert.True(File.Exists(safety));
            AssertCountsEqual(before, Plan4Counts(db));
            using var restored = Context(db);
            Assert.Equal("الخزينة أ",
                restored.Plan4GlAccounts.Single().NameAr);
            Assert.Equal(100m,
                restored.Plan4OwnersFundExpenses.Single().Amount);
            Assert.Single(restored.Plan4EtaDocuments);
        }

        [Fact]
        public void FullBackupRestore_Plan4AndAttachmentsSurvive()
        {
            string db = CreateDb("full-source.db");
            SeedPlan4(db, "ب");
            var before = Plan4Counts(db);

            string srcRoot = P("src-attachments");
            Directory.CreateDirectory(Path.Combine(srcRoot, "Site_P1"));
            string srcFile = Path.Combine(srcRoot, "Site_P1", "evidence.txt");
            File.WriteAllText(srcFile, "دليل وهمي Plan4");
            var srcRoots = new[]
            {
                new BackupFileStore.AttachmentRoot(
                    "SiteAttachments", srcRoot)
            };

            string archive = P("FullBackup_plan4.zip");
            BackupFileStore.FullBackupInfo info =
                BackupFileStore.CreateFullBackup(
                    db, srcRoots, archive);
            Assert.True(info.IsComplete);
            Assert.Equal(1, info.AttachmentFileCount);

            // تجربة استعادة معزولة: قاعدة الأرشيف تحمل Plan4
            string staging = P("trial");
            var trial = BackupFileStore.ExtractFullBackupForTrial(
                archive, staging);
            AssertCountsEqual(before, Plan4Counts(trial.DatabasePath));

            // هدف مختلف البيانات والمرفقات
            string targetDb = CreateDb("full-target.db");
            SeedPlan4(targetDb, "ج");
            string dstRoot = P("dst-attachments");
            Directory.CreateDirectory(dstRoot);
            File.WriteAllText(
                Path.Combine(dstRoot, "old.txt"), "قديم");
            var dstRoots = new[]
            {
                new BackupFileStore.AttachmentRoot(
                    "SiteAttachments", dstRoot)
            };

            BackupFileStore.RestoreFullBackup(
                archive, targetDb, dstRoots, P("full-safety"));

            AssertCountsEqual(before, Plan4Counts(targetDb));
            using var restored = Context(targetDb);
            Assert.Equal("الخزينة ب",
                restored.Plan4GlAccounts.Single().NameAr);
            Assert.Equal("دليل وهمي Plan4", File.ReadAllText(
                Path.Combine(dstRoot, "Site_P1", "evidence.txt")));
            Assert.False(File.Exists(Path.Combine(dstRoot, "old.txt")));
        }

        // ---------- مهمة 32: دمج جهازين وهميين ----------

        [Fact]
        public void Merge_TwoDevices_Plan4CollisionRemapped_NoLossNoDup()
        {
            string ancestor = CreateDb("ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");
            SeedPlan4(ancestor, "أصل");
            long associationId;
            using (var ctx = Context(ancestor))
                associationId = ctx.Plan4OwnersAssociations.Single().Id;

            // الجهاز المحلي: وحدة ومصروف وخطة صيانة وفرصة
            string local = P("local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4OwnersUnits.Add(Unit(associationId, "L1"));
                ctx.Plan4OwnersFundExpenses.Add(
                    Expense(associationId, 200m, "محلي"));
                ctx.Plan4OwnersMaintenancePlans.Add(
                    Plan(associationId, "خطة محلية"));
                ctx.Plan4CrmOpportunities.Add(Opportunity("10", "محلية"));
                ctx.SaveChanges();
            }

            // الجهاز السحابي: نفس المعرفات التالية تصادمًا،
            // وأمر شغل مرجعه خطته السحابية (رابط متعدد الأشكال)
            string cloud = P("cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4OwnersUnits.Add(Unit(associationId, "C1"));
                ctx.Plan4OwnersFundExpenses.Add(
                    Expense(associationId, 300m, "سحابي"));
                var cloudPlan = Plan(associationId, "خطة سحابية");
                ctx.Plan4OwnersMaintenancePlans.Add(cloudPlan);
                ctx.SaveChanges();
                ctx.Plan4OwnersWorkOrders.Add(new Plan4OwnersWorkOrder
                {
                    AssociationId = associationId,
                    Title = "أمر شغل سحابي",
                    Source = Plan4OwnersWorkOrderSource
                        .PreventiveMaintenance,
                    SourceReferenceId = cloudPlan.Id,
                    RowVersion = 1,
                    CreatedAtUtc = Stamp,
                    UpdatedAtUtc = Stamp
                });
                ctx.Plan4CrmOpportunities.Add(Opportunity("20", "سحابية"));
                ctx.SaveChanges();
            }

            string merged = P("merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.True(result.AddsRemapped >= 3);
            Assert.DoesNotContain(result.Conflicts,
                c => c.TableName.StartsWith(
                    "Plan4", StringComparison.Ordinal));

            using var ctx2 = Context(merged);
            // لا فقد ولا ازدواج: الأصل + المحلي + السحابي
            Assert.Equal(
                new[] { "C1", "L1", "U-أصل" },
                ctx2.Plan4OwnersUnits.Select(u => u.UnitCode)
                    .AsEnumerable()
                    .OrderBy(c => c, StringComparer.Ordinal).ToArray());
            Assert.Equal(
                new[] { 100m, 200m, 300m },
                ctx2.Plan4OwnersFundExpenses.Select(e => e.Amount)
                    .AsEnumerable()
                    .OrderBy(a => a).ToArray());
            Assert.Equal(3, ctx2.Plan4CrmOpportunities.Count());
            Assert.All(ctx2.Plan4CrmOpportunities,
                o => Assert.Equal(1, o.CompanyId));

            // رابط أمر الشغل تبع إعادة ترقيم خطته السحابية
            var mergedCloudPlan = ctx2.Plan4OwnersMaintenancePlans
                .Single(p => p.AssetName == "خطة سحابية");
            var workOrder = ctx2.Plan4OwnersWorkOrders.Single();
            Assert.Equal(mergedCloudPlan.Id, workOrder.SourceReferenceId);
            Assert.Equal(2, ctx2.Plan4OwnersMaintenancePlans.Count());
        }

        [Fact]
        public void Merge_AppendOnlyDeleteOrModify_KeptWithConflict()
        {
            string ancestor = CreateDb("append-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");
            SeedPlan4(ancestor, "أصل");

            string local = P("append-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4OwnersFundExpenses.Remove(
                    ctx.Plan4OwnersFundExpenses.Single());
                ctx.SaveChanges();
            }

            string cloud = P("append-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                var expense = ctx.Plan4OwnersFundExpenses.Single();
                expense.Amount = 999m;
                expense.Title = "معدّلة سحابيًا";
                ctx.SaveChanges();
            }

            string merged = P("append-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Contains(result.Conflicts, c =>
                c.TableName == "Plan4OwnersFundExpenses" &&
                c.FieldName == ThreeWayMergeService.RowConflictFieldName &&
                c.LocalValue == ThreeWayMergeService.DeletedMarker);
            using var ctx2 = Context(merged);
            var kept = ctx2.Plan4OwnersFundExpenses.Single();
            Assert.Equal(100m, kept.Amount);
            Assert.Equal("مصروف وهمي أصل", kept.Title);
        }

        [Fact]
        public void Merge_RowVersion_BothSidesEditDifferentFields_NoConflict()
        {
            string ancestor = CreateDb("rv-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");
            SeedPlan4(ancestor, "أصل");

            string local = P("rv-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                var account = ctx.Plan4GlAccounts.Single();
                account.NameAr = "خزينة محلية";
                account.RowVersion = 6;
                ctx.SaveChanges();
            }

            string cloud = P("rv-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                var account = ctx.Plan4GlAccounts.Single();
                account.IsActive = false;
                account.RowVersion = 6;
                ctx.SaveChanges();
            }

            string merged = P("rv-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.DoesNotContain(result.Conflicts,
                c => c.TableName == "Plan4GlAccounts");
            using var ctx2 = Context(merged);
            var mergedAccount = ctx2.Plan4GlAccounts.Single();
            Assert.Equal("خزينة محلية", mergedAccount.NameAr);
            Assert.False(mergedAccount.IsActive);
            // توكن الناتج أحدث من توكني الجهازين
            Assert.Equal(7, mergedAccount.RowVersion);
        }

        [Fact]
        public void Merge_UniqueNaturalKeyCollision_ResolvedWithoutLoss()
        {
            // جهازان أنشآ نفس كود الحساب بمحتوى مختلف:
            // المزامنة لا تُرفض كلها — يبقى المحلي في
            // الجدول ويُحفظ السحابي كاملًا في تعارض
            string ancestor = CreateDb("uq-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string local = P("uq-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4GlAccounts.Add(Account("1101", "محلية"));
                ctx.SaveChanges();
            }

            string cloud = P("uq-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4GlAccounts.Add(Account("1101", "سحابية"));
                ctx.SaveChanges();
            }

            string merged = P("uq-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.Equal(1, result.NaturalKeyConflicts);
            Assert.Contains(result.Warnings,
                w => w.Contains("Plan4GlAccounts"));
            var conflict = Assert.Single(result.Conflicts, c =>
                c.TableName == "Plan4GlAccounts"
                && c.FieldName
                    == ThreeWayMergeService.RowConflictFieldName);
            Assert.Contains("محلية", conflict.LocalValue);
            Assert.Contains("سحابية", conflict.CloudValue);
            using var ctx2 = Context(merged);
            var kept = Assert.Single(ctx2.Plan4GlAccounts);
            Assert.Equal("1101", kept.Code);
            Assert.Equal("محلية", kept.NameAr);
            // المدخلات لم تُمس
            Assert.Equal(1, Plan4Counts(local)["Plan4GlAccounts"]);
            Assert.Equal(1, Plan4Counts(cloud)["Plan4GlAccounts"]);
        }

        [Fact]
        public void Merge_UniqueNaturalKeyIdentical_DeduplicatedNoDup()
        {
            // نفس الحساب أُنشئ على الجهازين بمحتوى متماثل:
            // صف واحد بلا تعارض وبلا ازدواج
            string ancestor = CreateDb("uqd-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string local = P("uqd-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4GlAccounts.Add(Account("1101", "الخزينة"));
                ctx.SaveChanges();
            }

            string cloud = P("uqd-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4GlAccounts.Add(Account("1101", "الخزينة"));
                ctx.SaveChanges();
            }

            string merged = P("uqd-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(1, result.NaturalKeyDeduplicated);
            Assert.DoesNotContain(result.Conflicts,
                c => c.TableName == "Plan4GlAccounts");
            using var ctx2 = Context(merged);
            Assert.Single(ctx2.Plan4GlAccounts);
        }

        [Fact]
        public void Merge_UniqueEditCollidesWithAdd_RevertsEditKeepsBoth()
        {
            // المحلي عدّل كود حساب أصلي إلى 1200 والسحابي
            // أضاف حسابًا جديدًا بالكود نفسه: يرجع التعديل
            // لقيمة الأصل بتعارض مسجل ويبقى الصفان حيين
            string ancestor = CreateDb("uqe-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ctx = Context(ancestor))
            {
                ctx.Plan4GlAccounts.Add(Account("1101", "أصلي"));
                ctx.SaveChanges();
            }

            string local = P("uqe-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4GlAccounts.Single().Code = "1200";
                ctx.SaveChanges();
            }

            string cloud = P("uqe-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4GlAccounts.Add(Account("1200", "سحابي جديد"));
                ctx.SaveChanges();
            }

            string merged = P("uqe-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(1, result.NaturalKeyConflicts);
            var conflict = Assert.Single(result.Conflicts, c =>
                c.TableName == "Plan4GlAccounts"
                && c.FieldName == "Code");
            Assert.Equal("1101", conflict.BaseValue);
            Assert.Equal("1200", conflict.LocalValue);
            using var ctx2 = Context(merged);
            Assert.Equal(
                new[] { "1101", "1200" },
                ctx2.Plan4GlAccounts.Select(a => a.Code)
                    .AsEnumerable()
                    .OrderBy(c => c, StringComparer.Ordinal)
                    .ToArray());
            Assert.Equal("أصلي", ctx2.Plan4GlAccounts
                .Single(a => a.Code == "1101").NameAr);
            Assert.Equal("سحابي جديد", ctx2.Plan4GlAccounts
                .Single(a => a.Code == "1200").NameAr);
        }

        [Fact]
        public void Merge_ReceiptNumberCollision_AllocationsFollowKeeper()
        {
            // جهازان أصدرا إيصالًا بنفس الرقم لمطالبتين
            // مختلفتين: يبقى المحلي، والسحابي في تعارض،
            // وتخصيصاهما معًا على الباقي فلا مبلغ يضيع
            // ولا رابط يتيم يرفض المزامنة
            string ancestor = CreateDb("rcpt-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");
            SeedPlan4(ancestor, "أصل");
            long associationId, unitId;
            using (var ctx = Context(ancestor))
            {
                associationId = ctx.Plan4OwnersAssociations
                    .Single().Id;
                unitId = ctx.Plan4OwnersUnits.Single().Id;
            }

            string local = P("rcpt-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
                AddReceiptWithClaim(ctx, associationId, unitId,
                    "محلي", 100m);

            string cloud = P("rcpt-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
                AddReceiptWithClaim(ctx, associationId, unitId,
                    "سحابي", 200m);

            string merged = P("rcpt-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.True(result.NaturalKeyConflicts >= 1);
            Assert.Contains(result.Conflicts, c =>
                c.TableName == "Plan4OwnersReceipts"
                && c.FieldName
                    == ThreeWayMergeService.RowConflictFieldName
                && c.CloudValue != null
                && c.CloudValue.Contains("200"));
            using var m = Context(merged);
            var receipt = Assert.Single(m.Plan4OwnersReceipts);
            Assert.Equal("R-5", receipt.Number);
            Assert.Equal(100m, receipt.Amount);
            // التخصيصان حيان على الإيصال الباقي بمجموعهما
            Assert.Equal(2,
                m.Plan4OwnersReceiptAllocations.Count());
            Assert.All(m.Plan4OwnersReceiptAllocations,
                a => Assert.Equal(receipt.Id, a.ReceiptId));
            Assert.Equal(300m, m.Plan4OwnersReceiptAllocations
                .AsEnumerable().Sum(a => a.Amount));
            Assert.Equal(2, m.Plan4OwnersClaims.Count());
        }

        [Fact]
        public void Merge_NumberSequenceCollision_KeepsMaxNextValue()
        {
            // جهازان أنشآ تسلسل الترقيم نفسه وتقدّما به
            // لمسافتين مختلفتين: صف واحد بأكبر قيمة تالية
            string ancestor = CreateDb("seq-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string local = P("seq-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4NumberSequences.Add(Sequence(6));
                ctx.SaveChanges();
            }

            string cloud = P("seq-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4NumberSequences.Add(Sequence(10));
                ctx.SaveChanges();
            }

            string merged = P("seq-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(1, result.NaturalKeyDeduplicated);
            Assert.DoesNotContain(result.Conflicts,
                c => c.TableName == "Plan4NumberSequences");
            using var ctx2 = Context(merged);
            Assert.Equal(10,
                Assert.Single(ctx2.Plan4NumberSequences).NextValue);
        }

        [Fact]
        public void Merge_PartialUniqueOfferNumber_NullsCoexist()
        {
            // فهرس جزئي (Number IS NOT NULL): عروض بلا رقم
            // على الجهازين تتعايش، ونفس الرقم بمحتوى
            // مختلف يُحسم بتعارض لا برفض المزامنة
            string ancestor = CreateDb("offer-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string local = P("offer-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4CrmOffers.Add(Offer("L-1", null));
                ctx.Plan4CrmOffers.Add(Offer("L-2", "7"));
                ctx.SaveChanges();
            }

            string cloud = P("offer-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4CrmOffers.Add(Offer("C-1", null));
                ctx.Plan4CrmOffers.Add(Offer("C-2", "7"));
                ctx.SaveChanges();
            }

            string merged = P("offer-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(1, result.NaturalKeyConflicts);
            using var ctx2 = Context(merged);
            Assert.Equal(3, ctx2.Plan4CrmOffers.Count());
            Assert.Equal(2, ctx2.Plan4CrmOffers
                .Count(o => o.Number == null));
            Assert.Equal("L-2", ctx2.Plan4CrmOffers
                .Single(o => o.Number == "7").OfferId);
        }

        [Fact]
        public void Merge_GuidNaturalKeyCollision_EvidenceFollowsKeeper()
        {
            // بند ضبط موقع بمعرف GUID وكود طبيعي فريد
            // أُنشئ على الجهازين بمحتوى مختلف: يبقى
            // المحلي ودليل السحابي يتبعه بمعرفه النصي
            string ancestor = CreateDb("site-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string local = P("site-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                var item = SiteItem("بند محلي");
                ctx.Plan4SiteControlItems.Add(item);
                ctx.SaveChanges();
                ctx.Plan4SiteControlEvidence.Add(
                    Evidence(item.Id, 1, "دليل محلي"));
                ctx.SaveChanges();
            }

            string cloud = P("site-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                var item = SiteItem("بند سحابي");
                ctx.Plan4SiteControlItems.Add(item);
                ctx.SaveChanges();
                ctx.Plan4SiteControlEvidence.Add(
                    Evidence(item.Id, 2, "دليل سحابي"));
                ctx.SaveChanges();
            }

            string merged = P("site-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.Equal(1, result.NaturalKeyConflicts);
            using var ctx2 = Context(merged);
            var kept = Assert.Single(ctx2.Plan4SiteControlItems);
            Assert.Equal("بند محلي", kept.Title);
            Assert.Equal(2, ctx2.Plan4SiteControlEvidence.Count());
            Assert.All(ctx2.Plan4SiteControlEvidence,
                e => Assert.Equal(kept.Id, e.ItemId));
        }

        [Fact]
        public void Merge_NewCheckTableAbsentInAncestor_RecreatedWithCheck()
        {
            // أصل قبل ترقية Plan4 (بلا جدول تسلسلات
            // الترقيم ذي قيود CHECK) وجهازان بعدها: الجدول
            // يُعاد إنشاؤه بقيوده وصفوفه بدل رفض الدمج
            string upgraded = CreateDb("chk-upgraded.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string ancestor = P("chk-ancestor.db");
            CopyDb(upgraded, ancestor);
            ExecuteSql(ancestor,
                "DROP TABLE \"Plan4NumberSequences\"");

            string local = P("chk-local.db");
            CopyDb(upgraded, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4NumberSequences.Add(Sequence(6));
                ctx.SaveChanges();
            }

            string cloud = P("chk-cloud.db");
            CopyDb(upgraded, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                var sequence = Sequence(3);
                sequence.Scope = "owners-claim";
                ctx.Plan4NumberSequences.Add(sequence);
                ctx.SaveChanges();
            }

            string merged = P("chk-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            using (var ctx2 = Context(merged))
                Assert.Equal(2, ctx2.Plan4NumberSequences.Count());
            // قيد CHECK نفسه عبر إعادة الإنشاء
            string sql = TableSql(merged, "Plan4NumberSequences");
            Assert.Contains("CHECK", sql);
            Assert.Contains("NextValue >= 1", sql);
            Assert.Throws<SqliteException>(() => ExecuteSql(merged,
                "UPDATE \"Plan4NumberSequences\" " +
                "SET \"NextValue\" = 0"));
        }

        [Fact]
        public void Merge_UniqueIndexAddedAfterAncestor_SurvivesInOutput()
        {
            // ترحيل أضاف فهرسًا فريدًا وحده بلا عمود جديد:
            // الفهرس يصل الناتج ولا يضيع صامتًا، وتصادم
            // مفتاحه يُحسم بدل رفض المزامنة
            string upgraded = CreateDb("idx-upgraded.db");
            SetDevice("11111111-1111-1111-1111-111111111111");

            string ancestor = P("idx-ancestor.db");
            CopyDb(upgraded, ancestor);
            ExecuteSql(ancestor,
                "DROP INDEX " +
                "\"UX_Plan4NumberSequences_Company_Scope_Year\"");

            string local = P("idx-local.db");
            CopyDb(upgraded, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
            {
                ctx.Plan4NumberSequences.Add(Sequence(6));
                ctx.SaveChanges();
            }

            string cloud = P("idx-cloud.db");
            CopyDb(upgraded, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
            {
                ctx.Plan4NumberSequences.Add(Sequence(9));
                ctx.SaveChanges();
            }

            string merged = P("idx-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            using var ctx2 = Context(merged);
            Assert.Equal(9,
                Assert.Single(ctx2.Plan4NumberSequences).NextValue);
            Assert.True(IndexExists(merged,
                "UX_Plan4NumberSequences_Company_Scope_Year"));
        }

        [Fact]
        public void Merge_OwnersUnionNewTables_SoftLinksFollowRemap()
        {
            // جداول 54–60 العشرون بلا FK معلنة: جهازان
            // أضافا سلسلة كاملة بنفس المعرفات التالية،
            // فتُعاد ترقيم السحابية وتتبعها كل روابطها
            // الناعمة — لا رفض مجهول الهدف ولا إشارة لصف
            // الجهاز الآخر ولا فقد ولا ازدواج
            string ancestor = CreateDb("union-ancestor.db");
            SetDevice("11111111-1111-1111-1111-111111111111");
            SeedPlan4(ancestor, "أصل");
            long associationId;
            using (var ctx = Context(ancestor))
                associationId = ctx.Plan4OwnersAssociations.Single().Id;

            string local = P("union-local.db");
            CopyDb(ancestor, local);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var ctx = Context(local))
                AddOwnersChain(ctx, associationId, "محلي", 2026,
                    Plan4OwnersFundKind.Operating);

            string cloud = P("union-cloud.db");
            CopyDb(ancestor, cloud);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var ctx = Context(cloud))
                AddOwnersChain(ctx, associationId, "سحابي", 2027,
                    Plan4OwnersFundKind.Reserve);

            string merged = P("union-merged.db");
            MergeResult result = new ThreeWayMergeService()
                .Merge(ancestor, local, cloud, merged);

            Assert.True(result.IntegrityOk);
            Assert.Equal(0, result.ForeignKeyViolations);
            Assert.DoesNotContain(result.Conflicts,
                c => c.TableName.StartsWith(
                    "Plan4", StringComparison.Ordinal));

            using var m = Context(merged);
            // لا فقد ولا ازدواج في كل جدول من السلسلة
            Assert.Equal(3, m.Plan4OwnersVendors.Count());
            Assert.Equal(2, m.Plan4OwnersVendorContracts.Count());
            Assert.Equal(2, m.Plan4OwnersVendorInvoices.Count());
            Assert.Equal(3, m.Plan4OwnersBankAccounts.Count());
            Assert.Equal(2, m.Plan4OwnersBankStatementLines.Count());
            Assert.Equal(2, m.Plan4OwnersFundAccountLinks.Count());
            Assert.Equal(2, m.Plan4OwnersBudgets.Count());
            Assert.Equal(2, m.Plan4OwnersBudgetLines.Count());
            Assert.Equal(3, m.Plan4OwnersPeople.Count());
            Assert.Equal(2, m.Plan4OwnersUnitOwnerships.Count());
            Assert.Equal(3, m.Plan4OwnersFeePlans.Count());
            Assert.Equal(2, m.Plan4OwnersFeePlanVersions.Count());
            Assert.Equal(2, m.Plan4OwnersFeePlanComponents.Count());
            Assert.Equal(2, m.Plan4OwnersFeeCorrectionNotices.Count());
            Assert.Equal(4, m.Plan4OwnersClaims.Count());
            Assert.Equal(2, m.Plan4OwnersCollectionPolicies.Count());
            Assert.Equal(2, m.Plan4OwnersInstallmentPlans.Count());
            Assert.Equal(2, m.Plan4OwnersPeriodCloses.Count());
            Assert.Equal(4, m.Plan4OwnersFundOpeningRecords.Count());
            Assert.Equal(3, m.Plan4OwnersAssets.Count());
            Assert.Equal(2, m.Plan4OwnersMaintenancePlans.Count());
            Assert.Equal(2, m.Plan4OwnersManagementFeeBridges.Count());
            // مصروف الأصل + مصروفا الجسرين الإلحاقيان
            Assert.Equal(3, m.Plan4OwnersFundExpenses.Count());

            // روابط السحابي تشير لصفوف السحابي نفسها
            // بعد إعادة الترقيم، لا لصفوف المحلي
            var cloudVendor = m.Plan4OwnersVendors
                .Single(v => v.Name == "مورد سحابي");
            var cloudContract = m.Plan4OwnersVendorContracts
                .Single(c => c.Title == "عقد سحابي");
            var cloudInvoice = m.Plan4OwnersVendorInvoices
                .Single(i => i.InvoiceNumber == "INV-سحابي");
            Assert.Equal(cloudVendor.Id, cloudContract.VendorId);
            Assert.Equal(cloudVendor.Id, cloudInvoice.VendorId);
            Assert.Equal(cloudContract.Id, cloudInvoice.ContractId);

            var cloudBank = m.Plan4OwnersBankAccounts
                .Single(b => b.Name == "حساب سحابي");
            Assert.Equal(cloudBank.Id, m.Plan4OwnersBankStatementLines
                .Single(l => l.Description == "سطر سحابي")
                .BankAccountId);
            Assert.Contains(m.Plan4OwnersFundAccountLinks,
                l => l.BankAccountId == cloudBank.Id);

            var cloudBudget = m.Plan4OwnersBudgets
                .Single(b => b.Year == 2027);
            Assert.Equal(cloudBudget.Id, m.Plan4OwnersBudgetLines
                .Single(l => l.Category == "بند سحابي").BudgetId);

            var cloudUnit = m.Plan4OwnersUnits
                .Single(u => u.UnitCode == "U-سحابي");
            var cloudPerson = m.Plan4OwnersPeople
                .Single(p => p.FullName == "شخص سحابي");
            var cloudOwnership = m.Plan4OwnersUnitOwnerships
                .Single(o => o.DocumentReference == "سند سحابي");
            Assert.Equal(cloudUnit.Id, cloudOwnership.UnitId);
            Assert.Equal(cloudPerson.Id, cloudOwnership.PersonId);
            Assert.Equal(cloudUnit.Id, m.Plan4OwnersInstallmentPlans
                .Single(p => p.Title == "تقسيط سحابي").UnitId);

            var cloudFeePlan = m.Plan4OwnersFeePlans
                .Single(f => f.Title == "خطة سحابي");
            var cloudVersion = m.Plan4OwnersFeePlanVersions
                .Single(v => v.ResolutionReference == "قرار سحابي");
            Assert.Equal(cloudFeePlan.Id, cloudVersion.FeePlanId);
            Assert.Equal(cloudVersion.Id,
                m.Plan4OwnersFeePlanComponents
                    .Single(c => c.Title == "مكون سحابي")
                    .FeePlanVersionId);

            var cloudClaim = m.Plan4OwnersClaims
                .Single(c => c.ClaimId == "CLM-سحابي");
            var cloudApplied = m.Plan4OwnersClaims
                .Single(c => c.ClaimId == "CLM2-سحابي");
            var cloudNotice = m.Plan4OwnersFeeCorrectionNotices
                .Single(n => n.NoticeNumber == "N-سحابي");
            Assert.Equal(cloudClaim.Id, cloudNotice.ClaimRowId);
            Assert.Equal(cloudApplied.Id,
                cloudNotice.AppliedClaimRowId);
            Assert.Equal(cloudUnit.Id, cloudNotice.UnitId);
            Assert.Equal(cloudVersion.Id,
                cloudNotice.FeePlanVersionId);

            var cloudOpening = m.Plan4OwnersFundOpeningRecords
                .Single(r => r.MinutesReference == "محضر سحابي");
            var cloudOpening2 = m.Plan4OwnersFundOpeningRecords
                .Single(r => r.MinutesReference == "محضر2 سحابي");
            Assert.Equal(cloudOpening.Id,
                cloudOpening2.SupersedesRecordId);

            var cloudAsset = m.Plan4OwnersAssets
                .Single(a => a.Code == "AST-سحابي");
            Assert.Equal(cloudAsset.Id,
                m.Plan4OwnersMaintenancePlans
                    .Single(p => p.AssetName == "أصل سحابي")
                    .AssetId);

            var cloudExpense = m.Plan4OwnersFundExpenses
                .Single(e => e.Title == "أتعاب سحابي");
            var cloudBridge = m.Plan4OwnersManagementFeeBridges
                .Single(b => b.PeriodKey == "2027-01");
            Assert.Equal(cloudExpense.Id, cloudBridge.FundExpenseId);
            // معرّف ظلي رقمي الشكل لم يُعاد كتابته
            Assert.Equal("1", cloudBridge.ShadowEntryId);
        }

        /// <summary>
        /// سلسلة اتحاد كاملة من جداول 54–60 بلا FK:
        /// مفاتيح طبيعية مميزة باللاحقة حتى لا تتصادم
        /// فريدًا، والمعرفات العددية تتصادم عمدًا.
        /// صندوق سجل الافتتاح يختلف بين الجهازين لأن
        /// سلسلة الاستبدال لها جذر واحد لكل صندوق
        /// (UX_..._Root): جذران لنفس الصندوق تعارض
        /// طبيعي حقيقي لا سيناريو إعادة ترقيم.
        /// </summary>
        private static void AddOwnersChain(
            AppDbContext ctx, long associationId,
            string suffix, int year,
            Plan4OwnersFundKind openingFund)
        {
            var day = new DateOnly(year, 1, 15);
            Plan4OwnersEntity StampRow<T>(T row)
                where T : Plan4OwnersEntity
            {
                row.RowVersion = 1;
                row.CreatedAtUtc = Stamp;
                row.UpdatedAtUtc = Stamp;
                return row;
            }

            var unit = Unit(associationId, "U-" + suffix);
            ctx.Plan4OwnersUnits.Add(unit);
            var vendor = new Plan4OwnersVendor
            {
                AssociationId = associationId,
                Name = "مورد " + suffix,
                TaxId = "1",
                IsActive = true
            };
            ctx.Plan4OwnersVendors.Add(
                (Plan4OwnersVendor)StampRow(vendor));
            var bank = new Plan4OwnersBankAccount
            {
                AssociationId = associationId,
                Name = "حساب " + suffix,
                FundKind = Plan4OwnersFundKind.Operating,
                OpeningBalance = 100m,
                OpeningDate = day,
                IsActive = true
            };
            ctx.Plan4OwnersBankAccounts.Add(
                (Plan4OwnersBankAccount)StampRow(bank));
            var person = new Plan4OwnersPerson
            {
                AssociationId = associationId,
                FullName = "شخص " + suffix,
                IsActive = true
            };
            ctx.Plan4OwnersPeople.Add(
                (Plan4OwnersPerson)StampRow(person));
            var budget = new Plan4OwnersBudget
            {
                AssociationId = associationId,
                Year = year,
                Title = "ميزانية " + suffix
            };
            ctx.Plan4OwnersBudgets.Add(
                (Plan4OwnersBudget)StampRow(budget));
            var feePlan = new Plan4OwnersFeePlan
            {
                AssociationId = associationId,
                Title = "خطة " + suffix,
                FundKind = Plan4OwnersFundKind.Operating,
                IsActive = true
            };
            ctx.Plan4OwnersFeePlans.Add(
                (Plan4OwnersFeePlan)StampRow(feePlan));
            var asset = new Plan4OwnersAsset
            {
                AssociationId = associationId,
                Code = "AST-" + suffix,
                Name = "أصل " + suffix
            };
            ctx.Plan4OwnersAssets.Add(
                (Plan4OwnersAsset)StampRow(asset));
            ctx.SaveChanges();

            var contract = new Plan4OwnersVendorContract
            {
                AssociationId = associationId,
                VendorId = vendor.Id,
                Title = "عقد " + suffix,
                Category = "نظافة",
                FundKind = Plan4OwnersFundKind.Operating,
                TotalAmount = 1000m,
                StartDate = day
            };
            ctx.Plan4OwnersVendorContracts.Add(
                (Plan4OwnersVendorContract)StampRow(contract));
            var version = new Plan4OwnersFeePlanVersion
            {
                AssociationId = associationId,
                FeePlanId = feePlan.Id,
                VersionNumber = 1,
                EffectiveFrom = day,
                ResolutionReference = "قرار " + suffix
            };
            ctx.Plan4OwnersFeePlanVersions.Add(
                (Plan4OwnersFeePlanVersion)StampRow(version));
            var claim = new Plan4OwnersClaim
            {
                AssociationId = associationId,
                ClaimId = "CLM-" + suffix,
                UnitId = unit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "مطالبة " + suffix,
                Amount = 300m,
                DueDate = day,
                IssuedDate = day
            };
            ctx.Plan4OwnersClaims.Add(
                (Plan4OwnersClaim)StampRow(claim));
            var applied = new Plan4OwnersClaim
            {
                AssociationId = associationId,
                ClaimId = "CLM2-" + suffix,
                UnitId = unit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "تكميلية " + suffix,
                Amount = 50m,
                DueDate = day,
                IssuedDate = day
            };
            ctx.Plan4OwnersClaims.Add(
                (Plan4OwnersClaim)StampRow(applied));
            var opening = new Plan4OwnersFundOpeningRecord
            {
                AssociationId = associationId,
                FundKind = openingFund,
                Amount = 500m,
                OpeningDate = day,
                MinutesReference = "محضر " + suffix,
                MinutesDate = day,
                RecordedBy = "وهمي"
            };
            ctx.Plan4OwnersFundOpeningRecords.Add(
                (Plan4OwnersFundOpeningRecord)StampRow(opening));
            var expense = Expense(associationId, 150m,
                "أتعاب " + suffix);
            ctx.Plan4OwnersFundExpenses.Add(expense);
            ctx.SaveChanges();

            ctx.Plan4OwnersVendorInvoices.Add(
                (Plan4OwnersVendorInvoice)StampRow(
                    new Plan4OwnersVendorInvoice
                    {
                        AssociationId = associationId,
                        VendorId = vendor.Id,
                        ContractId = contract.Id,
                        InvoiceNumber = "INV-" + suffix,
                        Category = "نظافة",
                        FundKind =
                            Plan4OwnersFundKind.Operating,
                        Amount = 200m,
                        InvoiceDate = day,
                        DueDate = day
                    }));
            ctx.Plan4OwnersBankStatementLines.Add(
                (Plan4OwnersBankStatementLine)StampRow(
                    new Plan4OwnersBankStatementLine
                    {
                        AssociationId = associationId,
                        BankAccountId = bank.Id,
                        LineDate = day,
                        Description = "سطر " + suffix,
                        Amount = 200m
                    }));
            ctx.Plan4OwnersFundAccountLinks.Add(
                (Plan4OwnersFundAccountLink)StampRow(
                    new Plan4OwnersFundAccountLink
                    {
                        AssociationId = associationId,
                        FundKind =
                            Plan4OwnersFundKind.Operating,
                        BankAccountId = bank.Id,
                        IsPrimary = false,
                        FromDate = day
                    }));
            ctx.Plan4OwnersBudgetLines.Add(
                (Plan4OwnersBudgetLine)StampRow(
                    new Plan4OwnersBudgetLine
                    {
                        BudgetId = budget.Id,
                        AssociationId = associationId,
                        Category = "بند " + suffix,
                        FundKind =
                            Plan4OwnersFundKind.Operating,
                        PlannedAmount = 1000m
                    }));
            ctx.Plan4OwnersUnitOwnerships.Add(
                (Plan4OwnersUnitOwnership)StampRow(
                    new Plan4OwnersUnitOwnership
                    {
                        AssociationId = associationId,
                        UnitId = unit.Id,
                        PersonId = person.Id,
                        SharePercent = 100m,
                        FromDate = day,
                        DocumentType = "عقد",
                        DocumentReference = "سند " + suffix
                    }));
            ctx.Plan4OwnersFeePlanComponents.Add(
                (Plan4OwnersFeePlanComponent)StampRow(
                    new Plan4OwnersFeePlanComponent
                    {
                        AssociationId = associationId,
                        FeePlanVersionId = version.Id,
                        Title = "مكون " + suffix,
                        FundKind =
                            Plan4OwnersFundKind.Operating,
                        AmountPerPeriod = 100m
                    }));
            ctx.Plan4OwnersFeeCorrectionNotices.Add(
                (Plan4OwnersFeeCorrectionNotice)StampRow(
                    new Plan4OwnersFeeCorrectionNotice
                    {
                        AssociationId = associationId,
                        NoticeNumber = "N-" + suffix,
                        NoticeDate = day,
                        FeePlanVersionId = version.Id,
                        ClaimRowId = claim.Id,
                        UnitId = unit.Id,
                        Reason = "تصحيح وهمي",
                        OriginalAmount = 300m,
                        CorrectedAmount = 350m,
                        IssuedBy = "وهمي",
                        AppliedClaimRowId = applied.Id
                    }));
            ctx.Plan4OwnersCollectionPolicies.Add(
                (Plan4OwnersCollectionPolicy)StampRow(
                    new Plan4OwnersCollectionPolicy
                    {
                        AssociationId = associationId,
                        EffectiveFrom = day,
                        GraceDays = 5,
                        FirstReminderDays = 10
                    }));
            ctx.Plan4OwnersInstallmentPlans.Add(
                (Plan4OwnersInstallmentPlan)StampRow(
                    new Plan4OwnersInstallmentPlan
                    {
                        AssociationId = associationId,
                        UnitId = unit.Id,
                        Title = "تقسيط " + suffix,
                        TotalAmount = 600m,
                        InstallmentCount = 3,
                        FirstDueDate = day,
                        IntervalMonths = 1,
                        GraceDays = 5
                    }));
            ctx.Plan4OwnersPeriodCloses.Add(
                (Plan4OwnersPeriodClose)StampRow(
                    new Plan4OwnersPeriodClose
                    {
                        AssociationId = associationId,
                        Year = year,
                        Month = 1,
                        TotalCharged = 300m,
                        TotalCollected = 200m,
                        TotalExpenses = 150m,
                        FundBalance = 550m,
                        TotalArrears = 100m,
                        ClosedBy = "وهمي",
                        ClosedAtUtc = Stamp
                    }));
            ctx.Plan4OwnersFundOpeningRecords.Add(
                (Plan4OwnersFundOpeningRecord)StampRow(
                    new Plan4OwnersFundOpeningRecord
                    {
                        AssociationId = associationId,
                        FundKind = openingFund,
                        Amount = 550m,
                        OpeningDate = day,
                        MinutesReference = "محضر2 " + suffix,
                        MinutesDate = day,
                        RecordedBy = "وهمي",
                        SupersedesRecordId = opening.Id
                    }));
            var plan = Plan(associationId, "أصل " + suffix);
            plan.AssetId = asset.Id;
            ctx.Plan4OwnersMaintenancePlans.Add(plan);
            ctx.Plan4OwnersManagementFeeBridges.Add(
                new Plan4OwnersManagementFeeBridge
                {
                    AssociationId = associationId,
                    FundKind = Plan4OwnersFundKind.Operating,
                    PeriodKey = year + "-01",
                    Amount = 150m,
                    BridgeDate = day,
                    ShadowEntryId = "1",
                    SourceRef = "bridge-" + suffix,
                    FundExpenseId = expense.Id,
                    CreatedAtUtc = Stamp
                });
            ctx.SaveChanges();
        }

        // ---------- بذر مساعد ----------

        private static Plan4OwnersUnit Unit(long associationId, string code) =>
            new()
            {
                AssociationId = associationId,
                UnitCode = code,
                VotingWeight = 1m,
                IsEligibleToVote = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        private static Plan4OwnersFundExpense Expense(
            long associationId, decimal amount, string title) =>
            new()
            {
                AssociationId = associationId,
                FundKind = Plan4OwnersFundKind.Operating,
                Amount = amount,
                ExpenseDate = new DateOnly(2026, 12, 28),
                Title = title,
                CreatedAtUtc = Stamp
            };

        private static Plan4OwnersMaintenancePlan Plan(
            long associationId, string asset) =>
            new()
            {
                AssociationId = associationId,
                AssetName = asset,
                TaskTitle = "صيانة " + asset,
                FrequencyUnit = Plan4OwnersMaintenanceFrequencyUnit.Months,
                IntervalCount = 1,
                AnchorDate = new DateOnly(2026, 12, 28),
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        private static Plan4CrmOpportunityEntity Opportunity(
            string id, string title) =>
            new()
            {
                CompanyId = 1,
                OpportunityId = id,
                ClientName = "عميل " + title,
                Title = title,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        private static GlAccountEntity Account(string code, string name) =>
            new()
            {
                CompanyId = 1,
                Code = code,
                NameAr = name,
                AccountType = Plan4GlAccountType.Asset,
                IsPostable = true,
                IsActive = true,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        /// <summary>
        /// مطالبة وإيصال برقم R-5 وتخصيصه على جهاز واحد:
        /// الرقم والتسلسل متماثلان بين الجهازين عمدًا
        /// والمبلغ والمطالبة مختلفان.
        /// </summary>
        private static void AddReceiptWithClaim(
            AppDbContext ctx, long associationId, long unitId,
            string suffix, decimal amount)
        {
            var claim = new Plan4OwnersClaim
            {
                AssociationId = associationId,
                ClaimId = "CLM-" + suffix,
                UnitId = unitId,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "مطالبة " + suffix,
                Amount = amount,
                DueDate = new DateOnly(2026, 12, 28),
                IssuedDate = new DateOnly(2026, 12, 28),
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };
            ctx.Plan4OwnersClaims.Add(claim);
            var receipt = new Plan4OwnersReceipt
            {
                AssociationId = associationId,
                Number = "R-5",
                Sequence = 5,
                ReceiptYear = 2026,
                UnitId = unitId,
                Amount = amount,
                ReceiptDate = new DateOnly(2026, 12, 28),
                AdvanceFundKind = Plan4OwnersFundKind.Operating,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };
            ctx.Plan4OwnersReceipts.Add(receipt);
            ctx.SaveChanges();
            ctx.Plan4OwnersReceiptAllocations.Add(
                new Plan4OwnersReceiptAllocation
                {
                    ReceiptId = receipt.Id,
                    ClaimId = claim.Id,
                    Amount = amount,
                    Source = Plan4OwnersAllocationSource.ReceiptCash,
                    AllocationDate = new DateOnly(2026, 12, 28),
                    IsReversed = false
                });
            ctx.SaveChanges();
        }

        private static Plan4NumberSequenceEntity Sequence(long next) =>
            new()
            {
                CompanyId = 1,
                Scope = "owners-receipt",
                SequenceYear = 2026,
                NextValue = next,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        private static Plan4CrmOfferEntity Offer(
            string offerId, string? number) =>
            new()
            {
                CompanyId = 1,
                OfferId = offerId,
                Number = number,
                ClientName = "عميل " + offerId,
                Status = 0,
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        private static Plan4SiteControlItemEntity SiteItem(string title) =>
            new()
            {
                Id = Guid.NewGuid(),
                CompanyId = 1,
                Code = "RFI-1",
                Kind = 0,
                ProjectRef = "P1",
                Title = title,
                Responsible = "مسؤول وهمي",
                Verifier = "محقق وهمي",
                DueDate = new DateOnly(2026, 12, 28),
                RowVersion = 1,
                CreatedAtUtc = Stamp,
                UpdatedAtUtc = Stamp
            };

        private static Plan4SiteControlEvidenceEntity Evidence(
            Guid itemId, int number, string reference) =>
            new()
            {
                Id = Guid.NewGuid(),
                ItemId = itemId,
                EvidenceNumber = number,
                Kind = 0,
                Reference = reference,
                AddedBy = "وهمي",
                AddedAtUtc = Stamp
            };

        private static void ExecuteSql(string path, string sql)
        {
            SqliteConnection.ClearAllPools();
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static string TableSql(string path, string table)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "SELECT sql FROM sqlite_master " +
                "WHERE type = 'table' AND name = @name";
            cmd.Parameters.AddWithValue("@name", table);
            return cmd.ExecuteScalar() as string ?? string.Empty;
        }

        private static bool IndexExists(string path, string index)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "SELECT COUNT(*) FROM sqlite_master " +
                "WHERE type = 'index' AND name = @name";
            cmd.Parameters.AddWithValue("@name", index);
            return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        }
    }
}
