using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingFkIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // فهرس المفتاح الأجنبي الوحيد الذي لم ينشئه ترحيل
            // إنشاء جدوله: ContractorAgreements.StageId
            // (20261226170000 أنشأ الجدول بلا هذا الفهرس، بينما
            // النموذج يولّده باتفاقية EF). فهارس DocumentExpiries
            // وSupplierQuotes/Requests السبعة أنشأها ترحيل
            // 20261226150000 نفسه؛ إعادة إنشائها هنا كانت سبب
            // عطل «فهرس مكرر»، فلا تُعاد.
            migrationBuilder.CreateIndex(
                name: "IX_ContractorAgreements_StageId",
                table: "ContractorAgreements",
                column: "StageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ContractorAgreements_StageId",
                table: "ContractorAgreements");
        }
    }
}
