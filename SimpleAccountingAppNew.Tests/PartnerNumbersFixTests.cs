using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات نطاق الشركاء والأرقام: عقد إشراف مشترك، فواتير
    /// شراء مكتب للمشروع بلا ازدواج، إعادة حساب عند التثبيت،
    /// صلاحية المعاينات/القراءات، تقرير لا يجمع لقطة تراكمية
    /// ويحذّر من التداخل ويفسّر فرق الصافي عن الأنصبة، نسبة
    /// موزونة، فلتر/إجمالي دفعات موردين موقّع، فصل الشخصي
    /// ومسحوبات الشركاء عن مصروفات التشغيل، تعريف أعلى
    /// العملاء، أسئلة AI بتعريف الخزينة الرسمي، عهد كاملة،
    /// وتقريب عرض قرشين. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class PartnerNumbersFixTests
    {
        private static AppDbContext NewContext() => new(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(
                    InMemoryEventId.TransactionIgnoredWarning))
                .Options);

        private static DateTime D(int month, int day) => new(2026, month, day);

        /// <summary>مشروعان على عقد إشراف واحد + شريك عضو في الأول.</summary>
        private static (int ContractId, int ProjectA, int ProjectB)
            SeedSharedContract(AppDbContext ctx)
        {
            var client = new Client { ClientCode = "C-T", OwnerName = "عميل تجريبي" };
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            var type = new SiteProjectType { TypeName = "سكني" };
            ctx.AddRange(client, engineer, type);
            ctx.SaveChanges();
            var contract = new ProfessionalSupervisionContract
            {
                ClientId = client.ID, EngineerId = engineer.Id,
                ContractNumber = "SUP-T"
            };
            ctx.ProfessionalSupervisionContracts.Add(contract);
            ctx.SaveChanges();
            SiteProject Project(string code, string name) => new()
            {
                ProjectCode = code, ProjectName = name,
                ClientId = client.ID, SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id,
                SupervisionContractId = contract.ID, Status = "جارٍ"
            };
            var a = Project("PRJ-A", "مشروع أول");
            var b = Project("PRJ-B", "مشروع ثانٍ");
            ctx.SiteProjects.AddRange(a, b);
            ctx.SaveChanges();
            return (contract.ID, a.Id, b.Id);
        }

        private static void AddCollection(
            AppDbContext ctx, int contractId, int clientId,
            decimal amount, DateTime date)
        {
            var tx = new Transaction
            {
                PaymentCode = Guid.NewGuid().ToString("N")[..8],
                Item = "أتعاب", Amount = amount, Date = date,
                Type = TransactionType.Income, ClientId = clientId
            };
            ctx.Transactions.Add(tx);
            ctx.SaveChanges();
            ctx.SupervisionFeeCollections.Add(new SupervisionFeeCollection
            {
                SupervisionContractId = contractId,
                TransactionId = tx.ID,
                AllocatedTo = SupervisionCollectionAllocation.Fees,
                Amount = amount
            });
            ctx.SaveChanges();
        }

        private static void AddAccrual(
            AppDbContext ctx, int contractId, int? projectId,
            decimal amount, DateTime date)
        {
            ctx.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = contractId,
                SiteProjectId = projectId,
                SourceType = SupervisionAccrualSource.ManualAdjustment,
                Amount = amount, CreatedAt = date
            });
            ctx.SaveChanges();
        }

        // ---------- عقد مشترك: تخصيص آمن أو منع ----------

        [Fact]
        public async Task SharedContract_CollectionsAllocatedByTaggedAccruals()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var (contractId, projectA, projectB) = SeedSharedContract(ctx);
            int clientId = ctx.SiteProjects.Find(projectA)!.ClientId;
            var partner = await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await service.AddMembershipAsync(partner.Id, projectA, 100m, D(1, 1));

            // استحقاقات موسومة: أول 30000 وثانٍ 10000 (حصة الأول 75%).
            AddAccrual(ctx, contractId, projectA, 30000m, D(1, 5));
            AddAccrual(ctx, contractId, projectB, 10000m, D(1, 5));
            AddCollection(ctx, contractId, clientId, 20000m, D(1, 10));

            var preview = await service.PreviewProjectAsync(
                projectA, D(1, 1), D(1, 31), 0m);
            // لا التحصيلات كاملة (20000) بل 75% منها.
            Assert.Equal(15000m, preview.CollectedRevenue);
            Assert.Equal(15000m, preview.NetProfit);
            // مستحق الأول: 30000 − 15000 محصّل مخصص.
            Assert.Equal(15000m, preview.UndistributedReceivable);
            Assert.Contains(preview.Warnings,
                w => w.Contains("مشترك") && w.Contains("75"));
        }

        [Fact]
        public async Task SharedContract_UntaggedAccrual_PreventsMisleadingPreview()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var (contractId, projectA, _) = SeedSharedContract(ctx);
            int clientId = ctx.SiteProjects.Find(projectA)!.ClientId;
            AddAccrual(ctx, contractId, projectA, 30000m, D(1, 5));
            AddAccrual(ctx, contractId, null, 5000m, D(1, 6));
            AddCollection(ctx, contractId, clientId, 20000m, D(1, 10));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.PreviewProjectAsync(
                    projectA, D(1, 1), D(1, 31), 0m));
            Assert.Contains("مشترك", ex.Message);
            Assert.Contains("غير موسومة", ex.Message);
        }

        // ---------- فواتير شراء مكتب للمشروع ----------

        [Fact]
        public async Task OfficePurchaseInvoices_EnterProjectCost_WithoutDuplication()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var (contractId, projectA, _) = SeedSharedContract(ctx);
            // مشروع واحد فقط على العقد حتى لا يتداخل التخصيص.
            var other = ctx.SiteProjects
                .Single(p => p.Id != projectA);
            other.SupervisionContractId = null;
            ctx.SaveChanges();
            int clientId = ctx.SiteProjects.Find(projectA)!.ClientId;
            var partner = await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await service.AddMembershipAsync(partner.Id, projectA, 100m, D(1, 1));
            AddAccrual(ctx, contractId, projectA, 50000m, D(1, 5));
            AddCollection(ctx, contractId, clientId, 50000m, D(1, 10));

            var supplier = new SupplierOrContractor { Name = "مورد تجريبي" };
            ctx.SuppliersOrContractors.Add(supplier);
            ctx.SaveChanges();
            PurchaseInvoice Invoice(string number, decimal amount,
                DateTime date, PurchaseInvoicePayer payer) => new()
            {
                InvoiceNumber = number, InvoiceDate = date,
                SupplierOrContractorId = supplier.ID,
                ClientId = clientId, TotalAmount = amount,
                Payer = payer, SiteProjectId = projectA
            };
            ctx.PurchaseInvoices.AddRange(
                Invoice("INV-1", 8000m, D(1, 12), PurchaseInvoicePayer.Office),
                // يطابقها مصروف موقع أدناه: تُحسب مرة واحدة.
                Invoice("INV-2", 2000m, D(1, 13), PurchaseInvoicePayer.Office),
                // دفع عميل مباشرة: ليست تكلفة مكتب.
                Invoice("INV-3", 7000m, D(1, 14),
                    PurchaseInvoicePayer.ClientDirectPaid));
            ctx.SiteProjectExpenses.Add(new SiteProjectExpense
            {
                SiteProjectId = projectA, Date = D(1, 13),
                Description = "نفس شراء INV-2", Amount = 2000m,
                PaidBy = SiteExpensePaidBy.Office,
                ExpenseKind = SiteExpenseKind.ProjectCost
            });
            ctx.SaveChanges();

            var preview = await service.PreviewProjectAsync(
                projectA, D(1, 1), D(1, 31), 0m);
            // تكلفة = 8000 فاتورة + 2000 مرة واحدة = 10000.
            Assert.Equal(10000m, preview.DirectCosts);
            Assert.Equal(40000m, preview.NetProfit);
            Assert.Contains(preview.Warnings,
                w => w.Contains("فواتير شراء مكتب") && w.Contains("8000"));
            Assert.Contains(preview.Warnings,
                w => w.Contains("ازدواج"));
        }

        // ---------- التثبيت يعيد الحساب ----------

        [Fact]
        public async Task Commit_Recalculates_AndRejectsStalePreview()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 100m, D(1, 1), 0m, 0m);
            ctx.Transactions.Add(new Transaction
            {
                PaymentCode = "T1", Item = "وارد", Amount = 10000m,
                Date = D(1, 10), Type = TransactionType.Income
            });
            ctx.SaveChanges();

            var preview = await service.PreviewPeriodAsync(
                D(1, 1), D(1, 31), 0m);
            Assert.Equal(10000m, preview.NetProfit);

            // تغيّرت البيانات بعد المعاينة: التثبيت يُرفض ولا يحفظ شيئًا.
            ctx.Transactions.Add(new Transaction
            {
                PaymentCode = "T2", Item = "وارد", Amount = 5000m,
                Date = D(1, 20), Type = TransactionType.Income
            });
            ctx.SaveChanges();
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CommitDistributionAsync(preview, "اختبار"));
            Assert.Contains("تغيّرت البيانات بعد المعاينة", ex.Message);
            Assert.Empty(ctx.PartnerDistributions.ToList());

            // معاينة جديدة بالأرقام الحالية تُثبَّت.
            var fresh = await service.PreviewPeriodAsync(
                D(1, 1), D(1, 31), 0m);
            var distribution = await service.CommitDistributionAsync(
                fresh, "اختبار");
            Assert.Equal(15000m, distribution.NetProfit);
        }

        // ---------- صلاحية المعاينات والقراءات ----------

        [Fact]
        public async Task PartnerReadsAndPreviews_RequireManagePartners()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var partner = await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 100m, D(1, 1), 0m, 0m);
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = new User
                {
                    Username = "محاسب تجريبي", Role = UserRole.Accountant
                };
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.PreviewPeriodAsync(D(1, 1), D(1, 31), 0m));
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.PreviewProjectAsync(1, D(1, 1), D(1, 31), 0m));
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.CurrentBalanceAsync(partner.Id));
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.SharesAtAsync(partner.Id, D(1, 15)));

                CurrentUser.LoggedInUser = new User
                {
                    Username = "مدير تجريبي", Role = UserRole.Manager
                };
                Assert.Equal(100m,
                    await service.SharesAtAsync(partner.Id, D(1, 15)));
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
        }

        // ---------- تقرير: فرق مفسّر ونسبة موزونة ----------

        [Fact]
        public async Task PartnerReport_NetVersusSharesDifferenceExplained()
        {
            using var ctx = NewContext();
            ctx.Partners.Add(new Partner { Id = 1, Name = "شريك" });
            // صافي 10000 وأنصبة 6000 فقط (عضوية 60%).
            ctx.PartnerDistributions.Add(new PartnerDistribution
            {
                Id = 1, Scope = PartnerDistributionScope.Period,
                PeriodFrom = D(1, 1), PeriodTo = D(1, 31),
                DistributionDate = D(2, 1),
                CollectedRevenue = 10000m, NetProfit = 10000m,
                UndistributedReceivable = 3000m
            });
            ctx.PartnerDistributionLines.Add(new PartnerDistributionLine
            {
                DistributionId = 1, PartnerId = 1,
                SharePercent = 60m, Amount = 6000m
            });
            ctx.SaveChanges();

            var doc = await new PartnerReportExportService(ctx)
                .BuildPartnerReportDocumentAsync(D(2, 1), D(2, 28));
            var summary = doc.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الفترة");
            decimal Metric(string label) =>
                summary.Metrics.Single(m => m.Label == label).Value.Number ?? -1m;
            Assert.Equal(10000m, Metric("ربح صافٍ موزع"));
            Assert.Equal(6000m, Metric("إجمالي أنصبة الشركاء بالفترة"));
            Assert.Equal(4000m, Metric(
                "جزء غير موزع من صافي الربح (صافي الربح − مجموع الأنصبة)"));
            Assert.Contains(doc.Sections.OfType<TextSection>(),
                s => s.Title == "تحذيرات وتسوية"
                     && s.Paragraphs.Any(t => t.Contains("جزء غير موزع")));
            // عمود المستحق غير قابل للجمع (لقطة تراكمية).
            var table = doc.Sections.OfType<TableSection>()
                .Single(t => t.Title == "التوزيعات بالفترة");
            Assert.False(table.Columns.Single(
                c => c.Key == "undistributed").IsSummable);
        }

        [Fact]
        public void WeightedSharePercent_IsAmountWeighted_NotArithmeticMean()
        {
            // توزيعان: نصيب 900 من صافي 1000 (90%) و100 من
            // 9000 (~1%): المتوسط الحسابي ~45% والموزونة 10%.
            Assert.Equal(10m,
                PartnerReportExportService.WeightedSharePercent(1000m, 10000m));
            Assert.Equal(0m,
                PartnerReportExportService.WeightedSharePercent(100m, 0m));
        }

        // ---------- أرقام: دفعات موردين ----------

        [Fact]
        public void SupplierInvoicesOutstanding_IsSignedLikeStatement()
        {
            var invoices = new[]
            {
                new PurchaseInvoice { ID = 1, TotalAmount = 10000m },
                // مدفوعة زيادة: بواقيها −2000 تخصم من الإجمالي.
                new PurchaseInvoice { ID = 2, TotalAmount = 5000m },
                new PurchaseInvoice { ID = 3, TotalAmount = 3000m }
            };
            var paid = new Dictionary<int, decimal>
            {
                [1] = 4000m, [2] = 7000m
            };
            // 6000 − 2000 + 3000 = 7000 لا 9000 (موجبة فقط).
            Assert.Equal(7000m,
                FinancialSummaryService.SupplierInvoicesOutstandingTotal(
                    invoices, paid));
        }

        // ---------- أرقام: شخصي ومسحوبات شركاء ----------

        [Fact]
        public void TreasurySummary_SeparatesPersonalAndPartnerWithdrawals()
        {
            var rows = new[]
            {
                new TreasuryTransaction
                {
                    Id = 1, Type = TransactionType.Income, Amount = 20000m,
                    FromAccount = "عميل", ToAccount = "كاش"
                },
                new TreasuryTransaction
                {
                    Id = 2, Type = TransactionType.Expense, Amount = 3000m,
                    FromAccount = "كاش", ToAccount = "مورد"
                },
                // مرآة شخصي مرتبطة بمصروف شخصي رقم 9.
                new TreasuryTransaction
                {
                    Id = 3, Type = TransactionType.OfficeExpense,
                    Amount = 1000m, FromAccount = "كاش",
                    ToAccount = "مصروفات مكتب", RelatedAccountId = 9
                },
                // مصروف مكتب حقيقي يبقى تشغيليًا.
                new TreasuryTransaction
                {
                    Id = 4, Type = TransactionType.OfficeExpense,
                    Amount = 2000m, FromAccount = "كاش",
                    ToAccount = "مصروفات مكتب", RelatedAccountId = 10
                },
                // مسحوبات شريك.
                new TreasuryTransaction
                {
                    Id = 5, Type = TransactionType.Withdrawal,
                    Amount = 4000m, FromAccount = "كاش",
                    ToAccount = "شريك: شريك تجريبي"
                }
            };
            var totals = FinancialSummaryService.SummarizeTreasury(
                rows, new HashSet<int> { 9 });
            Assert.Equal(20000m, totals.Operating.Income);
            Assert.Equal(5000m, totals.Operating.Expense);
            Assert.Equal(5000m, totals.NonOperatingOutflow);
            Assert.Equal(2, totals.NonOperatingCount);
        }

        [Fact]
        public void TreasuryExpenseDocument_ExcludesNonOperating()
        {
            var rows = new List<TreasuryTransaction>
            {
                new()
                {
                    Id = 1, Date = D(1, 10), Type = TransactionType.Expense,
                    Amount = 3000m, Description = "مصروف تشغيل",
                    FromAccount = "كاش", ToAccount = "مورد"
                },
                new()
                {
                    Id = 2, Date = D(1, 11), Type = TransactionType.Withdrawal,
                    Amount = 4000m, Description = "مسحوبات شريك",
                    FromAccount = "كاش", ToAccount = "شريك: شريك تجريبي"
                }
            };
            var doc = TreasuryExportBuilder.BuildExpenseDocument(
                rows, D(1, 1), D(1, 31), D(2, 1));
            var summary = doc.Sections.OfType<SummarySection>().Single();
            Assert.Equal(3000m, summary.Metrics
                .Single(m => m.Label.StartsWith("إجمالي")).Value.Number);
            Assert.Contains(doc.Sections.OfType<TextSection>(),
                s => s.Paragraphs.Any(t => t.Contains("غير تشغيلي")));
        }

        // ---------- أرقام: أعلى العملاء ----------

        [Fact]
        public void TopClients_ClientRevenueDefinition()
        {
            AdvancedTransactionRow Row(int client, TransactionType type,
                decimal amount) => new()
                {
                    Date = D(1, 10), Type = type, Amount = amount,
                    ClientId = client, ClientName = $"عميل {client}"
                };
            var snapshot = new AdvancedReportsSnapshot
            {
                FromDate = D(1, 1), ToDate = D(1, 31),
                TransactionRows = new List<AdvancedTransactionRow>
                {
                    Row(1, TransactionType.Income, 8000m),
                    Row(1, TransactionType.CustomerPayment, 2000m),
                    // إيداع ومرآة وسحب: خارج تعريف أعلى العملاء.
                    Row(1, TransactionType.Deposit, 50000m),
                    Row(1, TransactionType.SupervisionFeeAccrual, 9000m),
                    Row(1, TransactionType.Withdrawal, 7000m),
                    Row(1, TransactionType.CostOfPurchase, 3000m),
                    // عميل بلا إيراد محصّل لا يظهر في الأعلى.
                    Row(2, TransactionType.Deposit, 99999m),
                    Row(2, TransactionType.Expense, 1000m)
                }
            };
            var analytics = AdvancedReportsReportBuilder.Compute(snapshot);
            Assert.Equal(1, analytics.TopClientsTotalCount);
            var top = Assert.Single(analytics.TopClients);
            Assert.Equal(10000m, top.TotalIncome);
            Assert.Equal(3000m, top.TotalExpense);
            Assert.Equal(7000m, top.TotalAmount);
            Assert.Contains("وارد + دفع عميل",
                AdvancedReportsReportBuilder.TopClientsDefinition);
        }

        // ---------- أرقام: أسئلة AI بتعريف الخزينة الرسمي ----------

        [Fact]
        public void ReadyTreasurySql_OfficialDefinitionOnly()
        {
            foreach (var sql in new[]
                     {
                         GeminiAIService.TotalTreasurySql,
                         GeminiAIService.AllAccountsSql
                     })
            {
                Assert.DoesNotContain("TreasuryAccounts", sql);
                Assert.Contains("كاش", sql);
                Assert.Contains("حساب بنكي", sql);
                Assert.Contains("محفظة", sql);
                Assert.Contains("عهدة", sql);
                // مرآة أتعاب الإشراف مستبعدة برقم نوعها.
                Assert.Contains(
                    ((int)TransactionType.SupervisionFeeAccrual).ToString(),
                    sql);
            }
        }

        [Fact]
        public void ReadyTreasurySql_ExecutesToOfficialBalance()
        {
            var dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(), $"ai-ready-{Guid.NewGuid():N}"));
            try
            {
                var path = Path.Combine(dir.FullName, "synthetic.db");
                using var connection = new SqliteConnection(
                    $"Data Source={path};Pooling=False");
                connection.Open();
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText =
                        "CREATE TABLE TreasuryTransactions " +
                        "(Id INTEGER, Date TEXT, Type INTEGER, " +
                        "Amount TEXT, FromAccount TEXT, ToAccount TEXT);" +
                        // كاش +10000، بنك +5000، محفظة +1000، عهدة +2000
                        "INSERT INTO TreasuryTransactions VALUES " +
                        "(1,'2026-01-01',0,'10000','عميل','كاش')," +
                        "(2,'2026-01-01',0,'5000','عميل','حساب بنكي')," +
                        "(3,'2026-01-01',0,'1000','عميل','محفظة')," +
                        "(4,'2026-01-01',0,'2000','كاش','عهدة موظف')," +
                        // حساب غير رسمي ومرآة: خارجان من الرسمي.
                        "(5,'2026-01-01',0,'77777','عميل','حساب آخر')," +
                        $"(6,'2026-01-01',{(int)TransactionType.SupervisionFeeAccrual},'88888','عميل','كاش');";
                    cmd.ExecuteNonQuery();
                }
                using var query = connection.CreateCommand();
                query.CommandText = GeminiAIService.TotalTreasurySql;
                // 10000+5000+1000+2000(عهدة) −2000(خرج من كاش للعهدة)
                // = 16000 — التحويل الداخلي لا يغيّر الرسمي.
                Assert.Equal(16000m,
                    Convert.ToDecimal(query.ExecuteScalar()));
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir.FullName, recursive: true); }
                catch { /* مؤقت */ }
            }
        }

        // ---------- أرقام: عهد كاملة وتقريب قرشين ----------

        [Fact]
        public void CustodyBreakdown_IncludesBareAndNonEmployeeAccounts()
        {
            var rows = new[]
            {
                new TreasuryTransaction
                {
                    Type = TransactionType.Transfer, Amount = 1000m,
                    FromAccount = "كاش", ToAccount = "عهدة"
                },
                new TreasuryTransaction
                {
                    Type = TransactionType.Transfer, Amount = 500m,
                    FromAccount = "كاش", ToAccount = "عهدة مقاول خارجي"
                },
                new TreasuryTransaction
                {
                    Type = TransactionType.Expense, Amount = 200m,
                    FromAccount = "عهدة مقاول خارجي", ToAccount = "رسوم"
                }
            };
            var breakdown = TreasuryBalanceService.GetBreakdown(rows);
            Assert.Equal(1300m, breakdown.Custody);
            Assert.Equal(1000m, breakdown.CustodyByPerson["عهدة"]);
            Assert.Equal(300m,
                breakdown.CustodyByPerson["عهدة مقاول خارجي"]);
        }

        [Fact]
        public void MoneyDisplay_TwoPiastersInTreasuryAndAdvancedReports()
        {
            var root = FindRepoRoot();
            foreach (var relative in new[]
                     {
                         "Views/TreasuryReportsPageContent.xaml",
                         "Views/AdvancedReportsWindowContent.xaml"
                     })
            {
                var xaml = File.ReadAllText(Path.Combine(root, relative));
                Assert.DoesNotContain("N0", xaml);
                Assert.Contains("N2", xaml);
            }
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            return dir?.FullName
                   ?? throw new InvalidOperationException("جذر المشروع غير موجود");
        }
    }
}
