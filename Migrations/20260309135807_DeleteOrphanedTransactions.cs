using Microsoft.EntityFrameworkCore.Migrations;

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// Migration لإصلاح المشكلة رقم 4
    /// حذف 27 معاملة تجريبية مرتبطة بعملاء محذوفين (IDs: 1,2,3,4,5,8)
    /// </summary>
    public partial class DeleteOrphanedTransactions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DELETE FROM Transactions 
                WHERE ClientId IS NOT NULL 
                AND ClientId NOT IN (SELECT ID FROM Clients)
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // لا يمكن استعادة البيانات المحذوفة
            // إذا احتجت للرجوع، استخدم النسخة الاحتياطية
        }
    }
}
