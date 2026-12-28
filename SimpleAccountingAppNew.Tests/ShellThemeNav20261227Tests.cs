using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بندا 1 و9 (2026-12-27): زرار الداكن/الفاتح كان ميتًا
    /// في 3.1.6 لأن فرش قاموس التطبيق يختمها WPF
    /// (Seal/Freeze) والتبديل كان يتخطى المتجمدة بصمت،
    /// وأزرار خلف/أمام/Home يجب أن تكون واضحة في شريط
    /// القائمة الأفقية العلوية لا داخل قائمة «عرض».
    /// </summary>
    public class ShellThemeNav20261227Tests
    {
        private static string Read(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(
                new[] { dir!.FullName }.Concat(parts).ToArray()));
        }

        // كل فرشاة Shell/Ui في ShellStyles لونها
        // DynamicResource (CanFreeze=false فلا يختمها قاموس
        // التطبيق) وقيمة لونها الابتدائية هي لوحة الفاتح.
        [Fact]
        public void ShellBrushes_AreUnfreezableAndStartLight()
        {
            string xaml = Read("Styles", "ShellStyles.xaml");
            var brushes = Regex.Matches(xaml,
                @"<SolidColorBrush x:Key=""(?<key>(?:Shell|Ui)\w+Brush)"" "
                + @"Color=""\{DynamicResource (?<key2>\w+Color)\}""/>");
            Assert.True(brushes.Count >= 50,
                $"فرش Shell/Ui الديناميكية: {brushes.Count}");
            // لا فرشاة Shell/Ui بلون صلب باقية (تلك تتجمد)
            Assert.DoesNotMatch(
                @"<SolidColorBrush x:Key=""(?:Shell|Ui)\w+Brush"" Color=""#",
                xaml);
            foreach (Match brush in brushes)
            {
                string key = brush.Groups["key"].Value;
                Assert.Equal(key + "Color",
                    brush.Groups["key2"].Value);
                Match color = Regex.Match(xaml,
                    $@"<Color x:Key=""{key}Color"">(?<hex>#[0-9A-Fa-f]+)</Color>");
                Assert.True(color.Success, key);
                Assert.True(
                    ThemeService.LightPalette.TryGetValue(
                        key, out string? light),
                    $"المفتاح خارج اللوحة: {key}");
                Assert.Equal(light, color.Groups["hex"].Value,
                    ignoreCase: true);
            }
        }

        // الفرشاة المتجمدة الباقية (مفاتيح قديمة/نسخ محلية)
        // لا تُتخطى بصمت: تُستبدل بفرشاة حية مربوطة اللون
        // وتُحدَّث القيم المحلية الحاملة للنسخة المتجمدة.
        [Fact]
        public void ThemeApply_ReplacesFrozenBrushesWithLiveOnes()
        {
            string service = Read("Views", "Ui", "ThemeService.cs");
            Assert.DoesNotContain("&& !brush.IsFrozen", service);
            Assert.Contains("if (!brush.IsFrozen)", service);
            Assert.Contains("LiveBrush(key, color)", service);
            Assert.Contains("BindingOperations.SetBinding", service);
            Assert.Contains("SwapFrozenLocalValues", service);
            Assert.Contains("replaced[brush] = liveBrush", service);
        }

        // أزرار خلف/أمام/Home في شريط القائمة العلوية نفسه
        // (قبل TopMenu في الصف صفر) بأيقونات/نصوص واضحة
        // وأنماط ملونة، وخلف/أمام معطّلان ابتدائيًا.
        [Fact]
        public void TopBar_HasClearBackForwardHomeButtons()
        {
            string xaml = Read("Views", "Shell", "ShellWindow.xaml");
            int back = xaml.IndexOf("x:Name=\"BackButton\"",
                StringComparison.Ordinal);
            int forward = xaml.IndexOf("x:Name=\"ForwardButton\"",
                StringComparison.Ordinal);
            int home = xaml.IndexOf("x:Name=\"HomeButton\"",
                StringComparison.Ordinal);
            int menu = xaml.IndexOf("x:Name=\"TopMenu\"",
                StringComparison.Ordinal);
            Assert.True(back >= 0 && forward > back
                && home > forward && menu > home,
                "ترتيب الشريط العلوي: خلف ثم أمام ثم Home ثم القوائم");
            Assert.Contains("Content=\"→ خلف\"", xaml);
            Assert.Contains("Content=\"← أمام\"", xaml);
            Assert.Contains("Content=\"🏠 الرئيسية\"", xaml);
            Assert.Contains("ShellNavButtonStyle", xaml);
            Assert.Contains("ShellHomeButtonStyle", xaml);
            Assert.Contains("Click=\"BackButton_Click\"", xaml);
            Assert.Contains("Click=\"ForwardButton_Click\"", xaml);
            Assert.Contains("Click=\"HomeButton_Click\"", xaml);
            // نسخة واحدة من كل زرار: لا بقايا في الترويسة
            Assert.Equal(1, Regex.Matches(xaml,
                "x:Name=\"BackButton\"").Count);
            Assert.Equal(1, Regex.Matches(xaml,
                "x:Name=\"ForwardButton\"").Count);

            string styles = Read("Styles", "ShellStyles.xaml");
            Assert.Contains("x:Key=\"ShellNavButtonStyle\"", styles);
            Assert.Contains("x:Key=\"ShellHomeButtonStyle\"", styles);
        }

        // لا بنود تنقل داخل قائمة «عرض»، والحالات مربوطة
        // بتاريخ التنقل الفعلي وHome بالوجهة الحالية.
        [Fact]
        public void NavigationButtons_WiredToRealHistoryNotViewMenu()
        {
            string topMenu = Read("Views", "Shell",
                "ShellWindow.02DialogsTopMenu.cs");
            int view = topMenu.IndexOf("MakeMenu(\"عرض\"",
                StringComparison.Ordinal);
            int tools = topMenu.IndexOf("MakeMenu(\"أدوات\"",
                StringComparison.Ordinal);
            Assert.True(view >= 0 && tools > view);
            string viewMenu = topMenu[view..tools];
            Assert.DoesNotContain("ShellRoutes.Home", viewMenu);
            Assert.DoesNotContain("GoBackAsync", viewMenu);
            Assert.DoesNotContain("GoForwardAsync", viewMenu);

            string wiring = Read("Views", "Shell",
                "ShellWindow.01WiringNavigation.cs");
            Assert.Contains("RefreshNavigationButtons()", wiring);
            Assert.Contains(
                "BackButton.IsEnabled = _navigation.CanGoBack",
                wiring);
            Assert.Contains(
                "ForwardButton.IsEnabled = _navigation.CanGoForward",
                wiring);
            Assert.Contains(
                "_navigation.Current?.Key == ShellRoutes.Home",
                wiring);
            Assert.Contains("HomeButton.IsEnabled = !atHome", wiring);

            string header = Read("Views", "Shell",
                "ShellWindow.03BadgesNotifications.cs");
            Assert.Contains("HomeButton_Click", header);
            Assert.Contains(
                "NavigateRouteAsync(ShellRoutes.Home)", header);
            Assert.Contains("_navigation.GoBackAsync()", header);
            Assert.Contains("_navigation.GoForwardAsync()", header);
        }
    }
}
