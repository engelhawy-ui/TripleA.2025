using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// إصلاح مراجعة Claude نقطة 5 (2026-12-28) — الطبقة المرحلية
    /// قبل وسيط API: صلاحيات التطبيق لا تبقى حبيسة برنامج الجهاز.
    /// منطق نقي (BCL فقط) يولّد نصوص SQL/إعدادات ولا يتصل بشيء،
    /// بنفس نمط <see cref="PostgresServerHardening"/> (مهمة 62):
    /// التنفيذ خطوة إدارية على السيرفر بعد بروفة على عنقود وهمي،
    /// ولا كلمة سر في أي نص مولّد أبدًا.
    ///
    /// ما تضيفه هذه الطبقة فوق سكربت 62:
    /// 1) مجموعة قاعدة بيانات لكل دور تطبيق
    ///    (triplea_role_admin/manager/accountant/employee/viewer/
    ///    board) بامتيازات تطابق مصفوفة PermissionService: الحذف
    ///    للمسؤول/المدير فقط، والمشاهد/عضو المجلس قراءة فقط.
    ///    حساب دخول الجهاز يُمنح مجموعة دوره وحده، فبيانات اتصال
    ///    جهاز محاسب مسرّبة لا تستطيع DELETE حتى بـpsql مباشرة.
    /// 2) Row Level Security مفعّلة ومفروضة
    ///    (ENABLE + FORCE ROW LEVEL SECURITY) على كل جدول عمل،
    ///    بسياسات تقرأ app.user_id/app.user_role/
    ///    app.association_id من سياق الجلسة (تصحيح سند
    ///    2026-12-28: RLS بلا FORCE وبلا SET app.user_id وبلا
    ///    فصل المالك عن triplea_app_rw ونفي BYPASSRLS لا تنفع).
    ///    بلا هوية جلسة: صفر صفوف قراءة وكتابة مرفوضة (فشل مغلق).
    ///    عضو المجلس مقيد باتحاده في الجداول ذات
    ///    OwnersAssociationId، وممنوع من بقية الجداول إلا ما
    ///    يُعلن صراحة قابلًا لقراءته.
    /// 3) نصوص pg_hba.conf (hostssl + scram-sha-256 فقط) وإعدادات
    ///    TLS، وتدوير سرّ/تعطيل حساب دخول، واستعلام تحقق واحد
    ///    يثبت تطبيق التحصين فعليًا لا توليده فقط.
    ///
    /// حدّ صريح لا يُجمَّل: قيم app.* يضبطها العميل نفسه، فمن
    /// يملك بيانات اتصال جهاز يستطيع ادعاء app.user_id آخر.
    /// RLS هنا تمنع العمل بلا هوية وتقيّد الدور والاتحاد وتمنع
    /// أخطاء التطبيق من تجاوز النطاق، لكنها لا تحوّل سرّ الجهاز
    /// المسرّب إلى لا شيء. الحدّ الجذري هو وسيط API وحده عميل
    /// PostgreSQL (docs/CLAUDE-FIX-5-SERVER-SECURITY.md): عندها
    /// يضبط الوسيط app.* من رمز مصادقة موقّع لا من ادعاء العميل،
    /// ولا يملك الجهاز أي سرّ قاعدة أصلًا.
    /// </summary>
    public static class PostgresRlsHardening
    {
        /// <summary>أدوار التطبيق كما في UserRole (أسماء برمجية).</summary>
        public static IReadOnlyList<string> AppRoles { get; } = new[]
        {
            "Admin", "Manager", "Accountant",
            "Employee", "Viewer", "BoardMember"
        };

        private static readonly IReadOnlyDictionary<string, string>
            RoleGroups = new Dictionary<string, string>
            {
                ["Admin"] = "triplea_role_admin",
                ["Manager"] = "triplea_role_manager",
                ["Accountant"] = "triplea_role_accountant",
                ["Employee"] = "triplea_role_employee",
                ["Viewer"] = "triplea_role_viewer",
                ["BoardMember"] = "triplea_role_board"
            };

        public static IReadOnlyList<string> AllRoleGroups { get; } =
            AppRoles.Select(r => RoleGroups[r]).ToArray();

        /// <summary>مجموعة قاعدة البيانات لدور تطبيق؛ غير المعروف يُرفض.</summary>
        public static string RoleGroupFor(string appRole) =>
            appRole != null && RoleGroups.TryGetValue(appRole, out var g)
                ? g
                : throw new ArgumentException(
                    "دور تطبيق غير معروف: " + appRole, nameof(appRole));

        public static bool IsKnownAppRole(string? appRole) =>
            appRole != null && RoleGroups.ContainsKey(appRole);

        /// <summary>أدوار يحق لها الحذف في مصفوفة PermissionService.</summary>
        public static bool CanDelete(string appRole) =>
            appRole is "Admin" or "Manager";

        /// <summary>أدوار يحق لها الإنشاء/التعديل في المصفوفة.</summary>
        public static bool CanWrite(string appRole) =>
            appRole is "Admin" or "Manager"
                or "Accountant" or "Employee";

        private static string RequireIdentifier(
            string value, string paramName)
        {
            if (!PostgresServerHardening.IsStrictIdentifier(value))
                throw new ArgumentException(
                    "معرّف PostgreSQL غير صالح: " + value, paramName);
            return value;
        }

        private static string Quoted(string identifier) =>
            "\"" + RequireIdentifier(identifier, nameof(identifier))
            + "\"";

        /// <summary>
        /// سكربت مجموعات الأدوار وامتيازاتها. Idempotent، يُشغَّل
        /// بحساب إداري بعد سكربت 62. لا يلغي triplea_app_rw
        /// القائم (قطع الانتقال سكربت منفصل صريح بعد التحقق من
        /// حسابات الأدوار)، لكنه ينفي عضوية المالك/المرحِّل عن
        /// كل مجموعة دور ويعيد فرض NOBYPASSRLS/NOSUPERUSER.
        /// </summary>
        public static string BuildRoleGroupsScript(
            string schema = "triplea")
        {
            RequireIdentifier(schema, nameof(schema));
            var sb = new StringBuilder();
            sb.AppendLine(
                "-- نقطة 5: مجموعة قاعدة لكل دور تطبيق (بعد سكربت 62).");
            sb.AppendLine(
                "-- الحذف مسؤول/مدير فقط، مشاهد/مجلس قراءة فقط؛");
            sb.AppendLine(
                "-- لا كلمات سر هنا، وحساب الدخول يُمنح مجموعة دوره.");
            sb.AppendLine("BEGIN;");
            sb.AppendLine("DO $rolegroups$");
            sb.AppendLine("DECLARE r text;");
            sb.AppendLine("BEGIN");
            sb.AppendLine(
                "    FOREACH r IN ARRAY ARRAY["
                + string.Join(", ",
                    AllRoleGroups.Select(g => $"'{g}'"))
                + "]");
            sb.AppendLine("    LOOP");
            sb.AppendLine(
                "        IF NOT EXISTS (SELECT 1 FROM pg_roles "
                + "WHERE rolname = r) THEN");
            sb.AppendLine(
                "            EXECUTE format('CREATE ROLE %I NOLOGIN "
                + "NOSUPERUSER NOCREATEDB NOCREATEROLE "
                + "NOREPLICATION NOBYPASSRLS', r);");
            sb.AppendLine("        ELSE");
            sb.AppendLine(
                "            EXECUTE format('ALTER ROLE %I NOLOGIN "
                + "NOSUPERUSER NOCREATEDB NOCREATEROLE "
                + "NOREPLICATION NOBYPASSRLS', r);");
            sb.AppendLine("        END IF;");
            sb.AppendLine("    END LOOP;");
            sb.AppendLine("END");
            sb.AppendLine("$rolegroups$;");
            sb.AppendLine();

            // فصل صارم: مجموعة دور لا ترث مالكًا ولا مرحِّلًا
            // ولا مجموعة دور آخر (لا تصعيد بعضوية متسلسلة).
            foreach (var group in AllRoleGroups)
            {
                sb.AppendLine(
                    $"REVOKE {PostgresServerHardening.OwnerRole}, "
                    + $"{PostgresServerHardening.MigratorRole} "
                    + $"FROM {group};");
                foreach (var other in AllRoleGroups.Where(
                             o => o != group))
                    sb.AppendLine($"REVOKE {other} FROM {group};");
            }
            sb.AppendLine();

            var groups = string.Join(", ", AllRoleGroups);
            sb.AppendLine(
                $"GRANT USAGE ON SCHEMA {schema} TO {groups};");
            // إلغاء ثم منح بالمستوى: إعادة التشغيل تُصلح أي
            // منح يدوي أوسع أُضيف لاحقًا سهوًا.
            sb.AppendLine(
                $"REVOKE ALL ON ALL TABLES IN SCHEMA {schema} "
                + $"FROM {groups};");
            sb.AppendLine(
                $"REVOKE ALL ON ALL SEQUENCES IN SCHEMA {schema} "
                + $"FROM {groups};");

            AppendTierGrants(sb, schema,
                new[] { "Admin", "Manager" },
                "SELECT, INSERT, UPDATE, DELETE", sequences: true);
            AppendTierGrants(sb, schema,
                new[] { "Accountant", "Employee" },
                "SELECT, INSERT, UPDATE", sequences: true);
            AppendTierGrants(sb, schema,
                new[] { "Viewer", "BoardMember" },
                "SELECT", sequences: false);

            // جداول مستقبلية ينشئها المالك/المرحِّل تلحق
            // بالمستوى نفسه تلقائيًا فلا يُنسى منح ولا يتسع.
            foreach (var creator in new[]
                     {
                         PostgresServerHardening.OwnerRole,
                         PostgresServerHardening.MigratorRole
                     })
            {
                AppendDefaultPrivileges(sb, schema, creator,
                    new[] { "Admin", "Manager" },
                    "SELECT, INSERT, UPDATE, DELETE", true);
                AppendDefaultPrivileges(sb, schema, creator,
                    new[] { "Accountant", "Employee" },
                    "SELECT, INSERT, UPDATE", true);
                AppendDefaultPrivileges(sb, schema, creator,
                    new[] { "Viewer", "BoardMember" },
                    "SELECT", false);
            }

            sb.AppendLine("COMMIT;");
            return sb.ToString();
        }

        private static void AppendTierGrants(
            StringBuilder sb, string schema, string[] appRoles,
            string privileges, bool sequences)
        {
            var groups = string.Join(", ",
                appRoles.Select(RoleGroupFor));
            sb.AppendLine(
                $"GRANT {privileges} ON ALL TABLES IN SCHEMA "
                + $"{schema} TO {groups};");
            if (sequences)
                sb.AppendLine(
                    $"GRANT USAGE, SELECT ON ALL SEQUENCES "
                    + $"IN SCHEMA {schema} TO {groups};");
        }

        private static void AppendDefaultPrivileges(
            StringBuilder sb, string schema, string creator,
            string[] appRoles, string privileges, bool sequences)
        {
            var groups = string.Join(", ",
                appRoles.Select(RoleGroupFor));
            sb.AppendLine(
                $"ALTER DEFAULT PRIVILEGES FOR ROLE {creator} "
                + $"IN SCHEMA {schema} GRANT {privileges} "
                + $"ON TABLES TO {groups};");
            if (sequences)
                sb.AppendLine(
                    $"ALTER DEFAULT PRIVILEGES FOR ROLE {creator} "
                    + $"IN SCHEMA {schema} GRANT USAGE, SELECT "
                    + $"ON SEQUENCES TO {groups};");
        }

        /// <summary>
        /// قطع الانتقال: إلغاء امتيازات triplea_app_rw/app_ro
        /// العامة بعد إثبات حسابات الأدوار والسياق. سكربت منفصل
        /// عمدًا حتى لا يُشغَّل ضمن التهيئة فيكسر أجهزة لم تنتقل.
        /// عضويات حسابات الدخول القائمة في app_rw تُراجع يدويًا
        /// بقائمة التحقق ثم تُلغى حسابًا حسابًا.
        /// </summary>
        public static string BuildCutoverRevokeScript(
            string schema = "triplea")
        {
            RequireIdentifier(schema, nameof(schema));
            var rw = PostgresServerHardening.AppReadWriteRole;
            var ro = PostgresServerHardening.AppReadOnlyRole;
            var sb = new StringBuilder();
            sb.AppendLine(
                "-- قطع انتقال نقطة 5: يُشغَّل فقط بعد التحقق أن");
            sb.AppendLine(
                "-- كل جهاز يعمل بحساب دور وأن سياق الجلسة يصل");
            sb.AppendLine(
                "-- (app_actor في سجل التدقيق غير فارغ). الرجوع:");
            sb.AppendLine(
                "-- إعادة منح سكربت 62 ثم مراجعة سبب الفشل.");
            sb.AppendLine("BEGIN;");
            sb.AppendLine(
                $"REVOKE ALL ON ALL TABLES IN SCHEMA {schema} "
                + $"FROM {rw}, {ro};");
            sb.AppendLine(
                $"REVOKE ALL ON ALL SEQUENCES IN SCHEMA {schema} "
                + $"FROM {rw}, {ro};");
            foreach (var creator in new[]
                     {
                         PostgresServerHardening.OwnerRole,
                         PostgresServerHardening.MigratorRole
                     })
            {
                sb.AppendLine(
                    $"ALTER DEFAULT PRIVILEGES FOR ROLE {creator} "
                    + $"IN SCHEMA {schema} REVOKE SELECT, INSERT, "
                    + $"UPDATE, DELETE ON TABLES FROM {rw};");
                sb.AppendLine(
                    $"ALTER DEFAULT PRIVILEGES FOR ROLE {creator} "
                    + $"IN SCHEMA {schema} REVOKE SELECT "
                    + $"ON TABLES FROM {ro};");
                sb.AppendLine(
                    $"ALTER DEFAULT PRIVILEGES FOR ROLE {creator} "
                    + $"IN SCHEMA {schema} REVOKE USAGE, SELECT "
                    + $"ON SEQUENCES FROM {rw};");
            }
            sb.AppendLine("COMMIT;");
            return sb.ToString();
        }

        /// <summary>
        /// حساب دخول جهاز/مستخدم مقيد بدور تطبيق واحد. بلا كلمة
        /// سر في النص (من الخزنة خارجًا)، وحدّ اتصالات وصلاحية
        /// زمنية يُضبطان إداريًا عند الإصدار الفعلي.
        /// </summary>
        public static string BuildRoleLoginScript(
            string loginRole, string appRole,
            int connectionLimit = 10)
        {
            RequireIdentifier(loginRole, nameof(loginRole));
            var group = RoleGroupFor(appRole);
            if (connectionLimit is < 1 or > 100)
                throw new ArgumentOutOfRangeException(
                    nameof(connectionLimit),
                    "حد اتصالات حساب الدخول بين 1 و100.");
            return
                $"CREATE ROLE {loginRole} LOGIN NOSUPERUSER "
                + "NOCREATEDB NOCREATEROLE NOREPLICATION "
                + $"NOBYPASSRLS CONNECTION LIMIT {connectionLimit};"
                + Environment.NewLine
                + $"GRANT {group} TO {loginRole};"
                + Environment.NewLine
                + "-- كلمة السر من الخزنة خارج هذا النص، "
                + "وVALID UNTIL تُضبط عند الإصدار."
                + Environment.NewLine;
        }

        /// <summary>
        /// سكربت RLS الكامل لجداول العمل الموصوفة من النموذج:
        /// دوال هوية الجلسة، ENABLE + FORCE على كل جدول، وست
        /// سياسات لكل جدول (قراءة/إضافة/تعديل/حذف لأدوار
        /// التطبيق، قراءة شاملة للنسخ حتى لا يخرج pg_dump
        /// ناقصًا صامتًا تحت FORCE، وكل شيء للمرحِّل وحده
        /// للترحيلات/الإصلاح الموثق). المالك نفسه خاضع بـFORCE
        /// فلا باب خلفي بعضوية owner.
        /// ترتيب التطبيق إلزامي: توصيل سياق الجلسة في التطبيق
        /// وإثباته أولًا، وإلا أغلق RLS العمل على أجهزة قائمة
        /// (وهو الفشل المغلق المقصود، لكنه انقطاع إن قُدّم).
        /// </summary>
        public static string BuildRlsScript(
            IReadOnlyList<PgTableDescriptor> tables,
            string schema = "triplea",
            IReadOnlySet<string>? boardReadableTables = null)
        {
            ArgumentNullException.ThrowIfNull(tables);
            RequireIdentifier(schema, nameof(schema));
            if (tables.Count == 0)
                throw new ArgumentException(
                    "قائمة جداول فارغة: RLS على لا شيء ادعاء تحصين "
                    + "كاذب؛ مرّر جداول النموذج كلها.",
                    nameof(tables));
            boardReadableTables ??= new HashSet<string>();
            foreach (var name in boardReadableTables)
                RequireIdentifier(name, nameof(boardReadableTables));

            var sb = new StringBuilder();
            sb.AppendLine(
                "-- نقطة 5: FORCE ROW LEVEL SECURITY + سياسات");
            sb.AppendLine(
                "-- app.user_id/app.user_role/app.association_id.");
            sb.AppendLine(
                "-- يُشغَّل بعد سكربتي 62 والأدوار وبعد إثبات سياق");
            sb.AppendLine(
                "-- الجلسة في التطبيق؛ بلا هوية = صفر صفوف.");
            sb.AppendLine("BEGIN;");
            AppendIdentityFunctions(sb, schema);

            var policyRoles = string.Join(", ",
                AllRoleGroups
                    .Concat(new[]
                    {
                        PostgresServerHardening.AppReadWriteRole,
                        PostgresServerHardening.AppReadOnlyRole
                    }));

            foreach (var table in tables
                         .OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                RequireIdentifier(table.Name, nameof(tables));
                var qualified = schema + "." + Quoted(table.Name);
                var hasAssociation = table.Columns.Any(
                    c => c.Name == "OwnersAssociationId");
                var boardReadable =
                    boardReadableTables.Contains(table.Name);

                // قراءة عضو المجلس: اتحاده وحده إن وُجد عمود
                // الربط، أو جدول مُعلن، وإلا ممنوع من الجدول.
                string boardSelect = hasAssociation
                    ? $"({schema}.fn_app_role() <> 'BoardMember' OR "
                      + "\"OwnersAssociationId\" = "
                      + $"{schema}.fn_app_association_id())"
                    : boardReadable
                        ? "true"
                        : $"{schema}.fn_app_role() <> 'BoardMember'";
                // الكتابة لأدوار المكتب وحدها؛ عضو المجلس
                // والمشاهد خارج قائمة الكتابة أصلًا، فلا قيد
                // اتحاد في سياسات الكتابة.

                var identified =
                    $"{schema}.fn_app_user_id() IS NOT NULL";
                var writeRoles =
                    $"{schema}.fn_app_role() IN "
                    + "('Admin','Manager','Accountant','Employee')";
                var deleteRoles =
                    $"{schema}.fn_app_role() IN ('Admin','Manager')";

                sb.AppendLine(
                    $"ALTER TABLE {qualified} "
                    + "ENABLE ROW LEVEL SECURITY;");
                sb.AppendLine(
                    $"ALTER TABLE {qualified} "
                    + "FORCE ROW LEVEL SECURITY;");

                AppendPolicy(sb, qualified, "triplea_rls_select",
                    "SELECT", policyRoles,
                    $"USING ({identified} AND {boardSelect})");
                AppendPolicy(sb, qualified, "triplea_rls_insert",
                    "INSERT", policyRoles,
                    $"WITH CHECK ({identified} AND {writeRoles}"
                    + ")");
                AppendPolicy(sb, qualified, "triplea_rls_update",
                    "UPDATE", policyRoles,
                    $"USING ({identified} AND {writeRoles}) "
                    + $"WITH CHECK ({identified} AND {writeRoles}"
                    + ")");
                AppendPolicy(sb, qualified, "triplea_rls_delete",
                    "DELETE", policyRoles,
                    $"USING ({identified} AND {deleteRoles})");
                // النسخ الاحتياطي قراءة شاملة صريحة: بلا هذه
                // السياسة يصمت FORCE فيُفرّغ pg_dump جداول
                // فارغة وتبدو النسخة ناجحة وهي ناقصة.
                AppendPolicy(sb, qualified, "triplea_rls_backup",
                    "SELECT",
                    PostgresServerHardening.BackupRole,
                    "USING (true)");
                // المرحِّل وحده (ترحيلات/إصلاح إداري موثق
                // ومدقّق بالـtriggers)؛ التطبيق اليومي لا
                // يرثه أبدًا، والمالك بلا سياسة فيخضع للمنع.
                AppendPolicy(sb, qualified, "triplea_rls_migrator",
                    "ALL",
                    PostgresServerHardening.MigratorRole,
                    "USING (true) WITH CHECK (true)");
            }

            sb.AppendLine("COMMIT;");
            return sb.ToString();
        }

        private static void AppendPolicy(
            StringBuilder sb, string qualifiedTable, string name,
            string command, string roles, string clause)
        {
            sb.AppendLine(
                $"DROP POLICY IF EXISTS {name} ON {qualifiedTable};");
            sb.AppendLine(
                $"CREATE POLICY {name} ON {qualifiedTable} "
                + $"FOR {command} TO {roles} {clause};");
        }

        private static void AppendIdentityFunctions(
            StringBuilder sb, string schema)
        {
            // قيمة مشوهة (غير رقمية) = لا هوية، لا خطأ يوقف
            // الاستعلام ولا تجاوز: الفشل مغلق بصفر صفوف.
            sb.AppendLine(
                $"CREATE OR REPLACE FUNCTION {schema}.fn_app_user_id() "
                + "RETURNS bigint LANGUAGE sql STABLE "
                + "SET search_path = pg_catalog AS $fn$");
            sb.AppendLine(
                "    SELECT CASE WHEN current_setting("
                + "'app.user_id', true) ~ '^[0-9]{1,18}$'");
            sb.AppendLine(
                "        THEN current_setting('app.user_id', true)"
                + "::bigint END;");
            sb.AppendLine("$fn$;");
            sb.AppendLine(
                $"CREATE OR REPLACE FUNCTION {schema}.fn_app_role() "
                + "RETURNS text LANGUAGE sql STABLE "
                + "SET search_path = pg_catalog AS $fn$");
            sb.AppendLine(
                "    SELECT nullif(current_setting("
                + "'app.user_role', true), '');");
            sb.AppendLine("$fn$;");
            sb.AppendLine(
                $"CREATE OR REPLACE FUNCTION "
                + $"{schema}.fn_app_association_id() "
                + "RETURNS bigint LANGUAGE sql STABLE "
                + "SET search_path = pg_catalog AS $fn$");
            sb.AppendLine(
                "    SELECT CASE WHEN current_setting("
                + "'app.association_id', true) ~ '^[0-9]{1,18}$'");
            sb.AppendLine(
                "        THEN current_setting("
                + "'app.association_id', true)::bigint END;");
            sb.AppendLine("$fn$;");
            foreach (var fn in new[]
                     {
                         "fn_app_user_id()", "fn_app_role()",
                         "fn_app_association_id()"
                     })
            {
                sb.AppendLine(
                    $"ALTER FUNCTION {schema}.{fn} OWNER TO "
                    + PostgresServerHardening.OwnerRole + ";");
                sb.AppendLine(
                    $"REVOKE ALL ON FUNCTION {schema}.{fn} "
                    + "FROM PUBLIC;");
                sb.AppendLine(
                    $"GRANT EXECUTE ON FUNCTION {schema}.{fn} TO "
                    + string.Join(", ", AllRoleGroups) + ", "
                    + PostgresServerHardening.AppReadWriteRole + ", "
                    + PostgresServerHardening.AppReadOnlyRole + ", "
                    + PostgresServerHardening.BackupRole + ";");
            }
            sb.AppendLine();
        }

        /// <summary>
        /// سياق جلسة نقطة 5: هوية RLS (app.*) وسياق التدقيق
        /// (triplea.actor/device_id) معًا في نص واحد حتى لا
        /// يُضبط أحدهما ويُنسى الآخر. الافتراضي محلي للمعاملة
        /// (is_local=true) حتى لا تتسرب هوية مستخدم لاتصال
        /// مجمّع يستعمله مستخدم آخر؛ التنفيذ الحقيقي بمعاملات
        /// مربوطة في PostgresSessionContextInterceptor، وهذا
        /// النص للبروفة/الإدارة بقيم مُتحقق منها بلا اقتباس.
        /// </summary>
        public static string BuildSessionContextScript(
            long userId, string appRole, long? associationId,
            string deviceId, bool transactionLocal = true)
        {
            if (userId <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(userId), "معرّف مستخدم الجلسة موجب.");
            RoleGroupFor(appRole);
            if (appRole == "BoardMember" && associationId is null)
                throw new ArgumentException(
                    "عضو مجلس بلا اتحاد مرتبط: جلسة مرفوضة "
                    + "(فشل مغلق كما في OwnersBoardAccess).",
                    nameof(associationId));
            if (associationId is <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(associationId));
            if (string.IsNullOrWhiteSpace(deviceId)
                || deviceId.IndexOfAny(
                    new[] { '\'', ';', '\r', '\n' }) >= 0)
                throw new ArgumentException(
                    "معرّف جهاز غير صالح.", nameof(deviceId));

            var local = transactionLocal ? "true" : "false";
            var sb = new StringBuilder();
            sb.AppendLine(
                $"SELECT set_config('app.user_id', '{userId}', "
                + $"{local});");
            sb.AppendLine(
                $"SELECT set_config('app.user_role', '{appRole}', "
                + $"{local});");
            sb.AppendLine(
                "SELECT set_config('app.association_id', '"
                + (associationId?.ToString() ?? string.Empty)
                + $"', {local});");
            sb.AppendLine(
                $"SELECT set_config('triplea.actor', '{userId}', "
                + $"{local});");
            sb.AppendLine(
                $"SELECT set_config('triplea.device_id', "
                + $"'{deviceId}', {local});");
            return sb.ToString();
        }

        /// <summary>
        /// نص pg_hba.conf الهدف: SSL إلزامي وscram-sha-256
        /// فقط، دخول محلي إداري بـpeer، ورفض صريح أخيرًا.
        /// لا trust ولا md5 ولا host بلا SSL بأي حال.
        /// </summary>
        public static string BuildPgHbaConfig(
            string database, string allowedCidr,
            string? backupLogin = "triplea_backup_login")
        {
            RequireIdentifier(database, nameof(database));
            if (!IsValidCidr(allowedCidr))
                throw new ArgumentException(
                    "نطاق شبكة CIDR غير صالح: " + allowedCidr,
                    nameof(allowedCidr));
            if (backupLogin != null)
                RequireIdentifier(backupLogin, nameof(backupLogin));

            var groups = string.Join(",",
                AllRoleGroups
                    .Concat(new[]
                    {
                        PostgresServerHardening.AuditorRole,
                        PostgresServerHardening.BackupRole
                    })
                    .Select(g => "+" + g));
            var sb = new StringBuilder();
            sb.AppendLine(
                "# نقطة 5: pg_hba الهدف — hostssl/scram فقط.");
            sb.AppendLine(
                "# لا تُفتح 5432 للإنترنت؛ النطاق شبكة مكتب/VPN.");
            sb.AppendLine(
                "local   all             postgres"
                + "                peer");
            sb.AppendLine(
                $"hostssl {database}  {groups}  {allowedCidr}"
                + "  scram-sha-256");
            if (backupLogin != null)
                sb.AppendLine(
                    $"hostssl replication     {backupLogin}"
                    + $"  {allowedCidr}  scram-sha-256");
            sb.AppendLine(
                "host    all             all"
                + "             0.0.0.0/0       reject");
            sb.AppendLine(
                "host    all             all"
                + "             ::/0            reject");
            return sb.ToString();
        }

        private static readonly Regex Ipv4Cidr = new(
            @"^(\d{1,3}\.){3}\d{1,3}/(3[0-2]|[12]?\d)$",
            RegexOptions.Compiled);
        private static readonly Regex Ipv6Cidr = new(
            @"^[0-9A-Fa-f:]+/(12[0-8]|1[01]\d|\d{1,2})$",
            RegexOptions.Compiled);

        public static bool IsValidCidr(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            if (Ipv4Cidr.IsMatch(value))
                return value.Split('/')[0].Split('.')
                    .All(o => int.Parse(o) <= 255);
            return value.Contains(':') && Ipv6Cidr.IsMatch(value);
        }

        /// <summary>
        /// إعدادات TLS/مصادقة postgresql.conf الهدف. الشهادة
        /// بـSAN يطابق اسم الوصول وCA توزع على الأجهزة/الوسيط؛
        /// العميل VerifyFull ولا TrustServerCertificate.
        /// </summary>
        public static string BuildPostgresqlTlsSettings(
            string certFile, string keyFile, string caFile)
        {
            foreach (var path in new[] { certFile, keyFile, caFile })
            {
                if (string.IsNullOrWhiteSpace(path)
                    || path.IndexOfAny(
                        new[] { '\'', '\r', '\n', ';' }) >= 0)
                    throw new ArgumentException(
                        "مسار شهادة غير صالح: " + path);
            }
            var sb = new StringBuilder();
            sb.AppendLine("# نقطة 5: TLS إلزامي ومصادقة scram.");
            sb.AppendLine("ssl = on");
            sb.AppendLine($"ssl_cert_file = '{certFile}'");
            sb.AppendLine($"ssl_key_file = '{keyFile}'");
            sb.AppendLine($"ssl_ca_file = '{caFile}'");
            sb.AppendLine("ssl_min_protocol_version = 'TLSv1.2'");
            sb.AppendLine("password_encryption = 'scram-sha-256'");
            sb.AppendLine("log_connections = on");
            sb.AppendLine("log_disconnections = on");
            return sb.ToString();
        }

        /// <summary>
        /// تدوير سرّ حساب دخول: كلمة السر متغير psql يأتي من
        /// الخزنة لحظة التنفيذ (:'triplea_new_secret') ولا
        /// تُكتب في النص، ثم قطع جلسات الحساب القائمة حتى لا
        /// يعيش السرّ القديم في اتصال مفتوح. تحديث DPAPI/
        /// بيئة الوسيط والتحقق خطوات مرافقة في الوثيقة.
        /// </summary>
        public static string BuildSecretRotationScript(
            string loginRole)
        {
            RequireIdentifier(loginRole, nameof(loginRole));
            var sb = new StringBuilder();
            sb.AppendLine(
                "-- تدوير سرّ: عيّن triplea_new_secret من الخزنة");
            sb.AppendLine(
                "-- في جلسة psql الإدارية قبل التشغيل؛ لا يُكتب");
            sb.AppendLine("-- السرّ في ملف ولا سجل أبدًا.");
            sb.AppendLine(
                $"ALTER ROLE {loginRole} "
                + "PASSWORD :'triplea_new_secret';");
            sb.AppendLine(
                "SELECT pg_terminate_backend(pid) "
                + "FROM pg_stat_activity "
                + $"WHERE usename = '{loginRole}' "
                + "AND pid <> pg_backend_pid();");
            return sb.ToString();
        }

        /// <summary>
        /// تعطيل حساب دخول فورًا (جهاز مفقود/موظف غادر):
        /// NOLOGIN وقطع الجلسات وإلغاء عضويات المجموعات.
        /// </summary>
        public static string BuildLoginDisableScript(
            string loginRole)
        {
            RequireIdentifier(loginRole, nameof(loginRole));
            var sb = new StringBuilder();
            sb.AppendLine($"ALTER ROLE {loginRole} NOLOGIN;");
            sb.AppendLine(
                "SELECT pg_terminate_backend(pid) "
                + "FROM pg_stat_activity "
                + $"WHERE usename = '{loginRole}' "
                + "AND pid <> pg_backend_pid();");
            foreach (var group in AllRoleGroups.Concat(new[]
                     {
                         PostgresServerHardening.AppReadWriteRole,
                         PostgresServerHardening.AppReadOnlyRole,
                         PostgresServerHardening.AuditorRole,
                         PostgresServerHardening.BackupRole
                     }))
                sb.AppendLine($"REVOKE {group} FROM {loginRole};");
            return sb.ToString();
        }

        /// <summary>
        /// استعلام تحقق واحد (قراءة فقط) يثبت أن التحصين
        /// مطبّق فعليًا على القاعدة لا مولّدًا في ملف: كل صف
        /// check_name/passed/detail، وأي passed=false يوقف
        /// القطع. يشمل FORCE على كل جدول، السياسات الست،
        /// نفي BYPASSRLS/superuser عن أدوار triplea كلها،
        /// فصل مجموعات الأدوار عن المالك/المرحِّل، إغلاق
        /// PUBLIC، وعضويات app_rw المتبقية قبل قطع الانتقال.
        /// </summary>
        public static string BuildVerificationScript(
            string schema = "triplea")
        {
            RequireIdentifier(schema, nameof(schema));
            var groups = string.Join(", ",
                AllRoleGroups.Select(g => $"'{g}'"));
            return $@"
-- نقطة 5: تحقق تطبيق التحصين (قراءة فقط).
SELECT 'force_rls_all_tables' AS check_name,
       count(*) = 0 AS passed,
       count(*)::text || ' جدول بلا ENABLE+FORCE' AS detail
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = '{schema}' AND c.relkind = 'r'
  AND NOT (c.relrowsecurity AND c.relforcerowsecurity)
UNION ALL
SELECT 'six_policies_per_table',
       count(*) = 0,
       count(*)::text || ' جدول سياساته أقل من 6'
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = '{schema}' AND c.relkind = 'r'
  AND (SELECT count(*) FROM pg_policy p
        WHERE p.polrelid = c.oid) < 6
UNION ALL
SELECT 'no_bypassrls_or_superuser',
       count(*) = 0,
       coalesce(string_agg(rolname, ','), 'لا أحد')
FROM pg_roles
WHERE rolname LIKE 'triplea%' AND (rolbypassrls OR rolsuper)
UNION ALL
SELECT 'role_groups_nologin',
       count(*) = 0,
       coalesce(string_agg(rolname, ','), 'لا أحد')
FROM pg_roles
WHERE rolname IN ({groups}) AND rolcanlogin
UNION ALL
SELECT 'role_groups_not_owner_or_migrator',
       count(*) = 0,
       count(*)::text || ' عضوية محظورة'
FROM pg_auth_members m
JOIN pg_roles member ON member.oid = m.member
JOIN pg_roles granted ON granted.oid = m.roleid
WHERE member.rolname IN ({groups})
  AND granted.rolname IN ('{PostgresServerHardening.OwnerRole}',
                          '{PostgresServerHardening.MigratorRole}')
UNION ALL
SELECT 'no_public_table_grants',
       count(*) = 0,
       count(*)::text || ' منح لـPUBLIC'
FROM information_schema.role_table_grants
WHERE table_schema = '{schema}' AND grantee = 'PUBLIC'
UNION ALL
SELECT 'app_rw_members_remaining',
       count(*) = 0,
       coalesce(string_agg(member.rolname, ','), 'لا أحد')
FROM pg_auth_members m
JOIN pg_roles member ON member.oid = m.member
JOIN pg_roles granted ON granted.oid = m.roleid
WHERE granted.rolname = '{PostgresServerHardening.AppReadWriteRole}'
UNION ALL
SELECT 'identity_functions_present',
       count(*) = 3,
       count(*)::text || '/3 دوال هوية'
FROM pg_proc p
JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = '{schema}'
  AND p.proname IN ('fn_app_user_id', 'fn_app_role',
                    'fn_app_association_id');
";
        }

        private static readonly Regex LiteralPassword = new(
            @"PASSWORD\s+'[^']*'", RegexOptions.Compiled
            | RegexOptions.IgnoreCase);
        private static readonly Regex BareBypassRls = new(
            @"(?<!NO)\bBYPASSRLS\b", RegexOptions.Compiled);
        private static readonly Regex BareSuperuser = new(
            @"(?<!NO)\bSUPERUSER\b", RegexOptions.Compiled);

        /// <summary>
        /// حارس نصي قبل تشغيل أي سكربت مولّد إداريًا: كلمة سر
        /// حرفية، BYPASSRLS/SUPERUSER بلا نفي، منح لـPUBLIC،
        /// أو trust في pg_hba — أيٌّ منها يوقف التشغيل.
        /// قائمة فارغة = النص سليم الشكل (لا إثبات تطبيق؛
        /// إثبات التطبيق استعلام التحقق على القاعدة).
        /// </summary>
        public static IReadOnlyList<string> FindSafetyViolations(
            string script)
        {
            ArgumentNullException.ThrowIfNull(script);
            var violations = new List<string>();
            if (LiteralPassword.IsMatch(script))
                violations.Add(
                    "كلمة سر حرفية في النص؛ الأسرار من الخزنة فقط.");
            if (BareBypassRls.IsMatch(script))
                violations.Add(
                    "BYPASSRLS بلا نفي؛ كل أدوار التطبيق "
                    + "NOBYPASSRLS.");
            if (BareSuperuser.IsMatch(script))
                violations.Add(
                    "SUPERUSER بلا نفي في نص تحصين.");
            if (script.Contains("TO PUBLIC",
                    StringComparison.OrdinalIgnoreCase))
                violations.Add("منح لـPUBLIC في نص تحصين.");
            foreach (var line in script.Split('\n'))
            {
                var trimmed = line.Trim();
                if ((trimmed.StartsWith("host",
                         StringComparison.OrdinalIgnoreCase)
                     || trimmed.StartsWith("local",
                         StringComparison.OrdinalIgnoreCase))
                    && trimmed.EndsWith("trust",
                        StringComparison.OrdinalIgnoreCase))
                    violations.Add(
                        "طريقة trust في pg_hba ممنوعة.");
            }
            return violations;
        }
    }
}
