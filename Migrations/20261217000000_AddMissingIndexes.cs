using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // فهارس مفاتيح خارجية في جداول الشركاء لم تُنشأ في ترحيل
            // 20261216090000 اليدوي ولا في لقطة النموذج، فبقي النموذج
            // بتغييرات معلقة (PendingModelChangesWarning عند Migrate
            // على قاعدة فيها ترحيلات معلقة). الفهرس المركب لا يغطي
            // مفتاحًا خارجيًا إلا إذا بدأ بعموده، لذلك:
            // - PartnerDistributions.SiteProjectId (المركب يبدأ بـ Scope)
            // - PartnerDistributionLines.PartnerId (المركب يبدأ بـ DistributionId)
            // - PartnerProjectMemberships.PartnerId (المركب يبدأ بـ SiteProjectId)
            // إنشاء فهارس فقط — غير مدمر ولا يمس أي بيانات.
            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributions_SiteProjectId",
                table: "PartnerDistributions",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributionLines_PartnerId",
                table: "PartnerDistributionLines",
                column: "PartnerId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerProjectMemberships_PartnerId",
                table: "PartnerProjectMemberships",
                column: "PartnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PartnerDistributions_SiteProjectId",
                table: "PartnerDistributions");

            migrationBuilder.DropIndex(
                name: "IX_PartnerDistributionLines_PartnerId",
                table: "PartnerDistributionLines");

            migrationBuilder.DropIndex(
                name: "IX_PartnerProjectMemberships_PartnerId",
                table: "PartnerProjectMemberships");
        }
    }
}
