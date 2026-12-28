using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SimpleAccountingAppNew.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class PostgresBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "triplea");

            migrationBuilder.CreateTable(
                name: "AccountingNoteTemplates",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TemplateName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    TemplateContent = table.Column<string>(type: "text", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingNoteTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppMetaEntries",
                schema: "triplea",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppMetaEntries", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "AuditEntries",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    SegmentId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    PrevHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LocalOffsetMinutes = table.Column<int>(type: "integer", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    MachineName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    EntityType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TableName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    EntityKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ChangesJson = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Authorities",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Authorities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BrickMaterials",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Length = table.Column<double>(type: "double precision", nullable: false),
                    Width = table.Column<double>(type: "double precision", nullable: false),
                    Height = table.Column<double>(type: "double precision", nullable: false),
                    MortarThicknessHorizontal = table.Column<double>(type: "double precision", nullable: false),
                    MortarThicknessVertical = table.Column<double>(type: "double precision", nullable: false),
                    WeightPerPiece = table.Column<double>(type: "double precision", nullable: false),
                    WallType = table.Column<string>(type: "text", nullable: false),
                    WallThickness = table.Column<double>(type: "double precision", nullable: false),
                    DefaultWastePercentage = table.Column<double>(type: "double precision", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrickMaterials", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CashFlowPlanItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    SourceKind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ExpectedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsSuggestedDate = table.Column<bool>(type: "boolean", nullable: false),
                    SuggestionBasis = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Certainty = table.Column<int>(type: "integer", nullable: false),
                    IsExcluded = table.Column<bool>(type: "boolean", nullable: false),
                    ExcludeReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecurrenceMonths = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashFlowPlanItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CertificatePaymentAllocations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    AgreementId = table.Column<int>(type: "integer", nullable: false),
                    CertificateId = table.Column<int>(type: "integer", nullable: true),
                    SupplierPaymentId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ReversedKind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ReversesAllocationId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificatePaymentAllocations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClientModelConfigurations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ModelName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DefaultGroundFloorArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    DefaultRepeatedFloorArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    DefaultMezzanineArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    DefaultBasementArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    DefaultRoofRoomsArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    DefaultWaterTankArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    DefaultFenceLength = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    HasMezzanineFloor = table.Column<bool>(type: "boolean", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientModelConfigurations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ContractorCertificateInvoices",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CertificateId = table.Column<int>(type: "integer", nullable: false),
                    AgreementId = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    SupplierOrContractorId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IssueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    GrossAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidBy = table.Column<int>(type: "integer", nullable: false),
                    OriginalInvoiceId = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorCertificateInvoices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Employees",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "text", nullable: false),
                    JobTitle = table.Column<string>(type: "text", nullable: true),
                    BaseSalary = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    NetSalary = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    HireDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ContractEndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    EndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EndReason = table.Column<string>(type: "text", nullable: true),
                    PhoneNumber = table.Column<string>(type: "text", nullable: true),
                    IdCardNumber = table.Column<string>(type: "text", nullable: true),
                    Email = table.Column<string>(type: "text", nullable: true),
                    InsuranceNumber = table.Column<string>(type: "text", nullable: true),
                    BankAccountNumber = table.Column<string>(type: "text", nullable: true),
                    Address = table.Column<string>(type: "text", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    OrganizationalStructure = table.Column<string>(type: "text", nullable: true),
                    Permissions = table.Column<string>(type: "text", nullable: true),
                    PhotoPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employees", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Engineers",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    EngineeringRegistry = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SyndicateRegistration = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ConsultantNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    StampImagePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SignatureImagePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IDCardNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CityAndGovernorate = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    PhoneNumber = table.Column<string>(type: "text", nullable: true),
                    Email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    TaxCardNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    OfficeAddress = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Engineers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LicenseActivities",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenseActivities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LicenseCities",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenseCities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LicenseCostCalculationSnapshots",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    ClientCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OwnerName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CityName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ActivityName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ModelName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TotalCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    LinesJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenseCostCalculationSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NotificationDismissals",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    RelatedEntityId = table.Column<int>(type: "integer", nullable: true),
                    RelatedEntityType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    DismissedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationDismissals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Notifications",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Message = table.Column<string>(type: "text", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    IsRead = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RelatedEntityId = table.Column<int>(type: "integer", nullable: true),
                    RelatedEntityType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActionUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ActionButtonText = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReminderDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsReminderSent = table.Column<bool>(type: "boolean", nullable: false),
                    AdditionalData = table.Column<string>(type: "text", nullable: true),
                    TargetUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsDesktopNotificationSent = table.Column<bool>(type: "boolean", nullable: false),
                    DesktopNotificationSentAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notifications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OfficeExpenses",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Description = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    Category = table.Column<string>(type: "text", nullable: false),
                    PaymentMethod = table.Column<string>(type: "text", nullable: false),
                    Receiver = table.Column<string>(type: "text", nullable: true),
                    ExpenseType = table.Column<string>(type: "text", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfficeExpenses", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "OwnersAssociations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DefaultBasis = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersAssociations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Partners",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    WorkCompensationMonthly = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    CapitalAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Partners", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOpportunities",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    OpportunityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ClientRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Stage = table.Column<int>(type: "integer", nullable: false),
                    EstimatedValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ProbabilityPercent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    ExpectedCloseDate = table.Column<DateOnly>(type: "date", nullable: true),
                    NextFollowUpDate = table.Column<DateOnly>(type: "date", nullable: true),
                    LastActivityDate = table.Column<DateOnly>(type: "date", nullable: true),
                    OwnerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Source = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOpportunities", x => x.Id);
                    table.CheckConstraint("CK_Plan4CrmOpportunities_EstimatedValue", "CAST(\"EstimatedValue\" AS NUMERIC) IS NULL OR CAST(\"EstimatedValue\" AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4CrmOpportunities_Probability", "CAST(\"ProbabilityPercent\" AS NUMERIC) IS NULL OR (CAST(\"ProbabilityPercent\" AS NUMERIC) >= 0 AND CAST(\"ProbabilityPercent\" AS NUMERIC) <= 100)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4EtaDocuments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    InternalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    SignatureReference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    SubmissionReference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    SubmissionIdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    EtaUuid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RejectionReason = table.Column<string>(type: "text", nullable: true),
                    SubmissionAttempts = table.Column<int>(type: "integer", nullable: false),
                    OriginalDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceInvoiceRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4EtaDocuments", x => x.Id);
                    table.CheckConstraint("CK_Plan4EtaDocuments_AcceptedUuid", "\"Status\" <> 3 OR \"EtaUuid\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4EtaDocuments_CreditNoteOriginal", "\"Kind\" <> 1 OR \"OriginalDocumentId\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4EtaDocuments_RejectedReason", "\"Status\" <> 4 OR \"RejectionReason\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4EtaDocuments_Total", "CAST(\"TotalAmount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4EtaDocuments_VersionAttempts", "\"Version\" >= 1 AND \"SubmissionAttempts\" >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4EtaDocuments_Original",
                        column: x => x.OriginalDocumentId,
                        principalSchema: "triplea",
                        principalTable: "Plan4EtaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceCommitments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    CommitmentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    PartyRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PartyName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    CommittedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InvoicedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    SourceRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LastSyncedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceCommitments", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceCommitments_Amounts", "CAST(\"CommittedAmount\" AS NUMERIC) >= 0 AND CAST(\"InvoicedAmount\" AS NUMERIC) >= 0 AND CAST(\"PaidAmount\" AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceRetentions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    RetentionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    PartyRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PartyName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    WithheldAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ReleasedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ForfeitedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ReleaseDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ContractRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RetentionPercent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    CumulativeCapAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceRetentions", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceRetentions_Amounts", "CAST(\"WithheldAmount\" AS NUMERIC) >= 0 AND CAST(\"ReleasedAmount\" AS NUMERIC) >= 0 AND CAST(\"ForfeitedAmount\" AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4FinanceRetentions_PercentCap", "(CAST(\"RetentionPercent\" AS NUMERIC) IS NULL OR (CAST(\"RetentionPercent\" AS NUMERIC) >= 0 AND CAST(\"RetentionPercent\" AS NUMERIC) <= 100)) AND (CAST(\"CumulativeCapAmount\" AS NUMERIC) IS NULL OR CAST(\"CumulativeCapAmount\" AS NUMERIC) >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlAccounts",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AccountType = table.Column<int>(type: "integer", nullable: false),
                    ParentId = table.Column<long>(type: "bigint", nullable: true),
                    IsPostable = table.Column<bool>(type: "boolean", nullable: false),
                    IsContra = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsControl = table.Column<bool>(type: "boolean", nullable: false),
                    ControlModule = table.Column<int>(type: "integer", nullable: false),
                    RequiredDimensions = table.Column<int>(type: "integer", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlAccounts", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlAccounts_ControlModule", "(NOT \"IsControl\" AND \"ControlModule\" = 0) OR (\"IsControl\" AND \"ControlModule\" <> 0 AND \"IsPostable\")");
                    table.CheckConstraint("CK_Plan4GlAccounts_DimensionsOnLeaves", "\"IsPostable\" OR \"RequiredDimensions\" = 0");
                    table.CheckConstraint("CK_Plan4GlAccounts_NotOwnParent", "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"");
                    table.ForeignKey(
                        name: "FK_Plan4GlAccounts_Parent",
                        column: x => x.ParentId,
                        principalSchema: "triplea",
                        principalTable: "Plan4GlAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlJournalEntries",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    EntryNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    SourceModule = table.Column<int>(type: "integer", nullable: false),
                    SourceDocumentRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ReversalOfEntryId = table.Column<long>(type: "bigint", nullable: true),
                    ReversedByEntryId = table.Column<long>(type: "bigint", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedByRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlJournalEntries", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlJournalEntries_ReversalLink", "(\"Source\" = 2 AND \"ReversalOfEntryId\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL) OR (\"Source\" <> 2 AND \"ReversalOfEntryId\" IS NULL)");
                    table.CheckConstraint("CK_Plan4GlJournalEntries_ReversedStatus", "(\"Status\" = 2 AND \"ReversedByEntryId\" IS NOT NULL) OR (\"Status\" <> 2 AND \"ReversedByEntryId\" IS NULL)");
                    table.CheckConstraint("CK_Plan4GlJournalEntries_SubledgerSource", "\"Source\" <> 1 OR (\"SourceModule\" <> 0 AND \"SourceDocumentRef\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalEntries_ReversalOf",
                        column: x => x.ReversalOfEntryId,
                        principalSchema: "triplea",
                        principalTable: "Plan4GlJournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalEntries_ReversedBy",
                        column: x => x.ReversedByEntryId,
                        principalSchema: "triplea",
                        principalTable: "Plan4GlJournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlPeriods",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CloseCount = table.Column<int>(type: "integer", nullable: false),
                    ReopenCount = table.Column<int>(type: "integer", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ClosedByRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LastReopenReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastReopenRequestedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LastReopenApprovedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlPeriods", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlPeriods_Counts", "\"CloseCount\" >= 0 AND \"ReopenCount\" >= 0");
                    table.CheckConstraint("CK_Plan4GlPeriods_YearMonth", "\"Year\" >= 2000 AND \"Year\" <= 2100 AND \"Month\" >= 1 AND \"Month\" <= 12");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrEngineerCapacities",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EmployeeName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PeriodLabel = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CapacityHours = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    EmploymentCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrEngineerCapacities", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrEngineerCapacities_Values", "CAST(\"CapacityHours\" AS NUMERIC) > 0 AND CAST(\"EmploymentCost\" AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrLeavePolicies",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    LeaveType = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    OpeningBalanceDays = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    EntitlementDays = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    CarriedOverDays = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    CarryOverCapDays = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    AllowNegativeBalance = table.Column<bool>(type: "boolean", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrLeavePolicies", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrLeavePolicies_Dates", "\"EffectiveTo\" IS NULL OR \"EffectiveTo\" >= \"EffectiveFrom\"");
                    table.CheckConstraint("CK_Plan4HrLeavePolicies_Days", "CAST(\"EntitlementDays\" AS NUMERIC) >= 0 AND CAST(\"CarriedOverDays\" AS NUMERIC) >= 0 AND (CAST(\"CarryOverCapDays\" AS NUMERIC) IS NULL OR CAST(\"CarryOverCapDays\" AS NUMERIC) >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrLeaveRequests",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EmployeeRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    LeaveType = table.Column<int>(type: "integer", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    HalfDayAtStart = table.Column<bool>(type: "boolean", nullable: false),
                    HalfDayAtEnd = table.Column<bool>(type: "boolean", nullable: false),
                    RequestedWorkingDays = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    DecidedByRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DecisionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrLeaveRequests", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrLeaveRequests_Dates", "\"ToDate\" >= \"FromDate\"");
                    table.CheckConstraint("CK_Plan4HrLeaveRequests_WorkingDays", "CAST(\"RequestedWorkingDays\" AS NUMERIC) IS NULL OR CAST(\"RequestedWorkingDays\" AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrPayrollRuns",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    PeriodLabel = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ApprovedByRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrPayrollRuns", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrPayrollRuns_PeriodDates", "\"PeriodFrom\" IS NULL OR \"PeriodTo\" IS NULL OR \"PeriodTo\" >= \"PeriodFrom\"");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrTimesheetEntries",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    EntryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EmployeeRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ProjectRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    Hours = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    BillingRate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrTimesheetEntries", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrTimesheetEntries_BillableProject", "\"Category\" <> 0 OR \"ProjectRef\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4HrTimesheetEntries_BillingRate", "(CAST(\"BillingRate\" AS NUMERIC) IS NULL OR CAST(\"BillingRate\" AS NUMERIC) >= 0) AND (\"Category\" = 0 OR CAST(\"BillingRate\" AS NUMERIC) IS NULL)");
                    table.CheckConstraint("CK_Plan4HrTimesheetEntries_Hours", "CAST(\"Hours\" AS NUMERIC) > 0 AND CAST(\"Hours\" AS NUMERIC) <= 24");
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrWorkCalendars",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    WeekendDaysMask = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrWorkCalendars", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrWorkCalendars_WeekendMask", "\"WeekendDaysMask\" >= 0 AND \"WeekendDaysMask\" <= 127");
                });

            migrationBuilder.CreateTable(
                name: "Plan4NumberSequences",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Scope = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SequenceYear = table.Column<int>(type: "integer", nullable: false),
                    NextValue = table.Column<long>(type: "bigint", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4NumberSequences", x => x.Id);
                    table.CheckConstraint("CK_Plan4NumberSequences_NextValue", "\"NextValue\" >= 1");
                    table.CheckConstraint("CK_Plan4NumberSequences_Year", "\"SequenceYear\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAssets",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    InstalledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RetireReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RetiredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAssets", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersAssets_Retire", "\"Status\" <> 1 OR (\"RetireReason\" IS NOT NULL AND \"RetiredOn\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAssociations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    AssociationKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ReceiptPrefix = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    FirstReceiptSequence = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAssociations", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersAssociations_FirstSequence", "\"FirstReceiptSequence\" >= 1");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBankAccounts",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BankName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AccountReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OpeningDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBankAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBankStatementLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    BankAccountId = table.Column<long>(type: "bigint", nullable: false),
                    LineDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    MatchedKind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    MatchedReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    MatchNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBankStatementLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersBankStatementLines_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                    table.CheckConstraint("CK_Plan4OwnersBankStatementLines_Match", "\"Status\" <> 1 OR \"MatchedReference\" IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBudgetLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BudgetId = table.Column<long>(type: "bigint", nullable: false),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    PlannedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBudgetLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersBudgetLines_Planned", "CAST(\"PlannedAmount\" AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBudgets",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ApprovedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ResolutionReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBudgets", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersBudgets_Approval", "\"Status\" = 0 OR (\"ApprovedBy\" IS NOT NULL AND \"ApprovedOn\" IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4OwnersBudgets_Year", "\"Year\" >= 2000 AND \"Year\" <= 2100");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersCollectionPolicies",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    GraceDays = table.Column<int>(type: "integer", nullable: false),
                    FirstReminderDays = table.Column<int>(type: "integer", nullable: false),
                    SecondReminderDays = table.Column<int>(type: "integer", nullable: true),
                    EscalationDays = table.Column<int>(type: "integer", nullable: true),
                    LegalReferralDays = table.Column<int>(type: "integer", nullable: true),
                    LateFeePercent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    LateFeeCapAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ApprovalLimitAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersCollectionPolicies", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersCollectionPolicies_Days", "\"GraceDays\" >= 0 AND \"FirstReminderDays\" >= \"GraceDays\" AND (\"SecondReminderDays\" IS NULL OR \"SecondReminderDays\" >= \"FirstReminderDays\") AND (\"EscalationDays\" IS NULL OR (\"SecondReminderDays\" IS NOT NULL AND \"EscalationDays\" >= \"SecondReminderDays\")) AND (\"LegalReferralDays\" IS NULL OR (\"EscalationDays\" IS NOT NULL AND \"LegalReferralDays\" >= \"EscalationDays\"))");
                    table.CheckConstraint("CK_Plan4OwnersCollectionPolicies_LateFee", "(\"LateFeePercent\" IS NULL OR (CAST(\"LateFeePercent\" AS NUMERIC) >= 0 AND CAST(\"LateFeePercent\" AS NUMERIC) <= 100)) AND (\"LateFeeCapAmount\" IS NULL OR CAST(\"LateFeeCapAmount\" AS NUMERIC) >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeeCorrectionNotices",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    NoticeNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NoticeDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FeePlanVersionId = table.Column<long>(type: "bigint", nullable: true),
                    ClaimRowId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CorrectedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IssuedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AppliedClaimRowId = table.Column<long>(type: "bigint", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeeCorrectionNotices", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFeeCorrectionNotices_Amounts", "CAST(\"OriginalAmount\" AS NUMERIC) >= 0 AND CAST(\"CorrectedAmount\" AS NUMERIC) >= 0 AND CAST(\"CorrectedAmount\" AS NUMERIC) <> CAST(\"OriginalAmount\" AS NUMERIC)");
                    table.CheckConstraint("CK_Plan4OwnersFeeCorrectionNotices_Cancel", "\"Status\" <> 2 OR \"CancelReason\" IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeePlanComponents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FeePlanVersionId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    AmountPerPeriod = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeePlanComponents", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFeePlanComponents_Amount", "CAST(\"AmountPerPeriod\" AS NUMERIC) > 0 AND \"SortOrder\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeePlans",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    Frequency = table.Column<int>(type: "integer", nullable: false),
                    Basis = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeePlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeePlanVersions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FeePlanId = table.Column<long>(type: "bigint", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ResolutionId = table.Column<long>(type: "bigint", nullable: true),
                    ResolutionReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ApprovedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeePlanVersions", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFeePlanVersions_NumberDates", "\"VersionNumber\" >= 1 AND (\"EffectiveTo\" IS NULL OR \"EffectiveTo\" >= \"EffectiveFrom\")");
                    table.CheckConstraint("CK_Plan4OwnersFeePlanVersions_Resolution", "\"Status\" = 0 OR ((\"ResolutionId\" IS NOT NULL OR \"ResolutionReference\" IS NOT NULL) AND \"ApprovedBy\" IS NOT NULL AND \"ApprovedOn\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundAccountLinks",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    BankAccountId = table.Column<long>(type: "bigint", nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundAccountLinks", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundAccountLinks_Dates", "\"ToDate\" IS NULL OR \"ToDate\" >= \"FromDate\"");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundOpeningRecords",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OpeningDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MinutesReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MinutesDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RecordedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SupersedesRecordId = table.Column<long>(type: "bigint", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundOpeningRecords", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundOpeningRecords_Restricted", "\"FundKind\" = 1 OR CAST(\"Amount\" AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersInstallmentPlans",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InstallmentCount = table.Column<int>(type: "integer", nullable: false),
                    FirstDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IntervalMonths = table.Column<int>(type: "integer", nullable: false),
                    GraceDays = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersInstallmentPlans", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersInstallmentPlans_Amounts", "CAST(\"TotalAmount\" AS NUMERIC) > 0 AND \"InstallmentCount\" >= 1 AND \"IntervalMonths\" >= 1 AND \"GraceDays\" >= 0");
                    table.CheckConstraint("CK_Plan4OwnersInstallmentPlans_CancelReason", "\"Status\" <> 2 OR \"CancelReason\" IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersManagementFeeBridges",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    PeriodKey = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BridgeDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ShadowEntryId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SourceRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    FundExpenseId = table.Column<long>(type: "bigint", nullable: false),
                    ApprovedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersManagementFeeBridges", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersManagementFeeBridges_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersManagementFeeBridges_Fund", "\"FundKind\" IN (1, 2)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersPeople",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FullName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IdentityReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersPeople", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersPeriodCloses",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ClosedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReopenedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ReopenReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReopenedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    OverrideReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SnapshotText = table.Column<string>(type: "text", nullable: true),
                    SnapshotHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TotalCharged = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCollected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalExpenses = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FundBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalArrears = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersPeriodCloses", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersPeriodCloses_Lifecycle", "(\"Status\" = 0 AND \"ClosedAtUtc\" IS NOT NULL) OR (\"Status\" = 1 AND \"ReopenedAtUtc\" IS NOT NULL AND \"ReopenReason\" IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4OwnersPeriodCloses_Period", "\"Year\" >= 2000 AND \"Year\" <= 2100 AND \"Month\" >= 1 AND \"Month\" <= 12");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersUnitOwnerships",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    SharePercent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DocumentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DocumentReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersUnitOwnerships", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersUnitOwnerships_Dates", "\"ToDate\" IS NULL OR \"ToDate\" >= \"FromDate\"");
                    table.CheckConstraint("CK_Plan4OwnersUnitOwnerships_Share", "(\"Role\" NOT IN (0, 1) OR \"SharePercent\" IS NOT NULL) AND (\"SharePercent\" IS NULL OR (CAST(\"SharePercent\" AS NUMERIC) > 0 AND CAST(\"SharePercent\" AS NUMERIC) <= 100))");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersVendorContracts",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    VendorId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersVendorContracts", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersVendorContracts_Amount", "CAST(\"TotalAmount\" AS NUMERIC) > 0 AND (\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\")");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersVendorInvoices",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    VendorId = table.Column<long>(type: "bigint", nullable: false),
                    ContractId = table.Column<long>(type: "bigint", nullable: true),
                    InvoiceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RecordedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ApprovedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: true),
                    PaymentReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RejectReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersVendorInvoices", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersVendorInvoices_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersVendorInvoices_Lifecycle", "(\"Status\" = 0 AND \"ApprovedBy\" IS NULL AND \"PaidOn\" IS NULL) OR (\"Status\" = 1 AND \"ApprovedBy\" IS NOT NULL AND \"ApprovedOn\" IS NOT NULL AND \"PaidOn\" IS NULL) OR (\"Status\" = 2 AND \"ApprovedBy\" IS NOT NULL AND \"ApprovedOn\" IS NOT NULL AND \"PaidOn\" IS NOT NULL) OR (\"Status\" = 3 AND \"RejectReason\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersVendors",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    TaxId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersVendors", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalAnnouncements",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Body = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalAnnouncements", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalAuditEntries",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PrincipalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PrincipalKind = table.Column<int>(type: "integer", nullable: false),
                    Operation = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResourceKind = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UnionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UnitId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ResourceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Allowed = table.Column<bool>(type: "boolean", nullable: false),
                    ErrorCode = table.Column<int>(type: "integer", nullable: false),
                    IsIdempotentReplay = table.Column<bool>(type: "boolean", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PreviousHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalAuditEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalClientRequests",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    OfficeReply = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalClientRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalDocuments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalDocuments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalGrants",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PrincipalKind = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UnionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UnitId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Permissions = table.Column<long>(type: "bigint", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalGrants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalIdempotencyRecords",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Operation = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    ResultReference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalIdempotencyRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalMaintenanceRequests",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnitId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    LatestNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalMaintenanceRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4PortalPaymentNotifications",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Method = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalPaymentNotifications", x => x.Id);
                    table.CheckConstraint("CK_Plan4PortalPaymentNotifications_AmountPositive", "CAST(\"Amount\" AS NUMERIC) > 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteControlItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    ProjectRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Location = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    RaisedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Responsible = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Verifier = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EscalationTo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    EvidenceBaseline = table.Column<int>(type: "integer", nullable: false),
                    RejectionCount = table.Column<int>(type: "integer", nullable: false),
                    ReopenCount = table.Column<int>(type: "integer", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ClosedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClosureNote = table.Column<string>(type: "text", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteControlItems", x => x.Id);
                    table.CheckConstraint("CK_Plan4SiteControlItems_CancelReason", "\"Status\" <> 5 OR \"CancelReason\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4SiteControlItems_ClosedFields", "\"Status\" <> 4 OR (\"ClosedAtUtc\" IS NOT NULL AND \"ClosedBy\" IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4SiteControlItems_Counters", "\"EvidenceBaseline\" >= 0 AND \"RejectionCount\" >= 0 AND \"ReopenCount\" >= 0");
                    table.CheckConstraint("CK_Plan4SiteControlItems_VerifierNotResponsible", "\"Verifier\" <> \"Responsible\"");
                });

            migrationBuilder.CreateTable(
                name: "QuantityTakeoffs",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectName = table.Column<string>(type: "text", nullable: false),
                    BuildingName = table.Column<string>(type: "text", nullable: false),
                    Floor = table.Column<string>(type: "text", nullable: false),
                    DrawingNumber = table.Column<string>(type: "text", nullable: false),
                    RevisionNumber = table.Column<string>(type: "text", nullable: false),
                    TakeoffDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    TakeoffBy = table.Column<string>(type: "text", nullable: false),
                    ReviewedBy = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    DrawingFilePath = table.Column<string>(type: "text", nullable: true),
                    DrawingUnit = table.Column<string>(type: "text", nullable: true),
                    UnitConversionFactor = table.Column<double>(type: "double precision", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    TotalWallArea = table.Column<double>(type: "double precision", nullable: false),
                    TotalNetArea = table.Column<double>(type: "double precision", nullable: false),
                    TotalBrickCount = table.Column<double>(type: "double precision", nullable: false),
                    TotalMortarVolume = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuantityTakeoffs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RetentionEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    AgreementId = table.Column<int>(type: "integer", nullable: false),
                    CertificateId = table.Column<int>(type: "integer", nullable: true),
                    Kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetentionEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ServiceProviders",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Specialty = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    PhoneNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    TaxNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceProviders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteProjectTypes",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TypeName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjectTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SnagReports",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    Audience = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RoundType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    GeneratedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    GeneratedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    GeneratedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    PdfBytes = table.Column<byte[]>(type: "bytea", nullable: false),
                    PdfSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SnapshotJson = table.Column<string>(type: "text", nullable: false),
                    ItemCount = table.Column<int>(type: "integer", nullable: false),
                    OpenCount = table.Column<int>(type: "integer", nullable: false),
                    BlockerOpenCount = table.Column<int>(type: "integer", nullable: false),
                    ClosedCount = table.Column<int>(type: "integer", nullable: false),
                    BlockerOverrideReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    MachineName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SnagReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SnagReportSignatures",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    ReportId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FileBytes = table.Column<byte[]>(type: "bytea", nullable: false),
                    FileSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UploadedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    UploadedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SnagReportSignatures", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SuppliersOrContractors",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PhoneNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    TaxNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    BankDetails = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SuppliersOrContractors", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "TemplatePlaceholderMappings",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PlaceholderText = table.Column<string>(type: "character varying(62)", maxLength: 62, nullable: false),
                    FieldKey = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ConstantValue = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemplatePlaceholderMappings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TodoItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    OriginalDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReminderTime = table.Column<TimeSpan>(type: "interval", nullable: true),
                    IsCompleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RolloverCount = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: true),
                    Recurrence = table.Column<int>(type: "integer", nullable: false),
                    RecurrenceSourceId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TodoItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TreasuryAccounts",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AccountName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TreasuryAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowTypes",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeFiles",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmployeeId = table.Column<int>(type: "integer", nullable: false),
                    AttachmentType = table.Column<int>(type: "integer", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FilePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Content = table.Column<byte[]>(type: "bytea", nullable: true),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    OriginalSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeFiles_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "triplea",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentExpiries",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OwnerLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    EngineerId = table.Column<int>(type: "integer", nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IssueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ExpiryDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AlertLeadDays = table.Column<int>(type: "integer", nullable: false),
                    ResponsibleUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ClosedReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RenewedFromId = table.Column<int>(type: "integer", nullable: true),
                    SnoozedUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SnoozeReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SnoozedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SnoozedTotalDays = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LastModifiedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentExpiries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentExpiries_DocumentExpiries_RenewedFromId",
                        column: x => x.RenewedFromId,
                        principalSchema: "triplea",
                        principalTable: "DocumentExpiries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentExpiries_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "triplea",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentExpiries_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Clients",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    OwnerName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AgentName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PhoneNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    IDCardNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CityAndGovernorate = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Profession = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PieceNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    NeighborhoodNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    DistrictNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Model = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    BasementCount = table.Column<int>(type: "integer", nullable: true),
                    GroundFloor = table.Column<int>(type: "integer", nullable: false),
                    RepeatedFloors = table.Column<int>(type: "integer", nullable: true),
                    RoofRooms = table.Column<int>(type: "integer", nullable: true),
                    HasWaterTank = table.Column<bool>(type: "boolean", nullable: false),
                    HasMezzanineFloor = table.Column<bool>(type: "boolean", nullable: false),
                    LandArea = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    LandLength = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    LandWidth = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    PieceCity = table.Column<string>(type: "text", nullable: true),
                    PieceGovernorate = table.Column<string>(type: "text", nullable: true),
                    LicenseCityId = table.Column<int>(type: "integer", nullable: true),
                    LicenseActivityId = table.Column<int>(type: "integer", nullable: true),
                    NorthBoundary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SouthBoundary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    EastBoundary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    WestBoundary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    HandoverReportNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    HandoverReportDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EngineerId = table.Column<int>(type: "integer", nullable: true),
                    SoilConsultantEngineerId = table.Column<int>(type: "integer", nullable: true),
                    UrbanUsername = table.Column<string>(type: "text", nullable: true),
                    UrbanPassword = table.Column<string>(type: "text", nullable: true),
                    UrbanMotherName = table.Column<string>(type: "text", nullable: true),
                    UrbanEmail = table.Column<string>(type: "text", nullable: true),
                    UrbanLandCode = table.Column<string>(type: "text", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Clients", x => x.ID);
                    table.ForeignKey(
                        name: "FK_Clients_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Clients_Engineers_SoilConsultantEngineerId",
                        column: x => x.SoilConsultantEngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Clients_LicenseActivities_LicenseActivityId",
                        column: x => x.LicenseActivityId,
                        principalSchema: "triplea",
                        principalTable: "LicenseActivities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Clients_LicenseCities_LicenseCityId",
                        column: x => x.LicenseCityId,
                        principalSchema: "triplea",
                        principalTable: "LicenseCities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LicenseCostItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    LicenseCityId = table.Column<int>(type: "integer", nullable: true),
                    LicenseActivityId = table.Column<int>(type: "integer", nullable: true),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: true),
                    LastUpdated = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenseCostItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LicenseCostItems_LicenseActivities_LicenseActivityId",
                        column: x => x.LicenseActivityId,
                        principalSchema: "triplea",
                        principalTable: "LicenseActivities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LicenseCostItems_LicenseCities_LicenseCityId",
                        column: x => x.LicenseCityId,
                        principalSchema: "triplea",
                        principalTable: "LicenseCities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersExpenses",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<int>(type: "integer", nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ExpenseDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Method = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RecordedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersExpenses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersExpenses_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersFeePlans",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AmountPerPeriod = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Basis = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Frequency = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FirstDueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    GeneratedCount = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersFeePlans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersFeePlans_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersUnits",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<int>(type: "integer", nullable: false),
                    UnitCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Floor = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    AreaSqm = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Coefficient = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    OwnerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    OwnerPhone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SalePrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ParticipatesInCharges = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersUnits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersUnits_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Username = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    MustChangePassword = table.Column<bool>(type: "boolean", nullable: false),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    OwnersAssociationId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Users_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "triplea",
                        principalTable: "Employees",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Users_OwnersAssociations_OwnersAssociationId",
                        column: x => x.OwnersAssociationId,
                        principalSchema: "triplea",
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerSharePeriods",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartnerId = table.Column<int>(type: "integer", nullable: false),
                    Shares = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerSharePeriods", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerSharePeriods_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalSchema: "triplea",
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmFollowUps",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OpportunityId = table.Column<long>(type: "bigint", nullable: false),
                    FollowUpId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CompletedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    OwnerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmFollowUps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4CrmFollowUps_Opportunity",
                        column: x => x.OpportunityId,
                        principalSchema: "triplea",
                        principalTable: "Plan4CrmOpportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOffers",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    OfferId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    OpportunityId = table.Column<long>(type: "bigint", nullable: true),
                    ClientName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClientRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    DiscountPercent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    TaxPercent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    Terms = table.Column<string>(type: "text", nullable: true),
                    ConvertedContractRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ConvertedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOffers", x => x.Id);
                    table.CheckConstraint("CK_Plan4CrmOffers_Converted", "\"Status\" <> 5 OR \"ConvertedContractRef\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4CrmOffers_DiscountAmount", "CAST(\"DiscountAmount\" AS NUMERIC) IS NULL OR CAST(\"DiscountAmount\" AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4CrmOffers_PercentRanges", "(CAST(\"DiscountPercent\" AS NUMERIC) IS NULL OR (CAST(\"DiscountPercent\" AS NUMERIC) >= 0 AND CAST(\"DiscountPercent\" AS NUMERIC) <= 100)) AND (CAST(\"TaxPercent\" AS NUMERIC) IS NULL OR (CAST(\"TaxPercent\" AS NUMERIC) >= 0 AND CAST(\"TaxPercent\" AS NUMERIC) <= 100))");
                    table.CheckConstraint("CK_Plan4CrmOffers_ValidityDates", "\"IssueDate\" IS NULL OR \"ValidUntil\" IS NULL OR \"ValidUntil\" >= \"IssueDate\"");
                    table.ForeignKey(
                        name: "FK_Plan4CrmOffers_Opportunity",
                        column: x => x.OpportunityId,
                        principalSchema: "triplea",
                        principalTable: "Plan4CrmOpportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOpportunityStageChanges",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OpportunityId = table.Column<long>(type: "bigint", nullable: false),
                    FromStage = table.Column<int>(type: "integer", nullable: false),
                    ToStage = table.Column<int>(type: "integer", nullable: false),
                    IsReopen = table.Column<bool>(type: "boolean", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ChangedByRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOpportunityStageChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4CrmOpportunityStageChanges_Opportunity",
                        column: x => x.OpportunityId,
                        principalSchema: "triplea",
                        principalTable: "Plan4CrmOpportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4EtaDocumentTransitions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    FromStatus = table.Column<int>(type: "integer", nullable: false),
                    ToStatus = table.Column<int>(type: "integer", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ActorRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4EtaDocumentTransitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4EtaDocumentTransitions_Document",
                        column: x => x.DocumentId,
                        principalSchema: "triplea",
                        principalTable: "Plan4EtaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4EtaSubmissionReceipts",
                schema: "triplea",
                columns: table => new
                {
                    LocalReceiptId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    InternalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    EtaUuid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RejectionReason = table.Column<string>(type: "text", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4EtaSubmissionReceipts", x => x.LocalReceiptId);
                    table.CheckConstraint("CK_Plan4EtaSubmissionReceipts_Outcome", "(\"Status\" = 1 AND \"EtaUuid\" IS NOT NULL) OR (\"Status\" = 2 AND \"RejectionReason\" IS NOT NULL) OR \"Status\" = 0");
                    table.ForeignKey(
                        name: "FK_Plan4EtaSubmissionReceipts_Document",
                        column: x => x.DocumentId,
                        principalSchema: "triplea",
                        principalTable: "Plan4EtaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceCommitmentMovements",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CommitmentId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MovementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceDocumentRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceCommitmentMovements", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceCommitmentMovements_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceCommitmentMovements_Commitment",
                        column: x => x.CommitmentId,
                        principalSchema: "triplea",
                        principalTable: "Plan4FinanceCommitments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceOpenItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    OpenItemId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    PartyRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PartyName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CommitmentId = table.Column<long>(type: "bigint", nullable: true),
                    SourceDocumentRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceOpenItems", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceOpenItems_Amounts", "CAST(\"OriginalAmount\" AS NUMERIC) >= 0 AND CAST(\"PaidAmount\" AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceOpenItems_Commitment",
                        column: x => x.CommitmentId,
                        principalSchema: "triplea",
                        principalTable: "Plan4FinanceCommitments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceRetentionMovements",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RetentionId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MovementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceDocumentRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceRetentionMovements", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceRetentionMovements_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceRetentionMovements_Retention",
                        column: x => x.RetentionId,
                        principalSchema: "triplea",
                        principalTable: "Plan4FinanceRetentions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceRetentionTranches",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RetentionId = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PlannedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceRetentionTranches", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceRetentionTranches_Percent", "CAST(\"Percent\" AS NUMERIC) > 0 AND CAST(\"Percent\" AS NUMERIC) <= 100");
                    table.CheckConstraint("CK_Plan4FinanceRetentionTranches_PlannedAmount", "CAST(\"PlannedAmount\" AS NUMERIC) IS NULL OR CAST(\"PlannedAmount\" AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceRetentionTranches_Retention",
                        column: x => x.RetentionId,
                        principalSchema: "triplea",
                        principalTable: "Plan4FinanceRetentions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4GlJournalLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryId = table.Column<long>(type: "bigint", nullable: false),
                    LineNumber = table.Column<int>(type: "integer", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ProjectRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ClientRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    SupplierRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    EmployeeRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CostCenterRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ContractRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PartnerRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AssociationRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    FundRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Memo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4GlJournalLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4GlJournalLines_OneSide", "(CAST(\"Debit\" AS NUMERIC) > 0 AND CAST(\"Credit\" AS NUMERIC) = 0) OR (CAST(\"Credit\" AS NUMERIC) > 0 AND CAST(\"Debit\" AS NUMERIC) = 0)");
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalLines_Account",
                        column: x => x.AccountId,
                        principalSchema: "triplea",
                        principalTable: "Plan4GlAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4GlJournalLines_Entry",
                        column: x => x.EntryId,
                        principalSchema: "triplea",
                        principalTable: "Plan4GlJournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrPayslips",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PayrollRunId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EmployeeName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BaseSalary = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalEarnings = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    GrossPay = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalDeductions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NetPay = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalEmployerCosts = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalEmploymentCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrPayslips", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrPayslips_NonNegativeParts", "CAST(\"BaseSalary\" AS NUMERIC) >= 0 AND CAST(\"TotalEarnings\" AS NUMERIC) >= 0 AND CAST(\"TotalDeductions\" AS NUMERIC) >= 0 AND CAST(\"TotalEmployerCosts\" AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4HrPayslips_Totals", "CAST(\"GrossPay\" AS NUMERIC) = CAST(\"BaseSalary\" AS NUMERIC) + CAST(\"TotalEarnings\" AS NUMERIC) AND CAST(\"NetPay\" AS NUMERIC) = CAST(\"GrossPay\" AS NUMERIC) - CAST(\"TotalDeductions\" AS NUMERIC) AND CAST(\"TotalEmploymentCost\" AS NUMERIC) = CAST(\"GrossPay\" AS NUMERIC) + CAST(\"TotalEmployerCosts\" AS NUMERIC)");
                    table.ForeignKey(
                        name: "FK_Plan4HrPayslips_Run",
                        column: x => x.PayrollRunId,
                        principalSchema: "triplea",
                        principalTable: "Plan4HrPayrollRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrHolidays",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkCalendarId = table.Column<long>(type: "bigint", nullable: false),
                    HolidayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrHolidays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4HrHolidays_Calendar",
                        column: x => x.WorkCalendarId,
                        principalSchema: "triplea",
                        principalTable: "Plan4HrWorkCalendars",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundExpenses",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ExpenseDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundExpenses", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundExpenses_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersFundExpenses_NotDeposit", "\"FundKind\" <> 3");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersFundExpenses_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFunds",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFunds", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFunds_RestrictedOpening", "\"FundKind\" = 1 OR CAST(\"OpeningBalance\" AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersFunds_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundTransfers",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FromFundKind = table.Column<int>(type: "integer", nullable: false),
                    ToFundKind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TransferDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundTransfers", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundTransfers_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersFundTransfers_DifferentFunds", "\"FromFundKind\" <> \"ToFundKind\"");
                    table.CheckConstraint("CK_Plan4OwnersFundTransfers_NotFromDeposit", "\"FromFundKind\" <> 3");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersFundTransfers_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenancePlans",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    AssetId = table.Column<long>(type: "bigint", nullable: true),
                    AssetName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TaskTitle = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    FrequencyUnit = table.Column<int>(type: "integer", nullable: false),
                    IntervalCount = table.Column<int>(type: "integer", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Policy = table.Column<int>(type: "integer", nullable: false),
                    GraceDays = table.Column<int>(type: "integer", nullable: false),
                    LeadAlertDays = table.Column<int>(type: "integer", nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ResponsibleName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastCompletedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenancePlans", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersMaintenancePlans_EstimatedCost", "\"EstimatedCost\" IS NULL OR CAST(\"EstimatedCost\" AS NUMERIC) >= 0");
                    table.CheckConstraint("CK_Plan4OwnersMaintenancePlans_Interval", "\"IntervalCount\" >= 1 AND \"GraceDays\" >= 0 AND \"LeadAlertDays\" >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenancePlans_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersQuorumRules",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    FirstCallFraction = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    SecondCallFraction = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    Basis = table.Column<int>(type: "integer", nullable: false),
                    MinimumNoticeDays = table.Column<int>(type: "integer", nullable: false),
                    MaxProxiesPerHolder = table.Column<int>(type: "integer", nullable: false),
                    CountIneligibleInQuorumBase = table.Column<bool>(type: "boolean", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersQuorumRules", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersQuorumRules_Fractions", "CAST(\"FirstCallFraction\" AS NUMERIC) > 0 AND CAST(\"FirstCallFraction\" AS NUMERIC) <= 1 AND (\"SecondCallFraction\" IS NULL OR (CAST(\"SecondCallFraction\" AS NUMERIC) > 0 AND CAST(\"SecondCallFraction\" AS NUMERIC) <= 1))");
                    table.CheckConstraint("CK_Plan4OwnersQuorumRules_Limits", "\"MinimumNoticeDays\" >= 0 AND \"MaxProxiesPerHolder\" >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersQuorumRules_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersUnits",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    UnitCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnitLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    OwnerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    VotingWeight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    IsEligibleToVote = table.Column<bool>(type: "boolean", nullable: false),
                    IneligibilityReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersUnits", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersUnits_IneligibilityReason", "\"IsEligibleToVote\" OR \"IneligibilityReason\" IS NOT NULL");
                    table.CheckConstraint("CK_Plan4OwnersUnits_VotingWeight", "CAST(\"VotingWeight\" AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersUnits_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersWorkOrders",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    SourceReferenceId = table.Column<long>(type: "bigint", nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AssignedTo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    EstimatedCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ActualCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CompletedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CompletionNote = table.Column<string>(type: "text", nullable: true),
                    VerifiedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersWorkOrders", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersWorkOrders_Costs", "(\"EstimatedCost\" IS NULL OR CAST(\"EstimatedCost\" AS NUMERIC) >= 0) AND (\"ActualCost\" IS NULL OR CAST(\"ActualCost\" AS NUMERIC) >= 0)");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersWorkOrders_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteControlEvidence",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    EvidenceNumber = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Reference = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AddedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AddedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteControlEvidence", x => x.Id);
                    table.CheckConstraint("CK_Plan4SiteControlEvidence_Number", "\"EvidenceNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4SiteControlEvidence_Item",
                        column: x => x.ItemId,
                        principalSchema: "triplea",
                        principalTable: "Plan4SiteControlItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteControlHistory",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    FromStatus = table.Column<int>(type: "integer", nullable: false),
                    ToStatus = table.Column<int>(type: "integer", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteControlHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4SiteControlHistory_Item",
                        column: x => x.ItemId,
                        principalSchema: "triplea",
                        principalTable: "Plan4SiteControlItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4SiteEscalationOutbox",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    DaysOverdue = table.Column<int>(type: "integer", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NotifyPerson = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Message = table.Column<string>(type: "text", nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4SiteEscalationOutbox", x => x.Id);
                    table.CheckConstraint("CK_Plan4SiteEscalationOutbox_Level", "\"Level\" >= 1 AND \"DaysOverdue\" >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4SiteEscalationOutbox_Item",
                        column: x => x.ItemId,
                        principalSchema: "triplea",
                        principalTable: "Plan4SiteControlItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Walls",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    QuantityTakeoffId = table.Column<int>(type: "integer", nullable: false),
                    WallNumber = table.Column<string>(type: "text", nullable: false),
                    Floor = table.Column<string>(type: "text", nullable: false),
                    Location = table.Column<string>(type: "text", nullable: false),
                    WallType = table.Column<string>(type: "text", nullable: false),
                    Length = table.Column<double>(type: "double precision", nullable: false),
                    Height = table.Column<double>(type: "double precision", nullable: false),
                    Thickness = table.Column<double>(type: "double precision", nullable: false),
                    NetArea = table.Column<double>(type: "double precision", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    LayerName = table.Column<string>(type: "text", nullable: true),
                    BlockHandle = table.Column<string>(type: "text", nullable: true),
                    IsApproved = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    TotalDoorArea = table.Column<double>(type: "double precision", nullable: false),
                    TotalWindowArea = table.Column<double>(type: "double precision", nullable: false),
                    TotalColumnArea = table.Column<double>(type: "double precision", nullable: false),
                    TotalBeamArea = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Walls", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Walls_QuantityTakeoffs_QuantityTakeoffId",
                        column: x => x.QuantityTakeoffId,
                        principalSchema: "triplea",
                        principalTable: "QuantityTakeoffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteWorkflowTemplates",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TemplateName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectTypeId = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteWorkflowTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteWorkflowTemplates_SiteProjectTypes_ProjectTypeId",
                        column: x => x.ProjectTypeId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowTemplates",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WorkflowTypeId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowTemplates_WorkflowTypes_WorkflowTypeId",
                        column: x => x.WorkflowTypeId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentExpiryEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    DocumentExpiryId = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Detail = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentExpiryEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentExpiryEvents_DocumentExpiries_DocumentExpiryId",
                        column: x => x.DocumentExpiryId,
                        principalSchema: "triplea",
                        principalTable: "DocumentExpiries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NewContracts",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractType = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    EngineerId = table.Column<int>(type: "integer", nullable: false),
                    ContractDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ContractNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    EndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    OfficeAddress = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TaxCardNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    TotalCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    TotalFees = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    GrandTotal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NewContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_NewContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NewContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProfessionalLicenseContracts",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ContractNumber = table.Column<string>(type: "text", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    OfficeName = table.Column<string>(type: "text", nullable: false),
                    OfficeAddress = table.Column<string>(type: "text", nullable: false),
                    OfficePhone = table.Column<string>(type: "text", nullable: false),
                    OfficeTaxNumber = table.Column<string>(type: "text", nullable: false),
                    OfficeLicenseNumber = table.Column<string>(type: "text", nullable: false),
                    EngineerId = table.Column<int>(type: "integer", nullable: false),
                    EngineerPhone = table.Column<string>(type: "text", nullable: false),
                    EngineerTaxId = table.Column<string>(type: "text", nullable: false),
                    EngineerLicenseNumber = table.Column<string>(type: "text", nullable: false),
                    EngineerDetails = table.Column<string>(type: "text", nullable: false),
                    PlotNumber = table.Column<string>(type: "text", nullable: false),
                    PlotArea = table.Column<string>(type: "text", nullable: false),
                    PlotLocation = table.Column<string>(type: "text", nullable: false),
                    PlotDistrict = table.Column<string>(type: "text", nullable: false),
                    PlotNeighborhood = table.Column<string>(type: "text", nullable: false),
                    ServiceType = table.Column<string>(type: "text", nullable: false),
                    ServiceDescription = table.Column<string>(type: "text", nullable: false),
                    ServiceBuildingLicense = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceDrawings = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceModifyDrawings = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceArchitecturalDesign = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceStructuralDesign = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceEMDesign = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceReconciliation = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceElectricityMeter = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceWaterMeter = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceSupervisionCertificate = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceOperationLicense = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceInsuranceCoverage = table.Column<bool>(type: "boolean", nullable: false),
                    ServiceCivilProtection = table.Column<bool>(type: "boolean", nullable: false),
                    OtherService = table.Column<string>(type: "text", nullable: false),
                    OfficeResponsibilities = table.Column<string>(type: "text", nullable: false),
                    ClientResponsibilities = table.Column<string>(type: "text", nullable: false),
                    TotalFees = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    PaymentMethod = table.Column<string>(type: "text", nullable: false),
                    PaymentSchedule = table.Column<string>(type: "text", nullable: false),
                    HasDownPayment = table.Column<bool>(type: "boolean", nullable: false),
                    DownPaymentDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DownPaymentAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    DownPaymentTransactionId = table.Column<int>(type: "integer", nullable: true),
                    EstimatedDurationDays = table.Column<int>(type: "integer", nullable: false),
                    StartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: false),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    ArchivedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfessionalLicenseContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ProfessionalLicenseContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProfessionalLicenseContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProfessionalSupervisionContracts",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ContractNumber = table.Column<string>(type: "text", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    OfficeName = table.Column<string>(type: "text", nullable: false),
                    OfficeAddress = table.Column<string>(type: "text", nullable: false),
                    OfficePhone = table.Column<string>(type: "text", nullable: false),
                    OfficeTaxNumber = table.Column<string>(type: "text", nullable: false),
                    OfficeLicenseNumber = table.Column<string>(type: "text", nullable: false),
                    EngineerId = table.Column<int>(type: "integer", nullable: false),
                    EngineerPhone = table.Column<string>(type: "text", nullable: false),
                    EngineerTaxId = table.Column<string>(type: "text", nullable: false),
                    EngineerLicenseNumber = table.Column<string>(type: "text", nullable: false),
                    PlotNumber = table.Column<string>(type: "text", nullable: false),
                    PlotArea = table.Column<string>(type: "text", nullable: false),
                    PlotLocation = table.Column<string>(type: "text", nullable: false),
                    PlotDistrict = table.Column<string>(type: "text", nullable: false),
                    PlotNeighborhood = table.Column<string>(type: "text", nullable: false),
                    ProjectName = table.Column<string>(type: "text", nullable: false),
                    BuildingLicenseNumber = table.Column<string>(type: "text", nullable: false),
                    BuildingModel = table.Column<string>(type: "text", nullable: false),
                    ScopeConcreteWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopeMasonryWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopePlasterWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopeInsulationWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopeFlooringWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopePaintingWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopeFinishingWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopePlumbingWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopeElectricalWorks = table.Column<bool>(type: "boolean", nullable: false),
                    ScopeOtherWork = table.Column<string>(type: "text", nullable: false),
                    ContractDuration = table.Column<string>(type: "text", nullable: false),
                    ContractEndDate = table.Column<string>(type: "text", nullable: false),
                    VisitSchedule = table.Column<string>(type: "text", nullable: false),
                    EngineerObligations = table.Column<string>(type: "text", nullable: false),
                    OwnerObligations = table.Column<string>(type: "text", nullable: false),
                    FeesType = table.Column<string>(type: "text", nullable: false),
                    FeesPercentage = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    TotalFees = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    ContractKind = table.Column<int>(type: "integer", nullable: false),
                    EndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    FeeBasisDescription = table.Column<string>(type: "text", nullable: false),
                    PaymentMethod = table.Column<string>(type: "text", nullable: false),
                    PaymentSchedule = table.Column<string>(type: "text", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: false),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    ArchivedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfessionalSupervisionContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ProfessionalSupervisionContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProfessionalSupervisionContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OwnersCharges",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<int>(type: "integer", nullable: false),
                    FeePlanId = table.Column<int>(type: "integer", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PeriodLabel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TotalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Basis = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    IssuedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersCharges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersCharges_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OwnersCharges_OwnersFeePlans_FeePlanId",
                        column: x => x.FeePlanId,
                        principalSchema: "triplea",
                        principalTable: "OwnersFeePlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TreasuryTransactions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    OriginalCurrency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    OriginalAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    ExchangeRateToEgp = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    FromAccount = table.Column<string>(type: "text", nullable: true),
                    ToAccount = table.Column<string>(type: "text", nullable: true),
                    Description = table.Column<string>(type: "text", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    RelatedAccountId = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "text", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TreasuryTransactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TreasuryTransactions_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "triplea",
                        principalTable: "Employees",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TreasuryTransactions_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalSchema: "triplea",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Plan4CrmOfferLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OfferId = table.Column<long>(type: "bigint", nullable: false),
                    LineNumber = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    Unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4CrmOfferLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4CrmOfferLines_Values", "(CAST(\"Quantity\" AS NUMERIC) IS NULL OR CAST(\"Quantity\" AS NUMERIC) >= 0) AND (CAST(\"UnitPrice\" AS NUMERIC) IS NULL OR CAST(\"UnitPrice\" AS NUMERIC) >= 0)");
                    table.ForeignKey(
                        name: "FK_Plan4CrmOfferLines_Offer",
                        column: x => x.OfferId,
                        principalSchema: "triplea",
                        principalTable: "Plan4CrmOffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4FinanceOpenItemAllocations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OpenItemId = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AllocationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4FinanceOpenItemAllocations", x => x.Id);
                    table.CheckConstraint("CK_Plan4FinanceOpenItemAllocations_Amount", "CAST(\"Amount\" AS NUMERIC) <> 0");
                    table.ForeignKey(
                        name: "FK_Plan4FinanceOpenItemAllocations_OpenItem",
                        column: x => x.OpenItemId,
                        principalSchema: "triplea",
                        principalTable: "Plan4FinanceOpenItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4HrPayslipLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PayslipId = table.Column<long>(type: "bigint", nullable: false),
                    LineNumber = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    FixedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    PercentBaseAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ComputedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4HrPayslipLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4HrPayslipLines_FixedXorPercent", "(CAST(\"FixedAmount\" AS NUMERIC) IS NOT NULL AND CAST(\"Percent\" AS NUMERIC) IS NULL AND CAST(\"PercentBaseAmount\" AS NUMERIC) IS NULL) OR (CAST(\"FixedAmount\" AS NUMERIC) IS NULL AND CAST(\"Percent\" AS NUMERIC) IS NOT NULL AND CAST(\"PercentBaseAmount\" AS NUMERIC) IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4HrPayslipLines_Values", "(CAST(\"FixedAmount\" AS NUMERIC) IS NULL OR CAST(\"FixedAmount\" AS NUMERIC) >= 0) AND (CAST(\"Percent\" AS NUMERIC) IS NULL OR (CAST(\"Percent\" AS NUMERIC) >= 0 AND CAST(\"Percent\" AS NUMERIC) <= 100)) AND (CAST(\"PercentBaseAmount\" AS NUMERIC) IS NULL OR CAST(\"PercentBaseAmount\" AS NUMERIC) >= 0) AND CAST(\"ComputedAmount\" AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4HrPayslipLines_Payslip",
                        column: x => x.PayslipId,
                        principalSchema: "triplea",
                        principalTable: "Plan4HrPayslips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenanceChecklistItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PlanId = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    ItemText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenanceChecklistItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceChecklistItems_Plan",
                        column: x => x.PlanId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMaintenancePlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenanceCompletions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PlanId = table.Column<long>(type: "bigint", nullable: false),
                    CompletedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ActualCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    PerformedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenanceCompletions", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersMaintenanceCompletions_ActualCost", "\"ActualCost\" IS NULL OR CAST(\"ActualCost\" AS NUMERIC) >= 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceCompletions_Plan",
                        column: x => x.PlanId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMaintenancePlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMeetings",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    QuorumRuleId = table.Column<long>(type: "bigint", nullable: true),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    CallNumber = table.Column<int>(type: "integer", nullable: false),
                    ScheduledAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    NoticeSentOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ChairName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SecretaryName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Location = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    HeldAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    MinutesText = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMeetings", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersMeetings_CallNumber", "\"CallNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetings_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetings_QuorumRule",
                        column: x => x.QuorumRuleId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersQuorumRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAdvanceRefunds",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RefundDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAdvanceRefunds", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersAdvanceRefunds_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefunds_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefunds_Unit",
                        column: x => x.UnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersClaims",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    ClaimId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    FundKind = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IssuedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsCancelled = table.Column<bool>(type: "boolean", nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersClaims", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersClaims_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersClaims_CancelReason", "NOT \"IsCancelled\" OR \"CancelReason\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersClaims_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersClaims_Unit",
                        column: x => x.UnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersReceipts",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssociationId = table.Column<long>(type: "bigint", nullable: false),
                    Number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    ReceiptYear = table.Column<int>(type: "integer", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Method = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AdvanceFundKind = table.Column<int>(type: "integer", nullable: false),
                    AdvanceOriginalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AdvanceAppliedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AdvanceRefundedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ReversalNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ReversalDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersReceipts", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersReceipts_AdvanceAmounts", "CAST(\"AdvanceOriginalAmount\" AS NUMERIC) >= 0 AND CAST(\"AdvanceAppliedAmount\" AS NUMERIC) >= 0 AND CAST(\"AdvanceRefundedAmount\" AS NUMERIC) >= 0 AND CAST(\"AdvanceAppliedAmount\" AS NUMERIC) + CAST(\"AdvanceRefundedAmount\" AS NUMERIC) <= CAST(\"AdvanceOriginalAmount\" AS NUMERIC) AND CAST(\"AdvanceOriginalAmount\" AS NUMERIC) <= CAST(\"Amount\" AS NUMERIC)");
                    table.CheckConstraint("CK_Plan4OwnersReceipts_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersReceipts_ReversalFields", "(\"Status\" = 1 AND \"ReversalNumber\" IS NOT NULL AND \"ReversalDate\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL AND \"ReversalDate\" >= \"ReceiptDate\") OR (\"Status\" <> 1 AND \"ReversalNumber\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceipts_Association",
                        column: x => x.AssociationId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceipts_Unit",
                        column: x => x.UnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WallDeductions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WallId = table.Column<int>(type: "integer", nullable: false),
                    DeductionType = table.Column<string>(type: "text", nullable: false),
                    DeductionNumber = table.Column<string>(type: "text", nullable: false),
                    Width = table.Column<double>(type: "double precision", nullable: false),
                    Height = table.Column<double>(type: "double precision", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    DeductionPercentage = table.Column<double>(type: "double precision", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    LayerName = table.Column<string>(type: "text", nullable: true),
                    BlockHandle = table.Column<string>(type: "text", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WallDeductions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WallDeductions_Walls_WallId",
                        column: x => x.WallId,
                        principalSchema: "triplea",
                        principalTable: "Walls",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteWorkflowTemplateStages",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TemplateId = table.Column<int>(type: "integer", nullable: false),
                    StageName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    ParentStageId = table.Column<int>(type: "integer", nullable: true),
                    PlannedDurationDays = table.Column<int>(type: "integer", nullable: true),
                    DefaultWeight = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    IsMandatory = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteWorkflowTemplateStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteWorkflowTemplateStages_SiteWorkflowTemplateStages_Paren~",
                        column: x => x.ParentStageId,
                        principalSchema: "triplea",
                        principalTable: "SiteWorkflowTemplateStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteWorkflowTemplateStages_SiteWorkflowTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalSchema: "triplea",
                        principalTable: "SiteWorkflowTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowTemplateStages",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TemplateId = table.Column<int>(type: "integer", nullable: false),
                    ParentStageId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowTemplateStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowTemplateStages_WorkflowTemplateStages_ParentStageId",
                        column: x => x.ParentStageId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowTemplateStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkflowTemplateStages_WorkflowTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LandLicenseContracts",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractId = table.Column<int>(type: "integer", nullable: false),
                    ContractDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    EngineerId = table.Column<int>(type: "integer", nullable: false),
                    LicenseType = table.Column<string>(type: "text", nullable: false),
                    LicenseFee = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    LicenseDescription = table.Column<string>(type: "text", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ReceivedDocuments = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AgreementTerms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LandLicenseContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_LandLicenseContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LandLicenseContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LandLicenseContracts_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "triplea",
                        principalTable: "NewContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ServiceProviderAssignments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ServiceProviderId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AgreedFee = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AssignedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    ContractId = table.Column<int>(type: "integer", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceProviderAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceProviderAssignments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceProviderAssignments_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "triplea",
                        principalTable: "NewContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceProviderAssignments_ServiceProviders_ServiceProvider~",
                        column: x => x.ServiceProviderId,
                        principalSchema: "triplea",
                        principalTable: "ServiceProviders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionContracts",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractId = table.Column<int>(type: "integer", nullable: false),
                    ContractDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    EngineerId = table.Column<int>(type: "integer", nullable: false),
                    FeeType = table.Column<string>(type: "text", nullable: false),
                    FeeAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    FeeDescription = table.Column<string>(type: "text", nullable: true),
                    FullContractText = table.Column<string>(type: "text", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_SupervisionContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupervisionContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupervisionContracts_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "triplea",
                        principalTable: "NewContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteProjects",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ProjectName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PhoneNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SiteAddress = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PieceNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ProjectTypeId = table.Column<int>(type: "integer", nullable: false),
                    WorkNature = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ContractDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PlannedStartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PlannedEndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ResponsibleEngineerId = table.Column<int>(type: "integer", nullable: true),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: true),
                    ContractorId = table.Column<int>(type: "integer", nullable: true),
                    Contractor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    GeneralNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CoverImagePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ProgressPercentage = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    LastClientReportIssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ContractorSupplierID = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteProjects_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SiteProjects_Engineers_ResponsibleEngineerId",
                        column: x => x.ResponsibleEngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjects_ProfessionalSupervisionContracts_SupervisionCo~",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SiteProjects_SiteProjectTypes_ProjectTypeId",
                        column: x => x.ProjectTypeId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SiteProjects_SuppliersOrContractors_ContractorSupplierID",
                        column: x => x.ContractorSupplierID,
                        principalSchema: "triplea",
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID");
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeItems",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Percentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    BasisNote = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeItems_ProfessionalSupervisionContracts_Superv~",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersChargeLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChargeId = table.Column<int>(type: "integer", nullable: false),
                    UnitId = table.Column<int>(type: "integer", nullable: false),
                    WeightSnapshot = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    AreaSnapshot = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersChargeLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersChargeLines_OwnersCharges_ChargeId",
                        column: x => x.ChargeId,
                        principalSchema: "triplea",
                        principalTable: "OwnersCharges",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OwnersChargeLines_OwnersUnits_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "triplea",
                        principalTable: "OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMaintenanceCompletionItems",
                schema: "triplea",
                columns: table => new
                {
                    CompletionId = table.Column<long>(type: "bigint", nullable: false),
                    ChecklistItemId = table.Column<long>(type: "bigint", nullable: false),
                    IsCompleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMaintenanceCompletionItems", x => new { x.CompletionId, x.ChecklistItemId });
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceCompletionItems_Completion",
                        column: x => x.CompletionId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMaintenanceCompletions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMaintenanceCompletionItems_Item",
                        column: x => x.ChecklistItemId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMaintenanceChecklistItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMeetingAgendaItems",
                schema: "triplea",
                columns: table => new
                {
                    MeetingId = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    ItemText = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMeetingAgendaItems", x => new { x.MeetingId, x.SortOrder });
                    table.CheckConstraint("CK_Plan4OwnersMeetingAgendaItems_Order", "\"SortOrder\" >= 1");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAgendaItems_Meeting",
                        column: x => x.MeetingId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersProxyGrants",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GrantorUnitId = table.Column<long>(type: "bigint", nullable: false),
                    HolderKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    HolderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    HolderUnitId = table.Column<long>(type: "bigint", nullable: true),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    MeetingId = table.Column<long>(type: "bigint", nullable: true),
                    RevokedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DocumentReference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersProxyGrants", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersProxyGrants_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" >= \"ValidFrom\"");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersProxyGrants_GrantorUnit",
                        column: x => x.GrantorUnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersProxyGrants_HolderUnit",
                        column: x => x.HolderUnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersProxyGrants_Meeting",
                        column: x => x.MeetingId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersResolutions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MeetingId = table.Column<long>(type: "bigint", nullable: false),
                    ResolutionNumber = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ResolutionText = table.Column<string>(type: "text", nullable: false),
                    RequiredFraction = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    Denominator = table.Column<int>(type: "integer", nullable: false),
                    Comparison = table.Column<int>(type: "integer", nullable: false),
                    ByVotingWeight = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    EffectiveOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersResolutions", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersResolutions_Fraction", "CAST(\"RequiredFraction\" AS NUMERIC) > 0 AND CAST(\"RequiredFraction\" AS NUMERIC) <= 1");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutions_Meeting",
                        column: x => x.MeetingId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAdvanceRefundSources",
                schema: "triplea",
                columns: table => new
                {
                    RefundId = table.Column<long>(type: "bigint", nullable: false),
                    ReceiptId = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAdvanceRefundSources", x => new { x.RefundId, x.ReceiptId });
                    table.CheckConstraint("CK_Plan4OwnersAdvanceRefundSources_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefundSources_Receipt",
                        column: x => x.ReceiptId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersReceipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersAdvanceRefundSources_Refund",
                        column: x => x.RefundId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersAdvanceRefunds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersReceiptAllocations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReceiptId = table.Column<long>(type: "bigint", nullable: false),
                    ClaimId = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    AllocationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsReversed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersReceiptAllocations", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersReceiptAllocations_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceiptAllocations_Claim",
                        column: x => x.ClaimId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersClaims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersReceiptAllocations_Receipt",
                        column: x => x.ReceiptId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersReceipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowTemplateSteps",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StageId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    ExpectedDays = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowTemplateSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowTemplateSteps_WorkflowTemplateStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowTemplateStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ServiceProviderPayments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssignmentId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Method = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Reference = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceProviderPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceProviderPayments_ServiceProviderAssignments_Assignme~",
                        column: x => x.AssignmentId,
                        principalSchema: "triplea",
                        principalTable: "ServiceProviderAssignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionItems",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: false),
                    ItemName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ExpectedCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FeeType = table.Column<int>(type: "integer", nullable: false),
                    FixedFeeAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FeePercentage = table.Column<double>(type: "double precision", nullable: false),
                    CalculatedFee = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    ProfessionalSupervisionContractID = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionItems", x => x.ID);
                    table.ForeignKey(
                        name: "FK_SupervisionItems_ProfessionalSupervisionContracts_Professio~",
                        column: x => x.ProfessionalSupervisionContractID,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SupervisionItems_SupervisionContracts_SupervisionContractId",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PartnerDistributions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Scope = table.Column<int>(type: "integer", nullable: false),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: true),
                    PeriodFrom = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PeriodTo = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DistributionDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CollectedRevenue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    DirectCosts = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    OverheadPercent = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    OverheadAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    NetProfit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UndistributedReceivable = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    DefinitionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsLocked = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerDistributions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerDistributions_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerProjectMemberships",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartnerId = table.Column<int>(type: "integer", nullable: false),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: false),
                    SharePercent = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LeftAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerProjectMemberships", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerProjectMemberships_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalSchema: "triplea",
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerProjectMemberships_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SiteAuditLogs",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OldValue = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: true),
                    NewValue = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: true),
                    PerformedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PerformedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RelatedStageId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteAuditLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteAuditLogs_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteProjectStages",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StageCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PredecessorCodes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    ParentStageId = table.Column<int>(type: "integer", nullable: true),
                    PlannedStartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PlannedEndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PlannedDurationDays = table.Column<int>(type: "integer", nullable: true),
                    ActualStartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ActualEndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ProgressPercentage = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    IsInContractScope = table.Column<bool>(type: "boolean", nullable: false),
                    FixedFeeShareOverride = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    EstimatedBudget = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    ResponsibleEngineerId = table.Column<int>(type: "integer", nullable: true),
                    Contractor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LastUpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjectStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteProjectStages_Engineers_ResponsibleEngineerId",
                        column: x => x.ResponsibleEngineerId,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectStages_SiteProjectStages_ParentStageId",
                        column: x => x.ParentStageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectStages_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MaterialReservations",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: false),
                    SupplierId = table.Column<int>(type: "integer", nullable: false),
                    MaterialName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ReservedQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    FeeItemId = table.Column<int>(type: "integer", nullable: true),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsClosed = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialReservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialReservations_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MaterialReservations_SupervisionFeeItems_FeeItemId",
                        column: x => x.FeeItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionFeeItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MaterialReservations_SuppliersOrContractors_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "triplea",
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseInvoices",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InvoiceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    InvoiceDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SupplierOrContractorId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    TotalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsPaid = table.Column<bool>(type: "boolean", nullable: false),
                    Payer = table.Column<int>(type: "integer", nullable: false),
                    IsApproved = table.Column<bool>(type: "boolean", nullable: false),
                    ApprovedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: true),
                    FeeItemId = table.Column<int>(type: "integer", nullable: true),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: true),
                    AppliedFeePercentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    AttachmentFilename = table.Column<string>(type: "text", nullable: true),
                    AttachmentData = table.Column<byte[]>(type: "bytea", nullable: true),
                    AttachmentType = table.Column<string>(type: "text", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoices", x => x.ID);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_ProfessionalSupervisionContracts_Supervisi~",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_SupervisionFeeItems_FeeItemId",
                        column: x => x.FeeItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionFeeItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_SuppliersOrContractors_SupplierOrContracto~",
                        column: x => x.SupplierOrContractorId,
                        principalSchema: "triplea",
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeTermsHistory",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: false),
                    FeesType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ContractKind = table.Column<int>(type: "integer", nullable: false),
                    FeesPercentage = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    FeeItemId = table.Column<int>(type: "integer", nullable: true),
                    TotalFees = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ChangedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeTermsHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeTermsHistory_ProfessionalSupervisionContracts~",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeTermsHistory_SupervisionFeeItems_FeeItemId",
                        column: x => x.FeeItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionFeeItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersPayments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChargeLineId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Method = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsReversed = table.Column<bool>(type: "boolean", nullable: false),
                    ReversalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReversedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReversedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersPayments_OwnersChargeLines_ChargeLineId",
                        column: x => x.ChargeLineId,
                        principalSchema: "triplea",
                        principalTable: "OwnersChargeLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersMeetingAttendances",
                schema: "triplea",
                columns: table => new
                {
                    MeetingId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    ProxyId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersMeetingAttendances", x => new { x.MeetingId, x.UnitId });
                    table.CheckConstraint("CK_Plan4OwnersMeetingAttendances_ProxyMode", "(\"Mode\" = 1 AND \"ProxyId\" IS NOT NULL) OR (\"Mode\" <> 1 AND \"ProxyId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAttendances_Meeting",
                        column: x => x.MeetingId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAttendances_Proxy",
                        column: x => x.ProxyId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersProxyGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersMeetingAttendances_Unit",
                        column: x => x.UnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersResolutionBallots",
                schema: "triplea",
                columns: table => new
                {
                    ResolutionId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    Choice = table.Column<int>(type: "integer", nullable: false),
                    ProxyId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersResolutionBallots", x => new { x.ResolutionId, x.UnitId });
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutionBallots_Proxy",
                        column: x => x.ProxyId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersProxyGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutionBallots_Resolution",
                        column: x => x.ResolutionId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersResolutions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plan4OwnersResolutionBallots_Unit",
                        column: x => x.UnitId,
                        principalSchema: "triplea",
                        principalTable: "Plan4OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerCurrentEntries",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartnerId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    EntryDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DistributionId = table.Column<int>(type: "integer", nullable: true),
                    TreasuryTransactionId = table.Column<int>(type: "integer", nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerCurrentEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerCurrentEntries_PartnerDistributions_DistributionId",
                        column: x => x.DistributionId,
                        principalSchema: "triplea",
                        principalTable: "PartnerDistributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerCurrentEntries_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalSchema: "triplea",
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerCurrentEntries_TreasuryTransactions_TreasuryTransact~",
                        column: x => x.TreasuryTransactionId,
                        principalSchema: "triplea",
                        principalTable: "TreasuryTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerDistributionLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DistributionId = table.Column<int>(type: "integer", nullable: false),
                    PartnerId = table.Column<int>(type: "integer", nullable: false),
                    SharePercent = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerDistributionLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerDistributionLines_PartnerDistributions_DistributionId",
                        column: x => x.DistributionId,
                        principalSchema: "triplea",
                        principalTable: "PartnerDistributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerDistributionLines_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalSchema: "triplea",
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeOrders",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    SourceSnagNoteId = table.Column<int>(type: "integer", nullable: true),
                    ReplacesChangeOrderId = table.Column<int>(type: "integer", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    ReasonCategory = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ReasonDetails = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DrawingReference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    DrawingAttachmentId = table.Column<int>(type: "integer", nullable: true),
                    TermsText = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Payer = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DurationEffectDays = table.Column<int>(type: "integer", nullable: true),
                    FeeKind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FeeSuggestedPercentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    FeePercentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    FeeFixedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ProposalExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    State = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ShowInClientReport = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IssuedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    IssuedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SignerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SignerCapacity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ApprovalMethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ApprovalRecordedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    ApprovalRecordedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ApprovalWasExceptional = table.Column<bool>(type: "boolean", nullable: false),
                    ApprovedContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FeeConfirmedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    FeeConfirmedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    FeeConfirmedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExecutionReference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeOrders_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeOrders_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContractorAgreements",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    SupplierOrContractorId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PaidBy = table.Column<int>(type: "integer", nullable: false),
                    RetentionPercentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    RetentionCapAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    AdvanceAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AdvanceRecoveryPercentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    State = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TermsText = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorAgreements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContractorAgreements_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractorAgreements_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SiteDailyLogs",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    LogDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LogTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RecordedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    WorksCompleted = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    WorksInProgress = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    LaborTeams = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Equipment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Materials = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TechnicalNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Problems = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RequiredActions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    LogStatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RawTranscript = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    ReviewedTranscript = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    TranscriptEngine = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TranscriptModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TranscribedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReviewedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ApprovedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsSelfApproval = table.Column<bool>(type: "boolean", nullable: false),
                    SelfApprovalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AudioDeleteAfterUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AudioDeletedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SyncId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteDailyLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteDailyLogs_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteDailyLogs_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteNotes",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Details = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    AssignedTo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Priority = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsClientVisible = table.Column<bool>(type: "boolean", nullable: false),
                    Category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    IsSnag = table.Column<bool>(type: "boolean", nullable: false),
                    SnagNumber = table.Column<int>(type: "integer", nullable: true),
                    SnagState = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SnagKind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SnagSeverity = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SnagLocation = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    SnagTrade = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SnagRoundType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SnagRoundDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ResponsibleContractorId = table.Column<int>(type: "integer", nullable: true),
                    RequiredRepair = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SnagReopenCount = table.Column<int>(type: "integer", nullable: false),
                    LastVerificationRequestedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    ClosureApprovedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    ClosureWasExceptional = table.Column<bool>(type: "boolean", nullable: false),
                    DeferredUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ChangeOrderId = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteNotes_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteNotes_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteProjectExpenses",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: true),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    LicenseContractId = table.Column<int>(type: "integer", nullable: true),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExpenseKind = table.Column<int>(type: "integer", nullable: false),
                    FeeItemId = table.Column<int>(type: "integer", nullable: true),
                    IncludeInFeeBase = table.Column<bool>(type: "boolean", nullable: false),
                    PaidBy = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjectExpenses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_ProfessionalLicenseContracts_LicenseCon~",
                        column: x => x.LicenseContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalLicenseContracts",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_SupervisionFeeItems_FeeItemId",
                        column: x => x.FeeItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionFeeItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SiteStagePauses",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: false),
                    PauseStartTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ResumeTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PauseReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AdditionalDescription = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RecordedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsExcludedFromDuration = table.Column<bool>(type: "boolean", nullable: false),
                    ShowReasonToClient = table.Column<bool>(type: "boolean", nullable: false),
                    ExclusionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteStagePauses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteStagePauses_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SiteStagePauses_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeAccruals",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: false),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: true),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    FeeItemId = table.Column<int>(type: "integer", nullable: true),
                    SourceType = table.Column<int>(type: "integer", nullable: false),
                    SourceId = table.Column<int>(type: "integer", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    BasisAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    AppliedPercentage = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeAccruals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_ProfessionalSupervisionContracts_Sup~",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_SupervisionFeeItems_FeeItemId",
                        column: x => x.FeeItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionFeeItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MaterialMovements",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MaterialReservationId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    SiteProjectExpenseId = table.Column<int>(type: "integer", nullable: true),
                    ReceiptPhotoPath = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ClientOperationId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialMovements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialMovements_MaterialReservations_MaterialReservationId",
                        column: x => x.MaterialReservationId,
                        principalSchema: "triplea",
                        principalTable: "MaterialReservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MaterialMovements_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MaterialReservationPayments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MaterialReservationId = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Payer = table.Column<int>(type: "integer", nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ClientOperationId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialReservationPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialReservationPayments_MaterialReservations_MaterialRe~",
                        column: x => x.MaterialReservationId,
                        principalSchema: "triplea",
                        principalTable: "MaterialReservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseInvoiceItems",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PurchaseInvoiceId = table.Column<int>(type: "integer", nullable: false),
                    GeneralItem = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ItemDescription = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    LineTotal = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoiceItems", x => x.ID);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItems_PurchaseInvoices_PurchaseInvoiceId",
                        column: x => x.PurchaseInvoiceId,
                        principalSchema: "triplea",
                        principalTable: "PurchaseInvoices",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupplierPayments",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupplierOrContractorId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PurchaseInvoiceId = table.Column<int>(type: "integer", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    CustomerId = table.Column<int>(type: "integer", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    TransactionNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ContractId = table.Column<int>(type: "integer", nullable: true),
                    SupervisionItemId = table.Column<int>(type: "integer", nullable: true),
                    OfficeFeePercentage = table.Column<double>(type: "double precision", nullable: false),
                    OfficeFeeAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    DeductedFromClient = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierPayments", x => x.ID);
                    table.ForeignKey(
                        name: "FK_SupplierPayments_Clients_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SupplierPayments_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "triplea",
                        principalTable: "Employees",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SupplierPayments_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "triplea",
                        principalTable: "NewContracts",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SupplierPayments_PurchaseInvoices_PurchaseInvoiceId",
                        column: x => x.PurchaseInvoiceId,
                        principalSchema: "triplea",
                        principalTable: "PurchaseInvoices",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SupplierPayments_SupervisionItems_SupervisionItemId",
                        column: x => x.SupervisionItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionItems",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SupplierPayments_SuppliersOrContractors_SupplierOrContracto~",
                        column: x => x.SupplierOrContractorId,
                        principalSchema: "triplea",
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Transactions",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PaymentCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Item = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OriginalCurrency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    OriginalAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    ExchangeRateToEgp = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    FromAccount = table.Column<string>(type: "text", nullable: false),
                    ToAccount = table.Column<string>(type: "text", nullable: false),
                    Operation = table.Column<string>(type: "text", nullable: false),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    ProfessionalLicenseContractId = table.Column<int>(type: "integer", nullable: true),
                    PurchaseInvoiceId = table.Column<int>(type: "integer", nullable: true),
                    SiteProjectExpenseId = table.Column<int>(type: "integer", nullable: true),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: true),
                    ChangeOrderId = table.Column<int>(type: "integer", nullable: true),
                    PaymentStatus = table.Column<string>(type: "text", nullable: true),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Transactions", x => x.ID);
                    table.ForeignKey(
                        name: "FK_Transactions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Transactions_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "triplea",
                        principalTable: "Employees",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Transactions_PurchaseInvoices_PurchaseInvoiceId",
                        column: x => x.PurchaseInvoiceId,
                        principalSchema: "triplea",
                        principalTable: "PurchaseInvoices",
                        principalColumn: "ID");
                });

            migrationBuilder.CreateTable(
                name: "ChangeOrderEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    ChangeOrderId = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FromState = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ToState = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsExceptionalApproval = table.Column<bool>(type: "boolean", nullable: false),
                    SignerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SignerCapacity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ApprovalMethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    EvidenceBytes = table.Column<byte[]>(type: "bytea", nullable: true),
                    EvidenceFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    EvidenceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    DocumentPdfBytes = table.Column<byte[]>(type: "bytea", nullable: true),
                    DocumentPdfHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FeeAccrualId = table.Column<int>(type: "integer", nullable: true),
                    FeeAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    MachineName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeOrderEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeOrderEvents_ChangeOrders_ChangeOrderId",
                        column: x => x.ChangeOrderId,
                        principalSchema: "triplea",
                        principalTable: "ChangeOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeOrderLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChangeOrderId = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    LineKind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PriceSource = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeOrderLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeOrderLines_ChangeOrders_ChangeOrderId",
                        column: x => x.ChangeOrderId,
                        principalSchema: "triplea",
                        principalTable: "ChangeOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BoqLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgreementId = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ContractQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    SourceKind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ChangeOrderId = table.Column<int>(type: "integer", nullable: true),
                    PriceSource = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BoqLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BoqLines_ContractorAgreements_AgreementId",
                        column: x => x.AgreementId,
                        principalSchema: "triplea",
                        principalTable: "ContractorAgreements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProgressCertificates",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgreementId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    PreviousCertificateId = table.Column<int>(type: "integer", nullable: true),
                    MeasurementDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PeriodFrom = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PeriodTo = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsFinal = table.Column<bool>(type: "boolean", nullable: false),
                    State = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    GrossPeriodAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CumulativeGrossAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RetentionAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AdvanceRecoveryAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DeductionsAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NetPayableAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ApprovedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    ApprovedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsSelfApproval = table.Column<bool>(type: "boolean", nullable: false),
                    SelfApprovalReason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ReversedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReversedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    ReversedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressCertificates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProgressCertificates_ContractorAgreements_AgreementId",
                        column: x => x.AgreementId,
                        principalSchema: "triplea",
                        principalTable: "ContractorAgreements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SiteAttachments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: true),
                    DailyLogId = table.Column<int>(type: "integer", nullable: true),
                    NoteId = table.Column<int>(type: "integer", nullable: true),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FilePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ThumbnailPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    FileType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedByUser = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UploadedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ShowInClientReport = table.Column<bool>(type: "boolean", nullable: true),
                    SnagPhotoRole = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteDailyLogs_DailyLogId",
                        column: x => x.DailyLogId,
                        principalSchema: "triplea",
                        principalTable: "SiteDailyLogs",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteNotes_NoteId",
                        column: x => x.NoteId,
                        principalSchema: "triplea",
                        principalTable: "SiteNotes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteNoteEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    NoteId = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FromState = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ToState = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    EvidenceAttachmentId = table.Column<int>(type: "integer", nullable: true),
                    EvidenceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EvidenceFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    IsExceptionalApproval = table.Column<bool>(type: "boolean", nullable: false),
                    MachineName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteNoteEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteNoteEvents_SiteNotes_NoteId",
                        column: x => x.NoteId,
                        principalSchema: "triplea",
                        principalTable: "SiteNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContractPayments",
                schema: "triplea",
                columns: table => new
                {
                    ID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PaymentDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RecipientType = table.Column<int>(type: "integer", nullable: false),
                    RecipientName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AmountPaid = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    SupervisionItemId = table.Column<int>(type: "integer", nullable: true),
                    OfficeFeePercentage = table.Column<double>(type: "double precision", nullable: false),
                    OfficeFeeAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    DeductedFromClient = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TransactionId = table.Column<int>(type: "integer", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractPayments", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ContractPayments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractPayments_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "triplea",
                        principalTable: "NewContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ContractPayments_SupervisionItems_SupervisionItemId",
                        column: x => x.SupervisionItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionItems",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_ContractPayments_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalSchema: "triplea",
                        principalTable: "Transactions",
                        principalColumn: "ID");
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeCollections",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupervisionContractId = table.Column<int>(type: "integer", nullable: false),
                    TransactionId = table.Column<int>(type: "integer", nullable: false),
                    AllocatedTo = table.Column<int>(type: "integer", nullable: false),
                    FeeItemId = table.Column<int>(type: "integer", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeCollections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeCollections_ProfessionalSupervisionContracts_~",
                        column: x => x.SupervisionContractId,
                        principalSchema: "triplea",
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeCollections_SupervisionFeeItems_FeeItemId",
                        column: x => x.FeeItemId,
                        principalSchema: "triplea",
                        principalTable: "SupervisionFeeItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeCollections_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalSchema: "triplea",
                        principalTable: "Transactions",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CertificateDeductions",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CertificateId = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DocumentReference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateDeductions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateDeductions_ProgressCertificates_CertificateId",
                        column: x => x.CertificateId,
                        principalSchema: "triplea",
                        principalTable: "ProgressCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CertificateEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    CertificateId = table.Column<int>(type: "integer", nullable: false),
                    AgreementId = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsSelfApproval = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateEvents_ProgressCertificates_CertificateId",
                        column: x => x.CertificateId,
                        principalSchema: "triplea",
                        principalTable: "ProgressCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CertificateLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CertificateId = table.Column<int>(type: "integer", nullable: false),
                    BoqLineId = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ContractQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    PreviousQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    CumulativeQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    PeriodQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    PreviousAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CumulativeAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PeriodAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateLines_ProgressCertificates_CertificateId",
                        column: x => x.CertificateId,
                        principalSchema: "triplea",
                        principalTable: "ProgressCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LicenseDetails",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkflowId = table.Column<int>(type: "integer", nullable: false),
                    LicenseNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    IssueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Duration = table.Column<int>(type: "integer", nullable: true),
                    ExpiryDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DocumentPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenseDetails", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuoteEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    QuoteId = table.Column<int>(type: "integer", nullable: true),
                    EventType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ActorUserKey = table.Column<int>(type: "integer", nullable: true),
                    ActorUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsSelfApproval = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuoteEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuoteLines",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    QuoteId = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuoteLines", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuoteRequests",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Specification = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    NeededByDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SiteProjectId = table.Column<int>(type: "integer", nullable: true),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SelectedQuoteId = table.Column<int>(type: "integer", nullable: true),
                    DecisionReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DecidedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    DecidedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DecisionWasSelfApproval = table.Column<bool>(type: "boolean", nullable: false),
                    SelfApprovalReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuoteRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierQuoteRequests_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierQuoteRequests_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalSchema: "triplea",
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuotes",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    SupplierId = table.Column<int>(type: "integer", nullable: false),
                    QuoteDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SupplierQuoteNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ValidUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TransportAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    TaxBasis = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DeliveryDays = table.Column<int>(type: "integer", nullable: true),
                    PaymentTerms = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    FileReference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SupersedesQuoteId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "integer", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LastModifiedByUsername = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierQuotes_SupplierQuoteRequests_RequestId",
                        column: x => x.RequestId,
                        principalSchema: "triplea",
                        principalTable: "SupplierQuoteRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierQuotes_SupplierQuotes_SupersedesQuoteId",
                        column: x => x.SupersedesQuoteId,
                        principalSchema: "triplea",
                        principalTable: "SupplierQuotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierQuotes_SuppliersOrContractors_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "triplea",
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowAttachments",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkflowId = table.Column<int>(type: "integer", nullable: false),
                    StepId = table.Column<int>(type: "integer", nullable: true),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FilePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowAttachments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowHistory",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkflowId = table.Column<int>(type: "integer", nullable: false),
                    StepId = table.Column<int>(type: "integer", nullable: true),
                    Action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OldValue = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NewValue = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowHistory_Users_UserId",
                        column: x => x.UserId,
                        principalSchema: "triplea",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowMovements",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkflowId = table.Column<int>(type: "integer", nullable: false),
                    StepId = table.Column<int>(type: "integer", nullable: true),
                    AuthorityId = table.Column<int>(type: "integer", nullable: true),
                    AuthorityName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    MovementType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ReferenceNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ResponsiblePerson = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Fee = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowMovements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowMovements_Authorities_AuthorityId",
                        column: x => x.AuthorityId,
                        principalSchema: "triplea",
                        principalTable: "Authorities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Workflows",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PropertyId = table.Column<int>(type: "integer", nullable: true),
                    WorkflowTypeId = table.Column<int>(type: "integer", nullable: false),
                    TemplateId = table.Column<int>(type: "integer", nullable: false),
                    TemplateVersion = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AssignedTo = table.Column<int>(type: "integer", nullable: true),
                    CurrentStepId = table.Column<int>(type: "integer", nullable: true),
                    ProgressPercentage = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workflows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workflows_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "triplea",
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Workflows_Engineers_AssignedTo",
                        column: x => x.AssignedTo,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Workflows_WorkflowTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Workflows_WorkflowTypes_WorkflowTypeId",
                        column: x => x.WorkflowTypeId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowStages",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkflowId = table.Column<int>(type: "integer", nullable: false),
                    ParentStageId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowStages_WorkflowStages_ParentStageId",
                        column: x => x.ParentStageId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkflowStages_Workflows_WorkflowId",
                        column: x => x.WorkflowId,
                        principalSchema: "triplea",
                        principalTable: "Workflows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowSteps",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkflowId = table.Column<int>(type: "integer", nullable: false),
                    StageId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    StartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AssignedTo = table.Column<int>(type: "integer", nullable: true),
                    Weight = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    ExpectedDays = table.Column<int>(type: "integer", nullable: true),
                    DueDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsCustom = table.Column<bool>(type: "boolean", nullable: false),
                    SourceTemplateStepId = table.Column<int>(type: "integer", nullable: true),
                    IsCancelled = table.Column<bool>(type: "boolean", nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Fee = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    IsFeePaid = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowSteps_Engineers_AssignedTo",
                        column: x => x.AssignedTo,
                        principalSchema: "triplea",
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_WorkflowSteps_WorkflowStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "triplea",
                        principalTable: "WorkflowStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkflowSteps_Workflows_WorkflowId",
                        column: x => x.WorkflowId,
                        principalSchema: "triplea",
                        principalTable: "Workflows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "AccountingNoteTemplates",
                columns: new[] { "Id", "LastModifiedDate", "TemplateContent", "TemplateName" },
                values: new object[] { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نوتة الحسابات الانشائية\n\nبناء عمارة مكونة من :\nملك السيد/ة :- [اسم المالك]\nرقم القطعة [رقم القطعة] - المجاورة [رقم المجاورة] - الحي [رقم الحي]\nمدينة: [المدينة] - محافظة: [المحافظة]\n[نوع المشروع]", "نوتة الحسابات الانشائية" });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "Authorities",
                columns: new[] { "Id", "CreatedAt", "IsActive", "Name", "Notes" },
                values: new object[,]
                {
                    { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "مكتب المهندس", null },
                    { 2, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "نقابة المهندسين", null },
                    { 3, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "الجهاز", null },
                    { 4, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "الحماية المدنية", null },
                    { 5, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "شركة التأمين", null },
                    { 6, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "شركة الكهرباء", null },
                    { 7, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "شركة المياه", null }
                });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "ClientModelConfigurations",
                columns: new[] { "Id", "DefaultBasementArea", "DefaultFenceLength", "DefaultGroundFloorArea", "DefaultMezzanineArea", "DefaultRepeatedFloorArea", "DefaultRoofRoomsArea", "DefaultWaterTankArea", "HasMezzanineFloor", "LastUpdated", "ModelName" },
                values: new object[,]
                {
                    { 1, 80.00m, 40.00m, 150.00m, 0.00m, 120.00m, 30.00m, 0.00m, false, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نموذج أ" },
                    { 2, 100.00m, 50.00m, 200.00m, 50.00m, 180.00m, 40.00m, 10.00m, true, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نموذج ب" },
                    { 3, 0.00m, 35.00m, 120.00m, 0.00m, 100.00m, 25.00m, 0.00m, false, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نموذج ج" }
                });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "WorkflowTypes",
                columns: new[] { "Id", "CreatedAt", "Description", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "ترخيص البناء والهدم", true, "ترخيص" },
                    { 2, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "تقنين أوضاع المباني المخالفة", true, "تصالح" },
                    { 3, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "تغطية تأمينية للمباني", true, "إعادة التغطية التأمينية" },
                    { 4, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "تصريح حفر الأساسات", true, "تصريح الحفر" },
                    { 5, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "جواب رد من هيئة التعدين", true, "جواب التعدين" },
                    { 6, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "طلب تقدم كهرباء للعقار", true, "تقديم الكهرباء" },
                    { 7, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "طلب تقدم مياه للعقار", true, "تقديم المياه" }
                });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "WorkflowTemplates",
                columns: new[] { "Id", "CreatedAt", "Description", "IsActive", "Name", "Version", "WorkflowTypeId" },
                values: new object[,]
                {
                    { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات الترخيص", true, "قالب الترخيص الافتراضي", 1, 1 },
                    { 2, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات التصالح", true, "قالب التصالح الافتراضي", 1, 2 },
                    { 3, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات التغطية التأمينية", true, "قالب التغطية التأمينية الافتراضي", 1, 3 },
                    { 4, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات تصريح الحفر", true, "قالب تصريح الحفر الافتراضي", 1, 4 },
                    { 5, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات جواب التعدين", true, "قالب جواب التعدين الافتراضي", 1, 5 },
                    { 6, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات تقديم الكهرباء", true, "قالب تقديم الكهرباء الافتراضي", 1, 6 },
                    { 7, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات تقديم المياه", true, "قالب تقديم المياه الافتراضي", 1, 7 }
                });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "WorkflowTemplateStages",
                columns: new[] { "Id", "IsRequired", "Name", "ParentStageId", "SortOrder", "TemplateId", "Weight" },
                values: new object[,]
                {
                    { 1, true, "التجهيز والتصميم الفني", null, 1, 1, 1.0m },
                    { 2, true, "بيان الصلاحية", null, 2, 1, 1.0m },
                    { 3, true, "المجمعه العشرية", null, 3, 1, 1.0m },
                    { 4, true, "تجهيز ملف الترخيص", null, 4, 1, 1.0m },
                    { 5, true, "التحضير والمراجعة", null, 1, 2, 1.0m },
                    { 6, true, "تقديم الطلب", null, 2, 2, 1.0m },
                    { 7, true, "متابعة الطلب", null, 3, 2, 1.0m },
                    { 8, true, "استلام القرار", null, 4, 2, 1.0m },
                    { 9, true, "التحضير", null, 1, 3, 1.0m },
                    { 10, true, "تقديم الطلب", null, 2, 3, 1.0m },
                    { 11, true, "استلام الوثيقة", null, 3, 3, 1.0m },
                    { 12, true, "التحضير", null, 1, 4, 1.0m },
                    { 13, true, "تقديم الطلب", null, 2, 4, 1.0m },
                    { 14, true, "استلام التصريح", null, 3, 4, 1.0m },
                    { 15, true, "التحضير", null, 1, 5, 1.0m },
                    { 16, true, "تقديم الطلب", null, 2, 5, 1.0m },
                    { 17, true, "استلام الجواب", null, 3, 5, 1.0m },
                    { 18, true, "التحضير", null, 1, 6, 1.0m },
                    { 19, true, "تقديم الطلب", null, 2, 6, 1.0m },
                    { 20, true, "التركيب", null, 3, 6, 1.0m },
                    { 21, true, "التحضير", null, 1, 7, 1.0m },
                    { 22, true, "تقديم الطلب", null, 2, 7, 1.0m },
                    { 23, true, "التركيب", null, 3, 7, 1.0m }
                });

            migrationBuilder.InsertData(
                schema: "triplea",
                table: "WorkflowTemplateSteps",
                columns: new[] { "Id", "ExpectedDays", "IsRequired", "Name", "SortOrder", "StageId", "Weight" },
                values: new object[,]
                {
                    { 1, 7, true, "التصميم المعماري", 1, 1, 2.0m },
                    { 2, 7, true, "التصميم الإنشائي", 2, 1, 2.0m },
                    { 3, 5, true, "جسات التربة", 3, 1, 1.5m },
                    { 4, 2, true, "طباعة اللوحات", 4, 1, 0.5m },
                    { 5, 3, true, "الموقف التنفيذي", 5, 1, 0.5m },
                    { 6, 1, true, "تقديم الطلب", 1, 2, 0.5m },
                    { 7, 14, true, "استلام الطلب", 2, 2, 1.0m },
                    { 8, 1, true, "تقديم الطلب", 1, 3, 0.5m },
                    { 9, 30, true, "متابعة الطلب", 2, 3, 2.0m },
                    { 10, 1, true, "دفع الرسوم", 3, 3, 0.5m },
                    { 11, 7, true, "عمل التعديلات", 4, 3, 1.0m },
                    { 12, 3, true, "استلام الطلب", 5, 3, 0.5m },
                    { 13, 2, true, "طباعة اللوحات", 1, 4, 0.5m },
                    { 14, 3, true, "الموقف التنفيذي", 2, 4, 0.5m },
                    { 15, 5, true, "تجهيز ملف الترخيص", 3, 4, 1.5m },
                    { 16, 1, true, "رفع الأوراق أونلاين", 4, 4, 0.5m },
                    { 17, 1, true, "تقديم الملف الورقي", 5, 4, 0.5m },
                    { 18, 1, true, "دفع رسوم الترخيص", 6, 4, 0.5m },
                    { 19, 7, true, "استلام الترخيص", 7, 4, 1.0m },
                    { 20, 3, true, "مراجعة المستندات", 1, 5, 1.0m },
                    { 21, 5, true, "إعداد الملف", 2, 5, 1.0m },
                    { 22, 1, true, "تقديم للجهة المختصة", 1, 6, 1.0m },
                    { 23, 1, true, "دفع الرسوم", 2, 6, 1.0m },
                    { 24, 14, true, "متابعة المعاينة", 1, 7, 1.0m },
                    { 25, 7, true, "الرد على الملاحظات", 2, 7, 1.0m },
                    { 26, 3, true, "استلام قرار التصالح", 1, 8, 1.0m },
                    { 27, null, true, "جمع المستندات", 1, 9, 1.0m },
                    { 28, null, true, "إعداد الطلب", 2, 9, 1.0m },
                    { 29, null, true, "تقديم لشركة التأمين", 1, 10, 1.0m },
                    { 30, null, true, "دفع قسط التأمين", 2, 10, 1.0m },
                    { 31, null, true, "استلام وثيقة التأمين", 1, 11, 1.0m },
                    { 32, null, true, "جسات التربة", 1, 12, 1.0m },
                    { 33, null, true, "إعداد المخططات", 2, 12, 1.0m },
                    { 34, null, true, "تقديم للجهة المختصة", 1, 13, 1.0m },
                    { 35, null, true, "دفع الرسوم", 2, 13, 1.0m },
                    { 36, null, true, "استلام تصريح الحفر", 1, 14, 1.0m },
                    { 37, null, true, "جمع المستندات", 1, 15, 1.0m },
                    { 38, null, true, "إعداد الطلب", 2, 15, 1.0m },
                    { 39, null, true, "تقديم لهيئة التعدين", 1, 16, 1.0m },
                    { 40, null, true, "متابعة الطلب", 2, 16, 1.0m },
                    { 41, null, true, "استلام جواب التعدين", 1, 17, 1.0m },
                    { 42, null, true, "جمع المستندات", 1, 18, 1.0m },
                    { 43, null, true, "إعداد الطلب", 2, 18, 1.0m },
                    { 44, null, true, "تقديم لشركة الكهرباء", 1, 19, 1.0m },
                    { 45, null, true, "دفع الرسوم", 2, 19, 1.0m },
                    { 46, null, true, "جدولة التركيب", 1, 20, 1.0m },
                    { 47, null, true, "تركيب العداد", 2, 20, 1.0m },
                    { 48, null, true, "جمع المستندات", 1, 21, 1.0m },
                    { 49, null, true, "إعداد الطلب", 2, 21, 1.0m },
                    { 50, null, true, "تقديم لشركة المياه", 1, 22, 1.0m },
                    { 51, null, true, "دفع الرسوم", 2, 22, 1.0m },
                    { 52, null, true, "جدولة التركيب", 1, 23, 1.0m },
                    { 53, null, true, "تركيب العداد", 2, 23, 1.0m }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_CorrelationId",
                schema: "triplea",
                table: "AuditEntries",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_DeviceId_SegmentId_Sequence",
                schema: "triplea",
                table: "AuditEntries",
                columns: new[] { "DeviceId", "SegmentId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_EntityType_EntityKey",
                schema: "triplea",
                table: "AuditEntries",
                columns: new[] { "EntityType", "EntityKey" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_OccurredAtUtc",
                schema: "triplea",
                table: "AuditEntries",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BoqLines_AgreementId_SortOrder",
                schema: "triplea",
                table: "BoqLines",
                columns: new[] { "AgreementId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CashFlowPlanItems_ExpectedDate",
                schema: "triplea",
                table: "CashFlowPlanItems",
                column: "ExpectedDate");

            migrationBuilder.CreateIndex(
                name: "IX_CashFlowPlanItems_SourceKind_SourceKey",
                schema: "triplea",
                table: "CashFlowPlanItems",
                columns: new[] { "SourceKind", "SourceKey" },
                unique: true,
                filter: "\"SourceKind\" <> 'Manual' AND \"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateDeductions_CertificateId",
                schema: "triplea",
                table: "CertificateDeductions",
                column: "CertificateId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateEvents_CertificateId_OccurredAtUtc",
                schema: "triplea",
                table: "CertificateEvents",
                columns: new[] { "CertificateId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificateLines_CertificateId_SortOrder",
                schema: "triplea",
                table: "CertificateLines",
                columns: new[] { "CertificateId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificatePaymentAllocations_AgreementId_OccurredAtUtc",
                schema: "triplea",
                table: "CertificatePaymentAllocations",
                columns: new[] { "AgreementId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificatePaymentAllocations_CertificateId",
                schema: "triplea",
                table: "CertificatePaymentAllocations",
                column: "CertificateId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificatePaymentAllocations_SupplierPaymentId",
                schema: "triplea",
                table: "CertificatePaymentAllocations",
                column: "SupplierPaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrderEvents_ChangeOrderId_OccurredAtUtc",
                schema: "triplea",
                table: "ChangeOrderEvents",
                columns: new[] { "ChangeOrderId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrderEvents_ProjectId_OccurredAtUtc",
                schema: "triplea",
                table: "ChangeOrderEvents",
                columns: new[] { "ProjectId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrderLines_ChangeOrderId_SortOrder",
                schema: "triplea",
                table: "ChangeOrderLines",
                columns: new[] { "ChangeOrderId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrders_ProjectId_Number",
                schema: "triplea",
                table: "ChangeOrders",
                columns: new[] { "ProjectId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrders_ProjectId_State",
                schema: "triplea",
                table: "ChangeOrders",
                columns: new[] { "ProjectId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrders_StageId",
                schema: "triplea",
                table: "ChangeOrders",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_Clients_ClientCode",
                schema: "triplea",
                table: "Clients",
                column: "ClientCode");

            migrationBuilder.CreateIndex(
                name: "IX_Clients_EngineerId",
                schema: "triplea",
                table: "Clients",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_Clients_LicenseActivityId",
                schema: "triplea",
                table: "Clients",
                column: "LicenseActivityId");

            migrationBuilder.CreateIndex(
                name: "IX_Clients_LicenseCityId",
                schema: "triplea",
                table: "Clients",
                column: "LicenseCityId");

            migrationBuilder.CreateIndex(
                name: "IX_Clients_SoilConsultantEngineerId",
                schema: "triplea",
                table: "Clients",
                column: "SoilConsultantEngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractorAgreements_ProjectId_SupplierOrContractorId",
                schema: "triplea",
                table: "ContractorAgreements",
                columns: new[] { "ProjectId", "SupplierOrContractorId" });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorAgreements_StageId",
                schema: "triplea",
                table: "ContractorAgreements",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractorCertificateInvoices_AgreementId_Kind",
                schema: "triplea",
                table: "ContractorCertificateInvoices",
                columns: new[] { "AgreementId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorCertificateInvoices_CertificateId_Kind",
                schema: "triplea",
                table: "ContractorCertificateInvoices",
                columns: new[] { "CertificateId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContractorCertificateInvoices_SupplierOrContractorId",
                schema: "triplea",
                table: "ContractorCertificateInvoices",
                column: "SupplierOrContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractPayments_ClientId",
                schema: "triplea",
                table: "ContractPayments",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractPayments_ContractId",
                schema: "triplea",
                table: "ContractPayments",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractPayments_SupervisionItemId",
                schema: "triplea",
                table: "ContractPayments",
                column: "SupervisionItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractPayments_TransactionId",
                schema: "triplea",
                table: "ContractPayments",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_EmployeeId",
                schema: "triplea",
                table: "DocumentExpiries",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_EngineerId",
                schema: "triplea",
                table: "DocumentExpiries",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_RenewedFromId",
                schema: "triplea",
                table: "DocumentExpiries",
                column: "RenewedFromId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_State_ExpiryDate",
                schema: "triplea",
                table: "DocumentExpiries",
                columns: new[] { "State", "ExpiryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiryEvents_DocumentExpiryId_OccurredAtUtc",
                schema: "triplea",
                table: "DocumentExpiryEvents",
                columns: new[] { "DocumentExpiryId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeFiles_EmployeeId",
                schema: "triplea",
                table: "EmployeeFiles",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LandLicenseContracts_ClientId",
                schema: "triplea",
                table: "LandLicenseContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_LandLicenseContracts_ContractId",
                schema: "triplea",
                table: "LandLicenseContracts",
                column: "ContractId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LandLicenseContracts_EngineerId",
                schema: "triplea",
                table: "LandLicenseContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_LicenseActivities_Name",
                schema: "triplea",
                table: "LicenseActivities",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LicenseCities_Name",
                schema: "triplea",
                table: "LicenseCities",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LicenseCostCalculationSnapshots_ClientId_CreatedAtUtc",
                schema: "triplea",
                table: "LicenseCostCalculationSnapshots",
                columns: new[] { "ClientId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LicenseCostItems_LicenseActivityId",
                schema: "triplea",
                table: "LicenseCostItems",
                column: "LicenseActivityId");

            migrationBuilder.CreateIndex(
                name: "IX_LicenseCostItems_LicenseCityId_LicenseActivityId_ItemName_E~",
                schema: "triplea",
                table: "LicenseCostItems",
                columns: new[] { "LicenseCityId", "LicenseActivityId", "ItemName", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LicenseDetails_WorkflowId",
                schema: "triplea",
                table: "LicenseDetails",
                column: "WorkflowId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MaterialMovements_ClientOperationId",
                schema: "triplea",
                table: "MaterialMovements",
                column: "ClientOperationId",
                unique: true,
                filter: "\"ClientOperationId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialMovements_MaterialReservationId_Type",
                schema: "triplea",
                table: "MaterialMovements",
                columns: new[] { "MaterialReservationId", "Type" });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialMovements_StageId",
                schema: "triplea",
                table: "MaterialMovements",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReservationPayments_ClientOperationId",
                schema: "triplea",
                table: "MaterialReservationPayments",
                column: "ClientOperationId",
                unique: true,
                filter: "\"ClientOperationId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReservationPayments_MaterialReservationId",
                schema: "triplea",
                table: "MaterialReservationPayments",
                column: "MaterialReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReservations_FeeItemId",
                schema: "triplea",
                table: "MaterialReservations",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReservations_SiteProjectId_SupplierId",
                schema: "triplea",
                table: "MaterialReservations",
                columns: new[] { "SiteProjectId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReservations_SupplierId",
                schema: "triplea",
                table: "MaterialReservations",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_NewContracts_ClientId",
                schema: "triplea",
                table: "NewContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_NewContracts_EngineerId",
                schema: "triplea",
                table: "NewContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationDismissals_Type_RelatedEntityId_RelatedEntityTy~",
                schema: "triplea",
                table: "NotificationDismissals",
                columns: new[] { "Type", "RelatedEntityId", "RelatedEntityType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnersChargeLines_ChargeId_UnitId",
                schema: "triplea",
                table: "OwnersChargeLines",
                columns: new[] { "ChargeId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnersChargeLines_UnitId",
                schema: "triplea",
                table: "OwnersChargeLines",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnersCharges_AssociationId_DueDate",
                schema: "triplea",
                table: "OwnersCharges",
                columns: new[] { "AssociationId", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersCharges_FeePlanId_DueDate",
                schema: "triplea",
                table: "OwnersCharges",
                columns: new[] { "FeePlanId", "DueDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnersExpenses_AssociationId_ExpenseDate",
                schema: "triplea",
                table: "OwnersExpenses",
                columns: new[] { "AssociationId", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersFeePlans_AssociationId_IsActive",
                schema: "triplea",
                table: "OwnersFeePlans",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersPayments_ChargeLineId_IsReversed",
                schema: "triplea",
                table: "OwnersPayments",
                columns: new[] { "ChargeLineId", "IsReversed" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersPayments_ChargeLineId_PaidAt",
                schema: "triplea",
                table: "OwnersPayments",
                columns: new[] { "ChargeLineId", "PaidAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersUnits_AssociationId_UnitCode",
                schema: "triplea",
                table: "OwnersUnits",
                columns: new[] { "AssociationId", "UnitCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PartnerCurrentEntries_DistributionId",
                schema: "triplea",
                table: "PartnerCurrentEntries",
                column: "DistributionId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerCurrentEntries_PartnerId_EntryDate",
                schema: "triplea",
                table: "PartnerCurrentEntries",
                columns: new[] { "PartnerId", "EntryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerCurrentEntries_TreasuryTransactionId",
                schema: "triplea",
                table: "PartnerCurrentEntries",
                column: "TreasuryTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributionLines_DistributionId_PartnerId",
                schema: "triplea",
                table: "PartnerDistributionLines",
                columns: new[] { "DistributionId", "PartnerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributionLines_PartnerId",
                schema: "triplea",
                table: "PartnerDistributionLines",
                column: "PartnerId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributions_Scope_SiteProjectId_PeriodFrom_PeriodTo",
                schema: "triplea",
                table: "PartnerDistributions",
                columns: new[] { "Scope", "SiteProjectId", "PeriodFrom", "PeriodTo" });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributions_SiteProjectId",
                schema: "triplea",
                table: "PartnerDistributions",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerProjectMemberships_PartnerId",
                schema: "triplea",
                table: "PartnerProjectMemberships",
                column: "PartnerId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerProjectMemberships_SiteProjectId_PartnerId",
                schema: "triplea",
                table: "PartnerProjectMemberships",
                columns: new[] { "SiteProjectId", "PartnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerSharePeriods_PartnerId_EffectiveFrom",
                schema: "triplea",
                table: "PartnerSharePeriods",
                columns: new[] { "PartnerId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmFollowUps_Open_Due",
                schema: "triplea",
                table: "Plan4CrmFollowUps",
                columns: new[] { "DueDate", "OpportunityId" },
                filter: "\"CompletedDate\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmFollowUps_Opportunity_FollowUpId",
                schema: "triplea",
                table: "Plan4CrmFollowUps",
                columns: new[] { "OpportunityId", "FollowUpId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOfferLines_Offer_Line",
                schema: "triplea",
                table: "Plan4CrmOfferLines",
                columns: new[] { "OfferId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOffers_Company_Status_ValidUntil",
                schema: "triplea",
                table: "Plan4CrmOffers",
                columns: new[] { "CompanyId", "Status", "ValidUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOffers_Opportunity",
                schema: "triplea",
                table: "Plan4CrmOffers",
                column: "OpportunityId",
                filter: "\"OpportunityId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOffers_Company_Number",
                schema: "triplea",
                table: "Plan4CrmOffers",
                columns: new[] { "CompanyId", "Number" },
                unique: true,
                filter: "\"Number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOffers_Company_OfferId",
                schema: "triplea",
                table: "Plan4CrmOffers",
                columns: new[] { "CompanyId", "OfferId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunities_ClientRef",
                schema: "triplea",
                table: "Plan4CrmOpportunities",
                column: "ClientRef",
                filter: "\"ClientRef\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunities_Company_ExpectedClose",
                schema: "triplea",
                table: "Plan4CrmOpportunities",
                columns: new[] { "CompanyId", "ExpectedCloseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunities_Company_Stage_FollowUp",
                schema: "triplea",
                table: "Plan4CrmOpportunities",
                columns: new[] { "CompanyId", "Stage", "NextFollowUpDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4CrmOpportunities_Company_OpportunityId",
                schema: "triplea",
                table: "Plan4CrmOpportunities",
                columns: new[] { "CompanyId", "OpportunityId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4CrmOpportunityStageChanges_Opportunity_At",
                schema: "triplea",
                table: "Plan4CrmOpportunityStageChanges",
                columns: new[] { "OpportunityId", "ChangedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaDocuments_Company_Status_Kind",
                schema: "triplea",
                table: "Plan4EtaDocuments",
                columns: new[] { "CompanyId", "Status", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaDocuments_Original_Status",
                schema: "triplea",
                table: "Plan4EtaDocuments",
                columns: new[] { "OriginalDocumentId", "Status" },
                filter: "\"OriginalDocumentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocuments_Company_InternalId",
                schema: "triplea",
                table: "Plan4EtaDocuments",
                columns: new[] { "CompanyId", "InternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocuments_EtaUuid",
                schema: "triplea",
                table: "Plan4EtaDocuments",
                column: "EtaUuid",
                unique: true,
                filter: "\"EtaUuid\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocuments_SubmissionKey",
                schema: "triplea",
                table: "Plan4EtaDocuments",
                columns: new[] { "CompanyId", "SubmissionIdempotencyKey" },
                unique: true,
                filter: "\"SubmissionIdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaDocumentTransitions_Document_Sequence",
                schema: "triplea",
                table: "Plan4EtaDocumentTransitions",
                columns: new[] { "DocumentId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaSubmissionReceipts_DocumentId",
                schema: "triplea",
                table: "Plan4EtaSubmissionReceipts",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaSubmissionReceipts_Internal_Payload",
                schema: "triplea",
                table: "Plan4EtaSubmissionReceipts",
                columns: new[] { "CompanyId", "InternalId", "PayloadHash" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4EtaSubmissionReceipts_Status_Recorded",
                schema: "triplea",
                table: "Plan4EtaSubmissionReceipts",
                columns: new[] { "Status", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4EtaSubmissionReceipts_IdempotencyKey",
                schema: "triplea",
                table: "Plan4EtaSubmissionReceipts",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceCommitmentMovements_Commitment_Date",
                schema: "triplea",
                table: "Plan4FinanceCommitmentMovements",
                columns: new[] { "CommitmentId", "MovementDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceCommitmentMovements_Idempotency",
                schema: "triplea",
                table: "Plan4FinanceCommitmentMovements",
                columns: new[] { "CommitmentId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceCommitments_Direction_Currency_Party",
                schema: "triplea",
                table: "Plan4FinanceCommitments",
                columns: new[] { "CompanyId", "Direction", "Currency", "PartyRef" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceCommitments_Company_Direction_Id",
                schema: "triplea",
                table: "Plan4FinanceCommitments",
                columns: new[] { "CompanyId", "Direction", "CommitmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItemAllocations_OpenItem_Date",
                schema: "triplea",
                table: "Plan4FinanceOpenItemAllocations",
                columns: new[] { "OpenItemId", "AllocationDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceOpenItemAllocations_Idempotency",
                schema: "triplea",
                table: "Plan4FinanceOpenItemAllocations",
                columns: new[] { "OpenItemId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItems_CommitmentId",
                schema: "triplea",
                table: "Plan4FinanceOpenItems",
                column: "CommitmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItems_Direction_Currency_Due",
                schema: "triplea",
                table: "Plan4FinanceOpenItems",
                columns: new[] { "CompanyId", "Direction", "Currency", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceOpenItems_Party_Due",
                schema: "triplea",
                table: "Plan4FinanceOpenItems",
                columns: new[] { "PartyRef", "DueDate" },
                filter: "\"PartyRef\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceOpenItems_Company_Direction_Id",
                schema: "triplea",
                table: "Plan4FinanceOpenItems",
                columns: new[] { "CompanyId", "Direction", "OpenItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceRetentionMovements_Retention_Date",
                schema: "triplea",
                table: "Plan4FinanceRetentionMovements",
                columns: new[] { "RetentionId", "MovementDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceRetentionMovements_Idempotency",
                schema: "triplea",
                table: "Plan4FinanceRetentionMovements",
                columns: new[] { "RetentionId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceRetentions_Direction_Currency_Due",
                schema: "triplea",
                table: "Plan4FinanceRetentions",
                columns: new[] { "CompanyId", "Direction", "Currency", "ReleaseDueDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceRetentions_Company_Direction_Id",
                schema: "triplea",
                table: "Plan4FinanceRetentions",
                columns: new[] { "CompanyId", "Direction", "RetentionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4FinanceRetentionTranches_Due",
                schema: "triplea",
                table: "Plan4FinanceRetentionTranches",
                column: "DueDate");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4FinanceRetentionTranches_Retention_Order",
                schema: "triplea",
                table: "Plan4FinanceRetentionTranches",
                columns: new[] { "RetentionId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlAccounts_Company_Type_Active",
                schema: "triplea",
                table: "Plan4GlAccounts",
                columns: new[] { "CompanyId", "AccountType", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlAccounts_ControlModule",
                schema: "triplea",
                table: "Plan4GlAccounts",
                columns: new[] { "CompanyId", "ControlModule" },
                filter: "\"IsControl\"");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlAccounts_Parent",
                schema: "triplea",
                table: "Plan4GlAccounts",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlAccounts_Company_Code",
                schema: "triplea",
                table: "Plan4GlAccounts",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalEntries_Company_Date_Status",
                schema: "triplea",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "EntryDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalEntries_ReversalOfEntryId",
                schema: "triplea",
                table: "Plan4GlJournalEntries",
                column: "ReversalOfEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalEntries_SourceDocument",
                schema: "triplea",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "SourceModule", "SourceDocumentRef" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalEntries_Company_Number",
                schema: "triplea",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "EntryNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalEntries_Idempotency",
                schema: "triplea",
                table: "Plan4GlJournalEntries",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalEntries_ReversedBy",
                schema: "triplea",
                table: "Plan4GlJournalEntries",
                column: "ReversedByEntryId",
                unique: true,
                filter: "\"ReversedByEntryId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalLines_Account_Debit_Credit",
                schema: "triplea",
                table: "Plan4GlJournalLines",
                columns: new[] { "AccountId", "Debit", "Credit" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalLines_Account_Entry",
                schema: "triplea",
                table: "Plan4GlJournalLines",
                columns: new[] { "AccountId", "EntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalLines_Client_Project",
                schema: "triplea",
                table: "Plan4GlJournalLines",
                columns: new[] { "ClientRef", "ProjectRef" },
                filter: "\"ClientRef\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlJournalLines_Entry_Line",
                schema: "triplea",
                table: "Plan4GlJournalLines",
                columns: new[] { "EntryId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlPeriods_Company_Status",
                schema: "triplea",
                table: "Plan4GlPeriods",
                columns: new[] { "CompanyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4GlPeriods_Company_YearMonth",
                schema: "triplea",
                table: "Plan4GlPeriods",
                columns: new[] { "CompanyId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrEngineerCapacities_Employee_Period",
                schema: "triplea",
                table: "Plan4HrEngineerCapacities",
                columns: new[] { "CompanyId", "EmployeeRef", "PeriodLabel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrHolidays_Calendar_Date",
                schema: "triplea",
                table: "Plan4HrHolidays",
                columns: new[] { "WorkCalendarId", "HolidayDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrLeavePolicies_Employee_Type_From",
                schema: "triplea",
                table: "Plan4HrLeavePolicies",
                columns: new[] { "CompanyId", "EmployeeRef", "LeaveType", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrLeaveRequests_Company_Status_From",
                schema: "triplea",
                table: "Plan4HrLeaveRequests",
                columns: new[] { "CompanyId", "Status", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrLeaveRequests_Employee_Range",
                schema: "triplea",
                table: "Plan4HrLeaveRequests",
                columns: new[] { "CompanyId", "EmployeeRef", "FromDate", "ToDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrLeaveRequests_Company_RequestId",
                schema: "triplea",
                table: "Plan4HrLeaveRequests",
                columns: new[] { "CompanyId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayrollRuns_Company_Period",
                schema: "triplea",
                table: "Plan4HrPayrollRuns",
                columns: new[] { "CompanyId", "PeriodLabel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayslipLines_Payslip_Label_Kind",
                schema: "triplea",
                table: "Plan4HrPayslipLines",
                columns: new[] { "PayslipId", "Label", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayslipLines_Payslip_Line",
                schema: "triplea",
                table: "Plan4HrPayslipLines",
                columns: new[] { "PayslipId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrPayslips_Employee",
                schema: "triplea",
                table: "Plan4HrPayslips",
                column: "EmployeeRef");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrPayslips_Run_Employee",
                schema: "triplea",
                table: "Plan4HrPayslips",
                columns: new[] { "PayrollRunId", "EmployeeRef" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrTimesheetEntries_Employee_Date",
                schema: "triplea",
                table: "Plan4HrTimesheetEntries",
                columns: new[] { "CompanyId", "EmployeeRef", "EntryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4HrTimesheetEntries_Project_Date",
                schema: "triplea",
                table: "Plan4HrTimesheetEntries",
                columns: new[] { "ProjectRef", "EntryDate" },
                filter: "\"ProjectRef\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrTimesheetEntries_Company_EntryId",
                schema: "triplea",
                table: "Plan4HrTimesheetEntries",
                columns: new[] { "CompanyId", "EntryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4HrWorkCalendars_Company_Name_From",
                schema: "triplea",
                table: "Plan4HrWorkCalendars",
                columns: new[] { "CompanyId", "Name", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4NumberSequences_Company_Scope_Year",
                schema: "triplea",
                table: "Plan4NumberSequences",
                columns: new[] { "CompanyId", "Scope", "SequenceYear" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAdvanceRefunds_AssociationId",
                schema: "triplea",
                table: "Plan4OwnersAdvanceRefunds",
                column: "AssociationId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAdvanceRefunds_Unit_Fund",
                schema: "triplea",
                table: "Plan4OwnersAdvanceRefunds",
                columns: new[] { "UnitId", "FundKind" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAdvanceRefundSources_Receipt",
                schema: "triplea",
                table: "Plan4OwnersAdvanceRefundSources",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAssets_Association_Status",
                schema: "triplea",
                table: "Plan4OwnersAssets",
                columns: new[] { "AssociationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersAssets_Association_Code",
                schema: "triplea",
                table: "Plan4OwnersAssets",
                columns: new[] { "AssociationId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersAssociations_Company_Key",
                schema: "triplea",
                table: "Plan4OwnersAssociations",
                columns: new[] { "CompanyId", "AssociationKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBankAccounts_Association_Active",
                schema: "triplea",
                table: "Plan4OwnersBankAccounts",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBankStatementLines_Account_Date",
                schema: "triplea",
                table: "Plan4OwnersBankStatementLines",
                columns: new[] { "BankAccountId", "LineDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBankStatementLines_Association_Status",
                schema: "triplea",
                table: "Plan4OwnersBankStatementLines",
                columns: new[] { "AssociationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBudgetLines_Association_Category",
                schema: "triplea",
                table: "Plan4OwnersBudgetLines",
                columns: new[] { "AssociationId", "Category" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersBudgetLines_Budget_Kind_Category_Fund",
                schema: "triplea",
                table: "Plan4OwnersBudgetLines",
                columns: new[] { "BudgetId", "Kind", "Category", "FundKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersBudgets_Association_Year",
                schema: "triplea",
                table: "Plan4OwnersBudgets",
                columns: new[] { "AssociationId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersClaims_Association_Due",
                schema: "triplea",
                table: "Plan4OwnersClaims",
                columns: new[] { "AssociationId", "DueDate" },
                filter: "NOT \"IsCancelled\"");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersClaims_Unit_Fund_Due",
                schema: "triplea",
                table: "Plan4OwnersClaims",
                columns: new[] { "UnitId", "FundKind", "DueDate" },
                filter: "NOT \"IsCancelled\"");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersClaims_Association_ClaimId",
                schema: "triplea",
                table: "Plan4OwnersClaims",
                columns: new[] { "AssociationId", "ClaimId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersCollectionPolicies_Association_From",
                schema: "triplea",
                table: "Plan4OwnersCollectionPolicies",
                columns: new[] { "AssociationId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeeCorrectionNotices_Claim_Status",
                schema: "triplea",
                table: "Plan4OwnersFeeCorrectionNotices",
                columns: new[] { "ClaimRowId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFeeCorrectionNotices_Number",
                schema: "triplea",
                table: "Plan4OwnersFeeCorrectionNotices",
                columns: new[] { "AssociationId", "NoticeNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeePlanComponents_Version_Sort",
                schema: "triplea",
                table: "Plan4OwnersFeePlanComponents",
                columns: new[] { "FeePlanVersionId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFeePlanComponents_Version_Title_Fund",
                schema: "triplea",
                table: "Plan4OwnersFeePlanComponents",
                columns: new[] { "FeePlanVersionId", "Title", "FundKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeePlans_Association_Active",
                schema: "triplea",
                table: "Plan4OwnersFeePlans",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeePlanVersions_Status_From",
                schema: "triplea",
                table: "Plan4OwnersFeePlanVersions",
                columns: new[] { "AssociationId", "Status", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFeePlanVersions_Plan_Number",
                schema: "triplea",
                table: "Plan4OwnersFeePlanVersions",
                columns: new[] { "FeePlanId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundAccountLinks_Account",
                schema: "triplea",
                table: "Plan4OwnersFundAccountLinks",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundAccountLinks_PrimaryOpen",
                schema: "triplea",
                table: "Plan4OwnersFundAccountLinks",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true,
                filter: "\"IsPrimary\" AND \"ToDate\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundExpenses_Association_Fund_Date",
                schema: "triplea",
                table: "Plan4OwnersFundExpenses",
                columns: new[] { "AssociationId", "FundKind", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundOpeningRecords_Fund_Date",
                schema: "triplea",
                table: "Plan4OwnersFundOpeningRecords",
                columns: new[] { "AssociationId", "FundKind", "OpeningDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundOpeningRecords_Root",
                schema: "triplea",
                table: "Plan4OwnersFundOpeningRecords",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true,
                filter: "\"SupersedesRecordId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundOpeningRecords_Supersedes",
                schema: "triplea",
                table: "Plan4OwnersFundOpeningRecords",
                column: "SupersedesRecordId",
                unique: true,
                filter: "\"SupersedesRecordId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFunds_Association_Kind",
                schema: "triplea",
                table: "Plan4OwnersFunds",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundTransfers_Association_Date",
                schema: "triplea",
                table: "Plan4OwnersFundTransfers",
                columns: new[] { "AssociationId", "TransferDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersInstallmentPlans_Association_Unit",
                schema: "triplea",
                table: "Plan4OwnersInstallmentPlans",
                columns: new[] { "AssociationId", "UnitId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersMaintenanceChecklistItems_Plan_Order",
                schema: "triplea",
                table: "Plan4OwnersMaintenanceChecklistItems",
                columns: new[] { "PlanId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenanceCompletionItems_ChecklistItemId",
                schema: "triplea",
                table: "Plan4OwnersMaintenanceCompletionItems",
                column: "ChecklistItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenanceCompletions_Plan_Date",
                schema: "triplea",
                table: "Plan4OwnersMaintenanceCompletions",
                columns: new[] { "PlanId", "CompletedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenancePlans_Asset",
                schema: "triplea",
                table: "Plan4OwnersMaintenancePlans",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenancePlans_Association_Active",
                schema: "triplea",
                table: "Plan4OwnersMaintenancePlans",
                columns: new[] { "AssociationId", "IsActive", "LastCompletedOn" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersManagementFeeBridges_Association_Fund_Period",
                schema: "triplea",
                table: "Plan4OwnersManagementFeeBridges",
                columns: new[] { "AssociationId", "FundKind", "PeriodKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetingAttendances_ProxyId",
                schema: "triplea",
                table: "Plan4OwnersMeetingAttendances",
                column: "ProxyId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetingAttendances_Unit",
                schema: "triplea",
                table: "Plan4OwnersMeetingAttendances",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetings_Association_Scheduled",
                schema: "triplea",
                table: "Plan4OwnersMeetings",
                columns: new[] { "AssociationId", "ScheduledAtUtc", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMeetings_QuorumRuleId",
                schema: "triplea",
                table: "Plan4OwnersMeetings",
                column: "QuorumRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersPeople_Association_Active",
                schema: "triplea",
                table: "Plan4OwnersPeople",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersPeople_Association_Name",
                schema: "triplea",
                table: "Plan4OwnersPeople",
                columns: new[] { "AssociationId", "FullName" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersPeriodCloses_Association_Year_Month",
                schema: "triplea",
                table: "Plan4OwnersPeriodCloses",
                columns: new[] { "AssociationId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_Grantor_Validity",
                schema: "triplea",
                table: "Plan4OwnersProxyGrants",
                columns: new[] { "GrantorUnitId", "ValidFrom", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_Holder",
                schema: "triplea",
                table: "Plan4OwnersProxyGrants",
                column: "HolderKey");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_HolderUnitId",
                schema: "triplea",
                table: "Plan4OwnersProxyGrants",
                column: "HolderUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersProxyGrants_Meeting",
                schema: "triplea",
                table: "Plan4OwnersProxyGrants",
                column: "MeetingId",
                filter: "\"MeetingId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersQuorumRules_Association_From",
                schema: "triplea",
                table: "Plan4OwnersQuorumRules",
                columns: new[] { "AssociationId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersReceiptAllocations_Claim_Active",
                schema: "triplea",
                table: "Plan4OwnersReceiptAllocations",
                columns: new[] { "ClaimId", "IsReversed" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersReceiptAllocations_Receipt",
                schema: "triplea",
                table: "Plan4OwnersReceiptAllocations",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceiptAllocations_Receipt_Claim_Source",
                schema: "triplea",
                table: "Plan4OwnersReceiptAllocations",
                columns: new[] { "ReceiptId", "ClaimId", "Source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersReceipts_Unit_Date",
                schema: "triplea",
                table: "Plan4OwnersReceipts",
                columns: new[] { "UnitId", "ReceiptDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_Association_Year_Sequence",
                schema: "triplea",
                table: "Plan4OwnersReceipts",
                columns: new[] { "AssociationId", "ReceiptYear", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_Idempotency",
                schema: "triplea",
                table: "Plan4OwnersReceipts",
                columns: new[] { "AssociationId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_Number",
                schema: "triplea",
                table: "Plan4OwnersReceipts",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersReceipts_ReversalNumber",
                schema: "triplea",
                table: "Plan4OwnersReceipts",
                column: "ReversalNumber",
                unique: true,
                filter: "\"ReversalNumber\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersResolutionBallots_ProxyId",
                schema: "triplea",
                table: "Plan4OwnersResolutionBallots",
                column: "ProxyId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersResolutionBallots_Unit",
                schema: "triplea",
                table: "Plan4OwnersResolutionBallots",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersResolutions_Meeting_Status",
                schema: "triplea",
                table: "Plan4OwnersResolutions",
                columns: new[] { "MeetingId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersResolutions_Meeting_Number",
                schema: "triplea",
                table: "Plan4OwnersResolutions",
                columns: new[] { "MeetingId", "ResolutionNumber" },
                unique: true,
                filter: "\"ResolutionNumber\" > 0");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnitOwnerships_Person_From",
                schema: "triplea",
                table: "Plan4OwnersUnitOwnerships",
                columns: new[] { "PersonId", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnitOwnerships_Unit_From",
                schema: "triplea",
                table: "Plan4OwnersUnitOwnerships",
                columns: new[] { "UnitId", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnitOwnerships_Unit_Role_Open",
                schema: "triplea",
                table: "Plan4OwnersUnitOwnerships",
                columns: new[] { "UnitId", "Role" },
                filter: "\"ToDate\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnits_Association_Eligible",
                schema: "triplea",
                table: "Plan4OwnersUnits",
                columns: new[] { "AssociationId", "IsEligibleToVote" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersUnits_Association_Code",
                schema: "triplea",
                table: "Plan4OwnersUnits",
                columns: new[] { "AssociationId", "UnitCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendorContracts_Association_Vendor",
                schema: "triplea",
                table: "Plan4OwnersVendorContracts",
                columns: new[] { "AssociationId", "VendorId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendorInvoices_Association_Status_Due",
                schema: "triplea",
                table: "Plan4OwnersVendorInvoices",
                columns: new[] { "AssociationId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendorInvoices_Contract",
                schema: "triplea",
                table: "Plan4OwnersVendorInvoices",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersVendorInvoices_Association_Vendor_Number",
                schema: "triplea",
                table: "Plan4OwnersVendorInvoices",
                columns: new[] { "AssociationId", "VendorId", "InvoiceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendors_Association_Name",
                schema: "triplea",
                table: "Plan4OwnersVendors",
                columns: new[] { "AssociationId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersWorkOrders_Association_Status_Due",
                schema: "triplea",
                table: "Plan4OwnersWorkOrders",
                columns: new[] { "AssociationId", "Status", "DueAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersWorkOrders_Source",
                schema: "triplea",
                table: "Plan4OwnersWorkOrders",
                columns: new[] { "Source", "SourceReferenceId" },
                filter: "\"SourceReferenceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalAnnouncements_TenantKey_UnionId_PublishedAtUtc",
                schema: "triplea",
                table: "Plan4PortalAnnouncements",
                columns: new[] { "TenantKey", "UnionId", "PublishedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalAuditEntries_TenantKey_PrincipalId_AtUtc",
                schema: "triplea",
                table: "Plan4PortalAuditEntries",
                columns: new[] { "TenantKey", "PrincipalId", "AtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalAuditEntries_TenantKey_Sequence",
                schema: "triplea",
                table: "Plan4PortalAuditEntries",
                columns: new[] { "TenantKey", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalClientRequests_TenantKey_ClientId_CreatedAtUtc",
                schema: "triplea",
                table: "Plan4PortalClientRequests",
                columns: new[] { "TenantKey", "ClientId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalDocuments_TenantKey_ClientId_UploadedAtUtc",
                schema: "triplea",
                table: "Plan4PortalDocuments",
                columns: new[] { "TenantKey", "ClientId", "UploadedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalGrants_TenantKey_ClientId",
                schema: "triplea",
                table: "Plan4PortalGrants",
                columns: new[] { "TenantKey", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalGrants_TenantKey_PrincipalId",
                schema: "triplea",
                table: "Plan4PortalGrants",
                columns: new[] { "TenantKey", "PrincipalId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalGrants_TenantKey_UnionId_UnitId",
                schema: "triplea",
                table: "Plan4PortalGrants",
                columns: new[] { "TenantKey", "UnionId", "UnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalIdempotencyRecords_ExpiresAtUtc",
                schema: "triplea",
                table: "Plan4PortalIdempotencyRecords",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalIdempotencyRecords_TenantKey_PrincipalId_Operati~",
                schema: "triplea",
                table: "Plan4PortalIdempotencyRecords",
                columns: new[] { "TenantKey", "PrincipalId", "Operation", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalMaintenanceRequests_TenantKey_UnionId_UnitId_Cre~",
                schema: "triplea",
                table: "Plan4PortalMaintenanceRequests",
                columns: new[] { "TenantKey", "UnionId", "UnitId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalPaymentNotifications_TenantKey_ClientId_CreatedA~",
                schema: "triplea",
                table: "Plan4PortalPaymentNotifications",
                columns: new[] { "TenantKey", "ClientId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlEvidence_Item_Added",
                schema: "triplea",
                table: "Plan4SiteControlEvidence",
                columns: new[] { "ItemId", "AddedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteControlEvidence_Item_Number",
                schema: "triplea",
                table: "Plan4SiteControlEvidence",
                columns: new[] { "ItemId", "EvidenceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteControlHistory_Item_Sequence",
                schema: "triplea",
                table: "Plan4SiteControlHistory",
                columns: new[] { "ItemId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlItems_Project_Status_Due",
                schema: "triplea",
                table: "Plan4SiteControlItems",
                columns: new[] { "CompanyId", "ProjectRef", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlItems_Responsible_Status_Due",
                schema: "triplea",
                table: "Plan4SiteControlItems",
                columns: new[] { "Responsible", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteControlItems_Verifier_Status",
                schema: "triplea",
                table: "Plan4SiteControlItems",
                columns: new[] { "Verifier", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteControlItems_Company_Kind_Code",
                schema: "triplea",
                table: "Plan4SiteControlItems",
                columns: new[] { "CompanyId", "Kind", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteEscalationOutbox_ItemId",
                schema: "triplea",
                table: "Plan4SiteEscalationOutbox",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4SiteEscalationOutbox_Unsent",
                schema: "triplea",
                table: "Plan4SiteEscalationOutbox",
                column: "CreatedAtUtc",
                filter: "\"SentAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4SiteEscalationOutbox_DedupeKey",
                schema: "triplea",
                table: "Plan4SiteEscalationOutbox",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalLicenseContracts_ClientId",
                schema: "triplea",
                table: "ProfessionalLicenseContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalLicenseContracts_EngineerId",
                schema: "triplea",
                table: "ProfessionalLicenseContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalSupervisionContracts_ClientId",
                schema: "triplea",
                table: "ProfessionalSupervisionContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalSupervisionContracts_EngineerId",
                schema: "triplea",
                table: "ProfessionalSupervisionContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProgressCertificates_AgreementId_Number",
                schema: "triplea",
                table: "ProgressCertificates",
                columns: new[] { "AgreementId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_ProgressCertificates_AgreementId_State",
                schema: "triplea",
                table: "ProgressCertificates",
                columns: new[] { "AgreementId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItems_PurchaseInvoiceId",
                schema: "triplea",
                table: "PurchaseInvoiceItems",
                column: "PurchaseInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_ClientId",
                schema: "triplea",
                table: "PurchaseInvoices",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_FeeItemId",
                schema: "triplea",
                table: "PurchaseInvoices",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_InvoiceNumber_InvoiceDate",
                schema: "triplea",
                table: "PurchaseInvoices",
                columns: new[] { "InvoiceNumber", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_Payer_Supplier_Total_Date",
                schema: "triplea",
                table: "PurchaseInvoices",
                columns: new[] { "Payer", "SupplierOrContractorId", "TotalAmount", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SiteProjectId",
                schema: "triplea",
                table: "PurchaseInvoices",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SupervisionContractId",
                schema: "triplea",
                table: "PurchaseInvoices",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SupplierOrContractorId",
                schema: "triplea",
                table: "PurchaseInvoices",
                column: "SupplierOrContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_RetentionEvents_AgreementId_OccurredAtUtc",
                schema: "triplea",
                table: "RetentionEvents",
                columns: new[] { "AgreementId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceProviderAssignments_ClientId",
                schema: "triplea",
                table: "ServiceProviderAssignments",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceProviderAssignments_ContractId",
                schema: "triplea",
                table: "ServiceProviderAssignments",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceProviderAssignments_ServiceProviderId_AssignedDate",
                schema: "triplea",
                table: "ServiceProviderAssignments",
                columns: new[] { "ServiceProviderId", "AssignedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceProviderPayments_AssignmentId_PaidDate",
                schema: "triplea",
                table: "ServiceProviderPayments",
                columns: new[] { "AssignmentId", "PaidDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_DailyLogId",
                schema: "triplea",
                table: "SiteAttachments",
                column: "DailyLogId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_NoteId",
                schema: "triplea",
                table: "SiteAttachments",
                column: "NoteId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_ProjectId",
                schema: "triplea",
                table: "SiteAttachments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_StageId",
                schema: "triplea",
                table: "SiteAttachments",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAuditLogs_ProjectId",
                schema: "triplea",
                table: "SiteAuditLogs",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteDailyLogs_ProjectId",
                schema: "triplea",
                table: "SiteDailyLogs",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteDailyLogs_StageId",
                schema: "triplea",
                table: "SiteDailyLogs",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteNoteEvents_NoteId_OccurredAtUtc",
                schema: "triplea",
                table: "SiteNoteEvents",
                columns: new[] { "NoteId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteNoteEvents_ProjectId_OccurredAtUtc",
                schema: "triplea",
                table: "SiteNoteEvents",
                columns: new[] { "ProjectId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteNotes_ProjectId_IsSnag",
                schema: "triplea",
                table: "SiteNotes",
                columns: new[] { "ProjectId", "IsSnag" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteNotes_StageId",
                schema: "triplea",
                table: "SiteNotes",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_FeeItemId",
                schema: "triplea",
                table: "SiteProjectExpenses",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_LicenseContractId",
                schema: "triplea",
                table: "SiteProjectExpenses",
                column: "LicenseContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_SiteProjectId",
                schema: "triplea",
                table: "SiteProjectExpenses",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_StageId",
                schema: "triplea",
                table: "SiteProjectExpenses",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ClientId",
                schema: "triplea",
                table: "SiteProjects",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ContractorSupplierID",
                schema: "triplea",
                table: "SiteProjects",
                column: "ContractorSupplierID");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ProjectTypeId",
                schema: "triplea",
                table: "SiteProjects",
                column: "ProjectTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ResponsibleEngineerId",
                schema: "triplea",
                table: "SiteProjects",
                column: "ResponsibleEngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_SupervisionContractId",
                schema: "triplea",
                table: "SiteProjects",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectStages_ParentStageId",
                schema: "triplea",
                table: "SiteProjectStages",
                column: "ParentStageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectStages_ProjectId",
                schema: "triplea",
                table: "SiteProjectStages",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectStages_ResponsibleEngineerId",
                schema: "triplea",
                table: "SiteProjectStages",
                column: "ResponsibleEngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteStagePauses_ProjectId",
                schema: "triplea",
                table: "SiteStagePauses",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteStagePauses_StageId",
                schema: "triplea",
                table: "SiteStagePauses",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteWorkflowTemplates_ProjectTypeId",
                schema: "triplea",
                table: "SiteWorkflowTemplates",
                column: "ProjectTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteWorkflowTemplateStages_ParentStageId",
                schema: "triplea",
                table: "SiteWorkflowTemplateStages",
                column: "ParentStageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteWorkflowTemplateStages_TemplateId",
                schema: "triplea",
                table: "SiteWorkflowTemplateStages",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_SnagReports_ProjectId_GeneratedAtUtc",
                schema: "triplea",
                table: "SnagReports",
                columns: new[] { "ProjectId", "GeneratedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SnagReportSignatures_ReportId",
                schema: "triplea",
                table: "SnagReportSignatures",
                column: "ReportId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionContracts_ClientId",
                schema: "triplea",
                table: "SupervisionContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionContracts_ContractId",
                schema: "triplea",
                table: "SupervisionContracts",
                column: "ContractId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionContracts_EngineerId",
                schema: "triplea",
                table: "SupervisionContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_FeeItemId",
                schema: "triplea",
                table: "SupervisionFeeAccruals",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_SiteProjectId",
                schema: "triplea",
                table: "SupervisionFeeAccruals",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_SourceType_SourceId",
                schema: "triplea",
                table: "SupervisionFeeAccruals",
                columns: new[] { "SourceType", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_StageId",
                schema: "triplea",
                table: "SupervisionFeeAccruals",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_SupervisionContractId",
                schema: "triplea",
                table: "SupervisionFeeAccruals",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_FeeItemId",
                schema: "triplea",
                table: "SupervisionFeeCollections",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_SupervisionContractId",
                schema: "triplea",
                table: "SupervisionFeeCollections",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_TransactionId_AllocatedTo_FeeItem~",
                schema: "triplea",
                table: "SupervisionFeeCollections",
                columns: new[] { "TransactionId", "AllocatedTo", "FeeItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeItems_SupervisionContractId",
                schema: "triplea",
                table: "SupervisionFeeItems",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeTermsHistory_FeeItemId",
                schema: "triplea",
                table: "SupervisionFeeTermsHistory",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeTermsHistory_SupervisionContractId",
                schema: "triplea",
                table: "SupervisionFeeTermsHistory",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionItems_ProfessionalSupervisionContractID",
                schema: "triplea",
                table: "SupervisionItems",
                column: "ProfessionalSupervisionContractID");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionItems_SupervisionContractId_Order",
                schema: "triplea",
                table: "SupervisionItems",
                columns: new[] { "SupervisionContractId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_ContractId",
                schema: "triplea",
                table: "SupplierPayments",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_CustomerId",
                schema: "triplea",
                table: "SupplierPayments",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_EmployeeId",
                schema: "triplea",
                table: "SupplierPayments",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_PurchaseInvoiceId",
                schema: "triplea",
                table: "SupplierPayments",
                column: "PurchaseInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_SupervisionItemId",
                schema: "triplea",
                table: "SupplierPayments",
                column: "SupervisionItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_Supplier_Invoice_Amount",
                schema: "triplea",
                table: "SupplierPayments",
                columns: new[] { "SupplierOrContractorId", "PurchaseInvoiceId", "Amount" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_TransactionNumber_PaymentDate",
                schema: "triplea",
                table: "SupplierPayments",
                columns: new[] { "TransactionNumber", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteEvents_RequestId_OccurredAtUtc",
                schema: "triplea",
                table: "SupplierQuoteEvents",
                columns: new[] { "RequestId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteLines_QuoteId_SortOrder",
                schema: "triplea",
                table: "SupplierQuoteLines",
                columns: new[] { "QuoteId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_ClientId",
                schema: "triplea",
                table: "SupplierQuoteRequests",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_SelectedQuoteId",
                schema: "triplea",
                table: "SupplierQuoteRequests",
                column: "SelectedQuoteId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_SiteProjectId",
                schema: "triplea",
                table: "SupplierQuoteRequests",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_State_CreatedAtUtc",
                schema: "triplea",
                table: "SupplierQuoteRequests",
                columns: new[] { "State", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotes_RequestId_SupplierId",
                schema: "triplea",
                table: "SupplierQuotes",
                columns: new[] { "RequestId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotes_SupersedesQuoteId",
                schema: "triplea",
                table: "SupplierQuotes",
                column: "SupersedesQuoteId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotes_SupplierId",
                schema: "triplea",
                table: "SupplierQuotes",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_TemplatePlaceholderMappings_PlaceholderText",
                schema: "triplea",
                table: "TemplatePlaceholderMappings",
                column: "PlaceholderText",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_ClientId",
                schema: "triplea",
                table: "TodoItems",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_DueDate",
                schema: "triplea",
                table: "TodoItems",
                column: "DueDate");

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_IsCompleted",
                schema: "triplea",
                table: "TodoItems",
                column: "IsCompleted");

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_RecurrenceSourceId",
                schema: "triplea",
                table: "TodoItems",
                column: "RecurrenceSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_SiteProjectId",
                schema: "triplea",
                table: "TodoItems",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_Client_Type_Amount",
                schema: "triplea",
                table: "Transactions",
                columns: new[] { "ClientId", "Type", "Amount" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_Date_ClientId",
                schema: "triplea",
                table: "Transactions",
                columns: new[] { "Date", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_EmployeeId",
                schema: "triplea",
                table: "Transactions",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ProfessionalLicenseContractId",
                schema: "triplea",
                table: "Transactions",
                column: "ProfessionalLicenseContractId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_PurchaseInvoiceId",
                schema: "triplea",
                table: "Transactions",
                column: "PurchaseInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_SiteProjectExpenseId",
                schema: "triplea",
                table: "Transactions",
                column: "SiteProjectExpenseId",
                unique: true,
                filter: "\"Type\" = 13 AND \"SiteProjectExpenseId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_SupervisionContractId",
                schema: "triplea",
                table: "Transactions",
                column: "SupervisionContractId",
                unique: true,
                filter: "\"Type\" = 13 AND \"SupervisionContractId\" IS NOT NULL AND \"SiteProjectExpenseId\" IS NULL AND \"PurchaseInvoiceId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_Account_Type_Amount",
                schema: "triplea",
                table: "TreasuryTransactions",
                columns: new[] { "RelatedAccountId", "Type", "Amount" });

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_CreatedByUserId",
                schema: "triplea",
                table: "TreasuryTransactions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_Date_RelatedAccountId",
                schema: "triplea",
                table: "TreasuryTransactions",
                columns: new[] { "Date", "RelatedAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_EmployeeId",
                schema: "triplea",
                table: "TreasuryTransactions",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_EmployeeId",
                schema: "triplea",
                table: "Users",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_OwnersAssociationId",
                schema: "triplea",
                table: "Users",
                column: "OwnersAssociationId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Username",
                schema: "triplea",
                table: "Users",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WallDeductions_WallId",
                schema: "triplea",
                table: "WallDeductions",
                column: "WallId");

            migrationBuilder.CreateIndex(
                name: "IX_Walls_QuantityTakeoffId",
                schema: "triplea",
                table: "Walls",
                column: "QuantityTakeoffId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowAttachments_StepId",
                schema: "triplea",
                table: "WorkflowAttachments",
                column: "StepId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowAttachments_WorkflowId",
                schema: "triplea",
                table: "WorkflowAttachments",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowHistory_StepId",
                schema: "triplea",
                table: "WorkflowHistory",
                column: "StepId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowHistory_UserId",
                schema: "triplea",
                table: "WorkflowHistory",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowHistory_WorkflowId",
                schema: "triplea",
                table: "WorkflowHistory",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_AuthorityId",
                schema: "triplea",
                table: "WorkflowMovements",
                column: "AuthorityId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_OccurredAt",
                schema: "triplea",
                table: "WorkflowMovements",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_StepId",
                schema: "triplea",
                table: "WorkflowMovements",
                column: "StepId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_WorkflowId",
                schema: "triplea",
                table: "WorkflowMovements",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_AssignedTo",
                schema: "triplea",
                table: "Workflows",
                column: "AssignedTo");

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_ClientId",
                schema: "triplea",
                table: "Workflows",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_CurrentStepId",
                schema: "triplea",
                table: "Workflows",
                column: "CurrentStepId");

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_TemplateId",
                schema: "triplea",
                table: "Workflows",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_WorkflowTypeId",
                schema: "triplea",
                table: "Workflows",
                column: "WorkflowTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowStages_ParentStageId",
                schema: "triplea",
                table: "WorkflowStages",
                column: "ParentStageId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowStages_WorkflowId",
                schema: "triplea",
                table: "WorkflowStages",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSteps_AssignedTo",
                schema: "triplea",
                table: "WorkflowSteps",
                column: "AssignedTo");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSteps_StageId",
                schema: "triplea",
                table: "WorkflowSteps",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSteps_WorkflowId",
                schema: "triplea",
                table: "WorkflowSteps",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTemplates_WorkflowTypeId",
                schema: "triplea",
                table: "WorkflowTemplates",
                column: "WorkflowTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTemplateStages_ParentStageId",
                schema: "triplea",
                table: "WorkflowTemplateStages",
                column: "ParentStageId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTemplateStages_TemplateId",
                schema: "triplea",
                table: "WorkflowTemplateStages",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTemplateSteps_StageId",
                schema: "triplea",
                table: "WorkflowTemplateSteps",
                column: "StageId");

            migrationBuilder.AddForeignKey(
                name: "FK_LicenseDetails_Workflows_WorkflowId",
                schema: "triplea",
                table: "LicenseDetails",
                column: "WorkflowId",
                principalSchema: "triplea",
                principalTable: "Workflows",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierQuoteEvents_SupplierQuoteRequests_RequestId",
                schema: "triplea",
                table: "SupplierQuoteEvents",
                column: "RequestId",
                principalSchema: "triplea",
                principalTable: "SupplierQuoteRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierQuoteLines_SupplierQuotes_QuoteId",
                schema: "triplea",
                table: "SupplierQuoteLines",
                column: "QuoteId",
                principalSchema: "triplea",
                principalTable: "SupplierQuotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierQuoteRequests_SupplierQuotes_SelectedQuoteId",
                schema: "triplea",
                table: "SupplierQuoteRequests",
                column: "SelectedQuoteId",
                principalSchema: "triplea",
                principalTable: "SupplierQuotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowAttachments_WorkflowSteps_StepId",
                schema: "triplea",
                table: "WorkflowAttachments",
                column: "StepId",
                principalSchema: "triplea",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowAttachments_Workflows_WorkflowId",
                schema: "triplea",
                table: "WorkflowAttachments",
                column: "WorkflowId",
                principalSchema: "triplea",
                principalTable: "Workflows",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowHistory_WorkflowSteps_StepId",
                schema: "triplea",
                table: "WorkflowHistory",
                column: "StepId",
                principalSchema: "triplea",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowHistory_Workflows_WorkflowId",
                schema: "triplea",
                table: "WorkflowHistory",
                column: "WorkflowId",
                principalSchema: "triplea",
                principalTable: "Workflows",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowMovements_WorkflowSteps_StepId",
                schema: "triplea",
                table: "WorkflowMovements",
                column: "StepId",
                principalSchema: "triplea",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowMovements_Workflows_WorkflowId",
                schema: "triplea",
                table: "WorkflowMovements",
                column: "WorkflowId",
                principalSchema: "triplea",
                principalTable: "Workflows",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Workflows_WorkflowSteps_CurrentStepId",
                schema: "triplea",
                table: "Workflows",
                column: "CurrentStepId",
                principalSchema: "triplea",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupplierQuoteRequests_SiteProjects_SiteProjectId",
                schema: "triplea",
                table: "SupplierQuoteRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_Clients_Engineers_EngineerId",
                schema: "triplea",
                table: "Clients");

            migrationBuilder.DropForeignKey(
                name: "FK_Clients_Engineers_SoilConsultantEngineerId",
                schema: "triplea",
                table: "Clients");

            migrationBuilder.DropForeignKey(
                name: "FK_Workflows_Engineers_AssignedTo",
                schema: "triplea",
                table: "Workflows");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowSteps_Engineers_AssignedTo",
                schema: "triplea",
                table: "WorkflowSteps");

            migrationBuilder.DropForeignKey(
                name: "FK_Clients_LicenseActivities_LicenseActivityId",
                schema: "triplea",
                table: "Clients");

            migrationBuilder.DropForeignKey(
                name: "FK_Clients_LicenseCities_LicenseCityId",
                schema: "triplea",
                table: "Clients");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierQuoteRequests_Clients_ClientId",
                schema: "triplea",
                table: "SupplierQuoteRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_Workflows_Clients_ClientId",
                schema: "triplea",
                table: "Workflows");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowStages_Workflows_WorkflowId",
                schema: "triplea",
                table: "WorkflowStages");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowSteps_Workflows_WorkflowId",
                schema: "triplea",
                table: "WorkflowSteps");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierQuotes_SuppliersOrContractors_SupplierId",
                schema: "triplea",
                table: "SupplierQuotes");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierQuotes_SupplierQuoteRequests_RequestId",
                schema: "triplea",
                table: "SupplierQuotes");

            migrationBuilder.DropTable(
                name: "AccountingNoteTemplates",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "AppMetaEntries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "AuditEntries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "BoqLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "BrickMaterials",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "CashFlowPlanItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "CertificateDeductions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "CertificateEvents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "CertificateLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "CertificatePaymentAllocations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ChangeOrderEvents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ChangeOrderLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ClientModelConfigurations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ContractorCertificateInvoices",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ContractPayments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "DocumentExpiryEvents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "EmployeeFiles",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "LandLicenseContracts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "LicenseCostCalculationSnapshots",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "LicenseCostItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "LicenseDetails",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "MaterialMovements",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "MaterialReservationPayments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "NotificationDismissals",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Notifications",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OfficeExpenses",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersExpenses",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersPayments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PartnerCurrentEntries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PartnerDistributionLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PartnerProjectMemberships",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PartnerSharePeriods",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4CrmFollowUps",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4CrmOfferLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4CrmOpportunityStageChanges",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4EtaDocumentTransitions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4EtaSubmissionReceipts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceCommitmentMovements",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceOpenItemAllocations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceRetentionMovements",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceRetentionTranches",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4GlJournalLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4GlPeriods",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrEngineerCapacities",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrHolidays",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrLeavePolicies",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrLeaveRequests",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrPayslipLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrTimesheetEntries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4NumberSequences",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAdvanceRefundSources",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAssets",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBankAccounts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBankStatementLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBudgetLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBudgets",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersCollectionPolicies",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeeCorrectionNotices",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeePlanComponents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeePlans",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeePlanVersions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundAccountLinks",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundExpenses",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundOpeningRecords",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFunds",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundTransfers",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersInstallmentPlans",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenanceCompletionItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersManagementFeeBridges",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMeetingAgendaItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMeetingAttendances",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersPeople",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersPeriodCloses",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersReceiptAllocations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersResolutionBallots",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersUnitOwnerships",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersVendorContracts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersVendorInvoices",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersVendors",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersWorkOrders",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalAnnouncements",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalAuditEntries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalClientRequests",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalDocuments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalGrants",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalIdempotencyRecords",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalMaintenanceRequests",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4PortalPaymentNotifications",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4SiteControlEvidence",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4SiteControlHistory",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4SiteEscalationOutbox",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PurchaseInvoiceItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "RetentionEvents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ServiceProviderPayments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteAttachments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteAuditLogs",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteNoteEvents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteProjectExpenses",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteStagePauses",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteWorkflowTemplateStages",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SnagReports",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SnagReportSignatures",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupervisionFeeAccruals",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupervisionFeeCollections",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupervisionFeeTermsHistory",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupplierPayments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupplierQuoteEvents",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupplierQuoteLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "TemplatePlaceholderMappings",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "TodoItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "TreasuryAccounts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WallDeductions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowAttachments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowHistory",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowMovements",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowTemplateSteps",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ProgressCertificates",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ChangeOrders",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "DocumentExpiries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "MaterialReservations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersChargeLines",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "TreasuryTransactions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PartnerDistributions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Partners",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4CrmOffers",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4EtaDocuments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceOpenItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceRetentions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4GlAccounts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4GlJournalEntries",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrWorkCalendars",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrPayslips",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAdvanceRefunds",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenanceCompletions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenanceChecklistItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersClaims",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersReceipts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersProxyGrants",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersResolutions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4SiteControlItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ServiceProviderAssignments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteDailyLogs",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteNotes",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ProfessionalLicenseContracts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteWorkflowTemplates",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Transactions",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupervisionItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Walls",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Authorities",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowTemplateStages",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ContractorAgreements",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersCharges",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersUnits",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Users",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4CrmOpportunities",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4FinanceCommitments",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4HrPayrollRuns",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMaintenancePlans",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersUnits",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersMeetings",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ServiceProviders",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "PurchaseInvoices",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupervisionContracts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "QuantityTakeoffs",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteProjectStages",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersFeePlans",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Employees",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersQuorumRules",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupervisionFeeItems",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "NewContracts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "OwnersAssociations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAssociations",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteProjects",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "ProfessionalSupervisionContracts",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SiteProjectTypes",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Engineers",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "LicenseActivities",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "LicenseCities",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Clients",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "Workflows",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowSteps",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowTemplates",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowStages",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "WorkflowTypes",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SuppliersOrContractors",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupplierQuoteRequests",
                schema: "triplea");

            migrationBuilder.DropTable(
                name: "SupplierQuotes",
                schema: "triplea");
        }
    }
}
