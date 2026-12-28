using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// عطلان في فواتير المشتريات (2026-12-27):
    /// أ) جدول البنود أثناء الكتابة/التحديد خلفية زرقاء وكلام
    ///    داكن غير مقروء: خانات القوالب تأخذ لون النص الداكن
    ///    من النمط الضمني لـTextBox بدل لون الخلية المحددة
    ///    الأبيض. الإصلاح المحلي يربط لون النص والمؤشر بلون
    ///    الخلية الحاضنة في خانات القوالب وأعمدة النص تحريرًا
    ///    وعرضًا، بلا مساس بأنماط الجداول العامة.
    /// ب) حفظ فاتورة يرمي «SqliteTransaction has completed»
    ///    رغم تسجيلها: خطوات ما بعد Commit (تحديث الشاشة
    ///    واقتراح دفتر الأسعار) كانت داخل try المعاملة، فأي
    ///    فشل فيها ذهب إلى Rollback على معاملة منتهية فحجب
    ///    السبب وبدا الحفظ فاشلًا وهو مسجل. الآن الالتزام
    ///    وحده داخل المعاملة، والتراجع مشروط بمعاملة مفتوحة
    ///    فعلًا، وما بعد الالتزام معالجته مستقلة ونجاحه نجاح.
    ///    نفس الفصل في حذف الفاتورة لذات النمط.
    /// اختبارات بنية مصدر + حساب تباين؛ لا بيانات حية.
    /// </summary>
    public class PurchaseInvoiceSaveTransactionAndContrastTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Source(string file) =>
            File.ReadAllText(Path.Combine(RepoRoot(), file))
                .Replace("\r\n", "\n");

        // ── أ) تباين جدول البنود ──────────────────────────

        [Fact]
        public void ItemCellTextBoxStyle_ForegroundAndCaretFollowCell()
        {
            var doc = XDocument.Parse(Source("PurchaseInvoicesContent.xaml"));
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            XNamespace p =
                "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

            var style = doc.Descendants(p + "Style").Single(s =>
                (string?)s.Attribute(x + "Key")
                    == "PurchaseItemCellTextBoxStyle");
            Assert.Equal("TextBox", (string?)style.Attribute("TargetType"));

            string Setter(string property) => style.Elements(p + "Setter")
                .Single(s => (string?)s.Attribute("Property") == property)
                .Attribute("Value")!.Value;

            // لون النص والمؤشر من الخلية نفسها، وبلا تظليل
            // تحديد يلخبط أثناء الكتابة (قرار الباشمهندس).
            Assert.Contains("AncestorType=DataGridCell", Setter("Foreground"));
            Assert.Contains("AncestorType=DataGridCell", Setter("CaretBrush"));
            Assert.Equal("Transparent", Setter("Background"));
            Assert.Contains("UiTextBrush", Setter("SelectionTextBrush"));
            Assert.Contains("UiInputBackgroundBrush", Setter("SelectionBrush"));
        }

        [Fact]
        public void ItemGrid_AllEditableColumnsUseContrastStyles()
        {
            string xaml = Source("PurchaseInvoicesContent.xaml");

            // خانات القوالب الثلاث: البند العام والكمية والسعر
            Assert.Equal(3, Count(xaml,
                " Style=\"{StaticResource PurchaseItemCellTextBoxStyle}\""));
            // أعمدة النص القابلة للتحرير: الوصف والوحدة
            Assert.Equal(2, Count(xaml,
                "EditingElementStyle=\"{StaticResource PurchaseItemCellTextBoxStyle}\""));
            // عرض أعمدة النص الثلاثة (الوصف والوحدة والإجمالي)
            Assert.Equal(3, Count(xaml,
                "ElementStyle=\"{StaticResource PurchaseItemCellTextStyle}\""));
            // لا خانة قالب بلا نمط تعود للون الضمني الداكن
            Assert.DoesNotContain("Background=\"Transparent\"", xaml);
        }

        [Fact]
        public void SelectedCellContrast_WhitePassesDarkFails()
        {
            // UiPrimaryBrush خلفية الخلية المحددة، وUiOnColorBrush
            // نصها، وUiTextBrush اللون الضمني الذي كان يظهر
            Assert.True(ContrastRatio("#FFFFFF", "#0B5ED7") >= 4.5);
            Assert.True(ContrastRatio("#2C3E50", "#0B5ED7") < 3.0);
        }

        // ── ب) معاملة الحفظ ───────────────────────────────

        [Fact]
        public void Save_PostCommitStepsOutsideTransactionTry()
        {
            string save = Source("PurchaseInvoicesContent.04SaveInvoice.cs");

            int commit = save.IndexOf("transaction.Commit();",
                StringComparison.Ordinal);
            int committed = save.IndexOf("committed = true;",
                StringComparison.Ordinal);
            int prepare = save.IndexOf("PreparePriceBookUpdateSuggestions(",
                StringComparison.Ordinal);
            int load = save.IndexOf("LoadPurchaseInvoices();", prepare,
                StringComparison.Ordinal);
            int postCommitCatch = save.IndexOf(
                "PurchaseInvoiceSavePostCommit", StringComparison.Ordinal);

            Assert.True(commit >= 0 && committed > commit);
            // تحديث الشاشة واقتراح الدفتر بعد الالتزام وبمعالجة
            // مستقلة لا تعيد النجاح فشلًا
            Assert.True(prepare > committed && load > prepare);
            Assert.True(postCommitCatch > load);
            Assert.Contains(
                "تم حفظ الفاتورة بنجاح، لكن تعذّر تحديث الشاشة", save);
        }

        [Fact]
        public void Save_RollbackOnlyWhenTransactionStillOpen()
        {
            string save = Source("PurchaseInvoicesContent.04SaveInvoice.cs");

            Assert.Contains("if (!committed)", save);
            Assert.Contains(
                "_context.Database.CurrentTransaction != null", save);
            // لا تراجع غير مشروط على معاملة قد تكون منتهية
            Assert.DoesNotContain("transaction?.Rollback();", save);
            // فشل التراجع نفسه مسجل ولا يحجب سبب الفشل الأصلي
            Assert.Contains("PurchaseInvoiceSaveRollback", save);
            // تنظيف المتعقّب بعد التراجع الفعلي فقط: فشل ما قبل
            // الالتزام لا يترك تسجيلًا جزئيًا لحفظ لاحق
            Assert.Contains(
                "if (transaction == null || transactionStillOpen)", save);
            Assert.Contains("_context.DiscardPendingChanges();", save);
        }

        [Fact]
        public void Save_FeeItemCapturedBeforeResetForm()
        {
            string save = Source("PurchaseInvoicesContent.04SaveInvoice.cs");

            // ResetForm يستبدل الفاتورة بفارغة؛ فحص بند الأتعاب
            // لرسالة النجاح يجب أن يقرأ الملتقط قبلها
            Assert.Contains(
                "savedHasFeeItem = SelectedPurchaseInvoice.FeeItemId.HasValue;",
                save);
            Assert.Contains("savedHasFeeItem && savedApproved", save);
            Assert.DoesNotContain(
                "SelectedPurchaseInvoice.FeeItemId.HasValue && savedApproved",
                save);
        }

        [Fact]
        public void Delete_SameCommitSeparationAsSave()
        {
            string delete =
                Source("PurchaseInvoicesContent.03LinkDialogAndEdit.cs");

            int commit = delete.IndexOf("transaction.Commit();",
                StringComparison.Ordinal);
            int load = delete.IndexOf("LoadPurchaseInvoices();", commit,
                StringComparison.Ordinal);
            Assert.True(commit >= 0 && load > commit);
            Assert.Contains("if (!committed)", delete);
            Assert.Contains(
                "_context.Database.CurrentTransaction != null", delete);
            Assert.Contains("PurchaseInvoiceDeletePostCommit", delete);
            Assert.Contains(
                "تم حذف الفاتورة بنجاح، لكن تعذّر تحديث الشاشة", delete);
        }

        private static int Count(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index,
                       StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        private static double ContrastRatio(string foreground, string background)
        {
            double l1 = RelativeLuminance(foreground);
            double l2 = RelativeLuminance(background);
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }

        private static double RelativeLuminance(string hex)
        {
            double Channel(int offset)
            {
                double c = Convert.ToInt32(
                    hex.Substring(offset, 2), 16) / 255.0;
                return c <= 0.03928
                    ? c / 12.92
                    : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(1)
                 + 0.7152 * Channel(3)
                 + 0.0722 * Channel(5);
        }
    }
}
