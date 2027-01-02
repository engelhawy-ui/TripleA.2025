using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkflowMovementsOccurredAtIndex
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // فهرس WorkflowMovements.OccurredAt معلن في
            // النموذج والمصممات منذ
            // 20261019112117_FixWorkflowPhase1Issues، لكن
            // Up ذلك الترحيل لم ينشئه أصلًا (Down وحده
            // يحذفه)، فقاعدة مُرحَّلة من الصفر تفتقده
            // بينما EnsureCreated ينشئه. هذا الترحيل
            // الإصلاحي ينشئه وحده؛ هدفه اللقطة كما هي
            // لأن النموذج لم يتغير.
            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_OccurredAt",
                table: "WorkflowMovements",
                column: "OccurredAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkflowMovements_OccurredAt",
                table: "WorkflowMovements");
        }
    }
}
