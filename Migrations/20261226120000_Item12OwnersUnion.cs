using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class Item12OwnersUnion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // مسار E — هجرة واحدة لبند 12 واتحاد الملاك:
            // جداول اتحاد مستقلة تمامًا (لا لمس حسابات قائمة)
            // + أعمدة نص/مراجعة/اعتماد/احتفاظ صوت على اليومية.
            // إضافية فقط: يوميات قائمة تبقى مسودات كما هي.
            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAtUtc", table: "SiteDailyLogs",
                type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ApprovedByUser", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "AudioDeleteAfterUtc", table: "SiteDailyLogs",
                type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "AudioDeletedAtUtc", table: "SiteDailyLogs",
                type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<bool>(
                name: "IsSelfApproval", table: "SiteDailyLogs",
                type: "INTEGER", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(
                name: "RawTranscript", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 20000, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc", table: "SiteDailyLogs",
                type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ReviewedByUser", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ReviewedTranscript", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 20000, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SelfApprovalReason", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 500, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SyncId", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 36, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "TranscribedAtUtc", table: "SiteDailyLogs",
                type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "TranscriptEngine", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "TranscriptModel", table: "SiteDailyLogs",
                type: "TEXT", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc", table: "SiteDailyLogs",
                type: "TEXT", nullable: true);

            migrationBuilder.CreateTable(
                name: "OwnersAssociations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    City = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    DefaultBasis = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersAssociations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OwnersCharges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    PeriodLabel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    TotalAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Basis = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    DueDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    IssuedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    IssuedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersCharges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersCharges_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersUnits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<int>(type: "INTEGER", nullable: false),
                    UnitCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Floor = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    AreaSqm = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Coefficient = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    OwnerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    OwnerPhone = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    SalePrice = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ParticipatesInCharges = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersUnits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersUnits_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersChargeLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ChargeId = table.Column<int>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<int>(type: "INTEGER", nullable: false),
                    WeightSnapshot = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    AreaSnapshot = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersChargeLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersChargeLines_OwnersCharges_ChargeId",
                        column: x => x.ChargeId,
                        principalTable: "OwnersCharges",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OwnersChargeLines_OwnersUnits_UnitId",
                        column: x => x.UnitId,
                        principalTable: "OwnersUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ChargeLineId = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Method = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RecordedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersPayments_OwnersChargeLines_ChargeLineId",
                        column: x => x.ChargeLineId,
                        principalTable: "OwnersChargeLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersCharges_AssociationId_DueDate",
                table: "OwnersCharges",
                columns: new[] { "AssociationId", "DueDate" });
            migrationBuilder.CreateIndex(
                name: "IX_OwnersUnits_AssociationId_UnitCode",
                table: "OwnersUnits",
                columns: new[] { "AssociationId", "UnitCode" },
                unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_OwnersChargeLines_ChargeId_UnitId",
                table: "OwnersChargeLines",
                columns: new[] { "ChargeId", "UnitId" },
                unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_OwnersChargeLines_UnitId",
                table: "OwnersChargeLines",
                column: "UnitId");
            migrationBuilder.CreateIndex(
                name: "IX_OwnersPayments_ChargeLineId_PaidAt",
                table: "OwnersPayments",
                columns: new[] { "ChargeLineId", "PaidAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "OwnersPayments");
            migrationBuilder.DropTable(name: "OwnersChargeLines");
            migrationBuilder.DropTable(name: "OwnersCharges");
            migrationBuilder.DropTable(name: "OwnersUnits");
            migrationBuilder.DropTable(name: "OwnersAssociations");

            foreach (string column in new[]
            {
                "ApprovedAtUtc", "ApprovedByUser", "AudioDeleteAfterUtc",
                "AudioDeletedAtUtc", "IsSelfApproval", "RawTranscript",
                "ReviewedAtUtc", "ReviewedByUser", "ReviewedTranscript",
                "SelfApprovalReason", "SyncId", "TranscribedAtUtc",
                "TranscriptEngine", "TranscriptModel", "UpdatedAtUtc"
            })
            {
                migrationBuilder.DropColumn(
                    name: column, table: "SiteDailyLogs");
            }
        }
    }
}
