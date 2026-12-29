#!/usr/bin/env python3
"""اختبارات وهمية لفاحص تكرار فجوات القيود الفريدة."""
import pathlib
import sqlite3
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).parent))
import unique_gap_duplicate_check as checker


def make_db(path, duplicate_client=False):
    conn = sqlite3.connect(path)
    tables = {
        "Clients": "ClientCode TEXT",
        "DocumentExpiries": "DocumentNumber TEXT",
        "NewContracts": "ContractNumber TEXT",
        "ProfessionalLicenseContracts": "ContractNumber TEXT",
        "ProfessionalSupervisionContracts": "ContractNumber TEXT",
        "PurchaseInvoices": "InvoiceNumber TEXT",
        "ContractorCertificateInvoices": "DocumentNumber TEXT",
        "ChangeOrders": "ProjectId INTEGER, Number INTEGER",
        "ProgressCertificates": "AgreementId INTEGER, Number INTEGER",
        "SiteNotes": "ProjectId INTEGER, SnagNumber INTEGER",
        "SiteProjects": "ProjectCode TEXT",
        "SupplierPayments": "TransactionNumber TEXT",
    }
    for table, cols in tables.items():
        conn.execute(f'CREATE TABLE "{table}" ({cols})')
    conn.executemany("INSERT INTO Clients VALUES (?)",
                     [("C-01",), ("C-02",)])
    if duplicate_client:
        conn.execute("INSERT INTO Clients VALUES ('C-01')")
    # رقم مورد يدوي مكرر مشروعًا خارج فلتر PI-، وPI مكرر مانع.
    conn.executemany("INSERT INTO PurchaseInvoices VALUES (?)",
                     [("INV-9",), ("INV-9",), ("PI-1",), ("PI-2",)])
    # نفس رقم أمر تغيير في مشروعين مختلفين مشروع.
    conn.executemany("INSERT INTO ChangeOrders VALUES (?, ?)",
                     [(1, 1), (2, 1), (1, 2)])
    conn.commit()
    conn.close()


class UniqueGapCheckTests(unittest.TestCase):
    def run_checker(self, duplicate=False):
        with tempfile.TemporaryDirectory() as tmp:
            db = pathlib.Path(tmp) / "dummy.db"
            make_db(db, duplicate)
            return checker.main([str(db)])

    def test_clean_dummy_ready_exit_zero(self):
        self.assertEqual(0, self.run_checker())

    def test_duplicate_client_code_blocked_exit_two(self):
        self.assertEqual(2, self.run_checker(duplicate=True))

    def test_missing_file_exit_one(self):
        self.assertEqual(1, checker.main(["/nonexistent/dummy.db"]))

    def test_read_only_does_not_modify(self):
        with tempfile.TemporaryDirectory() as tmp:
            db = pathlib.Path(tmp) / "dummy.db"
            make_db(db)
            before = db.read_bytes()
            checker.main([str(db)])
            self.assertEqual(before, db.read_bytes())


if __name__ == "__main__":
    unittest.main()
