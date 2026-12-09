using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdateContractModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "WaterMeterFees",
                table: "LandLicenseContracts",
                newName: "LicenseType");

            migrationBuilder.RenameColumn(
                name: "SupervisionCertificateFees",
                table: "LandLicenseContracts",
                newName: "LicenseFee");

            migrationBuilder.RenameColumn(
                name: "LicenseFees",
                table: "LandLicenseContracts",
                newName: "LastModifiedDate");

            migrationBuilder.RenameColumn(
                name: "LicenseDurationMonths",
                table: "LandLicenseContracts",
                newName: "EngineerId");

            migrationBuilder.RenameColumn(
                name: "ExcavationPermitFees",
                table: "LandLicenseContracts",
                newName: "CreatedDate");

            migrationBuilder.AddColumn<int>(
                name: "ClientId",
                table: "SupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ContractDate",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedDate",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "EngineerId",
                table: "SupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "FeeAmount",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "FeeDescription",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FullContractText",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastModifiedDate",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "ClientId",
                table: "LandLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ContractDate",
                table: "LandLicenseContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "LicenseDescription",
                table: "LandLicenseContracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionContracts_ClientId",
                table: "SupervisionContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionContracts_EngineerId",
                table: "SupervisionContracts",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_LandLicenseContracts_ClientId",
                table: "LandLicenseContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_LandLicenseContracts_EngineerId",
                table: "LandLicenseContracts",
                column: "EngineerId");

            migrationBuilder.AddForeignKey(
                name: "FK_LandLicenseContracts_Clients_ClientId",
                table: "LandLicenseContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_LandLicenseContracts_Engineers_EngineerId",
                table: "LandLicenseContracts",
                column: "EngineerId",
                principalTable: "Engineers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionContracts_Clients_ClientId",
                table: "SupervisionContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionContracts_Engineers_EngineerId",
                table: "SupervisionContracts",
                column: "EngineerId",
                principalTable: "Engineers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LandLicenseContracts_Clients_ClientId",
                table: "LandLicenseContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_LandLicenseContracts_Engineers_EngineerId",
                table: "LandLicenseContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionContracts_Clients_ClientId",
                table: "SupervisionContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionContracts_Engineers_EngineerId",
                table: "SupervisionContracts");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionContracts_ClientId",
                table: "SupervisionContracts");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionContracts_EngineerId",
                table: "SupervisionContracts");

            migrationBuilder.DropIndex(
                name: "IX_LandLicenseContracts_ClientId",
                table: "LandLicenseContracts");

            migrationBuilder.DropIndex(
                name: "IX_LandLicenseContracts_EngineerId",
                table: "LandLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ContractDate",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "CreatedDate",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "EngineerId",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FeeAmount",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FeeDescription",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FullContractText",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "LastModifiedDate",
                table: "SupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "LandLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ContractDate",
                table: "LandLicenseContracts");

            migrationBuilder.DropColumn(
                name: "LicenseDescription",
                table: "LandLicenseContracts");

            migrationBuilder.RenameColumn(
                name: "LicenseType",
                table: "LandLicenseContracts",
                newName: "WaterMeterFees");

            migrationBuilder.RenameColumn(
                name: "LicenseFee",
                table: "LandLicenseContracts",
                newName: "SupervisionCertificateFees");

            migrationBuilder.RenameColumn(
                name: "LastModifiedDate",
                table: "LandLicenseContracts",
                newName: "LicenseFees");

            migrationBuilder.RenameColumn(
                name: "EngineerId",
                table: "LandLicenseContracts",
                newName: "LicenseDurationMonths");

            migrationBuilder.RenameColumn(
                name: "CreatedDate",
                table: "LandLicenseContracts",
                newName: "ExcavationPermitFees");
        }
    }
}
