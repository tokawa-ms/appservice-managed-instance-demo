"""Build the App Service Managed Instance demo video from the recorded scenes.

Usage:  python build_demo_video.py [--lang ja|en] [--preview | --stills]
  --lang     ja (default): Japanese captions and cards, ../raw -> contoso-invoice-managed-instance-demo.mp4
             en: English captions and cards, ../raw_en -> contoso-invoice-managed-instance-demo-en.mp4
  --preview  render title/end cards and caption overlays only
  --stills   composite one QA still per magnifier (or per part) with Pillow
Inputs are ../raw[_en]/<scene>.mp4 and ../raw[_en]/<scene>.json written by record_scenes.py.
Requires ffmpeg/ffprobe on PATH and Pillow + numpy.
"""
from __future__ import annotations

import json
import os
import re
import subprocess
import sys
from dataclasses import dataclass, field
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont



def _lang() -> str:
    for i, a in enumerate(sys.argv):
        if a == "--lang" and i + 1 < len(sys.argv):
            return sys.argv[i + 1]
        if a.startswith("--lang="):
            return a.split("=", 1)[1]
    return "ja"


LANG = _lang()
if LANG not in ("ja", "en"):
    raise SystemExit(f"unsupported --lang {LANG!r} (ja or en)")
SUFFIX = "" if LANG == "ja" else f"_{LANG}"
VIDEO_DIR = Path(__file__).resolve().parent.parent
RAW = VIDEO_DIR / f"raw{SUFFIX}"
WORK = VIDEO_DIR / "work" / f"build{SUFFIX}"
OUTPUT = VIDEO_DIR / ("contoso-invoice-managed-instance-demo.mp4" if LANG == "ja"
                      else f"contoso-invoice-managed-instance-demo-{LANG}.mp4")
TIMELINE = VIDEO_DIR / "work" / f"timeline{SUFFIX}.json"

W, H, FPS = 1920, 1080, 30
VX, VY, VW, VH = 144, 138, 1632, 918  # framed screen capture (85 %); caption band above it
SCALE = VW / 1920
RADIUS = 16
XFADE = 0.3

FONTS = Path(r"C:\Windows\Fonts")
USER_FONTS = Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft" / "Windows" / "Fonts"


def jp(size: int, bold: bool = True) -> ImageFont.FreeTypeFont:
    name = "BIZ-UDGothicB.ttc" if bold else "BIZ-UDGothicR.ttc"
    return ImageFont.truetype(str(FONTS / name), size, index=1)  # BIZ UDPGothic


def latin(size: int, weight: str = "sb") -> ImageFont.FreeTypeFont:
    return ImageFont.truetype(str(FONTS / {"sb": "seguisb.ttf", "b": "segoeuib.ttf", "r": "segoeui.ttf"}[weight]), size)


def ui(size: int, bold: bool = True) -> ImageFont.FreeTypeFont:
    """Caption and card text: BIZ UDPGothic for Japanese, Segoe UI for English."""
    return jp(size, bold) if LANG == "ja" else latin(size, "sb" if bold else "r")


def mono(size: int) -> ImageFont.FreeTypeFont:
    path = USER_FONTS / "HackGen35ConsoleNF-Regular.ttf"
    return ImageFont.truetype(str(path if path.exists() else FONTS / "consola.ttf"), size)


WHITE = (255, 255, 255, 255)
SUBTLE = (176, 193, 214, 255)
MUTED = (111, 130, 156, 255)
ACCENT = (96, 176, 240, 255)
BRAND = (15, 108, 189, 255)
GREEN = (92, 201, 133, 255)
RED = (248, 113, 113, 255)

# ---------------------------------------------------------------- backgrounds

def gradient_bg() -> Image.Image:
    y, x = np.mgrid[0:H, 0:W].astype(np.float32)
    t = np.clip((x / W) * 0.55 + (y / H) * 0.45, 0, 1)[..., None]
    c0 = np.array([9, 19, 36], np.float32)
    c1 = np.array([14, 42, 76], np.float32)
    img = c0 * (1 - t) + c1 * t
    glow = np.exp(-(((x - 260) / 700) ** 2 + ((y - 120) / 420) ** 2))[..., None]
    img += glow * np.array([22, 58, 102], np.float32) * 0.55
    glow2 = np.exp(-(((x - 1750) / 600) ** 2 + ((y - 1000) / 380) ** 2))[..., None]
    img += glow2 * np.array([10, 60, 90], np.float32) * 0.35
    noise = np.random.default_rng(7).normal(0, 1.6, (H, W, 1)).astype(np.float32)
    img = np.clip(img + noise, 0, 255).astype(np.uint8)
    return Image.fromarray(img, "RGB").convert("RGBA")


def rounded_mask(size, box, radius) -> Image.Image:
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).rounded_rectangle(box, radius=radius, fill=255)
    return m


def build_frame_layers(bg: Image.Image) -> None:
    under = bg.copy()
    shadow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((VX, VY + 12, VX + VW, VY + VH + 12), RADIUS, fill=(0, 0, 0, 150))
    under = Image.alpha_composite(under, shadow.filter(ImageFilter.GaussianBlur(22)))
    under.convert("RGB").save(WORK / "frame_under.png")

    top = bg.copy()
    hole = rounded_mask((W, H), (VX, VY, VX + VW - 1, VY + VH - 1), RADIUS)
    alpha = np.array(top.getchannel("A"))
    alpha[np.array(hole) > 0] = 0
    top.putalpha(Image.fromarray(alpha))
    ImageDraw.Draw(top).rounded_rectangle((VX, VY, VX + VW - 1, VY + VH - 1), RADIUS, outline=(255, 255, 255, 34), width=1)
    top.save(WORK / "frame_top.png")


# ---------------------------------------------------------------- text helpers

def spaced(draw, xy, text, font, fill, spacing):
    x, y = xy
    for ch in text:
        draw.text((x, y), ch, font=font, fill=fill)
        x += draw.textlength(ch, font=font) + spacing
    return x


def spaced_width(draw, text, font, spacing):
    return sum(draw.textlength(ch, font=font) + spacing for ch in text) - spacing


TEXT = {
    "ja": {
        "progress": ["同じアプリ", "MI の構成", "動作確認", "請求書発行"],
        "title": ["OS に依存する .NET Framework アプリを、", "コードを変えずに App Service へ"],
        "title_sub": ["ASP.NET Web Forms（.NET Framework 4.8）の請求書発行システムを、",
                      "Managed Instance の App Service プランで動かします。"],
        "title_label": "アプリが前提としているもの",
        "title_chips": ["Z: ドライブ", "HKLM のレジストリ", "他社製 CLI（MSI）", "COM コンポーネント", "MSMQ"],
        "title_foot": "デモアプリ：Contoso 請求書発行システム（架空）",
        "end": ["アプリのコードはそのまま。", "OS の前提は、プランの構成で用意する。"],
        "end_chips": ["構成スクリプト（MSI・COM・MSMQ）", "レジストリ アダプター＋Key Vault", "ストレージ マウント（Z:）"],
        "issuer": "株式会社コントソ商事",
    },
    "en": {
        "progress": ["Same app", "MI setup", "Verification", "Invoicing"],
        "title": ["Run OS-dependent .NET Framework apps", "on App Service without code changes"],
        "title_sub": ["An ASP.NET Web Forms (.NET Framework 4.8) invoicing system",
                      "runs on an App Service plan with Managed Instance."],
        "title_label": "What the app expects from the server",
        "title_chips": ["Z: drive", "HKLM registry", "Third-party CLI (MSI)", "COM component", "MSMQ"],
        "title_foot": "Demo app: Contoso Invoicing System (fictional)",
        "end": ["The app code stays the same.", "The plan provides the OS prerequisites."],
        "end_chips": ["Configuration script (MSI, COM, MSMQ)", "Registry adapters + Key Vault", "Storage mount (Z:)"],
        "issuer": "Contoso Trading Co., Ltd.",
    },
}[LANG]
PROGRESS = TEXT["progress"]


def draw_progress(draw, current: int, yc: int) -> int:
    f_cur, f_oth, f_num = ui(19, True), ui(19, False), latin(15, "b")
    items = []
    for i, label in enumerate(PROGRESS):
        font = f_cur if i == current else f_oth
        items.append((i, label, font, 24 + 8 + draw.textlength(label, font=font)))
    gap = 30
    total = sum(w for *_, w in items) + gap * (len(items) - 1)
    x = VX + VW - total
    start = x
    for i, label, font, w in items:
        cx = x + 12
        if i < current:
            draw.ellipse((x, yc - 12, x + 24, yc + 12), fill=(58, 150, 221, 255))
            draw.text((cx, yc), "✓", font=jp(15, True), fill=WHITE, anchor="mm")
            col = SUBTLE
        elif i == current:
            draw.ellipse((x, yc - 12, x + 24, yc + 12), fill=WHITE)
            draw.text((cx, yc + 1), str(i + 1), font=f_num, fill=(12, 34, 62, 255), anchor="mm")
            col = WHITE
        else:
            draw.ellipse((x, yc - 12, x + 24, yc + 12), outline=MUTED, width=2)
            draw.text((cx, yc + 1), str(i + 1), font=f_num, fill=MUTED, anchor="mm")
            col = MUTED
        draw.text((x + 32, yc), label, font=font, fill=col, anchor="lm")
        x += w
        if i < len(items) - 1:
            draw.line((x + 7, yc, x + gap - 7, yc), fill=(255, 255, 255, 60), width=2)
            x += gap
    return int(start)


def jp_line(d: ImageDraw.ImageDraw, x: float, yc: float, text: str, font, fill, bold: bool) -> float:
    """Draw one line anchored left-middle and return its right edge.

    BIZ UD Gothic renders U+005C as a yen sign, so backslashes are drawn with Segoe UI on the same baseline."""
    alt = latin(font.size, "b" if bold else "r")
    asc, desc = font.getmetrics()
    base = yc + (asc - desc) / 2
    for run in re.split(r"(\\+)", text):
        if not run:
            continue
        f = alt if run[0] == "\\" else font
        d.text((x, base), run, font=f, fill=fill, anchor="ls")
        x += d.textlength(run, font=f)
    return x


def caption_png(path: Path, step: int, main: str, sub: str | None) -> None:
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    band_mid = VY // 2 + 4
    yc = band_mid - 20 if sub else band_mid
    progress_left = draw_progress(d, step - 1, band_mid)

    pill_font = latin(20, "b")
    label = f"STEP {step}"
    pw = spaced_width(d, label, pill_font, 1.5) + 32
    d.rounded_rectangle((VX, yc - 18, VX + pw, yc + 18), 18, fill=BRAND)
    tw = spaced_width(d, label, pill_font, 1.5)
    spaced(d, (VX + (pw - tw) / 2, yc - 14), label, pill_font, WHITE, 1.5)

    x = VX + pw + 18
    right = jp_line(d, x, yc, main, ui(40, True), WHITE, True)
    if sub:
        right = max(right, jp_line(d, x, yc + 45, sub, ui(24, False), SUBTLE, False))
    if right > progress_left - 28:
        raise ValueError(f"caption overlaps progress indicator: {main!r} / {sub!r} ({right:.0f} > {progress_left - 28})")
    img.save(path)


# ---------------------------------------------------------------- scenes and marks

_SCENES: dict[str, dict] = {}


def scene(name: str) -> dict:
    if name not in _SCENES:
        _SCENES[name] = json.loads((RAW / f"{name}.json").read_text(encoding="utf-8"))
    return _SCENES[name]


def mark(scene_name: str, name: str) -> dict:
    for m in scene(scene_name)["marks"]:
        if m["name"] == name:
            return m
    raise KeyError(f"{scene_name}: mark {name!r} not found")


def union(rects):
    x0 = min(r[0] for r in rects)
    y0 = min(r[1] for r in rects)
    x1 = max(r[0] + r[2] for r in rects)
    y1 = max(r[1] + r[3] for r in rects)
    return [x0, y0, x1 - x0, y1 - y0]


# ---------------------------------------------------------------- magnifier

LENS = (76, 194, 255)


@dataclass
class Zoom:
    rects: tuple               # rect names in the part's mark (unioned)
    mag: float                 # magnification relative to the framed screen capture
    t: tuple                   # (start, end) seconds relative to the mark time
    at: tuple | None = None    # lens top-left in output pixels (auto when None)
    trim: tuple = (0, 0, 0, 0)  # shrink the source box (left, top, right, bottom) in source pixels
    mark: str | None = None    # mark to read rects from (default: the part's mark)
    pad: int = 0               # grow the source box on all sides in source pixels
    src: tuple = ()            # resolved (x, y, w, h) in source pixels
    tl: tuple = ()             # resolved (start, end) in part-local output seconds

    def boxes(self):
        sx, sy, sw, sh = self.src
        hl = (VX + sx * SCALE, VY + sy * SCALE, sw * SCALE, sh * SCALE)
        lw, lh = round(sw * SCALE * self.mag), round(sh * SCALE * self.mag)
        return hl, (self.at[0], self.at[1], lw, lh)


def _hull(points):
    pts = sorted(set(points))

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lower, upper = [], []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    return lower[:-1] + upper[:-1]


def _corners(box):
    x, y, w, h = box
    return [(x, y), (x + w, y), (x, y + h), (x + w, y + h)]


def _xyxy(box, pad=0):
    x, y, w, h = box
    return (x - pad, y - pad, x + w + pad, y + h + pad)


def _fits(hl, lens) -> bool:
    lx, ly, lw, lh = lens
    if not (VX + 6 <= lx and lx + lw <= VX + VW - 6 and VY + 6 <= ly and ly + lh <= VY + VH - 6):
        return False
    a, b = _xyxy(hl, 10), _xyxy(lens, 10)
    return not (a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3])


def auto_place(z: Zoom) -> None:
    """Pick a lens position next to the source box that stays inside the screen; shrink if needed."""
    for _ in range(12):
        z.at = (0, 0)
        hl, (_, _, lw, lh) = z.boxes()
        hx, hy, hw, hh = hl
        cx = hx + hw / 2 - lw / 2
        cy = hy + hh / 2 - lh / 2
        clamp_x = min(max(cx, VX + 40), VX + VW - 40 - lw)
        clamp_y = min(max(cy, VY + 40), VY + VH - 40 - lh)
        gap = 46
        candidates = [
            (clamp_x, hy + hh + gap),            # below
            (clamp_x, hy - gap - lh),            # above
            (hx + hw + gap, clamp_y),            # right
            (hx - gap - lw, clamp_y),            # left
        ]
        for x, y in candidates:
            lens = (round(x), round(y), lw, lh)
            if _fits(hl, lens):
                z.at = lens[:2]
                if z.mag < 1.15:
                    print(f"  note: lens for {z.rects} shrank to x{z.mag:.2f}")
                return
        z.mag *= 0.93
    raise ValueError(f"no room for lens {z.rects} (src {z.src})")


def lens_assets(tag: str, z: Zoom) -> tuple[int, int, int, int]:
    """Render the decoration layers and alpha mask for one magnifier; return the lens box."""
    hl, lens = z.boxes()
    lx, ly, lw, lh = lens
    if not _fits(hl, lens):
        raise ValueError(f"{tag}: lens {lens} leaves the screen area or overlaps its source {hl}")
    pad = 6
    hl_box = _xyxy(hl, pad)
    lens_box = _xyxy(lens)

    def layer(color, mask):
        im = Image.new("RGBA", (W, H), (*color, 0))
        im.putalpha(mask)
        return im

    dim = Image.new("L", (W, H), 0)
    dd = ImageDraw.Draw(dim)
    dd.rounded_rectangle((VX, VY, VX + VW - 1, VY + VH - 1), RADIUS, fill=72)
    dd.rounded_rectangle(hl_box, 8, fill=0)
    under = layer((0, 0, 0), dim)

    cone_pts = _hull(_corners((hl_box[0], hl_box[1], hl_box[2] - hl_box[0], hl_box[3] - hl_box[1])) + _corners(lens))
    cone = Image.new("L", (W, H), 0)
    cd = ImageDraw.Draw(cone)
    cd.polygon(cone_pts, fill=40)
    cd.rounded_rectangle(hl_box, 8, fill=0)
    cd.rectangle(lens_box, fill=0)
    under = Image.alpha_composite(under, layer(LENS, cone))
    edge = Image.new("L", (W, H), 0)
    ed = ImageDraw.Draw(edge)
    ed.line(cone_pts + [cone_pts[0]], fill=190, width=2)
    ed.rounded_rectangle(hl_box, 8, fill=0)
    ed.rectangle(lens_box, fill=0)
    under = Image.alpha_composite(under, layer(LENS, edge))

    shadow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((lx, ly + 12, lx + lw, ly + lh + 12), 14, fill=(0, 0, 0, 150))
    under = Image.alpha_composite(under, shadow.filter(ImageFilter.GaussianBlur(18)))
    ImageDraw.Draw(under).rounded_rectangle(hl_box, 8, outline=(*LENS, 255), width=3)
    under.save(WORK / f"lens_under_{tag}.png")

    over = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    od = ImageDraw.Draw(over)
    od.rounded_rectangle((lx - 3, ly - 3, lx + lw + 3, ly + lh + 3), 15, outline=WHITE, width=5)
    od.rounded_rectangle((lx - 6, ly - 6, lx + lw + 6, ly + lh + 6), 18, outline=(*LENS, 255), width=2)
    cx, cy, r = lx - 14, ly - 14, 22
    od.ellipse((cx - r, cy - r, cx + r, cy + r), fill=(0, 120, 212, 255), outline=WHITE, width=3)
    od.ellipse((cx - 11, cy - 11, cx + 5, cy + 5), outline=WHITE, width=3)
    od.line((cx + 3, cy + 3, cx + 11, cy + 11), fill=WHITE, width=4)
    over.save(WORK / f"lens_over_{tag}.png")

    mask = Image.new("L", (lw, lh), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, lw - 1, lh - 1), 12, fill=255)
    mask.save(WORK / f"lens_mask_{tag}.png")
    return lens


# ---------------------------------------------------------------- cards

def chip_row(d, y, chips, font, cx=None, x0=None, icon=None, icon_color=GREEN):
    widths = [d.textlength(c, font=font) + (64 if icon else 44) for c in chips]
    total = sum(widths) + 18 * (len(chips) - 1)
    x = (cx - total / 2) if cx is not None else x0
    for c, w in zip(chips, widths):
        d.rounded_rectangle((x, y, x + w, y + 52), 26, fill=(255, 255, 255, 18), outline=(255, 255, 255, 60), width=1)
        tx = x + 22
        if icon:
            d.text((x + 34, y + 26), icon, font=jp(22, True), fill=icon_color, anchor="mm")
            tx = x + 50
        d.text((tx, y + 26), c, font=font, fill=WHITE, anchor="lm")
        x += w + 18
    return total


def title_card(bg: Image.Image, path: Path) -> None:
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    x0 = 160
    spaced(d, (x0, 280), "AZURE APP SERVICE  ·  MANAGED INSTANCE", latin(24, "sb"), ACCENT, 3.2)
    tf = ui(68, True)
    d.text((x0, 334), TEXT["title"][0], font=tf, fill=WHITE)
    d.text((x0, 426), TEXT["title"][1], font=tf, fill=WHITE)
    d.text((x0, 546), TEXT["title_sub"][0], font=ui(28, False), fill=SUBTLE)
    d.text((x0, 590), TEXT["title_sub"][1], font=ui(28, False), fill=SUBTLE)
    d.text((x0, 676), TEXT["title_label"], font=ui(22, False), fill=MUTED)
    chip_row(d, 712, TEXT["title_chips"], ui(24, False), x0=x0)
    d.text((x0, 940), TEXT["title_foot"], font=ui(22, False), fill=MUTED)
    Image.alpha_composite(bg, img).convert("RGB").save(path)


def end_card(bg: Image.Image, path: Path) -> None:
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx = W // 2
    of = latin(24, "sb")
    ov = "AZURE APP SERVICE  ·  MANAGED INSTANCE"
    spaced(d, (cx - spaced_width(d, ov, of, 3.2) / 2, 286), ov, of, ACCENT, 3.2)
    tf = ui(70, True)
    d.text((cx, 392), TEXT["end"][0], font=tf, fill=WHITE, anchor="mm")
    d.text((cx, 488), TEXT["end"][1], font=tf, fill=WHITE, anchor="mm")
    chip_row(d, 590, TEXT["end_chips"], ui(24, False), cx=cx, icon="✓")
    d.text((cx, 744), "learn.microsoft.com/azure/app-service/overview-managed-instance", font=latin(28, "sb"),
           fill=ACCENT, anchor="mm")
    Image.alpha_composite(bg, img).convert("RGB").save(path)


def pdf_scene() -> None:
    """Render the downloaded invoice PDF as a viewer-like clip that zooms into the issuer block and then the footer.

    The page is rasterized once at high resolution by the Windows PDF renderer (render_pdf.ps1) and frames are
    cropped from it, so zoomed text stays sharp; PyMuPDF is used only to locate text. Marks are written like a
    recorded scene: "pdf" (whole page), "issuer" and "footer" (rects in the zoomed views)."""
    import pymupdf

    doc = pymupdf.open(RAW / "invoice_mi.pdf")
    page = doc[0]
    pw, ph = page.rect.width, page.rect.height
    hi_png = WORK / "invoice_mi_hi.png"
    subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                    str(Path(__file__).with_name("render_pdf.ps1")), "-Pdf", str(RAW / "invoice_mi.pdf"), "-Out", str(hi_png),
                    "-Width", "2976"], check=True)
    rendered = Image.open(hi_png).convert("RGBA")
    hi = Image.new("RGBA", rendered.size, (255, 255, 255, 255))
    hi = Image.alpha_composite(hi, rendered).convert("RGB")
    hi_scale = hi.width / pw

    def find(text: str) -> tuple:
        r = page.search_for(text)[0]
        return r.x0, r.y0, r.x1, r.y1

    issuer, regno = find(TEXT["issuer"]), find("T1234567890123")
    footer = find("Generated by Fabrikam ReportWriter CLI")
    bar = 56
    cy0 = bar + (H - bar) / 2

    # Cameras: (center x pt, center y pt, px per pt)
    full = (pw / 2, ph / 2, 1000 / ph)
    s_iss = 4.0
    cam_issuer = (min((issuer[0] + regno[2]) / 2 + 40, pw + 20 - W / 2 / s_iss), (issuer[1] + regno[3]) / 2 + 6, s_iss)
    # Footer view: the notes/totals block (from y=430 pt) through the footer line, so nothing is clipped at the top
    s_ft = (H - bar) / (footer[3] + 14 - 430)
    cam_footer = (pw / 2, (430 + footer[3] + 14) / 2, s_ft)
    keys = [(0.0, full), (3.0, full), (4.1, cam_issuer), (7.9, cam_issuer), (9.0, cam_footer), (12.0, cam_footer)]

    def camera(t: float) -> tuple:
        for (t0, a), (t1, b) in zip(keys, keys[1:]):
            if t <= t1:
                k = 0.0 if t1 == t0 else (t - t0) / (t1 - t0)
                e = k * k * (3 - 2 * k)
                s = a[2] * (b[2] / a[2]) ** e
                return a[0] + (b[0] - a[0]) * e, a[1] + (b[1] - a[1]) * e, s
        return keys[-1][1]

    def to_screen(cam: tuple, r: tuple) -> list[int]:
        cx, cy, s = cam
        x0, y0 = W / 2 + (r[0] - cx) * s, cy0 + (r[1] - cy) * s
        return [round(x0), round(y0), round((r[2] - r[0]) * s), round((r[3] - r[1]) * s)]

    chrome = Image.new("RGB", (W, H), (50, 54, 57))
    d = ImageDraw.Draw(chrome)
    d.rectangle((0, 0, W, bar), fill=(41, 42, 45))
    d.text((28, bar // 2), "invoice.pdf", font=latin(22, "sb"), fill=(232, 234, 237), anchor="lm")
    d.text((W // 2, bar // 2), "1 / 1", font=latin(20, "r"), fill=(189, 193, 198), anchor="mm")

    def frame(cam: tuple) -> bytes:
        img = chrome.copy()
        x, y, w, h = to_screen(cam, (0, 0, pw, ph))
        small = Image.new("L", (W // 8, H // 8), 0)
        ImageDraw.Draw(small).rectangle(((x) / 8, (y + 6) / 8, (x + w) / 8, (y + h + 6) / 8), fill=120)
        shadow = small.filter(ImageFilter.GaussianBlur(1.3)).resize((W, H), Image.BILINEAR)
        img.paste((0, 0, 0), (0, 0, W, H), shadow)
        img.paste(chrome.crop((0, 0, W, bar)), (0, 0))
        vx0, vy0, vx1, vy1 = max(x, 0), max(y, bar), min(x + w, W), min(y + h, H)
        if vx1 > vx0 and vy1 > vy0:
            k = hi_scale / cam[2]
            box = (max(0.0, (vx0 - x) * k), max(0.0, (vy0 - y) * k), min(hi.width, (vx1 - x) * k), min(hi.height, (vy1 - y) * k))
            img.paste(hi.resize((round(vx1 - vx0), round(vy1 - vy0)), Image.LANCZOS, box=box), (round(vx0), round(vy0)))
        return img.tobytes()

    seconds = keys[-1][0]
    proc = subprocess.Popen(["ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}",
                             "-r", str(FPS), "-i", "-", "-c:v", "libx264", "-preset", "medium", "-crf", "12",
                             "-pix_fmt", "yuv420p", str(RAW / "pdf_view.mp4")], stdin=subprocess.PIPE)
    last_cam, last = None, b""
    for i in range(round(seconds * FPS)):
        cam = tuple(round(v, 4) for v in camera(i / FPS))
        if cam != last_cam:
            last_cam, last = cam, frame(cam)
        proc.stdin.write(last)
    proc.stdin.close()
    if proc.wait():
        raise SystemExit("ffmpeg failed while encoding pdf_view.mp4")
    marks = [
        {"name": "pdf", "t": 0.5, "rects": {"page": to_screen(full, (0, 0, pw, ph))}},
        {"name": "issuer", "t": 4.2, "rects": {"issuer": to_screen(cam_issuer, issuer), "regno": to_screen(cam_issuer, regno)}},
        {"name": "footer", "t": 9.1, "rects": {"footer": to_screen(cam_footer, footer)}},
    ]
    (RAW / "pdf_view.json").write_text(json.dumps({"scene": "pdf_view", "marks": marks}, ensure_ascii=False, indent=2),
                                       encoding="utf-8")
    _SCENES.pop("pdf_view", None)

# ---------------------------------------------------------------- timeline

@dataclass
class Part:
    name: str
    scene: str | None = None
    mark: str | None = None          # anchor mark; end is relative to it
    start: float | tuple = 0.0       # seconds relative to the anchor, or (other mark, seconds)
    end: float = 0.0
    caption: tuple | None = None     # (step, main, sub)
    zooms: list = field(default_factory=list)
    still: str | None = None
    still_dur: float = 0.0
    t0: float = 0.0                  # resolved absolute start in the scene
    t1: float = 0.0

    @property
    def dur(self) -> float:
        return self.still_dur if self.still else round(self.t1 - self.t0, 3)


def resolve(p: Part) -> Part:
    if p.still:
        return p
    anchor = mark(p.scene, p.mark)["t"]
    start = mark(p.scene, p.start[0])["t"] + p.start[1] if isinstance(p.start, tuple) else anchor + p.start
    p.t0, p.t1 = max(0.0, start), anchor + p.end
    for z in p.zooms:
        m = mark(p.scene, z.mark or p.mark)
        box = union([m["rects"][n] for n in z.rects])
        l, t, r, b = z.trim
        box = [box[0] + l - z.pad, box[1] + t - z.pad, box[2] - l - r + 2 * z.pad, box[3] - t - b + 2 * z.pad]
        box[0], box[1] = max(0, box[0]), max(0, box[1])
        box[2], box[3] = min(box[2], 1920 - box[0]), min(box[3], 1080 - box[1])
        z.src = tuple(int(v) for v in box)
        z.tl = (round(m["t"] + z.t[0] - p.t0, 3), round(m["t"] + z.t[1] - p.t0, 3))
        if z.at is None:
            auto_place(z)
    return p


CAPTIONS = {
    "ja": {
        "same": (1, "同じ app.zip を、2 種類のプランに配置", "左：通常の App Service（B1）　右：App Service Managed Instance（P1v4）"),
        "arch": (2, "OS 側の前提は、プランの 3 つの機能で用意", "構成スクリプト・レジストリ アダプター・ストレージ マウント"),
        "plan": (2, "Bicep で Managed Instance プランを作成", "isCustomMode: true と、プラン用のマネージド ID を指定"),
        "install": (2, "構成スクリプト：起動時に Install.ps1 を実行", "zip は Blob に置き、プランのマネージド ID で取得"),
        "msi": (2, "他社製 CLI の MSI と COM をセットアップ", "msiexec /qn でサイレント インストール、RegAsm /codebase で登録"),
        "msmq": (2, "Windows の機能とタイム ゾーンも設定", "Install-WindowsFeature と Set-TimeZone を管理者権限で実行"),
        "registry": (2, "レジストリ アダプター：Key Vault → HKLM", "社名・登録番号・接続文字列・ライセンス キーはコードに置かない"),
        "mount": (2, "ストレージ マウント：ファイル共有を Z: に割り当て", "Azure Files の接続文字列は Key Vault から取得"),
        "network": (2, "VNet 統合で、非公開の Blob・Key Vault へ", "パブリック アクセスは無効。プライベート エンドポイント経由で接続"),
        "drive": (3, "Z: ドライブ：MI では読み書きできる", "この収録では、Z: にローカル一時ストレージを割り当てています"),
        "reg": (3, "レジストリ：HKLM から必要な値を読み取れる", "通常の App Service には、このキー自体がありません"),
        "reg_more": (3, "Key Vault の値と、構成スクリプトが書いた値", "接続文字列はマスク表示。社名と登録番号は PDF に印字"),
        "tool": (3, "他社製 CLI：frwcli.exe で PDF を生成できる", "ライセンス キーはレジストリ アダプターが HKLM に書き込んだもの"),
        "com": (3, "COM：ProgID からオブジェクトを生成できる", "通常の App Service では、クラスが登録されていないため失敗"),
        "msmq_row": (3, "MSMQ：プライベート キューに送信できる", "通常の App Service には MSMQ がありません"),
        "setup": (3, "構成スクリプトの実行結果も確認できる", "同じログは Log Analytics（AppServiceConsoleLogs）にも届く"),
        "setup_more": (3, "構築手順書の各ステップを、起動のたびに自動実行", "インスタンスが入れ替わっても、同じ構成を再現"),
        "inv_mi": (4, "Managed Instance で請求書を発行", "レジストリ → COM → CLI → Z: → MSMQ の順に処理"),
        "result": (4, "5 つの手順がすべて成功", "作成された PDF を開いて確認します"),
        "pdf": (4, "frwcli.exe が作成した請求書 PDF", "発行元の社名と登録番号は、レジストリから読み込んだ値"),
        "lists": (4, "PDF を Z:\\Invoices に保存、MSMQ に通知", "発行済みの一覧とキューの送信履歴"),
        "inv_std": (4, "通常の App Service では、最初の手順で停止", "HKLM\\SOFTWARE\\Contoso\\InvoiceSystem が存在しない"),
    },
    "en": {
        "same": (1, "One app.zip, deployed to two plans",
                 "Left: regular App Service (B1)    Right: App Service Managed Instance (P1v4)"),
        "arch": (2, "Three plan features provide the OS setup",
                 "Configuration script · Registry adapters · Storage mounts"),
        "plan": (2, "Create the Managed Instance plan in Bicep", "isCustomMode: true and a managed identity for the plan"),
        "install": (2, "Configuration script: Install.ps1 at startup",
                    "The zip is in Blob Storage; the plan's managed identity fetches it"),
        "msi": (2, "Set up the third-party CLI (MSI) and COM",
                "msiexec /qn for a silent install, RegAsm /codebase to register"),
        "msmq": (2, "Windows features and the time zone, too",
                 "Install-WindowsFeature and Set-TimeZone run with admin rights"),
        "registry": (2, "Registry adapters: Key Vault → HKLM",
                     "Company name, registration no., connection string, license key: not in code"),
        "mount": (2, "Storage mounts: Azure Files can map to Z:",
                  "The Azure Files connection string comes from Key Vault"),
        "network": (2, "Private access through VNet integration",
                    "Public access is off; Blob and Key Vault use private endpoints"),
        "drive": (3, "Z: drive: read and write on MI", "In this recording, Z: is mapped to local temporary storage"),
        "reg": (3, "Registry: the app reads its values from HKLM", "On regular App Service, the key doesn't exist at all"),
        "reg_more": (3, "Values from Key Vault and from the script",
                     "Connection string is masked; name and registration no. appear on the PDF"),
        "tool": (3, "Third-party CLI: frwcli.exe creates PDFs",
                 "Its license key was written to HKLM by a registry adapter"),
        "com": (3, "COM: objects are created from the ProgID",
                "On regular App Service the class isn't registered, so it fails"),
        "msmq_row": (3, "MSMQ: messages reach the private queue", "Regular App Service has no MSMQ"),
        "setup": (3, "The configuration script's results, too",
                  "The same log goes to Log Analytics (AppServiceConsoleLogs)"),
        "setup_more": (3, "Runbook steps run at every startup", "A replaced instance gets the same configuration"),
        "inv_mi": (4, "Issue an invoice on Managed Instance", "Registry → COM → CLI → Z: → MSMQ, in that order"),
        "result": (4, "All five steps succeeded", "Open the generated PDF"),
        "pdf": (4, "The invoice PDF created by frwcli.exe",
                "Issuer name and registration no. are read from the registry"),
        "lists": (4, "PDF saved to Z:\\Invoices, MSMQ notified", "Issued invoices and the queue's send history"),
        "inv_std": (4, "Regular App Service stops at step 1", "HKLM\\SOFTWARE\\Contoso\\InvoiceSystem doesn't exist"),
    },
}[LANG]
C = CAPTIONS

PARTS = [
    Part("title", still="title.png", still_dur=4.5),
    Part("same", "dash", "cards", -2.2, 8.6, C["same"], [
        Zoom(("link",), 2.0, (0.2, 2.6)),
        Zoom(("std_score",), 1.9, (2.8, 5.4)),
        Zoom(("mi_score",), 1.9, (5.6, 8.4)),
    ]),
    Part("arch", "dash", "arch", -1.5, 9.8, C["arch"], [
        Zoom(("feature_script", "targets_script"), 1.35, (0.3, 3.3)),
        Zoom(("feature_registry", "targets_registry"), 1.35, (3.5, 6.5)),
        Zoom(("feature_mount", "targets_mount"), 1.35, (6.7, 9.6)),
    ]),
    Part("plan", "code_bicep", "plan", -1.9, 5.6, C["plan"], [
        Zoom(("block",), 1.7, (0.4, 5.4)),
    ]),
    Part("install", "code_bicep", "install", -1.8, 6.2, C["install"], [
        Zoom(("block",), 1.4, (0.4, 6.0)),
    ]),
    Part("msi", "code_install", "msi", -1.8, 5.2, C["msi"], [
        Zoom(("block",), 1.45, (0.4, 5.0)),
    ]),
    Part("regasm", "code_install", "com", -1.8, 5.2, C["msi"], [
        Zoom(("block",), 1.3, (0.4, 5.0)),
    ]),
    Part("msmq", "code_install", "msmq", -1.8, 5.0, C["msmq"], [
        Zoom(("block",), 1.4, (0.4, 4.8)),
    ]),
    Part("tz", "code_install", "tz", -0.6, 4.6, C["msmq"], [
        Zoom(("block",), 1.55, (0.3, 4.4)),
    ]),
    Part("registry", "code_bicep", "registry", -1.8, 6.0, C["registry"], [
        Zoom(("block",), 1.55, (0.4, 5.8)),
    ]),
    Part("mount", "code_bicep", "mount", -1.8, 5.6, C["mount"], [
        Zoom(("block",), 1.35, (0.4, 5.4)),
    ]),
    Part("network", "code_bicep", "mounts", -1.8, 5.2, C["network"], [
        Zoom(("block",), 1.7, (0.4, 5.0)),
    ]),
    Part("drive", "dash", "drive", -1.4, 7.6, C["drive"], [
        Zoom(("std_err",), 1.45, (0.3, 3.3)),
        Zoom(("mi_drive", "mi_write", "mi_mount"), 1.45, (3.5, 7.4), mark=None),
    ]),
    Part("reg", "dash", "registry", -1.4, 6.6, C["reg"], [
        Zoom(("std_err",), 1.45, (0.3, 3.2)),
        Zoom(("mi_summary", "mi_key"), 1.3, (3.4, 6.4)),
    ]),
    Part("reg_more", "dash", "registry_more", -1.6, 7.4, C["reg_more"], [
        Zoom(("reg_kv",), 1.4, (0.3, 3.4)),
        Zoom(("reg_issuer",), 1.3, (3.6, 7.2)),
    ]),
    Part("tool", "dash", "tool", -1.4, 7.6, C["tool"], [
        Zoom(("std_err",), 1.45, (0.3, 3.0)),
        Zoom(("mi_console",), 1.25, (3.2, 7.4)),
    ]),
    Part("com", "dash", "com", -1.4, 6.6, C["com"], [
        Zoom(("std_err",), 1.45, (0.3, 3.0)),
        Zoom(("mi_summary", "mi_facts"), 1.3, (3.2, 6.4)),
    ]),
    Part("msmq_row", "dash", "msmq", -1.4, 6.6, C["msmq_row"], [
        Zoom(("std_err",), 1.45, (0.3, 3.0)),
        Zoom(("mi_summary", "mi_facts"), 1.3, (3.2, 6.4)),
    ]),
    Part("setup", "dash", "setup", -1.4, 7.0, C["setup"], [
        Zoom(("mi_run",), 1.35, (0.3, 6.8)),
    ]),
    Part("setup_more", "dash", "setup_more", -1.6, 7.4, C["setup_more"], [
        Zoom(("step_msi",), 1.5, (0.3, 3.6)),
        Zoom(("step_msmq",), 1.5, (3.8, 7.2)),
    ]),
    Part("inv_mi", "invoice_mi", "issued", ("click", -2.2), 6.0, C["inv_mi"], [
        Zoom(("button",), 2.0, (-1.3, 0.25), mark="click"),
        Zoom(("step0", "step1", "step2"), 1.3, (0.3, 3.0)),
        Zoom(("step3", "step4"), 1.3, (3.1, 5.8)),
    ]),
    Part("result", "invoice_mi", "pdf_link", ("result", -1.4), 1.2, C["result"], [
        Zoom(("link",), 2.2, (-1.0, 1.1)),
    ]),
    Part("pdf", "pdf_view", "pdf", -0.5, 11.4, C["pdf"], [
        Zoom(("issuer", "regno"), 1.45, (0.3, 3.5), mark="issuer", pad=6),
        Zoom(("footer",), 1.8, (0.3, 2.8), mark="footer", pad=8),
    ]),
    Part("lists", "invoice_mi", "lists", -1.6, 6.4, C["lists"], [
        Zoom(("issued_head", "issued_first"), 1.8, (0.3, 3.2)),
        Zoom(("queue_head", "queue_first"), 1.8, (3.4, 6.2)),
    ]),
    Part("inv_std", "invoice_std", "issued", ("click", -2.2), 6.6, C["inv_std"], [
        Zoom(("button",), 2.0, (-1.3, 0.25), mark="click"),
        Zoom(("step0",), 1.5, (0.4, 6.4)),
    ]),
    Part("end", still="end.png", still_dur=6.0),
]


def run(cmd: list[str]) -> None:
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode:
        sys.stderr.write(r.stderr[-4000:])
        raise SystemExit(f"command failed: {' '.join(cmd[:6])} ...")


def _fade(t0: float, t1: float, dur: float, d: float = 0.25) -> str:
    f = []
    if t0 > 0:
        f.append(f"fade=t=in:st={t0:.3f}:d={d}:alpha=1")
    if t1 < dur:
        f.append(f"fade=t=out:st={t1 - d:.3f}:d={d}:alpha=1")
    return ("," + ",".join(f)) if f else ""


def render_part(i: int, p: Part) -> Path:
    out = WORK / f"part{i:02d}_{p.name}.mp4"
    enc = ["-c:v", "libx264", "-preset", "medium", "-crf", "16", "-pix_fmt", "yuv420p", "-r", str(FPS), "-an"]
    if p.still:
        run(["ffmpeg", "-y", "-v", "error", "-loop", "1", "-framerate", str(FPS), "-t", f"{p.dur}", "-i", str(WORK / p.still),
             "-vf", "format=yuv420p", *enc, "-t", f"{p.dur}", str(out)])
        return out

    cap = WORK / f"cap_{i:02d}.png"
    caption_png(cap, *p.caption)

    def still(path: Path) -> list[str]:
        return ["-loop", "1", "-framerate", str(FPS), "-t", f"{p.dur + 1:.3f}", "-i", str(path)]

    inputs = ["-ss", f"{p.t0:.3f}", "-t", f"{p.dur:.3f}", "-i", str(RAW / f"{p.scene}.mp4"),
              *still(WORK / "frame_under.png"), *still(WORK / "frame_top.png"), *still(cap)]
    n_in = 4
    lenses = []
    for k, z in enumerate(p.zooms):
        tag = f"{i:02d}_{k}"
        box = lens_assets(tag, z)
        inputs += still(WORK / f"lens_under_{tag}.png") + still(WORK / f"lens_mask_{tag}.png") \
            + still(WORK / f"lens_over_{tag}.png")
        lenses.append((z, box, n_in, n_in + 1, n_in + 2))
        n_in += 3

    chain = [f"[0:v]setpts=PTS-STARTPTS,fps={FPS},tpad=stop_mode=clone:stop_duration=1,split={len(lenses) + 1}[m]"
             + "".join(f"[z{k}]" for k in range(len(lenses)))]
    chain.append(f"[m]scale={VW}:{VH}:flags=lanczos,format=rgba[vid]")
    chain.append(f"[1:v][vid]overlay={VX}:{VY}:shortest=1[c1]")
    chain.append("[c1][2:v]overlay=0:0[c2]")
    last = "c2"
    for k, (z, (lx, ly, lw, lh), iu, im, io) in enumerate(lenses):
        t0, t1 = max(0.0, z.tl[0]), min(z.tl[1], p.dur)
        fade = _fade(t0, t1, p.dur)
        enable = f":enable='between(t,{t0:.3f},{t1:.3f})'"
        sx, sy, sw, sh = z.src
        chain.append(f"[z{k}]crop={sw}:{sh}:{sx}:{sy},scale={lw}:{lh}:flags=lanczos,format=rgba[zs{k}]")
        chain.append(f"[{im}:v]format=gray[zm{k}]")
        chain.append(f"[zs{k}][zm{k}]alphamerge{fade}[zl{k}]")
        chain.append(f"[{iu}:v]format=rgba{fade}[zu{k}]")
        chain.append(f"[{io}:v]format=rgba{fade}[zo{k}]")
        chain.append(f"[{last}][zu{k}]overlay=0:0{enable}[l{k}a]")
        chain.append(f"[l{k}a][zl{k}]overlay={lx}:{ly}{enable}[l{k}b]")
        chain.append(f"[l{k}b][zo{k}]overlay=0:0{enable}[l{k}c]")
        last = f"l{k}c"
    chain.append(f"[{last}][3:v]overlay=0:0,format=yuv420p[out]")
    run(["ffmpeg", "-y", "-v", "error", *inputs, "-filter_complex", ";".join(chain), "-map", "[out]",
         *enc, "-t", f"{p.dur}", str(out)])
    return out


def preview_stills() -> None:
    """Composite QA stills with Pillow, mirroring the ffmpeg layout (one per lens, or the part midpoint)."""
    out_dir = VIDEO_DIR / "work" / f"stills{SUFFIX}"
    out_dir.mkdir(parents=True, exist_ok=True)
    for f in out_dir.glob("*.png"):
        f.unlink()
    under = Image.open(WORK / "frame_under.png").convert("RGBA")
    top = Image.open(WORK / "frame_top.png").convert("RGBA")
    for i, p in enumerate(PARTS):
        if p.still:
            Image.open(WORK / p.still).save(out_dir / f"{i:02d}_{p.name}.png")
            continue
        cap = WORK / f"cap_{i:02d}.png"
        caption_png(cap, *p.caption)
        boxes = [lens_assets(f"{i:02d}_{k}", z) for k, z in enumerate(p.zooms)]
        times = [min((max(z.tl[0], 0) + min(z.tl[1], p.dur)) / 2 + 0.6, min(z.tl[1], p.dur) - 0.1) for z in p.zooms] \
            or [p.dur / 2]
        for n, t in enumerate(times):
            raw = WORK / "still_src.png"
            run(["ffmpeg", "-y", "-v", "error", "-ss", f"{p.t0 + t:.3f}", "-i", str(RAW / f"{p.scene}.mp4"),
                 "-frames:v", "1", str(raw)])
            frame = Image.open(raw).convert("RGBA")
            img = under.copy()
            img.alpha_composite(frame.resize((VW, VH), Image.LANCZOS), (VX, VY))
            img.alpha_composite(top)
            for k, (z, (lx, ly, lw, lh)) in enumerate(zip(p.zooms, boxes)):
                if not (z.tl[0] <= t < z.tl[1]):
                    continue
                tag = f"{i:02d}_{k}"
                sx, sy, sw, sh = z.src
                img.alpha_composite(Image.open(WORK / f"lens_under_{tag}.png").convert("RGBA"))
                lens = frame.crop((sx, sy, sx + sw, sy + sh)).resize((lw, lh), Image.LANCZOS)
                lens.putalpha(Image.open(WORK / f"lens_mask_{tag}.png"))
                img.alpha_composite(lens, (lx, ly))
                img.alpha_composite(Image.open(WORK / f"lens_over_{tag}.png").convert("RGBA"))
            img.alpha_composite(Image.open(cap).convert("RGBA"))
            img.convert("RGB").save(out_dir / f"{i:02d}_{p.name}_{n}.png")
    print("stills written to", out_dir)


def probe_duration(path: Path) -> float:
    r = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(path)],
                       capture_output=True, text=True)
    return float(r.stdout.strip())


def main() -> None:
    WORK.mkdir(parents=True, exist_ok=True)
    bg = gradient_bg()
    build_frame_layers(bg)
    title_card(bg, WORK / "title.png")
    end_card(bg, WORK / "end.png")
    if "--preview" in sys.argv:
        for i, p in enumerate(PARTS):
            if p.caption:
                caption_png(WORK / f"cap_{i:02d}.png", *p.caption)
        print("assets rendered to", WORK)
        return
    pdf_scene()
    for p in PARTS:
        resolve(p)
        if not p.still:
            avail = scene(p.scene).get("duration") or probe_duration(RAW / f"{p.scene}.mp4")
            if p.t1 > avail + 0.05:
                raise ValueError(f"{p.name}: ends at {p.t1:.2f}s but {p.scene} is {avail:.2f}s long")
    if "--stills" in sys.argv:
        preview_stills()
        return

    clips = []
    for i, p in enumerate(PARTS):
        out = render_part(i, p)
        clips.append((p, out, probe_duration(out)))
        print(f"part {i:02d} {p.name:10s} {clips[-1][2]:6.2f}s")

    inputs, filters, timeline = [], [], []
    offset = 0.0
    prev = "0:v"
    for i, (p, path, dur) in enumerate(clips):
        inputs += ["-i", str(path)]
        start = 0.0 if i == 0 else offset
        timeline.append({"part": p.name, "start": round(start, 2), "end": round(start + dur, 2),
                         "caption": p.caption[1] if p.caption else None,
                         "sub": p.caption[2] if p.caption else None})
        if i == 0:
            offset = dur - XFADE
            continue
        label = f"x{i}"
        filters.append(f"[{prev}][{i}:v]xfade=transition=fade:duration={XFADE}:offset={offset:.3f}[{label}]")
        prev = label
        offset += dur - XFADE
    total = offset + XFADE
    filters.append(f"[{prev}]fade=t=in:st=0:d=0.6,fade=t=out:st={total - 0.8:.3f}:d=0.8,format=yuv420p[vout]")
    inputs += ["-f", "lavfi", "-t", f"{total:.3f}", "-i", "anullsrc=r=48000:cl=stereo"]
    run(["ffmpeg", "-y", "-v", "error", *inputs, "-filter_complex", ";".join(filters),
         "-map", "[vout]", "-map", f"{len(clips)}:a", "-c:v", "libx264", "-preset", "slow", "-crf", "18",
         "-pix_fmt", "yuv420p", "-r", str(FPS), "-c:a", "aac", "-b:a", "96k", "-shortest",
         "-movflags", "+faststart", str(OUTPUT)])
    TIMELINE.write_text(json.dumps({"total": round(total, 2), "parts": timeline}, ensure_ascii=False, indent=2),
                        encoding="utf-8")
    print(f"wrote {OUTPUT} ({probe_duration(OUTPUT):.2f}s)")


if __name__ == "__main__":
    main()
