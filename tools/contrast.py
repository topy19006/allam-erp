"""حساب نسبة تباين النص على الخلفية في منطقة من صورة (WCAG 2.1)."""
import sys
from PIL import Image
import numpy as np
from collections import Counter

def lum(c):
    r, g, b = [v / 255.0 for v in c]
    f = lambda u: u / 12.92 if u <= 0.03928 else ((u + 0.055) / 1.055) ** 2.4
    return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b)

def ratio(c1, c2):
    l1, l2 = lum(c1), lum(c2)
    hi, lo = max(l1, l2), min(l1, l2)
    return (hi + 0.05) / (lo + 0.05)

def analyse(path, box, label=''):
    im = Image.open(path).convert('RGB').crop(box)
    a = np.asarray(im).reshape(-1, 3)
    counts = Counter(map(tuple, a))
    bg = counts.most_common(1)[0][0]
    print(f'{label or path} box={box} bg={bg} contrast={ratio(bg, (255,255,255)) if sum(bg)<380 else "-"}')
    # أكثر الألوان غير الخلفية = لون النص
    shown = 0
    for col, n in counts.most_common(40):
        if col == bg or n < 15: continue
        r = ratio(bg, col)
        print(f'   text color {col}  px={n}  contrast={r:.2f}')
        shown += 1
        if shown >= 4: break

if __name__ == '__main__':
    path = sys.argv[1]
    box = tuple(int(x) for x in sys.argv[2:6]) if len(sys.argv) >= 6 else (0, 0, 0, 0)
    analyse(path, box, sys.argv[6] if len(sys.argv) > 6 else '')
