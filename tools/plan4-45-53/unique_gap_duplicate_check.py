#!/usr/bin/env python3
"""خطة 4 مهمة 46: فحص تكرار فجوات القيود الفريدة على نسخة.

الفجوات الثلاث عشرة المسجلة في ModelHygieneRegistries
.UniqueGapDecisions لا يُضاف قيدها الفريد قبل فحص تكرار
على نسخة وقرار نطاق — قيد على بيانات فيها تكرار يوقف
الترحيل. هذه الأداة تنفّذ الفحص قراءةً فقط (mode=ro)
على ملف SQLite يُمرَّر صراحة (نسخة/مجهّلة، لا قاعدة
حية)، وتطبع لكل فجوة: مجموعات مكررة وصفوفها وعينة
قيم، وحكم «جاهز للقيد» أو «محظور بالتكرار».

الخروج: 0 إن خلت كل الفجوات القابلة للقيد من التكرار،
2 إن وُجد تكرار مانع، 1 لخطأ استعمال/ملف. لا كتابة
في القاعدة ولا حذف ولا إصلاح — الحسم قرار الباشمهندس.
"""
import argparse
import pathlib
import sqlite3
import sys

# (table, columns, where, scope_ar, gate_ar)
CHECKS = [
    ("Clients", ["ClientCode"],
     "ClientCode IS NOT NULL AND TRIM(ClientCode) <> ''",
     "عالمي", "حسم أي كود مكرر بقرار قبل القيد"),
    ("DocumentExpiries", ["DocumentNumber"],
     "DocumentNumber IS NOT NULL AND TRIM(DocumentNumber) <> ''",
     "خارجي غير محسوم", "نطاقه (نوع/جهة إصدار) قرار قبل أي قيد؛ الفحص عالمي للعرض"),
    ("NewContracts", ["ContractNumber"],
     "ContractNumber IS NOT NULL AND TRIM(ContractNumber) <> ''",
     "داخل الجدول", "تكرارات تاريخية محتملة تُحسم قبل القيد"),
    ("ProfessionalLicenseContracts", ["ContractNumber"],
     "ContractNumber IS NOT NULL AND TRIM(ContractNumber) <> ''",
     "داخل الجدول (LIC-سنة)", "فحص قبل القيد"),
    ("ProfessionalSupervisionContracts", ["ContractNumber"],
     "ContractNumber IS NOT NULL AND TRIM(ContractNumber) <> ''",
     "داخل الجدول (SUP-سنة)", "فحص قبل القيد"),
    ("PurchaseInvoices", ["InvoiceNumber"],
     "InvoiceNumber LIKE 'PI-%'",
     "PI- مولّد فقط", "قيد مفلتر على PI-؛ أرقام الموردين اليدوية خارج الفحص"),
    ("ContractorCertificateInvoices", ["DocumentNumber"],
     "DocumentNumber IS NOT NULL AND TRIM(DocumentNumber) <> ''",
     "حتمي من الاتفاق والمستخلص", "فحص ثم قيد فريد"),
    ("ChangeOrders", ["ProjectId", "Number"],
     "Number IS NOT NULL",
     "داخل المشروع", "الحجز من التسلسلات تم؛ القيد بعد هذا الفحص"),
    ("ProgressCertificates", ["AgreementId", "Number"],
     "Number IS NOT NULL",
     "داخل الاتفاق", "الحجز من التسلسلات تم؛ القيد بعد هذا الفحص"),
    ("SiteNotes", ["ProjectId", "SnagNumber"],
     "SnagNumber IS NOT NULL",
     "داخل المشروع (Snag)", "الحجز من التسلسلات تم؛ قيد مفلتر بعد هذا الفحص"),
    ("SiteProjects", ["ProjectCode"],
     "ProjectCode IS NOT NULL AND TRIM(ProjectCode) <> ''",
     "عالمي", "الحجز من التسلسلات تم؛ أكواد يدوية تُفحص هنا"),
    ("SupplierPayments", ["TransactionNumber"],
     "TransactionNumber LIKE 'pay-%'",
     "pay- مولّد فقط", "قيد مفلتر على pay- بعد هذا الفحص"),
]
# ليست ترقيمًا: لا قيد عليها أبدًا، تُذكر ولا تُفحص.
NOT_NUMBERING = [("LicenseCostCalculationSnapshots", "ClientCode")]


def check_one(conn, table, columns, where):
    exists = conn.execute(
        "SELECT 1 FROM sqlite_master WHERE type='table' AND name=?",
        (table,)).fetchone()
    if not exists:
        return ("missing-table", 0, 0, [])
    cols = {r[1] for r in conn.execute(f'PRAGMA table_info("{table}")')}
    if any(c not in cols for c in columns):
        return ("missing-column", 0, 0, [])
    col_sql = ", ".join(f'"{c}"' for c in columns)
    rows = conn.execute(
        f'SELECT {col_sql}, COUNT(*) AS n FROM "{table}" '
        f'WHERE {where} GROUP BY {col_sql} '
        f'HAVING n > 1 ORDER BY n DESC').fetchall()
    groups = len(rows)
    dup_rows = sum(r[-1] for r in rows)
    sample = [tuple(r[:-1]) + (r[-1],) for r in rows[:10]]
    return ("ok", groups, dup_rows, sample)


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="فحص تكرار فجوات القيود الفريدة (قراءة فقط)")
    parser.add_argument("db", help="مسار نسخة SQLite (لا قاعدة حية)")
    args = parser.parse_args(argv)
    path = pathlib.Path(args.db)
    if not path.is_file():
        print(f"الملف غير موجود: {path}", file=sys.stderr)
        return 1
    conn = sqlite3.connect(f"file:{path}?mode=ro", uri=True)
    try:
        blocked = 0
        errors = 0
        for table, columns, where, scope, gate in CHECKS:
            status, groups, dup_rows, sample = check_one(
                conn, table, columns, where)
            label = f"{table}.{' + '.join(columns)}"
            if status != "ok":
                errors += 1
                print(f"[خطأ] {label}: {status} — لا حكم")
                continue
            if groups:
                blocked += 1
                print(f"[محظور] {label} ({scope}): "
                      f"{groups} مجموعة مكررة في {dup_rows} صفًا؛ "
                      f"البوابة: {gate}")
                for item in sample:
                    print(f"    {item[:-1]} × {item[-1]}")
            else:
                print(f"[جاهز] {label} ({scope}): لا تكرار؛ "
                      f"القيد ممكن بعد قرار النطاق")
        for table, prop in NOT_NUMBERING:
            print(f"[ليس ترقيمًا] {table}.{prop}: "
                  "لقطة تتكرر مشروعًا، لا قيد عليها أبدًا")
        print(f"الخلاصة: محظور بالتكرار {blocked}، "
              f"أخطاء {errors}، فحوص {len(CHECKS)}")
        if errors:
            return 1
        return 2 if blocked else 0
    finally:
        conn.close()


if __name__ == "__main__":
    sys.exit(main())
