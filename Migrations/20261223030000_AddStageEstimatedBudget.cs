using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddStageEstimatedBudget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // الميزانية التقديرية لكل مرحلة (بند 3): عمود اختياري
            // جديد فقط، فارغ للمراحل القائمة — لا قيمة مخترعة ولا
            // مساس بأي مصروف أو حساب قائم.
            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedBudget",
                table: "SiteProjectStages",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EstimatedBudget",
                table: "SiteProjectStages");
        }
    }
}
