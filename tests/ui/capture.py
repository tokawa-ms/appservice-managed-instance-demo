"""デモ画面のスクリーンショットを撮る (目視確認と README 用)。

使い方:
    # ローカルで発行物を IIS Express で動かしている場合 (実際の判定結果を表示)
    python tests/ui/capture.py --base http://localhost:8088 --out artifacts/screenshots

    # Azure の Managed Instance 側の URL を指定すると、README 用の実測画面を撮る (請求書を 1 件発行する)
    python tests/ui/capture.py --base https://<MI のアプリ>.azurewebsites.net --out artifacts/screenshots

    # サンプル データ (fixtures/*.json) を差し込んで、比較表示のレイアウトを確認する
    python tests/ui/capture.py --base http://localhost:8088 --fixtures --out artifacts/screenshots

fixtures/standard.json は、通常の App Service (B1, 西日本リージョン) に同じ app.zip を配置して
/api/checks.ashx から取得した実際の判定結果 (サイト名、コンピューター名、インスタンス ID は架空の値に置き換えている)。
fixtures/managed-instance.json は、構成スクリプトとアダプターが
すべて成功した場合を想定して作ったサンプル データ (Managed Instance での実測値ではない)。
実環境の判定結果は、Azure にデプロイしたアプリのダッシュボードで確認する。

必要なもの: pip install playwright (Microsoft Edge を channel="msedge" で使う)
"""

import argparse
import json
import pathlib
import sys

from playwright.sync_api import sync_playwright

HERE = pathlib.Path(__file__).resolve().parent


def load_fixtures():
    def read(name):
        report = json.loads((HERE / "fixtures" / name).read_text(encoding="utf-8"))
        report["IsFixture"] = True
        report["EvidenceLabel"] = (
            "サンプル (MI 実機未確認)" if name == "managed-instance.json"
            else "過去の取得結果を基にした表示用データ"
        )
        return report

    return {"local": read("managed-instance.json"), "remote": read("standard.json")}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", default="http://localhost:8088")
    parser.add_argument("--out", default="artifacts/screenshots")
    parser.add_argument("--fixtures", action="store_true", help="サンプル データを差し込んで 2 環境の比較表示を撮る")
    parser.add_argument("--width", type=int, default=1440)
    args = parser.parse_args()

    out = pathlib.Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    base = args.base.rstrip("/")
    problems = []

    with sync_playwright() as p:
        browser = p.chromium.launch(channel="msedge")
        page = browser.new_page(viewport={"width": args.width, "height": 900}, device_scale_factor=1)
        page.on("pageerror", lambda e: problems.append(f"pageerror: {e}"))

        if args.fixtures:
            fixtures = load_fixtures()
            page.route("**/api/checks.ashx", lambda route: route.fulfill(
                json=fixtures["remote" if "fixture.invalid" in route.request.url else "local"],
                headers={"Access-Control-Allow-Origin": "*"},
            ))
            page.goto(base + "/Default.aspx?compare=https://fixture.invalid")
            page.wait_for_selector("#matrix .check-row .cell", timeout=15000)
            assert page.locator("#evidence-notice").is_visible()
            page.wait_for_timeout(1200)
            page.screenshot(path=str(out / "dashboard-compare.png"), full_page=True)
            page.screenshot(path=str(out / "dashboard-compare-top.png"), full_page=False)
            for section in ("env-strip", "arch"):
                locator = page.locator("#" + section)
                if locator.count():
                    locator.screenshot(path=str(out / f"dashboard-{section}.png"))
            page.locator("#matrix .check-row").nth(1).screenshot(path=str(out / "dashboard-drive.png"))
            page.locator("#matrix .check-row").nth(3).screenshot(path=str(out / "dashboard-tool.png"))
        else:
            page.goto(base + "/Default.aspx")
            page.wait_for_selector("#matrix .check-row .cell", timeout=60000)
            page.wait_for_timeout(2500)
            page.screenshot(path=str(out / "dashboard.png"), full_page=True)
            page.screenshot(path=str(out / "dashboard-top.png"), full_page=False)
            page.add_style_tag(content=".site-header { position: static !important; }")
            page.locator("#matrix .check-row").nth(1).screenshot(path=str(out / "dashboard-drive.png"))
            page.goto(base + "/Invoices.aspx")
            page.wait_for_timeout(500)
            page.screenshot(path=str(out / "invoices.png"), full_page=True)
            page.click("#MainContent_IssueButton, input[type=submit][value='請求書を発行する']")
            page.wait_for_load_state("networkidle")
            page.wait_for_timeout(500)
            page.screenshot(path=str(out / "invoices-issued.png"), full_page=True)

        browser.close()

    for line in problems:
        print(line, file=sys.stderr)

    print("saved to", out.resolve())
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
