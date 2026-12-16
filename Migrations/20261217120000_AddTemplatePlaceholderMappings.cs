using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddTemplatePlaceholderMappings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // خريطة «عناصر القوالب» (v02.17.00): ربط نص العنصر
            // النائب في قالب Excel/Word بمفتاح حقل البرنامج أو
            // بقيمة ثابتة. جدول جديد فقط — لا مساس بأي بيانات
            // قائمة، والـ43 الافتراضية تُزرع عند أول تشغيل/قراءة
            // (TemplatePlaceholderCatalog.EnsureSeeded) لا هنا، حتى
            // تبقى قاعدة مسترجعة أو منزّلة من السحابة قابلة للزرع
            // بنفس الطريق. القيد الفريد يمنع تكرار النص.
            migrationBuilder.CreateTable(
                name: "TemplatePlaceholderMappings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlaceholderText = table.Column<string>(type: "TEXT", maxLength: 62, nullable: false),
                    FieldKey = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ConstantValue = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemplatePlaceholderMappings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TemplatePlaceholderMappings_PlaceholderText",
                table: "TemplatePlaceholderMappings",
                column: "PlaceholderText",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TemplatePlaceholderMappings");
        }
    }
}
