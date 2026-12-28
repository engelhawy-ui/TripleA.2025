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
            // لا حذف لمعاملات مالية: المعاملة المرتبطة بعميل محذوف
            // تُفصل عنه (ClientId قابل للNULL) مع حفظ رقم العميل
            // الأصلي في ملاحظتها للمراجعة اليدوية. الحذف السابق
            // كان يمحو أي معاملة حقيقية يتيمة في قاعدة قديمة، لا
            // التجريبية وحدها.
            migrationBuilder.Sql(@"
                UPDATE Transactions
                SET Notes = TRIM(COALESCE(Notes, '') ||
                        ' [عميل محذوف #' || ClientId ||
                        ' — فُصلت المعاملة عند الترقية وحُفظت للمراجعة]'),
                    ClientId = NULL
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
