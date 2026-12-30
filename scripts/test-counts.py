"""بوابة عدّ الاختبارات: بتجمع كل ملفات trx من كل مشاريع الاختبار، وبتطبع
passed/failed/skipped لكل مشروع، وبتفشل لو مجموعة أساسية (Payroll / Accounting /
License / Sales / Inventory) ما اتنفذش فيها ولا اختبار على الرانر.

ليه كل الملفات: `dotnet test AllamErp.sln` بيكتب trx في كل مشروع اختبار، والملف
اللي بياخده glob أول واحد بالترتيب الأبجدي هو Allam.Separation.Tests — مشروع
مفيهوش ولا مجموعة أساسية، فالبوابة كانت بتفشل تشغيل كله سليم.

الاستخدام: python scripts/test-counts.py [trx أو مجلد ...]
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET

# على ويندوز الكونسول بيبقى cp1252، وطباعة أي حرف عربي بتكسر السكربت بـUnicodeEncodeError
# فالبوابة تفشل تشغيل كله أخضر. تثبيت الترميز هنا شرط مش تحسين.
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

CORE_GROUPS = ["Payroll", "Accounting", "License", "Sales", "Inventory"]
NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


def find_trx(paths):
    if not paths:
        paths = ["."]
    hits = []
    for path in paths:
        if os.path.isdir(path):
            hits.extend(glob.glob(os.path.join(path, "**", "*.trx"), recursive=True))
        elif os.path.isfile(path):
            hits.append(path)
    # ملف واحد ممكن يتطابق من أكتر من نمط — شيل التكرار بالمسار المطلق
    return sorted({os.path.abspath(h) for h in hits})


def read_trx(path):
    """يرجّع (اسم المشروع, عدّادات الحالات, عدّادات لكل كلاس)."""
    root = ET.parse(path).getroot()
    # testId -> className من تعريف الاختبار (أدق من تقطيع اسم التست)
    class_by_id = {}
    for unit in root.iter(NS + "UnitTest"):
        method = unit.find(NS + "TestMethod")
        if method is not None:
            class_by_id[unit.get("id")] = method.get("className") or ""

    counts = {}
    per_class = {}
    for result in root.iter(NS + "UnitTestResult"):
        outcome = result.get("outcome") or "Unknown"
        counts[outcome] = counts.get(outcome, 0) + 1
        name = result.get("testName") or ""
        class_name = class_by_id.get(result.get("testId")) or ""
        if not class_name:
            class_name = name.split("(")[0].rsplit(".", 1)[0] if "." in name else name
        class_name = class_name.split("(")[0].rsplit(".", 1)[-1]
        bucket = per_class.setdefault(class_name, {})
        bucket[outcome] = bucket.get(outcome, 0) + 1

    assembly = os.path.basename(path)
    try:
        assembly = os.path.basename(os.path.dirname(os.path.dirname(path)))
    except Exception:
        pass
    return assembly, counts, per_class


def main():
    files = find_trx(sys.argv[1:])
    if not files:
        print("FAIL: مفيش ملف trx — الاختبارات ما اشتغلتش أصلاً")
        return 1

    total_counts = {}
    per_class = {}
    per_assembly = {}
    for path in files:
        assembly, counts, classes = read_trx(path)
        per_assembly[assembly] = counts
        for outcome, value in counts.items():
            total_counts[outcome] = total_counts.get(outcome, 0) + value
        for class_name, bucket in classes.items():
            target = per_class.setdefault(class_name, {})
            for outcome, value in bucket.items():
                target[outcome] = target.get(outcome, 0) + value

    total = sum(total_counts.values())
    passed = total_counts.get("Passed", 0)
    failed = (total_counts.get("Failed", 0) + total_counts.get("Error", 0)
              + total_counts.get("Timeout", 0) + total_counts.get("Aborted", 0))
    skipped = total_counts.get("NotExecuted", 0) + total_counts.get("Inconclusive", 0)
    print(f"trx files={len(files)}")
    for assembly in sorted(per_assembly):
        c = per_assembly[assembly]
        p = c.get("Passed", 0)
        f = c.get("Failed", 0) + c.get("Error", 0) + c.get("Timeout", 0) + c.get("Aborted", 0)
        s = c.get("NotExecuted", 0) + c.get("Inconclusive", 0)
        print(f"  {assembly}: total={sum(c.values())} passed={p} failed={f} skipped={s}")
    print(f"tests total={total} passed={passed} failed={failed} skipped={skipped}")

    problems = []
    for group in CORE_GROUPS:
        executed = 0
        skipped_in_group = 0
        failed_in_group = 0
        for class_name, bucket in per_class.items():
            if group.lower() not in class_name.lower():
                continue
            executed += bucket.get("Passed", 0) + bucket.get("Failed", 0)
            skipped_in_group += bucket.get("NotExecuted", 0) + bucket.get("Inconclusive", 0)
            failed_in_group += bucket.get("Failed", 0) + bucket.get("Error", 0)
        print(f"group {group}: executed={executed} skipped={skipped_in_group} failed={failed_in_group}")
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
