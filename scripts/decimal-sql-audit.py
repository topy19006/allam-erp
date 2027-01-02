#!/usr/bin/env python3
"""بوابة حساب الأعمدة العشرية جوّه استعلامات SQL.

من إصدار ١٠، SQLite بيخزّن كل عمود decimal كعدد صحيح بوحدة ١٠^-٤ (٤ خانات).
EF بيحوّل الثوابت تلقائيًا، فالمقارنة والترتيب على العمود سليمين. اللي مش سليم هو
**الحساب بين عمودين** (ضرب/قسمة) — بيطلع بمقياس ×١٠^٨، والقسمة على عمود عشري
بتقسم بمقياس غلط. البوابة دي بتمنع المواضع دي قبل ما تدخل.

الاستخدام:
    python scripts/decimal-sql-audit.py          # تقرير
    python scripts/decimal-sql-audit.py --ci     # يفشل لو فيه موضع ممنوع
    python scripts/decimal-sql-audit.py --selftest   # اختبار البوابة نفسها
"""
import os
import re
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src")
TOOLS = os.path.join(ROOT, "tools")
SCAN_ROOTS = [SRC, TOOLS]
ENTITY_DIR = os.path.join(SRC, "AllamErp.Domain", "Entities")

DECIMAL_PROPERTY = re.compile(r"public\s+decimal\??\s+(\w+)\s*\{")
# معامل القياس اللي بيخلي الحساب صح: قسمة على 1m (بتتترجم /10000).
SCALE_DIVISION = re.compile(r"/\s*1m\b")
MULTIPLY_TWO_COLUMNS = re.compile(r"\b\w+\.(\w+)\s*\*\s*\w+\.(\w+)")
DIVIDE_BY_COLUMN = re.compile(r"/\s*\w+\.(\w+)")
FRACTIONAL_CONST = re.compile(r"(>=|<=|>|<)\s*(-?\d+\.\d+)\s*m\b")
CAST_TO_TEXT = re.compile(r"CAST\s*\([^)]*\.(\w+)[^)]*AS\s+TEXT", re.IGNORECASE)
LIKE_ON_COLUMN = re.compile(r"\b\w+\.(\w+)\s+LIKE\s", re.IGNORECASE)
# SQL خام بيقرا عمود عشري: أي جملة فيها SELECT/SUM/COALESCE ومذكور فيها عمود decimal.
RAW_SQL_HINT = re.compile(r"\b(SELECT|SUM\s*\(|COALESCE\s*\(|UPDATE|INSERT\s+INTO)\b", re.IGNORECASE)
RAW_SQL_SCALED = re.compile(r"/\s*(10000|100000000)(\.0)?\b")


def decimal_properties(root=None):
    props = set()
    directory = ENTITY_DIR if root is None else os.path.join(root, "AllamErp.Domain", "Entities")
    if not os.path.isdir(directory):
        return props
    for name in sorted(os.listdir(directory)):
        if not name.endswith(".cs"):
            continue
        with open(os.path.join(directory, name), encoding="utf-8") as handle:
            for match in DECIMAL_PROPERTY.finditer(handle.read()):
                props.add(match.group(1))
    return props


def rel(path, root=None):
    return os.path.relpath(path, ROOT if root is None else root).replace("\\", "/")


def statement(lines, index):
    start = index
    while start > 0 and ";" not in lines[start - 1]:
        start -= 1
    end = index
    while end < len(lines) - 1 and ";" not in lines[end]:
        end += 1
    return "".join(lines[start:end + 1])


QUERY_OPERATOR = re.compile(
    r"\.(Select|Sum|SumAsync|Where|OrderBy|OrderByDescending|GroupBy|Count|CountAsync|Any|"
    r"Average|Max|Min|First|FirstOrDefault|Single|SingleOrDefault|ToQueryString)\s*\(")


TERMINAL_OPERATOR = re.compile(
    r"\.(ToList|ToListAsync|ToDictionary|ToDictionaryAsync|ToArray|ToArrayAsync|SumAsync|CountAsync|"
    r"FirstAsync|FirstOrDefaultAsync|SingleAsync|SingleOrDefaultAsync|AnyAsync|AllAsync|MaxAsync|"
    r"MinAsync|AverageAsync|ToQueryString)\s*\(")


def is_query_block(line, block):
    """السطر ده جوه استعلام EF بيتنفّذ في القاعدة؟ (مش حساب في الذاكرة في initializer أو بعد ToList)

    الشرط: السطر نفسه فيه عامل استعلام (Select/Sum/Where/…)، والمكان حواليه فيه DbContext.
    كده `new StockMovement { TotalCost = line.Qty * item.AvgCost }` مش بيتمسك — ده حساب C#.
    """
    if not QUERY_OPERATOR.search(line):
        return False
    if not ("_db." in block or "IQueryable" in block or "FromSql" in block):
        return False
    # لازم الاستعلام يتنفّذ في القاعدة: فيه عملية نهائية async/ToList في نفس الجملة.
    # من غيرها الحساب في الذاكرة (مثلاً transfer.Lines.Sum(...) على كائن محمّل).
    return bool(TERMINAL_OPERATOR.search(block))



def raw_sql_violations(props, root):
    """قراءة عمود عشري بـSQL خام من غير قسمة على ١٠٠٠٠ — بترجّع الرقم ×١٠^٤."""
    hits = []
    for base, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ('Migrations', 'bin', 'obj')]
        for name in files:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(base, name)
            with open(path, encoding="utf-8") as handle:
                text = handle.read()
            if not RAW_SQL_HINT.search(text):
                continue
            for match in re.finditer(r'"""(.*?)"""', text, re.DOTALL):
                sql = match.group(1)
                line = text[:match.start()].count("\n") + 1
                if not RAW_SQL_HINT.search(sql):
                    continue
                mentioned = [prop for prop in props if re.search(r"\b" + re.escape(prop) + r"\b", sql)]
                if not mentioned:
                    continue
                if RAW_SQL_SCALED.search(sql):
                    continue
                # استثناء مكتوب وموضّح: "raw-sql-ok: <السبب>" قبل الجملة بثلاث سطور على الأكثر.
                window = text[max(0, match.start() - 400):match.start()]
                if "raw-sql-ok" in window:
                    continue
                if re.search(r"SET\s+\w+\s*=\s*\w+\s*(WHERE|;|$)", sql, re.IGNORECASE) and not re.search(
                        r"SUM\s*\(|\+|\*", sql):
                    continue
                hits.append((rel(path, ROOT), line, "قراءة عمود عشري بـSQL خام من غير قسمة على ١٠٠٠٠",
                             "الأعمدة العشرية مخزّنة عدد صحيح ×١٠^٤، فـSUM/SELECT الخام بيرجّع الرقم ×١٠^٤. "
                             "اقسم على ١٠٠٠٠ (أو استخدم EF عشان يحوّل تلقائيًا).",
                             " ".join(sql.split())[:160]))
    return hits

def find_violations(props, source_root=None):
    root = SRC if source_root is None else source_root
    violations = []
    for base, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ('Migrations', 'bin', 'obj')]
        for name in files:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(base, name)
            with open(path, encoding="utf-8") as handle:
                lines = handle.readlines()
            for index, line in enumerate(lines):
                stripped = line.strip()
                if stripped.startswith("//") or stripped.startswith("///"):
                    continue

                block = statement(lines, index)
                if not is_query_block(line, block):
                    continue

                scaled = bool(SCALE_DIVISION.search(block))

                for match in MULTIPLY_TWO_COLUMNS.finditer(line):
                    if match.group(1) in props and match.group(2) in props and not scaled:
                        violations.append((
                            rel(path, ROOT if source_root is None else source_root), index + 1,
                            "ضرب بين عمودين عشريين جوه SQL من غير معامل القياس",
                            "الحاصل بيطلع ×١٠^٨ (كل عمود مخزّن ×١٠^٤). اقسم الناتج على 1m، "
                            "أو حوّل كل عامل لـdouble واقسمه على RoundingPolicy.SqlStorageScale.",
                            stripped[:160]))
                for match in DIVIDE_BY_COLUMN.finditer(line):
                    if match.group(1) in props and not scaled:
                        violations.append((
                            rel(path, ROOT if source_root is None else source_root), index + 1,
                            "قسمة على عمود عشري من غير معامل القياس",
                            "القسمة على عمود مخزّن ×١٠^٤ بترجّع رقم أصغر ١٠٠٠٠ مرة. اضرب في 1m "
                            "قبلها أو اقسم على RoundingPolicy.SqlStorageScale بعد التحويل لـdouble.",
                            stripped[:160]))
                for match in FRACTIONAL_CONST.finditer(line):
                    before = line[:match.start()]
                    column = re.search(r"(\w+)\.(\w+)\s*$", before)
                    if column and column.group(2) in props:
                        violations.append((
                            rel(path, ROOT if source_root is None else source_root), index + 1,
                            "مقارنة عمود عشري بثابت كسري في SQL",
                            "الثابت الكسري لازم يتحوّل بمعامل التخزين. لو الاستعلام EF عادي ده بيحصل "
                            "تلقائيًا؛ لو SQL خام اكتب القيمة بالوحدة (×١٠^٤) صريحة.",
                            stripped[:160]))
                for match in CAST_TO_TEXT.finditer(line):
                    if match.group(1) in props:
                        violations.append((
                            rel(path, ROOT if source_root is None else source_root), index + 1,
                            "تحويل عمود عشري لنص جوه SQL",
                            "العمود مخزّن عدد صحيح — تحويله لنص بيرجّع الرقم الخام ×١٠^٤، وأي مقارنة "
                            "نصية بعدها غلط. قارن كأرقام.",
                            stripped[:160]))
                for match in LIKE_ON_COLUMN.finditer(line):
                    if match.group(1) in props:
                        violations.append((
                            rel(path, ROOT if source_root is None else source_root), index + 1,
                            "مقارنة LIKE على عمود عشري",
                            "العمود عدد صحيح مش نص؛ LIKE عليه بيقارن الرقم الخام ×١٠^٤. "
                            "استخدم مقارنة رقمية.",
                            stripped[:160]))
    unique = {}
    for item in violations:
        unique[(item[0], item[1], item[2])] = item
    return list(unique.values())


SELFTEST_CASES = [
    ("bad_product", 'var v = await _db.StockBalances.Select(b => b.Qty * b.AvgCost).SumAsync();', True),
    ("good_product", 'var v = await _db.StockBalances.Select(b => b.Qty * b.AvgCost / 1m).SumAsync();', False),
    ("bad_divide", 'var v = await _db.Invoices.Select(i => i.Total / i.Paid).FirstAsync();', True),
    ("good_double", 'var v = await _db.StockBalances.Select(b => (double)b.Qty * (double)b.AvgCost).SumAsync();', False),
    ("bad_like", 'var v = await _db.Invoices.Where(i => i.Total LIKE "9%").ToListAsync();', True),
    ("bad_cast", 'var v = await _db.Invoices.Select(i => CAST(i.Total AS TEXT)).ToListAsync();', True),
    ("ok_compare", 'var v = await _db.StockBalances.Where(b => b.Qty > 0m).ToListAsync();', False),
    ("ok_order", 'var v = await _db.Invoices.OrderByDescending(i => i.Total).ToListAsync();', False),
    ("bad_fraction", 'var v = await _db.StockBalances.Where(b => b.Qty > 0.5m).ToListAsync();', True),
]


def selftest():
    import tempfile
    failures = 0
    props = {"Qty", "AvgCost", "Total", "Paid"}
    for name, snippet, should_fail in SELFTEST_CASES:
        with tempfile.TemporaryDirectory() as tmp:
            src = os.path.join(tmp, "src", "Probe")
            os.makedirs(src)
            with open(os.path.join(src, "Probe.cs"), "w", encoding="utf-8") as handle:
                handle.write("class Probe {\n    async Task Run() {\n        " + snippet + "\n    }\n}\n")
            found = find_violations(props, os.path.join(tmp, "src"))
        failed = len(found) > 0
        ok = failed == should_fail
        if not ok:
            failures += 1
        print(("  ✅ " if ok else "  ❌ ") + name + (" (لازم تفشل)" if should_fail else " (لازم تعدّي)"))

    if failures:
        print(f"اختبار البوابة: {failures} حالة غلط")
        return 1
    print(f"اختبار البوابة: {len(SELFTEST_CASES)} حالة كلها صح")
    return 0



# ===== قاعدة الضرب جوّه استعلام =====
# الأعمدة العشرية متخزنة على SQLite كأعداد صحيحة ×١٠^٤ (DecimalScaleConverter)، فـ`a * b`
# جوّه استعلام EF بيتنفّذ على القيم المخزّنة ويرجع ×١٠^٨؛ المحوّل بيقسم مرة واحدة وقت القراءة
# فيفضل ×١٠^٤. القاعدة الموثّقة في ModelConventions: أي Sum/SumAsync جواه `a * b` لازم
# ينتهي بـ`/ 1m` (بتتترجم /10000 وبتعوّض الزيادة). القاعدة دي بتفشل على أي ضرب من غيرها.
# الضرب في الذاكرة (بعد ToListAsync/ToList) مش داخل القاعدة، فمش بيتمسك.
DB_TERMINAL = re.compile(r"(Async|ToList|ToDictionary|ToArray|ToHashSet)\s*\(")
# الجملة لازم تتنفّذ في القاعدة فعلاً: نهاية Async + مصدر استعلام (DbSet أو متغيّر استعلام).
DB_EXECUTED = re.compile(r"Async\s*\(")
QUERY_ROOT = re.compile(r"_db\.|IQueryable|FromSql|[Qq]uery\b")
CLIENT_ONLY = re.compile(r"RoundingPolicy\.|\bMath\.|BaseFx\(|Result\.Success\(|\.ToString\(")
DOUBLE_CAST = re.compile(r"\(double\)")
STRING_LITERAL = re.compile(r'"(\\.|[^"\\])*"')
DOTTED = re.compile(r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+")
SCALE_OK = re.compile(r"/\s*1m\b")


def _statements(lines):
    """(سطر البداية، نص الجملة) — الجملة من `;` لـ`;`."""
    out = []
    buf, start = [], 0
    for index, line in enumerate(lines):
        if not buf:
            start = index
        buf.append(line)
        if ";" in line:
            out.append((start, "".join(buf)))
            buf = []
    if buf:
        out.append((start, "".join(buf)))
    return out


def _left_operand(text, star):
    depth = 0
    i = star
    while i > 0:
        ch = text[i - 1]
        if ch in ")]}":
            depth += 1
        elif ch in "([{":
            if depth == 0:
                return text[i:star]
            depth -= 1
        elif ch in ",;" and depth == 0:
            return text[i:star]
        i -= 1
    return text[:star]


def _right_operand(text, star):
    depth = 0
    i = star
    while i < len(text):
        ch = text[i]
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            if depth == 0:
                return text[star:i]
            depth -= 1
        elif ch in ",;" and depth == 0:
            return text[star:i]
        i += 1
    return text[star:]


def statement_products(path, props):
    """مواضع ضرب جوّه استعلام من غير `/ 1m`."""
    hits = []
    try:
        with open(path, encoding="utf-8", errors="replace") as handle:
            lines = handle.readlines()
    except OSError:
        return hits

    for start, statement in _statements(lines):
        code = STRING_LITERAL.sub('""', statement)
        # سطور التعليق فيها `*` (تنسيق Markdown) — مش كود.
        code = "\n".join("" if line.strip().startswith("//") else line for line in code.split("\n"))
        if "*" not in code:
            continue
        # لازم الجملة تتنفّذ في القاعدة، ومفيش فيها نداء C# بيجبر التقييم في الذاكرة.
        if not DB_EXECUTED.search(code) or not QUERY_ROOT.search(code) or CLIENT_ONLY.search(code):
            continue
        # استثناء مكتوب وموضّح: "sql-product-ok: <السبب>" قبل الجملة.
        if "sql-product-ok" in "".join(lines[max(0, start - 3):start]) + statement:
            continue
        for star in [m.start() for m in re.finditer(r"\*", code)]:
            left = _left_operand(code, star)
            right = _right_operand(code, star + 1)
            operands = left + right
            columns = [name.split(".")[-1] for name in DOTTED.findall(operands)]
            if not any(name in props for name in columns):
                continue
            if DOUBLE_CAST.search(operands) or SCALE_OK.search(left + right):
                continue
            line_no = start + code.count("\n", 0, star) + 1
            hits.append((path, line_no, " ".join(left.strip().split())[-70:] + " * "
                         + " ".join(right.strip().split())[:70]))
    return hits


def main():
    if "--selftest" in sys.argv:
        return selftest()

    props = decimal_properties()
    violations = find_violations(props)
    for scan_root in SCAN_ROOTS:
        violations.extend(raw_sql_violations(props, scan_root))
    for scan_root in SCAN_ROOTS:
        for base, dirs, files in os.walk(scan_root):
            dirs[:] = [d for d in dirs if d not in ('Migrations', 'bin', 'obj')]
            for name in sorted(files):
                if not name.endswith('.cs') or '.Designer.' in name:
                    continue
                for path, line, text in statement_products(os.path.join(base, name), props):
                    violations.append((path, line, 'decimal-product',
                        'ضرب جوّه استعلام من غير / 1m: العمود مخزّن ×١٠^٤ فالناتج بيرجع ×١٠^٤ زيادة '
                        '(اتقاس: ٢٢٠٠ → ٢٢٬٠٠٠٬٠٠٠). اقسم التعبير على 1m زي InventoryService.StockValueAsync.',
                        text))
    print(f"أعمدة decimal في الـentities: {len(props)}")
    print(f"مواضع ممنوعة: {len(violations)}")
    for path, line, kind, reason, text in violations:
        print(f"  {path}:{line}  [{kind}]")
        print(f"      {text}")
        print(f"      ليه: {reason}")

    if "--ci" in sys.argv and violations:
        print("البوابة وقّفت: صلّح المواضع اللي فوق.")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
