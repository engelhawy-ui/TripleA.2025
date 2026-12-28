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
    /// رفع الواجهة (2026-12-26): رموز ثيم دلالية بداكن كامل،
    /// إدخال عربي معمّم، ومسودات — مقفلة باختبارات حتى لا
    /// ترجع الألوان الصلبة أو ينكسر التباين بصمت.
    /// </summary>
    public class UiTokensArabicDraftTests
    {

        // صنف مفكك إلى partials (موجة الشاشات الكبيرة 2026-12-26):
        // مصدره مجموع أجزائه بترتيبها الأصلي، النواة أولًا،
        // لا ملف واحد بعينه — كما ReadGeminiPartials قبلها
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? pattern = name switch
            {
                "AccountsContent.xaml.cs" => "AccountsContent*.cs",
                "AIChatPage.xaml.cs" => "AIChatPage*.cs",
                "PurchaseInvoicesContent.xaml.cs" =>
                    "PurchaseInvoicesContent*.cs",
                "BackupRestoreWindow.xaml.cs" =>
                    "BackupRestoreWindow*.cs",
                "App.xaml.cs" => "App.*.cs",
                "AppDbContext.cs" => "AppDbContext*.cs",
                "ExcelFilesPage.xaml.cs" => "ExcelFilesPage*.cs",
                "OfficeAccountsContent.xaml.cs" =>
                    "OfficeAccountsContent*.cs",
                "ProfessionalContractsPage.xaml.cs" =>
                    "ProfessionalContractsPage*.cs",
                _ => null
            };
            if (pattern == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            return string.Concat(Directory
                .GetFiles(Path.GetDirectoryName(path)!, pattern)
                .OrderBy(f => f == path ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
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

        [Fact]
        public void Palettes_CoverSameKeys_IncludingEveryUiToken()
        {
            Assert.Equal(
                ThemeService.LightPalette.Keys.OrderBy(k => k),
                ThemeService.DarkPalette.Keys.OrderBy(k => k));
            string shell = File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Styles", "ShellStyles.xaml"));
            var tokens = Regex.Matches(shell,
                    @"x:Key=""(Ui[A-Za-z]+Brush)""")
                .Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.True(tokens.Count >= 35, $"Ui tokens: {tokens.Count}");
            foreach (string token in tokens)
            {
                Assert.True(ThemeService.LightPalette.ContainsKey(token),
                    $"LightPalette missing {token}");
                Assert.True(ThemeService.DarkPalette.ContainsKey(token),
                    $"DarkPalette missing {token}");
            }
        }

        [Theory]
        [InlineData("UiTextBrush", "UiSurfaceBrush")]
        [InlineData("UiTextBrush", "UiContentBackgroundBrush")]
        [InlineData("UiTextSecondaryBrush", "UiSurfaceBrush")]
        [InlineData("UiTextMutedBrush", "UiSurfaceBrush")]
        [InlineData("UiPrimaryTextBrush", "UiSurfaceBrush")]
        [InlineData("UiSuccessTextBrush", "UiSurfaceBrush")]
        [InlineData("UiDangerTextBrush", "UiSurfaceBrush")]
        [InlineData("UiWarningTextBrush", "UiWarningSoftBrush")]
        [InlineData("UiOnColorBrush", "UiPrimaryBrush")]
        [InlineData("UiOnColorBrush", "UiSuccessBrush")]
        [InlineData("UiOnColorBrush", "UiDangerBrush")]
        [InlineData("UiOnColorBrush", "UiWarningBrush")]
        [InlineData("UiHeaderTextBrush", "UiHeaderBrush")]
        public void TextOnSurface_ContrastAtLeast45_InBothThemes(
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

        [Fact]
        public void XamlScreens_UseTokens_NotHardcodedColors()
        {
            string root = FindRepoRoot();
            // المسموح: تعريفات الفرش في قواميس الأنماط والظلال
            // فقط؛ الطباعة والمسودة الشهرية صارتا رموزًا دلالية
            // كغيرهما (توحيد الهوية 2026-12-27).
            var allowed = new HashSet<string>
            {
                "Styles/ShellStyles.xaml", "Styles/CommonStyles.xaml",
                "App.xaml", "PreviewWindow.xaml"
            };
            foreach (string path in Directory.EnumerateFiles(
                         root, "*.xaml", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, path)
                    .Replace('\\', '/');
                if (rel.Contains("/obj/") || allowed.Contains(rel))
                    continue;
                string text = File.ReadAllText(path);
                foreach (Match m in Regex.Matches(text,
                             @"(Background|Foreground|BorderBrush)=""(#[0-9A-Fa-f]{6}|White|Black)"""))
                    Assert.Fail($"{rel}: لون صلب {m.Value}");
            }
        }

        [Theory]
        [InlineData("AmountTextBox", null, ArabicInputKind.Amount)]
        [InlineData("txtPhone", null, ArabicInputKind.Phone)]
        [InlineData("SearchBox", null, ArabicInputKind.Search)]
        [InlineData("ClientNameTextBox", null, ArabicInputKind.Text)]
        [InlineData("ClientNameTextBox", "amount", ArabicInputKind.Amount)]
        [InlineData("AmountTextBox", "text", ArabicInputKind.Text)]
        public void Classify_ByNameWithTagOverride(
            string name, string? tag, ArabicInputKind expected) =>
            Assert.Equal(expected, ArabicInputLogic.Classify(name, tag));

        [Theory]
        [InlineData(ArabicInputKind.Amount, "١٢٬٣٤٥٫٥٠", "12345.50")]
        [InlineData(ArabicInputKind.Phone, "+٢٠ ١٠٠-٠٨٤", "+20100084")]
        [InlineData(ArabicInputKind.Email, "  a@b.com ", "a@b.com")]
        public void Normalize_ArabicDigitsAndSeparators(
            ArabicInputKind kind, string input, string expected) =>
            Assert.Equal(expected, ArabicInputLogic.Normalize(kind, input));

        [Fact]
        public void AmountPreview_ShowsWhatWillBeSaved()
        {
            string? preview = ArabicInputLogic.AmountPreviewText("١١٢٠٠");
            Assert.NotNull(preview);
            Assert.Contains("11,200.00", preview);
            Assert.Contains("١١", preview);
            Assert.Null(ArabicInputLogic.AmountPreviewText(""));
        }

        [Theory]
        [InlineData("🔐 تسجيل الدخول", "تسجيل الدخول")]
        [InlineData("اسم العميل:", "اسم العميل")]
        [InlineData("  ", null)]
        public void CleanLabel_ForScreenReaderNames(
            string input, string? expected) =>
            Assert.Equal(expected, ArabicInput.CleanLabel(input));

        [Fact]
        public void DraftAutosave_AndArabicInput_AreWiredCentrally()
        {
            string root = FindRepoRoot();
            string app = ReadPartialAware(root, "App.xaml.cs");
            Assert.Contains("ArabicInput.Attach(box)", app);
            Assert.Contains("ScheduleReapplyForNewContent", app);
            string contract = File.ReadAllText(Path.Combine(
                root, "Views", "ContractFormShared.cs"));
            Assert.Contains("FormDraftAutosave.Attach", contract);
            Assert.Contains("_draft?.Clear()", contract);
        }
    }
}
