using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// البوابة الوحيدة للـSQL الخام في الإنتاج (راتشت جودة
    /// 2026-12-26: لا مواقع جديدة). المواقع الأربعة المشروعة
    /// القائمة كلها تمر من هنا بنصوصها نفسها بلا تغيير:
    /// إعادة تسمية مفتاح CashFlowPlanItems، بذر أسعار
    /// التراخيص idempotent، قفل pg_advisory_xact_lock
    /// لبوابة Plan4، وPRAGMA wal_checkpoint قبل الخروج.
    /// أي SQL خام جديد يُراجع هنا أولًا: نص ثابت في الكود
    /// وقيم بمعاملات {0} فقط — لا دمج نصوص من مدخلات أبدًا.
    /// </summary>
    internal static class RawSqlGateway
    {
        internal static int Run(DbContext db, string sql,
            params object[] parameters)
            => db.Database.ExecuteSqlRaw(sql, parameters);

        internal static Task<int> RunAsync(DbContext db, string sql,
            object[] parameters, CancellationToken cancellationToken)
            => db.Database.ExecuteSqlRawAsync(
                sql, parameters, cancellationToken);
    }
}
