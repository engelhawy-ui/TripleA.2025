using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddContractorBoqCertificates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // مستخلصات مقاولين BOQ (بند 8): جداول جديدة فقط،
            // لا تعديل جداول قائمة ولا بذر. فاتورة المستخلص
            // وإشعارها الدائن بقيد فريد (مستخلص + نوع) حتى
            // لا يتضاعف الالتزام، وحذف مرتبط مقيد.
            migrationBuilder.CreateTable(
                name: "ContractorAgreements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AdvanceAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    AdvanceRecoveryPercentage = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    PaidBy = table.Column<int>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    RetentionCapAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    RetentionPercentage = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SupplierOrContractorId = table.Column<int>(type: "INTEGER", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    TermsText = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorAgreements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContractorAgreements_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractorAgreements_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorAgreements_ProjectId_SupplierOrContractorId",
                table: "ContractorAgreements",
                columns: new[] { "ProjectId", "SupplierOrContractorId" });

            migrationBuilder.CreateTable(
                name: "BoqLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AgreementId = table.Column<int>(type: "INTEGER", nullable: false),
                    ChangeOrderId = table.Column<int>(type: "INTEGER", nullable: true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ContractQuantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    PriceSource = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceKind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BoqLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BoqLines_ContractorAgreements_AgreementId",
                        column: x => x.AgreementId,
                        principalTable: "ContractorAgreements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BoqLines_AgreementId_SortOrder",
                table: "BoqLines",
                columns: new[] { "AgreementId", "SortOrder" });

            migrationBuilder.CreateTable(
                name: "ProgressCertificates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AdvanceRecoveryAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    AgreementId = table.Column<int>(type: "INTEGER", nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ApprovedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ApprovedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CumulativeGrossAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    DeductionsAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    GrossPeriodAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    IsFinal = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsSelfApproval = table.Column<bool>(type: "INTEGER", nullable: false),
                    MeasurementDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    NetPayableAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    PeriodFrom = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PeriodTo = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PreviousCertificateId = table.Column<int>(type: "INTEGER", nullable: true),
                    RetentionAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    ReversalReason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    ReversedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ReversedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ReversedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    SelfApprovalReason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressCertificates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProgressCertificates_ContractorAgreements_AgreementId",
                        column: x => x.AgreementId,
                        principalTable: "ContractorAgreements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProgressCertificates_AgreementId_Number",
                table: "ProgressCertificates",
                columns: new[] { "AgreementId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_ProgressCertificates_AgreementId_State",
                table: "ProgressCertificates",
                columns: new[] { "AgreementId", "State" });

            migrationBuilder.CreateTable(
                name: "CertificateLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BoqLineId = table.Column<int>(type: "INTEGER", nullable: false),
                    CertificateId = table.Column<int>(type: "INTEGER", nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ContractQuantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    CumulativeAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    CumulativeQuantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    PeriodAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    PeriodQuantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    PreviousAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    PreviousQuantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateLines_ProgressCertificates_CertificateId",
                        column: x => x.CertificateId,
                        principalTable: "ProgressCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CertificateLines_CertificateId_SortOrder",
                table: "CertificateLines",
                columns: new[] { "CertificateId", "SortOrder" });

            migrationBuilder.CreateTable(
                name: "CertificateDeductions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    CertificateId = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    DocumentReference = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateDeductions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateDeductions_ProgressCertificates_CertificateId",
                        column: x => x.CertificateId,
                        principalTable: "ProgressCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CertificateDeductions_CertificateId",
                table: "CertificateDeductions",
                column: "CertificateId");

            migrationBuilder.CreateTable(
                name: "ContractorCertificateInvoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AgreementId = table.Column<int>(type: "INTEGER", nullable: false),
                    CertificateId = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    DocumentNumber = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    GrossAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    IssueDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OriginalInvoiceId = table.Column<int>(type: "INTEGER", nullable: true),
                    PaidBy = table.Column<int>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    SupplierOrContractorId = table.Column<int>(type: "INTEGER", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorCertificateInvoices", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorCertificateInvoices_CertificateId_Kind",
                table: "ContractorCertificateInvoices",
                columns: new[] { "CertificateId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContractorCertificateInvoices_AgreementId_Kind",
                table: "ContractorCertificateInvoices",
                columns: new[] { "AgreementId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorCertificateInvoices_SupplierOrContractorId",
                table: "ContractorCertificateInvoices",
                column: "SupplierOrContractorId");

            migrationBuilder.CreateTable(
                name: "RetentionEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    AgreementId = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    CertificateId = table.Column<int>(type: "INTEGER", nullable: true),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetentionEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RetentionEvents_AgreementId_OccurredAtUtc",
                table: "RetentionEvents",
                columns: new[] { "AgreementId", "OccurredAtUtc" });

            migrationBuilder.CreateTable(
                name: "CertificateEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    AgreementId = table.Column<int>(type: "INTEGER", nullable: false),
                    CertificateId = table.Column<int>(type: "INTEGER", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    IsSelfApproval = table.Column<bool>(type: "INTEGER", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateEvents_ProgressCertificates_CertificateId",
                        column: x => x.CertificateId,
                        principalTable: "ProgressCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CertificateEvents_CertificateId_OccurredAtUtc",
                table: "CertificateEvents",
                columns: new[] { "CertificateId", "OccurredAtUtc" });

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CertificateEvents");

            migrationBuilder.DropTable(
                name: "RetentionEvents");

            migrationBuilder.DropTable(
                name: "ContractorCertificateInvoices");

            migrationBuilder.DropTable(
                name: "CertificateDeductions");

            migrationBuilder.DropTable(
                name: "CertificateLines");

            migrationBuilder.DropTable(
                name: "ProgressCertificates");

            migrationBuilder.DropTable(
                name: "BoqLines");

            migrationBuilder.DropTable(
                name: "ContractorAgreements");

        }
    }
}
