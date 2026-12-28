using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class RemoveOldContractsModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // حفظ قبل الإسقاط: عقود الجدول الأقدم (Contracts) لا نوع
            // ولا مهندس مسجلًا لها، فإسقاطها كان يمحوها ببنودها.
            // تُنقل إلى NewContracts بنوع 0 (غير معروف — لا اختراع
            // لكونها إشرافًا أو ترخيصًا) وبرقم LEGACY-CONTRACTS-#،
            // مع عنوان المشروع والبنود حرفيًا في الملاحظات، فتبقى
            // ظاهرة للمراجعة اليدوية ولا يحوّلها/يحذفها التحويل
            // التلقائي. الربط بأول مهندس (أو مهندس/عميل حافظ صريح
            // عند غياب أيٍّ منهما) للحفظ فقط ومصرّح به في الملاحظة.
            migrationBuilder.Sql(@"
INSERT INTO Engineers (Name, EngineeringRegistry, SyndicateRegistration)
SELECT 'غير مسجل (عقد قديم محفوظ)', '', ''
WHERE EXISTS (SELECT 1 FROM Contracts)
  AND NOT EXISTS (SELECT 1 FROM Engineers);
INSERT INTO Clients
    (ClientCode, OwnerName, GroundFloor, HasWaterTank, HasMezzanineFloor, Balance)
SELECT 'LEGACY-CONTRACTS', 'عميل غير مسجل (عقد قديم محفوظ)', 0, 0, 0, 0
WHERE EXISTS (
    SELECT 1 FROM Contracts c
    WHERE NOT EXISTS (SELECT 1 FROM Clients cl WHERE cl.ID = c.ClientId));
INSERT INTO NewContracts
    (ContractType, ClientId, EngineerId, ContractDate, ContractNumber,
     TotalCost, TotalFees, GrandTotal, Notes, CreatedDate, LastModifiedDate)
SELECT 0,
    CASE WHEN EXISTS (SELECT 1 FROM Clients cl WHERE cl.ID = c.ClientId)
         THEN c.ClientId
         ELSE (SELECT MAX(ID) FROM Clients
               WHERE ClientCode = 'LEGACY-CONTRACTS') END,
    (SELECT MIN(Id) FROM Engineers),
    c.ContractDate,
    'LEGACY-CONTRACTS-' || c.ID,
    c.TotalCost, c.TotalFees, c.GrandTotal,
    TRIM(COALESCE(c.Notes, '') ||
        ' [عقد قديم محفوظ من جدول Contracts #' || c.ID ||
        '، عميله الأصلي #' || c.ClientId ||
        ' — نوعه ومهندسه غير مسجلين في الأصل، رُبط بأول مهندس للحفظ فقط ويحتاج مراجعة يدوية]' ||
        CASE WHEN c.ProjectAddress IS NOT NULL
                  AND TRIM(c.ProjectAddress) <> ''
             THEN ' عنوان المشروع: ' || c.ProjectAddress ELSE '' END ||
        COALESCE((SELECT ' بنوده: ' || GROUP_CONCAT(
                i.ItemDescription || ' (تكلفة ' || i.Cost ||
                '، أتعاب ' || i.Fees || '، نسبة ' || i.FeesPercentage ||
                '، إجمالي ' || i.ItemTotal || ')', '؛ ')
            FROM ContractItems i WHERE i.ContractId = c.ID), '')),
    c.CreatedDate, c.LastModifiedDate
FROM Contracts c;
");

            migrationBuilder.DropTable(
                name: "ContractItems");

            migrationBuilder.DropTable(
                name: "Contracts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Contracts",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: false),
                    ContractDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrandTotal = table.Column<decimal>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    ProjectAddress = table.Column<string>(type: "TEXT", nullable: true),
                    TotalCost = table.Column<decimal>(type: "TEXT", nullable: false),
                    TotalFees = table.Column<decimal>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contracts", x => x.ID);
                    table.ForeignKey(
                        name: "FK_Contracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ContractItems",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    Cost = table.Column<decimal>(type: "TEXT", nullable: false),
                    Fees = table.Column<decimal>(type: "TEXT", nullable: false),
                    FeesPercentage = table.Column<double>(type: "REAL", nullable: false),
                    ItemDescription = table.Column<string>(type: "TEXT", nullable: false),
                    ItemTotal = table.Column<decimal>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractItems", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ContractItems_Contracts_ContractId",
                        column: x => x.ContractId,
                        principalTable: "Contracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractItems_ContractId",
                table: "ContractItems",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_ClientId",
                table: "Contracts",
                column: "ClientId");
        }
    }
}
