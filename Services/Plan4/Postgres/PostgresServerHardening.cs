using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 — مهمة 62: تحصين خادم PostgreSQL (أدوار أقل امتياز،
    /// triggers، تدقيق خادمي بسلسلة hash) + مهمة 65: سياسة تزامن
    /// جهازين. منطق نقي (BCL فقط): يولّد نصوص SQL ولا يتصل بشيء؛
    /// التنفيذ الفعلي خطوة إدارية موثقة، وبروفته الوهمية في
    /// tools/plan4-postgres/run_rehearsal.py (33/33 على PG 16 معزول).
    /// نص السكربت الأساسي مطابق حرفيًا لملف
    /// tools/plan4-postgres/62_roles_triggers_audit.sql عدا سطر
    /// psql ‏(\set) الذي لا يفهمه Npgsql — أي تعديل هناك يُعاد
    /// توليده هنا، ويحرس التطابقَ اختبارُ بصمة في الاختبارات.
    /// لا كلمة سر في أي نص مولّد أبدًا: حساب دخول الجهاز يُنشأ
    /// وكلمة سره من الخزنة مباشرة خارج هذه النصوص.
    /// </summary>
    public static class PostgresServerHardening
    {
        public const string OwnerRole = "triplea_owner";
        public const string MigratorRole = "triplea_migrator";
        public const string AppReadWriteRole = "triplea_app_rw";
        public const string AppReadOnlyRole = "triplea_app_ro";
        public const string AuditorRole = "triplea_auditor";
        public const string BackupRole = "triplea_backup";

        public static IReadOnlyList<string> GroupRoles { get; } = new[]
        {
            OwnerRole, MigratorRole, AppReadWriteRole,
            AppReadOnlyRole, AuditorRole, BackupRole
        };

        // معرّف صارم لما يُبنى ديناميكيًا هنا (أضيق من معرّف
        // الاتصال: بلا نقطة ولا شرطة) حتى لا يُحقن SQL عبر اسم.
        private static readonly Regex StrictIdentifier = new(
            @"^[A-Za-z_][A-Za-z0-9_]{0,62}$", RegexOptions.Compiled);

        public static bool IsStrictIdentifier(string? value) =>
            value != null && StrictIdentifier.IsMatch(value);

        private static string RequireIdentifier(
            string value, string paramName)
        {
            if (!IsStrictIdentifier(value))
                throw new ArgumentException(
                    "معرّف PostgreSQL غير صالح: " + value, paramName);
            return value;
        }

        /// <summary>
        /// سكربت 62 الأساسي: أدوار/مخططات/صلاحيات/سجل تدقيق
        /// append-only بسلسلة sha256 ودوال الربط والحماية.
        /// Idempotent؛ يُشغَّل بحساب إداري مرة قبل منح الأجهزة.
        /// </summary>
        public static string BuildRolesTriggersAuditScript() =>
            // تطبيع CRLF إلى LF: النص الحرفي يرث نهايات
            // أسطر ملف المصدر (checkout ويندوز = CRLF)،
            // والبصمة والملف المُجرَّب على LF، فلا تتغير
            // البصمة باختلاف بيئة البناء.
            RolesTriggersAuditSql.Replace("\r\n", "\n");

        /// <summary>
        /// ربط جداول العمل بالتدقيق/RowVersion/حماية المُرحَّل
        /// من أوصاف النموذج نفسها: عمود IsConcurrencyToken يعني
        /// trigger رفع خادمي، وجدول فيه عمود Status يُحمى بقيمة
        /// Posted افتراضيًا (جدول بلا Status لا يُحمى؛
        /// أي استثناء يُراجع قبل القطع). الجداول غير القابلة
        /// للتعديل (IsMutable=false) تُدقَّق بلا RowVersion.
        /// </summary>
        public static string BuildAttachScript(
            IReadOnlyList<PgTableDescriptor> tables,
            string schema = "triplea")
        {
            ArgumentNullException.ThrowIfNull(tables);
            RequireIdentifier(schema, nameof(schema));
            var sb = new StringBuilder();
            foreach (var table in tables
                         .OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                RequireIdentifier(table.Name, nameof(tables));
                var pk = table.Columns.FirstOrDefault(
                             c => c.IsPrimaryKey)?.Name ?? "Id";
                RequireIdentifier(pk, nameof(tables));
                var hasRowVersion = table.IsMutable && table.Columns.Any(
                    c => c.IsConcurrencyToken);
                var touch = hasRowVersion && table.Columns.Any(
                    c => c.Name == "UpdatedAtUtc");
                var posted = table.Columns.Any(c => c.Name == "Status")
                    ? "'Posted'" : "NULL";
                sb.AppendLine(
                    "SELECT triplea_audit.fn_attach_table(" +
                    $"'{schema}', '{table.Name}', '{pk}', " +
                    $"{(hasRowVersion ? "true" : "false")}, " +
                    $"{(touch ? "true" : "false")}, {posted});");
            }
            return sb.ToString();
        }

        /// <summary>
        /// إنشاء حساب دخول جهاز ومنحه مجموعة واحدة. بلا كلمة سر
        /// في النص: تُضبط من الخزنة في خطوة منفصلة لا تُسجَّل،
        /// والحساب يبقى غير قابل للدخول فعليًا حتى تُضبط.
        /// </summary>
        public static string BuildDeviceLoginScript(
            string deviceRole, string groupRole)
        {
            RequireIdentifier(deviceRole, nameof(deviceRole));
            if (!GroupRoles.Contains(groupRole)
                || groupRole == OwnerRole
                || groupRole == MigratorRole)
                throw new ArgumentException(
                    "حساب الدخول يُمنح app_rw/app_ro/auditor/backup فقط، " +
                    "لا owner ولا migrator: " + groupRole,
                    nameof(groupRole));
            return
                $"CREATE ROLE {deviceRole} LOGIN NOSUPERUSER " +
                "NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;" +
                Environment.NewLine +
                $"GRANT {groupRole} TO {deviceRole};" +
                Environment.NewLine +
                "-- كلمة السر تُضبط من الخزنة خارج هذا النص." +
                Environment.NewLine;
        }

        /// <summary>
        /// سياق الجلسة الذي يقرأه trigger التدقيق (فاعل التطبيق
        /// والجهاز). قيم تُمرَّر معاملات في التنفيذ الحقيقي؛ هنا
        /// تُرفض أي قيمة تحمل اقتباسًا/فاصلة منقوطة بدل تهريبها.
        /// </summary>
        public static string BuildSessionContextScript(
            string appActor, string deviceId)
        {
            foreach (var value in new[] { appActor, deviceId })
            {
                if (string.IsNullOrWhiteSpace(value)
                    || value.IndexOfAny(
                        new[] { '\'', ';', '\r', '\n' }) >= 0)
                    throw new ArgumentException(
                        "قيمة سياق جلسة غير صالحة.");
            }
            return
                $"SELECT set_config('triplea.actor', '{appActor}', false);" +
                Environment.NewLine +
                "SELECT set_config('triplea.device_id', " +
                $"'{deviceId}', false);" + Environment.NewLine;
        }

        private const string RolesTriggersAuditSql = @"
-- =====================================================================
-- خطة 4 — مهمة 62: أدوار PostgreSQL وtriggers وتدقيق خادمي
-- ---------------------------------------------------------------------
-- يُشغَّل مرة واحدة (idempotent: إعادة التشغيل آمنة) بحساب إداري
-- (superuser أو مالك قاعدة البيانات) على قاعدة TRIPLE.A الهدف،
-- قبل القطع أو بعده مباشرة وقبل منح أي جهاز حق الدخول.
--
-- نموذج الأدوار (أقل امتياز، بلا كلمات سر في هذا السكربت أبدًا):
--   triplea_owner    NOLOGIN  مالك المخططات والجداول والدوال.
--   triplea_migrator NOLOGIN  عضو في owner؛ حسابات الترحيل/الترقية
--                             ترثه، والتطبيق اليومي لا يرثه أبدًا.
--   triplea_app_rw   NOLOGIN  قراءة/كتابة جداول التطبيق فقط.
--   triplea_app_ro   NOLOGIN  قراءة جداول التطبيق فقط (تقارير).
--   triplea_auditor  NOLOGIN  قراءة سجل التدقيق فقط، لا بيانات عمل.
--   triplea_backup   NOLOGIN  قراءة كل شيء للنسخ (pg_dump) بلا كتابة؛
--                             حساب النسخ وحده يرثه، لا أجهزة التطبيق.
-- حساب دخول كل جهاز (LOGIN) يُنشأ خارج هذا السكربت وكلمة سره من
-- الخزنة مباشرة (لا تُكتب في ملف ولا في سجل)، ثم يُمنح مجموعة
-- واحدة: GRANT triplea_app_rw TO <device_login>;
--
-- التدقيق خادمي: trigger على كل جدول عمل يكتب في
-- triplea_audit.audit_log حتى لو تجاوز العميل التطبيق نفسه.
-- السجل append-only (trigger يمنع UPDATE/DELETE/TRUNCATE حتى على
-- المالك) ومربوط بسلسلة hash (sha256) تكشف أي حذف/تعديل لاحق.
-- التطبيق لا يملك أي صلاحية على مخطط التدقيق: الكتابة تتم فقط
-- عبر دالة SECURITY DEFINER مملوكة لـ triplea_owner.
-- ملحوظة حدّية: superuser يستطيع تجاوز كل ذلك؛ حمايته مسؤولية
-- الخادم (حساب إداري واحد، لا يُستخدم من التطبيق).
-- =====================================================================


BEGIN;

-- ---------------------------------------------------------------------
-- 1) الأدوار
-- ---------------------------------------------------------------------
DO $roles$
DECLARE
    r text;
BEGIN
    FOREACH r IN ARRAY ARRAY[
        'triplea_owner', 'triplea_migrator',
        'triplea_app_rw', 'triplea_app_ro', 'triplea_auditor',
        'triplea_backup']
    LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format(
                'CREATE ROLE %I NOLOGIN NOSUPERUSER NOCREATEDB '
                'NOCREATEROLE NOREPLICATION NOBYPASSRLS', r);
        ELSE
            -- إعادة فرض الصفات الآمنة إن عُدّلت يدويًا لاحقًا.
            EXECUTE format(
                'ALTER ROLE %I NOLOGIN NOSUPERUSER NOCREATEDB '
                'NOCREATEROLE NOREPLICATION NOBYPASSRLS', r);
        END IF;
    END LOOP;
END
$roles$;

-- المرحِّل يرث المالك (DDL)؛ لا عضويات أخرى بين المجموعات.
GRANT triplea_owner TO triplea_migrator;

-- ---------------------------------------------------------------------
-- 2) المخططات وإغلاق public
-- ---------------------------------------------------------------------
CREATE SCHEMA IF NOT EXISTS triplea       AUTHORIZATION triplea_owner;
CREATE SCHEMA IF NOT EXISTS triplea_audit AUTHORIZATION triplea_owner;
ALTER SCHEMA triplea       OWNER TO triplea_owner;
ALTER SCHEMA triplea_audit OWNER TO triplea_owner;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON SCHEMA triplea FROM PUBLIC;
REVOKE ALL ON SCHEMA triplea_audit FROM PUBLIC;

-- لا إنشاء كائنات في قاعدة البيانات لغير المالك/المرحِّل.
DO $dbrevoke$
BEGIN
    EXECUTE format('REVOKE CREATE ON DATABASE %I FROM PUBLIC',
                   current_database());
    EXECUTE format('REVOKE TEMPORARY ON DATABASE %I FROM PUBLIC',
                   current_database());
END
$dbrevoke$;

GRANT USAGE ON SCHEMA triplea
    TO triplea_app_rw, triplea_app_ro, triplea_backup;
-- التدقيق: المدقق والنسخ فقط يريان المخطط؛ التطبيق لا يراه أصلًا.
GRANT USAGE ON SCHEMA triplea_audit
    TO triplea_auditor, triplea_backup;

-- ---------------------------------------------------------------------
-- 3) صلاحيات جداول التطبيق الحالية والمستقبلية
--    (الافتراضية تخص الجداول التي ينشئها owner أو migrator لاحقًا،
--     فلا يحتاج كل جدول جديد منحًا يدويًا يُنسى)
-- ---------------------------------------------------------------------
GRANT SELECT, INSERT, UPDATE, DELETE
    ON ALL TABLES IN SCHEMA triplea TO triplea_app_rw;
GRANT SELECT ON ALL TABLES IN SCHEMA triplea TO triplea_app_ro;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA triplea
    TO triplea_app_rw;
-- النسخ الاحتياطي: قراءة شاملة بلا أي كتابة (pg_dump كامل
-- يشمل سجل التدقيق وsequences)؛ الاستعادة حساب مرحِّل لا نسخ.
GRANT SELECT ON ALL TABLES IN SCHEMA triplea TO triplea_backup;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA triplea
    TO triplea_backup;
GRANT SELECT ON ALL TABLES IN SCHEMA triplea_audit
    TO triplea_backup;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA triplea_audit
    TO triplea_backup;

ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner IN SCHEMA triplea
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO triplea_app_rw;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner IN SCHEMA triplea
    GRANT SELECT ON TABLES TO triplea_app_ro;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner IN SCHEMA triplea
    GRANT USAGE, SELECT ON SEQUENCES TO triplea_app_rw;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_migrator IN SCHEMA triplea
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO triplea_app_rw;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_migrator IN SCHEMA triplea
    GRANT SELECT ON TABLES TO triplea_app_ro;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_migrator IN SCHEMA triplea
    GRANT USAGE, SELECT ON SEQUENCES TO triplea_app_rw;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner IN SCHEMA triplea
    GRANT SELECT ON TABLES TO triplea_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner IN SCHEMA triplea
    GRANT USAGE, SELECT ON SEQUENCES TO triplea_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_migrator IN SCHEMA triplea
    GRANT SELECT ON TABLES TO triplea_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_migrator IN SCHEMA triplea
    GRANT USAGE, SELECT ON SEQUENCES TO triplea_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner
    IN SCHEMA triplea_audit
    GRANT SELECT ON TABLES TO triplea_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE triplea_owner
    IN SCHEMA triplea_audit
    GRANT USAGE, SELECT ON SEQUENCES TO triplea_backup;

-- ---------------------------------------------------------------------
-- 4) سجل التدقيق (append-only + سلسلة hash)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS triplea_audit.audit_log (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    occurred_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    txid            bigint      NOT NULL DEFAULT txid_current(),
    session_actor   text        NOT NULL DEFAULT session_user,
    effective_actor text        NOT NULL DEFAULT current_user,
    app_actor       text,   -- من triplea.actor (مستخدم التطبيق)
    device_id       text,   -- من triplea.device_id (الجهاز)
    schema_name     text        NOT NULL,
    table_name      text        NOT NULL,
    operation       text        NOT NULL
                    CHECK (operation IN ('INSERT','UPDATE','DELETE')),
    pk              jsonb,
    old_row         jsonb,
    new_row         jsonb,
    changed_columns text[],
    prev_hash       bytea       NOT NULL
                    CHECK (octet_length(prev_hash) = 32),
    entry_hash      bytea       NOT NULL UNIQUE
                    CHECK (octet_length(entry_hash) = 32)
);
ALTER TABLE triplea_audit.audit_log OWNER TO triplea_owner;
CREATE INDEX IF NOT EXISTS audit_log_table_time_idx
    ON triplea_audit.audit_log (table_name, occurred_at);
CREATE INDEX IF NOT EXISTS audit_log_actor_time_idx
    ON triplea_audit.audit_log (session_actor, occurred_at);

REVOKE ALL ON triplea_audit.audit_log FROM PUBLIC;
REVOKE ALL ON triplea_audit.audit_log
    FROM triplea_app_rw, triplea_app_ro;
GRANT SELECT ON triplea_audit.audit_log
    TO triplea_auditor, triplea_backup;
-- sequence الهوية أُنشئ مع الجدول بيد المشغّل لا المالك،
-- فالصلاحيات الافتراضية لا تلحقه؛ وpg_dump يحتاج USAGE
-- لقراءة last_value وإلا فشل النسخ كله عند أول نسخة.
GRANT USAGE, SELECT
    ON SEQUENCE triplea_audit.audit_log_id_seq
    TO triplea_backup;
-- حتى المالك لا يعدّل/يحذف بالصلاحيات؛ والـ trigger أدناه يمنع
-- فعليًا حتى لو أُعيد المنح سهوًا.
REVOKE UPDATE, DELETE, TRUNCATE ON triplea_audit.audit_log
    FROM triplea_owner;

-- بصمة القيد: دالة واحدة يستخدمها الـ trigger والتحقق معًا حتى
-- لا تتباعد صيغة الحساب بين الكتابة والمراجعة. الوقت بصيغة UTC
-- نصية ثابتة (لا تتأثر بإعداد TimeZone للجلسة المراجِعة).
CREATE OR REPLACE FUNCTION triplea_audit.fn_entry_hash(
    p_prev_hash bytea, p_occurred_at timestamptz, p_txid bigint,
    p_session_actor text, p_effective_actor text,
    p_app_actor text, p_device_id text,
    p_schema_name text, p_table_name text, p_operation text,
    p_pk jsonb, p_old_row jsonb, p_new_row jsonb,
    p_changed_columns text[])
RETURNS bytea
LANGUAGE sql IMMUTABLE
SET search_path = pg_catalog
AS $fn$
    SELECT sha256(
        p_prev_hash || convert_to(concat_ws('|',
            to_char(p_occurred_at AT TIME ZONE 'UTC',
                    'YYYY-MM-DD""T""HH24:MI:SS.US""Z""'),
            p_txid::text,
            p_session_actor, p_effective_actor,
            coalesce(p_app_actor, ''), coalesce(p_device_id, ''),
            p_schema_name, p_table_name, p_operation,
            coalesce(p_pk::text, ''),
            coalesce(p_old_row::text, ''),
            coalesce(p_new_row::text, ''),
            coalesce(array_to_string(p_changed_columns, ','), '')
        ), 'UTF8'));
$fn$;
ALTER FUNCTION triplea_audit.fn_entry_hash(
    bytea, timestamptz, bigint, text, text, text, text,
    text, text, text, jsonb, jsonb, jsonb, text[])
    OWNER TO triplea_owner;

-- دالة التدقيق العامة. TG_ARGV[0] = اسم عمود المفتاح (افتراضي Id).
-- قفل استشاري على مستوى المعاملة يرتّب إلحاق السلسلة: كتابات
-- جهازين متزامنة لا تتشعب السلسلة ولا تتكرر بصمة. الثمن تسلسل
-- قصير داخل المعاملة — مقبول لحجم مكتب، ومقصود لسلامة الترتيب.
CREATE OR REPLACE FUNCTION triplea_audit.fn_audit()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, triplea_audit
AS $fn$
DECLARE
    v_pk_column text := coalesce(TG_ARGV[0], 'Id');
    v_old jsonb := CASE WHEN TG_OP IN ('UPDATE','DELETE')
                        THEN to_jsonb(OLD) END;
    v_new jsonb := CASE WHEN TG_OP IN ('INSERT','UPDATE')
                        THEN to_jsonb(NEW) END;
    v_changed text[];
    v_prev bytea;
    v_now timestamptz := clock_timestamp();
    v_app_actor text :=
        nullif(current_setting('triplea.actor', true), '');
    v_device text :=
        nullif(current_setting('triplea.device_id', true), '');
    v_pk jsonb;
BEGIN
    IF TG_OP = 'UPDATE' THEN
        -- أعمدة العمل فقط: توكن التزامن/اللمس آلية لا حدث عمل،
        -- فلا تظهر في changed_columns ولا تصنع قيدًا وحدها.
        SELECT array_agg(k ORDER BY k) INTO v_changed
        FROM jsonb_object_keys(v_old) AS k
        WHERE k NOT IN ('RowVersion', 'UpdatedAtUtc')
          AND v_old -> k IS DISTINCT FROM v_new -> k;
        IF v_changed IS NULL THEN
            RETURN NEW;
        END IF;
    END IF;

    v_pk := jsonb_build_object(v_pk_column,
        coalesce(v_new -> v_pk_column, v_old -> v_pk_column));

    PERFORM pg_advisory_xact_lock(727272);
    SELECT entry_hash INTO v_prev
    FROM triplea_audit.audit_log ORDER BY id DESC LIMIT 1;
    v_prev := coalesce(v_prev, decode(repeat('00', 32), 'hex'));

    INSERT INTO triplea_audit.audit_log (
        occurred_at, txid, session_actor, effective_actor,
        app_actor, device_id, schema_name, table_name, operation,
        pk, old_row, new_row, changed_columns, prev_hash, entry_hash)
    VALUES (
        v_now, txid_current(), session_user, current_user,
        v_app_actor, v_device, TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP,
        v_pk, v_old, v_new, v_changed, v_prev,
        triplea_audit.fn_entry_hash(
            v_prev, v_now, txid_current(), session_user, current_user,
            v_app_actor, v_device, TG_TABLE_SCHEMA, TG_TABLE_NAME,
            TG_OP, v_pk, v_old, v_new, v_changed));

    RETURN coalesce(NEW, OLD);
END
$fn$;
ALTER FUNCTION triplea_audit.fn_audit() OWNER TO triplea_owner;
REVOKE ALL ON FUNCTION triplea_audit.fn_audit() FROM PUBLIC;

-- منع التعديل/الحذف/الإفراغ على السجل نفسه.
CREATE OR REPLACE FUNCTION triplea_audit.fn_audit_immutable()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $fn$
BEGIN
    RAISE EXCEPTION 'triplea_audit.audit_log is append-only (% denied)',
        TG_OP USING ERRCODE = '42501';
END
$fn$;
ALTER FUNCTION triplea_audit.fn_audit_immutable()
    OWNER TO triplea_owner;

DROP TRIGGER IF EXISTS audit_log_no_update
    ON triplea_audit.audit_log;
CREATE TRIGGER audit_log_no_update
    BEFORE UPDATE OR DELETE ON triplea_audit.audit_log
    FOR EACH ROW EXECUTE FUNCTION triplea_audit.fn_audit_immutable();
DROP TRIGGER IF EXISTS audit_log_no_truncate
    ON triplea_audit.audit_log;
CREATE TRIGGER audit_log_no_truncate
    BEFORE TRUNCATE ON triplea_audit.audit_log
    FOR EACH STATEMENT
    EXECUTE FUNCTION triplea_audit.fn_audit_immutable();

-- التحقق من السلسلة: يعيد عدد المفحوص وأول قيد مكسور (NULL=سليم).
-- يكشف تعديل محتوى، حذف قيد أوسط (انكسار prev)، وإعادة ترتيب.
CREATE OR REPLACE FUNCTION triplea_audit.fn_verify_chain(
    p_from_id bigint DEFAULT 0)
RETURNS TABLE (checked bigint, first_bad_id bigint)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, triplea_audit
AS $fn$
DECLARE
    r record;
    v_expected_prev bytea;
    v_first boolean := true;
BEGIN
    checked := 0;
    first_bad_id := NULL;
    FOR r IN
        SELECT * FROM triplea_audit.audit_log
        WHERE id > p_from_id ORDER BY id
    LOOP
        checked := checked + 1;
        IF v_first THEN
            -- بداية النطاق: prev يجب أن يطابق القيد السابق إن وجد،
            -- وإلا فهو جذر السلسلة (أصفار).
            SELECT entry_hash INTO v_expected_prev
            FROM triplea_audit.audit_log
            WHERE id < r.id ORDER BY id DESC LIMIT 1;
            v_expected_prev := coalesce(
                v_expected_prev, decode(repeat('00', 32), 'hex'));
            v_first := false;
        END IF;
        IF r.prev_hash <> v_expected_prev
           OR r.entry_hash <> triplea_audit.fn_entry_hash(
                r.prev_hash, r.occurred_at, r.txid, r.session_actor,
                r.effective_actor, r.app_actor, r.device_id,
                r.schema_name, r.table_name, r.operation, r.pk,
                r.old_row, r.new_row, r.changed_columns) THEN
            first_bad_id := r.id;
            RETURN NEXT;
            RETURN;
        END IF;
        v_expected_prev := r.entry_hash;
    END LOOP;
    RETURN NEXT;
END
$fn$;
ALTER FUNCTION triplea_audit.fn_verify_chain(bigint)
    OWNER TO triplea_owner;
REVOKE ALL ON FUNCTION triplea_audit.fn_verify_chain(bigint)
    FROM PUBLIC;
GRANT EXECUTE ON FUNCTION triplea_audit.fn_verify_chain(bigint)
    TO triplea_auditor;

-- ---------------------------------------------------------------------
-- 5) triggers العمل: رفع RowVersion خادميًا + حماية المُرحَّل
--    RowVersion توكن تزامن متفائل (EF IsConcurrencyToken): الخادم
--    يزيده حتمًا مع كل UPDATE فلا يستطيع عميل نسيانه أو تزويره،
--    وشرط WHERE ""RowVersion""=@seen في العميل يكشف التعارض.
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION triplea_audit.fn_bump_rowversion()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $fn$
BEGIN
    NEW.""RowVersion"" := OLD.""RowVersion"" + 1;
    RETURN NEW;
END
$fn$;
ALTER FUNCTION triplea_audit.fn_bump_rowversion()
    OWNER TO triplea_owner;

CREATE OR REPLACE FUNCTION triplea_audit.fn_bump_rowversion_touch()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $fn$
BEGIN
    NEW.""RowVersion"" := OLD.""RowVersion"" + 1;
    NEW.""UpdatedAtUtc"" := clock_timestamp() AT TIME ZONE 'UTC';
    RETURN NEW;
END
$fn$;
ALTER FUNCTION triplea_audit.fn_bump_rowversion_touch()
    OWNER TO triplea_owner;

-- قيد مُرحَّل (Posted) لا يُعدَّل ولا يُحذف من التطبيق؛ التصحيح
-- بقيد عكسي. الاستثناء الوحيد: جلسة عضو في triplea_migrator
-- تعلن صراحة triplea.allow_posted_mutation=on (إصلاح إداري موثق،
-- ويظل مدققًا بسجل التدقيق). إعداد الجلسة وحده لا يكفي التطبيق.
CREATE OR REPLACE FUNCTION triplea_audit.fn_guard_posted()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $fn$
DECLARE
    v_posted_status text := coalesce(TG_ARGV[0], 'Posted');
BEGIN
    IF OLD.""Status"" = v_posted_status THEN
        IF current_setting('triplea.allow_posted_mutation', true)
               = 'on'
           AND pg_has_role(session_user, 'triplea_migrator', 'member')
        THEN
            RETURN coalesce(NEW, OLD);
        END IF;
        RAISE EXCEPTION
            'posted row %.% is immutable (% denied); reverse it instead',
            TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP
            USING ERRCODE = '42501';
    END IF;
    RETURN coalesce(NEW, OLD);
END
$fn$;
ALTER FUNCTION triplea_audit.fn_guard_posted() OWNER TO triplea_owner;

-- ---------------------------------------------------------------------
-- 6) ربط جدول عمل بالتدقيق والحمايات (يستدعيه المرحِّل لكل جدول)
--    مثال: SELECT triplea_audit.fn_attach_table(
--              'triplea','JournalEntries','Id', true, true, 'Posted');
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION triplea_audit.fn_attach_table(
    p_schema text, p_table text,
    p_pk_column text DEFAULT 'Id',
    p_rowversion boolean DEFAULT true,
    p_touch boolean DEFAULT false,
    p_posted_status text DEFAULT NULL)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, triplea_audit
AS $fn$
BEGIN
    IF p_schema !~ '^[A-Za-z_][A-Za-z0-9_]{0,62}$'
       OR p_table !~ '^[A-Za-z_][A-Za-z0-9_]{0,62}$'
       OR p_pk_column !~ '^[A-Za-z_][A-Za-z0-9_]{0,62}$' THEN
        RAISE EXCEPTION 'invalid identifier: %.% (%)',
            p_schema, p_table, p_pk_column USING ERRCODE = '42602';
    END IF;

    EXECUTE format(
        'DROP TRIGGER IF EXISTS trg_triplea_audit ON %I.%I',
        p_schema, p_table);
    EXECUTE format(
        'CREATE TRIGGER trg_triplea_audit '
        'AFTER INSERT OR UPDATE OR DELETE ON %I.%I '
        'FOR EACH ROW EXECUTE FUNCTION '
        'triplea_audit.fn_audit(%L)',
        p_schema, p_table, p_pk_column);

    EXECUTE format(
        'DROP TRIGGER IF EXISTS trg_triplea_rowversion ON %I.%I',
        p_schema, p_table);
    IF p_rowversion THEN
        EXECUTE format(
            'CREATE TRIGGER trg_triplea_rowversion '
            'BEFORE UPDATE ON %I.%I FOR EACH ROW EXECUTE FUNCTION '
            'triplea_audit.fn_bump_rowversion%s()',
            p_schema, p_table,
            CASE WHEN p_touch THEN '_touch' ELSE '' END);
    END IF;

    EXECUTE format(
        'DROP TRIGGER IF EXISTS trg_triplea_guard_posted ON %I.%I',
        p_schema, p_table);
    IF p_posted_status IS NOT NULL THEN
        EXECUTE format(
            'CREATE TRIGGER trg_triplea_guard_posted '
            'BEFORE UPDATE OR DELETE ON %I.%I '
            'FOR EACH ROW EXECUTE FUNCTION '
            'triplea_audit.fn_guard_posted(%L)',
            p_schema, p_table, p_posted_status);
    END IF;
END
$fn$;
ALTER FUNCTION triplea_audit.fn_attach_table(
    text, text, text, boolean, boolean, text) OWNER TO triplea_owner;
REVOKE ALL ON FUNCTION triplea_audit.fn_attach_table(
    text, text, text, boolean, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION triplea_audit.fn_attach_table(
    text, text, text, boolean, boolean, text) TO triplea_migrator;

COMMIT;

-- تحقق سريع بعد التشغيل (اختياري، للعرض فقط):
--   SELECT rolname, rolcanlogin, rolsuper FROM pg_roles
--    WHERE rolname LIKE 'triplea%';
--   SELECT * FROM triplea_audit.fn_verify_chain();
";
    }

    /// <summary>حكم خطأ تزامن: إعادة، تعارض يُعرض، أو نهائي.</summary>
    public enum PgConcurrencyVerdict
    {
        Retry,
        Conflict,
        Terminal
    }

    /// <summary>
    /// مهمة 65: قواعد تزامن جهازين على PostgreSQL. الكتابة
    /// العادية متفائلة (RowVersion يرفعه الخادم؛ 0 صف متأثر =
    /// تعارض يُعاد قراءته ويُعرض لا يُبتلع). أخطاء التسلسل
    /// والجمود وانقطاع القفل قابلة لإعادة محدودة بتراجع حتمي،
    /// وانتهاكات القيود نهائية لا تُعاد. أقصى محاولات ثابت حتى
    /// لا تتحول إعادة المحاولة إلى حلقة صامتة على جهاز ثانٍ.
    /// </summary>
    public static class PgConcurrencyPolicy
    {
        public const int MaxAttempts = 5;

        public static PgConcurrencyVerdict Classify(string? sqlState) =>
            sqlState switch
            {
                // serialization_failure / deadlock_detected /
                // lock_not_available (NOWAIT وlock_timeout)
                "40001" or "40P01" or "55P03" =>
                    PgConcurrencyVerdict.Retry,
                // unique_violation: غالبًا إدخال مكرر من جهازين؛
                // يُعرض كتعارض ولا يُعاد تلقائيًا
                "23505" => PgConcurrencyVerdict.Conflict,
                _ => PgConcurrencyVerdict.Terminal
            };

        public static bool ShouldRetry(string? sqlState, int attempt) =>
            attempt >= 1 && attempt < MaxAttempts
            && Classify(sqlState) == PgConcurrencyVerdict.Retry;

        /// <summary>تراجع حتمي متصاعد بسقف (بلا عشوائية: قابل للاختبار).</summary>
        public static TimeSpan Backoff(int attempt)
        {
            if (attempt < 1)
                throw new ArgumentOutOfRangeException(nameof(attempt));
            var ms = Math.Min(50 * (1 << Math.Min(attempt - 1, 5)), 1000);
            return TimeSpan.FromMilliseconds(ms);
        }

        /// <summary>
        /// قفل استشاري لكل مجمّع عمل (عميل/قيد) داخل المعاملة:
        /// جهاز واحد يحرّك المجمّع، والثاني يرى false فورًا بدل
        /// انتظار صامت. المفتاح نصي ثابت الصيغة.
        /// </summary>
        public static string AdvisoryLockKey(string aggregate, long id)
        {
            if (!PostgresServerHardening.IsStrictIdentifier(aggregate))
                throw new ArgumentException(
                    "اسم مجمّع غير صالح: " + aggregate, nameof(aggregate));
            return $"triplea:{aggregate}:{id}";
        }
    }
}
