#!/usr/bin/env python3
"""Arabic number-format lint for the C# code and the XAML.

Any number formatted without an explicit culture takes the machine's culture.
On the user's Windows (ar-EG) that prints Arabic-Indic digits (١٢٣٫٤٥) while the
screens and the PDFs are designed around Latin digits (123.45) — so the same
invoice looks different on every machine, and the CI runner (en-US) hides it.

In XAML the culture is the element's `Language`, not the program's — a binding
`StringFormat={}{0:N2}` ignores the culture pinned in App.xaml and prints
1234.5, so every money cell has to go through the MoneyText converter instead
(issue #947 converted 21 of them by hand).

Shapes flagged:

  ERROR  interp-format     $"…{x:N2}…"  /  $"…{x:N0}…"  inside string interpolation
  ERROR  tostring-culture  x.ToString("N2") without a culture argument
  ERROR  xaml-stringformat StringFormat / ContentStringFormat / HeaderStringFormat /
                           LabelStringFormat carrying a numeric, currency, percent
                           or date format spec ({0:N2}, {0:C}, {0:P0}, {0:#,##0},
                           {0:dd/MM/yyyy}) in any .xaml file

The fix is always the same: .ToString("N2", CultureInfo.InvariantCulture) in C#,
the MoneyText / MoneyText0 / ZoomText converter in XAML.

Run from the repository root:
    python scripts/arabic-format-audit.py            # report, exit 1 on problems
    python scripts/arabic-format-audit.py --selftest # prove the rules themselves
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

# XAML: التنسيق في XAML بيتبع Language بتاع العنصر مش الكولتور المثبّت في App.xaml،
# فأي StringFormat رقمي بيرجّع الرقم بكولتور الجهاز. الأسماء الأربعة كلها بتعمل نفس الحاجة
# (StringFormat على Binding، وContentStringFormat/HeaderStringFormat على العناصر والكولمنز).
XAML_ATTRS = ("StringFormat", "ContentStringFormat", "HeaderStringFormat", "LabelStringFormat")
XAML_SPEC = re.compile(
    r"\{\s*\d+\s*:\s*(?:N\d*|F\d*|C\d*|P\d*|D\d+|E\d*|G\d*|0\.0+|#,##0|#\.0+|dd/MM|yyyy|MM/|hh:)")
XML_COMMENT = re.compile(r"<!--.*?-->", re.S)

SKIP = ("/obj/", "/bin/", "/Migrations/")


def scan_csharp(rel, text):
    """قواعد الـC#: interpolation وToString من غير كولتور."""
    errors = []
    for i, line in enumerate(text.splitlines(), 1):
        if line.lstrip().startswith("//"):
            continue
        for m in INTERP.finditer(line):
            errors.append(("interp-format", f"{rel}:{i}: {{{m.group(1)}:{m.group(2)}}}"))
        if TOSTRING.search(line):
            errors.append(("tostring-culture", f"{rel}:{i}: {line.strip()[:90]}"))
    return errors


def scan_xaml(rel, text):
    """قاعدة الـXAML: أي StringFormat رقمي/نقدي/نسبة/تاريخ — الحل محوّل مش صيغة."""
    errors = []
    body = XML_COMMENT.sub(lambda m: "\n" * m.group(0).count("\n"), text)
    for i, line in enumerate(body.splitlines(), 1):
        if not any(name + "=" in line for name in XAML_ATTRS):
            continue
        m = XAML_SPEC.search(line)
        if not m:
            continue
        errors.append(("xaml-stringformat", f"{rel}:{i}: {line.strip()[:110]}"))
    return errors


def scan_tree():
    errors = []
    files = sorted(p for r in roots if r.exists() for p in r.rglob("*.cs"))
    xaml_files = sorted(p for r in roots if r.exists() for p in r.rglob("*.xaml"))
    skipped_dir = skipped_big = skipped_filter = read = xaml_read = 0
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
        errors.extend(scan_csharp(path, text))
    for path in xaml_files:
        if any(part in path.as_posix() for part in SKIP):
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        if not any(name + "=" in text for name in XAML_ATTRS):
            continue
        xaml_read += 1
        errors.extend(scan_xaml(path, text))
    print(f"files: {len(files)}   read: {read}   skipped: dir={skipped_dir} big={skipped_big} "
          f"no-marker={skipped_filter}   xaml: {len(xaml_files)} (with StringFormat: {xaml_read})   "
          f"problems: {len(errors)}")
    return errors


SELFTEST_CS = [
    # (نص, المتوقع: عدد المخالفات)
    ('var s = $"المبلغ {amount:N2} ج.م";', 1),
    ('var s = $"الكمية {qty:N0}";', 1),
    ('var s = amount.ToString("N2");', 1),
    ('var s = amount.ToString("0.00");', 1),
    ('var s = amount.ToString("N2", CultureInfo.InvariantCulture);', 0),
    ('var s = $"المبلغ {amount.ToString("N2", CultureInfo.InvariantCulture)} ج.م";', 0),
    ('var s = $"التاريخ {day:dd/MM/yyyy}";', 0),
    ('// var s = $"المبلغ {amount:N2}";', 0),
    ('var s = $"{path}";', 0),
    ('var s = row.Amount.ToString("C", CultureInfo.InvariantCulture);', 0),
]

SELFTEST_XAML = [
    ('<TextBlock Text="{Binding Amount, StringFormat={}{0:N2}}" />', 1),
    ('<TextBlock Text="{Binding Amount, StringFormat=\'{}{0:C2}\'}" />', 1),
    ('<TextBlock Text="{Binding Ratio, StringFormat={}{0:P0}}" />', 1),
    ('<DataGridTextColumn Header="المبلغ" ContentStringFormat="{}{0:#,##0.00}" />', 1),
    ('<TextBlock Text="{Binding Date, StringFormat={}{0:dd/MM/yyyy}}" />', 1),
    ('<TextBlock Text="{Binding Amount, StringFormat=\'المبلغ {0}\'}" />', 0),
    ('<TextBlock Text="{Binding Amount, Converter={StaticResource MoneyText}}" />', 0),
    ('<!-- <TextBlock Text="{Binding Amount, StringFormat={}{0:N2}}" /> -->', 0),
    ('<TextBlock Text="{Binding Count, StringFormat=سطور: {0}}" />', 0),
    ('<TextBlock Text="{Binding Name}" />', 0),
]


def selftest():
    failures = 0
    for index, (text, expected) in enumerate(SELFTEST_CS, 1):
        got = len(scan_csharp(f"cs{index}.cs", text))
        status = "ok" if got == expected else "FAIL"
        failures += 0 if got == expected else 1
        print(f"  [{status}] cs{index}: expected {expected}, got {got} — {text[:70]}")
    for index, (text, expected) in enumerate(SELFTEST_XAML, 1):
        got = len(scan_xaml(f"x{index}.xaml", text))
        status = "ok" if got == expected else "FAIL"
        failures += 0 if got == expected else 1
        print(f"  [{status}] xaml{index}: expected {expected}, got {got} — {text[:70]}")
    # والمهم: الشجرة الحقيقية نضيفة، وإلا البوابة بتصرخ على كود سليم.
    real = scan_tree()
    if real:
        failures += 1
        print(f"  [FAIL] الشجرة نفسها فيها {len(real)} مخالفة — البوابة كانت هتفشّل الـCI")
        for code, message in real[:20]:
            print(f"         [{code}] {message}")
    else:
        print("  [ok] الشجرة الحقيقية: 0 مخالفات")
    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    problems = scan_tree()
    for code, message in problems:
        print(f"  [{code}] {message}")
    sys.exit(1 if problems else 0)
