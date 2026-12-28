using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>
    /// خطة 4 — موجة 3 (حفظ العمليات): كيانات EF لمجالات CRM وETA
    /// وHR وضبط الموقع والمالية، مطابقة جدولًا بجدول وعمودًا بعمود
    /// لتعريفات Services/Plan4/Persistence/Plan4PersistencePlan
    /// (جداولها الثمانية والعشرون فقط؛ GL واتحاد الملاك والمشترك
    /// موجات أخرى). حدود الموجة صريحة: لا ربط بـ AppDbContext
    /// ولا Migration ولا تفعيل على بيانات حية هنا؛ الربط اللاحق
    /// سطر واحد يستدعي <see cref="Plan4OperationsModel.Configure"/>
    /// من OnModelCreating بعد قرار الترحيل ومراجعة سند.
    /// CompanyId عمود نطاق على الجذور فقط بلا تنقّل: مفتاحه
    /// الخارجي لجدول الشركات القائم مؤجل في الخطة حتى يُؤكَّد
    /// اسمه وعموده، فلا يُخترع هنا. والمراجع المعتمة
    /// (ClientRef/EmployeeRef/ProjectRef/PartyRef) أعمدة نصية
    /// كما في الأساسات بلا مفاتيح لجداول قائمة. أعمدة
    /// الحالة/النوع int كما في الخطة: تُحوَّل من تعدادات
    /// الأساسات في طبقة الخدمة، ولا يُخترع تعداد لما لا تعداد
    /// له (حالة مسيّر الرواتب وأنواع حركات الالتزام/الاحتجاز
    /// تُعرَّف عند الربط). الفلوس decimal(18,2) والنسب
    /// decimal(9,4) والكميات decimal(18,3) — لا double. في
    /// SQLite يخزّن EF الـ decimal نصًا حفاظًا على الدقة، لذا
    /// تُلفّ أعمدته في قيود الفحص بـ CAST(... AS NUMERIC):
    /// بلا اللفّ تقارن SQLite النص معجميًا («99.5» أكبر من
    /// «100») فيُرفض الصحيح ويمرّ الخاطئ؛ واللفّ صالح في
    /// SQLite وPostgreSQL، وبإزالته يطابق القيد تعبير الخطة
    /// حرفيًا (يحرسه اختبار الحفظ). RowVersion توكن تزامن
    /// متفائل تزيده الخدمة عند كل تحديث (SQLite بلا rowversion
    /// تلقائي). ومفاتيح Guid يولّدها الأساس لا قاعدة البيانات
    /// (ValueGeneratedNever) فتثبت الهوية قبل الحفظ.
    /// </summary>

    // ===== CRM — فرص ومتابعات وعروض أسعار =====

    /// <summary>جدول Plan4CrmOpportunities كما في خطة الحفظ.</summary>
    [Table("Plan4CrmOpportunities")]
    public class Plan4CrmOpportunityEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string OpportunityId { get; set; } = string.Empty;
        [MaxLength(200)] public string ClientName { get; set; } = string.Empty;
        [MaxLength(128)] public string? ClientRef { get; set; }
        [MaxLength(300)] public string Title { get; set; } = string.Empty;
        public int Stage { get; set; }
        [Precision(18, 2)] public decimal? EstimatedValue { get; set; }
        [Precision(9, 4)] public decimal? ProbabilityPercent { get; set; }
        [MaxLength(8)] public string? Currency { get; set; }
        public DateOnly? ExpectedCloseDate { get; set; }
        public DateOnly? NextFollowUpDate { get; set; }
        public DateOnly? LastActivityDate { get; set; }
        [MaxLength(200)] public string? OwnerName { get; set; }
        [MaxLength(128)] public string? Source { get; set; }
        public string? Notes { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ICollection<Plan4CrmFollowUpEntity> FollowUps { get; set; } = new List<Plan4CrmFollowUpEntity>();
        public ICollection<Plan4CrmOpportunityStageChangeEntity> StageChanges { get; set; } = new List<Plan4CrmOpportunityStageChangeEntity>();
        public ICollection<Plan4CrmOfferEntity> Offers { get; set; } = new List<Plan4CrmOfferEntity>();
    }

    /// <summary>جدول Plan4CrmFollowUps كما في خطة الحفظ.</summary>
    [Table("Plan4CrmFollowUps")]
    public class Plan4CrmFollowUpEntity
    {
        [Key] public long Id { get; set; }
        public long OpportunityId { get; set; }
        [MaxLength(64)] public string FollowUpId { get; set; } = string.Empty;
        [MaxLength(300)] public string Title { get; set; } = string.Empty;
        public DateOnly DueDate { get; set; }
        public DateOnly? CompletedDate { get; set; }
        [MaxLength(200)] public string? OwnerName { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        [ForeignKey(nameof(OpportunityId))] public Plan4CrmOpportunityEntity Opportunity { get; set; } = null!;
    }

    /// <summary>جدول Plan4CrmOpportunityStageChanges كما في خطة الحفظ.</summary>
    [Table("Plan4CrmOpportunityStageChanges")]
    public class Plan4CrmOpportunityStageChangeEntity
    {
        [Key] public long Id { get; set; }
        public long OpportunityId { get; set; }
        public int FromStage { get; set; }
        public int ToStage { get; set; }
        public bool IsReopen { get; set; }
        public DateTime ChangedAtUtc { get; set; }
        [MaxLength(128)] public string? ChangedByRef { get; set; }
        [MaxLength(500)] public string? Reason { get; set; }
        [ForeignKey(nameof(OpportunityId))] public Plan4CrmOpportunityEntity Opportunity { get; set; } = null!;
    }

    /// <summary>جدول Plan4CrmOffers كما في خطة الحفظ.</summary>
    [Table("Plan4CrmOffers")]
    public class Plan4CrmOfferEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string OfferId { get; set; } = string.Empty;
        [MaxLength(64)] public string? Number { get; set; }
        public long? OpportunityId { get; set; }
        [MaxLength(200)] public string? ClientName { get; set; }
        [MaxLength(128)] public string? ClientRef { get; set; }
        public int Status { get; set; }
        [MaxLength(8)] public string? Currency { get; set; }
        public DateOnly? IssueDate { get; set; }
        public DateOnly? ValidUntil { get; set; }
        [Precision(9, 4)] public decimal? DiscountPercent { get; set; }
        [Precision(18, 2)] public decimal? DiscountAmount { get; set; }
        [Precision(9, 4)] public decimal? TaxPercent { get; set; }
        public string? Terms { get; set; }
        [MaxLength(128)] public string? ConvertedContractRef { get; set; }
        public DateTime? ConvertedAtUtc { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        [ForeignKey(nameof(OpportunityId))] public Plan4CrmOpportunityEntity? Opportunity { get; set; }
        public ICollection<Plan4CrmOfferLineEntity> Lines { get; set; } = new List<Plan4CrmOfferLineEntity>();
    }

    /// <summary>جدول Plan4CrmOfferLines كما في خطة الحفظ.</summary>
    [Table("Plan4CrmOfferLines")]
    public class Plan4CrmOfferLineEntity
    {
        [Key] public long Id { get; set; }
        public long OfferId { get; set; }
        public int LineNumber { get; set; }
        [MaxLength(500)] public string Description { get; set; } = string.Empty;
        [Precision(18, 3)] public decimal? Quantity { get; set; }
        [MaxLength(32)] public string? Unit { get; set; }
        [Precision(18, 2)] public decimal? UnitPrice { get; set; }
        [ForeignKey(nameof(OfferId))] public Plan4CrmOfferEntity Offer { get; set; } = null!;
    }

    // ===== ETA — مستندات الفاتورة الإلكترونية وإرسالها =====

    /// <summary>جدول Plan4EtaDocuments كما في خطة الحفظ.</summary>
    [Table("Plan4EtaDocuments")]
    public class Plan4EtaDocumentEntity
    {
        [Key] public Guid Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(128)] public string InternalId { get; set; } = string.Empty;
        public int Kind { get; set; }
        [Precision(18, 2)] public decimal TotalAmount { get; set; }
        [MaxLength(128)] public string PayloadHash { get; set; } = string.Empty;
        public string? PayloadJson { get; set; }
        public int Status { get; set; }
        public int Version { get; set; }
        [MaxLength(256)] public string? SignatureReference { get; set; }
        [MaxLength(256)] public string? SubmissionReference { get; set; }
        [MaxLength(128)] public string? SubmissionIdempotencyKey { get; set; }
        [MaxLength(64)] public string? EtaUuid { get; set; }
        public string? RejectionReason { get; set; }
        public int SubmissionAttempts { get; set; }
        public Guid? OriginalDocumentId { get; set; }
        [MaxLength(128)] public string? SourceInvoiceRef { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        [ForeignKey(nameof(OriginalDocumentId))] public Plan4EtaDocumentEntity? OriginalDocument { get; set; }
        public ICollection<Plan4EtaDocumentEntity> DerivedDocuments { get; set; } = new List<Plan4EtaDocumentEntity>();
        public ICollection<Plan4EtaDocumentTransitionEntity> Transitions { get; set; } = new List<Plan4EtaDocumentTransitionEntity>();
        public ICollection<Plan4EtaSubmissionReceiptEntity> SubmissionReceipts { get; set; } = new List<Plan4EtaSubmissionReceiptEntity>();
    }

    /// <summary>جدول Plan4EtaDocumentTransitions كما في خطة الحفظ.</summary>
    [Table("Plan4EtaDocumentTransitions")]
    public class Plan4EtaDocumentTransitionEntity
    {
        [Key] public long Id { get; set; }
        public Guid DocumentId { get; set; }
        public int Sequence { get; set; }
        public int FromStatus { get; set; }
        public int ToStatus { get; set; }
        public DateTime AtUtc { get; set; }
        [MaxLength(500)] public string Note { get; set; } = string.Empty;
        [MaxLength(128)] public string? ActorRef { get; set; }
        [ForeignKey(nameof(DocumentId))] public Plan4EtaDocumentEntity Document { get; set; } = null!;
    }

    /// <summary>جدول Plan4EtaSubmissionReceipts كما في خطة الحفظ.</summary>
    [Table("Plan4EtaSubmissionReceipts")]
    public class Plan4EtaSubmissionReceiptEntity
    {
        [Key] public Guid LocalReceiptId { get; set; }
        public long CompanyId { get; set; }
        public Guid? DocumentId { get; set; }
        [MaxLength(128)] public string IdempotencyKey { get; set; } = string.Empty;
        [MaxLength(128)] public string InternalId { get; set; } = string.Empty;
        [MaxLength(128)] public string PayloadHash { get; set; } = string.Empty;
        public DateTime RecordedAtUtc { get; set; }
        public int Status { get; set; }
        [MaxLength(64)] public string? EtaUuid { get; set; }
        public string? RejectionReason { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        [ForeignKey(nameof(DocumentId))] public Plan4EtaDocumentEntity? Document { get; set; }
    }

    // ===== HR — رواتب وإجازات وساعات وطاقة مهندسين =====

    /// <summary>جدول Plan4HrPayrollRuns كما في خطة الحفظ.</summary>
    [Table("Plan4HrPayrollRuns")]
    public class Plan4HrPayrollRunEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string PeriodLabel { get; set; } = string.Empty;
        public DateOnly? PeriodFrom { get; set; }
        public DateOnly? PeriodTo { get; set; }
        public int Status { get; set; }
        [MaxLength(128)] public string? ApprovedByRef { get; set; }
        public DateTime? ApprovedAtUtc { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ICollection<Plan4HrPayslipEntity> Payslips { get; set; } = new List<Plan4HrPayslipEntity>();
    }

    /// <summary>جدول Plan4HrPayslips كما في خطة الحفظ.</summary>
    [Table("Plan4HrPayslips")]
    public class Plan4HrPayslipEntity
    {
        [Key] public long Id { get; set; }
        public long PayrollRunId { get; set; }
        [MaxLength(128)] public string EmployeeRef { get; set; } = string.Empty;
        [MaxLength(200)] public string EmployeeName { get; set; } = string.Empty;
        [Precision(18, 2)] public decimal BaseSalary { get; set; }
        [Precision(18, 2)] public decimal TotalEarnings { get; set; }
        [Precision(18, 2)] public decimal GrossPay { get; set; }
        [Precision(18, 2)] public decimal TotalDeductions { get; set; }
        [Precision(18, 2)] public decimal NetPay { get; set; }
        [Precision(18, 2)] public decimal TotalEmployerCosts { get; set; }
        [Precision(18, 2)] public decimal TotalEmploymentCost { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        [ForeignKey(nameof(PayrollRunId))] public Plan4HrPayrollRunEntity PayrollRun { get; set; } = null!;
        public ICollection<Plan4HrPayslipLineEntity> Lines { get; set; } = new List<Plan4HrPayslipLineEntity>();
    }

    /// <summary>جدول Plan4HrPayslipLines كما في خطة الحفظ.</summary>
    [Table("Plan4HrPayslipLines")]
    public class Plan4HrPayslipLineEntity
    {
        [Key] public long Id { get; set; }
        public long PayslipId { get; set; }
        public int LineNumber { get; set; }
        [MaxLength(200)] public string Label { get; set; } = string.Empty;
        public int Kind { get; set; }
        [Precision(18, 2)] public decimal? FixedAmount { get; set; }
        [Precision(9, 4)] public decimal? Percent { get; set; }
        [Precision(18, 2)] public decimal? PercentBaseAmount { get; set; }
        [Precision(18, 2)] public decimal ComputedAmount { get; set; }
        [ForeignKey(nameof(PayslipId))] public Plan4HrPayslipEntity Payslip { get; set; } = null!;
    }

    /// <summary>جدول Plan4HrWorkCalendars كما في خطة الحفظ.</summary>
    [Table("Plan4HrWorkCalendars")]
    public class Plan4HrWorkCalendarEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(128)] public string Name { get; set; } = string.Empty;
        public int WeekendDaysMask { get; set; }
        public DateOnly EffectiveFrom { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ICollection<Plan4HrHolidayEntity> Holidays { get; set; } = new List<Plan4HrHolidayEntity>();
    }

    /// <summary>جدول Plan4HrHolidays كما في خطة الحفظ.</summary>
    [Table("Plan4HrHolidays")]
    public class Plan4HrHolidayEntity
    {
        [Key] public long Id { get; set; }
        public long WorkCalendarId { get; set; }
        public DateOnly HolidayDate { get; set; }
        [MaxLength(200)] public string? Name { get; set; }
        [ForeignKey(nameof(WorkCalendarId))] public Plan4HrWorkCalendarEntity WorkCalendar { get; set; } = null!;
    }

    /// <summary>جدول Plan4HrLeavePolicies كما في خطة الحفظ.</summary>
    [Table("Plan4HrLeavePolicies")]
    public class Plan4HrLeavePolicyEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(128)] public string EmployeeRef { get; set; } = string.Empty;
        public int LeaveType { get; set; }
        public DateOnly EffectiveFrom { get; set; }
        public DateOnly? EffectiveTo { get; set; }
        [Precision(18, 3)] public decimal OpeningBalanceDays { get; set; }
        [Precision(18, 3)] public decimal EntitlementDays { get; set; }
        [Precision(18, 3)] public decimal CarriedOverDays { get; set; }
        [Precision(18, 3)] public decimal? CarryOverCapDays { get; set; }
        public bool AllowNegativeBalance { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>جدول Plan4HrLeaveRequests كما في خطة الحفظ.</summary>
    [Table("Plan4HrLeaveRequests")]
    public class Plan4HrLeaveRequestEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string RequestId { get; set; } = string.Empty;
        [MaxLength(128)] public string EmployeeRef { get; set; } = string.Empty;
        public int LeaveType { get; set; }
        public DateOnly FromDate { get; set; }
        public DateOnly ToDate { get; set; }
        public int Status { get; set; }
        public bool HalfDayAtStart { get; set; }
        public bool HalfDayAtEnd { get; set; }
        [Precision(18, 3)] public decimal? RequestedWorkingDays { get; set; }
        [MaxLength(128)] public string? DecidedByRef { get; set; }
        public DateTime? DecidedAtUtc { get; set; }
        [MaxLength(500)] public string? DecisionReason { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>جدول Plan4HrTimesheetEntries كما في خطة الحفظ.</summary>
    [Table("Plan4HrTimesheetEntries")]
    public class Plan4HrTimesheetEntryEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string EntryId { get; set; } = string.Empty;
        [MaxLength(128)] public string EmployeeRef { get; set; } = string.Empty;
        public DateOnly EntryDate { get; set; }
        [MaxLength(128)] public string? ProjectRef { get; set; }
        public int Category { get; set; }
        [Precision(18, 3)] public decimal Hours { get; set; }
        [Precision(18, 2)] public decimal? BillingRate { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>جدول Plan4HrEngineerCapacities كما في خطة الحفظ.</summary>
    [Table("Plan4HrEngineerCapacities")]
    public class Plan4HrEngineerCapacityEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(128)] public string EmployeeRef { get; set; } = string.Empty;
        [MaxLength(200)] public string EmployeeName { get; set; } = string.Empty;
        [MaxLength(64)] public string PeriodLabel { get; set; } = string.Empty;
        public DateOnly? PeriodFrom { get; set; }
        public DateOnly? PeriodTo { get; set; }
        [Precision(18, 3)] public decimal CapacityHours { get; set; }
        [Precision(18, 2)] public decimal EmploymentCost { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    // ===== ضبط الموقع — RFI وملاحظات وأدلة وتصعيد =====

    /// <summary>جدول Plan4SiteControlItems كما في خطة الحفظ.</summary>
    [Table("Plan4SiteControlItems")]
    public class Plan4SiteControlItemEntity
    {
        [Key] public Guid Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(32)] public string Code { get; set; } = string.Empty;
        public int Kind { get; set; }
        [MaxLength(128)] public string ProjectRef { get; set; } = string.Empty;
        [MaxLength(300)] public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        [MaxLength(300)] public string? Location { get; set; }
        [MaxLength(200)] public string RaisedBy { get; set; } = string.Empty;
        [MaxLength(200)] public string Responsible { get; set; } = string.Empty;
        [MaxLength(200)] public string Verifier { get; set; } = string.Empty;
        [MaxLength(200)] public string? EscalationTo { get; set; }
        public DateOnly DueDate { get; set; }
        public int Priority { get; set; }
        public int Status { get; set; }
        public int EvidenceBaseline { get; set; }
        public int RejectionCount { get; set; }
        public int ReopenCount { get; set; }
        public DateTime? ClosedAtUtc { get; set; }
        [MaxLength(200)] public string? ClosedBy { get; set; }
        public string? ClosureNote { get; set; }
        [MaxLength(500)] public string? CancelReason { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ICollection<Plan4SiteControlEvidenceEntity> Evidence { get; set; } = new List<Plan4SiteControlEvidenceEntity>();
        public ICollection<Plan4SiteControlHistoryEntity> History { get; set; } = new List<Plan4SiteControlHistoryEntity>();
        public ICollection<Plan4SiteEscalationOutboxEntity> EscalationOutboxEntries { get; set; } = new List<Plan4SiteEscalationOutboxEntity>();
    }

    /// <summary>جدول Plan4SiteControlEvidence كما في خطة الحفظ.</summary>
    [Table("Plan4SiteControlEvidence")]
    public class Plan4SiteControlEvidenceEntity
    {
        [Key] public Guid Id { get; set; }
        public Guid ItemId { get; set; }
        public int EvidenceNumber { get; set; }
        public int Kind { get; set; }
        [MaxLength(512)] public string Reference { get; set; } = string.Empty;
        [MaxLength(500)] public string? Description { get; set; }
        [MaxLength(200)] public string AddedBy { get; set; } = string.Empty;
        public DateTime AddedAtUtc { get; set; }
        [ForeignKey(nameof(ItemId))] public Plan4SiteControlItemEntity Item { get; set; } = null!;
    }

    /// <summary>جدول Plan4SiteControlHistory كما في خطة الحفظ.</summary>
    [Table("Plan4SiteControlHistory")]
    public class Plan4SiteControlHistoryEntity
    {
        [Key] public long Id { get; set; }
        public Guid ItemId { get; set; }
        public int Sequence { get; set; }
        public DateTime AtUtc { get; set; }
        [MaxLength(200)] public string Actor { get; set; } = string.Empty;
        public int Action { get; set; }
        public int FromStatus { get; set; }
        public int ToStatus { get; set; }
        [MaxLength(1000)] public string? Note { get; set; }
        [ForeignKey(nameof(ItemId))] public Plan4SiteControlItemEntity Item { get; set; } = null!;
    }

    /// <summary>جدول Plan4SiteEscalationOutbox كما في خطة الحفظ.</summary>
    [Table("Plan4SiteEscalationOutbox")]
    public class Plan4SiteEscalationOutboxEntity
    {
        [Key] public long Id { get; set; }
        public Guid ItemId { get; set; }
        public int Level { get; set; }
        public int DaysOverdue { get; set; }
        public DateOnly DueDate { get; set; }
        [MaxLength(200)] public string NotifyPerson { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        [MaxLength(256)] public string DedupeKey { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? SentAtUtc { get; set; }
        // مهمة 46: ادعاء الإرسال (SentAtUtc) من مرسِلين
        // يتعارض بتوكن التزامن بدل إرسال مكرر صامت.
        [ConcurrencyCheck] public long RowVersion { get; set; }
        [ForeignKey(nameof(ItemId))] public Plan4SiteControlItemEntity Item { get; set; } = null!;
    }

    // ===== المالية — التزامات وبنود مفتوحة واحتجاز ضمان =====

    /// <summary>جدول Plan4FinanceCommitments كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceCommitments")]
    public class Plan4FinanceCommitmentEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string CommitmentId { get; set; } = string.Empty;
        public int Direction { get; set; }
        [MaxLength(128)] public string? PartyRef { get; set; }
        [MaxLength(200)] public string PartyName { get; set; } = string.Empty;
        [MaxLength(8)] public string Currency { get; set; } = string.Empty;
        [Precision(18, 2)] public decimal CommittedAmount { get; set; }
        [Precision(18, 2)] public decimal InvoicedAmount { get; set; }
        [Precision(18, 2)] public decimal PaidAmount { get; set; }
        [MaxLength(128)] public string? SourceRef { get; set; }
        public DateTime? LastSyncedAtUtc { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ICollection<Plan4FinanceCommitmentMovementEntity> Movements { get; set; } = new List<Plan4FinanceCommitmentMovementEntity>();
        public ICollection<Plan4FinanceOpenItemEntity> OpenItems { get; set; } = new List<Plan4FinanceOpenItemEntity>();
    }

    /// <summary>جدول Plan4FinanceCommitmentMovements كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceCommitmentMovements")]
    public class Plan4FinanceCommitmentMovementEntity
    {
        [Key] public long Id { get; set; }
        public long CommitmentId { get; set; }
        public int Kind { get; set; }
        [Precision(18, 2)] public decimal Amount { get; set; }
        public DateOnly MovementDate { get; set; }
        [MaxLength(128)] public string? SourceDocumentRef { get; set; }
        [MaxLength(128)] public string? IdempotencyKey { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        [ForeignKey(nameof(CommitmentId))] public Plan4FinanceCommitmentEntity Commitment { get; set; } = null!;
    }

    /// <summary>جدول Plan4FinanceOpenItems كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceOpenItems")]
    public class Plan4FinanceOpenItemEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string OpenItemId { get; set; } = string.Empty;
        public int Direction { get; set; }
        [MaxLength(128)] public string? PartyRef { get; set; }
        [MaxLength(200)] public string PartyName { get; set; } = string.Empty;
        [MaxLength(8)] public string Currency { get; set; } = string.Empty;
        public DateOnly InvoiceDate { get; set; }
        public DateOnly DueDate { get; set; }
        [Precision(18, 2)] public decimal OriginalAmount { get; set; }
        [Precision(18, 2)] public decimal PaidAmount { get; set; }
        public long? CommitmentId { get; set; }
        [MaxLength(128)] public string? SourceDocumentRef { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        [ForeignKey(nameof(CommitmentId))] public Plan4FinanceCommitmentEntity? Commitment { get; set; }
        public ICollection<Plan4FinanceOpenItemAllocationEntity> Allocations { get; set; } = new List<Plan4FinanceOpenItemAllocationEntity>();
    }

    /// <summary>جدول Plan4FinanceOpenItemAllocations كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceOpenItemAllocations")]
    public class Plan4FinanceOpenItemAllocationEntity
    {
        [Key] public long Id { get; set; }
        public long OpenItemId { get; set; }
        [Precision(18, 2)] public decimal Amount { get; set; }
        public DateOnly AllocationDate { get; set; }
        [MaxLength(128)] public string? PaymentRef { get; set; }
        [MaxLength(128)] public string? IdempotencyKey { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        [ForeignKey(nameof(OpenItemId))] public Plan4FinanceOpenItemEntity OpenItem { get; set; } = null!;
    }

    /// <summary>جدول Plan4FinanceRetentions كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceRetentions")]
    public class Plan4FinanceRetentionEntity
    {
        [Key] public long Id { get; set; }
        public long CompanyId { get; set; }
        [MaxLength(64)] public string RetentionId { get; set; } = string.Empty;
        public int Direction { get; set; }
        [MaxLength(128)] public string? PartyRef { get; set; }
        [MaxLength(200)] public string PartyName { get; set; } = string.Empty;
        [MaxLength(8)] public string Currency { get; set; } = string.Empty;
        [Precision(18, 2)] public decimal WithheldAmount { get; set; }
        [Precision(18, 2)] public decimal ReleasedAmount { get; set; }
        [Precision(18, 2)] public decimal ForfeitedAmount { get; set; }
        public DateOnly ReleaseDueDate { get; set; }
        [MaxLength(128)] public string? ContractRef { get; set; }
        [Precision(9, 4)] public decimal? RetentionPercent { get; set; }
        [Precision(18, 2)] public decimal? CumulativeCapAmount { get; set; }
        [ConcurrencyCheck] public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ICollection<Plan4FinanceRetentionMovementEntity> Movements { get; set; } = new List<Plan4FinanceRetentionMovementEntity>();
        public ICollection<Plan4FinanceRetentionTrancheEntity> Tranches { get; set; } = new List<Plan4FinanceRetentionTrancheEntity>();
    }

    /// <summary>جدول Plan4FinanceRetentionMovements كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceRetentionMovements")]
    public class Plan4FinanceRetentionMovementEntity
    {
        [Key] public long Id { get; set; }
        public long RetentionId { get; set; }
        public int Kind { get; set; }
        [Precision(18, 2)] public decimal Amount { get; set; }
        public DateOnly MovementDate { get; set; }
        [MaxLength(128)] public string? SourceDocumentRef { get; set; }
        [MaxLength(128)] public string? IdempotencyKey { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        [ForeignKey(nameof(RetentionId))] public Plan4FinanceRetentionEntity Retention { get; set; } = null!;
    }

    /// <summary>جدول Plan4FinanceRetentionTranches كما في خطة الحفظ.</summary>
    [Table("Plan4FinanceRetentionTranches")]
    public class Plan4FinanceRetentionTrancheEntity
    {
        [Key] public long Id { get; set; }
        public long RetentionId { get; set; }
        public int SortOrder { get; set; }
        [MaxLength(200)] public string Label { get; set; } = string.Empty;
        [Precision(9, 4)] public decimal Percent { get; set; }
        public DateOnly DueDate { get; set; }
        [Precision(18, 2)] public decimal? PlannedAmount { get; set; }
        [ForeignKey(nameof(RetentionId))] public Plan4FinanceRetentionEntity Retention { get; set; } = null!;
    }

    /// <summary>
    /// تهيئة نموذج EF لكيانات العمليات الثمانية والعشرين: مفاتيح
    /// وفهارس بأسمائها وفلاترها ومفاتيح خارجية بسلوك حذفها وقيود
    /// فحص، مطابقة لخطة الحفظ. تُستدعى من سياق معزول في
    /// الاختبارات اليوم، ومن AppDbContext في موجة الربط فقط.
    /// </summary>
    public static class Plan4OperationsModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            if (modelBuilder is null)
                throw new ArgumentNullException(nameof(modelBuilder));

            modelBuilder.Entity<Plan4CrmOpportunityEntity>(entity =>
            {
                entity.ToTable("Plan4CrmOpportunities", table =>
                {
                    table.HasCheckConstraint("CK_Plan4CrmOpportunities_EstimatedValue", "CAST(\"EstimatedValue\" AS NUMERIC) IS NULL OR CAST(\"EstimatedValue\" AS NUMERIC) >= 0");
                    table.HasCheckConstraint("CK_Plan4CrmOpportunities_Probability", "CAST(\"ProbabilityPercent\" AS NUMERIC) IS NULL OR (CAST(\"ProbabilityPercent\" AS NUMERIC) >= 0 AND CAST(\"ProbabilityPercent\" AS NUMERIC) <= 100)");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.OpportunityId }).IsUnique().HasDatabaseName("UX_Plan4CrmOpportunities_Company_OpportunityId");
                entity.HasIndex(e => new { e.CompanyId, e.Stage, e.NextFollowUpDate }).HasDatabaseName("IX_Plan4CrmOpportunities_Company_Stage_FollowUp");
                entity.HasIndex(e => new { e.CompanyId, e.ExpectedCloseDate }).HasDatabaseName("IX_Plan4CrmOpportunities_Company_ExpectedClose");
                entity.HasIndex(e => e.ClientRef).HasFilter("\"ClientRef\" IS NOT NULL").HasDatabaseName("IX_Plan4CrmOpportunities_ClientRef");
            });
            modelBuilder.Entity<Plan4CrmFollowUpEntity>(entity =>
            {
                entity.ToTable("Plan4CrmFollowUps");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.OpportunityId, e.FollowUpId }).IsUnique().HasDatabaseName("UX_Plan4CrmFollowUps_Opportunity_FollowUpId");
                entity.HasIndex(e => new { e.DueDate, e.OpportunityId }).HasFilter("\"CompletedDate\" IS NULL").HasDatabaseName("IX_Plan4CrmFollowUps_Open_Due");
                entity.HasOne(e => e.Opportunity).WithMany(e => e.FollowUps).HasForeignKey(e => e.OpportunityId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4CrmFollowUps_Opportunity");
            });
            modelBuilder.Entity<Plan4CrmOpportunityStageChangeEntity>(entity =>
            {
                entity.ToTable("Plan4CrmOpportunityStageChanges");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.OpportunityId, e.ChangedAtUtc }).HasDatabaseName("IX_Plan4CrmOpportunityStageChanges_Opportunity_At");
                entity.HasOne(e => e.Opportunity).WithMany(e => e.StageChanges).HasForeignKey(e => e.OpportunityId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4CrmOpportunityStageChanges_Opportunity");
            });
            modelBuilder.Entity<Plan4CrmOfferEntity>(entity =>
            {
                entity.ToTable("Plan4CrmOffers", table =>
                {
                    table.HasCheckConstraint("CK_Plan4CrmOffers_PercentRanges", "(CAST(\"DiscountPercent\" AS NUMERIC) IS NULL OR (CAST(\"DiscountPercent\" AS NUMERIC) >= 0 AND CAST(\"DiscountPercent\" AS NUMERIC) <= 100)) AND (CAST(\"TaxPercent\" AS NUMERIC) IS NULL OR (CAST(\"TaxPercent\" AS NUMERIC) >= 0 AND CAST(\"TaxPercent\" AS NUMERIC) <= 100))");
                    table.HasCheckConstraint("CK_Plan4CrmOffers_DiscountAmount", "CAST(\"DiscountAmount\" AS NUMERIC) IS NULL OR CAST(\"DiscountAmount\" AS NUMERIC) >= 0");
                    table.HasCheckConstraint("CK_Plan4CrmOffers_ValidityDates", "\"IssueDate\" IS NULL OR \"ValidUntil\" IS NULL OR \"ValidUntil\" >= \"IssueDate\"");
                    table.HasCheckConstraint("CK_Plan4CrmOffers_Converted", "\"Status\" <> 5 OR \"ConvertedContractRef\" IS NOT NULL");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.OfferId }).IsUnique().HasDatabaseName("UX_Plan4CrmOffers_Company_OfferId");
                entity.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique().HasFilter("\"Number\" IS NOT NULL").HasDatabaseName("UX_Plan4CrmOffers_Company_Number");
                entity.HasIndex(e => new { e.CompanyId, e.Status, e.ValidUntil }).HasDatabaseName("IX_Plan4CrmOffers_Company_Status_ValidUntil");
                entity.HasIndex(e => e.OpportunityId).HasFilter("\"OpportunityId\" IS NOT NULL").HasDatabaseName("IX_Plan4CrmOffers_Opportunity");
                entity.HasOne(e => e.Opportunity).WithMany(e => e.Offers).HasForeignKey(e => e.OpportunityId)
                    .OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_Plan4CrmOffers_Opportunity");
            });
            modelBuilder.Entity<Plan4CrmOfferLineEntity>(entity =>
            {
                entity.ToTable("Plan4CrmOfferLines", table =>
                {
                    table.HasCheckConstraint("CK_Plan4CrmOfferLines_Values", "(CAST(\"Quantity\" AS NUMERIC) IS NULL OR CAST(\"Quantity\" AS NUMERIC) >= 0) AND (CAST(\"UnitPrice\" AS NUMERIC) IS NULL OR CAST(\"UnitPrice\" AS NUMERIC) >= 0)");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.OfferId, e.LineNumber }).IsUnique().HasDatabaseName("UX_Plan4CrmOfferLines_Offer_Line");
                entity.HasOne(e => e.Offer).WithMany(e => e.Lines).HasForeignKey(e => e.OfferId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4CrmOfferLines_Offer");
            });
            modelBuilder.Entity<Plan4EtaDocumentEntity>(entity =>
            {
                entity.ToTable("Plan4EtaDocuments", table =>
                {
                    table.HasCheckConstraint("CK_Plan4EtaDocuments_Total", "CAST(\"TotalAmount\" AS NUMERIC) > 0");
                    table.HasCheckConstraint("CK_Plan4EtaDocuments_VersionAttempts", "\"Version\" >= 1 AND \"SubmissionAttempts\" >= 0");
                    table.HasCheckConstraint("CK_Plan4EtaDocuments_AcceptedUuid", "\"Status\" <> 3 OR \"EtaUuid\" IS NOT NULL");
                    table.HasCheckConstraint("CK_Plan4EtaDocuments_RejectedReason", "\"Status\" <> 4 OR \"RejectionReason\" IS NOT NULL");
                    table.HasCheckConstraint("CK_Plan4EtaDocuments_CreditNoteOriginal", "\"Kind\" <> 1 OR \"OriginalDocumentId\" IS NOT NULL");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).ValueGeneratedNever();
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.InternalId }).IsUnique().HasDatabaseName("UX_Plan4EtaDocuments_Company_InternalId");
                entity.HasIndex(e => e.EtaUuid).IsUnique().HasFilter("\"EtaUuid\" IS NOT NULL").HasDatabaseName("UX_Plan4EtaDocuments_EtaUuid");
                entity.HasIndex(e => new { e.CompanyId, e.SubmissionIdempotencyKey }).IsUnique().HasFilter("\"SubmissionIdempotencyKey\" IS NOT NULL").HasDatabaseName("UX_Plan4EtaDocuments_SubmissionKey");
                entity.HasIndex(e => new { e.CompanyId, e.Status, e.Kind }).HasDatabaseName("IX_Plan4EtaDocuments_Company_Status_Kind");
                entity.HasIndex(e => new { e.OriginalDocumentId, e.Status }).HasFilter("\"OriginalDocumentId\" IS NOT NULL").HasDatabaseName("IX_Plan4EtaDocuments_Original_Status");
                entity.HasOne(e => e.OriginalDocument).WithMany(e => e.DerivedDocuments).HasForeignKey(e => e.OriginalDocumentId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4EtaDocuments_Original");
            });
            modelBuilder.Entity<Plan4EtaDocumentTransitionEntity>(entity =>
            {
                entity.ToTable("Plan4EtaDocumentTransitions");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.DocumentId, e.Sequence }).IsUnique().HasDatabaseName("UX_Plan4EtaDocumentTransitions_Document_Sequence");
                entity.HasOne(e => e.Document).WithMany(e => e.Transitions).HasForeignKey(e => e.DocumentId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4EtaDocumentTransitions_Document");
            });
            modelBuilder.Entity<Plan4EtaSubmissionReceiptEntity>(entity =>
            {
                entity.ToTable("Plan4EtaSubmissionReceipts", table =>
                {
                    table.HasCheckConstraint("CK_Plan4EtaSubmissionReceipts_Outcome", "(\"Status\" = 1 AND \"EtaUuid\" IS NOT NULL) OR (\"Status\" = 2 AND \"RejectionReason\" IS NOT NULL) OR \"Status\" = 0");
                });
                entity.HasKey(e => e.LocalReceiptId);
                entity.Property(e => e.LocalReceiptId).ValueGeneratedNever();
                entity.HasIndex(e => new { e.CompanyId, e.IdempotencyKey }).IsUnique().HasDatabaseName("UX_Plan4EtaSubmissionReceipts_IdempotencyKey");
                entity.HasIndex(e => new { e.CompanyId, e.InternalId, e.PayloadHash }).HasDatabaseName("IX_Plan4EtaSubmissionReceipts_Internal_Payload");
                entity.HasIndex(e => new { e.Status, e.RecordedAtUtc }).HasDatabaseName("IX_Plan4EtaSubmissionReceipts_Status_Recorded");
                entity.HasOne(e => e.Document).WithMany(e => e.SubmissionReceipts).HasForeignKey(e => e.DocumentId)
                    .OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_Plan4EtaSubmissionReceipts_Document");
            });
            modelBuilder.Entity<Plan4HrPayrollRunEntity>(entity =>
            {
                entity.ToTable("Plan4HrPayrollRuns", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrPayrollRuns_PeriodDates", "\"PeriodFrom\" IS NULL OR \"PeriodTo\" IS NULL OR \"PeriodTo\" >= \"PeriodFrom\"");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.PeriodLabel }).IsUnique().HasDatabaseName("UX_Plan4HrPayrollRuns_Company_Period");
            });
            modelBuilder.Entity<Plan4HrPayslipEntity>(entity =>
            {
                entity.ToTable("Plan4HrPayslips", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrPayslips_Totals", "CAST(\"GrossPay\" AS NUMERIC) = CAST(\"BaseSalary\" AS NUMERIC) + CAST(\"TotalEarnings\" AS NUMERIC) AND CAST(\"NetPay\" AS NUMERIC) = CAST(\"GrossPay\" AS NUMERIC) - CAST(\"TotalDeductions\" AS NUMERIC) AND CAST(\"TotalEmploymentCost\" AS NUMERIC) = CAST(\"GrossPay\" AS NUMERIC) + CAST(\"TotalEmployerCosts\" AS NUMERIC)");
                    table.HasCheckConstraint("CK_Plan4HrPayslips_NonNegativeParts", "CAST(\"BaseSalary\" AS NUMERIC) >= 0 AND CAST(\"TotalEarnings\" AS NUMERIC) >= 0 AND CAST(\"TotalDeductions\" AS NUMERIC) >= 0 AND CAST(\"TotalEmployerCosts\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.PayrollRunId, e.EmployeeRef }).IsUnique().HasDatabaseName("UX_Plan4HrPayslips_Run_Employee");
                entity.HasIndex(e => e.EmployeeRef).HasDatabaseName("IX_Plan4HrPayslips_Employee");
                entity.HasOne(e => e.PayrollRun).WithMany(e => e.Payslips).HasForeignKey(e => e.PayrollRunId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4HrPayslips_Run");
            });
            modelBuilder.Entity<Plan4HrPayslipLineEntity>(entity =>
            {
                entity.ToTable("Plan4HrPayslipLines", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrPayslipLines_FixedXorPercent", "(CAST(\"FixedAmount\" AS NUMERIC) IS NOT NULL AND CAST(\"Percent\" AS NUMERIC) IS NULL AND CAST(\"PercentBaseAmount\" AS NUMERIC) IS NULL) OR (CAST(\"FixedAmount\" AS NUMERIC) IS NULL AND CAST(\"Percent\" AS NUMERIC) IS NOT NULL AND CAST(\"PercentBaseAmount\" AS NUMERIC) IS NOT NULL)");
                    table.HasCheckConstraint("CK_Plan4HrPayslipLines_Values", "(CAST(\"FixedAmount\" AS NUMERIC) IS NULL OR CAST(\"FixedAmount\" AS NUMERIC) >= 0) AND (CAST(\"Percent\" AS NUMERIC) IS NULL OR (CAST(\"Percent\" AS NUMERIC) >= 0 AND CAST(\"Percent\" AS NUMERIC) <= 100)) AND (CAST(\"PercentBaseAmount\" AS NUMERIC) IS NULL OR CAST(\"PercentBaseAmount\" AS NUMERIC) >= 0) AND CAST(\"ComputedAmount\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.PayslipId, e.LineNumber }).IsUnique().HasDatabaseName("UX_Plan4HrPayslipLines_Payslip_Line");
                entity.HasIndex(e => new { e.PayslipId, e.Label, e.Kind }).IsUnique().HasDatabaseName("UX_Plan4HrPayslipLines_Payslip_Label_Kind");
                entity.HasOne(e => e.Payslip).WithMany(e => e.Lines).HasForeignKey(e => e.PayslipId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4HrPayslipLines_Payslip");
            });
            modelBuilder.Entity<Plan4HrWorkCalendarEntity>(entity =>
            {
                entity.ToTable("Plan4HrWorkCalendars", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrWorkCalendars_WeekendMask", "\"WeekendDaysMask\" >= 0 AND \"WeekendDaysMask\" <= 127");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.Name, e.EffectiveFrom }).IsUnique().HasDatabaseName("UX_Plan4HrWorkCalendars_Company_Name_From");
            });
            modelBuilder.Entity<Plan4HrHolidayEntity>(entity =>
            {
                entity.ToTable("Plan4HrHolidays");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.WorkCalendarId, e.HolidayDate }).IsUnique().HasDatabaseName("UX_Plan4HrHolidays_Calendar_Date");
                entity.HasOne(e => e.WorkCalendar).WithMany(e => e.Holidays).HasForeignKey(e => e.WorkCalendarId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4HrHolidays_Calendar");
            });
            modelBuilder.Entity<Plan4HrLeavePolicyEntity>(entity =>
            {
                entity.ToTable("Plan4HrLeavePolicies", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrLeavePolicies_Days", "CAST(\"EntitlementDays\" AS NUMERIC) >= 0 AND CAST(\"CarriedOverDays\" AS NUMERIC) >= 0 AND (CAST(\"CarryOverCapDays\" AS NUMERIC) IS NULL OR CAST(\"CarryOverCapDays\" AS NUMERIC) >= 0)");
                    table.HasCheckConstraint("CK_Plan4HrLeavePolicies_Dates", "\"EffectiveTo\" IS NULL OR \"EffectiveTo\" >= \"EffectiveFrom\"");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.EmployeeRef, e.LeaveType, e.EffectiveFrom }).IsUnique().HasDatabaseName("UX_Plan4HrLeavePolicies_Employee_Type_From");
            });
            modelBuilder.Entity<Plan4HrLeaveRequestEntity>(entity =>
            {
                entity.ToTable("Plan4HrLeaveRequests", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrLeaveRequests_Dates", "\"ToDate\" >= \"FromDate\"");
                    table.HasCheckConstraint("CK_Plan4HrLeaveRequests_WorkingDays", "CAST(\"RequestedWorkingDays\" AS NUMERIC) IS NULL OR CAST(\"RequestedWorkingDays\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.RequestId }).IsUnique().HasDatabaseName("UX_Plan4HrLeaveRequests_Company_RequestId");
                entity.HasIndex(e => new { e.CompanyId, e.EmployeeRef, e.FromDate, e.ToDate }).HasDatabaseName("IX_Plan4HrLeaveRequests_Employee_Range");
                entity.HasIndex(e => new { e.CompanyId, e.Status, e.FromDate }).HasDatabaseName("IX_Plan4HrLeaveRequests_Company_Status_From");
            });
            modelBuilder.Entity<Plan4HrTimesheetEntryEntity>(entity =>
            {
                entity.ToTable("Plan4HrTimesheetEntries", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrTimesheetEntries_Hours", "CAST(\"Hours\" AS NUMERIC) > 0 AND CAST(\"Hours\" AS NUMERIC) <= 24");
                    table.HasCheckConstraint("CK_Plan4HrTimesheetEntries_BillableProject", "\"Category\" <> 0 OR \"ProjectRef\" IS NOT NULL");
                    table.HasCheckConstraint("CK_Plan4HrTimesheetEntries_BillingRate", "(CAST(\"BillingRate\" AS NUMERIC) IS NULL OR CAST(\"BillingRate\" AS NUMERIC) >= 0) AND (\"Category\" = 0 OR CAST(\"BillingRate\" AS NUMERIC) IS NULL)");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.EntryId }).IsUnique().HasDatabaseName("UX_Plan4HrTimesheetEntries_Company_EntryId");
                entity.HasIndex(e => new { e.CompanyId, e.EmployeeRef, e.EntryDate }).HasDatabaseName("IX_Plan4HrTimesheetEntries_Employee_Date");
                entity.HasIndex(e => new { e.ProjectRef, e.EntryDate }).HasFilter("\"ProjectRef\" IS NOT NULL").HasDatabaseName("IX_Plan4HrTimesheetEntries_Project_Date");
            });
            modelBuilder.Entity<Plan4HrEngineerCapacityEntity>(entity =>
            {
                entity.ToTable("Plan4HrEngineerCapacities", table =>
                {
                    table.HasCheckConstraint("CK_Plan4HrEngineerCapacities_Values", "CAST(\"CapacityHours\" AS NUMERIC) > 0 AND CAST(\"EmploymentCost\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.EmployeeRef, e.PeriodLabel }).IsUnique().HasDatabaseName("UX_Plan4HrEngineerCapacities_Employee_Period");
            });
            modelBuilder.Entity<Plan4SiteControlItemEntity>(entity =>
            {
                entity.ToTable("Plan4SiteControlItems", table =>
                {
                    table.HasCheckConstraint("CK_Plan4SiteControlItems_VerifierNotResponsible", "\"Verifier\" <> \"Responsible\"");
                    table.HasCheckConstraint("CK_Plan4SiteControlItems_Counters", "\"EvidenceBaseline\" >= 0 AND \"RejectionCount\" >= 0 AND \"ReopenCount\" >= 0");
                    table.HasCheckConstraint("CK_Plan4SiteControlItems_ClosedFields", "\"Status\" <> 4 OR (\"ClosedAtUtc\" IS NOT NULL AND \"ClosedBy\" IS NOT NULL)");
                    table.HasCheckConstraint("CK_Plan4SiteControlItems_CancelReason", "\"Status\" <> 5 OR \"CancelReason\" IS NOT NULL");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).ValueGeneratedNever();
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.Kind, e.Code }).IsUnique().HasDatabaseName("UX_Plan4SiteControlItems_Company_Kind_Code");
                entity.HasIndex(e => new { e.CompanyId, e.ProjectRef, e.Status, e.DueDate }).HasDatabaseName("IX_Plan4SiteControlItems_Project_Status_Due");
                entity.HasIndex(e => new { e.Responsible, e.Status, e.DueDate }).HasDatabaseName("IX_Plan4SiteControlItems_Responsible_Status_Due");
                entity.HasIndex(e => new { e.Verifier, e.Status }).HasDatabaseName("IX_Plan4SiteControlItems_Verifier_Status");
            });
            modelBuilder.Entity<Plan4SiteControlEvidenceEntity>(entity =>
            {
                entity.ToTable("Plan4SiteControlEvidence", table =>
                {
                    table.HasCheckConstraint("CK_Plan4SiteControlEvidence_Number", "\"EvidenceNumber\" >= 1");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).ValueGeneratedNever();
                entity.HasIndex(e => new { e.ItemId, e.EvidenceNumber }).IsUnique().HasDatabaseName("UX_Plan4SiteControlEvidence_Item_Number");
                entity.HasIndex(e => new { e.ItemId, e.AddedAtUtc }).HasDatabaseName("IX_Plan4SiteControlEvidence_Item_Added");
                entity.HasOne(e => e.Item).WithMany(e => e.Evidence).HasForeignKey(e => e.ItemId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4SiteControlEvidence_Item");
            });
            modelBuilder.Entity<Plan4SiteControlHistoryEntity>(entity =>
            {
                entity.ToTable("Plan4SiteControlHistory");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.ItemId, e.Sequence }).IsUnique().HasDatabaseName("UX_Plan4SiteControlHistory_Item_Sequence");
                entity.HasOne(e => e.Item).WithMany(e => e.History).HasForeignKey(e => e.ItemId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4SiteControlHistory_Item");
            });
            modelBuilder.Entity<Plan4SiteEscalationOutboxEntity>(entity =>
            {
                entity.ToTable("Plan4SiteEscalationOutbox", table =>
                {
                    table.HasCheckConstraint("CK_Plan4SiteEscalationOutbox_Level", "\"Level\" >= 1 AND \"DaysOverdue\" >= 1");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => e.DedupeKey).IsUnique().HasDatabaseName("UX_Plan4SiteEscalationOutbox_DedupeKey");
                entity.HasIndex(e => e.CreatedAtUtc).HasFilter("\"SentAtUtc\" IS NULL").HasDatabaseName("IX_Plan4SiteEscalationOutbox_Unsent");
                entity.HasOne(e => e.Item).WithMany(e => e.EscalationOutboxEntries).HasForeignKey(e => e.ItemId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4SiteEscalationOutbox_Item");
            });
            modelBuilder.Entity<Plan4FinanceCommitmentEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceCommitments", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceCommitments_Amounts", "CAST(\"CommittedAmount\" AS NUMERIC) >= 0 AND CAST(\"InvoicedAmount\" AS NUMERIC) >= 0 AND CAST(\"PaidAmount\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.Direction, e.CommitmentId }).IsUnique().HasDatabaseName("UX_Plan4FinanceCommitments_Company_Direction_Id");
                entity.HasIndex(e => new { e.CompanyId, e.Direction, e.Currency, e.PartyRef }).HasDatabaseName("IX_Plan4FinanceCommitments_Direction_Currency_Party");
            });
            modelBuilder.Entity<Plan4FinanceCommitmentMovementEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceCommitmentMovements", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceCommitmentMovements_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CommitmentId, e.MovementDate }).HasDatabaseName("IX_Plan4FinanceCommitmentMovements_Commitment_Date");
                entity.HasIndex(e => new { e.CommitmentId, e.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL").HasDatabaseName("UX_Plan4FinanceCommitmentMovements_Idempotency");
                entity.HasOne(e => e.Commitment).WithMany(e => e.Movements).HasForeignKey(e => e.CommitmentId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4FinanceCommitmentMovements_Commitment");
            });
            modelBuilder.Entity<Plan4FinanceOpenItemEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceOpenItems", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceOpenItems_Amounts", "CAST(\"OriginalAmount\" AS NUMERIC) >= 0 AND CAST(\"PaidAmount\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.Direction, e.OpenItemId }).IsUnique().HasDatabaseName("UX_Plan4FinanceOpenItems_Company_Direction_Id");
                entity.HasIndex(e => new { e.CompanyId, e.Direction, e.Currency, e.DueDate }).HasDatabaseName("IX_Plan4FinanceOpenItems_Direction_Currency_Due");
                entity.HasIndex(e => new { e.PartyRef, e.DueDate }).HasFilter("\"PartyRef\" IS NOT NULL").HasDatabaseName("IX_Plan4FinanceOpenItems_Party_Due");
                entity.HasOne(e => e.Commitment).WithMany(e => e.OpenItems).HasForeignKey(e => e.CommitmentId)
                    .OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_Plan4FinanceOpenItems_Commitment");
            });
            modelBuilder.Entity<Plan4FinanceOpenItemAllocationEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceOpenItemAllocations", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceOpenItemAllocations_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.OpenItemId, e.AllocationDate }).HasDatabaseName("IX_Plan4FinanceOpenItemAllocations_OpenItem_Date");
                entity.HasIndex(e => new { e.OpenItemId, e.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL").HasDatabaseName("UX_Plan4FinanceOpenItemAllocations_Idempotency");
                entity.HasOne(e => e.OpenItem).WithMany(e => e.Allocations).HasForeignKey(e => e.OpenItemId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4FinanceOpenItemAllocations_OpenItem");
            });
            modelBuilder.Entity<Plan4FinanceRetentionEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceRetentions", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceRetentions_Amounts", "CAST(\"WithheldAmount\" AS NUMERIC) >= 0 AND CAST(\"ReleasedAmount\" AS NUMERIC) >= 0 AND CAST(\"ForfeitedAmount\" AS NUMERIC) >= 0");
                    table.HasCheckConstraint("CK_Plan4FinanceRetentions_PercentCap", "(CAST(\"RetentionPercent\" AS NUMERIC) IS NULL OR (CAST(\"RetentionPercent\" AS NUMERIC) >= 0 AND CAST(\"RetentionPercent\" AS NUMERIC) <= 100)) AND (CAST(\"CumulativeCapAmount\" AS NUMERIC) IS NULL OR CAST(\"CumulativeCapAmount\" AS NUMERIC) >= 0)");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RowVersion).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.Direction, e.RetentionId }).IsUnique().HasDatabaseName("UX_Plan4FinanceRetentions_Company_Direction_Id");
                entity.HasIndex(e => new { e.CompanyId, e.Direction, e.Currency, e.ReleaseDueDate }).HasDatabaseName("IX_Plan4FinanceRetentions_Direction_Currency_Due");
            });
            modelBuilder.Entity<Plan4FinanceRetentionMovementEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceRetentionMovements", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceRetentionMovements_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.RetentionId, e.MovementDate }).HasDatabaseName("IX_Plan4FinanceRetentionMovements_Retention_Date");
                entity.HasIndex(e => new { e.RetentionId, e.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL").HasDatabaseName("UX_Plan4FinanceRetentionMovements_Idempotency");
                entity.HasOne(e => e.Retention).WithMany(e => e.Movements).HasForeignKey(e => e.RetentionId)
                    .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Plan4FinanceRetentionMovements_Retention");
            });
            modelBuilder.Entity<Plan4FinanceRetentionTrancheEntity>(entity =>
            {
                entity.ToTable("Plan4FinanceRetentionTranches", table =>
                {
                    table.HasCheckConstraint("CK_Plan4FinanceRetentionTranches_Percent", "CAST(\"Percent\" AS NUMERIC) > 0 AND CAST(\"Percent\" AS NUMERIC) <= 100");
                    table.HasCheckConstraint("CK_Plan4FinanceRetentionTranches_PlannedAmount", "CAST(\"PlannedAmount\" AS NUMERIC) IS NULL OR CAST(\"PlannedAmount\" AS NUMERIC) >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.RetentionId, e.SortOrder }).IsUnique().HasDatabaseName("UX_Plan4FinanceRetentionTranches_Retention_Order");
                entity.HasIndex(e => e.DueDate).HasDatabaseName("IX_Plan4FinanceRetentionTranches_Due");
                entity.HasOne(e => e.Retention).WithMany(e => e.Tranches).HasForeignKey(e => e.RetentionId)
                    .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_Plan4FinanceRetentionTranches_Retention");
            });
        }
    }
}
