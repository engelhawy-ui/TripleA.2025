using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddPlan4Persistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Plan4CrmOpportunities",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    OpportunityId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ClientName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ClientRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Stage = table.Column<int>(type: "INTEGER", nullable: false),
                    EstimatedValue = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    ProbabilityPercent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    ExpectedCloseDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    NextFollowUpDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    LastActivityDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    OwnerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Source = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOpportunities", x => x.Id);
                    table.CheckConstraint("CK_Plan4CrmOpportunities_EstimatedValue", "CAST(EstimatedValue AS NUMERIC) IS NULL OR CAST(EstimatedValue AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4CrmOpportunities_Probability", "CAST(ProbabilityPercent AS NUMERIC) IS NULL OR (CAST(ProbabilityPercent AS NUMERIC) >= 0 AND CAST(ProbabilityPercent AS NUMERIC) <= 100)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4EtaDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    InternalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    SignatureReference = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    SubmissionReference = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    SubmissionIdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    EtaUuid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    RejectionReason = table.Column<string>(type: "TEXT", nullable: true),
                    SubmissionAttempts = table.Column<int>(type: "INTEGER", nullable: false),
                    OriginalDocumentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SourceInvoiceRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4EtaDocuments", x => x.Id);
                    table.CheckConstraint("CK_Plan4EtaDocuments_AcceptedUuid", "Status <> 3 OR EtaUuid IS NOT NULL");
                    table.CheckConstraint("CK_Plan4EtaDocuments_CreditNoteOriginal", "Kind <> 1 OR OriginalDocumentId IS NOT NULL");
                    table.CheckConstraint("CK_Plan4EtaDocuments_RejectedReason", "Status <> 4 OR RejectionReason IS NOT NULL");
                    table.CheckConstraint("CK_Plan4EtaDocuments_Total", "CAST(TotalAmount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4EtaDocuments_VersionAttempts", "Version >= 1 AND SubmissionAttempts >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4EtaDocuments_Original",
                        column: x => x.OriginalDocumentId,
                        principalTable: "Plan4EtaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceCommitments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    CommitmentId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Direction = table.Column<int>(type: "INTEGER", nullable: false),
                    PartyRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PartyName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    CommittedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    InvoicedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    LastSyncedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceCommitments", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceCommitments_Amounts", "CAST(CommittedAmount AS NUMERIC) >= 0 AND CAST(InvoicedAmount AS NUMERIC) >= 0 AND CAST(PaidAmount AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceRetentions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    RetentionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Direction = table.Column<int>(type: "INTEGER", nullable: false),
                    PartyRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PartyName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    WithheldAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ReleasedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ForfeitedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ReleaseDueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ContractRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RetentionPercent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    CumulativeCapAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceRetentions", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceRetentions_Amounts", "CAST(WithheldAmount AS NUMERIC) >= 0 AND CAST(ReleasedAmount AS NUMERIC) >= 0 AND CAST(ForfeitedAmount AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4FinanceRetentions_PercentCap", "(CAST(RetentionPercent AS NUMERIC) IS NULL OR (CAST(RetentionPercent AS NUMERIC) >= 0 AND CAST(RetentionPercent AS NUMERIC) <= 100)) AND (CAST(CumulativeCapAmount AS NUMERIC) IS NULL OR CAST(CumulativeCapAmount AS NUMERIC) >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlAccounts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    NameAr = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AccountType = table.Column<int>(type: "INTEGER", nullable: false),
                    ParentId = table.Column<long>(type: "INTEGER", nullable: true),
                    IsPostable = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsContra = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsControl = table.Column<bool>(type: "INTEGER", nullable: false),
                    ControlModule = table.Column<int>(type: "INTEGER", nullable: false),
                    RequiredDimensions = table.Column<int>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlAccounts", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlAccounts_ControlModule", "(IsControl = 0 AND ControlModule = 0) OR (IsControl = 1 AND ControlModule <> 0 AND IsPostable = 1)");
                    table.CheckConstraint("CK_Plan4GlAccounts_DimensionsOnLeaves", "IsPostable = 1 OR RequiredDimensions = 0");
                    table.CheckConstraint("CK_Plan4GlAccounts_NotOwnParent", "ParentId IS NULL OR ParentId <> Id");
                    table.ForeignKey(
                        name: "FK_Plan4GlAccounts_Parent",
                        column: x => x.ParentId,
                        principalTable: "Plan4GlAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlJournalEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    EntryNumber = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceModule = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceDocumentRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ReversalOfEntryId = table.Column<long>(type: "INTEGER", nullable: true),
                    ReversedByEntryId = table.Column<long>(type: "INTEGER", nullable: true),
                    ReversalReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedByRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlJournalEntries", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlJournalEntries_ReversalLink", "(Source = 2 AND ReversalOfEntryId IS NOT NULL AND ReversalReason IS NOT NULL) OR (Source <> 2 AND ReversalOfEntryId IS NULL)");
                    table.CheckConstraint("CK_Plan4GlJournalEntries_ReversedStatus", "(Status = 2 AND ReversedByEntryId IS NOT NULL) OR (Status <> 2 AND ReversedByEntryId IS NULL)");
                    table.CheckConstraint("CK_Plan4GlJournalEntries_SubledgerSource", "Source <> 1 OR (SourceModule <> 0 AND SourceDocumentRef IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalEntries_ReversalOf",
                        column: x => x.ReversalOfEntryId,
                        principalTable: "Plan4GlJournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalEntries_ReversedBy",
                        column: x => x.ReversedByEntryId,
                        principalTable: "Plan4GlJournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlPeriods",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: false),
                    Month = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    CloseCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ReopenCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ClosedByRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    LastReopenReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    LastReopenRequestedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    LastReopenApprovedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlPeriods", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlPeriods_Counts", "CloseCount >= 0 AND ReopenCount >= 0");
                    table.CheckConstraint("CK_Plan4GlPeriods_YearMonth", "Year >= 2000 AND Year <= 2100 AND Month >= 1 AND Month <= 12");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrEngineerCapacities",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    EmployeeRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    EmployeeName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    PeriodLabel = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    CapacityHours = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: false),
                    EmploymentCost = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrEngineerCapacities", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrEngineerCapacities_Values", "CAST(CapacityHours AS NUMERIC) > 0 AND CAST(EmploymentCost AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrLeavePolicies",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    EmployeeRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    LeaveType = table.Column<int>(type: "INTEGER", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    OpeningBalanceDays = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: false),
                    EntitlementDays = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: false),
                    CarriedOverDays = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: false),
                    CarryOverCapDays = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: true),
                    AllowNegativeBalance = table.Column<bool>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrLeavePolicies", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrLeavePolicies_Dates", "EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom");
                    table.CheckConstraint("CK_Plan4HrLeavePolicies_Days", "CAST(EntitlementDays AS NUMERIC) >= 0 AND CAST(CarriedOverDays AS NUMERIC) >= 0 AND (CAST(CarryOverCapDays AS NUMERIC) IS NULL OR CAST(CarryOverCapDays AS NUMERIC) >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrLeaveRequests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    RequestId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    EmployeeRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    LeaveType = table.Column<int>(type: "INTEGER", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    HalfDayAtStart = table.Column<bool>(type: "INTEGER", nullable: false),
                    HalfDayAtEnd = table.Column<bool>(type: "INTEGER", nullable: false),
                    RequestedWorkingDays = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: true),
                    DecidedByRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DecisionReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrLeaveRequests", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrLeaveRequests_Dates", "ToDate >= FromDate");
                    table.CheckConstraint("CK_Plan4HrLeaveRequests_WorkingDays", "CAST(RequestedWorkingDays AS NUMERIC) IS NULL OR CAST(RequestedWorkingDays AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrPayrollRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    PeriodLabel = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ApprovedByRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrPayrollRuns", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrPayrollRuns_PeriodDates", "PeriodFrom IS NULL OR PeriodTo IS NULL OR PeriodTo >= PeriodFrom");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrTimesheetEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    EntryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    EmployeeRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ProjectRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Category = table.Column<int>(type: "INTEGER", nullable: false),
                    Hours = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: false),
                    BillingRate = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrTimesheetEntries", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrTimesheetEntries_BillableProject", "Category <> 0 OR ProjectRef IS NOT NULL");
                    table.CheckConstraint("CK_Plan4HrTimesheetEntries_BillingRate", "(CAST(BillingRate AS NUMERIC) IS NULL OR CAST(BillingRate AS NUMERIC) >= 0) AND (Category = 0 OR CAST(BillingRate AS NUMERIC) IS NULL)");
                    table.CheckConstraint("CK_Plan4HrTimesheetEntries_Hours", "CAST(Hours AS NUMERIC) > 0 AND CAST(Hours AS NUMERIC) <= 24");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrWorkCalendars",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    WeekendDaysMask = table.Column<int>(type: "INTEGER", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrWorkCalendars", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrWorkCalendars_WeekendMask", "WeekendDaysMask >= 0 AND WeekendDaysMask <= 127");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAssociations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    AssociationKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ReceiptPrefix = table.Column<string>(type: "TEXT", maxLength: 12, nullable: false),
                    FirstReceiptSequence = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAssociations", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersAssociations_FirstSequence", "FirstReceiptSequence >= 1");
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteControlItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    ProjectRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Location = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    RaisedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Responsible = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Verifier = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    EscalationTo = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceBaseline = table.Column<int>(type: "INTEGER", nullable: false),
                    RejectionCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ReopenCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ClosedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ClosureNote = table.Column<string>(type: "TEXT", nullable: true),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteControlItems", x => x.Id);
                    table.CheckConstraint("CK_Plan4SiteControlItems_CancelReason", "Status <> 5 OR CancelReason IS NOT NULL");
                    table.CheckConstraint("CK_Plan4SiteControlItems_ClosedFields", "Status <> 4 OR (ClosedAtUtc IS NOT NULL AND ClosedBy IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4SiteControlItems_Counters", "EvidenceBaseline >= 0 AND RejectionCount >= 0 AND ReopenCount >= 0");
                    table.CheckConstraint("CK_Plan4SiteControlItems_VerifierNotResponsible", "Verifier <> Responsible");
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmFollowUps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OpportunityId = table.Column<long>(type: "INTEGER", nullable: false),
                    FollowUpId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    CompletedDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    OwnerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmFollowUps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4CrmFollowUps_Opportunity",
                        column: x => x.OpportunityId,
                        principalTable: "Plan4CrmOpportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOffers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    OfferId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Number = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    OpportunityId = table.Column<long>(type: "INTEGER", nullable: true),
                    ClientName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ClientRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    IssueDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    DiscountPercent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    TaxPercent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    Terms = table.Column<string>(type: "TEXT", nullable: true),
                    ConvertedContractRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ConvertedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOffers", x => x.Id);
                    table.CheckConstraint("CK_Plan4CrmOffers_Converted", "Status <> 5 OR ConvertedContractRef IS NOT NULL");
                    table.CheckConstraint("CK_Plan4CrmOffers_DiscountAmount", "CAST(DiscountAmount AS NUMERIC) IS NULL OR CAST(DiscountAmount AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4CrmOffers_PercentRanges", "(CAST(DiscountPercent AS NUMERIC) IS NULL OR (CAST(DiscountPercent AS NUMERIC) >= 0 AND CAST(DiscountPercent AS NUMERIC) <= 100)) AND (CAST(TaxPercent AS NUMERIC) IS NULL OR (CAST(TaxPercent AS NUMERIC) >= 0 AND CAST(TaxPercent AS NUMERIC) <= 100))");
                    table.CheckConstraint("CK_Plan4CrmOffers_ValidityDates", "IssueDate IS NULL OR ValidUntil IS NULL OR ValidUntil >= IssueDate");
                    table.ForeignKey(
                        name: "FK_Plan4CrmOffers_Opportunity",
                        column: x => x.OpportunityId,
                        principalTable: "Plan4CrmOpportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOpportunityStageChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OpportunityId = table.Column<long>(type: "INTEGER", nullable: false),
                    FromStage = table.Column<int>(type: "INTEGER", nullable: false),
                    ToStage = table.Column<int>(type: "INTEGER", nullable: false),
                    IsReopen = table.Column<bool>(type: "INTEGER", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ChangedByRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOpportunityStageChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4CrmOpportunityStageChanges_Opportunity",
                        column: x => x.OpportunityId,
                        principalTable: "Plan4CrmOpportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4EtaDocumentTransitions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    FromStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    ToStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    ActorRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4EtaDocumentTransitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4EtaDocumentTransitions_Document",
                        column: x => x.DocumentId,
                        principalTable: "Plan4EtaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4EtaSubmissionReceipts",
                columns: table => new
                {
                    LocalReceiptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    DocumentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    InternalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    EtaUuid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    RejectionReason = table.Column<string>(type: "TEXT", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4EtaSubmissionReceipts", x => x.LocalReceiptId);
                    table.CheckConstraint("CK_Plan4EtaSubmissionReceipts_Outcome", "(Status = 1 AND EtaUuid IS NOT NULL) OR (Status = 2 AND RejectionReason IS NOT NULL) OR Status = 0");
                    table.ForeignKey(
                        name: "FK_Plan4EtaSubmissionReceipts_Document",
                        column: x => x.DocumentId,
                        principalTable: "Plan4EtaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceCommitmentMovements",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CommitmentId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    MovementDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    SourceDocumentRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceCommitmentMovements", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceCommitmentMovements_Amount", "CAST(Amount AS NUMERIC) <> 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceCommitmentMovements_Commitment",
                        column: x => x.CommitmentId,
                        principalTable: "Plan4FinanceCommitments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceOpenItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(type: "INTEGER", nullable: false),
                    OpenItemId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Direction = table.Column<int>(type: "INTEGER", nullable: false),
                    PartyRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PartyName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    CommitmentId = table.Column<long>(type: "INTEGER", nullable: true),
                    SourceDocumentRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceOpenItems", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceOpenItems_Amounts", "CAST(OriginalAmount AS NUMERIC) >= 0 AND CAST(PaidAmount AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceOpenItems_Commitment",
                        column: x => x.CommitmentId,
                        principalTable: "Plan4FinanceCommitments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceRetentionMovements",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RetentionId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    MovementDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    SourceDocumentRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceRetentionMovements", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceRetentionMovements_Amount", "CAST(Amount AS NUMERIC) <> 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceRetentionMovements_Retention",
                        column: x => x.RetentionId,
                        principalTable: "Plan4FinanceRetentions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceRetentionTranches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RetentionId = table.Column<long>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Percent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    PlannedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceRetentionTranches", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceRetentionTranches_Percent", "CAST(Percent AS NUMERIC) > 0 AND CAST(Percent AS NUMERIC) <= 100");
                    table.CheckConstraint("CK_Plan4FinanceRetentionTranches_PlannedAmount", "CAST(PlannedAmount AS NUMERIC) IS NULL OR CAST(PlannedAmount AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceRetentionTranches_Retention",
                        column: x => x.RetentionId,
                        principalTable: "Plan4FinanceRetentions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlJournalLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EntryId = table.Column<long>(type: "INTEGER", nullable: false),
                    LineNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    AccountId = table.Column<long>(type: "INTEGER", nullable: false),
                    Debit = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Credit = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ProjectRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ClientRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    SupplierRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    EmployeeRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CostCenterRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ContractRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Memo = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlJournalLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlJournalLines_OneSide", "(CAST(Debit AS NUMERIC) > 0 AND CAST(Credit AS NUMERIC) = 0) OR (CAST(Credit AS NUMERIC) > 0 AND CAST(Debit AS NUMERIC) = 0)");
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalLines_Account",
                        column: x => x.AccountId,
                        principalTable: "Plan4GlAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalLines_Entry",
                        column: x => x.EntryId,
                        principalTable: "Plan4GlJournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrPayslips",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PayrollRunId = table.Column<long>(type: "INTEGER", nullable: false),
                    EmployeeRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    EmployeeName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    BaseSalary = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalEarnings = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    GrossPay = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalDeductions = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    NetPay = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalEmployerCosts = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalEmploymentCost = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrPayslips", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrPayslips_NonNegativeParts", "CAST(BaseSalary AS NUMERIC) >= 0 AND CAST(TotalEarnings AS NUMERIC) >= 0 AND CAST(TotalDeductions AS NUMERIC) >= 0 AND CAST(TotalEmployerCosts AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4HrPayslips_Totals", "CAST(GrossPay AS NUMERIC) = CAST(BaseSalary AS NUMERIC) + CAST(TotalEarnings AS NUMERIC) AND CAST(NetPay AS NUMERIC) = CAST(GrossPay AS NUMERIC) - CAST(TotalDeductions AS NUMERIC) AND CAST(TotalEmploymentCost AS NUMERIC) = CAST(GrossPay AS NUMERIC) + CAST(TotalEmployerCosts AS NUMERIC)");
                    table.ForeignKey(
                        name: "FK_Plan4HrPayslips_Run",
                        column: x => x.PayrollRunId,
                        principalTable: "Plan4HrPayrollRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrHolidays",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WorkCalendarId = table.Column<long>(type: "INTEGER", nullable: false),
                    HolidayDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrHolidays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4HrHolidays_Calendar",
                        column: x => x.WorkCalendarId,
                        principalTable: "Plan4HrWorkCalendars",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundExpenses",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ExpenseDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundExpenses", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundExpenses_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersFundExpenses_NotDeposit", "FundKind <> 3");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersFundExpenses_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFunds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFunds", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFunds_RestrictedOpening", "FundKind = 1 OR CAST(OpeningBalance AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersFunds_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundTransfers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FromFundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    ToFundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TransferDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundTransfers", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundTransfers_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersFundTransfers_DifferentFunds", "FromFundKind <> ToFundKind");
                    table.CheckConstraint("CK_Plan4OwnersFundTransfers_NotFromDeposit", "FromFundKind <> 3");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersFundTransfers_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenancePlans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    AssetName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    TaskTitle = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    FrequencyUnit = table.Column<int>(type: "INTEGER", nullable: false),
                    IntervalCount = table.Column<int>(type: "INTEGER", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Policy = table.Column<int>(type: "INTEGER", nullable: false),
                    GraceDays = table.Column<int>(type: "INTEGER", nullable: false),
                    LeadAlertDays = table.Column<int>(type: "INTEGER", nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    ResponsibleName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastCompletedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenancePlans", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersMaintenancePlans_EstimatedCost", "EstimatedCost IS NULL OR CAST(EstimatedCost AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4OwnersMaintenancePlans_Interval", "IntervalCount >= 1 AND GraceDays >= 0 AND LeadAlertDays >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenancePlans_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersQuorumRules",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FirstCallFraction = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    SecondCallFraction = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: true),
                    Basis = table.Column<int>(type: "INTEGER", nullable: false),
                    MinimumNoticeDays = table.Column<int>(type: "INTEGER", nullable: false),
                    MaxProxiesPerHolder = table.Column<int>(type: "INTEGER", nullable: false),
                    CountIneligibleInQuorumBase = table.Column<bool>(type: "INTEGER", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersQuorumRules", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersQuorumRules_Fractions", "CAST(FirstCallFraction AS NUMERIC) > 0 AND CAST(FirstCallFraction AS NUMERIC) <= 1 AND (SecondCallFraction IS NULL OR (CAST(SecondCallFraction AS NUMERIC) > 0 AND CAST(SecondCallFraction AS NUMERIC) <= 1))");
                    table.CheckConstraint("CK_Plan4OwnersQuorumRules_Limits", "MinimumNoticeDays >= 0 AND MaxProxiesPerHolder >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersQuorumRules_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersUnits",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitCode = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UnitLabel = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    OwnerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    VotingWeight = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: false),
                    IsEligibleToVote = table.Column<bool>(type: "INTEGER", nullable: false),
                    IneligibilityReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersUnits", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersUnits_IneligibilityReason", "IsEligibleToVote = 1 OR IneligibilityReason IS NOT NULL");
                    table.CheckConstraint("CK_Plan4OwnersUnits_VotingWeight", "CAST(VotingWeight AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersUnits_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersWorkOrders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceReferenceId = table.Column<long>(type: "INTEGER", nullable: true),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AssignedTo = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    EstimatedCost = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    ActualCost = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CompletionNote = table.Column<string>(type: "TEXT", nullable: true),
                    VerifiedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersWorkOrders", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersWorkOrders_Costs", "(EstimatedCost IS NULL OR CAST(EstimatedCost AS NUMERIC) >= 0) AND (ActualCost IS NULL OR CAST(ActualCost AS NUMERIC) >= 0)");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersWorkOrders_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteControlEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EvidenceNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    AddedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AddedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteControlEvidence", x => x.Id);
                    table.CheckConstraint("CK_Plan4SiteControlEvidence_Number", "EvidenceNumber >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4SiteControlEvidence_Item",
                        column: x => x.ItemId,
                        principalTable: "Plan4SiteControlItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteControlHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Action = table.Column<int>(type: "INTEGER", nullable: false),
                    FromStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    ToStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteControlHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4SiteControlHistory_Item",
                        column: x => x.ItemId,
                        principalTable: "Plan4SiteControlItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteEscalationOutbox",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    DaysOverdue = table.Column<int>(type: "INTEGER", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    NotifyPerson = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Message = table.Column<string>(type: "TEXT", nullable: false),
                    DedupeKey = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteEscalationOutbox", x => x.Id);
                    table.CheckConstraint("CK_Plan4SiteEscalationOutbox_Level", "Level >= 1 AND DaysOverdue >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4SiteEscalationOutbox_Item",
                        column: x => x.ItemId,
                        principalTable: "Plan4SiteControlItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOfferLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OfferId = table.Column<long>(type: "INTEGER", nullable: false),
                    LineNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Quantity = table.Column<decimal>(type: "TEXT", precision: 18, scale: 3, nullable: true),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOfferLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4CrmOfferLines_Values", "(CAST(Quantity AS NUMERIC) IS NULL OR CAST(Quantity AS NUMERIC) >= 0) AND (CAST(UnitPrice AS NUMERIC) IS NULL OR CAST(UnitPrice AS NUMERIC) >= 0)");
                    table.ForeignKey(
                        name: "FK_Plan4CrmOfferLines_Offer",
                        column: x => x.OfferId,
                        principalTable: "Plan4CrmOffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceOpenItemAllocations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OpenItemId = table.Column<long>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    AllocationDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    PaymentRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceOpenItemAllocations", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceOpenItemAllocations_Amount", "CAST(Amount AS NUMERIC) <> 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceOpenItemAllocations_OpenItem",
                        column: x => x.OpenItemId,
                        principalTable: "Plan4FinanceOpenItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrPayslipLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PayslipId = table.Column<long>(type: "INTEGER", nullable: false),
                    LineNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    FixedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    Percent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    PercentBaseAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    ComputedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrPayslipLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrPayslipLines_FixedXorPercent", "(CAST(FixedAmount AS NUMERIC) IS NOT NULL AND CAST(Percent AS NUMERIC) IS NULL AND CAST(PercentBaseAmount AS NUMERIC) IS NULL) OR (CAST(FixedAmount AS NUMERIC) IS NULL AND CAST(Percent AS NUMERIC) IS NOT NULL AND CAST(PercentBaseAmount AS NUMERIC) IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4HrPayslipLines_Values", "(CAST(FixedAmount AS NUMERIC) IS NULL OR CAST(FixedAmount AS NUMERIC) >= 0) AND (CAST(Percent AS NUMERIC) IS NULL OR (CAST(Percent AS NUMERIC) >= 0 AND CAST(Percent AS NUMERIC) <= 100)) AND (CAST(PercentBaseAmount AS NUMERIC) IS NULL OR CAST(PercentBaseAmount AS NUMERIC) >= 0) AND CAST(ComputedAmount AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4HrPayslipLines_Payslip",
                        column: x => x.PayslipId,
                        principalTable: "Plan4HrPayslips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenanceChecklistItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlanId = table.Column<long>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemText = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    IsRequired = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenanceChecklistItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceChecklistItems_Plan",
                        column: x => x.PlanId,
                        principalTable: "Plan4OwnersMaintenancePlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenanceCompletions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlanId = table.Column<long>(type: "INTEGER", nullable: false),
                    CompletedOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ActualCost = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    PerformedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenanceCompletions", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersMaintenanceCompletions_ActualCost", "ActualCost IS NULL OR CAST(ActualCost AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceCompletions_Plan",
                        column: x => x.PlanId,
                        principalTable: "Plan4OwnersMaintenancePlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMeetings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    QuorumRuleId = table.Column<long>(type: "INTEGER", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    CallNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    ScheduledAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    NoticeSentOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ChairName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    SecretaryName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Location = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    HeldAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMeetings", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersMeetings_CallNumber", "CallNumber >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetings_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetings_QuorumRule",
                        column: x => x.QuorumRuleId,
                        principalTable: "Plan4OwnersQuorumRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAdvanceRefunds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    RefundDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAdvanceRefunds", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersAdvanceRefunds_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefunds_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefunds_Unit",
                        column: x => x.UnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersClaims",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    ClaimId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    IssuedDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    IsCancelled = table.Column<bool>(type: "INTEGER", nullable: false),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersClaims", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersClaims_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersClaims_CancelReason", "IsCancelled = 0 OR CancelReason IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersClaims_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersClaims_Unit",
                        column: x => x.UnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersReceipts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Number = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    ReceiptYear = table.Column<int>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ReceiptDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Method = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    AdvanceFundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    AdvanceOriginalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    AdvanceAppliedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    AdvanceRefundedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ReversalNumber = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ReversalDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ReversalReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersReceipts", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersReceipts_AdvanceAmounts", "CAST(AdvanceOriginalAmount AS NUMERIC) >= 0 AND CAST(AdvanceAppliedAmount AS NUMERIC) >= 0 AND CAST(AdvanceRefundedAmount AS NUMERIC) >= 0 AND CAST(AdvanceAppliedAmount AS NUMERIC) + CAST(AdvanceRefundedAmount AS NUMERIC) <= CAST(AdvanceOriginalAmount AS NUMERIC) AND CAST(AdvanceOriginalAmount AS NUMERIC) <= CAST(Amount AS NUMERIC)");
                    table.CheckConstraint("CK_Plan4OwnersReceipts_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersReceipts_ReversalFields", "(Status = 1 AND ReversalNumber IS NOT NULL AND ReversalDate IS NOT NULL AND ReversalReason IS NOT NULL AND ReversalDate >= ReceiptDate) OR (Status <> 1 AND ReversalNumber IS NULL)");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceipts_Association",
                        column: x => x.AssociationId,
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceipts_Unit",
                        column: x => x.UnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenanceCompletionItems",
                columns: table => new
                {
                    CompletionId = table.Column<long>(type: "INTEGER", nullable: false),
                    ChecklistItemId = table.Column<long>(type: "INTEGER", nullable: false),
                    IsCompleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenanceCompletionItems", x => new { x.CompletionId, x.ChecklistItemId });
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceCompletionItems_Completion",
                        column: x => x.CompletionId,
                        principalTable: "Plan4OwnersMaintenanceCompletions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceCompletionItems_Item",
                        column: x => x.ChecklistItemId,
                        principalTable: "Plan4OwnersMaintenanceChecklistItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMeetingAgendaItems",
                columns: table => new
                {
                    MeetingId = table.Column<long>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemText = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMeetingAgendaItems", x => new { x.MeetingId, x.SortOrder });
                    table.CheckConstraint("CK_Plan4OwnersMeetingAgendaItems_Order", "SortOrder >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAgendaItems_Meeting",
                        column: x => x.MeetingId,
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersProxyGrants",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GrantorUnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    HolderKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    HolderName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    HolderUnitId = table.Column<long>(type: "INTEGER", nullable: true),
                    IssuedOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    MeetingId = table.Column<long>(type: "INTEGER", nullable: true),
                    RevokedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    DocumentReference = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersProxyGrants", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersProxyGrants_Dates", "ValidTo IS NULL OR ValidTo >= ValidFrom");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersProxyGrants_GrantorUnit",
                        column: x => x.GrantorUnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersProxyGrants_HolderUnit",
                        column: x => x.HolderUnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersProxyGrants_Meeting",
                        column: x => x.MeetingId,
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersResolutions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MeetingId = table.Column<long>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    ResolutionText = table.Column<string>(type: "TEXT", nullable: false),
                    RequiredFraction = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    Denominator = table.Column<int>(type: "INTEGER", nullable: false),
                    Comparison = table.Column<int>(type: "INTEGER", nullable: false),
                    ByVotingWeight = table.Column<bool>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    EffectiveOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersResolutions", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersResolutions_Fraction", "CAST(RequiredFraction AS NUMERIC) > 0 AND CAST(RequiredFraction AS NUMERIC) <= 1");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutions_Meeting",
                        column: x => x.MeetingId,
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAdvanceRefundSources",
                columns: table => new
                {
                    RefundId = table.Column<long>(type: "INTEGER", nullable: false),
                    ReceiptId = table.Column<long>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAdvanceRefundSources", x => new { x.RefundId, x.ReceiptId });
                    table.CheckConstraint("CK_Plan4OwnersAdvanceRefundSources_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefundSources_Receipt",
                        column: x => x.ReceiptId,
                        principalTable: "Plan4OwnersReceipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefundSources_Refund",
                        column: x => x.RefundId,
                        principalTable: "Plan4OwnersAdvanceRefunds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersReceiptAllocations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ReceiptId = table.Column<long>(type: "INTEGER", nullable: false),
                    ClaimId = table.Column<long>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    AllocationDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    IsReversed = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersReceiptAllocations", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersReceiptAllocations_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceiptAllocations_Claim",
                        column: x => x.ClaimId,
                        principalTable: "Plan4OwnersClaims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceiptAllocations_Receipt",
                        column: x => x.ReceiptId,
                        principalTable: "Plan4OwnersReceipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMeetingAttendances",
                columns: table => new
                {
                    MeetingId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    Mode = table.Column<int>(type: "INTEGER", nullable: false),
                    ProxyId = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMeetingAttendances", x => new { x.MeetingId, x.UnitId });
                    table.CheckConstraint("CK_Plan4OwnersMeetingAttendances_ProxyMode", "(Mode = 1 AND ProxyId IS NOT NULL) OR (Mode <> 1 AND ProxyId IS NULL)");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAttendances_Meeting",
                        column: x => x.MeetingId,
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAttendances_Proxy",
                        column: x => x.ProxyId,
                        principalTable: "Plan4OwnersProxyGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAttendances_Unit",
                        column: x => x.UnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersResolutionBallots",
                columns: table => new
                {
                    ResolutionId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    Choice = table.Column<int>(type: "INTEGER", nullable: false),
                    ProxyId = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersResolutionBallots", x => new { x.ResolutionId, x.UnitId });
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutionBallots_Proxy",
                        column: x => x.ProxyId,
                        principalTable: "Plan4OwnersProxyGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutionBallots_Resolution",
                        column: x => x.ResolutionId,
                        principalTable: "Plan4OwnersResolutions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutionBallots_Unit",
                        column: x => x.UnitId,
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmFollowUps_Open_Due",
                table: "Plan4CrmFollowUps",
                columns: new[] { "DueDate", "OpportunityId" },
                filter: "CompletedDate IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmFollowUps_Opportunity_FollowUpId",
                table: "Plan4CrmFollowUps",
                columns: new[] { "OpportunityId", "FollowUpId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOfferLines_Offer_Line",
                table: "Plan4CrmOfferLines",
                columns: new[] { "OfferId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOffers_Company_Status_ValidUntil",
                table: "Plan4CrmOffers",
                columns: new[] { "CompanyId", "Status", "ValidUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOffers_Opportunity",
                table: "Plan4CrmOffers",
                column: "OpportunityId",
                filter: "OpportunityId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOffers_Company_Number",
                table: "Plan4CrmOffers",
                columns: new[] { "CompanyId", "Number" },
                unique: true,
                filter: "Number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOffers_Company_OfferId",
                table: "Plan4CrmOffers",
                columns: new[] { "CompanyId", "OfferId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunities_ClientRef",
                table: "Plan4CrmOpportunities",
                column: "ClientRef",
                filter: "ClientRef IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunities_Company_ExpectedClose",
                table: "Plan4CrmOpportunities",
                columns: new[] { "CompanyId", "ExpectedCloseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunities_Company_Stage_FollowUp",
                table: "Plan4CrmOpportunities",
                columns: new[] { "CompanyId", "Stage", "NextFollowUpDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOpportunities_Company_OpportunityId",
                table: "Plan4CrmOpportunities",
                columns: new[] { "CompanyId", "OpportunityId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunityStageChanges_Opportunity_At",
                table: "Plan4CrmOpportunityStageChanges",
                columns: new[] { "OpportunityId", "ChangedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaDocuments_Company_Status_Kind",
                table: "Plan4EtaDocuments",
                columns: new[] { "CompanyId", "Status", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaDocuments_Original_Status",
                table: "Plan4EtaDocuments",
                columns: new[] { "OriginalDocumentId", "Status" },
                filter: "OriginalDocumentId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocuments_Company_InternalId",
                table: "Plan4EtaDocuments",
                columns: new[] { "CompanyId", "InternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocuments_EtaUuid",
                table: "Plan4EtaDocuments",
                column: "EtaUuid",
                unique: true,
                filter: "EtaUuid IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocuments_SubmissionKey",
                table: "Plan4EtaDocuments",
                columns: new[] { "CompanyId", "SubmissionIdempotencyKey" },
                unique: true,
                filter: "SubmissionIdempotencyKey IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocumentTransitions_Document_Sequence",
                table: "Plan4EtaDocumentTransitions",
                columns: new[] { "DocumentId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaSubmissionReceipts_DocumentId",
                table: "Plan4EtaSubmissionReceipts",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaSubmissionReceipts_Internal_Payload",
                table: "Plan4EtaSubmissionReceipts",
                columns: new[] { "CompanyId", "InternalId", "PayloadHash" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaSubmissionReceipts_Status_Recorded",
                table: "Plan4EtaSubmissionReceipts",
                columns: new[] { "Status", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaSubmissionReceipts_IdempotencyKey",
                table: "Plan4EtaSubmissionReceipts",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceCommitmentMovements_Commitment_Date",
                table: "Plan4FinanceCommitmentMovements",
                columns: new[] { "CommitmentId", "MovementDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceCommitmentMovements_Idempotency",
                table: "Plan4FinanceCommitmentMovements",
                columns: new[] { "CommitmentId", "IdempotencyKey" },
                unique: true,
                filter: "IdempotencyKey IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceCommitments_Direction_Currency_Party",
                table: "Plan4FinanceCommitments",
                columns: new[] { "CompanyId", "Direction", "Currency", "PartyRef" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceCommitments_Company_Direction_Id",
                table: "Plan4FinanceCommitments",
                columns: new[] { "CompanyId", "Direction", "CommitmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItemAllocations_OpenItem_Date",
                table: "Plan4FinanceOpenItemAllocations",
                columns: new[] { "OpenItemId", "AllocationDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceOpenItemAllocations_Idempotency",
                table: "Plan4FinanceOpenItemAllocations",
                columns: new[] { "OpenItemId", "IdempotencyKey" },
                unique: true,
                filter: "IdempotencyKey IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItems_CommitmentId",
                table: "Plan4FinanceOpenItems",
                column: "CommitmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItems_Direction_Currency_Due",
                table: "Plan4FinanceOpenItems",
                columns: new[] { "CompanyId", "Direction", "Currency", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItems_Party_Due",
                table: "Plan4FinanceOpenItems",
                columns: new[] { "PartyRef", "DueDate" },
                filter: "PartyRef IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceOpenItems_Company_Direction_Id",
                table: "Plan4FinanceOpenItems",
                columns: new[] { "CompanyId", "Direction", "OpenItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceRetentionMovements_Retention_Date",
                table: "Plan4FinanceRetentionMovements",
                columns: new[] { "RetentionId", "MovementDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceRetentionMovements_Idempotency",
                table: "Plan4FinanceRetentionMovements",
                columns: new[] { "RetentionId", "IdempotencyKey" },
                unique: true,
                filter: "IdempotencyKey IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceRetentions_Direction_Currency_Due",
                table: "Plan4FinanceRetentions",
                columns: new[] { "CompanyId", "Direction", "Currency", "ReleaseDueDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceRetentions_Company_Direction_Id",
                table: "Plan4FinanceRetentions",
                columns: new[] { "CompanyId", "Direction", "RetentionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceRetentionTranches_Due",
                table: "Plan4FinanceRetentionTranches",
                column: "DueDate");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceRetentionTranches_Retention_Order",
                table: "Plan4FinanceRetentionTranches",
                columns: new[] { "RetentionId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlAccounts_Company_Type_Active",
                table: "Plan4GlAccounts",
                columns: new[] { "CompanyId", "AccountType", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlAccounts_ControlModule",
                table: "Plan4GlAccounts",
                columns: new[] { "CompanyId", "ControlModule" },
                filter: "IsControl = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlAccounts_Parent",
                table: "Plan4GlAccounts",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlAccounts_Company_Code",
                table: "Plan4GlAccounts",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalEntries_Company_Date_Status",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "EntryDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalEntries_ReversalOfEntryId",
                table: "Plan4GlJournalEntries",
                column: "ReversalOfEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalEntries_SourceDocument",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "SourceModule", "SourceDocumentRef" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalEntries_Company_Number",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "EntryNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalEntries_Idempotency",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true,
                filter: "IdempotencyKey IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalEntries_ReversedBy",
                table: "Plan4GlJournalEntries",
                column: "ReversedByEntryId",
                unique: true,
                filter: "ReversedByEntryId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalLines_Account_Entry",
                table: "Plan4GlJournalLines",
                columns: new[] { "AccountId", "EntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalLines_Client_Project",
                table: "Plan4GlJournalLines",
                columns: new[] { "ClientRef", "ProjectRef" },
                filter: "ClientRef IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalLines_Entry_Line",
                table: "Plan4GlJournalLines",
                columns: new[] { "EntryId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlPeriods_Company_Status",
                table: "Plan4GlPeriods",
                columns: new[] { "CompanyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlPeriods_Company_YearMonth",
                table: "Plan4GlPeriods",
                columns: new[] { "CompanyId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrEngineerCapacities_Employee_Period",
                table: "Plan4HrEngineerCapacities",
                columns: new[] { "CompanyId", "EmployeeRef", "PeriodLabel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrHolidays_Calendar_Date",
                table: "Plan4HrHolidays",
                columns: new[] { "WorkCalendarId", "HolidayDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrLeavePolicies_Employee_Type_From",
                table: "Plan4HrLeavePolicies",
                columns: new[] { "CompanyId", "EmployeeRef", "LeaveType", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrLeaveRequests_Company_Status_From",
                table: "Plan4HrLeaveRequests",
                columns: new[] { "CompanyId", "Status", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrLeaveRequests_Employee_Range",
                table: "Plan4HrLeaveRequests",
                columns: new[] { "CompanyId", "EmployeeRef", "FromDate", "ToDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrLeaveRequests_Company_RequestId",
                table: "Plan4HrLeaveRequests",
                columns: new[] { "CompanyId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayrollRuns_Company_Period",
                table: "Plan4HrPayrollRuns",
                columns: new[] { "CompanyId", "PeriodLabel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayslipLines_Payslip_Label_Kind",
                table: "Plan4HrPayslipLines",
                columns: new[] { "PayslipId", "Label", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayslipLines_Payslip_Line",
                table: "Plan4HrPayslipLines",
                columns: new[] { "PayslipId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrPayslips_Employee",
                table: "Plan4HrPayslips",
                column: "EmployeeRef");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayslips_Run_Employee",
                table: "Plan4HrPayslips",
                columns: new[] { "PayrollRunId", "EmployeeRef" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrTimesheetEntries_Employee_Date",
                table: "Plan4HrTimesheetEntries",
                columns: new[] { "CompanyId", "EmployeeRef", "EntryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrTimesheetEntries_Project_Date",
                table: "Plan4HrTimesheetEntries",
                columns: new[] { "ProjectRef", "EntryDate" },
                filter: "ProjectRef IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrTimesheetEntries_Company_EntryId",
                table: "Plan4HrTimesheetEntries",
                columns: new[] { "CompanyId", "EntryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrWorkCalendars_Company_Name_From",
                table: "Plan4HrWorkCalendars",
                columns: new[] { "CompanyId", "Name", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAdvanceRefunds_AssociationId",
                table: "Plan4OwnersAdvanceRefunds",
                column: "AssociationId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAdvanceRefunds_Unit_Fund",
                table: "Plan4OwnersAdvanceRefunds",
                columns: new[] { "UnitId", "FundKind" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAdvanceRefundSources_Receipt",
                table: "Plan4OwnersAdvanceRefundSources",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersAssociations_Company_Key",
                table: "Plan4OwnersAssociations",
                columns: new[] { "CompanyId", "AssociationKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersClaims_Association_Due",
                table: "Plan4OwnersClaims",
                columns: new[] { "AssociationId", "DueDate" },
                filter: "IsCancelled = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersClaims_Unit_Fund_Due",
                table: "Plan4OwnersClaims",
                columns: new[] { "UnitId", "FundKind", "DueDate" },
                filter: "IsCancelled = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersClaims_Association_ClaimId",
                table: "Plan4OwnersClaims",
                columns: new[] { "AssociationId", "ClaimId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundExpenses_Association_Fund_Date",
                table: "Plan4OwnersFundExpenses",
                columns: new[] { "AssociationId", "FundKind", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFunds_Association_Kind",
                table: "Plan4OwnersFunds",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundTransfers_Association_Date",
                table: "Plan4OwnersFundTransfers",
                columns: new[] { "AssociationId", "TransferDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersMaintenanceChecklistItems_Plan_Order",
                table: "Plan4OwnersMaintenanceChecklistItems",
                columns: new[] { "PlanId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenanceCompletionItems_ChecklistItemId",
                table: "Plan4OwnersMaintenanceCompletionItems",
                column: "ChecklistItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenanceCompletions_Plan_Date",
                table: "Plan4OwnersMaintenanceCompletions",
                columns: new[] { "PlanId", "CompletedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenancePlans_Association_Active",
                table: "Plan4OwnersMaintenancePlans",
                columns: new[] { "AssociationId", "IsActive", "LastCompletedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetingAttendances_ProxyId",
                table: "Plan4OwnersMeetingAttendances",
                column: "ProxyId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetingAttendances_Unit",
                table: "Plan4OwnersMeetingAttendances",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetings_Association_Scheduled",
                table: "Plan4OwnersMeetings",
                columns: new[] { "AssociationId", "ScheduledAtUtc", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetings_QuorumRuleId",
                table: "Plan4OwnersMeetings",
                column: "QuorumRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_Grantor_Validity",
                table: "Plan4OwnersProxyGrants",
                columns: new[] { "GrantorUnitId", "ValidFrom", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_Holder",
                table: "Plan4OwnersProxyGrants",
                column: "HolderKey");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_HolderUnitId",
                table: "Plan4OwnersProxyGrants",
                column: "HolderUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_Meeting",
                table: "Plan4OwnersProxyGrants",
                column: "MeetingId",
                filter: "MeetingId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersQuorumRules_Association_From",
                table: "Plan4OwnersQuorumRules",
                columns: new[] { "AssociationId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersReceiptAllocations_Claim_Active",
                table: "Plan4OwnersReceiptAllocations",
                columns: new[] { "ClaimId", "IsReversed" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersReceiptAllocations_Receipt",
                table: "Plan4OwnersReceiptAllocations",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceiptAllocations_Receipt_Claim_Source",
                table: "Plan4OwnersReceiptAllocations",
                columns: new[] { "ReceiptId", "ClaimId", "Source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersReceipts_Unit_Date",
                table: "Plan4OwnersReceipts",
                columns: new[] { "UnitId", "ReceiptDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_Association_Year_Sequence",
                table: "Plan4OwnersReceipts",
                columns: new[] { "AssociationId", "ReceiptYear", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_Idempotency",
                table: "Plan4OwnersReceipts",
                columns: new[] { "AssociationId", "IdempotencyKey" },
                unique: true,
                filter: "IdempotencyKey IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_Number",
                table: "Plan4OwnersReceipts",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_ReversalNumber",
                table: "Plan4OwnersReceipts",
                column: "ReversalNumber",
                unique: true,
                filter: "ReversalNumber IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersResolutionBallots_ProxyId",
                table: "Plan4OwnersResolutionBallots",
                column: "ProxyId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersResolutionBallots_Unit",
                table: "Plan4OwnersResolutionBallots",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersResolutions_Meeting_Status",
                table: "Plan4OwnersResolutions",
                columns: new[] { "MeetingId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnits_Association_Eligible",
                table: "Plan4OwnersUnits",
                columns: new[] { "AssociationId", "IsEligibleToVote" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersUnits_Association_Code",
                table: "Plan4OwnersUnits",
                columns: new[] { "AssociationId", "UnitCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersWorkOrders_Association_Status_Due",
                table: "Plan4OwnersWorkOrders",
                columns: new[] { "AssociationId", "Status", "DueAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersWorkOrders_Source",
                table: "Plan4OwnersWorkOrders",
                columns: new[] { "Source", "SourceReferenceId" },
                filter: "SourceReferenceId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlEvidence_Item_Added",
                table: "Plan4SiteControlEvidence",
                columns: new[] { "ItemId", "AddedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteControlEvidence_Item_Number",
                table: "Plan4SiteControlEvidence",
                columns: new[] { "ItemId", "EvidenceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteControlHistory_Item_Sequence",
                table: "Plan4SiteControlHistory",
                columns: new[] { "ItemId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlItems_Project_Status_Due",
                table: "Plan4SiteControlItems",
                columns: new[] { "CompanyId", "ProjectRef", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlItems_Responsible_Status_Due",
                table: "Plan4SiteControlItems",
                columns: new[] { "Responsible", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlItems_Verifier_Status",
                table: "Plan4SiteControlItems",
                columns: new[] { "Verifier", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteControlItems_Company_Kind_Code",
                table: "Plan4SiteControlItems",
                columns: new[] { "CompanyId", "Kind", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteEscalationOutbox_ItemId",
                table: "Plan4SiteEscalationOutbox",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteEscalationOutbox_Unsent",
                table: "Plan4SiteEscalationOutbox",
                column: "CreatedAtUtc",
                filter: "SentAtUtc IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteEscalationOutbox_DedupeKey",
                table: "Plan4SiteEscalationOutbox",
                column: "DedupeKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Plan4CrmFollowUps");

            migrationBuilder.DropTable(
                name: "Plan4CrmOfferLines");

            migrationBuilder.DropTable(
                name: "Plan4CrmOpportunityStageChanges");

            migrationBuilder.DropTable(
                name: "Plan4EtaDocumentTransitions");

            migrationBuilder.DropTable(
                name: "Plan4EtaSubmissionReceipts");

            migrationBuilder.DropTable(
                name: "Plan4FinanceCommitmentMovements");

            migrationBuilder.DropTable(
                name: "Plan4FinanceOpenItemAllocations");

            migrationBuilder.DropTable(
                name: "Plan4FinanceRetentionMovements");

            migrationBuilder.DropTable(
                name: "Plan4FinanceRetentionTranches");

            migrationBuilder.DropTable(
                name: "Plan4GlJournalLines");

            migrationBuilder.DropTable(
                name: "Plan4GlPeriods");

            migrationBuilder.DropTable(
                name: "Plan4HrEngineerCapacities");

            migrationBuilder.DropTable(
                name: "Plan4HrHolidays");

            migrationBuilder.DropTable(
                name: "Plan4HrLeavePolicies");

            migrationBuilder.DropTable(
                name: "Plan4HrLeaveRequests");

            migrationBuilder.DropTable(
                name: "Plan4HrPayslipLines");

            migrationBuilder.DropTable(
                name: "Plan4HrTimesheetEntries");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAdvanceRefundSources");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundExpenses");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFunds");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundTransfers");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenanceCompletionItems");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMeetingAgendaItems");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMeetingAttendances");

            migrationBuilder.DropTable(
                name: "Plan4OwnersReceiptAllocations");

            migrationBuilder.DropTable(
                name: "Plan4OwnersResolutionBallots");

            migrationBuilder.DropTable(
                name: "Plan4OwnersWorkOrders");

            migrationBuilder.DropTable(
                name: "Plan4SiteControlEvidence");

            migrationBuilder.DropTable(
                name: "Plan4SiteControlHistory");

            migrationBuilder.DropTable(
                name: "Plan4SiteEscalationOutbox");

            migrationBuilder.DropTable(
                name: "Plan4CrmOffers");

            migrationBuilder.DropTable(
                name: "Plan4EtaDocuments");

            migrationBuilder.DropTable(
                name: "Plan4FinanceOpenItems");

            migrationBuilder.DropTable(
                name: "Plan4FinanceRetentions");

            migrationBuilder.DropTable(
                name: "Plan4GlAccounts");

            migrationBuilder.DropTable(
                name: "Plan4GlJournalEntries");

            migrationBuilder.DropTable(
                name: "Plan4HrWorkCalendars");

            migrationBuilder.DropTable(
                name: "Plan4HrPayslips");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAdvanceRefunds");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenanceCompletions");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenanceChecklistItems");

            migrationBuilder.DropTable(
                name: "Plan4OwnersClaims");

            migrationBuilder.DropTable(
                name: "Plan4OwnersReceipts");

            migrationBuilder.DropTable(
                name: "Plan4OwnersProxyGrants");

            migrationBuilder.DropTable(
                name: "Plan4OwnersResolutions");

            migrationBuilder.DropTable(
                name: "Plan4SiteControlItems");

            migrationBuilder.DropTable(
                name: "Plan4CrmOpportunities");

            migrationBuilder.DropTable(
                name: "Plan4FinanceCommitments");

            migrationBuilder.DropTable(
                name: "Plan4HrPayrollRuns");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenancePlans");

            migrationBuilder.DropTable(
                name: "Plan4OwnersUnits");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMeetings");

            migrationBuilder.DropTable(
                name: "Plan4OwnersQuorumRules");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAssociations");
        }
    }
}
