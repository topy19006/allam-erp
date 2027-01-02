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

# عمود جدول بأي نوع: DataGridTextColumn / DataGridTemplateColumn / DataGridComboBoxColumn …
COLUMN = re.compile(r'<(?:[A-Za-z0-9_.]+:)?DataGrid[A-Za-z]*Column\b((?:(?!/>)[\s\S])*?)/?>')
COLUMN_OPEN = re.compile(r'<((?:[A-Za-z0-9_.]+:)?DataGrid[A-Za-z]*Column)\b([^>]*?)(/?)>', re.S)


def columns(text):
    """(موضع البداية، خصائص التاج، نص العمود كامل) — القالب بيتقرا جوّاه."""
    pos = 0
    while True:
        m = COLUMN_OPEN.search(text, pos)
        if not m:
            return
        name = m.group(1)
        if m.group(3) == "/":
            yield m.start(), m.group(2), m.group(0)
            pos = m.end()
            continue
        close = text.find(f"</{name}>", m.end())
        if close == -1:
            yield m.start(), m.group(2), m.group(0)
            pos = m.end()
        else:
            stop = close + len(name) + 3
            yield m.start(), m.group(2), text[m.start():stop]
            pos = stop
ATTR = r'\b{0}\s*=\s*"([^"]*)"'

# ── إيه اللي يعتبر «عمود رقم/مبلغ» ──────────────────────────────────────────
# البوابة القديمة كانت بتسأل سؤال واحد: «الستايل فيه كلمة NumericCell؟».
# النتيجة إن ٥٦٤ عمود بس من ١١٥٩ كانوا في نطاقها، وSales-PartyAging —
# الشاشة اللي فيها الرقم المقصوص فعلًا — عمرها ما اتفحصت، لأن ستايل المبلغ
# هناك على الـTextBlock جوه CellTemplate مش على العمود.
#
# دلوقتي العمود بيدخل النطاق بثلاث إشارات، وأي واحدة كفاية:
#   ١. ستايل رقم/مبلغ في أي مكان في العمود (ElementStyle أو جوه CellTemplate)
#   ٢. عنوان العمود أو الـBinding فيه كلمة مبلغ
#   ٣. أي إشارة تانية من الاتنين
# والاستثناء الوحيد: عمود تاريخ/رقم سند **لبس** ستايل مبلغ — مش عمود مبلغ،
# فبيتعدّ في خانة لوحده في اللوج بدل ما يفشّل البوابة على عمود مالوش علاقة.
NUMERIC_STYLE = re.compile(r'(Numeric|Money|Profit|Amount|Currency|Decimal|Sum)', re.I)
AMOUNT_WORD = re.compile(
    r'(Amount|Price|Cost|Total|Value|Discount|Paid|Balance|Due|Fee|Tax|Revenue|Profit|'
    r'Rate|Salary|Wage|Qty|Quantity|Sum|Net|Gross|Subtotal|Credit|Debit|Advance|Deposit|Charge|'
    r'مبلغ|قيمة|سعر|تكلفة|إجمالي|اجمالي|صافي|رصيد|خصم|ضريبة|ربح|إيراد|ايراد|أجر|اجر|راتب|مستحق|مدين|دائن)',
    re.I)
DOC_WORD = re.compile(
    r'(Date|Code|Number|Ref|Reference|Document|Time|تاريخ|السند|سند|الرقم|رقم|كود|الكود|حركة)',
    re.I)


def binding_path(block):
    """مسار الـBinding للعمود (DataGridTextColumn) أو لأول TextBlock جوه القالب."""
    m = re.search(r'Binding\s*=\s*"\{?\s*(?:Path\s*=\s*)?([A-Za-z_][\w.]*)', block)
    return m.group(1) if m else ""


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
    """يرجّع (قائمة المخالفين، إحصاء الأعمدة) — المخالف = (سطر، عنوان، عرض، ستايل، سبب)."""
    out = []
    stats = {"total": 0, "checked": 0, "borrowed": 0}
    for start, tag, block in columns(text):
        a = attrs_of(tag)
        stats["total"] += 1
        header = a.get("Header", "?")
        bind = binding_path(block)
        signature = f"{header} {bind}"
        amount_word = bool(AMOUNT_WORD.search(signature))
        doc_word = bool(DOC_WORD.search(signature))
        money_style = bool(NUMERIC_STYLE.search(block))

        # عمود تاريخ/رقم سند لبس ستايل مبلغ: مش عمود مبلغ، وبيتعدّ لوحده.
        if not amount_word and money_style and doc_word:
            stats["borrowed"] += 1
            continue
        if not (amount_word or money_style):
            continue
        stats["checked"] += 1

        style = a.get("ElementStyle", "") or ("(جوه CellTemplate)" if money_style else "")
        line = text[:start].count("\n") + 1

        if (a.get("ColumnFloor.Ignore") or "").strip().lower() == "true":
            line_start = text.rfind("\n", 0, start) + 1
            prev_start = text.rfind("\n", 0, max(0, line_start - 1)) + 1
            nl = text.find("\n", line_start)
            same_line = text[line_start:nl if nl != -1 else len(text)]
            if "<!--" not in text[prev_start:line_start] and "<!--" not in same_line:
                out.append((line, header, a.get("Width", ""), style,
                            "ColumnFloor.Ignore من غير سبب مكتوب — الاستثناء لازم يشرح نفسه"))
            continue

        width = (a.get("Width") or "").strip()
        # عرض ثابت = العمود مستحيل يكبر، والرقم بيتقص من قدامه مهما كانت الأرضية.
        if re.fullmatch(r'\d+(\.\d+)?', width) is not None:
            out.append((line, header, width, style,
                        "عرض ثابت — العمود مش بيكبر، والرقم بيتقص من قدامه"))
            continue
        # النجمة كمان: العمود بياخد المساحة المتاحة، والـMinWidth بتمنع القص
        # لحد حد معين وبعد كده يقص. ده عرض ثابت متنكّر في صورة أرضية.
        if re.fullmatch(r'\d*\.?\d*\*', width) is not None:
            out.append((line, header, width, style,
                        "عرض نجمة — بياخد المساحة المتاحة ويقص تحت الأرضية. المطلوب Width=Auto"))
            continue
        if not a.get("MinWidth"):
            out.append((line, header, width or "(مش مكتوب = Auto)", style,
                        "بلا MinWidth — بيتضغط تحت محتواه ويقص أول رقم"))
    return out, stats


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
    total = {"total": 0, "checked": 0, "borrowed": 0}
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
        found, stats = check(text)
        for k in total:
            total[k] += stats[k]
        for line, header, width, style, why in found:
            problems.append(f"{p.as_posix()}:{line}: عمود رقمي «{header}» Width={width} — {why}")
    return problems, total


def selftest():
    cases = [
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" Width="Auto"\n  ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" Width="Auto" MinWidth="128" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="#" Binding="{Binding Id}" Width="Auto" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<!-- أرضية مستثناة: عدّاد صغير -->\n<DataGridTextColumn Header="#" Binding="{Binding Id}" Width="Auto" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 0),
        ('<DataGridTextColumn Header="الصافي" Binding="{Binding Net}" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الاسم" Binding="{Binding Name}" Width="Auto" />', 0),
        ('<DataGridTextColumn Header="القسم" Binding="{Binding Title}" Width="1.2*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="القسم" Binding="{Binding Title}" Width="1.2*" MinWidth="110" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="90" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="90" MinWidth="120" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="120" MinWidth="120" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="Auto" MinWidth="120" controls:ColumnFloor.Ignore="True" ElementStyle="{StaticResource NumericCell}" />', 1),
        # أشكال المرن اللي كانت بتفلت من الفلتر (1.5* · 0.8* · 1.4*)
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="1.5*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="0.8*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المستند" Binding="{Binding Reference}" Width="1.4*" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="المستند" Binding="{Binding Reference}" Width="1.4*" MinWidth="150" ElementStyle="{StaticResource NumericCell}" />', 1),
        ('<DataGridTextColumn Header="الرصيد" Binding="{Binding Qty}" Width="*" MinWidth="128" ElementStyle="{StaticResource NumericCell}" />', 1),
        # النجمة بقت فاشلة زي العرض الثابت — أي نجمة، بأي أرضية.
        ('<DataGridTextColumn Header="المبلغ" Binding="{Binding Amount}" Width="0.9*" MinWidth="130" />', 1),
        # عمود جوه CellTemplate بستايل مبلغ — ده اللي كان أعمى عن البوابة.
        ('<DataGridTemplateColumn Header="حالي" Width="*" MinWidth="90"><DataGridTemplateColumn.CellTemplate><DataTemplate><TextBlock Text="{Binding Current}" Style="{StaticResource ProfitText}" /></DataTemplate></DataGridTemplateColumn.CellTemplate></DataGridTemplateColumn>', 1),
        ('<DataGridTemplateColumn Header="حالي" Width="Auto" MinWidth="130"><DataGridTemplateColumn.CellTemplate><DataTemplate><TextBlock Text="{Binding Current}" Style="{StaticResource ProfitText}" /></DataTemplate></DataGridTemplateColumn.CellTemplate></DataGridTemplateColumn>', 0),
        # تاريخ لبس ستايل مبلغ: مش عمود مبلغ — بيتعدّ في خانة لوحده ومش بيفشّل.
        ('<DataGridTextColumn Header="التاريخ" Binding="{Binding Date}" Width="1*" MinWidth="128" ElementStyle="{StaticResource MoneyText}" />', 0),
    ]
    bad = 0
    for text, want in cases:
        got = len(check(text)[0])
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
    problems, stats = scan(only=only)
    print(f"columns: total={stats['total']} in-scope={stats['checked']} "
          f"borrowed-money-style={stats['borrowed']} "
          f"out-of-scope={stats['total'] - stats['checked'] - stats['borrowed']}")
    print("numeric columns with a bad width:", len(problems))
    for x in problems:
        print(" ", x)
    if "--list" in sys.argv:
        sys.exit(0)
    sys.exit(1 if problems else 0)
