using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Views.Ui;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحسينات ليلة 2026-12-27: عرض قائمة العملاء يُحفظ
    /// محصورًا، رسائل خطأ عربية موحدة في ثلاث شاشات، وظل
    /// برمز مخصص لا يختفي في الوضع الفاتح.
    /// </summary>
    public class NightImprovements20261227Tests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { FindRepoRoot() }.Concat(parts).ToArray()));

        [Theory]
        [InlineData(0, 300)]
        [InlineData(-50, 300)]
        [InlineData(100, 220)]
        [InlineData(220, 220)]
        [InlineData(380, 380)]
        [InlineData(520, 520)]
        [InlineData(900, 520)]
        public void ClientsListWidth_SanitizeClamps(
            double saved, double expected) =>
            Assert.Equal(expected, ClientsListWidth.Sanitize(saved));

        [Fact]
        public void ClientsListWidth_NaNAndInfinityDefault()
        {
            Assert.Equal(300, ClientsListWidth.Sanitize(double.NaN));
            Assert.Equal(300,
                ClientsListWidth.Sanitize(double.PositiveInfinity));
        }

        [Fact]
        public void ClientsListWidth_PersistedAndRestored()
        {
            Assert.Contains("public double ClientsListWidth",
                Read("Settings.cs"));
            string page = Read("ClientsPageContent.xaml.cs");
            Assert.Contains("RestoreClientsListWidth()", page);
            Assert.Contains("ClientsListSplitter_DragCompleted", page);
            Assert.Contains("settings.ClientsListWidth = width", page);
            Assert.Contains("DragCompleted=\"ClientsListSplitter_DragCompleted\"",
                Read("ClientsPageContent.xaml"));
        }

        [Fact]
        public void ArabicErrors_NoRawExceptionInThreeScreens()
        {
            foreach (string file in new[]
            {
                "EmployeeCommitmentWindow.xaml.cs",
                "ServiceExpensesWindow.xaml.cs",
                "AutoCADImportPage.Recognition.cs",
            })
            {
                string source = Read(file);
                Assert.Contains("ArabicError.Show(", source);
                Assert.DoesNotContain("{ex.Message}", source);
            }
        }

        [Fact]
        public void Shadow_DedicatedTokenBothPalettes()
        {
            string theme = Read("Views", "Ui", "ThemeService.cs");
            Assert.Contains("[\"UiShadowBrush\"] = \"#10233B\"", theme);
            Assert.Contains("[\"UiShadowBrush\"] = \"#000000\"", theme);
            Assert.Contains("UiShadowBrushColor",
                Read("Styles", "ShellStyles.xaml"));
            string common = Read("Styles", "CommonStyles.xaml");
            Assert.Contains("UiShadowBrushColor", common);
            Assert.DoesNotContain(
                "DropShadowEffect Color=\"{DynamicResource ShellNavyDeepBrushColor}\"",
                common);
            Assert.Contains("UiShadowBrushColor", Read(
                "Views", "Shell",
                "ShellWindow.03BadgesNotifications.cs"));
        }
    }
}
