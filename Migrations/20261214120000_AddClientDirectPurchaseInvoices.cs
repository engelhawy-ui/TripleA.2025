using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddClientDirectPurchaseInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // فواتير الشراء التي يدفعها العميل للمورد مباشرة:
            // القديم كله Office (0) ومعتمد (true) حتى لا يتغير سلوك أي
            // فاتورة قائمة، وباقي الحقول اختيارية بلا قيم مفترضة.
            migrationBuilder.AddColumn<decimal>(
                name: "AppliedFeePercentage",
                table: "PurchaseInvoices",
                type: "decimal(18, 4)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "PurchaseInvoices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsApproved",
                table: "PurchaseInvoices",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "Payer",
                table: "PurchaseInvoices",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SiteProjectId",
                table: "PurchaseInvoices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SupervisionContractId",
                table: "PurchaseInvoices",
                type: "INTEGER",
                nullable: true);

            // استحقاق نسبة فاتورة الدفع المباشر قد يرتبط بعقد دون مشروع
            // موقع محدد، فيصبح مشروع صف الاستحقاق اختياريًا. الصفوف
            // القائمة تحتفظ بقيمها كما هي.
            migrationBuilder.AlterColumn<int>(
                name: "SiteProjectId",
                table: "SupervisionFeeAccruals",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SiteProjectId",
                table: "PurchaseInvoices",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SupervisionContractId",
                table: "PurchaseInvoices",
                column: "SupervisionContractId");

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseInvoices_SiteProjects_SiteProjectId",
                table: "PurchaseInvoices",
                column: "SiteProjectId",
                principalTable: "SiteProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseInvoices_ProfessionalSupervisionContracts_SupervisionContractId",
                table: "PurchaseInvoices",
                column: "SupervisionContractId",
                principalTable: "ProfessionalSupervisionContracts",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseInvoices_SiteProjects_SiteProjectId",
                table: "PurchaseInvoices");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseInvoices_ProfessionalSupervisionContracts_SupervisionContractId",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_SiteProjectId",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_SupervisionContractId",
                table: "PurchaseInvoices");

            // تنبيه: إن وُجدت استحقاقات فواتير دفع مباشر بلا مشروع، فهذا
            // الرجوع يضع 0 مكان null وقد يرفضه قيد المفتاح الخارجي؛ عندها
            // يجب معالجة تلك الصفوف يدويًا قبل الرجوع بدل فقدها صامتًا.
            migrationBuilder.AlterColumn<int>(
                name: "SiteProjectId",
                table: "SupervisionFeeAccruals",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.DropColumn(
                name: "AppliedFeePercentage",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "IsApproved",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "Payer",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "SiteProjectId",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "SupervisionContractId",
                table: "PurchaseInvoices");
        }
    }
}
