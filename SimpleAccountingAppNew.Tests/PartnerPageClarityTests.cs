using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// وضوح صفحة الشركاء والتوزيع: كل تبويب يجيب «النسبة من
    /// إيه؟» قبل الإدخال بمثال عددي، ونطاقا التوزيع مميزان
    /// (مشروع بنسب العضوية / فترة مكتب بالأسهم)، والمعاينة
    /// تعرض المعادلة خطوة خطوة بالأرقام الفعلية. فحص مصدري
    /// بلا ويندوز، ويربط نصوص الواجهة بمنطق الخدمة الفعلي
    /// حتى لا يشرح النص تعريفًا غير المطبق.
    /// </summary>
    public class PartnerPageClarityTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string Xaml() => File.ReadAllText(
            Path.Combine(RepoRoot(), "PartnersContent.xaml"));

        private static string Code() => ReadPartialAware(
            RepoRoot(), "PartnersContent.xaml.cs");

        private static string Service() => File.ReadAllText(Path.Combine(
            RepoRoot(), "Services", "PartnerProfitService.cs"));

        [Fact]
        public void PartnersTab_ExplainsSharesAreOfPeriodNetNotRevenue()
        {
            string xaml = Xaml();
            Assert.Contains("الأسهم دي نسبتها من إيه؟", xaml);
            Assert.Contains("أسهمه ÷ مجموع أسهم كل الشركاء", xaml);
            Assert.Contains("مش على الإيراد قبل المصروفات", xaml);
            // مثال عددي متسق: 60/40 على صافي 50,000
            Assert.Contains("أسهم 60 و40 يعني 60٪ و40٪", xaml);
            Assert.Contains("النصيب 30,000 و20,000", xaml);
            Assert.Contains("عدد الأسهم (لتوزيع الفترة)", xaml);
            Assert.Contains("نسبته من صافي الفترة ٪", xaml);
        }

        [Fact]
        public void MembershipTab_ExplainsPercentIsOfProjectNetWithExample()
        {
            string xaml = Xaml();
            Assert.Contains("نسبة العضوية دي من إيه؟", xaml);
            // 100,000 − 30,000 − 10٪ من المحصّل = 60,000؛ 25٪ = 15,000
            Assert.Contains(
                "محصّل 100,000 − تكاليف 30,000 − تحميل 10٪ من المحصّل " +
                "(10,000) = صافي 60,000؛ عضو نسبته 25٪ ياخد 15,000", xaml);
            Assert.Contains("المستحق اللي لسه ما اتحصّلش برّه التوزيع", xaml);
            Assert.Contains("الجزء الباقي بيبقى غير موزّع", xaml);
            Assert.Contains("نسبته من صافي ربح المشروع ٪", xaml);
            Assert.Contains("النسبة من صافي المشروع ٪", xaml);
        }

        [Fact]
        public void DistributionTab_DistinguishesProjectScopeFromPeriodScope()
        {
            string xaml = Xaml();
            string code = Code();
            Assert.Contains("مشروع بعينه — بنسب عضوية المشروع", xaml);
            Assert.Contains("فترة مكتب كاملة — بأسهم الشركاء", xaml);
            Assert.Contains("x:Name=\"ScopeExplainText\"", xaml);
            Assert.Contains("UpdateScopeExplanation();", code);
            // شرح كل نطاق بمثاله قبل الإدخال
            Assert.Contains("توزيع مشروع بعينه: الصافي = إيراد المشروع المحصّل فعلًا", code);
            Assert.Contains("توزيع فترة مكتب كاملة: الصافي = كل إيراد المكتب المحصّل فعلًا", code);
            Assert.Contains("عضو 25٪ ياخد 15,000", code);
            Assert.Contains("أسهم 60/40 يعني نصيب 30,000/20,000", code);
            // التحميل نسبة من الإيراد المحصّل لا من التكاليف
            Assert.Contains("تحميل مصروفات عامة ٪ من الإيراد المحصّل", xaml);
            Assert.Contains("خلّي التحميل صفرًا حتى ما تتحسبش مرتين", xaml);
        }

        [Fact]
        public void Preview_ShowsStepByStepEquationWithActualNumbers()
        {
            string xaml = Xaml();
            string code = Code();
            Assert.Contains("x:Name=\"PreviewDetailsBorder\"", xaml);
            Assert.Contains("x:Name=\"PreviewEquationText\"", xaml);
            Assert.Contains("المعادلة خطوة خطوة — النسبة من الرقم الأخير ده", xaml);
            Assert.Contains("BuildPreviewEquationText(preview)", code);
            Assert.Contains("إيراد محصّل فعلًا = {preview.CollectedRevenue:N2}", code);
            Assert.Contains("ناقص التكاليف المباشرة = {preview.DirectCosts:N2}", code);
            Assert.Contains(
                "ناقص تحميل المصروفات العامة {preview.OverheadPercent:0.##}٪", code);
            Assert.Contains("من الإيراد المحصّل = {preview.OverheadAmount:N2}", code);
            Assert.Contains("الصافي القابل للتوزيع = {preview.NetProfit:N2}", code);
            // مقابل العمل مفصَّل من داخل التكاليف (فترة فقط) لا مخصوم مرتين
            Assert.Contains("var otherCosts = preview.DirectCosts - workCompTotal;", code);
            Assert.Contains("منها مقابل عمل الشركاء العاملين", code);
            // الجزء غير الموزّع ظاهر لا مخفي
            Assert.Contains("var undistributed = preview.NetProfit - sharesTotal;", code);
            Assert.Contains("الجزء غير الموزّع", code);
            // المستحق خارج المعادلة صراحة
            Assert.Contains("مستحق غير محصّل برّه المعادلة خالص", code);
            // عناوين جدول المعاينة تقول النسبة من إيه
            Assert.Contains("نسبته الفعلية من الصافي ٪", xaml);
            Assert.Contains("نصيبه من الصافي", xaml);
            Assert.Contains("الإجمالي اللي هيروح لجاريه", xaml);
        }

        [Fact]
        public void Preview_DefinitionAndWarningsSeparateAndScrollable()
        {
            string xaml = Xaml();
            string code = Code();
            Assert.Contains("x:Name=\"PreviewNotesText\"", xaml);
            Assert.Contains("MaxHeight=\"120\"", xaml);
            Assert.Contains("تعريف الربح المطبق فعليًا: ", code);
            // التفاصيل تختفي عند إلغاء المعاينة/بعد التثبيت
            Assert.True(code.Split(
                "PreviewDetailsBorder.Visibility = Visibility.Collapsed;")
                .Length - 1 >= 2);
        }

        [Fact]
        public void UiTexts_MatchActualServiceDefinition()
        {
            // إن تغيّر منطق الخدمة عن شرح الواجهة يفشل هذا الفحص
            // بدل أن تشرح الصفحة تعريفًا غير مطبق.
            string service = Service();
            // التحميل نسبة من الإيراد المحصّل، ولا يكون سالبًا
            Assert.Contains(
                "decimal overheadExact = Math.Max(0m, collected)",
                service);
            Assert.Contains(
                "decimal overhead = Round2(overheadExact);",
                service);
            Assert.Contains(
                "decimal netProfit = Round2(collected - directCosts - overhead);",
                service);
            // مقابل العمل داخل تكاليف الفترة فقط
            Assert.Contains("decimal directCosts = movementCosts + workCompTotal;", service);
            Assert.Contains("workCompTotal: workCompLines.Sum(l => l.Amount)", service);
            // نسبة سطر المعاينة فعلية من الصافي
            Assert.Contains("rounded[p.Id] / netProfit * 100m", service);
        }

        [Fact]
        public void PartnersPageXaml_IsWellFormedWithUniqueNames()
        {
            var doc = XDocument.Parse(Xaml());
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var names = doc.Descendants()
                .Select(e => (string?)e.Attribute(x + "Name"))
                .Where(n => !string.IsNullOrEmpty(n))
                .ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.Contains("ScopeExplainText", names);
            Assert.Contains("PreviewEquationText", names);
            Assert.Contains("PreviewNotesText", names);
        }
    }
}
