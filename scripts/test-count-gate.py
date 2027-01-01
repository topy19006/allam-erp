#!/usr/bin/env python3
"""بوابة التيستات: بتمنع أي PR بيقلّل عدد التيستات.

شرطين بس:
  ١. أي ملف محذوف تحت `tests/`.
  ٢. صافي عدد `[Fact]`/`[Theory]` بالسالب (المحذوف أكتر من المضاف).

التجاوز عن قصد: لصق الليبل `allow-test-removal` على الـPR. البوابة بتطبع التحذير
وبتعدّي، والليبل بيفضل مسجّل على الـPR — يعني التجاوز بيبان مش بيتخفي.

الاستخدام:
  BASE_SHA=<sha> HEAD_SHA=<sha> python3 scripts/test-count-gate.py
  python3 scripts/test-count-gate.py --selftest
"""

from __future__ import annotations

import os
import re
import subprocess
import sys

# على ويندوز الكونسول بيبقى cp1252، وطباعة أي حرف عربي بتكسر السكربت بـUnicodeEncodeError
# (حصل فعلاً لما البوابة اتنقلت من رانر لينكس لرانر ويندوز جوه ci).
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

FACT = re.compile(r"^[+-]\s*\[(Fact|Theory)\]")


def git(*args: str) -> str:
    result = subprocess.run(["git", *args], capture_output=True, text=True)
    if result.returncode != 0:
        raise SystemExit(f"git {' '.join(args)} فشل: {result.stderr.strip()}")
    return result.stdout


def inspect(diff: str, status: str) -> tuple[list[str], int, int]:
    """بيرجّع (الملفات المحذوفة، تيستات مضافة، تيستات محذوفة) من نص الفرق."""
    removed_files = [
        line.split("\t", 1)[1].strip()
        for line in status.splitlines()
        if line.startswith("D\t") and len(line.split("\t", 1)) == 2
    ]

    added = removed = 0
    for line in diff.splitlines():
        if not FACT.match(line):
            continue
        if line.startswith("+"):
            added += 1
        else:
            removed += 1

    return removed_files, added, removed


def selftest() -> int:
    status = "M\ttests/A.cs\nD\ttests/B.cs\nA\ttests/C.cs\n"
    diff = (
        "diff --git a/tests/A.cs b/tests/A.cs\n"
        "--- a/tests/A.cs\n"
        "+++ b/tests/A.cs\n"
        "-    [Fact]\n"
        "-    [Theory]\n"
        "+    [Fact]\n"
        "+    [Fact]\n"
        "+    [Fact]\n"
    )

    files, added, removed = inspect(diff, status)
    ok = files == ["tests/B.cs"] and added == 3 and removed == 2
    print(f"selftest: files={files} added={added} removed={removed} -> {'PASS' if ok else 'FAIL'}")

    # سطور عناوين الملفات (--- / +++) ما بتتحسبش تيستات.
    header_only = inspect("--- a/x\n+++ b/x\n", "")
    header_ok = header_only == ([], 0, 0)
    print(f"selftest headers: {header_only} -> {'PASS' if header_ok else 'FAIL'}")

    return 0 if ok and header_ok else 1


def main() -> int:
    if "--selftest" in sys.argv:
        return selftest()

    base = os.environ.get("BASE_SHA", "").strip()
    head = os.environ.get("HEAD_SHA", "").strip() or "HEAD"
    if not base:
        print("BASE_SHA مطلوب — البوابة بتقارن الـPR بفرعه الأساسي.")
        return 2

    status = git("diff", "--name-status", f"{base}...{head}", "--", "tests/")
    diff = git("diff", f"{base}...{head}", "--", "tests/")
    removed_files, added, removed = inspect(diff, status)
    net = added - removed

    print(f"تيستات مضافة: {added} · محذوفة: {removed} · الصافي: {net}")
    print(f"ملفات محذوفة تحت tests/: {len(removed_files)}")
    for path in removed_files:
        print(f"  - {path}")

    problems = []
    if removed_files:
        problems.append(f"{len(removed_files)} ملف تيست محذوف")
    if net < 0:
        problems.append(f"صافي التيستات بالسالب ({net})")

    if not problems:
        print("PASS: مفيش تيستات ضايعة.")
        return 0

    allow = os.environ.get("ALLOW", "").strip().lower() in ("1", "true", "yes")
    message = "FAIL: " + " · ".join(problems)
    if allow:
        print(f"تحذير: {message} — الليبل allow-test-removal موجود، فالبوابة بتعدّي.")
        return 0

    print(message)
    print("لو الحذف مقصود، حط الليبل `allow-test-removal` على الـPR وسيب السبب في الوصف.")
    return 1


if __name__ == "__main__":
    sys.exit(main())
