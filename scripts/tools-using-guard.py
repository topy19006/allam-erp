#!/usr/bin/env python3
"""حارس الـusing: نوع من الـBCL مستخدم في `tools/**` من غير الـnamespace بتاعه.

السبب: مشاريع `tools/*` **بره الـsln**، فبناء الحل مش بيلمسها. الكود بيعدي محليًا
وبيقع في الـCI (`error CS0103: The name 'CultureInfo' does not exist` — #1225).

**حدود الحارس — متقراهاش أكتر من كده:** بيمسك **استخدام نوع من غير الـusing بتاعه**
بس. مش كومپايلر، ومش بيمسك باقي أخطاء الكومپايل (نوع غلط، توقيع مختلف، عضو مش موجود).
يعني الفئة دي بقت بتتلقط في ثواني بدل ران كامل — مش «كل أخطاء الأدوات اتقفلت».

الخريطة **مش من الذاكرة**: كل مشروع بيتقرا من الـcsproj بتاعه
(`ImplicitUsings` + بنود `<Using Include="..."/>`). ولو SDK بقى بيضيف نطاق من الخريطة
لـimplicit usings، الحارس بيفشل ويقول إن الخريطة قديمة — عشان ما يبقاش فيه نوع
«متغطي» وهو مش متغطي.
**مراجعة الخريطة:** مع كل ترقية لـTargetFramework أو تغيير في `ImplicitUsings`.

الاستخدام: python scripts/tools-using-guard.py   (exit 1 لو فيه مخالفة)
"""
from __future__ import annotations

import pathlib
import re
import sys
import xml.etree.ElementTree as ET

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS = ROOT / "tools"

# النوع → النطاق. الأنواع دي **مش** ضمن implicit usings لأي SDK معروف؛
# الحارس بيتأكد من ده لكل مشروع بدل ما يفترضه.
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

# implicit usings لأي SDK حديث (Microsoft.NET.Sdk وما يشتق منه).
IMPLICIT_SET = {
    "System", "System.Collections.Generic", "System.IO", "System.Linq",
    "System.Net.Http", "System.Threading", "System.Threading.Tasks",
}


def project_usings(csproj: pathlib.Path) -> tuple[set[str], bool]:
    """(النطاقات المتاحة لكل ملف في المشروع, هل implicit مفعّل)."""
    namespaces: set[str] = set()
    implicit = False
    try:
        tree = ET.parse(csproj)
    except Exception:
        return namespaces, implicit
    for node in tree.iter():
        tag = node.tag.split("}")[-1]
        if tag == "ImplicitUsings" and (node.text or "").strip().lower() in ("enable", "true"):
            implicit = True
        if tag == "Using" and node.get("Include"):
            namespaces.add(node.get("Include").strip())
    if implicit:
        namespaces |= IMPLICIT_SET
    return namespaces, implicit


def file_usings(text: str) -> set[str]:
    text = text.lstrip("\ufeff")  # BOM قبل أول using كان بيخليها مش متقراة
    return set(re.findall(r'^\s*using\s+(?:static\s+)?([A-Za-z0-9_.]+)\s*;', text, re.M))


def aliased(text: str, name: str) -> bool:
    return re.search(rf'^\s*using\s+{name}\s*=', text.lstrip("\ufeff"), re.M) is not None


def check() -> int:
    if not TOOLS.is_dir():
        print(f"  [missing] مفيش مجلد أدوات: {TOOLS}")
        return 1

    projects = {p.parent: p for p in TOOLS.rglob("*.csproj")}
    ctx = {parent: project_usings(p) for parent, p in projects.items()}

    stale = []
    for parent, (namespaces, implicit) in ctx.items():
        if not implicit:
            continue
        for name, ns in MAP.items():
            if ns in namespaces:
                stale.append((projects[parent].relative_to(ROOT), name, ns))
    if stale:
        print("خريطة الحارس قديمة — SDK بقى بيضيف النطاقات دي ضمن implicit usings:")
        for csproj, name, ns in stale:
            print(f"  {csproj}: {name} ({ns}) بقى متاح من غير using — شيله من MAP")
        return 1

    violations = []
    files = sorted(TOOLS.rglob("*.cs"))
    for path in files:
        parent = next((d for d in path.parents if d in ctx), None)
        project_ns = ctx[parent][0] if parent else set()
        text = path.read_text(encoding="utf-8", errors="replace")
        have = file_usings(text) | project_ns
        for name, ns in MAP.items():
            if ns in have or aliased(text, name):
                continue
            for m in re.finditer(rf'(?<![A-Za-z0-9_.])(?:new\s+)?{name}\s*[.(]', text):
                start = text.rfind("\n", 0, m.start()) + 1
                end = text.find("\n", m.start())
                line = text[start:end if end != -1 else len(text)]
                stripped = line.strip()
                if stripped.startswith("//") or stripped.startswith("*"):
                    continue
                if re.search(rf'{ns}\.{name}', line):
                    continue
                violations.append((path.relative_to(ROOT), text.count("\n", 0, m.start()) + 1, name, ns))
                break

    if violations:
        print(f"مخالفات: {len(violations)}")
        for path, lineno, name, ns in violations:
            print(f"  {path}:{lineno}: {name} مستخدم من غير `using {ns};`")
        return 1
    print(f"tools using guard: clean ({len(files)} ملف في {len(projects)} مشروع)")
    return 0


if __name__ == "__main__":
    sys.exit(check())
