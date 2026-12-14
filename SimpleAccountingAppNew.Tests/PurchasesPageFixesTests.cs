using System;
using SimpleAccountingAppNew.Models;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات صفحة المشتريات (بيانات اصطناعية، منطق نقي فقط):
    /// «مدفوعة» محسوبة من الدفعات المرتبطة لا من IsPaid اليدوي،
    /// تاريخ الاعتماد = تاريخ الفاتورة، وقرار الربط الخلفي لعقد
    /// النسبة/مشروع الموقع (وحيد يُربط، متعدد يُسأل، منعدم لا ربط،
    /// ورابط قائم صحيح لا يُفكّ أبدًا).
    /// </summary>
    public class PurchasesPageFixesTests
    {
        // ── مدفوعة محسوبة ───────────────────────────────

        [Theory]
        [InlineData(1000, 1000, true)]   // دفعات = الإجمالي
        [InlineData(1000, 1200, true)]   // دفعات أكثر من الإجمالي
        [InlineData(1000, 999.99, false)]
        [InlineData(1000, 500, false)]   // جزئي
        [InlineData(1000, 0, false)]
        [InlineData(0, 0, false)]        // إجمالي صفر لا يُعدّ مدفوعًا
        [InlineData(0, 500, false)]
        public void ComputeIsPaid_Office_FromLinkedPaymentsOnly(
            decimal total, decimal linkedPayments, bool expected)
        {
            Assert.Equal(expected, PurchaseInvoicePageLogic.ComputeIsPaid(
                PurchaseInvoicePayer.Office, total, linkedPayments));
        }

        [Fact]
        public void ComputeIsPaid_ClientDirectPaid_IsPaidEvenWithoutPaymentsOrApproval()
        {
            // «العميل دفع مباشرة» مسددة بتعريف حالتها؛ الاعتماد يخص
            // استحقاق الأتعاب لا وقوع الدفع، ولا دفعات مكتب لها.
            Assert.True(PurchaseInvoicePageLogic.ComputeIsPaid(
                PurchaseInvoicePayer.ClientDirectPaid, 100000m, 0m));
            Assert.False(PurchaseInvoicePageLogic.ComputeIsPaid(
                PurchaseInvoicePayer.ClientDirectPaid, 0m, 0m));
        }

        [Fact]
        public void ComputeIsPaid_ClientDirectPayable_NotPaidUntilCovered()
        {
            Assert.False(PurchaseInvoicePageLogic.ComputeIsPaid(
                PurchaseInvoicePayer.ClientDirectPayable, 100000m, 0m));
            Assert.False(PurchaseInvoicePageLogic.ComputeIsPaid(
                PurchaseInvoicePayer.ClientDirectPayable, 100000m, 40000m));
            Assert.True(PurchaseInvoicePageLogic.ComputeIsPaid(
                PurchaseInvoicePayer.ClientDirectPayable, 100000m, 100000m));
        }

        [Fact]
        public void PaymentStatusText_ClientDirectPaid_NotDependentOnManualIsPaid()
        {
            var invoice = new PurchaseInvoice
            {
                InvoiceNumber = "PI-T",
                TotalAmount = 5000m,
                Payer = PurchaseInvoicePayer.ClientDirectPaid,
                IsPaid = false // علامة يدوية قديمة خاطئة لا تغيّر العرض
            };
            Assert.Equal("مدفوعة بالكامل (دفعها العميل مباشرة)",
                PurchaseInvoiceReportBuilder.PaymentStatusText(invoice, 0m));
        }

        // ── تاريخ الاعتماد = تاريخ الفاتورة ─────────────

        [Fact]
        public void NormalizeApprovedAt_Approved_IsInvoiceDate()
        {
            var invoiceDate = new DateTime(2026, 12, 10);
            Assert.Equal(invoiceDate,
                PurchaseInvoicePageLogic.NormalizeApprovedAt(true, invoiceDate));
        }

        [Fact]
        public void NormalizeApprovedAt_NotApproved_IsNull()
        {
            Assert.Null(PurchaseInvoicePageLogic.NormalizeApprovedAt(
                false, new DateTime(2026, 12, 10)));
        }

        // ── قرار الربط الخلفي ───────────────────────────

        [Fact]
        public void ResolveAutoLink_ExistingValidLink_KeptEvenIfManyCandidates()
        {
            // فاتورة قديمة مرتبطة: لا فكّ صامت مهما تعددت المرشحات.
            var result = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: 7, existingBelongsToClient: true,
                candidateIds: new[] { 7, 8, 9 });
            Assert.Equal(AutoLinkDecision.KeepExisting, result.Decision);
            Assert.Equal(7, result.Id);
        }

        [Fact]
        public void ResolveAutoLink_ExistingValidLink_KeptEvenIfNotInCandidates()
        {
            // عقد تغيّر نوعه بعد الربط مثلًا: يبقى، وتسوية الخدمة تتعامل.
            var result = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: 7, existingBelongsToClient: true,
                candidateIds: Array.Empty<int>());
            Assert.Equal(AutoLinkDecision.KeepExisting, result.Decision);
            Assert.Equal(7, result.Id);
        }

        [Fact]
        public void ResolveAutoLink_SingleCandidate_AssignedAutomatically()
        {
            var result = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: null, existingBelongsToClient: false,
                candidateIds: new[] { 42 });
            Assert.Equal(AutoLinkDecision.Assign, result.Decision);
            Assert.Equal(42, result.Id);
        }

        [Fact]
        public void ResolveAutoLink_MultipleCandidates_NeedChoice()
        {
            var result = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: null, existingBelongsToClient: false,
                candidateIds: new[] { 1, 2 });
            Assert.Equal(AutoLinkDecision.NeedChoice, result.Decision);
            Assert.Null(result.Id);
        }

        [Fact]
        public void ResolveAutoLink_NoCandidates_None()
        {
            var result = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: null, existingBelongsToClient: false,
                candidateIds: Array.Empty<int>());
            Assert.Equal(AutoLinkDecision.None, result.Decision);
            Assert.Null(result.Id);
        }

        [Fact]
        public void ResolveAutoLink_LinkOfAnotherClient_ResolvedFromNewClientCandidates()
        {
            // تغيّر عميل الفاتورة صراحة: الرابط القديم لا يخص العميل
            // الجديد، فيُحسم من مرشحات الجديد (وحيد هنا فيُستبدل).
            var result = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: 7, existingBelongsToClient: false,
                candidateIds: new[] { 9 });
            Assert.Equal(AutoLinkDecision.Assign, result.Decision);
            Assert.Equal(9, result.Id);

            var none = PurchaseInvoicePageLogic.ResolveAutoLink(
                existingId: 7, existingBelongsToClient: false,
                candidateIds: Array.Empty<int>());
            Assert.Equal(AutoLinkDecision.None, none.Decision);
        }
    }
}
