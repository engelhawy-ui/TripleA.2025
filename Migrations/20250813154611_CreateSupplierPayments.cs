using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class CreateSupplierPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupplierPayments_Clients_CustomerId",
                table: "SupplierPayments");

            // حفظ قبل الإسقاط: أسماء الموظف/العميل النصية تُنقل
            // إلى الملاحظات بدل محوها من سجلات قائمة.
            migrationBuilder.Sql(@"
UPDATE Transactions
SET Notes = TRIM(COALESCE(Notes, '') ||
        ' [موظف مسجل قبل الترقية: ' || Employee || ']')
WHERE Employee IS NOT NULL AND TRIM(Employee) <> '';
UPDATE SupplierPayments
SET Notes = TRIM(COALESCE(Notes, '') ||
        CASE WHEN TRIM(COALESCE(CustomerName, '')) <> ''
             THEN ' [عميل مسجل قبل الترقية: ' || CustomerName || ']' ELSE '' END ||
        CASE WHEN TRIM(COALESCE(EmployeeName, '')) <> ''
             THEN ' [موظف مسجل قبل الترقية: ' || EmployeeName || ']' ELSE '' END)
WHERE TRIM(COALESCE(CustomerName, '')) <> ''
   OR TRIM(COALESCE(EmployeeName, '')) <> '';
");

            migrationBuilder.DropColumn(
                name: "Employee",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CustomerName",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "EmployeeName",
                table: "SupplierPayments");

            migrationBuilder.AlterColumn<string>(
                name: "Type",
                table: "Transactions",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ToAccount",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Operation",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Item",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FromAccount",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "Transactions",
                type: "decimal(18, 2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");

            migrationBuilder.AddColumn<int>(
                name: "EmployeeId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentCode",
                table: "Transactions",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<int>(
                name: "CustomerId",
                table: "SupplierPayments",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 1,
                columns: new[] { "EmployeeId", "PaymentCode" },
                values: new object[] { null, "" });

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 2,
                columns: new[] { "EmployeeId", "PaymentCode" },
                values: new object[] { null, "" });

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 3,
                columns: new[] { "EmployeeId", "PaymentCode" },
                values: new object[] { null, "" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_EmployeeId",
                table: "Transactions",
                column: "EmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierPayments_Clients_CustomerId",
                table: "SupplierPayments",
                column: "CustomerId",
                principalTable: "Clients",
                principalColumn: "ID");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Employees_EmployeeId",
                table: "Transactions",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupplierPayments_Clients_CustomerId",
                table: "SupplierPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Employees_EmployeeId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_EmployeeId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "EmployeeId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "PaymentCode",
                table: "Transactions");

            migrationBuilder.AlterColumn<string>(
                name: "Type",
                table: "Transactions",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "ToAccount",
                table: "Transactions",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "Operation",
                table: "Transactions",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "Item",
                table: "Transactions",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "FromAccount",
                table: "Transactions",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "Transactions",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18, 2)");

            migrationBuilder.AddColumn<string>(
                name: "Employee",
                table: "Transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "CustomerId",
                table: "SupplierPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerName",
                table: "SupplierPayments",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EmployeeName",
                table: "SupplierPayments",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 1,
                column: "Employee",
                value: "");

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 2,
                column: "Employee",
                value: "");

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 3,
                column: "Employee",
                value: "");

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierPayments_Clients_CustomerId",
                table: "SupplierPayments",
                column: "CustomerId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
