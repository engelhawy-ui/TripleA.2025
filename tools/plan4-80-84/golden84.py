#!/usr/bin/env python3
"""خطة 4 — مهمة 84: حزام أرقام ذهبية قبل/بعد على نسخة وهمية.

يقرأ قاعدة SQLite (وهمية هنا؛ أسماء الجداول/الأعمدة من نموذج
البرنامج الحقيقي) ويحسب أرقامًا ذهبية مجمّعة بـDecimal من
النصوص المخزنة (لا float): خزينة لكل (حساب مرتبط/نوع)، عملاء
لكل (عميل/نوع)، موردون فواتير/دفعات لكل مورد، اتحاد مطالبات/
مدفوعات غير معكوسة لكل جمعية، وGL مدين/دائن لكل حساب مع
فحص توازن. لا يفترض اصطلاح إشارة: المجاميع الخام مجمّعة
بالنوع، فالفرق صفر يعني تطابق الأرقام أيًا كان تفسيرها.

الاستعمال:
  golden84.py snapshot <db> <golden.json>
  golden84.py compare  <db> <golden.json>   # خروج 1 عند أي فرق
  golden84.py self-test [report.json]       # بذرة وهمية + قبل/بعد
                                            # + تحكم سلبي
لا بيانات حقيقية في self-test: بذرة حتمية مولّدة هنا.
"""
import hashlib
import json
import shutil
import sqlite3
import sys
import tempfile
from decimal import Decimal
from pathlib import Path

# (القسم, استعلام مفاتيح التجميع + مبلغ نصي, أعمدة المفاتيح)
SECTIONS = {
    "treasury_by_account_type": (
        "SELECT RelatedAccountId, Type, Amount FROM TreasuryTransactions",
        ("related_account_id", "type")),
    "clients_by_client_type": (
        "SELECT ClientId, Type, Amount FROM Transactions",
        ("client_id", "type")),
    "suppliers_invoices": (
        "SELECT SupplierOrContractorId, Payer, TotalAmount "
        "FROM PurchaseInvoices",
        ("supplier_id", "payer")),
    "suppliers_payments": (
        "SELECT SupplierOrContractorId, Amount FROM SupplierPayments",
        ("supplier_id",)),
    "owners_charges": (
        "SELECT AssociationId, Status, TotalAmount FROM OwnersCharges",
        ("association_id", "status")),
    "owners_payments_non_reversed": (
        "SELECT AssociationId, Amount FROM OwnersPayments "
        "WHERE COALESCE(IsReversed, 0) = 0",
        ("association_id",)),
    "gl_debit_by_account": (
        "SELECT AccountId, Debit FROM Plan4GlJournalLines",
        ("account_id",)),
    "gl_credit_by_account": (
        "SELECT AccountId, Credit FROM Plan4GlJournalLines",
        ("account_id",)),
}

COUNTS = [
    "TreasuryTransactions", "Transactions", "PurchaseInvoices",
    "SupplierPayments", "OwnersCharges", "OwnersPayments",
    "Plan4GlJournalLines", "Clients", "SuppliersOrContractors",
]


def dec(value) -> Decimal:
    if value is None:
        return Decimal("0")
    return Decimal(str(value))


def snapshot(db_path: str) -> dict:
    con = sqlite3.connect(f"file:{db_path}?mode=ro", uri=True)
    try:
        golden = {"sections": {}, "counts": {}, "totals": {}}
        for table in COUNTS:
            golden["counts"][table] = con.execute(
                f'SELECT COUNT(*) FROM "{table}"').fetchone()[0]
        for name, (sql, keys) in SECTIONS.items():
            groups = {}
            total = Decimal("0")
            for row in con.execute(sql):
                key = "|".join("NULL" if v is None else str(v)
                               for v in row[:-1])
                amount = dec(row[-1])
                groups[key] = groups.get(key, Decimal("0")) + amount
                total += amount
            golden["sections"][name] = {
                k: str(groups[k]) for k in sorted(groups)}
            golden["totals"][name] = str(total)
        debit = dec(golden["totals"]["gl_debit_by_account"])
        credit = dec(golden["totals"]["gl_credit_by_account"])
        golden["gl_balance_diff"] = str(debit - credit)
        return golden
    finally:
        con.close()


def compare(db_path: str, golden: dict) -> dict:
    """فروق بعد - قبل لكل رقم ذهبي؛ الصفر وحده مقبول."""
    after = snapshot(db_path)
    diffs = {}
    for name in SECTIONS:
        before_g = golden["sections"][name]
        after_g = after["sections"][name]
        section_diffs = {}
        for key in sorted(set(before_g) | set(after_g)):
            diff = dec(after_g.get(key)) - dec(before_g.get(key))
            if diff != 0:
                section_diffs[key] = str(diff)
        diffs[name] = section_diffs
    count_diffs = {
        t: after["counts"][t] - golden["counts"][t]
        for t in COUNTS if after["counts"][t] != golden["counts"][t]}
    return {
        "diffs": diffs,
        "count_diffs": count_diffs,
        "gl_balance_diff_before": golden["gl_balance_diff"],
        "gl_balance_diff_after": after["gl_balance_diff"],
        "all_zero": all(not d for d in diffs.values())
        and not count_diffs
        and dec(after["gl_balance_diff"]) == 0,
    }


SCHEMA = """
CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);
CREATE TABLE SuppliersOrContractors (ID INTEGER PRIMARY KEY, Name TEXT);
CREATE TABLE TreasuryTransactions (Id INTEGER PRIMARY KEY,
  RelatedAccountId INTEGER, Type INTEGER, Amount TEXT);
CREATE TABLE Transactions (ID INTEGER PRIMARY KEY,
  ClientId INTEGER, Type INTEGER, Amount TEXT);
CREATE TABLE PurchaseInvoices (ID INTEGER PRIMARY KEY,
  SupplierOrContractorId INTEGER, Payer INTEGER, TotalAmount TEXT);
CREATE TABLE SupplierPayments (ID INTEGER PRIMARY KEY,
  SupplierOrContractorId INTEGER, Amount TEXT);
CREATE TABLE OwnersCharges (Id INTEGER PRIMARY KEY,
  AssociationId INTEGER, Status INTEGER, TotalAmount TEXT);
CREATE TABLE OwnersPayments (Id INTEGER PRIMARY KEY,
  AssociationId INTEGER, Amount TEXT, IsReversed INTEGER);
CREATE TABLE Plan4GlJournalLines (Id INTEGER PRIMARY KEY,
  AccountId INTEGER, Debit TEXT, Credit TEXT);
"""


def seed_dummy(db_path: str) -> None:
    """بذرة وهمية حتمية: كسور قرشية تفضح أي float."""
    con = sqlite3.connect(db_path)
    try:
        con.executescript(SCHEMA)
        con.executemany("INSERT INTO Clients VALUES (?,?)",
                        [(i, f"عميل وهمي {i}") for i in range(1, 6)])
        con.executemany(
            "INSERT INTO SuppliersOrContractors VALUES (?,?)",
            [(i, f"مورد وهمي {i}") for i in range(1, 5)])
        rows = {
            "TreasuryTransactions": [
                (1, 1, 1, "100000.10"), (2, 1, 2, "25000.20"),
                (3, 2, 1, "33333.33"), (4, 2, 2, "11111.11"),
                (5, None, 1, "0.01")],
            "Transactions": [
                (1, 1, 1, "50000.55"), (2, 1, 2, "12345.67"),
                (3, 2, 1, "99999.99"), (4, 3, 1, "0.10"),
                (5, 3, 1, "0.20"), (6, 4, 2, "7777.77"),
                (7, 5, 1, "1000000.01")],
            "PurchaseInvoices": [
                (1, 1, 1, "40000.40"), (2, 1, 2, "5000.05"),
                (3, 2, 1, "67890.12"), (4, 3, 1, "0.30"),
                (5, 4, 2, "22222.22")],
            "SupplierPayments": [
                (1, 1, "30000.30"), (2, 2, "67890.12"),
                (3, 3, "0.10"), (4, 4, "11111.11")],
            "OwnersCharges": [
                (1, 1, 1, "120000.00"), (2, 1, 2, "30000.50"),
                (3, 2, 1, "45000.25")],
            "OwnersPayments": [
                (1, 1, "90000.75", 0), (2, 1, "5000.00", 1),
                (3, 2, "45000.25", 0)],
            "Plan4GlJournalLines": [
                (1, 101, "100000.10", "0"), (2, 201, "0", "100000.10"),
                (3, 102, "33333.33", "0"), (4, 202, "0", "33333.33"),
                (5, 103, "0.10", "0"), (6, 103, "0.20", "0"),
                (7, 203, "0", "0.30")],
        }
        for table, values in rows.items():
            marks = ",".join("?" * len(values[0]))
            con.executemany(f'INSERT INTO "{table}" VALUES ({marks})',
                            values)
        con.commit()
    finally:
        con.close()


def file_sha(path: str) -> str:
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def self_test(report_path: str | None) -> int:
    with tempfile.TemporaryDirectory(prefix="triplea-plan4-84-") as tmp:
        before_db = str(Path(tmp) / "dummy-before.db")
        after_db = str(Path(tmp) / "dummy-after.db")
        mutated_db = str(Path(tmp) / "dummy-mutated.db")
        seed_dummy(before_db)

        golden = snapshot(before_db)
        # «بعد»: نسخة مستعادة من النسخة الوهمية (محاكاة
        # نسخ/استعادة) ثم إعادة فتح وقراءة فقط.
        shutil.copyfile(before_db, after_db)
        result = compare(after_db, golden)

        # تحكم سلبي: تغيير قرش واحد يجب أن يكشفه الحزام.
        shutil.copyfile(before_db, mutated_db)
        con = sqlite3.connect(mutated_db)
        con.execute("UPDATE TreasuryTransactions "
                    "SET Amount='100000.11' WHERE Id=1")
        con.execute("UPDATE Plan4GlJournalLines "
                    "SET Debit='100000.11' WHERE Id=1")
        con.commit()
        con.close()
        negative = compare(mutated_db, golden)
        negative_detected = (
            not negative["all_zero"]
            and negative["diffs"]["treasury_by_account_type"]
            .get("1|1") == "0.01"
            and negative["gl_balance_diff_after"] == "0.01")

        report = {
            "task": "plan4-84-golden-numbers-dummy",
            "golden": golden,
            "before_file_sha256": file_sha(before_db),
            "after_file_sha256": file_sha(after_db),
            "compare_after": result,
            "negative_control_detected": negative_detected,
            "negative_control_diffs": negative["diffs"],
        }
        print(json.dumps(report, ensure_ascii=False, indent=2))
        if report_path:
            Path(report_path).write_text(
                json.dumps(report, ensure_ascii=False, indent=2) + "\n",
                encoding="utf-8")
        ok = (result["all_zero"] and negative_detected
              and report["before_file_sha256"]
              == report["after_file_sha256"])
        print(f"RESULT golden84={'PASS' if ok else 'FAIL'} "
              f"all_zero={result['all_zero']} "
              f"negative_detected={negative_detected}")
        return 0 if ok else 1


def main(argv: list[str]) -> int:
    if len(argv) >= 2 and argv[1] == "self-test":
        return self_test(argv[2] if len(argv) > 2 else None)
    if len(argv) == 4 and argv[1] == "snapshot":
        Path(argv[3]).write_text(
            json.dumps(snapshot(argv[2]), ensure_ascii=False,
                       indent=2) + "\n", encoding="utf-8")
        return 0
    if len(argv) == 4 and argv[1] == "compare":
        golden = json.loads(Path(argv[3]).read_text(encoding="utf-8"))
        result = compare(argv[2], golden)
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return 0 if result["all_zero"] else 1
    print(__doc__)
    return 2


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
