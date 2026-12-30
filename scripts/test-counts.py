"""بوابة عدّ الاختبارات: بتطبع passed/failed/skipped من ملف trx، وبتفشل لو مجموعة أساسية
كلها skipped — يعني الشبكة كانت بتقول «أخضر» وهي ماشية على صفر اختبار حقيقي.

الاستخدام: python scripts/test-counts.py [--require Payroll Accounting License Sales Inventory]
"""
import glob
import sys
import xml.etree.ElementTree as ET

CORE_GROUPS = ["Payroll", "Accounting", "License", "Sales", "Inventory"]


def find_trx():
    patterns = ["**/test-results.trx", "**/TestResults/*.trx", "**/*.trx"]
    for pattern in patterns:
        hits = sorted(glob.glob(pattern, recursive=True))
        if hits:
            return hits[0]
    return None


def main():
    path = sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("-") else find_trx()
    if not path:
        print("FAIL: مفيش ملف trx — الاختبارات ما اشتغلتش أصلاً")
        return 1

    ns = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
    root = ET.parse(path).getroot()

    counts = {}
    per_class = {}
    for result in root.iter("{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}UnitTestResult"):
        outcome = result.get("outcome") or "Unknown"
        counts[outcome] = counts.get(outcome, 0) + 1
        name = result.get("testName") or ""
        class_name = name.split(".")[-2] if name.count(".") >= 2 else name
        bucket = per_class.setdefault(class_name, {})
        bucket[outcome] = bucket.get(outcome, 0) + 1

    total = sum(counts.values())
    passed = counts.get("Passed", 0)
    failed = counts.get("Failed", 0) + counts.get("Error", 0) + counts.get("Timeout", 0)
    skipped = counts.get("NotExecuted", 0) + counts.get("Inconclusive", 0)

    print(f"tests total={total} passed={passed} failed={failed} skipped={skipped}")
    for outcome, value in sorted(counts.items()):
        print(f"  {outcome}: {value}")

    problems = []
    for group in CORE_GROUPS:
        executed = 0
        skipped_in_group = 0
        for class_name, bucket in per_class.items():
            if group.lower() not in class_name.lower():
                continue
            executed += bucket.get("Passed", 0) + bucket.get("Failed", 0)
            skipped_in_group += bucket.get("NotExecuted", 0)
        print(f"group {group}: executed={executed} skipped={skipped_in_group}")
        if executed == 0:
            problems.append(f"{group} (skipped={skipped_in_group})")

    if problems:
        print("FAIL: مجموعات أساسية ما اتنفذتش خالص على الرانر: " + ", ".join(problems))
        return 1

    if total == 0:
        print("FAIL: صفر اختبارات في التقرير")
        return 1

    print("OK: كل مجموعة أساسية اتنفذت فعلاً")
    return 0


if __name__ == "__main__":
    sys.exit(main())
