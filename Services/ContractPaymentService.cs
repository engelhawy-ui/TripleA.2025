using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    public class ContractPaymentService
    {
        private readonly AppDbContext _context;

        public ContractPaymentService(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// حساب أتعاب المكتب تلقائياً بناءً على البند ونسبة الأتعاب
        /// </summary>
        public decimal CalculateOfficeFee(decimal amountPaid, double feePercentage)
        {
            return amountPaid * (decimal)(feePercentage / 100.0);
        }

        /// <summary>
        /// إنشاء دفعة عقد مع حساب أتعاب المكتب تلقائياً
        /// </summary>
        public async Task<ContractPayment> CreateContractPaymentAsync(
            int contractId,
            int clientId,
            PaymentRecipientType recipientType,
            string recipientName,
            decimal amountPaid,
            int? supervisionItemId = null,
            string? notes = null)
        {
            var contract = await _context.NewContracts
                .Include(c => c.SupervisionContract)
                .ThenInclude(sc => sc!.SupervisionItems)
                .FirstOrDefaultAsync(c => c.ID == contractId);

            if (contract == null)
                throw new Exception("العقد غير موجود");

            SupervisionItem? supervisionItem = null;
            double officeFeePercentage = 0;

            // إذا تم تحديد بند معين
            if (supervisionItemId.HasValue)
            {
                supervisionItem = contract.SupervisionContract?.SupervisionItems
                    .FirstOrDefault(i => i.ID == supervisionItemId);

                if (supervisionItem != null && supervisionItem.FeeType == SupervisionFeeType.Percentage)
                {
                    officeFeePercentage = supervisionItem.FeePercentage;
                }
            }

            // حساب أتعاب المكتب
            decimal officeFeeAmount = CalculateOfficeFee(amountPaid, officeFeePercentage);

            var contractPayment = new ContractPayment
            {
                ContractId = contractId,
                ClientId = clientId,
                PaymentDate = DateTime.Today,
                RecipientType = recipientType,
                RecipientName = recipientName,
                AmountPaid = amountPaid,
                SupervisionItemId = supervisionItemId,
                OfficeFeePercentage = officeFeePercentage,
                OfficeFeeAmount = officeFeeAmount,
                Notes = notes,
                DeductedFromClient = false
            };

            _context.ContractPayments.Add(contractPayment);
            await _context.SaveChangesAsync();

            return contractPayment;
        }

        /// <summary>
        /// خصم المبلغ من حساب العميل مع إضافة أتعاب المكتب
        /// </summary>
        public async Task DeductFromClientAsync(int contractPaymentId)
        {
            var contractPayment = await _context.ContractPayments
                .Include(cp => cp.Contract)
                .Include(cp => cp.Client)
                .FirstOrDefaultAsync(cp => cp.ID == contractPaymentId);

            if (contractPayment == null)
                throw new Exception("الدفعة غير موجودة");

            // إنشاء معاملة سحب من حساب العميل (المبلغ المدفوع للجهة)
            var withdrawalTransaction = new Transaction
            {
                Item = $"سحب للجهة: {contractPayment.RecipientName}",
                Amount = contractPayment.AmountPaid,
                Date = DateTime.Today,
                Notes = $"دفعة للجهة {contractPayment.RecipientName} - عقد رقم {contractPayment.ContractId}",
                Type = TransactionType.Withdrawal,
                ClientId = contractPayment.ClientId
            };

            // إنشاء معاملة إيراد لأتعاب المكتب
            var officeFeeTransaction = new Transaction
            {
                Item = $"أتعاب المكتب - {contractPayment.SupervisionItem?.ItemName ?? "عام"}",
                Amount = contractPayment.OfficeFeeAmount,
                Date = DateTime.Today,
                Notes = $"أتعاب المكتب ({contractPayment.OfficeFeePercentage}%) من دفعة {contractPayment.RecipientName}",
                Type = TransactionType.Income,
                ClientId = contractPayment.ClientId
            };

            _context.Transactions.Add(withdrawalTransaction);
            _context.Transactions.Add(officeFeeTransaction);

            // ربط الدفعة بالمعاملات
            contractPayment.TransactionId = withdrawalTransaction.ID;
            contractPayment.DeductedFromClient = true;

            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// الحصول على إجمالي المدفوعات لعقد معين
        /// </summary>
        public async Task<decimal> GetTotalPaymentsForContractAsync(int contractId)
        {
            return await _context.ContractPayments
                .Where(cp => cp.ContractId == contractId)
                .SumAsync(cp => cp.AmountPaid);
        }

        /// <summary>
        /// الحصول على إجمالي أتعاب المكتب لعقد معين
        /// </summary>
        public async Task<decimal> GetTotalOfficeFeesForContractAsync(int contractId)
        {
            return await _context.ContractPayments
                .Where(cp => cp.ContractId == contractId)
                .SumAsync(cp => cp.OfficeFeeAmount);
        }

        /// <summary>
        /// الحصول على المدفوعات المرتبطة بعقد معين
        /// </summary>
        public async Task<List<ContractPayment>> GetPaymentsForContractAsync(int contractId)
        {
            return await _context.ContractPayments
                .Include(cp => cp.SupervisionItem)
                .Where(cp => cp.ContractId == contractId)
                .OrderByDescending(cp => cp.PaymentDate)
                .ToListAsync();
        }
    }
}
