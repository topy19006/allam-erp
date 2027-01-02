"""عمود رقمي بعرض ثابت أو Auto من غير أرضية = رقم بيتقص.

`ColumnFloor` بيمنع انهيار العمود تحت محتواه، بس الأرضية الافتراضية (١١٠px) مش
مقاس أرقام كل شاشة. القاعدة اللي بيفرضها الاختبار ده:

    كل عمود رقمي (ستايل الخلية NumericCell) لازم يكون:
      Width="Auto" + MinWidth="..."  — الأرضية مقيسة من أعرض قيمة فعلية في الشاشة
      Width="1.2*" (مرن)             — ColumnFloor بيحطله أرضية افتراضية
      controls:ColumnFloor.Ignore="True"  — العمود مضغوط عن قصد (# · الأيام · النِسب)

    العرض الثابت (Width="120") مرفوض حتى لو عليه MinWidth="120" — عمود عرضه
    ثابت مستحيل يكبر لما الرقم يطول، والنص LTR محاذي يمين فـWPF بيقص الشمال:
    61,200.00 بتظهر «200.00». أرضية مساوية للعرض = عرض ثابت متنكّر.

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

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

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
    """يرجّع (رقم السطر، العنوان، العرض، الستايل، السبب) لكل عمود رقمي مخالف."""
    out = []
    for m in COLUMN.finditer(text):
        block = m.group(1)
        a = attrs_of(block)
        style = a.get("ElementStyle", "")
        if "NumericCell" not in style:
            continue
        line = text[:m.start()].count("\n") + 1
        if (a.get("ColumnFloor.Ignore") or "").strip().lower() == "true":
            # Ignore من غير سبب مكتوب = ثغرة باسم بريء: البوابة مش شايفة العمود،
            # ومحدش عارف ليه اتستثنى. السبب لازم يكون في تعليق على نفس السطر
            # (لما العمود كله في سطر واحد) أو في السطر اللي فوقه — XML مابيسمحش
            # بتعليق جوه التاج نفسه.
            line_start = text.rfind("\n", 0, m.start()) + 1
            prev_start = text.rfind("\n", 0, max(0, line_start - 1)) + 1
            nl = text.find("\n", line_start)
            same_line = text[line_start:nl if nl != -1 else len(text)]
            if "<!--" not in text[prev_start:line_start] and "<!--" not in same_line:
                out.append((line, a.get("Header", "?"), a.get("Width", ""), style,
                            "ColumnFloor.Ignore من غير سبب مكتوب — الاستثناء لازم يشرح نفسه"))
            continue
        width = a.get("Width")
        header = a.get("Header", "?")
        # عرض ثابت = العمود مستحيل يكبر، والرقم بيتقص من قدامه مهما كانت الأرضية.
        if width is not None and re.fullmatch(r'\d+(\.\d+)?', width.strip() or "") is not None:
            out.append((line, header, width.strip(), style,
                        "عرض ثابت — العمود مش بيكبر، والرقم بيتقص من قدامه"))
            continue
        # مش مكتوب = Auto (الافتراضي في WPF) · Auto · SizeToCells · SizeToHeader
        fluid = width is None or width.strip() in ("Auto", "SizeToCells", "SizeToHeader")
        # * · 0.8* · 1.2* · 1.4* — مرن، بس أرضية ColumnFloor الافتراضية (١١٠px) مش
        # مقاس مبالغ ولا أرقام مستندات، فالمطلوب أرضية مقيسة برضه.
        star = width is not None and re.fullmatch(r'\d*\.?\d*\*', width.strip() or "") is not None
        if not (fluid or star):
            continue
        if a.get("MinWidth"):
            continue
        out.append((line, header, width or "(مش مكتوب = Auto)", style,
                    "بلا MinWidth — بيتضغط تحت محتواه ويقص أول رقم"))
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
        for line, header, width, style, why in check(text):
            problems.append(f"{p.as_posix()}:{line}: عمود رقمي «{header}» Width={width} — {why}")
    return problems


def selftest():
    cases = [
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" Width="Auto"\n  ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" Width="Auto" MinWidth="128" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="#" Binding="{Binding Id}" Width="Auto" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<!-- أرضية مستثناة: عدّاد صغير -->\n<DataGridTextColumn Header="#" Binding="{Binding Id}" Width="Auto" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الاسم" Binding="{Binding Name}" Width="Auto" />', 0),
        ('<DataGridTextColumn Header="القسم" Binding="{Binding Title}" Width="1.2*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="القسم" Binding="{Binding Title}" Width="1.2*" MinWidth="110" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="90" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="90" MinWidth="120" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="120" MinWidth="120" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="Auto" MinWidth="120" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 1),
        # أشكال المرن اللي كانت بتفلت من الفلتر (1.5* · 0.8* · 1.4*)
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="1.5*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="0.8*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المستند" Binding="{Binding Reference}" Width="1.4*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المستند" Binding="{Binding Reference}" Width="1.4*" MinWidth="150" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="الرصيد" Binding="{Binding Qty}" Width="*" MinWidth="128" ElementStyle="{StaticResource NumericCell}" />', 0),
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
    print("numeric columns with a bad width:", len(problems))
    for x in problems:
        print(" ", x)
    if "--list" in sys.argv:
        sys.exit(0)
    sys.exit(1 if problems else 0)
