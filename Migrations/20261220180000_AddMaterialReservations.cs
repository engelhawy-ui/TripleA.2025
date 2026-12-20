using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddMaterialReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // حجوزات خامات ومخزون موقع: جداول جديدة فقط، بلا مساس
            // بأي حساب أو مصروف قائم. الأتعاب عند التنفيذ فقط.
            migrationBuilder.CreateTable(
                name: "MaterialReservations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SiteProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    SupplierId = table.Column<int>(type: "INTEGER", nullable: false),
                    MaterialName = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ReservedQuantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    FeeItemId = table.Column<int>(type: "INTEGER", nullable: true),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    IsClosed = table.Column<bool>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialReservations", x => x.Id);
                    table.ForeignKey("FK_MaterialReservations_SiteProjects_SiteProjectId",
                        x => x.SiteProjectId, "SiteProjects", "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("FK_MaterialReservations_SuppliersOrContractors_SupplierId",
                        x => x.SupplierId, "SuppliersOrContractors", "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("FK_MaterialReservations_SupervisionFeeItems_FeeItemId",
                        x => x.FeeItemId, "SupervisionFeeItems", "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MaterialReservationPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MaterialReservationId = table.Column<int>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Payer = table.Column<int>(type: "INTEGER", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    ClientOperationId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialReservationPayments", x => x.Id);
                    table.ForeignKey("FK_MaterialReservationPayments_MaterialReservations_MaterialReservationId",
                        x => x.MaterialReservationId, "MaterialReservations", "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MaterialMovements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MaterialReservationId = table.Column<int>(type: "INTEGER", nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    SiteProjectExpenseId = table.Column<int>(type: "INTEGER", nullable: true),
                    ReceiptPhotoPath = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    ClientOperationId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialMovements", x => x.Id);
                    table.ForeignKey("FK_MaterialMovements_MaterialReservations_MaterialReservationId",
                        x => x.MaterialReservationId, "MaterialReservations", "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("FK_MaterialMovements_SiteProjectStages_StageId",
                        x => x.StageId, "SiteProjectStages", "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex("IX_MaterialReservations_SiteProjectId_SupplierId",
                "MaterialReservations", new[] { "SiteProjectId", "SupplierId" });
            migrationBuilder.CreateIndex("IX_MaterialReservations_FeeItemId",
                "MaterialReservations", "FeeItemId");
            migrationBuilder.CreateIndex("IX_MaterialReservations_SupplierId",
                "MaterialReservations", "SupplierId");
            migrationBuilder.CreateIndex("IX_MaterialReservationPayments_MaterialReservationId",
                "MaterialReservationPayments", "MaterialReservationId");
            migrationBuilder.CreateIndex("IX_MaterialReservationPayments_ClientOperationId",
                "MaterialReservationPayments", "ClientOperationId", unique: true,
                filter: "\"ClientOperationId\" IS NOT NULL");
            migrationBuilder.CreateIndex("IX_MaterialMovements_MaterialReservationId_Type",
                "MaterialMovements", new[] { "MaterialReservationId", "Type" });
            migrationBuilder.CreateIndex("IX_MaterialMovements_StageId",
                "MaterialMovements", "StageId");
            migrationBuilder.CreateIndex("IX_MaterialMovements_ClientOperationId",
                "MaterialMovements", "ClientOperationId", unique: true,
                filter: "\"ClientOperationId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable("MaterialMovements");
            migrationBuilder.DropTable("MaterialReservationPayments");
            migrationBuilder.DropTable("MaterialReservations");
        }
    }
}
