using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class SeedSiteProjectTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // إضافة بيانات أولية لأنواع المشاريع
            migrationBuilder.Sql(@"
                INSERT INTO SiteProjectTypes (TypeName, Description, IsActive, SortOrder)
                VALUES
                ('هيكل خرساني', 'المشاريع التي تتضمن أعمال الهيكل الخرساني فقط', 1, 1),
                ('عظم ومباني', 'أعمال الطوب والبناء التقليدي', 1, 2),
                ('تشطيبات', 'أعمال التشطيب الداخلي والخارجي', 1, 3),
                ('تنفيذ متكامل', 'مشاريع تنفيذ كاملة من البداية للنهاية', 1, 4),
                ('إشراف هندسي', 'مشاريع الإشراف الهندسي فقط', 1, 5),
                ('ترميم وتدعيم', 'أعمال الترميم والتدعيم للمباني القائمة', 1, 6),
                ('أخرى', 'أنواع أخرى من المشاريع', 1, 7);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // حذف البيانات الأولية
            migrationBuilder.Sql("DELETE FROM SiteProjectTypes;");
        }
    }
}
