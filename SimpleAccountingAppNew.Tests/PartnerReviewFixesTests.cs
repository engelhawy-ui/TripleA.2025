using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات مراجعة الشركاء: قيد تسوية موقّع بسبب إلزامي
    /// وصلاحية، مطابقة فاتورة/مصروف مستهلِكة، مشروع مؤرشف
    /// موسوم باسم احتياطي، منع تثبيت/مسحوب مستقبلي، مقابل
    /// عمل صامت مرفوض، تكرار اسم عند التعديل بمعاملة ذرية،
    /// عهدة باسم صاحبها في قائمة حساب الصرف، تحميل لا سالب،
    /// تجميع بهوية الموضوع، وعضوية لم تبدأ. بيانات اصطناعية.
    /// لا تغيير لافتراضات النسبة/النطاق/رأس المال/الخسارة.
    /// </summary>
    [Collection("PermissionService")]
    public class PartnerReviewFixesTests
    {
        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static AppDbContext NewContext() => new(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(
                    InMemoryEventId.TransactionIgnoredWarning))
                .Options);

        private static DateTime D(int month, int day) => new(2026, month, day);

        private static SiteProject SeedProject(
            AppDbContext ctx, int id = 1, string name = "مشروع تجريبي",
            bool archived = false, int clientId = 7)
        {
            var project = new SiteProject
            {
                Id = id,
                ProjectCode = $"PRJ-T{id}",
                ProjectName = name,
                ClientId = clientId,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = 1,
                Status = archived ? "مؤرشفة" : "جارٍ",
                IsArchived = archived
            };
            ctx.SiteProjects.Add(project);
            ctx.SaveChanges();
            return project;
        }

        private static void AddIncome(
            AppDbContext ctx, int? clientId, decimal amount, DateTime date)
        {
            ctx.Transactions.Add(new Transaction
            {
                PaymentCode = Guid.NewGuid().ToString("N")[..8],
                Item = "بند تجريبي",
                Amount = amount,
                Date = date,
                Type = TransactionType.Income,
                ClientId = clientId
            });
            ctx.SaveChanges();
        }

        // ---------- قيد تسوية موقّع ----------

        [Fact]
        public async Task Adjustment_SignedMandatoryReasonPermissionNoFuture()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var partner = await service.AddPartnerAsync(
                "شريك تسوية", PartnerKind.Silent, 100m, D(1, 1), 0m, 0m);

            var credit = await service.RecordAdjustmentAsync(
                partner.Id, 500m, D(1, 10), "تصحيح نصيب سابق");
            var debit = await service.RecordAdjustmentAsync(
                partner.Id, -200m, D(1, 11), "استرداد مبلغ زائد");
            Assert.Equal(PartnerCurrentEntryKind.Adjustment, credit.Kind);
            Assert.Equal(500m, credit.Amount);
            Assert.Equal(-200m, debit.Amount);
            Assert.Contains("تصحيح نصيب سابق", credit.Description);
            Assert.Equal(300m, await service.CurrentBalanceAsync(partner.Id));
            // بلا حركة خزينة: التسوية تصحيح جارٍ لا صرف نقدي.
            Assert.Empty(ctx.TreasuryTransactions.ToList());

            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.RecordAdjustmentAsync(
                    partner.Id, 0m, D(1, 12), "سبب"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.RecordAdjustmentAsync(
                    partner.Id, 100m, D(1, 12), "  "));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.RecordAdjustmentAsync(
                    partner.Id, 100m, DateTime.Today.AddDays(1), "سبب"));

            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = new User
                {
                    Username = "محاسب تجريبي", Role = UserRole.Accountant
                };
                await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                    service.RecordAdjustmentAsync(
                        partner.Id, 100m, D(1, 12), "سبب"));
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
            Assert.Equal(300m, await service.CurrentBalanceAsync(partner.Id));
        }

        // ---------- مطابقة فاتورة/مصروف مستهلِكة ----------

        [Fact]
        public async Task InvoiceExpenseMatching_IsConsumedOneToOne()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var project = SeedProject(ctx);
            var partner = await service.AddPartnerAsync(
                "عضو", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await service.AddMembershipAsync(partner.Id, project.Id, 100m, D(1, 1));
            AddIncome(ctx, project.ClientId, 50000m, D(1, 10));

            ctx.SiteProjectExpenses.Add(new SiteProjectExpense
            {
                SiteProjectId = project.Id, Date = D(1, 13),
                Description = "شراء مسجل مصروفًا", Amount = 2000m,
                PaidBy = SiteExpensePaidBy.Office,
                ExpenseKind = SiteExpenseKind.ProjectCost
            });
            PurchaseInvoice Invoice(string number) => new()
            {
                InvoiceNumber = number, InvoiceDate = D(1, 13),
                SupplierOrContractorId = 1, ClientId = project.ClientId,
                TotalAmount = 2000m, Payer = PurchaseInvoicePayer.Office,
                SiteProjectId = project.Id
            };
            ctx.PurchaseInvoices.AddRange(Invoice("INV-A"), Invoice("INV-B"));
            ctx.SaveChanges();

            // مصروف واحد يطابق فاتورة واحدة فقط: التكلفة =
            // 2000 مصروف + 2000 فاتورة ثانية = 4000، لا 2000.
            var preview = await service.PreviewProjectAsync(
                project.Id, D(1, 1), D(1, 31), 0m);
            Assert.Equal(4000m, preview.DirectCosts);
            Assert.Contains(preview.Warnings,
                w => w.Contains("ازدواج") && w.Contains("فاتورة واحدة فقط"));

            // مصروف ثانٍ مماثل: الفاتورتان تُطابَقان معًا.
            ctx.SiteProjectExpenses.Add(new SiteProjectExpense
            {
                SiteProjectId = project.Id, Date = D(1, 13),
                Description = "شراء ثانٍ", Amount = 2000m,
                PaidBy = SiteExpensePaidBy.Office,
                ExpenseKind = SiteExpenseKind.ProjectCost
            });
            ctx.SaveChanges();
            var matched = await service.PreviewProjectAsync(
                project.Id, D(1, 1), D(1, 31), 0m);
            Assert.Equal(4000m, matched.DirectCosts);
            Assert.Contains(matched.Warnings,
                w => w.Contains("4000") && w.Contains("ازدواج"));
        }

        // ---------- مشروع مؤرشف موسوم واسم احتياطي ----------

        [Fact]
        public async Task ArchivedProject_LabeledInPreviewAndReportWithFallback()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var project = SeedProject(
                ctx, id: 10, name: "مشروع قديم", archived: true);
            SeedProject(ctx, id: 11, name: "", archived: true);
            var partner = await service.AddPartnerAsync(
                "عضو", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await service.AddMembershipAsync(partner.Id, project.Id, 100m, D(1, 1));
            AddIncome(ctx, project.ClientId, 10000m, D(1, 10));

            var preview = await service.PreviewProjectAsync(
                project.Id, D(1, 1), D(1, 31), 0m);
            Assert.Contains(preview.Warnings,
                w => w.Contains("مشروع قديم") && w.Contains("مؤرشف"));

            ctx.PartnerDistributions.AddRange(
                new PartnerDistribution
                {
                    Id = 1, Scope = PartnerDistributionScope.Project,
                    SiteProjectId = 10, PeriodFrom = D(1, 1),
                    PeriodTo = D(1, 31), DistributionDate = D(2, 1),
                    CollectedRevenue = 10000m, NetProfit = 10000m
                },
                new PartnerDistribution
                {
                    Id = 2, Scope = PartnerDistributionScope.Project,
                    SiteProjectId = 11, PeriodFrom = D(1, 1),
                    PeriodTo = D(1, 31), DistributionDate = D(2, 1),
                    NetProfit = 1000m
                },
                new PartnerDistribution
                {
                    Id = 3, Scope = PartnerDistributionScope.Project,
                    SiteProjectId = 999, PeriodFrom = D(1, 1),
                    PeriodTo = D(1, 31), DistributionDate = D(2, 1),
                    NetProfit = 500m
                });
            ctx.SaveChanges();

            var doc = await new PartnerReportExportService(ctx)
                .BuildPartnerReportDocumentAsync(D(2, 1), D(2, 28));
            var table = doc.Sections.OfType<TableSection>()
                .Single(t => t.Title == "التوزيعات بالفترة");
            Assert.Contains(table.Rows,
                r => r.Cells.Any(c => c.Text == "مشروع قديم (مؤرشف)"));
            Assert.Contains(table.Rows,
                r => r.Cells.Any(c => c.Text == "مشروع #11 (مؤرشف)"));
            Assert.Contains(table.Rows,
                r => r.Cells.Any(c => c.Text == "مشروع #999"));
            Assert.Equal("مشروع قديم (مؤرشف)",
                PartnerReportExportService.ProjectDisplayName(
                    10, "مشروع قديم", true));
        }

        // ---------- منع تثبيت/مسحوب مستقبلي ----------

        [Fact]
        public async Task FutureCommitAndWithdrawal_Rejected()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var partner = await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 100m,
                DateTime.Today.AddDays(-30), 0m, 0m);
            AddIncome(ctx, null, 10000m, DateTime.Today);

            var preview = await service.PreviewPeriodAsync(
                DateTime.Today.AddDays(-10), DateTime.Today.AddDays(7), 0m);
            Assert.Contains(preview.Warnings, w => w.Contains("لم تنتهِ بعد"));
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CommitDistributionAsync(preview, "اختبار"));
            Assert.Contains("لم تنتهِ بعد", ex.Message);
            Assert.Empty(ctx.PartnerDistributions.ToList());

            await service.RecordAdjustmentAsync(
                partner.Id, 5000m, DateTime.Today, "رصيد افتتاحي تجريبي");
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.RecordWithdrawalAsync(
                    partner.Id, 1000m, DateTime.Today.AddDays(1),
                    "كاش", null));
            Assert.Empty(ctx.TreasuryTransactions.ToList());

            var entry = await service.RecordWithdrawalAsync(
                partner.Id, 1000m, DateTime.Today, "كاش", null);
            Assert.NotNull(entry.TreasuryTransactionId);
            Assert.Equal(4000m, await service.CurrentBalanceAsync(partner.Id));
        }

        // ---------- مقابل عمل صامت ----------

        [Fact]
        public async Task SilentWorkCompensation_RejectedAndLegacyWarnedNotCounted()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.AddPartnerAsync(
                    "صامت بمقابل", PartnerKind.Silent, 50m, D(1, 1), 1000m, 0m));
            Assert.Empty(ctx.Partners.ToList());

            var working = await service.AddPartnerAsync(
                "عامل", PartnerKind.Working, 50m, D(1, 1), 3000m, 0m);
            var silent = await service.AddPartnerAsync(
                "صامت", PartnerKind.Silent, 50m, D(1, 1), 0m, 0m);

            // تحويل العامل لصامت مع بقاء مقابل عمله يُرفض ولا يتغير شيء.
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.UpdatePartnerAsync(
                    working.Id, "عامل", PartnerKind.Silent, 99m,
                    D(2, 1), 3000m, 0m));
            var unchanged = await ctx.Partners.FindAsync(working.Id);
            Assert.Equal(PartnerKind.Working, unchanged!.Kind);
            Assert.Equal(3000m, unchanged.WorkCompensationMonthly);
            Assert.Equal(50m, await service.SharesAtAsync(working.Id, D(2, 15)));

            // بيانات قديمة: مقابل مسجل لصامت يُحذَّر منه ولا يُحسب.
            var legacy = await ctx.Partners.FindAsync(silent.Id);
            legacy!.WorkCompensationMonthly = 2000m;
            ctx.SaveChanges();
            AddIncome(ctx, null, 20000m, D(1, 15));
            var preview = await service.PreviewPeriodAsync(
                D(1, 1), D(1, 31), 0m);
            Assert.Equal(3000m, preview.DirectCosts);
            Assert.Equal(17000m, preview.NetProfit);
            Assert.Single(preview.WorkCompensationLines);
            Assert.Contains(preview.Warnings,
                w => w.Contains("الصامت") && w.Contains("لم يُخصم"));

            var distribution = await service.CommitDistributionAsync(
                preview, "اختبار");
            Assert.All(ctx.PartnerDistributionLines.ToList(),
                l => Assert.Equal(distribution.Id, l.DistributionId));
            Assert.All(ctx.PartnerCurrentEntries.ToList(),
                e => Assert.Equal(distribution.Id, e.DistributionId));
        }

        // ---------- تكرار اسم تعديلًا ومعاملة ذرية ----------

        [Fact]
        public async Task DuplicateNameOnEdit_RejectedAtomically()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var first = await service.AddPartnerAsync(
                "أحمد تجريبي", PartnerKind.Working, 60m, D(1, 1), 1000m, 5000m);
            var second = await service.AddPartnerAsync(
                "شريك ثانٍ", PartnerKind.Silent, 40m, D(1, 1), 0m, 0m);
            int periodsBefore = ctx.PartnerSharePeriods.Count();

            // اسم مكرر بصياغة مطبّعة مختلفة عند التعديل: يُرفض
            // ولا تتغير الأسهم ولا أي حقل (حفظ ذري واحد).
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.UpdatePartnerAsync(
                    second.Id, "احمد تجريبي", PartnerKind.Working, 99m,
                    D(2, 1), 1500m, 7000m));
            var unchanged = await ctx.Partners.FindAsync(second.Id);
            Assert.Equal("شريك ثانٍ", unchanged!.Name);
            Assert.Equal(PartnerKind.Silent, unchanged.Kind);
            Assert.Equal(0m, unchanged.WorkCompensationMonthly);
            Assert.Equal(0m, unchanged.CapitalAmount);
            Assert.Equal(40m, await service.SharesAtAsync(second.Id, D(2, 15)));
            Assert.Equal(periodsBefore, ctx.PartnerSharePeriods.Count());

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AddPartnerAsync(
                    "أحمد  تجريبي", PartnerKind.Silent, 1m, D(1, 1), 0m, 0m));

            // تعديل صحيح يطبق الكل معًا بسريان الأسهم.
            await service.UpdatePartnerAsync(
                second.Id, "شريك ثانٍ معدّل", PartnerKind.Working, 45m,
                D(2, 1), 1500m, 7000m);
            var updated = await ctx.Partners.FindAsync(second.Id);
            Assert.Equal("شريك ثانٍ معدّل", updated!.Name);
            Assert.Equal(PartnerKind.Working, updated.Kind);
            Assert.Equal(1500m, updated.WorkCompensationMonthly);
            Assert.Equal(7000m, updated.CapitalAmount);
            Assert.Equal(40m, await service.SharesAtAsync(second.Id, D(1, 15)));
            Assert.Equal(45m, await service.SharesAtAsync(second.Id, D(2, 15)));
            Assert.Equal(60m, await service.SharesAtAsync(first.Id, D(2, 15)));
        }

        // ---------- اسم عهدة وقائمة حساب صرف ----------

        [Fact]
        public async Task Withdrawal_NamedCustodyAndOfficialAccountsOnly()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            ctx.Employees.Add(new Employee
            {
                Id = 5, Name = "مشرف تجريبي", Status = EmployeeStatus.Active
            });
            ctx.SaveChanges();
            var partner = await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 100m, D(1, 1), 0m, 0m);
            await service.RecordAdjustmentAsync(
                partner.Id, 10000m, D(1, 5), "رصيد تجريبي");

            var entry = await service.RecordWithdrawalAsync(
                partner.Id, 1000m, D(1, 10), "عهدة مشرف تجريبي", null);
            var treasury = await ctx.TreasuryTransactions
                .SingleAsync(t => t.Id == entry.TreasuryTransactionId);
            Assert.Equal("عهدة مشرف تجريبي", treasury.FromAccount);
            Assert.Equal(5, treasury.EmployeeId);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.RecordWithdrawalAsync(
                    partner.Id, 500m, D(1, 11), "عهدة", null));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.RecordWithdrawalAsync(
                    partner.Id, 500m, D(1, 11), "خزينة جانبية", null));
            Assert.Single(ctx.TreasuryTransactions.ToList());
            Assert.Equal(9000m, await service.CurrentBalanceAsync(partner.Id));
        }

        // ---------- تحميل لا سالب ----------

        [Fact]
        public async Task Overhead_NeverNegative()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            await service.AddPartnerAsync(
                "شريك", PartnerKind.Silent, 100m, D(1, 1), 0m, 0m);
            // مرتجع/استرداد تجاوز الإيراد: المحصّل سالب.
            AddIncome(ctx, null, -1000m, D(1, 15));

            var preview = await service.PreviewPeriodAsync(
                D(1, 1), D(1, 31), 10m);
            Assert.Equal(-1000m, preview.CollectedRevenue);
            Assert.Equal(0m, preview.OverheadAmount);
            Assert.Equal(-1000m, preview.NetProfit);
            Assert.Contains(preview.Warnings,
                w => w.Contains("التحميل") && w.Contains("صفر"));
            Assert.Contains("لا يكون سالبًا", preview.DefinitionNote);
        }

        [Fact]
        public async Task Overhead_AllocatedToPositiveSegmentsOnly()
        {
            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var project = SeedProject(ctx);
            var january = await service.AddPartnerAsync(
                "عضو يناير", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            var february = await service.AddPartnerAsync(
                "عضو فبراير", PartnerKind.Silent, 0m, D(1, 1), 0m, 0m);
            await service.AddMembershipAsync(
                january.Id, project.Id, 100m, D(1, 1), D(1, 31));
            await service.AddMembershipAsync(
                february.Id, project.Id, 100m, D(2, 1));
            AddIncome(ctx, project.ClientId, 10000m, D(1, 10));
            AddIncome(ctx, project.ClientId, -2000m, D(2, 10));

            // محصّل 8000 وتحميل 10% = 800 كله على مقطع يناير
            // الموجب: يناير 9200 وفبراير −2000 بلا تحميل سالب.
            var preview = await service.PreviewProjectAsync(
                project.Id, D(1, 1), D(2, 28), 10m);
            Assert.Equal(8000m, preview.CollectedRevenue);
            Assert.Equal(800m, preview.OverheadAmount);
            Assert.Equal(7200m, preview.NetProfit);
            Assert.Equal(9200m,
                preview.Lines.Single(l => l.PartnerId == january.Id).Amount);
            Assert.Equal(-2000m,
                preview.Lines.Single(l => l.PartnerId == february.Id).Amount);
            Assert.Contains(preview.Warnings,
                w => w.Contains("مقطع إيراده سالب"));
        }

        // ---------- تجميع بهوية ----------

        [Fact]
        public void Aggregation_BySubjectIdentityNotDisplayName()
        {
            var distributions = new[]
            {
                new PartnerDistribution
                {
                    Id = 1, Scope = PartnerDistributionScope.Project,
                    SiteProjectId = 10, NetProfit = 10000m
                },
                new PartnerDistribution
                {
                    Id = 2, Scope = PartnerDistributionScope.Project,
                    SiteProjectId = 11, NetProfit = 20000m
                },
                new PartnerDistribution
                {
                    Id = 3, Scope = PartnerDistributionScope.Period,
                    SiteProjectId = null, NetProfit = 5000m
                }
            };
            var lines = new[]
            {
                new PartnerDistributionLine
                {
                    DistributionId = 1, PartnerId = 1, Amount = 6000m
                },
                new PartnerDistributionLine
                {
                    DistributionId = 2, PartnerId = 1, Amount = 10000m
                },
                new PartnerDistributionLine
                {
                    DistributionId = 3, PartnerId = 1, Amount = 2500m
                }
            };

            // مشروعان قد يحملان الاسم نفسه (أحدهما «فترة عامة»):
            // الهوية تفصلهما عن بعضهما وعن توزيع الفترة.
            var aggregates = PartnerReportExportService
                .AggregateLinesBySubjectIdentity(distributions, lines);
            Assert.Equal(3, aggregates.Count);
            Assert.Equal(10000m, aggregates.Single(
                a => a.SiteProjectId == 10).SubjectNetProfit);
            Assert.Equal(20000m, aggregates.Single(
                a => a.SiteProjectId == 11).SubjectNetProfit);
            Assert.Equal(5000m, aggregates.Single(
                a => a.Scope == PartnerDistributionScope.Period)
                .SubjectNetProfit);
            Assert.Equal(60m, PartnerReportExportService.WeightedSharePercent(
                aggregates.Single(a => a.SiteProjectId == 10).Amount,
                aggregates.Single(a => a.SiteProjectId == 10)
                    .SubjectNetProfit));
        }

        // ---------- عضوية لم تبدأ ----------

        [Fact]
        public async Task MembershipNotStarted_StatusAndScheduledJoin()
        {
            var today = DateTime.Today;
            Assert.Equal("عضوية لم تبدأ بعد",
                PartnerProfitService.MembershipStatusText(
                    today.AddDays(1), null, today));
            Assert.Equal("عضوية لم تبدأ بعد",
                PartnerProfitService.MembershipStatusText(
                    today.AddDays(1), today.AddDays(30), today));
            Assert.Equal("عضوية قائمة",
                PartnerProfitService.MembershipStatusText(
                    today.AddDays(-1), null, today));
            Assert.Equal("عضوية منتهية",
                PartnerProfitService.MembershipStatusText(
                    today.AddDays(-30), today.AddDays(-1), today));

            using var ctx = NewContext();
            var service = new PartnerProfitService(ctx);
            var project = SeedProject(ctx);
            var partner = await service.AddPartnerAsync(
                "عضو قادم", PartnerKind.Silent, 0m, today, 0m, 0m);
            var membership = await service.AddMembershipAsync(
                partner.Id, project.Id, 50m, today.AddDays(30));
            Assert.Equal("عضوية لم تبدأ بعد",
                PartnerProfitService.MembershipStatusText(
                    membership.JoinedAt, membership.LeftAt, today));
        }

        // ---------- واجهة صغيرة وقوائم ----------

        [Fact]
        public void PartnersPage_AdjustmentUiAndWithdrawalAccountList()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string xaml = File.ReadAllText(
                Path.Combine(dir!.FullName, "PartnersContent.xaml"));
            string code = ReadPartialAware(
                dir.FullName, "PartnersContent.xaml.cs");

            // واجهة تسوية صغيرة بمبلغ موقّع وسبب إلزامي.
            Assert.Contains("AdjustmentAmountBox", xaml);
            Assert.Contains("AdjustmentReasonBox", xaml);
            Assert.Contains("سبب التسوية *", xaml);
            Assert.Contains("RecordAdjustmentAsync", code);
            // قائمة حساب صرف من البيانات بعهد مسماة، لا عناصر ثابتة.
            Assert.Contains("LoadWithdrawalAccountsAsync", code);
            Assert.Contains("عهدة {name.Trim()}", code);
            Assert.DoesNotContain(
                "<ComboBoxItem Content=\"كاش\"", xaml);
            // مؤرشف موسوم، عضوية لم تبدأ، تعديل ذري بالخدمة،
            // وتجميع التقرير بهوية الموضوع.
            Assert.Contains("(مؤرشف)", code);
            Assert.Contains("MembershipStatusText", code);
            Assert.Contains("UpdatePartnerAsync", code);
            Assert.Contains("AggregateLinesBySubjectIdentity", code);
            Assert.DoesNotContain("partner.Name = name;", code);
        }
    }
}
