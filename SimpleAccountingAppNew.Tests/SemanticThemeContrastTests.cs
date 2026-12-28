using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بوابة الألوان — الطبقة 1 (الرموز): توحيد الهوية والتباين
    /// (2026-12-27): الرئيسية بيضاء والداخلية غامقة كبرنامجين لأن
    /// UiHeaderBrush الكحلي كان خلفية صفحة وبطاقات وحقول وصفوف في
    /// مصروفات المكتب وشؤون العاملين مع نص باهت فوقه (2.07:1).
    /// الكحلي للترويسة والشريط الجانبي فقط؛ المحتوى فاتح/داكن
    /// واحد والبطاقات سطح واحد في كل الشاشات.
    /// الأرضيات في الفاتح والداكن معًا: نص ≥ 4.5:1، نص قراءة
    /// الجداول (رأس/صف/بديل/مرور) ≥ 7:1، حدود معرِّفة وتركيز
    /// وغير نصي ≥ 3:1، Placeholder ≥ 4.5:1، معطّل ≥ 3:1،
    /// والتباين العالي يغطي كل مفتاح بدور نظامي.
    /// الطبقة 2 (فحص XAML/C#) والطبقة 3 (مرسوم فعلي) في
    /// SemanticThemeColorGateTests.
    /// </summary>
    public class SemanticThemeContrastTests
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

        // كل أزواج النص/الخلفية المستعملة فعلًا: بيانات على أسطح،
        // نص أبيض على أزرار/شارات صلبة، ونصوص حالة على الكحلي.
        [Theory]
        [InlineData("UiTextBrush", "UiSurfaceBrush")]
        [InlineData("UiTextBrush", "UiSurfaceAltBrush")]
        [InlineData("UiTextBrush", "UiContentBackgroundBrush")]
        [InlineData("UiTextBrush", "UiInputBackgroundBrush")]
        [InlineData("UiTextBrush", "UiHoverBrush")]
        [InlineData("UiTextBrush", "UiInfoSoftBrush")]
        [InlineData("UiTextBrush", "UiWarningSoftBrush")]
        [InlineData("UiTextSecondaryBrush", "UiSurfaceBrush")]
        [InlineData("UiTextSecondaryBrush", "UiContentBackgroundBrush")]
        [InlineData("UiTextSecondaryBrush", "UiWarningSoftBrush")]
        [InlineData("UiTextMutedBrush", "UiSurfaceBrush")]
        [InlineData("UiTextMutedBrush", "UiContentBackgroundBrush")]
        [InlineData("UiDisabledTextBrush", "UiSurfaceBrush")]
        [InlineData("UiPrimaryTextBrush", "UiSurfaceBrush")]
        [InlineData("UiPrimaryTextBrush", "UiInfoSoftBrush")]
        [InlineData("UiSuccessTextBrush", "UiSuccessSoftBrush")]
        [InlineData("UiDangerTextBrush", "UiDangerSoftBrush")]
        [InlineData("UiWarningTextBrush", "UiWarningSoftBrush")]
        [InlineData("UiPurpleTextBrush", "UiPurpleSoftBrush")]
        [InlineData("UiTealTextBrush", "UiTealSoftBrush")]
        [InlineData("UiOnColorBrush", "UiPrimaryBrush")]
        [InlineData("UiOnColorBrush", "UiPrimaryHoverBrush")]
        [InlineData("UiOnColorBrush", "UiPrimaryPressedBrush")]
        [InlineData("UiOnColorBrush", "UiSelectedBrush")]
        [InlineData("UiOnColorBrush", "UiSuccessBrush")]
        [InlineData("UiOnColorBrush", "UiDangerBrush")]
        [InlineData("UiOnColorBrush", "UiWarningBrush")]
        [InlineData("UiOnColorBrush", "UiPurpleBrush")]
        [InlineData("UiOnColorBrush", "UiTealBrush")]
        [InlineData("UiOnColorBrush", "UiNeutralButtonBrush")]
        [InlineData("UiOnColorBrush", "UiNeutralButtonHoverBrush")]
        [InlineData("UiOnColorBrush", "UiSuccessHoverBrush")]
        [InlineData("UiOnColorBrush", "UiDangerHoverBrush")]
        [InlineData("UiOnColorBrush", "UiWarningHoverBrush")]
        [InlineData("UiOnColorBrush", "UiPurpleHoverBrush")]
        [InlineData("UiOnColorBrush", "UiTealHoverBrush")]
        [InlineData("UiHeaderTextBrush", "UiHeaderBrush")]
        [InlineData("UiHeaderTextBrush", "UiHeaderBrush")]
        [InlineData("ShellSidebarTextBrush", "ShellNavyBrush")]
        [InlineData("ShellSidebarMutedBrush", "ShellNavyBrush")]
        [InlineData("ShellSidebarMutedBrush", "ShellNavyHoverBrush")]
        [InlineData("UiPrimaryOnHeaderBrush", "UiHeaderBrush")]
        [InlineData("UiSuccessOnHeaderBrush", "UiHeaderBrush")]
        [InlineData("UiWarningOnHeaderBrush", "UiHeaderBrush")]
        [InlineData("UiDangerOnHeaderBrush", "UiHeaderBrush")]
        [InlineData("UiWarningTextBrush", "ShellNavyBrush")]
        [InlineData("ShellSidebarTextBrush", "ShellNavyDeepBrush")]
        [InlineData("UiOnColorBrush", "ShellNavyActiveBrush")]
        public void SemanticPairs_ContrastAtLeast45_InBothThemes(
            string foreground, string background)
        {
            foreach (var palette in new[]
            {
                ThemeService.LightPalette, ThemeService.DarkPalette
            })
            {
                double ratio = Contrast(
                    palette[foreground], palette[background]);
                Assert.True(ratio >= 4.5,
                    $"{foreground} on {background}: {ratio:F2}");
            }
        }

        // نص قراءة الجداول أرضيته أعلى (≥ 7:1): رأس الجدول
        // وصفوفه والصف البديل وحالة المرور والتحديد الناعم،
        // لأنها أرقام مالية تُقرأ طويلًا. الخلية المحددة تحديدًا
        // صلبًا (أبيض على الأساسي) زوج نص على لون صلب في طبقة
        // 4.5 أعلاه، لا نص قراءة على سطح.
        [Theory]
        [InlineData("UiTextBrush", "UiSurfaceBrush")]
        [InlineData("UiTextBrush", "UiSurfaceAltBrush")]
        [InlineData("UiTextBrush", "UiHoverBrush")]
        [InlineData("UiTextBrush", "UiInfoSoftBrush")]
        [InlineData("UiTextBrush", "UiSelectedSoftBrush")]
        [InlineData("UiTextBrush", "UiInactiveSelectionBrush")]
        [InlineData("UiTextBrush", "UiContentBackgroundBrush")]
        [InlineData("ShellTextBrush", "ShellSurfaceBrush")]
        [InlineData("ShellTextBrush", "ShellPrimarySoftBrush")]
        [InlineData("ShellTextBrush", "ShellContentBackgroundBrush")]
        public void TableReadingText_ContrastAtLeast7_InBothThemes(
            string foreground, string background)
        {
            foreach (var palette in new[]
            {
                ThemeService.LightPalette, ThemeService.DarkPalette
            })
            {
                double ratio = Contrast(
                    palette[foreground], palette[background]);
                Assert.True(ratio >= 7.0,
                    $"{foreground} on {background}: {ratio:F2}");
            }
        }

        // تباين غير نصي WCAG 1.4.11: حدود الحقول وإطار
        // التركيز ≥ 3:1 ضد السطح المجاور في الوضعين.
        // (الحد الزخرفي UiBorderBrush فاصل بصري فقط، لا يعرّف
        // عنصرًا وحده، فلا يدخل هذا الشرط.)
        [Theory]
        [InlineData("UiBorderStrongBrush", "UiSurfaceBrush")]
        [InlineData("UiBorderStrongBrush", "UiInputBackgroundBrush")]
        [InlineData("UiBorderStrongBrush", "UiContentBackgroundBrush")]
        [InlineData("UiFocusBrush", "UiSurfaceBrush")]
        [InlineData("UiFocusBrush", "UiContentBackgroundBrush")]
        [InlineData("UiFocusBrush", "UiInputBackgroundBrush")]
        [InlineData("UiFocusBrush", "UiHoverBrush")]
        [InlineData("ShellFocusBrush", "ShellContentBackgroundBrush")]
        [InlineData("ShellFocusBrush", "ShellSurfaceBrush")]
        [InlineData("UiSelectedBrush", "UiSurfaceBrush")]
        [InlineData("UiSelectedBrush", "UiContentBackgroundBrush")]
        [InlineData("UiPrimaryBrush", "UiSurfaceBrush")]
        public void NonTextPairs_ContrastAtLeast3_InBothThemes(
            string foreground, string background)
        {
            foreach (var palette in new[]
            {
                ThemeService.LightPalette, ThemeService.DarkPalette
            })
            {
                double ratio = Contrast(
                    palette[foreground], palette[background]);
                Assert.True(ratio >= 3.0,
                    $"{foreground} on {background}: {ratio:F2}");
            }
        }

        // سند 2026-12-27: Placeholder نص عادي ≥4.5، وDisabled
        // معفى WCAG لكن سقفنا الداخلي ≥3 حتى لا يختفي، وحلقة
        // التركيز مزدوجة (تركيز + أبيض) فتظهر على الزر الأساسي
        // نفسه وعلى السطح المجاور معًا.
        [Theory]
        [InlineData("UiPlaceholderBrush", "UiInputBackgroundBrush", 4.5)]
        [InlineData("UiPlaceholderBrush", "UiSurfaceBrush", 4.5)]
        [InlineData("UiTextMutedBrush", "UiInputBackgroundBrush", 4.5)]
        [InlineData("UiTextMutedBrush", "UiSurfaceBrush", 4.5)]
        [InlineData("UiDisabledTextBrush", "UiSurfaceBrush", 3.0)]
        [InlineData("UiDisabledTextBrush", "UiSurfaceAltBrush", 3.0)]
        [InlineData("UiDisabledTextBrush", "UiContentBackgroundBrush", 3.0)]
        [InlineData("UiDisabledTextBrush", "UiInputBackgroundBrush", 3.0)]
        public void PlaceholderAndDisabled_MeetInternalFloors(
            string foreground, string background, double floor)
        {
            foreach (var palette in new[]
            {
                ThemeService.LightPalette, ThemeService.DarkPalette
            })
            {
                double ratio = Contrast(
                    palette[foreground], palette[background]);
                Assert.True(ratio >= floor,
                    $"{foreground} on {background}: {ratio:F2}");
            }
        }

        // نوع المرجع (Static/Dynamic) تفرضه بوابة الطبقة 2
        // وحدها؛ هنا البنية فقط حتى لا يتكرر الشرط في مكانين.
        [Fact]
        public void FocusRing_IsDouble_SoVisibleOnPrimaryAndSurface()
        {
            string xaml = Read("Styles", "ShellStyles.xaml");
            Assert.Matches(
                "BorderBrush=\"\\{(?:Static|Dynamic)Resource "
                + "UiFocusBrush\\}\" BorderThickness=\"2\"", xaml);
            Assert.Matches(
                "BorderBrush=\"\\{(?:Static|Dynamic)Resource "
                + "UiOnColorBrush\\}\" BorderThickness=\"1\"", xaml);
        }

        // جذر «أسود على سمراء»: نمط ضمني للنصوص في القاموس
        // المشترك، فلا يرث أي TextBlock/Label أسود ويندوز.
        [Fact]
        public void ImplicitTextStyles_UseSemanticTextBrush()
        {
            string xaml = Read("Styles", "ShellStyles.xaml");
            Assert.Matches(
                "<Style TargetType=\"TextBlock\"><Setter "
                + "Property=\"Foreground\" Value=\"\\{(?:Static|Dynamic)"
                + "Resource UiTextBrush\\}\"/></Style>", xaml);
            Assert.Matches(
                "<Style TargetType=\"Label\"><Setter "
                + "Property=\"Foreground\" Value=\"\\{(?:Static|Dynamic)"
                + "Resource UiTextBrush\\}\"/></Style>", xaml);
        }

        // (فحص الألوان الصلبة في XAML/C# انتقل لبوابة الطبقة 2
        // في SemanticThemeColorGateTests بصفر تسامح وقوائم سماح
        // صريحة، فلا يتكرر هنا بصيغة أضعف.)

        // اللوحتان مفتاحًا بمفتاح: مفتاح في الفاتح بلا مقابل
        // داكن (أو العكس) يعني عنصرًا لا يتبدل مع الثيم، وقيمة
        // ليست #RRGGBB تكسر التحويل وقت التبديل لا وقت البناء.
        [Fact]
        public void LightAndDarkPalettes_SameKeys_ValidHexValues()
        {
            var light = ThemeService.LightPalette;
            var dark = ThemeService.DarkPalette;
            Assert.Equal(
                light.Keys.OrderBy(k => k, StringComparer.Ordinal),
                dark.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var palette in new[] { light, dark })
                foreach (var (key, value) in palette)
                    Assert.True(
                        Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$"),
                        $"{key}: قيمة ليست #RRGGBB: {value}");
        }

        // تغطية الرموز في الاتجاهين: كل فرشاة Ui*/Shell* معرّفة
        // في ShellStyles لها قيمة في اللوحتين (وإلا بقيت فاتحة
        // في الداكن)، وكل مفتاح Ui*/Shell* في اللوحة معرّف
        // هناك فعلًا (وإلا كان رمزًا ميتًا يظن مستعمله أنه يعمل).
        [Fact]
        public void ShellStyleBrushes_AndPaletteKeys_CoverEachOther()
        {
            string xaml = Read("Styles", "ShellStyles.xaml");
            var defined = Regex.Matches(xaml,
                    "<SolidColorBrush x:Key=\"((?:Ui|Shell)[^\"]+)\"")
                .Select(m => m.Groups[1].Value)
                .ToHashSet(StringComparer.Ordinal);
            var paletteKeys = ThemeService.LightPalette.Keys
                .Where(k => k.StartsWith("Ui", StringComparison.Ordinal)
                    || k.StartsWith("Shell", StringComparison.Ordinal))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Equal(
                defined.OrderBy(k => k, StringComparer.Ordinal),
                paletteKeys.OrderBy(k => k, StringComparer.Ordinal));
        }

        // التباين العالي: كل مفتاح معروف له دور نظامي، والنص
        // على السطح والتحديد بأقصى تباين ممكن. مخططان (داكن
        // وفاتح) حتى لا تنجح خريطة مضبوطة على مخطط واحد صدفة:
        // التغطية مفتاحًا بمفتاح، وكل قيمة إحدى الأدوار الخمسة
        // لا لون هوية متسرب، والأزواج الحاملة للنص ≥ 7:1.
        [Theory]
        [InlineData("#000000", "#FFFFFF", "#FFFF00", "#000000", "#808080")]
        [InlineData("#FFFFFF", "#000000", "#0000FF", "#FFFFFF", "#595959")]
        public void HighContrastPalette_CoversEveryKeyWithSystemRoles(
            string window, string windowText, string highlight,
            string highlightText, string grayText)
        {
            var palette = ThemeService.BuildHighContrastPalette(
                window, windowText, highlight, highlightText, grayText);
            Assert.Equal(
                ThemeService.LightPalette.Keys
                    .OrderBy(k => k, StringComparer.Ordinal),
                palette.Keys.OrderBy(k => k, StringComparer.Ordinal));
            var roles = new HashSet<string>
            {
                window, windowText, highlight, highlightText, grayText
            };
            foreach (var (key, value) in palette)
                Assert.True(roles.Contains(value),
                    $"{key}: قيمة خارج أدوار النظام: {value}");
            Assert.True(Contrast(palette["UiTextBrush"],
                palette["UiSurfaceBrush"]) >= 7.0);
            Assert.True(Contrast(palette["UiTextBrush"],
                palette["UiContentBackgroundBrush"]) >= 7.0);
            Assert.True(Contrast(palette["UiOnColorBrush"],
                palette["UiSelectedBrush"]) >= 7.0);
            Assert.True(Contrast(palette["UiHeaderTextBrush"],
                palette["UiHeaderBrush"]) >= 7.0);
            Assert.True(Contrast(palette["ShellSidebarTextBrush"],
                palette["ShellNavyBrush"]) >= 7.0);
            Assert.Equal(window, palette["UiMutedBackgroundBrush"]);
            Assert.Equal(grayText, palette["UiDisabledTextBrush"]);
            // Placeholder دور GrayText نظاميًا (كما في ربط
            // GrayTextBrushKey)؛ لو سقط لدور النافذة اختفى
            // النص الإرشادي على خلفية الحقل في التباين العالي.
            Assert.Equal(grayText, palette["UiPlaceholderBrush"]);
            Assert.Equal(highlight, palette["UiFocusBrush"]);
            Assert.Equal(highlight, palette["ShellFocusBrush"]);
        }

        // هوية واحدة: رموز Ui* وShell* لنفس الدور قيمة واحدة،
        // فلا تختلف الرئيسية عن الصفحات الداخلية.
        [Fact]
        public void UiAndShellTokens_ShareOneIdentity()
        {
            var light = ThemeService.LightPalette;
            Assert.Equal(light["ShellContentBackgroundBrush"],
                light["UiContentBackgroundBrush"]);
            Assert.Equal(light["ShellSurfaceBrush"],
                light["UiSurfaceBrush"]);
            Assert.Equal(light["ShellTextBrush"], light["UiTextBrush"]);
            Assert.Equal(light["ShellBorderBrush"],
                light["UiBorderBrush"]);
            // القائمتان الجانبية والأفقية في الفاتح بيضاء
            // بنص أسود بقرار الباشمهندس 2026-12-27
            Assert.Equal("#FFFFFF", light["ShellNavyBrush"]);
            Assert.Equal("#FFFFFF", light["ShellNavyDeepBrush"]);
            Assert.Equal(light["UiTextBrush"],
                light["ShellSidebarTextBrush"]);
            Assert.Equal(light["ShellPrimarySoftBrush"],
                light["UiInfoSoftBrush"]);
            Assert.Equal(light["ShellPrimaryBrush"],
                light["UiPrimaryBrush"]);

            var dark = ThemeService.DarkPalette;
            Assert.Equal(dark["ShellContentBackgroundBrush"],
                dark["UiContentBackgroundBrush"]);
            Assert.Equal(dark["ShellSurfaceBrush"],
                dark["UiSurfaceBrush"]);
            Assert.Equal(dark["ShellTextBrush"], dark["UiTextBrush"]);
            Assert.Equal(dark["ShellBorderBrush"],
                dark["UiBorderBrush"]);
            Assert.Equal(dark["ShellPrimarySoftBrush"],
                dark["UiInfoSoftBrush"]);
        }

        // القوائم المنسدلة في الداكن كانت فاتحة بنص لا يُقرأ:
        // فرش SystemColors لونها على رموز *Color المرافقة،
        // فلازم ThemeService يبدّلها مع الفرش، وبنود المنسدلة
        // على سطح الثيم صراحة في الوضعين.
        [Fact]
        public void DropdownMenus_FollowThemeInBothModes()
        {
            string theme = Read("Views", "Ui", "ThemeService.cs");
            Assert.Contains("key + \"Color\"", theme);
            string xaml = Read("Styles", "ShellStyles.xaml");
            Assert.Contains("Role\" Value=\"SubmenuItem\"", xaml);
            Assert.Contains("IsHighlighted", xaml);
        }

        // قاعدة الباشمهندس 2026-12-27: خلفية داكنة = أي نص
        // أبيض، ووضع فاتح = أي نص أسود، وجدول الكتابة بلا
        // تظليل (بديل/مرور/تحديد/تحديد نص) يلخبط أثناء الكتابة.
        [Fact]
        public void TextIsPureWhiteOnDarkAndPureBlackOnLight_GridsUnshaded()
        {
            string[] textKeys =
            {
                "UiTextBrush", "UiTextSecondaryBrush",
                "UiTextMutedBrush", "UiPrimaryTextBrush",
                "UiSuccessTextBrush", "UiDangerTextBrush",
                "UiWarningTextBrush", "UiPurpleTextBrush",
                "UiTealTextBrush", "UiDisabledTextBrush",
                "UiPlaceholderBrush", "ShellTextBrush",
                "ShellTextSecondaryBrush", "ShellSidebarTextBrush",
                "ShellSidebarMutedBrush", "DarkTextColor",
                "LightTextColor", "OnSurfaceBrush",
                "TextSecondaryBrush"
            };
            foreach (string key in textKeys)
            {
                Assert.Equal("#FFFFFF", ThemeService.DarkPalette[key]);
                Assert.Equal("#000000", ThemeService.LightPalette[key]);
            }
            // نص فوق خلفية ملونة/ترويسة داكنة أبيض في الوضعين
            foreach (string key in new[]
                     { "UiOnColorBrush", "UiHeaderTextBrush" })
            {
                Assert.Equal("#FFFFFF", ThemeService.DarkPalette[key]);
                Assert.Equal("#FFFFFF", ThemeService.LightPalette[key]);
            }
            string root = FindRepoRoot();
            foreach (string path in Directory.EnumerateFiles(
                         root, "*.xaml", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, path)
                    .Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/"))
                    continue;
                string text = File.ReadAllText(path);
                foreach (Match alt in Regex.Matches(text,
                             "AlternatingRowBackground=\"\\{"
                             + "(?:Static|Dynamic)Resource (\\w+)\\}\""))
                    Assert.True(
                        alt.Groups[1].Value == "UiSurfaceBrush",
                        $"{rel}: تظليل صف بديل {alt.Groups[1].Value}");
                Assert.DoesNotContain(
                    "SelectionBrush=\"{DynamicResource UiSelectedBrush}\"",
                    text);
            }
            string styles = Read("Styles", "ShellStyles.xaml");
            int grid = styles.IndexOf(
                "<Style TargetType=\"DataGrid\">",
                StringComparison.Ordinal);
            int tab = styles.IndexOf(
                "<Style TargetType=\"TabItem\">",
                StringComparison.Ordinal);
            string gridBlock = styles.Substring(grid, tab - grid);
            Assert.DoesNotContain("UiSelectedBrush", gridBlock);
            Assert.DoesNotContain("UiHoverBrush", gridBlock);
            Assert.DoesNotContain("UiSurfaceAltBrush", gridBlock);
            Assert.DoesNotContain("UiInfoSoftBrush", gridBlock);
            Assert.DoesNotContain("UiInactiveSelectionBrush", gridBlock);
        }

        // الصفحتان المذكورتان: الكحلي شريط ترويسة واحد فقط،
        // لا خلفية صفحة/بطاقة/حقل/صف جدول/قائمة.
        [Theory]
        [InlineData("OfficeAccountsContent.xaml")]
        [InlineData("EmployeesPageContent.xaml")]
        public void DarkPages_HeaderBrushIsHeaderStripOnly(string file)
        {
            string xaml = Read(file);
            Assert.Matches(
                "Background=\"\\{(?:Static|Dynamic)Resource "
                + "UiContentBackgroundBrush\\}\"", xaml);
            Assert.Single(Regex.Matches(xaml, "UiHeaderBrush"));
            Assert.DoesNotMatch(
                "RowBackground=\"\\{(?:Static|Dynamic)Resource "
                + "UiHeaderBrush\\}\"", xaml);
            Assert.DoesNotMatch(
                "AlternatingRowBackground=\"\\{(?:Static|Dynamic)"
                + "Resource UiHeaderBrush\\}\"", xaml);
        }

        // جذور الشاشات كلها خلفية المحتوى الموحدة، عدا الشريط
        // الجانبي الكحلي وشاشة البدء والإشعار الشفاف وأقسام
        // العقود الفرعية (بلا خلفية جذع أصلًا).
        [Fact]
        public void ScreenRoots_UseUnifiedContentBackground()
        {
            string root = FindRepoRoot();
            var allowed = new HashSet<string>
            {
                "UiContentBackgroundBrush", "ShellNavyBrush",
                "UiHeaderBrush", "Transparent"
            };
            foreach (string path in Directory.EnumerateFiles(
                         root, "*.xaml", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, path)
                    .Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/")
                    || rel.StartsWith("Styles/")
                    || rel.Contains("ContractSections/"))
                    continue;
                string text = File.ReadAllText(path);
                var m = Regex.Match(text,
                    @"^\s*(?:<!--.*?-->\s*)?<(?:\w+:)?"
                    + @"(?:Window|Page|UserControl)\b(.*?)/?>",
                    RegexOptions.Singleline);
                if (!m.Success)
                    continue;
                var bg = Regex.Match(m.Groups[1].Value,
                    @"Background=""(?:\{(?:Static|Dynamic)Resource "
                    + @"(\w+)\}|(\w+))""");
                if (!bg.Success)
                {
                    Assert.True(
                        rel == "Views/Shell/ShellSidebar.xaml",
                        $"{rel}: جذر بلا خلفية موحدة");
                    continue;
                }
                string token = bg.Groups[1].Success
                    ? bg.Groups[1].Value : bg.Groups[2].Value;
                Assert.True(allowed.Contains(token),
                    $"{rel}: خلفية جذر {token}");
                if (token == "UiHeaderBrush")
                    Assert.Equal("Views/StartupStatusWindow.xaml", rel);
            }
        }

        private static double Contrast(string a, string b)
        {
            double Luminance(string hex)
            {
                double Channel(int i)
                {
                    double c = Convert.ToInt32(
                        hex.Substring(i, 2), 16) / 255.0;
                    return c <= 0.03928
                        ? c / 12.92
                        : Math.Pow((c + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * Channel(1)
                    + 0.7152 * Channel(3)
                    + 0.0722 * Channel(5);
            }
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }
    }
}
