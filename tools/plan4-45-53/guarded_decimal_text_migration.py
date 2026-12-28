#!/usr/bin/env python3
"""Plan4 task 45: guarded legacy decimal/REAL -> exact TEXT.

Converts the legacy money columns declared in the EF snapshot
(decimal(p,s) = NUMERIC affinity in SQLite, i.e. stored REAL;
decimal stored REAL; double fee percentages) to canonical TEXT
decimal at the declared scale, AwayFromZero, on a COPY.

Safety model (fail closed):
  * Default is a read-only dry run producing a per-column diff
    report + fingerprint. It never writes.
  * --apply requires the fingerprint of a fresh dry run of the
    same data, a verified backup (SQLite backup API, integrity
    checked, same diff fingerprint), and either
      - dummy mode: the database itself carries the marker
        table __plan4_dummy_marker with the Plan4 dummy token
        (a real database cannot claim this), or
      - real-copy mode: all seven conversion gates attested
        explicitly (same gates as MoneyConversionGates in
        Services/Plan4/Gl/MoneyConversionAudit.cs).
  * Paths that look like the live database (database.db,
    TripleA_UserData, LocalAppData) are refused always.
  * Schema drift (missing table/column, unexpected declared
    type, generated money column), unparsable/blob/non-finite
    values, or precision overflow abort before any write.
  * Conversion is one transaction: each affected table is
    rebuilt from its own CREATE TABLE text with only the target
    column types replaced by TEXT (FK/CHECK/UNIQUE/defaults/
    collations preserved verbatim), indexes and triggers are
    recreated, sqlite_sequence is preserved, then typeof, sums,
    row counts, integrity_check and foreign_key_check are
    verified inside the transaction; any failure rolls back.
  * Already-TEXT columns are reported and left alone except
    non-canonical text values, which are normalised in place;
    a second run is a no-op (idempotent).

This tool does not change the EF model. Flipping the model
([Column(TypeName=...)] / double fee -> decimal) and generating
the EF migration is a separate, Windows-verified step; until
then this tool must only run on dummy copies / rehearsals.

Usage:
  guarded_decimal_text_migration.py --db COPY.db [--report-out R.json]
  guarded_decimal_text_migration.py --db DUMMY.db --apply --dummy \
      --expected-fingerprint HEX --backup-out BACKUP.db
  guarded_decimal_text_migration.py --db COPY.db --apply \
      --expected-fingerprint HEX --backup-out BACKUP.db \
      --backup-restore-tested --all-devices-same-version \
      --sync-stopped --diff-report-presented --sanad-reviewed \
      --owner-approved --rounding-signed
"""
import argparse
import hashlib
import json
import math
import re
import sqlite3
import sys
from decimal import Decimal, ROUND_HALF_UP, localcontext
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from rehearse_decimal_migration import money_columns, parse_snapshot

ROOT = Path(__file__).resolve().parents[2]
DUMMY_TOKEN = "PLAN4-DUMMY-45"
GATE_FLAGS = [
    ("backup_restore_tested", "نسخة احتياطية مجربة الاستعادة"),
    ("all_devices_same_version", "كل الأجهزة على نفس الإصدار"),
    ("sync_stopped", "إيقاف المزامنة أثناء التحويل"),
    ("diff_report_presented", "عرض تقرير الفروق"),
    ("sanad_reviewed", "مراجعة سند"),
    ("owner_approved", "اعتماد الباشمهندس"),
    ("rounding_signed", "توقيع قاعدة التقريب والمقياس"),
]
VALUE_RE = re.compile(
    r"^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$")


class Refusal(Exception):
    """Guard refusal: nothing was written."""

    def __init__(self, message, code=2):
        super().__init__(message)
        self.code = code


def q(name):
    return '"' + name.replace('"', '""') + '"'


def canonical(value, scale):
    """Decimal -> canonical text at scale, AwayFromZero.

    Python ROUND_HALF_UP is ties-away-from-zero. Negative zero
    is normalised so '-0.00' never reaches storage.
    """
    with localcontext() as ctx:
        ctx.prec = 60
        quant = Decimal(1).scaleb(-scale)
        rounded = value.quantize(quant, rounding=ROUND_HALF_UP)
    if rounded == 0:
        rounded = abs(rounded)
    return format(rounded, "f"), rounded


def parse_value(raw):
    """Stored SQLite value -> Decimal, or raise ValueError."""
    if isinstance(raw, bool):
        raise ValueError("boolean stored in money column")
    if isinstance(raw, int):
        return Decimal(raw)
    if isinstance(raw, float):
        if math.isnan(raw) or math.isinf(raw):
            raise ValueError("non-finite REAL value")
        # Shortest round-trip representation: the decimal the
        # writer meant, not the exact binary expansion. This
        # choice is part of the signed rounding decision.
        return Decimal(repr(raw))
    if isinstance(raw, str):
        text = raw.strip()
        if not VALUE_RE.match(text):
            raise ValueError(f"unparsable text value {raw!r}")
        return Decimal(text)
    raise ValueError(f"unsupported storage type {type(raw).__name__}")


def check_precision(value, scale, where):
    """decimal(18,scale) overflow is a refusal, not a truncation."""
    with localcontext() as ctx:
        ctx.prec = 60
        _, rounded = canonical(value, scale)
    digits = rounded.as_tuple().digits
    integer_digits = max(len(digits) + rounded.as_tuple().exponent, 0)
    if integer_digits > 18 - scale:
        raise ValueError(
            f"{where}: {value} exceeds decimal(18,{scale})")


def guard_path(db_path):
    resolved = db_path.resolve()
    parts = {p.lower() for p in resolved.parts}
    if resolved.name.lower() == "database.db":
        raise Refusal("رفض: اسم database.db هو اسم القاعدة الحية؛ "
                      "الأداة تعمل على نسخة باسم مختلف فقط.")
    if "triplea_userdata" in parts or "localappdata" in parts:
        raise Refusal("رفض: المسار داخل مجلد بيانات المستخدم الحي.")
    if resolved.suffix.lower() not in (".db", ".sqlite", ".sqlite3"):
        raise Refusal("رفض: امتداد ملف قاعدة غير معروف.")
    if not resolved.is_file():
        raise Refusal(f"رفض: الملف غير موجود: {resolved}")
    return resolved


def connect_ro(path):
    uri = path.as_uri() + "?mode=ro"
    return sqlite3.connect(uri, uri=True)


def table_info(db, table):
    rows = db.execute(f"PRAGMA table_xinfo({q(table)})").fetchall()
    # cid, name, type, notnull, dflt, pk, hidden
    return rows


def inventory(db, snapshot_path):
    """Legacy columns from the snapshot, verified against the DB."""
    tables = parse_snapshot(
        Path(snapshot_path).read_text(encoding="utf-8-sig"))
    money = money_columns(tables)
    items, errors = [], []
    for table, column, declared, scale, kind in money:
        info = {r[1]: r for r in table_info(db, table)}
        if not info:
            errors.append(f"{table}: table missing (schema drift)")
            continue
        if column not in info:
            errors.append(f"{table}.{column}: column missing "
                          "(schema drift)")
            continue
        row = info[column]
        actual = (row[2] or "").strip()
        if row[6] in (2, 3):
            errors.append(f"{table}.{column}: generated column, "
                          "cannot convert in place")
            continue
        norm = lambda s: re.sub(r"\s+", "", s).lower()
        if norm(actual) == "text":
            status = "already-text"
        elif norm(actual) == norm(declared):
            status = "legacy"
        else:
            errors.append(
                f"{table}.{column}: declared type {actual!r} != "
                f"snapshot {declared!r} (schema drift)")
            continue
        items.append({
            "table": table, "column": column,
            "declared_snapshot": declared,
            "declared_db": actual, "scale": scale, "kind": kind,
            "status": status,
        })
    return tables, items, errors


def analyze(db, items):
    """Per-column diff report; read-only."""
    report = []
    for item in items:
        table, column, scale = (item["table"], item["column"],
                                item["scale"])
        rows = db.execute(
            f"SELECT typeof({q(column)}), {q(column)} "
            f"FROM {q(table)}").fetchall()
        types, errors = {}, []
        sum_before = sum_after = Decimal(0)
        sub_scale = noncanonical = 0
        max_deviation = Decimal(0)
        nulls = 0
        for storage, raw in rows:
            types[storage] = types.get(storage, 0) + 1
            if raw is None:
                nulls += 1
                continue
            try:
                value = parse_value(raw)
                check_precision(value, scale, f"{table}.{column}")
            except ValueError as exc:
                errors.append(str(exc))
                continue
            text, rounded = canonical(value, scale)
            deviation = abs(value - rounded)
            if deviation:
                sub_scale += 1
                max_deviation = max(max_deviation, deviation)
            if storage == "text" and raw != text:
                noncanonical += 1
            sum_before += value
            sum_after += rounded
        bound = (Decimal(sub_scale)
                 * Decimal("0.5").scaleb(-scale))
        delta = sum_after - sum_before
        if errors:
            verdict = "invalid"
        elif sub_scale == 0 and noncanonical == 0:
            verdict = "clean-no-change"
        elif abs(delta) <= bound:
            verdict = "explainable-needs-approval"
        else:
            verdict = "reject-exceeds-bound"
        report.append({
            **item, "rows": len(rows), "nulls": nulls,
            "storage_types": types, "sub_scale_rows": sub_scale,
            "noncanonical_text_rows": noncanonical,
            "sum_before": str(sum_before),
            "sum_after": str(sum_after), "delta": str(delta),
            "max_row_deviation": str(max_deviation),
            "explainable_bound": str(bound),
            "verdict": verdict, "errors": errors[:5],
        })
    return report


def fingerprint(report, row_counts):
    payload = {
        "columns": [
            {k: r[k] for k in (
                "table", "column", "declared_db", "scale", "kind",
                "status", "rows", "nulls", "storage_types",
                "sub_scale_rows", "noncanonical_text_rows",
                "sum_before", "sum_after", "verdict")}
            for r in report],
        "row_counts": row_counts,
    }
    return hashlib.sha256(json.dumps(
        payload, sort_keys=True, ensure_ascii=False
    ).encode("utf-8")).hexdigest()


def schema_hazards(db, report):
    """CHECKs comparing a target column numerically break under
    TEXT affinity (lexical comparison). CAST(col AS NUMERIC)
    is the established Plan4 pattern and is safe. Bare checks
    refuse conversion; indexes on target columns only warn
    (canonical equality is exact, ordering is lexical)."""
    errors, warnings = [], []
    by_table = {}
    for r in report:
        by_table.setdefault(r["table"], []).append(r["column"])
    for table, columns in sorted(by_table.items()):
        row = db.execute(
            "SELECT sql FROM sqlite_master WHERE type='table' "
            "AND name=?", (table,)).fetchone()
        sql = row[0] if row else ""
        for match in re.finditer(r"(?i)\bCHECK\s*\(", sql):
            depth, start = 0, match.end() - 1
            for i in range(start, len(sql)):
                if sql[i] == "(":
                    depth += 1
                elif sql[i] == ")":
                    depth -= 1
                    if depth == 0:
                        expr = sql[start + 1:i]
                        break
            else:
                continue
            for column in columns:
                stripped = re.sub(
                    r"(?i)CAST\s*\(\s*\"?" + re.escape(column)
                    + r"\"?\s+AS\s+(NUMERIC|REAL)\s*\)",
                    "", expr)
                if re.search(r"\b" + re.escape(column) + r"\b",
                             stripped):
                    errors.append(
                        f"{table}.{column}: bare CHECK ({expr}) "
                        "compares lexically under TEXT; rewrite "
                        "as CAST(col AS NUMERIC) in the model "
                        "first")
        for name, index_sql in db.execute(
                "SELECT name, sql FROM sqlite_master WHERE "
                "type='index' AND tbl_name=? AND sql IS NOT NULL",
                (table,)):
            for column in columns:
                if re.search(r"\b" + re.escape(column) + r"\b",
                             index_sql):
                    warnings.append(
                        f"index {name} on {table}.{column}: "
                        "equality exact on canonical text, "
                        "ordering lexical - do not ORDER BY in SQL")
    return errors, warnings


def row_counts(db, report):
    return {t: db.execute(
        f"SELECT COUNT(*) FROM {q(t)}").fetchone()[0]
        for t in sorted({r["table"] for r in report})}


def split_top_level(body):
    """Split CREATE TABLE body on top-level commas."""
    parts, depth, current, quote = [], 0, [], None
    i = 0
    while i < len(body):
        ch = body[i]
        if quote:
            current.append(ch)
            if ch == quote:
                if quote == "'" and body[i:i + 2] == "''":
                    current.append("'")
                    i += 1
                else:
                    quote = None
        elif ch in "'\"`":
            quote = ch
            current.append(ch)
        elif ch == "[":
            quote = "]"
            current.append(ch)
        elif ch == "(":
            depth += 1
            current.append(ch)
        elif ch == ")":
            depth -= 1
            current.append(ch)
        elif ch == "," and depth == 0:
            parts.append("".join(current))
            current = []
        else:
            current.append(ch)
        i += 1
    if current:
        parts.append("".join(current))
    return parts


def first_identifier(part):
    match = re.match(
        r'\s*(?:"((?:[^"]|"")+)"|`([^`]+)`|\[([^\]]+)\]|'
        r'([A-Za-z_][\w$]*))', part)
    if not match:
        return None, 0
    name = next(g for g in match.groups() if g is not None)
    return name.replace('""', '"'), match.end()


def rebuild_sql(db, table, targets):
    """Original CREATE TABLE with target types -> TEXT, renamed."""
    row = db.execute(
        "SELECT sql FROM sqlite_master WHERE type='table' "
        "AND name=?", (table,)).fetchone()
    if not row or not row[0]:
        raise Refusal(f"{table}: no CREATE TABLE text", 3)
    sql = row[0]
    open_at = sql.index("(")
    # matching close paren, quote-aware
    depth, quote, close_at = 0, None, None
    for i in range(open_at, len(sql)):
        ch = sql[i]
        if quote:
            if ch == quote:
                quote = None
        elif ch in "'\"`":
            quote = ch
        elif ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
            if depth == 0:
                close_at = i
                break
    if close_at is None:
        raise Refusal(f"{table}: unbalanced CREATE TABLE", 3)
    head, body, tail = (sql[:open_at], sql[open_at + 1:close_at],
                        sql[close_at + 1:])
    new_name = f"__plan4_new_{table}"
    head = re.sub(
        r'(?i)^(\s*CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?)'
        r'(?:"(?:[^"]|"")+"|`[^`]+`|\[[^\]]+\]|[\w$]+)',
        lambda m: m.group(1) + q(new_name), head, count=1)
    if new_name not in head:
        raise Refusal(f"{table}: cannot rename in CREATE TABLE", 3)
    by_column = {t["column"]: t for t in targets}
    new_parts, replaced = [], set()
    for part in split_top_level(body):
        name, end = first_identifier(part)
        if name in by_column:
            declared = by_column[name]["declared_db"]
            pattern = re.compile(
                r"\s*" + re.escape(declared).replace(
                    r"\ ", r"\s*").replace(",", r"\s*,\s*"),
                re.I)
            rest, n = pattern.subn(" TEXT", part[end:], count=1)
            if n != 1:
                raise Refusal(
                    f"{table}.{name}: declared type not found in "
                    "CREATE TABLE text", 3)
            part = part[:end] + rest
            # Numeric DEFAULT on a TEXT column would store
            # non-canonical text ('0.0'); quote the canonical.
            def fix_default(m):
                text, _ = canonical(
                    Decimal(m.group(1)),
                    by_column[name]["scale"])
                return f"DEFAULT '{text}'"
            part = re.sub(
                r"(?i)DEFAULT\s+\(?\s*"
                r"([+-]?(?:\d+(?:\.\d*)?|\.\d+))\s*\)?",
                fix_default, part, count=1)
            replaced.add(name)
        new_parts.append(part)
    if replaced != set(by_column):
        raise Refusal(
            f"{table}: columns not replaced: "
            f"{sorted(set(by_column) - replaced)}", 3)
    return (f"{head}({','.join(new_parts)}){tail}", new_name)


def convert(db, report):
    """One transaction; raises Refusal after rollback on failure."""
    by_table = {}
    for r in report:
        by_table.setdefault(r["table"], []).append(r)
    counts_before = row_counts(db, report)
    rebuilt, normalised, indexes, triggers = [], [], 0, 0
    db.execute("PRAGMA foreign_keys=OFF")
    # Renaming the rebuilt table must not rewrite view/trigger
    # references (SQLite 12-step table rebuild procedure).
    db.execute("PRAGMA legacy_alter_table=ON")
    try:
        db.execute("BEGIN IMMEDIATE")
        for table, cols in sorted(by_table.items()):
            legacy = [c for c in cols if c["status"] == "legacy"]
            text_cols = [c for c in cols
                         if c["status"] == "already-text"]
            if not legacy:
                # Normalise non-canonical TEXT values in place.
                for c in text_cols:
                    if not c["noncanonical_text_rows"]:
                        continue
                    rows = db.execute(
                        f"SELECT rowid, {q(c['column'])} FROM "
                        f"{q(table)} WHERE {q(c['column'])} "
                        "IS NOT NULL").fetchall()
                    for rowid, raw in rows:
                        text, _ = canonical(
                            parse_value(raw), c["scale"])
                        if raw != text:
                            db.execute(
                                f"UPDATE {q(table)} SET "
                                f"{q(c['column'])}=? WHERE rowid=?",
                                (text, rowid))
                    normalised.append(f"{table}.{c['column']}")
                continue
            saved_sql = db.execute(
                "SELECT type, sql FROM sqlite_master "
                "WHERE tbl_name=? AND sql IS NOT NULL "
                "AND type IN ('index','trigger')",
                (table,)).fetchall()
            sequence = None
            if db.execute(
                    "SELECT 1 FROM sqlite_master WHERE "
                    "type='table' AND name='sqlite_sequence'"
            ).fetchone():
                row = db.execute(
                    "SELECT seq FROM sqlite_sequence WHERE name=?",
                    (table,)).fetchone()
                sequence = row[0] if row else None
            info = table_info(db, table)
            plain = [r[1] for r in info if r[6] == 0]
            create_sql, new_name = rebuild_sql(db, table, legacy)
            without_rowid = "without rowid" in create_sql.lower()
            keep_rowid = (not without_rowid
                          and "rowid" not in
                          {c.lower() for c in plain})
            select_cols = (["rowid"] if keep_rowid else []) + plain
            scales = {c["column"]: c["scale"] for c in cols}
            db.execute(create_sql)
            cursor = db.execute(
                f"SELECT {', '.join(q(c) if c != 'rowid' else 'rowid' for c in select_cols)} "
                f"FROM {q(table)}")
            insert_sql = (
                f"INSERT INTO {q(new_name)} "
                f"({', '.join(q(c) if c != 'rowid' else 'rowid' for c in select_cols)}) "
                f"VALUES ({', '.join('?' * len(select_cols))})")
            while True:
                batch = cursor.fetchmany(1000)
                if not batch:
                    break
                out = []
                for row in batch:
                    values = []
                    for col, raw in zip(select_cols, row):
                        if col in scales and raw is not None:
                            values.append(canonical(
                                parse_value(raw), scales[col])[0])
                        else:
                            values.append(raw)
                    out.append(values)
                db.executemany(insert_sql, out)
            db.execute(f"DROP TABLE {q(table)}")
            db.execute(f"ALTER TABLE {q(new_name)} "
                       f"RENAME TO {q(table)}")
            for kind, sql in saved_sql:
                db.execute(sql)
                if kind == "index":
                    indexes += 1
                else:
                    triggers += 1
            if sequence is not None:
                # sqlite_sequence has no UNIQUE(name): update,
                # then insert only if the rebuild left no row.
                cur = db.execute(
                    "UPDATE sqlite_sequence "
                    "SET seq=MAX(seq, ?) WHERE name=?",
                    (sequence, table))
                if cur.rowcount == 0:
                    db.execute(
                        "INSERT INTO sqlite_sequence(name, seq) "
                        "VALUES (?, ?)", (table, sequence))
            rebuilt.append(table)
        # ---- verification inside the transaction ----
        problems = []
        if row_counts(db, report) != counts_before:
            problems.append("row counts changed")
        for r in report:
            bad = db.execute(
                f"SELECT COUNT(*) FROM {q(r['table'])} WHERE "
                f"{q(r['column'])} IS NOT NULL AND "
                f"typeof({q(r['column'])}) != 'text'"
            ).fetchone()[0]
            if bad:
                problems.append(
                    f"{r['table']}.{r['column']}: {bad} non-text")
            total = sum(
                (Decimal(v) for (v,) in db.execute(
                    f"SELECT {q(r['column'])} FROM {q(r['table'])} "
                    f"WHERE {q(r['column'])} IS NOT NULL")),
                Decimal(0))
            if str(total) != r["sum_after"] and \
                    total != Decimal(r["sum_after"]):
                problems.append(
                    f"{r['table']}.{r['column']}: sum {total} != "
                    f"report {r['sum_after']}")
        integrity = db.execute(
            "PRAGMA integrity_check").fetchone()[0]
        if integrity != "ok":
            problems.append(f"integrity_check: {integrity}")
        fk = db.execute("PRAGMA foreign_key_check").fetchall()
        if fk:
            problems.append(f"foreign_key_check: {len(fk)} rows")
        if problems:
            raise Refusal("فشل التحقق داخل المعاملة، رُدّ كل شيء: "
                          + "; ".join(problems), 4)
        db.execute("COMMIT")
    except BaseException:
        if db.in_transaction:
            db.execute("ROLLBACK")
        raise
    finally:
        db.execute("PRAGMA legacy_alter_table=OFF")
        db.execute("PRAGMA foreign_keys=ON")
    return {"tables_rebuilt": rebuilt,
            "columns_normalised_in_place": normalised,
            "indexes_recreated": indexes,
            "triggers_recreated": triggers,
            "integrity_check": "ok", "foreign_key_check": "ok"}


def is_dummy(db):
    row = db.execute(
        "SELECT 1 FROM sqlite_master WHERE type='table' AND "
        "name='__plan4_dummy_marker'").fetchone()
    if not row:
        return False
    values = [r[0] for r in db.execute(
        "SELECT token FROM __plan4_dummy_marker")]
    return values == [DUMMY_TOKEN]


def make_backup(source_path, backup_path, snapshot_path,
                expected_fingerprint):
    if backup_path.exists():
        raise Refusal(f"رفض: ملف النسخة الاحتياطية موجود: "
                      f"{backup_path}")
    backup_path.parent.mkdir(parents=True, exist_ok=True)
    src = connect_ro(source_path)
    dst = sqlite3.connect(backup_path)
    try:
        src.backup(dst)
    finally:
        dst.close()
        src.close()
    check = connect_ro(backup_path)
    try:
        if check.execute(
                "PRAGMA integrity_check").fetchone()[0] != "ok":
            raise Refusal("النسخة الاحتياطية فشلت integrity_check", 4)
        _, items, errors = inventory(check, snapshot_path)
        if errors:
            raise Refusal("النسخة الاحتياطية: " + "; ".join(errors), 4)
        report = analyze(check, items)
        fp = fingerprint(report, row_counts(check, report))
    finally:
        check.close()
    if fp != expected_fingerprint:
        raise Refusal("بصمة النسخة الاحتياطية لا تطابق تقرير "
                      "الفروق؛ لا تحويل.", 4)
    return hashlib.sha256(backup_path.read_bytes()).hexdigest()


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--db", required=True)
    ap.add_argument("--snapshot", default=str(
        ROOT / "Migrations" / "AppDbContextModelSnapshot.cs"))
    ap.add_argument("--report-out")
    ap.add_argument("--apply", action="store_true")
    ap.add_argument("--dummy", action="store_true",
                    help="dummy mode: requires in-DB marker")
    ap.add_argument("--expected-fingerprint")
    ap.add_argument("--backup-out")
    for flag, _label in GATE_FLAGS:
        ap.add_argument("--" + flag.replace("_", "-"),
                        action="store_true", dest=flag)
    args = ap.parse_args(argv)
    try:
        db_path = guard_path(Path(args.db))
        db = connect_ro(db_path)
        try:
            dummy = is_dummy(db)
            if db.execute("PRAGMA integrity_check").fetchone()[0] \
                    != "ok":
                raise Refusal("integrity_check قبل التحويل ليس ok", 3)
            _, items, errors = inventory(db, args.snapshot)
            if errors:
                raise Refusal("انحراف مخطط: " + "; ".join(errors), 3)
            report = analyze(db, items)
            hazard_errors, hazard_warnings = schema_hazards(
                db, report)
            counts = row_counts(db, report)
            fp = fingerprint(report, counts)
        finally:
            db.close()

        result = {
            "dummy_only_marker": dummy,
            "mode": "apply" if args.apply else "dry-run",
            "columns": len(report),
            "legacy_columns": sum(
                1 for r in report if r["status"] == "legacy"),
            "already_text_columns": sum(
                1 for r in report if r["status"] == "already-text"),
            "tables_affected": len(counts),
            "verdicts": {v: sum(1 for r in report
                                 if r["verdict"] == v)
                         for v in sorted({r["verdict"]
                                          for r in report})},
            "fingerprint": fp,
            "schema_hazard_errors": hazard_errors,
            "schema_warnings": hazard_warnings,
            "report": report,
        }
        invalid = [r for r in report
                   if r["verdict"] in ("invalid",
                                       "reject-exceeds-bound")]
        if args.apply:
            if hazard_errors:
                raise Refusal("مخاطر مخطط: "
                              + "; ".join(hazard_errors), 3)
            if invalid:
                raise Refusal(
                    "أعمدة مرفوضة: " + ", ".join(
                        f"{r['table']}.{r['column']}"
                        f"({r['verdict']})" for r in invalid), 3)
            if not args.expected_fingerprint:
                raise Refusal("رفض: --apply بلا "
                              "--expected-fingerprint من dry-run.")
            if args.expected_fingerprint != fp:
                raise Refusal("رفض: بصمة التقرير لا تطابق البيانات "
                              "الحالية؛ أعد dry-run واعرض الفروق.")
            if not args.backup_out:
                raise Refusal("رفض: --apply بلا --backup-out.")
            if args.dummy:
                if not dummy:
                    raise Refusal("رفض: وضع وهمي بلا علامة وهمية "
                                  "داخل القاعدة.")
            else:
                if dummy:
                    raise Refusal("رفض: قاعدة موسومة وهمية؛ استخدم "
                                  "--dummy لا بوابات حقيقية.")
                missing = [label for flag, label in GATE_FLAGS
                           if not getattr(args, flag)]
                if missing:
                    raise Refusal("بوابات ناقصة: "
                                  + "؛ ".join(missing))
            backup_hash = make_backup(
                db_path, Path(args.backup_out), args.snapshot, fp)
            db = sqlite3.connect(db_path)
            db.isolation_level = None
            try:
                result["conversion"] = convert(db, report)
            finally:
                db.close()
            result["backup_sha256"] = backup_hash
            result["db_sha256_after"] = hashlib.sha256(
                db_path.read_bytes()).hexdigest()
        if args.report_out:
            Path(args.report_out).write_text(json.dumps(
                result, ensure_ascii=False, indent=1),
                encoding="utf-8")
        print(json.dumps(
            {k: v for k, v in result.items() if k != "report"},
            ensure_ascii=False))
        return 0
    except Refusal as exc:
        print(f"REFUSED: {exc}", file=sys.stderr)
        return exc.code
    except sqlite3.Error as exc:
        print(f"FAILED (rolled back): {exc}", file=sys.stderr)
        return 4


if __name__ == "__main__":
    sys.exit(main())
