using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اتساق المؤرشفة مع الفلاتر والأرقام:
    /// 1) متابعة المواقع: «إظهار المؤرشفة» يُدخل المؤرشفة في نفس
    ///    فلاتر البحث/النوع/المهندس/العميل بدل إلحاقها كلها بلا فلتر.
    /// 2) سير العمل: بطاقات الإحصاء والمتأخرة على أساس صفوف الجدول
    ///    المعروضة نفسه (مؤرشفة أو غيرها)، لا شاملة للمؤرشفة وحدها.
    /// كل البيانات اصطناعية مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class ArchivedFilterConsistencyTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-archived-" + Guid.NewGuid().ToString("N"));

        public ArchivedFilterConsistencyTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        // ─────────────── 1) متابعة المواقع ───────────────

        private sealed class SiteSeed
        {
            public SiteProjectService Service = null!;
            public int ClientA, Type1, Engineer1;
        }

        private SiteSeed SeedSites(AppDbContext context)
        {
            var clientA = new Client { ClientCode = "C-1", OwnerName = "عميل أول" };
            var clientB = new Client { ClientCode = "C-2", OwnerName = "عميل ثانٍ" };
            var type1 = new SiteProjectType { TypeName = "سكني" };
            var type2 = new SiteProjectType { TypeName = "صناعي" };
            var engineer1 = new Engineer { Name = "مهندس أول" };
            var engineer2 = new Engineer { Name = "مهندس ثانٍ" };
            context.AddRange(clientA, clientB, type1, type2, engineer1, engineer2);
            context.SaveChanges();

            SiteProject Project(string code, string name, Client client,
                SiteProjectType type, Engineer engineer, bool archived) => new()
            {
                ProjectCode = code,
                ProjectName = name,
                ClientId = client.ID,
                ProjectTypeId = type.Id,
                ResponsibleEngineerId = engineer.Id,
                SiteAddress = "عنوان تجريبي",
                Status = "قيد التنفيذ",
                IsArchived = archived,
                ArchivedAt = archived ? DateTime.UtcNow : null,
                CreatedAt = DateTime.UtcNow
            };

            context.SiteProjects.AddRange(
                Project("PRJ001", "مشروع ألفا نشط", clientA, type1, engineer1, archived: false),
                Project("PRJ002", "مشروع ألفا مؤرشف مطابق", clientA, type1, engineer1, archived: true),
                Project("PRJ003", "مشروع ألفا مؤرشف عميل آخر", clientB, type1, engineer1, archived: true),
                Project("PRJ004", "مشروع ألفا مؤرشف نوع آخر", clientA, type2, engineer1, archived: true),
                Project("PRJ005", "مشروع ألفا مؤرشف مهندس آخر", clientA, type1, engineer2, archived: true),
                Project("PRJ006", "مشروع بيتا مؤرشف", clientA, type1, engineer1, archived: true));
            context.SaveChanges();

            return new SiteSeed
            {
                Service = new SiteProjectService(context),
                ClientA = clientA.ID,
                Type1 = type1.Id,
                Engineer1 = engineer1.Id
            };
        }

        [Fact]
        public async Task SiteSearch_WithoutShowArchived_ExcludesArchived()
        {
            using var context = NewContext("sites-off.db");
            var seed = SeedSites(context);

            var found = await seed.Service.SearchProjectsAsync(
                "ألفا", seed.Type1, seed.Engineer1, seed.ClientA);

            var project = Assert.Single(found);
            Assert.Equal("PRJ001", project.ProjectCode);
            Assert.False(project.IsArchived);
        }

        [Fact]
        public async Task SiteSearch_ShowArchived_RespectsEveryFilter()
        {
            using var context = NewContext("sites-on.db");
            var seed = SeedSites(context);

            // كل الفلاتر مختارة: المؤرشفة المطابقة وحدها تدخل،
            // لا كل المؤرشفة (عميل/نوع/مهندس/بحث مختلف يُستبعد)
            var found = await seed.Service.SearchProjectsAsync(
                "ألفا", seed.Type1, seed.Engineer1, seed.ClientA,
                includeArchived: true);

            Assert.Equal(
                new[] { "PRJ001", "PRJ002" },
                found.Select(p => p.ProjectCode).OrderBy(c => c).ToArray());
            Assert.Contains(found, p => p.IsArchived);

            // فلتر بحث وحده: كل «ألفا» نشطة ومؤرشفة، و«بيتا» خارجة
            var bySearch = await seed.Service.SearchProjectsAsync(
                "ألفا", includeArchived: true);
            Assert.Equal(5, bySearch.Count);
            Assert.DoesNotContain(bySearch, p => p.ProjectCode == "PRJ006");

            // بلا أي فلتر مع إظهار المؤرشفة: الكل ظاهر كما كان
            var all = await seed.Service.SearchProjectsAsync(
                "", includeArchived: true);
            Assert.Equal(6, all.Count);
            Assert.Equal(5, all.Count(p => p.IsArchived));
        }

        [Fact]
        public async Task SiteSearch_ShowArchived_DerivedStatusLikeActiveRows()
        {
            using var context = NewContext("sites-status.db");
            var seed = SeedSites(context);

            // مؤرشفة مراحلها كلها مكتملة وحالتها المخزنة «قيد التنفيذ»:
            // حالة العرض مشتقة كالنشطة، فيحترمها فلتر الحالة بالصفحة
            var archived = context.SiteProjects
                .Single(p => p.ProjectCode == "PRJ002");
            context.SiteProjectStages.AddRange(
                new SiteProjectStage { ProjectId = archived.Id, StageName = "حفر", Status = "مكتملة" },
                new SiteProjectStage { ProjectId = archived.Id, StageName = "خرسانة", Status = "مكتملة" });
            context.SaveChanges();

            var found = await seed.Service.SearchProjectsAsync(
                "ألفا", seed.Type1, seed.Engineer1, seed.ClientA,
                includeArchived: true);

            Assert.Equal("مكتملة",
                found.Single(p => p.ProjectCode == "PRJ002").Status);
        }

        // ─────────────── 2) سير العمل ───────────────

        private WorkflowProgressService SeedWorkflows(AppDbContext context)
        {
            var client = new Client { ClientCode = "C-1", OwnerName = "عميل تجريبي" };
            var type = new WorkflowType { Name = "ترخيص بناء" };
            context.AddRange(client, type);
            context.SaveChanges();
            var template = new WorkflowTemplate
                { Name = "قالب تجريبي", WorkflowTypeId = type.Id };
            context.WorkflowTemplates.Add(template);
            context.SaveChanges();

            Workflow Item(string title, string status, bool archived,
                int createdDaysAgo, decimal progress) => new()
            {
                ClientId = client.ID,
                WorkflowTypeId = type.Id,
                TemplateId = template.Id,
                Title = title,
                Status = status,
                IsArchived = archived,
                CreatedAt = DateTime.UtcNow.AddDays(-createdDaysAgo),
                ProgressPercentage = progress
            };

            context.Workflows.AddRange(
                Item("نشطة متأخرة", "نشطة", archived: false, 10, 10m),
                Item("نشطة مكتملة", "مكتملة", archived: false, 1, 100m),
                Item("مؤرشفة متأخرة", "نشطة", archived: true, 10, 10m),
                Item("مؤرشفة مكتملة", "مكتملة", archived: true, 20, 100m),
                Item("مؤرشفة متوقفة", "متوقفة", archived: true, 20, 50m));
            context.SaveChanges();

            return new WorkflowProgressService(context);
        }

        [Fact]
        public async Task WorkflowStatistics_DefaultExcludesArchived_LikeTable()
        {
            using var context = NewContext("workflow-stats.db");
            var service = SeedWorkflows(context);

            // الوضع الافتراضي للجدول: غير المؤرشفة فقط
            var stats = await service.GetWorkflowStatisticsAsync();
            Assert.Equal(2, stats["الإجمالي"]);
            Assert.Equal(1, stats["نشطة"]);
            Assert.Equal(1, stats["مكتملة"]);
            Assert.Equal(0, stats["متوقفة"]);

            var delayed = await service.GetDelayedWorkflowsAsync();
            var item = Assert.Single(delayed);
            Assert.Equal("نشطة متأخرة", item.Title);
        }

        [Fact]
        public async Task WorkflowStatistics_ArchivedView_CountsArchivedOnly()
        {
            using var context = NewContext("workflow-archived.db");
            var service = SeedWorkflows(context);

            // «عرض المؤرشفة»: الجدول يعرض المؤرشفة وحدها،
            // فالبطاقات والمتأخرة على الأساس نفسه
            var stats = await service.GetWorkflowStatisticsAsync(archived: true);
            Assert.Equal(3, stats["الإجمالي"]);
            Assert.Equal(1, stats["نشطة"]);
            Assert.Equal(1, stats["مكتملة"]);
            Assert.Equal(1, stats["متوقفة"]);

            var delayed = await service.GetDelayedWorkflowsAsync(archived: true);
            var item = Assert.Single(delayed);
            Assert.Equal("مؤرشفة متأخرة", item.Title);
        }

        [Fact]
        public void WorkflowCards_FromDisplayedRows_MatchThoseRows()
        {
            var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
            Workflow Item(string status, bool archived, int daysAgo, decimal progress) => new()
            {
                Title = "معاملة",
                Status = status,
                IsArchived = archived,
                CreatedAt = now.AddDays(-daysAgo),
                ProgressPercentage = progress
            };

            var all = new List<Workflow>
            {
                Item("نشطة", archived: false, 10, 10m),   // متأخرة معروضة
                Item("مكتملة", archived: false, 1, 100m),
                Item("نشطة", archived: true, 10, 10m),    // متأخرة مؤرشفة
                Item("مكتملة", archived: true, 30, 100m),
            };

            // صفوف الجدول في الوضعين، والبطاقات منها هي
            var displayedActive = all.Where(w => !w.IsArchived).ToList();
            var activeStats = WorkflowProgressService.ComputeStatistics(displayedActive);
            Assert.Equal(displayedActive.Count, activeStats["الإجمالي"]);
            Assert.Equal(1, activeStats["نشطة"]);
            Assert.Equal(1, activeStats["مكتملة"]);
            Assert.Equal(1, WorkflowProgressService.CountDelayed(displayedActive, now));

            var displayedArchived = all.Where(w => w.IsArchived).ToList();
            var archivedStats = WorkflowProgressService.ComputeStatistics(displayedArchived);
            Assert.Equal(displayedArchived.Count, archivedStats["الإجمالي"]);
            Assert.Equal(1, WorkflowProgressService.CountDelayed(displayedArchived, now));

            // مجموعة مفلترة أضيق (بحث/حالة): الأرقام تتبع المعروض
            var narrowed = displayedActive.Where(w => w.Status == "نشطة").ToList();
            var narrowedStats = WorkflowProgressService.ComputeStatistics(narrowed);
            Assert.Equal(1, narrowedStats["الإجمالي"]);
            Assert.Equal(0, narrowedStats["مكتملة"]);
        }

        // ─────────────── ربط الصفحتين بالمنطق ───────────────

        [Fact]
        public void Pages_WireArchivedToggleThroughFiltersAndCards()
        {
            string root = RepoRoot();
            string sitePage = File.ReadAllText(Path.Combine(root,
                "Views", "SiteManagement", "SiteManagementContent.xaml.cs"));
            string dashboard = File.ReadAllText(Path.Combine(root,
                "Views", "Workflow", "WorkflowDashboardContent.xaml.cs"));

            // المواقع: الخيار يمر داخل البحث المفلتر، ولا إلحاق
            // لكل المؤرشفة بعده بلا فلتر
            Assert.Contains(
                "includeArchived: ShowArchivedCheckBox.IsChecked == true", sitePage);
            Assert.DoesNotContain("GetArchivedProjectsAsync", sitePage);
            Assert.DoesNotContain("Concat(archived)", sitePage);

            // سير العمل: البطاقات من الصفوف المعروضة، لا جلب
            // إحصاء منفصل شامل للمؤرشفة
            Assert.Contains("UpdateStatisticsCards(workflows)", dashboard);
            Assert.Contains("ComputeStatistics(displayed)", dashboard);
            Assert.Contains("CountDelayed(displayed)", dashboard);
            Assert.DoesNotContain("GetWorkflowStatisticsAsync", dashboard);
            Assert.DoesNotContain("GetDelayedWorkflowsAsync", dashboard);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
