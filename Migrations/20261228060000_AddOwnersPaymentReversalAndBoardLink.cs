using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// خطة 4 — مهام 57–60 (الموجة الثانية): عكس سداد
    /// قائم PAY بلا حذف (علم وسبب ووقت وصاحب على صف
    /// السداد نفسه)، وربط مستخدم عضو مجلس باتحاد ملاك
    /// واحد (Users.OwnersAssociationId، حذف الاتحاد
    /// المرتبط مقيد). إضافي فقط: لا تعديل ولا حذف لأي
    /// عمود قائم، والسدادات القائمة غير معكوسة افتراضًا.
    /// ملحوظة: ملف Designer ولقطة النموذج يُعاد توليدهما
    /// بأدوات EF عند أول بناء مسموح؛ سمات الاكتشاف هنا
    /// حتى يعمل الترحيل دون انتظار التوليد.
    /// </summary>
    public partial class
        AddOwnersPaymentReversalAndBoardLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(
            MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsReversed",
                table: "OwnersPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReversalReason",
                table: "OwnersPayments",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<System.DateTime>(
                name: "ReversedAtUtc",
                table: "OwnersPayments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReversedByUser",
                table: "OwnersPayments",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnersPayments_ChargeLineId_IsReversed",
                table: "OwnersPayments",
                columns: new[]
                {
                    "ChargeLineId", "IsReversed"
                });

            migrationBuilder.AddColumn<int>(
                name: "OwnersAssociationId",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_OwnersAssociationId",
                table: "Users",
                column: "OwnersAssociationId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_OwnersAssociations_OwnersAssociationId",
                table: "Users",
                column: "OwnersAssociationId",
                principalTable: "OwnersAssociations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(
            MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_OwnersAssociations_OwnersAssociationId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_OwnersAssociationId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "OwnersAssociationId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_OwnersPayments_ChargeLineId_IsReversed",
                table: "OwnersPayments");

            migrationBuilder.DropColumn(
                name: "ReversedByUser",
                table: "OwnersPayments");

            migrationBuilder.DropColumn(
                name: "ReversedAtUtc",
                table: "OwnersPayments");

            migrationBuilder.DropColumn(
                name: "ReversalReason",
                table: "OwnersPayments");

            migrationBuilder.DropColumn(
                name: "IsReversed",
                table: "OwnersPayments");
        }
    }
}
