#!/usr/bin/env python3
"""خطة 4 — مهمتا 45/46: إعادة توليد ترحيلات Plan4 غير المنشورة.

يحوّل أعمدة decimal المعلنة decimal(p,s) في جداول Plan4*
وحدها إلى TEXT مع وجهي precision/scale (TEXT مضبوط في
SQLite؛ decimal(p,s) ألفته NUMERIC فيُخزن REAL)، ويضيف
الفهارس الفريدة الآمنة الثلاثة في ترحيل إنشائها، في ملفات
Up/Down والـDesigner والـSnapshot معًا حتى لا ينكسر
الـdiffer بين النماذج المتتالية. الترحيلات القديمة
المنشورة وأعمدتها الـ68 لا تُمس إطلاقًا.
تشغيله ثانية بلا أثر (idempotent) بعد اكتماله.
"""
import glob
import re
import sys

ROOT = "Migrations"
PLAN4 = sorted(
    f for f in glob.glob(f"{ROOT}/20261228*.cs")
)
UPS = [f for f in PLAN4 if ".Designer." not in f]
DESIGNERS = [f for f in PLAN4 if ".Designer." in f]
SNAPSHOT = f"{ROOT}/AppDbContextModelSnapshot.cs"


def read(path):
    with open(path, encoding="utf-8-sig") as fh:
        return fh.read()


def write(path, text):
    bom = ""
    with open(path, "rb") as fh:
        if fh.read(3) == b"\xef\xbb\xbf":
            bom = "\ufeff"
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(bom + text)


def fix_up(path):
    """decimal(p,s) -> TEXT + precision/scale في عمليات Up/Down."""
    txt = read(path)
    # table.Column<decimal>(type: "decimal(18, 2)", nullable: ..)
    txt, n1 = re.subn(
        r'(table\.Column<decimal>\(type: )"decimal\((\d+),\s*(\d+)\)"'
        r'(, nullable:)',
        r'\1"TEXT", precision: \2, scale: \3\4', txt)
    # Gl: precision/scale موجودان أصلًا
    txt, n2 = re.subn(
        r'(table\.Column<decimal>\(type: )"decimal\((\d+),\s*(\d+)\)"'
        r'(, precision:)',
        r'\1"TEXT"\4', txt)
    # AddColumn<decimal>(... type: "decimal(18, 2)", ...)
    txt, n3 = re.subn(
        r'(migrationBuilder\.AddColumn<decimal>\(\s*'
        r'name: "[^"]+",\s*table: "Plan4[^"]+",\s*type: )'
        r'"decimal\((\d+),\s*(\d+)\)"(,)',
        r'\1"TEXT",\n                precision: \2,'
        r'\n                scale: \3\4', txt)
    if n1 + n2 + n3:
        write(path, txt)
    return n1 + n2 + n3


def fix_designer(path):
    """داخل كتل كيانات Plan4* فقط: HasColumnType decimal -> TEXT."""
    txt = read(path)
    out, pos, changed = [], 0, 0
    for m in re.finditer(
            r'modelBuilder\.Entity\("([^"]+)", b =>\s*\{'
            r'(.*?)\n                \}\);', txt, re.S):
        body = m.group(2)
        table_m = re.search(r'b\.ToTable\("([^"]+)"', body)
        table = table_m.group(1) if table_m else ""
        out.append(txt[pos:m.start()])
        if table.startswith("Plan4"):
            # وجه دقة موجود (GL): النوع فقط
            body, n = re.subn(
                r'(\.HasPrecision\(\d+, \d+\)\n\s*'
                r'\.HasColumnType\()"decimal\(\d+,\s*\d+\)"(\))',
                r'\1"TEXT"\2', body)
            changed += n
            # بلا وجه دقة: أضفه قبل النوع بنفس الإزاحة
            def repl(mm):
                indent = mm.group(1)
                return (f"{indent}.HasPrecision({mm.group(2)}, "
                        f"{mm.group(3)})\n{indent}"
                        f'.HasColumnType("TEXT")')
            body, n = re.subn(
                r'^([ ]+)\.HasColumnType\("decimal\((\d+),'
                r'\s*(\d+)\)"\)', repl, body, flags=re.M)
            changed += n
        out.append(txt[m.start():m.start(2)] + body
                   + txt[m.end(2):m.end()])
        pos = m.end()
    out.append(txt[pos:])
    if changed:
        write(path, "".join(out))
    return changed


RES_INDEX_UP = """
            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersResolutions_Meeting_Number",
                table: "Plan4OwnersResolutions",
                columns: new[] { "MeetingId", "ResolutionNumber" },
                unique: true,
                filter: "ResolutionNumber > 0");
"""
RES_INDEX_DOWN = """            migrationBuilder.DropIndex(
                name: "UX_Plan4OwnersResolutions_Meeting_Number",
                table: "Plan4OwnersResolutions");

"""
FUND_INDEX_UP = """
            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundOpeningRecords_Root",
                table: "Plan4OwnersFundOpeningRecords",
                columns: new[] { "AssociationId", "FundKind" },
                unique: true,
                filter: "SupersedesRecordId IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersFundOpeningRecords_Supersedes",
                table: "Plan4OwnersFundOpeningRecords",
                column: "SupersedesRecordId",
                unique: true,
                filter: "SupersedesRecordId IS NOT NULL");
"""

RES_DESIGNER = """
                    b.HasIndex("MeetingId", "ResolutionNumber")
                        .IsUnique()
                        .HasFilter("ResolutionNumber > 0")
                        .HasDatabaseName("UX_Plan4OwnersResolutions_Meeting_Number");
"""
FUND_DESIGNER = """
                    b.HasIndex("AssociationId", "FundKind")
                        .IsUnique()
                        .HasFilter("SupersedesRecordId IS NULL")
                        .HasDatabaseName("UX_Plan4OwnersFundOpeningRecords_Root");

                    b.HasIndex("SupersedesRecordId")
                        .IsUnique()
                        .HasFilter("SupersedesRecordId IS NOT NULL")
                        .HasDatabaseName("UX_Plan4OwnersFundOpeningRecords_Supersedes");
"""


def insert_after(path, anchor, addition, marker):
    txt = read(path)
    if marker in txt:
        return 0
    assert anchor in txt, f"{path}: anchor missing"
    write(path, txt.replace(anchor, anchor + addition, 1))
    return 1


DECIMAL_COLS = [
    "AdvanceAppliedAmount", "AdvanceOriginalAmount",
    "AdvanceRefundedAmount", "ApprovalLimitAmount",
    "LateFeeCapAmount", "LateFeePercent", "FirstCallFraction",
    "SecondCallFraction", "RequiredFraction", "SharePercent",
    "VotingWeight", "OpeningBalance", "PlannedAmount",
    "AmountPerPeriod", "CorrectedAmount", "OriginalAmount",
    "EstimatedCost", "ActualCost", "TotalAmount", "Debit",
    "Credit", "Amount",
]
_CK_LEFT = re.compile(
    r"(?<!CAST\()\b(" + "|".join(DECIMAL_COLS) +
    r")\b(?=\s*(?:>=|<=|<>|>|<|=|\+|-))")
_CK_RIGHT = re.compile(
    r"(?<=[<>=+\-]\s)(?<!CAST\()\b(" +
    "|".join(DECIMAL_COLS) + r")\b(?!\s+IS\b)")


def fix_check_constraints(path):
    """CK على أعمدة TEXT: المقارنة النصية تكسر =0 و<= بين
    مبلغين؛ CAST AS NUMERIC كما في كيانات العمليات القائمة."""
    lines = read(path).split("\n")
    changed = 0
    for i, line in enumerate(lines):
        if 'CheckConstraint("CK_Plan4' in line:
            line, n = _CK_LEFT.subn(r"CAST(\1 AS NUMERIC)", line)
            line, m = _CK_RIGHT.subn(r"CAST(\1 AS NUMERIC)", line)
            lines[i] = line
            changed += n + m
    if changed:
        write(path, "\n".join(lines))
    return changed


COVERING_INDEXES = {
    "Plan4GlJournalLines":
        '\n                    b.HasIndex("AccountId", "Debit", "Credit")'
        '\n                        .HasDatabaseName('
        '"IX_Plan4GlJournalLines_Account_Debit_Credit");\n',
    "Transactions":
        '\n                    b.HasIndex("ClientId", "Type", "Amount")'
        '\n                        .HasDatabaseName('
        '"IX_Transactions_Client_Type_Amount");\n',
    "TreasuryTransactions":
        '\n                    b.HasIndex("RelatedAccountId", "Type", "Amount")'
        '\n                        .HasDatabaseName('
        '"IX_TreasuryTransactions_Account_Type_Amount");\n',
}


def rebuild_2812_designer():
    """Designer ‏2812 كان يحمل نموذج البوابة النهائي قبل
    إنشاء جداولها في 2813 فانكسر الـdiffer بينهما؛ يُبنى
    من هدف 2806 زائد فهارس 2812 المغطية الثلاثة فقط."""
    path = f"{ROOT}/20261228120000_AddCoveringAggregationIndexes.Designer.cs"
    if "Plan4Portal" not in read(path):
        return 0
    base = read(f"{ROOT}/20261228060000_"
                "AddOwnersPaymentReversalAndBoardLink.Designer.cs")
    base = base.replace(
        "20261228060000_AddOwnersPaymentReversalAndBoardLink",
        "20261228120000_AddCoveringAggregationIndexes")
    base = base.replace("partial class AddOwnersPaymentReversalAndBoardLink",
                        "partial class AddCoveringAggregationIndexes")
    for table, block in COVERING_INDEXES.items():
        # إدخال قبل ToTable داخل كتلة الكيان صاحب الجدول
        pattern = re.compile(
            r'(modelBuilder\.Entity\("[^"]+", b =>\s*\{.*?'
            r'\n)(                    b\.ToTable\("'
            + table + r'")', re.S)
        base, n = pattern.subn(
            lambda m: m.group(1) + block + "\n" + m.group(2),
            base, count=1)
        assert n == 1, table
    write(path, base)
    return 1


def main():
    total = 0
    print("2812 designer rebuilt", rebuild_2812_designer())
    for path in UPS + DESIGNERS + [SNAPSHOT]:
        n = fix_check_constraints(path)
        if n:
            print(path, "check casts", n)
    for path in UPS:
        n = fix_up(path)
        total += n
        print(path, "columns", n)
    for path in DESIGNERS + [SNAPSHOT]:
        n = fix_designer(path)
        total += n
        print(path, "designer columns", n)

    # فهرس رقم القرار: عموده أُضيف في 2805
    p2805 = f"{ROOT}/20261228050000_AddOwnersMinutesResolutionApprovalLimit.cs"
    txt = read(p2805)
    if "UX_Plan4OwnersResolutions_Meeting_Number" not in txt:
        up_end = txt.index("        }\n\n        /// <inheritdoc />\n"
                           "        protected override void Down")
        txt = txt[:up_end] + RES_INDEX_UP + txt[up_end:]
        down_start = txt.index("        {\n", txt.index("void Down")) + 10
        txt = txt[:down_start] + RES_INDEX_DOWN + txt[down_start:]
        write(p2805, txt)
        print(p2805, "resolution index up/down")

    # فهارس سلسلة افتتاحي الصندوق: الجدول أُنشئ في 2803
    # (Down يسقط الجدول كله فلا DropIndex منفصل)
    p2803 = f"{ROOT}/20261228030000_AddOwnersPeopleFundsFeePlans.cs"
    anchor = ('                name: "IX_Plan4OwnersFundOpeningRecords_Fund_Date",\n'
              '                table: "Plan4OwnersFundOpeningRecords",\n'
              '                columns: new[] { "AssociationId", "FundKind", "OpeningDate" });\n')
    print(p2803, "fund indexes",
          insert_after(p2803, anchor, FUND_INDEX_UP,
                       "UX_Plan4OwnersFundOpeningRecords_Root"))

    res_anchor = ('                    b.HasIndex("MeetingId", "Status")\n'
                  '                        .HasDatabaseName("IX_Plan4OwnersResolutions_Meeting_Status");\n')
    fund_anchor = ('                    b.HasIndex("AssociationId", "FundKind", "OpeningDate")\n'
                   '                        .HasDatabaseName("IX_Plan4OwnersFundOpeningRecords_Fund_Date");\n')
    for path in DESIGNERS + [SNAPSHOT]:
        stamp = path.split("/")[-1][:14]
        if stamp >= "20261228050000" or path == SNAPSHOT:
            print(path, "res designer",
                  insert_after(path, res_anchor, RES_DESIGNER,
                               "UX_Plan4OwnersResolutions_Meeting_Number"))
        if stamp >= "20261228030000" or path == SNAPSHOT:
            print(path, "fund designer",
                  insert_after(path, fund_anchor, FUND_DESIGNER,
                               "UX_Plan4OwnersFundOpeningRecords_Root"))
    print("total column fixes", total)
    return 0


if __name__ == "__main__":
    sys.exit(main())
