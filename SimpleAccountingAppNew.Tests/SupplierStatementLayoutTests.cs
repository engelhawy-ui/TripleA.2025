using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات شكل كشف حساب المورد بالشكل السابق الذي طلبه
    /// المستخدم (الشاشة والطباعة والتصدير بنفس الشكل، لأن الطباعة
    /// BuildGeneric والتصدير يغذيهما مستند الباني نفسه): دفتر
    /// حركات متداخلة مرتبة بالتاريخ برصيد جارٍ — لا قسم فواتير ثم
    /// قسم دفعات. البيانات اصطناعية فقط، والقيم (افتتاحي/مدين/
    /// دائن/نهائي) والتوثيقي والتحذيرات كما هي دون تغيير.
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
        /// افتتاحي 500 + مدين (250+1000) − دائن (400+100) = 1250.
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
        public void Layout_InterleavedLedgerNotInvoiceAndPaymentSections()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            Assert.Empty(document.Validate());

            // ترتيب الأقسام: ملخص، دفتر الحركات المتداخل، ثم بنود
            // الفواتير والتوثيقي والتحذيرات بعدها — بلا أقسام منفصلة
            var titles = document.Sections.Select(s => s.Title).ToList();
            Assert.Equal("ملخص الحساب", titles[0]);
            Assert.Equal("دفتر الحركات", titles[1]);
            Assert.DoesNotContain(titles, t => t == "الفواتير المستحقة");
            Assert.DoesNotContain(titles, t => t == "الدفعات");
            Assert.DoesNotContain(titles, t => t == "الرصيد النهائي");
            Assert.Contains(titles, t => t.Contains("PI-EARLY"));
            Assert.Contains(titles,
                t => t == "فواتير دفعها العميل مباشرة (توثيقية — خارج رصيد المكتب)");
            Assert.Contains(titles, t => t == "تنبيهات إسناد العملاء");
        }

        [Fact]
        public void Layout_MovementsInterleavedByDateWithRunningBalance()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            var ledger = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "دفتر الحركات");
            // الافتتاحي يتصدر الدفتر
            Assert.Equal(ReportRowKind.Reconciliation, ledger.Rows[0].Kind);
            Assert.Equal(500m, ledger.Rows[0].Cells[6].Number);

            // الحركات متداخلة بالتاريخ: فاتورة 5، دفعة 10، فاتورة 20، دفعة 25
            var rows = ledger.Rows
                .Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(4, rows.Count);
            var dates = rows.Select(r => r.Cells[0].Date).ToList();
            Assert.Equal(dates.OrderBy(d => d).ToList(), dates);

            Assert.Equal("PI-EARLY", rows[0].Cells[2].Text);
            Assert.Equal(250m, rows[0].Cells[4].Number);          // مدين
            Assert.Equal(ReportValueKind.Empty, rows[0].Cells[5].Kind);
            Assert.Equal(750m, rows[0].Cells[6].Number);          // 500+250

            Assert.Equal(400m, rows[1].Cells[5].Number);          // دائن بين الفاتورتين
            Assert.Equal(ReportValueKind.Empty, rows[1].Cells[4].Kind);
            Assert.Equal(350m, rows[1].Cells[6].Number);          // 750−400

            Assert.Equal("PI-LATE", rows[2].Cells[2].Text);
            Assert.Equal(1000m, rows[2].Cells[4].Number);
            Assert.Equal(1350m, rows[2].Cells[6].Number);         // 350+1000

            Assert.Equal(100m, rows[3].Cells[5].Number);
            Assert.Equal(1250m, rows[3].Cells[6].Number);         // 1350−100 = النهائي

            // فاتورة العميل المباشرة ليست حركة في الدفتر
            Assert.DoesNotContain(rows, r => r.Cells[2].Text == "PI-DIRECT");

            // إجمالي ختامي واحد: خليتا المدين/الدائن فارغتان لصيغة SUM
            // حية في Excel، والمجاميع من الصفوف نفسها، والرصيد النهائي
            var total = ledger.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Contains("الإجمالي خلال الفترة والرصيد النهائي",
                total.Cells[1].Text);
            Assert.Equal(ReportValueKind.Empty, total.Cells[4].Kind);
            Assert.Equal(ReportValueKind.Empty, total.Cells[5].Kind);
            Assert.Equal(1250m, ledger.SumDataRows(4));
            Assert.Equal(500m, ledger.SumDataRows(5));
            Assert.Equal(1250m, total.Cells[6].Number);
        }

        [Fact]
        public void Layout_SameDayInvoiceBeforePayment()
        {
            var invoice = Invoice(1, "PI-SAME", day: 10, total: 300m);
            var document = SupplierStatementReportBuilder.Build(Snapshot(
                opening: 0m,
                new List<PurchaseInvoice> { invoice },
                new List<SupplierPayment> { Payment(11, day: 10, amount: 300m) }));

            var ledger = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "دفتر الحركات");
            var rows = ledger.Rows
                .Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal("PI-SAME", rows[0].Cells[2].Text); // الفاتورة أولًا
            Assert.Equal(300m, rows[0].Cells[6].Number);
            Assert.Equal(0m, rows[1].Cells[6].Number);      // ثم الدفعة تُصفِّر
        }

        [Fact]
        public void Layout_FinalBalanceEquationAndValuesUnchanged()
        {
            var (invoices, payments) = InterleavedScenario();
            const decimal opening = 500m;
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening, invoices, payments));

            // المعادلات نفسها قبل تغيير الشكل وبعده: مدين فواتير
            // المكتب فقط، دائن الدفعات العادية، نهائي المعادلة.
            decimal debit = invoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office)
                .Sum(pi => pi.TotalAmount);
            decimal credit = payments
                .Where(sp => sp.PurchaseInvoice == null
                             || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                .Sum(sp => sp.Amount);
            decimal final = opening + debit - credit;
            Assert.Equal(1250m, debit);
            Assert.Equal(500m, credit);
            Assert.Equal(1250m, final);

            var summary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الحساب");
            Assert.Equal(
                new decimal?[] { opening, debit, credit, final, 700m, 700m, 0m },
                summary.Metrics.Select(m => m.Value.Number).ToArray());
            Assert.Equal(
                summary.Metrics[0].Value.Number
                    + summary.Metrics[1].Value.Number
                    - summary.Metrics[2].Value.Number,
                summary.Metrics[3].Value.Number);
            // لا قسم رصيد نهائي منفصل بعد اليوم؛ الملخص والدفتر يكفيان
            Assert.DoesNotContain(document.Sections.OfType<SummarySection>(),
                s => s.Title == "الرصيد النهائي");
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

            // تحذير الإسناد حاضر، والدفعة محسوبة مرة واحدة في الدفتر
            // على عميل الفاتورة مع تنبيه في خانة العميل
            var warnings = document.Sections.OfType<TextSection>()
                .Single(s => s.Title == "تنبيهات إسناد العملاء");
            Assert.Contains("pay-11", warnings.Paragraphs.Single());
            Assert.Contains(ClientB.OwnerName, warnings.Paragraphs.Single());
            var ledger = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "دفتر الحركات");
            Assert.Contains(ledger.Rows
                    .Where(r => r.Kind == ReportRowKind.Data),
                r => (r.Cells[3].Text ?? string.Empty).Contains("تنبيه"));
        }

        [Fact]
        public void Layout_EmptyPeriodExplicitLedgerAndZeroSummary()
        {
            var document = SupplierStatementReportBuilder.Build(Snapshot(
                opening: 0m,
                new List<PurchaseInvoice>(),
                new List<SupplierPayment>()));

            Assert.Empty(document.Validate());

            var ledger = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "دفتر الحركات");
            Assert.Empty(ledger.Rows);
            Assert.Contains("لا توجد حركات", ledger.EmptyText);

            var summary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الحساب");
            Assert.All(summary.Metrics, m => Assert.Equal(0m, m.Value.Number));
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("عدد صفوف دفتر الحركات: 0"));
        }

        [Fact]
        public void Layout_PaymentsOnlyNegativeFinalAndOpeningCarried()
        {
            // افتتاحي سالب (دفعات سابقة أكبر) ودفعة فترة بلا فواتير:
            // النهائي = −200 + 0 − 300 = −500 كما في المنطق السابق.
            var document = SupplierStatementReportBuilder.Build(Snapshot(
                opening: -200m,
                new List<PurchaseInvoice>(),
                new List<SupplierPayment> { Payment(21, day: 8, amount: 300m) }));

            Assert.Empty(document.Validate());

            var ledger = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "دفتر الحركات");
            Assert.Equal(-200m, ledger.Rows[0].Cells[6].Number); // الافتتاحي
            var paymentRow = ledger.Rows
                .Single(r => r.Kind == ReportRowKind.Data);
            Assert.Equal(300m, paymentRow.Cells[5].Number);
            Assert.Equal(-500m, paymentRow.Cells[6].Number);
            var total = ledger.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(0m, ledger.SumDataRows(4));
            Assert.Equal(300m, ledger.SumDataRows(5));
            Assert.Equal(-500m, total.Cells[6].Number);

            var summary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الحساب");
            Assert.Equal(
                new decimal?[] { -200m, 0m, 300m, -500m },
                summary.Metrics.Select(m => m.Value.Number).ToArray());
        }

        [Fact]
        public void Layout_HtmlOrderMatchesInterleavedLedger()
        {
            var (invoices, payments) = InterleavedScenario();
            var document = SupplierStatementReportBuilder.Build(
                Snapshot(opening: 500m, invoices, payments));

            // HTML/PDF/Excel/CSV ومعاينة الطباعة كلها من المستند نفسه،
            // فترتيب العناوين في HTML شاهد على ترتيب باقي الصيغ.
            var html = new HtmlReportWriter().BuildHtml(document);
            int ledgerAt = html.IndexOf("دفتر الحركات", StringComparison.Ordinal);
            int itemsAt = html.IndexOf("PI-LATE", StringComparison.Ordinal);
            Assert.True(ledgerAt >= 0 && itemsAt > ledgerAt,
                $"ترتيب HTML: دفتر {ledgerAt}، بنود {itemsAt}");
            Assert.Contains("الإجمالي خلال الفترة والرصيد النهائي", html);
            Assert.Contains("عدد صفوف دفتر الحركات: 4", html);
            Assert.DoesNotContain("الفواتير المستحقة", html);
        }

        // ---------- خانة اختيار المورد/العميل: الاسم ظاهر ----------

        private static string? FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "Supplier Account Statement Page XAML.xaml"))
                    && File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            return null;
        }

        [Fact]
        public void Page_EditableCombosHaveTextBoxSoSelectedNameShows()
        {
            string? root = FindRepoRoot();
            Assert.True(root != null, "لم يُعثر على جذر المشروع من مجلد الاختبارات");
            string xaml = File.ReadAllText(Path.Combine(root!,
                "Supplier Account Statement Page XAML.xaml"));

            // قالب ComboBoxStyle العام في App.xaml يتضمن
            // PART_EditableTextBox بلون داكن (كان إصلاحًا محليًا في
            // الصفحة ثم عُمّم مركزيًا)، والخانتان تستعملان النمط
            // العام مع مسار نص صريح، ولا نمط محلي مكرر.
            string appXaml = File.ReadAllText(Path.Combine(root!,
                "App.xaml"));
            Assert.Contains("x:Key=\"ComboBoxStyle\"", appXaml);
            Assert.Contains("x:Name=\"PART_EditableTextBox\"", appXaml);
            Assert.Contains("Foreground=\"{TemplateBinding Foreground}\"", appXaml);
            Assert.Contains("Property=\"IsEditable\" Value=\"True\"", appXaml);
            Assert.DoesNotContain("EditableComboBoxStyle", xaml);
            Assert.Equal(2, xaml.Split(
                "Style=\"{StaticResource ComboBoxStyle}\"").Length - 1);
            Assert.Contains("TextSearch.TextPath=\"Name\"", xaml);
            Assert.Contains("TextSearch.TextPath=\"DisplayName\"", xaml);
            // استعادة اسم المطبق عند مغادرة الخانة/إغلاق القائمة:
            // لم تعد منطقًا محليًا في الصفحة، بل سلوك
            // SearchableComboBox الموحد (بند 12) المفعَّل على
            // الخانتين — تثبيت المختار أو استعادة المطبق وكتابة
            // اسمه ظاهرًا في الخانة عند الإغلاق/المغادرة.
            Assert.Equal(2, xaml.Split(
                "controls:SearchableComboBox.IsSearchable=\"True\"").Length - 1);
            string control = File.ReadAllText(Path.Combine(root!,
                "Controls", "SearchableComboBox.cs"));
            Assert.Contains("combo.DropDownClosed += OnDropDownClosed", control);
            Assert.Contains("combo.LostKeyboardFocus += OnLostKeyboardFocus", control);
            Assert.Contains(
                "Commit(combo, state, state.Picked ? state.Pending : state.Committed)",
                control);
            Assert.Contains(
                "combo.Text = DisplayText(combo, resolved)", control);
        }

        [Fact]
        public void Page_PreviousShapeKeptBackButtonGoneBalanceColumnWide()
        {
            string? root = FindRepoRoot();
            Assert.True(root != null, "لم يُعثر على جذر المشروع من مجلد الاختبارات");
            string xaml = File.ReadAllText(Path.Combine(root!,
                "Supplier Account Statement Page XAML.xaml"));
            string code = File.ReadAllText(Path.Combine(root!,
                "Supplier Account Statement Page XAML.xaml.cs"));

            // لا صفوف أقسام/إجماليات داخل حركات الشاشة
            Assert.DoesNotContain("SectionHeader", xaml);
            Assert.DoesNotContain("SectionTotal", xaml);
            Assert.DoesNotContain("\"SectionHeader\"", code);
            Assert.DoesNotContain("\"SectionTotal\"", code);
            // إصلاحا v02.14.03 الباقيان: لا زر رجوع للتقارير،
            // وعمود رصيد واسع لا يُقص
            Assert.DoesNotContain("رجوع لمركز التقارير", xaml);
            Assert.Contains("Header=\"الرصيد\"", xaml);
            Assert.Contains("Width=\"190\" MinWidth=\"175\"", xaml);
        }
    }
}
