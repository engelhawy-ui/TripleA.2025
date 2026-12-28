using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بندا (3) مدفوعات الموردين و(4) عملاء كشف حساب المورد:
    /// (3) حراسة معالجات الاختيار كانت تقارن بخاصية الدفعة المربوطة
    /// ثنائي الاتجاه، والربط يحدّثها قبل SelectionChanged فيبتلع
    /// الحارس كل اختيار حقيقي: لا إعادة تحميل للفواتير المفلترة
    /// بالمورد/العميل وتبقى قائمة «الكل»، ولا تعبئة للمبلغ بالمتبقي
    /// عند اختيار الفاتورة. الأساس الآن آخر قيمة طُبّقت فعلًا
    /// (AppliedSelectionTracker)، مع إعادة تحميل عند بدء دفعة جديدة
    /// وتعديل دفعة من القائمة، ورفض حفظ دفعة مرتبطة بفاتورة مورد آخر.
    /// (4) قائمة عملاء الكشف من عملاء فواتير ودفعات المورد المتميزين
    /// فقط بقاعدة الإسناد نفسها (يدخل عميل الدفعة المقدمة بلا
    /// فاتورة)، «كل العملاء» أولًا، بلا فترة تاريخ، وبقاء العميل
    /// المختار إن ظل صالحًا بعد تبديل المورد.
    /// </summary>
    [Collection("PermissionService")]
    public class SupplierPaymentsSelectionAndStatementClientsTests
    {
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

        // ---------- (3) متتبّع آخر قيمة مطبقة ----------

        [Fact]
        public void Tracker_AppliesNewSelection_EvenThoughBindingUpdatedPropertyFirst()
        {
            // محاكاة العطل: الدفعة على مورد 1، والربط حدّث خاصيتها
            // إلى 2 قبل وصول الحدث، فالمقارنة بالخاصية كانت ترى
            // «نفس القيمة» وتبتلع الاختيار
            var payment = new SupplierPayment { SupplierOrContractorId = 1 };
            var tracker = new AppliedSelectionTracker<int>();
            tracker.Sync(payment.SupplierOrContractorId);

            payment.SupplierOrContractorId = 2; // الربط سبق الحدث
            Assert.True(tracker.TryApply(2));
            Assert.Equal(2, tracker.Applied);

            // إعادة إطلاق الحدث بالمطبق نفسه (استعادة بعد بحث ملغي):
            // لا تطبيق ثانٍ يمسح الفاتورة أو يعيد التعبئة
            Assert.False(tracker.TryApply(2));

            // الرجوع للمورد السابق اختيار حقيقي جديد
            Assert.True(tracker.TryApply(1));
        }

        [Fact]
        public void Tracker_NullableSelection_ClearThenSameInvoiceAppliesAgain()
        {
            var tracker = new AppliedSelectionTracker<int?>();
            tracker.Sync(null); // دفعة جديدة بلا فاتورة

            Assert.True(tracker.TryApply(10));   // اختيار فاتورة: تعبئة المتبقي
            Assert.False(tracker.TryApply(10));  // استعادة بحث: لا إعادة تعبئة

            tracker.Sync(null);                  // تبديل مورد مسح الفاتورة
            Assert.True(tracker.TryApply(10));   // اختيارها مجددًا يعبّئ من جديد

            tracker.Reset();                     // لا دفعة معروضة
            Assert.False(tracker.HasApplied);
            Assert.True(tracker.TryApply(10));
        }

        [Fact]
        public void PaymentsPage_SelectionHandlersGuardOnAppliedTracker_NotBoundProperty()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");

            Assert.Contains("_appliedSupplierSelection.TryApply(selectedSupplier.ID)", page);
            Assert.Contains("_appliedCustomerSelection.TryApply(selectedClient.ID)", page);
            Assert.Contains("_appliedInvoiceSelection.TryApply(addedInvoice.ID)", page);

            // الحراس الميتة القديمة ذهبت
            Assert.DoesNotContain(
                "SelectedSupplierPayment.SupplierOrContractorId != selectedSupplier.ID", page);
            Assert.DoesNotContain(
                "SelectedSupplierPayment.CustomerId != selectedClient.ID", page);
            Assert.DoesNotContain(
                "SelectedSupplierPayment?.PurchaseInvoiceId == addedInvoice.ID", page);

            // تبديل المورد/العميل يمسح الفاتورة ويعيد تحميل المفلترة
            string supplierHandler = MethodBody(page,
                "SupplierOrContractorComboBox_SelectionChanged");
            Assert.Contains("LoadFilteredPurchaseInvoices()", supplierHandler);
            Assert.Contains("_appliedInvoiceSelection.Sync(null)", supplierHandler);
            string customerHandler = MethodBody(page,
                "CustomerComboBox_SelectionChanged");
            Assert.Contains("LoadFilteredPurchaseInvoices()", customerHandler);
            Assert.Contains("_appliedInvoiceSelection.Sync(null)", customerHandler);
        }

        [Fact]
        public void PaymentsPage_ReloadsInvoices_OnNewPaymentAndOnEditFromList()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");

            string startNew = MethodBody(page, "private void StartNewPayment()");
            Assert.Contains("LoadFilteredPurchaseInvoices()", startNew);

            string edit = MethodBody(page, "EditPaymentButton_Click");
            Assert.Contains("SyncAppliedSelections(SelectedSupplierPayment)", edit);
            Assert.Contains("LoadFilteredPurchaseInvoices()", edit);

            // فتح دفعة قائمة يزامن أساس التتبّع مع قيمها
            Assert.Contains("SyncAppliedSelections(_selectedSupplierPayment)", page);
        }

        [Fact]
        public void PaymentsPage_InvoiceSelectionFillsRemainingAmountVisibly()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");
            string handler = MethodBody(page,
                "PurchaseInvoiceComboBox_SelectionChanged");

            // المتبقي بلا الدفعة نفسها عند تعديل دفعة مرتبطة أصلًا
            Assert.Contains("sp.ID != SelectedSupplierPayment.ID", handler);
            Assert.Contains("SelectedSupplierPayment.Amount = remainingBalance", handler);
            // ظاهر في الخانة حتى لا يرجع الحفظ بقيمتها القديمة
            Assert.Contains("AmountTextBox.Text = remainingBalance.ToString(\"N2\")", handler);
            // مورد/عميل الفاتورة ينعكسان على قائمتيهما بعد مزامنة الأساس
            Assert.Contains(
                "_appliedSupplierSelection.Sync(SelectedPurchaseInvoice.SupplierOrContractorId)",
                handler);
            Assert.Contains(
                "SupplierComboBox.SelectedValue = SelectedPurchaseInvoice.SupplierOrContractorId",
                handler);
            Assert.Contains(
                "CustomerComboBox.SelectedValue = SelectedPurchaseInvoice.ClientId",
                handler);
        }

        [Fact]
        public void PaymentsPage_SaveRejectsInvoiceOfAnotherSupplier_BeforeWriting()
        {
            string page = ReadSource("SupplierPaymentsContent.xaml.cs");
            string save = MethodBody(page, "private async Task SavePaymentCoreInnerAsync");

            Assert.Contains(
                "linkedInvoice.SupplierOrContractorId", save);
            Assert.Contains(
                "!= SelectedSupplierPayment.SupplierOrContractorId", save);
            Assert.Contains("تابعة لمورد آخر غير مورد الدفعة المختار", save);
            Assert.Contains("فاتورة مورد آخر", save);

            // الرفض قبل فتح معاملة الحفظ وكتابة أي شيء
            int rejection = save.IndexOf("تابعة لمورد آخر", StringComparison.Ordinal);
            int transaction = save.IndexOf("BeginTransactionAsync", StringComparison.Ordinal);
            Assert.True(rejection >= 0 && transaction > rejection);
        }

        // ---------- (4) عملاء كشف حساب المورد ----------

        [Fact]
        public void DistinctStatementClientIds_InvoicesAndPaymentsDistinct_NoNulls()
        {
            // فواتير: عميل 1 مكرر، 2، وبلا عميل؛ دفعات فعّالة:
            // 3 (مقدمة بلا فاتورة)، 1 مكرر، وبلا عميل
            var ids = SupplierPaymentClientAttribution.DistinctStatementClientIds(
                new int?[] { 1, 1, null, 2 },
                new int?[] { 3, 1, null });

            Assert.Equal(new[] { 1, 2, 3 }, ids);
        }

        [Fact]
        public void DistinctStatementClientIds_UsesAttributionRule_NotRecordedMismatch()
        {
            var invoice = new PurchaseInvoice
            {
                ID = 10, SupplierOrContractorId = 3, ClientId = 1
            };
            var payments = new[]
            {
                // مرتبطة بفاتورة العميل 1 ومسجلة على 9: تدخل 1 لا 9
                new SupplierPayment
                {
                    ID = 20, SupplierOrContractorId = 3,
                    PurchaseInvoiceId = 10, PurchaseInvoice = invoice,
                    CustomerId = 9
                },
                // دفعة مقدمة بلا فاتورة على العميل 3: يدخل
                new SupplierPayment
                {
                    ID = 21, SupplierOrContractorId = 3, CustomerId = 3
                }
            };

            var ids = SupplierPaymentClientAttribution.DistinctStatementClientIds(
                new int?[] { invoice.ClientId },
                payments.Select(
                    SupplierPaymentClientAttribution.EffectiveClientId));

            Assert.Equal(new[] { 1, 3 }, ids);
            Assert.DoesNotContain(9, ids);
        }

        [Theory]
        [InlineData(2, new[] { 1, 2, 3 }, 2)]   // ما زال صالحًا: يبقى
        [InlineData(9, new[] { 1, 2, 3 }, 0)]   // ليس من عملاء المورد: كل العملاء
        [InlineData(0, new[] { 1, 2, 3 }, 0)]   // كل العملاء أصلًا
        [InlineData(null, new[] { 1, 2, 3 }, 0)]
        [InlineData(2, new int[0], 0)]          // مورد بلا عملاء
        public void PreservedClientFilterId_KeepsValidSelectionOnly(
            int? previous, int[] available, int expected)
        {
            Assert.Equal(expected,
                SupplierPaymentClientAttribution.PreservedClientFilterId(
                    previous, available));
        }

        /// <summary>
        /// استعلاما قائمة العملاء كما في الصفحة على SQLite اصطناعية:
        /// مورد 3 فواتيره على 1 و2 (قديمة التاريخ) ودفعاته مقدمة
        /// على 3 ومختلفة التسجيل (فاتورة 1 مسجلة على 9) وعلى فاتورة
        /// بلا عميل مسجلة على 2؛ ومورد 4 له عميلاه 5 و6. القائمة
        /// لمورد 3 هي {1,2,3} فقط — بلا 9 ولا عملاء المورد الآخر،
        /// وبلا تقييد بفترة (الفاتورة القديمة عميلها حاضر).
        /// </summary>
        [Fact]
        public void StatementClientQueries_InSqlite_OnlySupplierClients()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-statement-clients-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string dbPath = Path.Combine(dir, "synthetic.db");
            try
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={dbPath};Pooling=False").Options;
                using (var ctx = new AppDbContext(options))
                {
                    ctx.Database.EnsureCreated();
                    ctx.Clients.AddRange(new[] { 1, 2, 3, 5, 6, 9 }
                        .Select(id => new Client
                        {
                            ID = id, OwnerName = $"عميل تجريبي {id}"
                        }));
                    ctx.SuppliersOrContractors.AddRange(
                        new SupplierOrContractor { ID = 3, Name = "مورد أ", Type = "مورد" },
                        new SupplierOrContractor { ID = 4, Name = "مورد ب", Type = "مورد" });
                    ctx.PurchaseInvoices.AddRange(
                        new PurchaseInvoice
                        {
                            ID = 10, InvoiceNumber = "PI-10",
                            InvoiceDate = new DateTime(2020, 1, 10),
                            SupplierOrContractorId = 3, ClientId = 1,
                            TotalAmount = 1000m
                        },
                        new PurchaseInvoice
                        {
                            ID = 11, InvoiceNumber = "PI-11",
                            InvoiceDate = new DateTime(2020, 2, 10),
                            SupplierOrContractorId = 3, ClientId = 2,
                            TotalAmount = 500m
                        },
                        new PurchaseInvoice
                        {
                            ID = 12, InvoiceNumber = "PI-12",
                            InvoiceDate = new DateTime(2026, 1, 10),
                            SupplierOrContractorId = 3, ClientId = null,
                            TotalAmount = 300m
                        },
                        new PurchaseInvoice
                        {
                            ID = 13, InvoiceNumber = "PI-13",
                            InvoiceDate = new DateTime(2026, 1, 11),
                            SupplierOrContractorId = 4, ClientId = 5,
                            TotalAmount = 700m
                        });
                    ctx.SupplierPayments.AddRange(
                        // مقدمة بلا فاتورة على 3
                        new SupplierPayment
                        {
                            ID = 20, TransactionNumber = "pay-20",
                            SupplierOrContractorId = 3, Amount = 100m,
                            PaymentDate = new DateTime(2026, 1, 20),
                            PaymentMethod = "كاش", CustomerId = 3
                        },
                        // فاتورة العميل 1 مسجلة على 9
                        new SupplierPayment
                        {
                            ID = 21, TransactionNumber = "pay-21",
                            SupplierOrContractorId = 3, Amount = 400m,
                            PaymentDate = new DateTime(2026, 1, 21),
                            PaymentMethod = "كاش",
                            PurchaseInvoiceId = 10, CustomerId = 9
                        },
                        // فاتورة بلا عميل مسجلة على 2
                        new SupplierPayment
                        {
                            ID = 22, TransactionNumber = "pay-22",
                            SupplierOrContractorId = 3, Amount = 50m,
                            PaymentDate = new DateTime(2026, 1, 22),
                            PaymentMethod = "كاش",
                            PurchaseInvoiceId = 12, CustomerId = 2
                        },
                        // دفعة المورد الآخر على 6
                        new SupplierPayment
                        {
                            ID = 23, TransactionNumber = "pay-23",
                            SupplierOrContractorId = 4, Amount = 60m,
                            PaymentDate = new DateTime(2026, 1, 23),
                            PaymentMethod = "كاش", CustomerId = 6
                        });
                    ctx.SaveChanges();
                }

                using var read = new AppDbContext(options);
                IReadOnlyList<int> ClientIdsFor(int supplierId)
                {
                    var invoiceClientIds = read.PurchaseInvoices.AsNoTracking()
                        .Where(pi => pi.SupplierOrContractorId == supplierId)
                        .Select(pi => pi.ClientId)
                        .ToList();
                    var paymentClientIds = read.SupplierPayments.AsNoTracking()
                        .Where(sp => sp.SupplierOrContractorId == supplierId)
                        .Select(SupplierPaymentClientAttribution
                            .EffectiveClientIdSelector)
                        .ToList();
                    return SupplierPaymentClientAttribution
                        .DistinctStatementClientIds(
                            invoiceClientIds, paymentClientIds);
                }

                Assert.Equal(new[] { 1, 2, 3 }, ClientIdsFor(3));
                Assert.Equal(new[] { 5, 6 }, ClientIdsFor(4));
                // بقاء المختار بعد تبديل المورد: 2 صالح عند 3 لا عند 4
                Assert.Equal(2, SupplierPaymentClientAttribution
                    .PreservedClientFilterId(2, ClientIdsFor(3)));
                Assert.Equal(0, SupplierPaymentClientAttribution
                    .PreservedClientFilterId(2, ClientIdsFor(4)));
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { /* مؤقت */ }
            }
        }

        [Fact]
        public void StatementPage_ClientListBuiltFromSupplierOnly_AllClientsFirst()
        {
            string page = ReadSource("SupplierAccountStatementContent.xaml.cs");
            string refresh = MethodBody(page, "private void RefreshClientFilterOptions()");

            // الاستعلامان مقيدان بالمورد، والدفعات بقاعدة الإسناد
            Assert.Contains(
                ".Where(pi => pi.SupplierOrContractorId == supplierId)", refresh);
            Assert.Contains(
                ".Where(sp => sp.SupplierOrContractorId == supplierId)", refresh);
            Assert.Contains(
                "SupplierPaymentClientAttribution.EffectiveClientIdSelector", refresh);
            Assert.Contains("DistinctStatementClientIds", refresh);
            Assert.Contains("PreservedClientFilterId", refresh);

            // بلا تقييد بفترة تاريخ الكشف
            Assert.DoesNotContain("FromDate", refresh);
            Assert.DoesNotContain("ToDate", refresh);
            Assert.DoesNotContain("InvoiceDate", refresh);
            Assert.DoesNotContain("PaymentDate", refresh);

            // «كل العملاء» أول عنصر قبل عملاء المورد، ولا كل عملاء المكتب
            int allFirst = refresh.IndexOf(
                "ClientsList.Add(_allClientsOption)", StringComparison.Ordinal);
            int supplierClients = refresh.IndexOf(
                "ClientsList.Add(client)", StringComparison.Ordinal);
            Assert.True(allFirst >= 0 && supplierClients > allFirst);
            Assert.DoesNotContain("foreach (var client in _allClients)", page);
            Assert.Contains("OwnerName = \"كل العملاء\"", page);

            // إعادة البناء مع كل تحميل كشف (تبديل مورد/حفظ دفعة)
            string load = MethodBody(page, "public void LoadAccountStatement()");
            Assert.Contains("RefreshClientFilterOptions();", load);
        }
    }
}
