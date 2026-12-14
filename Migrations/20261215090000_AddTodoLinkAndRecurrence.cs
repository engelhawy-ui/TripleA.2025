using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddTodoLinkAndRecurrence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ربط المهمة اختياريًا بعميل/مشروع وتكرارها (بند 17):
            // أرقام ربط فقط بلا مفاتيح أجنبية (كنموذج الإشعارات)
            // فحذف عميل/مشروع لا يحذف مهامه ولا يُمنع بسببه،
            // والتكرار 0 = بدون تكرار فالصفوف القائمة كما هي.
            migrationBuilder.AddColumn<int>(
                name: "ClientId",
                table: "TodoItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SiteProjectId",
                table: "TodoItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Recurrence",
                table: "TodoItems",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceSourceId",
                table: "TodoItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_ClientId",
                table: "TodoItems",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_SiteProjectId",
                table: "TodoItems",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_RecurrenceSourceId",
                table: "TodoItems",
                column: "RecurrenceSourceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TodoItems_ClientId",
                table: "TodoItems");

            migrationBuilder.DropIndex(
                name: "IX_TodoItems_SiteProjectId",
                table: "TodoItems");

            migrationBuilder.DropIndex(
                name: "IX_TodoItems_RecurrenceSourceId",
                table: "TodoItems");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "TodoItems");

            migrationBuilder.DropColumn(
                name: "SiteProjectId",
                table: "TodoItems");

            migrationBuilder.DropColumn(
                name: "Recurrence",
                table: "TodoItems");

            migrationBuilder.DropColumn(
                name: "RecurrenceSourceId",
                table: "TodoItems");
        }
    }
}
