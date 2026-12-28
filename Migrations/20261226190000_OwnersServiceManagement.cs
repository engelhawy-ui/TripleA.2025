using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class OwnersServiceManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // إدارة اتحاد الملاك كخدمة مستمرة (ci/owners-service):
            // خطط رسوم دورية ومصروفات صندوق الاتحاد وربط المطالبة
            // المولَّدة بخطتها بقيد فريد (خطة+استحقاق). إضافية
            // فقط: جداول الاتحاد القائمة وبياناتها لا تُمس،
            // والمطالبات اليدوية FeePlanId فيها null.
            migrationBuilder.CreateTable(
                name: "OwnersFeePlans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AmountPerPeriod = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Basis = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Frequency = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    FirstDueDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GeneratedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersFeePlans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersFeePlans_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnersExpenses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<int>(type: "INTEGER", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    ExpenseDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Method = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RecordedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnersExpenses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnersExpenses_OwnersAssociations_AssociationId",
                        column: x => x.AssociationId,
                        principalTable: "OwnersAssociations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddColumn<int>(
                name: "FeePlanId",
                table: "OwnersCharges",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnersCharges_FeePlanId_DueDate",
                table: "OwnersCharges",
                columns: new[] { "FeePlanId", "DueDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnersExpenses_AssociationId_ExpenseDate",
                table: "OwnersExpenses",
                columns: new[] { "AssociationId", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnersFeePlans_AssociationId_IsActive",
                table: "OwnersFeePlans",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.AddForeignKey(
                name: "FK_OwnersCharges_OwnersFeePlans_FeePlanId",
                table: "OwnersCharges",
                column: "FeePlanId",
                principalTable: "OwnersFeePlans",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // مولّد SQLite يصدر DropTable في مكانه مع تفعيل FK،
            // بينما DropForeignKey/DropColumn إعادة بناء مؤجلة
            // لقسم PRAGMA foreign_keys = 0 (عطل EF #39876،
            // إصلاحه بعد 9.0.8 المستخدمة هنا): حذف
            // OwnersFeePlans قبل إعادة بناء OwnersCharges كان
            // سيفشل إذا ربطت رسومٌ خطةً (Restrict). تصفير
            // الرابط أولًا — العمود محذوف في هذا الـDown أصلًا.
            migrationBuilder.Sql(
                "UPDATE \"OwnersCharges\" " +
                "SET \"FeePlanId\" = NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_OwnersCharges_OwnersFeePlans_FeePlanId",
                table: "OwnersCharges");

            migrationBuilder.DropIndex(
                name: "IX_OwnersCharges_FeePlanId_DueDate",
                table: "OwnersCharges");

            migrationBuilder.DropTable(
                name: "OwnersExpenses");

            migrationBuilder.DropTable(
                name: "OwnersFeePlans");

            migrationBuilder.DropColumn(
                name: "FeePlanId",
                table: "OwnersCharges");
        }
    }
}
