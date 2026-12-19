using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddSupervisionFeeItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // بنود أتعاب داخل عقد النسبة (تشطيب ٪ وفرش ومشتريات ٪):
            // ترحيل آمن — كل عقد نسبة قائم يصبح بندًا واحدًا (Legacy)
            // بنفس نسبته، ويُسند إليه رجعيًا ما كان يستحق أتعابًا
            // فعلًا فقط (مصروفات تكلفة داخلة الأساس وفواتير دفع
            // العميل مباشرة واستحقاقاتهما وتحصيلات الأتعاب)، فلا
            // يتغير أي رقم قائم. فواتير المكتب ومصروفات النيابة
            // القائمة تبقى بلا بند كما كانت بلا أتعاب.
            migrationBuilder.CreateTable(
                name: "SupervisionFeeItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupervisionContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Percentage = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    BasisNote = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeItems_ProfessionalSupervisionContracts_SupervisionContractId",
                        column: x => x.SupervisionContractId,
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddColumn<int>(
                name: "FeeItemId",
                table: "SiteProjectExpenses",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FeeItemId",
                table: "SupervisionFeeAccruals",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FeeItemId",
                table: "SupervisionFeeCollections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FeeItemId",
                table: "SupervisionFeeTermsHistory",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FeeItemId",
                table: "PurchaseInvoices",
                type: "INTEGER",
                nullable: true);

            // بند واحد لكل عقد نسبة قائم بنفس نسبته.
            migrationBuilder.Sql(@"
INSERT INTO SupervisionFeeItems
    (SupervisionContractId, Name, Kind, Percentage, IsActive, SortOrder, BasisNote, UpdatedAtUtc, SyncId)
SELECT ID, 'أتعاب الإشراف', 0, FeesPercentage, 1, 1, NULL,
       strftime('%Y-%m-%d %H:%M:%f', 'now'), lower(hex(randomblob(16)))
FROM ProfessionalSupervisionContracts
WHERE ContractKind = 1
   OR (ContractKind = 0 AND FeesType = 'نسبة مئوية');");

            // إسناد رجعي لما كان يستحق فقط — بلا أي تغيير أرقام.
            migrationBuilder.Sql(@"
UPDATE SiteProjectExpenses
SET FeeItemId = (
    SELECT i.Id FROM SupervisionFeeItems i
    JOIN SiteProjects p ON p.SupervisionContractId = i.SupervisionContractId
    WHERE p.Id = SiteProjectExpenses.SiteProjectId AND i.Kind = 0)
WHERE ExpenseKind = 0 AND IncludeInFeeBase = 1
  AND SiteProjectId IS NOT NULL
  AND EXISTS (
    SELECT 1 FROM SupervisionFeeItems i
    JOIN SiteProjects p ON p.SupervisionContractId = i.SupervisionContractId
    WHERE p.Id = SiteProjectExpenses.SiteProjectId AND i.Kind = 0);");

            migrationBuilder.Sql(@"
UPDATE PurchaseInvoices
SET FeeItemId = (
    SELECT i.Id FROM SupervisionFeeItems i
    WHERE i.SupervisionContractId = PurchaseInvoices.SupervisionContractId
      AND i.Kind = 0)
WHERE Payer <> 0 AND SupervisionContractId IS NOT NULL
  AND EXISTS (
    SELECT 1 FROM SupervisionFeeItems i
    WHERE i.SupervisionContractId = PurchaseInvoices.SupervisionContractId
      AND i.Kind = 0);");

            migrationBuilder.Sql(@"
UPDATE SupervisionFeeAccruals
SET FeeItemId = (
    SELECT i.Id FROM SupervisionFeeItems i
    WHERE i.SupervisionContractId = SupervisionFeeAccruals.SupervisionContractId
      AND i.Kind = 0)
WHERE SourceType IN (1, 5)
  AND EXISTS (
    SELECT 1 FROM SupervisionFeeItems i
    WHERE i.SupervisionContractId = SupervisionFeeAccruals.SupervisionContractId
      AND i.Kind = 0);");

            migrationBuilder.Sql(@"
UPDATE SupervisionFeeCollections
SET FeeItemId = (
    SELECT i.Id FROM SupervisionFeeItems i
    WHERE i.SupervisionContractId = SupervisionFeeCollections.SupervisionContractId
      AND i.Kind = 0)
WHERE AllocatedTo = 0
  AND EXISTS (
    SELECT 1 FROM SupervisionFeeItems i
    WHERE i.SupervisionContractId = SupervisionFeeCollections.SupervisionContractId
      AND i.Kind = 0);");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeItems_SupervisionContractId",
                table: "SupervisionFeeItems",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_FeeItemId",
                table: "SiteProjectExpenses",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_FeeItemId",
                table: "SupervisionFeeAccruals",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_FeeItemId",
                table: "SupervisionFeeCollections",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeTermsHistory_FeeItemId",
                table: "SupervisionFeeTermsHistory",
                column: "FeeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_FeeItemId",
                table: "PurchaseInvoices",
                column: "FeeItemId");

            // تحصيل واحد قد يتوزع على بندي أتعاب: الفريد على
            // (معاملة + تخصيص + بند) بدل (معاملة + تخصيص).
            migrationBuilder.DropIndex(
                name: "IX_SupervisionFeeCollections_TransactionId_AllocatedTo",
                table: "SupervisionFeeCollections");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_TransactionId_AllocatedTo_FeeItemId",
                table: "SupervisionFeeCollections",
                columns: new[] { "TransactionId", "AllocatedTo", "FeeItemId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SiteProjectExpenses_SupervisionFeeItems_FeeItemId",
                table: "SiteProjectExpenses",
                column: "FeeItemId",
                principalTable: "SupervisionFeeItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionFeeAccruals_SupervisionFeeItems_FeeItemId",
                table: "SupervisionFeeAccruals",
                column: "FeeItemId",
                principalTable: "SupervisionFeeItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionFeeCollections_SupervisionFeeItems_FeeItemId",
                table: "SupervisionFeeCollections",
                column: "FeeItemId",
                principalTable: "SupervisionFeeItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionFeeTermsHistory_SupervisionFeeItems_FeeItemId",
                table: "SupervisionFeeTermsHistory",
                column: "FeeItemId",
                principalTable: "SupervisionFeeItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseInvoices_SupervisionFeeItems_FeeItemId",
                table: "PurchaseInvoices",
                column: "FeeItemId",
                principalTable: "SupervisionFeeItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // تنبيه: الرجوع يحذف بنود الأتعاب وإسناداتها؛ استحقاقات
            // بنسب بنود مختلفة تبقى بمبالغها في الدفتر لكن بلا وسم بند.
            migrationBuilder.DropForeignKey(
                name: "FK_SiteProjectExpenses_SupervisionFeeItems_FeeItemId",
                table: "SiteProjectExpenses");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionFeeAccruals_SupervisionFeeItems_FeeItemId",
                table: "SupervisionFeeAccruals");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionFeeCollections_SupervisionFeeItems_FeeItemId",
                table: "SupervisionFeeCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionFeeTermsHistory_SupervisionFeeItems_FeeItemId",
                table: "SupervisionFeeTermsHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseInvoices_SupervisionFeeItems_FeeItemId",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionFeeCollections_TransactionId_AllocatedTo_FeeItemId",
                table: "SupervisionFeeCollections");

            // قد يرفض هذا الفهرس إن وُجد تحصيل موزع على بندين
            // لنفس المعاملة — عندها يُدمج يدويًا قبل الرجوع.
            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_TransactionId_AllocatedTo",
                table: "SupervisionFeeCollections",
                columns: new[] { "TransactionId", "AllocatedTo" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_SiteProjectExpenses_FeeItemId",
                table: "SiteProjectExpenses");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionFeeAccruals_FeeItemId",
                table: "SupervisionFeeAccruals");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionFeeCollections_FeeItemId",
                table: "SupervisionFeeCollections");

            migrationBuilder.DropIndex(
                name: "IX_SupervisionFeeTermsHistory_FeeItemId",
                table: "SupervisionFeeTermsHistory");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_FeeItemId",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "FeeItemId",
                table: "SiteProjectExpenses");

            migrationBuilder.DropColumn(
                name: "FeeItemId",
                table: "SupervisionFeeAccruals");

            migrationBuilder.DropColumn(
                name: "FeeItemId",
                table: "SupervisionFeeCollections");

            migrationBuilder.DropColumn(
                name: "FeeItemId",
                table: "SupervisionFeeTermsHistory");

            migrationBuilder.DropColumn(
                name: "FeeItemId",
                table: "PurchaseInvoices");

            migrationBuilder.DropTable(
                name: "SupervisionFeeItems");
        }
    }
}
