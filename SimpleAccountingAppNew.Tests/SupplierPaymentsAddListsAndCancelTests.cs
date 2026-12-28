using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مدفوعات الموردين في قاعدة تجربة جديدة: (أ) خانات
    /// المقاولين/المورد والعميل فارغة عند إضافة دفعة رغم
    /// وجود مقاول وعميل — الربط كان يبحث عن القوائم في
    /// AncestorType=Window (بقايا ما قبل الاستضافة في
    /// Shell) والمضيف لا يحمل SuppliersList/CustomersList،
    /// ففشل الربط صامتًا؛ وبدء الإضافة لم يكن ينتظر تحميل
    /// الفتح ولا يحدّث القوائم. (ب) زر إلغاء يرمي
    /// ArgumentException في HelpText: مسح النموذج يفرّغ
    /// خانة المبلغ فتصير المعاينة null وتُمرَّر كما هي إلى
    /// AutomationProperties.SetHelpText ومدققه IsNotNull
    /// يرفض null.
    /// </summary>
    public class SupplierPaymentsAddListsAndCancelTests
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
                new[] { FindRepoRoot() }.Concat(parts).ToArray()))
                .Replace("\r\n", "\n");

        [Fact]
        public void FormLists_BindToContentNotHostWindow()
        {
            string xaml = Read("SupplierPaymentsContent.xaml");
            Assert.DoesNotContain("AncestorType=Window", xaml);
            const string ancestor =
                "RelativeSource={RelativeSource AncestorType="
                + "{x:Type local:SupplierPaymentsContent}}";
            foreach (string path in new[]
            {
                "SuppliersList", "CustomersList",
                "PurchaseInvoicesList", "PaymentMethods",
                "EmployeesList", "IsEditing"
            })
                Assert.Contains(
                    $"{{Binding {ancestor}, Path={path}}}", xaml);
        }

        [Fact]
        public void AddPayment_RefreshesAndAwaitsListsBeforeStarting()
        {
            string add = Read(
                "SupplierPaymentsContent.02EditDeleteSelectionFilters.cs");
            int refresh = add.IndexOf(
                "RefreshData();", StringComparison.Ordinal);
            int awaitLoad = add.IndexOf(
                "await _loadTask;", StringComparison.Ordinal);
            int start = add.IndexOf(
                "StartNewPayment();", refresh, StringComparison.Ordinal);
            Assert.True(refresh >= 0 && awaitLoad > refresh
                && start > awaitLoad,
                "الإضافة تحدّث القوائم وتنتظر اكتمالها قبل بدء النموذج");
            Assert.Contains(
                "TryStartNewPaymentAsync(refreshLists: true)", add);

            // مسار Shell انتظر تحميل التفعيل للتو فلا تحميل
            // مكرر، لكنه ينتظر بدء النموذج قبل تطبيق الفاتورة
            string shell = Read("SupplierPaymentsContent.Shell.cs");
            Assert.Equal(2, shell.Split(
                "await TryStartNewPaymentAsync(refreshLists: false)")
                .Length - 1);
            // التحديث أثناء تحميل جارٍ يُسلسَل بعده على نفس
            // السياق، لا يوازيه ولا يكتفي به
            Assert.Contains("_loadTask = LoadAfterCurrentAsync();", shell);
            Assert.Contains("await current;", shell);
            Assert.Contains("await LoadDataAsync();", shell);
        }

        [Fact]
        public void ClearingAmountBox_CancelPath_DoesNotThrowHelpText()
        {
            // معاينة الفراغ null أصلًا، فلا يجوز تمريرها كما
            // هي إلى SetHelpText
            Assert.Null(ArabicInputLogic.AmountPreviewText(""));
            string arabicInput = Read("Views", "Ui", "ArabicInput.cs");
            Assert.Contains("preview ?? string.Empty", arabicInput);
            Assert.DoesNotContain("box, preview)", arabicInput);

            Exception? failure = null;
            string? helpAfterClear = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var box = new TextBox
                    {
                        Name = "AmountTextBox",
                        Text = "100"
                    };
                    ArabicInput.Attach(box);
                    Assert.False(string.IsNullOrEmpty(
                        AutomationProperties.GetHelpText(box)));
                    // ما يفعله إلغاء النموذج: DataContext يصير
                    // null فتفرغ خانة المبلغ
                    box.Text = string.Empty;
                    helpAfterClear =
                        AutomationProperties.GetHelpText(box);
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
            Assert.Equal(string.Empty, helpAfterClear);
        }
    }
}
