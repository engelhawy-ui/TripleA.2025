using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// ترحيل تصحيحي لبند 9 (ملحوظة سند 2110): محتوى ترحيل
    /// AddCashFlowPlanItems تغيّر بعد أول كتابته (SourceId صار
    /// SourceKey، أُضيف SuggestionBasis، والفهرس صار فريدًا
    /// جزئيًا) دون تغيير رقمه، فأي قاعدة طبّقت الشكل الأول
    /// لن يعيد الترحيل نفسه. أُعيد الترحيل الأول لشكله الأصلي
    /// وهذا الترحيل ينقل أي قاعدة عليه إلى الشكل النهائي،
    /// والقاعدة الجديدة تمر بالاثنين بالترتيب فتصل للنتيجة
    /// نفسها. لا بيانات تُفقد: إعادة تسمية وإضافة عمود وفهرس.
    /// </summary>
    public partial class CashFlowPlanItemsSourceKeyUnique : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CashFlowPlanItems_SourceKind_SourceId",
                table: "CashFlowPlanItems");

            migrationBuilder.RenameColumn(
                name: "SourceId",
                table: "CashFlowPlanItems",
                newName: "SourceKey");

            migrationBuilder.AddColumn<string>(
                name: "SuggestionBasis",
                table: "CashFlowPlanItems",
                type: "TEXT",
                maxLength: 300,
                nullable: true);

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
            migrationBuilder.DropIndex(
                name: "IX_CashFlowPlanItems_SourceKind_SourceKey",
                table: "CashFlowPlanItems");

            migrationBuilder.DropColumn(
                name: "SuggestionBasis",
                table: "CashFlowPlanItems");

            migrationBuilder.RenameColumn(
                name: "SourceKey",
                table: "CashFlowPlanItems",
                newName: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_CashFlowPlanItems_SourceKind_SourceId",
                table: "CashFlowPlanItems",
                columns: new[] { "SourceKind", "SourceId" });
        }
    }
}
