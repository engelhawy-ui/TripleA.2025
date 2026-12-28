using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// خطة 4 — مهام 54/55/56: جداول إضافية فقط لأشخاص
    /// وملكية مؤرخة بسند، وافتتاحي صناديق بمحضر وربطها
    /// بحساباتها، وخطط رسوم بمكونات وإصدارات بسند قرار
    /// وإشعارات تصحيح مرقّمة. لا تعديل ولا حذف لأي جدول
    /// قائم، والتحويل بين الصناديق يبقى حركة داخلية لا
    /// إيرادًا بلا أي جدول دخل جديد.
    /// </summary>
    public partial class AddOwnersPeopleFundsFeePlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Plan4OwnersPeople",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FullName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Phone = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IdentityReference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersPeople", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersUnitOwnerships",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    PersonId = table.Column<long>(type: "INTEGER", nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    SharePercent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    FromDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    DocumentType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    DocumentReference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersUnitOwnerships", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersUnitOwnerships_Dates", "ToDate IS NULL OR ToDate >= FromDate");
                    table.CheckConstraint("CK_Plan4OwnersUnitOwnerships_Share", "(Role NOT IN (0, 1) OR SharePercent IS NOT NULL) AND (SharePercent IS NULL OR (CAST(SharePercent AS NUMERIC) > 0 AND CAST(SharePercent AS NUMERIC) <= 100))");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundOpeningRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    OpeningDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    MinutesReference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    MinutesDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RecordedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SupersedesRecordId = table.Column<long>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundOpeningRecords", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundOpeningRecords_Restricted", "FundKind = 1 OR CAST(Amount AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFundAccountLinks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    BankAccountId = table.Column<long>(type: "INTEGER", nullable: false),
                    IsPrimary = table.Column<bool>(type: "INTEGER", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFundAccountLinks", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFundAccountLinks_Dates", "ToDate IS NULL OR ToDate >= FromDate");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeePlans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Frequency = table.Column<int>(type: "INTEGER", nullable: false),
                    Basis = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeePlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeePlanVersions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FeePlanId = table.Column<long>(type: "INTEGER", nullable: false),
                    VersionNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ResolutionId = table.Column<long>(type: "INTEGER", nullable: true),
                    ResolutionReference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApprovedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeePlanVersions", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFeePlanVersions_NumberDates", "VersionNumber >= 1 AND (EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom)");
                    table.CheckConstraint("CK_Plan4OwnersFeePlanVersions_Resolution", "Status = 0 OR ((ResolutionId IS NOT NULL OR ResolutionReference IS NOT NULL) AND ApprovedBy IS NOT NULL AND ApprovedOn IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeePlanComponents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FeePlanVersionId = table.Column<long>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    AmountPerPeriod = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeePlanComponents", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFeePlanComponents_Amount", "CAST(AmountPerPeriod AS NUMERIC) > 0 AND SortOrder >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersFeeCorrectionNotices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    NoticeNumber = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    NoticeDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    FeePlanVersionId = table.Column<long>(type: "INTEGER", nullable: true),
                    ClaimRowId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    CorrectedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    IssuedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AppliedClaimRowId = table.Column<long>(type: "INTEGER", nullable: true),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersFeeCorrectionNotices", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersFeeCorrectionNotices_Amounts", "CAST(OriginalAmount AS NUMERIC) >= 0 AND CAST(CorrectedAmount AS NUMERIC) >= 0 AND CAST(CorrectedAmount AS NUMERIC) <> CAST(OriginalAmount AS NUMERIC)");
                    table.CheckConstraint("CK_Plan4OwnersFeeCorrectionNotices_Cancel", "Status <> 2 OR CancelReason IS NOT NULL");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersPeople_Association_Name",
                table: "Plan4OwnersPeople",
                columns: new[] { "AssociationId", "FullName" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersPeople_Association_Active",
                table: "Plan4OwnersPeople",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnitOwnerships_Unit_From",
                table: "Plan4OwnersUnitOwnerships",
                columns: new[] { "UnitId", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnitOwnerships_Person_From",
                table: "Plan4OwnersUnitOwnerships",
                columns: new[] { "PersonId", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersUnitOwnerships_Unit_Role_Open",
                table: "Plan4OwnersUnitOwnerships",
                columns: new[] { "UnitId", "Role" },
                filter: "ToDate IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundOpeningRecords_Fund_Date",
                table: "Plan4OwnersFundOpeningRecords",
                columns: new[] { "AssociationId", "FundKind", "OpeningDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundOpeningRecords_Root",
                table: "Plan4OwnersFundOpeningRecords",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true,
                filter: "SupersedesRecordId IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundOpeningRecords_Supersedes",
                table: "Plan4OwnersFundOpeningRecords",
                column: "SupersedesRecordId",
                unique: true,
                filter: "SupersedesRecordId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundAccountLinks_PrimaryOpen",
                table: "Plan4OwnersFundAccountLinks",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true,
                filter: "IsPrimary = 1 AND ToDate IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFundAccountLinks_Account",
                table: "Plan4OwnersFundAccountLinks",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeePlans_Association_Active",
                table: "Plan4OwnersFeePlans",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFeePlanVersions_Plan_Number",
                table: "Plan4OwnersFeePlanVersions",
                columns: new[] { "FeePlanId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeePlanVersions_Status_From",
                table: "Plan4OwnersFeePlanVersions",
                columns: new[] { "AssociationId", "Status", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeePlanComponents_Version_Sort",
                table: "Plan4OwnersFeePlanComponents",
                columns: new[] { "FeePlanVersionId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFeePlanComponents_Version_Title_Fund",
                table: "Plan4OwnersFeePlanComponents",
                columns: new[] { "FeePlanVersionId", "Title", "FundKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFeeCorrectionNotices_Number",
                table: "Plan4OwnersFeeCorrectionNotices",
                columns: new[] { "AssociationId", "NoticeNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersFeeCorrectionNotices_Claim_Status",
                table: "Plan4OwnersFeeCorrectionNotices",
                columns: new[] { "ClaimRowId", "Status" });

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Plan4OwnersFeeCorrectionNotices");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeePlanComponents");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeePlanVersions");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFeePlans");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundAccountLinks");

            migrationBuilder.DropTable(
                name: "Plan4OwnersFundOpeningRecords");

            migrationBuilder.DropTable(
                name: "Plan4OwnersUnitOwnerships");

            migrationBuilder.DropTable(
                name: "Plan4OwnersPeople");

        }
    }
}
