using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// موجة واجهة 2026-12-27: تصنيف إدخال بكلمات الاسم لا
    /// بحروف فرعية، نوع رقمي للأبعاد، مسودة راديو، اختصارات
    /// Shift/F1، ثيم مبكر متتبع للنظام، وألوان ابتدائية
    /// مطابقة للوحة الفاتح فلا قفزة لون عند أول تطبيق.
    /// </summary>
    public class UiWave20261227Tests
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

        // Governorate ليست Rate، وAccount ليست Count،
        // ووصف أساس الأتعاب/ملاحظات السحب نص لا مبلغ.
        [Theory]
        [InlineData("CityAndGovernorateTextBox", ArabicInputKind.Text)]
        [InlineData("PieceGovernorateTextBox", ArabicInputKind.Text)]
        [InlineData("FeeBasisTextBox", ArabicInputKind.Text)]
        [InlineData("WithdrawalNotesBox", ArabicInputKind.Text)]
        [InlineData("BankAccountNumberTextBox", ArabicInputKind.Text)]
        [InlineData("PaymentMethodBox", ArabicInputKind.Text)]
        [InlineData("EngineerTaxIdTextBox", ArabicInputKind.Text)]
        [InlineData("VatLinesBox", ArabicInputKind.Text)]
        [InlineData("MinAmountFilter", ArabicInputKind.Amount)]
        [InlineData("EstimatedBudgetTextBox", ArabicInputKind.Amount)]
        [InlineData("PartnerCapitalBox", ArabicInputKind.Amount)]
        [InlineData("OtherDeductionsBox", ArabicInputKind.Amount)]
        [InlineData("ContingencyBox", ArabicInputKind.Amount)]
        [InlineData("DownPaymentTextBox", ArabicInputKind.Amount)]
        [InlineData("AmountTextBox", ArabicInputKind.Amount)]
        [InlineData("OfficeWhatsAppTextBox", ArabicInputKind.Phone)]
        [InlineData("AreaBox", ArabicInputKind.Numeric)]
        [InlineData("PlotAreaTextBox", ArabicInputKind.Numeric)]
        [InlineData("txtCalcBrickWallHeight", ArabicInputKind.Numeric)]
        [InlineData("txtCalcCeramicTilesPerCarton",
            ArabicInputKind.Numeric)]
        [InlineData("LicenseValidityMonthsTextBox",
            ArabicInputKind.Numeric)]
        [InlineData("SearchTextBox", ArabicInputKind.Search)]
        [InlineData("مساحة القطعة", ArabicInputKind.Numeric)]
        [InlineData("قيمة العقد", ArabicInputKind.Amount)]
        public void Classify_ByNameWordsNotSubstrings(
            string name, ArabicInputKind expected) =>
            Assert.Equal(expected,
                ArabicInputLogic.Classify(name, null));

        [Theory]
        [InlineData("AmountTextBox", "numeric",
            ArabicInputKind.Numeric)]
        [InlineData("AreaBox", "amount", ArabicInputKind.Amount)]
        [InlineData("AreaBox", "text", ArabicInputKind.Text)]
        public void Classify_TagStillWins(
            string name, string tag, ArabicInputKind expected) =>
            Assert.Equal(expected,
                ArabicInputLogic.Classify(name, tag));

        [Fact]
        public void NameWords_SplitsCamelCase()
        {
            Assert.Equal(
                new[] { "txt", "calc", "wall", "height", "cm" },
                ArabicInputLogic.NameWords("txtCalcWallHeightCm"));
            Assert.Equal(
                new[] { "min", "amount", "filter" },
                ArabicInputLogic.NameWords("MinAmountFilter"));
        }

        [Fact]
        public void Normalize_NumericArabicDigits()
        {
            Assert.Equal("12.50", ArabicInputLogic.Normalize(
                ArabicInputKind.Numeric, "١٢٫٥٠"));
            Assert.Equal("11,200.00", ArabicInputLogic
                .AmountPreviewText("١١٢٠٠")!
                .Split(':')[1].Trim().Split(' ')[0]);
        }

        [Fact]
        public void CleanLabel_KeepsShortcutPlusAndPercent()
        {
            Assert.Equal("حفظ Ctrl+S",
                ArabicInput.CleanLabel("💾 حفظ Ctrl+S:"));
            Assert.Equal("نسبة 5%",
                ArabicInput.CleanLabel("نسبة 5%"));
        }

        private static ShortcutContext Dialog() => new(
            IsMultilineTextBox: false,
            IsButtonFocused: false,
            IsComboBoxFocused: false,
            IsDataGridFocused: false,
            EnterSavesForm: true,
            IsDialog: true);

        [Theory]
        [InlineData(ShortcutKey.S, ShortcutAction.None)]
        [InlineData(ShortcutKey.N, ShortcutAction.None)]
        [InlineData(ShortcutKey.F, ShortcutAction.None)]
        [InlineData(ShortcutKey.P, ShortcutAction.None)]
        [InlineData(ShortcutKey.K, ShortcutAction.None)]
        public void CtrlShiftLetter_IsNotOurShortcut(
            ShortcutKey key, ShortcutAction expected) =>
            Assert.Equal(expected, KeyboardShortcutLogic.Resolve(
                key, ctrl: true, alt: false, shift: true, Dialog()));

        [Fact]
        public void ShiftEnter_DoesNotSave_F1OpensHelp()
        {
            Assert.Equal(ShortcutAction.None,
                KeyboardShortcutLogic.Resolve(
                    ShortcutKey.Enter, ctrl: false, alt: false,
                    shift: true, Dialog()));
            Assert.Equal(ShortcutAction.Save,
                KeyboardShortcutLogic.Resolve(
                    ShortcutKey.Enter, ctrl: false, alt: false,
                    shift: false, Dialog()));
            Assert.Equal(ShortcutAction.Help,
                KeyboardShortcutLogic.Resolve(
                    ShortcutKey.F1, ctrl: false, alt: false,
                    shift: false, Dialog()));
            Assert.Equal(ShortcutAction.None,
                KeyboardShortcutLogic.Resolve(
                    ShortcutKey.F1, ctrl: true, alt: false,
                    shift: false, Dialog()));
            // التوقيع القديم باقٍ بلا تغيير سلوك
            Assert.Equal(ShortcutAction.Save,
                KeyboardShortcutLogic.Resolve(
                    ShortcutKey.S, ctrl: true, alt: false, Dialog()));
        }

        [Fact]
        public void DraftDate_RoundTripsInvariantly()
        {
            var date = new DateTime(2026, 12, 27);
            Assert.Equal("2026-12-27",
                FormDraftAutosave.DraftDateText(date));
            Assert.True(FormDraftAutosave.TryParseDraftDate(
                "2026-12-27", out var parsed));
            Assert.Equal(date, parsed);
            Assert.False(FormDraftAutosave.TryParseDraftDate(
                "ليس تاريخًا", out _));
            Assert.False(FormDraftAutosave.TryParseDraftDate(
                null, out _));
        }

        [Fact]
        public void DraftAutosave_CapturesRadioButtons()
        {
            string source = Read("Views", "Ui", "FormDraftAutosave.cs");
            Assert.Contains("case RadioButton radio", source);
            Assert.Contains("\"R:\" + radio.Name", source);
        }

        [Theory]
        [InlineData(AppThemeMode.System,
            UserPreferenceCategory.General, true)]
        [InlineData(AppThemeMode.System,
            UserPreferenceCategory.VisualStyle, true)]
        [InlineData(AppThemeMode.Dark,
            UserPreferenceCategory.General, false)]
        [InlineData(AppThemeMode.Light,
            UserPreferenceCategory.General, false)]
        [InlineData(AppThemeMode.System,
            UserPreferenceCategory.Mouse, false)]
        public void SystemThemeChange_ReappliesOnlyInSystemMode(
            AppThemeMode mode, UserPreferenceCategory category,
            bool expected) =>
            Assert.Equal(expected,
                ThemeService.ShouldReapplyOnSystemChange(
                    mode, category));

        [Fact]
        public void Theme_LoadsAtStartupBeforeLogin()
        {
            string app = Read("App.03Startup.cs");
            int theme = app.IndexOf(
                "ThemeService.LoadAndApply()",
                StringComparison.Ordinal);
            int login = app.IndexOf(
                "new LoginPage()",
                StringComparison.Ordinal);
            Assert.True(theme >= 0 && login > theme,
                "الثيم يجب أن يُحمَّل قبل شاشة الدخول");
            string service = Read("Views", "Ui", "ThemeService.cs");
            Assert.Contains("UserPreferenceChanged", service);
        }

        // لون الفرشاة الابتدائي في الأنماط = لوحة الفاتح،
        // فلا يتغير لون الشاشة لحظة أول Apply ولا تبقى
        // شاشة قبل Shell بلون مختلف عن بعدها.
        [Fact]
        public void InitialBrushColors_MatchLightPalette()
        {
            foreach (string[] parts in new[]
            {
                new[] { "Styles", "CommonStyles.xaml" },
                new[] { "Styles", "ShellStyles.xaml" },
                new[] { "App.xaml" },
                new[] { "NotificationsPage.xaml" },
            })
            {
                string xaml = Read(parts);
                // فرشاة بلون صلب، أو فرشاة لونها DynamicResource
                // لمورد Color ابتدائي (نمط منع ختم WPF للفرشاة)
                var initials = Regex.Matches(xaml,
                        @"<SolidColorBrush x:Key=""([^""]+)"" "
                        + @"Color=""(#[0-9A-Fa-f]{6})""/>")
                    .Select(m => (m.Groups[1].Value, m.Groups[2].Value))
                    .Concat(Regex.Matches(xaml,
                        @"<Color x:Key=""(\w+)Color"">"
                        + @"(#[0-9A-Fa-f]{6})</Color>")
                    .Select(m => (m.Groups[1].Value, m.Groups[2].Value)));
                foreach (var (key, initial) in initials)
                {
                    if (!ThemeService.LightPalette.TryGetValue(
                            key, out string? light))
                        continue;
                    Assert.True(
                        string.Equals(initial, light,
                            StringComparison.OrdinalIgnoreCase),
                        $"{string.Join("/", parts)}: {key} " +
                        $"{initial} != {light}");
                }
            }
        }

        [Fact]
        public void AiChatBubble_UsesThemeTokenNotHardcodedGradient()
        {
            string xaml = Read("AIChatPage.xaml");
            Assert.DoesNotContain("GradientStop", xaml);
            Assert.Contains("UiPrimaryBrush", xaml);
        }

        // نص النجاح على خلفيته الناعمة كان 4.37:1 في الفاتح
        [Theory]
        [InlineData("UiSuccessTextBrush", "UiSuccessSoftBrush")]
        [InlineData("UiSuccessTextBrush", "UiSurfaceBrush")]
        [InlineData("UiTextBrush", "UiInputBackgroundBrush")]
        [InlineData("ShellSidebarMutedBrush", "ShellNavyBrush")]
        [InlineData("UiPrimaryTextBrush", "UiInfoSoftBrush")]
        public void MoreTextPairs_ContrastAtLeast45(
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
    }
}
