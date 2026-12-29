using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddBalanceOverrunApprovals
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 8: جدول اعتمادات تجاوز الرصيد
            // المستقل الإلحاقي. إضافي فقط: لا صفوف قائمة
            // تُكتب ولا اعتماد رجعي يُخترع من نصوص تدقيق
            // سابقة — الجدول يبدأ فارغًا وأول اعتماد جديد
            // أول صف فيه. الرجوع يحذف الجدول باعتماداته،
            // فهو قرار واعٍ بنسخة احتياطية مجرّبة.
            migrationBuilder.CreateTable(
                name: "BalanceOverrunApprovals",
                columns: table => new
                {
                    Id = table.Column<System.Guid>(
                        type: "TEXT", nullable: false),
                    OccurredAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: false),
                    MovementLabel = table.Column<string>(
                        type: "TEXT", maxLength: 100,
                        nullable: false),
                    RelatedEntityType = table.Column<string>(
                        type: "TEXT", maxLength: 100,
                        nullable: true),
                    RelatedEntityId = table.Column<int>(
                        type: "INTEGER", nullable: true),
                    ApproverUsername = table.Column<string>(
                        type: "TEXT", maxLength: 200,
                        nullable: false),
                    ApproverRole = table.Column<string>(
                        type: "TEXT", maxLength: 50,
                        nullable: true),
                    ReasonCategory = table.Column<string>(
                        type: "TEXT", maxLength: 100,
                        nullable: false),
                    ReasonText = table.Column<string>(
                        type: "TEXT", maxLength: 1000,
                        nullable: false),
                    ChecksSummary = table.Column<string>(
                        type: "TEXT", maxLength: 2000,
                        nullable: false),
                    MaxOverrunAmount = table.Column<decimal>(
                        type: "TEXT", nullable: false),
                    MovementAmount = table.Column<decimal>(
                        type: "TEXT", nullable: false),
                    CorrelationId = table.Column<string>(
                        type: "TEXT", maxLength: 64,
                        nullable: false),
                    SyncId = table.Column<string>(
                        type: "TEXT", maxLength: 64,
                        nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_BalanceOverrunApprovals", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_OccurredAtUtc",
                table: "BalanceOverrunApprovals",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_Approver",
                table: "BalanceOverrunApprovals",
                column: "ApproverUsername");

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_Related",
                table: "BalanceOverrunApprovals",
                columns: new[]
                {
                    "RelatedEntityType", "RelatedEntityId"
                });

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_SyncId",
                table: "BalanceOverrunApprovals",
                column: "SyncId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BalanceOverrunApprovals");
        }
    }
}
