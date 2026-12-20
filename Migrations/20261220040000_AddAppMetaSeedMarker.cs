using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddAppMetaSeedMarker : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // علامات حالة دائمة داخل القاعدة (AppMetaEntries):
            // أولها علامة زرع «عناصر القوالب» حتى لا تُعاد زراعة
            // الافتراضية بعد حذفها كلها قصدًا. ترحيل آمن: جدول
            // جديد فقط، والعلامة تُكتب هنا فقط إن كانت خريطة
            // العناصر موجودة أصلًا (الزرع حدث قبل العلامة)؛ قاعدة
            // جديدة بلا صفوف تُزرع عند أول تشغيل مع علامتها،
            // وقاعدة قائمة بجدول فارغ يحسمها EnsureSeeded بوجود
            // مستخدمين/عملاء فلا تُبعث عناصر حذفها المستخدم.
            migrationBuilder.CreateTable(
                name: "AppMetaEntries",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppMetaEntries", x => x.Key);
                });

            migrationBuilder.Sql(
                "INSERT OR IGNORE INTO AppMetaEntries (Key, Value, LastUpdated) " +
                "SELECT 'TemplatePlaceholdersSeededV1', 'migration', '2026-12-20 00:00:00' " +
                "WHERE EXISTS (SELECT 1 FROM TemplatePlaceholderMappings);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppMetaEntries");
        }
    }
}
