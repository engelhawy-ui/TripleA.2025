using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddBalanceOverrunApprovals
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 8 (PostgreSQL الأساسية، مخطط
            // triplea): مرآة ترحيل SQLite نفسه — جدول
            // اعتمادات تجاوز الرصيد المستقل الإلحاقي،
            // إضافي فقط يبدأ فارغًا بلا اعتماد رجعي مخترع.
            // المبالغ numeric(18,4) باتفاقية النموذج.
            migrationBuilder.CreateTable(
                name: "BalanceOverrunApprovals",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<System.Guid>(
                        type: "uuid", nullable: false),
                    OccurredAtUtc = table.Column<System.DateTime>(
                        type: "timestamp without time zone",
                        nullable: false),
                    MovementLabel = table.Column<string>(
                        type: "character varying(100)",
                        maxLength: 100, nullable: false),
                    RelatedEntityType = table.Column<string>(
                        type: "character varying(100)",
                        maxLength: 100, nullable: true),
                    RelatedEntityId = table.Column<int>(
                        type: "integer", nullable: true),
                    ApproverUsername = table.Column<string>(
                        type: "character varying(200)",
                        maxLength: 200, nullable: false),
                    ApproverRole = table.Column<string>(
                        type: "character varying(50)",
                        maxLength: 50, nullable: true),
                    ReasonCategory = table.Column<string>(
                        type: "character varying(100)",
                        maxLength: 100, nullable: false),
                    ReasonText = table.Column<string>(
                        type: "character varying(1000)",
                        maxLength: 1000, nullable: false),
                    ChecksSummary = table.Column<string>(
                        type: "character varying(2000)",
                        maxLength: 2000, nullable: false),
                    MaxOverrunAmount = table.Column<decimal>(
                        type: "numeric(18,4)", precision: 18,
                        scale: 4, nullable: false),
                    MovementAmount = table.Column<decimal>(
                        type: "numeric(18,4)", precision: 18,
                        scale: 4, nullable: false),
                    CorrelationId = table.Column<string>(
                        type: "character varying(64)",
                        maxLength: 64, nullable: false),
                    SyncId = table.Column<string>(
                        type: "character varying(64)",
                        maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_BalanceOverrunApprovals", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_OccurredAtUtc",
                schema: "triplea",
                table: "BalanceOverrunApprovals",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_Approver",
                schema: "triplea",
                table: "BalanceOverrunApprovals",
                column: "ApproverUsername");

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_Related",
                schema: "triplea",
                table: "BalanceOverrunApprovals",
                columns: new[]
                {
                    "RelatedEntityType", "RelatedEntityId"
                });

            migrationBuilder.CreateIndex(
                name: "IX_BalanceOverrunApprovals_SyncId",
                schema: "triplea",
                table: "BalanceOverrunApprovals",
                column: "SyncId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BalanceOverrunApprovals",
                schema: "triplea");
        }
    }
}
