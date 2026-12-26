using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// مستند طباعة مستخلص مقاول BOQ (بند 8) من لقطات
    /// المستخلص المجمدة نفسها: بنود بسابق وتراكمي وفترة،
    /// وتسوية صريحة — إجمالي الفترة قبل الاحتجاز،
    /// والاحتجاز التزام منفصل بسجل إفراج لا خصم من قيمة
    /// فاتورة المستخلص المستقلة، واسترداد الدفعة
    /// والخصومات المفصلة، وصافي المستحق، والمربوط من
    /// دفعات قائمة ومتبقيه. مسودة تُعلَّم مسودة، والمعكوس
    /// يظهر إشعاره الدائن، والاعتماد الذاتي يظهر بسببه.
    /// وضع مضغوط رأسي قائم (CompactPortrait) بلا تنسيق جديد.
    /// </summary>
    public static class BoqCertificateReportBuilder
    {
        public static ReportDocument Build(
            BoqAgreementDetail detail,
            ProgressCertificate certificate,
            IReadOnlyList<CertificateLine> lines,
            IReadOnlyList<CertificateDeduction> deductions,
            string? officeName = null,
            IReadOnlyDictionary<int, string>? paymentNumbers = null)
        {
            var agreement = detail.Agreement;
            var summary = detail.Summary;
            var invoice = detail.Invoices.FirstOrDefault(i =>
                i.CertificateId == certificate.Id
                && i.Kind
                    == CertificateInvoiceKinds.CertificateInvoice);
            var creditNote = detail.Invoices.FirstOrDefault(i =>
                i.CertificateId == certificate.Id
                && i.Kind == CertificateInvoiceKinds.CreditNote);
            var certAllocations = detail.Allocations
                .Where(a => a.CertificateId == certificate.Id)
                .ToList();
            decimal certAllocated = certAllocations
                .Where(a => (a.Kind
                        == CertificatePaymentAllocationKinds.Reversal
                        ? a.ReversedKind : a.Kind)
                    == CertificatePaymentAllocationKinds
                        .CertificatePayment)
                .Sum(a => a.Amount);

            string stateLabel = certificate.State
                + (certificate.IsFinal ? " — ختامي" : string.Empty)
                + (certificate.IsSelfApproval
                    ? " — اعتماد ذاتي" : string.Empty);
            var document = new ReportDocument
            {
                CompactPortrait = true,
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    ReportType = "مستخلص_مقاول_BOQ",
                    Title = $"مستخلص أعمال رقم {certificate.Number}"
                        + (certificate.IsFinal ? " (ختامي)" : ""),
                    EntityName = detail.ProjectName,
                    EntityCode = detail.ProjectCode,
                    PeriodText = stateLabel,
                    IssuedAt = DateTime.Now,
                    AppliedFilters = new List<string>
                    {
                        "قياس تراكمي بجدول كميات: السابق مقفل من آخر معتمد والفترة مشتقة",
                        certificate.State
                            == ProgressCertificateStates.Draft
                            ? "مسودة غير معتمدة — لا التزام مالي بعد"
                            : "فاتورة مستخلص مستقلة بقيمة الفترة الإجمالية قبل الاحتجاز"
                    }
                }
            };

            var metrics = new List<SummaryMetric>
            {
                new("المشروع", ReportValue.FromText(
                    detail.ProjectName
                    + (detail.ProjectCode == null
                        ? "" : $" ({detail.ProjectCode})"))),
                new("المقاول", ReportValue.FromText(
                    detail.ContractorName)),
                new("الاتفاق", ReportValue.FromText(agreement.Title)),
                new("المرحلة", ReportValue.FromText(
                    detail.StageName ?? "المشروع كله")),
                new("الحالة", ReportValue.FromText(stateLabel)),
                new("تاريخ القياس", ReportValue.FromDate(
                    certificate.MeasurementDate)),
                new("من يدفع", ReportValue.FromText(
                    agreement.PaidBy == SiteExpensePaidBy.Office
                        ? "المكتب" : "العميل مباشرة")),
                new("قيمة الاتفاق (جدول الكميات)",
                    ReportValue.FromMoney(summary.ContractValue)),
                new("قيمة الأعمال التراكمية حتى هذا المستخلص",
                    ReportValue.FromMoney(
                        certificate.CumulativeGrossAmount)),
                new("قيمة أعمال الفترة (إجمالي قبل الاحتجاز)",
                    ReportValue.FromMoney(
                        certificate.GrossPeriodAmount),
                    SummaryEmphasis.Total),
                new($"احتجاز منفصل ({agreement.RetentionPercentage:0.####}%) — التزام لاحق بسجل إفراج",
                    ReportValue.FromMoney(
                        certificate.RetentionAmount)),
                new("استرداد دفعة مقدمة",
                    ReportValue.FromMoney(
                        certificate.AdvanceRecoveryAmount)),
                new("خصومات مفصلة",
                    ReportValue.FromMoney(
                        certificate.DeductionsAmount)),
                new("صافي مستحق الصرف الآن",
                    ReportValue.FromMoney(
                        certificate.NetPayableAmount),
                    SummaryEmphasis.Total),
                new("المحتجَز الباقي على الاتفاق كله",
                    ReportValue.FromMoney(
                        summary.RetentionHeldAmount)),
                new("مستحق الآن على الاتفاق (قبل الدفعات)",
                    ReportValue.FromMoney(
                        summary.PayableNowBeforePayments)),
                new("مسدد مربوط بدفعات قائمة على الاتفاق",
                    ReportValue.FromMoney(
                        summary.CertificatePaymentsAllocatedAmount)),
                new("متبقي المستحق الآن على الاتفاق",
                    ReportValue.FromMoney(
                        summary.RemainingPayableNowAmount),
                    SummaryEmphasis.Total),
                new("الدفعة المقدمة: متفق عليها / مدفوعة مربوطة / متبقي دفعها",
                    ReportValue.FromText(
                        $"{summary.AdvanceAmount:N2} / " +
                        $"{summary.AdvancePaidAmount:N2} / " +
                        $"{summary.AdvanceRemainingToPayAmount:N2} ج.م")),
                new("استُرد من الدفعة المقدمة حتى الآن",
                    ReportValue.FromMoney(
                        summary.AdvanceRecoveredAmount))
            };
            if (certificate.PeriodFrom.HasValue
                || certificate.PeriodTo.HasValue)
                metrics.Insert(6, new SummaryMetric("فترة الأعمال",
                    ReportValue.FromText(
                        $"{certificate.PeriodFrom:yyyy-MM-dd} إلى " +
                        $"{certificate.PeriodTo:yyyy-MM-dd}")));
            if (invoice != null)
                metrics.Add(new SummaryMetric(
                    "فاتورة المستخلص المستقلة",
                    ReportValue.FromText(
                        $"{invoice.DocumentNumber} — " +
                        $"{invoice.GrossAmount:N2} ج.م (إجمالي الفترة)")));
            if (creditNote != null)
                metrics.Add(new SummaryMetric("إشعار دائن (عكس)",
                    ReportValue.FromText(
                        $"{creditNote.DocumentNumber} — " +
                        $"{creditNote.GrossAmount:N2} ج.م — " +
                        (creditNote.Reason ?? ""))));
            if (certificate.ApprovedByUsername != null)
                metrics.Add(new SummaryMetric("اعتمد",
                    ReportValue.FromText(
                        certificate.ApprovedByUsername
                        + (certificate.IsSelfApproval
                            ? $" — اعتماد ذاتي: {certificate.SelfApprovalReason}"
                            : ""))));
            if (certificate.ReversedByUsername != null)
                metrics.Add(new SummaryMetric("عُكس بإشعار دائن",
                    ReportValue.FromText(
                        $"{certificate.ReversedByUsername} — " +
                        (certificate.ReversalReason ?? ""))));
            document.Sections.Add(new SummarySection
            {
                Title = "بيانات المستخلص وتسويته",
                Metrics = metrics
            });

            var table = new TableSection
            {
                Title = "بنود جدول الكميات — قياس تراكمي",
                EmptyText = "لا بنود في هذا المستخلص.",
                Columns = new List<ReportColumn>
                {
                    new("code", "الكود", ReportValueKind.Text, 8,
                        ReportAlignment.Center),
                    new("desc", "البيان", ReportValueKind.Text, 30),
                    new("unit", "الوحدة", ReportValueKind.Text, 8,
                        ReportAlignment.Center),
                    new("contractQty", "كمية العقد",
                        ReportValueKind.Quantity, 11,
                        ReportAlignment.Center),
                    new("price", "سعر الوحدة", ReportValueKind.Money,
                        12),
                    new("prevQty", "سابق كمية",
                        ReportValueKind.Quantity, 11,
                        ReportAlignment.Center),
                    new("cumQty", "تراكمي كمية",
                        ReportValueKind.Quantity, 11,
                        ReportAlignment.Center),
                    new("periodQty", "فترة كمية",
                        ReportValueKind.Quantity, 11,
                        ReportAlignment.Center),
                    new("prevAmt", "سابق قيمة", ReportValueKind.Money,
                        13, ReportAlignment.Right, true),
                    new("cumAmt", "تراكمي قيمة", ReportValueKind.Money,
                        13, ReportAlignment.Right, true),
                    new("periodAmt", "فترة قيمة", ReportValueKind.Money,
                        13, ReportAlignment.Right, true)
                }
            };
            foreach (var line in lines.OrderBy(l => l.SortOrder))
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(line.Code ?? "—"),
                    ReportValue.FromText(line.Description),
                    ReportValue.FromText(line.Unit ?? "—"),
                    ReportValue.FromQuantity(line.ContractQuantity),
                    ReportValue.FromMoney(line.UnitPrice),
                    ReportValue.FromQuantity(line.PreviousQuantity),
                    ReportValue.FromQuantity(line.CumulativeQuantity),
                    ReportValue.FromQuantity(line.PeriodQuantity),
                    ReportValue.FromMoney(line.PreviousAmount),
                    ReportValue.FromMoney(line.CumulativeAmount),
                    ReportValue.FromMoney(line.PeriodAmount)));
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty,
                ReportValue.FromText("الإجمالي"),
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty));
            document.Sections.Add(table);

            if (deductions.Count > 0)
            {
                var dedTable = new TableSection
                {
                    Title = "خصومات مفصلة بسبب ومستند",
                    Columns = new List<ReportColumn>
                    {
                        new("desc", "سبب الخصم",
                            ReportValueKind.Text, 44),
                        new("doc", "مرجع المستند",
                            ReportValueKind.Text, 24),
                        new("amount", "المبلغ", ReportValueKind.Money,
                            16, ReportAlignment.Right, true)
                    }
                };
                foreach (var d in deductions)
                    dedTable.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(d.Description),
                        ReportValue.FromText(
                            d.DocumentReference ?? "—"),
                        ReportValue.FromMoney(d.Amount)));
                dedTable.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("إجمالي الخصومات"),
                    ReportValue.Empty, ReportValue.Empty));
                document.Sections.Add(dedTable);
            }

            if (certAllocations.Count > 0)
            {
                var payTable = new TableSection
                {
                    Title = "دفعات مربوطة بهذا المستخلص",
                    Columns = new List<ReportColumn>
                    {
                        new("kind", "النوع", ReportValueKind.Text, 20),
                        new("payment", "دفعة المورد",
                            ReportValueKind.Text, 24),
                        new("date", "تاريخ الربط",
                            ReportValueKind.Date, 14,
                            ReportAlignment.Center),
                        new("amount", "المبلغ", ReportValueKind.Money,
                            16, ReportAlignment.Right, true),
                        new("reason", "ملاحظة/سبب",
                            ReportValueKind.Text, 30)
                    }
                };
                foreach (var a in certAllocations)
                    payTable.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(a.Kind),
                        ReportValue.FromText(
                            paymentNumbers != null
                            && paymentNumbers.TryGetValue(
                                a.SupplierPaymentId, out var number)
                                ? number
                                : $"دفعة #{a.SupplierPaymentId}"),
                        ReportValue.FromDate(
                            a.OccurredAtUtc.ToLocalTime()),
                        ReportValue.FromMoney(a.Amount),
                        ReportValue.FromText(a.Reason ?? "—")));
                payTable.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(
                        $"المربوط بهذا المستخلص — متبقي صافيه " +
                        $"{certificate.NetPayableAmount - certAllocated:N2} ج.م"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
                document.Sections.Add(payTable);
            }

            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(agreement.TermsText))
                notes.Add("شروط الاتفاق: " + agreement.TermsText);
            if (!string.IsNullOrWhiteSpace(certificate.Notes))
                notes.Add("ملاحظات المستخلص: " + certificate.Notes);
            notes.Add(
                "الاحتجاز مبلغ محتجَز من التزام فاتورة المستخلص " +
                "الإجمالية يفرج عنه بسجل موثق، وليس خصمًا من " +
                "قيمتها ولا التزامًا إضافيًا فوقها. الدفعات " +
                "المربوطة تصنيف لدفعات مورد قائمة بحركتها في " +
                "الخزينة، لا دفعات جديدة من هذا المستند.");
            if (certificate.State
                == ProgressCertificateStates.Draft)
                notes.Add(
                    "مسودة: الأرقام للمراجعة قبل الاعتماد ولا " +
                    "تنشئ فاتورة مستخلص ولا التزامًا.");
            document.Sections.Add(new TextSection
            {
                Title = "ملاحظات",
                Paragraphs = notes
            });
            document.Sections.Add(new SignatureSection
            {
                Title = "التوقيع",
                SignatureLabel = "توقيع المهندس المسؤول",
                StampLabel = "ختم المكتب / توقيع المقاول"
            });
            document.ThrowIfInvalid();
            return document;
        }
    }
}
