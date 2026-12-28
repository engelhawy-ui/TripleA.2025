using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class ThemeServiceTests
    {
        [Theory]
        [InlineData("dark", AppThemeMode.Dark)]
        [InlineData(" Light ", AppThemeMode.Light)]
        [InlineData("system", AppThemeMode.System)]
        [InlineData(null, AppThemeMode.System)]
        [InlineData("garbage", AppThemeMode.System)]
        public void Parse(string? text, AppThemeMode expected) =>
            Assert.Equal(expected, ThemeService.Parse(text));

        [Theory]
        [InlineData(AppThemeMode.Dark, false, true)]
        [InlineData(AppThemeMode.Light, true, false)]
        [InlineData(AppThemeMode.System, true, true)]
        [InlineData(AppThemeMode.System, false, false)]
        public void Resolve(AppThemeMode mode, bool systemDark, bool expected) =>
            Assert.Equal(expected, ThemeService.ResolveDark(mode, systemDark));

        [Fact]
        public void DarkSurfaceIsNotHarshWhiteOrBlack()
        {
            var surface = ThemeService.DarkPalette["ShellSurfaceBrush"];
            Assert.NotEqual("#FFFFFF", surface);
            Assert.NotEqual("#000000", surface);
            Assert.Equal("#FFFFFF", ThemeService.LightPalette["ShellSurfaceBrush"]);
            Assert.Equal(ThemeService.DarkPalette.Count, ThemeService.LightPalette.Count);
        }

        [Fact]
        public void Palettes_CoverSidebarBrushes()
        {
            foreach (string key in new[]
                     {
                         "ShellNavyActiveBrush",
                         "ShellSidebarTextBrush",
                         "ShellSidebarMutedBrush",
                     })
            {
                Assert.True(ThemeService.DarkPalette.ContainsKey(key), key);
                Assert.True(ThemeService.LightPalette.ContainsKey(key), key);
            }
        }
    }
}
