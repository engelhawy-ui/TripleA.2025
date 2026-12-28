using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddLegacyFinancialRowVersion
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 4 — مرحلة أولى (PostgreSQL
            // الأساسية): عمود RowVersion bigint توكن تزامن
            // للجداول المالية القديمة الخمسة في مخطط
            // triplea. إضافي فقط بقيمة افتراضية 0 بلا إعادة
            // كتابة صفوف قائمة؛ الرفع مركزي من العميل
            // (RowVersionBump) وشرط WHERE يكشف التعارض.
            // لا trigger خادمي في هذه المرحلة: حماية من
            // كاتب خارج EF قرار منفصل لاحق.
            // الرجوع حذف الأعمدة الخمسة.
            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                schema: "triplea",
                table: "Transactions",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                schema: "triplea",
                table: "TreasuryTransactions",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                schema: "triplea",
                table: "SupplierPayments",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                schema: "triplea",
                table: "OfficeExpenses",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                schema: "triplea",
                table: "PurchaseInvoices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "triplea",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "triplea",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "triplea",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "triplea",
                table: "OfficeExpenses");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "triplea",
                table: "PurchaseInvoices");
        }
    }
}
