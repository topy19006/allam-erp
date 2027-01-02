#!/usr/bin/env python3
"""بوابة الأداء: رقم لكل شاشة، وفشل لو شاشة تراجعت أكتر من ٢٠٪ عن خط الأساس.

المدخل: `perf/entry.tsv` اللي بيطلعه `perf-entry.yml` (الأعمدة: db · seed · شاشة · دخول ·
readyMs · busy · sawBusy · الحالة). الرقم المعتمد لكل شاشة = **الوسيط** مش أول دخول:
تشغيل واحد مش دليل.

المنهج (لازم يتكتب مع الرقم، وإلا الرقم مش قابل للمقارنة):
  * الرقم = الوسيط لزمن «الشاشة جاهزة» (readyMs) لكل الدخولات الصالحة لنفس الشاشة ونفس القاعدة.
  * الأساس = نفس الشاشة على نفس حجم البيانات (`perf-baseline.json`).
  * الشاشة اللي مالهاش سطر في خط الأساس = «جديد» — بيتسجل، مش بيفشل.
  * شاشة حالتها `missing` / `INVALID` = **فشل**: شاشة بتتقاس على قاعدة مش متاحة أو مفيش
    سطور PERF معناها إن رقمها مش موجود — وده بالظبط العطل اللي ضيّع ٦ شاشات قبل كده.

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


def parse_tsv(text: str):
    """(db, screen) → [readyMs…] لكل الدخولات الرقمية، وحالة كل شاشة."""
    samples, states = {}, {}
    for line in text.splitlines():
        parts = line.split("\t")
        if len(parts) < 5 or parts[0] == "db":
            continue
        db, screen, entry, ready = parts[0].strip(), parts[2].strip(), parts[3].strip(), parts[4].strip()
        state = parts[7].strip() if len(parts) > 7 else ""
        if not screen:
            continue
        key = (db, screen)
        if ready.replace(".", "", 1).isdigit() and entry.isdigit():
            samples.setdefault(key, []).append(float(ready))
        elif state and state not in ("ok", "-"):
            states[key] = state
    return samples, states


def medians(samples):
    return {key: statistics.median(values) for key, values in samples.items() if values}


def load_baseline():
    if not BASELINE.exists():
        return {}
    try:
        raw = json.loads(BASELINE.read_text(encoding="utf-8"))
    except json.JSONDecodeError:
        return {}
    return {tuple(k.split("|", 1)): float(v) for k, v in raw.items()}


def write_baseline(med):
    payload = {f"{db}|{screen}": round(value, 1) for (db, screen), value in sorted(med.items())}
    BASELINE.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"baseline written: {len(payload)} screens -> {BASELINE.relative_to(ROOT)}")
    return 0


def gate(path: pathlib.Path):
    if not path.exists():
        print(f"  [missing-input] مفيش ملف أرقام: {path}")
        return 1
    samples, states = parse_tsv(path.read_text(encoding="utf-8", errors="replace"))
    med = medians(samples)
    baseline = load_baseline()

    rows, regressions, broken = [], [], []
    for key, value in sorted(med.items()):
        db, screen = key
        base = baseline.get(key)
        if base is None:
            verdict = "جديد"
        elif value > base * (1 + THRESHOLD):
            verdict = f"تراجع +{(value / base - 1) * 100:.0f}%"
            regressions.append((screen, base, value))
        else:
            verdict = f"تمام ({(value / base - 1) * 100:+.0f}%)" if base else "تمام"
        rows.append((screen, db, value, base, verdict))
    for key, state in sorted(states.items()):
        broken.append((key[1], state))

    print(f"screens: {len(rows)}   baseline: {len(baseline)}   regressions: {len(regressions)}   "
          f"not-measured: {len(broken)}")
    print("| الشاشة | القاعدة | الوسيط ms | خط الأساس | الحكم |")
    print("|---|---|---|---|---|")
    for screen, db, value, base, verdict in rows:
        print(f"| {screen} | {db} | {value:.0f} | {base if base is not None else '—'} | {verdict} |")
    for screen, state in broken:
        print(f"| {screen} | — | — | — | **مش مقيس: {state}** |")
    return 1 if (regressions or broken) else 0


SELFTEST_TSV = """db\tseed\tscreen\tentry\treadyMs\tbusy\tsawBusy\tstate
big\tabc\tReports\t1\t100\tno\tyes\tok
big\tabc\tReports\t2\t120\tno\tyes\tok
big\tabc\tReports\t3\t110\tno\tyes\tok
big\tabc\tVatReturn\t1\t300\tno\tyes\tok
big\tabc\tVatReturn\t2\t900\tno\tyes\tok
big\tabc\tSilk\t1\t-\t-\t-\tmissing
"""


def selftest():
    failures = 0
    samples, states = parse_tsv(SELFTEST_TSV)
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

    print(f"selftest: {'passed' if failures == 0 else f'{failures} failed'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    arg_path = pathlib.Path(sys.argv[sys.argv.index("--tsv") + 1]) if "--tsv" in sys.argv else ROOT / "perf" / "entry.tsv"
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    if "--write-baseline" in sys.argv:
        samples, _ = parse_tsv(arg_path.read_text(encoding="utf-8", errors="replace"))
        sys.exit(write_baseline(medians(samples)))
    sys.exit(gate(arg_path))
