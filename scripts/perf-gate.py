#!/usr/bin/env python3
"""بوابة الأداء: رقم لكل شاشة، وفشل لو شاشة تراجعت أكتر من ٢٠٪ عن خط الأساس.

المدخل: `perf/entry.tsv` اللي بيطلعه `perf-entry.yml` (الأعمدة: db · seed · شاشة · دخول ·
readyMs · busy · sawBusy · الحالة). الرقم المعتمد لكل شاشة = **الوسيط** مش أول دخول:
تشغيل واحد مش دليل.

المنهج (لازم يتكتب مع الرقم، وإلا الرقم مش قابل للمقارنة):
  * الرقم = الوسيط لزمن «الشاشة جاهزة» (readyMs) لكل الدخولات الصالحة لنفس الشاشة ونفس القاعدة.
  * الأساس = نفس الشاشة على نفس حجم البيانات (`perf-baseline.json`).
  * الشاشة اللي مالهاش سطر في خط الأساس = «جديد» — بيتسجل، مش بيفشل.
  * الذاكرة: نفس القاعدة على ذروة الـworking set (`peakMb`، العمود ٩ الاختياري) — شاشة
    بترجع لنفس الزمن وبتضاعف الذاكرة هي تراجع، والبوابة بتفشل عليها.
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
    """(db, screen) → [readyMs…] لكل الدخولات الرقمية، وحالة كل شاشة."""
    samples, states, peaks = {}, {}, {}
    for line in text.splitlines():
        parts = line.split("\t")
        if len(parts) < 5 or parts[0] == "db":
            continue
        db, screen, entry, ready = parts[0].strip(), parts[2].strip(), parts[3].strip(), parts[4].strip()
        state = parts[7].strip() if len(parts) > 7 else ""
        if not screen:
            continue
        key = (db, screen)
        peak = parts[8].strip() if len(parts) > 8 else ""
        if ready.replace(".", "", 1).isdigit() and entry.isdigit():
            samples.setdefault(key, []).append(float(ready))
            if peak.replace(".", "", 1).isdigit():
                peaks.setdefault(key, []).append(float(peak))
        elif state.startswith(("PERF-SCREEN|", "PERF-TOTAL|")):
            # سطور ملخّص الأداة بتتحط في نفس الجدول — دي مش حالة شاشة، ومش دليل إن
            # الشاشة مش مقيسة. عدّها كـ«مش مقيس» كان بيفشّل البوابة على كود سليم.
            continue
        elif state and state not in ("ok", "-"):
            states[key] = state
    return samples, states, peaks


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
        key = tuple(k.split("|", 1))
        if isinstance(v, dict):
            out[key] = (float(v["ms"]), float(v["peakMb"]) if v.get("peakMb") is not None else None)
        else:
            out[key] = (float(v), None)
    return out


def write_baseline(med, peak=None):
    peak = peak or {}
    payload = {
        f"{db}|{screen}": {
            "ms": round(value, 1),
            "peakMb": round(peak[(db, screen)], 0) if (db, screen) in peak else None,
        }
        for (db, screen), value in sorted(med.items())
    }
    BASELINE.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"baseline written: {len(payload)} screens -> {BASELINE.relative_to(ROOT)}")
    return 0


def gate(path: pathlib.Path):
    if not path.exists():
        print(f"  [missing-input] مفيش ملف أرقام: {path}")
        return 1
    samples, states, peaks = parse_tsv(path.read_text(encoding="utf-8", errors="replace"))
    med, peak = medians(samples), medians(peaks)
    baseline = load_baseline()
    known = known_screens()

    rows, regressions, broken = [], [], []
    for key, value in sorted(med.items()):
        db, screen = key
        base_ms, base_peak = baseline.get(key, (None, None))
        if base_ms is None:
            verdict = "جديد"
        elif value > base_ms * (1 + THRESHOLD):
            verdict = f"تراجع +{(value / base_ms - 1) * 100:.0f}%"
            regressions.append((screen, base_ms, value))
        else:
            verdict = f"تمام ({(value / base_ms - 1) * 100:+.0f}%)"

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
        rows.append((screen, db, value, base_ms, mem_cell, verdict))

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
          f"not-measured: {len(broken)}")
    print("| الشاشة | القاعدة | الوسيط ms | خط الأساس | الذروة MB | الحكم |")
    print("|---|---|---|---|---|---|")
    for screen, db, value, base_ms, mem_cell, verdict in rows:
        print(f"| {screen} | {db} | {value:.0f} | {base_ms if base_ms is not None else '—'} | {mem_cell} | {verdict} |")
    for screen, state, where in broken:
        print(f"| {screen} | — | — | — | — | **مش مقيس: {state}** — {where} |")
    return 1 if (regressions or broken) else 0


SELFTEST_TSV = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate
big\tabc\tReports\t1\t100\tno\tyes\tok
big\tabc\tReports\t2\t120\tno\tyes\tok
big\tabc\tReports\t3\t110\tno\tyes\tok
big\tabc\tVatReturn\t1\t300\tno\tyes\tok
big\tabc\tVatReturn\t2\t900\tno\tyes\tok
big\tabc\tSilk\t1\t-\t-\t-\tmissing
big\tabc\tNotAScreen\t1\t-\t-\t-\tINVALID
"""

SELFTEST_MEM_TSV = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate\tpeakMb
big\tabc\tReports\t1\t100\tno\tyes\tok\t400
big\tabc\tReports\t2\t100\tno\tyes\tok\t420
big\tabc\tStock\t1\t100\tno\tyes\tok\t900
big\tabc\tReports\t-\t-\t-\t-\tPERF-TOTAL|loads=5|queries=2077\t
"""


def selftest():
    failures = 0
    samples, states, _peaks = parse_tsv(SELFTEST_TSV)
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
    _s, _st, pk = parse_tsv(SELFTEST_MEM_TSV)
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

    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    arg_path = pathlib.Path(sys.argv[sys.argv.index("--tsv") + 1]) if "--tsv" in sys.argv else TSV_PATH
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    if "--write-baseline" in sys.argv:
        samples, _, peaks = parse_tsv(arg_path.read_text(encoding="utf-8", errors="replace"))
        sys.exit(write_baseline(medians(samples), medians(peaks)))
    sys.exit(gate(arg_path))
