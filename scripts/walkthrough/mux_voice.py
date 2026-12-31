#!/usr/bin/env python3
"""تركيب التعليق الصوتي على فيديو الشاشة.

بياخد:
  - فيديو صامت (walkthrough.mp4)
  - timeline.json فيه بداية ونهاية كل بلوك بالميلي ثانية
  - مجلد فيه WAV لكل بلوك باسم <block-id>.wav

وبيطلّع MP4 فيه الصوت في مكانه بالظبط. لو الـWAV أطول من البلوك بيتسرّع
(atempo) بحد أقصى 25% عشان ما يتعدّاش على البلوك اللي بعده.

مثال:
  python3 mux_voice.py --video walk/walkthrough.mp4 --timeline walk/timeline.json \
      --voice voice --out final.mp4 --offset 0
"""
import argparse
import json
import os
import subprocess
import sys


def run(cmd):
    p = subprocess.run(cmd, capture_output=True, text=True)
    if p.returncode != 0:
        sys.stderr.write(p.stdout + "\n" + p.stderr + "\n")
        raise SystemExit(f"command failed: {' '.join(cmd[:6])}...")
    return p.stdout


def duration(path):
    out = run(["ffprobe", "-v", "error", "-show_entries", "format=duration",
               "-of", "default=noprint_wrappers=1:nokey=1", path])
    return float(out.strip())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--video", required=True)
    ap.add_argument("--timeline", required=True)
    ap.add_argument("--voice", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--offset", type=float, default=0.0,
                    help="ثواني تتضاف لكل توقيت (لو الفيديو بيبدأ قبل t0)")
    ap.add_argument("--max-tempo", type=float, default=1.25)
    args = ap.parse_args()

    with open(args.timeline, encoding="utf-8") as f:
        tl = json.load(f)

    blocks = [b for b in tl.get("blocks", []) if b.get("endMs")]
    total = duration(args.video)
    print(f"video duration: {total:.1f}s, blocks: {len(blocks)}")

    inputs = ["-i", args.video]
    filters = []
    labels = []
    idx = 1
    report = []

    for b in blocks:
        wav = os.path.join(args.voice, f"{b['id']}.wav")
        if not os.path.exists(wav):
            report.append((b["id"], "بدون صوت", 0.0, 0.0, 0.0))
            continue
        slot = (b["endMs"] - b["startMs"]) / 1000.0
        d = duration(wav)
        tempo = 1.0
        if slot > 0.5 and d > slot * 0.98:
            tempo = min(args.max_tempo, d / (slot * 0.98))
        start = max(0.0, b["startMs"] / 1000.0 + args.offset)
        inputs += ["-i", wav]
        chain = f"[{idx}:a]"
        if tempo > 1.001:
            chain += f"atempo={tempo:.4f},"
        chain += f"aresample=48000,adelay={int(start*1000)}|{int(start*1000)},apad[a{idx}]"
        filters.append(chain)
        labels.append(f"[a{idx}]")
        report.append((b["id"], "مظبوط" if tempo <= 1.001 else f"متسرّع x{tempo:.2f}", slot, d, start))
        idx += 1

    if not labels:
        raise SystemExit("مفيش ولا WAV مطابق لأي بلوك")

    # ميكس كل المسارات على مسار واحد من غير ما يخفّض الصوت
    mix = "".join(labels) + f"amix=inputs={len(labels)}:normalize=0:dropout_transition=0,alimiter=limit=0.95[aout]"
    filters.append(mix)
    filter_complex = ";".join(filters)

    cmd = ["ffmpeg", "-y", "-loglevel", "error"] + inputs + [
        "-filter_complex", filter_complex,
        "-map", "0:v", "-map", "[aout]",
        "-c:v", "copy", "-c:a", "aac", "-b:a", "192k",
        "-movflags", "+faststart", "-shortest", args.out,
    ]
    run(cmd)

    print("\nالبلوكات:")
    for r in report:
        print(f"  {r[0]:<14} {r[1]:<16} slot={r[2]:6.1f}s  wav={r[3]:6.1f}s  start={r[4]:6.1f}s")
    print(f"\nخرج: {args.out}  ({duration(args.out):.1f}s)")


if __name__ == "__main__":
    main()
