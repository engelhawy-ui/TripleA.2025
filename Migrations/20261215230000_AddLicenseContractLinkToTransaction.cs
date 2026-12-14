using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddLicenseContractLinkToTransaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ربط وارد عميل بعقد ترخيص مفتوح (بند 18): رقم ربط فقط
            // بلا مفتاح أجنبي (كنموذج ربط المهام) فحذف العقد لا يحذف
            // الحركة ولا يُمنع بسببها، وnull للصفوف القائمة كما هي.
            // الربط لا يحدث إلا باقتراح عند الإدخال وتأكيد المستخدم.
            migrationBuilder.AddColumn<int>(
                name: "ProfessionalLicenseContractId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ProfessionalLicenseContractId",
                table: "Transactions",
                column: "ProfessionalLicenseContractId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_ProfessionalLicenseContractId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ProfessionalLicenseContractId",
                table: "Transactions");
        }
    }
}
