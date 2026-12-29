# ============================================================================
#  Lambee Art · 羊仔本地 AI 创作台
#  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
#  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
#  Author fingerprint: LA-8B70-663E-4890  ·  CookuBlack  ·  Lambee Art
# ============================================================================
"""把展示页模板中的占位符替换为压缩后的内嵌图片，生成可发布的 HTML 片段。

用法：  python build.py [--mode inline|standalone] [--target 990000]
输入：  lambee-showcase.tpl.html（模板）
        assets/aXXXXX.webp（20 张 Anima 作品，取自用户提供的图片）
        assets/firstpass.webp、finalpass.webp（同一次生成的一次采样 / 二次采样）
        assets/banner.webp（吉祥物插画，亦作动画封面）
        ../src/SheepComfy.App/Assets/sheep_icon.png（项目自带图标）
输出：  inline      → lambee-showcase.html（聊天内预览用，≤1 MiB，@@VIDEO@@ 为静态封面）
        standalone  → lambee-standalone.html（独立版源片段，@@VIDEO@@ 为本地循环视频）
"""
from __future__ import annotations

import base64
import io
import sys
from pathlib import Path

from PIL import Image

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
ASSETS = HERE / "assets"
APP_ASSETS = ROOT / "src" / "SheepComfy.App" / "Assets"
TEMPLATE = HERE / "lambee-showcase.tpl.html"

# 用户提供的 20 张 Anima 作品（文件名即占位符）
ART_IDS = [
    "a00002", "a00004", "a00005", "a00006", "a00007", "a00008", "a00009", "a00010",
    "a00011", "a00012", "a00014", "a00015", "a00016", "a00018", "a00019", "a00020",
    "a00021", "a00023", "a00024", "a00026",
]
# 额外素材：(占位符, 文件名, 单张原始字节上限, 候选宽度)
EXTRAS = [
    ("BANNER", "banner.webp", 40_000, (1200, 1100, 1000, 900)),
    ("FIRSTPASS", "firstpass.webp", 38_000, (600, 560, 520)),
    ("FINALPASS", "finalpass.webp", 44_000, (600, 560, 520)),
]
DEFAULT_TARGET = 990_000
RUNTIME_MARGIN = 40_000  # 运行时与发布包装的预留
VIDEO_REL = "media/mascot-intro.mp4"


def encode(im: Image.Image, quality: int) -> bytes:
    buf = io.BytesIO()
    im.save(buf, "WEBP", quality=quality, method=6)
    return buf.getvalue()


def data_uri(raw: bytes) -> str:
    return "data:image/webp;base64," + base64.b64encode(raw).decode("ascii")


def fit_cap(path: Path, cap: int, widths: tuple[int, ...], qmin: int = 36, qmax: int = 80) -> tuple[str, int, int, int]:
    """把单张图压到不超过 cap 字节：优先保宽度，其次降质量；返回 (data URI, 字节数, 质量, 宽度)。"""
    with Image.open(path) as src:
        src = src.convert("RGB")
        best = None
        for w in widths:
            im = src.copy()
            im.thumbnail((w, w * 3), Image.LANCZOS)
            lo, hi, chosen = qmin, qmax, None
            while lo <= hi:
                mid = (lo + hi) // 2
                raw = encode(im, mid)
                if len(raw) <= cap:
                    chosen = (raw, mid, im.size[0])
                    lo = mid + 1
                else:
                    hi = mid - 1
            if chosen:
                best = chosen
                break
        if best is None:
            im = src.copy()
            im.thumbnail((widths[-1], widths[-1] * 3), Image.LANCZOS)
            best = (encode(im, qmin), qmin, im.size[0])
    raw, q, w = best
    return data_uri(raw), len(raw), q, w


def fit_icon() -> str:
    with Image.open(APP_ASSETS / "sheep_icon.png") as im:
        im = im.convert("RGBA")
        im.thumbnail((256, 256), Image.LANCZOS)
        return data_uri(encode(im, 82))


def patch_csp(path: Path) -> None:
    """独立版允许播放同目录下的本地演示视频。"""
    html = path.read_text(encoding="utf-8")
    old = "default-src 'none'; script-src 'unsafe-inline';"
    new = "default-src 'none'; media-src 'self' file: data:; script-src 'unsafe-inline';"
    if "media-src" not in html:
        if old not in html:
            raise SystemExit("未找到 CSP 声明，无法加入 media-src")
        html = html.replace(old, new, 1)
        path.write_text(html, encoding="utf-8")


def main() -> int:
    args = sys.argv[1:]
    mode = args[args.index("--mode") + 1] if "--mode" in args else "inline"
    target = int(args[args.index("--target") + 1]) if "--target" in args else DEFAULT_TARGET

    template = TEMPLATE.read_text(encoding="utf-8")
    art_tokens = [f"@@{i.upper()}@@" for i in ART_IDS]
    other_tokens = ["@@ICON@@", "@@VIDEO@@"] + [f"@@{k}@@" for k, *_ in EXTRAS]
    base_len = len(template.encode("utf-8")) - sum(len(t) for t in art_tokens + other_tokens)

    # 先压额外素材，再把剩余预算均分给 20 张作品
    extras: dict[str, tuple[str, int, int, int]] = {}
    extras_raw = 0
    for key, fname, cap, widths in EXTRAS:
        extras[key] = fit_cap(ASSETS / fname, cap, widths)
        extras_raw += extras[key][1]
        print(f"  {fname}: {extras[key][1] / 1024:5.1f} KB  w={extras[key][3]}  q={extras[key][2]}")
    icon_uri = fit_icon()
    small_b64 = int((extras_raw + len(icon_uri) * 3 // 4) * 4 / 3) + 400
    cap = int((target - RUNTIME_MARGIN - base_len - small_b64) / len(ART_IDS) * 3 / 4) - 16

    replacements: dict[str, str] = {"@@ICON@@": icon_uri}
    total = 0
    qs = []
    for i in ART_IDS:
        uri, n, q, w = fit_cap(ASSETS / f"{i}.webp", cap, (440, 400, 360, 320))
        replacements[f"@@{i.upper()}@@"] = uri
        total += n
        qs.append(q)
        print(f"  {i}: {n / 1024:5.1f} KB  w={w}  q={q}")
    print(f"  作品合计 {total:,} 字节；每张上限 {cap:,} 字节；质量范围 {min(qs)}–{max(qs)}")

    banner = extras["BANNER"][0]
    if mode == "standalone":
        video = (
            f'<video class="lb-cta-media" src="{VIDEO_REL}" poster="{banner}" '
            'autoplay muted loop playsinline preload="auto" aria-hidden="true" tabindex="-1"></video>'
        )
        out_path = HERE / "lambee-standalone.html"
    else:
        video = f'<img class="lb-cta-media" src="{banner}" alt="小羊画家插画：戴红色贝雷帽的小羊举着画笔和调色盘，画架上是它的自画像">'
        out_path = HERE / "lambee-showcase.html"
    replacements["@@VIDEO@@"] = video
    for key, *_ in EXTRAS:
        if key != "BANNER":
            replacements[f"@@{key}@@"] = extras[key][0]

    html = template
    for key, value in replacements.items():
        if key not in html:
            print(f"警告：模板中未出现占位符 {key}", file=sys.stderr)
            continue
        html = html.replace(key, value)

    leftovers = [t for t in art_tokens + other_tokens if t in html]
    if leftovers:
        print("仍有未替换的占位符：", leftovers, file=sys.stderr)
        return 1

    out_path.write_text(html, encoding="utf-8")
    size = out_path.stat().st_size
    print(f"已生成 {out_path.name}（{mode}）：{size:,} 字节（{size / 1024:.1f} KB，目标 ≤ {target / 1024:.0f} KB）")
    return 0 if mode != "inline" or size <= target + 2_000 else 1


if __name__ == "__main__":
    if len(sys.argv) > 2 and sys.argv[1] == "--patch-csp":
        patch_csp(Path(sys.argv[2]))
        print("已为独立版加入 media-src")
        raise SystemExit(0)
    raise SystemExit(main())
