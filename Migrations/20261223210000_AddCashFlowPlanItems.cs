using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddCashFlowPlanItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // طبقة تخطيط التدفق النقدي 30/60/90 (بند 9): جدول
            // جديد فارغ عند الترقية — الشاشة شبه فارغة أولًا
            // حتى يضبط المستخدم بنودها، لا تواريخ مخترعة.
            // مفتاح GUID نصي للدمج، وحارس مخطط المزامنة يمنع
            // جهازًا أقدم من محو صفوفه.
            migrationBuilder.CreateTable(
                name: "CashFlowPlanItems",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    SourceKind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SourceKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Direction = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    ExpectedDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsSuggestedDate = table.Column<bool>(type: "INTEGER", nullable: false),
                    SuggestionBasis = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Certainty = table.Column<int>(type: "INTEGER", nullable: false),
                    IsExcluded = table.Column<bool>(type: "INTEGER", nullable: false),
                    ExcludeReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RecurrenceMonths = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashFlowPlanItems", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashFlowPlanItems_ExpectedDate",
                table: "CashFlowPlanItems",
                column: "ExpectedDate");

            migrationBuilder.CreateIndex(
                name: "IX_CashFlowPlanItems_SourceKind_SourceKey",
                table: "CashFlowPlanItems",
                columns: new[] { "SourceKind", "SourceKey" },
                unique: true,
                filter: "\"SourceKind\" <> 'Manual' AND \"SourceKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashFlowPlanItems");
        }
    }
}
