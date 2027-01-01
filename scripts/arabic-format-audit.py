#!/usr/bin/env python3
"""Arabic number-format lint for the C# code.

Any number formatted without an explicit culture takes the machine's culture.
On the user's Windows (ar-EG) that prints Arabic-Indic digits (١٢٣٫٤٥) while the
screens and the PDFs are designed around Latin digits (123.45) — so the same
invoice looks different on every machine, and the CI runner (en-US) hides it.

Two shapes are flagged:

  ERROR  interp-format   $"…{x:N2}…"  /  $"…{x:N0}…"  inside string interpolation
  ERROR  tostring-culture  x.ToString("N2") without a culture argument

The fix is always the same: .ToString("N2", CultureInfo.InvariantCulture).

Run from the repository root:  python scripts/arabic-format-audit.py
Exit code 1 when it finds something, so CI blocks the regression.
"""
import pathlib
import re
import sys

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

# كل مجلد فيه كود بيتحوّل ضمن الحل (AllamErp.sln): src ومعه tools (الأدوات مشاريع في الحل وبتتبني)،
# وinstaller (بيتبني في installer-verify) — عشان أي رقم بيتنسّق جوه أداة مايفلتش من البوابة.
roots = [pathlib.Path(p) for p in ("src", "tools", "installer")]
if not roots[0].exists():
    print("run me from the repository root")
    sys.exit(2)

# {expr:N0} — but not {expr.ToString("N0", ...)} which is already explicit.
INTERP = re.compile(r"\{([^{}\":]+?):(N[0-9]|F[0-9])\}")
TOSTRING = re.compile(r'\.ToString\("(N[0-9]|F[0-9]|0\.0+|#,##0[^"]*)"\)')

# XAML: StringFormat رقمي بيتنسّق بثقافة الـbinding (Language) مش بثقافة البرنامج،
# فممكن يطلع بشكل مختلف عن نفس الرقم في الـViewModel — وبيتغيّر كله لو حد ظبط Language.
# الشكل في XAML ممكن يبقى بدون علامات تنصيص: StringFormat={}{0:N2}
XAML_NUMERIC = re.compile(r'''StringFormat=(?:"|')?[^"'>]*?\{[0-9]+:(?:N|F|0\.)''')

errors = []

SKIP = ("/obj/", "/bin/", "/Migrations/")

files = sorted(p for r in roots if r.exists() for p in r.rglob("*.cs"))
skipped_dir = 0
skipped_big = 0
skipped_filter = 0
read = 0
for path in files:
    posix = path.as_posix()
    if any(part in posix for part in SKIP):
        skipped_dir += 1
        continue  # مولّد آليًا، مالوش دخل بواجهة المستخدم
    if path.stat().st_size > 400_000:
        skipped_big += 1
        continue
    text = path.read_text(encoding="utf-8", errors="replace")
    # فلتر سريع: الملف اللي مافيهوش أي علامة تنسيق رقمي (interpolation ":N" أو ".ToString(\"N…\")")
    # مالوش لازمة نمسحه سطر سطر. الفلتر القديم كان بيدوّر على ":N" بس، فكان بيعدّي أي ملف
    # فيه ToString("N0") من غير interpolation — ٣٠ موضع في ١٢ ملف كانوا بيفلتوا من البوابة.
    if ":N" not in text and '.ToString("' not in text:
        skipped_filter += 1
        continue
    read += 1
    rel = path
    for i, line in enumerate(text.splitlines(), 1):
        if line.lstrip().startswith("//"):
            continue
        for m in INTERP.finditer(line):
            errors.append(("interp-format", f"{rel}:{i}: {{{m.group(1)}:{m.group(2)}}}"))
        if TOSTRING.search(line):
            errors.append(("tostring-culture", f"{rel}:{i}: {line.strip()[:90]}"))

# XAML: نفس القاعدة — أي StringFormat رقمي في الـbinding بيتنسّق بثقافة تانية.
xaml_files = sorted(p for r in roots if r.exists() for p in r.rglob("*.xaml"))
xaml_read = 0
for path in xaml_files:
    text = path.read_text(encoding="utf-8", errors="replace")
    if "StringFormat" not in text:
        continue
    xaml_read += 1
    for i, line in enumerate(text.splitlines(), 1):
        if line.lstrip().startswith("<!--"):
            continue
        for _ in XAML_NUMERIC.finditer(line):
            errors.append(("xaml-stringformat", f"{path}:{i}: {line.strip()[:90]}"))

print(f"files: {len(files)}   read: {read}   skipped: dir={skipped_dir} big={skipped_big} "
      f"no-marker={skipped_filter}   problems: {len(errors)}")
print(f"xaml: {len(xaml_files)}   read: {xaml_read}   (أي StringFormat رقمي = مشكلة)")
for code, message in errors:
    print(f"  [{code}] {message}")

sys.exit(1 if errors else 0)
