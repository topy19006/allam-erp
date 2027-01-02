#!/usr/bin/env python3
"""بوابة «الفشل اللي بيتاكل بصمت»: catch فاضي من غير أثر ولا سبب.

العطل: `catch { }` بيمسك الاستثناء ويرميه. الحفظ بيفشل، والقراءة بترجع صفر،
والمستخدم بيشوف شاشة سليمة بأرقام ناقصة — ومفيش سطر في اللوج يشرح إيه اللي حصل.
المرة اللي اتمسك فيها ده: «فشل قراءة إعداد الخمول بيتكتب في اللوج بدل catch فاضي»،
و«فشل النسخة المرآة مايتاكلش في catch {}» (PR #1119، كلاس Swallow).

الحارس ده اتوعد بيه في الكوميت 2c16fbdf («Swallow.Note + حارس ضد catch الفاضي»)
واتعمل نصه بس — الكلاس موجود، والحارس لأ.

القاعدة: جسم catch ممنوع يبقى فاضي، إلا لو:
  * فيه أثر: Swallow.Note / Log. / Trace. / Debug. / Console. / _logger / Serilog، أو
    بيعيد الرمي: throw، أو بيرجّع فشل صريح: Result.Fail، أو
  * مكتوب فوقه سبب مقبول:  // swallow-ok: <سبب ٨ حروف على الأقل>
    (نفس عُرف raw-sql-ok في decimal-sql-audit — السبب ظاهر في الكود مش مخفي في baseline).

المخزون القديم (١١٤ موضع قبل ما البوابة تتولد) مسجّل في
scripts/empty-catch-baseline.txt — سطر لكل موضع:  المسار | توقيع الدالة الحاوية
والمفتاح ده مستقر: تحريك سطر جوه دالة مش بيغيّر التوقيع، فأي catch فاضي **جديد**
بيفشل التشغيل، والمخزون القديم ظاهر في التقرير كـ«مسموح» عشان يتشال بالتدريج.

الاستخدام (من جذر الريبو):
    python scripts/empty-catch-audit.py             # تقرير، exit 1 لو فيه catch فاضي جديد
    python scripts/empty-catch-audit.py --selftest  # يثبت إن البوابة بتفشل على العطل وبتعدّي على السليم
    python scripts/empty-catch-audit.py --write-baseline  # يعيد توليد المخزون (بمراجعة بشرية)
"""
from __future__ import annotations

import pathlib
import re
import sys
from collections import Counter

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "src"
BASELINE = ROOT / "scripts" / "empty-catch-baseline.txt"

CATCH = re.compile(r"\bcatch\b")
MARKER = re.compile(r"swallow-ok:\s*(\S.{7,})")
TRACE_CALLS = ("Swallow.Note", "Log.", "Trace.", "Debug.", "Console.", "_logger", "Serilog",
               "throw", "Result.Fail")
SKIP = ("/obj/", "/bin/", "/Migrations/")
COMMENT_LINE = re.compile(r"^\s*(//|/\*|\*)")
MEMBER = re.compile(
    r"^\s*(?:(?:public|private|protected|internal|static|async|override|virtual|sealed|"
    r"partial|new|extern|unsafe|readonly)\s+)+[\w<>,\[\]\?\.]+\s+(\w+)\s*\(")


def blank_comment_lines(text):
    """يحوّل سطور التعليق لمسافات بنفس الطول — الأرقام والفهارس تفضل زي ما هي."""
    return "\n".join(" " * len(line) if COMMENT_LINE.match(line) else line
                     for line in text.splitlines())


def strip_comments(body):
    body = re.sub(r"/\*.*?\*/", "", body, flags=re.S)
    body = re.sub(r"//[^\n]*", "", body)
    return body


def body_end(text, start):
    """يرجّع فهرس القوس المقفول اللي بيقفل البلوك اللي بيبدأ عند start."""
    depth = 1
    i = start
    while i < len(text):
        ch = text[i]
        if ch in "\"'":
            quote = ch
            i += 1
            while i < len(text) and text[i] != quote:
                i += 2 if text[i] == "\\" else 1
        elif ch == "/" and text.startswith("//", i):
            i = text.find("\n", i)
            if i < 0:
                return len(text) - 1
            continue
        elif ch == "/" and text.startswith("/*", i):
            end = text.find("*/", i)
            if end < 0:
                return len(text) - 1
            i = end + 1
        elif ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return len(text) - 1


def clause_brace(text, i):
    """القوس اللي بيفتح جسم الـcatch بعد (النوع) وفلتر when (…) — مع توازن الأقواس."""
    depth = 0
    while i < len(text):
        ch = text[i]
        if ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
        elif ch == "{":
            if depth == 0:
                return i
        elif ch == ";" and depth == 0:
            return -1
        i += 1
    return -1


def enclosing_member(lines, line_no):
    """توقيع الدالة/الخاصية اللي الـcatch جواها — مفتاح مستقر للـbaseline."""
    for n in range(line_no - 1, 0, -1):
        match = MEMBER.match(lines[n - 1])
        if match:
            return match.group(1) + "()"
    return "<file scope>"


def find_empty_catches(text):
    """كل catch جسمه فاضي: (رقم السطر, نص السطر, توقيع الدالة الحاوية)."""
    clean = blank_comment_lines(text)
    lines = text.splitlines()
    hits = []
    for match in CATCH.finditer(clean):
        line_no = clean.count("\n", 0, match.start()) + 1
        open_at = clause_brace(clean, match.end())
        if open_at < 0:
            continue
        end = body_end(clean, open_at + 1)
        body = text[open_at + 1:end]
        if strip_comments(body).replace(";", "").strip():
            continue
        if any(call in body for call in TRACE_CALLS):
            continue
        # مسموح: سبب مكتوب على السطر أو التلات سطور اللي فوقه (سطر واحد بس، بسبب حقيقي)
        if any(MARKER.search(lines[n - 1]) for n in range(max(1, line_no - 3), line_no + 1)):
            continue
        hits.append((line_no, lines[line_no - 1].strip(), enclosing_member(lines, line_no)))
    return hits


def load_baseline():
    counts = Counter()
    if not BASELINE.exists():
        return counts
    for line in BASELINE.read_text(encoding="utf-8", errors="replace").splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        parts = [part.strip() for part in line.split("|")]
        if len(parts) < 2:
            continue
        counts[(parts[0], parts[1])] += 1
    return counts


def scan():
    files = sorted(p for p in SRC.rglob("*.cs")
                   if not any(part in p.as_posix() for part in SKIP)
                   and not p.name.endswith((".g.cs", ".Designer.cs")))
    allowed = load_baseline()
    problems, excused = [], []
    for path in files:
        text = path.read_text(encoding="utf-8", errors="replace")
        if "catch" not in text:
            continue
        rel = path.relative_to(ROOT).as_posix()
        for line_no, line, member in find_empty_catches(text):
            entry = (rel, member, f"{rel}:{line_no}: {line[:110]}")
            if allowed[(rel, member)] > 0:
                allowed[(rel, member)] -= 1
                excused.append(entry[2])
            else:
                problems.append(entry[2])
    print(f"files: {len(files)}   empty catches: {len(problems)} new   "
          f"baseline: {len(excused)} known")
    if "--verbose" in sys.argv:
        for entry in excused:
            print(f"  [baseline] {entry}")
    elif excused:
        print("  (المخزون القديم مسجّل في scripts/empty-catch-baseline.txt — شوفه بـ--verbose)")
    for entry in problems:
        print(f"  [empty-catch] {entry}")
    return problems


def write_baseline():
    rows = []
    for path in sorted(SRC.rglob("*.cs")):
        if any(part in path.as_posix() for part in SKIP) or path.name.endswith((".g.cs", ".Designer.cs")):
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        if "catch" not in text:
            continue
        rel = path.relative_to(ROOT).as_posix()
        for _, _, member in find_empty_catches(text):
            rows.append(f"{rel} | {member}")
    rows.sort()
    header = [
        "# المخزون القديم لـcatch الفاضي — كل سطر:  المسار | توقيع الدالة الحاوية",
        "# المفتاح مستقر: تحريك سطر جوه دالة مش بيغيّر التوقيع، فأي catch فاضي جديد بيفشل الـCI.",
        "# الملف ده قايمة دين: كل ما موضع يتصلح، سطره بيتشال. متضيفش سطر جديد عشان تتخطى بوابة.",
        "",
    ]
    BASELINE.write_text("\n".join(header + rows) + "\n", encoding="utf-8")
    print(f"baseline written: {len(rows)} entries -> {BASELINE.relative_to(ROOT)}")
    return 0


SELFTEST_CASES = [
    ("empty", "void A() { try { X(); } catch { } }", 1),
    ("typed-empty", "void A() { try { X(); } catch (Exception) { } }", 1),
    ("comment-only", "void A() { try { X(); } catch (Exception) {\n    // حاجة\n} }", 1),
    ("swallow-note", "void A() { try { X(); } catch (Exception ex) { Swallow.Note(ex, \"a\"); } }", 0),
    ("throw", "void A() { try { X(); } catch { throw; } }", 0),
    ("log", "void A() { try { X(); } catch (Exception ex) { Log.Warning(ex, \"a\"); } }", 0),
    ("marker-above", "void A() { try { X(); }\n// swallow-ok: ملف مؤقت بيتشال\ncatch (IOException) { } }", 0),
    ("marker-empty", "void A() { try { X(); }\n// swallow-ok:\ncatch (IOException) { } }", 1),
    ("doc-comment", "/// بديل <c>catch { }</c> الفاضي\nvoid A() { }", 0),
    ("non-empty", "void A() { try { X(); } catch { return; } }", 0),
    ("nested", "void A() { try { X(); } catch { try { Y(); } catch { } } }", 1),
    ("filter", "void A() { try { X(); } catch (Exception) when (B()) { } }", 1),
    ("string-braces", "void A() { try { X(\"}\"); } catch { } }", 1),
    ("multiline-empty", "void A()\n{\n    try { X(); }\n    catch (Exception)\n    {\n    }\n}", 1),
]


def selftest():
    failures = 0
    for name, text, expected in SELFTEST_CASES:
        got = len(find_empty_catches(text))
        status = "ok" if got == expected else "FAIL"
        failures += 0 if got == expected else 1
        print(f"  [{status}] {name}: expected {expected}, got {got}")

    real = scan()
    if real:
        failures += 1
        print(f"  [FAIL] الشجرة نفسها فيها {len(real)} catch فاضي جديد — البوابة كانت هتفشّل الـCI")
    else:
        print("  [ok] الشجرة الحقيقية: 0 جديد (المخزون القديم في الـbaseline)")
    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    if "--write-baseline" in sys.argv:
        sys.exit(write_baseline())
    sys.exit(1 if scan() else 0)
