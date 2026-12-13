"""UI regressions against an IIS Express instance; no OS setup or Azure deployment."""

import os
import unittest

from playwright.sync_api import sync_playwright, expect
from capture import load_fixtures


class DashboardTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.base = os.environ.get("CONTOSO_TEST_URL", "http://localhost:8088").rstrip("/")
        cls.playwright = sync_playwright().start()
        cls.browser = cls.playwright.chromium.launch(channel="msedge")

    @classmethod
    def tearDownClass(cls):
        cls.browser.close()
        cls.playwright.stop()

    def setUp(self):
        self.page = self.browser.new_page(viewport={"width": 1440, "height": 1000})
        self.errors = []
        self.page.on("pageerror", lambda error: self.errors.append(str(error)))

    def tearDown(self):
        self.page.close()
        self.assertEqual([], self.errors)

    def fixtures(self, temporary=False, unavailable=False):
        reports = load_fixtures()
        if temporary:
            reports["local"]["Hosting"]["StorageMountType"] = "LocalStorage"

        def respond(route):
            remote = "fixture.invalid" in route.request.url
            if remote and unavailable:
                route.abort()
            else:
                route.fulfill(json=reports["remote" if remote else "local"],
                              headers={"Access-Control-Allow-Origin": "*"})

        self.page.route("**/api/checks.ashx", respond)
        self.page.goto(self.base + "/Default.aspx?compare=https://fixture.invalid")
        expect(self.page.locator("#matrix .check-row")).to_have_count(7)

    def test_fixtures_cannot_be_mistaken_for_live_results(self):
        self.fixtures()
        expect(self.page.locator("#evidence-notice")).to_be_visible()
        expect(self.page.locator(".kind-managed-instance .env-evidence")).to_contain_text("サンプル")
        expect(self.page.locator("#arch .arch-foot")).to_contain_text("サンプル")
        for width in (1440, 1280, 768):
            self.page.set_viewport_size({"width": width, "height": 1000})
            self.assertTrue(self.page.evaluate(
                "document.documentElement.scrollWidth <= window.innerWidth"),
                f"horizontal overflow at {width}px")

    def test_unreachable_comparison_is_unknown_not_failure(self):
        self.fixtures(unavailable=True)
        expect(self.page.locator(".cell.status-unknown")).to_have_count(7)
        expect(self.page.locator(".cell.status-unknown .pill")).to_have_text(["未確認"] * 7)
        expect(self.page.locator(".env-card.kind-unknown")).to_have_count(1)

    def test_temporary_mount_is_not_labelled_azure_files(self):
        self.fixtures(temporary=True)
        expect(self.page.locator("#arch")).to_contain_text("ローカル一時ストレージ")
        expect(self.page.locator("#arch")).not_to_contain_text("Azure Files")

    def test_local_page_uses_real_report_and_postback_failure(self):
        self.page.goto(self.base + "/Default.aspx")
        expect(self.page.locator("#matrix .check-row")).to_have_count(7)
        expect(self.page.locator("#evidence-notice")).to_be_hidden()
        expect(self.page.locator(".env-evidence")).to_contain_text("実測")
        expect(self.page.locator("#arch .dot.ok")).to_have_count(0)
        expect(self.page.locator("#arch")).to_contain_text("未取得")
        self.page.goto(self.base + "/Invoices.aspx")
        self.page.get_by_role("button", name="請求書を発行する").click()
        expect(self.page.locator(".step-failed")).to_have_count(1)
        expect(self.page.locator(".step-skipped")).to_have_count(4)
        expect(self.page.locator(".result-ng")).to_contain_text("手順 1")


if __name__ == "__main__":
    unittest.main()
