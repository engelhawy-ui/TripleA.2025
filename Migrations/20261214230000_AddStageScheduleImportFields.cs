using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddStageScheduleImportFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // استيراد الجدول الزمني (v02.15.02): كود مرحلة اختياري
            // لمطابقة إعادة الاستيراد دون تكرار، ونص السابقين كما
            // ورد في الملف. عمودان قابلان للفراغ — المراحل القديمة
            // لا تتأثر ولا تحتاج أي إدخال إضافي.
            migrationBuilder.AddColumn<string>(
                name: "StageCode",
                table: "SiteProjectStages",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PredecessorCodes",
                table: "SiteProjectStages",
                type: "TEXT",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StageCode",
                table: "SiteProjectStages");

            migrationBuilder.DropColumn(
                name: "PredecessorCodes",
                table: "SiteProjectStages");
        }
    }
}
