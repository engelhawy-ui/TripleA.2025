using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 78/79: سقوف راتشت مقاسة فعليًا من الشجرة
    /// 2026-12-28 (صافي إنتاج تقريبي 225,337 سطرًا، أكبر ملف
    /// 4,832، كلاسات static ‏487) بهامش دمج صغير لأن موجات
    /// متوازية كانت تضيف أثناء القياس؛ الهامش يُضيَّق للمقاس
    /// الفعلي بعد دمج الموجات، ولا يُرفع سقف أبدًا بلا مبرر
    /// مكتوب في نفس التعديل. النطاق: إنتاج فقط (بلا
    /// Migrations/Tests/Installer/obj/bin). هدف مهمة 78
    /// (168–176 ألفًا) لم يتحقق: الإنتاج نما بمزايا Plan4
    /// فوق خط 192.7 ألفًا الأصلي — انظر
    /// docs/PLAN4-TASKS-78-81-MEASUREMENT.md.
    /// موجة 3 (2026-12-28): صُحح النطاق باستبعاد
    /// PortalHost/PortalHost.Tests (Compile Remove في
    /// csproj الرئيسي؛ كانا يدخلان خطأً: 1,110 أسطر صافية
    /// و4 كلاسات static ليست من إنتاج البرنامج المكتبي)
    /// وحُذف ميت مثبت ~1,250 سطرًا صافيًا، ومع ذلك بقي
    /// الإجمالي والـstatic فوق السقفين بنمو موجات Plan4
    /// المتوازية — السقوف لم تُرفع، والاختراق موثق في
    /// وثيقة القياس حتى معايرة الدمج/حسم النطاق.
    /// DEDUP-03 (2026-12-28): أُزيلت أسطر using المكررة
    /// مع الضمني الفعلي للمشروع (5: System و
    /// Collections.Generic وLinq وThreading و
    /// Threading.Tasks كما في GlobalUsings المولّدة):
    /// ‏2,141 سطرًا في 754 ملف إنتاج، فهبط الصافي
    /// 233,870 ← 231,729 وأكبر ملف 1,869 ← 1,867،
    /// وخُفض السقفان لقفل المكسب (232,000 ← 231,800
    /// و2,100 ← 1,900). استُبعدت 55 سطرًا في 18 ملفًا
    /// مربوطًا بهارنس tools ذي ImplicitUsings=disable
    /// (Services/Plan4/Postgres وModels/Plan4 و
    /// Plan4OwnersModelConfiguration وRowVersionBump)
    /// لأنها تحتاج الصريح هناك. static بقي 504/500
    /// مخترقًا بنمو Plan4 لا بهذا الحذف.
    /// </summary>
    public class Plan4Tasks78To81RatchetTests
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
                .Where(p => !p.StartsWith("Migrations/")
                    && !p.StartsWith("SimpleAccountingAppNew.Tests/")
                    && !p.StartsWith("Tests/")
                    && !p.StartsWith("Installer/")
                    && !p.StartsWith("tools/")
                    && !p.StartsWith("PortalHost/")
                    && !p.StartsWith("PortalHost.Tests/")
                    && !p.StartsWith("obj/") && !p.StartsWith("bin/")
                    && !p.Contains("/obj/") && !p.Contains("/bin/"))
                .ToList();

        /// <summary>صافي تقريبي: بلا فارغ وبلا تعليق فقط.</summary>
        private static int NetLines(string text)
        {
            int n = 0;
            bool inBlock = false;
            foreach (string line in text.Split('\n'))
            {
                string s = line.Trim();
                if (inBlock)
                {
                    int end = s.IndexOf("*/", StringComparison.Ordinal);
                    if (end < 0) continue;
                    inBlock = false;
                    s = s.Substring(end + 2).Trim();
                }
                if (s.StartsWith("/*", StringComparison.Ordinal))
                {
                    int end = s.IndexOf("*/", 2,
                        StringComparison.Ordinal);
                    if (end < 0) { inBlock = true; continue; }
                    s = s.Substring(end + 2).Trim();
                }
                if (s.Length == 0
                    || s.StartsWith("//", StringComparison.Ordinal))
                    continue;
                n++;
            }
            return n;
        }

        [Fact]
        public void TotalNetProductionLines_DoesNotGrowSilently()
        {
            string root = FindRepoRoot();
            int total = ProdCs(root).Sum(p => NetLines(
                File.ReadAllText(Path.Combine(root, p))));
            // كان 232,000؛ DEDUP-03 هبط بالمقاس إلى
            // 231,729 فخُفض السقف إلى 231,800 لقفل المكسب.
            // موجة 2026-12-29 (مهام 67/78-80): حُذف
            // PgRecoveryMeasurement الميت المثبت صفر مراجع
            // (−10 صافية) فخُفض السقف بمقداره إلى 231,285؛
            // المقاس الفعلي فوقه بنمو موجات متوازية لا بهذه
            // الموجة، ويُحسم بمعايرة الدمج لا برفع صامت.
            // موجة خامسة 2026-12-28: حُذفت 505 أسطر using
            // ميتة مثبتة في الإنتاج القائم فخُفض السقف
            // بمقدار الحذف نفسه إلى 231,295 حتى لا يُعاد
            // إنفاق المكسب؛ المقاس الفعلي لحظتها ~233,854
            // فوق السقف بنمو موجات Plan4 المتوازية لا بهذه
            // الموجة، ويُحسم بمعايرة الدمج لا برفع صامت.
            Assert.True(total <= 231_285,
                $"صافي الإنتاج {total} تجاوز سقف الراتشت 231285");
        }

        [Fact]
        public void LargestProductionFile_DoesNotGrowSilently()
        {
            string root = FindRepoRoot();
            int largest = ProdCs(root).Max(p => NetLines(
                File.ReadAllText(Path.Combine(root, p))));
            // كان 4,832 (OwnersUnionSectionContent) فقُسمت
            // الملفات العملاقة 2026-12-28 وصار أكبر ملف
            // ~1,869 صافيًا؛ وDEDUP-03 هبط به إلى 1,867
            // فخُفض السقف 2,100 ← 1,900 لقفل المكسب، ثم
            // 1,900 ← 1,870 في 2026-12-29 (المقاس 1,867).
            Assert.True(largest <= 1_870,
                $"أكبر ملف إنتاج {largest} تجاوز سقف الراتشت 1870");
        }

        [Fact]
        public void StaticClasses_DoNotMultiplySilently()
        {
            string root = FindRepoRoot();
            int count = ProdCs(root).Sum(p => Regex.Matches(
                File.ReadAllText(Path.Combine(root, p)),
                @"\bstatic\s+(?:partial\s+)?class\b").Count);
            // مقاس 487 + هامش دمج.
            Assert.True(count <= 500,
                $"كلاسات static {count} تجاوزت سقف الراتشت 500");
        }

        [Fact]
        public void NoWpftmpOrRootChangelogsInProductionTree()
        {
            string root = FindRepoRoot();
            Assert.Empty(Directory.EnumerateFiles(
                root, "*_wpftmp.csproj", SearchOption.TopDirectoryOnly));
            Assert.Empty(Directory.EnumerateFiles(
                root, "CHANGELOG*.md", SearchOption.TopDirectoryOnly));
            // CHANGES-fix5/6 نُقلا إلى docs/changelogs
            // 2026-12-29؛ الجذر بلا سجلات تغيير.
            Assert.Empty(Directory.EnumerateFiles(
                root, "CHANGES*.md", SearchOption.TopDirectoryOnly));
            // التاريخ محفوظ لا محذوف: changelogs في docs/changelogs.
            Assert.True(Directory.Exists(
                Path.Combine(root, "docs", "changelogs")));
            Assert.NotEmpty(Directory.EnumerateFiles(
                Path.Combine(root, "docs", "changelogs"), "CHANGELOG*.md"));
        }
    }
}
