#!/usr/bin/env python3
"""جاردر أنواع موارد XAML — يمنع الكراش اللي بيعدّي الـbuild.

المشكلة: `<GradientStop Color="{StaticResource AuthGreen}" />` و`AuthGreen` معرّف
`SolidColorBrush` مش `Color`. الكمبايلر مش بيقول حاجة، والبرنامج بيموت وقت
`Window.Show()` برسالة مضلّلة (`'#FF2F9169' is not a valid value for property 'Color'`).

السكربت بيقرا تعريفات الموارد من `Theme/` ومن كل ملف XAML نفسه، وبيطابق كل
`{StaticResource}` على نوع الخاصية اللي بتستقبله:

  Color                                    ← لازم Color
  Background/Foreground/Fill/Stroke/...    ← لازم Brush
  FontSize/Height/Width/Opacity/...        ← لازم Double (Brush هنا غلط)

المورد اللي مش معرّف في الملفات المفحوصة بيتخطّى (مش false positive).

كود الخروج 1 لو فيه مخالفة، مع `file:line: property ← resource (defined as X, expected Y)`.
"""

from __future__ import annotations

import re
import sys

# ويندوز بيشغّل بايثون بمخرَج cp1252 افتراضيًا، والرسايل هنا عربية — من غير السطرين دول
# السكربت بيموت بـUnicodeEncodeError ويرجع 1، يعني البوابة بتفشل على سكربت سليم.
for _stream in (sys.stdout, sys.stderr):
    if hasattr(_stream, "reconfigure"):
        _stream.reconfigure(encoding="utf-8", errors="replace")
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WPF = ROOT / "src" / "AllamErp.Wpf"

BRUSH_TYPES = {
    "SolidColorBrush", "LinearGradientBrush", "RadialGradientBrush",
    "DrawingBrush", "ImageBrush", "VisualBrush", "Brush",
}

# خاصية بتاخد Color
COLOR_PROPS = {"Color"}

# خاصية بتاخد Brush
BRUSH_PROPS = {
    "Background", "Foreground", "Fill", "Stroke", "BorderBrush", "CaretBrush",
    "SelectionBrush", "OpacityMask", "StrokeBrush", "TrackBrush",
}

# خاصية بتاخد Double — مورد Brush/Color عليها غلط
# CornerRadius مش هنا: نوعه CornerRadius (struct) مش Double، وهو سليم كده.
DOUBLE_PROPS = {
    "FontSize", "Height", "Width", "Opacity", "MinWidth", "MinHeight",
    "MaxWidth", "MaxHeight", "StrokeThickness",
}

DEFINITION = re.compile(r'<(?P<type>[A-Za-z:][\w:.]*)\s[^>]*x:Key="(?P<key>[^"]+)"')
USAGE = re.compile(r'(?P<prop>[A-Za-z.][\w.]*)="\{StaticResource\s+(?P<key>[^}]+?)\s*\}"')
SETTER = re.compile(r'<Setter\s+Property="(?P<prop>[A-Za-z.][\w.]*)"\s+Value="\{StaticResource\s+(?P<key>[^}]+?)\s*\}"')


def normalize_type(raw: str) -> str:
    return raw.split(":")[-1]


def scan_definitions(paths):
    """key -> (type, file) من كل القواميس. لو نفس المفتاح متكرر، الأول بيفوز."""
    definitions = {}
    for path in paths:
        text = path.read_text(encoding="utf-8", errors="replace")
        for match in DEFINITION.finditer(text):
            key = match.group("key")
            definitions.setdefault(key, (normalize_type(match.group("type")), path))
    return definitions


def expected_for(prop: str) -> set[str] | None:
    name = prop.split(".")[-1]
    if name in COLOR_PROPS:
        return {"Color"}
    if name in BRUSH_PROPS:
        return BRUSH_TYPES
    if name in DOUBLE_PROPS:
        return {"Double", "sys:Double", "Int32"}
    return None


def check_file(path: Path, definitions) -> list[str]:
    problems = []
    text = path.read_text(encoding="utf-8", errors="replace")
    lines = text.splitlines()

    for number, line in enumerate(lines, start=1):
        for pattern in (USAGE, SETTER):
            for match in pattern.finditer(line):
                prop = match.group("prop")
                key = match.group("key")
                allowed = expected_for(prop)
                if allowed is None:
                    continue

                found = definitions.get(key)
                if found is None:
                    continue  # مش معرّف في الملفات دي — مش شغلنا

                actual = found[0]
                if actual in allowed:
                    continue

                problems.append(
                    f"{path.relative_to(ROOT)}:{number}: {prop} ← {key} "
                    f"(معرّف {actual}، والمطلوب {'/'.join(sorted(allowed))})"
                )

    return problems


def main() -> int:
    if not WPF.is_dir():
        print(f"مش لاقي {WPF}", file=sys.stderr)
        return 2

    xaml_files = sorted(WPF.rglob("*.xaml"))
    definitions = scan_definitions(xaml_files)

    problems = []
    for path in xaml_files:
        problems.extend(check_file(path, definitions))

    if problems:
        print("مخالفات أنواع موارد XAML — دي بتعدّي الـbuild وبتكراش وقت الرندر:")
        for problem in problems:
            print("  " + problem)
        return 1

    print(f"أنواع موارد XAML سليمة ({len(xaml_files)} ملف).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
