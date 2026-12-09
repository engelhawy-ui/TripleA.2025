using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdateLicenseContractFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EngineerDetails",
                table: "ProfessionalLicenseContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ServiceArchitecturalDesign",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceBuildingLicense",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceDrawings",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceEMDesign",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceModifyDrawings",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceStructuralDesign",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EngineerDetails",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceArchitecturalDesign",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceBuildingLicense",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceDrawings",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceEMDesign",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceModifyDrawings",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ServiceStructuralDesign",
                table: "ProfessionalLicenseContracts");
        }
    }
}
