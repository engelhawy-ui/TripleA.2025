// مجموعات الكيانات وتهيئة الاتصال وWAL ومسار القاعدة وهيكل OnModelCreating.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {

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

        // مقدم خدمة: نوع طرف مستقل بجداوله فقط — خدمات مسندة
        // بأجر ومدفوع ومتبقي وكشف حساب، وربط عميل/عقد للمتابعة
        // فقط بلا قيد على أي حساب قائم
        public DbSet<ServiceProvider> ServiceProviders { get; set; }
        public DbSet<ServiceProviderAssignment> ServiceProviderAssignments { get; set; }
        public DbSet<ServiceProviderPayment> ServiceProviderPayments { get; set; }

        public DbSet<QuantityTakeoff> QuantityTakeoffs { get; set; }
        public DbSet<BrickMaterial> BrickMaterials { get; set; }
        public DbSet<Wall> Walls { get; set; }
        public DbSet<WallDeduction> WallDeductions { get; set; }


        // خطة 4 — الحفظ الدائم الأساسي: جداول جديدة فقط
        // (20261228010000_AddPlan4Persistence) بلا مساس بأي
        // جدول قائم؛ التهيئة من configurations الجاهزة في
        // OnModelCreating أدناه.
        // GL — دفتر الأستاذ العام وفتراته (4)
        public DbSet<GlAccountEntity> Plan4GlAccounts { get; set; }
        public DbSet<GlJournalEntryEntity> Plan4GlJournalEntries { get; set; }
        public DbSet<GlJournalLineEntity> Plan4GlJournalLines { get; set; }
        public DbSet<GlPeriodEntity> Plan4GlPeriods { get; set; }
        // العمليات — CRM وETA وHR وضبط الموقع والمالية (28)
        public DbSet<Plan4CrmOpportunityEntity> Plan4CrmOpportunities { get; set; }
        public DbSet<Plan4CrmFollowUpEntity> Plan4CrmFollowUps { get; set; }
        public DbSet<Plan4CrmOpportunityStageChangeEntity> Plan4CrmOpportunityStageChanges { get; set; }
        public DbSet<Plan4CrmOfferEntity> Plan4CrmOffers { get; set; }
        public DbSet<Plan4CrmOfferLineEntity> Plan4CrmOfferLines { get; set; }
        public DbSet<Plan4EtaDocumentEntity> Plan4EtaDocuments { get; set; }
        public DbSet<Plan4EtaDocumentTransitionEntity> Plan4EtaDocumentTransitions { get; set; }
        public DbSet<Plan4EtaSubmissionReceiptEntity> Plan4EtaSubmissionReceipts { get; set; }
        public DbSet<Plan4HrPayrollRunEntity> Plan4HrPayrollRuns { get; set; }
        public DbSet<Plan4HrPayslipEntity> Plan4HrPayslips { get; set; }
        public DbSet<Plan4HrPayslipLineEntity> Plan4HrPayslipLines { get; set; }
        public DbSet<Plan4HrWorkCalendarEntity> Plan4HrWorkCalendars { get; set; }
        public DbSet<Plan4HrHolidayEntity> Plan4HrHolidays { get; set; }
        public DbSet<Plan4HrLeavePolicyEntity> Plan4HrLeavePolicies { get; set; }
        public DbSet<Plan4HrLeaveRequestEntity> Plan4HrLeaveRequests { get; set; }
        public DbSet<Plan4HrTimesheetEntryEntity> Plan4HrTimesheetEntries { get; set; }
        public DbSet<Plan4HrEngineerCapacityEntity> Plan4HrEngineerCapacities { get; set; }
        public DbSet<Plan4SiteControlItemEntity> Plan4SiteControlItems { get; set; }
        public DbSet<Plan4SiteControlEvidenceEntity> Plan4SiteControlEvidence { get; set; }
        public DbSet<Plan4SiteControlHistoryEntity> Plan4SiteControlHistory { get; set; }
        public DbSet<Plan4SiteEscalationOutboxEntity> Plan4SiteEscalationOutbox { get; set; }
        public DbSet<Plan4FinanceCommitmentEntity> Plan4FinanceCommitments { get; set; }
        public DbSet<Plan4FinanceCommitmentMovementEntity> Plan4FinanceCommitmentMovements { get; set; }
        public DbSet<Plan4FinanceOpenItemEntity> Plan4FinanceOpenItems { get; set; }
        public DbSet<Plan4FinanceOpenItemAllocationEntity> Plan4FinanceOpenItemAllocations { get; set; }
        public DbSet<Plan4FinanceRetentionEntity> Plan4FinanceRetentions { get; set; }
        public DbSet<Plan4FinanceRetentionMovementEntity> Plan4FinanceRetentionMovements { get; set; }
        public DbSet<Plan4FinanceRetentionTrancheEntity> Plan4FinanceRetentionTranches { get; set; }
        // اتحاد الملاك — صناديق وحوكمة وصيانة وتحصيل وميزانية وإقفال (32)
        public DbSet<Plan4OwnersAssociation> Plan4OwnersAssociations { get; set; }
        public DbSet<Plan4OwnersUnit> Plan4OwnersUnits { get; set; }
        public DbSet<Plan4OwnersFund> Plan4OwnersFunds { get; set; }
        public DbSet<Plan4OwnersClaim> Plan4OwnersClaims { get; set; }
        public DbSet<Plan4OwnersReceipt> Plan4OwnersReceipts { get; set; }
        public DbSet<Plan4OwnersReceiptAllocation> Plan4OwnersReceiptAllocations { get; set; }
        public DbSet<Plan4OwnersFundExpense> Plan4OwnersFundExpenses { get; set; }
        public DbSet<Plan4OwnersFundTransfer> Plan4OwnersFundTransfers { get; set; }
        public DbSet<Plan4OwnersAdvanceRefund> Plan4OwnersAdvanceRefunds { get; set; }
        public DbSet<Plan4OwnersAdvanceRefundSource> Plan4OwnersAdvanceRefundSources { get; set; }
        public DbSet<Plan4OwnersQuorumRule> Plan4OwnersQuorumRules { get; set; }
        public DbSet<Plan4OwnersMeeting> Plan4OwnersMeetings { get; set; }
        public DbSet<Plan4OwnersMeetingAgendaItem> Plan4OwnersMeetingAgendaItems { get; set; }
        public DbSet<Plan4OwnersProxyGrant> Plan4OwnersProxyGrants { get; set; }
        public DbSet<Plan4OwnersMeetingAttendance> Plan4OwnersMeetingAttendances { get; set; }
        public DbSet<Plan4OwnersResolution> Plan4OwnersResolutions { get; set; }
        public DbSet<Plan4OwnersResolutionBallot> Plan4OwnersResolutionBallots { get; set; }
        public DbSet<Plan4OwnersMaintenancePlan> Plan4OwnersMaintenancePlans { get; set; }
        public DbSet<Plan4OwnersMaintenanceChecklistItem> Plan4OwnersMaintenanceChecklistItems { get; set; }
        public DbSet<Plan4OwnersMaintenanceCompletion> Plan4OwnersMaintenanceCompletions { get; set; }
        public DbSet<Plan4OwnersMaintenanceCompletionItem> Plan4OwnersMaintenanceCompletionItems { get; set; }
        public DbSet<Plan4OwnersWorkOrder> Plan4OwnersWorkOrders { get; set; }
        public DbSet<Plan4OwnersCollectionPolicy> Plan4OwnersCollectionPolicies { get; set; }
        public DbSet<Plan4OwnersInstallmentPlan> Plan4OwnersInstallmentPlans { get; set; }
        public DbSet<Plan4OwnersBudget> Plan4OwnersBudgets { get; set; }
        public DbSet<Plan4OwnersBudgetLine> Plan4OwnersBudgetLines { get; set; }
        public DbSet<Plan4OwnersVendor> Plan4OwnersVendors { get; set; }
        public DbSet<Plan4OwnersVendorContract> Plan4OwnersVendorContracts { get; set; }
        public DbSet<Plan4OwnersVendorInvoice> Plan4OwnersVendorInvoices { get; set; }
        public DbSet<Plan4OwnersBankAccount> Plan4OwnersBankAccounts { get; set; }
        public DbSet<Plan4OwnersBankStatementLine> Plan4OwnersBankStatementLines { get; set; }
        public DbSet<Plan4OwnersPeriodClose> Plan4OwnersPeriodCloses { get; set; }
        // اتحاد الملاك — أشخاص وملكية وصناديق بحسابات وخطط رسوم (مهام 54/55/56)
        public DbSet<Plan4OwnersPerson> Plan4OwnersPeople { get; set; }
        public DbSet<Plan4OwnersUnitOwnership> Plan4OwnersUnitOwnerships { get; set; }
        public DbSet<Plan4OwnersFundOpeningRecord> Plan4OwnersFundOpeningRecords { get; set; }
        public DbSet<Plan4OwnersFundAccountLink> Plan4OwnersFundAccountLinks { get; set; }
        public DbSet<Plan4OwnersFeePlan> Plan4OwnersFeePlans { get; set; }
        public DbSet<Plan4OwnersFeePlanVersion> Plan4OwnersFeePlanVersions { get; set; }
        public DbSet<Plan4OwnersFeePlanComponent> Plan4OwnersFeePlanComponents { get; set; }
        public DbSet<Plan4OwnersFeeCorrectionNotice> Plan4OwnersFeeCorrectionNotices { get; set; }
        // اتحاد الملاك — أصول مشتركة وجسر أتعاب إدارة (59/60)
        public DbSet<Plan4OwnersAsset> Plan4OwnersAssets { get; set; }
        public DbSet<Plan4OwnersManagementFeeBridge> Plan4OwnersManagementFeeBridges { get; set; }
        // بوابة العميل/الاتحاد وواجهة API (76/77): منح وطلبات
        // وإشعارات دفع وصيانة ومستندات وإعلانات وعدم تكرار
        // وتدقيق — ينشئها 20261228130000_AddPlan4PortalTables.
        public DbSet<Plan4PortalGrantEntity> Plan4PortalGrants { get; set; }
        public DbSet<Plan4PortalClientRequestEntity> Plan4PortalClientRequests { get; set; }
        public DbSet<Plan4PortalPaymentNotificationEntity> Plan4PortalPaymentNotifications { get; set; }
        public DbSet<Plan4PortalMaintenanceRequestEntity> Plan4PortalMaintenanceRequests { get; set; }
        public DbSet<Plan4PortalDocumentEntity> Plan4PortalDocuments { get; set; }
        public DbSet<Plan4PortalIdempotencyEntity> Plan4PortalIdempotencyRecords { get; set; }
        public DbSet<Plan4PortalAuditEntity> Plan4PortalAuditEntries { get; set; }
        public DbSet<Plan4PortalAnnouncementEntity> Plan4PortalAnnouncements { get; set; }
        // مهمة 46: تسلسلات الترقيم التجاري بدل Max+1.
        public DbSet<Plan4NumberSequenceEntity> Plan4NumberSequences { get; set; }
        // نقطتا Claude 1+2: فترات محاسبية فعلية وأحداثها الإلحاقية.
        public DbSet<AccountingPeriod> AccountingPeriods { get; set; }
        public DbSet<AccountingPeriodEvent> AccountingPeriodEvents { get; set; }
        // نقطة Claude 8: جدول اعتمادات تجاوز الرصيد المستقل
        // الإلحاقي (شاشة الاعتمادات وحدّا التجاوز).
        public DbSet<BalanceOverrunApproval> BalanceOverrunApprovals { get; set; }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            // النموذج يختلف بين المزوّدين (أنواع PostgreSQL
            // وفلاتر SQL) فمفتاح كاش النموذج يحمل اسم المزوّد،
            // وإلا ورث سياقٌ نموذجَ مزوّد آخر في العملية نفسها
            // (تشغيل PostgreSQL واختبار/استيراد SQLite معًا).
            optionsBuilder.ReplaceService<IModelCacheKeyFactory,
                ProviderModelCacheKeyFactory>();

            // PostgreSQL هي قاعدة التشغيل الأساسية (قرار
            // 2026-12-28 للبيع على سيرفر نديره). خيارات صريحة
            // وحدها تفتح غيرها: اختبار معزول أو استيراد ملف
            // SQLite قديم؛ وغياب إعداد/سرّ PostgreSQL خطأ
            // صريح يوقف البدء، لا إنشاء database.db صامتًا.
            if (!optionsBuilder.IsConfigured)
            {
                if (AppProfile.IsTrial)
                {
                    // استثناء صريح وحيد: نسخة تجريبية برتابل
                    // معزولة بعلامتها وبيانات وهمية، لا إنتاج
                    // ولا بيع. أي تشغيل عادي PostgreSQL فقط.
                    string trialPath = DataMigration.GetDatabasePath();
                    string? trialDir = Path.GetDirectoryName(trialPath);
                    if (!string.IsNullOrEmpty(trialDir))
                        Directory.CreateDirectory(trialDir);
                    optionsBuilder.UseSqlite(
                        SqliteConnectionStrings.ForPath(trialPath));
                }
                else
                {
                    var (settings, secret) = PostgresRuntimeProvider
                        .RequireEffectiveConfiguration();
                    // نقطة 5: سياق جلسة RLS من المستخدم
                    // المسجل لحظة فتح كل اتصال (app.* +
                    // تدقيق). قبل الدخول لا هوية وقيم فارغة
                    // صراحة؛ آمن ما لم يُطبّق سكربت RLS،
                    // وتطبيقه بوابته حلّ ما قبل الدخول أولًا
                    // (docs/CLAUDE-FIX-5-SERVER-SECURITY.md).
                    PostgresRuntimeProvider.Configure(
                        optionsBuilder, settings, secret,
                        CurrentUserSessionIdentity.Current);
                }
            }
        }

        /// <summary>
        /// توافق قديم: WAL في PostgreSQL إعداد خادم (أرشفة
        /// ونسخ مركزي) لا أمر عميل، وملف SQLite لم يعد قاعدة
        /// تشغيل فلا يُنشأ هنا. أبقيت الطريقة حتى لا تنكسر
        /// نداءات البدء أثناء انتقال بقية الأسطح.
        /// </summary>
        public static void EnableWalMode()
        {
        }

        /// <summary>مفتاح كاش نموذج يفرّق بين مزوّدي القاعدة.</summary>
        private sealed class ProviderModelCacheKeyFactory
            : IModelCacheKeyFactory
        {
            public object Create(DbContext context, bool designTime)
                => (context.GetType(),
                    context.Database.ProviderName,
                    designTime);
        }
    }
    public partial class AppDbContext
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // ترتيب المراحل هو ترتيب العبارات الأصلي حرفيًا؛
            // كل مرحلة قطعة متتابعة من جسم الدالة كما كان.
            ConfigureModelIndexesAndFees(modelBuilder);
            ConfigureModelReservationsPartnersContracts(modelBuilder);
            ConfigureModelWorkflow(modelBuilder);
            ConfigureModelSeed(modelBuilder);
            // خطة 4 — الحفظ الدائم الأساسي: configurations
            // الجاهزة كما هي (GL ثم العمليات ثم اتحاد الملاك)؛
            // جداول Plan4* جديدة فقط في Migration إضافية واحدة.
            modelBuilder.ConfigurePlan4GlEntities();
            Plan4OperationsModel.Configure(modelBuilder);
            Plan4OwnersModelConfiguration.Configure(modelBuilder);
            Plan4OwnersCollectionBudgetModelConfiguration
                .Configure(modelBuilder);
            Plan4OwnersPeopleFundsFeePlansModelConfiguration
                .Configure(modelBuilder);
            Plan4OwnersAssetsShadowModelConfiguration
                .Configure(modelBuilder);
            modelBuilder.ConfigurePlan4PortalEntities();
            modelBuilder.ConfigurePlan4NumberSequences();
            // نقطة Claude 4 مرحلة أولى: RowVersion توكن
            // تزامن على الجداول المالية القديمة الخمسة.
            LegacyFinancialConcurrencyConfiguration
                .Configure(modelBuilder);
            // نقطتا Claude 1+2: قفل فترات فعلي وعكس بدل حذف.
            AccountingPeriodAndReversalConfiguration
                .Configure(modelBuilder);
            // نقطة Claude 8: فهارس جدول اعتمادات التجاوز.
            BalanceOverrunApprovalConfiguration
                .Configure(modelBuilder);

            // PostgreSQL: تواريخ البرنامج ساعة حائط محلية كما
            // كانت في SQLite (DateTime.Now في كل مكان)، فالنوع
            // timestamp without time zone لا timestamptz الذي
            // يرفض قيمًا بلا Kind=Utc ويحوّل المعنى. تحويل
            // شامل لUTC قرار منفصل لاحق بترحيل بيانات، لا
            // أثر جانبي لتبديل المزوّد.
            if (Database.ProviderName?.Contains(
                    "Npgsql", StringComparison.Ordinal) == true)
            {
                // قاعدة مستقلة لكل عميل على السيرفر المُدار،
                // وداخلها مخطط triplea واحد ثابت: عزل ونسخ
                // واستعادة لكل عميل بلا خلط جداول في public.
                modelBuilder.HasDefaultSchema("triplea");
                foreach (var entity in modelBuilder.Model
                             .GetEntityTypes())
                {
                    foreach (var property in entity.GetProperties())
                    {
                        var clr = Nullable.GetUnderlyingType(
                            property.ClrType) ?? property.ClrType;
                        if (clr == typeof(DateTime))
                            property.SetColumnType(
                                "timestamp without time zone");
                        else if (clr == typeof(DateTimeOffset))
                            property.SetColumnType(
                                "timestamp with time zone");
                        else if (clr == typeof(decimal))
                        {
                            // دقة عشرية صريحة قبل خط أساس
                            // PostgreSQL: المبالغ numeric(18,4)
                            // حتى لا يُقرّب نقل الأرقام القائمة
                            // صامتًا، والنسب/المعدلات/الكميات
                            // والأوزان والأبعاد numeric(18,6).
                            // أي دقة مضبوطة صراحة في configuration
                            // تبقى كما هي، ونوع عمود صريح
                            // decimal(p,s) يُحترم ويُطبَّع إلى
                            // numeric(p,s)؛ وأنواع SQLite القديمة
                            // (REAL/TEXT) لا تعبر إلى PostgreSQL.
                            string name = property.Name;
                            bool ratioLike =
                                name.Contains("Percent",
                                    StringComparison.Ordinal)
                                || name.Contains("Rate",
                                    StringComparison.Ordinal)
                                || name.Contains("Ratio",
                                    StringComparison.Ordinal)
                                || name.Contains("Fraction",
                                    StringComparison.Ordinal)
                                || name.Contains("Weight",
                                    StringComparison.Ordinal)
                                || name.Contains("Quantity",
                                    StringComparison.Ordinal)
                                || name.Contains("Hours",
                                    StringComparison.Ordinal)
                                || name.Contains("Area",
                                    StringComparison.Ordinal)
                                || name.Contains("Length",
                                    StringComparison.Ordinal)
                                || name.Contains("Width",
                                    StringComparison.Ordinal)
                                || name.Contains("Factor",
                                    StringComparison.Ordinal)
                                || name.Contains("Constant",
                                    StringComparison.Ordinal);
                            string? columnType =
                                property.GetColumnType();
                            var explicitType =
                                System.Text.RegularExpressions.Regex
                                    .Match(columnType ?? string.Empty,
                                        @"^(?:decimal|numeric)\s*\(\s*(\d+)\s*,\s*(\d+)\s*\)$",
                                        System.Text.RegularExpressions
                                            .RegexOptions.IgnoreCase);
                            if (explicitType.Success)
                            {
                                int precision = int.Parse(
                                    explicitType.Groups[1].Value);
                                int scale = int.Parse(
                                    explicitType.Groups[2].Value);
                                property.SetPrecision(precision);
                                property.SetScale(scale);
                                property.SetColumnType(
                                    $"numeric({precision},{scale})");
                            }
                            else if (property.GetPrecision() == null)
                            {
                                int scale = ratioLike ? 6 : 4;
                                property.SetPrecision(18);
                                property.SetScale(scale);
                                property.SetColumnType(
                                    $"numeric(18,{scale})");
                            }
                            else if (!string.IsNullOrWhiteSpace(
                                         columnType)
                                     && !columnType.StartsWith(
                                         "numeric",
                                         StringComparison
                                             .OrdinalIgnoreCase))
                            {
                                int precision =
                                    property.GetPrecision() ?? 18;
                                int scale =
                                    property.GetScale() ?? 4;
                                property.SetColumnType(
                                    $"numeric({precision},{scale})");
                            }
                        }
                    }
                }
            }
        }

    }
}
