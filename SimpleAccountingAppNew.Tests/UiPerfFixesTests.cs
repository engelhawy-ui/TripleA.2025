using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات واجهة/طباعة: طباعة قوالب Word/Excel لا تجمّد الواجهة
    /// (async + Task.Run + حارس انشغال)، رسائل خطأ التصدير/الطباعة/
    /// الكشوف عربية عبر ArabicError لا ex.Message خام، وافتراضية
    /// قائمة العملاء وجدول مصروفات المكتب. فحص مصدري لما لا يُشغَّل
    /// دون واجهة، وسلوكي لسبب فشل التصدير.
    /// </summary>
    public class UiPerfFixesTests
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
        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return ReadPartialAware(dir.FullName, parts);
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        // ---------- 2) الطباعة لا تجمّد الواجهة ----------

        [Fact]
        public void PreviewPrint_IsAsyncOnBackgroundWithBusyGuard()
        {
            string code = Source("PreviewWindow.xaml.cs");
            Assert.Contains("private async void PrintButton_Click", code);
            Assert.Contains("await Task.Run(() => ShellPrintService.PrintFile(",
                code);
            Assert.Contains("if (_printing) return;", code);
            Assert.Contains("PrintButton.IsEnabled = false;", code);
            Assert.Contains("PrintButton.IsEnabled = true;", code);
            // الطابعة المختارة وعدد النسخ يصلان كما هما
            Assert.Contains("filePath, copies, auditContext, printerName",
                code);
        }

        [Fact]
        public void DirectTemplatePrint_IsAsyncOnBackgroundWithBusyGuard()
        {
            string code = Source("ExcelFilesPage.xaml.cs");
            Assert.Contains("private async void PrintTemplateDirect", code);
            Assert.Contains("await Task.Run(() => ShellPrintService.PrintFile(",
                code);
            Assert.Contains("if (_printingTemplate) return;", code);
            Assert.Contains("clicked.IsEnabled = false;", code);
            Assert.Contains("clicked.IsEnabled = true;", code);
            Assert.Contains(
                "tempFilePath, copies, printerName: printerName", code);
        }

        // ---------- 3) لا ex.Message خام في MessageBox بالمسارات المسماة ----------

        [Theory]
        [InlineData("Views/SiteManagement/SiteReportsContent.xaml.cs")]
        [InlineData("Views/AdvancedReportsWindow.xaml.cs")]
        [InlineData("Views/CustomReportWindow.xaml.cs")]
        [InlineData("Views/TreasuryReportsPage.xaml.cs")]
        [InlineData("SupplierAccountStatementContent.xaml.cs")]
        [InlineData("PreviewWindow.xaml.cs")]
        [InlineData("Services/Export/ReceiptDocumentBuilder.cs")]
        public void NamedPaths_ShowArabicErrorNotRawExceptionMessage(
            string relativePath)
        {
            string code = Source(relativePath.Split('/'));
            // أي MessageBox يحمل ex.Message في نفس الاستدعاء ممنوع؛
            // بقاء ex.Message لفلتر catch أو سجل تدقيق ليس عرضًا
            Assert.DoesNotMatch(
                new Regex(@"MessageBox\.Show\([^;]*ex\.Message",
                    RegexOptions.Singleline),
                code);
            Assert.Contains("ArabicError.", code);
        }

        private sealed class ThrowingWriter : IReportWriter
        {
            private readonly Exception _exception;
            public ThrowingWriter(Exception exception)
                => _exception = exception;
            public ExportFormat Format => ExportFormat.Csv;
            public string Extension => "csv";
            public string DialogFilter => "CSV (*.csv)|*.csv";
            public string DisplayName => "CSV";
            public void Write(ReportDocument document, Stream stream)
                => throw _exception;
        }

        private static async Task<ExportResult> GenerateWithThrowingWriter(
            Exception exception)
        {
            var service = new ExportService(
                logger: (_, _) => { },
                auditSink: NullExportAuditSink.Instance,
                officeContactProvider: () => (null, null));
            service.RegisterWriter(new ThrowingWriter(exception));
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    ReportType = "تقرير_اصطناعي",
                    Title = "تقرير اصطناعي",
                    IssuedAt = new DateTime(2026, 1, 31)
                }
            };
            string target = Path.Combine(Path.GetTempPath(),
                "triplea-uiperf-" + Guid.NewGuid().ToString("N") + ".csv");
            return await service.GenerateAsync(
                document, ExportFormat.Csv, target);
        }

        [Fact]
        public async Task ExportFailure_InvalidOperation_ShowsArabicGeneric()
        {
            var result = await GenerateWithThrowingWriter(
                new InvalidOperationException(
                    "Sequence contains no matching element"));
            Assert.False(result.Success);
            Assert.Contains("حدث خطأ غير متوقع", result.ErrorMessage);
            Assert.DoesNotContain("Sequence contains", result.ErrorMessage);
        }

        [Fact]
        public async Task ExportFailure_Io_KeepsSpecificArabicAdvice()
        {
            var result = await GenerateWithThrowingWriter(
                new IOException("The process cannot access the file"));
            Assert.False(result.Success);
            Assert.Contains("قد يكون الملف مفتوحًا", result.ErrorMessage);
            Assert.DoesNotContain("cannot access", result.ErrorMessage);
        }

        // ---------- 4) الافتراضية ----------

        [Fact]
        public void ClientsListBoxStyle_EnablesContentScrollInTemplate()
        {
            string xaml = Source("App.xaml");
            int styleStart = xaml.IndexOf(
                "x:Key=\"ListBoxStyle\"", StringComparison.Ordinal);
            Assert.True(styleStart >= 0);
            string style = xaml.Substring(styleStart);
            Assert.Contains(
                "<Setter Property=\"ScrollViewer.CanContentScroll\" " +
                "Value=\"True\"/>", style);
            // القالب مخصص: بلا ربط القالب لا يصل الإعداد للـScrollViewer
            Assert.Contains(
                "CanContentScroll=\"{TemplateBinding " +
                "ScrollViewer.CanContentScroll}\"", style);
        }

        [Fact]
        public void OfficeExpensesGrid_HasBoundedHeightForVirtualization()
        {
            string xaml = Source("OfficeAccountsContent.xaml");
            int gridStart = xaml.IndexOf(
                "x:Name=\"OfficeExpensesDataGrid\"",
                StringComparison.Ordinal);
            Assert.True(gridStart >= 0);
            // الجدول داخل ScrollViewer خارجي: بلا سقف ارتفاع يُقاس
            // بارتفاع لا نهائي فتُلغى الافتراضية ويُبنى كل صف
            string gridTag = xaml.Substring(gridStart,
                xaml.IndexOf('>', gridStart) - gridStart);
            Assert.Contains("MaxHeight=\"520\"", gridTag);
            Assert.Contains("EnableRowVirtualization=\"True\"", gridTag);
        }
    }
}
