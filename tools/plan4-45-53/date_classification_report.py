#!/usr/bin/env python3
"""خطة 4 مهمة 46: تقرير تصنيف أعمدة التاريخ من لقطة النموذج.

يقرأ Migrations/AppDbContextModelSnapshot.cs وسجل
Services/Plan4/Gl/DateColumnClassification.cs ويصنّف كل
عمود تاريخ: DateOnly تقويمي، DateTime بلاحقة Utc لحظة
UTC، وباقي DateTime من السجل الصريح بدلالته وكاتبيه.
أي عمود بلا تصنيف (Ambiguous) أو مدخل سجل بلا عمود
(stale) يفشل السكربت برقم خروج غير صفري ويُذكر في
التقرير — لا يمر صامتًا. التقرير يُكتب إلى
docs/PLAN4-46-DATE-CLASSIFICATION-REPORT.md.

لا يمس قاعدة بيانات ولا قيمة؛ قراءة ملفات الشجرة فقط.
"""
import pathlib
import re
import sys
from collections import Counter

ROOT = pathlib.Path(__file__).resolve().parents[2]
SNAPSHOT = ROOT / "Migrations" / "AppDbContextModelSnapshot.cs"
REGISTRY = ROOT / "Services" / "Plan4" / "Gl" / "DateColumnClassification.cs"
REPORT = ROOT / "docs" / "PLAN4-46-DATE-CLASSIFICATION-REPORT.md"

KIND_AR = {
    "CalendarDate": "تقويمي (الهدف DateOnly/date بعد فحص أجزاء وقت على نسخة)",
    "CalendarDateOnly": "تقويمي DateOnly أصلًا (الهدف date)",
    "InstantUtc": "لحظة UTC (الهدف timestamptz)",
    "InstantLocal": "لحظة محلية Now (الهدف timestamptz بتحويل Africa/Cairo معلن)",
    "InstantMixedWriters": "لحظة مختلطة الكاتبين Now/UtcNow (لا تحويل قبل فحص قيم كل جدول)",
    "InstantUnknownWriter": "لحظة بلا كاتب مثبت (فحص قيم قبل أي تحويل)",
    "UserEnteredDateOrTime": "إدخال مستخدم تاريخ/وقت (يُحسم بفحص أجزاء الوقت)",
    "TimeOfDayNoWriter": "وقت يوم بلا كاتب مثبت (قرار قبل الترحيل)",
    "TextDate": "تاريخ نصي حر (ترحيل نصوص مفحوص بقرار)",
    "AmbiguousDateTime": "غامض بلا تصنيف — مانع",
}


def parse_snapshot(text):
    """[(table, property, clr_type)] لكل خاصية في اللقطة."""
    starts = [m.start() for m in re.finditer(r'modelBuilder\.Entity\("', text)]
    rows = []
    for i, st in enumerate(starts):
        en = starts[i + 1] if i + 1 < len(starts) else len(text)
        body = text[st:en]
        table_m = re.search(r'b\.ToTable\("([^"]+)"', body)
        if not table_m:
            continue
        table = table_m.group(1)
        for m in re.finditer(
                r'b\.Property<([^>]+)>\("([^"]+)"\)', body):
            rows.append((table, m.group(2), m.group(1)))
    return rows


def parse_registry(text):
    """{(table, property): (kind, basis)} من سجل التصنيف."""
    entries = {}
    pattern = re.compile(
        r'new\("([^"]+)",\s*"([^"]+)",\s*'
        r'DatePropertyKind\.(\w+),\s*"([^"]*)"\)', re.S)
    for m in pattern.finditer(text):
        key = (m.group(1), m.group(2))
        assert key not in entries, f"مدخل مكرر في السجل: {key}"
        entries[key] = (m.group(3), m.group(4))
    return entries


def classify(rows, registry):
    classified = []  # (table, property, clr, kind, basis)
    seen_registry = set()
    for table, prop, clr in rows:
        base = clr.rstrip("?")
        if base == "DateOnly":
            classified.append((table, prop, clr,
                               "CalendarDateOnly", ""))
        elif base == "DateTime":
            if prop.endswith("Utc"):
                classified.append((table, prop, clr,
                                   "InstantUtc", "لاحقة Utc"))
            elif (table, prop) in registry:
                kind, basis = registry[(table, prop)]
                seen_registry.add((table, prop))
                classified.append((table, prop, clr, kind, basis))
            else:
                classified.append((table, prop, clr,
                                   "AmbiguousDateTime", ""))
        elif base == "TimeSpan":
            if (table, prop) in registry:
                kind, basis = registry[(table, prop)]
                seen_registry.add((table, prop))
                classified.append((table, prop, clr, kind, basis))
            else:
                classified.append((table, prop, clr,
                                   "AmbiguousDateTime", ""))
    # مدخل نصي التاريخ: خاصيته string في اللقطة.
    for (table, prop), (kind, basis) in registry.items():
        if (table, prop) in seen_registry:
            continue
        if any(t == table and p == prop for t, p, _ in rows):
            classified.append((table, prop, "string", kind, basis))
            seen_registry.add((table, prop))
    stale = sorted(set(registry) - seen_registry)
    return classified, stale


def main():
    rows = parse_snapshot(SNAPSHOT.read_text(encoding="utf-8-sig"))
    registry = parse_registry(REGISTRY.read_text(encoding="utf-8-sig"))
    classified, stale = classify(rows, registry)
    counts = Counter(c[3] for c in classified)
    ambiguous = [c for c in classified if c[3] == "AmbiguousDateTime"]
    tables = len({t for t, _, _ in rows})

    lines = [
        "# خطة 4 — مهمة 46: تقرير تصنيف أعمدة التاريخ",
        "",
        "مولّد آليًا بـ`tools/plan4-45-53/"
        "date_classification_report.py` من لقطة النموذج "
        "وسجل `DateColumnClassification` — لا يُحرَّر يدويًا؛ "
        "أعد توليده بعد أي تغيير نموذج. التصنيف قرار "
        "ترحيل موثق لكل عمود، لا يغيّر تخزينًا ولا قيمة.",
        "",
        f"- جداول في اللقطة: **{tables}**",
        f"- أعمدة تاريخ مصنّفة: **{len(classified)}**",
        f"- غامض بلا تصنيف: **{len(ambiguous)}**",
        f"- مداخل سجل بلا عمود (stale): **{len(stale)}**",
        "",
        "| التصنيف | العدد | الهدف عند PostgreSQL |",
        "|---|---:|---|",
    ]
    for kind in KIND_AR:
        if counts.get(kind):
            lines.append(
                f"| {kind} | {counts[kind]} | {KIND_AR[kind]} |")
    lines += ["", "## الأعمدة غير المنتهية بـUtc (من السجل الصريح)", ""]
    for kind in KIND_AR:
        group = [c for c in classified
                 if c[3] == kind and c[4] and c[3] != "InstantUtc"]
        if not group:
            continue
        lines += [f"### {kind} — {len(group)}", "",
                  "| الجدول | العمود | النوع | الأساس |",
                  "|---|---|---|---|"]
        for table, prop, clr, _, basis in sorted(group):
            lines.append(f"| {table} | {prop} | {clr} | {basis} |")
        lines.append("")
    if ambiguous:
        lines += ["## ⚠️ غامض بلا تصنيف (مانع)", ""]
        lines += [f"- {t}.{p} ({clr})" for t, p, clr, _, _ in ambiguous]
        lines.append("")
    if stale:
        lines += ["## ⚠️ مداخل سجل بلا عمود في اللقطة", ""]
        lines += [f"- {t}.{p}" for t, p in stale]
        lines.append("")
    lines += [
        "## بوابات التحويل الفعلي (لا تُنفَّذ من هذا التقرير)",
        "",
        "- التقويمي: فحص أجزاء وقت غير صفرية على نسخة قبل "
        "التحويل إلى date/DateOnly — جزء وقت حقيقي يعني "
        "يوم حركة قد يتغير.",
        "- المحلي/المختلط/المجهول: حسم كل جدول بفحص قيمه "
        "وتحويل Africa/Cairo المعلن قبل timestamptz.",
        "- النصي ووقت اليوم: قرار وترحيل مفحوص، لا تحويل "
        "تلقائي.",
        "",
    ]
    REPORT.write_text("\n".join(lines), encoding="utf-8")
    print(f"tables={tables} classified={len(classified)} "
          f"ambiguous={len(ambiguous)} stale={len(stale)}")
    print("counts:", dict(sorted(counts.items())))
    print("report:", REPORT.relative_to(ROOT))
    return 1 if ambiguous or stale else 0


if __name__ == "__main__":
    sys.exit(main())
