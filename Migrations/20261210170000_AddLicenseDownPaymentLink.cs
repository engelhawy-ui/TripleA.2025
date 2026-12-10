using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddLicenseDownPaymentLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ربط الدفعة الأولى لعقد الترخيص بمعاملتها في حسابات العميل/الخزينة —
            // عمود اختياري، العقود القائمة تبقى null (لا تسجيل تلقائي بأثر رجعي)
            migrationBuilder.AddColumn<int>(
                name: "DownPaymentTransactionId",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DownPaymentTransactionId",
                table: "ProfessionalLicenseContracts");
        }
    }
}
