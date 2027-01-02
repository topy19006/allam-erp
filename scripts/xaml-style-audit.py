import re, sys, pathlib

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

root = pathlib.Path("src")
# key → TargetType → [(ملف، سطر)]: مش `set`، لأن set بيبلع التعريف التاني بصمت —
# مفتاح بنوعين مختلفين كان بيعدّي كأنه بيخدم الاتنين.
styles = {}
conflicts = []
for p in root.rglob("*.xaml"):
    try:
        text = p.read_text(encoding="utf-8")
    except Exception:
        continue
    for m in re.finditer(r'<Style\b([^>]*)>', text):
        attrs = m.group(1)
        key = re.search(r'x:Key="([^"]+)"', attrs)
        target = re.search(r'TargetType="(?:\{x:Type\s+)?([A-Za-z0-9_.:]+)\}?"', attrs)
        if key and target:
            line = text[:m.start()].count("\n") + 1
            by_target = styles.setdefault(key.group(1), {})
            by_target.setdefault(target.group(1).split(":")[-1], []).append(
                (str(p.relative_to(root.parent)), line))

# تعارض حقيقي = نفس المفتاح بنوعين **جوه نفس الملف** (نفس الديكشنري).
# نفس الاسم في شاشتين مختلفتين مش تعارض: موارد كل شاشة محلية لها، وWPF مش بيخلطهم.
for key, by_target in styles.items():
    if len(by_target) < 2:
        continue
    files = {path for entries in by_target.values() for path, _ in entries}
    if len(files) == 1:
        places = "; ".join(f"{target} @ {entries[0][0]}:{entries[0][1]}"
                           for target, entries in by_target.items())
        conflicts.append(f"{key}: نفس المفتاح بنوعين في نفس الملف — {places}")

pattern = re.compile(r'<([A-Za-z][A-Za-z0-9_.:]*)\b((?:(?!/>|>)[\s\S])*?)(?<![A-Za-z])Style="\{StaticResource ([A-Za-z0-9_.]+)\}"')

problems = []
for p in root.rglob("*.xaml"):
    try:
        text = p.read_text(encoding="utf-8")
    except Exception:
        continue
    for m in pattern.finditer(text):
        tag, key = m.group(1), m.group(3)
        targets = styles.get(key)
        if not targets:
            continue
        targets = set(targets)
        # البادئة مساحة أسماء مش جزء من اسم النوع: <ui:Foo> هو Foo نفسه.
        short = {t.split(":")[-1].split(".")[-1] for t in targets}
        if tag.split(":")[-1].split(".")[-1] not in short:
            line = text[:m.start()].count("\n") + 1
            problems.append(f"{p.relative_to(root.parent)}:{line}: <{tag}> uses Style {key} (TargetType={','.join(sorted(targets))})")

for entry in conflicts:
    print(f"  [key-conflict] {entry}")
print("styles known:", len(styles))
print("MISMATCHES:", len(problems) + len(conflicts))
for x in problems:
    print(" ", x)

if problems or conflicts:
    sys.exit(1)
