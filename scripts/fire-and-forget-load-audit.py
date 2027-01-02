#!/usr/bin/env python3
"""تحميل بيتشغّل ومحدش بيستنى نتيجته: `_ = LoadAsync()` بيسيب أي استثناء في Task محدش بيقراه.

النتيجة إن الشاشة تفضل فاضية أو ببيانات قديمة، والمستخدم مش عارف ليه. الطريق الصح
`UiTask.Fire(...)` — بيمسك الاستثناء ويعرضه في بانر الشل برقم مرجعي.

البوابة بتفشل على **الجديد بس**: أي `_ = Load/Reload/Refresh...Async` مش في البيسلاين.
"""
from __future__ import annotations

import argparse
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "src" / "AllamErp.Wpf"
BASELINE = pathlib.Path(__file__).resolve().parent / "fire-and-forget-baseline.txt"

# `_ = X();` أو `_ = obj.X();` حيث X تحميل/إعادة تحميل — مش ShowLoadingVisualAfterDelayAsync
CALL = re.compile(r"_\s*=\s*(?:[\w\.]*\.)?((?:Load|Reload|Refresh)\w*Async)\s*\(")


def load_baseline() -> dict[str, str]:
    out: dict[str, str] = {}
    if not BASELINE.exists():
        return out
    for raw in BASELINE.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        parts = [part.strip() for part in line.split("|")]
        if len(parts) >= 2:
            out[f"{parts[0]} | {parts[1]}"] = parts[2] if len(parts) > 2 else ""
    return out


def scan() -> list[tuple[str, str, str]]:
    hits: list[tuple[str, str, str]] = []
    for cs in sorted(SRC.rglob("*.cs")):
        if any(part in {"obj", "bin"} for part in cs.parts):
            continue
        rel = cs.relative_to(ROOT).as_posix()
        for number, line in enumerate(cs.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            if line.lstrip().startswith("//"):
                continue  # سطر توضيحي مش كود
            match = CALL.search(line)
            if match:
                hits.append((rel, match.group(1), f"{rel}:{number}"))
    return hits


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--gate", action="store_true")
    args = ap.parse_args()

    hits = scan()
    baseline = load_baseline()
    keys = {f"{path} | {call}" for path, call, _ in hits}
    new = [(path, call, where) for path, call, where in hits if f"{path} | {call}" not in baseline]
    fixed = [key for key in baseline if key not in keys]

    print(f"`_ = Load...Async` في الكود: {len(hits)} · في البيسلاين: {len(hits) - len(new)} · جديدة: {len(new)}")
    for path, call, where in new:
        print(f"  جديد  {where}  →  _ = {call}()   (استخدم UiTask.Fire)")
    for key in sorted(fixed):
        print(f"  اتحل  {key}  (شيل السطر من البيسلاين)")

    if not args.gate:
        return 0
    return 1 if new else 0


if __name__ == "__main__":
    sys.exit(main())
