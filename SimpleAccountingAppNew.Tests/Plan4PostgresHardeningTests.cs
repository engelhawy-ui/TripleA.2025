using System;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 62/65: تحصين خادم PostgreSQL وسياسة تزامن
    /// جهازين. اختبارات نصوص/قواعد نقية بلا قاعدة بيانات؛ الدليل
    /// التنفيذي على خادم وهمي معزول في
    /// tools/plan4-postgres/run_rehearsal.py (33/33، PG 16).
    /// </summary>
    public class Plan4PostgresHardeningTests
    {
        // ---------- 62: السكربت الأساسي ----------

        [Fact]
        public void Script_HasSixNologinGroupsAndNoPassword()
        {
            var sql = PostgresServerHardening
                .BuildRolesTriggersAuditScript();
            foreach (var role in PostgresServerHardening.GroupRoles)
                Assert.Contains(role, sql);
            Assert.Contains("NOLOGIN NOSUPERUSER", sql);
            Assert.Contains("NOBYPASSRLS", sql);
            Assert.DoesNotContain("PASSWORD", sql,
                StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Script_ClosesPublicAndGrantsLeastPrivilege()
        {
            var sql = PostgresServerHardening
                .BuildRolesTriggersAuditScript();
            Assert.Contains(
                "REVOKE ALL ON SCHEMA public FROM PUBLIC", sql);
            Assert.Contains(
                "GRANT SELECT, INSERT, UPDATE, DELETE", sql);
            Assert.Contains("triplea_app_rw", sql);
            Assert.Contains(
                "REVOKE ALL ON triplea_audit.audit_log", sql);
            Assert.Contains(
                "GRANT SELECT ON triplea_audit.audit_log", sql);
            Assert.Contains(
                "TO triplea_auditor, triplea_backup", sql);
            // دور النسخ: قراءة شاملة وUSAGE على sequences
            // (بدونه يفشل pg_dump عند last_value — بروفة 66).
            Assert.Contains(
                "GRANT USAGE, SELECT", sql);
            Assert.Contains(
                "audit_log_id_seq", sql);
            Assert.Contains("ALTER DEFAULT PRIVILEGES", sql);
        }

        [Fact]
        public void Script_AuditIsAppendOnlyHashChainedSecurityDefiner()
        {
            var sql = PostgresServerHardening
                .BuildRolesTriggersAuditScript();
            Assert.Contains("SECURITY DEFINER", sql);
            Assert.Contains(
                "SET search_path = pg_catalog, triplea_audit", sql);
            Assert.Contains("sha256(", sql);
            Assert.Contains("pg_advisory_xact_lock(727272)", sql);
            Assert.Contains("append-only", sql);
            Assert.Contains("BEFORE TRUNCATE", sql);
            Assert.Contains("fn_verify_chain", sql);
            Assert.Contains("fn_guard_posted", sql);
            Assert.Contains("fn_bump_rowversion", sql);
            // إعداد الجلسة وحده لا يفتح المُرحَّل: عضوية المرحِّل شرط
            Assert.Contains(
                "pg_has_role(session_user, 'triplea_migrator'",
                sql);
        }

        [Fact]
        public void Script_MatchesRehearsedSqlFileFingerprint()
        {
            // بصمة tools/plan4-postgres/62_roles_triggers_audit.sql
            // بعد حذف سطر psql ‏(\set) وتقليم الأطراف. إن تغيّر
            // الملف أُعيد توليد الخدمة وتحديث هذه البصمة معًا —
            // لا يتباعد المنفَّذ في البروفة عن المضمَّن في التطبيق.
            var sql = PostgresServerHardening
                .BuildRolesTriggersAuditScript().Trim();
            var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(sql)))
                .ToLowerInvariant();
            Assert.Equal(
                "c558ca24c95f1dd0e30365aa9873b081a7959651dfd29f74d0" +
                "4d00569eed29f7",
                hash);
        }

        // ---------- 62: ربط الجداول وحسابات الأجهزة ----------

        private static PgTableDescriptor Journal() => new(
            "JournalEntries",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "Status", PgClrKind.Text, "TEXT"),
                new PgColumnDescriptor(
                    "UpdatedAtUtc", PgClrKind.DateTime, "TEXT"),
                new PgColumnDescriptor(
                    "RowVersion", PgClrKind.Int64, "INTEGER",
                    IsConcurrencyToken: true)
            });

        private static PgTableDescriptor Lookup() => new(
            "LookupValues",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true)
            },
            IsMutable: false);

        [Fact]
        public void Attach_DerivesRowVersionTouchAndPostedFromModel()
        {
            var sql = PostgresServerHardening.BuildAttachScript(
                new[] { Lookup(), Journal() });
            Assert.Contains(
                "fn_attach_table('triplea', 'JournalEntries', " +
                "'Id', true, true, 'Posted')", sql);
            Assert.Contains(
                "fn_attach_table('triplea', 'LookupValues', " +
                "'Id', false, false, NULL)", sql);
            // ترتيب أبجدي حتمي مهما كان ترتيب الإدخال
            Assert.True(
                sql.IndexOf("JournalEntries", StringComparison.Ordinal)
                < sql.IndexOf("LookupValues", StringComparison.Ordinal));
        }

        [Fact]
        public void Attach_RejectsInjectedIdentifiers()
        {
            var evil = new PgTableDescriptor(
                "Clients; DROP TABLE Clients",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true)
                });
            Assert.Throws<ArgumentException>(() =>
                PostgresServerHardening.BuildAttachScript(
                    new[] { evil }));
            Assert.Throws<ArgumentException>(() =>
                PostgresServerHardening.BuildAttachScript(
                    new[] { Journal() }, schema: "triplea;--"));
        }

        [Fact]
        public void DeviceLogin_NeverOwnerOrMigratorAndNoPassword()
        {
            var sql = PostgresServerHardening.BuildDeviceLoginScript(
                "triplea_device_office1",
                PostgresServerHardening.AppReadWriteRole);
            Assert.Contains("CREATE ROLE triplea_device_office1 LOGIN",
                sql);
            Assert.Contains(
                "GRANT triplea_app_rw TO triplea_device_office1", sql);
            Assert.DoesNotContain("PASSWORD", sql,
                StringComparison.OrdinalIgnoreCase);
            Assert.Throws<ArgumentException>(() =>
                PostgresServerHardening.BuildDeviceLoginScript(
                    "triplea_device_x",
                    PostgresServerHardening.OwnerRole));
            Assert.Throws<ArgumentException>(() =>
                PostgresServerHardening.BuildDeviceLoginScript(
                    "triplea_device_x",
                    PostgresServerHardening.MigratorRole));
            Assert.Throws<ArgumentException>(() =>
                PostgresServerHardening.BuildDeviceLoginScript(
                    "x; DROP ROLE triplea_owner",
                    PostgresServerHardening.AppReadWriteRole));
        }

        [Fact]
        public void SessionContext_RejectsQuotingInjection()
        {
            var sql = PostgresServerHardening
                .BuildSessionContextScript("user-7", "device-a");
            Assert.Contains("triplea.actor", sql);
            Assert.Contains("triplea.device_id", sql);
            Assert.Throws<ArgumentException>(() =>
                PostgresServerHardening.BuildSessionContextScript(
                    "x'; DROP TABLE t; --", "device-a"));
        }

        // ---------- 65: سياسة التزامن ----------

        [Theory]
        [InlineData("40001", PgConcurrencyVerdict.Retry)]
        [InlineData("40P01", PgConcurrencyVerdict.Retry)]
        [InlineData("55P03", PgConcurrencyVerdict.Retry)]
        [InlineData("23505", PgConcurrencyVerdict.Conflict)]
        [InlineData("23503", PgConcurrencyVerdict.Terminal)]
        [InlineData("42501", PgConcurrencyVerdict.Terminal)]
        [InlineData(null, PgConcurrencyVerdict.Terminal)]
        public void Classify_SqlStates(
            string? sqlState, PgConcurrencyVerdict expected) =>
            Assert.Equal(expected, PgConcurrencyPolicy.Classify(sqlState));

        [Fact]
        public void Retry_IsBoundedAndBackoffDeterministicCapped()
        {
            Assert.True(PgConcurrencyPolicy.ShouldRetry("40001", 1));
            Assert.True(PgConcurrencyPolicy.ShouldRetry(
                "40P01", PgConcurrencyPolicy.MaxAttempts - 1));
            Assert.False(PgConcurrencyPolicy.ShouldRetry(
                "40001", PgConcurrencyPolicy.MaxAttempts));
            Assert.False(PgConcurrencyPolicy.ShouldRetry("23505", 1));
            Assert.Equal(TimeSpan.FromMilliseconds(50),
                PgConcurrencyPolicy.Backoff(1));
            Assert.Equal(TimeSpan.FromMilliseconds(100),
                PgConcurrencyPolicy.Backoff(2));
            Assert.Equal(TimeSpan.FromMilliseconds(1000),
                PgConcurrencyPolicy.Backoff(20));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => PgConcurrencyPolicy.Backoff(0));
        }

        [Fact]
        public void AdvisoryLockKey_StableAndValidated()
        {
            Assert.Equal("triplea:client:42",
                PgConcurrencyPolicy.AdvisoryLockKey("client", 42));
            Assert.Throws<ArgumentException>(() =>
                PgConcurrencyPolicy.AdvisoryLockKey("client;--", 1));
        }
    }
}
