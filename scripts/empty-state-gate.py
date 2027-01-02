#!/usr/bin/env python3
"""بوابة «الحالة الفاضية»: كل شاشة فيها قايمة لازم يكون فيها رد فعل لما القايمة تبقى فاضية.

السبب: شبكة/قايمة فاضية من غير سطر ولا زر بتقرأ كإن الشاشة عطلانة، مش كإن مفيش داتا.
البوابة بتفشل على **الجديد بس**: أي شاشة في البيسلاين معناها «عرفناها وقررنا نسيبها لسبب
مكتوب» — مش «مش عيب». شيل السطر لما تصلح الشاشة.

الاستخدام:
    python3 scripts/empty-state-gate.py            # تقرير
    python3 scripts/empty-state-gate.py --gate     # يفشل على الجديد
    python3 scripts/empty-state-gate.py --write    # يكتب البيسلاين الحالي (للمراجعة اليدوية)
"""
from __future__ import annotations

import argparse
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SCREENS = ROOT / "src" / "AllamErp.Wpf" / "Views" / "Screens"
BASELINE = pathlib.Path(__file__).resolve().parent / "empty-state-baseline.txt"

# قايمة = أي ItemsSource مربوط بمجموعة من الـViewModel
LIST_RE = re.compile(r'ItemsSource="\{Binding ([^"}]+)\}"')

# أي إشارة إن الشاشة بتقول «فاضي» للمستخدم بأي شكل من الأشكال المعتمدة
SIGNAL_RES = (
    re.compile(r"<(?:\w+:)?EmptyState\b"),            # الكنترول الموحّد
    re.compile(r"Converter=\{StaticResource EmptyCollection\}"),  # نص/بوردر بيظهر على Count=0
    re.compile(r'x:Name="\w*Empty\w*"', re.I),        # بلوك مسمّى (النمط القديم)
    re.compile(r"لا توجد|مفيش|لسه مفيش|ابدأ بإضافة"),  # نص عربي بيقولها
)


def load_baseline(path: pathlib.Path) -> dict[str, str]:
    """screen.xaml -> سبب مكتوب."""
    out: dict[str, str] = {}
    if not path.exists():
        return out
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        name, _, reason = line.partition("|")
        out[name.strip()] = reason.strip()
    return out


def scan() -> tuple[list[tuple[str, list[str]]], list[tuple[str, str]]]:
    """(مخالفات, سبب-الاستثناء) — مخالفة = شاشة فيها قايمة ومفيش أي إشارة فاضي."""
    violations: list[tuple[str, list[str]]] = []
    for xaml in sorted(SCREENS.glob("*.xaml")):
        text = xaml.read_text(encoding="utf-8", errors="replace")
        lists = LIST_RE.findall(text)
        if not lists:
            continue
        if any(rx.search(text) for rx in SIGNAL_RES):
            continue
        violations.append((xaml.name, lists))
    return violations, []


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--gate", action="store_true", help="يفشل على أي مخالفة جديدة")
    ap.add_argument("--write", action="store_true", help="يكتب البيسلاين من الوضع الحالي")
    args = ap.parse_args()

    violations, _ = scan()
    baseline = load_baseline(BASELINE)

    if args.write:
        lines = [
            "# شاشات فيها قايمة ومفيش حالة فاضية — كل سطر: الشاشة.xaml|السبب",
            "# سطر هنا معناه «عرفناها وقررنا نسيبها لسبب» — مش «مش عيب». شيل السطر لما تصلح الشاشة.",
            "# البوابة (--gate) بتفشل على أي شاشة جديدة مش موجودة هنا.",
        ]
        for name, _lists in violations:
            lines.append(f"{name}|")
        BASELINE.write_text("\n".join(lines) + "\n", encoding="utf-8")
        print(f"كتبت {len(violations)} سطر في {BASELINE.name} (محتاجين سبب لكل سطر)")
        return 0

    new = [(n, l) for n, l in violations if n not in baseline]
    fixed = [n for n in baseline if n not in {v[0] for v in violations}]

    print(f"شاشات فيها قايمة: {len(list(SCREENS.glob('*.xaml')))}")
    print(f"مخالفات: {len(violations)}  ·  في البيسلاين: {len(violations) - len(new)}  ·  جديدة: {len(new)}")
    for name, lists in new:
        print(f"  جديد  {name:44} ItemsSource={lists[:3]}")
    for name in sorted(fixed):
        print(f"  اتحل  {name:44} (شيل السطر من البيسلاين)")
    for name, _lists in violations:
        if name in baseline and not baseline[name]:
            print(f"  سبب ناقص  {name}")

    if not args.gate:
        return 0
    return 1 if new else 0


if __name__ == "__main__":
    sys.exit(main())
