using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// خطة 4 — مهمتا 76/77 (بوابة العميل/الاتحاد وواجهة API):
    /// جداول Plan4Portal السبعة الأصلية (منح، طلبات عميل،
    /// إشعارات دفع، صيانة، مستندات، عدم تكرار، تدقيق) زائد
    /// جدول إعلانات الاتحاد الثامن، إذ لا مصدر إعلانات
    /// تشغيليًا قائمًا. إضافي فقط: لا مساس بأي جدول قائم،
    /// وDown يحذف الجداول الثمانية وحدها.
    /// </summary>
    public partial class AddPlan4PortalTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Plan4PortalGrants",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PrincipalKind = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    UnionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    UnitId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Permissions = table.Column<long>(type: "INTEGER", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalGrants", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalGrants_TenantKey_PrincipalId",
                table: "Plan4PortalGrants",
                columns: new[] { "TenantKey", "PrincipalId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalGrants_TenantKey_ClientId",
                table: "Plan4PortalGrants",
                columns: new[] { "TenantKey", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalGrants_TenantKey_UnionId_UnitId",
                table: "Plan4PortalGrants",
                columns: new[] { "TenantKey", "UnionId", "UnitId" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalClientRequests",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Category = table.Column<int>(type: "INTEGER", nullable: false),
                    Subject = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    OfficeReply = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RowVersion = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalClientRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalClientRequests_TenantKey_ClientId_CreatedAtUtc",
                table: "Plan4PortalClientRequests",
                columns: new[] { "TenantKey", "ClientId", "CreatedAtUtc" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalPaymentNotifications",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    PaidOn = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Method = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RowVersion = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalPaymentNotifications", x => x.Id);
                    table.CheckConstraint("CK_Plan4PortalPaymentNotifications_AmountPositive", "CAST(\"Amount\" AS NUMERIC) > 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalPaymentNotifications_TenantKey_ClientId_CreatedAtUtc",
                table: "Plan4PortalPaymentNotifications",
                columns: new[] { "TenantKey", "ClientId", "CreatedAtUtc" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalMaintenanceRequests",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UnionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UnitId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    LatestNote = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RowVersion = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalMaintenanceRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalMaintenanceRequests_TenantKey_UnionId_UnitId_CreatedAtUtc",
                table: "Plan4PortalMaintenanceRequests",
                columns: new[] { "TenantKey", "UnionId", "UnitId", "CreatedAtUtc" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalDocuments",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    StorageKey = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalDocuments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalDocuments_TenantKey_ClientId_UploadedAtUtc",
                table: "Plan4PortalDocuments",
                columns: new[] { "TenantKey", "ClientId", "UploadedAtUtc" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalAnnouncements",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UnionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Body = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RowVersion = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalAnnouncements", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalAnnouncements_TenantKey_UnionId_PublishedAtUtc",
                table: "Plan4PortalAnnouncements",
                columns: new[] { "TenantKey", "UnionId", "PublishedAtUtc" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalIdempotencyRecords",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Operation = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    ResultReference = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalIdempotencyRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalIdempotencyRecords_TenantKey_PrincipalId_Operation_Key",
                table: "Plan4PortalIdempotencyRecords",
                columns: new[] { "TenantKey", "PrincipalId", "Operation", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalIdempotencyRecords_ExpiresAtUtc",
                table: "Plan4PortalIdempotencyRecords",
                columns: new[] { "ExpiresAtUtc" });

            migrationBuilder.CreateTable(
                name: "Plan4PortalAuditEntries",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PrincipalKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Operation = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ResourceKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Action = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    UnionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    UnitId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ResourceId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Allowed = table.Column<bool>(type: "INTEGER", nullable: false),
                    ErrorCode = table.Column<int>(type: "INTEGER", nullable: false),
                    IsIdempotentReplay = table.Column<bool>(type: "INTEGER", nullable: false),
                    CorrelationId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PreviousHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4PortalAuditEntries", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalAuditEntries_TenantKey_Sequence",
                table: "Plan4PortalAuditEntries",
                columns: new[] { "TenantKey", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4PortalAuditEntries_TenantKey_PrincipalId_AtUtc",
                table: "Plan4PortalAuditEntries",
                columns: new[] { "TenantKey", "PrincipalId", "AtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Plan4PortalAuditEntries");

            migrationBuilder.DropTable(
                name: "Plan4PortalIdempotencyRecords");

            migrationBuilder.DropTable(
                name: "Plan4PortalAnnouncements");

            migrationBuilder.DropTable(
                name: "Plan4PortalDocuments");

            migrationBuilder.DropTable(
                name: "Plan4PortalMaintenanceRequests");

            migrationBuilder.DropTable(
                name: "Plan4PortalPaymentNotifications");

            migrationBuilder.DropTable(
                name: "Plan4PortalClientRequests");

            migrationBuilder.DropTable(
                name: "Plan4PortalGrants");
        }
    }
}
