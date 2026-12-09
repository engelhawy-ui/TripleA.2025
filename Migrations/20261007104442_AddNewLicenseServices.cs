using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddNewLicenseServices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OtherService",
                table: "ProfessionalLicenseContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ServiceCivilProtection",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceElectricityMeter",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceInsuranceCoverage",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceOperationLicense",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceReconciliation",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceSupervisionCertificate",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceWaterMeter",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OtherService",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceCivilProtection",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceElectricityMeter",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceInsuranceCoverage",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceOperationLicense",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceReconciliation",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceSupervisionCertificate",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceWaterMeter",
                table: "ProfessionalLicenseContracts");
        }
    }
}
