using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyFinancialRowVersionPhase2
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // خطة 4 مهمة 46 — مرحلة ثانية: عمود RowVersion
            // توكن تزامن لسبعة جداول مالية قديمة تالية
            // (دفعات عقود، مستخلصات، اتفاقات مقاولين،
            // أوامر تغيير، دفعات مقدمي خدمة، دفعات حجز
            // خامة، موظفون). إضافي فقط بقيمة افتراضية 0:
            // الصفوف القائمة تبدأ 0 كلها بلا إعادة كتابة
            // جدول ولا تغيير أي مبلغ، وأول تعديل يرفعها
            // مركزيًا (RowVersionBump). بقية الجداول
            // القديمة (92) خارج هذه المرحلة عمدًا.
            // الرجوع حذف الأعمدة السبعة؛ إصدار سابق
            // يتجاهلها ولا يكسر، لكن حماية التزامن تسقط.
            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "ContractPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "ProgressCertificates",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "ContractorAgreements",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "ChangeOrders",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "ServiceProviderPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "MaterialReservationPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "Employees",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ContractPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ProgressCertificates");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ContractorAgreements");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ChangeOrders");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ServiceProviderPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "MaterialReservationPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Employees");
        }
    }
}
