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

# العنصر اللي شايل المفتاح + نوعه: <Style x:Key=…> · <local:MoneyTextConverter x:Key=…>
# بنقرا المفتاح الأول وبعدين نرجع لعنصر الفتح اللي قبله — ريجيكس واحد بيعبر السطور
# كان بيرجع لورا لحد ما يخلص الملف (بطء قاتل على XAML كبير).
KEY_DEF = re.compile(r'x:Key="([^"]+)"')
OPEN_TAG = re.compile(r'<([A-Za-z0-9_.:]+)')
MERGE = re.compile(r'<ResourceDictionary\s+Source="([^"]+)"')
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


def key_category(element: str) -> str:
    """نوع المورد من العنصر اللي شايله — مش من اسم المفتاح.

    `Style` مقابل `Converter` مقابل `Brush` مقابل `DataTemplate` مش بيتحوّلوا لبعض،
    والمفتاح الواحد مش ممكن يبقى اتنين منهم في نفس الوقت.
    """
    local = element.split(":")[-1]
    if local == "Style":
        return "Style"
    if local in ("ControlTemplate", "DataTemplate", "HierarchicalDataTemplate"):
        return local
    for suffix, category in (("Brush", "Brush"), ("Converter", "Converter"), ("Effect", "Effect"),
                             ("Storyboard", "Storyboard"), ("Animation", "Animation")):
        if local.endswith(suffix):
            return category
    return local


def scope_depth(text: str, offset: int) -> int:
    """عمق ResourceDictionary عند الموضع ده — عشان نعرف المفتاح في نطاق متداخل ولا لأ."""
    before = text[:offset]
    opens = before.count("<ResourceDictionary")
    closes = before.count("</ResourceDictionary>")
    return max(1, opens - closes)


def defined_keys(xaml_files, cs_files):
    """اسم المفتاح → [(النوع، الملف، السطر، العمق)].

    قايمة مش `set`: التعريفين بنفس الاسم كانوا بيتحوّلوا لمفتاح واحد والتاني بيختفي
    بصمت — وده اللي خلّى `MoneyText` (Style + Converter) يعدّي البوابة والبرنامج مايفتحش.
    """
    definitions = {}
    for path in xaml_files:
        text = path.read_text(encoding="utf-8", errors="replace")
        for match in KEY_DEF.finditer(text):
            key = match.group(1)
            # أقرب عنصر فتح قبل المفتاح (في نافذة محدودة) = نوع المورد
            window = text[max(0, match.start() - 600):match.start()]
            tags = list(OPEN_TAG.finditer(window))
            element = tags[-1].group(1) if tags else "?"
            line = text.count("\n", 0, match.start()) + 1
            definitions.setdefault(key, []).append(
                (key_category(element), path, line, scope_depth(text, match.start())))
    for path in cs_files:
        text = path.read_text(encoding="utf-8", errors="replace")
        if "Resources[" not in text and "Resources.Add(" not in text:
            continue
        for a, b in CODE_KEY.findall(text):
            key = a or b
            definitions.setdefault(key, []).append(("Code", path, 0, 1))
    return definitions


def live_dictionaries(xaml_files):
    """الملفات اللي بتتحمّل فعلًا من App.xaml عبر MergedDictionaries.

    ملفات زي `Theme/MotionOff.xaml` بتعرّف نفس مفاتيح `Motion.xaml` بقيم تانية عن قصد —
    وهي **مش مدمجة**، فمقارنتها كانت هتفشّل البوابة على كود سليم.
    """
    by_path = {path.resolve(): path for path in xaml_files}
    root = ROOT / "src" / "AllamErp.Wpf" / "App.xaml"
    live, queue = set(), [root.resolve()] if root.exists() else []
    while queue:
        current = queue.pop()
        if current in live or current not in by_path:
            continue
        live.add(current)
        text = by_path[current].read_text(encoding="utf-8", errors="replace")
        for source in MERGE.findall(text):
            target = (current.parent / source.replace("\\", "/")).resolve()
            if target in by_path:
                queue.append(target)
    return live


def conflicts(definitions, root, live=None):
    """نفس الاسم أكتر من مرة: نوعين مختلفين في ديكشنريات محمّلة = فشل · تكرار بنفس النوع = تحذير.

    مقارنة الملفات غير المحمّلة (بدائل الثيم) مش بتتعمل — دي مش تعارض.
    """
    problems, warnings = [], []
    if live is None:
        live = live_dictionaries(sorted(root.joinpath("src").rglob("*.xaml")))
    for key, defs in sorted(definitions.items()):
        if len(defs) < 2:
            continue
        live_defs = [d for d in defs if d[1].resolve() in live]
        if len(live_defs) < 2:
            continue
        places = ", ".join(
            f"{path.relative_to(root).as_posix() if path.is_relative_to(root) else path.name}:{line} ({category})"
            for category, path, line, _ in live_defs)
        categories = {category for category, _, _, _ in live_defs}
        if len(categories) > 1:
            problems.append(f"{key} — نفس الاسم بنوعين مختلفين في ديكشنريات محمّلة: {places}")
            continue
        # نطاق متداخل جوه نفس الملف = فشل (التعريف الداخلي بيغطي الخارجي بصمت)
        by_file = {}
        for _, path, _, depth in live_defs:
            by_file.setdefault(path, set()).add(depth)
        if any(len(depths) > 1 for depths in by_file.values()):
            problems.append(f"{key} — نفس الاسم في نطاق متداخل جوه نفس الملف: {places}")
        else:
            warnings.append(f"{key} — معرّف مرتين بنفس النوع ({places})")
    return problems, warnings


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
    definitions = defined_keys(xaml_files, cs_files)
    allowed = load_baseline()
    problems, excused = [], []
    for kind, key, path, line in usages(xaml_files):
        rel = path.relative_to(ROOT).as_posix()
        if key in definitions:
            continue
        entry = f"{rel}:{line} {{{kind} {key}}}"
        (excused if key in allowed else problems).append(entry)
    clashing, duplicated = conflicts(definitions, ROOT)
    print(f"xaml files: {len(xaml_files)}   defined keys: {len(definitions)}   "
          f"problems: {len(problems)}   conflicts: {len(clashing)}   duplicates: {len(duplicated)}   "
          f"allowed: {len(excused)}")
    for entry in excused:
        print(f"  [allowed] {entry}")
    for entry in problems:
        print(f"  [undefined-key] {entry}")
    for entry in clashing:
        print(f"  [key-conflict] {entry}")
    for entry in duplicated:
        print(f"  [key-duplicate] {entry}")
    return problems + clashing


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
    # تعريفين بنفس الاسم: البوابة القديمة كانت بتبلّع التاني في `set`
    ("same-name-style-and-converter", {
        "A.xaml": '<ResourceDictionary><Style x:Key="MoneyText"/></ResourceDictionary>',
        "B.xaml": '<ResourceDictionary><local:MoneyTextConverter x:Key="MoneyText"/></ResourceDictionary>',
        "C.xaml": '<Border Style="{StaticResource MoneyText}"/>'}, 1),
    ("same-name-brush-twice", {
        "A.xaml": '<ResourceDictionary><SolidColorBrush x:Key="Card"/></ResourceDictionary>',
        "B.xaml": '<ResourceDictionary><SolidColorBrush x:Key="Card"/></ResourceDictionary>',
        "C.xaml": '<Border Background="{DynamicResource Card}"/>'}, 0),
    ("same-name-nested-scope", {
        "A.xaml": '<ResourceDictionary><Style x:Key="Pill"/><ResourceDictionary><Style x:Key="Pill"/></ResourceDictionary></ResourceDictionary>',
        "B.xaml": '<Border Style="{StaticResource Pill}"/>'}, 1),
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
            definitions = defined_keys(xaml, [])
            got = (sum(1 for _, key, _, _ in usages(xaml) if key not in definitions)
                   + len(conflicts(definitions, base, live={path.resolve() for path in xaml})[0]))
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
