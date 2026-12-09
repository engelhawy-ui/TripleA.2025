using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class SeedWorkflowData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "WorkflowTypes",
                columns: new[] { "Id", "CreatedAt", "Description", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "ترخيص البناء والهدم", true, "ترخيص" },
                    { 2, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "تقنين أوضاع المباني المخالفة", true, "تصالح" },
                    { 3, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "تغطية تأمينية للمباني", true, "إعادة التغطية التأمينية" },
                    { 4, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "تصريح حفر الأساسات", true, "تصريح الحفر" },
                    { 5, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "جواب رد من هيئة التعدين", true, "جواب التعدين" },
                    { 6, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "طلب تقدم كهرباء للعقار", true, "تقديم الكهرباء" },
                    { 7, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "طلب تقدم مياه للعقار", true, "تقديم المياه" }
                });

            migrationBuilder.InsertData(
                table: "WorkflowTemplates",
                columns: new[] { "Id", "CreatedAt", "Description", "IsActive", "Name", "Version", "WorkflowTypeId" },
                values: new object[] { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات الترخيص", true, "قالب الترخيص الافتراضي", 1, 1 });

            migrationBuilder.InsertData(
                table: "WorkflowTemplateStages",
                columns: new[] { "Id", "IsRequired", "Name", "ParentStageId", "SortOrder", "TemplateId", "Weight" },
                values: new object[,]
                {
                    { 1, true, "التجهيز والتصميم الفني", null, 1, 1, 1.0m },
                    { 2, true, "بيان الصلاحية", null, 2, 1, 1.0m },
                    { 3, true, "المجمعه العشرية", null, 3, 1, 1.0m },
                    { 4, true, "تجهيز ملف الترخيص", null, 4, 1, 1.0m }
                });

            migrationBuilder.InsertData(
                table: "WorkflowTemplateSteps",
                columns: new[] { "Id", "IsRequired", "Name", "SortOrder", "StageId", "Weight" },
                values: new object[,]
                {
                    { 1, true, "التصميم المعماري", 1, 1, 1.0m },
                    { 2, true, "التصميم الإنشائي", 2, 1, 1.0m },
                    { 3, true, "جسات التربة", 3, 1, 1.0m },
                    { 4, true, "طباعة اللوحات", 4, 1, 1.0m },
                    { 5, true, "الموقف التنفيذي", 5, 1, 1.0m },
                    { 6, true, "تقديم الطلب", 1, 2, 1.0m },
                    { 7, true, "استلام الطلب", 2, 2, 1.0m },
                    { 8, true, "تقديم الطلب", 1, 3, 1.0m },
                    { 9, true, "متابعة الطلب", 2, 3, 1.0m },
                    { 10, true, "دفع الرسوم", 3, 3, 1.0m },
                    { 11, true, "عمل التعديلات", 4, 3, 1.0m },
                    { 12, true, "استلام الطلب", 5, 3, 1.0m },
                    { 13, true, "طباعة اللوحات", 1, 4, 1.0m },
                    { 14, true, "الموقف التنفيذي", 2, 4, 1.0m },
                    { 15, true, "تجهيز ملف الترخيص", 3, 4, 1.0m },
                    { 16, true, "رفع الأوراق أونلاين", 4, 4, 1.0m },
                    { 17, true, "تقديم الملف الورقي", 5, 4, 1.0m },
                    { 18, true, "دفع رسوم الترخيص", 6, 4, 1.0m },
                    { 19, true, "استلام الترخيص", 7, 4, 1.0m }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 5);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 6);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 7);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 8);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 9);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 10);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 11);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 12);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 13);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 14);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 15);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 16);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 17);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 18);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 19);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 5);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 6);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 7);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "WorkflowTypes",
                keyColumn: "Id",
                keyValue: 1);
        }
    }
}
