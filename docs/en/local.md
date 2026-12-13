# Local checks and tests

You can check the build output, run the unit tests, and check the screens locally without deploying to Azure. The development machine has no Z: drive, no COM registration, and no MSMQ queue, so the dashboard shows failures in the same way as on regular App Service.

## Unit tests

```powershell
dotnet test .\tests\ContosoInvoice.Tests -c Release
```

The xUnit tests check the following.

| Test | What it checks |
| --- | --- |
| `LegacySettingsTests` | Registry values are read with the expected types, and missing required values, wrong types, and a line limit of 0 or less cause exceptions |
| `TaxCalculatorTests` | The rate for each tax rate category, rounding down only once per tax rate, and rejection of unknown categories and negative amounts |
| `ReportWriterTests` | The exit code and standard error when `frwcli.exe` is actually started, the PDF cross-reference table, the Code 39 barcode, the Japanese and English templates, and a match with the MSI version that the configuration script checks |
| `InvoiceShareTests` | Validation of the year-month and the file name, rejection of path traversal, reading back saved records, and an empty list when there is no share |
| `UiTextTests` | The text is in English only for `en`, and in Japanese when there is no setting |

`ReportWriterTests` writes a sample PDF for visual inspection to `tests/ContosoInvoice.Tests/bin/Release/net48/sample-invoice.pdf`.

## Running on IIS Express

You can run the output published by `build.ps1` on IIS Express.

```powershell
& "C:\Program Files\IIS Express\iisexpress.exe" /path:$PWD\artifacts\publish\web /port:8088
```

When you open `http://localhost:8088`, the dashboard shows only its own environment (because no comparison target is configured). Only 1 of the 7 checks (the app itself) works, and invoice issuing stops at step 1. This is the same state as regular App Service, and it confirms that the business code has no fallback for missing OS dependencies.

To check the English display, change `UiLanguage` in `artifacts\publish\web\Web.config` to `en` before starting.

## UI tests

Playwright (Microsoft Edge) checks the screens running on IIS Express.

```powershell
pip install playwright
$env:PYTHONIOENCODING = 'utf-8'
python .\tests\ui\test_dashboard.py
```

| Test | What it checks |
| --- | --- |
| `test_fixtures_cannot_be_mistaken_for_live_results` | When display fixtures are injected, they are explicitly labeled as samples |
| `test_unreachable_comparison_is_unknown_not_failure` | When the comparison target cannot be reached, it shows "Not checked" and is not shown as a failure |
| `test_temporary_mount_is_not_labelled_azure_files` | Temporary storage is not shown as Azure Files |
| `test_local_page_uses_real_report_and_postback_failure` | Locally, live results are shown, and the invoice postback fails at step 1 |

You can change the target URL with `CONTOSO_TEST_URL` (the default is `http://localhost:8088`).

## Taking screenshots

`tests/ui/capture.py` captures the screens.

```powershell
# Live screens (local)
python .\tests\ui\capture.py --base http://localhost:8088 --out artifacts\screenshots

# Inject display fixtures to check the two-environment comparison layout
python .\tests\ui\capture.py --base http://localhost:8088 --fixtures --out artifacts\screenshots

# Live screens on the Azure Managed Instance side (issues 1 invoice)
python .\tests\ui\capture.py --base https://<MI app>.azurewebsites.net --out artifacts\screenshots
```

`--fixtures` replaces the response of `api/checks.ashx` by intercepting network requests in Playwright. The app has no mode that returns samples. `fixtures/standard.json` contains display fixtures based on exceptions previously seen on the regular plan, and `fixtures/managed-instance.json` contains fictitious data that assumes success.

Screenshots taken locally show the computer name and user name of the development machine. Be careful when you use them in published materials.

## Testing the delete script

You can run the safety checks in `destroy.ps1` (such as checking the demo tag) with a stand-in for the Azure CLI. No real resources are changed.

```powershell
.\tests\scripts\Destroy.Tests.ps1
```
