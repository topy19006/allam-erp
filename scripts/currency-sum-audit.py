#!/usr/bin/env python3
"""بوابة: أي جمع فلوس في الكود لازم يكون بالعملة الأساسية.

القاعدة (شوف `MoneySums` و`CurrencyService.BaseOf` و`InvoicePaymentLedger`): المستند ممكن
يكون بعملة أجنبية (`CurrencyCode`/`FxRate`)، والأرصدة والدفاتر والتقارير بالجنيه. فجمع
`Total` أو `PaidAmount` أو `Subtotal` أو `VatAmount` أو `Amount` من غير تحويل بيخلط عملات
بصمت — فاتورة ١٠٠ دولار × ٥٠ بتتجمّع ١٠٠ مش ٥٠٠٠.

البوابة بتمسك أي سطر فيه `.Sum(` على عمود فلوس ومفيهوش اسم تحويل مسموح
(`MoneySums` · `BaseOf` · `ToBase` · `BaseFx` · `BaseNet` · `RevenueBase`).
السطور اللي اتفحصت واتأكد إن العمود فيها مش بعملة (سطور مستند واحد، دفاتر، مرتبات،
مخزون) مسجّلة في `currency-sum-baseline.txt` بصيغة `<الملف>::<نص السطر>` + السبب.
أي سطر جديد مش في القاعدة = فشل.

الاستخدام:
    python scripts/currency-sum-audit.py             # تقرير
    python scripts/currency-sum-audit.py --ci        # يفشل لو فيه سطر بره القاعدة
    python scripts/currency-sum-audit.py --selftest  # اختبار البوابة نفسها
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
BASELINE = os.path.join(ROOT, "scripts", "currency-sum-baseline.txt")
SKIP_DIRS = {"Migrations", "bin", "obj"}

SUM = re.compile(r"\.Sum\s*\(")
MONEY = re.compile(r"\.\s*(?:Total|PaidAmount|Subtotal|VatAmount|BaseTotal|Amount|Net)\b")
CONVERTED = re.compile(r"MoneySums|BaseOf\s*\(|ToBase\s*\(|BaseFx\s*\(|BaseNet\s*\(|RevenueBase\s*\(")


def scan():
    hits = []
    src = os.path.join(ROOT, "src")
    for base, dirs, files in os.walk(src):
        dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
        for name in sorted(files):
            if not name.endswith(".cs") or ".Designer." in name:
                continue
            path = os.path.join(base, name)
            rel = os.path.relpath(path, ROOT).replace(os.sep, "/")
            with open(path, encoding="utf-8", errors="replace") as handle:
                for line in handle:
                    text = line.strip()
                    if SUM.search(text) and MONEY.search(text) and not CONVERTED.search(text):
                        hits.append((rel, text))
    return hits


def load_baseline():
    known = {}
    if not os.path.exists(BASELINE):
        return known
    with open(BASELINE, encoding="utf-8", errors="replace") as handle:
        for line in handle:
            line = line.rstrip("\n")
            if not line.strip() or line.lstrip().startswith("#"):
                continue
            rel, _, rest = line.partition("::")
            text, _, reason = rest.partition(" # ")
            known[(rel.strip(), text.strip())] = reason.strip()
    return known


def selftest():
    cases = [
        ("var x = rows.Sum(r => r.Total);", False),
        ("var x = rows.Sum(r => CurrencyService.ToBase(r.Total, r.FxRate));", True),
        ("var x = rows.Sum(r => MoneySums.BaseOf(r.BaseTotal, r.Total, r.FxRate));", True),
        ("var x = rows.Sum(r => r.Qty);", True),
        ("var x = rows.Sum(r => BaseNet(r.Subtotal, r.AdditionAmount, r.FxRate));", True),
        ("var x = rows.Sum(r => r.Amount * fx);", False),
    ]
    failed = 0
    for text, should_pass in cases:
        ok = not (SUM.search(text) and MONEY.search(text) and not CONVERTED.search(text))
        if ok != should_pass:
            print(f"selftest FAIL: {text} (expected pass={should_pass})")
            failed += 1
    print(f"selftest: {len(cases) - failed}/{len(cases)}")
    return 1 if failed else 0


def main():
    if "--selftest" in sys.argv:
        return selftest()

    hits = scan()
    known = load_baseline()
    new = [(rel, text) for rel, text in hits if (rel, text) not in known]

    print(f"currency-sum-audit: {len(hits)} سطر، {len(known)} مسجّل في القاعدة، {len(new)} جديد.")
    for rel, text in new:
        print(f"  {rel}: {text}")
    if new and "--ci" in sys.argv:
        print("\nممنوع: حوّل المبلغ بـ MoneySums.BaseOf/ToBase، أو سجّل السطر في "
              "scripts/currency-sum-baseline.txt مع سبب اتفحص (العمود مش بعملة).")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
