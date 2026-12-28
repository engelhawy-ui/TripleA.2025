using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext : DbContext
    {
        public AppDbContext()
        {
            // تعيين Timeout افتراضي لجميع عمليات قاعدة البيانات (60 ثانية)
            if (Database.IsRelational()) Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        }

        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
            // تعيين Timeout افتراضي لجميع عمليات قاعدة البيانات (60 ثانية)
            if (Database.IsRelational()) Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        }

        /// <summary>
        /// خيارات غير مجنّسة لسياق ترحيلات PostgreSQL المشتق
        /// (PostgresAppDbContext)؛ النموذج والحراس أنفسهم.
        /// </summary>
        protected AppDbContext(DbContextOptions options) : base(options)
        {
            if (Database.IsRelational()) Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        }

        // ---------- حارس الصلاحيات المركزي عند الحفظ ----------
        // آخر خط دفاع مهما كان مسار الواجهة: العارض لا يضيف ولا
        // يعدّل ولا يحذف، والمحاسب/الموظف لا يحذفان. غياب الجلسة
        // (تهيئة/بذر/اختبارات/بدء تشغيل قبل الدخول) والنطاق
        // النظامي الداخلي (إشعارات تلقائية/تنظيف مكررات/تسوية
        // مرايا أثناء تعديل مشروع) مستثنيان صراحة. حذف قيود
        // المرايا المحاسبية وحدها (استحقاق أتعاب/تكلفة مشتريات
        // ومراياها في الخزينة) أثناء تعديل مسموح للمحاسب لأنه
        // جزء من التعديل نفسه لا حذف سجل مستقل؛ حذف أي كيان آخر
        // في نفس الحفظ يرفض الحفظ كله.
        private void GuardSavePermissions()
        {
            if (PermissionService.IsSystemSaveScope) return;
            var role = PermissionService.CurrentRole;
            if (!role.HasValue) return;

            var entries = ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added
                    or EntityState.Modified or EntityState.Deleted)
                .ToList();
            if (entries.Count == 0) return;

            if (!PermissionService.Can(role, AppPermission.Edit)
                && entries.Any(e => e.State is EntityState.Added or EntityState.Modified))
                throw new PermissionDeniedException(
                    AppPermission.Edit,
                    PermissionService.DeniedMessage(role, AppPermission.Edit));

            if (!PermissionService.Can(role, AppPermission.Create)
                && entries.Any(e => e.State == EntityState.Added))
                throw new PermissionDeniedException(
                    AppPermission.Create,
                    PermissionService.DeniedMessage(role, AppPermission.Create));

            if (!PermissionService.Can(role, AppPermission.Delete)
                && entries.Any(e => e.State == EntityState.Deleted
                    && !IsAccountingMirror(e.Entity)))
                throw new PermissionDeniedException(
                    AppPermission.Delete,
                    PermissionService.DeniedMessage(role, AppPermission.Delete));

            // كيانات حساسة لا يكفيها Create/Edit العام:
            // صلاحيتها الخاصة شرط إضافي على مستوى الحفظ
            // نفسه، فلا يفتح أي مسار واجهة مستقبلي بابًا
            // خلفيًا لتعديل مستخدم/شريك/موظف/إعدادات.
            foreach (var entry in entries)
            {
                AppPermission? specific = RequiredPermissionFor(entry);
                if (specific != null
                    && !PermissionService.Can(role, specific.Value))
                    throw new PermissionDeniedException(
                        specific.Value,
                        PermissionService.DeniedMessage(
                            role, specific.Value));
            }
        }

        private static AppPermission? RequiredPermissionFor(
            EntityEntry entry)
            => entry.Entity switch
            {
                User => AppPermission.ManageUsers,
                Partner or PartnerSharePeriod
                    or PartnerProjectMembership
                    or PartnerDistribution
                    or PartnerDistributionLine
                    or PartnerCurrentEntry
                    => AppPermission.ManagePartners,
                Employee => AppPermission.ManageEmployees,
                EmployeeFile => entry.State == EntityState.Deleted
                    ? null
                    : AppPermission.ManageEmployeeAttachments,
                Engineer or LicenseCostItem or LicenseCity
                    or LicenseActivity
                    or TemplatePlaceholderMapping
                    or AccountingNoteTemplate
                    => AppPermission.ManageSettings,
                // إنشاء نموذج عميل يرافق إنشاء العميل نفسه؛
                // تعديله/حذفه إعدادات
                ClientModelConfiguration
                    when entry.State != EntityState.Added
                    => AppPermission.ManageSettings,
                _ => null,
            };

        private static bool IsAccountingMirror(object entity) => entity switch
        {
            Transaction t => t.Type is TransactionType.SupervisionFeeAccrual
                or TransactionType.CostOfPurchase,
            TreasuryTransaction tt => tt.RelatedAccountId.HasValue,
            _ => false
        };

        // ---------- حارس حالة أرشفة العقود عند الحفظ ----------
        // IsArchived/ArchivedAt لعقد إشراف/ترخيص قائم لا يتغيران
        // إلا من ContractArchiveService.SetArchivedAsync (زر
        // «أرشفة/إلغاء الأرشفة» الصريح). أي حفظ آخر يقلبهما —
        // كنموذج تعديل يبني كائنًا جديدًا بافتراضي false/null ثم
        // SetValues/Update — كان يلغي أرشفة العقد صامتًا ويعيده
        // للقائمة والتنبيهات والمستحقات؛ هنا يُرفض الحفظ كله
        // برسالة واضحة بدل الإلغاء الصامت. إنشاء عقد جديد
        // (Added) وحذف عقد وحل تعارضات المزامنة (SQL صريح
        // باختيار المستخدم) خارج هذا الحارس.
        // السماح مقيد بعقد بعينه (نوعه ومعرّفه) لا علم عام على
        // السياق، فلا يمرّ قلب حالة عقد آخر معلّق في الحفظ نفسه.
        // المقارنة بقيم القاعدة نفسها (GetDatabaseValues) لا
        // بـOriginalValues: كيان منفصل يصل بـUpdate() تكون
        // OriginalValues عنده هي قيمه الحالية نفسها، فقلب
        // IsArchived/ArchivedAt فيه كان يمرّ بلا كشف. حل تعارضات
        // المزامنة/الدمج بـSQL صريح لا يمرّ بـSaveChanges أصلًا
        // فلا يتأثر، وإنشاء عقد جديد وحذفه خارج الحارس كما كان.
        internal (bool IsSupervision, int Id)? ExplicitContractArchiveChange
        { get; set; }

        private System.Collections.Generic.List<EntityEntry>
            ModifiedContractEntries()
            => ChangeTracker.Entries()
                .Where(e => e.State == EntityState.Modified
                    && e.Entity is ProfessionalSupervisionContract
                        or ProfessionalLicenseContract)
                .ToList();

        private bool IsExplicitArchiveChange(EntityEntry entry)
            => ExplicitContractArchiveChange is { } allowed
               && allowed.IsSupervision
                   == (entry.Entity is ProfessionalSupervisionContract)
               && allowed.Id == entry.CurrentValues.GetValue<int>("ID");

        private static void ThrowIfArchiveStateDiffersFromDatabase(
            EntityEntry entry, PropertyValues? databaseValues)
        {
            // صف غير موجود في القاعدة: لا حالة أرشفة تُقارن،
            // والحفظ نفسه سيفشل بتعارض تزامن كما كان قبل الحارس.
            if (databaseValues == null)
                return;

            bool wasArchived = databaseValues
                .GetValue<bool>(nameof(ProfessionalSupervisionContract.IsArchived));
            DateTime? wasArchivedAt = databaseValues
                .GetValue<DateTime?>(nameof(ProfessionalSupervisionContract.ArchivedAt));
            bool isArchived = entry.CurrentValues
                .GetValue<bool>(nameof(ProfessionalSupervisionContract.IsArchived));
            DateTime? archivedAt = entry.CurrentValues
                .GetValue<DateTime?>(nameof(ProfessionalSupervisionContract.ArchivedAt));

            if (wasArchived != isArchived || wasArchivedAt != archivedAt)
                throw new InvalidOperationException(
                    "لا تتغير حالة أرشفة العقد من نموذج التعديل — " +
                    "استخدم زر «أرشفة/إلغاء الأرشفة» في صفحة العقود. " +
                    "لم يُحفظ أي تغيير.");
        }

        private void GuardContractArchiveState()
        {
            foreach (var entry in ModifiedContractEntries())
            {
                if (IsExplicitArchiveChange(entry))
                    continue;
                ThrowIfArchiveStateDiffersFromDatabase(
                    entry, entry.GetDatabaseValues());
            }
        }

        private async Task GuardContractArchiveStateAsync(
            CancellationToken cancellationToken)
        {
            foreach (var entry in ModifiedContractEntries())
            {
                if (IsExplicitArchiveChange(entry))
                    continue;
                ThrowIfArchiveStateDiffersFromDatabase(
                    entry,
                    await entry.GetDatabaseValuesAsync(cancellationToken));
            }
        }


        // ---------- سجلات إلحاقية فقط (بندا 10 و7) ----------
        // حدث بند تسليم أو تقريره أو مسح توقيعه، وحدث أمر تغيير
        // بمستنده المجمّد ودليل توقيعه: لا تعديل ولا حذف بعد
        // التسجيل؛ التصحيح حدث جديد. الدمج بـSQL صريح لا يمر
        // من هنا، واتحاده بالـGUID يرفض المحتوى المختلف أصلًا.
        private void GuardAppendOnlyRecords()
        {
            foreach (var entry in ChangeTracker.Entries()
                         .Where(e => e.State is EntityState.Modified
                             or EntityState.Deleted))
            {
                string? what = entry.Entity switch
                {
                    SiteNoteEvent => "حدث بند تسليم",
                    SnagReport => "تقرير تسليم مولّد",
                    SnagReportSignature => "مسح توقيع تقرير تسليم",
                    ChangeOrderEvent => "حدث أمر تغيير",
                    DocumentExpiryEvent => "حدث سجل مستند",
                    SupplierQuoteEvent => "حدث طلب عروض موردين",
                    CertificateEvent => "حدث مستخلص",
                    RetentionEvent => "حدث سجل احتجاز",
                    ContractorCertificateInvoice =>
                        "فاتورة مستخلص/إشعار دائن",
                    CertificatePaymentAllocation =>
                        "تخصيص دفعة مستخلص",
                    _ => null
                };
                if (what != null)
                    throw new InvalidOperationException(
                        $"{what} سجل إلحاقي لا يُعدَّل ولا يُحذف بعد تسجيله؛ " +
                        "سجّل حدثًا جديدًا بدل تعديل التاريخ. لم يُحفظ أي تغيير.");
            }
        }
    }
}
