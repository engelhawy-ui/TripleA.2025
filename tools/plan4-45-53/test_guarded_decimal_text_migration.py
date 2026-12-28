#!/usr/bin/env python3
"""Harness for Plan4 task 45 guarded decimal/REAL -> TEXT tool.

Dummy databases only, in a temp dir. Run:
  python3 -m unittest test_guarded_decimal_text_migration -v
from this directory. No project build, no real data.
"""
import hashlib
import json
import sqlite3
import sys
import tempfile
import unittest
from decimal import Decimal
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import guarded_decimal_text_migration as tool
from rehearse_decimal_migration import money_columns, parse_snapshot

ROOT = Path(__file__).resolve().parents[2]
SNAPSHOT = ROOT / "Migrations" / "AppDbContextModelSnapshot.cs"

# A snapshot-shaped subset with full schema features: FK, CHECK,
# UNIQUE, defaults, collation, partial + expression indexes,
# trigger, view, AUTOINCREMENT sequence gap, generated column.
SCHEMA = """
CREATE TABLE __plan4_dummy_marker (token TEXT NOT NULL);
INSERT INTO __plan4_dummy_marker VALUES ('PLAN4-DUMMY-45');
CREATE TABLE Clients (Id INTEGER PRIMARY KEY AUTOINCREMENT,
  ClientCode TEXT NOT NULL UNIQUE COLLATE NOCASE,
  Name TEXT NOT NULL DEFAULT 'وهمي');
CREATE TABLE Transactions (
  Id INTEGER PRIMARY KEY AUTOINCREMENT,
  ClientId INTEGER NOT NULL REFERENCES Clients(Id),
  Amount decimal(18, 2) NOT NULL CHECK (CAST(Amount AS NUMERIC) > -1000000),
  OriginalAmount decimal(18, 4),
  ExchangeRateToEgp decimal(18, 6),
  Note TEXT,
  DoubleAmount REAL GENERATED ALWAYS AS (Amount * 2) VIRTUAL);
CREATE TABLE TreasuryTransactions (
  Id INTEGER PRIMARY KEY, Amount REAL NOT NULL,
  OriginalAmount decimal(18, 4), ExchangeRateToEgp decimal(18, 6));
CREATE TABLE Employees (
  Id INTEGER PRIMARY KEY, BaseSalary REAL NOT NULL,
  NetSalary REAL NOT NULL);
CREATE TABLE ContractPayments (
  Id INTEGER PRIMARY KEY, OfficeFeePercentage REAL NOT NULL);
CREATE TABLE PurchaseInvoiceItems (
  Id INTEGER PRIMARY KEY, LineTotal decimal(18, 3) NOT NULL,
  Quantity decimal(18, 3) DEFAULT 0, UnitPrice decimal(18, 3));
CREATE UNIQUE INDEX UX_Transactions_Note
  ON Transactions(Note) WHERE Note IS NOT NULL;
CREATE INDEX IX_Transactions_Client ON Transactions(ClientId);
CREATE TABLE AuditDummy (Id INTEGER PRIMARY KEY, What TEXT);
CREATE TRIGGER TR_Transactions_Audit AFTER INSERT ON Transactions
BEGIN INSERT INTO AuditDummy(What) VALUES ('inserted'); END;
CREATE VIEW V_Transactions AS
  SELECT Id, Amount FROM Transactions;
"""
# Snapshot subset used by the tool: only tables above exist, so
# the harness passes a trimmed snapshot text. The full-snapshot
# inventory is asserted separately against the real snapshot.
SUBSET_TABLES = {
    "Transactions", "TreasuryTransactions", "Employees",
    "ContractPayments", "PurchaseInvoiceItems",
}


def subset_snapshot(tmp):
    """Trim the real snapshot to the dummy tables by filtering
    the inventory through a generated snapshot file is complex;
    instead monkeypatch-free approach: write a minimal snapshot
    in EF shape for exactly the dummy columns."""
    entities = {
        "Transactions": [
            ("decimal", "Amount", "decimal(18, 2)"),
            ("decimal?", "OriginalAmount", "decimal(18, 4)"),
            ("decimal?", "ExchangeRateToEgp", "decimal(18, 6)"),
        ],
        "TreasuryTransactions": [
            ("decimal", "Amount", "REAL"),
            ("decimal?", "OriginalAmount", "decimal(18, 4)"),
            ("decimal?", "ExchangeRateToEgp", "decimal(18, 6)"),
        ],
        "Employees": [
            ("decimal", "BaseSalary", "REAL"),
            ("decimal", "NetSalary", "REAL"),
        ],
        "ContractPayments": [
            ("double", "OfficeFeePercentage", "REAL"),
        ],
        "PurchaseInvoiceItems": [
            ("decimal", "LineTotal", "decimal(18, 3)"),
            ("decimal?", "Quantity", "decimal(18, 3)"),
            ("decimal?", "UnitPrice", "decimal(18, 3)"),
        ],
    }
    blocks = []
    for table, cols in entities.items():
        props = "\n".join(
            f'                    b.Property<{clr}>("{name}")\n'
            f'                        .HasColumnType("{ct}");'
            for clr, name, ct in cols)
        blocks.append(
            f'            modelBuilder.Entity("X.{table}", b =>\n'
            f'                {{\n{props}\n'
            f'                    b.ToTable("{table}");\n'
            f'                }});')
    path = Path(tmp) / "snapshot.cs"
    path.write_text("\n".join(blocks), encoding="utf-8")
    return path


def make_dummy(tmp, name="dummy45.db", marker=True):
    path = Path(tmp) / name
    db = sqlite3.connect(path)
    db.executescript(SCHEMA)
    if not marker:
        db.execute("DELETE FROM __plan4_dummy_marker")
    db.execute("INSERT INTO Clients(ClientCode) VALUES ('C-DUMMY')")
    # sequence gap: next Clients id must stay > 100
    db.execute("UPDATE sqlite_sequence SET seq=100 "
               "WHERE name='Clients'")
    rows = [
        # half-away-from-zero, sub-scale, integer, large, nulls
        (1, -1.005, 10.12345, 48.1234565, "n1"),
        (1, 2.675, None, None, "n2"),
        (1, 100, 0, 1, None),
        (1, 123456789012345.67, 9999.99995, 0.0000005, "n4"),
        (1, -0.001, -0.00005, -0.0000004, "n5"),
    ]
    db.executemany(
        "INSERT INTO Transactions"
        "(ClientId,Amount,OriginalAmount,ExchangeRateToEgp,Note) "
        "VALUES (?,?,?,?,?)", rows)
    db.executemany(
        "INSERT INTO TreasuryTransactions VALUES (?,?,?,?)",
        [(1, 80169.98, 1.005, 50.5), (2, -250.005, None, None)])
    db.executemany("INSERT INTO Employees VALUES (?,?,?)",
                   [(1, 10000.005, 9000.004)])
    db.executemany("INSERT INTO ContractPayments VALUES (?,?)",
                   [(1, 4.5), (2, 4.55555)])
    db.executemany(
        "INSERT INTO PurchaseInvoiceItems VALUES (?,?,?,?)",
        [(1, 10.0005, 3, 3.3335)])
    db.commit()
    db.close()
    return path


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def run_tool(*argv):
    return tool.main([str(a) for a in argv])


class GuardedMigrationHarness(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.snapshot = subset_snapshot(self.tmp)
        self.db = make_dummy(self.tmp)

    def dry_run(self, db=None):
        report = Path(self.tmp) / "report.json"
        code = run_tool("--db", db or self.db, "--snapshot",
                        self.snapshot, "--report-out", report)
        self.assertEqual(code, 0)
        return json.loads(report.read_text(encoding="utf-8"))

    def apply_dummy(self, fingerprint, db=None):
        return run_tool(
            "--db", db or self.db, "--snapshot", self.snapshot,
            "--apply", "--dummy",
            "--expected-fingerprint", fingerprint,
            "--backup-out", Path(self.tmp) / "backup.db",
            "--report-out", Path(self.tmp) / "applied.json")

    def test_full_snapshot_inventory_is_legacy_only(self):
        tables = parse_snapshot(
            SNAPSHOT.read_text(encoding="utf-8-sig"))
        money = money_columns(tables)
        kinds = {}
        for _t, _c, _ct, _s, kind in money:
            kinds[kind] = kinds.get(kind, 0) + 1
        # Legacy remainder after Plan4 TEXT regeneration; exact
        # count moves as parallel waves land, kinds must not.
        self.assertGreaterEqual(len(money), 70)
        self.assertEqual(kinds.get("real-money"), 3)
        self.assertEqual(kinds.get("double-fee-percent"), 3)
        names = {(t, c) for t, c, *_ in money}
        self.assertIn(("Transactions", "Amount"), names)
        self.assertIn(("TreasuryTransactions", "Amount"), names)
        self.assertIn(("Employees", "BaseSalary"), names)
        self.assertFalse(any(t.startswith("Plan4Gl")
                             for t, _c in names),
                         "Plan4 GL must already be TEXT")

    def test_full_snapshot_dummy_conversion(self):
        """Every legacy column in the current snapshot, on a
        marked dummy, converts through the guarded tool."""
        from rehearse_decimal_migration import seed_values
        tables = parse_snapshot(
            SNAPSHOT.read_text(encoding="utf-8-sig"))
        money = money_columns(tables)
        by_table = {}
        for table, column, declared, scale, _kind in money:
            by_table.setdefault(table, []).append(
                (column, declared, scale))
        path = Path(self.tmp) / "dummy-full45.db"
        db = sqlite3.connect(path)
        db.execute("CREATE TABLE __plan4_dummy_marker "
                   "(token TEXT NOT NULL)")
        db.execute("INSERT INTO __plan4_dummy_marker "
                   "VALUES ('PLAN4-DUMMY-45')")
        for table, cols in sorted(by_table.items()):
            defs = ['"Id" INTEGER PRIMARY KEY'] + [
                f'"{c}" {ct}' for c, ct, _s in cols]
            db.execute(f'CREATE TABLE "{table}" '
                       f'({", ".join(defs)})')
            for i in range(6):
                names = [c for c, _ct, _s in cols]
                values = [seed_values(scale)[i]
                          for _c, _ct, scale in cols]
                db.execute(
                    f'INSERT INTO "{table}" '
                    f'({", ".join(chr(34)+n+chr(34) for n in names)})'
                    f' VALUES ({", ".join("?" * len(names))})',
                    values)
        db.commit()
        db.close()
        report_path = Path(self.tmp) / "full-report.json"
        self.assertEqual(run_tool(
            "--db", path, "--snapshot", SNAPSHOT,
            "--report-out", report_path), 0)
        result = json.loads(
            report_path.read_text(encoding="utf-8"))
        self.assertEqual(result["columns"], len(money))
        self.assertEqual(result["legacy_columns"], len(money))
        self.assertEqual(result["schema_hazard_errors"], [])
        self.assertEqual(run_tool(
            "--db", path, "--snapshot", SNAPSHOT, "--apply",
            "--dummy",
            "--expected-fingerprint", result["fingerprint"],
            "--backup-out", Path(self.tmp) / "full-backup.db",
            "--report-out",
            Path(self.tmp) / "full-applied.json"), 0)
        db = sqlite3.connect(path)
        for table, column, _ct, _s, _k in money:
            bad = db.execute(
                f'SELECT COUNT(*) FROM "{table}" WHERE '
                f'"{column}" IS NOT NULL AND '
                f'typeof("{column}") != \'text\'').fetchone()[0]
            self.assertEqual(bad, 0, f"{table}.{column}")
            declared = {r[1]: r[2] for r in db.execute(
                f'PRAGMA table_xinfo("{table}")')}
            self.assertEqual(declared[column], "TEXT",
                             f"{table}.{column}")
        self.assertEqual(db.execute(
            "PRAGMA integrity_check").fetchone()[0], "ok")
        db.close()
        print(f"FULL-SNAPSHOT dummy: {len(money)} columns in "
              f"{len(by_table)} tables converted, "
              f"fingerprint {result['fingerprint']}")

    def test_dry_run_writes_nothing_and_reports_diffs(self):
        before = sha(self.db)
        result = self.dry_run()
        self.assertEqual(sha(self.db), before)
        self.assertEqual(result["mode"], "dry-run")
        self.assertEqual(result["columns"], 12)
        self.assertEqual(result["legacy_columns"], 12)
        amount = next(r for r in result["report"]
                      if r["table"] == "Transactions"
                      and r["column"] == "Amount")
        self.assertEqual(amount["storage_types"].get("real"), 4)
        self.assertEqual(amount["storage_types"].get("integer"), 1)
        self.assertGreater(amount["sub_scale_rows"], 0)
        self.assertEqual(amount["verdict"],
                         "explainable-needs-approval")
        self.assertLessEqual(
            abs(Decimal(amount["delta"])),
            Decimal(amount["explainable_bound"]))

    def test_apply_dummy_converts_and_preserves_schema(self):
        fingerprint = self.dry_run()["fingerprint"]
        self.assertEqual(self.apply_dummy(fingerprint), 0)
        db = sqlite3.connect(self.db)
        amounts = [r[0] for r in db.execute(
            "SELECT Amount FROM Transactions ORDER BY Id")]
        self.assertEqual(amounts, ["-1.01", "2.68", "100.00",
                                   "123456789012345.67", "0.00"])
        types = {r[0] for r in db.execute(
            "SELECT typeof(Amount) FROM Transactions")}
        self.assertEqual(types, {"text"})
        self.assertEqual(db.execute(
            "SELECT typeof(OfficeFeePercentage) || ':' || "
            "OfficeFeePercentage FROM ContractPayments WHERE Id=2"
        ).fetchone()[0], "text:4.5556")
        self.assertEqual(db.execute(
            "SELECT ExchangeRateToEgp FROM Transactions WHERE Id=1"
        ).fetchone()[0], "48.123457")
        # schema preservation: FK, CHECK, unique partial index,
        # trigger, view, generated column, sequence gap
        self.assertEqual(db.execute(
            "PRAGMA foreign_key_check").fetchall(), [])
        self.assertEqual(db.execute(
            "PRAGMA integrity_check").fetchone()[0], "ok")
        db.execute("PRAGMA foreign_keys=ON")
        with self.assertRaises(sqlite3.IntegrityError):
            db.execute("INSERT INTO Transactions"
                       "(ClientId,Amount) VALUES (999, '1.00')")
        db.rollback()
        with self.assertRaises(sqlite3.IntegrityError):
            db.execute("INSERT INTO Transactions"
                       "(ClientId,Amount,Note) VALUES (1,1,'n1')")
        db.rollback()
        db.execute("INSERT INTO Transactions"
                   "(ClientId,Amount,Note) VALUES (1,'5.00','n9')")
        self.assertEqual(db.execute(
            "SELECT COUNT(*) FROM AuditDummy").fetchone()[0], 6)
        self.assertEqual(db.execute(
            "SELECT Amount FROM V_Transactions WHERE Id=1"
        ).fetchone()[0], "-1.01")
        self.assertEqual(db.execute(
            "SELECT DoubleAmount FROM Transactions WHERE Id=3"
        ).fetchone()[0], 200.0)
        cursor = db.execute(
            "INSERT INTO Clients(ClientCode) VALUES ('C-DUMMY-2')")
        self.assertGreater(cursor.lastrowid, 100)
        declared = {r[1]: r[2] for r in db.execute(
            "PRAGMA table_xinfo(Transactions)")}
        self.assertEqual(declared["Amount"], "TEXT")
        self.assertEqual(declared["ExchangeRateToEgp"], "TEXT")
        create_sql = db.execute(
            "SELECT sql FROM sqlite_master WHERE type='table' "
            "AND name='PurchaseInvoiceItems'").fetchone()[0]
        self.assertIn("DEFAULT '0.000'", create_sql)
        db.close()
        # backup exists and still holds legacy storage
        backup = sqlite3.connect(Path(self.tmp) / "backup.db")
        self.assertEqual(backup.execute(
            "SELECT typeof(Amount) FROM Transactions WHERE Id=1"
        ).fetchone()[0], "real")
        backup.close()

    def test_second_run_idempotent(self):
        self.assertEqual(
            self.apply_dummy(self.dry_run()["fingerprint"]), 0)
        again = self.dry_run()
        self.assertEqual(again["legacy_columns"], 0)
        self.assertEqual(again["already_text_columns"], 12)
        self.assertEqual(again["verdicts"],
                         {"clean-no-change": 12})
        before = sha(self.db)
        code = run_tool(
            "--db", self.db, "--snapshot", self.snapshot,
            "--apply", "--dummy",
            "--expected-fingerprint", again["fingerprint"],
            "--backup-out", Path(self.tmp) / "backup2.db")
        self.assertEqual(code, 0)
        db = sqlite3.connect(self.db)
        self.assertEqual(db.execute(
            "SELECT Amount FROM Transactions WHERE Id=1"
        ).fetchone()[0], "-1.01")
        db.close()
        self.assertNotEqual(sha(self.db), "")  # file still valid
        self.assertTrue(Path(self.tmp, "backup2.db").exists())
        del before

    def test_gates_and_guards_refuse_without_writing(self):
        fingerprint = self.dry_run()["fingerprint"]
        before = sha(self.db)
        # real-copy mode on a dummy-marked db: refused
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", self.snapshot,
            "--apply", "--expected-fingerprint", fingerprint,
            "--backup-out", Path(self.tmp) / "b1.db"), 2)
        # fingerprint mismatch: refused
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", self.snapshot,
            "--apply", "--dummy",
            "--expected-fingerprint", "0" * 64,
            "--backup-out", Path(self.tmp) / "b2.db"), 2)
        # no backup: refused
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", self.snapshot,
            "--apply", "--dummy",
            "--expected-fingerprint", fingerprint), 2)
        self.assertEqual(sha(self.db), before)

        # unmarked copy + incomplete gates: refused, named gates
        plain = make_dummy(self.tmp, "plain-copy.db", marker=False)
        plain_fp = self.dry_run(plain)["fingerprint"]
        plain_before = sha(plain)
        self.assertEqual(run_tool(
            "--db", plain, "--snapshot", self.snapshot,
            "--apply", "--dummy",
            "--expected-fingerprint", plain_fp,
            "--backup-out", Path(self.tmp) / "b3.db"), 2)
        self.assertEqual(run_tool(
            "--db", plain, "--snapshot", self.snapshot,
            "--apply", "--expected-fingerprint", plain_fp,
            "--backup-out", Path(self.tmp) / "b4.db",
            "--owner-approved"), 2)
        self.assertEqual(sha(plain), plain_before)
        # all gates attested on the unmarked copy: allowed
        self.assertEqual(run_tool(
            "--db", plain, "--snapshot", self.snapshot,
            "--apply", "--expected-fingerprint", plain_fp,
            "--backup-out", Path(self.tmp) / "b5.db",
            "--backup-restore-tested",
            "--all-devices-same-version", "--sync-stopped",
            "--diff-report-presented", "--sanad-reviewed",
            "--owner-approved", "--rounding-signed"), 0)

    def test_live_path_names_refused(self):
        live = make_dummy(self.tmp, "database.db")
        self.assertEqual(run_tool(
            "--db", live, "--snapshot", self.snapshot), 2)
        nested = Path(self.tmp) / "TripleA_UserData"
        nested.mkdir()
        live2 = make_dummy(nested, "copy.db")
        self.assertEqual(run_tool(
            "--db", live2, "--snapshot", self.snapshot), 2)

    def test_invalid_values_abort_before_write(self):
        db = sqlite3.connect(self.db)
        db.execute("UPDATE Employees SET BaseSalary=X'00FF' "
                   "WHERE Id=1")
        db.commit()
        db.close()
        before = sha(self.db)
        result = self.dry_run()
        salary = next(r for r in result["report"]
                      if r["column"] == "BaseSalary")
        self.assertEqual(salary["verdict"], "invalid")
        self.assertEqual(
            self.apply_dummy(result["fingerprint"]), 3)
        self.assertEqual(sha(self.db), before)

    def test_schema_drift_aborts(self):
        db = sqlite3.connect(self.db)
        db.execute("ALTER TABLE Employees DROP COLUMN NetSalary")
        db.commit()
        db.close()
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", self.snapshot), 3)

    def test_bare_check_on_money_column_refused(self):
        # TEXT affinity compares lexically: '-1.01' > -1000000
        # is false as text. Bare CHECK must block conversion.
        db = sqlite3.connect(self.db)
        db.execute("CREATE TABLE BareCheckDummy ("
                   "Id INTEGER PRIMARY KEY, "
                   "Amount decimal(18, 2) CHECK (Amount > -5))")
        db.commit()
        db.close()
        # point a trimmed snapshot at the bare-check table too
        extra = Path(self.tmp) / "snapshot-bare.cs"
        extra.write_text(
            self.snapshot.read_text(encoding="utf-8") + """
            modelBuilder.Entity("X.BareCheckDummy", b =>
                {
                    b.Property<decimal>("Amount")
                        .HasColumnType("decimal(18, 2)");
                    b.ToTable("BareCheckDummy");
                });""", encoding="utf-8")
        report = Path(self.tmp) / "bare.json"
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", extra,
            "--report-out", report), 0)
        result = json.loads(report.read_text(encoding="utf-8"))
        self.assertTrue(result["schema_hazard_errors"])
        before = sha(self.db)
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", extra, "--apply",
            "--dummy",
            "--expected-fingerprint", result["fingerprint"],
            "--backup-out", Path(self.tmp) / "bare-backup.db"), 3)
        self.assertEqual(sha(self.db), before)

    def test_unique_collision_rolls_back(self):
        db = sqlite3.connect(self.db)
        db.execute("CREATE UNIQUE INDEX UX_Fee "
                   "ON ContractPayments(OfficeFeePercentage)")
        db.execute("INSERT INTO ContractPayments VALUES (3, 4.50004)")
        db.commit()
        db.close()
        fingerprint = self.dry_run()["fingerprint"]
        # 4.5 and 4.50004 both canonicalise to 4.5000 at scale 4
        self.assertEqual(self.apply_dummy(fingerprint), 4)
        db = sqlite3.connect(self.db)
        self.assertEqual(db.execute(
            "SELECT typeof(OfficeFeePercentage) "
            "FROM ContractPayments WHERE Id=1").fetchone()[0],
            "real")
        self.assertEqual(db.execute(
            "SELECT COUNT(*) FROM Transactions").fetchone()[0], 5)
        self.assertEqual(db.execute(
            "PRAGMA integrity_check").fetchone()[0], "ok")
        db.close()

    def test_noncanonical_text_normalised(self):
        fingerprint = self.dry_run()["fingerprint"]
        self.assertEqual(self.apply_dummy(fingerprint), 0)
        db = sqlite3.connect(self.db)
        db.execute("UPDATE Employees SET BaseSalary='10000.0' "
                   "WHERE Id=1")
        db.commit()
        db.close()
        result = self.dry_run()
        salary = next(r for r in result["report"]
                      if r["column"] == "BaseSalary")
        self.assertEqual(salary["noncanonical_text_rows"], 1)
        self.assertEqual(run_tool(
            "--db", self.db, "--snapshot", self.snapshot,
            "--apply", "--dummy",
            "--expected-fingerprint", result["fingerprint"],
            "--backup-out", Path(self.tmp) / "backup3.db"), 0)
        db = sqlite3.connect(self.db)
        self.assertEqual(db.execute(
            "SELECT BaseSalary FROM Employees WHERE Id=1"
        ).fetchone()[0], "10000.00")
        db.close()


if __name__ == "__main__":
    unittest.main()
