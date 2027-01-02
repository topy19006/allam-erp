#!/usr/bin/env python3
"""RTL / Arabic-UI lint for the WPF XAML.

Guards the defects the screen audit found so they cannot come back:

  ERROR  latin-text   user-visible literal that is Latin-only inside the Arabic UI
                      (Text / Header / Content / ToolTip / PlaceholderText)
  ERROR  clip-risk    TextWrapping=NoWrap on a fixed-width TextBlock without TextTrimming
  INFO   number-align DataGrid column bound to a money/qty field without the numeric style
  INFO   date-format  DataGrid column bound to a date field without a dd/MM/yyyy format
  ERROR  bidi-slash   C# interpolated "x / y" shown in Arabic without an explicit LTR isolate
                      (the bidi algorithm reorders it: «0 / 11» reads as «11 / 0»)
  ERROR  header-fit   DataGrid column header wider than the column's fixed Width
  INFO   text-clip    fixed-width text column with neither MinWidth nor TextTrimming

Only the ERROR rules fail the build. The two INFO rules are reported as notes:
the ViewModels often pre-format those strings, so they cannot be judged from XAML alone.

Run from the repository root:  python scripts/xaml-rtl-audit.py
Exit code 1 when an ERROR is found, so CI blocks the regression.
"""
import pathlib
import re
import sys

# Windows CI runners default the console to cp1252, and the report prints Arabic column
# headers — without this the script dies with UnicodeEncodeError and fails the build.
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

root = pathlib.Path("src/AllamErp.Wpf")
if not root.exists():
    print("run me from the repository root")
    sys.exit(2)

# Latin text that legitimately stays on screen: the product name, keyboard key caps,
# file types, units, provider field names the user copies from the provider itself,
# and the deliberate English quote block (LTR by design).
ALLOWED_LATIN = {
    "TEXTILE ERP",
    "TEXTILE ERP · إدارة مصانع الملابس",
    "AL", "TICKET", "ORDER REF", "FIN-02",
    "PNG · JPG", "PNG", "JPG", "TIFF", "PDF", "Excel", "Word", "CSV",
    "Ctrl K", "Esc", "Enter", "PIN", "°C",
    "Client ID", "Client Secret", "Phone Number ID", "WhatsApp Business API",
    "ETA", "VAT", "UUID", "HTTP", "SKU", "API", "DTF",
    "Description", "Qty", "Unit", "Total",  # العرض الإنجليزي في متابعة عروض الأسعار
}

NUMERIC_HINT = re.compile(
    r"(Amount|Price|Total|Qty|Quantity|Count|Cost|Salary|Balance|Debit|Credit|"
    r"Profit|Margin|Discount|Value|Paid|Due|Net|Gross|Weight|Meters|Rate|Percent|Pct)", re.I)
DATE_HINT = re.compile(r"(Date|Day|Due|Expiry|Deadline)", re.I)


# ---------------------------------------------------------------------------
# نوع الخاصية من الـViewModel: عمود مربوط على string معناه إن الرقم/التاريخ
# متنسّق قبل العرض (AppDate.DisplayFormat)، فملاحظة date-format عليه بتصرخ على السليم.
# بنقرا تعريفات الخصائص (والـrecord positional parameters) مرة واحدة.
# ---------------------------------------------------------------------------
PROPERTY_DECL = re.compile(
    r"\bpublic\s+(?:static\s+|readonly\s+|required\s+)*([\w\.<>\?\[\], ]+?)\s+(\w+)\s*(?:\{|=>|;|\()")
RECORD_DECL = re.compile(r"\brecord\s+\w+\s*\(([^)]*)\)", re.S)


def property_types():
    types = {}
    for cs in sorted(root.rglob("*.cs")):
        text = cs.read_text(encoding="utf-8", errors="replace")
        for match in PROPERTY_DECL.finditer(text):
            name, kind = match.group(2), match.group(1).strip()
            types.setdefault(name, set()).add(kind)
        for match in RECORD_DECL.finditer(text):
            for part in match.group(1).split(","):
                bits = part.split()
                if len(bits) >= 2:
                    types.setdefault(bits[-1].strip("?>"), set()).add(bits[-2])
    return types


PROPERTY_TYPES = property_types()


def only_string(name):
    """
    فيه تعريف string للخاصية = فيه ViewModel بينسّقها قبل العرض (AppDate.DisplayFormat)،
    والأداة مش بتعرف تربط ملف الشاشة بالـViewModel بتاعه من الـXAML لوحده — فبتسكت
    بدل ما تصرخ على السليم. العمود اللي خاصيته DateTime/DateOnly في كل تعريف بيفضل متبلّغ عنه.
    """
    kinds = PROPERTY_TYPES.get(name)
    return bool(kinds) and any(kind in ("string", "string?") for kind in kinds)

LITERAL_ATTR = re.compile(r'\b(Text|Header|Content|ToolTip|PlaceholderText)="([^"{][^"]*)"')
NO_WRAP = re.compile(r'TextWrapping="NoWrap"')
FIXED_WIDTH = re.compile(r'\bWidth="(\d+(?:\.\d+)?)"')

errors = []
notes = []


def err(path, line, code, message):
    errors.append((code, f"{path}:{line}: {message}"))


def note(path, line, code, message):
    notes.append((code, f"{path}:{line}: {message}"))


for path in sorted(root.rglob("*.xaml")):
    text = path.read_text(encoding="utf-8", errors="replace")
    lines = text.splitlines()
    rel = path.relative_to(root.parent)

    for i, line in enumerate(lines, 1):
        for m in LITERAL_ATTR.finditer(line):
            value = m.group(2).strip()
            if not value or value in ALLOWED_LATIN:
                continue
            # icon glyphs come in as &#xE721; entities; they are not text
            if not re.sub(r"&#x?[0-9A-Fa-f]+;", "", value).strip():
                continue
            # only flag when the value has Latin letters and no Arabic ones
            if re.search(r"[A-Za-z]", value) and not re.search(r"[\u0600-\u06FF]", value):
                err(rel, i, "latin-text", f'{m.group(1)}="{value}"')

        if NO_WRAP.search(line) and "TextTrimming" not in line:
            block = "\n".join(lines[max(0, i - 4):i + 4])
            if FIXED_WIDTH.search(line) or FIXED_WIDTH.search(block):
                err(rel, i, "clip-risk", "NoWrap + fixed Width without TextTrimming")

    for m in re.finditer(r"<DataGridTextColumn\b([\s\S]*?)/>", text):
        attrs = m.group(1)
        line = text[:m.start()].count("\n") + 1
        binding = re.search(r'Binding\s+([^,"}]*)', attrs)
        if not binding:
            continue
        prop = binding.group(1).split(".")[-1]
        header = re.search(r'Header="([^"]*)"', attrs)
        label = header.group(1) if header else prop
        if NUMERIC_HINT.search(prop) and "NumericColumn" not in attrs and "ElementStyle" not in attrs:
            note(rel, line, "number-align", f"column '{label}' ({prop}) without the numeric style")
        if DATE_HINT.search(prop) and "StringFormat" not in attrs and "AppDate" not in attrs \
                and "Converter" not in attrs and "NumericColumn" not in attrs \
                and not only_string(prop):
            note(rel, line, "date-format", f"column '{label}' ({prop}) without a dd/MM/yyyy format")

# ---------------------------------------------------------------------------
# bidi-slash: "x / y" مبني في C# من غير عزل اتجاه — RTL بيقلبه فيتقرا مقلوب.
# ---------------------------------------------------------------------------
CS_SLASH = re.compile(r"\}\s*/\s*\{")
CS_SKIP = ("Ltr(", "Isolate(", "Path.", ".pdf", ".png", ".http", "yyyy", "HH\\", "MM\\")
for cs in sorted(root.rglob("*.cs")):
    for i, line in enumerate(cs.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
        if not CS_SLASH.search(line):
            continue
        if any(skip in line for skip in CS_SKIP):
            continue
        err(cs.relative_to(root.parent), i, "bidi-slash",
            "«x / y» جوه نص عربي من غير عزل اتجاه — لفّه في ArFormat.Isolate أو MoneyFormat.Ltr")

# ---------------------------------------------------------------------------
# header-fit / text-clip على أعمدة النص
# ---------------------------------------------------------------------------
COLUMN_ANY = re.compile(r"<(?:[A-Za-z0-9_.]+:)?DataGrid(?:Text)?Column\b((?:(?!/>)[\s\S])*?)/?>")

def _text_width(value: str) -> float:
    w = 0.0
    for ch in value:
        if "\u0600" <= ch <= "\u06FF":
            w += 6.4
        elif ch.isupper():
            w += 7.4
        elif ch.isdigit():
            w += 6.6
        else:
            w += 6.0
    return w

for path in sorted(root.rglob("*.xaml")):
    text = path.read_text(encoding="utf-8", errors="replace")
    rel = path.relative_to(root.parent)
    for m in COLUMN_ANY.finditer(text):
        attrs = m.group(1)
        line = text[:m.start()].count("\n") + 1
        header = re.search(r'\bHeader="([^"]*)"', attrs)
        width = re.search(r'\bWidth="(\d+(?:\.\d+)?)"', attrs)
        if header and width:
            need = _text_width(header.group(1)) + 18
            if float(width.group(1)) < need * 0.87:   # هامش سماحية لقياس تقريبي
                err(rel, line, "header-fit",
                    f'عنوان «{header.group(1)}» محتاج ≈{int(need)}px والعمود Width={width.group(1)}')
        if "NumericCell" in attrs or not width:
            continue
        if "MinWidth" in attrs or "TextTrimming" in attrs:
            continue
        note(rel, line, "text-clip",
             f'عمود نص ثابت العرض ({width.group(1)}px) من غير MinWidth ولا TextTrimming')

print(f"XAML files: {len(list(root.rglob('*.xaml')))}   errors: {len(errors)}   notes: {len(notes)}")

if notes:
    print("\nnotes (not failing the build):")
    for code, message in notes[:40]:
        print(f"  [{code}] {message}")
    if len(notes) > 40:
        print(f"  ... and {len(notes) - 40} more")

if errors:
    print("\nERRORS:")
    for code, message in errors:
        print(f"  [{code}] {message}")

sys.exit(1 if errors else 0)
