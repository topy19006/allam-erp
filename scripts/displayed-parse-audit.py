#!/usr/bin/env python3
"""بوابة تحليل نص معروض: رقم بيتعرض بفواصل ألفية وبيتحلل بـTryParse عادي ⇒ صفر.

العطل اللي بتمسكه: القيمة بتتعرض `1,200` (أو `١٬٢٠٠`)، والتحليل بـ`int.TryParse`
بيفشل ويرجّع **صفر** — فالورقة بتقول «تم التسليم: 0» والرقم الحقيقي ١٢٠٠.

الحل الموجود في المشروع: `ArabicInput.TryNumber` — بيطبّع الأرقام العربية، ويشيل
الفاصلة الألفية والمسافات وحروف العزل، ويفهم السالب بين قوسين. البوابة بتتأكد إن
أي تحليل لنص **جاي من الشاشة** بيمرّ منه.

القواعد:
  A. `TryParse(...)` والوسيط فيه `.Text` / `.Content` / `.Label` **من غير** NumberStyles ⇒ خطأ.
  B. `TryParse` على نتيجة `ToString("N0"/"N2"/"#,##…")` ⇒ خطأ.
  C. `TryParse` على وسيط اسمه text/label/display/caption من غير NumberStyles ⇒ تحذير.

الاستخدام:
    python scripts/displayed-parse-audit.py             # تقرير، exit 1 لو فيه خطأ
    python scripts/displayed-parse-audit.py --selftest
"""
from __future__ import annotations

import pathlib
import re
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "src"

PARSE = re.compile(r'\b(int|decimal|double|long|float|short|byte)\.TryParse\s*\(')
UI_SOURCE = re.compile(r'\.(Text|Content|Label|Caption)\b')
FORMATTED = re.compile(r'ToString\s*\(\s*"(N\d|#,##|0,0)')
UI_PARAM = re.compile(r'^\s*[A-Za-z_][A-Za-z0-9_]*\s*$')
UI_NAMES = {"text", "label", "display", "caption", "shown", "printed"}


def call_args(text: str, start: int) -> str:
    """نص الوسائط من أول قوس لآخر قوس متوازن."""
    depth, i = 0, start
    while i < len(text):
        if text[i] == "(":
            depth += 1
        elif text[i] == ")":
            depth -= 1
            if depth == 0:
                return text[start + 1:i]
        i += 1
    return ""


def scan():
    errors, warnings = [], []
    for path in sorted(SRC.rglob("*.cs")):
        if "/obj/" in path.as_posix() or "/bin/" in path.as_posix():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        if "TryParse" not in text:
            continue
        for match in PARSE.finditer(text):
            args = call_args(text, match.end() - 1)
            if not args or "out " not in args:
                continue
            line = text.count("\n", 0, match.start()) + 1
            where = f"{path.relative_to(ROOT).as_posix()}:{line}"
            first = args.split(",")[0].strip()
            explicit_culture = "NumberStyles" in args or "InvariantCulture" in args
            if UI_SOURCE.search(first):
                if explicit_culture:
                    continue
                errors.append(f"{where}: {match.group(1)}.TryParse على {first} من غير NumberStyles — "
                              f"«1,200» هيرجع صفر؛ استخدم ArabicInput.TryNumber")
            elif FORMATTED.search(first):
                errors.append(f"{where}: {match.group(1)}.TryParse على نص متنسّق بفواصل ({first}) — "
                              f"الفاصلة بتوقّع التحليل؛ استخدم ArabicInput.TryNumber")
            elif UI_PARAM.match(first) and first.lower() in UI_NAMES and not explicit_culture:
                warnings.append(f"{where}: {match.group(1)}.TryParse على «{first}» — لو ده نص معروض، "
                                f"ArabicInput.TryNumber")
    return errors, warnings


SELFTEST = [
    ("ui-text-plain", 'var ok = int.TryParse(box.Text, out var n);', 1),
    ("ui-text-with-styles", 'var ok = int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n);', 0),
    ("formatted-string", 'var ok = decimal.TryParse(row.Amount.ToString("N2"), out var v);', 1),
    ("plain-var", 'var ok = int.TryParse(parts[2], out var year);', 0),
    ("arabic-helper", 'var ok = ArabicInput.TryNumber(row.Amount, out var v);', 0),
]


def selftest():
    failures = 0
    for name, code, expected in SELFTEST:
        errors, _warnings = scan_text(code, "Selftest.cs")
        ok = len(errors) == expected
        failures += 0 if ok else 1
        print(f"  [{'ok' if ok else 'FAIL'}] {name}: expected {expected}, got {len(errors)}")
    real_errors, real_warnings = scan()
    print(f"main: {len(real_errors)} خطأ · {len(real_warnings)} تحذير")
    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


def scan_text(text: str, name: str):
    errors, warnings = [], []
    for match in PARSE.finditer(text):
        args = call_args(text, match.end() - 1)
        if not args or "out " not in args:
            continue
        first = args.split(",")[0].strip()
        explicit = "NumberStyles" in args or "InvariantCulture" in args
        if UI_SOURCE.search(first) and not explicit:
            errors.append(f"{name}: {first}")
        elif FORMATTED.search(first):
            errors.append(f"{name}: {first}")
        elif UI_PARAM.match(first) and first.lower() in UI_NAMES and not explicit:
            warnings.append(f"{name}: {first}")
    return errors, warnings


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    errors, warnings = scan()
    print(f"displayed-parse: {len(errors)} خطأ · {len(warnings)} تحذير")
    for entry in errors:
        print(f"  [error] {entry}")
    for entry in warnings:
        print(f"  [warn] {entry}")
    sys.exit(1 if errors else 0)
