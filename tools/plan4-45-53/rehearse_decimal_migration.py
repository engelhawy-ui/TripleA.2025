#!/usr/bin/env python3
"""Plan4 tasks 45/46 wave-2 rehearsal on a DUMMY SQLite copy.

Reads Migrations/AppDbContextModelSnapshot.cs, builds a synthetic
database mirroring only the affected columns (NUMERIC-affinity
decimal(p,s), REAL money, double fee percentages, unique-gap
candidate columns, RowVersion presence), seeds deterministic fake
rows (including sub-scale fractions and one deliberate duplicate
Clients.ClientCode), then rehearses the conversion:

  money columns  -> TEXT canonical decimal, AwayFromZero at the
                    declared scale, with a per-column diff report
  RowVersion     -> added where missing (append-only Plan4 child
                    tables explicitly skipped, per model audit)
  unique indexes -> created only where the duplicate pre-check
                    passes; duplicates block and are reported,
                    data is never silently deduplicated

Nothing here touches a real database. The generated EF migration
draft is written as .txt under docs/ so it cannot be applied by
accident; applying anything needs the signed rounding/scale
decision, a Windows build, and the conversion gates in
Services/Plan4/Gl/MoneyConversionAudit.cs.

Usage: python3 rehearse_decimal_migration.py [--snapshot PATH]
       [--out-dir DIR]
"""
import argparse
import hashlib
import json
import re
import sqlite3
import sys
import tempfile
from decimal import Decimal, ROUND_HALF_UP
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FEE_DOUBLE = {"OfficeFeePercentage", "FeePercentage"}
UNIQUE_CANDIDATES = {
    "ClientCode", "ContractNumber", "InvoiceNumber",
    "CallNumber", "DocumentNumber",
}
# Append-only / child tables documented in PLAN4-45-46-MODEL-AUDIT
# as intentionally without a concurrency token.
VERSION_SKIP = {
    "Plan4GlJournalLines", "Plan4OwnersFundExpenses",
    "Plan4OwnersFundTransfers", "Plan4OwnersAdvanceRefunds",
    "Plan4OwnersAdvanceRefundSources",
    "Plan4OwnersReceiptAllocations", "Plan4OwnersBankStatementLines",
    "Plan4OwnersBudgetLines", "OwnersChargeLines",
    "CertificateLines", "CertificateDeductions", "BoqLines",
    "ChangeOrderLines", "PurchaseInvoiceItems", "SupplierQuoteLines",
}


def parse_snapshot(text):
    """Return {table: {props: {name: {clr, coltype, token}},
    unique_indexes: [[cols], ...]}} from the EF model snapshot."""
    tables = {}
    # Split into entity blocks; each ends with its ToTable call.
    for block in re.split(r'modelBuilder\.Entity\(', text)[1:]:
        m = re.search(r'b\.ToTable\("([^"]+)"', block)
        if not m:
            continue
        table = m.group(1)
        props = {}
        for pm in re.finditer(
                r'b\.Property<([^>]+)>\("([^"]+)"\)(.*?);',
                block, re.S):
            clr, name, chain = pm.group(1), pm.group(2), pm.group(3)
            ct = re.search(r'HasColumnType\("([^"]+)"\)', chain)
            props[name] = {
                "clr": clr,
                "coltype": ct.group(1) if ct else "",
                "token": "IsConcurrencyToken" in chain,
            }
        uniques = []
        for im in re.finditer(
                r'b\.HasIndex\(([^)]*)\)(.*?);', block, re.S):
            if "IsUnique" in im.group(2):
                uniques.append(re.findall(r'"([^"]+)"', im.group(1)))
        tables[table] = {"props": props, "unique_indexes": uniques}
    return tables


def money_columns(tables):
    """[(table, column, declared_type, scale, kind)] to convert."""
    out = []
    for table, info in sorted(tables.items()):
        for name, p in sorted(info["props"].items()):
            ct = p["coltype"].strip()
            m = re.fullmatch(r'decimal\((\d+),\s*(\d+)\)', ct, re.I)
            if m:
                out.append((table, name, ct, int(m.group(2)),
                            "numeric-affinity-decimal"))
            elif ct.upper() == "REAL" and p["clr"].startswith("decimal"):
                out.append((table, name, ct, 2, "real-money"))
            elif p["clr"].startswith("double") and name in FEE_DOUBLE:
                out.append((table, name, ct or "REAL", 4,
                            "double-fee-percent"))
    return out


def seed_values(scale):
    step = Decimal(1).scaleb(-(scale + 1))  # one digit below scale
    base = [Decimal("80169.98"), Decimal("100") + 5 * step,
            Decimal("-250") - 4 * step, Decimal("0"),
            Decimal("1234567.89") + 1 * step, None]
    return [float(v) if v is not None else None for v in base]


def canonical(value, scale):
    q = Decimal(1).scaleb(-scale)
    return Decimal(repr(value)).quantize(q, rounding=ROUND_HALF_UP)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--snapshot", default=str(
        ROOT / "Migrations" / "AppDbContextModelSnapshot.cs"))
    ap.add_argument("--out-dir", default=str(
        ROOT / "docs" / "plan4-45-53-wave2"))
    args = ap.parse_args()
    out_dir = Path(args.out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    tables = parse_snapshot(Path(args.snapshot).read_text(
        encoding="utf-8-sig"))
    money = money_columns(tables)
    by_table = {}
    for t, c, ct, s, kind in money:
        by_table.setdefault(t, []).append((c, ct, s, kind))
    candidates = [(t, c) for t, info in sorted(tables.items())
                  for c in sorted(info["props"])
                  if c in UNIQUE_CANDIDATES]
    for t, _ in candidates:
        by_table.setdefault(t, [])
    has_version = {t: any(p["token"] or n == "RowVersion"
                          for n, p in info["props"].items())
                   for t, info in tables.items()}

    db_path = Path(tempfile.mkdtemp()) / "dummy-rehearsal.db"
    db = sqlite3.connect(db_path)
    cur = db.cursor()
    # --- build dummy schema mirroring affected columns only ---
    for table, cols in sorted(by_table.items()):
        defs = ['"Id" INTEGER PRIMARY KEY']
        for c, ct, _s, _k in cols:
            defs.append(f'"{c}" {ct}')
        for t, c in candidates:
            if t == table and c not in [x[0] for x in cols]:
                clr = tables[t]["props"][c]["clr"]
                defs.append(f'"{c}" '
                            + ("INTEGER" if clr.startswith("int")
                               else "TEXT"))
        if has_version.get(table):
            defs.append('"RowVersion" INTEGER NOT NULL DEFAULT 1')
        cur.execute(f'CREATE TABLE "{table}" ({", ".join(defs)})')
        n = 6
        for i in range(n):
            values, names = [], []
            for c, _ct, s, _k in cols:
                names.append(c)
                values.append(seed_values(s)[i])
            for t, c in candidates:
                if t == table and c not in names:
                    names.append(c)
                    if table == "Clients" and c == "ClientCode":
                        # deliberate duplicate: unique must block
                        values.append("C-TEST" if i < 2
                                      else f"C-TEST-{i}")
                    elif tables[t]["props"][c]["clr"].startswith("int"):
                        values.append(i + 1)
                    else:
                        values.append(f"{c}-TEST-{i}")
            if names:
                cur.execute(
                    f'INSERT INTO "{table}" '
                    f'({", ".join(chr(34)+x+chr(34) for x in names)}) '
                    f'VALUES ({", ".join("?" * len(names))})', values)
            else:
                cur.execute(f'INSERT INTO "{table}" DEFAULT VALUES')
    db.commit()

    # --- diff report BEFORE conversion (read-only analysis) ---
    report_cols = []
    for t, c, ct, s, kind in money:
        rows = cur.execute(
            f'SELECT typeof("{c}"), "{c}" FROM "{t}"').fetchall()
        vals = [v for _ty, v in rows if v is not None]
        before = sum((Decimal(repr(v)) for v in vals), Decimal(0))
        after = sum((canonical(v, s) for v in vals), Decimal(0))
        sub = sum(1 for v in vals if canonical(v, s)
                  != Decimal(repr(v)))
        bound = Decimal(sub) * Decimal("0.5").scaleb(-s)
        report_cols.append({
            "table": t, "column": c, "declared": ct, "scale": s,
            "kind": kind, "rows": len(rows),
            "stored_real": sum(1 for ty, _ in rows if ty == "real"),
            "stored_text": sum(1 for ty, _ in rows if ty == "text"),
            "nulls": sum(1 for _ty, v in rows if v is None),
            "sub_scale_rows": sub,
            "sum_before": str(before), "sum_after": str(after),
            "delta": str(after - before),
            "explainable_bound": str(bound),
            "within_bound": abs(after - before) <= bound,
        })

    # --- conversion: rebuild each affected table ---
    version_added, version_skipped = [], []
    for table, cols in sorted(by_table.items()):
        existing = [r[1] for r in cur.execute(
            f'PRAGMA table_info("{table}")')]
        add_version = ("RowVersion" not in existing
                       and table not in VERSION_SKIP)
        if "RowVersion" not in existing and table in VERSION_SKIP:
            version_skipped.append(table)
        new_defs, select_exprs = [], []
        scales = {c: s for c, _ct, s, _k in cols}
        for col in existing:
            if col in scales:
                new_defs.append(f'"{col}" TEXT')
            elif col == "Id":
                new_defs.append('"Id" INTEGER PRIMARY KEY')
            elif col == "RowVersion":
                new_defs.append(
                    '"RowVersion" INTEGER NOT NULL DEFAULT 1')
            else:
                decl = tables[table]["props"].get(col, {}).get(
                    "coltype") or "TEXT"
                new_defs.append(f'"{col}" {decl}')
            select_exprs.append(col)
        if add_version:
            new_defs.append(
                '"RowVersion" INTEGER NOT NULL DEFAULT 1')
            version_added.append(table)
        rows = cur.execute(
            f'SELECT {", ".join(chr(34)+c+chr(34) for c in existing)} '
            f'FROM "{table}"').fetchall()
        cur.execute(f'CREATE TABLE "{table}__new" '
                    f'({", ".join(new_defs)})')
        target_cols = existing + (["RowVersion"] if add_version
                                  else [])
        for row in rows:
            out = []
            for col, v in zip(existing, row):
                if col in scales and v is not None:
                    out.append(format(canonical(v, scales[col]), "f"))
                else:
                    out.append(v)
            if add_version:
                out.append(1)
            cur.execute(
                f'INSERT INTO "{table}__new" '
                f'({", ".join(chr(34)+c+chr(34) for c in target_cols)})'
                f' VALUES ({", ".join("?" * len(out))})', out)
        cur.execute(f'DROP TABLE "{table}"')
        cur.execute(f'ALTER TABLE "{table}__new" '
                    f'RENAME TO "{table}"')
    db.commit()

    # --- unique indexes: only where duplicate pre-check passes ---
    unique_results = []
    for t, c in candidates:
        already = any(u == [c] for u in tables[t]["unique_indexes"])
        dup = cur.execute(
            f'SELECT "{c}", COUNT(*) n FROM "{t}" '
            f'WHERE "{c}" IS NOT NULL GROUP BY "{c}" '
            f'HAVING n > 1').fetchall()
        status = "already-unique-in-model" if already else (
            "blocked-duplicates" if dup else "created-on-dummy")
        if status == "created-on-dummy":
            cur.execute(
                f'CREATE UNIQUE INDEX "UX_{t}_{c}_rehearsal" '
                f'ON "{t}" ("{c}")')
        unique_results.append({
            "table": t, "column": c, "status": status,
            "duplicate_values": [str(d[0]) for d in dup],
            "scope_decision_pending": True,
        })
    db.commit()

    # --- verify: typeof, integrity, idempotent re-check ---
    bad_types = []
    for t, c, _ct, _s, _k in money:
        n = cur.execute(
            f'SELECT COUNT(*) FROM "{t}" WHERE "{c}" IS NOT NULL '
            f'AND typeof("{c}") != \'text\'').fetchone()[0]
        if n:
            bad_types.append(f"{t}.{c}:{n}")
    integrity = cur.execute("PRAGMA integrity_check").fetchone()[0]
    sums_after = {}
    for t, c, _ct, _s, _k in money:
        vals = [r[0] for r in cur.execute(
            f'SELECT "{c}" FROM "{t}" WHERE "{c}" IS NOT NULL')]
        sums_after[f"{t}.{c}"] = str(
            sum((Decimal(v) for v in vals), Decimal(0)))
    match = all(
        sums_after[f"{r['table']}.{r['column']}"] == r["sum_after"]
        for r in report_cols)
    fingerprint = hashlib.sha256(json.dumps(
        {"cols": report_cols, "unique": unique_results,
         "version_added": version_added},
        sort_keys=True).encode()).hexdigest()

    summary = {
        "dummy_only": True,
        "snapshot_tables": len(tables),
        "money_columns_converted": len(money),
        "by_kind": {k: sum(1 for x in money if x[4] == k)
                    for k in sorted({x[4] for x in money})},
        "tables_rebuilt": len(by_table),
        "columns_with_sub_scale_rows": sum(
            1 for r in report_cols if r["sub_scale_rows"]),
        "all_deltas_within_bound": all(
            r["within_bound"] for r in report_cols),
        "version_added_tables": version_added,
        "version_missing_all_tables": sorted(
            t for t in tables
            if not has_version.get(t) and t not in VERSION_SKIP),
        "version_present_tables": sum(
            1 for t in tables if has_version.get(t)),
        "version_skipped_append_only": version_skipped,
        "unique_results": unique_results,
        "non_text_after": bad_types,
        "integrity_check": integrity,
        "sums_match_report": match,
        "fingerprint_sha256": fingerprint,
        "columns": report_cols,
    }
    (out_dir / "rehearsal-report.json").write_text(
        json.dumps(summary, ensure_ascii=False, indent=1),
        encoding="utf-8")

    # --- EF migration DRAFT (.txt: cannot be applied as-is) ---
    lines = [
        "// DRAFT ONLY - generated by rehearse_decimal_migration.py",
        "// DO NOT APPLY: needs signed rounding/scale decision,",
        "// Windows build + snapshot regeneration, conversion",
        "// gates (MoneyConversionAudit) and a tested backup.",
        "// SQLite target type is TEXT (exact); decimal(p,s) in",
        "// SQLite has NUMERIC affinity and stores REAL.",
        "migrationBuilder.AlterColumn<decimal> // per column below",
    ]
    for t, c, ct, s, kind in money:
        lines.append(
            f'//   {t}.{c}: {ct} ({kind}) -> TEXT, scale {s}, '
            f'AwayFromZero, diff report required')
    for t in summary["version_missing_all_tables"]:
        lines.append(
            f'//   AddColumn<long> RowVersion on {t} '
            f'(INTEGER NOT NULL DEFAULT 1) + concurrency token; '
            f'sync-merge semantics decision pending')
    for u in unique_results:
        lines.append(
            f"//   Unique {u['table']}.{u['column']}: "
            f"{u['status']}; scope decision pending")
    (out_dir / "DecimalVersionUniqueMigration.DRAFT.cs.txt"
     ).write_text("\n".join(lines) + "\n", encoding="utf-8")

    print(json.dumps({k: summary[k] for k in (
        "snapshot_tables", "money_columns_converted", "by_kind",
        "tables_rebuilt", "columns_with_sub_scale_rows",
        "all_deltas_within_bound", "integrity_check",
        "sums_match_report", "fingerprint_sha256")},
        ensure_ascii=False))
    print("version_added:", len(version_added),
          "skipped:", len(version_skipped))
    print("unique:", [(u["table"], u["column"], u["status"])
                       for u in unique_results])
    print("non_text_after:", bad_types)
    return 0 if (integrity == "ok" and match and not bad_types
                 and summary["all_deltas_within_bound"]) else 1


if __name__ == "__main__":
    sys.exit(main())
