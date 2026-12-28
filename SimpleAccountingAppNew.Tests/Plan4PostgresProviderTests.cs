using System;
using System.Linq;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 3 PostgreSQL: تجريد مزوّد القاعدة
    /// (SQLite الحالي/PostgreSQL المخطط)، سلسلة اتصال آمنة
    /// بلا أسرار، خطة Npgsql بلا إضافة حزمة، وفحص جاهزية
    /// تجربة/قطع. منطق نقي بلا اتصال ولا بيانات حقيقية.
    /// </summary>
    public class Plan4PostgresProviderTests
    {
        private static PostgresConnectionPlan ValidPostgres(
            string host = "db.example.local",
            PgSslModePlan ssl = PgSslModePlan.VerifyFull) => new(
                host, "triplea", "triplea_app", SslMode: ssl);

        private static PgProviderReadinessInput PostgresInput(
            PostgresConnectionPlan? plan = null,
            bool package = true,
            bool migrations = true,
            bool audit = true,
            bool migrationPlan = true,
            bool reconciliation = true,
            bool backup = true,
            bool restore = true,
            bool trial = true) => new(
                DatabaseProviderKind.PostgreSql,
                Postgres: plan ?? ValidPostgres(),
                NpgsqlPackageReferenced: package,
                SeparatePostgresMigrationsReady: migrations,
                ModelAuditReady: audit,
                MigrationPlanExecutable: migrationPlan,
                ReconciliationReady: reconciliation,
                BackupVerified: backup,
                RestoreDrillVerified: restore,
                DisposableTrialConnectionPassed: trial);

        private static bool HasCode(
            PgProviderReadinessResult result, string code) =>
            result.Findings.Any(f => f.Code == code);

        // ---------- كتالوج المزوّدين والتجريد ----------

        [Fact]
        public void Catalog_PostgresIsProductionDefault_SqliteLegacyOnly()
        {
            // قرار 2026-12-28: PostgreSQL أساس إنتاج البيع
            // المُدار، وSQLite مسار قديم/استيراد فقط.
            Assert.Equal(DatabaseProviderKind.PostgreSql,
                DatabaseProviderCatalog.DefaultKind);
            Assert.Equal(2, DatabaseProviderCatalog.All.Count);

            var sqlite = DatabaseProviderCatalog.Get(
                DatabaseProviderKind.Sqlite);
            Assert.False(sqlite.IsCurrentRuntimeDefault);
            Assert.True(sqlite.IsPlannedOnly);
            Assert.False(sqlite.Capabilities.ConcurrentWriters);

            var postgres = DatabaseProviderCatalog.Get(
                DatabaseProviderKind.PostgreSql);
            Assert.True(postgres.IsCurrentRuntimeDefault);
            Assert.False(postgres.IsPlannedOnly);
            Assert.True(postgres.Capabilities.ConcurrentWriters);
            Assert.True(postgres.Capabilities.Schemas);
            Assert.True(postgres.Capabilities.Sequences);
            Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL",
                postgres.EfCoreProviderPackageId);
            Assert.Equal("Npgsql", postgres.AdoNetProviderPackageId);
        }

        [Theory]
        [InlineData(null, DatabaseProviderKind.PostgreSql)]
        [InlineData("", DatabaseProviderKind.PostgreSql)]
        [InlineData("sqlite", DatabaseProviderKind.Sqlite)]
        [InlineData("SQLite", DatabaseProviderKind.Sqlite)]
        [InlineData("postgres", DatabaseProviderKind.PostgreSql)]
        [InlineData("PostgreSQL", DatabaseProviderKind.PostgreSql)]
        [InlineData("pgsql", DatabaseProviderKind.PostgreSql)]
        public void TryParse_KnownNamesAndEmptyDefault(
            string? text, DatabaseProviderKind expected)
        {
            Assert.True(DatabaseProviderCatalog.TryParse(text, out var kind));
            Assert.Equal(expected, kind);
        }

        [Fact]
        public void TryParse_UnknownProvider_IsRejectedNotGuessed()
        {
            Assert.False(DatabaseProviderCatalog.TryParse(
                "mysql", out var kind));
            Assert.Equal(DatabaseProviderKind.PostgreSql, kind);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DatabaseProviderCatalog.Get((DatabaseProviderKind)99));
        }

        [Fact]
        public void BothPlans_ShareConnectionPlanAbstraction()
        {
            IDatabaseConnectionPlan sqlite =
                new SqliteConnectionPlan("database.db");
            IDatabaseConnectionPlan postgres = ValidPostgres();

            Assert.Equal(DatabaseProviderKind.Sqlite, sqlite.Kind);
            Assert.Equal(DatabaseProviderKind.PostgreSql, postgres.Kind);
            Assert.Empty(sqlite.Validate());
            Assert.Empty(postgres.Validate());
        }

        // ---------- SQLite: سلسلة آمنة ----------

        [Fact]
        public void Sqlite_SafeConnectionString_HasForeignKeysNoSecret()
        {
            var plan = new SqliteConnectionPlan(
                @"C:\Users\someone\AppData\Local\TripleA_UserData\database.db");
            var text = plan.BuildSafeConnectionString();

            Assert.Contains("Foreign Keys=True", text);
            Assert.Contains("Mode=ReadWriteCreate", text);
            Assert.DoesNotContain("Password", text,
                StringComparison.OrdinalIgnoreCase);
            Assert.False(PgConnectionStringSafety.ContainsInlineSecret(text));
            // الملخص والطباعة: اسم الملف فقط، لا مسار مستخدم.
            Assert.Contains("database.db", plan.RedactedSummary());
            Assert.DoesNotContain("someone", plan.ToString());
        }

        [Fact]
        public void Sqlite_ForeignKeysOff_OrInjectionPath_IsInvalid()
        {
            Assert.NotEmpty(new SqliteConnectionPlan(
                "database.db", ForeignKeys: false).Validate());
            Assert.NotEmpty(new SqliteConnectionPlan(
                "database.db;Password=secret").Validate());
            Assert.NotEmpty(new SqliteConnectionPlan("").Validate());
            Assert.Throws<InvalidOperationException>(() =>
                new SqliteConnectionPlan(
                    "database.db;Password=secret")
                    .BuildSafeConnectionString());
        }

        // ---------- PostgreSQL: سلسلة آمنة بلا أسرار ----------

        [Fact]
        public void Postgres_SafeConnectionString_NeverCarriesSecret()
        {
            var plan = ValidPostgres();
            var text = plan.BuildSafeConnectionString();

            Assert.Contains("Host=db.example.local", text);
            Assert.Contains("Port=5432", text);
            Assert.Contains("Database=triplea", text);
            Assert.Contains("SSL Mode=VerifyFull", text);
            Assert.Contains("Application Name=TRIPLE.A", text);
            // لا مفتاح كلمة مرور أصلًا، ولا مرجع السرّ نفسه.
            Assert.DoesNotContain("Password", text,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TRIPLEA_POSTGRES_PASSWORD", text);
            Assert.False(PgConnectionStringSafety.ContainsInlineSecret(text));
            Assert.True(plan.RequiresRuntimeSecretInjection);
            // الطباعة الافتراضية: لا مستخدم ولا مرجع سرّ.
            Assert.DoesNotContain("triplea_app", plan.ToString());
            Assert.DoesNotContain(
                "TRIPLEA_POSTGRES_PASSWORD", plan.ToString());
        }

        [Fact]
        public void Postgres_SearchPath_IncludedOnlyWhenSetAndValid()
        {
            var withPath = ValidPostgres() with
            {
                SearchPath = "triplea, public"
            };
            Assert.Empty(withPath.Validate());
            Assert.Contains("Search Path=triplea, public",
                withPath.BuildSafeConnectionString());
            Assert.DoesNotContain("Search Path",
                ValidPostgres().BuildSafeConnectionString());

            var bad = ValidPostgres() with
            {
                SearchPath = "public;Password=secret"
            };
            Assert.NotEmpty(bad.Validate());
        }

        [Theory]
        [InlineData("db.example.local", PgSslModePlan.Disable, false)]
        [InlineData("db.example.local", PgSslModePlan.Prefer, false)]
        [InlineData("db.example.local", PgSslModePlan.Require, true)]
        [InlineData("db.example.local", PgSslModePlan.VerifyFull, true)]
        [InlineData("localhost", PgSslModePlan.Disable, true)]
        [InlineData("127.0.0.1", PgSslModePlan.Prefer, true)]
        public void Postgres_SslRules_DependOnLocality(
            string host, PgSslModePlan ssl, bool valid)
        {
            var errors = ValidPostgres(host, ssl).Validate();
            Assert.Equal(valid, errors.Count == 0);
        }

        [Fact]
        public void Postgres_TrustServerCertificate_IsRejected()
        {
            Assert.NotEmpty((ValidPostgres() with
            {
                TrustServerCertificate = true
            }).Validate());
            Assert.NotEmpty((ValidPostgres(
                "db.example.local", PgSslModePlan.Require) with
            {
                TrustServerCertificate = true
            }).Validate());
        }

        [Fact]
        public void Postgres_SecretSource_ReferenceOnlyNeverValue()
        {
            // بلا مصدر سرّ: مرفوض ولو وُجد مرجع يتيم.
            Assert.NotEmpty((ValidPostgres() with
            {
                SecretSource = PgSecretSource.None,
                SecretReference = null
            }).Validate());
            Assert.NotEmpty((ValidPostgres() with
            {
                SecretSource = PgSecretSource.None
            }).Validate());
            // اسم متغير بيئة غير صالح (يبدو قيمة لا اسمًا).
            Assert.NotEmpty((ValidPostgres() with
            {
                SecretReference = "my actual password!"
            }).Validate());
            // مخزن محمي بمفتاح مرجع صالح: مقبول، والقيمة لا تظهر.
            var stored = ValidPostgres() with
            {
                SecretSource = PgSecretSource.ProtectedStore,
                SecretReference = "TripleA/PostgresPassword"
            };
            Assert.Empty(stored.Validate());
            Assert.DoesNotContain("TripleA/PostgresPassword",
                stored.BuildSafeConnectionString());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(65536)]
        public void Postgres_PortOutOfRange_IsInvalid(int port)
        {
            Assert.NotEmpty((ValidPostgres() with
            {
                Port = port
            }).Validate());
        }

        [Fact]
        public void Postgres_PoolAndTimeoutBounds_AreEnforced()
        {
            Assert.NotEmpty((ValidPostgres() with
            {
                MinimumPoolSize = 30,
                MaximumPoolSize = 20
            }).Validate());
            Assert.NotEmpty((ValidPostgres() with
            {
                MaximumPoolSize = 101
            }).Validate());
            Assert.NotEmpty((ValidPostgres() with
            {
                TimeoutSeconds = 0
            }).Validate());
            // صفر مهلة أمر = بلا مهلة في Npgsql: مرفوض.
            Assert.NotEmpty((ValidPostgres() with
            {
                CommandTimeoutSeconds = 0
            }).Validate());
        }

        [Fact]
        public void Postgres_HostOrIdentifierInjection_IsInvalid()
        {
            Assert.NotEmpty(ValidPostgres(
                "db.example.local;Password=secret").Validate());
            Assert.NotEmpty((ValidPostgres() with
            {
                Database = "triplea;Password=secret"
            }).Validate());
            Assert.NotEmpty((ValidPostgres() with
            {
                Username = "app user"
            }).Validate());
            Assert.NotEmpty((ValidPostgres() with
            {
                ApplicationName = "TRIPLE.A;Password=secret"
            }).Validate());
            Assert.Throws<InvalidOperationException>(() =>
                ValidPostgres("db.example.local;Password=secret")
                    .BuildSafeConnectionString());
        }

        // ---------- تنقيح سلسلة واردة ----------

        [Theory]
        [InlineData("Host=db;Password=hunter2;Database=triplea", true)]
        [InlineData("Host=db;Pwd=hunter2", true)]
        [InlineData("Host=db;Password=\"a;b\"", true)]
        [InlineData("postgres://app:hunter2@db:5432/triplea", true)]
        [InlineData("Host=db;Database=triplea", false)]
        [InlineData("Host=db;Password=***", false)]
        [InlineData("Host=db;Password=<from-secret-store>", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void ContainsInlineSecret_DetectsRealSecretsOnly(
            string? text, bool expected)
        {
            Assert.Equal(expected,
                PgConnectionStringSafety.ContainsInlineSecret(text));
        }

        [Fact]
        public void Redact_RemovesSecretValuesKeepsRest()
        {
            var redacted = PgConnectionStringSafety.Redact(
                "Host=db;Password=hunter2;Database=triplea");
            Assert.DoesNotContain("hunter2", redacted);
            Assert.Contains("Password=***", redacted);
            Assert.Contains("Database=triplea", redacted);

            var uri = PgConnectionStringSafety.Redact(
                "postgres://app:hunter2@db:5432/triplea");
            Assert.DoesNotContain("hunter2", uri);
            Assert.Contains("app:***@db", uri);

            Assert.Equal(string.Empty,
                PgConnectionStringSafety.Redact(null));
            Assert.NotEmpty(PgConnectionStringSafety
                .ValidateNoInlineSecret("Password=hunter2"));
            Assert.Empty(PgConnectionStringSafety
                .ValidateNoInlineSecret("Host=db;Database=triplea"));
        }

        // ---------- خطة Npgsql ----------

        [Fact]
        public void NpgsqlPlan_AddsNoPackageInThisChange()
        {
            var plan = NpgsqlAdoptionPlanner.Build("9.0.8");

            Assert.All(plan.Packages,
                p => Assert.False(p.AddInThisChange));
            var npgsql = plan.Packages.Single(p =>
                p.PackageId
                    == "Npgsql.EntityFrameworkCore.PostgreSQL");
            // سياسة خط إصدار متوافق، لا رقم patch مخمَّن.
            Assert.Contains("9.x", npgsql.VersionPolicy);
            Assert.Contains("9.0.8", npgsql.VersionPolicy);
            Assert.Contains("PostgreSQL License", npgsql.License);
            Assert.Contains(plan.NonGoals,
                g => g.Contains("لا قاعدة تشغيل SQLite"));
            Assert.Contains(plan.NonGoals,
                g => g.Contains("لا سرّ"));
        }

        [Fact]
        public void NpgsqlPlan_StepsOrderedWithGates()
        {
            var plan = NpgsqlAdoptionPlanner.Build();

            Assert.Equal(
                Enumerable.Range(1, plan.Steps.Count),
                plan.Steps.Select(s => s.Order));
            Assert.Contains(plan.Steps,
                s => s.IsGate && s.Area == "الأسرار");
            Assert.Contains(plan.Steps,
                s => s.IsGate && s.Area == "الترحيلات");
            Assert.Contains(plan.Steps,
                s => s.IsGate && s.Area == "القطع");
            // PostgreSQL هي الافتراضية صراحة في الخطة.
            Assert.Contains(plan.Steps,
                s => s.Detail.Contains("UseNpgsql")
                     && s.Detail.Contains("SQLite"));
            Assert.Throws<ArgumentException>(() =>
                NpgsqlAdoptionPlanner.Build("not-a-version"));
        }

        // ---------- فحص الجاهزية ----------

        [Fact]
        public void Readiness_SqliteLegacyOnly_NeverReadyForRuntime()
        {
            var ready = PostgresProviderReadiness.Check(
                new PgProviderReadinessInput(
                    DatabaseProviderKind.Sqlite,
                    Sqlite: new SqliteConnectionPlan("database.db")));
            Assert.False(ready.IsReadyForTrial);
            Assert.False(ready.IsReadyForCutover);
            Assert.True(ready.Blockers > 0);
            Assert.True(HasCode(ready,
                "PG-PROVIDER-SQLITE-LEGACY-ONLY"));

            var missing = PostgresProviderReadiness.Check(
                new PgProviderReadinessInput(
                    DatabaseProviderKind.Sqlite));
            Assert.False(missing.IsReadyForTrial);
            Assert.False(missing.IsReadyForCutover);
            Assert.True(HasCode(missing, "PG-PROVIDER-SQLITE-MISSING"));

            var memory = PostgresProviderReadiness.Check(
                new PgProviderReadinessInput(
                    DatabaseProviderKind.Sqlite,
                    Sqlite: new SqliteConnectionPlan(":memory:")));
            Assert.False(memory.IsReadyForTrial);
            Assert.Equal(1, memory.Warnings);
        }

        [Fact]
        public void Readiness_PostgresWithoutPackageOrMigrations_NoTrial()
        {
            // حال هذه الموجة فعليًا: خطة صالحة، لا حزمة بعد.
            var result = PostgresProviderReadiness.Check(
                PostgresInput(package: false, migrations: false));

            Assert.False(result.IsReadyForTrial);
            Assert.False(result.IsReadyForCutover);
            Assert.True(HasCode(result, "PG-PROVIDER-NPGSQL-MISSING"));
            Assert.True(HasCode(result,
                "PG-PROVIDER-MIGRATIONS-MISSING"));
            Assert.True(HasCode(result, "PG-PROVIDER-POSTGRES-PRIMARY"));
        }

        [Fact]
        public void Readiness_PostgresTrialReady_CutoverStillGated()
        {
            var result = PostgresProviderReadiness.Check(PostgresInput(
                audit: false, migrationPlan: false,
                reconciliation: false, backup: false,
                restore: false, trial: false));

            Assert.True(result.IsReadyForTrial);
            Assert.False(result.IsReadyForCutover);
            Assert.True(HasCode(result, "PG-PROVIDER-AUDIT-NOT-READY"));
            Assert.True(HasCode(result,
                "PG-PROVIDER-BACKUP-NOT-VERIFIED"));
            Assert.True(HasCode(result,
                "PG-PROVIDER-RESTORE-NOT-DRILLED"));
            Assert.True(HasCode(result, "PG-PROVIDER-TRIAL-NOT-PASSED"));
            Assert.All(
                result.Findings.Where(f =>
                    f.Severity == PgProviderFindingSeverity.Blocker),
                f => Assert.True(f.BlocksCutoverOnly));
        }

        [Fact]
        public void Readiness_PostgresAllGatesGreen_IsCutoverReady()
        {
            var result = PostgresProviderReadiness.Check(PostgresInput());

            Assert.True(result.IsReadyForTrial);
            Assert.True(result.IsReadyForCutover);
            Assert.Equal(0, result.Blockers);
        }

        [Fact]
        public void Readiness_SslRequireRemote_TrialOkCutoverBlocked()
        {
            var result = PostgresProviderReadiness.Check(PostgresInput(
                plan: ValidPostgres(
                    "db.example.local", PgSslModePlan.Require)));

            Assert.True(result.IsReadyForTrial);
            Assert.False(result.IsReadyForCutover);
            Assert.True(HasCode(result,
                "PG-PROVIDER-SSL-NOT-VERIFYFULL"));

            // محليًا لا يُفرض VerifyFull للقطع.
            var local = PostgresProviderReadiness.Check(PostgresInput(
                plan: ValidPostgres(
                    "localhost", PgSslModePlan.Require)));
            Assert.True(local.IsReadyForCutover);
        }

        [Fact]
        public void AiSql_TranslateToPostgres_QuotesAndDialect()
        {
            string sql = GeminiAIService.TranslateToPostgres(
                "SELECT ROUND(SUM(CAST(Amount AS REAL)),2) FROM TreasuryTransactions "
                + "WHERE IsArchived = 0 AND strftime('%Y-%m', Date) = strftime('%Y-%m','now','localtime') "
                + "AND ToAccount = 'Amount'",
                new[] { "Amount", "TreasuryTransactions", "IsArchived", "Date", "ToAccount" },
                new[] { "IsArchived" });
            Assert.Contains("\"TreasuryTransactions\"", sql);
            Assert.Contains("CAST(\"Amount\" AS NUMERIC)", sql);
            Assert.Contains("NOT \"IsArchived\"", sql);
            Assert.Contains("to_char(\"Date\", 'YYYY-MM')", sql);
            Assert.Contains("'Amount'", sql);
            Assert.DoesNotContain("strftime", sql);
            Assert.DoesNotContain("AS REAL", sql);
        }

        [Fact]
        public void Readiness_InvalidPostgresPlan_BlocksTrial()
        {
            var result = PostgresProviderReadiness.Check(PostgresInput(
                plan: ValidPostgres(
                    "db.example.local", PgSslModePlan.Disable)));

            Assert.False(result.IsReadyForTrial);
            Assert.False(result.IsReadyForCutover);
            Assert.True(HasCode(result,
                "PG-PROVIDER-POSTGRES-INVALID"));

            var missing = PostgresProviderReadiness.Check(
                new PgProviderReadinessInput(
                    DatabaseProviderKind.PostgreSql));
            Assert.False(missing.IsReadyForTrial);
            Assert.True(HasCode(missing,
                "PG-PROVIDER-POSTGRES-MISSING"));
            Assert.Throws<ArgumentNullException>(() =>
                PostgresProviderReadiness.Check(null!));
        }
    }
}
