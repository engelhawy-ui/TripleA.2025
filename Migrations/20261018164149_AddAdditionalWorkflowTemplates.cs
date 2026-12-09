using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddAdditionalWorkflowTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "WorkflowTemplates",
                columns: new[] { "Id", "CreatedAt", "Description", "IsActive", "Name", "Version", "WorkflowTypeId" },
                values: new object[,]
                {
                    { 2, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات التصالح", true, "قالب التصالح الافتراضي", 1, 2 },
                    { 3, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات التغطية التأمينية", true, "قالب التغطية التأمينية الافتراضي", 1, 3 },
                    { 4, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات تصريح الحفر", true, "قالب تصريح الحفر الافتراضي", 1, 4 },
                    { 5, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات جواب التعدين", true, "قالب جواب التعدين الافتراضي", 1, 5 },
                    { 6, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات تقديم الكهرباء", true, "قالب تقديم الكهرباء الافتراضي", 1, 6 },
                    { 7, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), "قالب معياري لمعاملات تقديم المياه", true, "قالب تقديم المياه الافتراضي", 1, 7 }
                });

            migrationBuilder.InsertData(
                table: "WorkflowTemplateStages",
                columns: new[] { "Id", "IsRequired", "Name", "ParentStageId", "SortOrder", "TemplateId", "Weight" },
                values: new object[,]
                {
                    { 5, true, "التحضير والمراجعة", null, 1, 2, 1.0m },
                    { 6, true, "تقديم الطلب", null, 2, 2, 1.0m },
                    { 7, true, "متابعة الطلب", null, 3, 2, 1.0m },
                    { 8, true, "استلام القرار", null, 4, 2, 1.0m },
                    { 9, true, "التحضير", null, 1, 3, 1.0m },
                    { 10, true, "تقديم الطلب", null, 2, 3, 1.0m },
                    { 11, true, "استلام الوثيقة", null, 3, 3, 1.0m },
                    { 12, true, "التحضير", null, 1, 4, 1.0m },
                    { 13, true, "تقديم الطلب", null, 2, 4, 1.0m },
                    { 14, true, "استلام التصريح", null, 3, 4, 1.0m },
                    { 15, true, "التحضير", null, 1, 5, 1.0m },
                    { 16, true, "تقديم الطلب", null, 2, 5, 1.0m },
                    { 17, true, "استلام الجواب", null, 3, 5, 1.0m },
                    { 18, true, "التحضير", null, 1, 6, 1.0m },
                    { 19, true, "تقديم الطلب", null, 2, 6, 1.0m },
                    { 20, true, "التركيب", null, 3, 6, 1.0m },
                    { 21, true, "التحضير", null, 1, 7, 1.0m },
                    { 22, true, "تقديم الطلب", null, 2, 7, 1.0m },
                    { 23, true, "التركيب", null, 3, 7, 1.0m }
                });

            migrationBuilder.InsertData(
                table: "WorkflowTemplateSteps",
                columns: new[] { "Id", "IsRequired", "Name", "SortOrder", "StageId", "Weight" },
                values: new object[,]
                {
                    { 20, true, "مراجعة المستندات", 1, 5, 1.0m },
                    { 21, true, "إعداد الملف", 2, 5, 1.0m },
                    { 22, true, "تقديم للجهة المختصة", 1, 6, 1.0m },
                    { 23, true, "دفع الرسوم", 2, 6, 1.0m },
                    { 24, true, "متابعة المعاينة", 1, 7, 1.0m },
                    { 25, true, "الرد على الملاحظات", 2, 7, 1.0m },
                    { 26, true, "استلام قرار التصالح", 1, 8, 1.0m },
                    { 27, true, "جمع المستندات", 1, 9, 1.0m },
                    { 28, true, "إعداد الطلب", 2, 9, 1.0m },
                    { 29, true, "تقديم لشركة التأمين", 1, 10, 1.0m },
                    { 30, true, "دفع قسط التأمين", 2, 10, 1.0m },
                    { 31, true, "استلام وثيقة التأمين", 1, 11, 1.0m },
                    { 32, true, "جسات التربة", 1, 12, 1.0m },
                    { 33, true, "إعداد المخططات", 2, 12, 1.0m },
                    { 34, true, "تقديم للجهة المختصة", 1, 13, 1.0m },
                    { 35, true, "دفع الرسوم", 2, 13, 1.0m },
                    { 36, true, "استلام تصريح الحفر", 1, 14, 1.0m },
                    { 37, true, "جمع المستندات", 1, 15, 1.0m },
                    { 38, true, "إعداد الطلب", 2, 15, 1.0m },
                    { 39, true, "تقديم لهيئة التعدين", 1, 16, 1.0m },
                    { 40, true, "متابعة الطلب", 2, 16, 1.0m },
                    { 41, true, "استلام جواب التعدين", 1, 17, 1.0m },
                    { 42, true, "جمع المستندات", 1, 18, 1.0m },
                    { 43, true, "إعداد الطلب", 2, 18, 1.0m },
                    { 44, true, "تقديم لشركة الكهرباء", 1, 19, 1.0m },
                    { 45, true, "دفع الرسوم", 2, 19, 1.0m },
                    { 46, true, "جدولة التركيب", 1, 20, 1.0m },
                    { 47, true, "تركيب العداد", 2, 20, 1.0m },
                    { 48, true, "جمع المستندات", 1, 21, 1.0m },
                    { 49, true, "إعداد الطلب", 2, 21, 1.0m },
                    { 50, true, "تقديم لشركة المياه", 1, 22, 1.0m },
                    { 51, true, "دفع الرسوم", 2, 22, 1.0m },
                    { 52, true, "جدولة التركيب", 1, 23, 1.0m },
                    { 53, true, "تركيب العداد", 2, 23, 1.0m }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 20);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 21);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 22);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 23);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 24);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 25);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 26);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 27);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 28);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 29);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 30);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 31);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 32);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 33);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 34);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 35);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 36);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 37);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 38);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 39);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 40);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 41);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 42);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 43);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 44);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 45);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 46);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 47);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 48);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 49);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 50);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 51);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 52);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 53);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 5);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 6);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 7);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 8);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 9);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 10);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 11);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 12);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 13);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 14);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 15);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 16);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 17);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 18);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 19);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 20);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 21);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 22);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplateStages",
                keyColumn: "Id",
                keyValue: 23);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 5);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 6);

            migrationBuilder.DeleteData(
                table: "WorkflowTemplates",
                keyColumn: "Id",
                keyValue: 7);
        }
    }
}
