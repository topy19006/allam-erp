#!/usr/bin/env python3
"""حارس الـusing: أي نوع من الـBCL مستخدم في `tools/**` من غير الـnamespace بتاعه.

السبب: مشاريع `tools/*` **بره الـsln**، فبناء الحل مش بيلمسها. الكود بيعدي محليًا
وبيقع في الـCI (`error CS0103: The name 'CultureInfo' does not exist` — #1225).
الملف ده مش كومپايلر: بيمسك الفئة اللي بتتكرر (نوع BCL مستخدم والنطاق مش مستورد)،
عشان الغلطة تبان قبل الدفع مش بعده.

الأنواع المغطاة هي اللي مش بتجيلها implicit usings في WPF/WinExe:
  CultureInfo → System.Globalization · Process/Stopwatch/Debug → System.Diagnostics
  Regex → System.Text.RegularExpressions · JsonSerializer → System.Text.Json
  StringBuilder → System.Text · Marshal → System.Runtime.InteropServices

الاستخدام: python scripts/tools-using-guard.py   (exit 1 لو فيه مخالفة)
"""
from __future__ import annotations

import pathlib
import re
import sys

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS = ROOT / "tools"

MAP = {
    "CultureInfo": "System.Globalization",
    "Process": "System.Diagnostics",
    "Stopwatch": "System.Diagnostics",
    "Debug": "System.Diagnostics",
    "Regex": "System.Text.RegularExpressions",
    "JsonSerializer": "System.Text.Json",
    "StringBuilder": "System.Text",
    "Marshal": "System.Runtime.InteropServices",
}


def usings(text: str) -> set[str]:
    text = text.lstrip("\ufeff")  # BOM قبل أول using كان بيخليها مش متقراة
    found = set()
    for m in re.finditer(r'^\s*using\s+(?:static\s+)?([A-Za-z0-9_.]+)\s*;', text, re.M):
        found.add(m.group(1))
    # using جوه ملف تاني (global using) بيتغطى بالـcsproj، فبنعتبره موجود لو الاسم في أي using
    return found


def aliased(text: str, name: str) -> bool:
    return re.search(rf'^\s*using\s+{name}\s*=', text.lstrip("\ufeff"), re.M) is not None


def check() -> int:
    if not TOOLS.is_dir():
        print(f"  [missing] مفيش مجلد أدوات: {TOOLS}")
        return 1
    violations = []
    files = sorted(TOOLS.rglob("*.cs"))
    for path in files:
        text = path.read_text(encoding="utf-8", errors="replace")
        have = usings(text)
        for name, ns in MAP.items():
            if ns in have or aliased(text, name):
                continue
            # الاستخدام: Name. أو new Name( — مع تجاهل التعليقات والسطور اللي فيها نطاق كامل
            for m in re.finditer(rf'(?<![A-Za-z0-9_.])(?:new\s+)?{name}\s*[.(]', text):
                line_start = text.rfind("\n", 0, m.start()) + 1
                line = text[line_start:text.find("\n", m.start()) if "\n" in text[m.start():] else len(text)]
                if line.strip().startswith("//") or line.strip().startswith("*"):
                    continue
                if re.search(rf'{ns}\.{name}', line):
                    continue
                lineno = text.count("\n", 0, m.start()) + 1
                violations.append((path.relative_to(ROOT), lineno, name, ns))
                break
    if violations:
        print(f"مخالفات: {len(violations)}")
        for path, lineno, name, ns in violations:
            print(f"  {path}:{lineno}: {name} مستخدم من غير using {ns};")
        return 1
    print(f"tools using guard: clean ({len(files)} ملف)")
    return 0


if __name__ == "__main__":
    sys.exit(check())
