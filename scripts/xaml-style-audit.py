import re, sys, pathlib

root = pathlib.Path("src")
styles = {}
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
            styles.setdefault(key.group(1), set()).add(target.group(1).split(":")[-1])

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
        # البادئة مساحة أسماء مش جزء من اسم النوع: <ui:Foo> هو Foo نفسه.
        short = {t.split(":")[-1].split(".")[-1] for t in targets}
        if tag.split(":")[-1].split(".")[-1] not in short:
            line = text[:m.start()].count("\n") + 1
            problems.append(f"{p.relative_to(root.parent)}:{line}: <{tag}> uses Style {key} (TargetType={','.join(sorted(targets))})")

print("styles known:", len(styles))
print("MISMATCHES:", len(problems))
for x in problems:
    print(" ", x)

if problems:
    sys.exit(1)
