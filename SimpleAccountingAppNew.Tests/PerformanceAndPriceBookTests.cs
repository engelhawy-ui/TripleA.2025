using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بندا 20 و21: سجل مدوّر واحد، مسار قاعدة مخصص مفقود صريح،
    /// تجميعات/إسقاطات SQL، دفتر أسعار يغذي الفواتير في الاتجاهين،
    /// قوالب تقارير محفوظة، وانتقال دفتر الأسعار مع النسخة الشاملة.
    /// كل البيانات اصطناعية مؤقتة — لا قاعدة ولا Drive حقيقيان.
    /// </summary>
    // نفس مجموعة PermissionService (DisableParallelization): اختبارات
    // هنا تبدّل جلسة CurrentUser الثابتة، وتوازيها مع أصناف تبدّلها
    // أيضًا كان يقلب دور العارض أثناء التأكيد أو يورّثه للحفظ التالي.
    [Collection("PermissionService")]
    public class PerformanceAndPriceBookTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-perf-price-" + Guid.NewGuid().ToString("N"));

        public PerformanceAndPriceBookTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(params string[] parts) =>
            Path.Combine(new[] { _dir }.Concat(parts).ToArray());

        private AppDbContext NewContext(string name = "synthetic.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={P(name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private static IDisposable AsUser(UserRole? role)
        {
            var previous = CurrentUser.LoggedInUser;
            CurrentUser.LoggedInUser = role.HasValue
                ? new User { Id = 99, Username = "test", Role = role.Value }
                : null;
            return new RestoreUser(previous);
        }

        private sealed class RestoreUser : IDisposable
        {
            private readonly User? _previous;
            public RestoreUser(User? previous) => _previous = previous;
            public void Dispose() => CurrentUser.LoggedInUser = _previous;
        }

        // ─────────────── بند 20: سجل واحد مدوّر ───────────────

        [Fact]
        public void RotatingLog_RotatesAndDeletesOldest()
        {
            string path = P("logs", "app.log");
            var log = new RotatingLogService(path, maxBytes: 1024, keepArchives: 2);

            for (int i = 0; i < 40; i++)
                log.Info("Test", $"سطر رقم {i} " + new string('x', 80));

            Assert.True(File.Exists(path));
            Assert.True(File.Exists(log.ArchivePath(1)));
            Assert.True(File.Exists(log.ArchivePath(2)));
            Assert.False(File.Exists(log.ArchivePath(3)));
            Assert.True(new FileInfo(path).Length <= 1024 + 300);
            string active = File.ReadAllText(path);
            Assert.Contains("[INFO] [Test]", active);
            Assert.Contains("سطر رقم 39", active);
        }

        [Fact]
        public void RotatingLog_FormatIncludesExceptionAndNeverThrows()
        {
            string text = RotatingLogService.Format(
                "ERROR", "Sync", "فشل", new InvalidOperationException("سبب"),
                new DateTime(2026, 12, 15, 10, 30, 0));
            Assert.StartsWith("[2026-12-15 10:30:00] [ERROR] [Sync] فشل", text);
            Assert.Contains("System.InvalidOperationException", text);
            Assert.Contains("سبب", text);

            // مسار مستحيل (ملف مكان مجلد): الكتابة تبتلع ولا ترمي
            string blocker = P("blocker");
            File.WriteAllText(blocker, "x");
            var log = new RotatingLogService(Path.Combine(blocker, "app.log"));
            log.Error("Test", "لن يُكتب");
        }

        // ─────────────── بند 20: مسار مخصص مفقود ───────────────

        [Theory]
        [InlineData(true, "D:/data/database.db", "C:/app/database.db", false, true)]
        [InlineData(true, "D:/data/database.db", "C:/app/database.db", true, false)]
        [InlineData(false, "D:/data/database.db", "C:/app/database.db", false, false)]
        [InlineData(true, "C:/app/database.db", "C:/app/database.db", false, false)]
        [InlineData(true, "", "C:/app/database.db", false, false)]
        [InlineData(true, null, "C:/app/database.db", false, false)]
        public void MissingCustomDatabase_Detection(
            bool allow, string? configured, string fallback, bool exists, bool expected)
        {
            Assert.Equal(expected, DataMigration.IsMissingCustomDatabasePath(
                allow, configured, fallback, exists));
        }

        [Fact]
        public void MissingCustomDatabase_MessageNamesPathAndNoSilentFallback()
        {
            string message = DataMigration.BuildMissingCustomDatabaseMessage(
                @"D:\TripleA\database.db");
            Assert.Contains(@"D:\TripleA\database.db", message);
            Assert.Contains("لم يُنشئ البرنامج قاعدة فارغة", message);
            Assert.Contains("لم يستخدم مسارًا آخر", message);

            var ex = new MissingCustomDatabaseException(@"D:\TripleA\database.db");
            Assert.Equal(@"D:\TripleA\database.db", ex.CustomPath);
        }

        // ─────────────── بند 20: تجميعات وإسقاطات SQL ───────────────

        [Fact]
        public void TreasurySqlBalance_MatchesInMemoryDefinition()
        {
            using var context = NewContext();
            var rows = new[]
            {
                new TreasuryTransaction { Type = TransactionType.Income, Date = DateTime.Today, Amount = 1000m, FromAccount = "عميل", ToAccount = "كاش" },
                new TreasuryTransaction { Type = TransactionType.TreasuryTransfer, Date = DateTime.Today, Amount = 300m, FromAccount = "كاش", ToAccount = "حساب بنكي" },
                new TreasuryTransaction { Type = TransactionType.Expense, Date = DateTime.Today, Amount = 200m, FromAccount = "عهدة إسلام", ToAccount = "مورد" },
                new TreasuryTransaction { Type = TransactionType.Income, Date = DateTime.Today, Amount = 500m, FromAccount = "كاش", ToAccount = "عهدة إسلام" },
                new TreasuryTransaction { Type = TransactionType.SupervisionFeeAccrual, Date = DateTime.Today, Amount = 999m, FromAccount = "عميل", ToAccount = "كاش" },
                new TreasuryTransaction { Type = TransactionType.Expense, Date = DateTime.Today, Amount = 50m, FromAccount = null, ToAccount = "خارجي" },
                new TreasuryTransaction { Type = TransactionType.Income, Date = DateTime.Today, Amount = 70.25m, FromAccount = "عميل", ToAccount = "محفظة" },
            };
            context.TreasuryTransactions.AddRange(rows);
            context.SaveChanges();

            decimal inMemory = TreasuryBalanceService.GetOfficialBalance(
                context.TreasuryTransactions.AsNoTracking().ToList());
            decimal sql = TreasuryBalanceService.GetOfficialBalance(
                context.TreasuryTransactions.AsNoTracking());
            Assert.Equal(inMemory, sql);
            Assert.Equal(1000m - 200m + 70.25m, sql);
        }

        [Fact]
        public void Notifications_BulkUpdateDelete_AndPermissionGuard()
        {
            using var context = NewContext();
            context.Notifications.AddRange(
                new Notification { Title = "أ", Message = "م", Type = NotificationType.General, IsRead = false },
                new Notification { Title = "ب", Message = "م", Type = NotificationType.General, IsRead = false },
                new Notification { Title = "ج", Message = "م", Type = NotificationType.TransactionDelayed, IsRead = true });
            context.SaveChanges();
            var service = new NotificationService(context);

            // عارض مسجل: التحديد كمقروء والحذف مرفوضان صراحة
            using (AsUser(UserRole.Viewer))
            {
                Assert.Throws<PermissionDeniedException>(() => service.MarkAllAsRead());
                Assert.Throws<PermissionDeniedException>(() => service.DeleteAllRead());
                Assert.Throws<PermissionDeniedException>(() => service.DeleteAllAutoNotifications());
            }
            Assert.Equal(2, context.Notifications.Count(n => !n.IsRead));

            service.MarkAllAsRead();
            Assert.Equal(0, context.Notifications.Count(n => !n.IsRead));
            Assert.Equal(3, context.Notifications.Count(n => n.ReadAt.HasValue));

            service.DeleteAllRead();
            Assert.Equal(0, context.Notifications.Count());
        }

        [Fact]
        public async Task SiteProjects_StatisticsSearchAndProjection()
        {
            using var context = NewContext();
            var client = new Client { ClientCode = "C-1", OwnerName = "عميل تجريبي" };
            var type = new SiteProjectType { TypeName = "سكني" };
            context.AddRange(client, type);
            context.SaveChanges();

            SiteProject Project(string code, string name, string status,
                bool archived = false, DateTime? plannedEnd = null) => new()
            {
                ProjectCode = code,
                ProjectName = name,
                ClientId = client.ID,
                ProjectTypeId = type.Id,
                SiteAddress = "عنوان تجريبي",
                Status = status,
                IsArchived = archived,
                PlannedEndDate = plannedEnd,
                CreatedAt = DateTime.UtcNow
            };

            var active = Project("PRJ001", "مشروع ألفا", "لم تبدأ",
                plannedEnd: DateTime.UtcNow.AddDays(-5));
            var done = Project("PRJ002", "مشروع بيتا", "مكتملة",
                plannedEnd: DateTime.UtcNow.AddDays(-5));
            var archived = Project("PRJ003", "مشروع مؤرشف", "قيد التنفيذ", archived: true);
            context.SiteProjects.AddRange(active, done, archived);
            context.SaveChanges();
            context.SiteProjectStages.AddRange(
                new SiteProjectStage { ProjectId = active.Id, StageName = "حفر", Status = "مكتملة" },
                new SiteProjectStage { ProjectId = active.Id, StageName = "خرسانة", Status = "قيد التنفيذ" });
            context.SaveChanges();

            var service = new SiteProjectService(context);
            var stats = await service.GetProjectStatisticsAsync();
            Assert.Equal(2, stats["Total"]);
            Assert.Equal(1, stats["Delayed"]);

            var found = await service.SearchProjectsAsync("ألفا");
            var project = Assert.Single(found);
            Assert.Equal("قيد التنفيذ", project.Status); // مشتقة من المراحل
            Assert.Empty(project.Stages);               // إسقاط بلا مراحل
            Assert.Empty(project.Attachments);
            Assert.Equal("عميل تجريبي", project.Client.OwnerName);

            var archivedList = await service.GetArchivedProjectsAsync();
            Assert.Single(archivedList);
            Assert.Equal("PRJ003", archivedList[0].ProjectCode);
        }

        [Theory]
        [InlineData(0, 0, 0, 0, "قيد التنفيذ", "قيد التنفيذ")]
        [InlineData(3, 1, 1, 1, "لم تبدأ", "قيد التنفيذ")]
        [InlineData(3, 0, 1, 2, "لم تبدأ", "متوقفة")]
        [InlineData(3, 0, 0, 3, "لم تبدأ", "مكتملة")]
        // بعض المراحل مكتمل = بدأ العمل، لا «لم تبدأ» رغم التقدم
        [InlineData(3, 0, 0, 1, "لم تبدأ", "قيد التنفيذ")]
        [InlineData(8, 0, 0, 7, "لم تبدأ", "قيد التنفيذ")]
        [InlineData(3, 0, 0, 0, "لم تبدأ", "لم تبدأ")]
        public void DeriveDisplayStatus_Precedence(
            int total, int inProgress, int stopped, int completed,
            string stored, string expected)
        {
            Assert.Equal(expected, SiteProjectService.DeriveDisplayStatus(
                total, inProgress, stopped, completed, stored));
        }

        // ─────────────── بند 21: دفتر أسعار ⇄ فواتير ───────────────

        private static PriceBookService.PriceBookItem Book(
            string key, string name, string unit, double price, bool seed = false) => new()
        {
            Key = key, NameAr = name, UnitAr = unit,
            LastPrice = price, IsSeed = seed,
            UpdatedAt = seed ? default : new DateTime(2026, 12, 1)
        };

        [Fact]
        public void PriceMatch_ArabicNormalizationAndUnitGuard()
        {
            var book = new[]
            {
                Book("rebar_kg", "حديد تسليح", "كجم", 55),
                Book("cement_bag", "أسمنت", "شيكارة", 320),
            };

            // تشكيل/ة-ه/احتواء عبارة كاملة + وحدة مرادفة
            Assert.Equal("rebar_kg", PriceBookInvoiceLogic.Match(
                book, "حَدِيد تسليح عز", null, "كيلو")?.Key);
            Assert.Equal("cement_bag", PriceBookInvoiceLogic.Match(
                book, "اسمنت بورتلاندي", null, "شكارة")?.Key);
            // اختلاف وحدة صريح يمنع: سعر الكجم لا يُقترح للطن
            Assert.Null(PriceBookInvoiceLogic.Match(
                book, "حديد تسليح", null, "طن"));
            // لا مطابقة واثقة
            Assert.Null(PriceBookInvoiceLogic.Match(book, "رمل", null, "م3"));
            Assert.False(PriceBookInvoiceLogic.UnitsCompatible("طن", "كجم"));
            Assert.True(PriceBookInvoiceLogic.UnitsCompatible(null, "كجم"));
            Assert.True(PriceBookInvoiceLogic.UnitsCompatible("متر مكعب", "م³"));
        }

        [Fact]
        public void PriceMatch_TieMeansNoSuggestion()
        {
            var book = new[]
            {
                Book("a", "أسمنت", "شيكارة", 320),
                Book("b", "اسمنت", "شيكارة", 330),
            };
            Assert.Null(PriceBookInvoiceLogic.Match(book, "أسمنت", null, "شيكارة"));
        }

        [Fact]
        public void BuildUpdateSuggestions_SeedSamePriceAndLastItemWins()
        {
            var book = new[]
            {
                Book("cement_bag", "أسمنت", "شيكارة", 320, seed: true),
                Book("rebar_kg", "حديد تسليح", "كجم", 55),
            };
            var candidates = new[]
            {
                new InvoicePriceCandidate(1, "INV-1", DateTime.Today, "مورد",
                    "أسمنت", null, "شيكارة", 320m),       // بذرة بنفس السعر: تأكيد
                new InvoicePriceCandidate(1, "INV-1", DateTime.Today, "مورد",
                    "حديد تسليح", null, "كجم", 57m),
                new InvoicePriceCandidate(1, "INV-1", DateTime.Today, "مورد",
                    "حديد تسليح", null, "كجم", 58m),       // آخر بند يفوز
                new InvoicePriceCandidate(1, "INV-1", DateTime.Today, "مورد",
                    "رمل", null, "م3", 0m),                // سعر صفر يُهمل
            };
            var suggestions = PriceBookInvoiceLogic.BuildUpdateSuggestions(book, candidates);
            Assert.Equal(2, suggestions.Count);
            Assert.Contains(suggestions, s => s.Key == "cement_bag" && s.CurrentIsSeed);
            Assert.Equal(58m, suggestions.Single(s => s.Key == "rebar_kg").InvoicePrice);

            // سعر مؤكد نفسه: لا اقتراح
            var confirmed = new[] { Book("cement_bag", "أسمنت", "شيكارة", 320) };
            Assert.Empty(PriceBookInvoiceLogic.BuildUpdateSuggestions(confirmed,
                new[] { candidates[0] }));
        }

        [Fact]
        public void LastMatchingInvoice_NewestWinsWithoutAttachments()
        {
            using var context = NewContext();
            var supplier = new SupplierOrContractor { Name = "مورد تجريبي", Type = "مورد" };
            context.SuppliersOrContractors.Add(supplier);
            context.SaveChanges();

            PurchaseInvoice Invoice(string number, DateTime date, decimal price, string unit) => new()
            {
                InvoiceNumber = number,
                InvoiceDate = date,
                SupplierOrContractorId = supplier.ID,
                TotalAmount = price,
                AttachmentData = new byte[] { 1, 2, 3 },
                AttachmentFilename = "invoice.jpg",
                Items = new List<PurchaseInvoiceItem>
                {
                    new()
                    {
                        GeneralItem = "أسمنت",
                        ItemDescription = "أسمنت بورتلاندي",
                        Unit = unit,
                        Quantity = 1m,
                        UnitPrice = price
                    }
                }
            };

            context.PurchaseInvoices.AddRange(
                Invoice("INV-OLD", new DateTime(2026, 11, 1), 300m, "شيكارة"),
                Invoice("INV-NEW", new DateTime(2026, 12, 10), 345m, "شكارة"),
                Invoice("INV-TON", new DateTime(2026, 12, 12), 9000m, "طن"));
            context.SaveChanges();

            var bookItem = Book("cement_bag", "أسمنت", "شيكارة", 320, seed: true);
            var suggestion = PriceBookInvoiceLogic.SuggestUpdateFromLastInvoice(
                context, bookItem);
            Assert.NotNull(suggestion);
            Assert.Equal("INV-NEW", suggestion!.InvoiceNumber);
            Assert.Equal(345m, suggestion.InvoicePrice);
            Assert.Equal("مورد تجريبي", suggestion.SupplierName);
        }

        [Fact]
        public void PriceBookSetPrice_ViewerCannotUpdate()
        {
            string path = P("price-book.json");
            var book = new PriceBookService(path, seedFromQuantitySettings: false);
            string key = book.GetAll()[0].Key;
            double before = book.GetPrice(key);

            using (AsUser(UserRole.Viewer))
                Assert.False(book.SetPrice(key, before + 100));

            var reread = new PriceBookService(path, seedFromQuantitySettings: false);
            Assert.Equal(before, reread.GetPrice(key));
        }

        // ─────────────── بند 21: قوالب تقارير ───────────────

        [Fact]
        public void ReportTemplates_SaveRecallReplaceDelete()
        {
            string path = P("templates.json");
            var service = new CustomReportTemplateService(path);
            var template = new CustomReportTemplate
            {
                Name = "  مصروفات   الشهر ",
                ReportType = "تقرير المصروفات",
                FromDate = new DateTime(2026, 12, 1),
                ToDate = new DateTime(2026, 12, 31),
                Account = "كاش",
                Category = "مصروفات"
            };

            Assert.False(service.Save(template)); // جديد لا استبدال
            var recalled = new CustomReportTemplateService(path).Get("مصروفات الشهر");
            Assert.NotNull(recalled);
            Assert.Equal("تقرير المصروفات", recalled!.ReportType);
            Assert.Equal(new DateTime(2026, 12, 1), recalled.FromDate);
            Assert.Equal("كاش", recalled.Account);

            template.Account = "حساب بنكي";
            Assert.True(service.Save(template)); // استبدال صريح
            Assert.Equal("حساب بنكي", service.Get("مصروفات الشهر")!.Account);
            Assert.Single(service.GetAll());

            Assert.True(service.Delete("مصروفات الشهر"));
            Assert.False(service.Delete("مصروفات الشهر"));
            Assert.Empty(service.GetAll());
        }

        [Fact]
        public void ReportTemplates_ValidationCorruptAndPermissions()
        {
            string path = P("templates2.json");
            var service = new CustomReportTemplateService(path);
            Assert.Throws<InvalidOperationException>(() => service.Save(
                new CustomReportTemplate
                {
                    Name = " ",
                    ReportType = "كشف حساب عام",
                    FromDate = DateTime.Today,
                    ToDate = DateTime.Today,
                    Account = "جميع الحسابات",
                    Category = "جميع التصنيفات"
                }));
            Assert.Throws<InvalidOperationException>(() => service.Save(
                new CustomReportTemplate
                {
                    Name = "معكوس",
                    ReportType = "كشف حساب عام",
                    FromDate = DateTime.Today,
                    ToDate = DateTime.Today.AddDays(-1),
                    Account = "جميع الحسابات",
                    Category = "جميع التصنيفات"
                }));

            File.WriteAllText(path, "{ تالف");
            var ex = Assert.Throws<InvalidOperationException>(() => service.GetAll());
            Assert.Contains("تالف", ex.Message);
            Assert.Equal("{ تالف", File.ReadAllText(path)); // لم يُمسح صامتًا

            string okPath = P("templates3.json");
            var ok = new CustomReportTemplateService(okPath);
            using (AsUser(UserRole.Viewer))
            {
                Assert.Throws<RecordAccessDeniedException>(() => ok.Save(
                    new CustomReportTemplate
                    {
                        Name = "قالب",
                        ReportType = "كشف حساب عام",
                        FromDate = DateTime.Today,
                        ToDate = DateTime.Today,
                        Account = "جميع الحسابات",
                        Category = "جميع التصنيفات"
                    }));
                Assert.Throws<RecordAccessDeniedException>(() => ok.Delete("قالب"));
            }
        }

        // ─────────────── بند 21: دفتر الأسعار مع النسخة الشاملة ───────────────

        [Fact]
        public void PriceBook_TravelsWithFullBackup_AndRestoresRealValues()
        {
            // دفتر مصدر حقيقي بخدمته: سعر مؤكد وسجل
            string srcBookPath = P("src", "userdata", "price-book.json");
            Directory.CreateDirectory(Path.GetDirectoryName(srcBookPath)!);
            var srcBook = new PriceBookService(srcBookPath, seedFromQuantitySettings: false);
            string key = srcBook.GetAll().First(i => i.Key == "cement_bag").Key;
            Assert.True(srcBook.SetPrice(key, 345.5));
            Assert.True(srcBook.SetPrice(key, 350.25));

            string srcDb = P("src", "data", "database.db");
            MakeMinimalDb(srcDb, "SRC");
            string backupDir = P("backups");
            Directory.CreateDirectory(backupDir);
            string archive = Path.Combine(backupDir, "FullBackup_pricebook.zip");
            var srcRoots = new[]
            {
                new BackupFileStore.AttachmentRoot("PriceBook", srcBookPath) { IsFile = true }
            };
            BackupFileStore.CreateFullBackup(srcDb, srcRoots, archive, new[] { backupDir });
            using (var zip = ZipFile.OpenRead(archive))
                Assert.Contains(zip.Entries,
                    e => e.FullName == "attachments/PriceBook/price-book.json");

            // هدف بدفتر قديم مختلف
            string dstBookPath = P("dst", "userdata", "price-book.json");
            Directory.CreateDirectory(Path.GetDirectoryName(dstBookPath)!);
            var dstBook = new PriceBookService(dstBookPath, seedFromQuantitySettings: false);
            Assert.True(dstBook.SetPrice(key, 111));
            string dstDb = P("dst", "data", "database.db");
            MakeMinimalDb(dstDb, "DST");
            var dstRoots = new[]
            {
                new BackupFileStore.AttachmentRoot("PriceBook", dstBookPath) { IsFile = true }
            };

            BackupFileStore.RestoreFullBackup(
                archive, dstDb, dstRoots, backupDir, new[] { backupDir });

            var restored = new PriceBookService(dstBookPath, seedFromQuantitySettings: false);
            var item = restored.GetItem(key);
            Assert.NotNull(item);
            Assert.Equal(350.25, item!.LastPrice);
            Assert.False(item.IsSeed);
            Assert.Contains(item.History, h => Math.Abs(h.Price - 345.5) < 0.001);
            Assert.Contains(item.History, h => Math.Abs(h.Price - 350.25) < 0.001);
        }

        private static void MakeMinimalDb(string path, string marker)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE T(v TEXT); INSERT INTO T VALUES($v);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
        }
    }
}
