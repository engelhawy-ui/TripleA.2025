using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddProfessionalContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProfessionalSupervisionContractID",
                table: "SupervisionItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProfessionalLicenseContracts",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContractDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ContractNumber = table.Column<string>(type: "TEXT", nullable: false),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: false),
                    OfficeName = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeAddress = table.Column<string>(type: "TEXT", nullable: false),
                    OfficePhone = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeTaxNumber = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeLicenseNumber = table.Column<string>(type: "TEXT", nullable: false),
                    EngineerId = table.Column<int>(type: "INTEGER", nullable: false),
                    EngineerPhone = table.Column<string>(type: "TEXT", nullable: false),
                    EngineerTaxId = table.Column<string>(type: "TEXT", nullable: false),
                    EngineerLicenseNumber = table.Column<string>(type: "TEXT", nullable: false),
                    PlotNumber = table.Column<string>(type: "TEXT", nullable: false),
                    PlotArea = table.Column<string>(type: "TEXT", nullable: false),
                    PlotLocation = table.Column<string>(type: "TEXT", nullable: false),
                    PlotDistrict = table.Column<string>(type: "TEXT", nullable: false),
                    PlotNeighborhood = table.Column<string>(type: "TEXT", nullable: false),
                    ServiceType = table.Column<string>(type: "TEXT", nullable: false),
                    ServiceDescription = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeResponsibilities = table.Column<string>(type: "TEXT", nullable: false),
                    ClientResponsibilities = table.Column<string>(type: "TEXT", nullable: false),
                    TotalFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", nullable: false),
                    PaymentSchedule = table.Column<string>(type: "TEXT", nullable: false),
                    EstimatedDurationDays = table.Column<int>(type: "INTEGER", nullable: false),
                    StartDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EndDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfessionalLicenseContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ProfessionalLicenseContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProfessionalLicenseContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProfessionalSupervisionContracts",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContractDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ContractNumber = table.Column<string>(type: "TEXT", nullable: false),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: false),
                    OfficeName = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeAddress = table.Column<string>(type: "TEXT", nullable: false),
                    OfficePhone = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeTaxNumber = table.Column<string>(type: "TEXT", nullable: false),
                    OfficeLicenseNumber = table.Column<string>(type: "TEXT", nullable: false),
                    EngineerId = table.Column<int>(type: "INTEGER", nullable: false),
                    EngineerPhone = table.Column<string>(type: "TEXT", nullable: false),
                    EngineerTaxId = table.Column<string>(type: "TEXT", nullable: false),
                    EngineerLicenseNumber = table.Column<string>(type: "TEXT", nullable: false),
                    PlotNumber = table.Column<string>(type: "TEXT", nullable: false),
                    PlotArea = table.Column<string>(type: "TEXT", nullable: false),
                    PlotLocation = table.Column<string>(type: "TEXT", nullable: false),
                    PlotDistrict = table.Column<string>(type: "TEXT", nullable: false),
                    PlotNeighborhood = table.Column<string>(type: "TEXT", nullable: false),
                    BuildingLicenseNumber = table.Column<string>(type: "TEXT", nullable: false),
                    SupervisionOnExecution = table.Column<bool>(type: "INTEGER", nullable: false),
                    ContractorManagement = table.Column<bool>(type: "INTEGER", nullable: false),
                    MaterialProcurement = table.Column<bool>(type: "INTEGER", nullable: false),
                    RedesignServices = table.Column<bool>(type: "INTEGER", nullable: false),
                    QuantitySurveying = table.Column<bool>(type: "INTEGER", nullable: false),
                    ScheduleManagement = table.Column<bool>(type: "INTEGER", nullable: false),
                    TechnicalSupervision = table.Column<bool>(type: "INTEGER", nullable: false),
                    SupplierManagement = table.Column<bool>(type: "INTEGER", nullable: false),
                    EngineerRoleDescription = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerObligations = table.Column<string>(type: "TEXT", nullable: false),
                    TotalFees = table.Column<decimal>(type: "TEXT", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", nullable: false),
                    PaymentSchedule = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfessionalSupervisionContracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ProfessionalSupervisionContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProfessionalSupervisionContracts_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionItems_ProfessionalSupervisionContractID",
                table: "SupervisionItems",
                column: "ProfessionalSupervisionContractID");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalLicenseContracts_ClientId",
                table: "ProfessionalLicenseContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalLicenseContracts_EngineerId",
                table: "ProfessionalLicenseContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalSupervisionContracts_ClientId",
                table: "ProfessionalSupervisionContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfessionalSupervisionContracts_EngineerId",
                table: "ProfessionalSupervisionContracts",
                column: "EngineerId");

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionItems_ProfessionalSupervisionContracts_ProfessionalSupervisionContractID",
                table: "SupervisionItems",
                column: "ProfessionalSupervisionContractID",
                principalTable: "ProfessionalSupervisionContracts",
                principalColumn: "ID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionItems_ProfessionalSupervisionContracts_ProfessionalSupervisionContractID",
                table: "SupervisionItems");

            migrationBuilder.DropTable(
                name: "ProfessionalLicenseContracts");

            migrationBuilder.DropTable(
                name: "ProfessionalSupervisionContracts");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionItems_ProfessionalSupervisionContractID",
                table: "SupervisionItems");

            migrationBuilder.DropColumn(
                name: "ProfessionalSupervisionContractID",
                table: "SupervisionItems");
        }
    }
}
