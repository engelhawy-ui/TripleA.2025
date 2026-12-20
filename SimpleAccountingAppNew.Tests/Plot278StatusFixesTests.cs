using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاح حالة المشروع المتوقف (قطعة 278): مشروع مخزنه
    /// «متوقفة» وكل مراحله النهائية مكتملة (18 مرحلة) كان
    /// يظهر «مكتملة» في حالة العرض، وإعادة الحساب كانت
    /// تحوّل مخزنه «مكتملة» وتكتب CompletedAt. الإيقاف
    /// الصريح يغلب اكتمال كل المراحل أو بعضها، ومرحلة جارية
    /// وحدها تغلبه (عمل مستأنف). كل البيانات اصطناعية.
    /// </summary>
    public class Plot278StatusFixesTests
    {
        private static readonly DateTime UtcNow =
            new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

        private static SiteProject Project(string storedStatus) => new()
        {
            ProjectCode = "PRJ278",
            ProjectName = "مشروع تجريبي",
            ClientId = 1,
            ProjectTypeId = 1,
            SiteAddress = "عنوان تجريبي",
            Status = storedStatus,
            CreatedAt = UtcNow
        };

        private static SiteProjectStage Stage(
            int id, string status, decimal progress = 0m) => new()
            {
                Id = id,
                ProjectId = 1,
                StageName = "مرحلة " + id,
                Status = status,
                ProgressPercentage = progress,
                Weight = 10m
            };

        private static List<SiteProjectStage> CompletedStages(int count) =>
            Enumerable.Range(1, count)
                .Select(id => Stage(id, "مكتملة", 100m))
                .ToList();

        // ---------- حالة العرض: المخزن متوقفة يغلب الاكتمال ----------

        [Theory]
        // قطعة 278: 18 مرحلة كلها مكتملة والمخزن متوقفة
        [InlineData(18, 0, 0, 18, "متوقفة", "متوقفة")]
        // بعض المراحل مكتمل والمخزن متوقفة بلا مرحلة جارية
        [InlineData(3, 0, 0, 1, "متوقفة", "متوقفة")]
        // مرحلة جارية تغلب الإيقاف المخزن (عمل مستأنف)
        [InlineData(3, 1, 0, 2, "متوقفة", "قيد التنفيذ")]
        // غير المتوقفة وكلها مكتملة: مكتملة كالسابق
        [InlineData(3, 0, 0, 3, "لم تبدأ", "مكتملة")]
        [InlineData(3, 0, 0, 3, "قيد التنفيذ", "مكتملة")]
        // مرحلة متوقفة تغلب بعض المكتمل كالسابق
        [InlineData(3, 0, 1, 2, "قيد التنفيذ", "متوقفة")]
        // بلا مراحل تبقى الحالة المخزنة كما هي
        [InlineData(0, 0, 0, 0, "متوقفة", "متوقفة")]
        [InlineData(0, 0, 0, 0, "قيد التنفيذ", "قيد التنفيذ")]
        public void DeriveDisplayStatus_StoredStoppedBeatsCompletion(
            int stageCount, int inProgress, int stopped, int completed,
            string storedStatus, string expected)
        {
            Assert.Equal(expected, SiteProjectService.DeriveDisplayStatus(
                stageCount, inProgress, stopped, completed, storedStatus));
        }

        // ---------- إعادة الحساب: حارس فرع اكتمال كل النهائية ----------

        [Fact]
        public void ApplyLeaf_StoppedAllCompleted_StaysStoppedNoCompletedAt()
        {
            var project = Project("متوقفة");
            var stages = CompletedStages(18);

            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);

            Assert.Equal("متوقفة", project.Status);
            Assert.Null(project.CompletedAt);
            Assert.Equal(100m, project.ProgressPercentage);
        }

        [Theory]
        [InlineData("لم تبدأ")]
        [InlineData("قيد التنفيذ")]
        public void ApplyLeaf_NotStoppedAllCompleted_CompletesWithCompletedAt(
            string storedStatus)
        {
            var project = Project(storedStatus);
            var stages = CompletedStages(3);

            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);

            Assert.Equal("مكتملة", project.Status);
            Assert.Equal(UtcNow, project.CompletedAt);
            Assert.Equal(100m, project.ProgressPercentage);
        }

        // ---------- الخروج من الاكتمال لا يمسح متوقفة ----------

        [Fact]
        public void ApplyLeaf_StoppedThenNewStageAdded_StaysStoppedUntilRunning()
        {
            var project = Project("متوقفة");
            var stages = CompletedStages(3);
            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);
            Assert.Equal("متوقفة", project.Status);

            // مرحلة جديدة لم تبدأ: بعض النهائية مكتمل بلا جارية
            stages.Add(Stage(4, "لم تبدأ"));
            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);
            Assert.Equal("متوقفة", project.Status);
            Assert.Null(project.CompletedAt);
            Assert.Equal(75m, project.ProgressPercentage);

            // بدء المرحلة الجديدة عمل مستأنف يغلب الإيقاف
            stages[3].Status = "قيد التنفيذ";
            stages[3].ProgressPercentage = 10m;
            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);
            Assert.Equal("قيد التنفيذ", project.Status);
            Assert.Null(project.CompletedAt);
        }

        [Fact]
        public void ApplyLeaf_StoppedSomeCompletedNoneRunning_StaysStopped()
        {
            var project = Project("متوقفة");
            var stages = new List<SiteProjectStage>
            {
                Stage(1, "مكتملة", 100m),
                Stage(2, "لم تبدأ"),
                Stage(3, "لم تبدأ")
            };

            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);

            Assert.Equal("متوقفة", project.Status);
            Assert.Null(project.CompletedAt);
        }

        [Fact]
        public void ApplyLeaf_StoppedWithStaleCompletedAt_StaysStopped()
        {
            var project = Project("متوقفة");
            project.CompletedAt = UtcNow.AddDays(-30);
            var stages = new List<SiteProjectStage>
            {
                Stage(1, "لم تبدأ"),
                Stage(2, "لم تبدأ")
            };

            SiteProjectService.ApplyLeafProgressAndStatus(
                project, stages, UtcNow);

            // لا يتحول «لم تبدأ» رغم CompletedAt القديم،
            // والتاريخ القديم نفسه يُمسح لأنه غير مكتمل
            Assert.Equal("متوقفة", project.Status);
            Assert.Null(project.CompletedAt);
            Assert.Equal(0m, project.ProgressPercentage);
        }
    }
}
