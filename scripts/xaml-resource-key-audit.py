#!/usr/bin/env python3
"""بوابة مفاتيح موارد XAML: كل مفتاح مستخدم لازم يكون معرّف.

العطل اللي بتمسكه: مفتاح مكتوب غلط أو مفتاح اتشال من الديكشنري.

  {StaticResource X}   مفتاح مش موجود → XamlParseException وقت فتح الشاشة
                        («Cannot find resource named 'Percent'» — شاشتين وقعوا كده)
  {DynamicResource X}  مفتاح مش موجود → WPF مابيرميش استثناء، بيسيب الخاصية **فاضية**،
                        فالعيب بيعدّي كل التيستات وبيبان بصريًا بس.
                        الحالة الحقيقية: ReportsView.xaml شارة «PDF» كانت
                        Background="{DynamicResource DarkCardMidBrush}" والمفتاح ده
                        مش معرّف في أي ديكشنري — فالستايل PillBase حاطط خلفية،
                        والـBinding المحلي شالها بـnull، والشارة طلعت بلا خلفية.

المفتاح بيتحسب معرّف لو موجود في:
  * أي ملف .xaml تحت src (x:Key) — الديكشنريات كلها بتتحمّل في نفس نطاق التطبيق،
  * أو كود بيسجّل مورد بالاسم: Resources["X"] = … / Resources.Add("X", …).

مفاتيح النظام (SystemColors / SystemFonts / ComponentResourceKey) ومساحات الماركب
({…}) بتتخطى — مش بتتعرّف في ملفاتنا.

الاستثناءات المقبولة تتكتب في scripts/xaml-resource-key-baseline.txt:
    المفتاح | الملف | السبب
وبتتطبع في التقرير كـ«مسموح» عشان تفضل ظاهرة.

الاستخدام (من جذر الريبو):
    python scripts/xaml-resource-key-audit.py             # تقرير، exit 1 لو فيه مفتاح مجهول
    python scripts/xaml-resource-key-audit.py --selftest  # يثبت إن البوابة بتفشل على العطل وبتعدّي على السليم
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
BASELINE = ROOT / "scripts" / "xaml-resource-key-baseline.txt"

KEY_DEF = re.compile(r'x:Key="([^"]+)"')
CODE_KEY = re.compile(r'Resources\[\s*"([^"]+)"\s*\]|Resources\.Add\(\s*"([^"]+)"')
USE = re.compile(r"\{(StaticResource|DynamicResource)\s+([^}]+?)\s*\}")
XML_COMMENT = re.compile(r"<!--.*?-->", re.S)
SYSTEM_PREFIXES = ("SystemColors.", "SystemFonts.", "SystemParameters.")


def load_baseline():
    allowed = set()
    if not BASELINE.exists():
        return allowed
    for line in BASELINE.read_text(encoding="utf-8", errors="replace").splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        allowed.add(line.split("|")[0].strip())
    return allowed


def defined_keys(xaml_files, cs_files):
    keys = set()
    for path in xaml_files:
        keys |= set(KEY_DEF.findall(path.read_text(encoding="utf-8", errors="replace")))
    for path in cs_files:
        text = path.read_text(encoding="utf-8", errors="replace")
        if "Resources[" not in text and "Resources.Add(" not in text:
            continue
        for a, b in CODE_KEY.findall(text):
            keys.add(a or b)
    return keys


def usages(xaml_files):
    found = []
    for path in xaml_files:
        text = path.read_text(encoding="utf-8", errors="replace")
        if "StaticResource" not in text and "DynamicResource" not in text:
            continue
        body = XML_COMMENT.sub(lambda m: "\n" * m.group(0).count("\n"), text)
        for i, line in enumerate(body.splitlines(), 1):
            for match in USE.finditer(line):
                kind, key = match.group(1), match.group(2).strip()
                if key.startswith("{") or key in ("", "x:Null"):
                    continue
                if key.startswith(SYSTEM_PREFIXES):
                    continue
                found.append((kind, key, path, i))
    return found


def scan():
    xaml_files = sorted(SRC.rglob("*.xaml"))
    cs_files = sorted(p for p in SRC.rglob("*.cs") if "/obj/" not in p.as_posix())
    keys = defined_keys(xaml_files, cs_files)
    allowed = load_baseline()
    problems, excused = [], []
    for kind, key, path, line in usages(xaml_files):
        rel = path.relative_to(ROOT).as_posix()
        if key in keys:
            continue
        entry = f"{rel}:{line} {{{kind} {key}}}"
        (excused if key in allowed else problems).append(entry)
    print(f"xaml files: {len(xaml_files)}   defined keys: {len(keys)}   "
          f"problems: {len(problems)}   allowed: {len(excused)}")
    for entry in excused:
        print(f"  [allowed] {entry}")
    for entry in problems:
        print(f"  [undefined-key] {entry}")
    return problems


SELFTEST_CASES = [
    # (الاسم, ملفات xaml كـ(dict), المتوقع: عدد المخالفات)
    ("static-defined", {"A.xaml": '<Style x:Key="Pill"/>', "B.xaml": '<Border Style="{StaticResource Pill}"/>'}, 0),
    ("dynamic-defined", {"A.xaml": '<Brush x:Key="Card"/>', "B.xaml": '<Border Background="{DynamicResource Card}"/>'}, 0),
    ("static-missing", {"B.xaml": '<Border Style="{StaticResource Missing}"/>'}, 1),
    ("dynamic-missing", {"B.xaml": '<Border Background="{DynamicResource DarkCardMidBrush}"/>'}, 1),
    ("system-key", {"B.xaml": '<Border Background="{DynamicResource {x:Static SystemColors.ControlBrush}}"/>'}, 0),
    ("markup-key", {"B.xaml": '<Border Background="{DynamicResource {x:Static local:Tokens.Card}}"/>'}, 0),
    ("commented-out", {"B.xaml": '<!-- <Border Style="{StaticResource Missing}"/> -->'}, 0),
    ("key-with-typo-case", {"A.xaml": '<Style x:Key="pill"/>', "B.xaml": '<Border Style="{StaticResource Pill}"/>'}, 1),
]


def selftest():
    import tempfile

    failures = 0
    for name, files, expected in SELFTEST_CASES:
        with tempfile.TemporaryDirectory() as folder:
            base = pathlib.Path(folder)
            xaml = []
            for filename, content in files.items():
                path = base / filename
                path.write_text(content, encoding="utf-8")
                xaml.append(path)
            keys = defined_keys(xaml, [])
            got = sum(1 for _, key, _, _ in usages(xaml) if key not in keys)
        status = "ok" if got == expected else "FAIL"
        failures += 0 if got == expected else 1
        print(f"  [{status}] {name}: expected {expected}, got {got}")

    real = scan()
    if real:
        failures += 1
        print(f"  [FAIL] الشجرة نفسها فيها {len(real)} مفتاح مجهول — البوابة كانت هتفشّل الـCI")
    else:
        print("  [ok] الشجرة الحقيقية: 0 مفاتيح مجهولة")
    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    sys.exit(1 if scan() else 0)
