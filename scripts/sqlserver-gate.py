"""بوابة SQL Server: الاختبارات اللي بتشتغل على سيرفر حقيقي لازم تكون اتنفذت فعلًا.

الـfixture بيرمي استثناء لما ALLAM_ERP_REQUIRE_SQLSERVER=1 والسيرفر مش موجود، فالمفروض
مفيش NotExecuted أصلاً. السكربت ده بيمسك الحالة التانية اللي بتحصل في الواقع:
المتغير ميوصلش للـtest host، أو اتشال من الـworkflow يوم، أو الفلتر اتغيّر —
فالاختبارات بتتخطى والران يبان أخضر وهو ماعملش حاجة. ده بالظبط اللي خلّى مسار SQL Server
من غير دليل واحد شهور.

بيقرا كل ملفات trx في الشغل، بيجمع نتايج كلاسات SQL Server، وبيفشل لو:
  1) مفيش ولا ملف trx (خطوة الاختبارات ما اشتغلتش)
  2) عدد اللي اتنفذ (Passed/Failed) أقل من SQLSERVER_MINIMUM
  3) فيه نتيجة NotExecuted/Inconclusive في أي كلاس منهم (تخطي صامت)

الاستخدام: python scripts/sqlserver-gate.py [trx أو مجلد ...]
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

# كلاسات SQL Server. الأسماء مكتوبة صريحة عن قصد: لو كلاس اتغيّر اسمه أو اتشال،
# العدد بينزل تحت الحد والبوابة بتفشل — مش بتعدّي وهي مش عارفة.
SQLSERVER_CLASSES = [
    "JournalPostingTests",
    "SalesTests",
    "PayrollTests",
    "AccountingTests",
    "CrossScreenReconciliationTests",
    "CostGapFlagTests",
    "ProfitabilityTests",
    "SqlServerMigrationTests",
]

# أقل عدد تستات لازم تتنفذ: ٢٩ في الكلاسات السبعة القديمة + ١ ترقية من الصفر.
SQLSERVER_MINIMUM = 30

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
EXECUTED = ("Passed", "Failed")
SKIPPED = ("NotExecuted", "Inconclusive")


def out(line=""):
    print(line, flush=True)


def trx_files(args):
    files = []
    for arg in args or ["."]:
        if os.path.isdir(arg):
            files.extend(glob.glob(os.path.join(arg, "**", "*.trx"), recursive=True))
        elif os.path.isfile(arg):
            files.append(arg)
    return sorted(set(files))


def belongs_to_sqlserver(test_name):
    return any(f".{cls}." in test_name or test_name.startswith(f"{cls}.") for cls in SQLSERVER_CLASSES)


def main(args):
    files = trx_files(args)
    out(f"trx files: {len(files)}")
    if not files:
        out("FAIL: مفيش ملف trx — خطوة الاختبارات ما اشتغلتش.")
        return 1

    executed = []
    skipped = []
    failed = []
    for path in files:
        try:
            tree = ET.parse(path)
        except ET.ParseError as ex:
            out(f"FAIL: مش قادر أقرا {path}: {ex}")
            return 1

        for result in tree.getroot().iter(f"{NS}UnitTestResult"):
            name = result.get("testName") or ""
            if not belongs_to_sqlserver(name):
                continue
            outcome = result.get("outcome") or ""
            if outcome in EXECUTED:
                executed.append(name)
                if outcome == "Failed":
                    failed.append(name)
            elif outcome in SKIPPED:
                message = ""
                for node in result.iter(f"{NS}Message"):
                    message = (node.text or "").strip()
                    break
                skipped.append((name, message))

    out(f"SQL Server tests executed: {len(executed)}")
    out(f"SQL Server tests failed:   {len(failed)}")
    out(f"SQL Server tests skipped:  {len(skipped)}")
    for name in failed:
        out(f"  FAILED  {name}")
    for name, message in skipped:
        out(f"  SKIPPED {name} — {message}")

    if failed:
        out("FAIL: فيه تستات فاشلة على SQL Server (الأسماء فوق).")
        return 1

    if skipped:
        out("FAIL: فيه تستات SQL Server اتخطت — التخطي هنا فشل، مش نجاح.")
        return 1

    if len(executed) < SQLSERVER_MINIMUM:
        out(f"FAIL: اتنفذ {len(executed)} تست بس، والحد الأدنى {SQLSERVER_MINIMUM}. "
            "يعني كلاس اتشال أو الفلتر اتغيّر أو السيرفر ماوصلش.")
        return 1

    out("OK: اختبارات SQL Server اتنفذت كلها على سيرفر حقيقي.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
