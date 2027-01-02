#!/usr/bin/env python3
"""بوابة: ممنوع مقارنة القسم بنص مكتوب بالإيد بدل ثابت من `Departments`.

العيب اللي البوابة دي بتمنعه (اتلقط في `DashboardService` و`HomeInsightsService`):
`order.Department == "printing"` — والمفتاح الحقيقي في العقد هو `Departments.Silk = "silk"`،
فالمقارنة عمرها ما بتتحقق وأوامر السلك سكرين بتظهر «خياطة» في الشاشات.

القاعدة: أي مقارنة على عضو اسمه `Department` (أو `DepartmentOf`) بنص لازم تكون ضد ثابت
من `Departments`، مش نص مكتوب في مكان الاستخدام. التحويل من أي نص بييجي من الشاشة أو من
بيانات قديمة بيتم في `Departments.KeyFor` — مش بـ `==` على النص.

الاستثناء: سطر فيه تعليق `department-literal-ok` (للتحويلات المشروعة زي خرائط الأسماء القديمة).
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = Path(__file__).resolve().parent.parent

# مفاتيح وأسماء الأقسام في العقد (Operations.cs) — أي نص منهم في مقارنة = عيب.
DEPARTMENT_WORDS = {
    "sewing", "silk", "dtf", "sub", "general",
    "printing", "print", "sublimation", "silkscreen", "garment", "fabric",
    "خياطة", "خياطه", "سلك", "سلك سكرين", "طباعة", "الطباعة",
    "سبلميشن", "سبليميشن", "السبلميشن", "السبلميشن",
}

# `x.Department == "..."` · `"...".Equals(x.Department)` · `x.Department.Equals("...")`
PATTERNS = [
    re.compile(r"\.Department\b[^;\n]{0,40}?(?:==|!=)\s*\"(?P<lit>[^\"]*)\""),
    re.compile(r"\.Department\b[^;\n]{0,40}?\.Equals\(\s*\"(?P<lit>[^\"]*)\""),
    re.compile(r"\"(?P<lit>[^\"]*)\"\s*==\s*[A-Za-z_][\w.]*\.Department\b"),
]

SKIP_DIRS = {".git", "bin", "obj", "node_modules", "publish", "publish-single", "publish-snapshot"}
ALLOW_MARKER = "department-literal-ok"


# كود البرنامج والأدوات. الاختبارات مستثناة: تأكيداتها على البيانات اللي هي زرعتها بنفسها،
# ومش نداء على منطق الشاشات.
SCAN_ROOTS = ("src", "tools")


def source_files() -> list[Path]:
    files = []
    for root in SCAN_ROOTS:
        for path in (ROOT / root).rglob("*.cs"):
            if any(part in SKIP_DIRS for part in path.parts):
                continue
            files.append(path)
    return sorted(files)


def find_violations() -> list[tuple[Path, int, str, str]]:
    found = []
    for path in source_files():
        try:
            lines = path.read_text(encoding="utf-8").splitlines()
        except (UnicodeDecodeError, OSError):
            continue
        for number, line in enumerate(lines, start=1):
            if ALLOW_MARKER in line or line.lstrip().startswith("//"):
                continue
            for pattern in PATTERNS:
                for match in pattern.finditer(line):
                    literal = match.group("lit").strip().lower()
                    if literal in DEPARTMENT_WORDS:
                        found.append((path.relative_to(ROOT), number, line.strip(), literal))
    return found


def main() -> int:
    violations = find_violations()
    if not violations:
        print("OK: مفيش مقارنة قسم بنص مكتوب بالإيد — كلها بثوابت Departments.")
        return 0

    print(f"FAIL: {len(violations)} مقارنة قسم بنص مكتوب بالإيد:")
    for path, number, line, literal in violations:
        print(f"  {path}:{number}: «{literal}» — {line}")
    print()
    print("الإصلاح: استخدم Departments.Silk / Departments.Sewing / … أو Departments.KeyFor(text).")
    print(f"ولو التحويل مشروع فعلًا، اكتب {ALLOW_MARKER} على نفس السطر مع السبب.")
    return 1


if __name__ == "__main__":
    sys.exit(main())
