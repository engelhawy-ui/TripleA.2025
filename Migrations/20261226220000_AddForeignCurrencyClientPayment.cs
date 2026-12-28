using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddForeignCurrencyClientPayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // دفع عميل بعملة أخرى: حقول أصلية صريحة (عملة ISO +
            // مبلغ أصلي + سعر صرف جنيه/وحدة يدخله المستخدم) على
            // حركة العميل ومرآة الخزينة معًا. كلها قابلة للNULL
            // بلا قيمة افتراضية: الحركات القائمة جنيه كما هي
            // (null = جنيه/قديمة)، وAmount يبقى المعادل بالجنيه
            // فلا يتغير أي رصيد أو إجمالي قائم. إضافة أعمدة فقط
            // — لا إعادة بناء جدول ولا مساس ببيانات.
            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRateToEgp",
                table: "Transactions",
                type: "decimal(18, 6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "Transactions",
                type: "decimal(18, 4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "Transactions",
                type: "TEXT",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRateToEgp",
                table: "TreasuryTransactions",
                type: "decimal(18, 6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "TreasuryTransactions",
                type: "decimal(18, 4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "TreasuryTransactions",
                type: "TEXT",
                maxLength: 3,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExchangeRateToEgp",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ExchangeRateToEgp",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "TreasuryTransactions");
        }
    }
}
