using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public class AppDbContext : DbContext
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
        }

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

        // ---------- سجل تدقيق تغييرات البيانات (بند 6) ----------
        // الالتقاط قبل الحفظ (قيم قديمة)، والكتابة في معاملة
        // الحفظ نفسها بعد توليد مفاتيح الصفوف: لا تغيير مالي
        // بلا سطر تدقيق، وفشل السطر يراجع التغيير كله.
        //
        // إصلاحا مراجعة سند (2026-12-23):
        // (3) الحفظ على مرحلتين بـacceptAllChangesOnSuccess:false
        //     وحده كان يعيد إدراج الصفوف في المرحلة الثانية
        //     (الكيان يبقى Added ومفتاحه المولّد لا يصل إليه قبل
        //     AcceptAllChanges). الآن: لقطة حالات قبل الحفظ، ثم
        //     قبول داخلي بعد مرحلة البيانات (تنتشر المفاتيح
        //     الحقيقية لسطر التدقيق ولا تُدرج الصفوف ثانية)، ثم
        //     مرحلة أسطر التدقيق. إن طلب المستدعي false تُستعاد
        //     حالات ما قبل الحفظ (Added/Modified بقيمها الأصلية/
        //     Deleted) بعد الالتزام فيبقى عقده مع EF كما هو:
        //     عليه AcceptAllChanges بنفسه، وحفظ ثانٍ قبل القبول
        //     خطأ مفتاح مكرر صريح كما في EF الأصلي لا إدراج صامت
        //     مكرر. الاستعادة نفسها عند الفشل/التراجع حتى تبقى
        //     التغييرات قابلة لإعادة المحاولة.
        // (4) قفل عملية واحد (SemaphoreSlim) للمسارين المتزامن
        //     وغير المتزامن معًا — قفلان منفصلان كانا يسمحان
        //     لحفظ متزامن وآخر غير متزامن بحساب التسلسل نفسه.
        //     التداخل المسموح لنفس السياق فقط (مالك القفل في
        //     AsyncLocal)؛ سياق آخر متداخل داخل حفظ جارٍ على
        //     الخيط نفسه سينتظر — لا مسار قائم يفعل ذلك.
        //     الانتظارات الداخلية ConfigureAwait(false) حتى لا
        //     يتعطل المسار غير المتزامن على خيط واجهة ينتظر
        //     القفل في حفظ متزامن.
        private static readonly System.Threading.SemaphoreSlim
            AuditSaveGate = new(1, 1);
        private static readonly System.Threading.AsyncLocal<AppDbContext?>
            AuditSaveOwner = new();

        /// <summary>لقطة حالة كيان قبل الحفظ لاستعادتها عند false/الفشل.</summary>
        private sealed class EntryStateSnapshot
        {
            public EntityEntry Entry = null!;
            public EntityState State;
            public PropertyValues OriginalValues = null!;
            public bool[] ModifiedFlags = Array.Empty<bool>();
        }

        private System.Collections.Generic.List<EntryStateSnapshot>
            SnapshotEntryStates() =>
            ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added
                    or EntityState.Modified or EntityState.Deleted)
                .Select(e => new EntryStateSnapshot
                {
                    Entry = e,
                    State = e.State,
                    OriginalValues = e.OriginalValues.Clone(),
                    ModifiedFlags = e.Properties
                        .Select(p => p.IsModified).ToArray()
                })
                .ToList();

        private static void RestoreEntryStates(
            System.Collections.Generic.List<EntryStateSnapshot> snapshots)
        {
            foreach (var snapshot in snapshots)
            {
                var entry = snapshot.Entry;
                switch (snapshot.State)
                {
                    case EntityState.Added:
                        // المفتاح المولّد الحقيقي باقٍ في الكيان؛
                        // قبول المستدعي يحوّله Unchanged
                        entry.State = EntityState.Added;
                        break;
                    case EntityState.Deleted:
                        entry.State = EntityState.Deleted;
                        break;
                    case EntityState.Modified:
                        entry.State = EntityState.Modified;
                        entry.OriginalValues
                            .SetValues(snapshot.OriginalValues);
                        var properties = entry.Properties.ToList();
                        for (int i = 0;
                             i < properties.Count
                             && i < snapshot.ModifiedFlags.Length;
                             i++)
                            properties[i].IsModified =
                                snapshot.ModifiedFlags[i];
                        break;
                }
            }
        }

        private void DetachUnsavedAuditDrafts(
            System.Collections.Generic.List<DataAuditService.Draft> drafts)
        {
            // أسطر تدقيق لم تُحفظ لا تبقى معلقة لتُكتب في
            // حفظ لاحق بلا تغييرها
            foreach (var draft in drafts)
                if (Entry(draft.Audit).State == EntityState.Added)
                    Entry(draft.Audit).State = EntityState.Detached;
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            GuardSavePermissions();
            GuardAppendOnlyRecords();
            GuardContractArchiveState();
            if (!DataAuditService.HasAuditedChanges(this))
                return base.SaveChanges(acceptAllChangesOnSuccess);
            bool nested = ReferenceEquals(AuditSaveOwner.Value, this);
            if (!nested)
                AuditSaveGate.Wait();
            var previousOwner = AuditSaveOwner.Value;
            AuditSaveOwner.Value = this;
            try
            {
                var drafts = DataAuditService.Capture(this);
                if (drafts.Count == 0)
                    return base.SaveChanges(acceptAllChangesOnSuccess);
                var snapshots = SnapshotEntryStates();
                bool ownTransaction = Database.IsRelational()
                    && Database.CurrentTransaction == null;
                using var transaction = ownTransaction
                    ? Database.BeginTransaction()
                    : null;
                try
                {
                    int written = base.SaveChanges(
                        acceptAllChangesOnSuccess: false);
                    // قبول داخلي: تنتشر المفاتيح المولّدة ولا
                    // تُدرج الصفوف ثانية في مرحلة التدقيق
                    ChangeTracker.AcceptAllChanges();
                    DataAuditService.CompleteAndAttach(this, drafts);
                    // مراجعة سند الثانية (3): أسطر التدقيق
                    // تفصيل داخلي لا يدخل قيمة الإرجاع؛ العقد
                    // قبل بند 6 أن الإرجاع عدد تغييرات
                    // المستدعي، ومستدعٍ يقارن العدد (لا يوجد
                    // حاليًا — فُحصت كل المواضع) لا ينكسر
                    base.SaveChanges(
                        acceptAllChangesOnSuccess: false);
                    transaction?.Commit();
                    if (acceptAllChangesOnSuccess)
                        ChangeTracker.AcceptAllChanges();
                    else
                    {
                        foreach (var draft in drafts)
                            Entry(draft.Audit).State = EntityState.Unchanged;
                        RestoreEntryStates(snapshots);
                    }
                    // مرجع رأس السلسلة خارج القاعدة بعد الالتزام
                    // (إصلاح 6)؛ مع معاملة خارجية ينتظر التزام
                    // المستدعي ويُصلحه التحقق بالتقدم للأمام
                    if (ownTransaction || !Database.IsRelational())
                        DataAuditService.RecordChainHeadReference(drafts);
                    return written;
                }
                catch
                {
                    transaction?.Rollback();
                    DetachUnsavedAuditDrafts(drafts);
                    RestoreEntryStates(snapshots);
                    throw;
                }
            }
            finally
            {
                AuditSaveOwner.Value = previousOwner;
                if (!nested)
                    AuditSaveGate.Release();
            }
        }

        public override async Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            GuardSavePermissions();
            GuardAppendOnlyRecords();
            await GuardContractArchiveStateAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!DataAuditService.HasAuditedChanges(this))
                return await base.SaveChangesAsync(
                    acceptAllChangesOnSuccess, cancellationToken)
                    .ConfigureAwait(false);
            bool nested = ReferenceEquals(AuditSaveOwner.Value, this);
            if (!nested)
                await AuditSaveGate.WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            var previousOwner = AuditSaveOwner.Value;
            AuditSaveOwner.Value = this;
            try
            {
                var drafts = await DataAuditService.CaptureAsync(
                    this, cancellationToken).ConfigureAwait(false);
                if (drafts.Count == 0)
                    return await base.SaveChangesAsync(
                        acceptAllChangesOnSuccess, cancellationToken)
                        .ConfigureAwait(false);
                var snapshots = SnapshotEntryStates();
                bool ownTransaction = Database.IsRelational()
                    && Database.CurrentTransaction == null;
                await using var transaction = ownTransaction
                    ? await Database.BeginTransactionAsync(cancellationToken)
                        .ConfigureAwait(false)
                    : null;
                try
                {
                    int written = await base.SaveChangesAsync(
                        acceptAllChangesOnSuccess: false, cancellationToken)
                        .ConfigureAwait(false);
                    ChangeTracker.AcceptAllChanges();
                    DataAuditService.CompleteAndAttach(this, drafts);
                    // كالمزامن: أسطر التدقيق لا تدخل الإرجاع
                    await base.SaveChangesAsync(
                        acceptAllChangesOnSuccess: false, cancellationToken)
                        .ConfigureAwait(false);
                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken)
                            .ConfigureAwait(false);
                    if (acceptAllChangesOnSuccess)
                        ChangeTracker.AcceptAllChanges();
                    else
                    {
                        foreach (var draft in drafts)
                            Entry(draft.Audit).State = EntityState.Unchanged;
                        RestoreEntryStates(snapshots);
                    }
                    if (ownTransaction || !Database.IsRelational())
                        DataAuditService.RecordChainHeadReference(drafts);
                    return written;
                }
                catch
                {
                    if (transaction != null)
                        await transaction.RollbackAsync(cancellationToken)
                            .ConfigureAwait(false);
                    DetachUnsavedAuditDrafts(drafts);
                    RestoreEntryStates(snapshots);
                    throw;
                }
            }
            finally
            {
                AuditSaveOwner.Value = previousOwner;
                if (!nested)
                    AuditSaveGate.Release();
            }
        }

        public DbSet<Notification> Notifications { get; set; }
        public DbSet<NotificationDismissal> NotificationDismissals { get; set; }
        public DbSet<Client> Clients { get; set; }
        public DbSet<Transaction> Transactions { get; set; }
        public DbSet<OfficeExpense> OfficeExpenses { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<AccountingNoteTemplate> AccountingNoteTemplates { get; set; }
        public DbSet<Engineer> Engineers { get; set; }
        public DbSet<LicenseCostItem> LicenseCostItems { get; set; }
        public DbSet<LicenseCity> LicenseCities { get; set; }
        public DbSet<LicenseActivity> LicenseActivities { get; set; }
        public DbSet<LicenseCostCalculationSnapshot> LicenseCostCalculationSnapshots { get; set; }
        public DbSet<ClientModelConfiguration> ClientModelConfigurations { get; set; }
        // خريطة «عناصر القوالب» (v02.17.00): ربط نص القالب بحقل البرنامج
        public DbSet<TemplatePlaceholderMapping> TemplatePlaceholderMappings { get; set; }
        // علامات حالة دائمة داخل القاعدة (زرع عناصر القوالب...)
        public DbSet<AppMetaEntry> AppMetaEntries { get; set; }
        public DbSet<SupplierOrContractor> SuppliersOrContractors { get; set; }
        public DbSet<PurchaseInvoice> PurchaseInvoices { get; set; }
        public DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems { get; set; }
        public DbSet<SupplierPayment> SupplierPayments { get; set; }
        public DbSet<Employee> Employees { get; set; }
        public DbSet<EmployeeFile> EmployeeFiles { get; set; }
        public DbSet<TreasuryTransaction> TreasuryTransactions { get; set; }
        public DbSet<TreasuryAccount> TreasuryAccounts { get; set; }
        public DbSet<NewContract> NewContracts { get; set; }
        public DbSet<LandLicenseContract> LandLicenseContracts { get; set; }
        public DbSet<SupervisionContract> SupervisionContracts { get; set; }
        public DbSet<SupervisionItem> SupervisionItems { get; set; }
        public DbSet<ContractPayment> ContractPayments { get; set; }
        public DbSet<ProfessionalSupervisionContract> ProfessionalSupervisionContracts { get; set; }
        public DbSet<ProfessionalLicenseContract> ProfessionalLicenseContracts { get; set; }

        // Workflow System Tables
        public DbSet<WorkflowType> WorkflowTypes { get; set; }
        public DbSet<WorkflowTemplate> WorkflowTemplates { get; set; }
        public DbSet<WorkflowTemplateStage> WorkflowTemplateStages { get; set; }
        public DbSet<WorkflowTemplateStep> WorkflowTemplateSteps { get; set; }
        public DbSet<Workflow> Workflows { get; set; }
        public DbSet<WorkflowStage> WorkflowStages { get; set; }
        public DbSet<WorkflowStep> WorkflowSteps { get; set; }
        public DbSet<WorkflowHistory> WorkflowHistory { get; set; }
        public DbSet<WorkflowAttachment> WorkflowAttachments { get; set; }
        public DbSet<LicenseDetail> LicenseDetails { get; set; }
        public DbSet<Authority> Authorities { get; set; }
        public DbSet<WorkflowMovement> WorkflowMovements { get; set; }

        // Site Management System Tables
        public DbSet<SiteProject> SiteProjects { get; set; }
        public DbSet<SiteProjectType> SiteProjectTypes { get; set; }
        public DbSet<SiteWorkflowTemplate> SiteWorkflowTemplates { get; set; }
        public DbSet<SiteWorkflowTemplateStage> SiteWorkflowTemplateStages { get; set; }
        public DbSet<SiteProjectStage> SiteProjectStages { get; set; }
        public DbSet<SiteStagePause> SiteStagePauses { get; set; }
        public DbSet<SiteDailyLog> SiteDailyLogs { get; set; }
        public DbSet<SiteAttachment> SiteAttachments { get; set; }
        public DbSet<SiteNote> SiteNotes { get; set; }
        // ملاحظات التسليم Snag (بند 10): أحداث إلحاقية GUID،
        // وتقارير PDF محفوظة داخل القاعدة، ومسح توقيع العميل
        public DbSet<SiteNoteEvent> SiteNoteEvents { get; set; }
        public DbSet<SnagReport> SnagReports { get; set; }
        public DbSet<SnagReportSignature> SnagReportSignatures { get; set; }
        // أوامر التغيير واعتماد العميل (بند 7): أمر وبنوده
        // وأحداث GUID إلحاقية بمستند مجمّد ودليل توقيع
        public DbSet<ChangeOrder> ChangeOrders { get; set; }
        public DbSet<ChangeOrderLine> ChangeOrderLines { get; set; }
        public DbSet<ChangeOrderEvent> ChangeOrderEvents { get; set; }
        // مستخلصات مقاولين BOQ (بند 8): اتفاق وبنود جدول
        // كميات ومستخلص تراكمي وسطوره وخصوماته وفاتورة
        // مستخلص مستقلة وإشعار دائن وسجل احتجاز وأحداث
        public DbSet<ContractorAgreement> ContractorAgreements { get; set; }
        public DbSet<BoqLine> BoqLines { get; set; }
        public DbSet<ProgressCertificate> ProgressCertificates { get; set; }
        public DbSet<CertificateLine> CertificateLines { get; set; }
        public DbSet<CertificateDeduction> CertificateDeductions { get; set; }
        public DbSet<ContractorCertificateInvoice> ContractorCertificateInvoices { get; set; }
        public DbSet<RetentionEvent> RetentionEvents { get; set; }
        public DbSet<CertificateEvent> CertificateEvents { get; set; }
        // ربط دفعات قائمة بالاتفاق/المستخلص: تصنيف إلحاقي
        // لدفعة مورد مسجلة، لا مال ولا خزينة جديدان
        public DbSet<CertificatePaymentAllocation> CertificatePaymentAllocations { get; set; }
        public DbSet<SiteAuditLog> SiteAuditLogs { get; set; }

        // تنبيه انتهاء المستندات (بند 11): سجل مستندات المكتب/
        // المهندس/الموظفين وأحداث GUID إلحاقية
        public DbSet<DocumentExpiry> DocumentExpiries { get; set; }
        public DbSet<DocumentExpiryEvent> DocumentExpiryEvents { get; set; }

        // مقارنة عروض الموردين (بند 13): طلب وعروض وسطور
        // وأحداث GUID إلحاقية — بلا أي أثر مالي
        public DbSet<SupplierQuoteRequest> SupplierQuoteRequests { get; set; }
        public DbSet<SupplierQuote> SupplierQuotes { get; set; }
        public DbSet<SupplierQuoteLine> SupplierQuoteLines { get; set; }
        public DbSet<SupplierQuoteEvent> SupplierQuoteEvents { get; set; }

        // سجل تدقيق تغييرات البيانات العام (بند 6)
        public DbSet<AuditEntry> AuditEntries { get; set; }

        // طبقة تخطيط التدفق النقدي 30/60/90 (بند 9) — تخطيط
        // وقراءة فقط، لا قيود ولا أرصدة
        public DbSet<CashFlowPlanItem> CashFlowPlanItems { get; set; }

        // Supervision Fee Automation (v1.3.00)
        public DbSet<SiteProjectExpense> SiteProjectExpenses { get; set; }
        public DbSet<SupervisionFeeAccrual> SupervisionFeeAccruals { get; set; }
        public DbSet<SupervisionFeeCollection> SupervisionFeeCollections { get; set; }
        public DbSet<SupervisionFeeTermsHistory> SupervisionFeeTermsHistory { get; set; }
        public DbSet<SupervisionFeeItem> SupervisionFeeItems { get; set; }
        // حجوزات الخامات ومخزون الموقع (المرحلة الأولى)
        public DbSet<MaterialReservation> MaterialReservations { get; set; }
        public DbSet<MaterialReservationPayment> MaterialReservationPayments { get; set; }
        public DbSet<MaterialMovement> MaterialMovements { get; set; }

        // To-Do List System
        public DbSet<TodoItem> TodoItems { get; set; }

        // الشركاء وتوزيع الأرباح (v02.16.00)
        public DbSet<Partner> Partners { get; set; }
        public DbSet<PartnerSharePeriod> PartnerSharePeriods { get; set; }
        public DbSet<PartnerProjectMembership> PartnerProjectMemberships { get; set; }
        public DbSet<PartnerDistribution> PartnerDistributions { get; set; }
        public DbSet<PartnerDistributionLine> PartnerDistributionLines { get; set; }
        public DbSet<PartnerCurrentEntry> PartnerCurrentEntries { get; set; }

        // Quantity Takeoff System
        // اتحاد الملاك (مسار E): وحدة مستقلة بجداولها فقط —
        // لا قيود على حسابات العملاء ولا الخزينة القائمة
        public DbSet<OwnersAssociation> OwnersAssociations { get; set; }
        public DbSet<OwnersUnit> OwnersUnits { get; set; }
        public DbSet<OwnersCharge> OwnersCharges { get; set; }
        public DbSet<OwnersChargeLine> OwnersChargeLines { get; set; }
        public DbSet<OwnersPayment> OwnersPayments { get; set; }
        // إدارة الاتحاد كخدمة مستمرة (ci/owners-service):
        // خطط رسوم دورية ومصروفات صندوق الاتحاد
        public DbSet<OwnersFeePlan> OwnersFeePlans { get; set; }
        public DbSet<OwnersExpense> OwnersExpenses { get; set; }

        public DbSet<QuantityTakeoff> QuantityTakeoffs { get; set; }
        public DbSet<BrickMaterial> BrickMaterials { get; set; }
        public DbSet<Wall> Walls { get; set; }
        public DbSet<WallDeduction> WallDeductions { get; set; }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            // Only configure if options haven't been already configured
            if (!optionsBuilder.IsConfigured)
            {
                string databasePath = GetDatabasePath();

                // التأكد من وجود المجلد
                string? directory = Path.GetDirectoryName(databasePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                optionsBuilder.UseSqlite(SqliteConnectionStrings.ForPath(databasePath));
            }
        }

        /// <summary>
        /// Enable WAL Mode for better concurrency
        /// Call this method after database initialization or migration
        /// </summary>
        public static void EnableWalMode()
        {
            try
            {
                string databasePath = GetDatabasePath();
                var connectionString = SqliteConnectionStrings.ForPath(databasePath);
                var connection = new SqliteConnection(connectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "PRAGMA journal_mode=WAL;";
                command.ExecuteNonQuery();
                connection.Close();
            }
            catch (Exception ex)
            {
                // Log error but don't fail the application
                Console.WriteLine($"Error enabling WAL mode: {ex.Message}");
            }
        }

        private static string GetDatabasePath()
        {
            // استخدام DataMigration للتأكد من ترحيل البيانات من المسارات القديمة
            return DataMigration.GetDatabasePath();
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // سجل التدقيق (بند 6): فهرس فريد لسلسلة الجهاز/المقطع
            // يمنع تسلسلين بنفس الرقم، وفهارس بحث الشاشة. لا
            // مفاتيح خارجية: السطر لقطة تاريخية لا يتبع حذف كيان
            // ولا يُعاد توجيهه بإعادة ترقيم.
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => new { a.DeviceId, a.SegmentId, a.Sequence })
                .IsUnique();
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => a.OccurredAtUtc);
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => new { a.EntityType, a.EntityKey });
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => a.CorrelationId);

            // تخطيط التدفق النقدي (بند 9): فهرس مصدر لمنع بندي
            // تخطيط لنفس المرشح، وفهرس تاريخ للفترات. لا مفاتيح
            // خارجية: مصدر حُذف يظهر «منتهيًا» لا شبحًا ولا كسرًا.
            modelBuilder.Entity<CashFlowPlanItem>()
                .HasIndex(i => new { i.SourceKind, i.SourceKey })
                .IsUnique()
                .HasFilter("\"SourceKind\" <> 'Manual' AND \"SourceKey\" IS NOT NULL");
            modelBuilder.Entity<CashFlowPlanItem>()
                .HasIndex(i => i.ExpectedDate);

            // ملاحظات التسليم (بند 10): حدث البند لا يُحذف تبعًا
            // لملاحظته (Restrict) حتى لا يضيع التاريخ بحذف صف،
            // وفهارس قائمة المشروع وحالته وجولته.
            modelBuilder.Entity<SiteNote>()
                .HasIndex(n => new { n.ProjectId, n.IsSnag });
            modelBuilder.Entity<SiteNoteEvent>()
                .HasIndex(e => new { e.NoteId, e.OccurredAtUtc });
            modelBuilder.Entity<SiteNoteEvent>()
                .HasIndex(e => new { e.ProjectId, e.OccurredAtUtc });
            modelBuilder.Entity<SiteNoteEvent>()
                .HasOne(e => e.Note).WithMany()
                .HasForeignKey(e => e.NoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SnagReport>()
                .HasIndex(r => new { r.ProjectId, r.GeneratedAtUtc });
            modelBuilder.Entity<SnagReportSignature>()
                .HasIndex(x => x.ReportId);

            // أوامر التغيير (بند 7): لا قيد فريد على الرقم
            // (جهازان رقّما معًا = لاحقة عرض لا رفض مزامنة)،
            // وحذف مشروع/مرحلة/أمر مرتبط مقيد حتى لا يضيع
            // اعتماد موقّع تبعًا لحذف صف.
            modelBuilder.Entity<ChangeOrder>()
                .HasIndex(o => new { o.ProjectId, o.Number });
            modelBuilder.Entity<ChangeOrder>()
                .HasIndex(o => new { o.ProjectId, o.State });
            modelBuilder.Entity<ChangeOrder>()
                .HasOne(o => o.Project).WithMany()
                .HasForeignKey(o => o.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ChangeOrder>()
                .HasOne(o => o.Stage).WithMany()
                .HasForeignKey(o => o.StageId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ChangeOrderLine>()
                .HasIndex(l => new { l.ChangeOrderId, l.SortOrder });
            modelBuilder.Entity<ChangeOrderLine>()
                .HasOne(l => l.ChangeOrder).WithMany(o => o.Lines)
                .HasForeignKey(l => l.ChangeOrderId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ChangeOrderEvent>()
                .HasIndex(e => new { e.ChangeOrderId, e.OccurredAtUtc });
            modelBuilder.Entity<ChangeOrderEvent>()
                .HasIndex(e => new { e.ProjectId, e.OccurredAtUtc });
            modelBuilder.Entity<ChangeOrderEvent>()
                .HasOne(e => e.ChangeOrder).WithMany()
                .HasForeignKey(e => e.ChangeOrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // انتهاء المستندات (بند 11): حذف موظف/مهندس/سجل
            // سابق مقيد حتى لا تضيع سلسلة تجديد أو بطاقة
            // موظف تبعًا لحذف صف؛ والحدث لا يُحذف تبعًا لسجله.
            modelBuilder.Entity<DocumentExpiry>()
                .HasIndex(d => new { d.State, d.ExpiryDate });
            modelBuilder.Entity<DocumentExpiry>()
                .HasIndex(d => d.EmployeeId);
            modelBuilder.Entity<DocumentExpiry>()
                .HasOne(d => d.Employee).WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<DocumentExpiry>()
                .HasOne(d => d.Engineer).WithMany()
                .HasForeignKey(d => d.EngineerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<DocumentExpiry>()
                .HasOne(d => d.RenewedFrom).WithMany()
                .HasForeignKey(d => d.RenewedFromId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<DocumentExpiryEvent>()
                .HasIndex(e => new { e.DocumentExpiryId, e.OccurredAtUtc });
            modelBuilder.Entity<DocumentExpiryEvent>()
                .HasOne(e => e.DocumentExpiry).WithMany()
                .HasForeignKey(e => e.DocumentExpiryId)
                .OnDelete(DeleteBehavior.Restrict);

            // عروض الموردين (بند 13): حذف طلب/عرض/مورد مرتبط
            // مقيد حتى لا يضيع قرار معتمد؛ والعرض المختار
            // رابط مقيد لا يختفي تبعًا لحذف.
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasIndex(r => new { r.State, r.CreatedAtUtc });
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasOne(r => r.SiteProject).WithMany()
                .HasForeignKey(r => r.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasOne(r => r.Client).WithMany()
                .HasForeignKey(r => r.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasOne(r => r.SelectedQuote).WithMany()
                .HasForeignKey(r => r.SelectedQuoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuote>()
                .HasIndex(q => new { q.RequestId, q.SupplierId });
            modelBuilder.Entity<SupplierQuote>()
                .HasOne(q => q.Request).WithMany(r => r.Quotes)
                .HasForeignKey(q => q.RequestId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuote>()
                .HasOne(q => q.Supplier).WithMany()
                .HasForeignKey(q => q.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuote>()
                .HasOne(q => q.SupersedesQuote).WithMany()
                .HasForeignKey(q => q.SupersedesQuoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteLine>()
                .HasIndex(l => new { l.QuoteId, l.SortOrder });
            modelBuilder.Entity<SupplierQuoteLine>()
                .HasOne(l => l.Quote).WithMany(q => q.Lines)
                .HasForeignKey(l => l.QuoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteEvent>()
                .HasIndex(e => new { e.RequestId, e.OccurredAtUtc });
            modelBuilder.Entity<SupplierQuoteEvent>()
                .HasOne(e => e.Request).WithMany()
                .HasForeignKey(e => e.RequestId)
                .OnDelete(DeleteBehavior.Restrict);

            // اتحاد الملاك: كود وحدة فريد داخل اتحاده، وسطر
            // واحد لكل وحدة في المطالبة، وحذف مقيد في كل
            // الاتجاهات حتى لا يضيع تاريخ مطالبات/سداد تبعًا
            // لحذف اتحاد أو وحدة أو مطالبة.
            modelBuilder.Entity<OwnersUnit>()
                .HasIndex(u => new { u.AssociationId, u.UnitCode })
                .IsUnique();
            modelBuilder.Entity<OwnersUnit>()
                .HasOne(u => u.Association).WithMany(a => a.Units)
                .HasForeignKey(u => u.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersCharge>()
                .HasIndex(c => new { c.AssociationId, c.DueDate });
            modelBuilder.Entity<OwnersCharge>()
                .HasOne(c => c.Association).WithMany(a => a.Charges)
                .HasForeignKey(c => c.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersChargeLine>()
                .HasIndex(l => new { l.ChargeId, l.UnitId })
                .IsUnique();
            modelBuilder.Entity<OwnersChargeLine>()
                .HasIndex(l => l.UnitId);
            modelBuilder.Entity<OwnersChargeLine>()
                .HasOne(l => l.Charge).WithMany(c => c.Lines)
                .HasForeignKey(l => l.ChargeId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersChargeLine>()
                .HasOne(l => l.Unit).WithMany(u => u.ChargeLines)
                .HasForeignKey(l => l.UnitId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersPayment>()
                .HasIndex(p => new { p.ChargeLineId, p.PaidAt });
            modelBuilder.Entity<OwnersPayment>()
                .HasOne(p => p.ChargeLine).WithMany(l => l.Payments)
                .HasForeignKey(p => p.ChargeLineId)
                .OnDelete(DeleteBehavior.Restrict);
            // إدارة مستمرة: فترة خطة الرسوم الواحدة لا تتولد
            // مرتين (قيد فريد خطة+استحقاق؛ المطالبات اليدوية
            // FeePlanId فيها null فلا يقيّدها)، وحذف اتحاد/خطة
            // مرتبط بمصروفات/فترات مقيد حتى لا يضيع تاريخ
            // الصندوق أو فترات مولَّدة تبعًا لحذف صف.
            modelBuilder.Entity<OwnersCharge>()
                .HasIndex(c => new { c.FeePlanId, c.DueDate })
                .IsUnique();
            modelBuilder.Entity<OwnersCharge>()
                .HasOne(c => c.FeePlan).WithMany(f => f.Charges)
                .HasForeignKey(c => c.FeePlanId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersFeePlan>()
                .HasIndex(f => new { f.AssociationId, f.IsActive });
            modelBuilder.Entity<OwnersFeePlan>()
                .HasOne(f => f.Association).WithMany(a => a.FeePlans)
                .HasForeignKey(f => f.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersExpense>()
                .HasIndex(e => new { e.AssociationId, e.ExpenseDate });
            modelBuilder.Entity<OwnersExpense>()
                .HasOne(e => e.Association).WithMany(a => a.Expenses)
                .HasForeignKey(e => e.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);

            // مستخلصات مقاولين BOQ (بند 8): لا قيد فريد على
            // رقم المستخلص داخل الاتفاق (جهازان رقّما معًا =
            // لاحقة عرض لا رفض مزامنة)، لكن فاتورة المستخلص
            // وإشعارها الدائن بقيد فريد (مستخلص + نوع) حتى
            // لا يتضاعف الالتزام باعتماد أو عكس مكرر ولو
            // من جهازين. حذف مشروع/مرحلة/اتفاق/مستخلص مرتبط
            // مقيد حتى لا يضيع التزام معتمد تبعًا لحذف صف.
            modelBuilder.Entity<ContractorAgreement>()
                .HasIndex(a => new { a.ProjectId, a.SupplierOrContractorId });
            modelBuilder.Entity<ContractorAgreement>()
                .HasOne(a => a.Project).WithMany()
                .HasForeignKey(a => a.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ContractorAgreement>()
                .HasOne(a => a.Stage).WithMany()
                .HasForeignKey(a => a.StageId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<BoqLine>()
                .HasIndex(l => new { l.AgreementId, l.SortOrder });
            modelBuilder.Entity<BoqLine>()
                .HasOne(l => l.Agreement).WithMany(a => a.Lines)
                .HasForeignKey(l => l.AgreementId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ProgressCertificate>()
                .HasIndex(c => new { c.AgreementId, c.Number });
            modelBuilder.Entity<ProgressCertificate>()
                .HasIndex(c => new { c.AgreementId, c.State });
            modelBuilder.Entity<ProgressCertificate>()
                .HasOne(c => c.Agreement).WithMany()
                .HasForeignKey(c => c.AgreementId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<CertificateLine>()
                .HasIndex(l => new { l.CertificateId, l.SortOrder });
            modelBuilder.Entity<CertificateLine>()
                .HasOne(l => l.Certificate).WithMany(c => c.Lines)
                .HasForeignKey(l => l.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<CertificateDeduction>()
                .HasIndex(d => d.CertificateId);
            modelBuilder.Entity<CertificateDeduction>()
                .HasOne(d => d.Certificate).WithMany(c => c.Deductions)
                .HasForeignKey(d => d.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ContractorCertificateInvoice>()
                .HasIndex(i => new { i.CertificateId, i.Kind })
                .IsUnique();
            modelBuilder.Entity<ContractorCertificateInvoice>()
                .HasIndex(i => new { i.AgreementId, i.Kind });
            modelBuilder.Entity<ContractorCertificateInvoice>()
                .HasIndex(i => i.SupplierOrContractorId);
            modelBuilder.Entity<RetentionEvent>()
                .HasIndex(e => new { e.AgreementId, e.OccurredAtUtc });
            modelBuilder.Entity<CertificateEvent>()
                .HasIndex(e => new { e.CertificateId, e.OccurredAtUtc });
            modelBuilder.Entity<CertificateEvent>()
                .HasOne(e => e.Certificate).WithMany()
                .HasForeignKey(e => e.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);
            // تخصيص الدفعات إلحاقي GUID بلا مفاتيح أجنبية
            // معلنة (كأحداث الاحتجاز): حذف دفعة/اتفاق مرتبط
            // لا يمسح تصنيفًا ماليًا تبعًا، والدمج يصلح
            // الروابط بعد إعادة الترقيم (SoftLinks).
            modelBuilder.Entity<CertificatePaymentAllocation>()
                .HasIndex(a => new { a.AgreementId, a.OccurredAtUtc });
            modelBuilder.Entity<CertificatePaymentAllocation>()
                .HasIndex(a => a.SupplierPaymentId);
            modelBuilder.Entity<CertificatePaymentAllocation>()
                .HasIndex(a => a.CertificateId);

            modelBuilder.Entity<User>()
                .HasIndex(u => u.Username)
                .IsUnique();

            // حذف إشعار مبلغ تلقائي: سجل إخفاء واحد لكل
            // (نوع + كيان) حتى لا يولّد الفحص الدوري نفس
            // السبب بنفس المبلغ بعد حذفه.
            modelBuilder.Entity<NotificationDismissal>()
                .HasIndex(d => new { d.Type, d.RelatedEntityId, d.RelatedEntityType })
                .IsUnique();

            // عناصر القوالب: كل نص في القالب يقابله صف واحد فقط —
            // القيد الفريد آخر خط دفاع بعد تحقق الصفحة والكتالوج.
            modelBuilder.Entity<TemplatePlaceholderMapping>()
                .HasIndex(m => m.PlaceholderText)
                .IsUnique();

            // استشاري التربة علاقة ثانية للعميل بالمهندسين: حذف
            // المهندس لا يحذف العميل، بل يُفك الارتباط فقط (وحارس
            // الحذف في صفحة المهندسين يمنعه أصلًا ما دام مرتبطًا).
            // تسعير التراخيص المرن: أسماء المدن والأنشطة فريدة،
            // وتركيبة مدينة+نشاط+بند+تاريخ سريان لا تتكرر، وحذف
            // مدينة/نشاط مرتبط لا يمسح أسعارًا أو عملاء (تعطيل فقط).
            modelBuilder.Entity<LicenseCity>().HasIndex(c => c.Name).IsUnique();
            modelBuilder.Entity<LicenseActivity>().HasIndex(a => a.Name).IsUnique();
            modelBuilder.Entity<LicenseCostItem>()
                .HasIndex(i => new { i.LicenseCityId, i.LicenseActivityId, i.ItemName, i.EffectiveFrom })
                .IsUnique();
            modelBuilder.Entity<LicenseCostItem>()
                .HasOne(i => i.LicenseCity).WithMany()
                .HasForeignKey(i => i.LicenseCityId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<LicenseCostItem>()
                .HasOne(i => i.LicenseActivity).WithMany()
                .HasForeignKey(i => i.LicenseActivityId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Client>()
                .HasOne(c => c.LicenseCity).WithMany()
                .HasForeignKey(c => c.LicenseCityId)
                .OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<Client>()
                .HasOne(c => c.LicenseActivity).WithMany()
                .HasForeignKey(c => c.LicenseActivityId)
                .OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<LicenseCostCalculationSnapshot>()
                .HasIndex(s => new { s.ClientId, s.CreatedAtUtc });

            modelBuilder.Entity<Client>()
                .HasOne(c => c.SoilConsultantEngineer)
                .WithMany()
                .HasForeignKey(c => c.SoilConsultantEngineerId)
                .OnDelete(DeleteBehavior.SetNull);

            // ===== أتمتة أتعاب الإشراف (v1.3.00) =====
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.SiteProjectId);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.StageId);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.LicenseContractId);

            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.SupervisionContractId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.SiteProjectId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.StageId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => new { a.SourceType, a.SourceId });

            // بنود الأتعاب داخل عقد النسبة (تشطيب/فرش بنسبتين): البند
            // لا يُحذف تبعًا لعقده ولا تُحذف إسناداته تبعًا له —
            // التعطيل هو الطريق، حتى لا تضيع نسبة استحقاق قائم.
            modelBuilder.Entity<SupervisionFeeItem>()
                .HasIndex(i => i.SupervisionContractId);
            modelBuilder.Entity<SupervisionFeeItem>()
                .HasOne(i => i.SupervisionContract)
                .WithMany()
                .HasForeignKey(i => i.SupervisionContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.FeeItemId);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasOne(e => e.FeeItem).WithMany()
                .HasForeignKey(e => e.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.FeeItemId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasOne(a => a.FeeItem).WithMany()
                .HasForeignKey(a => a.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasIndex(c => c.FeeItemId);
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasOne(c => c.FeeItem).WithMany()
                .HasForeignKey(c => c.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeTermsHistory>()
                .HasIndex(t => t.FeeItemId);
            modelBuilder.Entity<SupervisionFeeTermsHistory>()
                .HasOne(t => t.FeeItem).WithMany()
                .HasForeignKey(t => t.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PurchaseInvoice>()
                .HasIndex(pi => pi.FeeItemId);
            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.FeeItem).WithMany()
                .HasForeignKey(pi => pi.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);

            // حجوزات الخامات: لا حذف متسلسل يضيع حركات أو دفعات؛
            // مفتاح عملية العميل فريد عند وجوده لمنع التكرار.
            modelBuilder.Entity<MaterialReservation>()
                .HasIndex(r => new { r.SiteProjectId, r.SupplierId });
            modelBuilder.Entity<MaterialReservation>()
                .HasOne(r => r.SiteProject).WithMany()
                .HasForeignKey(r => r.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialReservation>()
                .HasOne(r => r.Supplier).WithMany()
                .HasForeignKey(r => r.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialReservation>()
                .HasOne(r => r.FeeItem).WithMany()
                .HasForeignKey(r => r.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialReservationPayment>()
                .HasIndex(p => p.MaterialReservationId);
            modelBuilder.Entity<MaterialReservationPayment>()
                .HasIndex(p => p.ClientOperationId).IsUnique()
                .HasFilter("\"ClientOperationId\" IS NOT NULL");
            modelBuilder.Entity<MaterialReservationPayment>()
                .HasOne(p => p.MaterialReservation).WithMany(r => r.Payments)
                .HasForeignKey(p => p.MaterialReservationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialMovement>()
                .HasIndex(m => new { m.MaterialReservationId, m.Type });
            modelBuilder.Entity<MaterialMovement>()
                .HasIndex(m => m.StageId);
            modelBuilder.Entity<MaterialMovement>()
                .HasIndex(m => m.ClientOperationId).IsUnique()
                .HasFilter("\"ClientOperationId\" IS NOT NULL");
            modelBuilder.Entity<MaterialMovement>()
                .HasOne(m => m.MaterialReservation).WithMany(r => r.Movements)
                .HasForeignKey(m => m.MaterialReservationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialMovement>()
                .HasOne(m => m.Stage).WithMany()
                .HasForeignKey(m => m.StageId)
                .OnDelete(DeleteBehavior.Restrict);

            // مرايا أتعاب مصروف الموقع وتسوية التقريب (روابط ناعمة
            // بلا FK): فهرس فريد جزئي لكلٍّ منهما حاجز ازدواج بنيوي
            // — مرآة واحدة لكل مصروف ومرآة تسوية واحدة لكل عقد.
            // SupervisionFeeAccrual = 13 في TransactionType (OfficeExpense = 12).
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.SiteProjectExpenseId)
                .IsUnique()
                .HasFilter("\"Type\" = 13 AND \"SiteProjectExpenseId\" IS NOT NULL");
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.SupervisionContractId)
                .IsUnique()
                .HasFilter("\"Type\" = 13 AND \"SupervisionContractId\" IS NOT NULL " +
                           "AND \"SiteProjectExpenseId\" IS NULL " +
                           "AND \"PurchaseInvoiceId\" IS NULL");

            // دفعة واحدة قد تُوزَّع أتعابًا على بندين واستردادًا؛
            // لا تكرار لنفس (معاملة + تخصيص + بند) — الفهرس فريد
            // وقيم FeeItemId الفارغة متميزة في SQLite فيبقى منع
            // التكرار الصريح في RecordCollectionAsync هو الحارس لها.
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasIndex(c => new { c.TransactionId, c.AllocatedTo, c.FeeItemId })
                .IsUnique();
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasIndex(c => c.SupervisionContractId);

            modelBuilder.Entity<SupervisionFeeTermsHistory>()
                .HasIndex(t => t.SupervisionContractId);

            // سجل الاستحقاق دفتر أستاذ: لا يُحذف تبعًا لحذف العقد أو المشروع (حماية Append-only)
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasOne(a => a.SupervisionContract)
                .WithMany()
                .HasForeignKey(a => a.SupervisionContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasOne(a => a.SiteProject)
                .WithMany()
                .HasForeignKey(a => a.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            // ===== الشركاء وتوزيع الأرباح (v02.16.00) =====
            modelBuilder.Entity<PartnerSharePeriod>()
                .HasIndex(s => new { s.PartnerId, s.EffectiveFrom });
            modelBuilder.Entity<PartnerProjectMembership>()
                .HasIndex(m => new { m.SiteProjectId, m.PartnerId });
            modelBuilder.Entity<PartnerDistribution>()
                .HasIndex(d => new { d.Scope, d.SiteProjectId, d.PeriodFrom, d.PeriodTo });
            modelBuilder.Entity<PartnerDistributionLine>()
                .HasIndex(l => new { l.DistributionId, l.PartnerId })
                .IsUnique();
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasIndex(e => new { e.PartnerId, e.EntryDate });
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasIndex(e => e.DistributionId);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasIndex(e => e.TreasuryTransactionId);

            // دفتر الشركاء Append-only: لا حذف تبعي يمسح توزيعًا
            // مقفلًا أو قيد جارٍ تبعًا لحذف شريك/مشروع/حركة خزينة.
            modelBuilder.Entity<PartnerSharePeriod>()
                .HasOne(s => s.Partner).WithMany()
                .HasForeignKey(s => s.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerProjectMembership>()
                .HasOne(m => m.Partner).WithMany()
                .HasForeignKey(m => m.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerProjectMembership>()
                .HasOne(m => m.SiteProject).WithMany()
                .HasForeignKey(m => m.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerDistribution>()
                .HasOne(d => d.SiteProject).WithMany()
                .HasForeignKey(d => d.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerDistributionLine>()
                .HasOne(l => l.Distribution).WithMany()
                .HasForeignKey(l => l.DistributionId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerDistributionLine>()
                .HasOne(l => l.Partner).WithMany()
                .HasForeignKey(l => l.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasOne(e => e.Partner).WithMany()
                .HasForeignKey(e => e.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasOne(e => e.Distribution).WithMany()
                .HasForeignKey(e => e.DistributionId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasOne(e => e.TreasuryTransaction).WithMany()
                .HasForeignKey(e => e.TreasuryTransactionId)
                .OnDelete(DeleteBehavior.Restrict);

            // إضافة Indexes على الحقول المفتاحية لتحسين الأداء
            modelBuilder.Entity<Client>()
                .HasIndex(c => c.ClientCode);

            modelBuilder.Entity<PurchaseInvoice>()
                .HasIndex(p => new { p.InvoiceNumber, p.InvoiceDate });

            modelBuilder.Entity<SupplierPayment>()
                .HasIndex(s => new { s.TransactionNumber, s.PaymentDate });

            modelBuilder.Entity<Transaction>()
                .HasIndex(t => new { t.Date, t.ClientId });

            // ربط الوارد بعقد ترخيص (بند 18): رقم فقط بلا مفتاح أجنبي
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.ProfessionalLicenseContractId);

            modelBuilder.Entity<TreasuryTransaction>()
                .HasIndex(t => new { t.Date, t.RelatedAccountId });

            // لا زرع لحسابات مستخدمين: المدير الأول يُنشأ من شاشة أول تشغيل
            // بالاسم وكلمة المرور اللذين يختارهما صاحب البرنامج، والحسابات
            // الافتراضية التاريخية تُبطَل عبر DefaultAccountGuard.

            modelBuilder.Entity<AccountingNoteTemplate>().HasData(
                new AccountingNoteTemplate
                {
                    Id = 1,
                    TemplateName = "نوتة الحسابات الانشائية",
                    TemplateContent = "نوتة الحسابات الانشائية\n\n" +
                                      "بناء عمارة مكونة من :\n" +
                                      "ملك السيد/ة :- [اسم المالك]\n" +
                                      "رقم القطعة [رقم القطعة] - المجاورة [رقم المجاورة] - الحي [رقم الحي]\n" +
                                      "مدينة: [المدينة] - محافظة: [المحافظة]\n" +
                                      "[نوع المشروع]",
                    LastModifiedDate = DateTime.Parse("2024-01-01")
                }
            );

            modelBuilder.Entity<ClientModelConfiguration>().HasData(
                new ClientModelConfiguration
                {
                    Id = 1,
                    ModelName = "نموذج أ",
                    DefaultGroundFloorArea = 150.00m,
                    DefaultRepeatedFloorArea = 120.00m,
                    DefaultMezzanineArea = 0.00m,
                    DefaultBasementArea = 80.00m,
                    DefaultRoofRoomsArea = 30.00m,
                    DefaultWaterTankArea = 0.00m,
                    DefaultFenceLength = 40.00m,
                    HasMezzanineFloor = false,
                    LastUpdated = DateTime.Parse("2024-01-01")
                },
                new ClientModelConfiguration
                {
                    Id = 2,
                    ModelName = "نموذج ب",
                    DefaultGroundFloorArea = 200.00m,
                    DefaultRepeatedFloorArea = 180.00m,
                    DefaultMezzanineArea = 50.00m,
                    DefaultBasementArea = 100.00m,
                    DefaultRoofRoomsArea = 40.00m,
                    DefaultWaterTankArea = 10.00m,
                    DefaultFenceLength = 50.00m,
                    HasMezzanineFloor = true,
                    LastUpdated = DateTime.Parse("2024-01-01")
                },
                new ClientModelConfiguration
                {
                    Id = 3,
                    ModelName = "نموذج ج",
                    DefaultGroundFloorArea = 120.00m,
                    DefaultRepeatedFloorArea = 100.00m,
                    DefaultMezzanineArea = 0.00m,
                    DefaultBasementArea = 0.00m,
                    DefaultRoofRoomsArea = 25.00m,
                    DefaultWaterTankArea = 0.00m,
                    DefaultFenceLength = 35.00m,
                    HasMezzanineFloor = false,
                    LastUpdated = DateTime.Parse("2024-01-01")
                }
            );

            modelBuilder.Entity<Transaction>()
                .HasOne(t => t.Client)
                .WithMany(c => c.Transactions)
                .HasForeignKey(t => t.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // To-Do List Configuration
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.DueDate);

            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.IsCompleted);

            // فهارس ربط المهمة بعميل/مشروع ومصدر تكرارها: أُنشئت في
            // ترحيل 20261215090000 ولقطة النموذج، لكنها لم تكن معلنة
            // في النموذج فظهرت تغييرات معلقة (PendingModelChanges).
            // إعلانها هنا يطابق اللقطة ويُبقي الفهارس بدل حذفها.
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.ClientId);
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.SiteProjectId);
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.RecurrenceSourceId);

            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.SupplierOrContractor)
                .WithMany()
                .HasForeignKey(pi => pi.SupplierOrContractorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.Client)
                .WithMany()
                .HasForeignKey(pi => pi.ClientId)
                .OnDelete(DeleteBehavior.SetNull);

            // فاتورة الدفع المباشر مرتبطة تاريخيًا بعقد النسبة ومشروع الموقع؛
            // لا يُحذف أيٌّ منهما تبعًا ولا يُفك الربط صامتًا حتى لا تضيع
            // نسبة الأتعاب المستحقة أو إسناد تكلفة المشروع.
            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.SupervisionContract)
                .WithMany()
                .HasForeignKey(pi => pi.SupervisionContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.SiteProject)
                .WithMany()
                .HasForeignKey(pi => pi.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PurchaseInvoiceItem>()
                .HasOne(item => item.PurchaseInvoice)
                .WithMany(pi => pi.Items)
                .HasForeignKey(item => item.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SupplierPayment>()
                .HasOne(sp => sp.SupplierOrContractor)
                .WithMany()
                .HasForeignKey(sp => sp.SupplierOrContractorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<SupplierPayment>()
                .HasOne(sp => sp.PurchaseInvoice)
                .WithMany()
                .HasForeignKey(sp => sp.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.SetNull);

            // عقود العميل ودفعاتها لا تُحذف تبعًا لحذف العميل
            // (كانت Cascade بالاتفاقية لعلاقات مطلوبة): الحذف
            // ممنوع ما دام عقد/دفعة قائمًا، وحارس صفحة العملاء
            // يعدّها ويشرح قبل الوصول إلى القيد أصلًا. ترحيل
            // RestrictContractClientDelete يغيّر سلوك الحذف فقط
            // ولا يمس أي صف قائم.
            modelBuilder.Entity<ProfessionalLicenseContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ProfessionalSupervisionContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<LandLicenseContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ContractPayment>()
                .HasOne(p => p.Client).WithMany()
                .HasForeignKey(p => p.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            // تطبيق تكوينات العقود الجديدة
            modelBuilder.ApplyConfiguration(new NewContractConfiguration());
            modelBuilder.ApplyConfiguration(new LandLicenseContractConfiguration());
            modelBuilder.ApplyConfiguration(new SupervisionContractConfiguration());
            modelBuilder.ApplyConfiguration(new SupervisionItemConfiguration());

            // Workflow System Relationships
            modelBuilder.Entity<WorkflowType>()
                .HasMany(wt => wt.Templates)
                .WithOne(t => t.WorkflowType)
                .HasForeignKey(t => t.WorkflowTypeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowType>()
                .HasMany(wt => wt.Workflows)
                .WithOne(w => w.WorkflowType)
                .HasForeignKey(w => w.WorkflowTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowTemplate>()
                .HasMany(t => t.Stages)
                .WithOne(s => s.Template)
                .HasForeignKey(s => s.TemplateId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowTemplate>()
                .HasMany(t => t.Workflows)
                .WithOne(w => w.Template)
                .HasForeignKey(w => w.TemplateId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowTemplateStage>()
                .HasOne(s => s.ParentStage)
                .WithMany(s => s.SubStages)
                .HasForeignKey(s => s.ParentStageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowTemplateStage>()
                .HasMany(s => s.Steps)
                .WithOne(st => st.Stage)
                .HasForeignKey(st => st.StageId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.Client)
                .WithMany()
                .HasForeignKey(w => w.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.AssignedEngineer)
                .WithMany()
                .HasForeignKey(w => w.AssignedTo)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.CurrentStep)
                .WithMany()
                .HasForeignKey(w => w.CurrentStepId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.LicenseDetail)
                .WithOne(ld => ld.Workflow)
                .HasForeignKey<LicenseDetail>(ld => ld.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Stages)
                .WithOne(s => s.Workflow)
                .HasForeignKey(s => s.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Steps)
                .WithOne(s => s.Workflow)
                .HasForeignKey(s => s.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.History)
                .WithOne(h => h.Workflow)
                .HasForeignKey(h => h.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Attachments)
                .WithOne(a => a.Workflow)
                .HasForeignKey(a => a.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowStage>()
                .HasOne(s => s.ParentStage)
                .WithMany(s => s.SubStages)
                .HasForeignKey(s => s.ParentStageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStage>()
                .HasMany(s => s.Steps)
                .WithOne(st => st.Stage)
                .HasForeignKey(st => st.StageId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowStep>()
                .HasOne(s => s.AssignedEngineer)
                .WithMany()
                .HasForeignKey(s => s.AssignedTo)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<WorkflowHistory>()
                .HasOne(h => h.User)
                .WithMany()
                .HasForeignKey(h => h.UserId)
                .OnDelete(DeleteBehavior.SetNull);

            // Authority and WorkflowMovement Relationships
            modelBuilder.Entity<Authority>()
                .HasMany(a => a.Movements)
                .WithOne(m => m.Authority)
                .HasForeignKey(m => m.AuthorityId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowMovement>()
                .HasOne(m => m.Workflow)
                .WithMany(w => w.Movements)
                .HasForeignKey(m => m.WorkflowId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowMovement>()
                .HasOne(m => m.Step)
                .WithMany(s => s.Movements)
                .HasForeignKey(m => m.StepId)
                .OnDelete(DeleteBehavior.Restrict);

            // Indexes for WorkflowMovement
            modelBuilder.Entity<WorkflowMovement>()
                .HasIndex(m => m.WorkflowId);

            modelBuilder.Entity<WorkflowMovement>()
                .HasIndex(m => m.OccurredAt);

            // Update Workflow Steps Cascade to Restrict
            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Steps)
                .WithOne(s => s.Workflow)
                .HasForeignKey(s => s.WorkflowId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStage>()
                .HasMany(s => s.Steps)
                .WithOne(st => st.Stage)
                .HasForeignKey(st => st.StageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStep>()
                .HasMany(s => s.History)
                .WithOne(h => h.Step)
                .HasForeignKey(h => h.StepId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStep>()
                .HasMany(s => s.Attachments)
                .WithOne(a => a.Step)
                .HasForeignKey(a => a.StepId)
                .OnDelete(DeleteBehavior.Restrict);

            // Seed Workflow Types
            var seedDate = new DateTime(2024, 1, 1);
            modelBuilder.Entity<WorkflowType>().HasData(
                new WorkflowType { Id = 1, Name = "ترخيص", Description = "ترخيص البناء والهدم", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 2, Name = "تصالح", Description = "تقنين أوضاع المباني المخالفة", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 3, Name = "إعادة التغطية التأمينية", Description = "تغطية تأمينية للمباني", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 4, Name = "تصريح الحفر", Description = "تصريح حفر الأساسات", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 5, Name = "جواب التعدين", Description = "جواب رد من هيئة التعدين", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 6, Name = "تقديم الكهرباء", Description = "طلب تقدم كهرباء للعقار", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 7, Name = "تقديم المياه", Description = "طلب تقدم مياه للعقار", IsActive = true, CreatedAt = seedDate }
            );

            // Seed License Template
            var licenseTemplate = new WorkflowTemplate
            {
                Id = 1,
                Name = "قالب الترخيص الافتراضي",
                Description = "قالب معياري لمعاملات الترخيص",
                WorkflowTypeId = 1,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(licenseTemplate);

            // Seed License Template Stages
            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 1, TemplateId = 1, Name = "التجهيز والتصميم الفني", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 2, TemplateId = 1, Name = "بيان الصلاحية", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 3, TemplateId = 1, Name = "المجمعه العشرية", SortOrder = 3, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 4, TemplateId = 1, Name = "تجهيز ملف الترخيص", SortOrder = 4, IsRequired = true, Weight = 1.0m }
            );

            // Seed License Template Steps
            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                // التجهيز والتصميم الفني
                new WorkflowTemplateStep { Id = 1, StageId = 1, Name = "التصميم المعماري", SortOrder = 1, IsRequired = true, Weight = 2.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 2, StageId = 1, Name = "التصميم الإنشائي", SortOrder = 2, IsRequired = true, Weight = 2.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 3, StageId = 1, Name = "جسات التربة", SortOrder = 3, IsRequired = true, Weight = 1.5m, ExpectedDays = 5 },
                new WorkflowTemplateStep { Id = 4, StageId = 1, Name = "طباعة اللوحات", SortOrder = 4, IsRequired = true, Weight = 0.5m, ExpectedDays = 2 },
                new WorkflowTemplateStep { Id = 5, StageId = 1, Name = "الموقف التنفيذي", SortOrder = 5, IsRequired = true, Weight = 0.5m, ExpectedDays = 3 },

                // بيان الصلاحية
                new WorkflowTemplateStep { Id = 6, StageId = 2, Name = "تقديم الطلب", SortOrder = 1, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 7, StageId = 2, Name = "استلام الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 14 },

                // المجمعه العشرية
                new WorkflowTemplateStep { Id = 8, StageId = 3, Name = "تقديم الطلب", SortOrder = 1, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 9, StageId = 3, Name = "متابعة الطلب", SortOrder = 2, IsRequired = true, Weight = 2.0m, ExpectedDays = 30 },
                new WorkflowTemplateStep { Id = 10, StageId = 3, Name = "دفع الرسوم", SortOrder = 3, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 11, StageId = 3, Name = "عمل التعديلات", SortOrder = 4, IsRequired = true, Weight = 1.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 12, StageId = 3, Name = "استلام الطلب", SortOrder = 5, IsRequired = true, Weight = 0.5m, ExpectedDays = 3 },

                // تجهيز ملف الترخيص
                new WorkflowTemplateStep { Id = 13, StageId = 4, Name = "طباعة اللوحات", SortOrder = 1, IsRequired = true, Weight = 0.5m, ExpectedDays = 2 },
                new WorkflowTemplateStep { Id = 14, StageId = 4, Name = "الموقف التنفيذي", SortOrder = 2, IsRequired = true, Weight = 0.5m, ExpectedDays = 3 },
                new WorkflowTemplateStep { Id = 15, StageId = 4, Name = "تجهيز ملف الترخيص", SortOrder = 3, IsRequired = true, Weight = 1.5m, ExpectedDays = 5 },
                new WorkflowTemplateStep { Id = 16, StageId = 4, Name = "رفع الأوراق أونلاين", SortOrder = 4, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 17, StageId = 4, Name = "تقديم الملف الورقي", SortOrder = 5, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 18, StageId = 4, Name = "دفع رسوم الترخيص", SortOrder = 6, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 19, StageId = 4, Name = "استلام الترخيص", SortOrder = 7, IsRequired = true, Weight = 1.0m, ExpectedDays = 7 }
            );

            // Seed Reconciliation Template (تصالح)
            var reconciliationTemplate = new WorkflowTemplate
            {
                Id = 2,
                Name = "قالب التصالح الافتراضي",
                Description = "قالب معياري لمعاملات التصالح",
                WorkflowTypeId = 2,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(reconciliationTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 5, TemplateId = 2, Name = "التحضير والمراجعة", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 6, TemplateId = 2, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 7, TemplateId = 2, Name = "متابعة الطلب", SortOrder = 3, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 8, TemplateId = 2, Name = "استلام القرار", SortOrder = 4, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 20, StageId = 5, Name = "مراجعة المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 3 },
                new WorkflowTemplateStep { Id = 21, StageId = 5, Name = "إعداد الملف", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 5 },
                new WorkflowTemplateStep { Id = 22, StageId = 6, Name = "تقديم للجهة المختصة", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 23, StageId = 6, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 24, StageId = 7, Name = "متابعة المعاينة", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 14 },
                new WorkflowTemplateStep { Id = 25, StageId = 7, Name = "الرد على الملاحظات", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 26, StageId = 8, Name = "استلام قرار التصالح", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 3 }
            );

            // Seed Authorities
            modelBuilder.Entity<Authority>().HasData(
                new Authority { Id = 1, Name = "مكتب المهندس", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 2, Name = "نقابة المهندسين", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 3, Name = "الجهاز", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 4, Name = "الحماية المدنية", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 5, Name = "شركة التأمين", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 6, Name = "شركة الكهرباء", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 7, Name = "شركة المياه", IsActive = true, CreatedAt = seedDate }
            );

            // Seed Insurance Template (إعادة التغطية التأمينية)
            var insuranceTemplate = new WorkflowTemplate
            {
                Id = 3,
                Name = "قالب التغطية التأمينية الافتراضي",
                Description = "قالب معياري لمعاملات التغطية التأمينية",
                WorkflowTypeId = 3,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(insuranceTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 9, TemplateId = 3, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 10, TemplateId = 3, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 11, TemplateId = 3, Name = "استلام الوثيقة", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 27, StageId = 9, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 28, StageId = 9, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 29, StageId = 10, Name = "تقديم لشركة التأمين", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 30, StageId = 10, Name = "دفع قسط التأمين", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 31, StageId = 11, Name = "استلام وثيقة التأمين", SortOrder = 1, IsRequired = true, Weight = 1.0m }
            );

            // Seed Excavation Template (تصريح الحفر)
            var excavationTemplate = new WorkflowTemplate
            {
                Id = 4,
                Name = "قالب تصريح الحفر الافتراضي",
                Description = "قالب معياري لمعاملات تصريح الحفر",
                WorkflowTypeId = 4,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(excavationTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 12, TemplateId = 4, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 13, TemplateId = 4, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 14, TemplateId = 4, Name = "استلام التصريح", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 32, StageId = 12, Name = "جسات التربة", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 33, StageId = 12, Name = "إعداد المخططات", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 34, StageId = 13, Name = "تقديم للجهة المختصة", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 35, StageId = 13, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 36, StageId = 14, Name = "استلام تصريح الحفر", SortOrder = 1, IsRequired = true, Weight = 1.0m }
            );

            // Seed Mining Template (جواب التعدين)
            var miningTemplate = new WorkflowTemplate
            {
                Id = 5,
                Name = "قالب جواب التعدين الافتراضي",
                Description = "قالب معياري لمعاملات جواب التعدين",
                WorkflowTypeId = 5,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(miningTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 15, TemplateId = 5, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 16, TemplateId = 5, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 17, TemplateId = 5, Name = "استلام الجواب", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 37, StageId = 15, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 38, StageId = 15, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 39, StageId = 16, Name = "تقديم لهيئة التعدين", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 40, StageId = 16, Name = "متابعة الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 41, StageId = 17, Name = "استلام جواب التعدين", SortOrder = 1, IsRequired = true, Weight = 1.0m }
            );

            // Seed Electricity Template (تقديم الكهرباء)
            var electricityTemplate = new WorkflowTemplate
            {
                Id = 6,
                Name = "قالب تقديم الكهرباء الافتراضي",
                Description = "قالب معياري لمعاملات تقديم الكهرباء",
                WorkflowTypeId = 6,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(electricityTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 18, TemplateId = 6, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 19, TemplateId = 6, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 20, TemplateId = 6, Name = "التركيب", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 42, StageId = 18, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 43, StageId = 18, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 44, StageId = 19, Name = "تقديم لشركة الكهرباء", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 45, StageId = 19, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 46, StageId = 20, Name = "جدولة التركيب", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 47, StageId = 20, Name = "تركيب العداد", SortOrder = 2, IsRequired = true, Weight = 1.0m }
            );

            // Seed Water Template (تقديم المياه)
            var waterTemplate = new WorkflowTemplate
            {
                Id = 7,
                Name = "قالب تقديم المياه الافتراضي",
                Description = "قالب معياري لمعاملات تقديم المياه",
                WorkflowTypeId = 7,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(waterTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 21, TemplateId = 7, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 22, TemplateId = 7, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 23, TemplateId = 7, Name = "التركيب", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 48, StageId = 21, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 49, StageId = 21, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 50, StageId = 22, Name = "تقديم لشركة المياه", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 51, StageId = 22, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 52, StageId = 23, Name = "جدولة التركيب", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 53, StageId = 23, Name = "تركيب العداد", SortOrder = 2, IsRequired = true, Weight = 1.0m }
            );
        }

        /// <summary>
        /// Seeds sample/dummy data for testing purposes
        /// Call this method when user clicks "Reset to Factory Defaults"
        /// </summary>
        public async Task SeedSampleDataAsync()
        {
            // Seed sample clients
            if (!Clients.Any())
            {
                Clients.AddRange(
                    new Client { ID = 1, OwnerName = "العميل الأول", ClientCode = "C001", PhoneNumber = "01012345678", IDCardNumber = "12345678901234", Address = "شارع الحرية", CityAndGovernorate = "القاهرة", Profession = "مهندس", PieceNumber = "أ", NeighborhoodNumber = "حي النخيل", DistrictNumber = "منطقة 10", Model = "أ", BasementCount = 1, GroundFloor = 1, RepeatedFloors = 3, RoofRooms = 1, HasWaterTank = true, HasMezzanineFloor = false, LandArea = 200, LandLength = 20, LandWidth = 10 },
                    new Client { ID = 2, OwnerName = "العميل الثاني", ClientCode = "C002", PhoneNumber = "01123456789", IDCardNumber = "98765432109876", Address = "طريق الكورنيش", CityAndGovernorate = "الإسكندرية", Profession = "طبيب", PieceNumber = "متميز", NeighborhoodNumber = "حي الزهور", DistrictNumber = "20", Model = "ب", BasementCount = 0, GroundFloor = 1, RepeatedFloors = 5, RoofRooms = 0, HasWaterTank = false, HasMezzanineFloor = true, LandArea = 300, LandLength = 15, LandWidth = 20 },
                    new Client { ID = 3, OwnerName = "العميل الثالث", ClientCode = "C003", PhoneNumber = "01234567890", IDCardNumber = "11223344556677", Address = "شارع النيل", CityAndGovernorate = "الجيزة", Profession = "محاسب", PieceNumber = "ج1", NeighborhoodNumber = "حي الأهرام", DistrictNumber = "30", Model = "ج1", BasementCount = 2, GroundFloor = 1, RepeatedFloors = 4, RoofRooms = 2, HasWaterTank = true, HasMezzanineFloor = true, LandArea = 250, LandLength = 25, LandWidth = 10 }
                );
            }

            // Seed sample transactions
            if (!Transactions.Any())
            {
                Transactions.AddRange(
                    new Transaction { ID = 1, Item = "دفعة أولى", Amount = 1500.00m, Date = DateTime.Parse("2024-01-15"), Notes = "دفعة مقدمة للعميل الأول", Type = TransactionType.Income, ClientId = 1 },
                    new Transaction { ID = 2, Item = "مصروفات شراء", Amount = 500.00m, Date = DateTime.Parse("2024-02-01"), Notes = "شراء مواد للعميل الأول", Type = TransactionType.Expense, ClientId = 1 },
                    new Transaction { ID = 3, Item = "دفعة ثانية", Amount = 2000.00m, Date = DateTime.Parse("2024-03-10"), Notes = "دفعة لخدمة العميل الثاني", Type = TransactionType.Income, ClientId = 2 }
                );
            }

            // Seed sample engineer
            if (!Engineers.Any())
            {
                Engineers.Add(
                    new Engineer
                    {
                        Id = 1,
                        Name = "م. أحمد محمود",
                        EngineeringRegistry = "12345/2020",
                        SyndicateRegistration = "نقابة المهندسين المصرية - 54321",
                        StampImagePath = null,
                        SignatureImagePath = null
                    }
                );
            }

            // Seed sample license costs
            if (!LicenseCostItems.Any())
            {
                LicenseCostItems.AddRange(
                    new LicenseCostItem { Id = 1, ItemName = "طول السور", UnitPrice = 50.00m, LastUpdated = DateTime.Parse("2024-01-01") },
                    new LicenseCostItem { Id = 2, ItemName = "مسطح البدروم", UnitPrice = 200.00m, LastUpdated = DateTime.Parse("2024-01-01") },
                    new LicenseCostItem { Id = 3, ItemName = "مسطح الميزانين", UnitPrice = 180.00m, LastUpdated = DateTime.Parse("2024-01-01") },
                    new LicenseCostItem { Id = 4, ItemName = "مسطح الدور الارضي", UnitPrice = 250.00m, LastUpdated = DateTime.Parse("2024-01-01") },
                    new LicenseCostItem { Id = 5, ItemName = "مسطح الدور المتكرر", UnitPrice = 220.00m, LastUpdated = DateTime.Parse("2024-01-01") },
                    new LicenseCostItem { Id = 6, ItemName = "غرف السطح", UnitPrice = 150.00m, LastUpdated = DateTime.Parse("2024-01-01") },
                    new LicenseCostItem { Id = 7, ItemName = "الخزان الارضي", UnitPrice = 5000.00m, LastUpdated = DateTime.Parse("2024-01-01") }
                );
            }

            await SaveChangesAsync();
        }
    }
}