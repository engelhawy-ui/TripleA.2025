using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddPlotBoundariesHandoverSoilConsultant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // v02.18.06: حدود القطعة الأربع ومحضر الاستلام واستشاري
            // التربة — أعمدة اختيارية جديدة فقط، لا مساس ببيانات قائمة.
            migrationBuilder.AddColumn<string>(
                name: "NorthBoundary", table: "Clients", type: "TEXT",
                maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SouthBoundary", table: "Clients", type: "TEXT",
                maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "EastBoundary", table: "Clients", type: "TEXT",
                maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "WestBoundary", table: "Clients", type: "TEXT",
                maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "HandoverReportNumber", table: "Clients", type: "TEXT",
                maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "HandoverReportDate", table: "Clients", type: "TEXT",
                nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "SoilConsultantEngineerId", table: "Clients",
                type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ConsultantNumber", table: "Engineers", type: "TEXT",
                maxLength: 100, nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Clients_SoilConsultantEngineerId",
                table: "Clients",
                column: "SoilConsultantEngineerId");

            migrationBuilder.AddForeignKey(
                name: "FK_Clients_Engineers_SoilConsultantEngineerId",
                table: "Clients",
                column: "SoilConsultantEngineerId",
                principalTable: "Engineers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // عناصر القالب التسعة الجديدة تُزرع مرة واحدة هنا حتى
            // تصل للقواعد القائمة (زرع الكتالوج عند أول تشغيل لا
            // يمس جدولًا فيه صفوف). INSERT OR IGNORE يحترم أي صف
            // أضافه المستخدم بنفس النص ويربطه كما اختار.
            migrationBuilder.Sql(@"
INSERT OR IGNORE INTO TemplatePlaceholderMappings
    (PlaceholderText, FieldKey, ConstantValue, IsEnabled, IsDefault, SortOrder, LastUpdated)
VALUES
    ('[الحد الشمالي]', 'land.northBoundary', NULL, 1, 1, 44, '2026-12-17 00:00:00'),
    ('[الحد القبلي]', 'land.southBoundary', NULL, 1, 1, 45, '2026-12-17 00:00:00'),
    ('[الحد الشرقي]', 'land.eastBoundary', NULL, 1, 1, 46, '2026-12-17 00:00:00'),
    ('[الحد الغربي]', 'land.westBoundary', NULL, 1, 1, 47, '2026-12-17 00:00:00'),
    ('[رقم محضر الاستلام]', 'land.handoverReportNumber', NULL, 1, 1, 48, '2026-12-17 00:00:00'),
    ('[تاريخ محضر الاستلام]', 'land.handoverReportDate', NULL, 1, 1, 49, '2026-12-17 00:00:00'),
    ('[اسم استشاري التربة]', 'soilConsultant.name', NULL, 1, 1, 50, '2026-12-17 00:00:00'),
    ('[رقم قيد استشاري التربة]', 'soilConsultant.syndicateRegistration', NULL, 1, 1, 51, '2026-12-17 00:00:00'),
    ('[رقم استشاري التربة]', 'soilConsultant.consultantNumber', NULL, 1, 1, 52, '2026-12-17 00:00:00');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM TemplatePlaceholderMappings
WHERE PlaceholderText IN (
    '[الحد الشمالي]', '[الحد القبلي]', '[الحد الشرقي]', '[الحد الغربي]',
    '[رقم محضر الاستلام]', '[تاريخ محضر الاستلام]',
    '[اسم استشاري التربة]', '[رقم قيد استشاري التربة]', '[رقم استشاري التربة]');");

            migrationBuilder.DropForeignKey(
                name: "FK_Clients_Engineers_SoilConsultantEngineerId",
                table: "Clients");

            migrationBuilder.DropIndex(
                name: "IX_Clients_SoilConsultantEngineerId",
                table: "Clients");

            migrationBuilder.DropColumn(name: "NorthBoundary", table: "Clients");
            migrationBuilder.DropColumn(name: "SouthBoundary", table: "Clients");
            migrationBuilder.DropColumn(name: "EastBoundary", table: "Clients");
            migrationBuilder.DropColumn(name: "WestBoundary", table: "Clients");
            migrationBuilder.DropColumn(name: "HandoverReportNumber", table: "Clients");
            migrationBuilder.DropColumn(name: "HandoverReportDate", table: "Clients");
            migrationBuilder.DropColumn(name: "SoilConsultantEngineerId", table: "Clients");
            migrationBuilder.DropColumn(name: "ConsultantNumber", table: "Engineers");
        }
    }
}
