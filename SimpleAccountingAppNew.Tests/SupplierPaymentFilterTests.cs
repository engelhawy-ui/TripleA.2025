using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// فلاتر صفحة مدفوعات الموردين (من تاريخ/إلى تاريخ/أقل مبلغ)
    /// كانت تُصفّي قائمة الفواتير المستحقة فقط (وطباعة/تصدير
    /// المدفوعات عند اختيار النطاق)، وجدول المدفوعات نفسه يعرض
    /// الكل دائمًا. الآن نفس قيم الفلاتر تُصفّي الجدول المعروض
    /// بتاريخ الدفع ومبلغها (SupplierPaymentFilter، اليوم كاملًا
    /// شاملًا الطرفين كما في نطاق الطباعة/التصدير القائم)،
    /// بمجموعة عرض منفصلة عن القائمة الكاملة حتى لا يضيّق
    /// الفلتر الطباعة/التصدير صامتًا، ودون مساس بفلترة الفواتير
    /// أو اختيار المورد/العميل المصلح في v02.18.14.
    /// بيانات اصطناعية فقط.
    /// </summary>
    public class SupplierPaymentFilterTests
    {
        private static SupplierPayment Payment(
            int id, decimal amount, DateTime paymentDate)
            => new()
            {
                ID = id,
                TransactionNumber = $"pay-{id}",
                SupplierOrContractorId = 3,
                Amount = amount,
                PaymentDate = paymentDate,
                PaymentMethod = "كاش"
            };

        private static List<SupplierPayment> Payments() => new()
        {
            Payment(1, 500m, new DateTime(2026, 1, 1, 23, 59, 0)),
            Payment(2, 1000m, new DateTime(2026, 1, 15, 10, 30, 0)),
            Payment(3, 250m, new DateTime(2026, 1, 31, 23, 59, 0)),
            Payment(4, 5000m, new DateTime(2026, 2, 1, 0, 1, 0))
        };

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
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
        private static string ReadSource(string fileName)
            => ReadPartialAware(RepoRoot(), fileName);

        // جسم دالة من توقيعها حتى الدالة التالية على نفس المستوى
        private static string MethodBody(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"لم تُوجد الدالة: {signature}");
            int nextPrivate = source.IndexOf(
                "\n        private ", start + signature.Length, StringComparison.Ordinal);
            int nextPublic = source.IndexOf(
                "\n        public ", start + signature.Length, StringComparison.Ordinal);
            int end = new[] { nextPrivate, nextPublic }
                .Where(i => i > start).DefaultIfEmpty(source.Length).Min();
            return source.Substring(start, end - start);
        }

        // ---------- منطق الفلتر ----------

        [Fact]
        public void Filter_NoFilters_ShowsAllInOriginalOrder()
        {
            var filter = new SupplierPaymentFilter(null, null, null);
            Assert.False(filter.HasAny);
            Assert.Equal(new[] { 1, 2, 3, 4 },
                filter.Apply(Payments()).Select(p => p.ID).ToArray());
        }

        [Fact]
        public void Filter_DateRange_WholeDaysInclusiveOnPaymentDate()
        {
            // الطرفان يومان كاملان: دفعة 1 يناير 23:59 ودفعة
            // 31 يناير 23:59 داخلتان، ودفعة 1 فبراير خارجة
            var filter = new SupplierPaymentFilter(
                new DateTime(2026, 1, 1), new DateTime(2026, 1, 31), null);
            Assert.True(filter.HasAny);
            Assert.Equal(new[] { 1, 2, 3 },
                filter.Apply(Payments()).Select(p => p.ID).ToArray());

            var fromOnly = new SupplierPaymentFilter(
                new DateTime(2026, 1, 15), null, null);
            Assert.Equal(new[] { 2, 3, 4 },
                fromOnly.Apply(Payments()).Select(p => p.ID).ToArray());

            var toOnly = new SupplierPaymentFilter(
                null, new DateTime(2026, 1, 15), null);
            Assert.Equal(new[] { 1, 2 },
                toOnly.Apply(Payments()).Select(p => p.ID).ToArray());
        }

        [Fact]
        public void Filter_MinAmount_OnPaymentAmountBoundaryInclusive()
        {
            var filter = new SupplierPaymentFilter(null, null, 500m);
            // 500 نفسها داخلة (أقل مبلغ = لا يقل عن)، و250 خارجة
            Assert.Equal(new[] { 1, 2, 4 },
                filter.Apply(Payments()).Select(p => p.ID).ToArray());
        }

        [Fact]
        public void Filter_DateAndMinAmount_CombinedWithAnd()
        {
            var filter = new SupplierPaymentFilter(
                new DateTime(2026, 1, 1), new DateTime(2026, 1, 31), 500m);
            // 3 داخل التاريخ لكن دون المبلغ، و4 فوق المبلغ لكن
            // خارج التاريخ: لا تبقى إلا 1 و2
            Assert.Equal(new[] { 1, 2 },
                filter.Apply(Payments()).Select(p => p.ID).ToArray());
            Assert.Equal(1500m, filter.Apply(Payments()).Sum(p => p.Amount));
        }

        // ---------- ربط الصفحة: الجدول مفلتر والكاملة باقية ----------

        [Fact]
        public void PaymentsPage_GridBoundToFilteredCollection_WithSummary()
        {
            string xaml = ReadSource("SupplierPaymentsContent.xaml");
            Assert.Contains("ItemsSource=\"{Binding FilteredSupplierPayments}\"", xaml);
            Assert.DoesNotContain("ItemsSource=\"{Binding SupplierPayments}\"", xaml);
            Assert.Contains("x:Name=\"PaymentsFilterSummaryText\"", xaml);
            Assert.Contains("تسري على جدول المدفوعات بتاريخ الدفع ومبلغها", xaml);
            // خانات الفلاتر ومعالجاتها كما هي
            Assert.Contains("x:Name=\"FromDateFilter\"", xaml);
            Assert.Contains("x:Name=\"ToDateFilter\"", xaml);
            Assert.Contains("x:Name=\"MinAmountFilter\"", xaml);
            Assert.Contains("SelectedDateChanged=\"FilterChanged\"", xaml);
            Assert.Contains("TextChanged=\"FilterChanged\"", xaml);
        }

        [Fact]
        public void PaymentsPage_FilterChangeAndClear_ApplyToPaymentsAndInvoices()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");

            string changed = MethodBody(page, "private void FilterChanged");
            Assert.Contains("ApplyPaymentsFilter();", changed);
            Assert.Contains("LoadFilteredPurchaseInvoices();", changed);

            string clear = MethodBody(page, "private void ClearFiltersButton_Click");
            Assert.Contains("FromDateFilter.SelectedDate = null;", clear);
            Assert.Contains("ToDateFilter.SelectedDate = null;", clear);
            Assert.Contains("MinAmountFilter.Text = string.Empty;", clear);
            Assert.Contains("ApplyPaymentsFilter();", clear);
            Assert.Contains("LoadFilteredPurchaseInvoices();", clear);

            // التحميل الأول وإعادة التحميل بعد الحفظ/الحذف يبنيان
            // الجدول المعروض على الفلاتر الحالية
            string load = MethodBody(page, "private async System.Threading.Tasks.Task LoadDataAsync()");
            Assert.Contains("ApplyPaymentsFilter();", load);
            string reload = MethodBody(page, "private async Task ReloadSupplierPayments()");
            Assert.Contains("ApplyPaymentsFilter();", reload);

            // إعادة البناء من القائمة الكاملة بالمنطق النقي،
            // وملخص المعروض من الكل ومجموعه
            string apply = MethodBody(page, "private void ApplyPaymentsFilter()");
            Assert.Contains("CurrentPaymentsFilter().Apply(SupplierPayments)", apply);
            Assert.Contains("FilteredSupplierPayments.Clear();", apply);
            Assert.Contains("PaymentsFilterSummaryText.Text", apply);
            Assert.Contains("من {SupplierPayments.Count} دفعة", apply);
        }

        [Fact]
        public void PaymentsPage_InvoiceFilterAndSupplierClientSelection_Unchanged()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");

            // فلترة الفواتير المستحقة كما هي: مورد وعميل مستقلان
            // (إصلاح v02.18.14) وتاريخ/إجمالي الفاتورة
            string invoices = MethodBody(
                page, "private async void LoadFilteredPurchaseInvoices()");
            Assert.Contains("pi.SupplierOrContractorId == supplierId.Value", invoices);
            Assert.Contains("pi.ClientId == clientId.Value", invoices);
            Assert.Contains("pi.InvoiceDate >= fromDate.Value", invoices);
            Assert.Contains("pi.InvoiceDate <= toDate.Value", invoices);
            Assert.Contains("pi.TotalAmount >= minAmount.Value", invoices);

            // حراس اختيار المورد/العميل/الفاتورة بأساس آخر قيمة
            // مطبقة كما هي، بلا تراجع
            Assert.Contains("_appliedSupplierSelection.TryApply(selectedSupplier.ID)", page);
            Assert.Contains("_appliedCustomerSelection.TryApply(selectedClient.ID)", page);
            Assert.Contains("_appliedInvoiceSelection.TryApply(addedInvoice.ID)", page);
        }

        [Fact]
        public void PaymentsPage_PrintExportScope_StillFromFullListSameFilterLogic()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");

            // الطباعة من القائمة الكاملة وعددها الكلي، لا من
            // المعروض المفلتر، حتى يبقى تأكيد النطاق صادقًا
            Assert.Contains("ChoosePaymentsScope(\n                    SupplierPayments.ToList()", page);
            Assert.Contains("TotalPaymentsCount = SupplierPayments.Count", page);

            // نطاق الطباعة/التصدير المفلتر بنفس منطق جدول
            // المدفوعات، لا تعريف ثانٍ يتباعد عنه
            string scope = MethodBody(page, "ChoosePaymentsScope(");
            Assert.Contains("new SupplierPaymentFilter(", scope);
            Assert.Contains(".Apply(allPayments)", scope);
        }

        [Fact]
        public void PaymentsPage_EditingPaymentOutsideFilter_KeptInForm()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");
            // مسح تحديد الجدول أثناء تطبيق الفلتر لا يلغي دفعة
            // جارية التعديل/الإدخال، ويُعلن بقاؤها في الملخص
            Assert.Contains("_applyingPaymentsFilter", page);
            Assert.Contains("value == null && _applyingPaymentsFilter", page);
            Assert.Contains("الدفعة الحالية في النموذج خارج الفلتر وتبقى حتى حفظها أو إلغائها", page);
            // استعادة تحديد الجدول بعد إعادة بنائه لا تلغي وضع
            // التعديل: إعادة دفع الدفعة نفسها ليست اختيارًا جديدًا
            Assert.Contains(
                "ReferenceEquals(value, _selectedSupplierPayment)", page);
            string apply = MethodBody(page, "private void ApplyPaymentsFilter()");
            Assert.Contains("var selectedBefore = SelectedSupplierPayment;", apply);
            Assert.Contains("SupplierPaymentsDataGrid.SelectedItem = selectedBefore;", apply);
        }
    }
}
