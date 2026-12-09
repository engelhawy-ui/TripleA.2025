using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdateSupervisionContractFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BuildingModel",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "FeesPercentage",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "FeesType",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BuildingModel",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FeesPercentage",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FeesType",
                table: "ProfessionalSupervisionContracts");
        }
    }
}
