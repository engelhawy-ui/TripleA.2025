using System;
using System.Collections.Generic;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاح مراجعة Claude نقطة 5: مجموعات أدوار قاعدة
    /// البيانات وFORCE RLS بسياسات app.user_id وpg_hba/TLS
    /// وتدوير السرّ والتحقق. اختبارات نصوص/قواعد نقية بلا
    /// قاعدة بيانات؛ التطبيق الفعلي يلزمه بروفة عنقود وهمي
    /// واستعلام التحقق على السيرفر قبل أي قطع
    /// (docs/CLAUDE-FIX-5-SERVER-SECURITY.md).
    /// </summary>
    public class Plan4PostgresRlsHardeningTests
    {
        private static PgTableDescriptor Clients() => new(
            "Clients",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "Name", PgClrKind.Text, "TEXT")
            });

        private static PgTableDescriptor OwnersUnits() => new(
            "OwnersUnits",
            new[]
            {
                new PgColumnDescriptor(
                    "Id", PgClrKind.Int64, "INTEGER",
                    IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor(
                    "OwnersAssociationId", PgClrKind.Int64,
                    "INTEGER")
            });

        // ---------- مجموعات الأدوار ----------

        [Fact]
        public void RoleGroups_MatchPermissionMatrixTiers()
        {
            var sql = PostgresRlsHardening.BuildRoleGroupsScript();
            foreach (var group in PostgresRlsHardening.AllRoleGroups)
                Assert.Contains(group, sql);
            Assert.Contains("NOLOGIN NOSUPERUSER", sql);
            Assert.Contains("NOBYPASSRLS", sql);
            // حذف: مسؤول/مدير فقط
            Assert.Contains(
                "GRANT SELECT, INSERT, UPDATE, DELETE "
                + "ON ALL TABLES IN SCHEMA triplea TO "
                + "triplea_role_admin, triplea_role_manager", sql);
            // محاسب/موظف: بلا حذف
            Assert.Contains(
                "GRANT SELECT, INSERT, UPDATE "
                + "ON ALL TABLES IN SCHEMA triplea TO "
                + "triplea_role_accountant, "
                + "triplea_role_employee", sql);
            // مشاهد/مجلس: قراءة فقط
            Assert.Contains(
                "GRANT SELECT ON ALL TABLES IN SCHEMA triplea TO "
                + "triplea_role_viewer, triplea_role_board", sql);
            Assert.DoesNotContain("PASSWORD", sql,
                StringComparison.OrdinalIgnoreCase);
            Assert.Empty(
                PostgresRlsHardening.FindSafetyViolations(sql));
        }

        [Fact]
        public void RoleGroups_SeparatedFromOwnerAndMigrator()
        {
            var sql = PostgresRlsHardening.BuildRoleGroupsScript();
            Assert.Contains(
                "REVOKE triplea_owner, triplea_migrator "
                + "FROM triplea_role_admin", sql);
            Assert.Contains(
                "REVOKE triplea_role_admin "
                + "FROM triplea_role_accountant", sql);
            Assert.Contains("ALTER DEFAULT PRIVILEGES", sql);
            Assert.True(PostgresRlsHardening.CanDelete("Admin"));
            Assert.True(PostgresRlsHardening.CanDelete("Manager"));
            Assert.False(
                PostgresRlsHardening.CanDelete("Accountant"));
            Assert.False(PostgresRlsHardening.CanWrite("Viewer"));
            Assert.False(
                PostgresRlsHardening.CanWrite("BoardMember"));
        }

        [Fact]
        public void RoleLogin_OneGroupNoPasswordRejectsUnknownRole()
        {
            var sql = PostgresRlsHardening.BuildRoleLoginScript(
                "triplea_login_office1", "Accountant");
            Assert.Contains(
                "CREATE ROLE triplea_login_office1 LOGIN", sql);
            Assert.Contains("NOBYPASSRLS", sql);
            Assert.Contains(
                "GRANT triplea_role_accountant "
                + "TO triplea_login_office1", sql);
            Assert.DoesNotContain("PASSWORD", sql,
                StringComparison.OrdinalIgnoreCase);
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildRoleLoginScript(
                    "triplea_login_x", "triplea_owner"));
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildRoleLoginScript(
                    "x; DROP ROLE triplea_owner", "Admin"));
        }

        [Fact]
        public void CutoverRevoke_IsSeparateAndComplete()
        {
            var sql = PostgresRlsHardening
                .BuildCutoverRevokeScript();
            Assert.Contains(
                "REVOKE ALL ON ALL TABLES IN SCHEMA triplea "
                + "FROM triplea_app_rw, triplea_app_ro", sql);
            Assert.Contains("ALTER DEFAULT PRIVILEGES", sql);
            // التهيئة وحدها لا تقطع الانتقال
            Assert.DoesNotContain(
                "REVOKE ALL ON ALL TABLES IN SCHEMA triplea "
                + "FROM triplea_app_rw",
                PostgresRlsHardening.BuildRoleGroupsScript());
        }

        // ---------- RLS ----------

        [Fact]
        public void Rls_ForceAndFailClosedPoliciesPerTable()
        {
            var sql = PostgresRlsHardening.BuildRlsScript(
                new[] { Clients() });
            Assert.Contains(
                "ALTER TABLE triplea.\"Clients\" "
                + "ENABLE ROW LEVEL SECURITY", sql);
            Assert.Contains(
                "ALTER TABLE triplea.\"Clients\" "
                + "FORCE ROW LEVEL SECURITY", sql);
            Assert.Contains("fn_app_user_id() IS NOT NULL", sql);
            Assert.Contains(
                "fn_app_role() IN ('Admin','Manager')", sql);
            Assert.Contains(
                "'Admin','Manager','Accountant','Employee'", sql);
            foreach (var policy in new[]
                     {
                         "triplea_rls_select", "triplea_rls_insert",
                         "triplea_rls_update", "triplea_rls_delete",
                         "triplea_rls_backup", "triplea_rls_migrator"
                     })
                Assert.Contains(policy, sql);
            // النسخ قراءة شاملة حتى لا ينقص pg_dump صامتًا
            Assert.Contains(
                "FOR SELECT TO triplea_backup USING (true)", sql);
            Assert.Contains(
                "FOR ALL TO triplea_migrator "
                + "USING (true) WITH CHECK (true)", sql);
            // المالك بلا سياسة: FORCE يخضعه للمنع
            Assert.DoesNotContain("FOR ALL TO triplea_owner", sql);
            Assert.DoesNotContain(
                "FOR SELECT TO triplea_owner", sql);
            Assert.Empty(
                PostgresRlsHardening.FindSafetyViolations(sql));
        }

        [Fact]
        public void Rls_BoardMemberScopedToAssociationOnly()
        {
            var sql = PostgresRlsHardening.BuildRlsScript(
                new[] { Clients(), OwnersUnits() });
            // جدول باتحاد: قراءة المجلس لاتحاده وحده
            Assert.Contains(
                "\"OwnersAssociationId\" = "
                + "triplea.fn_app_association_id()", sql);
            // جدول مكتب بلا إعلان: المجلس ممنوع
            Assert.Contains(
                "fn_app_role() <> 'BoardMember')", sql);
            // إعلان صريح يفتح جدولًا محددًا للمجلس
            var opened = PostgresRlsHardening.BuildRlsScript(
                new[] { Clients() },
                boardReadableTables:
                    new HashSet<string> { "Clients" });
            Assert.Contains("IS NOT NULL AND true", opened);
        }

        [Fact]
        public void Rls_RejectsEmptyAndInjectedTables()
        {
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildRlsScript(
                    Array.Empty<PgTableDescriptor>()));
            var evil = new PgTableDescriptor(
                "Clients; DROP TABLE Clients",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true)
                });
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildRlsScript(
                    new[] { evil }));
        }

        [Fact]
        public void IdentityFunctions_MalformedGucMeansNoIdentity()
        {
            var sql = PostgresRlsHardening.BuildRlsScript(
                new[] { Clients() });
            Assert.Contains("current_setting('app.user_id', true)",
                sql);
            Assert.Contains("'^[0-9]{1,18}$'", sql);
            Assert.Contains("REVOKE ALL ON FUNCTION", sql);
            Assert.Contains("FROM PUBLIC", sql);
        }

        // ---------- سياق الجلسة ----------

        [Fact]
        public void SessionContext_SetsRlsAndAuditIdentityTogether()
        {
            var sql = PostgresRlsHardening.BuildSessionContextScript(
                7, "Accountant", null, "device-a");
            Assert.Contains(
                "set_config('app.user_id', '7', true)", sql);
            Assert.Contains(
                "set_config('app.user_role', 'Accountant', true)",
                sql);
            Assert.Contains(
                "set_config('triplea.actor', '7', true)", sql);
            Assert.Contains(
                "set_config('triplea.device_id', 'device-a', true)",
                sql);
            // عضو مجلس بلا اتحاد: مرفوض قبل أي SQL
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildSessionContextScript(
                    9, "BoardMember", null, "device-a"));
            var board = PostgresRlsHardening
                .BuildSessionContextScript(
                    9, "BoardMember", 3, "device-a");
            Assert.Contains(
                "set_config('app.association_id', '3', true)",
                board);
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildSessionContextScript(
                    7, "Admin", null, "x'; DROP TABLE t; --"));
        }

        [Fact]
        public void SessionIdentity_ValidatesFailClosed()
        {
            new PostgresSessionIdentity(
                7, "Accountant", null, "device-a").Validate();
            Assert.Throws<ArgumentException>(() =>
                new PostgresSessionIdentity(
                    9, "BoardMember", null, "device-a").Validate());
            Assert.Throws<ArgumentException>(() =>
                new PostgresSessionIdentity(
                    7, "SuperUser", null, "device-a").Validate());
        }

        // ---------- pg_hba / TLS / تدوير ----------

        [Fact]
        public void PgHba_HostsslScramOnlyWithRejectTail()
        {
            var conf = PostgresRlsHardening.BuildPgHbaConfig(
                "triplea_office", "10.20.0.0/24");
            Assert.Contains("hostssl triplea_office", conf);
            Assert.Contains("+triplea_role_accountant", conf);
            Assert.Contains("scram-sha-256", conf);
            Assert.Contains("reject", conf);
            Assert.DoesNotContain("trust", conf);
            Assert.DoesNotContain("md5", conf);
            Assert.Empty(
                PostgresRlsHardening.FindSafetyViolations(conf));
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildPgHbaConfig(
                    "triplea_office", "10.20.0.0/99"));
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildPgHbaConfig(
                    "triplea_office", "الكل"));
            Assert.True(
                PostgresRlsHardening.IsValidCidr("192.168.1.0/24"));
            Assert.False(
                PostgresRlsHardening.IsValidCidr("999.1.1.0/24"));
        }

        [Fact]
        public void TlsSettings_RequireTls12AndScram()
        {
            var conf = PostgresRlsHardening
                .BuildPostgresqlTlsSettings(
                    "/etc/triplea/server.crt",
                    "/etc/triplea/server.key",
                    "/etc/triplea/ca.crt");
            Assert.Contains("ssl = on", conf);
            Assert.Contains("TLSv1.2", conf);
            Assert.Contains("scram-sha-256", conf);
            Assert.Throws<ArgumentException>(() =>
                PostgresRlsHardening.BuildPostgresqlTlsSettings(
                    "x'; evil", "k", "c"));
        }

        [Fact]
        public void Rotation_NoLiteralSecretAndKillsSessions()
        {
            var sql = PostgresRlsHardening
                .BuildSecretRotationScript("triplea_login_office1");
            Assert.Contains(":'triplea_new_secret'", sql);
            Assert.Contains("pg_terminate_backend", sql);
            Assert.Empty(
                PostgresRlsHardening.FindSafetyViolations(sql));

            var disable = PostgresRlsHardening
                .BuildLoginDisableScript("triplea_login_office1");
            Assert.Contains(
                "ALTER ROLE triplea_login_office1 NOLOGIN",
                disable);
            Assert.Contains(
                "REVOKE triplea_role_admin "
                + "FROM triplea_login_office1", disable);
        }

        // ---------- التحقق وحارس السلامة ----------

        [Fact]
        public void Verification_ChecksAppliedStateNotIntent()
        {
            var sql = PostgresRlsHardening
                .BuildVerificationScript();
            Assert.Contains("relforcerowsecurity", sql);
            Assert.Contains("rolbypassrls", sql);
            Assert.Contains("app_rw_members_remaining", sql);
            Assert.Contains("no_public_table_grants", sql);
            Assert.Contains("six_policies_per_table", sql);
        }

        [Fact]
        public void SafetyGuard_CatchesDangerousText()
        {
            Assert.NotEmpty(
                PostgresRlsHardening.FindSafetyViolations(
                    "ALTER ROLE x PASSWORD 'hunter2';"));
            Assert.NotEmpty(
                PostgresRlsHardening.FindSafetyViolations(
                    "CREATE ROLE x BYPASSRLS;"));
            Assert.NotEmpty(
                PostgresRlsHardening.FindSafetyViolations(
                    "GRANT ALL ON t TO PUBLIC;"));
            Assert.NotEmpty(
                PostgresRlsHardening.FindSafetyViolations(
                    "host all all 0.0.0.0/0 trust"));
            Assert.Empty(
                PostgresRlsHardening.FindSafetyViolations(
                    "CREATE ROLE x NOBYPASSRLS NOSUPERUSER;"));
        }
    }
}
