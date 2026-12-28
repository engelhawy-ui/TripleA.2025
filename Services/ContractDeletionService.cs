using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة محاولة حذف عقد: حُذف، أو مُنع برسالة عربية تشرح الارتباط.</summary>
    public sealed record ContractDeletionResult(bool Deleted, string? BlockedMessage)
    {
        public static ContractDeletionResult Success() => new(true, null);
        public static ContractDeletionResult Blocked(string message) => new(false, message);
    }

    /// <summary>
    /// حذف العقود الاحترافية (إشراف/ترخيص) بقواعد واحدة قابلة
    /// للاختبار، بدل منطق مبعثر في صفحة العقود:
    ///
    /// - عقد إشراف بلا حركة مالية (لا استحقاق ولا تحصيل) يُحذف
    ///   نظيفًا: سجل شروط أتعابه وبنود أتعابه ثم العقد نفسه، كلها
    ///   في معاملة واحدة — كان الحذف يفشل بقيد مفتاح أجنبي لأن
    ///   البنود/الشروط تشير للعقد بـ Restrict. أي ارتباط حي آخر
    ///   (مشروع موقع، فاتورة شراء، مصروف مسند لبند) يمنع الحذف
    ///   برسالة عربية تسميه بدل خطأ قاعدة بيانات خام.
    /// - عقد ترخيص له دفعات مرتبطة به صراحة
    ///   (Transaction.ProfessionalLicenseContractId) لا يُحذف:
    ///   الدفعات حركة مالية في حساب العميل والخزينة، وحذف العقد
    ///   وحده يتركها يتيمة. الدفعة الأولى وحدها لها طريقها
    ///   المعروف (تصفيرها من التعديل يحذف قيدها).
    /// </summary>
    public static class ContractDeletionService
    {
        public static async Task<ContractDeletionResult> DeleteSupervisionContractAsync(
            AppDbContext context, int contractId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Contracts, "contract",
                (contractId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Delete);
            var contract = await context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == contractId);
            if (contract == null)
                return ContractDeletionResult.Blocked(
                    "تعذر العثور على العقد المحدد — حدّث القائمة وحاول من جديد.");

            int accrualCount = await context.SupervisionFeeAccruals
                .CountAsync(a => a.SupervisionContractId == contractId);
            int collectionCount = await context.SupervisionFeeCollections
                .CountAsync(c => c.SupervisionContractId == contractId);
            if (accrualCount > 0 || collectionCount > 0)
                return ContractDeletionResult.Blocked(
                    $"لا يمكن حذف العقد {contract.ContractNumber} لأنه مرتبط بسجل أتعاب " +
                    $"({accrualCount} قيد استحقاق، {collectionCount} دفعة مرتبطة).\n" +
                    "سجل الاستحقاق لا يُحذف أبدًا — أرشف العقد من زر «أرشفة» أعلى القائمة أو عدّل شروطه بدل الحذف.");

            int projectCount = await context.SiteProjects
                .CountAsync(p => p.SupervisionContractId == contractId);
            if (projectCount > 0)
                return ContractDeletionResult.Blocked(
                    $"لا يمكن حذف العقد {contract.ContractNumber} لأنه مرتبط بـ {projectCount} مشروع موقع.\n" +
                    "افصل العقد عن المشروع أو أرشف العقد من زر «أرشفة» أعلى القائمة بدل الحذف.");

            int invoiceCount = await context.PurchaseInvoices
                .CountAsync(pi => pi.SupervisionContractId == contractId);
            if (invoiceCount > 0)
                return ContractDeletionResult.Blocked(
                    $"لا يمكن حذف العقد {contract.ContractNumber} لأنه مرتبط بـ {invoiceCount} فاتورة شراء.\n" +
                    "احذف أو انقل فواتير الشراء أولًا، أو أرشف العقد من زر «أرشفة» أعلى القائمة بدل الحذف.");

            var feeItemIds = await context.SupervisionFeeItems
                .Where(i => i.SupervisionContractId == contractId)
                .Select(i => i.Id)
                .ToListAsync();
            if (feeItemIds.Count > 0)
            {
                int expenseCount = await context.SiteProjectExpenses
                    .CountAsync(e => e.FeeItemId.HasValue
                                     && feeItemIds.Contains(e.FeeItemId.Value));
                int itemInvoiceCount = await context.PurchaseInvoices
                    .CountAsync(pi => pi.FeeItemId.HasValue
                                      && feeItemIds.Contains(pi.FeeItemId.Value));
                if (expenseCount > 0 || itemInvoiceCount > 0)
                    return ContractDeletionResult.Blocked(
                        $"لا يمكن حذف العقد {contract.ContractNumber} لأن بنود أتعابه مسندة إلى " +
                        $"{expenseCount} مصروف و{itemInvoiceCount} فاتورة شراء.\n" +
                        "احذف أو انقل تلك المصروفات والفواتير أولًا، أو أرشف العقد من زر «أرشفة» أعلى القائمة بدل الحذف.");
            }

            // حذف نظيف بمعاملة واحدة: الشروط (تشير للبنود) ثم
            // البنود ثم العقد — أي فشل يرجع بالكل فلا عقد بلا
            // بنود ولا بنود يتيمة.
            await using var transaction =
                await context.Database.BeginTransactionAsync();
            var terms = await context.SupervisionFeeTermsHistory
                .Where(t => t.SupervisionContractId == contractId)
                .ToListAsync();
            context.SupervisionFeeTermsHistory.RemoveRange(terms);
            await context.SaveChangesAsync();

            var items = await context.SupervisionFeeItems
                .Where(i => i.SupervisionContractId == contractId)
                .ToListAsync();
            context.SupervisionFeeItems.RemoveRange(items);
            await context.SaveChangesAsync();

            context.ProfessionalSupervisionContracts.Remove(contract);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
            return ContractDeletionResult.Success();
        }

        public static async Task<ContractDeletionResult> DeleteLicenseContractAsync(
            AppDbContext context, int contractId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Contracts, "contract",
                (contractId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Delete);
            var contract = await context.ProfessionalLicenseContracts
                .FirstOrDefaultAsync(c => c.ID == contractId);
            if (contract == null)
                return ContractDeletionResult.Blocked(
                    "تعذر العثور على العقد المحدد — حدّث القائمة وحاول من جديد.");

            int expenseCount = await context.SiteProjectExpenses
                .CountAsync(e => e.LicenseContractId == contractId);
            if (expenseCount > 0)
                return ContractDeletionResult.Blocked(
                    $"لا يمكن حذف العقد {contract.ContractNumber} لأنه مرتبط بـ {expenseCount} مصروف خدمة مسجل.\n" +
                    "احذف أو انقل مصروفات الخدمة أولاً، أو أرشف العقد من زر «أرشفة» أعلى القائمة بدل الحذف.");

            // الدفعات المرتبطة بالعقد صراحة حركة مالية حقيقية في
            // حساب العميل والخزينة — حذف العقد وحده يتركها يتيمة
            // ويكسر محصّل أتعابه، فيُمنع حتى تُحذف/تُنقل الدفعات.
            var linkedPaymentIds = await context.Transactions
                .Where(t => t.ProfessionalLicenseContractId == contractId)
                .Select(t => t.ID)
                .ToListAsync();
            bool onlyDownPayment = linkedPaymentIds.Count == 1
                && contract.DownPaymentTransactionId.HasValue
                && linkedPaymentIds[0] == contract.DownPaymentTransactionId.Value;
            if (onlyDownPayment || (linkedPaymentIds.Count == 0
                    && contract.DownPaymentTransactionId.HasValue))
                return ContractDeletionResult.Blocked(
                    $"لا يمكن حذف العقد {contract.ContractNumber} لأن دفعته الأولى مسجلة في حسابات العميل والخزينة.\n" +
                    "صفِّر قيمة الدفعة المقدمة من تعديل العقد أولاً (سيُحذف قيدها)، أو أرشف العقد من زر «أرشفة» أعلى القائمة بدل الحذف.");
            if (linkedPaymentIds.Count > 0)
                return ContractDeletionResult.Blocked(
                    $"لا يمكن حذف العقد {contract.ContractNumber} لأن له {linkedPaymentIds.Count} دفعة مرتبطة به في حسابات العميل.\n" +
                    "احذف تلك الدفعات أو انقل ارتباطها من حسابات العميل أولًا، أو أرشف العقد من زر «أرشفة» أعلى القائمة بدل الحذف.");

            await using var transaction =
                await context.Database.BeginTransactionAsync();
            context.ProfessionalLicenseContracts.Remove(contract);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
            return ContractDeletionResult.Success();
        }
    }
}
