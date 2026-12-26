using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أداء/ديون وبقايا v02.16.01: بحث شامل مفلتر في SQL، كاش AI
    /// مربوط بالدور وبلا حساس، حجب رواتب مصروفات المكتب عن
    /// الموظف، تحذيرات دمج ظاهرة، إشعارات لا تتكرر عند الدمج،
    /// صور تقرير العميل بلا قراءة بايتات الأرشيف كله، وتطبيع
    /// عربي بمصدر واحد. بيانات اصطناعية وقواعد مؤقتة فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class PerformanceDebtResiduesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "TripleA_PerfDebt_" + Guid.NewGuid().ToString("N"));

        public PerformanceDebtResiduesTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        // ---------- تطبيع عربي موحد: الواجهات تحفظ سلوكها ----------

        [Fact]
        public void ArabicNormalizer_FacadesKeepHistoricalBehavior()
        {
            Assert.Equal("احمد ابراهيم 33",
                GlobalSearchService.Normalize("أحمد إبراهيم ٣٣"));
            Assert.Equal("حديد تسليح 12 مم",
                PriceBookInvoiceLogic.Normalize("حديد تسليح ١٢ مم".Replace("١٢", "12")));
            Assert.Equal("م3", PriceBookInvoiceLogic.Normalize("م³"));
            Assert.Equal("مسطح بدروم",
                ClientTemplateFiles.NormalizeCostItemName("مَسْطَح الْبَدْرُوم"));
            Assert.Equal("RFOOTING",
                CadRecognitionService.NormalizeLayerName("R.Footing"));
            Assert.Equal("0100", WhatsAppPhoneNormalizer.NormalizeDigits("٠١٠٠"));
            Assert.Equal("احمد",
                ArabicTextNormalizer.NormalizeForSearch("أحمد"));
        }

        // ---------- بحث شامل مفلتر في SQLite ----------

        private AppDbContext SqliteDb(string name)
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options);
            db.Database.EnsureCreated();
            return db;
        }

        [Fact]
        public async Task SearchAsync_Sqlite_FilteredCappedAndCounted()
        {
            using var db = SqliteDb("search.db");
            // 520 مطابقة فوق سقف المرشحين 500: العرض 20 والإجمالي دقيق
            db.Clients.AddRange(Enumerable.Range(1, 520).Select(i => new Client
            {
                ClientCode = $"C-{i}",
                OwnerName = $"عميل تجريبي {i}",
                PhoneNumber = "0100 084-3041"
            }));
            db.Clients.Add(new Client
            {
                ClientCode = "C-900", OwnerName = "أحمد إبراهيم الشاذلي",
                PhoneNumber = "01112223334", PieceNumber = "297"
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                Description = "راتب إسلام — 12/2026",
                Category = MonthlyDraftService.SalaryCategory,
                Receiver = "إسلام", Amount = 10000m,
                Date = new DateTime(2026, 12, 1),
                PaymentMethod = "كاش", ExpenseType = "مكتب"
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                Description = "إيجار المكتب", Category = "إيجار",
                Amount = 6100m, Date = new DateTime(2026, 12, 1),
                PaymentMethod = "كاش", ExpenseType = "مكتب"
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var capped = await GlobalSearchService.SearchAsync(
                db, "تجريبي", perKindLimit: 20, role: UserRole.Admin);
            Assert.Equal(20, capped.Hits.Count(h => h.Kind == GlobalSearchKind.Client));
            Assert.Equal(520, capped.TotalMatches);
            Assert.True(capped.Truncated);

            // همزات وهاتف بفواصل عبر فلترة SQL نفسها
            var byName = await GlobalSearchService.SearchAsync(
                db, "احمد ابراهيم", role: UserRole.Admin);
            Assert.Contains(byName.Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Title.Contains("أحمد"));
            var byPhone = await GlobalSearchService.SearchAsync(
                db, "01000843041", role: UserRole.Admin);
            Assert.Contains(byPhone.Hits, h => h.Kind == GlobalSearchKind.Client);

            // صف الراتب: للمدير والمحاسب، لا للموظف
            var salaryAdmin = await GlobalSearchService.SearchAsync(
                db, "راتب اسلام", role: UserRole.Admin);
            Assert.Contains(salaryAdmin.Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense);
            var salaryEmployee = await GlobalSearchService.SearchAsync(
                db, "راتب اسلام", role: UserRole.Employee);
            Assert.DoesNotContain(salaryEmployee.Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense);
            var rentEmployee = await GlobalSearchService.SearchAsync(
                db, "ايجار المكتب", role: UserRole.Employee);
            Assert.Contains(rentEmployee.Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense);
        }

        // ---------- كاش AI: دور وحساس وتنقية ----------

        [Fact]
        public void AiCache_RoleKeyed_SensitiveNeverCached_LegacyPurged()
        {
            string cachePath = Path.Combine(_dir, "ai_cache.json");
            // إدخال قديم بمفتاح بلا دور يحمل راتبًا نثرًا من مصروفات
            File.WriteAllText(cachePath,
                "{\"كم راتب اسلام\":{\"Question\":\"كم راتب إسلام\"," +
                "\"Answer\":\"راتب إسلام 10000 جنيه\",\"TableData\":null," +
                "\"Sql\":\"SELECT Amount FROM OfficeExpenses\"," +
                "\"CreatedAt\":\"" + DateTime.Now.ToString("o") + "\"," +
                "\"QuestionClass\":0}}");

            var cache = new AIOptimizationService(cachePath);
            Assert.False(cache.TryGetFromCache(
                "كم راتب إسلام", out _, UserRole.Employee));
            Assert.False(cache.TryGetFromCache(
                "كم راتب إسلام", out _, UserRole.Admin));
            // الملف أُعيدت كتابته منقّى: لا راتب باقٍ على القرص
            Assert.DoesNotContain("10000", File.ReadAllText(cachePath));

            // إجابة عادية: تُخدم لدورها فقط
            cache.AddToCache("كم عدد العملاء", "عدد العملاء 5",
                role: UserRole.Admin);
            Assert.True(cache.TryGetFromCache(
                "كم عدد العملاء؟", out var hit, UserRole.Admin));
            Assert.Equal("عدد العملاء 5", hit.Answer);
            Assert.False(cache.TryGetFromCache(
                "كم عدد العملاء", out _, UserRole.Employee));

            // حساس لا يُخزَّن لأي دور: سؤال راتب، أو إجابة تحمل
            // مبلغ رواتب ولو كان السؤال عامًا
            cache.AddToCache("كم راتب إسلام", "راتب إسلام 10000",
                sql: "SELECT Amount FROM OfficeExpenses",
                role: UserRole.Admin);
            Assert.False(cache.TryGetFromCache(
                "كم راتب إسلام", out _, UserRole.Admin));
            cache.AddToCache("كم مصروفات الشهر",
                "رواتب الموظفين 10000 وإيجار 6100", role: UserRole.Admin);
            Assert.False(cache.TryGetFromCache(
                "كم مصروفات الشهر", out _, UserRole.Admin));
            Assert.DoesNotContain("10000", File.ReadAllText(cachePath));
        }

        // ---------- رواتب مصروفات المكتب ----------

        [Fact]
        public void SalaryExpenses_HiddenFromEmployeeInFilters()
        {
            Assert.True(MonthlyDraftService.IsSalaryCategory("رواتب الموظفين"));
            Assert.True(MonthlyDraftService.IsSalaryCategory("راتب"));
            Assert.True(MonthlyDraftService.IsSalaryCategory("مرتبات"));
            Assert.False(MonthlyDraftService.IsSalaryCategory("إيجار"));
            Assert.True(OfficeAccountsContent.CanSeeSalaryExpenses(UserRole.Admin));
            Assert.True(OfficeAccountsContent.CanSeeSalaryExpenses(UserRole.Accountant));
            Assert.False(OfficeAccountsContent.CanSeeSalaryExpenses(UserRole.Employee));
            Assert.False(OfficeAccountsContent.CanSeeSalaryExpenses(UserRole.Viewer));
            Assert.False(OfficeAccountsContent.CanSeeSalaryExpenses(null));

            var rows = new[]
            {
                new OfficeExpense
                {
                    ID = 1, Description = "راتب إسلام",
                    Category = MonthlyDraftService.SalaryCategory,
                    Amount = 10000m, Date = new DateTime(2026, 12, 1),
                    ExpenseType = "مكتب"
                },
                new OfficeExpense
                {
                    ID = 2, Description = "إيجار المكتب", Category = "إيجار",
                    Amount = 6100m, Date = new DateTime(2026, 12, 2),
                    ExpenseType = "مكتب"
                }
            };
            var snapshot = new OfficeExpensesFilterSnapshot
            {
                Year = 2026, MonthIndex = 12, MonthName = "ديسمبر",
                ExpenseTypeFilter = "مكتب", CategoryFilter = "الكل",
                ExcludeSalaryRows = true
            };
            var visible = OfficeExpensesReportBuilder.ApplyFilters(rows, snapshot);
            Assert.Single(visible);
            Assert.Equal(2, visible[0].ID);
            var totals = OfficeExpensesReportBuilder.ComputeFilterTotal(
                visible, snapshot);
            Assert.Equal(6100m, totals.Total);

            snapshot.ExcludeSalaryRows = false;
            Assert.Equal(2,
                OfficeExpensesReportBuilder.ApplyFilters(rows, snapshot).Count);
        }

        // ---------- دمج: إشعارات لا تتكرر + تحذيرات ظاهرة ----------

        private string NotificationDb(string name, params string[] inserts)
        {
            string path = Path.Combine(_dir, name);
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText =
                "CREATE TABLE Notifications (" +
                "Id INTEGER PRIMARY KEY, Title TEXT, Message TEXT, " +
                "Type INTEGER, Priority INTEGER, IsRead INTEGER, " +
                "CreatedAt TEXT, ReadAt TEXT, RelatedEntityId INTEGER, " +
                "RelatedEntityType TEXT, ActionUrl TEXT, " +
                "ActionButtonText TEXT, Comment TEXT, ReminderDate TEXT, " +
                "IsReminderSent INTEGER, AdditionalData TEXT, " +
                "TargetUser TEXT, IsDesktopNotificationSent INTEGER, " +
                "DesktopNotificationSentAt TEXT);"
                + string.Join("", inserts);
            cmd.ExecuteNonQuery();
            return path;
        }

        [Fact]
        public void Merge_NotificationsDeduplicatedByNaturalKey()
        {
            string insert =
                "INSERT INTO Notifications (Id, Title, Message, Type, " +
                "Priority, IsRead, CreatedAt, RelatedEntityId, " +
                "RelatedEntityType, ActionUrl) VALUES " +
                "({0}, 'انتهاء عقد', 'عقد العميل ينتهي قريبًا', 10, 2, " +
                "{1}, '{2}', 7, 'Client', 'ClientDetails?id=7');";
            string baseDb = NotificationDb("base.db");
            // نفس الإشعار وُلّد على الجهازين: معرفان ووقتان مختلفان،
            // وقُرئ على السحابة فقط
            string localDb = NotificationDb("local.db",
                string.Format(insert, 1, 0, "2026-12-15 08:00:00"));
            string cloudDb = NotificationDb("cloud.db",
                string.Format(insert, 2, 1, "2026-12-15 08:05:00"),
                "INSERT INTO Notifications (Id, Title, Message, Type, " +
                "Priority, IsRead, CreatedAt) VALUES " +
                "(3, 'إشعار آخر', 'نص مختلف', 99, 1, 0, " +
                "'2026-12-15 09:00:00');");
            string outDb = Path.Combine(_dir, "merged.db");

            var result = new ThreeWayMergeService()
                .Merge(baseDb, localDb, cloudDb, outDb);

            Assert.Equal(1, result.NotificationsDeduplicated);
            Assert.Contains(result.Warnings, w => w.Contains("مكرر"));
            using var con = new SqliteConnection(
                $"Data Source={outDb};Mode=ReadOnly;Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText =
                "SELECT Title, IsRead FROM Notifications ORDER BY Id";
            using var reader = cmd.ExecuteReader();
            var rows = new List<(string, long)>();
            while (reader.Read())
                rows.Add((reader.GetString(0), reader.GetInt64(1)));
            Assert.Equal(2, rows.Count);
            // النسخة الباقية مقروءة: حالة القراءة لم تضيع
            Assert.Contains(rows, r => r.Item1 == "انتهاء عقد" && r.Item2 == 1);
        }

        [Fact]
        public void MergeWarnings_TechnicalWarningsNeverReachUser()
        {
            Assert.Null(GoogleDriveSyncService.BuildMergeWarningMessage(
                0, Array.Empty<string>()));
            // تحذيرات تقنية وحدها (أسماء جداول ونحوها): سجل داخلي فقط
            Assert.Null(GoogleDriveSyncService.BuildMergeWarningMessage(
                0, new[] { "جدول «TemplatePlaceholderMappings» جديد في النسخة المحلية فقط" }));

            var many = Enumerable.Range(1, 8)
                .Select(i => $"تحذير تقني رقم {i}").ToList();
            string? message = GoogleDriveSyncService
                .BuildMergeWarningMessage(3, many);
            Assert.Contains("3 بيانات", message);
            Assert.Contains("محتاجة اختيارك", message);
            Assert.DoesNotContain("تحذير تقني", message);
            Assert.DoesNotContain("تعارضات", message);
        }

        // ---------- صور تقرير العميل: بايتات المختارة فقط ----------

        [Fact]
        public void ClientReport_ReadsBytesOnlyForSelectedPhotos()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            using var db = new AppDbContext(options);
            db.Clients.Add(new Client
            {
                ID = 1, ClientCode = "C-1", OwnerName = "عميل تجريبي"
            });
            db.SiteProjectTypes.Add(new SiteProjectType
            {
                Id = 1, TypeName = "سكني"
            });
            db.SiteProjects.Add(new SiteProject
            {
                Id = 1, ProjectCode = "PRJ-1", ProjectName = "مشروع تجريبي",
                ClientId = 1, ProjectTypeId = 1, Status = "قيد التنفيذ",
                // فترة تقرير تبدأ قبل الصور حتى لا تتحول
                // تاريخية بتقدم تاريخ تشغيل الاختبار
                LastClientReportIssuedAt = new DateTime(2026, 11, 1)
            });
            for (int i = 1; i <= 20; i++)
            {
                string file = Path.Combine(_dir, $"photo{i}.png");
                // PNG صالح مصغر (1×1) — بايتات عشوائية تُرفض
                // عند نزع البيانات الوصفية فلا تصلح للاختبار
                File.WriteAllBytes(file, Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII="));
                db.SiteAttachments.Add(new SiteAttachment
                {
                    Id = i, ProjectId = 1, FileName = $"photo{i}.png",
                    FilePath = file, FileType = "image/png",
                    UploadedAt = new DateTime(2026, 12, i),
                    ShowInClientReport = true
                });
            }
            db.SaveChanges();

            var document = new SiteReportService(db)
                .BuildReport(1, SiteReportKind.Client,
                    new SiteReportOptions { IncludeAttachments = true });

            // الأساسي ممثل: بلا مراحل كلها «صور عامة» واحدة
            // فصورتان كحد أقصى لمرحلتها (وبسقف 12 إجمالًا)،
            // والملحق الكامل يحفظ العشرين كلها، وفوقهما صورة
            // غلاف واحدة — لا قصّ صامت لأي صورة مختارة.
            var basicPhotos = document.Sections.OfType<GroupSection>()
                .Where(g => g.Title.StartsWith("سجل الصور"))
                .SelectMany(g => g.Children.OfType<ImageSection>())
                .Where(i => i.PngBytes is { Length: > 0 }).ToList();
            Assert.Equal(2, basicPhotos.Count);
            Assert.True(basicPhotos.Count <= 12);
            var appendixPhotos = document.Sections.OfType<GroupSection>()
                .Where(g => g.Title.Contains("صور مراحل المشروع")
                            || g.Title.Contains("السجل التاريخي"))
                .SelectMany(g => g.Children.OfType<ImageSection>())
                .Where(i => i.PngBytes is { Length: > 0 }).ToList();
            Assert.Equal(20, appendixPhotos.Count);
            var coverPhotos = document.Sections.OfType<ImageSection>()
                .Where(i => i.Title == "صورة المشروع"
                            && i.PngBytes is { Length: > 0 }).ToList();
            Assert.Single(coverPhotos);
        }
    }
}
