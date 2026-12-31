#!/usr/bin/env python3
"""كابشن عربي على الفيديو: سطر واحد كبير تحت في النص لكل بلوك.

الاستخدام:
  python3 captions.py --video walkthrough.mp4 --timeline timeline.json --out final.mp4
"""
import argparse
import json
import os
import subprocess
import sys
import tempfile

from PIL import Image, ImageDraw, ImageFont

CAPTIONS = {
    "b1-install": "تثبيت البرنامج على الجهاز خطوة بخطوة",
    "b2-firstrun": "أول تشغيل: كود الاسترجاع ثم الدخول بحساب المدير",
    "b3-dashboard": "لوحة التحكم: المبيعات والأوامر والمراحل والخزنة",
    "b4-masters": "عميل جديد وصنف جديد بكوده وسعره",
    "b5-invoice": "فاتورة بيع كاملة وتحصيل ٢٥٠٠ جنيه من العميل",
    "b6-silk": "السلك سكرين: أمر طباعة بتكلفة القطعة والهامش",
    "b7-departments": "أوامر الأقسام: دي تي إف والسبليميشن بمعاينة التكلفة",
    "b8-stock": "جرد فعلي للصنف: الكمية المعدودة والرصيد بيتحرك",
    "b9-reports": "التقارير: ربحية وتحليلات وحسابات بأرقام حقيقية",
    "b10-data": "نسخة احتياطية واستعادة وتصدير ملف إكسل",
    "b11-reopen": "قفل وفتح البرنامج: العميل والصنف زي ما هما",
}

# التسجيل بيبدأ قبل t0 بحوالي ١.٧ ثانية (ffmpeg بيهيّئ قبل أول فريم)،
# فالكابشن بيتأخر بنفس المقدار عشان يطلع مع البلوك نفسه.
OFFSET = 1.7

FONT_CANDIDATES = [
    "/usr/share/fonts/truetype/noto/NotoSansArabic-Bold.ttf",
    "/usr/share/fonts/truetype/noto/NotoSansArabic-SemiBold.ttf",
]
WIDTH = 1920
FONT_SIZE = 44
BAR_H = 96
BOTTOM_MARGIN = 54


def pick_font():
    for path in FONT_CANDIDATES:
        if os.path.exists(path):
            return path
    import glob
    found = sorted(glob.glob("/usr/share/fonts/truetype/noto/NotoSansArabic-*.ttf"))
    if not found:
        sys.exit("مفيش خط عربي على الجهاز")
    return found[0]


def render_caption(text, font_path, out_path):
    font = ImageFont.truetype(font_path, FONT_SIZE)
    tmp = Image.new("RGBA", (WIDTH, 200), (0, 0, 0, 0))
    d = ImageDraw.Draw(tmp)
    bbox = d.textbbox((0, 0), text, font=font, direction="rtl", language="ar")
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]

    pad_x, pad_y = 34, 18
    box_w = min(WIDTH - 80, tw + pad_x * 2)
    box_h = th + pad_y * 2
    img = Image.new("RGBA", (WIDTH, box_h + 8), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    left = (WIDTH - box_w) // 2
    d.rounded_rectangle([left, 0, left + box_w, box_h], radius=18, fill=(12, 12, 12, 205))
    d.text((left + (box_w - tw) // 2 - bbox[0], pad_y - bbox[1]), text, font=font,
           fill=(255, 255, 255, 255), direction="rtl", language="ar")
    img.save(out_path)
    return img.height


def build_filter(blocks, png_paths, heights):
    parts = []
    last = "0:v"
    for i, (block, png, h) in enumerate(zip(blocks, png_paths, heights)):
        start = max(0.0, block["startMs"] / 1000.0 + OFFSET)
        end = block["endMs"] / 1000.0 + OFFSET
        y = 1080 - BOTTOM_MARGIN - h
        label = f"v{i+1}"
        parts.append(
            f"[{last}][{i+1}:v]overlay=0:{y}:enable='between(t,{start:.2f},{end:.2f})'[{label}]"
        )
        last = label
    return ";".join(parts), last


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--video", required=True)
    ap.add_argument("--timeline", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--ffmpeg", default="ffmpeg")
    args = ap.parse_args()

    with open(args.timeline, encoding="utf-8") as fh:
        timeline = json.load(fh)

    blocks = [b for b in timeline["blocks"] if b.get("endMs", 0) > b.get("startMs", 0)]
    if not blocks:
        sys.exit("الـtimeline مفيهوش بلوكات")

    font_path = pick_font()
    workdir = tempfile.mkdtemp(prefix="captions-")
    pngs, heights = [], []
    for block in blocks:
        text = CAPTIONS.get(block["id"])
        if not text:
            continue
        path = os.path.join(workdir, f"{block['id']}.png")
        heights.append(render_caption(text, font_path, path))
        pngs.append(path)

    blocks = [b for b in blocks if b["id"] in CAPTIONS]
    if not pngs:
        sys.exit("مفيش كابشن مطابق لأي بلوك")

    graph, last = build_filter(blocks, pngs, heights)
    cmd = [args.ffmpeg, "-y", "-i", args.video]
    for png in pngs:
        cmd += ["-i", png]
    cmd += [
        "-filter_complex", graph,
        "-map", f"[{last}]",
        "-c:v", "libx264", "-preset", "ultrafast", "-crf", "23", "-threads", "0", "-pix_fmt", "yuv420p",
        "-movflags", "+faststart",
        args.out,
    ]
    print("captioning:", len(pngs), "blocks")
    subprocess.run(cmd, check=True)
    print("done:", args.out)


if __name__ == "__main__":
    main()
