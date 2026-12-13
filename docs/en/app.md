# App implementation

This page describes which parts of the OS the web app being migrated depends on, and how the dashboard checks those dependencies. The Azure settings are covered in [Managed Instance configuration](managed-instance.md).

## Projects

| Project | Type | Role |
| --- | --- | --- |
| `src/ContosoInvoice.Web` | ASP.NET Web Forms (.NET Framework 4.8) | The invoicing system being migrated. The same build is deployed to both App Service apps |
| `src/ContosoLegacy.TaxCalculator` | Class library (net48, exposed to COM) | Consumption tax COM component, assumed to be a shared in-house component |
| `src/Fabrikam.ReportWriter` | Console app (net48) | PDF creation CLI `frwcli.exe`, assumed to be a third-party tool |
| `src/Fabrikam.ReportWriter.Installer` | WiX v5 | MSI for `frwcli.exe` |
| `tests/ContosoInvoice.Tests` | xUnit (net48) | Unit tests |
| `tests/ui` | Python + Playwright | UI tests and screenshot capture |

The web app code is organized as follows.

```
src/ContosoInvoice.Web/
  Legacy/          Business logic. Uses the registry, COM, the CLI, Z:, and MSMQ
  Diagnostics/     Environment checks for the dashboard
  api/checks.ashx  Returns the environment check results as JSON
  Default.aspx     Migration dashboard
  Invoices.aspx    Invoicing
  Download.ashx    Returns PDFs saved on Z:
  Scripts/dashboard.js   Renders the dashboard and fetches the comparison target
  UiText.cs        Switches the display language
```

## Where the business code depends on the OS

The classes in `Legacy/` are written as if they were code from the on-premises era. They have no Azure-specific branches and no fallback for missing dependencies. If a dependency is missing, the OS or .NET exception propagates as is.

### Registry (`LegacySettings.cs`)

The issuer's company name, registration number, address, DB connection string, and other values are read from `HKLM\SOFTWARE\Contoso\InvoiceSystem`. The key path is `Invoice:RegistryKey` in `Web.config`.

```csharp
// Excerpt (the Japanese display branch is omitted)
using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
using (var key = hklm.OpenSubKey(KeyPath))
{
    if (key == null)
    {
        throw new LegacyDependencyException("The registry key " + DisplayPath + " does not exist.");
    }

    return ReadSettings(key);
}
```

An exception is thrown unless `IssuerName`, `IssuerRegistrationNo`, and `DbConnectionString` are non-empty strings and `MaxLinesPerInvoice` is a positive REG_DWORD. Because the value types are also checked, forgetting to specify `DWORD` in the registry adapter makes this step fail on Managed Instance too.

When the dashboard displays values, it masks those whose names contain `ConnectionString`, `Password`, `Secret`, or `LicenseKey`. Only `●●●●●●●●` and the number of characters are shown, and the last 4 characters are also shown only when the value is longer than 12 characters.

### COM component (`TaxEngine.cs`)

Consumption tax is calculated by calling the shared in-house COM component `ContosoLegacy.TaxCalculator` through late binding from its ProgID. This is meant to be a calling pattern unchanged since the days of VBScript and ASP.

```csharp
// With throwOnError: true, an unregistered ProgID throws the OS COMException as is
// (such as CO_E_CLASSSTRING)
var type = Type.GetTypeFromProgID(ProgId, true);
_instance = Activator.CreateInstance(type);
```

On regular App Service, the ProgID is not registered, so the call results in a `COMException` (`CO_E_CLASSSTRING`, 0x800401F3).

### Third-party CLI (`ReportWriterCli.cs`)

PDFs are created by starting the third-party `frwcli.exe` with `Process.Start`. As the vendor specifies, the installation folder is looked up from `InstallDir` in the registry key `HKLM\SOFTWARE\Fabrikam\ReportWriter` that the MSI creates.

1. Open `HKLM\SOFTWARE\Fabrikam\ReportWriter` and determine the path of `frwcli.exe` from `InstallDir`.
2. Write the invoice data as JSON to a temporary folder.
3. Run `frwcli render --template invoice-jp --input <json> --output <pdf>` (`invoice-en` when the display language is English).
4. If the process does not finish within 30 seconds, terminate it and throw `TimeoutException`. If the exit code is not 0, throw `ExternalToolException`.

Standard output and standard error are read as UTF-8 and shown in the "Processing steps" panel on the screen.

### Z: drive (`InvoiceShare.cs`)

The save location is hard-coded as `Z:\Invoices` in `Invoice:ShareRoot` in `Web.config`. An issued PDF is placed at `Z:\Invoices\<yyyy-MM>\INV-xxxx.pdf` with `File.Copy`, and the issue record is written to a `.json` file with the same name. The list of issued invoices is built by reading these `.json` files for up to 3 months, starting from the most recent month.

The dashboard check writes to `Z:\_heartbeat\<computer name>.txt` and reads it back. The list of instances using the share is built from the file names in this folder. With Azure Files, files from multiple instances appear. With temporary storage, only the instance's own file appears.

`Download.ashx` validates the format of the year-month (`^\d{4}-\d{2}$`) and the file name (`^INV-\d{6}-\d{6}[0-9A-Z]{2}\.pdf$`) before returning a PDF. This restriction prevents reading arbitrary paths.

### MSMQ (`InvoiceEventQueue.cs`)

The issue notification is sent as a JSON message to the MSMQ private queue `.\private$\contoso-invoice-events`. The label is the invoice number, and `Recoverable = true` is set. The queue path is `Invoice:QueuePath` in `Web.config`.

On regular App Service, where MSMQ is not installed, `MessageQueue.Exists`, which the dashboard check calls, resulted in `InvalidOperationException` (Message Queuing has not been installed on this computer.).

This queue demonstrates a notification that stays within the instance. The configuration does not guarantee message delivery for production use, idempotency, retention across restarts, or sharing between multiple instances.

### Invoice processing order (`InvoiceService.cs`)

`InvoiceService.Issue` runs 5 steps in order and stops at the first failure. For the step that stopped, it records the exception type and message, and marks the remaining steps as "Skipped".

| Order | Step | Dependency | Feature used on Managed Instance |
| --- | --- | --- | --- |
| 1 | Read issuer details from the registry | `HKLM\SOFTWARE\Contoso\InvoiceSystem` | Registry adapter + Key Vault |
| 2 | Calculate consumption tax with the COM component | `ContosoLegacy.TaxCalculator` | Configuration script (COM registration with regasm) |
| 3 | Create the PDF with the third-party tool | `frwcli.exe` | Configuration script (silent MSI install) |
| 4 | Save to the Z: drive | `Z:\Invoices` | Storage mount |
| 5 | Notify the core system via MSMQ | `.\private$\contoso-invoice-events` | Configuration script (MSMQ Windows feature) |

For consumption tax, the pre-tax totals are first aggregated per tax rate, and then the COM `CalcTax` method is called once for each rate. To meet the requirements for qualified invoices, rounding is done once per tax rate per invoice (rounded down). The invoice number has the format `INV-yyMMdd-HHmmss` followed by 2 random alphanumeric characters.

## Stand-in legacy components

The COM component, the CLI, and the MSI were created for this demo in place of real products. They are targets for installation by the Managed Instance configuration script, and they are built to install the same way and fail the same way as real products.

### `ContosoLegacy.TaxCalculator` (COM)

A class that exposes the dual interface `ITaxCalculator`. The ProgID is `ContosoLegacy.TaxCalculator`, and the CLSID is `{6363C498-7354-41A0-9FC5-F65501E73BBE}`. It has 3 members: `Version`, `GetRatePercent(rateCategory)`, and `CalcTax(taxableAmount, rateCategory)`. For the tax rate category, 1 is the standard rate of 10% and 2 is the reduced rate of 8%. It is registered with `RegAsm.exe /codebase`.

### `frwcli.exe` (Fabrikam ReportWriter CLI)

A console app that builds PDFs without external libraries. Japanese text is output with a non-embedded CID font (Heisei Kaku Gothic, Adobe-Japan1), so the fonts in the viewing environment are used for rendering. It also draws a Code 39 barcode of the invoice number.

| Command | Behavior |
| --- | --- |
| `frwcli --version` | Shows the product name, version, runtime environment, and the masked license key |
| `frwcli render --input <json> --output <pdf> [--template invoice-jp\|invoice-en]` | Creates an invoice PDF |

The license key is read from `HKLM\SOFTWARE\Fabrikam\ReportWriter\LicenseKey` (REG_SZ). No PDF is created unless the key has the format `FRW-XXXX-XXXX-XXXX-XXXX`. Exit codes: 0 for success, 2 for incorrect usage, 3 for a license error, 4 for an input error, and 5 for an output error. The PDF footer includes the CLI version, the template, the host name, the masked license, and the generation date and time.

### `Fabrikam.ReportWriter.msi`

A per-machine (`Scope="perMachine"`) MSI built with WiX Toolset v5. It places `frwcli.exe` in `C:\Program Files\Fabrikam\ReportWriter` and writes `InstallDir`, `Version`, and `Edition` to `HKLM\SOFTWARE\Fabrikam\ReportWriter`. The MSI does not set the license key. The registry adapter writes it to the same key. WiX v6 and later are subject to the Open Source Maintenance Fee, so the version is pinned to v5.

## Migration dashboard

### Seven environment checks

`RunAll()` in `Diagnostics/EnvironmentChecks.cs` runs the following 7 checks in order. Each check calls the same classes as the business code. If no exception is thrown, the result is "Works". If an exception is thrown, the result is "Doesn't work". The result includes the exception type, message, and HRESULT, and on success, the evidence (such as the COM calculation result, the CLI output, or the registry values).

| ID | On-premises prerequisite | What the check does |
| --- | --- | --- |
| `webforms` | The ASP.NET Web Forms app itself | Gets the .NET Framework version, worker process, IIS pipeline, execution identity, and time zone |
| `drive` | Drive letter and file share | Writes to `Z:\_heartbeat` and reads it back, and gets the drive type, capacity, and the list of saved invoices |
| `registry` | Configuration in the registry | Enumerates the values in `HKLM\SOFTWARE\Contoso\InvoiceSystem` and runs `LegacySettings.Load()`, the same method the business code uses |
| `tool` | Third-party command-line tool (MSI) | Checks the installation information and the MSI registration, and runs `frwcli --version` and a diagnostic PDF generation |
| `com` | COM component | Reads the registration information in HKCR, creates the COM object, and calls `CalcTax` |
| `msmq` | Windows feature (MSMQ) | Checks the state of the MSMQ service and peeks at the messages in the queue |
| `setup` | Server build runbook | Reads `C:\ContosoSetup\setup-status.json` and `install.log` and shows the result of each configuration script step |

The diagnostic PDF is created in a temporary folder and deleted immediately. The checks do not issue invoices or send messages to the queue.

### How results from two environments are shown side by side

`api/checks.ashx` returns the result of `RunAll()` as JSON. So that the comparison dashboard can fetch it directly from the browser, only this read-only endpoint returns `Access-Control-Allow-Origin: *`.

`Scripts/dashboard.js` fetches its own `/api/checks.ashx` and the comparison target's `/api/checks.ashx` in parallel with `Promise.all`. For the comparison URL, it uses the `?compare=` URL query if present, and otherwise the app setting `CONTOSO_COMPARE_URL` (which `Default.aspx` writes to the `data-compare` attribute). Only URLs that start with `http://` or `https://` are accepted. If the results cannot be fetched from the comparison target (45-second timeout, HTTP error, or connection failure), the dashboard shows "Not checked" to distinguish this from a dependency failure. If no comparison target is configured, only the dashboard's own environment is shown.

When display fixtures for UI tests (`tests/ui/fixtures`) are injected, the `IsFixture` flag makes the dashboard label them explicitly as samples, so that they are not mistaken for live results. The app itself has no mode that returns samples and no fallback that makes failures look like successes.

## Display language

The screens and the invoice PDF support Japanese and English. The app is displayed in English only when `UiLanguage` in the app settings (or `Web.config`) is `en`. Otherwise, it is displayed in Japanese.

- On-screen text is switched with `UiText.T("日本語", "English")`.
- In English mode, `UiText.ApplyCulture()` sets the thread culture to `en-US`, so .NET exception messages are also in English.
- The `frwcli` template is switched between `invoice-jp` and `invoice-en`.
- The address and bank account details are written to the registry by the configuration script, so `build.ps1 -Language en` puts `install/settings.en.json` into the zip as `settings.json`.
- The issuer name is a Key Vault value. If you omit `-IssuerName` with `deploy.ps1 -Language en`, it is `Contoso Trading Co., Ltd.`.
