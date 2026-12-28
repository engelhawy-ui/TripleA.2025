using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// خطة 4 — مهمتا 59/60 (اتحاد الملاك): جدولا أصول
    /// مشتركة وجسر أتعاب إدارة وحيد (فريد لكل
    /// اتحاد×صندوق×فترة)، وعمود AssetId على خطط الصيانة
    /// الوقائية لربطها بأصل مسجل، وأعمدة أبعاد
    /// شريك/اتحاد/صندوق على أسطر قيود GL الظلية.
    /// إضافي فقط: لا تعديل ولا حذف لأي جدول أو عمود قائم.
    /// </summary>
    public partial class AddOwnersAssetsShadowBridge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AssetId",
                table: "Plan4OwnersMaintenancePlans",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PartnerRef",
                table: "Plan4GlJournalLines",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AssociationRef",
                table: "Plan4GlJournalLines",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FundRef",
                table: "Plan4GlJournalLines",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Plan4OwnersAssets",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    InstalledOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    RetireReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RetiredOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersAssets", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersAssets_Retire", "Status <> 1 OR (RetireReason IS NOT NULL AND RetiredOn IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersManagementFeeBridges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    PeriodKey = table.Column<string>(type: "TEXT", maxLength: 7, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    BridgeDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ShadowEntryId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    FundExpenseId = table.Column<long>(type: "INTEGER", nullable: false),
                    ApprovedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersManagementFeeBridges", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersManagementFeeBridges_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersManagementFeeBridges_Fund", "FundKind IN (1, 2)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersMaintenancePlans_Asset",
                table: "Plan4OwnersMaintenancePlans",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersAssets_Association_Code",
                table: "Plan4OwnersAssets",
                columns: new[] { "AssociationId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersAssets_Association_Status",
                table: "Plan4OwnersAssets",
                columns: new[] { "AssociationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersManagementFeeBridges_Association_Fund_Period",
                table: "Plan4OwnersManagementFeeBridges",
                columns: new[] { "AssociationId", "FundKind", "PeriodKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Plan4OwnersManagementFeeBridges");

            migrationBuilder.DropTable(
                name: "Plan4OwnersAssets");

            migrationBuilder.DropIndex(
                name: "IX_Plan4OwnersMaintenancePlans_Asset",
                table: "Plan4OwnersMaintenancePlans");

            migrationBuilder.DropColumn(
                name: "AssetId",
                table: "Plan4OwnersMaintenancePlans");

            migrationBuilder.DropColumn(
                name: "PartnerRef",
                table: "Plan4GlJournalLines");

            migrationBuilder.DropColumn(
                name: "AssociationRef",
                table: "Plan4GlJournalLines");

            migrationBuilder.DropColumn(
                name: "FundRef",
                table: "Plan4GlJournalLines");
        }
    }
}
