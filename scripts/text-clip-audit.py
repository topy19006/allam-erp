#!/usr/bin/env python3
"""Find clipped text from the screenshot tool's text dumps.

`tools/AllamErp.UiSnapshot` writes `<screen>.text.txt` next to every PNG it saves.
Each line is one TextBlock:

    x,y <TAB> actual <TAB> natural <TAB> clip <TAB> dir <TAB> align <TAB> font <TAB> size <TAB> text

`actual` is the width the element was given, `natural` is the width the text needs
at the same font and size, and `clip` is the overflow in pixels ("-" when it fits).
A positive `clip` means the user does not see the whole text: WPF cuts it at the
edge of the box. In an LTR number that is right-aligned, the cut side is the
START — so "61,200.00" reads "200.00". That is a wrong number on screen, not a
cosmetic trim.

Usage:
    python scripts/text-clip-audit.py shots/qa1280covB
    python scripts/text-clip-audit.py audit/shots --gate      # بوابة: الجديد بس فوق حد معنوي
    python scripts/text-clip-audit.py audit/shots --write-baseline
    python scripts/text-clip-audit.py shots/qa1280covB --numbers-only
    python scripts/text-clip-audit.py shots/qa1280covB --limit 40
    python scripts/text-clip-audit.py --selftest
"""
import pathlib
import re
import sys

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

COLUMNS = 9
NUMBER = re.compile(r"^[\s(]*[-+]?(?=[\d,.\u00A0\u066B\u066C]*\d)[\d,.\u00A0\u066B\u066C]+%?[)\s]*$")
DATE = re.compile(r"^\s*\d{1,4}[/\-]\d{1,2}[/\-]\d{1,4}\s*$")

# البوابة: قص معنوي = بيخفي أكتر من ٥٪ من النص، أو بيقطع رقم/تاريخ (رقم مقصوص = رقم غلط).
# القص ١–٣px على فاصلة أو نقطة جوّه رقم الـKPI المتقسّم على كذا TextBlock مش عيب للمستخدم.
MEANINGFUL_RATIO = 0.05
MIN_OVERFLOW_PX = 4  # أقل من كده قص جليف (فاصلة/نقطة) مش باين للمستخدم
BASELINE_NAME = "text-clip-baseline.txt"


def parse(path):
    rows = []
    for i, line in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
        parts = line.split("\t")
        if len(parts) < COLUMNS:
            continue
        xy, actual, natural, clip, direction, align, font, size, text = parts[:COLUMNS]
        # العمود العاشر اختياري: الـdumps القديمة مفيهاش. العنصر اللي برّه الشاشة ليه قياس
        # تخطيط سليم بس مفيش صورة تتأكد منه، فبيتعلّم وبيتعدّ — مش بيتحسب «مقصوص».
        render = parts[COLUMNS].strip() if len(parts) > COLUMNS else "onscreen"
        onscreen = render == "onscreen"
        # الوحدة جزء من الرقم: 45w = قص بالعرض، 45h = قص بالارتفاع (TextBlock بيلف).
        # من غير الوحدة، فقرة ملفوفة بتطلع «مقصوصة» برقم كبير وبتولّد عيوب وهمية.
        try:
            if clip == "-":
                overflow, unit = 0.0, ""
            elif clip[-1] in "wh":
                overflow, unit = float(clip[:-1]), clip[-1]
            else:
                overflow, unit = float(clip), "w"
        except ValueError:
            continue
        rows.append({
            "file": path.name,
            "line": i,
            "xy": xy,
            "actual": float(actual) if actual else 0.0,
            "natural": float(natural) if natural else 0.0,
            "overflow": overflow,
            "unit": unit,
            "dir": direction,
            "align": align,
            "font": font,
            "size": size,
            "text": text,
            "onscreen": onscreen,
            "render": render,
        })
    return rows


def visible_part(row):
    """Roughly what stays on screen — the cut side depends on direction and alignment."""
    text, actual, natural = row["text"], row["actual"], row["natural"]
    if row.get("unit") == "h":
        # القص رأسي: العرض سليم والنص بيبان كامل في السطور اللي دخلت، والباقي مختفي تحت.
        return text
    if natural <= 0 or actual <= 0 or actual >= natural:
        return text

    keep = max(0.0, min(1.0, actual / natural))
    count = max(1, int(len(text) * keep))

    # LTR text right-aligned (the numeric-cell rule): the left edge is what gets cut.
    if row["dir"] == "LeftToRight" and row["align"] in ("Right", "Center"):
        return "…" + text[-count:]
    if row["dir"] == "RightToLeft":
        return "…" + text[-count:]
    return text[:count] + "…"


def meaningful(row):
    """القص اللي يستاهل يفشل البوابة: ٤px أو أكتر، ورقم/تاريخ أو فوق ٥٪ من النص."""
    if row["overflow"] < MIN_OVERFLOW_PX or not row["onscreen"]:
        return False
    text = row["text"].strip()
    if NUMBER.match(text) or DATE.match(text):
        return True
    natural = row["natural"]
    return natural > 0 and (row["overflow"] / natural) > MEANINGFUL_RATIO


def baseline_key(row):
    """مفتاح ثابت عبر الجولات: الشاشة + النص + الوحدة (القياس بالبكسل بيتغيّر مع الخط)."""
    return f'{row["file"].replace(".text.txt", "")}|{row["text"]}|{row["unit"] or "w"}'


def load_baseline(path):
    if not path.exists():
        return set()
    keys = set()
    for line in path.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        keys.add(line)
    return keys


def gate(folder, baseline_path):
    """يفشل على الجديد بس: أي قص معنوي مش مسجّل في الـbaseline."""
    root = pathlib.Path(folder)
    files = sorted(root.rglob("*.text.txt"))
    if not files:
        print(f"مفيش ملفات .text.txt في {folder} — البوابة مش بتقدر تحكم من غير dumps.")
        return 2

    rows = [row for path in files for row in parse(path) if meaningful(row)]
    known = load_baseline(baseline_path)
    new = [row for row in rows if baseline_key(row) not in known]

    print(f"ملفات: {len(files)} · قص معنوي: {len(rows)} · في الـbaseline: {len(known)} · جديد: {len(new)}")
    if new:
        print()
        print("قص جديد مش في الـbaseline (صلّحه أو سجّله بـ--write-baseline بسبب مكتوب):")
        for row in sorted(new, key=lambda r: -r["overflow"]):
            name = row["file"].replace(".text.txt", "")
            print(f"  {name} | {row['text'][:40]} | ناقص {row['overflow']:.0f}{row['unit']} "
                  f"من {row['natural']:.0f} | بيظهر {visible_part(row)[:24]}")
    return 1 if new else 0


def write_baseline(folder, baseline_path):
    root = pathlib.Path(folder)
    rows = [row for path in sorted(root.rglob("*.text.txt")) for row in parse(path) if meaningful(row)]
    keys = sorted({baseline_key(row) for row in rows})
    header = [
        "# قص معنوي مقبول مؤقتًا — كل سطر: الشاشة|النص|الوحدة",
        "# البوابة (--gate) بتفشل على أي قص معنوي جديد مش موجود هنا.",
        "# سطر هنا معناه «عرفناه وقررنا نسيبها» — مش «مش عيب». شيل السطر لما تصلح الشاشة.",
    ]
    baseline_path.write_text("\n".join(header + keys) + "\n", encoding="utf-8")
    print(f"كتبت {len(keys)} سطر في {baseline_path}")
    return 0


def report(folder, numbers_only=False, limit=0):
    root = pathlib.Path(folder)
    if not root.exists():
        print(f"مفيش مجلد بالاسم ده: {folder}")
        return 2

    files = sorted(root.rglob("*.text.txt"))
    if not files:
        print(f"مفيش ملفات .text.txt في {folder} — الران ده قبل ما أداة اللقطات تكتب الـdump.")
        return 2

    clipped = []
    ellipsis = []
    offscreen = 0
    notrendered = 0
    for path in files:
        for row in parse(path):
            if not row["onscreen"]:
                # بنعدّ اللي كان هيتحسب «مقصوص» بس — العناصر السليمة برّه الشاشة مش مشكلة.
                if row["overflow"] > 0:
                    if row.get("render") == "notrendered":
                        notrendered += 1
                    else:
                        offscreen += 1
                continue
            if row["overflow"] > 0:
                if numbers_only and not NUMBER.match(row["text"]):
                    continue
                clipped.append(row)
            if "…" in row["text"]:
                ellipsis.append(row)

    print(f"ملفات: {len(files)}   نصوص مقصوصة: {len(clipped)}   نصوص فيها «…» أصلاً: {len(ellipsis)}")
    if offscreen:
        print(f"برّه الشاشة (مش محسوبة، ومش متأكدة من صورة): {offscreen} عنصر — القياس بتاعها تخطيط، مش بكسل")
    if notrendered:
        print(f"مش مرسومة أصلًا (حاوية افتراضية/تاب مقفول): {notrendered} عنصر — مفيش صورة تتأكد منها")
    print()

    if clipped:
        clipped.sort(key=lambda r: r["overflow"], reverse=True)
        print("screen                          | العنصر        | النص الكامل | اللي بيظهر تقريباً | ناقص")
        print("-" * 110)
        shown = clipped if limit <= 0 else clipped[:limit]
        for r in shown:
            name = r["file"].replace(".text.txt", "")
            unit = "px ارتفاع" if r.get("unit") == "h" else "px عرض"
            print(f"{name:31s} | {r['xy']:12s} | {r['text'][:40]:40s} | {visible_part(r)[:22]:22s} | {r['overflow']:5.0f} {unit}")
        if limit > 0 and len(clipped) > limit:
            print(f"... و{len(clipped) - limit} كمان (زوّد --limit أو شيله)")

    if ellipsis:
        print()
        print("نصوص فيها «…» في المصدر (مش من التقصيص):")
        for r in ellipsis[:20]:
            print(f"  {r['file'].replace('.text.txt', '')}: {r['text'][:90]}")

    return 1 if clipped else 0


def selftest():
    import tempfile

    ok = True

    def check(name, text, actual, natural, expect_clip):
        nonlocal ok
        line = f"10,20\t{actual}\t{natural}\t{'-' if natural <= actual + 1 else str(round(natural - actual))}\tLeftToRight\tRight\tInter\t13\t{text}\n"
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / "Screen-light.text.txt"
            path.write_text(line, encoding="utf-8")
            rows = parse(path)
            got = bool(rows) and rows[0]["overflow"] > 0
            if got != expect_clip:
                print(f"FAIL {name}: clip={got} expected {expect_clip}")
                ok = False
            else:
                print(f"ok   {name}")

    check("رقم أطول من عموده", "61,200.00", 40, 68, True)
    check("رقم جوه عموده", "61,200.00", 68, 68, False)
    check("نص طويل", "شركة النيل للملابس والمطابع", 120, 210, True)

    # visible_part: القص من الشمال للرقم المحاذي يمين
    row = {"text": "61,200.00", "actual": 40, "natural": 68, "dir": "LeftToRight", "align": "Right"}
    tail = visible_part(row)
    if not tail.endswith("00") or not tail.startswith("…"):
        print(f"FAIL visible_part: {tail}")
        ok = False
    else:
        print(f"ok   visible_part -> {tail}")

    # البوابة: القص التافه مش عيب، والرقم/التاريخ المقصوص عيب مهما كان صغير
    cases = [
        ("قص ١px على فاصلة لوحدها", ",", 8, 9, False),
        ("قص ١px على رقم كامل", "12,396,595,509.00", 111, 112, False),
        ("قص ٣px على رقم (تحت حد ٤px)", "0.00", 67, 70, False),
        ("قص ٦px على رقم", "0.00", 64, 70, True),
        ("قص ٣px على نص طويل", "شركة النيل للملابس والمطابع", 300, 303, False),
        ("قص ٢٠٪ من نص", "شركة النيل للملابس", 80, 100, True),
        ("تاريخ مقصوص", "02/01/2027", 50, 69, True),
    ]
    for name, text, actual, natural, expect in cases:
        row = {"text": text, "actual": actual, "natural": natural, "overflow": max(0, natural - actual),
               "unit": "w", "onscreen": True}
        got = meaningful(row)
        if got != expect:
            print(f"FAIL meaningful({name}): {got} expected {expect}")
            ok = False
        else:
            print(f"ok   meaningful({name})")

    print("النتيجة:", "سليم" if ok else "فيه فشل")
    return 0 if ok else 1


if __name__ == "__main__":
    args = [a for a in sys.argv[1:]]
    if "--selftest" in args:
        sys.exit(selftest())

    if "--gate" in args or "--write-baseline" in args:
        folders = [a for a in args if not a.startswith("--")]
        if not folders:
            print("محتاج مجلد اللقطات: python scripts/text-clip-audit.py audit/shots --gate")
            sys.exit(2)
        target = pathlib.Path(__file__).resolve().parent / BASELINE_NAME
        if "--write-baseline" in args:
            sys.exit(write_baseline(folders[0], target))
        sys.exit(gate(folders[0], target))

    numbers_only = "--numbers-only" in args
    limit = 0
    if "--limit" in args:
        limit = int(args[args.index("--limit") + 1])
    folders = [a for a in args if not a.startswith("--") and not a.isdigit()]
    if not folders:
        print(__doc__)
        sys.exit(2)

    code = 0
    for folder in folders:
        code = max(code, report(folder, numbers_only, limit))
    sys.exit(code)
