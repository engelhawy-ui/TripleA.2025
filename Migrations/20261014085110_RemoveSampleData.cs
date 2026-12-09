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
            migrationBuilder.DeleteData(
                table: "Clients",
                keyColumn: "ID",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "Engineers",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 5);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 6);

            migrationBuilder.DeleteData(
                table: "LicenseCostItems",
                keyColumn: "Id",
                keyValue: 7);

            migrationBuilder.DeleteData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "Transactions",
                keyColumn: "ID",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "Clients",
                keyColumn: "ID",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "Clients",
                keyColumn: "ID",
                keyValue: 2);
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
