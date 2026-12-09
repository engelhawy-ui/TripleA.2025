using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddContractorAndSupervisionContractToSiteProject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ContractorId",
                table: "SiteProjects",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ContractorSupplierID",
                table: "SiteProjects",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SupervisionContractId",
                table: "SiteProjects",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ContractorSupplierID",
                table: "SiteProjects",
                column: "ContractorSupplierID");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_SupervisionContractId",
                table: "SiteProjects",
                column: "SupervisionContractId");

            migrationBuilder.AddForeignKey(
                name: "FK_SiteProjects_ProfessionalSupervisionContracts_SupervisionContractId",
                table: "SiteProjects",
                column: "SupervisionContractId",
                principalTable: "ProfessionalSupervisionContracts",
                principalColumn: "ID");

            migrationBuilder.AddForeignKey(
                name: "FK_SiteProjects_SuppliersOrContractors_ContractorSupplierID",
                table: "SiteProjects",
                column: "ContractorSupplierID",
                principalTable: "SuppliersOrContractors",
                principalColumn: "ID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SiteProjects_ProfessionalSupervisionContracts_SupervisionContractId",
                table: "SiteProjects");

            migrationBuilder.DropForeignKey(
                name: "FK_SiteProjects_SuppliersOrContractors_ContractorSupplierID",
                table: "SiteProjects");

            migrationBuilder.DropIndex(
                name: "IX_SiteProjects_ContractorSupplierID",
                table: "SiteProjects");

            migrationBuilder.DropIndex(
                name: "IX_SiteProjects_SupervisionContractId",
                table: "SiteProjects");

            migrationBuilder.DropColumn(
                name: "ContractorId",
                table: "SiteProjects");

            migrationBuilder.DropColumn(
                name: "ContractorSupplierID",
                table: "SiteProjects");

            migrationBuilder.DropColumn(
                name: "SupervisionContractId",
                table: "SiteProjects");
        }
    }
}
