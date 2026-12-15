using System;
using System.Collections.Generic;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات الأرقام المالية (بنود 6 و7 و10) — بيانات اصطناعية:
    /// متبقي إيصال المورد بلا فواتير العميل المباشرة، إجمالي
    /// مستحقات واتساب بلا ازدواج أتعاب الإشراف، واتجاه مرآة
    /// الخزينة عند تعديل نوع معاملة عميل مع منع المرايا الممنوعة.
    /// </summary>
    public class FinancialNumbersFixTests
    {
        private static readonly DateTime Day = new(2026, 12, 10);

        // ---------- 6) متبقي إيصال دفع المورد ----------

        private static PurchaseInvoice Invoice(
            int id, int supplierId, decimal total,
            PurchaseInvoicePayer payer, DateTime? date = null) => new()
            {
                ID = id,
                SupplierOrContractorId = supplierId,
                TotalAmount = total,
                Payer = payer,
                InvoiceDate = date ?? Day.AddDays(-5)
            };

        private static SupplierPayment Payment(
            int id, int supplierId, decimal amount,
            PurchaseInvoice? invoice = null, DateTime? date = null) => new()
            {
                ID = id,
                SupplierOrContractorId = supplierId,
                Amount = amount,
                PurchaseInvoice = invoice,
                PurchaseInvoiceId = invoice?.ID,
                PaymentDate = date ?? Day
            };

        [Fact]
        public void SupplierReceiptRemaining_ClientDirectInvoicesAndPaymentsExcluded()
        {
            var office = Invoice(1, 7, 10000m, PurchaseInvoicePayer.Office);
            var directPaid = Invoice(2, 7, 100000m, PurchaseInvoicePayer.ClientDirectPaid);
            var directPayable = Invoice(3, 7, 50000m, PurchaseInvoicePayer.ClientDirectPayable);
            var invoices = new List<PurchaseInvoice> { office, directPaid, directPayable };
            var payments = new List<SupplierPayment>
            {
                Payment(1, 7, 3000m, office, Day.AddDays(-1)),
                // دفعة خاطئة مرتبطة بفاتورة عميل مباشرة: خارجة كالكشف
                Payment(2, 7, 9000m, directPaid, Day.AddDays(-1)),
                Payment(3, 7, 2000m) // الدفعة موضوع الإيصال، بلا فاتورة
            };

            // مديونية مكتب فقط: 10000 − (3000 + 2000) = 5000
            // (بالحساب القديم: 160000 − 14000 = 146000)
            Assert.Equal(5000m, FinancialSummaryService.SupplierRemainingAfterPayment(
                invoices, payments, supplierId: 7, Day, paymentId: 3));
        }

        [Fact]
        public void SupplierReceiptRemaining_CutoffByDateThenPaymentId_AndSupplier()
        {
            var office = Invoice(1, 7, 10000m, PurchaseInvoicePayer.Office);
            var future = Invoice(2, 7, 4000m, PurchaseInvoicePayer.Office, Day.AddDays(1));
            var otherSupplier = Invoice(3, 8, 7000m, PurchaseInvoicePayer.Office);
            var invoices = new List<PurchaseInvoice> { office, future, otherSupplier };
            var payments = new List<SupplierPayment>
            {
                Payment(1, 7, 1000m, office),
                Payment(2, 7, 2000m, office), // موضوع الإيصال
                Payment(3, 7, 500m, office),  // نفس اليوم برقم أكبر: بعدها
                Payment(4, 7, 800m, office, Day.AddDays(1)),
                Payment(5, 8, 900m, otherSupplier)
            };

            // حتى الدفعة 2: 10000 − (1000 + 2000) = 7000
            Assert.Equal(7000m, FinancialSummaryService.SupplierRemainingAfterPayment(
                invoices, payments, supplierId: 7, Day, paymentId: 2));
        }

        // ---------- 7) إجمالي مستحقات واتساب بلا ازدواج ----------

        [Fact]
        public void WhatsAppReceivableTotal_ClientBalanceOnly_SupervisionNotAddedAgain()
        {
            // رصيد العميل -10000 يشمل مرآة أتعاب خاماته 3000، وباقي
            // عقد الإشراف 3000 هو الأتعاب نفسها: الإجمالي 10000 لا 13000.
            var alerts = SmartAlertsBuilder.Build(
                new List<ClientBalanceInput>
                    { new(1, "عميل تجريبي", -10000m, Day) },
                new List<SupervisionReceivableInput>
                    { new(3, "SUP-T-3", "عميل تجريبي", 3000m, 0m) },
                new List<ContractExpiryInput>(),
                new List<LicenseWorkflowInput>(),
                Day);

            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(alerts, Day);
            Assert.Contains("إجمالي المستحقات (أرصدة العملاء السالبة بتعريف لوحة الصباح، بلا إضافة باقي عقود الإشراف فوقها): 10,000.00 ج.م", summary);
            Assert.DoesNotContain("13,000.00", summary);
            // الملخص مجمّع: كود العقد واسم العميل لا يخرجان لواتساب،
            // وتفصيل العقد يبقى في التنبيه نفسه داخل البرنامج
            Assert.DoesNotContain("SUP-T-3", summary);
            Assert.DoesNotContain("عميل تجريبي", summary);
            var supervision = Assert.Single(alerts,
                a => a.Title.Contains("عقد إشراف"));
            Assert.False(supervision.CountsTowardReceivablesTotal);
            Assert.Contains("لا يُضاف فوق إجمالي المستحقات", supervision.Detail);
            var client = Assert.Single(alerts,
                a => a.Title.Contains("مستحق على العميل"));
            Assert.True(client.CountsTowardReceivablesTotal);
        }

        [Fact]
        public void WhatsAppReceivableTotal_SupervisionOnly_TotalIsZeroByMorningDefinition()
        {
            var alerts = SmartAlertsBuilder.Build(
                new List<ClientBalanceInput>
                    { new(1, "عميل تجريبي", 5000m, Day) },
                new List<SupervisionReceivableInput>
                    { new(3, "SUP-T-3", "عميل تجريبي", 8000m, 1500m) },
                new List<ContractExpiryInput>(),
                new List<LicenseWorkflowInput>(),
                Day);

            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(alerts, Day);
            Assert.DoesNotContain("SUP-T-3", summary);
            Assert.Contains("إجمالي المستحقات (أرصدة العملاء السالبة بتعريف لوحة الصباح، بلا إضافة باقي عقود الإشراف فوقها): 0.00 ج.م", summary);
        }

        // ---------- 10) تعديل نوع معاملة عميل ومرآة الخزينة ----------

        [Theory]
        [InlineData(TransactionType.Income)]
        [InlineData(TransactionType.Deposit)]
        [InlineData(TransactionType.CustomerPayment)]
        public void EditDecision_InboundTypes_IncomeMirror(TransactionType type)
        {
            var decision = ClientTransactionEditLogic.Decide(
                type, type, purchaseInvoiceId: null, paymentCode: "كاش");
            Assert.Equal(ClientMirrorAction.UpsertInbound, decision.Action);
            Assert.Equal(TransactionType.Income, decision.MirrorType);
        }

        [Theory]
        [InlineData(TransactionType.Expense)]
        [InlineData(TransactionType.Withdrawal)]
        [InlineData(TransactionType.OfficeExpense)]
        [InlineData(TransactionType.PaySupplier)]
        [InlineData(TransactionType.PettyCash)]
        [InlineData(TransactionType.IssueCommitment)]
        [InlineData(TransactionType.Other)]
        public void EditDecision_OutboundTypes_ExpenseMirror(TransactionType type)
        {
            var decision = ClientTransactionEditLogic.Decide(
                type, type, purchaseInvoiceId: null, paymentCode: "كاش");
            Assert.Equal(ClientMirrorAction.UpsertOutbound, decision.Action);
            Assert.Equal(TransactionType.Expense, decision.MirrorType);
        }

        [Fact]
        public void EditDecision_DepositKeptOrConverted_NeverExpenseMirror()
        {
            // تعديل مبلغ إيداع قائم كان يعكس مرآته إلى مصروف
            var kept = ClientTransactionEditLogic.Decide(
                TransactionType.Deposit, TransactionType.Deposit, null, "بنك");
            Assert.Equal(ClientMirrorAction.UpsertInbound, kept.Action);

            var converted = ClientTransactionEditLogic.Decide(
                TransactionType.Expense, TransactionType.CustomerPayment, null, "كاش");
            Assert.Equal(ClientMirrorAction.UpsertInbound, converted.Action);
            Assert.Equal(TransactionType.Income, converted.MirrorType);
        }

        [Theory]
        [InlineData(TransactionType.Income)]
        [InlineData(TransactionType.Expense)]
        [InlineData(TransactionType.Deposit)]
        public void EditDecision_ConvertToCostOfPurchase_Forbidden(TransactionType oldType)
        {
            var decision = ClientTransactionEditLogic.Decide(
                oldType, TransactionType.CostOfPurchase, null, "كاش");
            Assert.True(decision.IsForbidden);
            Assert.Contains("تكلفة مشتريات", decision.ErrorMessage);
        }

        [Fact]
        public void EditDecision_ExistingUnlinkedCostOfPurchase_NoMirror()
        {
            var decision = ClientTransactionEditLogic.Decide(
                TransactionType.CostOfPurchase, TransactionType.CostOfPurchase,
                null, "فاتورة مشتريات");
            Assert.Equal(ClientMirrorAction.RemoveMirror, decision.Action);
            Assert.Null(decision.MirrorType);
        }

        [Fact]
        public void EditDecision_InvoiceLinked_AlwaysForbidden()
        {
            foreach (var newType in new[]
                     {
                         TransactionType.Income, TransactionType.Expense,
                         TransactionType.CostOfPurchase
                     })
            {
                var decision = ClientTransactionEditLogic.Decide(
                    TransactionType.CostOfPurchase, newType,
                    purchaseInvoiceId: 42, paymentCode: "فاتورة مشتريات");
                Assert.True(decision.IsForbidden);
                Assert.Contains("مرتبطة بفاتورة مشتريات", decision.ErrorMessage);
            }
        }

        [Theory]
        [InlineData("فاتورة مشتريات")]
        [InlineData("")]
        [InlineData(null)]
        public void EditDecision_CostToCashWithoutRealPaymentCode_Forbidden(
            string? paymentCode)
        {
            var decision = ClientTransactionEditLogic.Decide(
                TransactionType.CostOfPurchase, TransactionType.Expense,
                null, paymentCode);
            Assert.True(decision.IsForbidden);
            Assert.Contains("مرآة خزينة", decision.ErrorMessage);
        }

        [Fact]
        public void EditDecision_CostToCashWithRealPaymentCode_DirectionalMirror()
        {
            var decision = ClientTransactionEditLogic.Decide(
                TransactionType.CostOfPurchase, TransactionType.Income,
                null, "كاش");
            Assert.Equal(ClientMirrorAction.UpsertInbound, decision.Action);
            Assert.Equal(TransactionType.Income, decision.MirrorType);
        }

        [Theory]
        [InlineData(TransactionType.Transfer)]
        [InlineData(TransactionType.TreasuryTransfer)]
        [InlineData(TransactionType.SupervisionFeeAccrual)]
        public void EditDecision_ConvertToTransferOrFeeMirror_Forbidden(
            TransactionType newType)
        {
            var decision = ClientTransactionEditLogic.Decide(
                TransactionType.Income, newType, null, "كاش");
            Assert.True(decision.IsForbidden);
            Assert.False(string.IsNullOrWhiteSpace(decision.ErrorMessage));
        }

        [Theory]
        [InlineData(TransactionType.Transfer)]
        [InlineData(TransactionType.TreasuryTransfer)]
        public void EditDecision_ExistingTransferKept_MirrorDirectionPreserved(
            TransactionType type)
        {
            var decision = ClientTransactionEditLogic.Decide(
                type, type, null, "كاش");
            Assert.Equal(ClientMirrorAction.KeepMirrorAsIs, decision.Action);
            Assert.Null(decision.MirrorType);
        }

        [Fact]
        public void EditDecision_UnknownType_Forbidden()
        {
            var decision = ClientTransactionEditLogic.Decide(
                TransactionType.Income, (TransactionType)999, null, "كاش");
            Assert.True(decision.IsForbidden);
        }
    }
}
