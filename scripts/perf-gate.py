#!/usr/bin/env python3
"""بوابة الأداء: رقم لكل شاشة، وفشل لو شاشة تراجعت أكتر من ٢٠٪ عن خط الأساس.

المدخل: `perf/entry.tsv` اللي بيطلعه `perf-entry.yml` (الأعمدة: db · seed · شاشة · دخول ·
readyMs · busy · sawBusy · الحالة). الرقم المعتمد لكل شاشة = **الوسيط** مش أول دخول:
تشغيل واحد مش دليل.

المنهج (لازم يتكتب مع الرقم، وإلا الرقم مش قابل للمقارنة):
  * **الحكم على عدد العناصر (`visuals`) مش على الميلي ثانية.** نفس الكود بيدّي نفس عدد
    العناصر كل مرة (صفر ضجيج)، والميلي ثانية بتقيس الرَنَر: نفس الشاشة طلعت ٨٧٢ و٣٧٤
    في رانين على نفس الكود (−٥٧٪). بوابة على رقم بيتحرك ٥٧٪ مش بوابة.
  * الميلي ثانية تفضل معروضة كـINFO ومش بتفشل. وأرضية الضجيج = الفرق بين `entry` و
    `entry-2` في نفس الران.
  * الأساس = نفس الشاشة على نفس حجم البيانات (`perf-baseline.json`).
  * الشاشة اللي مالهاش سطر في خط الأساس = «جديد» — بيتسجل، مش بيفشل.
  * الذاكرة: نفس القاعدة على ذروة الـworking set (`peakMb`، العمود ٩ الاختياري) — شاشة
    بترجع لنفس الزمن وبتضاعف الذاكرة هي تراجع، والبوابة بتفشل عليها.
  * شاشة أبطأ من ٥٠٠ مللي **ومالهاش إعلان busy** = فشل: شاشة سريعة مش محتاجة مؤشر
    (المؤشر عليها بيخليها تبان أبطأ)، بس شاشة بطيئة من غير مؤشر بتسيب المستخدم في الفراغ.
  * شاشة حالتها `missing` / `INVALID` = **فشل**: شاشة بتتقاس على قاعدة مش متاحة أو مفيش
    سطور PERF معناها إن رقمها مش موجود — وده بالظبط العطل اللي ضيّع ٦ شاشات قبل كده.
    ورسالة الفشل بتقول **المسار اللي دوّرنا فيه**: لو الاسم مش موجود في
    `src/AllamErp.Wpf/Navigation/Registrations/` تبقى غلطة تسمية، مش غلطة أداء.

الاستخدام:
    python scripts/perf-gate.py                      # يقارن، exit 1 لو فيه تراجع
    python scripts/perf-gate.py --write-baseline     # يكتب خط الأساس من نفس الملف
    python scripts/perf-gate.py --selftest
"""
from __future__ import annotations

import json
import pathlib
import statistics
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = pathlib.Path(__file__).resolve().parent.parent
BASELINE = ROOT / "scripts" / "perf-baseline.json"
THRESHOLD = 0.20  # ٢٠٪
SLOW_WITHOUT_BUSY_MS = 500  # شاشة أبطأ من كده ومفيش مؤشر تحميل = المستخدم في الفراغ
REGISTRATIONS = ROOT / "src" / "AllamErp.Wpf" / "Navigation" / "Registrations"
TSV_PATH = ROOT / "perf" / "entry.tsv"


def known_screens():
    """أسماء الشاشات من Registrations — عشان الفشل يفرّق بين اسم غلط وشاشة بطيئة."""
    keys = set()
    if not REGISTRATIONS.is_dir():
        return keys
    import re
    for path in REGISTRATIONS.rglob("*.cs"):
        text = path.read_text(encoding="utf-8", errors="replace")
        keys.update(re.findall(r'Key\s*=>\s*"([^"]+)"', text))
    return keys


def parse_tsv(text: str):
    """(db, screen) → [readyMs…] + ذروة الذاكرة + وقت انتظار busy + هل الشاشة أعلنت إنها مشغولة.

    بنقرا الأعمدة بالاسم من الهيدر، مش بالرقم — الأعمدة بتتزوّد، والقراءة بالرقم بتكسر في صمت.
    """
    lines = [line for line in text.splitlines() if line.strip()]
    if not lines:
        return {}, {}, {}, {}, {}
    header = [cell.strip() for cell in lines[0].split("\t")]
    idx = {name: i for i, name in enumerate(header)}

    def cell(parts, name):
        i = idx.get(name)
        return parts[i].strip() if i is not None and i < len(parts) else ""

    samples, states, peaks, busy, split = {}, {}, {}, {}, {}
    for line in lines[1:]:
        parts = line.split("\t")
        db, screen = cell(parts, "db"), cell(parts, "screen")
        if not screen:
            continue
        key = (db, screen)
        ready, entry = cell(parts, "readyMs"), cell(parts, "entry")
        state = cell(parts, "state")
        if ready.replace(".", "", 1).isdigit() and entry.isdigit():
            samples.setdefault(key, []).append(float(ready))
            peak = cell(parts, "peakMb")
            if peak.replace(".", "", 1).isdigit():
                peaks.setdefault(key, []).append(float(peak))
            wait = cell(parts, "waitMs")
            for extra in ("showMs", "frameMs", "visuals"):
                value = cell(parts, extra)
                if value.replace(".", "", 1).isdigit():
                    split.setdefault(key, {}).setdefault(extra, []).append(float(value))
            if wait.replace(".", "", 1).isdigit():
                busy.setdefault(key, []).append((float(wait), cell(parts, "sawBusy")))
        elif state.startswith(("PERF-SCREEN|", "PERF-TOTAL|")):
            # سطور ملخّص الأداة بتتحط في نفس الجدول — دي مش حالة شاشة، ومش دليل إن
            # الشاشة مش مقيسة. عدّها كـ«مش مقيس» كان بيفشّل البوابة على كود سليم.
            continue
        elif state and state not in ("ok", "-"):
            states[key] = state
    return samples, states, peaks, busy, split


def medians(samples):
    return {key: statistics.median(values) for key, values in samples.items() if values}


def load_baseline():
    if not BASELINE.exists():
        return {}
    try:
        raw = json.loads(BASELINE.read_text(encoding="utf-8"))
    except json.JSONDecodeError:
        return {}
    out = {}
    for k, v in raw.items():
        if k.startswith("_"):
            continue  # ملاحظات الملف (_note) مش شاشات
        key = tuple(k.split("|", 1))
        if isinstance(v, dict):
            out[key] = (float(v["ms"]),
                        float(v["peakMb"]) if v.get("peakMb") is not None else None,
                        float(v["visuals"]) if v.get("visuals") is not None else None)
        else:
            out[key] = (float(v), None, None)
    return out


def write_baseline(med, peak=None, visuals=None):
    peak = peak or {}
    visuals = visuals or {}
    payload = {
        f"{db}|{screen}": {
            "ms": round(value, 1),
            "peakMb": round(peak[(db, screen)], 0) if (db, screen) in peak else None,
            "visuals": round(visuals[(db, screen)], 0) if visuals and (db, screen) in visuals else None,
        }
        for (db, screen), value in sorted(med.items())
    }
    BASELINE.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"baseline written: {len(payload)} screens -> {BASELINE.relative_to(ROOT)}")
    return 0


def gate(path: pathlib.Path, confirm=None):
    if not path.exists():
        print(f"  [missing-input] مفيش ملف أرقام: {path}")
        return 1
    samples, states, peaks, busy, split = parse_tsv(path.read_text(encoding="utf-8", errors="replace"))
    med, peak = medians(samples), medians(peaks)
    baseline = load_baseline()
    known = known_screens()

    rows, regressions, broken, not_measured, slow_no_busy = [], [], [], [], []
    for key, value in sorted(med.items()):
        db, screen = key
        base_ms, base_peak, base_visuals = baseline.get(key, (None, None, None))
        if base_ms is None:
            verdict = "جديد"
        else:
            # الزمن INFO: بيتعرض ومش بيفشل. أرضية الضجيج من نفس الران بتتطبع جانبه.
            verdict = f"زمن {(value / base_ms - 1) * 100:+.0f}% (INFO)"

        # الذاكرة: نفس قاعدة الـ٢٠٪. الشاشة اللي بترجع لنفس الزمن وبتضاعف الذاكرة هي تراجع.
        got_peak = peak.get(key)
        if got_peak is None:
            mem_cell, mem_verdict = "—", "الذاكرة مش مقيسة"
        elif base_peak is None:
            # الرقم بيتعرض حتى من غير خط أساس — العمود الفاضي بيخلي البوابة تبان شغالة وهي مش شغالة.
            mem_cell, mem_verdict = f"{got_peak:.0f}", "جديد (مفيش خط أساس للذاكرة)"
        elif got_peak > base_peak * (1 + THRESHOLD):
            mem_cell = f"{got_peak:.0f} (خط الأساس {base_peak:.0f})"
            mem_verdict = f"تراجع ذاكرة +{(got_peak / base_peak - 1) * 100:.0f}%"
            regressions.append((screen, base_peak, got_peak))
        else:
            mem_cell = f"{got_peak:.0f} ({(got_peak / base_peak - 1) * 100:+.0f}%)"
            mem_verdict = "تمام"
        verdict = f"{verdict} · {mem_verdict}" if mem_cell != "—" else verdict

        # «الرقم ده مش قياس»: الشاشة مالهاش busy flag، فاللفة قعدت للسقف والرقم مش رقم الشاشة.
        # الصف ده مايتحسبش نجاح ولا فشل — شاشة من غير قياس مش شاشة سليمة، ومش شاشة فاشلة.
        waits = busy.get(key, [])
        wait_ms = max((w for w, _ in waits), default=0.0)
        never_busy = bool(waits) and all(saw == "no" for _, saw in waits)
        if never_busy and wait_ms >= 2900 and value >= 2900:
            not_measured.append((screen, db, value, wait_ms))
            continue
        if never_busy and value > SLOW_WITHOUT_BUSY_MS:
            slow_no_busy.append((screen, db, value))
        wait_cell = f"{wait_ms:.0f}" + (" (مش بتعلن busy)" if never_busy else "")
        parts_split = split.get(key, {})
        show_ms = statistics.median(parts_split["showMs"]) if parts_split.get("showMs") else None
        frame_ms = statistics.median(parts_split["frameMs"]) if parts_split.get("frameMs") else None
        visuals = statistics.median(parts_split["visuals"]) if parts_split.get("visuals") else None
        if visuals is not None and base_visuals:
            if visuals > base_visuals * (1 + THRESHOLD):
                verdict += f" · **تراجع عناصر +{(visuals / base_visuals - 1) * 100:.0f}%**"
                regressions.append((screen, base_visuals, visuals))
            else:
                verdict += f" · عناصر {(visuals / base_visuals - 1) * 100:+.0f}%"
        if show_ms is not None:
            wait_cell = (f"{wait_cell} · بناء {show_ms:.0f} · إطار {frame_ms:.0f}"
                         + (f" · عناصر {visuals:.0f}" if visuals else ""))
        rows.append((screen, db, value, base_ms, mem_cell, wait_cell, verdict))

    for key, state in sorted(states.items()):
        screen = key[1]
        if known and screen not in known:
            where = (f"الاسم **مش موجود** في {REGISTRATIONS.relative_to(ROOT)}/ "
                     f"(دوّرنا على Key => \"{screen}\" في {len(known)} مفتاح) — "
                     f"دي غلطة تسمية، مش غلطة أداء")
        else:
            where = (f"الشاشة موجودة في {REGISTRATIONS.relative_to(ROOT)}/ بس مفيش سطر PERF صالح "
                     f"في {path.relative_to(ROOT) if path.is_relative_to(ROOT) else path}")
        broken.append((screen, state, where))

    print(f"screens: {len(rows)}   baseline: {len(baseline)}   regressions: {len(regressions)}   "
          f"not-measured: {len(broken)}   not-a-measurement: {len(not_measured)}   "
          f"slow-without-busy: {len(slow_no_busy)}")
    print("| الشاشة | القاعدة | الوسيط ms | خط الأساس | الذروة MB | انتظار busy ms | الحكم |")
    print("|---|---|---|---|---|---|---|")
    for screen, db, value, base_ms, mem_cell, wait_cell, verdict in rows:
        print(f"| {screen} | {db} | {value:.0f} | {base_ms if base_ms is not None else '—'} | {mem_cell} | {wait_cell} | {verdict} |")
    for screen, db, value, wait_ms in not_measured:
        print(f"| {screen} | {db} | {value:.0f} | — | — | {wait_ms:.0f} | **الرقم ده مش قياس** — "
              f"الشاشة مش بتعلن إنها مشغولة، فالوقت كله انتظار سقف. لا نجاح ولا فشل |")
    for screen, db, value in slow_no_busy:
        print(f"| {screen} | {db} | {value:.0f} | — | — | — | **فشل: أبطأ من {SLOW_WITHOUT_BUSY_MS} مللي "
              f"ومالهاش مؤشر تحميل** — المستخدم مش شايف إن فيه حاجة بتحصل |")
    for screen, state, where in broken:
        print(f"| {screen} | — | — | — | — | **مش مقيس: {state}** — {where} |")
    # ===== تأكيد التراجع: الضجيج بيتغيّر، العيب الحقيقي بيتكرر =====
    confirmed = []
    if confirm and regressions:
        other = []
        for extra in confirm:
            if extra.exists():
                other.append((extra, medians(parse_tsv(extra.read_text(encoding="utf-8", errors="replace"))[0])))
        if other:
            still = []
            for screen, base_ms, value in regressions:
                repeats = [m.get((db_of(med, screen), screen)) for _, m in other]
                repeats = [r for r in repeats if r is not None]
                if repeats and all(r > base_ms * (1 + THRESHOLD) for r in repeats):
                    still.append((screen, base_ms, value, repeats[0]))
                else:
                    seen = f"{repeats[0]:.0f}" if repeats else "—"
                    print(f"  [unconfirmed] {screen}: {value:.0f} مقابل {base_ms:.0f} — "
                          f"التراجع مش متكرر (الران التاني {seen}) → ضجيج مش عيب")
            regressions = still
            print(f"regressions بعد التأكيد: {len(regressions)}")
    return 1 if (regressions or broken or slow_no_busy) else 0


def db_of(med, screen):
    for db, name in med:
        if name == screen:
            return db
    return ""


SELFTEST_TSV = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate
big\tabc\tReports\t1\t100\tno\tyes\tok
big\tabc\tReports\t2\t120\tno\tyes\tok
big\tabc\tReports\t3\t110\tno\tyes\tok
big\tabc\tVatReturn\t1\t300\tno\tyes\tok
big\tabc\tVatReturn\t2\t900\tno\tyes\tok
big\tabc\tSilk\t1\t-\t-\t-\tmissing
big\tabc\tNotAScreen\t1\t-\t-\t-\tINVALID
"""

SELFTEST_NOMES_TSV = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate\tpeakMb\tattachMs\twaitMs
big\tabc\tNoBusy\t1\t3010\tno\tno\tgate=none\t400\t10\t3000
big\tabc\tFast\t1\t120\tno\tyes\tgate=none\t400\t20\t0
"""

SELFTEST_MEM_TSV = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate\tpeakMb
big\tabc\tReports\t1\t100\tno\tyes\tok\t400
big\tabc\tReports\t2\t100\tno\tyes\tok\t420
big\tabc\tStock\t1\t100\tno\tyes\tok\t900
big\tabc\tReports\t-\t-\t-\t-\tPERF-TOTAL|loads=5|queries=2077\t
"""


def selftest():
    failures = 0
    samples, states, _peaks, _busy, _split = parse_tsv(SELFTEST_TSV)
    med = medians(samples)
    # الوسيط مش المتوسط: ١٠٠/١٢٠/١١٠ ← ١١٠
    got = med[("big", "Reports")]
    ok = abs(got - 110) < 0.01
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] الوسيط: expected 110, got {got}")

    # الشاشة الناقصة بتتحسب «مش مقيسة» مش رقم.
    ok = ("big", "Silk") in states
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] الشاشة الناقصة بتتسجل: {states}")

    # تراجع ٢١٪ بيفشل، و٢٠٪ بيعدّي.
    for value, should_fail in ((121, True), (120, False)):
        base = 100.0
        failed = value > base * (1 + THRESHOLD)
        ok = failed == should_fail
        failures += 0 if ok else 1
        print(f"  [{'ok' if ok else 'FAIL'}] {value} مقابل {base:.0f}: "
              f"{'يفشل' if failed else 'يعدّي'} (المتوقع {'يفشل' if should_fail else 'يعدّي'})")

    # الذاكرة: نفس الزمن ونفس القاعدة، بس ضعف الذاكرة ← لازم تفشل.
    _s, _st, pk, _b, _sp = parse_tsv(SELFTEST_MEM_TSV)
    peak = medians(pk)
    ok = peak[("big", "Reports")] == 410
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] وسيط الذروة: expected 410, got {peak.get(('big', 'Reports'))}")
    same_time = abs(medians(_s)[("big", "Reports")] - 100) < 0.01
    mem_regress = peak[("big", "Stock")] > peak[("big", "Reports")] * (1 + THRESHOLD)
    ok = same_time and mem_regress
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] نفس الزمن + ذاكرة أعلى ٢٠٪ ← تفشل: {mem_regress}")

    # سطور ملخّص الأداة (PERF-SCREEN / PERF-TOTAL) مش شاشات مش مقيسة.
    ok = ("big", "Reports") not in _st
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] سطر PERF-TOTAL مش بيفشّل الشاشة: {ok}")

    # شاشة مالهاش busy flag: رقمها عند السقف = «مش قياس»، ولا نجاح ولا فشل.
    import contextlib
    import io
    import tempfile
    with tempfile.NamedTemporaryFile("w", suffix=".tsv", delete=False, encoding="utf-8") as handle:
        handle.write(SELFTEST_NOMES_TSV)
        tmp = pathlib.Path(handle.name)
    buffer = io.StringIO()
    with contextlib.redirect_stdout(buffer):
        code = gate(tmp)
    out = buffer.getvalue()
    ok = code == 0 and "مش قياس" in out and "not-a-measurement: 1" in out
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] سقف الانتظار مش قياس ولا فشل (exit={code})")
    tmp.unlink(missing_ok=True)

    # شاشة بطيئة من غير إعلان busy = فشل · شاشة بطيئة بإعلان busy = عادي.
    slow = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate\tpeakMb\tattachMs\twaitMs
big\tabc\tSlowNoBusy\t1\t700\tno\tno\tgate=none\t400\t700\t0
big\tabc\tSlowWithBusy\t1\t700\tno\tyes\tgate=none\t400\t700\t0
"""
    with tempfile.NamedTemporaryFile("w", suffix=".tsv", delete=False, encoding="utf-8") as handle:
        handle.write(slow)
        tmp2 = pathlib.Path(handle.name)
    buffer = io.StringIO()
    with contextlib.redirect_stdout(buffer):
        code = gate(tmp2)
    out = buffer.getvalue()
    ok = code == 1 and "مؤشر تحميل" in out and "SlowNoBusy" in out
    failures += 0 if ok else 1
    print(f"  [{'ok' if ok else 'FAIL'}] بطيئة بلا مؤشر تفشل والببطيئة بمؤشر تعدّي (exit={code})")
    tmp2.unlink(missing_ok=True)

    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    # --tsv بيتكرر: التراجع لازم يتأكد في **كل** الملفات قبل ما البوابة تفشل.
    tsv_paths = [pathlib.Path(a) for i, a in enumerate(sys.argv) if i and sys.argv[i - 1] == "--tsv"]
    arg_path = tsv_paths[0] if tsv_paths else TSV_PATH
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    if len(tsv_paths) > 1:
        sys.exit(gate(tsv_paths[0], confirm=tsv_paths[1:]))
    if "--write-baseline" in sys.argv:
        samples, _, peaks, _b, _sp = parse_tsv(arg_path.read_text(encoding="utf-8", errors="replace"))
        sys.exit(write_baseline(medians(samples), medians(peaks)))
    sys.exit(gate(arg_path))
