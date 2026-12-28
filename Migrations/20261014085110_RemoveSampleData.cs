using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSampleData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // حذف محروس للبيانات التجريبية وحدها: الحذف السابق
            // بالمفتاح فقط كان يمحو عميلًا/مهندسًا/معاملة حقيقية
            // تحمل نفس الرقم (1-3) في قاعدة قديمة، وبتسلسل FK
            // يمحو عقودها ودفعاتها معها. الآن لا يُحذف صف إلا
            // بمطابقته حرفيًا لقيم العينة وبغياب أي ارتباط به؛
            // ما عداه يبقى كما هو.
            migrationBuilder.Sql(@"
DELETE FROM Transactions
WHERE (ID = 1 AND ClientId = 1 AND CAST(Amount AS REAL) = 1500
       AND Item = 'دفعة أولى' AND Notes = 'دفعة مقدمة للعميل الأول'
    OR ID = 2 AND ClientId = 1 AND CAST(Amount AS REAL) = 500
       AND Item = 'مصروفات شراء' AND Notes = 'شراء مواد للعميل الأول'
    OR ID = 3 AND ClientId = 2 AND CAST(Amount AS REAL) = 2000
       AND Item = 'دفعة ثانية' AND Notes = 'دفعة لخدمة العميل الثاني')
  AND NOT EXISTS (SELECT 1 FROM ContractPayments cp
                  WHERE cp.TransactionId = Transactions.ID);

DELETE FROM LicenseCostItems
WHERE (Id = 1 AND ItemName = 'طول السور' AND CAST(UnitPrice AS REAL) = 50)
   OR (Id = 2 AND ItemName = 'مسطح البدروم' AND CAST(UnitPrice AS REAL) = 200)
   OR (Id = 3 AND ItemName = 'مسطح الميزانين' AND CAST(UnitPrice AS REAL) = 180)
   OR (Id = 4 AND ItemName = 'مسطح الدور الارضي' AND CAST(UnitPrice AS REAL) = 250)
   OR (Id = 5 AND ItemName = 'مسطح الدور المتكرر' AND CAST(UnitPrice AS REAL) = 220)
   OR (Id = 6 AND ItemName = 'غرف السطح' AND CAST(UnitPrice AS REAL) = 150)
   OR (Id = 7 AND ItemName = 'الخزان الارضي' AND CAST(UnitPrice AS REAL) = 5000);

DELETE FROM Clients
WHERE ((ID = 1 AND ClientCode = 'C001' AND OwnerName = 'العميل الأول'
        AND PhoneNumber = '01012345678' AND IDCardNumber = '12345678901234')
    OR (ID = 2 AND ClientCode = 'C002' AND OwnerName = 'العميل الثاني'
        AND PhoneNumber = '01123456789' AND IDCardNumber = '98765432109876')
    OR (ID = 3 AND ClientCode = 'C003' AND OwnerName = 'العميل الثالث'
        AND PhoneNumber = '01234567890' AND IDCardNumber = '11223344556677'))
  AND NOT EXISTS (SELECT 1 FROM Transactions x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM NewContracts x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM ContractPayments x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM LandLicenseContracts x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM SupervisionContracts x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM ProfessionalLicenseContracts x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM ProfessionalSupervisionContracts x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM PurchaseInvoices x WHERE x.ClientId = Clients.ID)
  AND NOT EXISTS (SELECT 1 FROM SupplierPayments x WHERE x.CustomerId = Clients.ID);

DELETE FROM Engineers
WHERE Id = 1 AND Name = 'م. أحمد محمود'
  AND EngineeringRegistry = '12345/2020'
  AND SyndicateRegistration = 'نقابة المهندسين المصرية - 54321'
  AND NOT EXISTS (SELECT 1 FROM Clients x WHERE x.EngineerId = Engineers.Id)
  AND NOT EXISTS (SELECT 1 FROM NewContracts x WHERE x.EngineerId = Engineers.Id)
  AND NOT EXISTS (SELECT 1 FROM LandLicenseContracts x WHERE x.EngineerId = Engineers.Id)
  AND NOT EXISTS (SELECT 1 FROM SupervisionContracts x WHERE x.EngineerId = Engineers.Id)
  AND NOT EXISTS (SELECT 1 FROM ProfessionalLicenseContracts x WHERE x.EngineerId = Engineers.Id)
  AND NOT EXISTS (SELECT 1 FROM ProfessionalSupervisionContracts x WHERE x.EngineerId = Engineers.Id);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Clients",
                columns: new[] { "ID", "Address", "AgentName", "Balance", "BasementCount", "CityAndGovernorate", "ClientCode", "DistrictNumber", "EngineerId", "GroundFloor", "HasMezzanineFloor", "HasWaterTank", "IDCardNumber", "LandArea", "LandLength", "LandWidth", "Model", "NeighborhoodNumber", "OwnerName", "PhoneNumber", "PieceCity", "PieceGovernorate", "PieceNumber", "Profession", "RepeatedFloors", "RoofRooms", "UrbanEmail", "UrbanLandCode", "UrbanMotherName", "UrbanPassword", "UrbanUsername" },
                values: new object[,]
                {
                    { 1, "شارع الحرية", null, 0m, 1, "القاهرة", "C001", "منطقة 10", null, 1, false, true, "12345678901234", 200m, 20m, 10m, "أ", "حي النخيل", "العميل الأول", "01012345678", null, null, "أ", "مهندس", 3, 1, null, null, null, null, null },
                    { 2, "طريق الكورنيش", null, 0m, 0, "الإسكندرية", "C002", "20", null, 1, true, false, "98765432109876", 300m, 15m, 20m, "ب", "حي الزهور", "العميل الثاني", "01123456789", null, null, "متميز", "طبيب", 5, 0, null, null, null, null, null },
                    { 3, "شارع النيل", null, 0m, 2, "الجيزة", "C003", "30", null, 1, true, true, "11223344556677", 250m, 25m, 10m, "ج1", "حي الأهرام", "العميل الثالث", "01234567890", null, null, "ج1", "محاسب", 4, 2, null, null, null, null, null }
                });

            migrationBuilder.InsertData(
                table: "Engineers",
                columns: new[] { "Id", "Address", "CityAndGovernorate", "EngineeringRegistry", "IDCardNumber", "Name", "OfficeAddress", "PhoneNumber", "SignatureImagePath", "StampImagePath", "SyndicateRegistration", "TaxCardNumber" },
                values: new object[] { 1, null, null, "12345/2020", null, "م. أحمد محمود", null, null, null, null, "نقابة المهندسين المصرية - 54321", null });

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

            migrationBuilder.InsertData(
                table: "Transactions",
                columns: new[] { "ID", "Amount", "ClientId", "Date", "EmployeeId", "FromAccount", "Item", "Notes", "Operation", "PaymentCode", "PaymentStatus", "PurchaseInvoiceId", "ToAccount", "Type" },
                values: new object[,]
                {
                    { 1, 1500.00m, 1, new DateTime(2024, 1, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), null, "", "دفعة أولى", "دفعة مقدمة للعميل الأول", "", "", null, null, "", 0 },
                    { 2, 500.00m, 1, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), null, "", "مصروفات شراء", "شراء مواد للعميل الأول", "", "", null, null, "", 1 },
                    { 3, 2000.00m, 2, new DateTime(2024, 3, 10, 0, 0, 0, 0, DateTimeKind.Unspecified), null, "", "دفعة ثانية", "دفعة لخدمة العميل الثاني", "", "", null, null, "", 0 }
                });
        }
    }
}
