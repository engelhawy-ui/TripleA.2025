using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحا النماذج: (3) مبلغ مصروف المكتب يُقرأ في فلتر
    /// الإدخال والتحقق والحفظ/التعديل بـMoneyTextParser القائم
    /// بدل decimal.TryParse/Parse بلا ثقافة، فلا تتحول
    /// «100,50» إلى 10050 على جهاز en-US وتُقبل الأرقام
    /// العربية. (4) التاريخ المستقبلي عند إنشاء معاملة عميل/
    /// فاتورة مشتريات/دفعة مورد/مصروف مكتب تأكيد SafeConfirm
    /// بصياغة نوافذ الخزينة لا منع. تحقق موثق: لا استثناء
    /// قائمًا لتعديل سجل قديم بتاريخه الأصلي — نافذة تعديل
    /// المعاملة نفسها تؤكد أي تاريخ مستقبلي عند الحفظ ولو لم
    /// يتغير، فالمسارات المشتركة إنشاءً/تعديلًا تؤكد كذلك.
    /// </summary>
    public class OfficeExpenseMoneyAndFutureDateConfirmTests
    {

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
        private const string FutureConfirm =
            "SafeConfirm.Ask(\"التاريخ المختار في المستقبل. " +
            "هل تريد المتابعة؟\", \"تأكيد التاريخ\")";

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

        private static string Read(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        // ---------- (3) قراءة مبلغ مصروف المكتب ----------

        [Theory]
        [InlineData("100,50", 100.50)]   // لا 10050 كما على en-US
        [InlineData("100.50", 100.50)]
        [InlineData("١٠٠٫٥٠", 100.50)]   // أرقام وعلامة عربية
        [InlineData("١٠٠,٥٠", 100.50)]
        [InlineData("1,000.50", 1000.50)] // تعبئة تعديل N2
        [InlineData("١٬٠٠٠٫٥٠", 1000.50)]
        public void OfficeExpenseAmount_MoneyParserValues(
            string text, decimal expected) =>
            Assert.Equal(expected, MoneyTextParser.TryParse(text));

        [Theory]
        [InlineData("", "1", 0, 0, true)]
        [InlineData("100", ",", 3, 0, true)]
        [InlineData("100,", "5", 4, 0, true)]
        [InlineData("100,5", "0", 5, 0, true)]
        [InlineData("100", "٥", 3, 0, true)]      // رقم عربي
        [InlineData("١٠٠", "٫", 3, 0, true)]
        [InlineData("١٠٠٫٥", "٠", 5, 0, true)]
        // علامة ثانية تعيد تفسير الفاصلة العشرية آلافًا: ممنوعة
        [InlineData("100,50", ".", 6, 0, false)]
        [InlineData("100.50", ",", 6, 0, false)]
        [InlineData("100,5", ",", 5, 0, false)]
        // تجميع آلاف سليم يبقى قابلًا للإكمال والتحرير
        [InlineData("1,234", ",", 5, 0, true)]
        [InlineData("1,234,567", "8", 9, 0, true)]
        [InlineData("1,000.00", "5", 8, 0, true)]
        [InlineData("100", "a", 3, 0, false)]
        [InlineData("", "-", 0, 0, false)]
        // استبدال التحديد لا الإلحاق الأعمى
        [InlineData("100,50", ".", 3, 1, true)]
        [InlineData("100,50", "2", 0, 6, true)]
        public void OfficeExpenseAmountInputFilter(
            string current, string input,
            int selectionStart, int selectionLength, bool expected) =>
            Assert.Equal(expected,
                OfficeAccountsContent.IsAmountTextInputAllowed(
                    current, input, selectionStart, selectionLength));

        [Fact]
        public void OfficeExpenseForm_NoCulturelessDecimalParseLeft()
        {
            string form = Read("OfficeAccountsContent.xaml.cs");
            Assert.DoesNotContain("decimal.Parse(", form);
            Assert.DoesNotContain("decimal.TryParse(", form);
            // التحقق والحفظ/التعديل وفلتر الإدخال كلها بالقارئ نفسه
            Assert.Contains(
                "MoneyTextParser.TryParse(AmountTextBox.Text)", form);
            Assert.Contains(
                "MoneyTextParser.TryParse(proposed)", form);
        }

        // ---------- (4) تأكيد التاريخ المستقبلي ----------

        [Theory]
        [InlineData("AccountsContent.xaml.cs",
            "DatePicker.SelectedDate.Value.Date > DateTime.Today")]
        [InlineData("PurchaseInvoicesContent.xaml.cs",
            "SelectedPurchaseInvoice.InvoiceDate.Date > DateTime.Today")]
        [InlineData("SupplierPaymentsContent.xaml.cs",
            "SelectedSupplierPayment.PaymentDate.Date > DateTime.Today")]
        [InlineData("OfficeAccountsContent.xaml.cs",
            "date.Date > DateTime.Today")]
        public void FutureDate_SafeConfirmNotBlock(
            string file, string condition)
        {
            string source = Read(file);
            Assert.Contains(condition, source);
            Assert.Contains(FutureConfirm, source);
        }

        [Fact]
        public void FutureDateConfirm_BeforeSideEffects()
        {
            // معاملة العميل: قبل اقتراح ربط عقد الترخيص والحفظ
            string accounts = Read("AccountsContent.xaml.cs");
            Assert.True(
                accounts.IndexOf(FutureConfirm, StringComparison.Ordinal)
                < accounts.IndexOf(
                    "ProposeLicenseContractLink(selectedClient",
                    StringComparison.Ordinal));

            // فاتورة المشتريات: قبل تعديل الكائن وروابطه
            string invoices = Read("PurchaseInvoicesContent.xaml.cs");
            Assert.True(
                invoices.IndexOf(FutureConfirm, StringComparison.Ordinal)
                < invoices.IndexOf(
                    "SelectedPurchaseInvoice.InvoiceNumber = invoiceNumber",
                    StringComparison.Ordinal));

            // دفعة المورد: قبل تأكيد تجاوز متبقي الفاتورة
            string payments = Read("SupplierPaymentsContent.xaml.cs");
            Assert.True(
                payments.IndexOf(FutureConfirm, StringComparison.Ordinal)
                < payments.IndexOf(
                    "تجاوز متبقي الفاتورة", StringComparison.Ordinal));

            // مصروف المكتب: قبل فحص الرصيد ولمس المصروف المتتبَّع
            string office = Read("OfficeAccountsContent.xaml.cs");
            Assert.True(
                office.IndexOf(FutureConfirm, StringComparison.Ordinal)
                < office.IndexOf(
                    "if (balance < amount)", StringComparison.Ordinal));
        }

        [Fact]
        public void EditTransaction_ConfirmsFutureDate_NoOriginalExemption()
        {
            // السلوك القائم الموثق في نافذة التعديل: تأكيد عند
            // الحفظ لأي تاريخ مستقبلي، بلا مقارنة بالتاريخ
            // الأصلي — لذلك لا استثناء في المسارات المشتركة.
            string edit = Read("EditTransactionWindow.xaml.cs");
            Assert.Contains(
                "تاريخ المعاملة في المستقبل. هل تريد الحفظ بهذا التاريخ؟",
                edit);
            Assert.Contains(
                "DatePicker.SelectedDate.Value.Date > DateTime.Today",
                edit);
        }
    }
}
