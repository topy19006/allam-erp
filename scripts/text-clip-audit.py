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
NUMBER = re.compile(r"^[\s(]*[-+]?[\d,.\u00A0\u066B\u066C]+%?[)\s]*$")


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

    print("النتيجة:", "سليم" if ok else "فيه فشل")
    return 0 if ok else 1


if __name__ == "__main__":
    args = [a for a in sys.argv[1:]]
    if "--selftest" in args:
        sys.exit(selftest())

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
