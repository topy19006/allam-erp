#!/usr/bin/env python3
"""فحص «النص مش رقم بيتحوّل صفر بصمت» في مسارات الحفظ.

القاعدة: أي دالة تحويل بترجّع صفر بديل (`TryNumber(...) ? x : 0m`) ممنوع تُستخدم على خانة
من غير تحقق (`TryNumber`/`TryInt`/`TryDate`/`TryParse`) على نفس الخانة في نفس الملف.
لأن النص الغلط بيتحوّل صفر، والسطر/المستند بيتحفظ بأرقام ناقصة من غير رسالة.

الاستثناءات في scripts/save-validation-baseline.txt بنفس صيغة dead-controls.
"""
import pathlib
import re
import sys
from collections import Counter

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / 'src'
BASELINE = ROOT / 'scripts' / 'save-validation-baseline.txt'

PARSE_DEF = re.compile(r'(\w+)\s*\((?:string\??\s+\w+|string\??\s*\w+)\)\s*=>[^;]*?:\s*0(?:m|d)?\s*;', re.S)
PARSE_USE = re.compile(r'\b(\w+)\s*\(\s*([A-Za-z_][\w\.]*)\s*\)')
SAVE_METHOD = re.compile(
    r'(?:public|private|protected|internal)?\s*(?:async\s+)?(?:Task<?[^>]*>?|void)\s+'
    r'(Save\w*|Create\w*|Add\w*|Post\w*|Submit\w*|Register\w*|Issue\w*|Approve\w*|Update\w*)\s*\([^)]*\)\s*(?:\{|=>)',
    re.S)


# تحويل خام بلا تطبيع: decimal.TryParse/int.TryParse بيرفض الأرقام العربية (١٥٠) وبيطلع رسالة مضللة.
FILTER_METHOD = re.compile(
    r'(?:public|private|protected|internal)\s+(?:async\s+)?(?:Task<?[^>]*>?|void)\s+'
    r'(\w*(?:Search|Filter|Find|Query)\w*)\s*\([^)]*\)\s*(?:\{|=>)', re.S)
RAW_PARSE = re.compile(r'\b(?:decimal|int|double)\.TryParse\s*\(\s*([A-Za-z_][\w\.]*)')


ARABIC_TEXT = re.compile(r'"[^"\n]*[\u0600-\u06FF][^"\n]*"')
ERROR_PROP = re.compile(r'\.Error(Message)?\b|Error\?\.Message')
MSG_HELPER = re.compile(r'\b(SetStatus|ShowMessage|ShowError|Show|Say|SetInfo|Toast)\s*\(')


def rejection_blocks(body):
    """كل بلوك if جواه return: بيرجع (شرط، نص البلوك)."""
    out = []
    for m in re.finditer(r'if\s*\(', body):
        k = m.end()
        depth = 1
        while k < len(body) and depth > 0:
            if body[k] == '(':
                depth += 1
            elif body[k] == ')':
                depth -= 1
            k += 1
        cond = body[m.end():k - 1]
        j = k
        while j < len(body) and body[j] in ' \n\r\t':
            j += 1
        if j < len(body) and body[j] == '{':
            d = 0
            e = j
            for q in range(j, len(body)):
                if body[q] == '{':
                    d += 1
                elif body[q] == '}':
                    d -= 1
                    if d == 0:
                        e = q
                        break
            block = body[j + 1:e]
        else:
            e = body.find('\n', j)
            block = body[j:e]
        out.append((cond.strip(), block))
    return out


def save_method_bodies(text):
    out = []
    for m in SAVE_METHOD.finditer(text):
        i = text.find('{', m.end() - 1)
        if i < 0:
            continue
        depth = 0
        for j in range(i, len(text)):
            if text[j] == '{':
                depth += 1
            elif text[j] == '}':
                depth -= 1
                if depth == 0:
                    out.append((m.group(1), i + 1, j, text[i + 1:j]))
                    break
    return out
TRY_USE = re.compile(r'\bTry(?:Number|Int|Date|Parse\w*)\s*\(\s*([A-Za-z_][\w\.]*)')
# استدعاء تحقق نتيجته متجاهلة كسطر مستقل: TryNumber(x, out var y);  → النص الغلط بيرجع صفر بصمت.
IGNORED_TRY = re.compile(r'(?m)^[ \t]*(?:[A-Za-z_][\w]*\.)*Try(?:Number|Int|Date)\s*\(\s*([A-Za-z_][\w\.]*)')
# قيمة افتراضية بصمت: int.TryParse(Copies, out var n) ? n : 10
SILENT_DEFAULT = re.compile(r'Try(?:Parse|Number|Int)\s*\(\s*([A-Za-z_][\w\.]*)[^)]*\)\s*\?\s*\w+\s*:\s*-?[0-9]+(?:\.\d+)?m?')
SKIP_NAMES = {'if', 'for', 'while', 'switch', 'catch', 'return', 'new', 'nameof', 'Math', 'Result'}


def load_baseline():
    rows = []
    if BASELINE.exists():
        for line in BASELINE.read_text(encoding='utf-8').splitlines():
            line = line.strip()
            if not line or line.startswith('#'):
                continue
            parts = [p.strip() for p in line.split('|')]
            if len(parts) >= 2:
                rows.append((parts[0], parts[1]))
    return rows


def ignored_try_findings(text, rel):
    """TryNumber(x, out var y) كسطر مستقل ونتيجته متجاهلة — النص الغلط بيرجع صفر بصمت.

    القاعدة دي مش مربوطة بدالة تحويل بصفر-بديل في نفس الملف (PARSE_DEF)، وكانت متحجّبة
    ورا `if not helpers: continue` — يعني أي ملف بيحفظ بخانة رقمية من غير الدالة دي كان
    بيتخطّى بالكامل، والقاعدة معاه. حفظ بيسجّل صفر على نص غلط كان بيعدّي من البوابة.
    """
    spans = [(start, end) for _, start, end, _ in save_method_bodies(text)]
    for _, start, end, _ in save_method_bodies(text):
        for name in re.findall(r'\b(\w+)\s*\(', text[start:end]):
            for m2 in re.finditer(r'(?:private|public|internal)\s+[\w<>\?\[\], ]+\s+' + re.escape(name) + r'\s*\([^)]*\)\s*\{', text):
                b = text.find('{', m2.end() - 1)
                depth = 0
                for j in range(b, len(text)):
                    if text[j] == '{':
                        depth += 1
                    elif text[j] == '}':
                        depth -= 1
                        if depth == 0:
                            spans.append((b + 1, j))
                            break
    out = []
    for m in IGNORED_TRY.finditer(text):
        if not any(s <= m.start() < e for s, e in spans):
            continue
        line = text[:m.start()].count('\n') + 1
        out.append((rel, line, f'TryNumber({m.group(1)}) بلا فحص', m.group(1).split('.')[-1]))
    return out


def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass

    baseline = load_baseline()
    findings = []
    scanned = 0

    for cs in sorted(SRC.rglob('*.cs')):
        if 'Calculator' in cs.name or 'Calc' in cs.name:
            continue  # شاشة حاسبة بتعيد الحساب لحظيًا — مش مسار حفظ
        text = cs.read_text(encoding='utf-8')
        rel = str(cs.relative_to(ROOT)).replace(chr(92), '/')
        # قاعدة «التحقق المتجاهل» بتشتغل على كل ملف قبل بوابة الـhelpers (شوف الدالة فوق).
        findings.extend(ignored_try_findings(text, rel))
        helpers = {m.group(1) for m in PARSE_DEF.finditer(text)}
        if not helpers:
            continue
        scanned += 1
        validated = {m.group(1).split('.')[-1] for m in TRY_USE.finditer(text)}
        # وأي خانة اسمها مذكور جوه دالة فيها تحقق (زي تحقق بيعدّي على مصفوفة خانات) بتتحسب متفحصة.
        for m in re.finditer(r'(?:private|public|internal|protected)[^;{]*\((?:[^)]*)\)[^;{]*\{', text):
            b = text.find('{', m.end() - 1)
            depth = 0
            for j in range(b, len(text)):
                if text[j] == '{':
                    depth += 1
                elif text[j] == '}':
                    depth -= 1
                    if depth == 0:
                        body = text[b:j]
                        if re.search(r'\bTry(?:Number|Int|Date|Parse)', body):
                            validated |= set(re.findall(r'\b([A-Z]\w*)\b', body))
                        break
        rel = str(cs.relative_to(ROOT)).replace(chr(92), '/')  # مسارات ويندوز بالباك-سلاش
        # الفحص على مسارات الحفظ بس: الأوامر اللي بتحفظ (ونص الدوال اللي بينادوها في نفس الملف).
        spans = [(start, end) for _, start, end, _ in save_method_bodies(text)]
        for _, start, end, _ in save_method_bodies(text):
            for call in re.finditer(r'\b(\w+)\s*\(', text[start:end]):
                if call.group(1) not in [x for x in re.findall(r'(?:private|public)\s+[\w<>\?]+\s+(\w+)\s*\(', text)]:
                    continue
            # نضمّن الدوال المساعدة اللي بيناديها الأمر عشان التحقق اللي جواها يتحسب
            for name in re.findall(r'\b(\w+)\s*\(', text[start:end]):
                for m2 in re.finditer(r'(?:private|public|internal)\s+[\w<>\?\[\], ]+\s+' + re.escape(name) + r'\s*\([^)]*\)\s*\{', text):
                    b = text.find('{', m2.end() - 1)
                    depth = 0
                    for j in range(b, len(text)):
                        if text[j] == '{':
                            depth += 1
                        elif text[j] == '}':
                            depth -= 1
                            if depth == 0:
                                spans.append((b + 1, j))
                                break
        def in_save_span(pos):
            return any(s <= pos < e for s, e in spans)

        for fm in FILTER_METHOD.finditer(text):
            b = text.find('{', fm.end() - 1)
            if b < 0:
                continue
            depth = 0
            for j in range(b, len(text)):
                if text[j] == '{':
                    depth += 1
                elif text[j] == '}':
                    depth -= 1
                    if depth == 0:
                        spans.append((b + 1, j))
                        break

        for cmd_name, cstart, cend, cbody in save_method_bodies(text):
            for cond, block in rejection_blocks(cbody):
                if 'return;' not in block:
                    continue
                if ARABIC_TEXT.search(block) or ERROR_PROP.search(block) or MSG_HELPER.search(block):
                    continue
                line = text[:cstart].count('\n') + 1
                findings.append((rel, line, f'رجوع بدون رسالة: {cmd_name}', cmd_name))

        for m in RAW_PARSE.finditer(text):
            if not in_save_span(m.start()):
                continue
            line = text[:m.start()].count('\n') + 1
            findings.append((rel, line, 'TryParse خام (بيرفض الأرقام العربية)', m.group(1).split('.')[-1]))

        for m in SILENT_DEFAULT.finditer(text):
            if not in_save_span(m.start()):
                continue
            line = text[:m.start()].count('\n') + 1
            findings.append((rel, line, 'قيمة افتراضية بصمت', m.group(1).split('.')[-1]))

        for m in PARSE_USE.finditer(text):
            fn, arg = m.group(1), m.group(2)
            if fn not in helpers or fn in SKIP_NAMES:
                continue
            if not any(s <= m.start() < e for s, e in spans):
                continue
            field = arg.split('.')[-1]
            if field in validated:
                continue
            if field in ('value', 'text', 'raw', 's', 'v'):
                continue  # باراميتر محلي مش خانة على الشاشة
            line = text[:m.start()].count('\n') + 1
            findings.append((rel, line, f'{fn}({arg})', field))

    excused = [f for f in findings if any(b[0] in f[0] and b[1] in f[2] for b in baseline)]
    errors = [f for f in findings if f not in excused]

    print(f'files with a zero-fallback parser: {scanned}')
    for rel, line, call, field in errors:
        print(f'  صفر-بديل من غير تحقق: {rel}:{line} · {call} · الخانة «{field}» مش متفحصة')
    print(f'errors: {len(errors)} · excused: {len(excused)}')
    return 1 if errors else 0


if __name__ == '__main__':
    sys.exit(main())
