using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 4 (موقع): محوّل المشروعات والمراحل القائمة
    /// إلى لقطات ضبط موقع قراءة فقط. كيانات اصطناعية في الذاكرة
    /// فقط؛ لا قاعدة ولا اشتراك أحداث ولا تعديل على المصدر.
    /// </summary>
    public class Plan4SiteAdapterTests
    {
        private static readonly DateOnly Today = new(2026, 12, 27);
        private static readonly DateTimeOffset T0 =
            new(2026, 12, 27, 9, 0, 0, TimeSpan.FromHours(2));

        private static SiteProject Project(
            int id = 7,
            string status = "قيد التنفيذ",
            bool archived = false,
            decimal progress = 40m) => new()
            {
                Id = id,
                ProjectCode = "P-7",
                ProjectName = "مشروع اصطناعي",
                ClientId = 3,
                SiteAddress = "حي 33",
                City = "العاشر من رمضان",
                PieceNumber = "278",
                Status = status,
                IsArchived = archived,
                ProgressPercentage = progress,
                PlannedStartDate = new DateTime(2026, 1, 1),
                PlannedEndDate = new DateTime(2027, 6, 1),
                ResponsibleEngineerId = 11,
                Contractor = "مقاول اصطناعي"
            };

        private static SiteProjectStage Stage(
            int id,
            int projectId = 7,
            string name = "مرحلة",
            string status = "لم تبدأ",
            int sortOrder = 0,
            int? parentId = null,
            decimal progress = 0m,
            DateTime? plannedEnd = null) => new()
            {
                Id = id,
                ProjectId = projectId,
                StageName = name,
                Status = status,
                SortOrder = sortOrder,
                ParentStageId = parentId,
                ProgressPercentage = progress,
                PlannedEndDate = plannedEnd
            };

        private static List<SiteProjectStage> Hierarchy() => new()
        {
            Stage(1, name: "الهيكل", status: "قيد التنفيذ", sortOrder: 1),
            Stage(2, name: "الأساسات", status: "مكتملة", sortOrder: 2,
                parentId: 1, progress: 100m),
            Stage(3, name: "الأعمدة", status: "قيد التنفيذ", sortOrder: 3,
                parentId: 1, progress: 55m,
                plannedEnd: new DateTime(2026, 12, 20)),
            Stage(4, name: "التشطيبات", status: "لم تبدأ", sortOrder: 4,
                plannedEnd: new DateTime(2027, 3, 1))
        };

        [Fact]
        public void FromProject_MapsRefsHierarchyLeavesAndOverdue()
        {
            var snapshot = SiteOperationalAdapter.FromProject(
                Project(), Hierarchy());

            Assert.Equal("SITE-7", snapshot.ProjectRef);
            Assert.Equal("P-7", snapshot.ProjectCode);
            Assert.Equal("حي 33، العاشر من رمضان، قطعة 278",
                snapshot.Location);
            Assert.Equal(SiteOperationalStatus.InProgress,
                snapshot.DisplayStatus);
            Assert.True(snapshot.CanRaiseSiteItem);
            Assert.Empty(snapshot.DataQualityIssues);

            // الأب ليس نهائيًا: العدّ على الأساسات/الأعمدة/التشطيبات.
            Assert.Equal(4, snapshot.Stages.Count);
            Assert.Equal(3, snapshot.LeafStageCount);
            Assert.Equal(1, snapshot.CompletedLeafCount);
            Assert.Equal(1, snapshot.InProgressLeafCount);
            Assert.Equal(0, snapshot.StoppedLeafCount);

            var columns = snapshot.FindStage(3)!;
            Assert.Equal("SITE-7/STAGE-3", columns.StageRef);
            Assert.Equal("SITE-7", columns.ProjectRef);
            Assert.Equal("الهيكل / الأعمدة", columns.Path);
            Assert.Equal(1, columns.Depth);
            Assert.True(columns.IsLeaf);
            Assert.False(snapshot.FindStage(1)!.IsLeaf);

            Assert.Equal(new[] { 3 },
                snapshot.CurrentStages.Select(s => s.StageId));
            Assert.Equal(3, snapshot.NextStage!.StageId);
            Assert.Equal(new[] { 3 },
                snapshot.OverdueLeafStages(Today).Select(s => s.StageId));
            Assert.True(snapshot.IsOverdue(Today));
        }

        [Fact]
        public void FromProject_DoesNotMutateSourceEntities()
        {
            var project = Project(progress: 140m);
            var stages = Hierarchy();
            stages[2].ProgressPercentage = -5m;
            project.Stages = stages;

            var snapshot = SiteOperationalAdapter.FromProject(project);

            // القصّ في اللقطة فقط؛ المصدر يبقى كما هو حرفيًا.
            Assert.Equal(100m, snapshot.ProgressPercentage);
            Assert.Equal(0m, snapshot.FindStage(3)!.ProgressPercentage);
            Assert.Equal(140m, project.ProgressPercentage);
            Assert.Equal(-5m, stages[2].ProgressPercentage);
            Assert.Equal("قيد التنفيذ", project.Status);
            Assert.Same(stages, project.Stages);
            Assert.Equal(2, snapshot.DataQualityIssues.Count);
        }

        [Fact]
        public void DisplayStatus_MirrorsExistingPrecedence()
        {
            // كل النهائية مكتملة والمخزّن «متوقفة» (إيقاف صريح):
            // لا يتحول مكتملًا.
            var stopped = SiteOperationalAdapter.FromProject(
                Project(status: "متوقفة"),
                new[]
                {
                    Stage(1, status: "مكتملة", progress: 100m),
                    Stage(2, status: "مكتملة", progress: 100m)
                });
            Assert.Equal(SiteOperationalStatus.Stopped,
                stopped.DisplayStatus);

            // بعضها مكتمل ولا جارية: العمل بدأ فهو قيد التنفيذ ولو
            // كان المخزّن «لم تبدأ».
            var started = SiteOperationalAdapter.FromProject(
                Project(status: "لم تبدأ"),
                new[]
                {
                    Stage(1, status: "مكتملة", progress: 100m),
                    Stage(2, status: "لم تبدأ")
                });
            Assert.Equal(SiteOperationalStatus.InProgress,
                started.DisplayStatus);

            // بلا مراحل تبقى المخزّنة، والأرشفة تغلب أي نص.
            var noStages = SiteOperationalAdapter.FromProject(
                Project(status: "مكتملة"),
                Array.Empty<SiteProjectStage>());
            Assert.Equal(SiteOperationalStatus.Completed,
                noStages.DisplayStatus);
            Assert.Null(noStages.NextStage);

            var archived = SiteOperationalAdapter.FromProject(
                Project(status: "قيد التنفيذ", archived: true),
                Hierarchy());
            Assert.Equal(SiteOperationalStatus.Archived,
                archived.DisplayStatus);
            Assert.False(archived.CanRaiseSiteItem);
        }

        [Fact]
        public void FromProjects_GroupsSeparateStagesAndOrdersOperationally()
        {
            var archived = Project(id: 9, archived: true);
            var running = Project(id: 7);
            var done = Project(id: 8, status: "مكتملة");
            var stages = Hierarchy()
                .Concat(new[]
                {
                    Stage(20, projectId: 8, status: "مكتملة",
                        progress: 100m),
                    // مرحلة مشروع غير ممرّر: تُتجاهل لا تُسقط اللقطة.
                    Stage(30, projectId: 99, status: "قيد التنفيذ")
                })
                .ToList();

            var snapshot = SiteOperationalAdapter.FromProjects(
                new[] { archived, done, running }, stages);

            Assert.Equal(new[] { 7, 8, 9 },
                snapshot.Projects.Select(p => p.ProjectId));
            Assert.Equal(3, snapshot.Total);
            Assert.Equal(2, snapshot.ActiveCount);
            Assert.Equal(1, snapshot.InProgressCount);
            Assert.Equal(1, snapshot.CompletedCount);
            Assert.Equal(1, snapshot.ArchivedCount);
            Assert.Equal(4, snapshot.TotalLeafStages);
            Assert.Equal(1, snapshot.OverdueLeafCount(Today));
            Assert.Equal(7, snapshot.FindProjectByRef(" site-7 ")!
                .ProjectId);
            Assert.Null(snapshot.FindProjectByRef("SITE-99"));
        }

        [Fact]
        public void ForeignStageExcludedAndUnknownStatusAnnouncedNotGuessed()
        {
            var snapshot = SiteOperationalAdapter.FromProject(
                Project(status: "حالة غريبة"),
                new[]
                {
                    Stage(1, status: "قيد التنفيذ"),
                    Stage(2, projectId: 8, status: "قيد التنفيذ"),
                    Stage(3, status: "???", parentId: 404)
                });

            Assert.Equal(new[] { 1, 3 },
                snapshot.Stages.Select(s => s.StageId));
            Assert.Equal(SiteOperationalStatus.Unknown,
                snapshot.StoredStatus);
            Assert.Equal("حالة غريبة", snapshot.StoredStatusText);
            Assert.Equal(SiteOperationalStatus.Unknown,
                snapshot.FindStage(3)!.Status);
            Assert.False(snapshot.FindStage(3)!.IsOverdue(Today));
            Assert.Contains(snapshot.DataQualityIssues,
                i => i.Contains("استُبعدت مرحلة #2"));
            Assert.Contains(snapshot.DataQualityIssues,
                i => i.Contains("حالة المشروع المخزّنة غير معروفة"));
            Assert.Contains(snapshot.DataQualityIssues,
                i => i.Contains("أب غائب #404"));
        }

        [Fact]
        public void ParentCycleIsCutAndAnnounced()
        {
            var snapshot = SiteOperationalAdapter.FromProject(
                Project(),
                new[]
                {
                    Stage(1, name: "أ", parentId: 2),
                    Stage(2, name: "ب", parentId: 1)
                });

            Assert.All(snapshot.Stages, s =>
                Assert.True(s.Depth <= 1));
            Assert.Contains(snapshot.DataQualityIssues,
                i => i.Contains("دورة آباء"));
        }

        [Fact]
        public void DuplicateIdsAreRejectedInsteadOfSilentlyDropped()
        {
            Assert.Throws<ArgumentException>(() =>
                SiteOperationalAdapter.FromProject(
                    Project(),
                    new[] { Stage(1), Stage(1) }));

            Assert.Throws<ArgumentException>(() =>
                SiteOperationalAdapter.FromProjects(
                    new[] { Project(id: 7), Project(id: 7) },
                    Array.Empty<SiteProjectStage>()));

            Assert.Throws<ArgumentNullException>(() =>
                SiteOperationalAdapter.FromProject(null!));
            Assert.Throws<ArgumentNullException>(() =>
                SiteOperationalAdapter.FromProjects(null!));
        }

        [Fact]
        public void BuildCreateRequest_SeedsSiteControlFromStageAndRegisterAccepts()
        {
            var project = SiteOperationalAdapter.FromProject(
                Project(), Hierarchy());

            var built = SiteOperationalAdapter.BuildCreateRequest(
                project,
                stageId: 3,
                kind: SiteItemKind.Punch,
                title: "تعشيش في عمود",
                raisedBy: "raiser-1",
                responsible: "resp-1",
                verifier: "verifier-1",
                escalationTo: "boss-1",
                dueDate: Today.AddDays(3),
                priority: SiteItemPriority.High);

            Assert.True(built.Success, built.Message);
            var request = built.Value!;
            Assert.Equal("SITE-7", request.ProjectRef);
            Assert.Equal("الهيكل / الأعمدة", request.Location);
            Assert.Contains("SITE-7/STAGE-3", request.Description);

            // البذرة تمرّ على سجلّ ضبط الموقع نفسه بلا أي ربط آخر.
            var register = new SiteControlRegister();
            var created = register.Create(request, T0);
            Assert.True(created.Success, created.Message);
            Assert.Equal("SITE-7", created.Value!.ProjectRef);
            Assert.Single(register.List(projectRef: "SITE-7"));
        }

        [Fact]
        public void BuildCreateRequest_RejectsArchivedAndMissingStage()
        {
            var archived = SiteOperationalAdapter.FromProject(
                Project(archived: true), Hierarchy());
            var onArchived = SiteOperationalAdapter.BuildCreateRequest(
                archived, null, SiteItemKind.Rfi, "استفسار",
                "raiser-1", "resp-1", "verifier-1", null,
                Today.AddDays(1));
            Assert.False(onArchived.Success);
            Assert.Equal(SiteControlError.Validation, onArchived.Error);

            var active = SiteOperationalAdapter.FromProject(
                Project(), Hierarchy());
            var missingStage = SiteOperationalAdapter.BuildCreateRequest(
                active, 999, SiteItemKind.Rfi, "استفسار",
                "raiser-1", "resp-1", "verifier-1", null,
                Today.AddDays(1));
            Assert.False(missingStage.Success);
            Assert.Equal(SiteControlError.NotFound, missingStage.Error);

            // بلا مرحلة: موقع المشروع نفسه يكفي لملاحظة الموقع.
            var projectLevel = SiteOperationalAdapter.BuildCreateRequest(
                active, null, SiteItemKind.Punch, "ملاحظة عامة",
                "raiser-1", "resp-1", "verifier-1", null,
                Today.AddDays(1));
            Assert.True(projectLevel.Success, projectLevel.Message);
            Assert.Equal(active.Location, projectLevel.Value!.Location);
            Assert.Null(projectLevel.Value.Description);
        }

        [Fact]
        public void MapStatus_KnownArabicAndArchivedOverride()
        {
            Assert.Equal(SiteOperationalStatus.NotStarted,
                SiteOperationalAdapter.MapStatus(" لم تبدأ "));
            Assert.Equal(SiteOperationalStatus.InProgress,
                SiteOperationalAdapter.MapStatus("قيد التنفيذ"));
            Assert.Equal(SiteOperationalStatus.Stopped,
                SiteOperationalAdapter.MapStatus("متوقفة"));
            Assert.Equal(SiteOperationalStatus.Completed,
                SiteOperationalAdapter.MapStatus("مكتملة"));
            Assert.Equal(SiteOperationalStatus.Archived,
                SiteOperationalAdapter.MapStatus("قيد التنفيذ",
                    isArchived: true));
            Assert.Equal(SiteOperationalStatus.Unknown,
                SiteOperationalAdapter.MapStatus(null));
            Assert.Equal("SITE-12",
                SiteOperationalAdapter.ProjectRefFor(12));
            Assert.Equal("SITE-12/STAGE-5",
                SiteOperationalAdapter.StageRefFor(12, 5));
        }
    }
}
