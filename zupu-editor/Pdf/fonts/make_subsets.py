#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Rebuild the embedded font subsets used by ZupuEditor's built-in PDF exporter.

The exporter embeds the two Windows fonts into every PDF.  SkiaSharp embeds the
whole font program, which makes a 4-page PDF about 16 MB.  We pre-build two
font tiers and embed them as resources:

  * ``*-used.ttf``  only the characters used by the current snapshot and source
  * ``*-gb.ttf``    GB2312 一级+二级（6763 汉字）+ 当前所用字符

At export time the program picks the first tier that covers every character in
the document; if neither does, it falls back to the full system fonts.

Usage (requires fontTools, e.g. ``pip install fonttools``), from the software root:
    python ZupuEditor/Pdf/fonts/make_subsets.py
Run this after changing the data if you want to refresh the ``used`` tier
(run the exporter once first so that archive/ has the newest snapshot).
"""
from __future__ import annotations

import glob
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
APP = os.path.dirname(os.path.dirname(HERE))   # ZupuEditor/（本软件源码与字体）
ROOT = os.path.dirname(APP)       # software/（archive、zupu.json 等数据）
FONT_DIR = r"C:\Windows\Fonts"
SIMSUN = os.path.join(FONT_DIR, "simsun.ttc")
SIMKAI = os.path.join(FONT_DIR, "simkai.ttf")


def collect_used_chars() -> str:
    chars: set[str] = set()
    for c in range(0x20, 0x7F):
        chars.add(chr(c))
    chars |= set("，。、；：？！“”‘’（）【】《》〈〉「」『』—…·～")
    snaps = sorted(glob.glob(os.path.join(ROOT, "archive", "*.json")),
                   key=os.path.getmtime)
    if snaps:
        chars |= set(open(snaps[-1], encoding="utf-8").read())
    # 当前工作数据（software/zupu.json）也要纳入，否则新增人名用字会掉到系统完整字体。
    for data in [os.path.join(ROOT, "zupu.json")] + glob.glob(os.path.join(ROOT, "..", "data", "*.json")):
        if os.path.exists(data):
            chars |= set(open(data, encoding="utf-8").read())
    for path in glob.glob(os.path.join(APP, "*.cs")) + glob.glob(os.path.join(APP, "Pdf", "*.cs")):
        chars |= set(open(path, encoding="utf-8").read())
    return "".join(sorted(c for c in chars if c not in "\r\n\t"))


def gb2312_all() -> set[str]:
    """GB2312 一级+二级汉字及符号（6763 汉字）。"""
    chars: set[str] = set()
    for hi in range(0xA1, 0xF8):
        for lo in range(0xA1, 0xFF):
            try:
                chars.add(bytes([hi, lo]).decode("gb2312"))
            except UnicodeDecodeError:
                pass
    return chars


def subset(src: str, chars_file: str, dst: str, font_number: int | None = None) -> None:
    cmd = [sys.executable, "-m", "fontTools.subset", src,
           f"--text-file={chars_file}", f"--output-file={dst}",
           "--layout-features=*"]
    if font_number is not None:
        cmd.append(f"--font-number={font_number}")
    subprocess.run(cmd, check=True)


def main() -> int:
    for p in (SIMSUN, SIMKAI):
        if not os.path.exists(p):
            print("missing system font:", p)
            return 1
    used = collect_used_chars()
    gb = "".join(sorted(set(used) | gb2312_all()))
    used_file = os.path.join(HERE, "_chars_used.txt")
    gb_file = os.path.join(HERE, "_chars_gb.txt")
    with open(used_file, "w", encoding="utf-8") as f:
        f.write(used)
    with open(gb_file, "w", encoding="utf-8") as f:
        f.write(gb)
    print(f"used chars: {len(used)}, gb2312+used chars: {len(gb)}")
    for dst, chars_file in (("simsun-used.ttf", used_file), ("simkai-used.ttf", used_file),
                            ("simsun-gb.ttf", gb_file), ("simkai-gb.ttf", gb_file)):
        src = SIMSUN if dst.startswith("simsun") else SIMKAI
        subset(src, chars_file, os.path.join(HERE, dst),
               font_number=0 if src.endswith(".ttc") else None)
        print("wrote", dst, os.path.getsize(os.path.join(HERE, dst)))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
