using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountingNoteTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TemplateName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    TemplateContent = table.Column<string>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingNoteTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClientModelConfigurations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ModelName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    DefaultGroundFloorArea = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultRepeatedFloorArea = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultMezzanineArea = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultBasementArea = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultRoofRoomsArea = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultWaterTankArea = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultFenceLength = table.Column<decimal>(type: "TEXT", nullable: false),
                    HasMezzanineFloor = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientModelConfigurations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Employees",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    JobTitle = table.Column<string>(type: "TEXT", nullable: true),
                    BaseSalary = table.Column<decimal>(type: "TEXT", nullable: false),
                    NetSalary = table.Column<decimal>(type: "TEXT", nullable: false),
                    HireDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PhoneNumber = table.Column<string>(type: "TEXT", nullable: true),
                    IdCardNumber = table.Column<string>(type: "TEXT", nullable: true),
                    Email = table.Column<string>(type: "TEXT", nullable: true),
                    InsuranceNumber = table.Column<string>(type: "TEXT", nullable: true),
                    BankAccountNumber = table.Column<string>(type: "TEXT", nullable: true),
                    Address = table.Column<string>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    OrganizationalStructure = table.Column<string>(type: "TEXT", nullable: true),
                    Permissions = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employees", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Engineers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    EngineeringRegistry = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    SyndicateRegistration = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    StampImagePath = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SignatureImagePath = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    IDCardNumber = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CityAndGovernorate = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    PhoneNumber = table.Column<string>(type: "TEXT", nullable: true),
                    TaxCardNumber = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Engineers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LicenseCostItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenseCostItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OfficeExpenses",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    Category = table.Column<string>(type: "TEXT", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", nullable: false),
                    Receiver = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfficeExpenses", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "SuppliersOrContractors",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    PhoneNumber = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    TaxNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    BankDetails = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SuppliersOrContractors", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "TreasuryTransactions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    FromAccount = table.Column<string>(type: "TEXT", nullable: true),
                    ToAccount = table.Column<string>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    EmployeeId = table.Column<int>(type: "INTEGER", nullable: true),
                    RelatedAccountId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TreasuryTransactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TreasuryTransactions_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Username = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    PasswordHash = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    EmployeeId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Users_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Clients",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ClientCode = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerName = table.Column<string>(type: "TEXT", nullable: false),
                    AgentName = table.Column<string>(type: "TEXT", nullable: true),
                    PhoneNumber = table.Column<string>(type: "TEXT", nullable: true),
                    IDCardNumber = table.Column<string>(type: "TEXT", nullable: true),
                    Address = table.Column<string>(type: "TEXT", nullable: true),
                    CityAndGovernorate = table.Column<string>(type: "TEXT", nullable: true),
                    Profession = table.Column<string>(type: "TEXT", nullable: true),
                    PieceNumber = table.Column<string>(type: "TEXT", nullable: true),
                    NeighborhoodNumber = table.Column<string>(type: "TEXT", nullable: true),
                    DistrictNumber = table.Column<string>(type: "TEXT", nullable: true),
                    Model = table.Column<string>(type: "TEXT", nullable: true),
                    BasementCount = table.Column<int>(type: "INTEGER", nullable: true),
                    GroundFloor = table.Column<int>(type: "INTEGER", nullable: false),
                    RepeatedFloors = table.Column<int>(type: "INTEGER", nullable: true),
                    RoofRooms = table.Column<int>(type: "INTEGER", nullable: true),
                    HasWaterTank = table.Column<bool>(type: "INTEGER", nullable: false),
                    HasMezzanineFloor = table.Column<bool>(type: "INTEGER", nullable: false),
                    LandArea = table.Column<decimal>(type: "TEXT", nullable: true),
                    LandLength = table.Column<decimal>(type: "TEXT", nullable: true),
                    LandWidth = table.Column<decimal>(type: "TEXT", nullable: true),
                    PieceCity = table.Column<string>(type: "TEXT", nullable: true),
                    PieceGovernorate = table.Column<string>(type: "TEXT", nullable: true),
                    EngineerId = table.Column<int>(type: "INTEGER", nullable: true),
                    UrbanUsername = table.Column<string>(type: "TEXT", nullable: true),
                    UrbanPassword = table.Column<string>(type: "TEXT", nullable: true),
                    UrbanMotherName = table.Column<string>(type: "TEXT", nullable: true),
                    UrbanEmail = table.Column<string>(type: "TEXT", nullable: true),
                    UrbanLandCode = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Clients", x => x.ID);
                    table.ForeignKey(
                        name: "FK_Clients_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PurchaseInvoices",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    InvoiceNumber = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    InvoiceDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SupplierOrContractorId = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: true),
                    TotalAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    IsPaid = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoices", x => x.ID);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoices_SuppliersOrContractors_SupplierOrContractorId",
                        column: x => x.SupplierOrContractorId,
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Transactions",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Item = table.Column<string>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    Type = table.Column<string>(type: "TEXT", nullable: false),
                    FromAccount = table.Column<string>(type: "TEXT", nullable: false),
                    ToAccount = table.Column<string>(type: "TEXT", nullable: false),
                    Operation = table.Column<string>(type: "TEXT", nullable: false),
                    Employee = table.Column<string>(type: "TEXT", nullable: false),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Transactions", x => x.ID);
                    table.ForeignKey(
                        name: "FK_Transactions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseInvoiceItems",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PurchaseInvoiceId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemDescription = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoiceItems", x => x.ID);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItems_PurchaseInvoices_PurchaseInvoiceId",
                        column: x => x.PurchaseInvoiceId,
                        principalTable: "PurchaseInvoices",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupplierPayments",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupplierOrContractorId = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    PaymentDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    PurchaseInvoiceId = table.Column<int>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CustomerId = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomerName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    TransactionNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    EmployeeId = table.Column<int>(type: "INTEGER", nullable: true),
                    EmployeeName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierPayments", x => x.ID);
                    table.ForeignKey(
                        name: "FK_SupplierPayments_Clients_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupplierPayments_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SupplierPayments_PurchaseInvoices_PurchaseInvoiceId",
                        column: x => x.PurchaseInvoiceId,
                        principalTable: "PurchaseInvoices",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SupplierPayments_SuppliersOrContractors_SupplierOrContractorId",
                        column: x => x.SupplierOrContractorId,
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "AccountingNoteTemplates",
                columns: new[] { "Id", "LastModifiedDate", "TemplateContent", "TemplateName" },
                values: new object[] { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نوتة الحسابات الانشائية\n\nبناء عمارة مكونة من :\nملك السيد/ة :- [اسم المالك]\nرقم القطعة [رقم القطعة] - المجاورة [رقم المجاورة] - الحي [رقم الحي]\nمدينة: [المدينة] - محافظة: [المحافظة]\n[نوع المشروع]", "نوتة الحسابات الانشائية" });

            migrationBuilder.InsertData(
                table: "ClientModelConfigurations",
                columns: new[] { "Id", "DefaultBasementArea", "DefaultFenceLength", "DefaultGroundFloorArea", "DefaultMezzanineArea", "DefaultRepeatedFloorArea", "DefaultRoofRoomsArea", "DefaultWaterTankArea", "HasMezzanineFloor", "LastUpdated", "ModelName" },
                values: new object[,]
                {
                    { 1, 80.00m, 40.00m, 150.00m, 0.00m, 120.00m, 30.00m, 0.00m, false, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نموذج أ" },
                    { 2, 100.00m, 50.00m, 200.00m, 50.00m, 180.00m, 40.00m, 10.00m, true, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نموذج ب" },
                    { 3, 0.00m, 35.00m, 120.00m, 0.00m, 100.00m, 25.00m, 0.00m, false, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "نموذج ج" }
                });

            migrationBuilder.InsertData(
                table: "Clients",
                columns: new[] { "ID", "Address", "AgentName", "BasementCount", "CityAndGovernorate", "ClientCode", "DistrictNumber", "EngineerId", "GroundFloor", "HasMezzanineFloor", "HasWaterTank", "IDCardNumber", "LandArea", "LandLength", "LandWidth", "Model", "NeighborhoodNumber", "OwnerName", "PhoneNumber", "PieceCity", "PieceGovernorate", "PieceNumber", "Profession", "RepeatedFloors", "RoofRooms", "UrbanEmail", "UrbanLandCode", "UrbanMotherName", "UrbanPassword", "UrbanUsername" },
                values: new object[,]
                {
                    { 1, "شارع الحرية", null, 1, "القاهرة", "C001", "منطقة 10", null, 1, false, true, "12345678901234", 200m, 20m, 10m, "أ", "حي النخيل", "العميل الأول", "01012345678", null, null, "أ", "مهندس", 3, 1, null, null, null, null, null },
                    { 2, "طريق الكورنيش", null, 0, "الإسكندرية", "C002", "20", null, 1, true, false, "98765432109876", 300m, 15m, 20m, "ب", "حي الزهور", "العميل الثاني", "01123456789", null, null, "متميز", "طبيب", 5, 0, null, null, null, null, null },
                    { 3, "شارع النيل", null, 2, "الجيزة", "C003", "30", null, 1, true, true, "11223344556677", 250m, 25m, 10m, "ج1", "حي الأهرام", "العميل الثالث", "01234567890", null, null, "ج1", "محاسب", 4, 2, null, null, null, null, null }
                });

            migrationBuilder.InsertData(
                table: "Engineers",
                columns: new[] { "Id", "Address", "CityAndGovernorate", "EngineeringRegistry", "IDCardNumber", "Name", "PhoneNumber", "SignatureImagePath", "StampImagePath", "SyndicateRegistration", "TaxCardNumber" },
                values: new object[] { 1, null, null, "12345/2020", null, "م. أحمد محمود", null, null, null, "نقابة المهندسين المصرية - 54321", null });

            migrationBuilder.InsertData(
                table: "LicenseCostItems",
                columns: new[] { "Id", "ItemName", "LastUpdated", "UnitPrice" },
                values: new object[,]
                {
                    { 1, "طول السور", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 50.00m },
                    { 2, "مسطح البدروم", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 200.00m },
                    { 3, "مسطح الميزانين", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 180.00m },
                    { 4, "مسطح الدور الارضي", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 250.00m },
                    { 5, "مسطح الدور المتكرر", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 220.00m },
                    { 6, "غرف السطح", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 150.00m },
                    { 7, "الخزان الارضي", new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), 5000.00m }
                });

            // لا زرع لحسابات مستخدمين (2026-12-26): كان هنا
            // InsertData لثلاثة حسابات بهاشات كلمات مرور ثابتة
            // معروفة، فتبدأ كل قاعدة جديدة بحساب مدير معروف كلمة
            // المرور ولا يزول إلا بتدقيق وقت التشغيل. الآن تبدأ
            // القاعدة الجديدة بلا مستخدمين، ومديرها الأول يُنشأ
            // من شاشة أول تشغيل بكلمة يختارها صاحب البرنامج
            // (FirstRunAdminService). قواعد طبّقت هذا الترحيل
            // لا تتأثر: EF يطابق السجل بالمعرّف فقط ولا يعيد
            // تشغيل الجسم، وحساباتها القائمة كما هي يعالج
            // الافتراضيَّ منها DefaultAccountGuard عند بدء
            // التشغيل. ملفات Designer التاريخية ما زالت تحمل
            // HasData القديم كبيانات نموذج هدف فقط؛ لا تُنفَّذ
            // عند Migrate (العمليات في Up وحدها).

            migrationBuilder.InsertData(
                table: "Transactions",
                columns: new[] { "ID", "Amount", "ClientId", "Date", "Employee", "FromAccount", "Item", "Notes", "Operation", "ToAccount", "Type" },
                values: new object[,]
                {
                    { 1, 1500.00m, 1, new DateTime(2024, 1, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), "", "", "دفعة أولى", "دفعة مقدمة للعميل الأول", "", "", "واردات" },
                    { 2, 500.00m, 1, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "", "", "مصروفات شراء", "شراء مواد للعميل الأول", "", "", "مصروفات" },
                    { 3, 2000.00m, 2, new DateTime(2024, 3, 10, 0, 0, 0, 0, DateTimeKind.Unspecified), "", "", "دفعة ثانية", "دفعة لخدمة العميل الثاني", "", "", "واردات" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Clients_EngineerId",
                table: "Clients",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItems_PurchaseInvoiceId",
                table: "PurchaseInvoiceItems",
                column: "PurchaseInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_ClientId",
                table: "PurchaseInvoices",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SupplierOrContractorId",
                table: "PurchaseInvoices",
                column: "SupplierOrContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_CustomerId",
                table: "SupplierPayments",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_EmployeeId",
                table: "SupplierPayments",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_PurchaseInvoiceId",
                table: "SupplierPayments",
                column: "PurchaseInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_SupplierOrContractorId",
                table: "SupplierPayments",
                column: "SupplierOrContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ClientId",
                table: "Transactions",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_EmployeeId",
                table: "TreasuryTransactions",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_EmployeeId",
                table: "Users",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Username",
                table: "Users",
                column: "Username",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountingNoteTemplates");

            migrationBuilder.DropTable(
                name: "ClientModelConfigurations");

            migrationBuilder.DropTable(
                name: "LicenseCostItems");

            migrationBuilder.DropTable(
                name: "OfficeExpenses");

            migrationBuilder.DropTable(
                name: "PurchaseInvoiceItems");

            migrationBuilder.DropTable(
                name: "SupplierPayments");

            migrationBuilder.DropTable(
                name: "Transactions");

            migrationBuilder.DropTable(
                name: "TreasuryTransactions");

            migrationBuilder.DropTable(
                name: "Users");

            migrationBuilder.DropTable(
                name: "PurchaseInvoices");

            migrationBuilder.DropTable(
                name: "Employees");

            migrationBuilder.DropTable(
                name: "Clients");

            migrationBuilder.DropTable(
                name: "SuppliersOrContractors");

            migrationBuilder.DropTable(
                name: "Engineers");
        }
    }
}
