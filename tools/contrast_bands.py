"""يقيس تباين كل بلوك نص في لقطة ويطلّع اللي في نطاق معيّن.

الطريقة: تقسيم الصورة لبلوكات نص (connected components على قناع الحبر)، ولكل بلوك:
  - لون النص = أفتح ٢٥٪ من بكسلات الحبر (الوسيط)
  - الخلفية = أكثر لون متكرر في مستطيل البلوك بعد توسيعه
  - نسبة التباين WCAG
  - ارتفاع الحبر بالبكسل (تقدير حجم الخط: cap height ≈ ٠٫٧ × الحجم)
"""
import sys
from PIL import Image
import numpy as np
from collections import Counter, deque

def lum(c):
    f = lambda u: u / 12.92 if u <= 0.03928 else ((u + 0.055) / 1.055) ** 2.4
    r, g, b = [f(v / 255.0) for v in c]
    return 0.2126 * r + 0.7152 * g + 0.0722 * b

def ratio(c1, c2):
    l1, l2 = lum(c1), lum(c2)
    hi, lo = max(l1, l2), min(l1, l2)
    return (hi + 0.05) / (lo + 0.05)

def components(mask, min_px=12):
    h, w = mask.shape
    seen = np.zeros_like(mask, bool)
    out = []
    for y in range(h):
        xs = np.where(mask[y] & ~seen[y])[0]
        for x in xs:
            if seen[y, x]:
                continue
            q = deque([(y, x)])
            seen[y, x] = True
            pts = []
            while q:
                cy, cx = q.popleft()
                pts.append((cy, cx))
                for dy in (-1, 0, 1):
                    for dx in (-1, 0, 1):
                        ny, nx = cy + dy, cx + dx
                        if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and not seen[ny, nx]:
                            seen[ny, nx] = True
                            q.append((ny, nx))
            if len(pts) >= min_px:
                ys = [p[0] for p in pts]; xs2 = [p[1] for p in pts]
                out.append((min(ys), max(ys), min(xs2), max(xs2), len(pts)))
    return out

def analyse(path, lo=3.5, hi=4.6, bg_is_dark=True):
    im = np.asarray(Image.open(path).convert('RGB')).astype(int)
    br = im.mean(axis=2)
    bg_all = Counter(map(tuple, im.reshape(-1, 3))).most_common(1)[0][0]
    # الحبر: أفتح من الخلفية بفارق واضح (غامق) أو أغمق (فاتح)
    thr = bg_all[0] + 35 if bg_is_dark else bg_all[0] - 35
    mask = (br > thr) if bg_is_dark else (br < thr)
    comps = components(mask)
    # اجمع البلوكات في سطور أفقية
    rows = {}
    for (y0, y1, x0, x1, n) in comps:
        key = (y0 // 4, y1 // 4)
        rows.setdefault(key, []).append((y0, y1, x0, x1, n))
    results = []
    for key, group in rows.items():
        y0 = min(g[0] for g in group); y1 = max(g[1] for g in group)
        x0 = min(g[2] for g in group); x1 = max(g[3] for g in group)
        if y1 - y0 < 5 or x1 - x0 < 6:
            continue
        pad = 3
        sy0, sy1 = max(0, y0 - pad), min(im.shape[0], y1 + pad + 1)
        sx0, sx1 = max(0, x0 - pad), min(im.shape[1], x1 + pad + 1)
        box = im[sy0:sy1, sx0:sx1].reshape(-1, 3)
        bg = Counter(map(tuple, box)).most_common(1)[0][0]
        ink = im[y0:y1 + 1, x0:x1 + 1].reshape(-1, 3)
        ink = ink[(ink.mean(axis=1) > thr)] if bg_is_dark else ink[(ink.mean(axis=1) < thr)]
        if len(ink) < 10:
            continue
        ink = ink[np.argsort(ink.mean(axis=1))][-max(10, len(ink) // 4):]
        col = tuple(int(v) for v in np.median(ink, axis=0))
        r = ratio(bg, col)
        if lo <= r <= hi:
            results.append(dict(y=y0, x=x0, h=y1 - y0 + 1, w=x1 - x0 + 1, contrast=round(r, 2), text=col, bg=bg))
    results.sort(key=lambda d: d['y'])
    print(f'{path}: {len(results)} بلوك في النطاق {lo}–{hi}')
    for d in results:
        est = d['h'] / 0.72
        print(f"  y={d['y']:4d} x={d['x']:4d} h={d['h']:2d}px w={d['w']:3d} contrast={d['contrast']:.2f} نص={d['text']} خلفية={d['bg']} ≈حجم الخط {est:.0f}px")
    return results

if __name__ == '__main__':
    analyse(sys.argv[1], float(sys.argv[2]) if len(sys.argv) > 2 else 3.5, float(sys.argv[3]) if len(sys.argv) > 3 else 4.6)
