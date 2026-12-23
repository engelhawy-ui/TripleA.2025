using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // سجل تدقيق تغييرات البيانات (بند 6): جدول جديد فارغ
            // عند الترقية — لا تاريخ مخترع للماضي، والتدقيق
            // العام يبدأ من تاريخ الترقية. مفتاح GUID نصي لدمج
            // إلحاقي بلا تصادم/إعادة ترقيم، وفهرس فريد لسلسلة
            // الجهاز/المقطع/التسلسل.
            migrationBuilder.CreateTable(
                name: "AuditEntries",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    DeviceId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    SegmentId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                    PrevHash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LocalOffsetMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    CorrelationId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    MachineName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    EntityType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    TableName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    EntityKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Action = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    ChangesJson = table.Column<string>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntries", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_CorrelationId",
                table: "AuditEntries",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_DeviceId_SegmentId_Sequence",
                table: "AuditEntries",
                columns: new[] { "DeviceId", "SegmentId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_EntityType_EntityKey",
                table: "AuditEntries",
                columns: new[] { "EntityType", "EntityKey" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_OccurredAtUtc",
                table: "AuditEntries",
                column: "OccurredAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditEntries");
        }
    }
}
