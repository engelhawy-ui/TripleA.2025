using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// بند مستخلص مقاول واحد = فاتورة من فواتير المقاول الظاهرة في
    /// كشف حساب المورد (بنفس فلتر الفترة والعميل/المشروع المطبق في
    /// الكشف). البند على مستوى الفاتورة لا على مستوى بند داخلها لأن
    /// دفعات الموردين مرتبطة بالفاتورة (PurchaseInvoiceId) لا ببند
    /// بعينه، فالمدفوع/المتبقي لكل فاتورة محسوب من بيانات قائمة بلا
    /// توزيع مخترع لدفعة على بنود داخلية؛ وتفاصيل بنود الفاتورة
    /// نفسها تظهر داخل المستخلص تحت كل فاتورة مختارة.
    /// </summary>
    public sealed class SupplierExtractLine : INotifyPropertyChanged
    {
        private bool _isSelected = true;

        public SupplierExtractLine(PurchaseInvoice invoice, decimal paid)
        {
            Invoice = invoice ?? throw new ArgumentNullException(nameof(invoice));
            Paid = paid;
        }

        public PurchaseInvoice Invoice { get; }

        /// <summary>قيمة البند = إجمالي الفاتورة المعتمد كما هو.</summary>
        public decimal Value => Invoice.TotalAmount;

        /// <summary>
        /// المدفوع من البند: للمكتب مجموع دفعات الموردين المرتبطة
        /// بالفاتورة حتى تاريخ الإصدار؛ وللفاتورة التي دفعها العميل
        /// مباشرة قيمتها كاملة، وللمستحقة على العميل صفر.
        /// </summary>
        public decimal Paid { get; }

        /// <summary>المتبقي = القيمة − المدفوع (سالب عند الدفع الزائد، يُعرض كما هو).</summary>
        public decimal Remaining => Value - Paid;

        /// <summary>اختيار البند في نافذة المستخلص؛ الافتراضي محدد حتى يكون الإصدار بأقل مدخلات.</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public DateTime Date => Invoice.InvoiceDate;

        public string InvoiceNumber =>
            string.IsNullOrWhiteSpace(Invoice.InvoiceNumber)
                ? "غير محدد"
                : Invoice.InvoiceNumber;

        /// <summary>اسم عرض العميل/المشروع بالقطعة كما في قوائم البرنامج.</summary>
        public string ClientName =>
            Invoice.Client?.DisplayName ?? "غير محدد";

        /// <summary>بيان البند: بنود الفاتورة المسجلة، وإلا ملاحظاتها.</summary>
        public string Description
        {
            get
            {
                var items = Invoice.Items?
                    .Select(item => item.ItemDescription)
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .ToList() ?? new List<string>();
                if (items.Count > 0)
                    return string.Join("، ", items);
                return string.IsNullOrWhiteSpace(Invoice.Notes)
                    ? "بلا بنود مسجلة"
                    : Invoice.Notes.Trim();
            }
        }

        public string StatusText => Invoice.Payer switch
        {
            PurchaseInvoicePayer.ClientDirectPaid => "مسددة من العميل مباشرة",
            PurchaseInvoicePayer.ClientDirectPayable => "مستحقة على العميل للمورد",
            _ when Paid > Value && Value > 0 => "مسددة (دفع زائد)",
            _ when Remaining <= 0 && Value > 0 => "مسددة",
            _ when Paid > 0 => "مسددة جزئيًا",
            _ => "غير مسددة"
        };

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>إجماليات بنود مستخلص مختارة.</summary>
    public sealed record SupplierExtractTotals(
        int Count, decimal Value, decimal Paid, decimal Remaining);

    /// <summary>
    /// منطق مستخلص المقاول النقي (بلا قاعدة بيانات ولا واجهة حتى
    /// يُختبر ببيانات اصطناعية): حساب المدفوع/المتبقي لكل فاتورة
    /// ظاهرة في الكشف، وإجماليات المحدد، وبناء مستند المستخلص
    /// لنواة التصدير/الطباعة القائمة. المستخلص مستند عرض/اعتماد
    /// فقط: لا يغيّر أي بيانات مالية ولا يرحّل قيودًا، ولا يوجد في
    /// البرنامج نموذج مستخلصات محفوظ يفرض غير ذلك.
    /// </summary>
    public static class SupplierExtractLogic
    {
        /// <summary>
        /// بناء بنود المستخلص من فواتير الكشف الظاهرة ودفعات المورد.
        /// الفترة والعميل/المشروع حدّدا الفواتير قبل الوصول هنا؛
        /// والمدفوع كل الدفعات المرتبطة بالفاتورة حتى تاريخ الإصدار
        /// (الفترة تحدد البنود الظاهرة فقط، فلا يظهر متبقٍّ أكبر من
        /// الحقيقي لمجرد أن دفعة وقعت خارج الفترة). الدفعات غير
        /// المرتبطة بفاتورة لا تُوزَّع على البنود.
        /// </summary>
        public static List<SupplierExtractLine> BuildLines(
            IEnumerable<PurchaseInvoice> visibleInvoices,
            IEnumerable<SupplierPayment> supplierPayments)
        {
            ArgumentNullException.ThrowIfNull(visibleInvoices);
            ArgumentNullException.ThrowIfNull(supplierPayments);

            var paidByInvoiceId = supplierPayments
                .Where(payment => payment.PurchaseInvoiceId.HasValue)
                .GroupBy(payment => payment.PurchaseInvoiceId!.Value)
                .ToDictionary(
                    group => group.Key,
                    group => group.Sum(payment => payment.Amount));

            return visibleInvoices
                .OrderBy(invoice => invoice.InvoiceDate)
                .ThenBy(invoice => invoice.ID)
                .Select(invoice => new SupplierExtractLine(
                    invoice,
                    PaidFor(invoice, paidByInvoiceId)))
                .ToList();
        }

        private static decimal PaidFor(
            PurchaseInvoice invoice,
            IReadOnlyDictionary<int, decimal> paidByInvoiceId)
            => invoice.Payer switch
            {
                // دفعها العميل مباشرة: مسددة بتعريف حالتها، ولا دفعة
                // مورد لها بالتصميم (أي دفعة مرتبطة بها تنبيه في
                // الكشف لا مدفوع مكتب).
                PurchaseInvoicePayer.ClientDirectPaid => invoice.TotalAmount,
                PurchaseInvoicePayer.ClientDirectPayable => 0m,
                _ => paidByInvoiceId.TryGetValue(invoice.ID, out decimal paid)
                    ? paid
                    : 0m
            };

        /// <summary>تحديد الكل/إلغاء التحديد لبنود نافذة الاختيار.</summary>
        public static void SetAllSelected(
            IEnumerable<SupplierExtractLine> lines, bool selected)
        {
            ArgumentNullException.ThrowIfNull(lines);
            foreach (var line in lines)
                line.IsSelected = selected;
        }

        /// <summary>إجماليات البنود المحددة فقط.</summary>
        public static SupplierExtractTotals Totals(
            IEnumerable<SupplierExtractLine> lines)
        {
            ArgumentNullException.ThrowIfNull(lines);
            var selected = lines.Where(line => line.IsSelected).ToList();
            return new SupplierExtractTotals(
                selected.Count,
                selected.Sum(line => line.Value),
                selected.Sum(line => line.Paid),
                selected.Sum(line => line.Remaining));
        }

        /// <summary>
        /// بناء مستند المستخلص من البنود المحددة: ترويسة باسم
        /// المقاول والعميل/المشروع والفترة وتاريخ الإصدار، وملخص
        /// إجماليات، وجدول بنود (قيمة/مدفوع/متبقٍّ لكل بند)،
        /// وتفاصيل بنود كل فاتورة مختارة، وسطر اعتماد. يُطبع
        /// ويُصدَّر بمسارات النواة القائمة نفسها.
        /// </summary>
        public static ReportDocument BuildDocument(
            string officeName,
            string? logoPath,
            string supplierName,
            string? clientFilterName,
            DateTime? fromDate,
            DateTime? toDate,
            IReadOnlyList<SupplierExtractLine> selectedLines,
            DateTime issuedAt,
            string? userName)
        {
            ArgumentNullException.ThrowIfNull(selectedLines);
            if (selectedLines.Count == 0)
                throw new InvalidOperationException(
                    "اختر بندًا واحدًا على الأقل لإصدار المستخلص.");

            // الباني يستلم المختار فقط، فإجمالياته على كل الممرَّر
            // مباشرة بلا اعتماد على حالة اختيار النافذة.
            decimal totalValue = selectedLines.Sum(line => line.Value);
            decimal totalPaid = selectedLines.Sum(line => line.Paid);
            decimal totalRemaining = selectedLines.Sum(line => line.Remaining);

            var officeLines = selectedLines
                .Where(line => line.Invoice.Payer == PurchaseInvoicePayer.Office)
                .ToList();
            var clientDirectLines = selectedLines
                .Where(line => line.Invoice.Payer != PurchaseInvoicePayer.Office)
                .ToList();

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = $"مستخلص مقاول - {selectedLines.Count} بند",
                    Title = "مستخلص مقاول",
                    EntityName = supplierName,
                    PeriodText =
                        SupplierStatementReportBuilder.PeriodText(fromDate, toDate),
                    AppliedFilters = new List<string>
                    {
                        $"العميل/المشروع: {clientFilterName ?? "كل العملاء"}",
                        $"عدد بنود المستخلص: {selectedLines.Count}",
                        "المدفوع منه: دفعات الموردين المرتبطة بالفاتورة حتى " +
                        "تاريخ الإصدار؛ الفترة تحدد البنود الظاهرة فقط، " +
                        "والدفعات غير المرتبطة بفاتورة لا تُوزَّع على البنود",
                        "مستند عرض/اعتماد فقط: لا يغيّر أي بيانات مالية " +
                        "ولا يرحّل قيودًا جديدة"
                    },
                    IssuedAt = issuedAt,
                    UserName = userName
                }
            };

            var metrics = new List<SummaryMetric>
            {
                new("عدد بنود المستخلص",
                    ReportValue.FromNumber(selectedLines.Count)),
                new("إجمالي قيمة البنود",
                    ReportValue.FromMoney(totalValue), SummaryEmphasis.Expense),
                new("إجمالي المدفوع منها",
                    ReportValue.FromMoney(totalPaid), SummaryEmphasis.Income),
                new("إجمالي المتبقي",
                    ReportValue.FromMoney(totalRemaining), SummaryEmphasis.Total)
            };
            if (clientDirectLines.Count > 0)
            {
                // فصل ما على المكتب عمّا دفعه/سيدفعه العميل مباشرة
                // حتى لا يُقرأ إجمالي المستخلص كله مديونية مكتب.
                metrics.Add(new SummaryMetric(
                    "منها فواتير مكتب: قيمة / مدفوع / متبقٍّ",
                    ReportValue.FromText(
                        $"{officeLines.Sum(l => l.Value):N2} / " +
                        $"{officeLines.Sum(l => l.Paid):N2} / " +
                        $"{officeLines.Sum(l => l.Remaining):N2} ج.م")));
                metrics.Add(new SummaryMetric(
                    "منها دفعها/سيدفعها العميل مباشرة: قيمة / مدفوع / متبقٍّ",
                    ReportValue.FromText(
                        $"{clientDirectLines.Sum(l => l.Value):N2} / " +
                        $"{clientDirectLines.Sum(l => l.Paid):N2} / " +
                        $"{clientDirectLines.Sum(l => l.Remaining):N2} ج.م")));
            }
            document.Sections.Add(new SummarySection
            {
                Title = "إجماليات المستخلص",
                SheetName = "المستخلص",
                Metrics = metrics
            });

            var table = new TableSection
            {
                Title = "بنود المستخلص",
                SheetName = "المستخلص",
                EmptyText = "لا توجد بنود مختارة في هذا المستخلص.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("invoice", "رقم الفاتورة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("desc", "البند/البيان", ReportValueKind.Text, 34),
                    new("client", "العميل/المشروع", ReportValueKind.Text, 26),
                    new("status", "حالة السداد", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("value", "قيمة البند", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("paid", "المدفوع منه", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("remaining", "المتبقي", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var line in selectedLines
                         .OrderBy(l => l.Date).ThenBy(l => l.Invoice.ID))
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(line.Date),
                    ReportValue.FromText(line.InvoiceNumber),
                    ReportValue.FromText(line.Description),
                    ReportValue.FromText(line.ClientName),
                    ReportValue.FromText(line.StatusText),
                    ReportValue.FromMoney(line.Value),
                    ReportValue.FromMoney(line.Paid),
                    ReportValue.FromMoney(line.Remaining)));
            }
            // خلايا المال القابلة للجمع فارغة ليبني Excel صيغة SUM
            // حية على صفوف البنود، وباقي الصيغ تعرض مجموع الصفوف.
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.FromText("إجماليات المستخلص"),
                ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.Empty));
            document.Sections.Add(table);

            // تفاصيل بنود كل فاتورة مختارة بنفس قسم الكشف (مجموع
            // فرعي وتسوية صريحة عند اختلاف مجموع البنود عن إجمالي
            // الفاتورة المعتمد).
            foreach (var line in selectedLines
                         .OrderBy(l => l.Date).ThenBy(l => l.Invoice.ID))
            {
                document.Sections.Add(
                    SupplierStatementReportBuilder.BuildInvoiceGroup(line.Invoice));
            }

            document.Sections.Add(new TextSection
            {
                Title = "الاعتماد",
                SheetName = "المستخلص",
                Paragraphs = new List<string>
                {
                    "هذا المستخلص مستند عرض/اعتماد عن البنود المختارة " +
                    "أعلاه بقيمتها والمدفوع منها والمتبقي حتى تاريخ " +
                    "الإصدار، ولا يغيّر أي بيانات مالية قائمة ولا " +
                    "يرحّل قيودًا جديدة.",
                    "اعتماد المكتب: ............................    " +
                    "توقيع المقاول: ............................"
                }
            });

            return document;
        }
    }
}
