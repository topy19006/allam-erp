#!/usr/bin/env python3
"""بوابة: ممنوع تحليل نص بثقافة الجهاز.

عيب «الإصلاح مش واصل» مش بيتحل شاشة شاشة — بيتحل لما الغلط يبقى مستحيل يتضاف.
التحليل بثقافة الجهاز (`DateOnly.TryParse` من غير ثقافة) هو أصل عيلة كاملة من
الأعطال: «٠١/٠١/٢٠٢٧» بيرجع false بهدوء، والحفظ مش بيحصل من غير رسالة.

الاستثناءات:
  * كل حاجة جوه `AllamErp.Shared/` مسموحة — دي مكان التطبيع المركزي.
  * سطر فيه `CultureInfo.InvariantCulture` (أو أي `CultureInfo.`) بيتحسب «مثبّت» مش مخالفة.
  * سطر فيه `// culture-ok: <السبب>` بيتحسب «استثناء صريح» — والسبب إجباري.

بيطبع دايماً: عدد الملفات المفحوصة، وعدد المواضع، وقايمة كل موضع بمساره وسطره.
"""

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# النطاق `src` بس بقصد: `tools/` فيها benches وأدوات قياس مش بتتشحن، وبوابة حمرا على شغل
# مش هيتصلح بتعلّم الناس تتجاهلها — والضجيج بقدر الصمت. الـ٨ اللي في `tools/` مسجّلين في التقرير.
SCAN_DIRS = ["src"]
ALLOWED_DIR = os.path.join("AllamErp.Shared", "")

PATTERNS = [
    r"\bDateOnly\.TryParse\(",
    r"\bDateTime\.TryParse\(",
    r"\bDateOnly\.Parse\(",
    r"\bDateTime\.Parse\(",
    r"\bint\.Parse\(",
    r"\blong\.Parse\(",
    r"\bdecimal\.Parse\(",
    r"\bdouble\.Parse\(",
    r"\bfloat\.Parse\(",
]
COMPILED = [re.compile(p) for p in PATTERNS]

# مثبّت = السطر بيمرّر ثقافة صريحة بأي شكل: CultureInfo.InvariantCulture، new CultureInfo("ar-EG")،
# أو متغير اسمه Culture (زي ReportBuilder).
PINNED = re.compile(r"CultureInfo\.|CultureInfo\(|,\s*Culture\s*\)|,\s*Culture\s*,")
EXEMPT = re.compile(r"//\s*culture-ok:\s*\S+")


def iter_cs_files():
    for base in SCAN_DIRS:
        for dirpath, _dirnames, filenames in os.walk(os.path.join(ROOT, base)):
            for name in sorted(filenames):
                if not name.endswith(".cs"):
                    continue
                path = os.path.join(dirpath, name)
                rel = os.path.relpath(path, ROOT)
                if ALLOWED_DIR in rel.replace(os.sep, "/"):
                    continue
                if "/obj/" in rel.replace(os.sep, "/") or "/bin/" in rel.replace(os.sep, "/"):
                    continue
                yield path, rel


def main() -> int:
    scanned = 0
    violations, pinned, exempt = [], [], []

    for path, rel in iter_cs_files():
        scanned += 1
        try:
            with open(path, encoding="utf-8") as handle:
                lines = handle.readlines()
        except OSError as error:
            print(f"تعذر قراءة {rel}: {error}", file=sys.stderr)
            continue

        for number, line in enumerate(lines, start=1):
            if not any(pattern.search(line) for pattern in COMPILED):
                continue

            entry = f"{rel}:{number}: {line.strip()}"
            if EXEMPT.search(line):
                exempt.append(entry)
            elif PINNED.search(line):
                pinned.append(entry)
            else:
                violations.append(entry)

    print(f"ملفات مفحوصة: {scanned}")
    print(f"مواضع تحليل بثقافة الجهاز (مخالفات): {len(violations)}")
    print(f"مواضع مثبّتة بثقافة صريحة: {len(pinned)}")
    print(f"استثناءات صريحة (culture-ok): {len(exempt)}")

    if violations:
        print("\nالمخالفات:")
        for entry in violations:
            print(f"  {entry}")

    if exempt:
        print("\nالاستثناءات:")
        for entry in exempt:
            print(f"  {entry}")

    return 1 if violations else 0


if __name__ == "__main__":
    sys.exit(main())
