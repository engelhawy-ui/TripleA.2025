using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeAttachmentContent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // مرفقات الموظفين داخل القاعدة (v02.15.02): جدول
            // EmployeeFiles القائم كان مسارات ملفات فقط، فيُوسع
            // بمحتوى BLOB ونوع مرفق ونوع محتوى وبصمة SHA-256.
            // كل الأعمدة الجديدة بقيم افتراضية آمنة فلا تُمس أي
            // صفوف قائمة؛ محتوى الملفات القديمة يُستورد أول تشغيل
            // من القرص إن وُجد (EmployeeAttachmentService) ويبقى
            // FilePath احتياطًا، لذا صار قابلًا لأن يكون فارغًا
            // للمرفقات الجديدة داخل القاعدة.
            migrationBuilder.AddColumn<int>(
                name: "AttachmentType",
                table: "EmployeeFiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.AddColumn<byte[]>(
                name: "Content",
                table: "EmployeeFiles",
                type: "BLOB",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentType",
                table: "EmployeeFiles",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OriginalSizeBytes",
                table: "EmployeeFiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "Sha256",
                table: "EmployeeFiles",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FilePath",
                table: "EmployeeFiles",
                type: "TEXT",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 500);

            // تصحيح نوع الصفوف القديمة من تصنيفها النصي المعروف
            // (0 صورة شخصية، 1 شهادة مؤهل، 2 بطاقة، 3 عقد عمل،
            // 4 أخرى) — ما لا يُعرف يبقى «أخرى» كما هو.
            migrationBuilder.Sql(@"
                UPDATE EmployeeFiles SET AttachmentType = CASE Category
                    WHEN 'صورة شخصية' THEN 0
                    WHEN 'المؤهل' THEN 1
                    WHEN 'شهادة مؤهل' THEN 1
                    WHEN 'البطاقة' THEN 2
                    WHEN 'عقد العمل' THEN 3
                    ELSE AttachmentType
                END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttachmentType",
                table: "EmployeeFiles");

            migrationBuilder.DropColumn(
                name: "Content",
                table: "EmployeeFiles");

            migrationBuilder.DropColumn(
                name: "ContentType",
                table: "EmployeeFiles");

            migrationBuilder.DropColumn(
                name: "OriginalSizeBytes",
                table: "EmployeeFiles");

            migrationBuilder.DropColumn(
                name: "Sha256",
                table: "EmployeeFiles");

            migrationBuilder.AlterColumn<string>(
                name: "FilePath",
                table: "EmployeeFiles",
                type: "TEXT",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 500,
                oldNullable: true);
        }
    }
}
