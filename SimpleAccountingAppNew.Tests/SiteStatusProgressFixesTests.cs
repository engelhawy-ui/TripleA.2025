using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات حالة/نسبة مواقع (بنود 2 و3 و4 و5 و12 و16):
    /// إحصائيات البطاقات مشتقة كالبحث/الفلتر والمتأخرة بتعريف
    /// واحد، إكمال المشروع من اكتمال كل المراحل النهائية فقط
    /// وCompletedAt عند الانتقال ويُمسح عند الخروج، بدء/استئناف
    /// مرحلة يجعل المخزن قيد التنفيذ ما لم مؤرشف/مكتمل فعلًا،
    /// النسبة والعدّادات على النهائية فقط، التأخير بتاريخ محلي
    /// ومرحلة لم تبدأ تتأخر، والمدة المخططة تصفر بمسح التاريخين
    /// وأيام التوقف مدموجة محليًا والتأخير يقف عند الإكمال/الأرشفة.
    /// كل البيانات اصطناعية في الذاكرة.
    /// </summary>
    [Collection("PermissionService")]
    public class SiteStatusProgressFixesTests
    {
        private static AppDbContext NewContext()
        {
            var ctx = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseInMemoryDatabase(Guid.NewGuid().ToString())
                    .Options);
            // عميل ونوع حقيقيان بمعرف 1 كما تشير إليهما كل
            // المشاريع التجريبية (ClientId/ProjectTypeId)
            ctx.Clients.Add(new Client
            {
                ID = 1, ClientCode = "C-SITE", OwnerName = "عميل تجريبي"
            });
            ctx.SiteProjectTypes.Add(new SiteProjectType
            { Id = 1, TypeName = "سكني" });
            ctx.SaveChanges();
            return ctx;
        }

        private static SiteProject Project(
            string code, string storedStatus, bool archived = false,
            DateTime? plannedEnd = null) => new()
            {
                ProjectCode = code,
                ProjectName = "مشروع " + code,
                ClientId = 1,
                ProjectTypeId = 1,
                SiteAddress = "عنوان تجريبي",
                Status = storedStatus,
                IsArchived = archived,
                PlannedEndDate = plannedEnd,
                CreatedAt = DateTime.UtcNow
            };

        private static SiteProjectStage Stage(
            int projectId, string name, string status,
            decimal progress = 0m, decimal weight = 10m,
            int? parentId = null) => new()
            {
                ProjectId = projectId,
                StageName = name,
                Status = status,
                ProgressPercentage = progress,
                Weight = weight,
                ParentStageId = parentId
            };

        // ---------- بند 2: إحصائيات مشتقة ومتأخرة واحدة ----------

        [Fact]
        public async Task Statistics_DeriveDisplayStatusLikeSearch_AndDelayedSingleDefinition()
        {
            using var ctx = NewContext();
            var yesterday = DateTime.Today.AddDays(-1);
            // مخزن «لم تبدأ» ونهائيته جارية ومتأخر مخططًا
            var p1 = Project("PRJ001", "لم تبدأ", plannedEnd: yesterday);
            // مخزن «قيد التنفيذ» وكل نهائياته مكتملة (أب لم يبدأ)
            // ومتأخر مخططًا: مكتمل العرض فلا يُحسب متأخرًا
            var p2 = Project("PRJ002", "قيد التنفيذ", plannedEnd: yesterday);
            // مخزن «مكتملة» قديمة ونهائيته متوقفة: متوقفة ومتأخرة
            var p3 = Project("PRJ003", "مكتملة", plannedEnd: yesterday);
            // انتهاؤه المخطط اليوم: PlannedEnd < Today لا تتحقق
            var p4 = Project("PRJ004", "لم تبدأ", plannedEnd: DateTime.Today);
            // مؤرشف متأخر: خارج البطاقات وخارج تعريف المتأخرة
            var p5 = Project("PRJ005", "قيد التنفيذ", archived: true,
                plannedEnd: yesterday);
            // بلا مراحل: تبقى حالته المخزنة
            var p6 = Project("PRJ006", "متوقفة",
                plannedEnd: DateTime.Today.AddDays(3));
            ctx.SiteProjects.AddRange(p1, p2, p3, p4, p5, p6);
            ctx.SaveChanges();

            var parent2 = Stage(p2.Id, "أب", "لم تبدأ");
            ctx.SiteProjectStages.AddRange(
                Stage(p1.Id, "حفر", "قيد التنفيذ", 30m),
                parent2,
                Stage(p3.Id, "خرسانة", "متوقفة", 40m),
                Stage(p4.Id, "حفر", "قيد التنفيذ", 10m),
                Stage(p5.Id, "حفر", "قيد التنفيذ", 10m));
            ctx.SaveChanges();
            ctx.SiteProjectStages.Add(
                Stage(p2.Id, "فرعية منتهية", "مكتملة", 100m,
                    parentId: parent2.Id));
            ctx.SaveChanges();

            var service = new SiteProjectService(ctx);
            var stats = await service.GetProjectStatisticsAsync();
            Assert.Equal(5, stats["Total"]);
            Assert.Equal(2, stats["InProgress"]); // p1 + p4
            Assert.Equal(2, stats["Stopped"]);    // p3 + p6
            Assert.Equal(1, stats["Completed"]);  // p2
            Assert.Equal(2, stats["Delayed"]);    // p1 + p3

            // البحث/الفلتر يعطي الحالة نفسها للبطاقة
            var found = await service.SearchProjectsAsync("PRJ002");
            Assert.Equal("مكتملة", Assert.Single(found).Status);
            var found3 = await service.SearchProjectsAsync("PRJ003");
            Assert.Equal("متوقفة", Assert.Single(found3).Status);

            // حدود تعريف المتأخرة الوحيد
            Assert.False(SiteProjectService.IsDelayedProject(
                "قيد التنفيذ", DateTime.Today, false, DateTime.Today));
            Assert.True(SiteProjectService.IsDelayedProject(
                "لم تبدأ", yesterday, false, DateTime.Today));
            Assert.False(SiteProjectService.IsDelayedProject(
                "قيد التنفيذ", yesterday, true, DateTime.Today));
            Assert.False(SiteProjectService.IsDelayedProject(
                "مكتملة", yesterday, false, DateTime.Today));
            Assert.False(SiteProjectService.IsDelayedProject(
                "قيد التنفيذ", null, false, DateTime.Today));
        }

        // ---------- بنود 3 و4 و5: دورة إكمال المشروع ----------

        [Fact]
        public async Task Completion_OnlyWhenAllLeafStagesCompleted_CompletedAtTransitions()
        {
            using var ctx = NewContext();
            var project = Project("PRJ010", "متوقفة");
            ctx.SiteProjects.Add(project);
            ctx.SaveChanges();
            // أب بوزن ضخم لم يبدأ: لا يدخل النسبة ولا يمنع الإكمال
            // والنهائيتان فرعيتان تحته فعلًا لا جذريتان بجانبه
            var parent = Stage(project.Id, "هيكل", "لم تبدأ", 0m, 90m);
            ctx.SiteProjectStages.Add(parent);
            ctx.SaveChanges();
            var leaf1 = Stage(project.Id, "قواعد", "لم تبدأ",
                parentId: parent.Id);
            var leaf2 = Stage(project.Id, "أعمدة", "لم تبدأ",
                parentId: parent.Id);
            ctx.SiteProjectStages.AddRange(leaf1, leaf2);
            ctx.SaveChanges();
            var service = new SiteStageService(ctx);

            // بدء مرحلة يجعل المخزن قيد التنفيذ ولو كان متوقفة (بند 4)
            await service.StartStageAsync(leaf1.Id);
            Assert.Equal("قيد التنفيذ", project.Status);

            // رفع النسبة إلى 100٪ بلا إنهاء لا يُكمل المشروع (بند 3)
            await service.UpdateStageProgressAsync(leaf1.Id, 100m);
            Assert.Equal("قيد التنفيذ", project.Status);
            Assert.Null(project.CompletedAt);
            Assert.Equal(50m, project.ProgressPercentage); // نهائية فقط

            await service.CompleteStageAsync(leaf1.Id);
            Assert.Equal("قيد التنفيذ", project.Status);
            Assert.Null(project.CompletedAt);

            await service.StartStageAsync(leaf2.Id);
            await service.UpdateStageProgressAsync(leaf2.Id, 100m);
            await service.CompleteStageAsync(leaf2.Id);
            Assert.Equal("مكتملة", project.Status);
            Assert.NotNull(project.CompletedAt);
            Assert.Equal(100m, project.ProgressPercentage);

            // CompletedAt عند الانتقال فقط: إعادة حساب لاحقة لا تجدّده
            var known = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            project.CompletedAt = known;
            ctx.SaveChanges();
            await service.UpdateStageProgressAsync(leaf1.Id, 100m);
            Assert.Equal(known, project.CompletedAt);
            Assert.Equal("مكتملة", project.Status);

            // إعادة فتح مرحلة تخرج المشروع من الإكمال وتمسح
            // CompletedAt ولو بقيت النسبة 100٪
            await service.ReopenStageAsync(leaf2.Id);
            Assert.Equal("قيد التنفيذ", project.Status);
            Assert.Null(project.CompletedAt);
            Assert.Equal(100m, project.ProgressPercentage);

            await service.CompleteStageAsync(leaf2.Id);
            Assert.Equal("مكتملة", project.Status);
            Assert.NotNull(project.CompletedAt);

            // النزول تحت 100٪ يرجع قيد التنفيذ إن بقي تقدم موجب
            await service.UpdateStageProgressAsync(leaf2.Id, 40m);
            Assert.Equal("قيد التنفيذ", leaf2.Status);
            Assert.Null(leaf2.ActualEndDate);
            Assert.Equal("قيد التنفيذ", project.Status);
            Assert.Null(project.CompletedAt);
            Assert.Equal(70m, project.ProgressPercentage);

            // والنزول بالكل إلى صفر يرجع لم تبدأ
            await service.UpdateStageProgressAsync(leaf2.Id, 0m);
            await service.UpdateStageProgressAsync(leaf1.Id, 0m);
            Assert.Equal("لم تبدأ", leaf1.Status);
            Assert.Equal("لم تبدأ", project.Status);
            Assert.Equal(0m, project.ProgressPercentage);
        }

        [Fact]
        public async Task StartResume_MakesStoredInProgress_UnlessArchivedOrTrulyCompleted()
        {
            using var ctx = NewContext();
            var service = new SiteStageService(ctx);

            // استئناف: المخزن متوقفة يصير قيد التنفيذ
            var p1 = Project("PRJ020", "متوقفة");
            // بدء في مخزن مكتملة قديمة (غير مكتمل فعلًا)
            var p2 = Project("PRJ021", "مكتملة");
            p2.CompletedAt = DateTime.UtcNow;
            // مؤرشف: بدء مرحلة لا يدفع المخزن لقيد التنفيذ
            var p3 = Project("PRJ022", "متوقفة", archived: true);
            // مؤرشف: استئناف كذلك
            var p4 = Project("PRJ023", "متوقفة", archived: true);
            ctx.SiteProjects.AddRange(p1, p2, p3, p4);
            ctx.SaveChanges();

            var stopped1 = Stage(p1.Id, "حفر", "متوقفة", 20m);
            var notStarted2 = Stage(p2.Id, "تشطيب", "لم تبدأ");
            var done2 = Stage(p2.Id, "هيكل", "مكتملة", 100m);
            var notStarted3 = Stage(p3.Id, "حفر", "لم تبدأ");
            var stopped4 = Stage(p4.Id, "حفر", "متوقفة", 20m);
            ctx.SiteProjectStages.AddRange(
                stopped1, notStarted2, done2, notStarted3, stopped4);
            ctx.SaveChanges();
            ctx.SiteStagePauses.AddRange(
                new SiteStagePause
                {
                    ProjectId = p1.Id, StageId = stopped1.Id,
                    PauseStartTime = DateTime.UtcNow.AddDays(-2),
                    PauseReason = "تجريبي"
                },
                new SiteStagePause
                {
                    ProjectId = p4.Id, StageId = stopped4.Id,
                    PauseStartTime = DateTime.UtcNow.AddDays(-2),
                    PauseReason = "تجريبي"
                });
            ctx.SaveChanges();

            await service.ResumeStageAsync(stopped1.Id);
            Assert.Equal("قيد التنفيذ", p1.Status);

            await service.StartStageAsync(notStarted2.Id);
            Assert.Equal("قيد التنفيذ", p2.Status);
            Assert.Null(p2.CompletedAt);

            await service.StartStageAsync(notStarted3.Id);
            Assert.Equal("قيد التنفيذ", notStarted3.Status);
            Assert.Equal("متوقفة", p3.Status); // مؤرشف: المخزن كما هو
            Assert.True(p3.IsArchived);

            await service.ResumeStageAsync(stopped4.Id);
            Assert.Equal("متوقفة", p4.Status);
        }

        // ---------- بند 5: نسبة/حالة مشتقة على النهائية ----------

        [Fact]
        public void LeafOnly_ProgressAndDerivedStatus()
        {
            var parent = Stage(1, "أب", "قيد التنفيذ", 0m, 90m);
            parent.Id = 1;
            var leaf1 = Stage(1, "فرعية1", "مكتملة", 100m, 10m, parentId: 1);
            leaf1.Id = 2;
            var leaf2 = Stage(1, "فرعية2", "مكتملة", 100m, 30m, parentId: 1);
            leaf2.Id = 3;
            var stages = new List<SiteProjectStage> { parent, leaf1, leaf2 };

            Assert.Equal(100m, SiteProjectService.CalculateLeafProgress(stages));
            // الأب الجاري لا يخفي اكتمال النهائية
            Assert.Equal("مكتملة",
                SiteProjectService.DeriveDisplayStatus(stages, "لم تبدأ"));
            Assert.True(SiteProjectService.AllLeafStagesCompleted(stages));

            leaf2.Status = "لم تبدأ";
            leaf2.ProgressPercentage = 0m;
            Assert.Equal(25m, SiteProjectService.CalculateLeafProgress(stages));
            Assert.Equal("قيد التنفيذ",
                SiteProjectService.DeriveDisplayStatus(stages, "لم تبدأ"));
            Assert.False(SiteProjectService.AllLeafStagesCompleted(stages));
        }

        [Fact]
        public async Task Import_LeafProgressCompletionAndPlannedDurationZeroed()
        {
            using var ctx = NewContext();
            var service = new SiteScheduleImportService(ctx);

            // استيراد يُكمل كل النهائية يُكمل المشروع (أب لم يبدأ)
            var p1 = Project("PRJ030", "قيد التنفيذ");
            ctx.SiteProjects.Add(p1);
            ctx.SaveChanges();
            var parent = Stage(p1.Id, "هيكل", "لم تبدأ", 0m, 90m);
            ctx.SiteProjectStages.Add(parent);
            ctx.SaveChanges();
            var leaf = Stage(p1.Id, "قواعد", "قيد التنفيذ", 50m,
                parentId: parent.Id);
            ctx.SiteProjectStages.Add(leaf);
            ctx.SaveChanges();

            await service.ApplyAsync(p1.Id, new List<ScheduleImportRow>
            {
                new()
                {
                    RowNumber = 2, StageName = "قواعد",
                    PlannedStart = new DateTime(2026, 12, 1),
                    PlannedEnd = new DateTime(2026, 12, 20),
                    Progress = 100m
                }
            }, new ScheduleImportOptions { ApplyProgressAndStatus = true });
            Assert.Equal("مكتملة", leaf.Status);
            Assert.Equal("مكتملة", p1.Status);
            Assert.NotNull(p1.CompletedAt);
            Assert.Equal(100m, p1.ProgressPercentage);

            // استيراد مرحلة جديدة لمشروع مكتمل يخرجه من الإكمال،
            // ومسح التاريخين المخططين يصفّر مدتها المخططة (بند 16)
            await service.ApplyAsync(p1.Id, new List<ScheduleImportRow>
            {
                new()
                {
                    RowNumber = 2, StageName = "تشطيبات",
                    PlannedStart = null, PlannedEnd = null,
                    DurationDays = 30, Weight = 10m, Progress = 0m
                }
            }, new ScheduleImportOptions { ApplyProgressAndStatus = true });
            var added = ctx.SiteProjectStages.Single(s => s.StageName == "تشطيبات");
            Assert.Equal(0, added.PlannedDurationDays);
            Assert.Equal("قيد التنفيذ", p1.Status);
            Assert.Null(p1.CompletedAt);
            Assert.Equal(50m, p1.ProgressPercentage); // نهائيتان متساويتا الوزن
        }

        // ---------- بنود 12 و16: تأخير وتوقف ومدة مخططة ----------

        [Fact]
        public void StageDelay_LocalDate_NotStartedDelayed_StopsAtCompletion()
        {
            var today = new DateTime(2026, 12, 13);
            var notStarted = Stage(1, "حفر", "لم تبدأ");
            notStarted.PlannedEndDate = new DateTime(2026, 12, 10);
            // مرحلة لم تبدأ تتأخر من مخططها (كانت null)
            Assert.Equal(3, SiteStageService.CalculateStageDelay(notStarted, today));

            notStarted.PlannedEndDate = today;
            Assert.Equal(0, SiteStageService.CalculateStageDelay(notStarted, today));

            var inProgress = Stage(1, "حفر", "قيد التنفيذ", 50m);
            inProgress.PlannedEndDate = new DateTime(2026, 12, 10);
            Assert.Equal(3, SiteStageService.CalculateStageDelay(inProgress, today));

            // المكتملة يقف تأخيرها عند انتهائها الفعلي المحلي
            var completed = Stage(1, "حفر", "مكتملة", 100m);
            completed.PlannedEndDate = new DateTime(2026, 12, 10);
            completed.ActualEndDate = new DateTime(2026, 12, 16, 12, 0, 0,
                DateTimeKind.Local).ToUniversalTime();
            Assert.Equal(6, SiteStageService.CalculateStageDelay(
                completed, new DateTime(2027, 1, 1)));

            // مكتملة بلا انتهاء فعلي: لا تأخير نامٍ
            completed.ActualEndDate = null;
            Assert.Null(SiteStageService.CalculateStageDelay(completed, today));
        }

        [Fact]
        public void PauseDays_MergedOverlappingLocal_StopsAtArchiveOrCompletion()
        {
            static DateTime LocalNoonUtc(int day) =>
                new DateTime(2026, 12, day, 12, 0, 0,
                    DateTimeKind.Local).ToUniversalTime();
            SiteStagePause Pause(int startDay, int? resumeDay) => new()
            {
                PauseStartTime = LocalNoonUtc(startDay),
                ResumeTime = resumeDay.HasValue ? LocalNoonUtc(resumeDay.Value) : null,
                PauseReason = "تجريبي"
            };

            // متداخلان: 1→5 و3→7 يدمجان إلى 1→7 = 6 لا 8
            var overlapping = new[] { Pause(1, 5), Pause(3, 7) };
            Assert.Equal(6, SiteStageService.MergedPauseDays(
                overlapping, new DateTime(2026, 12, 20)));

            // مفتوح يقف عند اليوم المحلي، وعند الأرشفة/الإكمال إن أسبق
            var open = new[] { Pause(10, null) };
            Assert.Equal(3, SiteStageService.MergedPauseDays(
                open, new DateTime(2026, 12, 13)));
            Assert.Equal(2, SiteStageService.MergedPauseDays(
                open, new DateTime(2026, 12, 13), LocalNoonUtc(12)));
        }

        [Fact]
        public void PlannedDuration_ZeroedWhenDatesCleared()
        {
            Assert.Equal(0, SiteProjectService.PlannedDurationDays(null, null));
            Assert.Equal(0, SiteProjectService.PlannedDurationDays(
                new DateTime(2026, 12, 1), null));
            Assert.Equal(0, SiteProjectService.PlannedDurationDays(
                null, new DateTime(2026, 12, 11)));
            Assert.Equal(10, SiteProjectService.PlannedDurationDays(
                new DateTime(2026, 12, 1), new DateTime(2026, 12, 11)));
        }

        // ---------- ربط الشاشات بالمنطق الموحد ----------

        [Fact]
        public void Pages_WireUnifiedLogic()
        {
            string root = RepoRoot();
            string page = File.ReadAllText(Path.Combine(root,
                "Views", "SiteManagement", "SiteManagementContent.xaml.cs"));
            string details = File.ReadAllText(Path.Combine(root,
                "Views", "SiteManagement", "SiteProjectDetailsContent.xaml.cs"));
            string addStage = File.ReadAllText(Path.Combine(root,
                "Views", "SiteManagement", "AddStageWindow.xaml.cs"));

            // فلتر المتأخرة بتعريف البطاقة نفسه وبتاريخ محلي
            Assert.Contains("SiteProjectService.IsDelayedProject(p, today)", page);
            Assert.DoesNotContain("DateTime.UtcNow > p.PlannedEndDate", page);

            // التفاصيل: نهائية فقط، مدة مخططة تصفر، توقف مدموج،
            // وآخر تحديث بالتوقيت المحلي
            Assert.Contains("SiteProjectService.LeafStages(_project.Stages)", details);
            Assert.Contains("SiteProjectService.PlannedDurationDays(", details);
            Assert.Contains("SiteStageService.MergedPauseDays(", details);
            Assert.Contains("_project.UpdatedAt?.ToLocalTime()", details);

            // الإضافة بنفس مزامنة إعادة الحساب
            Assert.Contains("SiteProjectService.ApplyLeafProgressAndStatus(",
                addStage);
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
