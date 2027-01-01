"""بوابة الاختبارات: قراءة واحدة لملفات trx، وقرار واحد.

بتجمع كل ملفات trx اللي VSTest بيكتبها لكل مشروع اختبار وبتطبع:
  - عدّاد لكل مشروع (total / passed / failed / skipped)
  - الإجمالي
  - كل مجموعة أساسية (Payroll / Accounting / License / Sales / Inventory) وعدد اللي اتنفذ فيها
  - أسماء كل تست فاشل

وبتفشل (exit 1) في تلات حالات:
  1) أي نتيجة Failed / Error / Timeout / Aborted
  2) مجموعة أساسية ما اتنفذش فيها ولا اختبار (حماية من إن المجموعة تتشال أو تتخطى)
     — بشرط إن مشروع التكامل (AllamErp.Integration.Tests) يكون اشتغل في الران ده.
     على الـPR المشروع ده ما بيشتغلش (مشاريع الوحدات بس)، فالمجموعة اللي تستاتها فيه
     بتطلع تحذير مطبوع بدل فشل. على main الحل الكامل بيشتغل، فالشرط صارم زي ما هو.
  3) مفيش ولا ملف trx (خطوة الاختبارات ما اشتغلتش)

مستقلة عن exit code بتاع `dotnet test` وعن ترتيب المشاريع: الحكم من ملفات النتائج نفسها.

الاستخدام: python scripts/test-gate.py [trx أو مجلد ...]
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET

# على ويندوز الكونسول بيبقى cp1252، وطباعة أي حرف عربي بتكسر السكربت.
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

CORE_GROUPS = ["Payroll", "Accounting", "License", "Sales", "Inventory"]
# مشروع التكامل: أغلب مجموعات العمل الأساسية بتتغطى فيه. غيابه من ملفات الـtrx
# معناه إن الران ده مشاريع وحدات بس (زي الـPR)، مش إن المجموعة اتشالت.
INTEGRATION_ASSEMBLY = "AllamErp.Integration.Tests"
# المشاريع المتوقعة في الران، مكتوبة صريحة. غياب أي واحد منهم = فشل بالاسم،
# مش تحذير: المشروع اللي مالوش trx معناه تستاته ماشتغلتش، ومحدش شافها.
EXPECTED_UNIT_PROJECTS = [
    "AllamErp.Domain.Tests",
    "AllamErp.Application.Tests",
    "AllamErp.Wpf.Tests",
    "Allam.Separation.Tests",
]
EXPECTED_FULL_PROJECTS = EXPECTED_UNIT_PROJECTS + [INTEGRATION_ASSEMBLY]


def expected_projects():
    """المشاريع المتوقعة حسب نوع الران: الـPR وحدات، وmain الحل الكامل."""
    override = os.environ.get("GATE_EXPECTED_PROJECTS", "").strip()
    if override:
        return [p.strip() for p in override.split(",") if p.strip()]
    if os.environ.get("GITHUB_EVENT_NAME", "") == "pull_request":
        return list(EXPECTED_UNIT_PROJECTS)
    return list(EXPECTED_FULL_PROJECTS)


NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
FAILED_OUTCOMES = ("Failed", "Error", "Timeout", "Aborted")
SKIPPED_OUTCOMES = ("NotExecuted", "Inconclusive")


def find_trx(paths):
    if not paths:
        paths = ["."]
    hits = []
    for path in paths:
        if os.path.isdir(path):
            hits.extend(glob.glob(os.path.join(path, "**", "*.trx"), recursive=True))
        elif os.path.isfile(path):
            hits.append(path)
    return sorted({os.path.abspath(h) for h in hits})


def assembly_name(path):
    # tests/<Project>/TestResults/test-results.trx → <Project>
    try:
        return os.path.basename(os.path.dirname(os.path.dirname(path)))
    except Exception:
        return os.path.basename(path)


def read_trx(path):
    root = ET.parse(path).getroot()
    class_by_id = {}
    for unit in root.iter(NS + "UnitTest"):
        method = unit.find(NS + "TestMethod")
        if method is not None:
            class_by_id[unit.get("id")] = method.get("className") or ""

    counts = {}
    per_class = {}
    failed_names = []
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
        if outcome in FAILED_OUTCOMES:
            failed_names.append(name)
    return counts, per_class, failed_names


def main():
    files = find_trx(sys.argv[1:])
    lines = []
    def out(text=""):
        lines.append(text)
        print(text)

    if not files:
        out("::error::مفيش ملف trx — خطوة الاختبارات ما اشتغلتش، فمفيش حكم على التستات")
        write_summary(lines)
        return 1

    total_counts, per_class, per_assembly = {}, {}, {}
    failures = []
    for path in files:
        counts, classes, names = read_trx(path)
        per_assembly[assembly_name(path)] = counts
        failures.extend(names)
        for outcome, value in counts.items():
            total_counts[outcome] = total_counts.get(outcome, 0) + value
        for class_name, bucket in classes.items():
            target = per_class.setdefault(class_name, {})
            for outcome, value in bucket.items():
                target[outcome] = target.get(outcome, 0) + value

    def failed_of(counts):
        return sum(counts.get(o, 0) for o in FAILED_OUTCOMES)

    def skipped_of(counts):
        return sum(counts.get(o, 0) for o in SKIPPED_OUTCOMES)

    # المسار الكامل أو اسم المشروع — عشان ما يبقاش معتمد على عمق مجلد TestResults.
    integration_ran = any(INTEGRATION_ASSEMBLY.lower() in f.lower() for f in files) or \
        any(INTEGRATION_ASSEMBLY.lower() in name.lower() for name in per_assembly)

    total = sum(total_counts.values())
    passed = total_counts.get("Passed", 0)
    failed = failed_of(total_counts)
    skipped = skipped_of(total_counts)

    out(f"trx files: {len(files)}")
    for assembly in sorted(per_assembly):
        c = per_assembly[assembly]
        out(f"  {assembly}: total={sum(c.values())} passed={c.get('Passed', 0)} "
            f"failed={failed_of(c)} skipped={skipped_of(c)}")
    out(f"tests total={total} passed={passed} failed={failed} skipped={skipped}")
    out(f"{INTEGRATION_ASSEMBLY}: {'موجود' if integration_ran else 'مش في الران ده'} — "
        f"{'الشرط الصارم على المجموعات' if integration_ran else 'المجموعة الغايبة تحذير مش فشل'}")

    expected = expected_projects()
    present = {name.lower() for name in per_assembly}
    out(f"expected projects ({len(expected)}): {', '.join(expected)}")
    missing = [p for p in expected if p.lower() not in present]
    for project in missing:
        out(f"::error::مشروع تست متوقع مالوش trx — تستاته ماشتغلتش في الران ده: {project}")

    problems = []
    warnings = []
    if missing:
        problems.append(f"مشاريع تست متوقعة ماشتغلتش: {', '.join(missing)}")
    if total == 0:
        problems.append("صفر اختبارات في التقرير")

    for group in CORE_GROUPS:
        executed = skipped_in_group = failed_in_group = 0
        for class_name, bucket in per_class.items():
            if group.lower() not in class_name.lower():
                continue
            executed += bucket.get("Passed", 0) + bucket.get("Failed", 0)
            skipped_in_group += skipped_of(bucket)
            failed_in_group += bucket.get("Failed", 0) + bucket.get("Error", 0)
        out(f"group {group}: executed={executed} skipped={skipped_in_group} failed={failed_in_group}")
        if executed == 0:
            if integration_ran:
                problems.append(f"{group} (skipped={skipped_in_group})")
            else:
                warnings.append(f"{group} (skipped={skipped_in_group})")

    if failures:
        out("")
        for name in sorted(failures):
            out(f"FAILED {name}")

    if warnings:
        for warning in warnings:
            out(f"::warning::مجموعة أساسية مش متغطية في الران ده (بس {INTEGRATION_ASSEMBLY} ما اشتغلش، "
                f"فمش دليل على إنها اتشالت): {warning}")

    if problems:
        for problem in problems:
            out(f"::error::مجموعة أساسية ما اتنفذتش خالص على الرانر: {problem}")

    if failed:
        out(f"::error::{failed} تست فاشل — الران ممنوع يبقى أخضر")

    if failed or problems:
        write_summary(lines)
        return 1

    if warnings:
        out("OK: مفيش فشل، وكل مجموعة أساسية ممكن تتغطى في الران ده اتنفذت فعلًا "
            f"({len(warnings)} مجموعة تحذير لأن {INTEGRATION_ASSEMBLY} ما اشتغلش)")
    else:
        out("OK: مفيش فشل، وكل مجموعة أساسية اتنفذت فعلًا")
    write_summary(lines)
    return 0


def write_summary(lines):
    path = os.environ.get("GITHUB_STEP_SUMMARY")
    if not path:
        return
    try:
        with open(path, "a", encoding="utf-8") as handle:
            handle.write("### Test gate\n\n```\n")
            handle.write("\n".join(lines))
            handle.write("\n```\n")
    except Exception:
        pass


if __name__ == "__main__":
    sys.exit(main())
