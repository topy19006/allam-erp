#!/usr/bin/env python3
# ⚠️ مهم: البوابة دي **متقاعدة** من ٣٠ ديسمبر ٢٠٢٦.
#
# اتكتبت وقت ما SQLite كان بيخزّن decimal كنص، وكانت ساعتها صح. بعد #400 الأعمدة العشرية
# بقت عدد صحيح ×١٠^٤ (المحوّل في ModelConventions.DecimalScaleConverter)، فالمقارنة
# والترتيب على العمود بقوا صحيحين — إثبات السلوك ده في اختبارات #443 على قاعدة SQLite حقيقية.
# الحماية الحقيقية دلوقتي في scripts/decimal-sql-audit.py (#440) اللي بيمسك الخطر الفعلي:
# ضرب/قسمة بين عمودين عشريين جوه SQL.
#
# السكربت سايبناه للتقرير والمراجعة بس، ومش بيتشغّل في الـCI. متستخدمهوش كبوابة.
"""مسح مقارنات decimal في استعلامات EF (متقاعدة — شوف التعليق فوق).

(الوصف الأصلي وقت ما كانت شغالة: SQLite بيخزّن decimal كنص، فأي مقارنة (> < >= <=) أو OrderBy على عمود مبلغ/كمية
بتقارن نص بنص: «٩٠٠» أكبر من «١٠٠٠»، و«٥» أكبر من «١٠».) السكربت ده بيدوّر على
المواضع المشبوهة في كل المشروع ويطلع قايمة للمراجعة.

الاستخدام:
    python scripts/decimal-text-audit.py            # تقرير
    python scripts/decimal-text-audit.py --ci       # يفشل لو لقى مواضع في القايمة المثبتة
"""
import os
import re
import sys

# على ويندوز الكونسول بيبقى cp1252، فالطباعة العربية بتكسر السكربت في CI
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src")

# أعمدة المبالغ والكميات: أي خاصية decimal في الـentities
ENTITY_DIR = os.path.join(SRC, "AllamErp.Domain", "Entities")
DECIMAL_PROPERTY = re.compile(r"public\s+decimal\??\s+(\w+)\s*\{")

# بنمسك أي معرّف قبل المقارنة وبعدين نشوفه في مجموعة أعمدة الـdecimal — أسرع بكتير من
# بديل ضخم لكل عمود.
COMPARISON = re.compile(r"\b(\w+)\b\s*(>=|<=|>|<)")
ORDER_BY = re.compile(r"OrderBy(?:Descending)?\s*\(\s*\w+\s*=>\s*\w+\.(\w+)\b")


def decimal_properties():
    props = set()
    for name in sorted(os.listdir(ENTITY_DIR)):
        if not name.endswith(".cs"):
            continue
        with open(os.path.join(ENTITY_DIR, name), encoding="utf-8") as handle:
            for match in DECIMAL_PROPERTY.finditer(handle.read()):
                props.add(match.group(1))
    return props


def rel(path):
    """المسار دائمًا بـ/ — وإلا خط الأساس اللي اتكتب على لينكس مش بيطابق ويندوز في CI."""
    return os.path.relpath(path, ROOT).replace("\\", "/")


def key(path, line):
    normalized = " ".join(line.split()).replace("\\", "/")
    return f"{rel(path)}::{normalized}"


def scan(props):
    findings = []
    for base, _, files in os.walk(SRC):
        for name in files:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(base, name)
            with open(path, encoding="utf-8") as handle:
                lines = handle.readlines()
            for number, line in enumerate(lines, 1):
                stripped = line.strip()
                if stripped.startswith("//") or stripped.startswith("///"):
                    continue
                hit = COMPARISON.search(line)
                ordered = ORDER_BY.search(line)
                if (hit and hit.group(1) in props) or (ordered and ordered.group(1) in props):
                    findings.append((rel(path), number, stripped[:160]))
    return findings


def statement(lines, index):
    start = index
    while start > 0 and ";" not in lines[start - 1]:
        start -= 1
    end = index
    while end < len(lines) - 1 and ";" not in lines[end]:
        end += 1
    return "".join(lines[start:end + 1])


def query_findings(props):
    """المواضع اللي جوّه استعلام EF فعلًا — دي اللي SQLite بيقارن فيها نص بنص."""
    hits = []
    for base, _, files in os.walk(SRC):
        for name in files:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(base, name)
            with open(path, encoding="utf-8") as handle:
                lines = handle.readlines()
            for index, line in enumerate(lines):
                stripped = line.strip()
                if stripped.startswith("//") or stripped.startswith("///"):
                    continue
                match = COMPARISON.search(line)
                ordered = ORDER_BY.search(line)
                if not ((match and match.group(1) in props) or (ordered and ordered.group(1) in props)):
                    continue
                # المقارنة على فرق (Total - Paid > 0) هي الإصلاح نفسه — مش موضع خطر.
                prefix = line[:match.start()] if match else ""
                if " - " in prefix:
                    continue
                block = statement(lines, index)
                if not ("_db." in block or "IQueryable" in block or "FromSql" in block):
                    continue
                if not (".Where(" in block or ".OrderBy" in block or "FromSql" in block):
                    continue
                hits.append((rel(path), stripped))
    return hits


BASELINE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "decimal-text-baseline.txt")


def main():
    props = decimal_properties()
    findings = scan(props)
    queries = query_findings(props)
    print(f"أعمدة decimal في الـentities: {len(props)}")
    print(f"مواضع فيها مقارنة/ترتيب على عمود decimal: {len(findings)}")
    print(f"منها جوّه استعلامات EF: {len(queries)}")
    for path, line in queries:
        print(f"  {path}  {line[:150]}")

    if "--update-baseline" in sys.argv:
        with open(BASELINE, "w", encoding="utf-8") as handle:
            for entry in sorted(set(key(p, l) for p, l in queries)):
                handle.write(entry + "\n")
        print(f"اتكتب خط أساس بـ{len(set(key(p, l) for p, l in queries))} موضع.")
        return 0

    if "--ci" in sys.argv:
        known = set()
        if os.path.exists(BASELINE):
            with open(BASELINE, encoding="utf-8") as handle:
                known = {line.strip() for line in handle if line.strip()}
        new = [f for f in queries if key(*f) not in known]
        if new:
            print(f"\n{len(new)} مقارنة جديدة على عمود decimal جوّه استعلام — استخدم الفرق (Total - Paid > 0) مش المقارنة المباشرة:")
            for path, line in new:
                print(f"  {path}  {line[:150]}")
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
