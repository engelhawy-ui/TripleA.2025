using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    [Collection("PermissionService")]
    public class ThreeWayMergeTests : IDisposable
    {
        private readonly string _testDir;
        private readonly string _ancestorPath;
        private readonly string _localPath;
        private readonly string _remotePath;
        private readonly string _mergedPath;
        private readonly string _merged1Path;

        public ThreeWayMergeTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "TripleA_Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);

            _ancestorPath = Path.Combine(_testDir, "ancestor.db");
            _localPath = Path.Combine(_testDir, "local.db");
            _remotePath = Path.Combine(_testDir, "remote.db");
            _mergedPath = Path.Combine(_testDir, "merged.db");
            _merged1Path = Path.Combine(_testDir, "merged1.db");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_testDir))
            {
                try
                {
                    Directory.Delete(_testDir, true);
                }
                catch
                {
                    // تجاهل خطأ الحذف
                }
            }
        }

        private static void SetDevice(string id)
        {
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable, id);
            DeviceAuditIdentity.ResetCacheForTests();
        }

        private void CreateDb(string dbPath)
        {
            using var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={dbPath}").Options);
            ctx.Database.Migrate();
        }

        private static void CopyDb(string from, string to)
        {
            SqliteConnection.ClearAllPools();
            File.Copy(from, to, true);
        }

        [Fact]
        public void Test_AdditionOnBothSides_ShouldMergeBoth()
        {
            // Arrange: إنشاء الأصل مع بيانات
            CreateDb(_ancestorPath);
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "TEST001",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
            }

            // Act: إضافة بيانات مختلفة على الجانبين
            CopyDb(_ancestorPath, _localPath);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                localCtx.Clients.Add(new Client
                {
                    ClientCode = "LOCAL001",
                    OwnerName = "عميل محلي",
                    PhoneNumber = "01111111111"
                });
                localCtx.SaveChanges();
            }

            CopyDb(_ancestorPath, _remotePath);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var remoteCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_remotePath}").Options))
            {
                remoteCtx.Clients.Add(new Client
                {
                    ClientCode = "CLOUD001",
                    OwnerName = "عميل سحابي",
                    PhoneNumber = "02222222222"
                });
                remoteCtx.SaveChanges();
            }

            // Act: دمج ثلاثي
            var mergeService = new ThreeWayMergeService();
            var result = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من نجاح الدمج
            Assert.True(result.IntegrityOk);
            Assert.True(result.LocalAdds >= 1);
            Assert.True(result.CloudAdds >= 1);

            using (var mergedCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_mergedPath}").Options))
            {
                var clients = mergedCtx.Clients.ToList();
                Assert.Equal(3, clients.Count);
                Assert.Contains(clients, c => c.OwnerName == "عميل تجريبي");
                Assert.Contains(clients, c => c.OwnerName == "عميل محلي");
                Assert.Contains(clients, c => c.OwnerName == "عميل سحابي");
            }
        }

        [Fact]
        public void Test_DeleteVsModify_ShouldCreateConflict()
        {
            // Arrange: إنشاء الأصل مع عميل
            int clientId;
            CreateDb(_ancestorPath);
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "DELETE001",
                    OwnerName = "عميل للحذف",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
                clientId = client.ID;
            }

            // Act: حذف على الجانب المحلي وتعديل على الجانب السحابي
            CopyDb(_ancestorPath, _localPath);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                var client = localCtx.Clients.Find(clientId);
                if (client != null)
                {
                    localCtx.Clients.Remove(client);
                }
                localCtx.SaveChanges();
            }

            CopyDb(_ancestorPath, _remotePath);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var remoteCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_remotePath}").Options))
            {
                var client = remoteCtx.Clients.Find(clientId);
                if (client != null)
                {
                    client.OwnerName = "عميل معدل";
                }
                remoteCtx.SaveChanges();
            }

            // Act: دمج ثلاثي
            var mergeService = new ThreeWayMergeService();
            var result = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من وجود تعارض
            Assert.True(result.IntegrityOk);
            Assert.True(result.Conflicts.Any(c => c.FieldName == ThreeWayMergeService.RowConflictFieldName));

            using (var mergedCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_mergedPath}").Options))
            {
                var clients = mergedCtx.Clients.ToList();
                // الصف يبقى مع تعارض
                Assert.True(clients.Any(c => c.ID == clientId));
            }
        }

        [Fact]
        public void Test_IdCollision_ShouldRemapForeignKeys()
        {
            // Arrange: إنشاء الأصل مع عميل ومعاملة
            CreateDb(_ancestorPath);
            int clientId;
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "COLLISION001",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
                clientId = client.ID;

                var transaction = new Transaction
                {
                    ClientId = clientId,
                    PaymentCode = "PAY001",
                    Item = "معاملة تجريبية",
                    Amount = 100000,
                    Date = DateTime.Now,
                    Type = TransactionType.Income
                };
                ancestorCtx.Transactions.Add(transaction);
                ancestorCtx.SaveChanges();
            }

            // Act: إضافة عميل ومعاملة على الجانبين (سيحدث تصادم معرفات)
            CopyDb(_ancestorPath, _localPath);
            int localClientId;
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "LOCAL001",
                    OwnerName = "عميل محلي",
                    PhoneNumber = "01111111111"
                };
                localCtx.Clients.Add(client);
                localCtx.SaveChanges();
                localClientId = client.ID;

                var transaction = new Transaction
                {
                    ClientId = localClientId,
                    PaymentCode = "LOCAL_PAY001",
                    Item = "معاملة محلية",
                    Amount = 200000,
                    Date = DateTime.Now,
                    Type = TransactionType.Income
                };
                localCtx.Transactions.Add(transaction);
                localCtx.SaveChanges();
            }

            CopyDb(_ancestorPath, _remotePath);
            int remoteClientId;
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var remoteCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_remotePath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "CLOUD001",
                    OwnerName = "عميل سحابي",
                    PhoneNumber = "02222222222"
                };
                remoteCtx.Clients.Add(client);
                remoteCtx.SaveChanges();
                remoteClientId = client.ID;

                var transaction = new Transaction
                {
                    ClientId = remoteClientId,
                    PaymentCode = "CLOUD_PAY001",
                    Item = "معاملة سحابية",
                    Amount = 300000,
                    Date = DateTime.Now,
                    Type = TransactionType.Income
                };
                remoteCtx.Transactions.Add(transaction);
                remoteCtx.SaveChanges();
            }

            // Act: دمج ثلاثي
            var mergeService = new ThreeWayMergeService();
            var result = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من إعادة ترقيم المفاتيح الخارجية
            Assert.True(result.IntegrityOk);
            Assert.True(result.AddsRemapped > 0);

            using (var mergedCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_mergedPath}").Options))
            {
                var clients = mergedCtx.Clients.ToList();
                var transactions = mergedCtx.Transactions.ToList();

                // التحقق من عدم وجود تكرار معرفات
                var clientIds = clients.Select(c => c.ID).ToList();
                Assert.Equal(clientIds.Count, clientIds.Distinct().Count());

                // التحقق من أن المعاملات مربوطة بالعملاء الصحيحة بالاسم
                var localClient = clients.Single(c => c.OwnerName == "عميل محلي");
                var cloudClient = clients.Single(c => c.OwnerName == "عميل سحابي");
                Assert.Equal(localClient.ID, transactions.Single(t => t.PaymentCode == "LOCAL_PAY001").ClientId);
                Assert.Equal(cloudClient.ID, transactions.Single(t => t.PaymentCode == "CLOUD_PAY001").ClientId);
            }
        }

        [Fact]
        public void Test_FieldConflict_ShouldCreateConflict()
        {
            // Arrange: إنشاء الأصل مع عميل
            int clientId;
            CreateDb(_ancestorPath);
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "CONFLICT001",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
                clientId = client.ID;
            }

            // Act: تعديل نفس الحقل بقيمتين مختلفتين
            CopyDb(_ancestorPath, _localPath);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                var client = localCtx.Clients.Find(clientId);
                if (client != null)
                {
                    client.OwnerName = "عميل محلي";
                }
                localCtx.SaveChanges();
            }

            CopyDb(_ancestorPath, _remotePath);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var remoteCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_remotePath}").Options))
            {
                var client = remoteCtx.Clients.Find(clientId);
                if (client != null)
                {
                    client.OwnerName = "عميل سحابي";
                }
                remoteCtx.SaveChanges();
            }

            // Act: دمج ثلاثي
            var mergeService = new ThreeWayMergeService();
            var result = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من وجود تعارض حقل واستخدام قيمة الأصل
            Assert.True(result.IntegrityOk);
            Assert.Contains(result.Conflicts, c => c.FieldName == "OwnerName" && c.TableName == "Clients");

            using (var mergedCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_mergedPath}").Options))
            {
                var client = mergedCtx.Clients.Find(clientId);
                Assert.NotNull(client);
                Assert.Equal("عميل تجريبي", client.OwnerName); // سياسة المحرك: تفضل قيمة الأصل
            }

            var conflict = result.Conflicts.Single(c => c.TableName == "Clients" && c.FieldName == "OwnerName");
            Assert.Equal("عميل محلي", conflict.LocalValue);
            Assert.Equal("عميل سحابي", conflict.CloudValue);
        }

        [Fact]
        public void Test_ModifyOneSide_ShouldAccept()
        {
            // Arrange: إنشاء الأصل مع عميل
            int clientId;
            CreateDb(_ancestorPath);
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "MODIFY001",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
                clientId = client.ID;
            }

            // Act: تعديل من جانب واحد فقط
            CopyDb(_ancestorPath, _localPath);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                var client = localCtx.Clients.Find(clientId);
                if (client != null)
                {
                    client.OwnerName = "عميل معدل";
                }
                localCtx.SaveChanges();
            }

            // الجانب السحابي بدون تغيير
            CopyDb(_ancestorPath, _remotePath);

            // Act: دمج ثلاثي
            var mergeService = new ThreeWayMergeService();
            var result = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من قبول التعديل بدون تعارض
            Assert.True(result.IntegrityOk);
            Assert.Empty(result.Conflicts);

            using (var mergedCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_mergedPath}").Options))
            {
                var client = mergedCtx.Clients.Find(clientId);
                Assert.NotNull(client);
                Assert.Equal("عميل معدل", client.OwnerName);
            }
        }

        [Fact]
        public void Test_DeleteOneSide_ShouldRemove()
        {
            // Arrange: إنشاء الأصل مع عميل
            int clientId;
            CreateDb(_ancestorPath);
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "DELETE001",
                    OwnerName = "عميل للحذف",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
                clientId = client.ID;
            }

            // Act: حذف من جانب واحد فقط
            CopyDb(_ancestorPath, _localPath);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                var client = localCtx.Clients.Find(clientId);
                if (client != null)
                {
                    localCtx.Clients.Remove(client);
                }
                localCtx.SaveChanges();
            }

            // الجانب السحابي بدون تغيير
            CopyDb(_ancestorPath, _remotePath);

            // Act: دمج ثلاثي
            var mergeService = new ThreeWayMergeService();
            var result = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من الحذف النظيف
            Assert.True(result.IntegrityOk);
            Assert.Empty(result.Conflicts);
            Assert.Equal(1, result.RowsDeleted);

            using (var mergedCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_mergedPath}").Options))
            {
                var client = mergedCtx.Clients.Find(clientId);
                Assert.Null(client);
            }
        }

        [Fact]
        public void Test_IdempotentMerge_ShouldProduceSameResult()
        {
            // Arrange: إنشاء الأصل مع بيانات
            CreateDb(_ancestorPath);
            SetDevice("11111111-1111-1111-1111-111111111111");
            using (var ancestorCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_ancestorPath}").Options))
            {
                var client = new Client
                {
                    ClientCode = "IDEMPOTENT001",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                ancestorCtx.Clients.Add(client);
                ancestorCtx.SaveChanges();
            }

            // Act: إضافة بيانات على الجانبين
            CopyDb(_ancestorPath, _localPath);
            SetDevice("22222222-2222-2222-2222-222222222222");
            using (var localCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_localPath}").Options))
            {
                localCtx.Clients.Add(new Client
                {
                    ClientCode = "LOCAL001",
                    OwnerName = "عميل محلي",
                    PhoneNumber = "01111111111"
                });
                localCtx.SaveChanges();
            }

            CopyDb(_ancestorPath, _remotePath);
            SetDevice("33333333-3333-3333-3333-333333333333");
            using (var remoteCtx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_remotePath}").Options))
            {
                remoteCtx.Clients.Add(new Client
                {
                    ClientCode = "CLOUD001",
                    OwnerName = "عميل سحابي",
                    PhoneNumber = "02222222222"
                });
                remoteCtx.SaveChanges();
            }

            // Act: دمج ثلاثي مرتين إلى ملفات مختلفة
            var mergeService = new ThreeWayMergeService();
            var result1 = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _merged1Path);
            var result2 = mergeService.Merge(_ancestorPath, _localPath, _remotePath, _mergedPath);

            // Assert: التحقق من نفس النتائج
            Assert.Equal(result1.LocalAdds, result2.LocalAdds);
            Assert.Equal(result1.CloudAdds, result2.CloudAdds);
            Assert.Equal(result1.RowsWritten, result2.RowsWritten);
            Assert.Equal(result1.Conflicts.Count, result2.Conflicts.Count);

            // التحقق من نفس محتوى الجداول
            using (var mergedCtx1 = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_merged1Path}").Options))
            {
                var clients1 = mergedCtx1.Clients.OrderBy(c => c.ClientCode).ToList();
                using (var mergedCtx2 = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={_mergedPath}").Options))
                {
                    var clients2 = mergedCtx2.Clients.OrderBy(c => c.ClientCode).ToList();
                    Assert.Equal(clients1.Count, clients2.Count);
                    for (int i = 0; i < clients1.Count; i++)
                    {
                        Assert.Equal(clients1[i].ClientCode, clients2[i].ClientCode);
                        Assert.Equal(clients1[i].OwnerName, clients2[i].OwnerName);
                    }
                }
            }
        }
    }
}
