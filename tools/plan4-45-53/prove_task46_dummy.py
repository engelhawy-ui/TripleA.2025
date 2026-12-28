#!/usr/bin/env python3
"""خطة 4 — مهمة 46: بروفة وهمية بلا بناء مشروع وبلا بيانات حقيقية.

يثبت على SQLite في الذاكرة:
1) جدول Plan4NumberSequences بقيوده الفريدة وفحوصه كما في
   الترحيل 20261228150000.
2) منطق الحجز (أرضية، عدم إعادة، رفع بالأرضية) وسباق حاجزين
   بتوكن RowVersion: الثاني يتعارض ولا يكرر الرقم.
3) استعلامات فحص التكرار لبوابات القيود الفريدة القديمة
   تكشف التكرار المقصود في بيانات وهمية.
"""
import sqlite3

db = sqlite3.connect(":memory:")
db.executescript(
    """
    CREATE TABLE Plan4NumberSequences (
        Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
        CompanyId INTEGER NOT NULL,
        Scope TEXT NOT NULL,
        SequenceYear INTEGER NOT NULL,
        NextValue INTEGER NOT NULL,
        RowVersion INTEGER NOT NULL,
        CreatedAtUtc TEXT NOT NULL,
        UpdatedAtUtc TEXT NOT NULL,
        CONSTRAINT CK_Plan4NumberSequences_NextValue
            CHECK (NextValue >= 1),
        CONSTRAINT CK_Plan4NumberSequences_Year
            CHECK (SequenceYear >= 0)
    );
    CREATE UNIQUE INDEX UX_Plan4NumberSequences_Company_Scope_Year
        ON Plan4NumberSequences (CompanyId, Scope, SequenceYear);
    CREATE TABLE Clients (ID INTEGER PRIMARY KEY, ClientCode TEXT);
    INSERT INTO Clients VALUES (1,'C-01'),(2,'C-02'),(3,'C-02');
    CREATE TABLE ChangeOrders (
        Id INTEGER PRIMARY KEY, ProjectId INTEGER, Number INTEGER);
    INSERT INTO ChangeOrders VALUES (1,7,1),(2,7,2),(3,8,1);
    """
)

passed = failed = 0


def check(name, ok, detail=""):
    global passed, failed
    passed += bool(ok)
    failed += not ok
    print(f"{'PASS' if ok else 'FAIL'}  {name}  [{detail}]")


def reserve(company, scope, year, floor, seen_version=None):
    """نفس عقد NumberSequenceAllocator: قيمة + رفع NextValue
    بشرط RowVersion المرئي عند القراءة."""
    row = db.execute(
        "SELECT Id, NextValue, RowVersion FROM Plan4NumberSequences"
        " WHERE CompanyId=? AND Scope=? AND SequenceYear=?",
        (company, scope, year)).fetchone()
    if row is None:
        db.execute(
            "INSERT INTO Plan4NumberSequences"
            " (CompanyId,Scope,SequenceYear,NextValue,RowVersion,"
            "  CreatedAtUtc,UpdatedAtUtc) VALUES (?,?,?,?,0,"
            "  '2026-12-28','2026-12-28')",
            (company, scope, year, floor + 1))
        return floor
    row_id, next_value, version = row
    if seen_version is None:
        seen_version = version
    value = max(next_value, floor)
    cur = db.execute(
        "UPDATE Plan4NumberSequences SET NextValue=?,"
        " RowVersion=RowVersion+1 WHERE Id=? AND RowVersion=?",
        (value + 1, row_id, seen_version))
    if cur.rowcount == 0:
        raise sqlite3.IntegrityError("concurrency conflict")
    return value


check("حجز من الأرضية", reserve(1, "owners-receipt:9", 2026, 41) == 41)
check("حجز تالٍ بلا إعادة",
      reserve(1, "owners-receipt:9", 2026, 41) == 42)
check("أرضية أعلى ترفع التسلسل",
      reserve(1, "owners-receipt:9", 2026, 100) == 100)
check("نطاق آخر مستقل",
      reserve(0, "legacy:site-project", 0, 1) == 1)

# سباق: حاجزان قرآ النسخة نفسها؛ الأول يحفظ والثاني يتعارض.
version = db.execute(
    "SELECT RowVersion FROM Plan4NumberSequences"
    " WHERE Scope='legacy:site-project'").fetchone()[0]
first = reserve(0, "legacy:site-project", 0, 1, seen_version=version)
try:
    reserve(0, "legacy:site-project", 0, 1, seen_version=version)
    conflict = False
except sqlite3.IntegrityError:
    conflict = True
check("سباق الحجز يتعارض لا يكرر", conflict and first == 2,
      f"first={first}")

try:
    db.execute(
        "INSERT INTO Plan4NumberSequences"
        " (CompanyId,Scope,SequenceYear,NextValue,RowVersion,"
        "  CreatedAtUtc,UpdatedAtUtc)"
        " VALUES (1,'owners-receipt:9',2026,5,0,'x','x')")
    dup_scope = False
except sqlite3.IntegrityError:
    dup_scope = True
check("قيد فريد (شركة،نطاق،سنة)", dup_scope)

try:
    db.execute(
        "INSERT INTO Plan4NumberSequences"
        " (CompanyId,Scope,SequenceYear,NextValue,RowVersion,"
        "  CreatedAtUtc,UpdatedAtUtc)"
        " VALUES (1,'bad',2026,0,0,'x','x')")
    bad_next = False
except sqlite3.IntegrityError:
    bad_next = True
check("فحص NextValue >= 1", bad_next)

dup_clients = db.execute(
    "SELECT ClientCode, COUNT(*) c FROM Clients"
    " GROUP BY ClientCode HAVING c > 1").fetchall()
check("فحص تكرار ClientCode يكشف المكرر الوهمي",
      dup_clients == [("C-02", 2)], str(dup_clients))
dup_orders = db.execute(
    "SELECT ProjectId, Number, COUNT(*) c FROM ChangeOrders"
    " GROUP BY ProjectId, Number HAVING c > 1").fetchall()
check("فحص تكرار (مشروع،رقم أمر تغيير) نظيف وهميًا",
      dup_orders == [])

print(f"TOTAL pass={passed} fail={failed}")
raise SystemExit(0 if failed == 0 else 1)
