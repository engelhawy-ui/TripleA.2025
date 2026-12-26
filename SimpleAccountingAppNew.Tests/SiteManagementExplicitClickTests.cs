using System;
using System.IO;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class SiteManagementExplicitClickTests
    {
        [Fact]
        public void ProjectCard_ReleaseWithoutPressOnSameCard_DoesNotOpen()
        {
            Assert.False(ExplicitMouseClickLogic.IsExplicit(
                pressedTag: null, releasedTag: 4,
                pressedAtTicks: 0, releasedAtTicks: 100));
            Assert.False(ExplicitMouseClickLogic.IsExplicit(
                pressedTag: 3, releasedTag: 4,
                pressedAtTicks: 90, releasedAtTicks: 100));
            Assert.True(ExplicitMouseClickLogic.IsExplicit(
                pressedTag: 4, releasedTag: 4,
                pressedAtTicks: 90, releasedAtTicks: 100));
        }

        [Fact]
        public void SiteManagement_CardsRequirePressBeforeRelease()
        {
            string code = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml.cs");
            string xaml = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml");

            Assert.Contains(
                "PreviewMouseLeftButtonDown=\"ProjectCard_PreviewMouseLeftButtonDown\"",
                xaml);
            Assert.Contains("MouseLeave=\"ProjectCard_MouseLeave\"", xaml);
            Assert.Contains("ExplicitMouseClickLogic.IsExplicit(", code);
            Assert.Contains("_pressedProjectId = null;", code);
            Assert.Contains(
                "PreviewMouseLeftButtonDown=\"SummaryCard_PreviewMouseLeftButtonDown\"",
                xaml);
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return File.ReadAllText(
                        Path.Combine(dir.FullName, Path.Combine(parts))).Replace("\r\n", "\n");
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
