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
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات لوحة/بحث/مساعد/تقارير: أسئلة جاهزة على جداول
    /// حقيقية، بحث موسوم (قطعة/حي/مجاورة/هاتف/فاتورة/عقد
    /// ترخيص/مؤرشف) في SQL والذاكرة، سقف مرشحين لا يخفي
    /// التام، عدّ عهد من مصدر التصدير وسالب مسمّى، كاش
    /// عدد/فترة نسبية، تشغيلي/غير تشغيلي، رصيد حساب حقيقي،
    /// ملخص فعلي وشعار، وعدد بلا كسور. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class DashboardSearchAssistantReportsFixesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-dash-fixes-" + Guid.NewGuid().ToString("N"));

        public DashboardSearchAssistantReportsFixesTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewSqlite(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        // ---------- 1) أسئلة المساعد الجاهزة ----------

        [Fact]
        public void ReadyQuestions_CoverEveryQuickButtonTag()
        {
            // وسوم أزرار الأسئلة السريعة في AIChatPage.xaml حرفيًا
            string[] tags =
            {
                "كم رصيد العملاء",
                "من هم الموردين الذين لهم حسابات مدينة",
                "كم في الخزينة الآن",
                "كم العقد المنتهية في الـ 3 أشهر القادمة",
                "ما إجمالي الإيرادات هذا الشهر",
                "كم عدد المشاريع النشطة حالياً",
                "ما إجمالي المصاريف هذا الشهر",
                "كم عدد العملاء الجدد هذا الشهر",
                "كم عدد الموظفين في المكتب"
            };
            foreach (string tag in tags)
                Assert.False(string.IsNullOrWhiteSpace(
                    GeminiAIService.ReadySqlFor(tag)), tag);

            // لا جداول وهمية في أي سؤال جاهز
            foreach (string sql in GeminiAIService.ReadyQuestionSql.Values)
            {
                Assert.DoesNotContain("FROM Suppliers ", sql + " ");
                Assert.DoesNotContain("FROM Contracts", sql);
                Assert.DoesNotContain("FROM Projects", sql);
                Assert.DoesNotContain("'نشط'", sql);
            }
            Assert.Contains("قيد التنفيذ",
                GeminiAIService.ReadySqlFor("كم عدد المشاريع النشطة حالياً"));
            Assert.Contains("SuppliersOrContractors",
                GeminiAIService.ReadySqlFor("كم عدد الموردين"));
        }

        [Fact]
        public async Task ReadyQuestions_RunOnRealSqliteTables_WithRealDefinitions()
        {
            using var db = NewSqlite("ready.db");
            var today = DateTime.Today;
            db.Clients.Add(new Client
            {
                ID = 1, ClientCode = "C-01", OwnerName = "عميل تجريبي",
                PhoneNumber = "01000000001", PieceNumber = "16",
                DistrictNumber = "35", NeighborhoodNumber = "6"
            });
            db.SuppliersOrContractors.Add(new SupplierOrContractor
            { ID = 2, Name = "مورد تجريبي", Type = "مورد" });
            db.Employees.Add(new Employee
            {
                Id = 3, Name = "موظف تجريبي", HireDate = today.AddYears(-1),
                Status = EmployeeStatus.Active
            });
            // رصيد عميل سالب: وارد 1000 − مصروف 3000 = مستحق 2000
            db.Transactions.Add(new Transaction
            {
                ID = 1, PaymentCode = "T1", ClientId = 1, Amount = 1000m,
                Date = today, Type = TransactionType.Income
            });
            db.Transactions.Add(new Transaction
            {
                ID = 2, PaymentCode = "T2", ClientId = 1, Amount = 3000m,
                Date = today, Type = TransactionType.Expense
            });
            // مستحق مورد: فاتورة مكتب 5000 − دفعة 2000 = 3000
            // (فاتورة عميل مباشرة 9000 خارجة)
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                ID = 4, InvoiceNumber = "INV-9", SupplierOrContractorId = 2,
                ClientId = 1, TotalAmount = 5000m, InvoiceDate = today,
                Payer = PurchaseInvoicePayer.Office
            });
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                ID = 5, InvoiceNumber = "INV-10", SupplierOrContractorId = 2,
                ClientId = 1, TotalAmount = 9000m, InvoiceDate = today,
                Payer = PurchaseInvoicePayer.ClientDirectPaid
            });
            db.SupplierPayments.Add(new SupplierPayment
            {
                ID = 6, SupplierOrContractorId = 2, Amount = 2000m,
                PaymentDate = today, PaymentMethod = "كاش"
            });
            // عقد ترخيص ينتهي خلال شهر + مؤرشف ينتهي قريبًا (خارج)
            // بمهندس حقيقي مزروع فلا مفتاح خارجي يتيم
            db.Engineers.Add(new Engineer { Id = 1, Name = "مهندس تجريبي" });
            db.ProfessionalLicenseContracts.Add(new ProfessionalLicenseContract
            {
                ID = 7, ContractNumber = "LIC-1", ClientId = 1, EngineerId = 1,
                ContractDate = today.AddMonths(-2), EndDate = today.AddMonths(1)
            });
            db.ProfessionalLicenseContracts.Add(new ProfessionalLicenseContract
            {
                ID = 8, ContractNumber = "LIC-OLD", ClientId = 1, EngineerId = 1,
                ContractDate = today.AddMonths(-2), EndDate = today.AddDays(5),
                IsArchived = true
            });
            db.SiteProjectTypes.Add(new SiteProjectType { Id = 1, TypeName = "سكني" });
            db.SiteProjects.Add(new SiteProject
            {
                Id = 9, ProjectCode = "PRJ-9", ProjectName = "مشروع تجريبي",
                ClientId = 1, SiteAddress = "حي 35", PieceNumber = "16",
                ProjectTypeId = 1, Status = "قيد التنفيذ"
            });
            // خزينة الشهر: إيراد 4000، مصروف تشغيلي 1000،
            // شخصي 700 ومسحوبات شريك 300 غير تشغيليين خارجان
            db.OfficeExpenses.Add(new OfficeExpense
            {
                ID = 10, Description = "مصروف شخصي", Category = "أكل",
                Amount = 700m, Date = today, PaymentMethod = "كاش",
                ExpenseType = "شخصي"
            });
            void Treasury(int id, TransactionType type, decimal amount,
                string? from, string? to, int? related = null) =>
                db.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Id = id, Type = type, Amount = amount, Date = today,
                    FromAccount = from, ToAccount = to,
                    RelatedAccountId = related
                });
            Treasury(1, TransactionType.Income, 4000m, "عميل تجريبي", "كاش");
            Treasury(2, TransactionType.Expense, 1000m, "كاش", "جهة تجريبية");
            Treasury(3, TransactionType.OfficeExpense, 700m, "كاش", "جهة تجريبية", 10);
            Treasury(4, TransactionType.Withdrawal, 300m, "كاش", "شريك:تجريبي");
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var connection = (SqliteConnection)db.Database.GetDbConnection();
            await connection.OpenAsync();

            async Task<List<object?[]>> Run(string question)
            {
                string sql = GeminiAIService.ReadySqlFor(question)
                    ?? throw new InvalidOperationException(question);
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                await using var reader = await cmd.ExecuteReaderAsync();
                var rows = new List<object?[]>();
                while (await reader.ReadAsync())
                {
                    var row = new object?[reader.FieldCount];
                    reader.GetValues(row!);
                    rows.Add(row);
                }
                return rows;
            }

            // كل سؤال جاهز يعمل على الجداول الحقيقية بلا خطأ
            foreach (string sql in GeminiAIService.ReadyQuestionSql.Values.Distinct())
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync()) { }
            }

            var receivables = await Run("كم رصيد العملاء");
            Assert.Equal(1L, Convert.ToInt64(receivables[0][0]));
            Assert.Equal(2000d, Convert.ToDouble(receivables[0][1]));

            var due = await Run("من هم الموردين الذين لهم حسابات مدينة");
            Assert.Single(due);
            Assert.Equal(3000d, Convert.ToDouble(due[0][1]));

            var expiring = await Run("كم العقد المنتهية في الـ 3 أشهر القادمة");
            Assert.Single(expiring);
            Assert.Equal("LIC-1", expiring[0][1]);

            Assert.Equal(4000d, Convert.ToDouble(
                (await Run("ما إجمالي الإيرادات هذا الشهر"))[0][0]));
            Assert.Equal(1000d, Convert.ToDouble(
                (await Run("ما إجمالي المصاريف هذا الشهر"))[0][0]));
            Assert.Equal(1L, Convert.ToInt64(
                (await Run("كم عدد المشاريع النشطة حالياً"))[0][0]));
            Assert.Equal(1L, Convert.ToInt64(
                (await Run("كم عدد العملاء الجدد هذا الشهر"))[0][0]));
            Assert.Equal(1L, Convert.ToInt64(
                (await Run("كم عدد العقود"))[0][0])); // المؤرشف خارج
        }

        [Fact]
        public void ReadyQuestionError_IsArabicWithoutRawSqliteText()
        {
            Assert.DoesNotContain("no such table",
                GeminiAIService.ReadyQuestionErrorMessage);
            Assert.Contains("تعذّر", GeminiAIService.ReadyQuestionErrorMessage);
        }

        // ---------- 4) كاش عدد/فترة نسبية ----------

        [Fact]
        public void Cache_CountAndRelativePeriod_TwoMinutesAndDateKey()
        {
            Assert.True(AIOptimizationService.IsVolatileQuestion("كم عدد العملاء؟"));
            Assert.True(AIOptimizationService.IsVolatileQuestion("ما إجمالي المصاريف هذا الشهر؟"));
            Assert.True(AIOptimizationService.IsVolatileQuestion("وارد اليوم"));
            Assert.False(AIOptimizationService.IsVolatileQuestion("اشرح لي الفرق بين الترخيص والإشراف"));

            var now = new DateTime(2026, 12, 20, 10, 0, 0);
            var countEntry = new CacheEntry
            {
                Question = "كم عدد العملاء؟",
                CreatedAt = now.AddMinutes(-3)
            };
            Assert.True(AIOptimizationService.IsCacheExpired(countEntry, now));
            countEntry.CreatedAt = now.AddMinutes(-1);
            Assert.False(AIOptimizationService.IsCacheExpired(countEntry, now));

            var chatEntry = new CacheEntry
            {
                Question = "اشرح لي الفرق بين الترخيص والإشراف",
                CreatedAt = now.AddHours(-3)
            };
            Assert.False(AIOptimizationService.IsCacheExpired(chatEntry, now));

            // مفتاح الفترة النسبية بالتاريخ: أمس ≠ اليوم
            string yesterday = AIOptimizationService.CacheKey(
                "وارد اليوم", UserRole.Admin, now.AddDays(-1).Date);
            string today = AIOptimizationService.CacheKey(
                "وارد اليوم", UserRole.Admin, now.Date);
            Assert.NotEqual(yesterday, today);
            Assert.Contains("2026-12-20", today);
            // سؤال غير نسبي بلا تاريخ في المفتاح
            Assert.DoesNotContain("2026-12-20", AIOptimizationService.CacheKey(
                "اشرح الترخيص", UserRole.Admin, now.Date));
        }

        // ---------- 2) بحث شامل موسوم + سقف مرشحين ----------

        private static GlobalSearchData LabelledSample() => new()
        {
            Clients = new[]
            {
                new ClientSearchEntry(1, "C-01", "عميل تجريبي",
                    "0100 000-0001", "16", "6", "35")
            },
            Suppliers = new[]
            {
                new SupplierSearchEntry(2, "مورد تجريبي", "مورد", "01220000002")
            },
            Invoices = new[]
            {
                new InvoiceSearchEntry(4, "INV-9", "مورد تجريبي", "عميل تجريبي",
                    new DateTime(2026, 1, 5), 5000m)
            },
            Contracts = new[]
            {
                new ContractSearchEntry(7, "LIC-1", "عميل تجريبي", "عقد ترخيص",
                    new DateTime(2026, 1, 1), GlobalSearchContractSource.License),
                new ContractSearchEntry(8, "LIC-OLD", "عميل تجريبي", "عقد ترخيص",
                    new DateTime(2026, 1, 1), GlobalSearchContractSource.License,
                    IsArchived: true)
            },
            SiteProjects = new[]
            {
                new SiteProjectSearchEntry(9, "PRJ-9", "مشروع تجريبي",
                    "عميل تجريبي", "قيد التنفيذ", "16", "العاشر من رمضان")
            }
        };

        [Theory]
        [InlineData("قطعة 16")]
        [InlineData("حي 35")]
        [InlineData("مجاورة 6")]
        [InlineData("هاتف 01000000001")]
        [InlineData("فاتورة INV-9")]
        [InlineData("عقد ترخيص")]
        [InlineData("مؤرشف")]
        public void SearchMemory_LabelledQueriesMatch(string query)
        {
            var result = GlobalSearchService.Search(
                LabelledSample(), query, role: UserRole.Admin);
            Assert.NotEmpty(result.Hits);
            if (query == "مؤرشف")
                Assert.All(result.Hits, h => Assert.Contains("مؤرشف", h.Summary));
        }

        [Theory]
        [InlineData("قطعة 16")]
        [InlineData("حي 35")]
        [InlineData("مجاورة 6")]
        [InlineData("هاتف 01000000001")]
        [InlineData("فاتورة INV-9")]
        [InlineData("عقد ترخيص")]
        [InlineData("مؤرشف")]
        public async Task SearchSqlite_LabelledQueriesMatch(string query)
        {
            using var db = NewSqlite("search-" + Guid.NewGuid().ToString("N") + ".db");
            db.Clients.Add(new Client
            {
                ID = 1, ClientCode = "C-01", OwnerName = "عميل تجريبي",
                PhoneNumber = "0100 000-0001", PieceNumber = "16",
                DistrictNumber = "35", NeighborhoodNumber = "6"
            });
            db.SuppliersOrContractors.Add(new SupplierOrContractor
            { ID = 2, Name = "مورد تجريبي", Type = "مورد", PhoneNumber = "01220000002" });
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                ID = 4, InvoiceNumber = "INV-9", SupplierOrContractorId = 2,
                ClientId = 1, TotalAmount = 5000m,
                InvoiceDate = new DateTime(2026, 1, 5)
            });
            db.Engineers.Add(new Engineer { Id = 1, Name = "مهندس تجريبي" });
            db.ProfessionalLicenseContracts.Add(new ProfessionalLicenseContract
            {
                ID = 7, ContractNumber = "LIC-1", ClientId = 1, EngineerId = 1,
                ContractDate = new DateTime(2026, 1, 1)
            });
            db.ProfessionalLicenseContracts.Add(new ProfessionalLicenseContract
            {
                ID = 8, ContractNumber = "LIC-OLD", ClientId = 1, EngineerId = 1,
                ContractDate = new DateTime(2026, 1, 1), IsArchived = true
            });
            db.SiteProjectTypes.Add(new SiteProjectType { Id = 1, TypeName = "سكني" });
            db.SiteProjects.Add(new SiteProject
            {
                Id = 9, ProjectCode = "PRJ-9", ProjectName = "مشروع تجريبي",
                ClientId = 1, SiteAddress = "حي 35", PieceNumber = "16",
                ProjectTypeId = 1, Status = "قيد التنفيذ"
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var result = await GlobalSearchService.SearchAsync(
                db, query, role: UserRole.Admin);
            Assert.NotEmpty(result.Hits);
            if (query == "مؤرشف")
                Assert.All(result.Hits, h => Assert.Contains("مؤرشف", h.Summary));
        }

        [Fact]
        public async Task SearchSqlite_CandidateCapDoesNotHideExactMatch()
        {
            using var db = NewSqlite("cap.db");
            // 501 مطابقة جزئية بمعرفات أصغر، والتام أخيرًا:
            // سقف المرشحين 500 كان يحجبه بالترتيب بالمعرف.
            for (int i = 1; i <= 501; i++)
                db.Clients.Add(new Client
                {
                    ID = i, ClientCode = $"C-{i}", OwnerName = $"هدف تجريبي {i}"
                });
            db.Clients.Add(new Client
            { ID = 999, ClientCode = "C-999", OwnerName = "هدف" });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var result = await GlobalSearchService.SearchAsync(
                db, "هدف", role: UserRole.Admin);
            Assert.Equal(502, result.TotalMatches);
            Assert.True(result.Truncated); // الحجب مصرّح به
            Assert.Equal(999, result.Hits[0].Id); // التام أولًا حاضر
        }

        [Fact]
        public async Task SearchInMemory_CapDoesNotHideExact_AndDeclaresTotal()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            using var db = new AppDbContext(options);
            for (int i = 1; i <= 501; i++)
                db.Clients.Add(new Client
                {
                    ID = i, ClientCode = $"C-{i}", OwnerName = $"هدف تجريبي {i}"
                });
            db.Clients.Add(new Client
            { ID = 999, ClientCode = "C-999", OwnerName = "هدف" });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var result = await GlobalSearchService.SearchAsync(
                db, "هدف", role: UserRole.Admin);
            Assert.Equal(502, result.TotalMatches);
            Assert.True(result.Truncated);
            Assert.Equal(999, result.Hits[0].Id);
        }

        // ---------- 3) عدّ عهد من مصدر التصدير وسالب مسمّى ----------

        [Fact]
        public void CustodyCount_FromExportSource_NegativeNamed()
        {
            var today = new DateTime(2026, 12, 20);
            TreasuryTransaction Tx(int id, string? from, string? to,
                decimal amount, int? employeeId) => new()
                {
                    Id = id, Type = TransactionType.PettyCash,
                    Date = today.AddDays(-10), Amount = amount,
                    FromAccount = from, ToAccount = to, EmployeeId = employeeId
                };
            // حساب «عهدة» عام لموظفين (بالاسم صف واحد، بالموظف
            // صفان) + عهدة سالبة لموظف ثالث (صرف زائد)
            var board = MorningBoardBuilder.Build(
                new[]
                {
                    Tx(1, "كاش", "عهدة", 1000m, 1),
                    Tx(2, "كاش", "عهدة", 2000m, 2),
                    Tx(3, "عهدة مشرف", "كاش", 500m, 3)
                },
                Array.Empty<Transaction>(),
                Array.Empty<SupplierBalanceInput>(),
                Array.Empty<SmartAlert>(),
                today);

            Assert.Equal(3, board.OpenCustodyCount);
            Assert.Equal(board.CustodyAging.Count, board.OpenCustodyCount);
            Assert.Equal(1, board.NegativeCustodyCount);
            Assert.Contains("سالب", board.CustodyCountText);
            Assert.Contains("سالب", board.OldestCustodyText);

            var doc = MorningBoardReportBuilder.Build(
                board, "مكتب تجريبي", null, today);
            var custodyTable = doc.Sections.OfType<TableSection>()
                .First(t => t.Title.Contains("العهد المفتوحة"));
            // صفوف الجدول = العدّ نفسه
            Assert.Equal(board.OpenCustodyCount,
                custodyTable.Rows.Count(r => r.Kind == ReportRowKind.Data));
            Assert.Contains(custodyTable.Rows.SelectMany(r => r.Cells),
                c => (c.Text ?? string.Empty).Contains("رصيد سالب"));
            var summary = doc.Sections.OfType<SummarySection>().First();
            Assert.Contains(summary.Metrics,
                m => m.Label.Contains("رصيد سالب"));
        }

        // ---------- 5) تقارير متقدمة ومخصصة ----------

        [Fact]
        public void AdvancedReports_NonOperatingNamedInSummaryAndDetail()
        {
            var snapshot = new AdvancedReportsSnapshot
            {
                FromDate = new DateTime(2026, 1, 1),
                ToDate = new DateTime(2026, 1, 31),
                TreasuryRows = new List<AdvancedTreasuryRow>
                {
                    new() { Date = new DateTime(2026, 1, 5),
                        Type = TransactionType.Income, Amount = 4000m },
                    new() { Date = new DateTime(2026, 1, 6),
                        Type = TransactionType.Expense, Amount = 1000m },
                    new() { Date = new DateTime(2026, 1, 7),
                        Type = TransactionType.OfficeExpense, Amount = 700m,
                        IsNonOperatingOutflow = true }
                }
            };
            var analytics = AdvancedReportsReportBuilder.Compute(snapshot);
            Assert.Equal(1000m, analytics.SummaryExpense);
            Assert.Equal(700m, analytics.SummaryNonOperatingOutflow);
            Assert.Equal(3000m, analytics.SummaryNet);

            var doc = AdvancedReportsReportBuilder.Build(
                snapshot, analytics, "مكتب تجريبي", null,
                new DateTime(2026, 2, 1), null, null);
            var summary = doc.Sections.OfType<SummarySection>().First();
            Assert.Contains(summary.Metrics,
                m => m.Label.Contains("المصروفات التشغيلية"));
            Assert.Contains(summary.Metrics,
                m => m.Label.Contains("صادر غير تشغيلي"));
            Assert.Contains(summary.Metrics,
                m => m.Label.Contains("الصافي") || m.Label.Contains("صافي الربح التشغيلي"));
            var detail = doc.Sections.OfType<TableSection>()
                .First(t => t.Title.Contains("تفاصيل حركات الخزينة"));
            Assert.Contains(detail.Rows.SelectMany(r => r.Cells),
                c => (c.Text ?? string.Empty).Contains("صادر غير تشغيلي"));
            Assert.Contains(detail.Rows.SelectMany(r => r.Cells),
                c => (c.Text ?? string.Empty).Contains("منصرف تشغيلي"));
        }

        [Fact]
        public void CustomReport_RealAccountBalance_SummaryActual_Logo()
        {
            TreasuryTransaction Tx(int id, int day, TransactionType type,
                decimal amount, string? from, string? to) => new()
                {
                    Id = id, Date = new DateTime(2026, 1, day), Type = type,
                    Amount = amount, FromAccount = from, ToAccount = to
                };
            var snapshot = new List<TreasuryTransaction>
            {
                Tx(1, 1, TransactionType.Deposit, 10000m, "عميل تجريبي", "كاش"),
                Tx(2, 10, TransactionType.TreasuryTransfer, 3000m, "كاش", "حساب بنكي"),
                Tx(3, 11, TransactionType.Expense, 1000m, "كاش", "جهة تجريبية")
            };
            var cashFilters = new CustomReportFilters
            {
                FromDate = new DateTime(2026, 1, 5),
                ToDate = new DateTime(2026, 1, 31),
                ReportType = CustomReportExportBuilder.AccountMovementsReportType,
                Account = "كاش",
                Category = CustomReportExportBuilder.AllCategories
            };
            var cash = CustomReportExportBuilder.Compute(snapshot, cashFilters);
            // رصيد كاش الحقيقي: افتتاحي 10000، تحويل خارج 3000
            // ومصروف 1000 => ختامي 6000 (التحويل ينقص الحساب)
            Assert.Equal(10000m, cash.OpeningBalance);
            Assert.Equal(6000m, cash.ClosingBalance);
            Assert.Equal(-4000m, cash.NetMovement);
            Assert.Contains("الحقيقي",
                CustomReportExportBuilder.BalanceLabel(cashFilters));

            // جميع الحسابات: تسمية صادقة لا رصيد حساب
            var allFilters = new CustomReportFilters
            {
                FromDate = cashFilters.FromDate, ToDate = cashFilters.ToDate
            };
            Assert.Contains("ليس رصيد الخزينة",
                CustomReportExportBuilder.BalanceLabel(allFilters));

            // ملخص فعلي: جدول تجميعي لا تفصيل حركات + شعار
            var summaryFilters = new CustomReportFilters
            {
                FromDate = new DateTime(2026, 1, 1),
                ToDate = new DateTime(2026, 1, 31),
                ReportType = CustomReportExportBuilder.SummaryReportType
            };
            var doc = CustomReportExportBuilder.BuildDocument(
                snapshot, summaryFilters, new DateTime(2026, 2, 1),
                "مكتب تجريبي", logoPath: "logo.png");
            Assert.Equal("logo.png", doc.Header.LogoPath);
            var table = doc.Sections.OfType<TableSection>().First();
            Assert.Contains("تجميع", table.Title);
            Assert.DoesNotContain(table.Columns,
                c => c.Title.Contains("الوصف"));
            Assert.Contains(table.Rows.SelectMany(r => r.Cells),
                c => (c.Text ?? string.Empty).Contains("تحويل"));
        }

        // ---------- 6) عدد بلا كسور ----------

        [Fact]
        public void ReportNumber_NoFractionsInPdfDisplay()
        {
            Assert.Equal("12", ReportValue.FromNumber(12m).FormatForDisplay());
            Assert.Equal("1,234", ReportValue.FromNumber(1234m).FormatForDisplay());
            Assert.DoesNotContain(".", ReportValue.FromNumber(12.7m).FormatForDisplay());
            // النقود تبقى بقرشين
            Assert.Equal("12.70", ReportValue.FromMoney(12.7m).FormatForDisplay());
        }
    }
}
