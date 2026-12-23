using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مقارنة التقديري بالفعلي لكل مرحلة (بند 3): منطق نقي على
    /// بيانات اصطناعية + مثال قاعدة محلية + هجرة آمنة تحفظ
    /// المراحل القائمة بميزانية فارغة. لا بيانات حية تُمس.
    /// </summary>
    [Collection("PermissionService")]
    public class StageBudgetTests
    {
        private static SiteProjectStage Stage(
            int id, string name, decimal? budget, int? parentId = null, int sort = 0)
            => new()
            {
                Id = id, ProjectId = 1, StageName = name,
                EstimatedBudget = budget, ParentStageId = parentId,
                SortOrder = sort, Status = "قيد التنفيذ"
            };

        private static SiteProjectExpense Expense(int stageId, decimal amount)
            => new()
            {
                SiteProjectId = 1, StageId = stageId, Amount = amount,
                Date = new DateTime(2026, 12, 23), Description = "مصروف تجريبي"
            };

        // MemberData لا InlineData: قيم decimal لا تمرّ في سمات
        // InlineData (ثوابتها double/int) فتُبنى الحالات هنا
        // بنفس القيم السبع حرفيًا.
        public static IEnumerable<object[]> ClassifyCases => new[]
        {
            new object[] { null!, 500m, StageBudgetStatus.NoBudget },
            new object[] { 1000m, 799.99m, StageBudgetStatus.WithinBudget },
            new object[] { 1000m, 800m, StageBudgetStatus.NearLimit },
            new object[] { 1000m, 1000m, StageBudgetStatus.NearLimit },
            new object[] { 1000m, 1000.01m, StageBudgetStatus.OverBudget },
            new object[] { 0m, 0m, StageBudgetStatus.WithinBudget },
            new object[] { 0m, 1m, StageBudgetStatus.OverBudget }
        };

        [Theory]
        [MemberData(nameof(ClassifyCases))]
        public void Classify_Thresholds(
            decimal? estimated, decimal actual, StageBudgetStatus expected)
            => Assert.Equal(expected, StageBudgetLogic.Classify(estimated, actual));

        [Fact]
        public void Build_DeviationRemainingAndAlert()
        {
            var stages = new List<SiteProjectStage>
            {
                Stage(1, "القواعد", 100_000m, sort: 1),
                Stage(2, "الأعمدة", 50_000m, sort: 2),
                Stage(3, "التشطيب", null, sort: 3)
            };
            var expenses = new List<SiteProjectExpense>
            {
                Expense(1, 60_000m), Expense(1, 25_000m), // 85% اقتراب
                Expense(2, 62_500m),                       // تجاوز 25%
                Expense(3, 10_000m)                        // بلا ميزانية
            };

            var summary = StageBudgetLogic.Build(stages, expenses);

            var footings = summary.Rows.Single(r => r.StageId == 1);
            Assert.Equal(85_000m, footings.ActualCost);
            Assert.Equal(15_000m, footings.Remaining);
            Assert.Equal(85m, footings.UsedPercent);
            Assert.Equal(-15m, footings.DeviationPercent);
            Assert.Equal(StageBudgetStatus.NearLimit, footings.Status);

            var columns = summary.Rows.Single(r => r.StageId == 2);
            Assert.Equal(-12_500m, columns.Remaining);
            Assert.Equal(125m, columns.UsedPercent);
            Assert.Equal(25m, columns.DeviationPercent);
            Assert.Equal(StageBudgetStatus.OverBudget, columns.Status);
            Assert.Contains("تجاوز الميزانية", columns.StatusDisplay);

            var finishing = summary.Rows.Single(r => r.StageId == 3);
            Assert.Equal(StageBudgetStatus.NoBudget, finishing.Status);
            Assert.Null(finishing.DeviationPercent);

            Assert.Equal(150_000m, summary.TotalEstimated);
            Assert.Equal(157_500m, summary.TotalActual);
            Assert.True(summary.HasStageWithoutBudget);
            Assert.Equal(1, summary.OverBudgetCount);
            Assert.Equal(1, summary.NearLimitCount);
            Assert.True(summary.HasAlert);
            Assert.Contains("تجاوزت ميزانيتها", summary.AlertText);
        }

        [Fact]
        public void Build_ParentRollsUpChildrenWithoutDoubleCounting()
        {
            var stages = new List<SiteProjectStage>
            {
                Stage(1, "الهيكل", null, sort: 1),
                Stage(2, "القواعد", 100_000m, parentId: 1, sort: 1),
                Stage(3, "الأعمدة", 50_000m, parentId: 1, sort: 2)
            };
            var expenses = new List<SiteProjectExpense>
            {
                Expense(2, 120_000m), Expense(3, 10_000m)
            };

            var summary = StageBudgetLogic.Build(stages, expenses);

            var parent = summary.Rows.Single(r => r.StageId == 1);
            Assert.True(parent.IsRolledUpBudget);
            Assert.Equal(150_000m, parent.EstimatedBudget);
            Assert.Equal(130_000m, parent.ActualCost);
            // الإجمالي من الجذر فقط — لا جمع الأم وفروعها معًا
            Assert.Equal(150_000m, summary.TotalEstimated);
            Assert.Equal(130_000m, summary.TotalActual);
            // تجاوز القواعد وحده يُعدّ مرة واحدة
            Assert.Equal(1, summary.OverBudgetCount);
            Assert.Equal(0, summary.NearLimitCount);
        }

        [Fact]
        public void Build_ParentOwnBudgetWinsOverChildrenSum()
        {
            var stages = new List<SiteProjectStage>
            {
                Stage(1, "الهيكل", 200_000m, sort: 1),
                Stage(2, "القواعد", 100_000m, parentId: 1, sort: 1)
            };
            var summary = StageBudgetLogic.Build(
                stages, new[] { Expense(2, 210_000m) });

            var parent = summary.Rows.Single(r => r.StageId == 1);
            Assert.False(parent.IsRolledUpBudget);
            Assert.Equal(200_000m, parent.EstimatedBudget);
            Assert.Equal(StageBudgetStatus.OverBudget, parent.Status);
            Assert.Equal(200_000m, summary.TotalEstimated);
            // الأم والقواعد متجاوزتان — يُعدّ تنبيه واحد بلا ازدواج
            Assert.Equal(1, summary.OverBudgetCount);
        }

        [Fact]
        public void Build_NoBudgetsAtAll_PromptsToSetBudget()
        {
            var summary = StageBudgetLogic.Build(
                new[] { Stage(1, "الحفر", null) },
                new[] { Expense(1, 5_000m) });
            Assert.False(summary.HasAlert);
            Assert.Contains("لم تُحدَّد ميزانية", summary.AlertText);
            Assert.Equal(5_000m, summary.TotalActual);
            Assert.Equal(0m, summary.TotalEstimated);
        }

        [Fact]
        public void DatabaseExample_BudgetPersistsEditsAndDrivesComparison()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-stage-budget-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(dir, "synthetic.db")};Pooling=False")
                    .Options;
                int projectId, stageId;
                using (var ctx = new AppDbContext(options))
                {
                    ctx.Database.EnsureCreated();
                    var client = new Client { ClientCode = "C-BUD", OwnerName = "عميل تجريبي" };
                    var type = new SiteProjectType { TypeName = "سكني" };
                    ctx.AddRange(client, type);
                    ctx.SaveChanges();
                    var project = new SiteProject
                    {
                        ProjectCode = "PRJ-BUD", ProjectName = "مشروع تجريبي",
                        ClientId = client.ID, SiteAddress = "عنوان",
                        ProjectTypeId = type.Id, Status = "قيد التنفيذ"
                    };
                    ctx.SiteProjects.Add(project);
                    ctx.SaveChanges();
                    var stage = new SiteProjectStage
                    {
                        ProjectId = project.Id, StageName = "القواعد",
                        Status = "قيد التنفيذ", EstimatedBudget = 100_000m
                    };
                    ctx.SiteProjectStages.Add(stage);
                    ctx.SaveChanges();
                    projectId = project.Id;
                    stageId = stage.Id;
                    ctx.SiteProjectExpenses.AddRange(
                        new SiteProjectExpense
                        {
                            SiteProjectId = projectId, StageId = stageId,
                            Amount = 90_000m, Date = new DateTime(2026, 12, 23),
                            Description = "خرسانة تجريبية"
                        },
                        new SiteProjectExpense
                        {
                            SiteProjectId = projectId, StageId = stageId,
                            Amount = 30_000m, Date = new DateTime(2026, 12, 23),
                            Description = "حديد تجريبي",
                            ExpenseKind = SiteExpenseKind.PassThrough
                        });
                    ctx.SaveChanges();
                }

                using (var ctx = new AppDbContext(options))
                {
                    var stages = ctx.SiteProjectStages
                        .Where(s => s.ProjectId == projectId).ToList();
                    var expenses = ctx.SiteProjectExpenses
                        .Where(e => e.SiteProjectId == projectId).ToList();
                    var row = StageBudgetLogic.Build(stages, expenses).Rows.Single();
                    Assert.Equal(100_000m, row.EstimatedBudget);
                    Assert.Equal(120_000m, row.ActualCost);
                    Assert.Equal(20m, row.DeviationPercent);
                    Assert.Equal(StageBudgetStatus.OverBudget, row.Status);

                    // تعديل الميزانية ثم إلغاؤها يحفظان كما هما
                    var stage = ctx.SiteProjectStages.Single(s => s.Id == stageId);
                    stage.EstimatedBudget = 150_000m;
                    ctx.SaveChanges();
                    stage.EstimatedBudget = null;
                    ctx.SaveChanges();
                }

                using (var ctx = new AppDbContext(options))
                {
                    Assert.Null(ctx.SiteProjectStages
                        .Single(s => s.Id == stageId).EstimatedBudget);
                }
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void Migration_UpgradeKeepsExistingStagesWithEmptyBudget()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-stage-budget-mig-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(dir, "upgrade.db")};Pooling=False")
                    .Options;
                using var ctx = new AppDbContext(options);
                var migrator = ctx.GetService<IMigrator>();
                migrator.Migrate("20261220180000_AddMaterialReservations");

                var before = ctx.Database
                    .SqlQueryRaw<string>(
                        "SELECT name FROM pragma_table_info('SiteProjectStages')")
                    .ToList();
                Assert.DoesNotContain("EstimatedBudget", before);

                // مرحلة قائمة قبل الهجرة بآباء حقيقيين (عميل ونوع
                // ومشروع) فلا تعطيل لمفاتيح خارجية ولا يتيم يفشل
                // عنده فحص الهجرات التالية
                ctx.Database.ExecuteSqlRaw(@"
INSERT INTO Clients
    (ID, ClientCode, OwnerName, GroundFloor, HasWaterTank,
     HasMezzanineFloor, UpdatedAtUtc, SyncId)
VALUES (1, 'C-LEGACY', 'عميل قائم', 1, 0, 0,
        '2026-01-01', 'legacy-stage-budget-client-1');
-- نوع المشروع Id=1 مزروع أصلًا بهجرة SeedSiteProjectTypes
-- قبل هذه النقطة، فـOR IGNORE يبقي المزروع ولا يكسر UNIQUE،
-- والمشروع أدناه يشير إلى Id=1 القائم فعلًا.
INSERT OR IGNORE INTO SiteProjectTypes (Id, TypeName, IsActive, SortOrder)
VALUES (1, 'سكني', 1, 0);
INSERT INTO SiteProjects
    (Id, ProjectCode, ProjectName, ClientId, SiteAddress,
     ProjectTypeId, Status, ProgressPercentage, CreatedAt, IsArchived)
VALUES (1, 'PRJ-LEGACY', 'مشروع قائم', 1, 'عنوان', 1,
        'قيد التنفيذ', '0', '2026-01-01', 0);");
                ctx.Database.ExecuteSqlRaw(
                    "INSERT INTO SiteProjectStages " +
                    "(ProjectId, StageName, SortOrder, Status, ProgressPercentage, Weight, IsInContractScope) " +
                    "VALUES (1, 'مرحلة قائمة', 1, 'قيد التنفيذ', '0', '10', 1)");

                migrator.Migrate();

                var after = ctx.Database
                    .SqlQueryRaw<string>(
                        "SELECT name FROM pragma_table_info('SiteProjectStages')")
                    .ToList();
                Assert.Contains("EstimatedBudget", after);
                var stage = ctx.SiteProjectStages.AsNoTracking().Single();
                Assert.Equal("مرحلة قائمة", stage.StageName);
                Assert.Null(stage.EstimatedBudget);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }
    }
}
