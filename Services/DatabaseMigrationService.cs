using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة الترحيل الواحدة (تصحيح سند، الموجة صفر): كل ترحيل
    /// قاعدة في البرنامج يمر هنا — لا Database.Migrate() مباشرة
    /// في أي مكان إنتاجي آخر — حتى لا تتفرع البوابات. البوابة:
    /// عند وجود ترحيلات معلقة على قاعدة قائمة، عدّ الصفوف غير
    /// الصالحة في أعمدة الفلوس أولًا وارفض لو فيه صف مش رقم
    /// (MoneyColumnAuditService)، ثم رحّل. قاعدة جديدة فارغة
    /// لا صفوف فيها فلا بوابة تعطل إنشاءها.
    ///
    /// حارسا سلامة التسلسل (وكيل الترحيلات 2026-12-26) قبل
    /// أي بوابة أو ترحيل، وكلاهما رفض صريح بلا أي تغيير:
    /// 1) سجل الترحيلات يحمل ترحيلًا لا يعرفه هذا الإصدار
    ///    (قاعدة من إصدار أحدث بعد رجوع/تنزيل): GetPendingMigrations
    ///    يتجاهل المجهول صامتًا وكان Migrate سيمر كأن شيئًا لم
    ///    يكن، فيعمل البرنامج الأقدم على مخطط أحدث.
    /// 2) جداول مخطط قائمة بلا أي سجل ترحيلات مطبق (قاعدة
    ///    EnsureCreated أو غريبة): Migrate كان سيصطدم بإنشاء
    ///    جداول موجودة أصلًا برسالة غامضة وربما بعد لمس جزئي،
    ///    فالرفض هنا أوضح وأسلم. الجداول الداخلية وحدها
    ///    (_SyncMeta/_MergeConflicts) لا تُعد مخططًا.
    /// </summary>
    public static class DatabaseMigrationService
    {
        /// <returns>عدد الترحيلات التي كانت معلقة قبل التنفيذ.</returns>
        public static int Migrate(AppDbContext context)
        {
            // ترحيلات SQLite القديمة لا تُشغَّل على PostgreSQL،
            // ومخطط سيرفر البيع المُدار لا يُرقّى من جهاز عميل
            // عند بدء التشغيل: الترقية عمل إداري صريح
            // (MigratePostgresAsAdministrator) بعد نسخة
            // خادمية. هنا تحقق اتصال ومخطط فقط، وفشله يوقف
            // البدء صراحة بلا لمس أي مخطط.
            if ((context.Database.ProviderName ?? string.Empty)
                .Contains("Npgsql", StringComparison.Ordinal))
            {
                if (!context.Database.CanConnect())
                    throw new InvalidOperationException(
                        "تعذّر الاتصال بقاعدة PostgreSQL على " +
                        "السيرفر؛ أُوقف بدء التشغيل ولن تُفتح " +
                        "قاعدة SQLite بديلة صامتًا. تحقق من " +
                        "السيرفر والشبكة وإعدادات الاتصال.");
                RequireKnownPostgresMigrations(context);
                var pendingPostgres = GetPendingMigrations(context);
                if (pendingPostgres.Count > 0)
                    throw new InvalidOperationException(
                        "مخطط PostgreSQL على السيرفر أقدم من هذا " +
                        "الإصدار (ترحيلات معلقة: "
                        + string.Join("، ", pendingPostgres)
                        + "). رقِّ المخطط إداريًا بعد نسخة خادمية " +
                        "ثم أعد التشغيل؛ لن يرحّل جهاز العميل " +
                        "قاعدة مشتركة صامتًا.");
                return 0;
            }

            var applied = context.Database
                .GetAppliedMigrations().ToList();
            var known = new HashSet<string>(
                context.Database.GetMigrations(),
                StringComparer.Ordinal);
            var unknown = applied
                .Where(id => !known.Contains(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException(
                    "أوقفت تحديث قاعدة البيانات: سجل ترحيلاتها يحمل "
                    + "ترحيلات لا يعرفها هذا الإصدار من البرنامج ("
                    + string.Join("، ", unknown)
                    + ")، أي أنها من إصدار أحدث. التشغيل الآن قد "
                    + "يعدّل بيانات بمخطط لا يعرفه هذا الإصدار. "
                    + "حدّث البرنامج أولًا. لم يتم تغيير أي شيء.");

            if (applied.Count == 0)
            {
                var schemaTables = SchemaTablesWithoutHistory(context);
                if (schemaTables.Count > 0)
                    throw new InvalidOperationException(
                        "أوقفت تحديث قاعدة البيانات: فيها جداول "
                        + "مخطط قائمة (مثل "
                        + string.Join("، ", schemaTables.Take(3))
                        + ") بلا أي سجل ترحيلات مطبق، فهي ليست قاعدة "
                        + "أُنشئت بترحيلات البرنامج (EnsureCreated أو "
                        + "ملف غريب). الترحيل فوقها كان سيصطدم بجداول "
                        + "موجودة ويخلط المخططين. لم يتم تغيير أي شيء؛ "
                        + "استعد نسخة احتياطية رسمية أو ابدأ قاعدة "
                        + "جديدة من شاشة أول تشغيل.");
            }

            var pending = context.Database
                .GetPendingMigrations().ToList();
            if (pending.Count > 0
                && context.Database.CanConnect())
            {
                // قاعدة قائمة بجداول: بوابة الفلوس قبل أي ترحيل.
                // ملف غير موجود/فارغ: CanConnect قد ينشئ ملفًا
                // فارغًا بلا جداول، والتدقيق يتخطى الغائب فيمر.
                MoneyColumnAuditService
                    .RequireCleanBeforeMigration(context);
            }
            context.Database.Migrate();
            return pending.Count;
        }

        /// <summary>
        /// ترحيلات معلقة للمزوّد الفعلي: PostgreSQL تقرأ
        /// مجموعة PostgresAppDbContext المنفصلة حتى لو وصل
        /// سياق تشغيل عادي، وSQLite القديمة مجموعتها كما هي.
        /// </summary>
        public static IReadOnlyList<string> GetPendingMigrations(
            AppDbContext context)
        {
            if (!IsPostgres(context)
                || context is PostgresAppDbContext)
                return context.Database.GetPendingMigrations().ToList();
            using var postgres = CreatePostgresContext(context);
            return postgres.Database.GetPendingMigrations().ToList();
        }

        /// <summary>
        /// ترقية مخطط PostgreSQL إداريًا فقط (نشر السيرفر
        /// المُدار أو تجهيز عميل جديد)، بعد نسخة خادمية
        /// مجرّبة. لا تُنادى من بدء تشغيل عميل.
        /// </summary>
        public static int MigratePostgresAsAdministrator(
            AppDbContext context,
            bool adoptExistingSchema = false)
        {
            if (!IsPostgres(context))
                throw new InvalidOperationException(
                    "ترقية PostgreSQL الإدارية على سياق غير " +
                    "PostgreSQL مرفوضة.");
            if (context is PostgresAppDbContext postgres)
            {
                RequireKnownPostgresMigrations(postgres);
                if (adoptExistingSchema)
                    AdoptExistingPostgresSchema(postgres);
                var pending = postgres.Database
                    .GetPendingMigrations().ToList();
                MoneyColumnAuditService
                    .RequireCleanBeforeMigration(postgres);
                postgres.Database.Migrate();
                // جدول ميتا الأسرار خارج نموذج EF تاريخيًا؛ على
                // PostgreSQL يُنشأ هنا إداريًا داخل triplea حتى لا
                // يحتاج جهاز العميل صلاحية DDL.
                postgres.Database.ExecuteSqlRaw(
                    "CREATE TABLE IF NOT EXISTS triplea.\"_SyncMeta\" "
                    + "(\"Key\" text PRIMARY KEY, \"Value\" text)");
                return pending.Count;
            }
            using var derived = CreatePostgresContext(context);
            return MigratePostgresAsAdministrator(
                derived, adoptExistingSchema);
        }

        /// <summary>
        /// تبنّي مخطط PostgreSQL قائم أُنشئ بناسخ الترحيل
        /// (COPY من SQLite) بلا سجل EF: لا يُستدعى إلا صراحة
        /// بعد مطابقة ذهبية، ويتحقق أن كل جداول النموذج
        /// حاضرة في مخطط triplea قبل كتابة سجل الأساس،
        /// وإلا رفض بلا أي تغيير.
        /// </summary>
        private static void AdoptExistingPostgresSchema(
            PostgresAppDbContext context)
        {
            if (context.Database.GetAppliedMigrations().Any())
                return;
            var expected = context.Model.GetEntityTypes()
                .Select(e => e.GetTableName())
                .Where(t => !string.IsNullOrEmpty(t))
                .Select(t => t!)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var present = new HashSet<string>(StringComparer.Ordinal);
            var connection = context.Database.GetDbConnection();
            bool wasOpen = connection.State
                == System.Data.ConnectionState.Open;
            if (!wasOpen)
                connection.Open();
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT table_name FROM information_schema.tables "
                    + "WHERE table_schema = 'triplea' "
                    + "AND table_type = 'BASE TABLE'";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    present.Add(reader.GetString(0));
            }
            finally
            {
                if (!wasOpen)
                    connection.Close();
            }
            if (present.Count == 0)
                return;
            var missing = expected
                .Where(t => !present.Contains(t)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    "تبنّي مخطط PostgreSQL القائم مرفوض: جداول " +
                    "نموذج غائبة (" + string.Join("، ", missing.Take(10))
                    + "). لم يُكتب سجل ترحيلات.");
            var pending = context.Database
                .GetPendingMigrations().ToList();
            context.Database.ExecuteSqlRaw(
                "CREATE SCHEMA IF NOT EXISTS triplea; "
                + "CREATE TABLE IF NOT EXISTS "
                + "triplea.\"__EFMigrationsHistory\" ("
                + "\"MigrationId\" character varying(150) NOT NULL, "
                + "\"ProductVersion\" character varying(32) NOT NULL, "
                + "CONSTRAINT \"PK___EFMigrationsHistory\" "
                + "PRIMARY KEY (\"MigrationId\"))");
            foreach (var migrationId in pending)
            {
                context.Database.ExecuteSqlRaw(
                    "INSERT INTO triplea.\"__EFMigrationsHistory\" "
                    + "(\"MigrationId\", \"ProductVersion\") "
                    + "VALUES ({0}, {1}) "
                    + "ON CONFLICT (\"MigrationId\") DO NOTHING",
                    migrationId, "9.0.8");
            }
        }

        private static void RequireKnownPostgresMigrations(
            AppDbContext context)
        {
            if (context is not PostgresAppDbContext postgres)
            {
                using var derived = CreatePostgresContext(context);
                RequireKnownPostgresMigrations(derived);
                return;
            }
            var known = new HashSet<string>(
                postgres.Database.GetMigrations(),
                StringComparer.Ordinal);
            var unknown = postgres.Database
                .GetAppliedMigrations()
                .Where(id => !known.Contains(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException(
                    "أوقفت التشغيل: سجل ترحيلات PostgreSQL يحمل "
                    + "ترحيلات لا يعرفها هذا الإصدار ("
                    + string.Join("، ", unknown)
                    + ")، أي أن قاعدة السيرفر من إصدار أحدث. "
                    + "حدّث البرنامج أولًا؛ لم يتم تغيير أي شيء.");
        }

        private static bool IsPostgres(AppDbContext context) =>
            (context.Database.ProviderName ?? string.Empty)
                .Contains("Npgsql", StringComparison.Ordinal);

        private static PostgresAppDbContext CreatePostgresContext(
            AppDbContext context)
        {
            var connectionString = context.Database
                .GetConnectionString();
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException(
                    "لا سلسلة اتصال PostgreSQL في سياق التشغيل " +
                    "لبناء سياق الترحيلات.");
            var options =
                new DbContextOptionsBuilder<PostgresAppDbContext>()
                    .UseNpgsql(connectionString, npgsql =>
                        npgsql.MigrationsHistoryTable(
                            "__EFMigrationsHistory", "triplea"))
                    .Options;
            return new PostgresAppDbContext(options);
        }

        /// <summary>
        /// جداول مخطط حقيقية في الملف، مستبعدة جداول EF
        /// الداخلية وجداول المزامنة/الهوية الداخلية وجداول
        /// SQLite النظامية — وجود الداخلية وحدها في ملف جديد
        /// لا يمنع إنشاء القاعدة بالترحيلات.
        /// </summary>
        private static List<string> SchemaTablesWithoutHistory(
            AppDbContext context)
        {
            var tables = new List<string>();
            var connection = context.Database.GetDbConnection();
            bool wasOpen = connection.State
                == System.Data.ConnectionState.Open;
            if (!wasOpen)
                connection.Open();
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT name FROM sqlite_master "
                    + "WHERE type = 'table' "
                    + "AND name NOT LIKE 'sqlite_%' "
                    + "AND name NOT IN ('__EFMigrationsHistory', "
                    + "'__EFMigrationsLock', '_SyncMeta', "
                    + "'_MergeConflicts') "
                    + "ORDER BY name";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    tables.Add(reader.GetString(0));
            }
            finally
            {
                if (!wasOpen)
                    connection.Close();
            }
            return tables;
        }
    }
}
