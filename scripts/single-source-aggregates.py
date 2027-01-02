#!/usr/bin/env python3
"""بوابة «التجميع من مصدر واحد»: رقم واحد في تقرير = حساب واحد، مش `Sum` مكتوب في مكانه.

العطل اللي بتمسكه: نفس الرقم (أعمار الديون، إجمالي الفاتورة، التحصيل) بيتحسب في أكتر من
ملف — فيطلع رقمين لنفس السؤال، وواحد يتصلح والتاني يفضل. الحالة اللي حصلت: أعمار الديون
كانت ٤ تنفيذات بـ٣ تعريفات (شاشة · تقرير · كارت مورد · كارت عميل).

البوابة **تفشل على الجديد بس**: ٣٤٥ تجميع موجود في ٣٢ ملف تقارير ومستندات — توحيدهم كلهم
تغيير ضخم في تقارير شغالة، فالمخزون مسجّل في baseline **بسبب مكتوب لكل سطر**، وأي تجميع
جديد في مسار تقرير بيفشل لحد ما يتكتب في دالة مشتركة أو يتسجل بسبب.

سطر الـbaseline:   الملف | التجميع | السبب
  * «التجميع» هو كود الـSum بعد تحويل المسافات لمسافة واحدة — مستقر لو السطر اتنقل،
    وبيتغيّر لو الحساب نفسه اتغيّر (وساعتها لازم مراجعة).
  * «السبب» إلزامي: فلوس (اسم الحقل) / كمية (اسم الحقل) / نسبة / عرض.
  * سطر من غير سبب = البوابة بترفض تشتغل (مش بتعدّيه).

الاستخدام (من جذر الريبو):
    python scripts/single-source-aggregates.py             # تقرير، exit 1 على أي تجميع جديد
    python scripts/single-source-aggregates.py --selftest   # يثبت الأحمر والأخضر
    python scripts/single-source-aggregates.py --write-baseline
    python scripts/single-source-aggregates.py --list       # سرد المخزون
"""
from __future__ import annotations

import pathlib
import re
import sys
from collections import Counter

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "src"
BASELINE = ROOT / "scripts" / "single-source-aggregates-baseline.txt"

# ملفات التقارير والمستندات: الأرقام اللي بتوصل للمستخدم في ورقة أو تصدير.
REPORT_NAME = ("Report", "Document", "Paper", "Export", "Statement")
AGGREGATE = re.compile(r"\.(Sum|Average|Aggregate|SumAsync|AverageAsync)\s*\(")
SKIP = ("/obj/", "/bin/")

MONEY = re.compile(
    r"(amount|price|cost|total|vat|tax|net\b|gross|debit|credit|balance|value|paid|due|revenue|"
    r"profit|discount|salary|wage|fee|cash|collected|remaining|subtotal|expense|loan|cheque|payment|"
    r"sales|purchases|purchased|consumed|closing|opening|receivable|payable|undocumented|base|"
    r"output|input|0m\b|Moneys?\b|actual|estimated|current|d30|d60|d90|over\b)",
    re.I)
QUANTITY = re.compile(r"(qty|quantity|metre|meter|gram|kg\b|piece|count\b|length|width|height|hours|minutes|days|imported|skipped|rejected|read\b|area|cm2|good|defect|orders|lateorders)", re.I)
PERCENT = re.compile(r"(pct|percent|rate|ratio)", re.I)


# تجميعات نوعها مش في اسم الحقل — النوع مقروء من السطر اللي فوقه في الملف نفسه.
OVERRIDES = {
    "src/AllamErp.Application/Services/AccountingSectionService.Reports.cs|.SumAsync(cancellationToken)":
        "فلوس (مجموع أعمدة المبالغ في الاستعلام)",
    "src/AllamErp.Application/Services/FinancialStatementsService.cs|.SumAsync(cancellationToken)":
        "فلوس (مجموع أرصدة الحسابات)",
    "src/AllamErp.Application/Services/ReportsAnalyticsService.cs|.Sum()":
        "فلوس (مجموع قايمة مبالغ جاهزة)",
    "src/AllamErp.Application/Services/ReportsAnalyticsService.cs|.Sum(r => r.First)":
        "فلوس (العمود الأول في زوج مبالغ)",
    "src/AllamErp.Application/Services/ReportsAnalyticsService.cs|.Sum(r => r.Second)":
        "فلوس (العمود الثاني في زوج مبالغ)",
    "src/AllamErp.Infrastructure/Reporting/ReportBuilder.cs|.SumAsync(ct)":
        "فلوس (مجموع عمود مبلغ في الاستعلام)",
    "src/AllamErp.Infrastructure/Reporting/ReportExporter.cs|.Sum()":
        "عرض (عرض أعمدة التقرير، مش مبلغ)",
}


def reason_for(snippet: str, rel: str = "") -> str:
    """سبب مقبول للسطر — من نوع الحقل اللي بيتجمع، مش من اسم الملف."""
    key = f"{rel}|{snippet}"
    if key in OVERRIDES:
        return OVERRIDES[key]
    if PERCENT.search(snippet):
        return "نسبة"
    match = MONEY.search(snippet)
    if match:
        return f"فلوس ({match.group(1)})"
    if re.search(r"\.Sum\(\)", snippet) or re.search(r"\.Average\(\)", snippet):
        return ""  # تجميع على مجموعة أرقام جاهزة — النوع من المتغير اللي قبله، مش من الاسم
    match = QUANTITY.search(snippet)
    if match:
        return f"كمية ({match.group(1)})"
    return ""  # مش عارف ⇒ ممنوع يتسجل، والبوابة بتفشل عليه


def snippet_at(text: str, start: int) -> str:
    """كود التجميع كامل بأقواسه — من `.Sum(` لحد القوس اللي بيقفله."""
    open_at = text.find("(", start)
    depth = 0
    i = open_at
    while i < len(text):
        if text[i] == "(":
            depth += 1
        elif text[i] == ")":
            depth -= 1
            if depth == 0:
                i += 1
                break
        i += 1
    return " ".join(text[start:i].split())


def is_comment(text: str, start: int) -> bool:
    line_start = text.rfind("\n", 0, start) + 1
    return text[line_start:start].lstrip().startswith("//")


def scan():
    found = []
    for path in sorted(SRC.rglob("*.cs")):
        posix = path.as_posix()
        if any(part in posix for part in SKIP):
            continue
        if not any(name in path.name for name in REPORT_NAME):
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        if ".Sum(" not in text and ".Average(" not in text and ".Aggregate(" not in text:
            continue
        rel = path.relative_to(ROOT).as_posix()
        for match in AGGREGATE.finditer(text):
            if is_comment(text, match.start()):
                continue
            found.append((rel, snippet_at(text, match.start())))
    return found


def load_baseline():
    entries = {}
    if not BASELINE.exists():
        return entries
    for number, line in enumerate(BASELINE.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        parts = [part.strip() for part in line.split("|")]
        if len(parts) < 3 or not parts[2]:
            print(f"  [baseline-invalid] سطر {number}: مفيش سبب — البوابة مش بتعدّي استثناء بلا سبب")
            entries[("", f"__invalid_{number}")] = ""
            continue
        entries[(parts[0], parts[1])] = entries.get((parts[0], parts[1]), 0) + 1
    return entries


def report():
    found = scan()
    baseline = load_baseline()
    invalid = any(key[1].startswith("__invalid_") for key in baseline)
    seen = Counter()
    new = []
    for rel, snippet in found:
        key = (rel, snippet)
        seen[key] += 1
        # العدد مهم: نسخة زيادة من نفس التجميع في نفس الملف = عيب جديد برضه.
        if seen[key] > baseline.get(key, 0):
            new.append((rel, snippet))
    baselined = sum(baseline.values()) - (1 if invalid else 0)
    print(f"aggregations: {len(found)}   baseline: {baselined}   new: {len(new)}")
    for rel, snippet in new:
        print(f"  [new-aggregate] {rel}: {snippet[:110]}")
    return 1 if (new or invalid) else 0


def write_baseline():
    rows, unknown = [], []
    for rel, snippet in scan():
        reason = reason_for(snippet, rel)
        if not reason:
            unknown.append((rel, snippet))
            continue
        rows.append(f"{rel} | {snippet} | {reason}")
    rows = sorted(rows)
    header = [
        "# مخزون التجميعات في ملفات التقارير والمستندات — الملف | التجميع | السبب",
        "# السبب إلزامي: فلوس (اسم الحقل) / كمية (اسم الحقل) / نسبة. سطر بلا سبب = البوابة بتفشل.",
        "# ده مخزون بيتقلّ: التجميع اللي بيتحول لدالة مشتركة بيتشال سطره. متضيفش سطر عشان تتخطى بوابة.",
        "",
    ]
    BASELINE.write_text("\n".join(header + rows) + "\n", encoding="utf-8")
    print(f"baseline: {len(rows)} entries   unknown (لازم تتحل مش تتسجل): {len(unknown)}")
    for rel, snippet in unknown[:20]:
        print(f"  [unknown] {rel}: {snippet[:100]}")
    return 0


SELFTEST = [
    # (نص الملف, المتوقع: عدد التجميعات)
    ("var t = rows.Sum(r => r.Amount);", 1),
    ("var t = rows.Sum(r => r.Qty);", 1),
    ("// var t = rows.Sum(r => r.Amount);", 0),
    ("var t = rows.Where(r => r.Active).ToList();", 0),
    ("var t = rows.Sum(r => r.Amount) + rows.Average(r => r.Price);", 2),
    ("var t = rows.Sum(r => r.Price * r.Qty);", 1),
]


def selftest():
    failures = 0
    for index, (text, expected) in enumerate(SELFTEST, 1):
        got = len([m for m in AGGREGATE.finditer(text) if not is_comment(text, m.start())])
        status = "ok" if got == expected else "FAIL"
        failures += 0 if got == expected else 1
        print(f"  [{status}] fixture{index}: expected {expected}, got {got}")
    # السبب: كل تصنيف لازم يطلع سبب، والمجهول لازم يطلع فاضي (عشان البوابة تفشل عليه).
    for snippet, expect_reason in [
        ("Sum(r => r.Amount)", "فلوس (Amount)"),
        ("Sum(r => r.Qty)", "كمية (Qty)"),
        ("Sum(r => r.SharePct)", "نسبة"),
        ("Sum(r => r.Zzz)", ""),
    ]:
        got = reason_for(snippet, "")
        status = "ok" if got == expect_reason else "FAIL"
        failures += 0 if got == expect_reason else 1
        print(f"  [{status}] reason {snippet}: expected {expect_reason!r}, got {got!r}")

    real = report()
    if real:
        failures += 1
        print("  [FAIL] الشجرة فيها تجميع جديد أو سطر baseline بلا سبب")
    else:
        print("  [ok] الشجرة الحقيقية: صفر تجميع جديد")
    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    if "--write-baseline" in sys.argv:
        sys.exit(write_baseline())
    if "--list" in sys.argv:
        for rel, snippet in scan():
            print(f"{rel}: {snippet[:120]}")
        sys.exit(0)
    sys.exit(report())
