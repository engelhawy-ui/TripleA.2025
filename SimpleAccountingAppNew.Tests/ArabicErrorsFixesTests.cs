using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// رسائل عربية: ملفات الكثافة الثلاثة وأخطر 20 موضع حفظ/حذف
    /// مالي لا تعرض ex.Message خامًا بل ArabicError بفعل عربي
    /// والاستثناء الداخلي أولًا، ومعالجات async void الثمانية
    /// المذكورة في التدقيق مغلفة بـtry/catch عربي وfinally
    /// للأعلام. فحص مصدري لما لا يُشغَّل دون واجهة؛ الاستثناءات
    /// العربية المقصودة وInstaller خارج النطاق عمدًا.
    /// </summary>
    public class ArabicErrorsFixesTests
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

        private static string MethodSegment(string code, string method)
        {
            // التعريف نفسه لا أول ذكر (اشتراك Loaded/استدعاء سابق)
            int start = code.IndexOf("void " + method,
                StringComparison.Ordinal);
            Assert.True(start >= 0, $"لم تُوجد الدالة {method}");
            int end = code.Length;
            foreach (string marker in new[]
                     {
                         "\n        private ", "\n        public ",
                         "\n        protected "
                     })
            {
                int next = code.IndexOf(marker, start + method.Length,
                    StringComparison.Ordinal);
                if (next >= 0 && next < end) end = next;
            }
            return code.Substring(start, end - start);
        }

        // ---------- ملفات الكثافة: صفر .Message خام ----------

        [Theory]
        [InlineData("Views/SiteManagement/SiteProjectDetailsContent.xaml.cs", 23)]
        [InlineData("Views/Workflow/WorkflowDetailsContent.xaml.cs", 20)]
        [InlineData("Views/BackupRestoreWindow.xaml.cs", 24)]
        [InlineData("Views/Workflow/CreateWorkflowWindow.xaml.cs", 3)]
        [InlineData("Views/ExportAuditWindow.xaml.cs", 2)]
        public void DenseFiles_NoRawExceptionMessage(
            string relativePath, int expectedArabicErrors)
        {
            string code = Source(relativePath.Split('/'));
            // المحظور رسالة الاستثناء الخام، لا خاصية Message
            // في كائنات نتيجة عربية مقصودة (CloudSyncResult.
            // Message رسالة مستخدم عربية بالتصميم وتظهر كما هي).
            Assert.DoesNotContain("ex.Message", code);
            Assert.DoesNotContain("exception.Message", code);
            Assert.DoesNotContain("InnerException.Message", code);
            Assert.Equal(expectedArabicErrors,
                Regex.Matches(code, @"ex\.InnerException \?\? ex").Count);
            Assert.True(
                Regex.Matches(code, @"ArabicError\.(Show|Format)").Count
                    >= expectedArabicErrors);
        }

        // ---------- أخطر 20 موضعًا: فعل عربي + داخلي أولًا ----------

        [Theory]
        [InlineData("AccountsContent.xaml.cs", "حفظ الحركة")]
        [InlineData("AccountsContent.xaml.cs", "حفظ تعديل الحركة")]
        [InlineData("AccountsContent.xaml.cs", "حذف الحركة")]
        [InlineData("ClientsPageContent.xaml.cs", "حذف العميل")]
        [InlineData("ClientsPageContent.xaml.cs", "حفظ العميل")]
        [InlineData("DirectDepositWindow.xaml.cs", "حفظ الإيداع")]
        [InlineData("DirectTransferWindow.xaml.cs", "حفظ التحويل")]
        [InlineData("DirectWithdrawalWindow.xaml.cs", "حفظ السحب")]
        [InlineData("EmployeesPage.xaml.cs", "حفظ بيانات الموظف")]
        [InlineData("EmployeesPage.xaml.cs", "حذف الموظف")]
        [InlineData("LicenseContractForm.xaml.cs", "حفظ عقد التراخيص")]
        [InlineData("LicenseContractForm.xaml.cs",
            "تسجيل الدفعة الأولى لعقد التراخيص")]
        [InlineData("OfficeAccountsContent.xaml.cs", "حفظ مصروف المكتب")]
        [InlineData("OfficeAccountsContent.xaml.cs", "حذف مصروف المكتب")]
        [InlineData("ProfessionalContractsPage.xaml.cs", "حذف العقد")]
        [InlineData("PurchaseInvoicesContent.xaml.cs", "حذف فاتورة المشتريات")]
        [InlineData("PurchaseInvoicesContent.xaml.cs", "حفظ فاتورة المشتريات")]
        [InlineData("SupplierPaymentsContent.xaml.cs", "حفظ دفعة المورد")]
        [InlineData("SupplierPaymentsContent.xaml.cs", "حذف دفعة المورد")]
        [InlineData("SupervisionContractForm.xaml.cs", "حفظ عقد الإشراف")]
        public void DangerousPaths_ShowArabicErrorWithInnerFirst(
            string relativePath, string action)
        {
            string code = Source(relativePath.Split('/'));
            Assert.Contains(
                $"ArabicError.Show(", code);
            Assert.Contains(
                $"\"{action}\", ex.InnerException ?? ex", code);
        }

        // ---------- async void الثمانية: try/catch عربي + finally ----------

        [Theory]
        // 1) مدفوعات موردين: اختيار فاتورة
        [InlineData("SupplierPaymentsContent.xaml.cs",
            "PurchaseInvoiceComboBox_SelectionChanged",
            "اختيار فاتورة المشتريات لدفعة المورد",
            "_appliedInvoiceSelection.Sync(null);")]
        // 2) DirectTransfer: LoadEmployees
        [InlineData("DirectTransferWindow.xaml.cs", "LoadEmployees",
            "تحميل الموظفين لتحويل العهدة", "SelectedEmployee = null;")]
        // 3) نوافذ مواقع Loaded
        [InlineData("Views/SiteManagement/AddAttachmentWindow.xaml.cs",
            "AddAttachmentWindow_Loaded", "تحميل مراحل المرفق", "")]
        [InlineData("Views/SiteManagement/AddDailyLogWindow.xaml.cs",
            "AddDailyLogWindow_Loaded", "تحميل مراحل اليومية", "")]
        [InlineData("Views/SiteManagement/AddNoteWindow.xaml.cs",
            "AddNoteWindow_Loaded", "تحميل بيانات الملاحظة", "")]
        [InlineData("Views/SiteManagement/AddStageWindow.xaml.cs",
            "AddStageWindow_Loaded", "تحميل المهندسين للمرحلة", "")]
        [InlineData("Views/SiteManagement/CreateSiteProjectWindow.xaml.cs",
            "CreateSiteProjectWindow_Loaded", "تحميل بيانات مشروع الموقع",
            "_isLoading = false;")]
        [InlineData("Views/SiteManagement/SiteExpenseWindow.xaml.cs",
            "SiteExpenseWindow_Loaded", "تحميل نافذة مصروف الموقع", "")]
        // 4) CreateWorkflow: اختيار النوع
        [InlineData("Views/Workflow/CreateWorkflowWindow.xaml.cs",
            "WorkflowTypeComboBox_SelectionChanged",
            "تحميل قوالب نوع المعاملة", "TemplateComboBox.SelectedIndex = -1;")]
        // 5) ExportAudit
        [InlineData("Views/ExportAuditWindow.xaml.cs", "ExportButton_Click",
            "تصدير سجل التدقيق", "_exporting = false;")]
        // 6) PrintPreview: مقدمة الطباعة/الحفظ قبل try الداخلي
        [InlineData("Views/PrintPreviewWindow.xaml.cs", "PrintButton_Click",
            "تجهيز الطباعة", "if (_busy) SetBusy(false);")]
        [InlineData("Views/PrintPreviewWindow.xaml.cs", "SavePdfButton_Click",
            "تجهيز حفظ نسخة PDF", "if (_busy) SetBusy(false);")]
        [InlineData("Views/PrintPreviewWindow.xaml.cs",
            "SaveOtherFormat_Click", "تجهيز حفظ المستند",
            "if (_busy) SetBusy(false);")]
        // 7) عقود: إضافة/تعديل
        [InlineData("ProfessionalContractsPage.xaml.cs",
            "SupervisionContract_Click", "فتح عقد إشراف جديد", "")]
        [InlineData("ProfessionalContractsPage.xaml.cs",
            "LicenseContract_Click", "فتح عقد تراخيص جديد", "")]
        [InlineData("ProfessionalContractsPage.xaml.cs", "EditButton_Click",
            "فتح العقد للتعديل", "")]
        // 8) تكرار حركة
        [InlineData("AccountsContent.xaml.cs", "DuplicateTransaction_Click",
            "تكرار الحركة", "AddTransactionButton.IsEnabled = true;")]
        public void AsyncVoidHandlers_WrappedWithArabicCatch(
            string relativePath, string method, string action,
            string flagReset)
        {
            string segment = MethodSegment(
                Source(relativePath.Split('/')), method);
            Assert.Contains("try", segment);
            Assert.Contains("catch (Exception ex)", segment);
            Assert.Contains(
                $"\"{action}\", ex.InnerException ?? ex", segment);
            if (!string.IsNullOrEmpty(flagReset))
            {
                Assert.Contains(flagReset, segment);
                // تصفير العلم في finally حيث يوجد علم انشغال/تحميل
                if (flagReset.Contains("_isLoading")
                    || flagReset.Contains("_exporting")
                    || flagReset.Contains("_busy")
                    || flagReset.Contains("IsEnabled = true"))
                    Assert.Contains("finally", segment);
            }
        }
    }
}
