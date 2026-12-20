using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationDismissals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // إخفاء سبب إشعار مبلغ تلقائي محذوف بنفس مبلغه
            // حتى يتغيّر المبلغ أو يزول السبب: جدول جديد فقط،
            // بلا مساس بأي إشعار أو بيان مالي قائم.
            migrationBuilder.CreateTable(
                name: "NotificationDismissals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    RelatedEntityId = table.Column<int>(type: "INTEGER", nullable: true),
                    RelatedEntityType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    DismissedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationDismissals", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationDismissals_Type_RelatedEntityId_RelatedEntityType",
                table: "NotificationDismissals",
                columns: new[] { "Type", "RelatedEntityId", "RelatedEntityType" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NotificationDismissals");
        }
    }
}
