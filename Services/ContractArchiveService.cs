using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>عائلتا العقود المهنية اللتان تعرضهما صفحة العقود وتقبلان الأرشفة.</summary>
    public enum ProfessionalContractKind
    {
        Supervision,
        License
    }

    /// <summary>
    /// أرشفة عقود الإشراف والتراخيص وإلغاؤها — نقطة واحدة للواجهة
    /// والاختبارات. الأرشفة إغلاق تشغيلي فقط: تقلب IsArchived وتختم
    /// ArchivedAt/UpdatedAt على صف العقد نفسه، ولا تحذف ولا تعدّل أي
    /// سجل استحقاق أو تحصيل أو مصروف خدمة أو قيد مالي قائم، ولا
    /// تغيّر رصيد العميل. خروج العقد المؤرشف من التنبيهات والمستحقات
    /// المعروضة يحدث في مواضع القراءة (SmartAlertsService وصفحة
    /// العقود وقوائم الربط الجديد)، وإلغاء الأرشفة يعيده إليها كلها.
    /// عقود NewContracts القديمة خارج النطاق: لا صفحة عرض لها وتُحوَّل
    /// لعقود النظام الحالي في DataMigration.
    /// </summary>
    public static class ContractArchiveService
    {
        /// <summary>
        /// يضبط حالة أرشفة عقد بعينه. يعيد false إن لم يوجد العقد،
        /// وtrue إن وُجد (حتى لو كانت الحالة مضبوطة أصلًا كما طُلبت —
        /// عملية إيدمبوتنت لا ترمي ولا تكرر أثرًا).
        /// </summary>
        public static async Task<bool> SetArchivedAsync(
            AppDbContext context,
            ProfessionalContractKind kind,
            int contractId,
            bool archived,
            DateTime? archivedAtUtc = null)
        {
            if (kind == ProfessionalContractKind.Supervision)
            {
                var contract = await context.ProfessionalSupervisionContracts
                    .FirstOrDefaultAsync(c => c.ID == contractId);
                if (contract == null)
                    return false;
                contract.IsArchived = archived;
                contract.ArchivedAt = archived
                    ? archivedAtUtc ?? DateTime.UtcNow
                    : null;
                contract.UpdatedAt = DateTime.Now;
            }
            else
            {
                var contract = await context.ProfessionalLicenseContracts
                    .FirstOrDefaultAsync(c => c.ID == contractId);
                if (contract == null)
                    return false;
                contract.IsArchived = archived;
                contract.ArchivedAt = archived
                    ? archivedAtUtc ?? DateTime.UtcNow
                    : null;
                contract.UpdatedAt = DateTime.Now;
            }

            await context.SaveChangesAsync();
            return true;
        }
    }
}
