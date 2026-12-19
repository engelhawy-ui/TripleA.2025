using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddFlexibleLicensePricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // v02.18.08: تسعير تراخيص مرن مدينة+نشاط.
            migrationBuilder.CreateTable(
                name: "LicenseCities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_LicenseCities", x => x.Id));

            migrationBuilder.CreateTable(
                name: "LicenseActivities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_LicenseActivities", x => x.Id));

            migrationBuilder.CreateTable(
                name: "LicenseCostCalculationSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: true),
                    ClientCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OwnerName = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    CityName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ActivityName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ModelName = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    TotalCost = table.Column<decimal>(type: "TEXT", nullable: false),
                    LinesJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_LicenseCostCalculationSnapshots", x => x.Id));

            migrationBuilder.AddColumn<int>(name: "LicenseCityId", table: "LicenseCostItems", type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<int>(name: "LicenseActivityId", table: "LicenseCostItems", type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "EffectiveFrom", table: "LicenseCostItems", type: "TEXT",
                nullable: false, defaultValue: new DateTime(2024, 1, 1));
            migrationBuilder.AddColumn<bool>(name: "IsActive", table: "LicenseCostItems", type: "INTEGER",
                nullable: false, defaultValue: true);
            migrationBuilder.AddColumn<int>(name: "LicenseCityId", table: "Clients", type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<int>(name: "LicenseActivityId", table: "Clients", type: "INTEGER", nullable: true);

            // زرع الافتراضي والأنشطة الشائعة، ومدن العملاء الحاليين
            // من اسم مدينة القطعة، ثم ربط الأسعار والعملاء دون فقد.
            // إصلاح v02.18.12: لا يكفي OR IGNORE هنا لأن فهرس
            // الاسم الفريد لم يُنشأ بعد، فكان إدخال مدن العملاء
            // يكرر «العاشر من رمضان» الافتراضية ثم يفشل إنشاء
            // الفهرس بـ UNIQUE constraint failed: LicenseCities.Name
            // ويوقف تحديث قاعدة البيانات كله. كل إدخال الآن
            // محروس بـ NOT EXISTS على الاسم المطبّع المسافات.
            migrationBuilder.Sql(@"
INSERT OR IGNORE INTO LicenseCities (Id, Name, IsActive, LastUpdated)
SELECT 1, 'العاشر من رمضان', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) = 'العاشر من رمضان');
INSERT OR IGNORE INTO LicenseActivities (Id, Name, IsActive, LastUpdated)
SELECT 1, 'سكني', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'سكني');
INSERT OR IGNORE INTO LicenseActivities (Id, Name, IsActive, LastUpdated)
SELECT 2, 'تجاري', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'تجاري');
INSERT OR IGNORE INTO LicenseActivities (Id, Name, IsActive, LastUpdated)
SELECT 3, 'صناعي', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'صناعي');
INSERT OR IGNORE INTO LicenseActivities (Id, Name, IsActive, LastUpdated)
SELECT 4, 'إداري', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'إداري');
INSERT OR IGNORE INTO LicenseActivities (Id, Name, IsActive, LastUpdated)
SELECT 5, 'تعليمي', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'تعليمي');
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT DISTINCT TRIM(c.PieceCity), 1, '2026-12-18 00:00:00'
FROM Clients c
WHERE c.PieceCity IS NOT NULL AND TRIM(c.PieceCity) <> ''
  AND NOT EXISTS (SELECT 1 FROM LicenseCities existing
      WHERE TRIM(existing.Name) = TRIM(c.PieceCity));
UPDATE LicenseCostItems
SET LicenseCityId = 1, LicenseActivityId = 1,
    EffectiveFrom = '2024-01-01 00:00:00', IsActive = 1
WHERE LicenseCityId IS NULL OR LicenseActivityId IS NULL;
UPDATE Clients
SET LicenseCityId = COALESCE(
        (SELECT Id FROM LicenseCities WHERE Name = TRIM(Clients.PieceCity)),
        1),
    LicenseActivityId = 1
WHERE LicenseCityId IS NULL OR LicenseActivityId IS NULL;");

            // شبكة أمان أخيرة قبل فهارس الاسم الفريدة: إن وُجد
            // تكرار اسم قائم لأي سبب (محاولة ترحيل سابقة جزئية
            // أو مزامنة)، تُعاد إحالات العملاء والأسعار إلى
            // أقدم صف ويُحذف المكرر، فلا يفشل إنشاء الفهرس.
            migrationBuilder.Sql(@"
UPDATE Clients SET LicenseCityId = (
    SELECT MIN(c2.Id) FROM LicenseCities c2
    WHERE TRIM(c2.Name) = TRIM((SELECT c1.Name FROM LicenseCities c1
                                WHERE c1.Id = Clients.LicenseCityId)))
WHERE LicenseCityId IS NOT NULL;
UPDATE LicenseCostItems SET LicenseCityId = (
    SELECT MIN(c2.Id) FROM LicenseCities c2
    WHERE TRIM(c2.Name) = TRIM((SELECT c1.Name FROM LicenseCities c1
                                WHERE c1.Id = LicenseCostItems.LicenseCityId)))
WHERE LicenseCityId IS NOT NULL;
DELETE FROM LicenseCities
WHERE Id NOT IN (SELECT MIN(Id) FROM LicenseCities GROUP BY TRIM(Name));
UPDATE LicenseCities SET Name = TRIM(Name);
UPDATE Clients SET LicenseActivityId = (
    SELECT MIN(a2.Id) FROM LicenseActivities a2
    WHERE TRIM(a2.Name) = TRIM((SELECT a1.Name FROM LicenseActivities a1
                                WHERE a1.Id = Clients.LicenseActivityId)))
WHERE LicenseActivityId IS NOT NULL;
UPDATE LicenseCostItems SET LicenseActivityId = (
    SELECT MIN(a2.Id) FROM LicenseActivities a2
    WHERE TRIM(a2.Name) = TRIM((SELECT a1.Name FROM LicenseActivities a1
                                WHERE a1.Id = LicenseCostItems.LicenseActivityId)))
WHERE LicenseActivityId IS NOT NULL;
DELETE FROM LicenseActivities
WHERE Id NOT IN (SELECT MIN(Id) FROM LicenseActivities GROUP BY TRIM(Name));
UPDATE LicenseActivities SET Name = TRIM(Name);");

            migrationBuilder.CreateIndex(name: "IX_LicenseCities_Name", table: "LicenseCities",
                column: "Name", unique: true);
            migrationBuilder.CreateIndex(name: "IX_LicenseActivities_Name", table: "LicenseActivities",
                column: "Name", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_LicenseCostItems_LicenseCityId_LicenseActivityId_ItemName_EffectiveFrom",
                table: "LicenseCostItems",
                columns: new[] { "LicenseCityId", "LicenseActivityId", "ItemName", "EffectiveFrom" },
                unique: true);
            migrationBuilder.CreateIndex(name: "IX_LicenseCostItems_LicenseActivityId",
                table: "LicenseCostItems", column: "LicenseActivityId");
            migrationBuilder.CreateIndex(name: "IX_Clients_LicenseCityId",
                table: "Clients", column: "LicenseCityId");
            migrationBuilder.CreateIndex(name: "IX_Clients_LicenseActivityId",
                table: "Clients", column: "LicenseActivityId");
            migrationBuilder.CreateIndex(
                name: "IX_LicenseCostCalculationSnapshots_ClientId_CreatedAtUtc",
                table: "LicenseCostCalculationSnapshots",
                columns: new[] { "ClientId", "CreatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_LicenseCostItems_LicenseCities_LicenseCityId",
                table: "LicenseCostItems", column: "LicenseCityId",
                principalTable: "LicenseCities", principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_LicenseCostItems_LicenseActivities_LicenseActivityId",
                table: "LicenseCostItems", column: "LicenseActivityId",
                principalTable: "LicenseActivities", principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_Clients_LicenseCities_LicenseCityId",
                table: "Clients", column: "LicenseCityId",
                principalTable: "LicenseCities", principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
            migrationBuilder.AddForeignKey(
                name: "FK_Clients_LicenseActivities_LicenseActivityId",
                table: "Clients", column: "LicenseActivityId",
                principalTable: "LicenseActivities", principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey("FK_Clients_LicenseCities_LicenseCityId", "Clients");
            migrationBuilder.DropForeignKey("FK_Clients_LicenseActivities_LicenseActivityId", "Clients");
            migrationBuilder.DropForeignKey("FK_LicenseCostItems_LicenseCities_LicenseCityId", "LicenseCostItems");
            migrationBuilder.DropForeignKey("FK_LicenseCostItems_LicenseActivities_LicenseActivityId", "LicenseCostItems");
            migrationBuilder.DropTable("LicenseCostCalculationSnapshots");
            migrationBuilder.DropColumn("LicenseCityId", "Clients");
            migrationBuilder.DropColumn("LicenseActivityId", "Clients");
            migrationBuilder.DropColumn("LicenseCityId", "LicenseCostItems");
            migrationBuilder.DropColumn("LicenseActivityId", "LicenseCostItems");
            migrationBuilder.DropColumn("EffectiveFrom", "LicenseCostItems");
            migrationBuilder.DropColumn("IsActive", "LicenseCostItems");
            migrationBuilder.DropTable("LicenseCities");
            migrationBuilder.DropTable("LicenseActivities");
        }
    }
}
