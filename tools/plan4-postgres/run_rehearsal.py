#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
خطة 4 — بروفة PostgreSQL معزولة تمامًا (مهام 62 + 64 + 65).

ينشئ عنقود PostgreSQL وهميًا في مجلد مؤقت (مقبس Unix فقط، بلا
شبكة، بلا بيانات حقيقية)، ثم:
  62) يطبق 62_roles_triggers_audit.sql مرتين (idempotent) ويفحص
      الأدوار والصلاحيات والتدقيق بسلسلة hash وحماية المُرحَّل.
  64) بروفة قطع: مصدر SQLite وهمي ببيانات ذهبية ثابتة -> نسخ CSV
      إلى PostgreSQL بحساب جهاز (app_rw) -> مطابقة ذهبية (عدد،
      مجاميع فلوس، بصمة محتوى، نطاق مفاتيح، سلامة FK) -> عبث
      متعمد يجب أن تكشفه المطابقة والتدقيق -> استرجاع ومطابقة.
  65) تزامن جهازين (جلستا psql حقيقيتان): تعارض RowVersion
      المتفائل، قفل FOR UPDATE NOWAIT/timeout، إجهاض Serializable
      ‏(40001)، قفل استشاري لكل مجمّع، جمود (40P01)، وكتابات
      متزامنة لا تكسر سلسلة التدقيق.

التشغيل كمستخدم postgres (initdb يرفض root):
  python3 run_rehearsal.py            # يعيد التشغيل عبر su تلقائيًا
المخرجات: أسطر PASS/FAIL + JSON أخير. كود الخروج 0 عند نجاح الكل.
لا يمس أي قاعدة حقيقية ولا ينشر شيئًا؛ العنقود يُحذف في النهاية
إلا مع --keep.
"""
import csv
import hashlib
import json
import os
import pty
import select
import shutil
import sqlite3
import subprocess
import sys
import termios
import tempfile
import threading
import time
from decimal import Decimal

HERE = os.path.dirname(os.path.abspath(__file__))
SQL62 = os.path.join(HERE, "62_roles_triggers_audit.sql")
PGBIN = "/usr/lib/postgresql/16/bin"
PORT = "55439"

RESULTS = []


def check(name, ok, detail=""):
    RESULTS.append({"name": name, "pass": bool(ok), "detail": str(detail)})
    print(f"{'PASS' if ok else 'FAIL'}  {name}" +
          (f"  [{detail}]" if detail else ""), flush=True)
    return ok


class Pg:
    """عنقود وهمي معزول: مقبس Unix داخل مجلد مؤقت فقط."""

    def __init__(self):
        self.dir = tempfile.mkdtemp(prefix="plan4-pg-dummy-")
        self.data = os.path.join(self.dir, "data")
        self.sock = os.path.join(self.dir, "sock")
        os.makedirs(self.sock)

    def run(self, argv, **kw):
        return subprocess.run(argv, capture_output=True, text=True,
                              timeout=120, **kw)

    def start(self):
        r = self.run([f"{PGBIN}/initdb", "-D", self.data, "-U", "postgres",
                      "--auth=trust", "--encoding=UTF8", "--no-instructions"])
        if r.returncode != 0:
            raise RuntimeError("initdb failed: " + r.stderr[-2000:])
        r = self.run([f"{PGBIN}/pg_ctl", "-D", self.data, "-l",
                      os.path.join(self.dir, "pg.log"), "-o",
                      f"-k {self.sock} -p {PORT} -c listen_addresses='' "
                      "-c fsync=off -c deadlock_timeout=200ms",
                      "-w", "start"])
        if r.returncode != 0:
            raise RuntimeError("pg_ctl start failed: " + r.stderr[-2000:] +
                               self._log_tail())

    def _log_tail(self):
        try:
            with open(os.path.join(self.dir, "pg.log")) as f:
                return f.read()[-2000:]
        except OSError:
            return ""

    def stop(self):
        self.run([f"{PGBIN}/pg_ctl", "-D", self.data, "-m", "immediate",
                  "-w", "stop"])

    def psql(self, user, sql, db="triplea_dummy", tuples=True):
        """تنفيذ SQL دفعة واحدة؛ يعيد (rc, stdout, stderr)."""
        args = ["psql", "-h", self.sock, "-p", PORT, "-U", user,
                "-d", db, "-v", "ON_ERROR_STOP=1", "-X", "-q"]
        if tuples:
            args += ["-At", "-F", "|"]
        r = subprocess.run(args, input=sql, capture_output=True,
                           text=True, timeout=120)
        return r.returncode, r.stdout.strip(), r.stderr.strip()

    def scalar(self, user, sql, db="triplea_dummy"):
        rc, out, err = self.psql(user, sql, db)
        if rc != 0:
            raise RuntimeError(f"psql({user}) failed: {err}\nSQL: {sql}")
        return out

    def session(self, user):
        return Session(self, user)


class Session:
    """جلسة psql تفاعلية عبر pty (جهاز واحد) للتحكم في المعاملات."""

    def __init__(self, pg, user):
        self.master, slave = pty.openpty()
        attrs = termios.tcgetattr(slave)
        attrs[3] &= ~termios.ECHO  # بلا صدى إدخال يلوث المخرجات
        termios.tcsetattr(slave, termios.TCSANOW, attrs)
        env = dict(os.environ, PAGER="cat", TERM="dumb")
        self.proc = subprocess.Popen(
            ["psql", "-h", pg.sock, "-p", PORT, "-U", user,
             "-d", "triplea_dummy", "-X", "-At", "-F", "|",
             "-v", "ON_ERROR_STOP=0", "-P", "pager=off",
             "--set=PROMPT1=", "--set=PROMPT2="],
            stdin=slave, stdout=slave, stderr=slave, close_fds=True,
            env=env)
        os.close(slave)
        self.buf = ""
        self.seq = 0
        self.send("SELECT 'ready';")

    def _read_until(self, marker, timeout=30):
        deadline = time.time() + timeout
        while marker not in self.buf:
            if time.time() > deadline:
                raise TimeoutError(
                    f"waiting for {marker!r}; got: {self.buf[-500:]!r}")
            r, _, _ = select.select([self.master], [], [], 0.5)
            if r:
                try:
                    chunk = os.read(self.master, 65536).decode(
                        "utf-8", "replace")
                except OSError:
                    break
                if not chunk:
                    break
                self.buf += chunk
        idx = self.buf.index(marker)
        out, self.buf = self.buf[:idx], self.buf[idx + len(marker):]
        return out

    def send(self, sql, timeout=30):
        """يرسل SQL ويعيد المخرجات قبل علامة الإتمام (بلا صدى الإدخال)."""
        self.seq += 1
        marker = f"__DONE_{self.seq}__"
        os.write(self.master,
                 (sql.rstrip().rstrip(";") + ";\n").encode())
        os.write(self.master, f"\\echo {marker}\n".encode())
        out = self._read_until(marker, timeout)
        lines = [ln.rstrip("\r") for ln in out.split("\n")]
        # إزالة صدى الأسطر المرسلة (pty يعكس الإدخال)
        echoed = {sql.strip(), f"\\echo {marker}"}
        lines = [ln for ln in lines
                 if ln.strip() not in echoed and ln.strip() != ""]
        return "\n".join(lines).strip()

    def close(self):
        try:
            os.write(self.master, b"\\q\n")
            self.proc.wait(timeout=10)
        except Exception:
            self.proc.kill()
        os.close(self.master)


# ----------------------------------------------------------------------
# بيانات ذهبية وهمية (ثابتة، لا علاقة لها ببيانات حقيقية)
# ----------------------------------------------------------------------
GOLDEN_CLIENTS = [
    (1, "عميل وهمي أول", "1500.50", 1, 3),
    (2, "عميل وهمي ثانٍ", "-250.25", 1, 1),
    (3, "Dummy Zero", "0.00", 0, 0),
    (4, "Dummy Large", "1234567.89", 1, 7),
]
GOLDEN_JOURNAL = [
    (10, 1, "1000.00", "Posted", 2),
    (11, 1, "-500.50", "Posted", 1),
    (12, 2, "250.25", "Draft", 0),
    (13, 4, "99999.99", "Posted", 5),
    (14, 4, None, "Draft", 0),
]


def canon(rows):
    """تمثيل قانوني للبصمة: قيم نصية ثابتة التنسيق، NULL = \\N."""
    lines = []
    for row in rows:
        cells = []
        for v in row:
            if v is None:
                cells.append("\\N")
            elif isinstance(v, Decimal):
                cells.append(format(v, ".2f"))
            else:
                cells.append(str(v))
        lines.append("|".join(cells))
    return "\n".join(lines)


def golden_from_sqlite(path):
    con = sqlite3.connect(path)
    con.execute("CREATE TABLE Clients (Id INTEGER PRIMARY KEY, "
                "Name TEXT, Balance TEXT, IsActive INTEGER, "
                "RowVersion INTEGER)")
    con.execute("CREATE TABLE JournalEntries (Id INTEGER PRIMARY KEY, "
                "ClientId INTEGER, Amount TEXT, Status TEXT, "
                "RowVersion INTEGER)")
    con.executemany("INSERT INTO Clients VALUES (?,?,?,?,?)",
                    GOLDEN_CLIENTS)
    con.executemany("INSERT INTO JournalEntries VALUES (?,?,?,?,?)",
                    GOLDEN_JOURNAL)
    con.commit()
    golden = {}
    for table, money_idx in (("Clients", 2), ("JournalEntries", 2)):
        rows = con.execute(
            f"SELECT * FROM {table} ORDER BY Id").fetchall()
        norm = [tuple(Decimal(v) if i == money_idx and v is not None
                      else v for i, v in enumerate(r)) for r in rows]
        money = sum((r[money_idx] for r in norm
                     if r[money_idx] is not None), Decimal("0"))
        golden[table] = {
            "rows": len(rows),
            "money_sum": format(money, ".2f"),
            "min_id": rows[0][0], "max_id": rows[-1][0],
            "sha256": hashlib.sha256(
                canon(norm).encode("utf-8")).hexdigest(),
            "raw": rows,
        }
    con.close()
    return golden


def pg_snapshot(pg, user, table, money_col):
    cols = ('"Id","Name","Balance","IsActive","RowVersion"'
            if table == "Clients" else
            '"Id","ClientId","Amount","Status","RowVersion"')
    out = pg.scalar(user, f'SELECT {cols} FROM triplea."{table}" '
                          f'ORDER BY "Id";')
    rows = []
    for line in out.splitlines():
        if not line:
            continue
        cells = line.split("|")
        row = []
        for i, c in enumerate(cells):
            if c == "":
                row.append(None)
            elif i == 2:
                row.append(Decimal(c))
            elif i in (0, 1, 3, 4) and table == "JournalEntries":
                row.append(int(c) if i != 3 else c)
            elif i in (0, 3, 4):
                row.append(int(c))
            else:
                row.append(c)
        rows.append(tuple(row))
    money = sum((r[2] for r in rows if r[2] is not None), Decimal("0"))
    return {
        "rows": len(rows),
        "money_sum": format(money, ".2f"),
        "min_id": rows[0][0] if rows else None,
        "max_id": rows[-1][0] if rows else None,
        "sha256": hashlib.sha256(canon(rows).encode("utf-8")).hexdigest(),
    }


def reconcile(pg, golden, label):
    ok_all = True
    for table in ("Clients", "JournalEntries"):
        snap = pg_snapshot(pg, "triplea_device_a", table, None)
        g = golden[table]
        ok = all(snap[k] == g[k] for k in
                 ("rows", "money_sum", "min_id", "max_id", "sha256"))
        ok_all &= check(f"64 مطابقة ذهبية {table} ({label})", ok,
                        f"rows={snap['rows']} sum={snap['money_sum']} "
                        f"sha={snap['sha256'][:12]}…")
    return ok_all


def main():
    keep = "--keep" in sys.argv
    pg = Pg()
    print(f"dummy cluster dir: {pg.dir} (socket only, port {PORT})")
    try:
        pg.start()
        ver = pg.scalar("postgres", "SELECT version();", db="postgres")
        check("خادم PG وهمي معزول يعمل", "PostgreSQL 16" in ver, ver[:60])
        pg.scalar("postgres", "CREATE DATABASE triplea_dummy;",
                  db="postgres")

        # ---------------- 62: تطبيق مرتين ----------------
        with open(SQL62, encoding="utf-8") as f:
            sql62 = f.read()
        for i in (1, 2):
            rc, _, err = pg.psql("postgres", sql62, tuples=False)
            check(f"62 تطبيق سكربت الأدوار/التدقيق (مرة {i})",
                  rc == 0, err[-300:] if rc else "idempotent")

        roles = pg.scalar("postgres",
                          "SELECT string_agg(rolname||':'||rolcanlogin"
                          "||':'||rolsuper, ',' ORDER BY rolname) "
                          "FROM pg_roles WHERE rolname LIKE 'triplea%';")
        check("62 ست مجموعات NOLOGIN بلا superuser (منها النسخ)",
              roles.count("false:false") == 6
              and "triplea_backup:false:false" in roles, roles)

        # حسابات أجهزة وهمية (trust على المقبس المحلي فقط؛ في
        # الإنتاج كلمة سر من الخزنة، لا تُكتب هنا أبدًا)
        pg.scalar("postgres", """
            CREATE ROLE triplea_device_a LOGIN;
            CREATE ROLE triplea_device_b LOGIN;
            CREATE ROLE triplea_report_ro LOGIN;
            CREATE ROLE triplea_auditor_login LOGIN;
            CREATE ROLE triplea_migrator_login LOGIN;
            GRANT triplea_app_rw TO triplea_device_a, triplea_device_b;
            GRANT triplea_app_ro TO triplea_report_ro;
            GRANT triplea_auditor TO triplea_auditor_login;
            GRANT triplea_migrator TO triplea_migrator_login;
        """)

        # جداول عمل وهمية ينشئها المالك بعد 62: الصلاحيات
        # الافتراضية يجب أن تمنح app_rw تلقائيًا.
        pg.scalar("postgres", """
            SET ROLE triplea_owner;
            CREATE TABLE triplea."Clients" (
                "Id" bigint PRIMARY KEY, "Name" text NOT NULL,
                "Balance" numeric(18,2) NOT NULL,
                "IsActive" integer NOT NULL,
                "RowVersion" bigint NOT NULL DEFAULT 0);
            CREATE TABLE triplea."JournalEntries" (
                "Id" bigint PRIMARY KEY,
                "ClientId" bigint NOT NULL
                    REFERENCES triplea."Clients"("Id"),
                "Amount" numeric(18,2),
                "Status" text NOT NULL,
                "RowVersion" bigint NOT NULL DEFAULT 0);
            RESET ROLE;
            SELECT triplea_audit.fn_attach_table(
                'triplea','Clients','Id',true,false,NULL);
            SELECT triplea_audit.fn_attach_table(
                'triplea','JournalEntries','Id',true,false,'Posted');
        """)
        # يُفحص كإداري: كجهازٍ يفشل أصلًا (permission denied for
        # schema triplea_audit) وهو بحد ذاته دليل الإغلاق.
        priv = pg.scalar("postgres",
                         "SELECT has_table_privilege('triplea_device_a',"
                         "'triplea.\"Clients\"','INSERT'),"
                         "has_table_privilege('triplea_report_ro',"
                         "'triplea.\"Clients\"','INSERT'),"
                         "has_table_privilege('triplea_device_a',"
                         "'triplea_audit.audit_log','SELECT'),"
                         "has_table_privilege('triplea_auditor_login',"
                         "'triplea_audit.audit_log','SELECT'),"
                         "has_table_privilege('triplea_auditor_login',"
                         "'triplea.\"Clients\"','SELECT'),"
                         "has_schema_privilege('public','triplea',"
                         "'USAGE');")
        check("62 أقل امتياز (rw يكتب، ro لا، التطبيق لا يرى التدقيق، "
              "المدقق لا يرى بيانات العمل، public مغلق)",
              priv == "t|f|f|t|f|f", priv)

        rc, _, err = pg.psql("triplea_device_a",
                             "CREATE TABLE triplea.evil (x int);")
        check("62 جهاز التطبيق لا ينشئ جداول (لا DDL)", rc != 0,
              err.splitlines()[0] if err else "")

        # ---------------- 64: بروفة قطع ذهبية ----------------
        sqlite_path = os.path.join(pg.dir, "dummy_source.db")
        golden = golden_from_sqlite(sqlite_path)
        for table in ("Clients", "JournalEntries"):
            csv_path = os.path.join(pg.dir, f"{table}.csv")
            with open(csv_path, "w", newline="", encoding="utf-8") as f:
                w = csv.writer(f)
                for row in golden[table]["raw"]:
                    w.writerow(["" if v is None else v for v in row])
            rc, out, err = pg.psql(
                "triplea_device_a",
                f"\\copy triplea.\"{table}\" FROM '{csv_path}' "
                f"WITH (FORMAT csv, NULL '')", tuples=False)
            check(f"64 نسخ {table} بحساب جهاز app_rw", rc == 0,
                  err[-200:] if rc else out)
        reconcile(pg, golden, "بعد النسخ")

        orphans = pg.scalar("triplea_device_a",
                            'SELECT count(*) FROM triplea."JournalEntries" j '
                            'LEFT JOIN triplea."Clients" c '
                            'ON c."Id"=j."ClientId" WHERE c."Id" IS NULL;')
        check("64 سلامة مفاتيح خارجية (يتامى=0)", orphans == "0", orphans)

        # العبث المتعمد: المطابقة يجب أن تكشفه والتدقيق يوثقه
        audit_before = int(pg.scalar(
            "triplea_auditor_login",
            "SELECT count(*) FROM triplea_audit.audit_log;"))
        pg.scalar("triplea_device_a",
                  "SET triplea.actor='dummy-user'; "
                  "SET triplea.device_id='device-a'; "
                  'UPDATE triplea."Clients" SET "Balance"="Balance"+0.01 '
                  'WHERE "Id"=1;')
        snap = pg_snapshot(pg, "triplea_device_a", "Clients", None)
        check("64 عبث 0.01 تكشفه المطابقة الذهبية",
              snap["money_sum"] != golden["Clients"]["money_sum"]
              and snap["sha256"] != golden["Clients"]["sha256"],
              f"sum {golden['Clients']['money_sum']} -> {snap['money_sum']}")
        tamper = pg.scalar(
            "triplea_auditor_login",
            "SELECT session_actor||'|'||coalesce(app_actor,'')||'|'||"
            "coalesce(device_id,'')||'|'||operation||'|'||"
            "array_to_string(changed_columns,',') "
            "FROM triplea_audit.audit_log ORDER BY id DESC LIMIT 1;")
        check("62/64 التدقيق وثّق العبث (فاعل/جهاز/أعمدة متغيرة)",
              tamper == "triplea_device_a|dummy-user|device-a|UPDATE|"
                        "Balance", tamper)
        audit_after = int(pg.scalar(
            "triplea_auditor_login",
            "SELECT count(*) FROM triplea_audit.audit_log;"))
        check("62 قيد تدقيق واحد لكل تحديث عمل",
              audit_after == audit_before + 1,
              f"{audit_before}->{audit_after}")
        # استرجاع القيمة (RowVersion سيزيد؛ نعيد ضبطه كمرحِّل لأن
        # البصمة الذهبية تشمله — في قطع حقيقي لا يُعاد ضبطه)
        pg.scalar("triplea_device_a",
                  'UPDATE triplea."Clients" SET "Balance"="Balance"-0.01 '
                  'WHERE "Id"=1;')
        pg.scalar("postgres",
                  'ALTER TABLE triplea."Clients" DISABLE TRIGGER '
                  'trg_triplea_rowversion; '
                  'UPDATE triplea."Clients" SET "RowVersion"=3 '
                  'WHERE "Id"=1; '
                  'ALTER TABLE triplea."Clients" ENABLE TRIGGER '
                  'trg_triplea_rowversion;')
        reconcile(pg, golden, "بعد الاسترجاع")

        # حماية المُرحَّل + استثناء المرحِّل المعلن
        rc, _, err = pg.psql(
            "triplea_device_a",
            'UPDATE triplea."JournalEntries" SET "Amount"=1 '
            'WHERE "Id"=10;')
        check("62 قيد Posted لا يُعدَّل من التطبيق", rc != 0,
              err.splitlines()[0] if err else "")
        rc, _, err = pg.psql(
            "triplea_device_a",
            "SET triplea.allow_posted_mutation='on'; "
            'UPDATE triplea."JournalEntries" SET "Amount"=1 '
            'WHERE "Id"=10;')
        check("62 إعداد الجلسة وحده لا يفتح Posted للتطبيق", rc != 0)
        rc, _, err = pg.psql(
            "triplea_migrator_login",
            "SET triplea.allow_posted_mutation='on'; "
            'UPDATE triplea."JournalEntries" SET "Amount"="Amount" '
            'WHERE "Id"=12;')  # Draft: مسموح أصلًا، فحص مسار فقط
        check("62 مسار المرحِّل يعمل على Draft", rc == 0, err[-200:])

        # سجل التدقيق append-only حتى على المالك: نمنحه الصلاحية
        # عمدًا أولًا حتى يكون الرفض من الـ trigger لا من المنح
        pg.scalar("postgres",
                  "GRANT UPDATE, DELETE, TRUNCATE "
                  "ON triplea_audit.audit_log TO triplea_owner;")
        for label, sql in (
                ("UPDATE", "UPDATE triplea_audit.audit_log "
                           "SET app_actor='x' WHERE id=1;"),
                ("DELETE", "DELETE FROM triplea_audit.audit_log "
                           "WHERE id=1;"),
                ("TRUNCATE", "TRUNCATE triplea_audit.audit_log;")):
            rc, _, err = pg.psql("postgres",
                                 "SET ROLE triplea_owner; " + sql)
            check(f"62 audit_log يرفض {label} حتى على المالك (trigger)",
                  rc != 0 and "append-only" in err,
                  err.splitlines()[-1] if err else "")
        pg.scalar("postgres",
                  "REVOKE UPDATE, DELETE, TRUNCATE "
                  "ON triplea_audit.audit_log FROM triplea_owner;")

        chain = pg.scalar("triplea_auditor_login",
                          "SELECT checked||'|'||coalesce(first_bad_id::text,"
                          "'OK') FROM triplea_audit.fn_verify_chain();")
        check("62 سلسلة hash سليمة", chain.endswith("|OK"), chain)

        # ---------------- 65: تزامن جهازين ----------------
        a = pg.session("triplea_device_a")
        b = pg.session("triplea_device_b")
        try:
            # متفائل: الاثنان قرآ RowVersion نفسه
            va = a.send('SELECT "RowVersion" FROM triplea."Clients" '
                        'WHERE "Id"=2;')
            vb = b.send('SELECT "RowVersion" FROM triplea."Clients" '
                        'WHERE "Id"=2;')
            out_a = a.send(
                'UPDATE triplea."Clients" SET "Name"=\'A wins\' '
                f'WHERE "Id"=2 AND "RowVersion"={va};')
            out_b = b.send(
                'UPDATE triplea."Clients" SET "Name"=\'B stale\' '
                f'WHERE "Id"=2 AND "RowVersion"={vb};')
            check("65 تعارض متفائل: الأول ينجح والثاني 0 صف (يُكشف)",
                  "UPDATE 1" in out_a and "UPDATE 0" in out_b,
                  f"A:{out_a} B:{out_b} v={va}")
            vb2 = b.send('SELECT "RowVersion" FROM triplea."Clients" '
                         'WHERE "Id"=2;')
            out_b2 = b.send(
                'UPDATE triplea."Clients" SET "Name"=\'B retry\' '
                f'WHERE "Id"=2 AND "RowVersion"={vb2};')
            check("65 إعادة قراءة+محاولة تنجح؛ RowVersion رُفع خادميًا",
                  "UPDATE 1" in out_b2 and int(vb2) == int(va) + 1,
                  f"v {va}->{vb2}")

            # متشائم: FOR UPDATE NOWAIT + lock_timeout
            a.send("BEGIN;")
            a.send('SELECT "Id" FROM triplea."Clients" WHERE "Id"=3 '
                   'FOR UPDATE;')
            out_nowait = b.send(
                'SELECT "Id" FROM triplea."Clients" WHERE "Id"=3 '
                'FOR UPDATE NOWAIT;')
            check("65 قفل صف: NOWAIT يفشل فورًا عند الجهاز الثاني",
                  "could not obtain lock" in out_nowait,
                  out_nowait.splitlines()[-1] if out_nowait else "")
            b.send("SET lock_timeout='300ms';")
            t0 = time.time()
            out_to = b.send(
                'SELECT "Id" FROM triplea."Clients" WHERE "Id"=3 '
                'FOR UPDATE;')
            elapsed = time.time() - t0
            check("65 lock_timeout يقطع الانتظار (55P03)",
                  "canceling statement due to lock timeout" in out_to
                  and elapsed < 5, f"{elapsed:.2f}s")
            b.send("SET lock_timeout='0';")
            a.send("COMMIT;")
            out_free = b.send(
                'SELECT "Id" FROM triplea."Clients" WHERE "Id"=3 '
                'FOR UPDATE NOWAIT;')
            check("65 بعد COMMIT يتحرر القفل", out_free.strip() == "3",
                  out_free)

            # Serializable: تحديث متزامن لنفس الصف -> 40001
            a.send("BEGIN ISOLATION LEVEL SERIALIZABLE;")
            b.send("BEGIN ISOLATION LEVEL SERIALIZABLE;")
            a.send('UPDATE triplea."Clients" SET "Name"=\'ser A\' '
                   'WHERE "Id"=4;')
            # B سيحجب حتى يلتزم A؛ نرسل في خيط ونلتزم من A
            holder = {}
            th = threading.Thread(target=lambda: holder.__setitem__(
                "out", b.send(
                    'UPDATE triplea."Clients" SET "Name"=\'ser B\' '
                    'WHERE "Id"=4;', timeout=30)))
            th.start()
            time.sleep(0.7)
            a.send("COMMIT;")
            th.join(timeout=35)
            out_ser = holder.get("out", "")
            check("65 Serializable يجهض الثاني (40001 قابل لإعادة)",
                  "could not serialize access" in out_ser,
                  out_ser.splitlines()[-1] if out_ser else "no output")
            b.send("ROLLBACK;")

            # قفل استشاري لكل مجمّع (عميل)
            a.send("BEGIN;")
            la = a.send("SELECT pg_try_advisory_xact_lock("
                        "hashtext('triplea:client:1'));")
            lb = b.send("SELECT pg_try_advisory_xact_lock("
                        "hashtext('triplea:client:1'));")
            a.send("COMMIT;")
            lb2 = b.send("SELECT pg_try_advisory_xact_lock("
                         "hashtext('triplea:client:1'));")
            b.send("ROLLBACK;")  # إن فُتحت معاملة ضمنية لا ضرر
            check("65 قفل استشاري: جهاز واحد فقط داخل المجمّع",
                  la.strip() == "t" and lb.strip() == "f"
                  and lb2.strip() == "t", f"A={la} B={lb}->{lb2}")

            # جمود: ترتيب قفل معكوس -> 40P01 لأحدهما
            a.send("BEGIN;")
            b.send("BEGIN;")
            a.send('SELECT "Id" FROM triplea."Clients" WHERE "Id"=1 '
                   'FOR UPDATE;')
            b.send('SELECT "Id" FROM triplea."Clients" WHERE "Id"=3 '
                   'FOR UPDATE;')
            holder2 = {}
            th2 = threading.Thread(target=lambda: holder2.__setitem__(
                "out", a.send(
                    'SELECT "Id" FROM triplea."Clients" WHERE "Id"=3 '
                    'FOR UPDATE;', timeout=30)))
            th2.start()
            time.sleep(0.7)
            out_b_dead = b.send(
                'SELECT "Id" FROM triplea."Clients" WHERE "Id"=1 '
                'FOR UPDATE;', timeout=30)
            th2.join(timeout=35)
            out_a_dead = holder2.get("out", "")
            dead = ("deadlock detected" in out_a_dead
                    or "deadlock detected" in out_b_dead)
            check("65 جمود يُكشف (40P01) ولا يعلّق الجهازين", dead,
                  (out_a_dead + " || " + out_b_dead)[-200:])
            a.send("ROLLBACK;")
            b.send("ROLLBACK;")
        finally:
            a.close()
            b.close()

        # كتابات متزامنة: سلسلة التدقيق لا تتشعب
        before = int(pg.scalar(
            "triplea_auditor_login",
            "SELECT count(*) FROM triplea_audit.audit_log;"))

        def hammer(user, tag, n=25):
            for i in range(n):
                rc, _, err = pg.psql(
                    user,
                    f"SET triplea.device_id='{tag}'; "
                    f"INSERT INTO triplea.\"JournalEntries\" "
                    f"(\"Id\",\"ClientId\",\"Amount\",\"Status\","
                    f"\"RowVersion\") VALUES "
                    f"({1000 + (0 if tag=='dev-a' else 500) + i},"
                    f"1,1.00,'Draft',0);")
                if rc != 0:
                    raise RuntimeError(err)

        threads = [threading.Thread(target=hammer,
                                     args=("triplea_device_a", "dev-a")),
                   threading.Thread(target=hammer,
                                     args=("triplea_device_b", "dev-b"))]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        after = int(pg.scalar(
            "triplea_auditor_login",
            "SELECT count(*) FROM triplea_audit.audit_log;"))
        chain2 = pg.scalar(
            "triplea_auditor_login",
            "SELECT checked||'|'||coalesce(first_bad_id::text,'OK') "
            "FROM triplea_audit.fn_verify_chain();")
        dup = pg.scalar(
            "triplea_auditor_login",
            "SELECT count(*) FROM (SELECT entry_hash FROM "
            "triplea_audit.audit_log GROUP BY entry_hash "
            "HAVING count(*)>1) d;")
        check("65 50 كتابة متزامنة من جهازين: تدقيق كامل وسلسلة سليمة",
              after - before == 50 and chain2.endswith("|OK")
              and dup == "0",
              f"audit {before}->{after} chain={chain2} dup={dup}")

        # كشف عبث تاريخي: superuser يعدّل قيدًا (تجاوز trigger
        # بتعطيله) -> التحقق يجب أن يسمي أول قيد مكسور
        pg.scalar("postgres",
                  "ALTER TABLE triplea_audit.audit_log DISABLE TRIGGER "
                  "audit_log_no_update; "
                  "UPDATE triplea_audit.audit_log SET app_actor='forged' "
                  "WHERE id=2; "
                  "ALTER TABLE triplea_audit.audit_log ENABLE TRIGGER "
                  "audit_log_no_update;")
        chain3 = pg.scalar(
            "triplea_auditor_login",
            "SELECT checked||'|'||coalesce(first_bad_id::text,'OK') "
            "FROM triplea_audit.fn_verify_chain();")
        check("62 عبث تاريخي (حتى بيد superuser) تكشفه السلسلة عند id=2",
              chain3.endswith("|2"), chain3)
    finally:
        try:
            pg.stop()
        except Exception:
            pass
        if keep:
            print(f"kept dummy cluster at {pg.dir}")
        else:
            shutil.rmtree(pg.dir, ignore_errors=True)

    passed = sum(1 for r in RESULTS if r["pass"])
    print(json.dumps({"passed": passed, "total": len(RESULTS),
                      "results": RESULTS}, ensure_ascii=False, indent=1))
    return 0 if passed == len(RESULTS) else 1


if __name__ == "__main__":
    if os.geteuid() == 0:
        # initdb يرفض root: أعد التشغيل كمستخدم postgres
        cmd = ["su", "postgres", "-c",
               " ".join([sys.executable, os.path.abspath(__file__)]
                        + sys.argv[1:])]
        sys.exit(subprocess.run(cmd).returncode)
    sys.exit(main())
