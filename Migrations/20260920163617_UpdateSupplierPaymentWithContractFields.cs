using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdateSupplierPaymentWithContractFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ContractId",
                table: "SupplierPayments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DeductedFromClient",
                table: "SupplierPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "OfficeFeeAmount",
                table: "SupplierPayments",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<double>(
                name: "OfficeFeePercentage",
                table: "SupplierPayments",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<int>(
                name: "SupervisionItemId",
                table: "SupplierPayments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_ContractId",
                table: "SupplierPayments",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_SupervisionItemId",
                table: "SupplierPayments",
                column: "SupervisionItemId");

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierPayments_NewContracts_ContractId",
                table: "SupplierPayments",
                column: "ContractId",
                principalTable: "NewContracts",
                principalColumn: "ID");

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierPayments_SupervisionItems_SupervisionItemId",
                table: "SupplierPayments",
                column: "SupervisionItemId",
                principalTable: "SupervisionItems",
                principalColumn: "ID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupplierPayments_NewContracts_ContractId",
                table: "SupplierPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierPayments_SupervisionItems_SupervisionItemId",
                table: "SupplierPayments");

            migrationBuilder.DropIndex(
                name: "IX_SupplierPayments_ContractId",
                table: "SupplierPayments");

            migrationBuilder.DropIndex(
                name: "IX_SupplierPayments_SupervisionItemId",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "ContractId",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "DeductedFromClient",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "OfficeFeeAmount",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "OfficeFeePercentage",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "SupervisionItemId",
                table: "SupplierPayments");
        }
    }
}
