using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyFinancialRowVersion
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 4 — مرحلة أولى: عمود RowVersion
            // توكن تزامن للجداول المالية القديمة الخمسة.
            // إضافي فقط بقيمة افتراضية 0: الصفوف القائمة
            // تبدأ 0 كلها بلا إعادة كتابة جدول، وأول تعديل
            // يرفعها مركزيًا (RowVersionBump). بقية الجداول
            // القديمة (99) خارج هذه المرحلة عمدًا.
            // الرجوع حذف الأعمدة الخمسة؛ إصدار سابق يتجاهلها
            // ولا يكسر، لكن حماية التزامن تسقط عند الرجوع.
            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "Transactions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "TreasuryTransactions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "SupplierPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "OfficeExpenses",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "PurchaseInvoices",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "OfficeExpenses");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "PurchaseInvoices");
        }
    }
}
