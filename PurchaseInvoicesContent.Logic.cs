// PurchaseInvoicesContent.Logic.cs
// الأنواع الشقيقة النقية لصفحة فواتير الشراء منقولة حرفيًا من
// ذيل PurchaseInvoicesContent.xaml.cs بلا أي تغيير في الكود
// أو الأسماء أو فضاء الأسماء: قرار الربط الخلفي لعقد النسبة/
// مشروع الموقع، منطق «مدفوعة» وتاريخ الاعتماد، وباني مستند
// فاتورة الشراء الواحدة. بقيت في فضاء أسماء الصفحة نفسه حتى
// لا تنكسر مراجع الاختبارات والنماذج القائمة لها بأسمائها
// غير المؤهلة؛ وبقية منطق الصفحة النقي في
// Services/PurchaseInvoicesPageLogic.cs.
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    /// <summary>قرار الربط الخلفي لعقد النسبة/مشروع الموقع.</summary>
    internal enum AutoLinkDecision
    {
        /// <summary>رابط قائم يخص العميل الحالي: يبقى كما هو.</summary>
        KeepExisting,
        /// <summary>مرشح وحيد: يُربط تلقائيًا.</summary>
        Assign,
        /// <summary>أكثر من مرشح: يُسأل المستخدم بحوار اختيار.</summary>
        NeedChoice,
        /// <summary>لا مرشح: لا ربط (وأي رابط لا يخص العميل يُلغى بملاحظة).</summary>
        None
    }

    internal readonly record struct AutoLinkResult(AutoLinkDecision Decision, int? Id);

    /// <summary>
    /// منطق صفحة المشتريات النقي (بلا واجهة ولا قاعدة) لاختباره مباشرة:
    /// «مدفوعة» المحسوبة، تاريخ الاعتماد = تاريخ الفاتورة، وقرار
    /// الربط الخلفي وحيد/متعدد/منعدم.
    /// </summary>
    internal static class PurchaseInvoicePageLogic
    {
        /// <summary>
        /// مدفوعة للعرض: مجموع دفعات الموردين المرتبطة &gt;= الإجمالي
        /// والإجمالي &gt; 0. فاتورة «العميل دفع مباشرة» مسددة بتعريف
        /// حالتها حتى لو لم تُعتمد بعد (الاعتماد لاستحقاق الأتعاب لا
        /// لوقوع الدفع، ولا دفعات مكتب لها أصلًا)؛ و«سيدفع مباشرة»
        /// غير مدفوعة ما لم تغطها دفعات مرتبطة فعلًا. لا اعتماد على
        /// IsPaid اليدوي هنا إطلاقًا.
        /// </summary>
        public static bool ComputeIsPaid(
            PurchaseInvoicePayer payer, decimal totalAmount, decimal linkedPaymentsSum)
        {
            if (totalAmount <= 0m) return false;
            if (payer == PurchaseInvoicePayer.ClientDirectPaid) return true;
            return linkedPaymentsSum >= totalAmount;
        }

        /// <summary>
        /// تاريخ الاعتماد المحفوظ: تاريخ الفاتورة نفسه إن اعتُمدت،
        /// وnull إن لم تُعتمد. لا خانة اعتماد في الشاشة.
        /// </summary>
        public static DateTime? NormalizeApprovedAt(bool isApproved, DateTime invoiceDate)
            => isApproved ? invoiceDate : null;

        /// <summary>
        /// قرار ربط عقد/مشروع: رابط قائم يخص العميل الحالي يُحفظ كما
        /// هو مهما تعددت المرشحات (لا فكّ صامت لروابط قديمة)؛ بلا
        /// رابط صالح: وحيد يُربط، متعدد يُسأل، منعدم لا ربط.
        /// </summary>
        public static AutoLinkResult ResolveAutoLink(
            int? existingId, bool existingBelongsToClient,
            IReadOnlyCollection<int> candidateIds)
        {
            if (existingId.HasValue && existingBelongsToClient)
                return new AutoLinkResult(AutoLinkDecision.KeepExisting, existingId);
            return candidateIds.Count switch
            {
                0 => new AutoLinkResult(AutoLinkDecision.None, null),
                1 => new AutoLinkResult(AutoLinkDecision.Assign, candidateIds.First()),
                _ => new AutoLinkResult(AutoLinkDecision.NeedChoice, null)
            };
        }
    }

    /// <summary>
    /// بناء مستند فاتورة شراء واحدة لنواة التصدير الموحدة: الترويسة
    /// عنوان فقط (مع تاريخ الإصدار/المستخدم وسطر تواصل المكتب)،
    /// وبيانات الفاتورة مرة واحدة في جدول «بيانات الفاتورة» — لا
    /// تكرار جهة/فترة/فلاتر فوق الجدول في الطباعة والتصدير معًا
    /// (نفس المستند). بنود كاملة، مجموع فرعي بصيغة SUM حية في
    /// Excel، وسطر تسوية صريح إن اختلف مجموع البنود عن إجمالي الفاتورة
    /// (خصم/ضريبة/فرق) فلا يُخفى الفرق أبدًا، وحالة دفع من الدفعات
    /// المرتبطة فعليًا إن عُرفت وإلا من IsPaid.
    /// </summary>
    internal static class PurchaseInvoiceReportBuilder
    {
        /// <summary>إجمالي البند الفعلي: كمية×سعر إن وُجدا، وإلا الإجمالي المحفوظ.</summary>
        public static decimal EffectiveLineTotal(PurchaseInvoiceItem item)
            => item.Quantity.HasValue && item.UnitPrice.HasValue
                ? item.Quantity.Value * item.UnitPrice.Value
                : item.LineTotal;

        private static bool IsEmptyItem(PurchaseInvoiceItem item)
            => string.IsNullOrWhiteSpace(item.GeneralItem)
               && string.IsNullOrWhiteSpace(item.ItemDescription)
               && string.IsNullOrWhiteSpace(item.Unit)
               && !item.Quantity.HasValue && !item.UnitPrice.HasValue
               && item.LineTotal == 0m
               && string.IsNullOrWhiteSpace(item.Notes);

        public static string PaymentStatusText(PurchaseInvoice invoice, decimal? paidAmount)
        {
            string status;
            if (invoice.Payer == PurchaseInvoicePayer.ClientDirectPaid && invoice.TotalAmount > 0)
            {
                // مسددة بتعريف حالتها؛ لا دفعات مكتب مرتبطة بها أصلًا.
                status = "مدفوعة بالكامل (دفعها العميل مباشرة)";
            }
            else if (paidAmount.HasValue)
            {
                if (invoice.TotalAmount > 0 && paidAmount.Value >= invoice.TotalAmount)
                    status = "مدفوعة بالكامل";
                else if (paidAmount.Value > 0)
                    status = "مدفوعة جزئيًا";
                else
                    status = invoice.IsPaid ? "مدفوعة بالكامل (بلا دفعات مرتبطة)" : "غير مسددة";
            }
            else
            {
                status = invoice.IsPaid ? "مدفوعة بالكامل" : "غير مسددة";
            }
            if (invoice.IsDelayed && !status.StartsWith("مدفوعة بالكامل"))
                status += " — متأخرة أكثر من 30 يومًا";
            return status;
        }

        public static ReportDocument Build(
            PurchaseInvoice invoice, string? supplierName, string? clientName,
            decimal? paidAmount, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null,
            bool hasUnsavedChanges = false)
        {
            var items = (invoice.Items ?? new List<PurchaseInvoiceItem>())
                .Where(i => !IsEmptyItem(i)).ToList();
            decimal itemsSubtotal = items.Sum(EffectiveLineTotal);
            decimal reconciliation = invoice.TotalAmount - itemsSubtotal;
            bool hasReconciliation = Math.Abs(reconciliation) > 0.005m;
            string paymentStatus = PaymentStatusText(invoice, paidAmount);

            // لا أسطر بيانات في الترويسة: كلها في جدول «بيانات
            // الفاتورة» أدناه مرة واحدة. الاستثناء الوحيد تنبيه
            // التعديلات غير المحفوظة — معلومة غير مكررة يجب أن
            // تبقى ظاهرة أعلى المستند لا مدفونة في الملاحظات.
            var filters = new List<string>();
            if (hasUnsavedChanges)
                filters.Add("تنبيه: هذا الملف يعكس بيانات الشاشة وقت التصدير، وقد يشمل تعديلات غير محفوظة.");

            var metrics = new List<SummaryMetric>
            {
                new("رقم الفاتورة", ReportValue.FromText(invoice.InvoiceNumber)),
                new("تاريخ الفاتورة", ReportValue.FromDate(invoice.InvoiceDate)),
                new("المورد", ReportValue.FromText(supplierName)),
                new("العميل/المشروع", ReportValue.FromText(clientName)),
                new("حالة الدفع", ReportValue.FromText(paymentStatus)),
                // كانت في أسطر الترويسة فقط؛ تنتقل للجدول حتى لا
                // تُحذف معلومة غير مكررة مع إزالة التكرار.
                new("عدد البنود", ReportValue.FromNumber(items.Count)),
                new("مجموع البنود", ReportValue.FromMoney(itemsSubtotal)),
            };
            if (hasReconciliation)
                metrics.Add(new SummaryMetric(
                    "تسوية (إجمالي الفاتورة − مجموع البنود)",
                    ReportValue.FromMoney(reconciliation)));
            if (paidAmount.HasValue)
            {
                metrics.Add(new SummaryMetric("المدفوع من دفعات مرتبطة",
                    ReportValue.FromMoney(paidAmount.Value)));
                metrics.Add(new SummaryMetric("المتبقي",
                    ReportValue.FromMoney(Math.Max(0m, invoice.TotalAmount - paidAmount.Value))));
            }
            metrics.Add(new SummaryMetric("إجمالي الفاتورة",
                ReportValue.FromMoney(invoice.TotalAmount), SummaryEmphasis.Total));

            var table = new TableSection
            {
                Title = "بنود الفاتورة",
                SheetName = "فاتورة الشراء",
                EmptyText = "لا توجد بنود مسجلة في هذه الفاتورة — يظهر إجماليها كما هو مسجل دون تفاصيل بنود.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("generalItem", "البند العام", ReportValueKind.Text, 24),
                    new("description", "الوصف", ReportValueKind.Text, 40),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("quantity", "الكمية", ReportValueKind.Quantity, 14),
                    new("unitPrice", "سعر الوحدة", ReportValueKind.Money, 16),
                    new("lineTotal", "إجمالي البند", ReportValueKind.Money, 18, isSummable: true),
                    new("notes", "ملاحظات", ReportValueKind.Text, 26),
                }
            };
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(item.GeneralItem),
                    ReportValue.FromText(item.ItemDescription),
                    ReportValue.FromText(item.Unit),
                    item.Quantity.HasValue
                        ? ReportValue.FromQuantity(item.Quantity.Value) : ReportValue.Empty,
                    item.UnitPrice.HasValue
                        ? ReportValue.FromMoney(item.UnitPrice.Value) : ReportValue.Empty,
                    ReportValue.FromMoney(EffectiveLineTotal(item)),
                    ReportValue.FromText(item.Notes)));
            }
            if (items.Count > 0)
            {
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("مجموع البنود"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, // SUM حية في Excel
                    ReportValue.Empty));
                if (hasReconciliation)
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية: فرق إجمالي الفاتورة عن مجموع البنود (خصم/ضريبة/فرق مسجل)"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(reconciliation),
                        ReportValue.Empty));
                // الإجمالي قيمة صريحة: مجموع البنود + التسوية = إجمالي الفاتورة
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("إجمالي الفاتورة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(invoice.TotalAmount),
                    ReportValue.Empty));
            }
            else
            {
                table.Rows.Add(ReportRow.Note(
                    "لا توجد بنود مسجلة في هذه الفاتورة — الإجمالي التالي كما هو مسجل في الفاتورة دون تفاصيل بنود."));
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("إجمالي الفاتورة (بلا بنود)"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(invoice.TotalAmount),
                    ReportValue.Empty));
            }

            var sections = new List<ReportSection>
            {
                new SummarySection
                {
                    Title = "بيانات الفاتورة", SheetName = "فاتورة الشراء",
                    Metrics = metrics
                },
                table
            };
            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(invoice.Notes))
                notes.Add("ملاحظات الفاتورة: " + invoice.Notes.Trim());
            if (!string.IsNullOrWhiteSpace(invoice.AttachmentFilename))
                notes.Add($"يوجد مرفق مسجل للفاتورة: {invoice.AttachmentFilename} (المرفق نفسه لا يُضمَّن في هذا التصدير).");
            if (notes.Count > 0)
                sections.Add(new TextSection
                {
                    Title = "ملاحظات", SheetName = "فاتورة الشراء",
                    Paragraphs = notes
                });

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "فاتورة_شراء",
                    Title = $"فاتورة شراء {invoice.InvoiceNumber}",
                    // EntityName/PeriodText تُرسمان سطرَي «الجهة/الفترة»
                    // في كل المخرجات وتكرران جدول البيانات، فلا
                    // تُعبَّآن. EntityCode وحده لا يُرسم في أي كاتب
                    // (يُعرض ملحقًا باسم الجهة فقط) ويبقى مرجعًا
                    // لسياق التدقيق. تاريخ الإصدار/المستخدم يبقيان
                    // في الترويسة لأنهما ليسا في الجدول.
                    EntityCode = invoice.InvoiceNumber,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = sections
            };
        }
    }
}
