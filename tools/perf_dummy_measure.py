#!/usr/bin/env python3
"""قياس أداء على حجم وهمي كبير (خطة 4، مهمة 81).

يولّد قاعدة SQLite وهمية بالكامل بجانب السكربت ثم يحذفها
(لا بيانات حقيقية،
لا يلمس قاعدة البرنامج)، ثم يقيس استعلامات تحاكي أثقل مسارات
الدفتر والصفحات: رصيد خزينة، كشف عميل، أعمار متأخرات، بحث،
ترقيم صفحات، ميزان مراجعة. كل قياس 5 تشغيلات ويُسجَّل الوسيط.
الحدود المسجلة في docs/PERFORMANCE-MEASUREMENT-2026-12-28.md.
تشغيل: python3 tools/perf_dummy_measure.py
"""
import os
import random
import sqlite3
import statistics
import time

DB = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                  ".perf_dummy.db")
CLIENTS = 5_000
TRANSACTIONS = 300_000
JOURNAL_LINES = 600_000
CLAIMS = 120_000
RUNS = 5


def build():
    if os.path.exists(DB):
        os.remove(DB)
    rng = random.Random(42)
    con = sqlite3.connect(DB)
    cur = con.cursor()
    cur.executescript(
        """
        CREATE TABLE clients(id INTEGER PRIMARY KEY, code TEXT, name TEXT);
        CREATE TABLE transactions(id INTEGER PRIMARY KEY, client_id INTEGER,
            date TEXT, amount REAL, type TEXT, treasury TEXT);
        CREATE INDEX ix_tx_client_date ON transactions(client_id, date);
        CREATE INDEX ix_tx_date ON transactions(date);
        CREATE INDEX ix_tx_treasury ON transactions(treasury, date);
        CREATE TABLE journal_lines(id INTEGER PRIMARY KEY, account TEXT,
            date TEXT, debit REAL, credit REAL, client_id INTEGER);
        CREATE INDEX ix_jl_account_date ON journal_lines(account, date);
        CREATE TABLE union_claims(id INTEGER PRIMARY KEY, unit_id INTEGER,
            due_date TEXT, amount REAL, paid REAL);
        CREATE INDEX ix_claim_due ON union_claims(due_date);
        """
    )
    cur.executemany(
        "INSERT INTO clients VALUES(?,?,?)",
        [(i, f"C-{i}", f"عميل وهمي {i}") for i in range(1, CLIENTS + 1)],
    )
    types = ["رسوم", "مصروف", "دفعة", "عهدة"]
    treasuries = ["نقدي", "بنك", "محفظة"]
    cur.executemany(
        "INSERT INTO transactions VALUES(?,?,?,?,?,?)",
        [
            (
                i,
                rng.randint(1, CLIENTS),
                f"20{rng.randint(20, 26)}-{rng.randint(1, 12):02d}-{rng.randint(1, 28):02d}",
                round(rng.uniform(-50000, 50000), 2),
                rng.choice(types),
                rng.choice(treasuries),
            )
            for i in range(1, TRANSACTIONS + 1)
        ],
    )
    accounts = [f"{1000 + i}" for i in range(120)]
    cur.executemany(
        "INSERT INTO journal_lines VALUES(?,?,?,?,?,?)",
        [
            (
                i,
                rng.choice(accounts),
                f"20{rng.randint(20, 26)}-{rng.randint(1, 12):02d}-{rng.randint(1, 28):02d}",
                round(rng.uniform(0, 20000), 2),
                round(rng.uniform(0, 20000), 2),
                rng.randint(1, CLIENTS),
            )
            for i in range(1, JOURNAL_LINES + 1)
        ],
    )
    cur.executemany(
        "INSERT INTO union_claims VALUES(?,?,?,?,?)",
        [
            (
                i,
                rng.randint(1, 2000),
                f"20{rng.randint(23, 26)}-{rng.randint(1, 12):02d}-01",
                round(rng.uniform(200, 3000), 2),
                round(rng.uniform(0, 3000), 2),
            )
            for i in range(1, CLAIMS + 1)
        ],
    )
    con.commit()
    cur.execute("ANALYZE")
    con.commit()
    return con


QUERIES = [
    ("رصيد خزينة لكل خزينة (300k حركة)",
     "SELECT treasury, SUM(amount) FROM transactions GROUP BY treasury", 500),
    ("كشف عميل واحد مرتب بالتاريخ",
     "SELECT date, amount, type FROM transactions WHERE client_id=1234 ORDER BY date", 100),
    ("أرصدة كل العملاء (تجميع 5k)",
     "SELECT client_id, SUM(amount) FROM transactions GROUP BY client_id", 500),
    ("ميزان مراجعة من قيود دفتر (600k سطر)",
     "SELECT account, SUM(debit), SUM(credit) FROM journal_lines GROUP BY account", 1000),
    ("أعمار متأخرات اتحاد (120k مطالبة)",
     """SELECT CASE WHEN due_date>='2026-10-01' THEN '0-90'
                     WHEN due_date>='2026-07-01' THEN '91-180' ELSE '+180' END,
               SUM(amount-paid) FROM union_claims WHERE amount>paid GROUP BY 1""", 500),
    ("بحث عميل بالاسم (LIKE)",
     "SELECT id, code, name FROM clients WHERE name LIKE '%وهمي 499%' LIMIT 50", 100),
    ("صفحة حركات 50 من 300k (ترقيم)",
     "SELECT * FROM transactions ORDER BY date DESC, id DESC LIMIT 50 OFFSET 100000", 200),
    ("حركات شهر واحد",
     "SELECT COUNT(*), SUM(amount) FROM transactions WHERE date>='2026-06-01' AND date<'2026-07-01'", 200),
]


def main():
    t0 = time.perf_counter()
    con = build()
    build_s = time.perf_counter() - t0
    size_mb = os.path.getsize(DB) / 1e6
    print(f"dummy: clients={CLIENTS} transactions={TRANSACTIONS} "
          f"journal_lines={JOURNAL_LINES} claims={CLAIMS} "
          f"db={size_mb:.1f}MB build={build_s:.1f}s runs={RUNS} (median)")
    print("| الاستعلام | الوسيط ms | الحد المسجل ms | الحالة |")
    print("|---|---:|---:|---|")
    ok = True
    for label, sql, limit in QUERIES:
        times = []
        for _ in range(RUNS):
            t = time.perf_counter()
            rows = con.execute(sql).fetchall()
            times.append((time.perf_counter() - t) * 1000)
        med = statistics.median(times)
        passed = med <= limit
        ok = ok and passed
        print(f"| {label} | {med:.1f} | {limit} | "
              f"{'داخل الحد' if passed else 'تجاوز الحد'} (rows={len(rows)}) |")
    # مرحلة 2: فهارس مغطية (covering) للتجميعات الكاملة —
    # قياس أثرها قبل اقتراحها على النموذج الفعلي.
    con.executescript(
        """
        CREATE INDEX ix_tx_treasury_amt ON transactions(treasury, amount);
        CREATE INDEX ix_tx_client_amt ON transactions(client_id, amount);
        CREATE INDEX ix_jl_account_amt ON journal_lines(account, debit, credit);
        ANALYZE;
        """
    )
    print("phase2: covering indexes added")
    print("| الاستعلام (بعد فهرس مغطٍّ) | الوسيط ms | الحد المسجل ms | الحالة |")
    print("|---|---:|---:|---|")
    ok2 = True
    for label, sql, limit in QUERIES[:4]:
        times = []
        for _ in range(RUNS):
            t = time.perf_counter()
            rows = con.execute(sql).fetchall()
            times.append((time.perf_counter() - t) * 1000)
        med = statistics.median(times)
        passed = med <= limit
        ok2 = ok2 and passed
        print(f"| {label} | {med:.1f} | {limit} | "
              f"{'داخل الحد' if passed else 'تجاوز الحد'} (rows={len(rows)}) |")
    print("RESULT phase1:", "ALL WITHIN LIMITS" if ok else "LIMIT EXCEEDED (aggregations)")
    print("RESULT phase2:", "ALL WITHIN LIMITS" if ok2 else "LIMIT EXCEEDED")
    con.close()
    os.remove(DB)


if __name__ == "__main__":
    main()
