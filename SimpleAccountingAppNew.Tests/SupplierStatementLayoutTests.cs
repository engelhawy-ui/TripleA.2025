using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات شكل كشف حساب المورد (الشاشة والطباعة والتصدير بنفس
    /// الشكل، لأن الطباعة BuildGeneric والتصدير يغذيهما مستند الباني
    /// نفسه): قسم «الفواتير المستحقة» أولًا بإجماليها، ثم قسم
    /// «الدفعات» بإجماليها، ثم «الرصيد النهائي» — بلا تداخل بالتاريخ،
    /// وداخل كل قسم الترتيب بالتاريخ. البيانات اصطناعية فقط، والقيم
    /// (المستحق/المدفوع/النهائي) لا تتغير عن منطق الدفتر المتداخل
    /// القديم في السيناريو نفسه.
    /// </summary>
    public class SupplierStatementLayoutTests
    {
        private static readonly Client ClientA =
            new() { ID = 5, OwnerName = "عميل تجريبي أ" };
        private static readonly Client ClientB =
            new() { ID = 6, OwnerName = "عميل تجريبي ب" };

        private static PurchaseInvoice Invoice(
            int id, string number, int day, decimal total,
            PurchaseInvoicePayer payer = PurchaseInvoicePayer.Office,
            Client? client = null, bool withItems = false)
        {
            return new PurchaseInvoice
            {
                ID = id,
                InvoiceNumber = number,
                InvoiceDate = new DateTime(2026, 1, day),
                SupplierOrContractorId = 3,
                ClientId = (client ?? ClientA).ID,
                Client = client ?? ClientA,
                TotalAmount = total,
                Payer = payer,
                Items = withItems
                    ? new List<PurchaseInvoiceItem>
                    {
                        new()
                        {
                            ID = id * 10, GeneralItem = "خرسانة",
                            ItemDescription = "أسمنت", Unit = "طن",
                            Quantity = 2m, UnitPrice = total / 2m
                        }
                    }
                    : new List<PurchaseInvoiceItem>()
            };
        }

        private static SupplierPayment Payment(
            int id, int day, decimal amount,
            PurchaseInvoice? invoice = null, Client? recordedClient = null)
        {
            return new SupplierPayment
            {
                ID = id,
                TransactionNumber = $"pay-{id}",
                SupplierOrContractorId = 3,
                Amount = amount,
                PaymentDate = new DateTime(2026, 1, day),
                PaymentMethod = "كاش",
                PurchaseInvoice = invoice,
                CustomerId = recordedClient?.ID,
                Client = recordedClient
            };
        }

        private static SupplierStatementSnapshot Snapshot(
            decimal opening,
            List<PurchaseInvoice> invoices,
            List<SupplierPayment> payments)
        {
            return new SupplierStatementSnapshot
            {
                OfficeName = "مكتب تجريبي",
                SupplierName = "مورد تجريبي",
                ClientFilterName = ClientA.OwnerName,
                FromDate = new DateTime(2026, 1, 1),
                ToDate = new DateTime(2026, 1, 31),
                OpeningBalance = opening,
                Invoices = invoices,
                Payments = payments,
                IssuedAt = new DateTime(2026, 2, 1, 9, 0, 0),
                UserName = "مستخدم تجريبي"
            };
        }

        /// <summary>
        /// سيناريو متداخل التواريخ عمدًا (دفعة بين فاتورتين) مع فاتورة
        /// عميل مباشرة ودفعة مختلفة الإسناد، ومدخلات غير مرتبة.
        /// القديم: افتتاحي 500 + مدين (250+1000) − دائن (400+100) = 1250.
        /// </summary>
        private static (List<PurchaseInvoice> Invoices, List<SupplierPayment> Payments)
            InterleavedScenario()
        {
            var lateInvoice = Invoice(2, "PI-LATE", day: 20, total: 1000m, withItems: true);
            var earlyInvoice = Invoice(1, "PI-EARLY", day: 5, total: 250m);
            var directInvoice = Invoice(3, "PI-DIRECT", day: 12, total: 700m,
                payer: PurchaseInvoicePayer.ClientDirectPaid);
            var invoices = new List<PurchaseInvoice>
                { lateInvoice, directInvoice, earlyInvoice };

            var payments = new List<SupplierPayment>
            {
                Payment(12, day: 25, amount: 100m),
                // دفعة مسجلة على عميل ب وفاتورتها على عميل أ: تحذير إسناد
                Payment(11, day: 10, amount: 400m,
                    invoice: earlyInvoice, recordedClient: ClientB)
            };
            return (invoices, payments);
        }

        [Fact]
        public void Layout_InvoicesSectionThenPaymentsThenFinalBalance()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            Assert.Empty(document.Validate());

            // ترتيب الأقسام: ملخص، فواتير مستحقة، دفعات، رصيد نهائي،
            // ثم بنود الفواتير والتوثيقي والتحذيرات بعدها
            var titles = document.Sections.Select(s => s.Title).ToList();
            Assert.Equal("ملخص الحساب", titles[0]);
            Assert.Equal("الفواتير المستحقة", titles[1]);
            Assert.Equal("الدفعات", titles[2]);
            Assert.Equal("الرصيد النهائي", titles[3]);
            Assert.Contains(titles, t => t.Contains("PI-EARLY"));
            Assert.Contains(titles,
                t => t == "فواتير دفعها العميل مباشرة (توثيقية — خارج رصيد المكتب)");
            Assert.Contains(titles, t => t == "تنبيهات إسناد العملاء");
            // لا دفتر متداخل بعد اليوم
            Assert.DoesNotContain(titles, t => t == "دفتر الحركات");
        }

        [Fact]
        public void Layout_SectionsGroupedByKindSortedByDateWithTotals()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            // قسم الفواتير: افتتاحي ثم فواتير المكتب فقط بالتاريخ
            var invoicesTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الفواتير المستحقة");
            Assert.Equal(ReportRowKind.Reconciliation, invoicesTable.Rows[0].Kind);
            Assert.Equal(500m, invoicesTable.Rows[0].Cells[5].Number);

            var invoiceRows = invoicesTable.Rows
                .Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, invoiceRows.Count);
            Assert.Equal("PI-EARLY", invoiceRows[0].Cells[2].Text); // 5 يناير أولًا
            Assert.Equal("PI-LATE", invoiceRows[1].Cells[2].Text);
            Assert.Equal(250m, invoiceRows[0].Cells[4].Number);
            Assert.Equal(750m, invoiceRows[0].Cells[5].Number);   // 500+250
            Assert.Equal(1000m, invoiceRows[1].Cells[4].Number);
            Assert.Equal(1750m, invoiceRows[1].Cells[5].Number);  // 750+1000
            // فاتورة العميل المباشرة ليست في قسم المستحقات
            Assert.DoesNotContain(invoiceRows,
                r => r.Cells[2].Text == "PI-DIRECT");

            var invoicesTotal = invoicesTable.Rows
                .Single(r => r.Kind == ReportRowKind.Total);
            Assert.Contains("إجمالي الفواتير المستحقة", invoicesTotal.Cells[1].Text);
            // خلية المدين فارغة لصيغة SUM حية في Excel، والمجموع من الصفوف
            Assert.Equal(ReportValueKind.Empty, invoicesTotal.Cells[4].Kind);
            Assert.Equal(1250m, invoicesTable.SumDataRows(4));
            Assert.Equal(1750m, invoicesTotal.Cells[5].Number); // افتتاحي+مستحق

            // قسم الدفعات: بالتاريخ، رصيده يبدأ من افتتاحي+مستحق
            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الدفعات");
            var paymentRows = paymentsTable.Rows
                .Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, paymentRows.Count);
            Assert.Equal(400m, paymentRows[0].Cells[4].Number);  // 10 يناير أولًا
            Assert.Equal(1350m, paymentRows[0].Cells[5].Number); // 1750−400
            Assert.Equal(100m, paymentRows[1].Cells[4].Number);
            Assert.Equal(1250m, paymentRows[1].Cells[5].Number); // 1350−100

            var paymentsTotal = paymentsTable.Rows
                .Single(r => r.Kind == ReportRowKind.Total);
            Assert.Contains("إجمالي الدفعات", paymentsTotal.Cells[1].Text);
            Assert.Equal(ReportValueKind.Empty, paymentsTotal.Cells[4].Kind);
            Assert.Equal(500m, paymentsTable.SumDataRows(4));
            Assert.Equal(1250m, paymentsTotal.Cells[5].Number); // الرصيد النهائي
        }

        [Fact]
        public void Layout_FinalBalanceEquationAndValuesMatchOldLogic()
        {
            var (invoices, payments) = InterleavedScenario();
            const decimal opening = 500m;
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening, invoices, payments));

            // المنطق القديم (دفتر متداخل بالتاريخ) على البيانات نفسها:
            // مدين فواتير المكتب، دائن الدفعات العادية، نهائي المعادلة.
            decimal oldDebit = invoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office)
                .Sum(pi => pi.TotalAmount);
            decimal oldCredit = payments
                .Where(sp => sp.PurchaseInvoice == null
                             || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                .Sum(sp => sp.Amount);
            decimal oldFinal = opening + oldDebit - oldCredit;
            Assert.Equal(1250m, oldDebit);
            Assert.Equal(500m, oldCredit);
            Assert.Equal(1250m, oldFinal);

            // ملخص الحساب بنفس القيم حرفيًا
            var summary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الحساب");
            Assert.Equal(
                new decimal?[] { opening, oldDebit, oldCredit, oldFinal, 700m, 700m, 0m },
                summary.Metrics.Select(m => m.Value.Number).ToArray());

            // قسم الرصيد النهائي بعد الدفعات بمعادلته صراحة
            var finalSection = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "الرصيد النهائي");
            Assert.Equal(
                new decimal?[] { opening, oldDebit, oldCredit, oldFinal },
                finalSection.Metrics.Select(m => m.Value.Number).ToArray());
            Assert.Equal(
                finalSection.Metrics[0].Value.Number
                    + finalSection.Metrics[1].Value.Number
                    - finalSection.Metrics[2].Value.Number,
                finalSection.Metrics[3].Value.Number);
        }

        [Fact]
        public void Layout_InvoiceItemsDocumentaryAndWarningsPreserved()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            // بنود الفواتير في التصدير كما هي (مجموعة لكل فاتورة مكتب)
            var lateGroup = document.Sections.OfType<GroupSection>()
                .Single(g => g.Title.Contains("PI-LATE"));
            var itemsTable = Assert.IsType<TableSection>(lateGroup.Children.Single());
            var itemRow = itemsTable.Rows.Single(r => r.Kind == ReportRowKind.Data);
            Assert.Equal("أسمنت", itemRow.Cells[1].Text);
            Assert.Equal(1000m,
                itemsTable.Rows.Single(r => r.Kind == ReportRowKind.Total)
                    .Cells[5].Number);

            // التوثيقي خارج الرصيد بقسمه وإجماليه
            var documentary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title.StartsWith("فواتير دفعها العميل مباشرة"));
            Assert.Equal(700m, documentary.Metrics[^1].Value.Number);
            Assert.Contains(document.Sections.OfType<GroupSection>(),
                g => g.Title.Contains("PI-DIRECT"));

            // تحذير الإسناد حاضر، والدفعة محسوبة مرة واحدة على عميل الفاتورة
            var warnings = document.Sections.OfType<TextSection>()
                .Single(s => s.Title == "تنبيهات إسناد العملاء");
            Assert.Contains("pay-11", warnings.Paragraphs.Single());
            Assert.Contains(ClientB.OwnerName, warnings.Paragraphs.Single());
            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الدفعات");
            Assert.Contains(paymentsTable.Rows
                    .Where(r => r.Kind == ReportRowKind.Data),
                r => (r.Cells[3].Text ?? string.Empty).Contains("تنبيه"));
        }

        [Fact]
        public void Layout_EmptySectionsStillShowTotalsAndFinalZero()
        {
            var document = SupplierStatementReportBuilder.Build(Snapshot(
                opening: 0m,
                new List<PurchaseInvoice>(),
                new List<SupplierPayment>()));

            Assert.Empty(document.Validate());

            var invoicesTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الفواتير المستحقة");
            Assert.Contains(invoicesTable.Rows, r => r.Kind == ReportRowKind.Note
                && (r.Cells[0].Text ?? string.Empty).Contains("لا توجد فواتير مستحقة"));
            var invoicesTotal = invoicesTable.Rows
                .Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(0m, invoicesTotal.Cells[4].Number); // صفر صريحة لا فراغ
            Assert.Equal(0m, invoicesTotal.Cells[5].Number);

            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الدفعات");
            Assert.Contains(paymentsTable.Rows, r => r.Kind == ReportRowKind.Note
                && (r.Cells[0].Text ?? string.Empty).Contains("لا توجد دفعات"));
            var paymentsTotal = paymentsTable.Rows
                .Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(0m, paymentsTotal.Cells[4].Number);
            Assert.Equal(0m, paymentsTotal.Cells[5].Number);

            var finalSection = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "الرصيد النهائي");
            Assert.All(finalSection.Metrics, m => Assert.Equal(0m, m.Value.Number));
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("عدد صفوف الكشف: 0"));
        }

        [Fact]
        public void Layout_PaymentsOnlyNegativeFinalAndOpeningCarried()
        {
            // افتتاحي سالب (دفعات سابقة أكبر) ودفعة فترة بلا فواتير:
            // النهائي = −200 + 0 − 300 = −500 كما في المنطق القديم.
            var document = SupplierStatementReportBuilder.Build(Snapshot(
                opening: -200m,
                new List<PurchaseInvoice>(),
                new List<SupplierPayment> { Payment(21, day: 8, amount: 300m) }));

            Assert.Empty(document.Validate());

            var invoicesTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الفواتير المستحقة");
            // الافتتاحي يتصدر قسم الفواتير حتى بلا فواتير فترة
            Assert.Equal(-200m, invoicesTable.Rows[0].Cells[5].Number);
            Assert.Equal(-200m,
                invoicesTable.Rows.Single(r => r.Kind == ReportRowKind.Total)
                    .Cells[5].Number);

            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الدفعات");
            var paymentRow = paymentsTable.Rows
                .Single(r => r.Kind == ReportRowKind.Data);
            Assert.Equal(-500m, paymentRow.Cells[5].Number);

            var finalSection = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "الرصيد النهائي");
            Assert.Equal(
                new decimal?[] { -200m, 0m, 300m, -500m },
                finalSection.Metrics.Select(m => m.Value.Number).ToArray());
        }

        [Fact]
        public void Layout_HtmlOrderMatchesScreenSections()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            // HTML/PDF/Excel/CSV ومعاينة الطباعة كلها من المستند نفسه،
            // فترتيب العناوين في HTML شاهد على ترتيب باقي الصيغ.
            var html = new HtmlReportWriter().BuildHtml(document);
            int invoicesAt = html.IndexOf("الفواتير المستحقة", StringComparison.Ordinal);
            int paymentsAt = html.IndexOf("الدفعات", StringComparison.Ordinal);
            int finalAt = html.IndexOf("الرصيد النهائي", StringComparison.Ordinal);
            Assert.True(invoicesAt >= 0 && paymentsAt > invoicesAt
                        && finalAt > paymentsAt,
                $"ترتيب الأقسام في HTML: فواتير {invoicesAt}، دفعات {paymentsAt}، نهائي {finalAt}");
            Assert.Contains("إجمالي الفواتير المستحقة خلال الفترة", html);
            Assert.Contains("إجمالي الدفعات خلال الفترة والرصيد النهائي", html);
            Assert.Contains("عدد صفوف الكشف: 4", html);
        }
    }
}
