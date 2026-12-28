using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// Ratchet جودة (2026-12-26): سقوف مقاسة فعليًا من الشجرة
    /// لحظة كتابتها، تمنع التراجع الصامت في المسارات الأربعة
    /// (معمارية/محاسبة/أمان/واجهة). رفع أي سقف يحتاج مبررًا
    /// مكتوبًا في نفس التعديل؛ خفضه عند أي تحسين واجب.
    /// النطاق: كود الإنتاج فقط (بلا Migrations/Tests/Installer/obj/bin).
    /// </summary>
    public class QualityRatchet20261226Tests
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

        private static List<string> ProdCs(string root) =>
            Directory.EnumerateFiles(root, "*.cs",
                    SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(root, p)
                    .Replace('\\', '/'))
                // النطاق كما في ArchitectureRatchet: إنتاج فقط؛
                // tools أدوات جانبية وobj/bin الجذريان مولّدان
                // (كانا يدخلان خطأً فيعدّان ملف .g.cs عملاقًا
                // وcatch في harness). السقوف نفسها لم تتغير.
                .Where(p => !p.StartsWith("Migrations/")
                    && !p.StartsWith("SimpleAccountingAppNew.Tests/")
                    && !p.StartsWith("Installer/")
                    && !p.StartsWith("tools/")
                    && !p.StartsWith("PortalHost/")
                    && !p.StartsWith("PortalHost.Tests/")
                    && !p.StartsWith("obj/") && !p.StartsWith("bin/")
                    && !p.Contains("/obj/") && !p.Contains("/bin/"))
                .ToList();

        private static int Count(string root, IEnumerable<string> files,
            string pattern) => files.Sum(p => Regex.Matches(
            File.ReadAllText(Path.Combine(root, p)), pattern).Count);

        // ---- معمارية: لا نمو جديد للأنماط المكلفة ----
        [Fact]
        public void Architecture_AsyncVoid_DoesNotGrow()
        {
            string root = FindRepoRoot();
            Assert.True(Count(root, ProdCs(root), @"async\s+void") <= 280);
        }

        [Fact]
        public void Architecture_EmptyCatch_DoesNotGrow()
        {
            string root = FindRepoRoot();
            Assert.True(Count(root, ProdCs(root),
                @"catch\s*(\([^)]*\))?\s*\{\s*\}") <= 38);
        }

        [Fact]
        public void Architecture_MessageBoxInServices_DoesNotGrow()
        {
            string root = FindRepoRoot();
            var services = ProdCs(root)
                .Where(p => p.StartsWith("Services/")).ToList();
            Assert.True(Count(root, services, @"MessageBox\.Show") <= 12);
        }

        [Fact]
        public void Architecture_NewDbContextInCodeBehind_DoesNotGrow()
        {
            string root = FindRepoRoot();
            var behind = ProdCs(root)
                .Where(p => p.EndsWith(".xaml.cs")).ToList();
            Assert.True(Count(root, behind,
                @"new\s+AppDbContext") <= 86);
        }

        [Fact]
        public void Architecture_GodFilesOver100Kb_DoNotMultiply()
        {
            string root = FindRepoRoot();
            int big = ProdCs(root).Count(p =>
                new FileInfo(Path.Combine(root, p)).Length > 100_000);
            // كان 4 ملفات >100KB (244/125/119/105) فقُسمت
            // partials/أنواع حرفية 2026-12-28 وصار المقاس صفرًا؛
            // السقف صفر لقفل المكسب لا 2 كما كان.
            Assert.True(big <= 0,
                $"ملفات إنتاج فوق 100KB: {big} — قسّمها partial");
        }

        // ---- محاسبة: المال decimal، لا double جديد ----
        [Fact]
        public void Accounting_DoubleMoneyInModels_DoesNotGrow()
        {
            string root = FindRepoRoot();
            var models = ProdCs(root)
                .Where(p => p.StartsWith("Models/")).ToList();
            Assert.True(Count(root, models,
                @"public\s+double\s+\w*(Amount|Price|Total|Balance|Cost|Fee)\w*")
                <= 16);
        }

        [Fact]
        public void Accounting_RawSql_DoesNotGrow()
        {
            string root = FindRepoRoot();
            Assert.True(Count(root, ProdCs(root),
                @"FromSql|ExecuteSql") <= 2);
        }

        // ---- أمان: ثوابت صفرية/مقفلة ----
        [Fact]
        public void Security_NoPlainHttpEndpointsInProd()
        {
            string root = FindRepoRoot();
            int bad = 0;
            foreach (string p in ProdCs(root))
                foreach (Match m in Regex.Matches(
                    File.ReadAllText(Path.Combine(root, p)),
                    @"http://[^\s""']+"))
                    if (!m.Value.Contains("w3.org")
                        && !m.Value.Contains("microsoft.com")
                        && !m.Value.Contains("schemas"))
                        bad++;
            Assert.Equal(0, bad);
        }

        [Fact]
        public void Security_PasswordLiteralFiles_DoNotGrow()
        {
            string root = FindRepoRoot();
            int files = ProdCs(root).Count(p => Regex.IsMatch(
                File.ReadAllText(Path.Combine(root, p)),
                @"(?i)password\s*=\s*"""));
            Assert.True(files <= 2);
        }

        // ---- واجهة: RTL ثابت والألوان الصلبة لا تزيد ----
        [Fact]
        public void Ui_XamlWithoutRtl_DoesNotGrow()
        {
            string root = FindRepoRoot();
            var xaml = Directory.EnumerateFiles(root, "*.xaml",
                    SearchOption.AllDirectories)
                .Where(p => !p.Replace('\\', '/').Contains("/obj/"))
                .ToList();
            // قواميس الأنماط (جذر ResourceDictionary) لا خاصية
            // FlowDirection لها أصلًا فتُستبعد من العدّ؛ كل
            // شاشة/قسم فعلي يجب أن يصرّح RightToLeft بنفسه
            // (أُضيف لأقسام العقود الخمسة 2026-12-28).
            int noRtl = xaml.Count(p =>
            {
                string text = File.ReadAllText(p);
                string trimmed = text.TrimStart(
                    '\uFEFF', ' ', '\r', '\n', '\t');
                bool isDictionary = trimmed.StartsWith(
                    "<ResourceDictionary", StringComparison.Ordinal)
                    || trimmed.StartsWith("<!--", StringComparison.Ordinal)
                        && text.Contains("<ResourceDictionary")
                        && !text.Contains("<UserControl")
                        && !text.Contains("<Window");
                return !isDictionary
                    && !text.Contains("RightToLeft");
            });
            Assert.True(noRtl <= 1,
                $"ملفات XAML بلا RightToLeft: {noRtl} فوق سقف 1");
        }

        [Fact]
        public void Ui_HardcodedHexColors_DoNotGrow()
        {
            string root = FindRepoRoot();
            var xaml = Directory.EnumerateFiles(root, "*.xaml",
                    SearchOption.AllDirectories)
                .Where(p => !p.Replace('\\', '/').Contains("/obj/"))
                .ToList();
            int hex = xaml.Sum(p => Regex.Matches(
                File.ReadAllText(p), @"#[0-9A-Fa-f]{6,8}\b").Count);
            Assert.True(hex <= 165); // 159 مقاسة بعد توكنز Ui* 2026-12-26: تعريفات/ظلال/طباعة فقط
        }
    }
}
