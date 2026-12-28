using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// خطة 4 — مهمتا 59/60 (اتحاد الملاك): نص محضر
    /// الاجتماع المنعقد، ورقم قرار تسلسلي داخل الاتحاد
    /// (صفر للقرارات السابقة على الترقيم)، وحد اعتماد
    /// صرف مضبوط بقرار الاتحاد على سياسته السارية
    /// (فارغ = غير مضبوط فلا حد مفترض).
    /// إضافي فقط: لا تعديل ولا حذف لأي عمود قائم.
    /// </summary>
    public partial class AddOwnersMinutesResolutionApprovalLimit
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MinutesText",
                table: "Plan4OwnersMeetings",
                type: "TEXT",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolutionNumber",
                table: "Plan4OwnersResolutions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "ApprovalLimitAmount",
                table: "Plan4OwnersCollectionPolicies",
                type: "TEXT",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersResolutions_Meeting_Number",
                table: "Plan4OwnersResolutions",
                columns: new[] { "MeetingId", "ResolutionNumber" },
                unique: true,
                filter: "ResolutionNumber > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Plan4OwnersResolutions_Meeting_Number",
                table: "Plan4OwnersResolutions");

            migrationBuilder.DropColumn(
                name: "MinutesText",
                table: "Plan4OwnersMeetings");

            migrationBuilder.DropColumn(
                name: "ResolutionNumber",
                table: "Plan4OwnersResolutions");

            migrationBuilder.DropColumn(
                name: "ApprovalLimitAmount",
                table: "Plan4OwnersCollectionPolicies");
        }
    }
}
