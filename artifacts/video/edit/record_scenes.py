"""Record the demo scenes from the deployed apps with headless Chromium.

Usage:
  python record_scenes.py [--lang ja|en] --mi https://<mi-app>.azurewebsites.net --std https://<std-app>.azurewebsites.net [scene ...]

Each scene is captured with the DevTools screencast (1440x810 CSS px at 4/3 scale = 1920x1080 frames)
and written to ../raw/<scene>.mp4 (../raw_en/ with --lang en). Element positions (in frame pixels) and timings
are saved next to it as <scene>.json so that the video build script can place captions and magnifiers.
--lang selects the UI labels to look for; the apps must be deployed with the same UiLanguage.
Scenes: dash, invoice_mi, invoice_std, code_bicep, code_install (default: all).
"""
from __future__ import annotations

import argparse
import asyncio
import base64
import json
import shutil
import subprocess
import time
from pathlib import Path

from playwright.async_api import Page, async_playwright

from code_view import build_code_pages

VIDEO_DIR = Path(__file__).resolve().parent.parent
RAW = VIDEO_DIR / "raw"
WORK = VIDEO_DIR / "work" / "record"
LANG = "ja"
# UI labels the recorder locates on the dashboard and invoice pages (must match the app's UiLanguage).
LABELS = {
    "ja": {"drive": "ドライブ", "write": "書き込みテスト", "mount": "構成上のマウント種別", "key": "キー",
           "run": ["実行したホスト", "開始", "完了", "スクリプトのバージョン"], "logs": "プラットフォームのログ",
           "issue": "請求書を発行する", "open_pdf": "PDF を開く", "locale": "ja-JP"},
    "en": {"drive": "Drive", "write": "Write test", "mount": "Configured mount type", "key": "Key",
           "run": ["Host", "Started", "Completed", "Script version"], "logs": "Platform logs",
           "issue": "Issue invoice", "open_pdf": "Open PDF", "locale": "en-US"},
}
CSS_W, CSS_H, DSF = 1440, 810, 4 / 3
FPS = 30

CURSOR_JS = r"""
(() => {
  const install = () => {
    if (document.getElementById('__demo_cursor')) return;
    const style = document.createElement('style');
    style.textContent = 'html{scroll-behavior:auto!important;scrollbar-width:none}::-webkit-scrollbar{display:none}';
    document.documentElement.appendChild(style);
    const c = document.createElement('div');
    c.id = '__demo_cursor';
    c.innerHTML = '<svg width="30" height="30" viewBox="0 0 30 30"><path d="M4 2.5 L4 23.5 L9.6 18.3 L13.6 27.2 L17.4 25.6 L13.4 16.9 L21 16.9 Z" fill="#fff" stroke="#111" stroke-width="1.7" stroke-linejoin="round"/></svg>';
    Object.assign(c.style, {position: 'fixed', left: '0', top: '0', width: '30px', height: '30px', pointerEvents: 'none',
      zIndex: '2147483647', transform: 'translate(-120px,-120px)', filter: 'drop-shadow(0 2px 3px rgba(0,0,0,.5))'});
    document.documentElement.appendChild(c);
    const place = (x, y) => { c.style.transform = `translate(${x - 4}px,${y - 2}px)`; };
    const saved = JSON.parse(sessionStorage.getItem('__demo_cursor') || 'null');
    if (saved) place(saved[0], saved[1]);
    document.addEventListener('mousemove', e => {
      place(e.clientX, e.clientY);
      sessionStorage.setItem('__demo_cursor', JSON.stringify([e.clientX, e.clientY]));
    }, true);
    document.addEventListener('mousedown', e => {
      const r = document.createElement('div');
      Object.assign(r.style, {position: 'fixed', left: (e.clientX - 20) + 'px', top: (e.clientY - 20) + 'px', width: '40px',
        height: '40px', borderRadius: '50%', border: '3px solid rgba(76,194,255,.95)', pointerEvents: 'none',
        zIndex: '2147483646', transition: 'transform .5s ease-out, opacity .5s ease-out'});
      document.documentElement.appendChild(r);
      requestAnimationFrame(() => requestAnimationFrame(() => { r.style.transform = 'scale(1.9)'; r.style.opacity = '0'; }));
      setTimeout(() => r.remove(), 700);
    }, true);
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', install); else install();
})();
"""

# Rect specs: {"sel": css, "idx": n, "within": css, "text": substring, "fact": <dt> label, "facts": [<dt> labels],
#              "titles": [.items li titles], "inline": measure the text instead of the box, "pad": css px}.
#              "facts" and "titles" return the union of the matches.
RECT_JS = r"""
(specs) => {
  const dsf = window.devicePixelRatio;
  const pick = (spec) => {
    const scope = spec.within ? document.querySelector(spec.within) : document;
    if (!scope) return null;
    if (spec.fact || spec.facts) {
      const want = spec.facts || [spec.fact];
      const dts = [...scope.querySelectorAll('dt')].filter(d => want.includes(d.textContent.trim()));
      return dts.length === want.length ? dts.flatMap(d => [d, d.nextElementSibling]) : null;
    }
    if (spec.titles) {
      const lis = [...scope.querySelectorAll('.items li')]
        .filter(li => spec.titles.includes(li.querySelector('.it-title')?.textContent.trim()));
      return lis.length === spec.titles.length ? lis : null;
    }
    let nodes = [...scope.querySelectorAll(spec.sel)];
    if (spec.text) nodes = nodes.filter(n => n.textContent.includes(spec.text));
    const n = nodes[spec.idx || 0];
    return n ? [n] : null;
  };
  const out = {};
  for (const [name, spec] of Object.entries(specs)) {
    const els = pick(spec);
    if (!els) { out[name] = null; continue; }
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const e of els) {
      let r = e.getBoundingClientRect();
      if (spec.inline) { const rg = document.createRange(); rg.selectNodeContents(e); r = rg.getBoundingClientRect(); }
      x0 = Math.min(x0, r.left); y0 = Math.min(y0, r.top); x1 = Math.max(x1, r.right); y1 = Math.max(y1, r.bottom);
    }
    const p = spec.pad || 0;
    out[name] = [Math.round((x0 - p) * dsf), Math.round((y0 - p) * dsf), Math.round((x1 - x0 + 2 * p) * dsf),
                 Math.round((y1 - y0 + 2 * p) * dsf)];
  }
  return out;
}
"""

SCROLL_JS = r"""
([y, ms]) => new Promise(res => {
  const s = window.scrollY, d = y - s, t0 = performance.now();
  if (Math.abs(d) < 1) return res();
  const f = now => {
    const k = Math.min(1, (now - t0) / ms);
    const e = k < .5 ? 4 * k * k * k : 1 - Math.pow(-2 * k + 2, 3) / 2;
    window.scrollTo(0, s + d * e);
    k < 1 ? requestAnimationFrame(f) : res();
  };
  requestAnimationFrame(f);
})
"""


class Scene:
    def __init__(self, name: str, page: Page):
        self.name, self.page = name, page
        self.frames: list[tuple[float, str]] = []
        self.marks: list[dict] = []
        self.cursor = (CSS_W * 0.62, CSS_H * 0.72)

    async def start(self) -> None:
        self.cdp = await self.page.context.new_cdp_session(self.page)
        self.cdp.on("Page.screencastFrame", self._on_frame)
        await self.cdp.send("Page.startScreencast", {"format": "jpeg", "quality": 94, "maxWidth": 1920,
                                                      "maxHeight": 1080, "everyNthFrame": 1})

    def _on_frame(self, params: dict) -> None:
        self.frames.append((params["metadata"].get("timestamp") or time.time(), params["data"]))
        asyncio.ensure_future(self.cdp.send("Page.screencastFrameAck", {"sessionId": params["sessionId"]}))

    async def mark(self, name: str, specs: dict | None = None) -> dict:
        rects = await self.page.evaluate(RECT_JS, specs or {})
        missing = [k for k, v in rects.items() if v is None]
        if missing:
            raise RuntimeError(f"{self.name}/{name}: elements not found: {missing}")
        for k, (x, y, w, h) in rects.items():
            if y < 0 or y + h > CSS_H * DSF + 1 or x < 0 or x + w > CSS_W * DSF + 1:
                print(f"  warning: {self.name}/{name}/{k} is outside the viewport: {[x, y, w, h]}")
        self.marks.append({"name": name, "wall": time.time(), "rects": rects})
        return rects

    async def hold(self, seconds: float) -> None:
        await asyncio.sleep(seconds)

    async def scroll_to(self, y: float, ms: int = 1100) -> None:
        await self.page.evaluate(SCROLL_JS, [max(0, y), ms])
        await asyncio.sleep(0.15)

    async def scroll_to_el(self, selector: str, idx: int = 0, offset: int = 24, ms: int = 1100) -> None:
        top = await self.page.evaluate(
            "([s, i]) => document.querySelectorAll(s)[i].getBoundingClientRect().top + window.scrollY", [selector, idx])
        await self.scroll_to(top - offset, ms)

    async def reveal(self, selector: str, margin: int = 16, ms: int = 1000) -> None:
        """Scroll as little as possible so the element sits fully between the sticky header and the bottom edge."""
        top, h, y = await self.page.evaluate(
            "s => { const r = document.querySelector(s).getBoundingClientRect();"
            " return [r.top + scrollY, r.height, scrollY]; }", selector)
        target = min(top - HEADER - margin, max(y, top + h - CSS_H + margin))
        if abs(target - y) > 2:
            await self.scroll_to(target, ms)

    async def move_to(self, x: float, y: float, ms: int = 700) -> None:
        x0, y0 = self.cursor
        steps = max(8, int(ms / 16))
        for i in range(1, steps + 1):
            k = i / steps
            e = 1 - (1 - k) ** 3
            await self.page.mouse.move(x0 + (x - x0) * e, y0 + (y - y0) * e)
            await asyncio.sleep(ms / 1000 / steps)
        self.cursor = (x, y)

    async def move_to_el(self, locator, ms: int = 700) -> None:
        box = await locator.bounding_box()
        await self.move_to(box["x"] + box["width"] * 0.5, box["y"] + box["height"] * 0.55, ms)

    async def stop(self) -> Path:
        await asyncio.sleep(0.3)
        end_wall = time.time()
        await self.cdp.send("Page.stopScreencast")
        await asyncio.sleep(0.2)
        frames = sorted(self.frames)
        if not frames:
            raise RuntimeError(f"{self.name}: no frames captured")
        tmp = WORK / self.name
        shutil.rmtree(tmp, ignore_errors=True)
        tmp.mkdir(parents=True)
        # The screencast only emits frames when pixels change; hold each frame until the next one.
        lines = []
        t_first = frames[0][0]
        for i, (ts, data) in enumerate(frames):
            path = tmp / f"f{i:05d}.jpg"
            path.write_bytes(base64.b64decode(data))
            nxt = frames[i + 1][0] if i + 1 < len(frames) else max(end_wall, ts + 0.1)
            lines += [f"file '{path.as_posix()}'", f"duration {max(nxt - ts, 0.001):.4f}"]
        lines.append(f"file '{(tmp / f'f{len(frames) - 1:05d}.jpg').as_posix()}'")
        (tmp / "list.txt").write_text("\n".join(lines), encoding="utf-8")
        out = RAW / f"{self.name}.mp4"
        subprocess.run(["ffmpeg", "-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", str(tmp / "list.txt"),
                        "-vf", f"scale=1920:1080:flags=lanczos,fps={FPS},format=yuv420p", "-c:v", "libx264",
                        "-preset", "medium", "-crf", "12", "-movflags", "+faststart", str(out)], check=True)
        meta = {"scene": self.name, "frames": len(frames), "duration": round(end_wall - t_first, 3),
                "marks": [{"name": m["name"], "t": round(m["wall"] - t_first, 3), "rects": m["rects"]}
                          for m in self.marks]}
        (RAW / f"{self.name}.json").write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
        shutil.rmtree(tmp, ignore_errors=True)
        print(f"{self.name}: {len(frames)} frames, {meta['duration']} s -> {out.name}")
        return out


# ------------------------------------------------------------------------------------------------ scenes

ROW = "#matrix .check-row"
HEADER = 64  # height of the sticky site header in CSS px


def cell(row: int, env: int) -> str:
    return f"{ROW}:nth-child({row + 1}) .check-cells .cell:nth-child({env + 1})"


async def wait_dashboard(page: Page) -> None:
    await page.wait_for_function(
        "document.querySelectorAll('#matrix .check-row .check-head').length >= 7"
        " && document.querySelectorAll('.env-card .env-ring').length === 2", timeout=120000)


async def scene_dash(browser, mi: str) -> None:
    ctx = await new_context(browser)
    page = await ctx.new_page()
    await page.goto(mi + "/", wait_until="networkidle")  # warm up both apps
    await wait_dashboard(page)
    await page.goto("about:blank")
    s = Scene("dash", page)
    await s.start()
    await s.hold(0.4)
    await page.goto(mi + "/", wait_until="domcontentloaded")
    await wait_dashboard(page)
    await s.hold(1.6)
    await s.mark("cards", {
        "std_card": {"sel": ".env-card.kind-standard"},
        "mi_card": {"sel": ".env-card.kind-managed-instance"},
        "std_score": {"sel": ".env-card.kind-standard .env-ring", "pad": 6},
        "mi_score": {"sel": ".env-card.kind-managed-instance .env-ring", "pad": 6},
        "std_caption": {"sel": ".env-card.kind-standard .env-caption", "pad": 4},
        "mi_caption": {"sel": ".env-card.kind-managed-instance .env-caption", "pad": 4},
        "std_title": {"sel": ".env-card.kind-standard h3", "pad": 4},
        "mi_title": {"sel": ".env-card.kind-managed-instance h3", "pad": 4},
        "link": {"sel": ".env-link", "pad": 6},
    })
    await s.hold(9.0)

    await s.scroll_to_el("#arch-title", offset=HEADER + 16)
    await s.hold(0.4)
    await s.mark("arch", {
        "arch": {"sel": "#arch"},
        "feature_script": {"sel": "#arch .arch-node.feature", "idx": 0},
        "feature_registry": {"sel": "#arch .arch-node.feature", "idx": 1},
        "feature_mount": {"sel": "#arch .arch-node.feature", "idx": 2},
        "targets_script": {"sel": "#arch .arch-targets", "idx": 0},
        "targets_registry": {"sel": "#arch .arch-targets", "idx": 1},
        "targets_mount": {"sel": "#arch .arch-targets", "idx": 2},
        "foot": {"sel": "#arch .arch-foot"},
    })
    await s.hold(10.0)

    L = LABELS[LANG]
    rows = [
        ("drive", 1, {"std_err": {"sel": ".error-box", "within": cell(1, 0)},
                      "mi_summary": {"sel": ".cell-summary", "within": cell(1, 1)},
                      "mi_drive": {"fact": L["drive"], "within": cell(1, 1), "pad": 4},
                      "mi_write": {"fact": L["write"], "within": cell(1, 1), "pad": 4},
                      "mi_mount": {"fact": L["mount"], "within": cell(1, 1), "pad": 4}}),
        ("registry", 2, {"std_err": {"sel": ".error-box", "within": cell(2, 0)},
                         "mi_summary": {"sel": ".cell-summary", "within": cell(2, 1)},
                         "mi_key": {"fact": L["key"], "within": cell(2, 1), "pad": 4}}),
        ("tool", 3, {"std_err": {"sel": ".error-box", "within": cell(3, 0)},
                     "mi_facts": {"sel": ".facts", "within": cell(3, 1)},
                     "mi_console": {"sel": ".console", "within": cell(3, 1)},
                     "mi_summary": {"sel": ".cell-summary", "within": cell(3, 1)}}),
        ("com", 4, {"std_err": {"sel": ".error-box", "within": cell(4, 0)},
                    "mi_summary": {"sel": ".cell-summary", "within": cell(4, 1)},
                    "mi_facts": {"sel": ".facts", "within": cell(4, 1)}}),
        ("msmq", 5, {"std_err": {"sel": ".error-box", "within": cell(5, 0)},
                     "mi_summary": {"sel": ".cell-summary", "within": cell(5, 1)},
                     "mi_facts": {"sel": ".facts", "within": cell(5, 1)}}),
        ("setup", 6, {"std_summary": {"sel": ".cell-summary", "within": cell(6, 0)},
                      "mi_summary": {"sel": ".cell-summary", "within": cell(6, 1)},
                      "mi_run": {"facts": L["run"],
                                 "within": cell(6, 1), "pad": 4},
                      "mi_logs": {"fact": L["logs"], "within": cell(6, 1), "pad": 4}}),
    ]
    # Rows taller than the viewport get a second stop further down, marked as "<row>_more".
    more = {
        "registry": (cell(2, 1) + " .items", {
            "mi_items": {"sel": ".items", "within": cell(2, 1)},
            "reg_kv": {"titles": ["DbConnectionString"], "within": cell(2, 1), "pad": 4},
            "reg_issuer": {"titles": ["IssuerName", "IssuerPhone", "IssuerRegistrationNo"], "within": cell(2, 1),
                           "pad": 4},
            "reg_script": {"titles": ["ConfiguredBy"], "within": cell(2, 1), "pad": 4}}),
        "setup": (cell(6, 1) + " .items-title", {
            f"step_{key}": {"titles": [title], "within": cell(6, 1), "pad": 4} for key, title in [
                ("tz", "Set time zone"), ("msi", "Install Fabrikam ReportWriter CLI (MSI)"),
                ("com", "Register COM component ContosoLegacy.TaxCalculator"),
                ("msmq", "Enable Windows feature MSMQ-Server"), ("queue", "Create private queue contoso-invoice-events"),
                ("reg", "Write non-secret registry values")]}),
    }
    for name, idx, specs in rows:
        await s.scroll_to_el(ROW, idx, offset=HEADER + 20)
        await s.hold(0.3)
        row = f"{ROW}:nth-child({idx + 1})"
        specs = dict(specs, head={"sel": f"{row} .check-head"}, std_cell={"sel": cell(idx, 0)},
                     mi_cell={"sel": cell(idx, 1)}, legacy={"sel": f"{row} .check-legacy"},
                     feature={"sel": f"{row} .check-feature"})
        await s.mark(name, specs)
        await s.hold(8.0)
        if name in more:
            target, more_specs = more[name]
            await s.scroll_to_el(target, offset=HEADER + 24)
            await s.hold(0.3)
            await s.mark(name + "_more", more_specs)
            await s.hold(8.0)
    await s.stop()
    await ctx.close()


async def scene_invoice(browser, base: str, name: str, success: bool) -> Path | None:
    ctx = await new_context(browser)
    page = await ctx.new_page()
    await page.goto(base + "/Invoices.aspx", wait_until="networkidle")
    s = Scene(name, page)
    await s.start()
    await s.hold(1.0)
    await s.mark("form", {"form": {"sel": ".form-card"}, "pipeline": {"sel": ".pipeline-card"}})
    button = page.get_by_role("button", name=LABELS[LANG]["issue"])
    box = await button.bounding_box()
    if box["y"] + box["height"] > CSS_H - 60:
        await s.scroll_to(box["y"] + box["height"] - CSS_H + 120, 1000)
        await s.hold(0.3)
    await s.move_to_el(button, 1100)
    await s.hold(0.5)
    await s.mark("click", {"button": {"sel": ".form-actions .btn-primary", "pad": 6}})
    async with page.expect_navigation(wait_until="networkidle"):
        await page.mouse.down()
        await asyncio.sleep(0.08)
        await page.mouse.up()
    await s.hold(0.8)
    await s.reveal(".pipeline", margin=12)
    await s.hold(0.3)
    step_specs = {f"step{i}": {"sel": ".pipeline li.step", "idx": i} for i in range(5)}
    step_specs["steps"] = {"sel": ".pipeline"}
    await s.mark("issued", step_specs)
    pdf_path = None
    if success:
        await s.hold(6.0)
        await s.reveal(".result", margin=24)
        await s.hold(0.3)
        await s.mark("result", {"result": {"sel": ".result"}})
        link = page.locator(".result a", has_text=LABELS[LANG]["open_pdf"])
        await s.move_to_el(link, 900)
        await s.hold(0.6)
        await s.mark("pdf_link", {"link": {"sel": ".result a.btn", "pad": 6}})
        href = await link.get_attribute("href")
        pdf_url = await page.evaluate("h => new URL(h, location.href).href", href)
        b64 = await page.evaluate("""async u => {
            const r = await fetch(u, {credentials: 'same-origin'});
            const b = new Uint8Array(await r.arrayBuffer());
            let s = '';
            for (let i = 0; i < b.length; i += 0x8000) s += String.fromCharCode.apply(null, b.subarray(i, i + 0x8000));
            return btoa(s);
        }""", pdf_url)
        pdf_path = RAW / "invoice_mi.pdf"
        pdf_path.write_bytes(base64.b64decode(b64))
        await s.hold(1.4)
        await s.scroll_to_el("#issued-title", offset=HEADER + 20, ms=1300)
        await s.hold(0.3)
        issued, queue = "section.card:has(#issued-title)", "section.card:has(#queue-title)"
        await s.mark("lists", {"issued": {"sel": issued}, "queue": {"sel": queue},
                               "issued_head": {"sel": "h2", "within": issued, "pad": 4, "inline": True},
                               "issued_first": {"sel": "table.grid td", "within": issued, "pad": 4, "inline": True},
                               "issued_row": {"sel": "table.grid tr", "idx": 1, "within": issued, "pad": 2},
                               "queue_head": {"sel": "h2", "within": queue, "pad": 4, "inline": True},
                               "queue_first": {"sel": "table.grid td", "within": queue, "pad": 4, "inline": True},
                               "queue_row": {"sel": "table.grid tr", "idx": 1, "within": queue, "pad": 2}})
        await s.hold(8.0)
    else:
        await s.hold(9.0)
    await s.stop()
    await ctx.close()
    return pdf_path


async def scene_code(browser, name: str, html: Path, stops: list[tuple[str, int, int]]) -> None:
    """stops: (mark name, first line, last line). Each block is scrolled into the upper part and highlighted."""
    ctx = await new_context(browser)
    page = await ctx.new_page()
    await page.goto(html.as_uri(), wait_until="load")
    s = Scene(name, page)
    await s.start()
    await s.hold(1.2)
    for mark, first, last in stops:
        top = await page.evaluate(
            "n => document.querySelector(`[data-line='${n}']`).getBoundingClientRect().top + scrollY", first)
        await s.scroll_to(top - 104, 1200)  # just below the sticky tab bar and breadcrumb, leaving room for the lens
        await page.evaluate("([a, b]) => window.focusLines(a, b)", [first, last])
        await s.hold(0.5)
        await s.mark(mark, {"block": {"sel": ".focus-box", "pad": 2}})
        await s.hold(8.0)
        await page.evaluate("() => window.focusLines(0, 0)")
    await s.stop()
    await ctx.close()


async def new_context(browser):
    ctx = await browser.new_context(viewport={"width": CSS_W, "height": CSS_H}, device_scale_factor=DSF,
                                    locale=LABELS[LANG]["locale"], timezone_id="Asia/Tokyo", color_scheme="dark")
    await ctx.add_init_script(CURSOR_JS)
    return ctx


async def main() -> None:
    global RAW, WORK, LANG
    ap = argparse.ArgumentParser()
    ap.add_argument("--lang", choices=sorted(LABELS), default="ja")
    ap.add_argument("--mi", required=True)
    ap.add_argument("--std", required=True)
    ap.add_argument("scenes", nargs="*", default=["dash", "invoice_mi", "invoice_std", "code_bicep", "code_install"])
    a = ap.parse_args()
    LANG = a.lang
    if LANG != "ja":
        RAW = VIDEO_DIR / f"raw_{LANG}"
        WORK = VIDEO_DIR / "work" / f"record_{LANG}"
    RAW.mkdir(parents=True, exist_ok=True)
    WORK.mkdir(parents=True, exist_ok=True)
    pages = build_code_pages(WORK, LANG)
    async with async_playwright() as p:
        browser = await p.chromium.launch()
        for scene in a.scenes:
            if scene == "dash":
                await scene_dash(browser, a.mi.rstrip("/"))
            elif scene == "invoice_mi":
                await scene_invoice(browser, a.mi.rstrip("/"), "invoice_mi", True)
            elif scene == "invoice_std":
                await scene_invoice(browser, a.std.rstrip("/"), "invoice_std", False)
            elif scene in ("code_bicep", "code_install"):
                cp = pages[scene]
                await scene_code(browser, scene, cp.path, cp.stops)
            else:
                raise SystemExit(f"unknown scene {scene}")
        await browser.close()


if __name__ == "__main__":
    asyncio.run(main())
