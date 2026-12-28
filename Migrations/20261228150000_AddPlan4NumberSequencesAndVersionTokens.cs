using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddPlan4NumberSequencesAndVersionTokens
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // خطة 4 — مهمة 46: جدول تسلسلات الترقيم التجاري
            // (كان معلنًا في Plan4PersistencePlan وغائبًا عن
            // النموذج) بدل Max+1، وتوكنا تزامن لجدولين
            // قابلين للتعديل بلا توكن (ادعاء إرسال التصعيد،
            // وانتقال حالة عدم تكرار البوابة). إضافي فقط:
            // لا حذف ولا تعديل عمود قائم؛ PaidOn صار
            // DateOnly في النموذج وعموده TEXT كما كان فلا
            // عملية ترحيل له. الرجوع حذف الجدول والعمودين.
            migrationBuilder.CreateTable(
                name: "Plan4NumberSequences",
                columns: table => new
                {
                    Id = table.Column<long>(
                        type: "INTEGER", nullable: false)
                        .Annotation(
                            "Sqlite:Autoincrement", true),
                    CompanyId = table.Column<long>(
                        type: "INTEGER", nullable: false),
                    Scope = table.Column<string>(
                        type: "TEXT", maxLength: 128,
                        nullable: false),
                    SequenceYear = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    NextValue = table.Column<long>(
                        type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(
                        type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_Plan4NumberSequences", x => x.Id);
                    table.CheckConstraint(
                        "CK_Plan4NumberSequences_NextValue",
                        "NextValue >= 1");
                    table.CheckConstraint(
                        "CK_Plan4NumberSequences_Year",
                        "SequenceYear >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4NumberSequences_Company_Scope_Year",
                table: "Plan4NumberSequences",
                columns: new[]
                {
                    "CompanyId", "Scope", "SequenceYear"
                },
                unique: true);

            migrationBuilder.AddColumn<long>(
                name: "RowVersion",
                table: "Plan4SiteEscalationOutbox",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "RowVersion",
                table: "Plan4PortalIdempotencyRecords",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Plan4NumberSequences");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Plan4SiteEscalationOutbox");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Plan4PortalIdempotencyRecords");
        }
    }
}
