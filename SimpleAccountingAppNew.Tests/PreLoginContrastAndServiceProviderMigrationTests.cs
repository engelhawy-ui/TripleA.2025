using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// شاشات ما قبل الدخول (2026-12-27): كتابة سوداء على خلفية
    /// سمراء في إعداد أول تشغيل 3.1.7 لأن عناوين TextBlock بلا
    /// Foreground صريح تأخذ الأسود الافتراضي، ولا نمط ضمني
    /// لـTextBlock في القواميس. البوابة: كل عنصر نصي في الشاشات
    /// الأربع له لون صريح من رموز الثيم، والنافذة نفسها تحمل
    /// لون النص وخط البرنامج الموحد، وأزواجها ≥ 4.5:1.
    /// وترحيل مقدم خدمة: إعلان Navigation("Assignments") قبل
    /// تعريف العلاقة أسقط بناء النموذج الهدف (نفس نمط Charges
    /// 2026-12-26)؛ العلاقة تنشئ التنقل فلا إعلان مسبق.
    /// </summary>
    public class PreLoginContrastAndServiceProviderMigrationTests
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
        [InlineData("FirstRunSetupWindow.xaml")]
        [InlineData("LoginPage.xaml")]
        [InlineData("ForceChangePasswordWindow.xaml")]
        public void PreLoginWindow_CarriesTextForegroundAndUnifiedFont(
            string file)
        {
            string xaml = Read(file);
            Assert.Contains(
                "Foreground=\"{DynamicResource UiTextBrush}\"", xaml);
            Assert.Contains("FontFamily=\"Segoe UI\"", xaml);
        }

        [Fact]
        public void StartupWindow_CarriesOnColorForeground()
        {
            string xaml = Read("Views", "StartupStatusWindow.xaml");
            Assert.Contains(
                "Foreground=\"{DynamicResource UiOnColorBrush}\"", xaml);
            Assert.Contains("FontFamily=\"Segoe UI\"", xaml);
        }

        // كل TextBlock/RadioButton/CheckBox/Button/TextBox/
        // PasswordBox في شاشات ما قبل الدخول له Foreground
        // صريح (أو Setter في نمطه) — لا أسود افتراضي أبدًا.
        [Theory]
        [InlineData("FirstRunSetupWindow.xaml")]
        [InlineData("LoginPage.xaml")]
        [InlineData("ForceChangePasswordWindow.xaml")]
        [InlineData("Views/StartupStatusWindow.xaml")]
        public void PreLoginScreens_EveryTextElementHasExplicitForeground(
            string file)
        {
            string xaml = Read(file.Split('/'));
            foreach (Match m in Regex.Matches(xaml,
                @"<(TextBlock|RadioButton|CheckBox|Button|TextBox"
                + @"|PasswordBox|Label)\b[^>]*?(/?)>",
                RegexOptions.Singleline))
            {
                string tag = m.Value;
                if (tag.Contains("Foreground="))
                    continue;
                // زر بنمط داخلي يضبط Foreground (زر الدخول)
                int end = xaml.IndexOf(
                    "</" + m.Groups[1].Value + ">",
                    m.Index, StringComparison.Ordinal);
                string body = end > m.Index
                    ? xaml.Substring(m.Index, end - m.Index)
                    : string.Empty;
                Assert.True(
                    body.Contains("Property=\"Foreground\""),
                    $"{file}: عنصر بلا لون نص صريح: "
                    + tag.Substring(0, Math.Min(120, tag.Length)));
            }
        }

        // خانة مسار قاعدة البيانات سطح إدخال لا كتلة زرقاء:
        // نصها UiText على UiInput في الوضعين.
        [Fact]
        public void DatabaseFolderBox_IsInputSurfaceNotPrimaryBlock()
        {
            string xaml = Read("FirstRunSetupWindow.xaml");
            var m = Regex.Match(xaml,
                @"<TextBox x:Name=""txtDatabaseFolder""[^>]*?/>",
                RegexOptions.Singleline);
            Assert.True(m.Success);
            Assert.Contains("UiInputBackgroundBrush", m.Value);
            Assert.Contains("UiTextBrush", m.Value);
            Assert.DoesNotContain("UiPrimaryBrush", m.Value);
        }

        [Theory]
        [InlineData("UiTextBrush", "UiSurfaceBrush")]
        [InlineData("UiTextBrush", "UiContentBackgroundBrush")]
        [InlineData("UiTextBrush", "UiInputBackgroundBrush")]
        [InlineData("UiTextBrush", "UiSurfaceAltBrush")]
        [InlineData("UiTextSecondaryBrush", "UiInputBackgroundBrush")]
        [InlineData("UiDangerTextBrush", "UiSurfaceBrush")]
        [InlineData("UiOnColorBrush", "UiPrimaryBrush")]
        [InlineData("UiOnColorBrush", "UiHeaderBrush")]
        public void PreLoginPairs_ContrastAtLeast45_InBothThemes(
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

        // لا إعلان تنقل مسبق في مصمم ترحيل مقدم خدمة ولا في
        // اللقطة: Assignments وPayments تنشئهما العلاقتان.
        // البحث محصور في كتل الكيانات الثلاثة نفسها: علاقات
        // Payments لكيانات أخرى لا تخص هذا الاختبار، وإعلان
        // التنقل الختامي الذي تولّده EF بعد العلاقات في آخر
        // النموذج مسموح؛ الممنوع Navigation داخل كتلة
        // الخصائص (قبل تعريف العلاقة) وحدها.
        [Theory]
        [InlineData("Migrations",
            "20261227010000_AddServiceProvider.Designer.cs")]
        [InlineData("Migrations", "AppDbContextModelSnapshot.cs")]
        public void ServiceProviderModel_NoPredeclaredNavigations(
            string folder, string file)
        {
            string src = Read(folder, file);
            const string provider =
                "SimpleAccountingAppNew.Models.ServiceProviders" +
                ".ServiceProvider";
            const string assignment = provider + "Assignment";
            const string payment = provider + "Payment";

            // العلاقتان في كتلتيهما تحديدًا لا في أي موضع
            string assignmentRelations =
                EntityBlock(src, assignment, "b.HasOne(");
            Assert.Matches(new Regex(
                @"b\.HasOne\(""" + Regex.Escape(provider) +
                @""", ""ServiceProvider""\)\s*" +
                @"\.WithMany\(""Assignments""\)"),
                assignmentRelations);
            string paymentRelations =
                EntityBlock(src, payment, "b.HasOne(");
            Assert.Matches(new Regex(
                @"b\.HasOne\(""" + Regex.Escape(assignment) +
                @""", ""Assignment""\)\s*" +
                @"\.WithMany\(""Payments""\)"),
                paymentRelations);

            // لا Navigation داخل كتلتَي الخصائص؛ الكتلة
            // الختامية (تنقلات فقط) خارج هذا المنع قصدًا
            Assert.DoesNotContain("b.Navigation(",
                EntityBlock(src, provider, "b.Property<"));
            Assert.DoesNotContain("b.Navigation(",
                EntityBlock(src, assignment, "b.Property<"));
        }

        // كتلة كيان بعينها الحاملة لعلامة مميزة (خصائص أو
        // علاقات): من modelBuilder.Entity حتى الكيان التالي.
        private static string EntityBlock(
            string src, string entity, string marker)
        {
            var starts = Regex.Matches(src,
                @"modelBuilder\.Entity\(""([^""]+)"", b =>");
            for (int i = 0; i < starts.Count; i++)
            {
                if (starts[i].Groups[1].Value != entity)
                    continue;
                int end = i + 1 < starts.Count
                    ? starts[i + 1].Index
                    : src.Length;
                string block = src.Substring(
                    starts[i].Index, end - starts[i].Index);
                if (block.Contains(marker))
                    return block;
            }
            throw new InvalidOperationException(
                $"كتلة {entity} الحاملة {marker} غائبة");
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
