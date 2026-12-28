# ============================================================================
#  Lambee Art · 羊仔本地 AI 创作台
#  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
#  Licensed under the PolyForm Noncommercial License 1.0.0 — commercial use prohibited.
#  Author fingerprint: LA-8B70-663E-4890  ·  CookuBlack  ·  Lambee Art
# ============================================================================
"""把展示页模板中的占位符替换为压缩后的内嵌图片，生成可发布的 HTML 片段。

用法：  python build.py
输入：  lambee-showcase.tpl.html（模板）
        ../src/SheepComfy.App/Assets/*.png 与 ../src/SheepComfy.App/bin/.../WorkData/Gallery/*.png（原始素材）
输出：  lambee-showcase.html（单文件片段，图片为 WebP data URI）
"""
from __future__ import annotations

import base64
import glob
import io
import os
import sys
from pathlib import Path

from PIL import Image

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
ASSETS = ROOT / "src" / "SheepComfy.App" / "Assets"
GALLERY = (
    ROOT
    / "src"
    / "SheepComfy.App"
    / "bin"
    / "Debug"
    / "net8.0-windows"
    / "WorkData"
    / "Gallery"
)
TEMPLATE = HERE / "lambee-showcase.tpl.html"
OUTPUT = HERE / "lambee-showcase.html"

# 图库作品编号（按图库文件的修改时间排序后的下标）与占位符键名
GALLERY_PICKS = {
    "G16": 16,
    "G25": 25,
    "G33": 33,
    "G35": 35,
    "G41": 41,
    "G59": 59,
    "G65": 65,
    "G74": 74,
    "G75": 75,
    "G98": 98,
    "G99": 99,
    "G115": 115,
    "G82": 82,
    "G1": 1,
}


def webp_data_uri(path: Path, max_side: int, quality: int, mode: str = "RGB") -> str:
    with Image.open(path) as im:
        im = im.convert(mode)
        im.thumbnail((max_side, max_side), Image.LANCZOS)
        buf = io.BytesIO()
        im.save(buf, "WEBP", quality=quality, method=6)
    return "data:image/webp;base64," + base64.b64encode(buf.getvalue()).decode("ascii")


def main() -> int:
    template = TEMPLATE.read_text(encoding="utf-8")
    replacements: dict[str, str] = {}

    replacements["@@HERO@@"] = webp_data_uri(ASSETS / "startup_hero.png", 1120, 78)
    replacements["@@ICON@@"] = webp_data_uri(ASSETS / "sheep_icon.png", 256, 82, "RGBA")
    replacements["@@MASCOT@@"] = webp_data_uri(ASSETS / "sheep.png", 480, 78, "RGBA")

    gallery_files = sorted(glob.glob(str(GALLERY / "*.png")), key=os.path.getmtime)
    if len(gallery_files) <= max(GALLERY_PICKS.values()):
        print("图库图片数量不足，无法按编号取图", file=sys.stderr)
        return 1
    for key, idx in GALLERY_PICKS.items():
        replacements[f"@@{key}@@"] = webp_data_uri(Path(gallery_files[idx]), 600, 72)

    html = template
    for key, value in replacements.items():
        if key not in html:
            print(f"警告：模板中未出现占位符 {key}", file=sys.stderr)
            continue
        html = html.replace(key, value)

    leftovers = [k for k in ("@@HERO@@", "@@ICON@@", "@@MASCOT@@") if k in html] + [
        f"@@{k}@@" for k in GALLERY_PICKS if f"@@{k}@@" in html
    ]
    if leftovers:
        print("仍有未替换的占位符：", leftovers, file=sys.stderr)
        return 1

    OUTPUT.write_text(html, encoding="utf-8")
    size = OUTPUT.stat().st_size
    print(f"已生成 {OUTPUT.name}：{size:,} 字节（{size / 1024:.1f} KB，上限 1024 KB）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
