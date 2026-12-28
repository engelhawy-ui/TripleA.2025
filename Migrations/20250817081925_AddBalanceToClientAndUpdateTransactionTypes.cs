using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddBalanceToClientAndUpdateTransactionTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Type",
                table: "Transactions",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 50);

            migrationBuilder.AddColumn<string>(
                name: "PaymentStatus",
                table: "Transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PurchaseInvoiceId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Balance",
                table: "Clients",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.UpdateData(
                table: "Clients",
                keyColumn: "ID",
                keyValue: 1,
                column: "Balance",
                value: 0m);

            migrationBuilder.UpdateData(
                table: "Clients",
                keyColumn: "ID",
                keyValue: 2,
                column: "Balance",
                value: 0m);

            migrationBuilder.UpdateData(
                table: "Clients",
                keyColumn: "ID",
                keyValue: 3,
                column: "Balance",
                value: 0m);

            // نوع معاملات العينة وحدها يُضبط بمطابقتها حرفيًا؛
            // معاملة حقيقية بنفس الرقم لا يُعكس اتجاهها. باقي
            // المعاملات يحوّلها FixTransactionTypes لاحقًا من
            // نصها العربي كما هو.
            migrationBuilder.Sql(@"
UPDATE Transactions SET Type = 0
WHERE ID = 1 AND Item = 'دفعة أولى' AND Notes = 'دفعة مقدمة للعميل الأول';
UPDATE Transactions SET Type = 1
WHERE ID = 2 AND Item = 'مصروفات شراء' AND Notes = 'شراء مواد للعميل الأول';
UPDATE Transactions SET Type = 0
WHERE ID = 3 AND Item = 'دفعة ثانية' AND Notes = 'دفعة لخدمة العميل الثاني';
");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_PurchaseInvoiceId",
                table: "Transactions",
                column: "PurchaseInvoiceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_PurchaseInvoices_PurchaseInvoiceId",
                table: "Transactions",
                column: "PurchaseInvoiceId",
                principalTable: "PurchaseInvoices",
                principalColumn: "ID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_PurchaseInvoices_PurchaseInvoiceId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_PurchaseInvoiceId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "PaymentStatus",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "PurchaseInvoiceId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "Balance",
                table: "Clients");

            migrationBuilder.AlterColumn<string>(
                name: "Type",
                table: "Transactions",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 1,
                column: "Type",
                value: "واردات");

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 2,
                column: "Type",
                value: "مصروفات");

            migrationBuilder.UpdateData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 3,
                column: "Type",
                value: "واردات");
        }
    }
}
