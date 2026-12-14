using System;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// منطق «إدخال أسرع» (بند 9): اقتراحات من السابق مرتبة
    /// بالتكرار ثم الأحدث، ومسودات تكرار بتاريخ اليوم بلا روابط
    /// خطرة، ومسودة دفعة المورد التالية بلا مبلغ/فاتورة منقولين،
    /// وصلاحيات التكرار وزر إيصال التوست، وإيصال صرف المصروف.
    /// بيانات اصطناعية فقط — لا قاعدة حقيقية ولا واجهة.
    /// </summary>
    public class FasterEntryTests
    {
        private static FasterEntryLogic.SuggestionSource Src(
            string? value, int day)
            => new(value, new DateTime(2026, 12, day));

        // ---------- الاقتراحات ----------

        [Fact]
        public void RankSuggestions_MostFrequentFirst_ThenMostRecent()
        {
            var ranked = FasterEntryLogic.RankSuggestions(new[]
            {
                Src("أتعاب إشراف", 1),
                Src("دفعة ترخيص", 20),
                Src("أتعاب إشراف", 5),
                Src("رسوم معاينة", 25),
                Src("أتعاب إشراف", 10),
                Src("دفعة ترخيص", 22)
            });

            Assert.Equal(
                new[] { "أتعاب إشراف", "دفعة ترخيص", "رسوم معاينة" },
                ranked);
        }

        [Fact]
        public void RankSuggestions_NormalizesWhitespace_IgnoresEmpty_AndCaps()
        {
            var ranked = FasterEntryLogic.RankSuggestions(new[]
            {
                Src("  أتعاب   إشراف ", 1),
                Src("أتعاب إشراف", 2),
                Src("", 3),
                Src(null, 4),
                Src("   ", 5),
                Src("حديد", 6),
                Src("أسمنت", 7)
            }, max: 2);

            Assert.Equal(2, ranked.Count);
            Assert.Equal("أتعاب إشراف", ranked[0]);
        }

        [Fact]
        public void FilterSuggestions_PrefixBeforeContains_ExcludesExactMatch()
        {
            var ranked = new[]
            {
                "دفعة أتعاب إشراف", "أتعاب ترخيص", "أتعاب إشراف"
            };

            var filtered = FasterEntryLogic.FilterSuggestions(
                ranked, "أتعاب");

            Assert.Equal(
                new[] { "أتعاب ترخيص", "أتعاب إشراف", "دفعة أتعاب إشراف" },
                filtered);
            // المطابق تمامًا لا يُقترح على نفسه
            Assert.DoesNotContain("أتعاب إشراف",
                FasterEntryLogic.FilterSuggestions(ranked, "أتعاب إشراف"));
            // نص فارغ: أول القائمة كما هي مرتبة
            Assert.Equal(ranked.Take(2),
                FasterEntryLogic.FilterSuggestions(ranked, "  ", max: 2));
        }

        // ---------- صلاحيات ----------

        [Theory]
        [InlineData(UserRole.Admin, true)]
        [InlineData(UserRole.Manager, true)]
        [InlineData(UserRole.Accountant, true)]
        [InlineData(UserRole.Employee, true)]
        [InlineData(UserRole.Viewer, false)]
        public void CanDuplicate_ViewerCannot_AccountantCan(
            UserRole role, bool expected)
            => Assert.Equal(expected, FasterEntryLogic.CanDuplicate(role));

        [Fact]
        public void CanDuplicate_NoRole_Cannot()
            => Assert.False(FasterEntryLogic.CanDuplicate(null));

        [Theory]
        // محاسب + إضافة جديدة مؤهلة: يُعرض زر الإيصال
        [InlineData(UserRole.Accountant, true, true, true)]
        // موظف يضيف بلا صلاحية طباعة: لا زر يرفضه الحارس
        [InlineData(UserRole.Employee, true, true, false)]
        // عارض: لا طباعة
        [InlineData(UserRole.Viewer, true, true, false)]
        // تعديل لا إضافة: لا زر (كما كان عرض الإيصال بعد الإضافة فقط)
        [InlineData(UserRole.Accountant, false, true, false)]
        // حركة غير مؤهلة لإيصال (مصروف عميل): لا زر
        [InlineData(UserRole.Accountant, true, false, false)]
        public void ShouldOfferReceiptPrint_Matrix(
            UserRole role, bool wasNew, bool eligible, bool expected)
            => Assert.Equal(expected,
                FasterEntryLogic.ShouldOfferReceiptPrint(
                    role, wasNew, eligible));

        // ---------- تكرار حركة عميل ----------

        private static Transaction ClientSource(
            TransactionType type = TransactionType.Income)
            => new()
            {
                ID = 42,
                ClientId = 7,
                Item = "أتعاب إشراف",
                Amount = 5000m,
                Date = new DateTime(2026, 11, 1),
                Notes = "دفعة شهرية",
                Type = type,
                PaymentCode = "كاش",
                Operation = "كاش",
                PaymentStatus = "Paid",
                IsArchived = true,
                SyncId = "original-sync-id"
            };

        [Fact]
        public void ClientDuplicate_TodayDate_NoLinks_NewSyncId()
        {
            var source = ClientSource();
            var today = new DateTime(2026, 12, 14, 18, 30, 0);

            var draft = FasterEntryLogic.BuildClientTransactionDuplicate(
                source, today);

            Assert.Equal(0, draft.ID);
            Assert.Equal(today.Date, draft.Date);
            Assert.Equal(source.ClientId, draft.ClientId);
            Assert.Equal(source.Item, draft.Item);
            Assert.Equal(source.Amount, draft.Amount);
            Assert.Equal(source.Type, draft.Type);
            Assert.Equal("كاش", draft.PaymentCode);
            Assert.Null(draft.PurchaseInvoiceId);
            Assert.Null(draft.PurchaseInvoice);
            Assert.False(draft.IsArchived);
            Assert.NotEqual(source.SyncId, draft.SyncId);
            // الأصل لم يُمس
            Assert.Equal(new DateTime(2026, 11, 1), source.Date);
            Assert.True(source.IsArchived);
        }

        [Fact]
        public void ClientDuplicate_ExpenseWithCustody_KeepsEmployee()
        {
            var source = ClientSource(TransactionType.Expense);
            source.PaymentCode = "عهدة";
            source.Operation = "عهدة";
            source.EmployeeId = 3;

            var draft = FasterEntryLogic.BuildClientTransactionDuplicate(
                source, DateTime.Today);

            Assert.Equal(TransactionType.Expense, draft.Type);
            Assert.Equal("عهدة", draft.PaymentCode);
            Assert.Equal(3, draft.EmployeeId);
        }

        [Theory]
        [InlineData(TransactionType.SupervisionFeeAccrual)]
        [InlineData(TransactionType.CostOfPurchase)]
        [InlineData(TransactionType.OfficeExpense)]
        public void ClientDuplicate_ManagedTypes_Rejected(TransactionType type)
        {
            var check = FasterEntryLogic.CheckClientTransactionDuplicate(
                ClientSource(type));
            Assert.False(check.Allowed);
            Assert.False(string.IsNullOrWhiteSpace(check.Reason));
        }

        [Fact]
        public void ClientDuplicate_InvoiceLinkedOrInvalid_Rejected()
        {
            var linked = ClientSource();
            linked.PurchaseInvoiceId = 9;
            Assert.False(FasterEntryLogic
                .CheckClientTransactionDuplicate(linked).Allowed);
            Assert.Throws<InvalidOperationException>(() =>
                FasterEntryLogic.BuildClientTransactionDuplicate(
                    linked, DateTime.Today));

            var noClient = ClientSource();
            noClient.ClientId = null;
            Assert.False(FasterEntryLogic
                .CheckClientTransactionDuplicate(noClient).Allowed);

            var zeroAmount = ClientSource();
            zeroAmount.Amount = 0;
            Assert.False(FasterEntryLogic
                .CheckClientTransactionDuplicate(zeroAmount).Allowed);

            Assert.False(FasterEntryLogic
                .CheckClientTransactionDuplicate(null).Allowed);
        }

        // ---------- تكرار مصروف مكتب ----------

        private static OfficeExpense ExpenseSource() => new()
        {
            ID = 15,
            Description = "فاتورة كهرباء",
            Amount = 850m,
            Date = new DateTime(2026, 11, 15),
            Notes = "عداد المكتب",
            Category = "فواتير (كهرباء، مياه، إنترنت)",
            PaymentMethod = "من العهدة",
            Receiver = "شركة الكهرباء",
            ExpenseType = "مكتب",
            SyncId = "original-expense-sync"
        };

        [Fact]
        public void OfficeDuplicate_TodayDate_CopiesFields_NewSyncId()
        {
            var source = ExpenseSource();
            var draft = FasterEntryLogic.BuildOfficeExpenseDuplicate(
                source, new DateTime(2026, 12, 14, 9, 0, 0));

            Assert.Equal(0, draft.ID);
            Assert.Equal(new DateTime(2026, 12, 14), draft.Date);
            Assert.Equal(source.Description, draft.Description);
            Assert.Equal(source.Amount, draft.Amount);
            Assert.Equal(source.Category, draft.Category);
            Assert.Equal(source.PaymentMethod, draft.PaymentMethod);
            Assert.Equal(source.Receiver, draft.Receiver);
            Assert.Equal(source.ExpenseType, draft.ExpenseType);
            Assert.NotEqual(source.SyncId, draft.SyncId);
        }

        [Fact]
        public void OfficeDuplicate_Invalid_Rejected()
        {
            var zero = ExpenseSource();
            zero.Amount = 0;
            Assert.False(FasterEntryLogic
                .CheckOfficeExpenseDuplicate(zero).Allowed);

            var blank = ExpenseSource();
            blank.Description = "  ";
            Assert.False(FasterEntryLogic
                .CheckOfficeExpenseDuplicate(blank).Allowed);
            Assert.Throws<InvalidOperationException>(() =>
                FasterEntryLogic.BuildOfficeExpenseDuplicate(
                    blank, DateTime.Today));

            Assert.False(FasterEntryLogic
                .CheckOfficeExpenseDuplicate(null).Allowed);
        }

        // ---------- دفعة المورد التالية ----------

        [Fact]
        public void NextSupplierPayment_KeepsContext_ClearsAmountAndLinks()
        {
            var date = new DateTime(2026, 12, 10, 12, 0, 0);
            var draft = FasterEntryLogic.BuildNextSupplierPayment(
                supplierId: 4, paymentMethod: "عهدة", paymentDate: date,
                employeeId: 2, transactionNumber: "pay-31");

            Assert.Equal(0, draft.ID);
            Assert.Equal(4, draft.SupplierOrContractorId);
            Assert.Equal("عهدة", draft.PaymentMethod);
            Assert.Equal(date.Date, draft.PaymentDate);
            Assert.Equal(2, draft.EmployeeId);
            Assert.Equal("pay-31", draft.TransactionNumber);
            // لا مبلغ ولا فاتورة ولا عميل ولا عقد منقولون
            Assert.Equal(0m, draft.Amount);
            Assert.Null(draft.PurchaseInvoiceId);
            Assert.Null(draft.CustomerId);
            Assert.Null(draft.ContractId);
            Assert.Null(draft.SupervisionItemId);
            Assert.Null(draft.Notes);
            Assert.False(draft.DeductedFromClient);
        }

        [Fact]
        public void NextSupplierPayment_NonCustody_DropsEmployee()
        {
            var draft = FasterEntryLogic.BuildNextSupplierPayment(
                4, "كاش", DateTime.Today, employeeId: 2,
                transactionNumber: "pay-32");
            Assert.Null(draft.EmployeeId);
        }

        // ---------- إيصال صرف مصروف ----------

        [Fact]
        public void OfficeExpenseReceipt_HasOwnTitleAndOfficeCopyLabel()
        {
            var doc = ReceiptDocumentBuilder.Build(new ReceiptData(
                ReceiptKind.OfficeExpense, "مكتب تجريبي", null, "EXP-15",
                new DateTime(2026, 12, 14), "شركة الكهرباء", null, 850m,
                "من العهدة", "عهدة إسلام", "فاتورة كهرباء",
                "فئة: فواتير — نوع: مكتب", null, null, DateTime.Now));

            var text = string.Join("\n", doc.Sections.SelectMany(s => s switch
            {
                SummarySection sum => sum.Metrics.Select(
                    m => m.Label + " " + m.Value.FormatForDisplay()),
                TableSection table => table.Rows.Select(r =>
                    string.Join(" ", r.Cells.Select(
                        c => c.FormatForDisplay()))),
                TextSection t => t.Paragraphs,
                _ => Enumerable.Empty<string>()
            }));

            Assert.Equal("إيصال صرف مصروف", doc.Header.Title);
            Assert.Equal("إيصال_صرف_مصروف", doc.Header.ReportType);
            Assert.Contains("نسخة للمكتب",
                string.Join(" ", doc.Header.AppliedFilters));
            Assert.Contains("دفعنا إلى السيد/ة", text);
            Assert.Contains("شركة الكهرباء", text);
            Assert.Contains("فاتورة كهرباء", text);
            Assert.Contains("EXP-15", text);
            Assert.Contains("توقيع الدافع", text);
            Assert.DoesNotContain("نسخة للمورد", text);
            Assert.Empty(doc.Validate());
        }
    }
}
