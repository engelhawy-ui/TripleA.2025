using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddContractEndDateAndEngineerObligations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Drop columns that are no longer needed
            migrationBuilder.DropColumn(
                name: "ContractEndCondition",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ContractorManagement",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "MaterialProcurement",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "QuantitySurveying",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "RedesignServices",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScheduleManagement",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeExteriorFinishes",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeInteriorFinishes",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "SupervisionOnExecution",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "SupplierManagement",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "TechnicalSupervision",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "SuspensionTerms",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "EngineerRoleDescription",
                table: "ProfessionalSupervisionContracts");

            // Add new columns
            migrationBuilder.AddColumn<bool>(
                name: "ScopeFinishingWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EngineerObligations",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ContractEndDate",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContractEndDate",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "EngineerObligations",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeFinishingWorks",
                table: "ProfessionalSupervisionContracts");

            // Add back old columns
            migrationBuilder.AddColumn<string>(
                name: "ContractEndCondition",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ContractorManagement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MaterialProcurement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "QuantitySurveying",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RedesignServices",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScheduleManagement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeExteriorFinishes",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeInteriorFinishes",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SupervisionOnExecution",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SupplierManagement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "TechnicalSupervision",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SuspensionTerms",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EngineerRoleDescription",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }
    }
}
