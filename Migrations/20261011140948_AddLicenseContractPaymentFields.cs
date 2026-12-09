using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddLicenseContractPaymentFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DownPaymentAmount",
                table: "ProfessionalLicenseContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "DownPaymentDate",
                table: "ProfessionalLicenseContracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasDownPayment",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DownPaymentAmount",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "DownPaymentDate",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "HasDownPayment",
                table: "ProfessionalLicenseContracts");
        }
    }
}
