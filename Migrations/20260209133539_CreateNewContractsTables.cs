using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class CreateNewContractsTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NewContracts",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContractType = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: false),
                    EngineerId = table.Column<int>(type: "INTEGER", nullable: false),
                    ContractDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ContractNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    OfficeAddress = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    TaxCardNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    TotalCost = table.Column<decimal>(type: "TEXT", nullable: false),
                    TotalFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    GrandTotal = table.Column<decimal>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NewContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_NewContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NewContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LandLicenseContracts",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    LicenseDurationMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    LicenseFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    ExcavationPermitFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    WaterMeterFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    SupervisionCertificateFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    ReceivedDocuments = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    AgreementTerms = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LandLicenseContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_LandLicenseContracts_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalTable: "NewContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionContracts",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    FeeType = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_SupervisionContracts_NewContracts_ContractId",
                        column: x => x.ContractId,
                        principalTable: "NewContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionItems",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupervisionContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ExpectedCost = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    FeeType = table.Column<int>(type: "INTEGER", nullable: false),
                    FixedFeeAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    FeePercentage = table.Column<double>(type: "REAL", nullable: false),
                    CalculatedFee = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionItems", x => x.ID);
                    table.ForeignKey(
                        name: "FK_SupervisionItems_SupervisionContracts_SupervisionContractId",
                        column: x => x.SupervisionContractId,
                        principalTable: "SupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LandLicenseContracts_ContractId",
                table: "LandLicenseContracts",
                column: "ContractId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NewContracts_ClientId",
                table: "NewContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_NewContracts_EngineerId",
                table: "NewContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionContracts_ContractId",
                table: "SupervisionContracts",
                column: "ContractId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionItems_SupervisionContractId_Order",
                table: "SupervisionItems",
                columns: new[] { "SupervisionContractId", "Order" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LandLicenseContracts");

            migrationBuilder.DropTable(
                name: "SupervisionItems");

            migrationBuilder.DropTable(
                name: "SupervisionContracts");

            migrationBuilder.DropTable(
                name: "NewContracts");
        }
    }
}
