using Microsoft.EntityFrameworkCore.Migrations;

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// Migration لإصلاح المشكلة رقم 2
    /// تحويل قيم Type النصية ("واردات", "مصروفات") إلى قيم رقمية صحيحة
    /// في جدول Transactions
    /// </summary>
    public partial class FixTransactionTypes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // تحويل "واردات" → 0 (TransactionType.Income)
            migrationBuilder.Sql(@"
                UPDATE Transactions 
                SET Type = 0 
                WHERE Type = 'واردات'
            ");

            // تحويل "مصروفات" → 1 (TransactionType.Expense)
            migrationBuilder.Sql(@"
                UPDATE Transactions 
                SET Type = 1 
                WHERE Type = 'مصروفات'
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // عكس التغييرات إذا احتجت Rollback
            migrationBuilder.Sql(@"
                UPDATE Transactions SET Type = 'واردات' WHERE Type = 0
            ");
            migrationBuilder.Sql(@"
                UPDATE Transactions SET Type = 'مصروفات' WHERE Type = 1
            ");
        }
    }
}
