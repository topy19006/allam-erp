"""عمود رقمي بعرض ثابت أو Auto من غير أرضية = رقم بيتقص.

`ColumnFloor` بيمنع انهيار العمود تحت محتواه، بس الأرضية الافتراضية (١١٠px) مش
مقاس أرقام كل شاشة. القاعدة اللي بيفرضها الاختبار ده:

    كل عمود رقمي (ستايل الخلية NumericCell) عرضه ثابت أو Auto أو مش مكتوب،
    لازم يكون له واحد من الاتنين:
      MinWidth="..."                 — أرضية مقيسة من أعرض قيمة فعلية في الشاشة
      controls:ColumnFloor.Ignore="True"  — العمود مضغوط عن قصد (# · الأيام · النِسب)

من غير baseline: أي عمود مخالف بيفشل التشغيل، وكل شاشة بتتصلح في PR صاحبها.

البوابة تدريجية: على الـPR بتفحص **الملفات اللي اتغيّرت في الـPR بس** (`--changed`)،
فـPR مش لامس شاشة فيها عمود ناقص بيعدّي، وPR بيلمس شاشة فيها عمود ناقص (أو بيضيف
واحد) بيفشل. على main بتفحص الشجرة كلها، عشان المخزون القديم (٣٠٢ عمود) يفضل ظاهر.

الاستخدام:
    python scripts/numeric-column-floor-audit.py            # فحص الشجرة كلها (main)
    python scripts/numeric-column-floor-audit.py --changed  # الملفات المتغيّرة في الـPR بس
    python scripts/numeric-column-floor-audit.py --selftest # يختبر الأداة نفسها
    python scripts/numeric-column-floor-audit.py --list     # سرد المخالفين بس من غير فشل
"""
import os
import re
import subprocess
import sys
import pathlib

# عمود جدول بأي نوع: DataGridTextColumn / DataGridTemplateColumn / DataGridComboBoxColumn …
COLUMN = re.compile(r'<(?:[A-Za-z0-9_.]+:)?DataGrid[A-Za-z]*Column\b((?:(?!/>)[\s\S])*?)/?>')
ATTR = r'\b{0}\s*=\s*"([^"]*)"'


def attrs_of(block):
    """كل الخصائص في نص العمود — قيم نصية، مع تجاهل اللي جوه Binding."""
    found = {}
    for m in re.finditer(r'([A-Za-z0-9_.:]+)\s*=\s*"([^"]*)"', block):
        key = m.group(1)
        found.setdefault(key, m.group(2))
        # بادئة مساحة الأسماء مش جزء من اسم الخاصية: controls:ColumnFloor.Ignore هو ColumnFloor.Ignore.
        found.setdefault(key.split(":")[-1], m.group(2))
    return found


def check(text):
    """يرجّع قايمة (رقم السطر، العنوان، العرض، السبب) لكل عمود رقمي بلا أرضية."""
    out = []
    for m in COLUMN.finditer(text):
        block = m.group(1)
        a = attrs_of(block)
        style = a.get("ElementStyle", "")
        if "NumericCell" not in style:
            continue
        width = a.get("Width")
        # مش مكتوب = Auto (ده الافتراضي في WPF) · Auto · SizeToCells · SizeToHeader · رقم ثابت
        fluid = width is None or width.strip() in ("Auto", "SizeToCells", "SizeToHeader")
        fixed = width is not None and re.fullmatch(r'\d+(\.\d+)?', width.strip() or "") is not None
        if not (fluid or fixed):
            continue  # * أو 1.2* — ColumnFloor بيغطيها بأرضية افتراضية
        if a.get("MinWidth"):
            continue
        if (a.get("ColumnFloor.Ignore") or "").strip().lower() == "true":
            continue
        header = a.get("Header", "?")
        line = text[:m.start()].count("\n") + 1
        out.append((line, header, width or "(مش مكتوب = Auto)", style))
    return out


def git(*args):
    result = subprocess.run(["git", *args], capture_output=True, text=True)
    if result.returncode != 0:
        raise SystemExit(f"git {' '.join(args)} فشل: {result.stderr.strip()}")
    return result.stdout


def changed_xaml():
    """ملفات XAML اللي اتغيّرت في الـPR — المقارنة على الـmerge base مع الفرع الأساسي."""
    base = os.environ.get("BASE_SHA", "").strip()
    head = os.environ.get("HEAD_SHA", "").strip() or "HEAD"
    if not base:
        raise SystemExit("BASE_SHA مطلوب مع --changed — البوابة بتقارن الـPR بفرعه الأساسي.")
    out = git("diff", "--name-only", "--diff-filter=ACMR", f"{base}...{head}", "--", "src")
    return [pathlib.Path(line) for line in out.splitlines() if line.strip().endswith(".xaml")]


def scan(root=pathlib.Path("src"), only=None):
    problems = []
    files = sorted(root.rglob("*.xaml")) if only is None else sorted(only)
    for p in files:
        if not p.exists():
            continue
        try:
            text = p.read_text(encoding="utf-8")
        except Exception:
            continue
        if "DataGrid" not in text:
            continue
        for line, header, width, style in check(text):
            problems.append(f"{p.as_posix()}:{line}: عمود رقمي «{header}» Width={width} من غير MinWidth ولا ColumnFloor.Ignore")
    return problems


def selftest():
    cases = [
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" Width="Auto"\n  ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" Width="Auto" MinWidth="128" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="#" Binding="{Binding Id}" Width="Auto" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الاسم" Binding="{Binding Name}" Width="Auto" />', 0),
        ('<DataGridTextColumn Header="القسم" Binding="{Binding Title}" Width="1.2*" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="90" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="90" MinWidth="120" ElementStyle="{StaticResource NumericCell}" />', 0),
    ]
    bad = 0
    for text, want in cases:
        got = len(check(text))
        if got != want:
            bad += 1
            print(f"  FAIL expected {want} got {got}: {text[:70]}")
    print("selftest:", "ok" if bad == 0 else f"{bad} حالات فاشلة")
    return 1 if bad else 0


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    only = changed_xaml() if "--changed" in sys.argv else None
    if only is not None:
        print("changed xaml files:", len(only))
    problems = scan(only=only)
    print("numeric columns without a floor:", len(problems))
    for x in problems:
        print(" ", x)
    if "--list" in sys.argv:
        sys.exit(0)
    sys.exit(1 if problems else 0)
