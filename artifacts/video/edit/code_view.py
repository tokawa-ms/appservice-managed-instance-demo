"""Render excerpts of the real Bicep and Install.ps1 files as editor-like HTML pages for recording.

Line numbers match the source files. Each page exposes window.focusLines(first, last), which dims
the other lines and positions an invisible .focus-box over the block so the recorder can measure it
(the magnifier draws the visible highlight). focusLines(0, 0) clears it.
"""
from __future__ import annotations

import html
import re
from dataclasses import dataclass
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]

STYLE = """
:root { --bg:#1e1f22; --panel:#18191c; --line:#2b2d31; --text:#d4d4d4; --num:#6e7681; --accent:#4cc2ff; }
* { box-sizing: border-box; }
html, body { margin: 0; background: var(--bg); color: var(--text); }
body { font: 15px/1.5 "Segoe UI", "BIZ UDPGothic", "Yu Gothic UI", sans-serif; }
.tabs { position: sticky; top: 0; z-index: 5; display: flex; align-items: stretch; height: 46px; background: var(--panel);
        border-bottom: 1px solid var(--line); }
.tab { display: flex; align-items: center; gap: 10px; padding: 0 22px; color: #9da5b4; border-right: 1px solid var(--line); font-size: 15px; }
.tab.active { background: var(--bg); color: #fff; box-shadow: inset 0 2px 0 var(--accent); }
.tab .ico { width: 18px; height: 18px; border-radius: 4px; display: grid; place-items: center; font: 700 11px "Segoe UI"; color: #0b1220; }
.crumb { position: sticky; top: 46px; z-index: 5; height: 34px; display: flex; align-items: center; gap: 8px; padding: 0 22px;
         background: var(--bg); color: #9da5b4; font-size: 14px; border-bottom: 1px solid #25272b; }
.crumb b { color: #e6e6e6; font-weight: 600; }
.crumb .note { margin-left: auto; color: #8b949e; }
.code { position: relative; padding: 14px 0 420px; font: 17px/1.45 "Cascadia Mono", "Cascadia Code", Consolas, "BIZ UDGothic", monospace; }
.ln { display: flex; white-space: pre; transition: opacity .35s ease; }
.ln .n { flex: 0 0 74px; padding-right: 22px; text-align: right; color: var(--num); user-select: none; }
.ln .t { flex: 1; padding-right: 24px; }
.code.focusing .ln { opacity: .32; }
.code.focusing .ln.on { opacity: 1; }
.focus-box { position: absolute; left: 60px; right: 18px; pointer-events: none; }
.gap .t { color: #6e7681; font-style: italic; }
.c { color: #6a9955; } .s { color: #ce9178; } .k { color: #569cd6; } .p { color: #9cdcfe; } .f { color: #dcdcaa; }
.v { color: #9cdcfe; } .o { color: #c586c0; } .nmb { color: #b5cea8; } .ty { color: #4ec9b0; }
"""

SCRIPT = """
window.focusLines = (a, b) => {
  const code = document.querySelector('.code');
  const box = document.querySelector('.focus-box');
  document.querySelectorAll('.ln.on').forEach(e => e.classList.remove('on'));
  if (!a) { code.classList.remove('focusing'); box.classList.remove('show'); return; }
  const lines = [...document.querySelectorAll('.ln[data-line]')].filter(e => +e.dataset.line >= a && +e.dataset.line <= b);
  lines.forEach(e => e.classList.add('on'));
  code.classList.add('focusing');
  const first = lines[0], last = lines[lines.length - 1];
  box.style.top = (first.offsetTop - 6) + 'px';
  box.style.height = (last.offsetTop + last.offsetHeight - first.offsetTop + 12) + 'px';
  // Fit the box to the longest focused line so the magnifier does not waste width on empty space.
  const host = box.offsetParent.getBoundingClientRect();
  let right = 0;
  for (const e of lines) {
    const t = e.querySelector('.t');
    if (!t || !t.textContent.trim()) continue;
    const r = document.createRange();
    r.selectNodeContents(t);
    right = Math.max(right, r.getBoundingClientRect().right);
  }
  box.style.right = 'auto';
  box.style.width = Math.max(240, right - host.left - 60 + 16) + 'px';
  box.classList.add('show');
};
"""


def _span(cls: str, text: str) -> str:
    return f'<span class="{cls}">{html.escape(text)}</span>'


BICEP = re.compile(r"(?P<c>//.*$)|(?P<s>'(?:[^'\\]|\\.)*')|(?P<k>\b(?:resource|var|param|output|module|if|existing|for|in)\b)"
                   r"|(?P<b>\b(?:true|false|null)\b)|(?P<nmb>\b\d+\b)|(?P<p>\b[A-Za-z_]\w*(?=\s*:))|(?P<o>[?!])")
PS = re.compile(r"(?P<c>#.*$)|(?P<s>'(?:[^']|'')*'|\"(?:[^\"`]|`.)*\")|(?P<v>\$(?:env:)?\w+)"
                r"|(?P<k>\b(?:if|else|elseif|foreach|in|return|throw|try|catch|finally|function|param)\b)"
                r"|(?P<f>\b[A-Z][a-z]+-[A-Z][A-Za-z]+\b)|(?P<o>\s-[a-zA-Z]+\b)|(?P<ty>\[[A-Za-z.]+\])|(?P<nmb>\b\d+\b)")


def highlight(line: str, rx: re.Pattern) -> str:
    out, pos = [], 0
    for m in rx.finditer(line):
        out.append(html.escape(line[pos:m.start()]))
        kind = m.lastgroup
        cls = {"b": "k"}.get(kind, kind)
        out.append(_span(cls, m.group()))
        pos = m.end()
    out.append(html.escape(line[pos:]))
    return "".join(out)


def find_line(lines: list[str], needle: str, start: int = 1) -> int:
    for i in range(start - 1, len(lines)):
        if needle in lines[i]:
            return i + 1
    raise ValueError(f"not found: {needle!r}")


JP_CHARS = re.compile(r"[\u3000-\u30ff\u4e00-\u9fff\uff00-\uffef]")

# English rendering of the Japanese comments that appear in the excerpts (the source files stay unchanged).
COMMENTS_EN = {
    "// LocalStorage は明示指定時のみ。一時ストレージを永続共有の代わりに自動選択しない。":
        "// Use LocalStorage only when requested; never as an automatic fallback for the share.",
    "// 構成スクリプト: MSI のサイレント インストール、COM 登録、MSMQ 有効化、非機密レジストリ値の書き込み":
        "// Configuration script: silent MSI install, COM registration, MSMQ, non-secret registry values",
    "// レジストリ アダプター: Key Vault のシークレットを HKLM のレジストリ値として見せる":
        "// Registry adapters: expose Key Vault secrets as HKLM registry values",
    "// ストレージ マウント: ファイル共有を Z: ドライブとして割り当てる":
        "// Storage mounts: map the file share to the Z: drive",
}
NOTES = {
    "ja": {"bicep": "Managed Instance プラン (Microsoft.Web/serverfarms)",
           "install": "構成スクリプト (インスタンス起動時に管理者権限で実行)"},
    "en": {"bicep": "Managed Instance plan (Microsoft.Web/serverfarms)",
           "install": "Configuration script (runs with admin rights at instance startup)"},
}


def localize(lines: list[str], ranges: list[tuple[int, int]], lang: str) -> list[str]:
    """Return lines with the excerpt's Japanese comments translated; line numbers are preserved."""
    if lang == "ja":
        return lines
    out = list(lines)
    for a, b in ranges:
        for n in range(a, b + 1):
            line = out[n - 1]
            stripped = line.strip()
            if stripped in COMMENTS_EN:
                out[n - 1] = line[:len(line) - len(line.lstrip())] + COMMENTS_EN[stripped]
            elif JP_CHARS.search(line):
                raise ValueError(f"untranslated line {n}: {line.strip()}")
    return out


@dataclass
class CodePage:
    path: Path
    stops: list[tuple[str, int, int]]


def render(out: Path, title: str, crumb: list[str], icon: tuple[str, str], note: str, lines: list[str],
           ranges: list[tuple[int, int]], rx: re.Pattern, lang: str = "ja") -> None:
    lines = localize(lines, ranges, lang)
    rows = []
    for k, (a, b) in enumerate(ranges):
        if k:
            rows.append('<div class="ln gap"><span class="n">⋮</span><span class="t"></span></div>')
        for n in range(a, b + 1):
            rows.append(f'<div class="ln" data-line="{n}"><span class="n">{n}</span>'
                        f'<span class="t">{highlight(lines[n - 1].rstrip(), rx) or " "}</span></div>')
    label, color = icon
    crumbs = ' <span>›</span> '.join(html.escape(c) for c in crumb[:-1]) + f' <span>›</span> <b>{html.escape(crumb[-1])}</b>'
    page = f"""<!doctype html><html lang="{lang}"><head><meta charset="utf-8"><title>{html.escape(title)}</title>
<style>{STYLE}</style></head><body>
<div class="tabs"><div class="tab active"><span class="ico" style="background:{color}">{label}</span>{html.escape(title)}</div></div>
<div class="crumb">{crumbs}<span class="note">{html.escape(note)}</span></div>
<div class="code">{''.join(rows)}<div class="focus-box"></div></div>
<script>{SCRIPT}</script></body></html>"""
    out.write_text(page, encoding="utf-8")


def build_code_pages(work: Path, lang: str = "ja") -> dict[str, CodePage]:
    work.mkdir(parents=True, exist_ok=True)
    pages: dict[str, CodePage] = {}

    bicep = (REPO / "infra" / "resources.bicep").read_text(encoding="utf-8").splitlines()
    plan = find_line(bicep, "resource managedInstancePlan ")
    plan_end = find_line(bicep, "rdpEnabled:", plan) + 1
    mount = find_line(bicep, "var invoiceMount = ")
    first = find_line(bicep, "var registryRoot = ")
    custom = find_line(bicep, "isCustomMode: true", plan)
    identity_end = find_line(bicep, "userAssignedIdentityResourceId", custom) + 1
    scripts = find_line(bicep, "// 構成スクリプト", plan)
    scripts_end = find_line(bicep, "]", scripts)
    registry = find_line(bicep, "// レジストリ アダプター", plan)
    registry_first_end = find_line(bicep, "}", find_line(bicep, "keyVaultSecretReference", registry) + 2)
    # Azure Files branch of the mount (comment above the variable through the Key Vault reference)
    mount_end = find_line(bicep, "secretFilesConnection", mount) + 2
    mounts = find_line(bicep, "// ストレージ マウント", plan)
    network_end = find_line(bicep, "rdpEnabled:", mounts)
    path = work / "code_bicep.html"
    render(path, "resources.bicep", ["appservice-managed-instance-demo", "infra", "resources.bicep"], ("B", "#4cc2ff"),
           NOTES[lang]["bicep"], bicep, [(first, plan_end)], BICEP, lang)
    pages["code_bicep"] = CodePage(path, [
        ("plan", custom, identity_end),
        ("install", scripts, scripts_end),
        ("registry", registry, registry_first_end),
        ("mount", mount - 1, mount_end),
        ("mounts", mounts, network_end),
    ])

    ps = (REPO / "install" / "Install.ps1").read_text(encoding="utf-8").splitlines()
    tz = find_line(ps, "Invoke-Step 'Set time zone'")
    tz_end = find_line(ps, "}", find_line(ps, "Set-TimeZone -Id", tz))
    msi = find_line(ps, "$msiArgs = @(")
    com = find_line(ps, "foreach ($framework in")
    com_end = find_line(ps, "$registered +=", com) + 1
    msmq = find_line(ps, "Invoke-Step 'Enable Windows feature MSMQ-Server'")
    msmq_feat = find_line(ps, "$result = Install-WindowsFeature", msmq)
    excerpt = (tz - 4, find_line(ps, "Invoke-Step 'Create private queue") - 2)
    path = work / "code_install.html"
    render(path, "Install.ps1", ["appservice-managed-instance-demo", "install", "Install.ps1"], ("PS", "#5391fe"),
           NOTES[lang]["install"], ps, [excerpt], PS, lang)
    pages["code_install"] = CodePage(path, [
        ("tz", tz, tz_end),
        ("msi", msi, msi + 4),
        ("com", com, com_end),
        ("msmq", msmq_feat - 6, msmq_feat + 3),
    ])
    return pages


if __name__ == "__main__":
    out = REPO / "artifacts" / "video" / "work" / "record"
    for name, cp in build_code_pages(out).items():
        print(name, cp.path, cp.stops)
