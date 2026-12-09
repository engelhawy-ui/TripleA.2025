using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncFieldsToCoreModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "TreasuryTransactions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "TreasuryTransactions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "SupplierPayments",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "SupplierPayments",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "PurchaseInvoices",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "PurchaseInvoices",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "OfficeExpenses",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "OfficeExpenses",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "NewContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "NewContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "Employees",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "Employees",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "Clients",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "Clients",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // تحديث البيانات الموجودة لتوليد SyncId و UpdatedAtUtc
            migrationBuilder.Sql("UPDATE TreasuryTransactions SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE Transactions SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE SupplierPayments SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE PurchaseInvoices SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE OfficeExpenses SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE NewContracts SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE Employees SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
            migrationBuilder.Sql("UPDATE Clients SET SyncId = lower(hex(randomblob(16))), UpdatedAtUtc = datetime('now')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "OfficeExpenses");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "OfficeExpenses");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "NewContracts");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "NewContracts");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "Clients");
        }
    }
}
