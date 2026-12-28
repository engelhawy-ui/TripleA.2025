using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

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
        /// رسالة منع تعديل عقد مؤرشف: الأرشفة إغلاق تشغيلي، فلا
        /// تعديل (مالي أو غيره) ولا قيد جديد عليه قبل إلغاء أرشفة
        /// صريح من صفحة العقود؛ العرض في القائمة (بإظهار المؤرشفة)
        /// والطباعة والتصدير يبقون متاحين كما هم.
        /// </summary>
        public static string ArchivedEditBlockedMessage(string? contractNumber)
            => $"العقد {contractNumber} مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» " +
               "في صفحة العقود لتعديله أو تسجيل أي حركة جديدة عليه. " +
               "الطباعة والتصدير متاحان وهو مؤرشف.";

        /// <summary>
        /// نسخ حالة الأرشفة من العقد القائم إلى كائن التعديل قبل
        /// أي SetValues/نسخ حقول: نماذج التعديل تبني كائنًا جديدًا
        /// لا يعرض IsArchived/ArchivedAt فيأخذان الافتراضي
        /// (false/null)، وبدون هذا النسخ كان حفظ تعديل عقد مؤرشف
        /// يلغي أرشفته صامتًا ويعيده للقائمة والتنبيهات والمستحقات.
        /// تغيير الحالة نفسه لا يكون إلا من SetArchivedAsync.
        /// </summary>
        public static void PreserveArchiveState(
            ProfessionalSupervisionContract existing,
            ProfessionalSupervisionContract edited)
        {
            edited.IsArchived = existing.IsArchived;
            edited.ArchivedAt = existing.ArchivedAt;
        }

        /// <inheritdoc cref="PreserveArchiveState(ProfessionalSupervisionContract, ProfessionalSupervisionContract)"/>
        public static void PreserveArchiveState(
            ProfessionalLicenseContract existing,
            ProfessionalLicenseContract edited)
        {
            edited.IsArchived = existing.IsArchived;
            edited.ArchivedAt = existing.ArchivedAt;
        }

        /// <summary>
        /// يضبط حالة أرشفة عقد بعينه. يعيد false إن لم يوجد العقد،
        /// وtrue إن وُجد (حتى لو كانت الحالة مضبوطة أصلًا كما طُلبت —
        /// عملية إيدمبوتنت لا ترمي ولا تكرر أثرًا).
        /// ArchivedAt بالتوقيت المحلي كـUpdatedAt تمامًا (كان
        /// UTC فيختلف الختمان بساعات على الصف نفسه ويُقرأ
        /// ArchivedAt أبكر من الحقيقة): لحظة واحدة محلية
        /// للختمين، وقيمة مُمرَّرة بـUTC تُحوَّل لمحلي، وغير
        /// المحددة النوع تُعدّ محلية كما هي. إعادة أرشفة عقد
        /// مؤرشف أصلًا لا تحدّث ArchivedAt الأصلي — تاريخ
        /// الأرشفة الأول هو الحقيقة، لا آخر ضغطة زر.
        /// </summary>
        public static async Task<bool> SetArchivedAsync(
            AppDbContext context,
            ProfessionalContractKind kind,
            int contractId,
            bool archived,
            DateTime? archivedAt = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Contracts, "contract",
                (contractId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            DateTime now = DateTime.Now;
            DateTime stamp = archivedAt.HasValue
                ? archivedAt.Value.Kind == DateTimeKind.Utc
                    ? archivedAt.Value.ToLocalTime()
                    : archivedAt.Value
                : now;

            if (kind == ProfessionalContractKind.Supervision)
            {
                var contract = await context.ProfessionalSupervisionContracts
                    .FirstOrDefaultAsync(c => c.ID == contractId);
                if (contract == null)
                    return false;
                bool keepOriginal = archived && contract.IsArchived &&
                                    contract.ArchivedAt.HasValue;
                contract.IsArchived = archived;
                contract.ArchivedAt = !archived
                    ? null
                    : keepOriginal ? contract.ArchivedAt : stamp;
                contract.UpdatedAt = now;
            }
            else
            {
                var contract = await context.ProfessionalLicenseContracts
                    .FirstOrDefaultAsync(c => c.ID == contractId);
                if (contract == null)
                    return false;
                bool keepOriginal = archived && contract.IsArchived &&
                                    contract.ArchivedAt.HasValue;
                contract.IsArchived = archived;
                contract.ArchivedAt = !archived
                    ? null
                    : keepOriginal ? contract.ArchivedAt : stamp;
                contract.UpdatedAt = now;
            }

            // النطاق الصريح الوحيد المسموح له بقلب حالة الأرشفة:
            // حارس AppDbContext يرفض أي تغيير لها في أي حفظ آخر
            // (نموذج تعديل يبني كائنًا جديدًا، SetValues، Update…)
            // حتى لا تُلغى أرشفة عقد صامتًا بأي مسار حفظ.
            context.ExplicitContractArchiveChange =
                (kind == ProfessionalContractKind.Supervision, contractId);
            try
            {
                await context.SaveChangesAsync();
            }
            finally
            {
                context.ExplicitContractArchiveChange = null;
            }
            return true;
        }
    }
}
