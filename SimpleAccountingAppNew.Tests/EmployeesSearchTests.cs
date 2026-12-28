using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بحث قائمة الموظفين: خانة SearchEmployeesTextBox كانت بلا
    /// معالج (ميتة). الفلترة على موظفي فلتر الحالة المعروضين
    /// بالاسم/الوظيفة/الهاتف/البريد بتطبيع عربي موحد، بلا
    /// بطاقة/بنك/راتب/مرفقات وبلا أي تعديل بيانات.
    /// كل البيانات اصطناعية.
    /// </summary>
    public class EmployeesSearchTests
    {
        private static List<Employee> Sample() => new()
        {
            new Employee
            {
                Id = 1, Name = "أحمد إبراهيم", JobTitle = "مهندس موقع",
                PhoneNumber = "0100 084-3041", Email = "ahmed@example.com",
                IdCardNumber = "29901011234567",
                BankAccountNumber = "EG-SECRET-99",
                BaseSalary = 77777m, NetSalary = 66666m,
                Notes = "ملاحظة سرية خاصة"
            },
            new Employee
            {
                Id = 2, Name = "فاطمة الزهراء", JobTitle = "محاسبة",
                PhoneNumber = "01112223334", Email = "fatma@example.com"
            },
            new Employee
            {
                Id = 3, Name = "سارة خالد", JobTitle = null,
                PhoneNumber = null, Email = null
            },
        };

        [Theory]
        [InlineData(null, 3)]
        [InlineData("", 3)]
        [InlineData("  ", 3)]
        [InlineData("احمد", 1)]            // همزة مطبّعة
        [InlineData("فاطمه", 1)]           // تاء مربوطة مطبّعة
        [InlineData("محاسبه", 1)]          // وظيفة
        [InlineData("مهندس", 1)]           // وظيفة
        [InlineData("01000843041", 1)]     // هاتف بلا فواصل
        [InlineData("٠١٠٠٠٨٤٣٠٤١", 1)]    // أرقام عربية
        [InlineData("fatma@example", 1)]   // بريد
        [InlineData("احمد مهندس", 1)]      // AND عبر الحقول
        [InlineData("احمد محاسبة", 0)]     // كلمة لا تطابق = لا نتيجة
        [InlineData("غيرموجود", 0)]
        public void FilterEmployees_MatchesNameJobPhoneEmailOnly(
            string? query, int expected)
        {
            Assert.Equal(expected,
                EmployeesPageContent.FilterEmployees(Sample(), query).Count);
        }

        [Theory]
        [InlineData("29901011234567")]  // رقم البطاقة
        [InlineData("EG-SECRET-99")]    // الحساب البنكي
        [InlineData("77777")]           // الراتب الأساسي
        [InlineData("66666")]           // الراتب الصافي
        [InlineData("سرية")]            // الملاحظات
        public void FilterEmployees_NeverMatchesSensitiveFields(string query)
        {
            Assert.Empty(EmployeesPageContent.FilterEmployees(Sample(), query));
        }

        [Fact]
        public void FilterEmployees_DoesNotModifyEmployees()
        {
            var employees = Sample();
            var before = employees
                .Select(e => (e.Id, e.Name, e.JobTitle, e.PhoneNumber, e.Email))
                .ToList();

            var filtered = EmployeesPageContent.FilterEmployees(employees, "احمد");

            Assert.Single(filtered);
            Assert.Same(employees[0], filtered[0]);
            Assert.Equal(before, employees
                .Select(e => (e.Id, e.Name, e.JobTitle, e.PhoneNumber, e.Email))
                .ToList());
        }

        [Fact]
        public void SearchBox_IsWiredWithCounterAndEmptyState()
        {
            string root = FindRepoRoot();
            string xaml = File.ReadAllText(
                Path.Combine(root, "EmployeesPageContent.xaml"));
            string code = ReadPartialAware(
                root, "EmployeesPage.xaml.cs");

            Assert.Contains(
                "TextChanged=\"SearchEmployeesTextBox_TextChanged\"", xaml);
            Assert.Contains("EmployeeSearchCountText", xaml);
            Assert.Contains("NoEmployeesText", xaml);
            Assert.Contains("SearchEmployeesTextBox_TextChanged", code);
            Assert.Contains("GlobalSearchService.MatchesListQuery", code);
            Assert.Contains("GlobalSearchService.ResultCountText", code);
            // حقول البحث لا تشمل مرفقات ولا بيانات حساسة
            string fields = code.Substring(
                code.IndexOf("EmployeeSearchFields"),
                code.IndexOf("FilterEmployees") -
                    code.IndexOf("EmployeeSearchFields"));
            Assert.DoesNotContain("Files", fields);
            Assert.DoesNotContain("IdCardNumber", fields);
            Assert.DoesNotContain("BankAccountNumber", fields);
            Assert.DoesNotContain("Salary", fields);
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
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null &&
                   !File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
