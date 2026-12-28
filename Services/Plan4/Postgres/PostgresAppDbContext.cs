using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// سياق ترحيلات PostgreSQL: نفس نموذج AppDbContext وحراسه
    /// حرفيًا، ونوع منفصل وحده حتى تكون Migrations PostgreSQL
    /// مجموعة مستقلة (Migrations/Postgres) لا تختلط بترحيلات
    /// SQLite القديمة في التجميع نفسه. التشغيل اليومي يمر
    /// بـAppDbContext.OnConfiguring إلى PostgreSQL أيضًا؛
    /// هذا النوع لخدمة الترحيل وأدوات EF وقت التطوير.
    /// </summary>
    public sealed class PostgresAppDbContext : AppDbContext
    {
        public PostgresAppDbContext()
        {
        }

        public PostgresAppDbContext(
            DbContextOptions<PostgresAppDbContext> options)
            : base(options)
        {
        }
    }

    /// <summary>
    /// مصنع وقت التطوير لتوليد Migrations PostgreSQL:
    /// إعداد البيئة الفعلي إن وُجد، وإلا سلسلة وهمية محلية
    /// بلا اتصال (توليد الترحيل يبني النموذج فقط ولا يفتح
    /// قاعدة). لا سرّ حقيقي في الكود.
    /// </summary>
    public sealed class PostgresAppDbContextDesignFactory
        : IDesignTimeDbContextFactory<PostgresAppDbContext>
    {
        public PostgresAppDbContext CreateDbContext(string[] args)
        {
            var builder =
                new DbContextOptionsBuilder<PostgresAppDbContext>();
            try
            {
                var (settings, secret) = PostgresRuntimeProvider
                    .RequireEffectiveConfiguration();
                PostgresRuntimeProvider.Configure(
                    builder, settings, secret);
            }
            catch (InvalidOperationException)
            {
                builder.UseNpgsql(
                    "Host=localhost;Database=triplea_design;"
                    + "Username=triplea_design;"
                    + "Password=design-time-only");
            }
            return new PostgresAppDbContext(builder.Options);
        }
    }
}
