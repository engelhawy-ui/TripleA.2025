using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Views.Shell;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// ملاحظتا تجربة الباشمهندس 2026-12-26: تعارضات المزامنة
    /// بند علوي في القائمة الأفقية جنب «مساعدة» لا زر في
    /// الترويسة ولا بند مكرر في أدوات، وقائمة أسماء العملاء
    /// ضيقة على قد الأسماء بفاصل سحب مرن.
    /// </summary>
    public class ShellSyncMenuClientsListTests
    {
        private static string Read(params string[] parts)
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root,
                       "SimpleAccountingAppNew.csproj")))
            {
                var parent = Directory.GetParent(root);
                Assert.NotNull(parent);
                root = parent!.FullName;
            }
            return File.ReadAllText(Path.Combine(
                new[] { root }.Concat(parts).ToArray()));
        }

        [Fact]
        public void SyncConflicts_NotInHeader_AndNotDuplicatedInTools()
        {
            string xaml = Read("Views", "Shell", "ShellWindow.xaml");
            Assert.DoesNotContain("SyncConflictsButton", xaml);
            Assert.DoesNotContain("SyncBadge", xaml);

            string code = Read("Views", "Shell", "ShellWindow.xaml.cs");
            Assert.DoesNotContain("SyncConflictsButton", code);
            Assert.DoesNotContain(
                "MenuRoute(ShellRoutes.MergeConflicts)", code);
        }

        [Fact]
        public void SyncConflicts_TopLevelMenuItemAfterHelp()
        {
            string code = Read("Views", "Shell", "ShellWindow.xaml.cs");
            int help = code.IndexOf("MakeMenu(\"مساعدة\"",
                StringComparison.Ordinal);
            int sync = code.IndexOf("_syncConflictsMenuItem = new MenuItem",
                StringComparison.Ordinal);
            Assert.True(help >= 0 && sync > help,
                "بند تعارضات المزامنة العلوي يأتي بعد قائمة مساعدة");
            Assert.Contains("TopMenu.Items.Add(_syncConflictsMenuItem)",
                code);
            Assert.Contains("AppPermission.ManageSettings", code);
            Assert.Contains("_syncConflictsMenuItem.Click += SyncConflicts_Click",
                code);
            // نفس السلوك: تعارضات إن وجدت وإلا إعدادات المزامنة
            Assert.Contains("NavigateRouteAsync(ShellRoutes.MergeConflicts)",
                code);
            Assert.Contains("ShellParameterKeys.Section, \"cloudSync\"",
                code);
        }

        [Theory]
        [InlineData(null, "🔀 تعارضات المزامنة")]
        [InlineData(0, "🔀 تعارضات المزامنة")]
        [InlineData(3, "🔀 تعارضات المزامنة (3)")]
        public void SyncConflictsHeader_ShowsCountOnlyWhenPresent(
            int? conflicts, string expected)
        {
            Assert.Equal(expected,
                ShellWindow.SyncConflictsMenuHeader(conflicts));
        }

        [Fact]
        public void ClientsList_NarrowWithDragSplitter()
        {
            string xaml = Read("ClientsPageContent.xaml");
            Assert.Contains("x:Name=\"ClientsListColumn\"", xaml);
            Assert.Contains("Width=\"300\"", xaml);
            Assert.Contains("MinWidth=\"220\"", xaml);
            Assert.Contains("MaxWidth=\"520\"", xaml);
            Assert.Contains("<GridSplitter", xaml);
            Assert.Contains("ClientsListSplitter", xaml);
            Assert.DoesNotContain("Width=\"2*\"", xaml);
            // القائمة والتفاصيل في عموديهما حول الفاصل
            Assert.Contains(
                "<Border Grid.Row=\"3\" Grid.Column=\"0\"", xaml);
            Assert.Contains(
                "<Grid Grid.Row=\"3\" Grid.Column=\"2\"", xaml);
        }
    }
}
