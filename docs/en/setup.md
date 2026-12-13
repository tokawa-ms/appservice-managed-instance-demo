# Setup and build

## Prerequisites

| Purpose | Tools |
| --- | --- |
| Publishing the Web Forms project | Windows and Visual Studio 2022 or later (the "ASP.NET and web development" workload and the .NET Framework 4.8 targeting pack). `build.ps1` finds MSBuild with `vswhere.exe` |
| Building the COM component, CLI, MSI, and tests | .NET SDK 8 or later (WiX Toolset v5 is restored from NuGet) |
| Deployment | Azure CLI and Bicep (`az bicep install`) |
| Azure | An Azure subscription that can use Managed Instance, and Pv4 / Pmv4 quota |
| UI tests and screen capture (optional) | Python 3, `pip install playwright`, and Microsoft Edge |
| Creating the demo video (optional) | See [Creating the demo video](video.md) |

### Regions

Managed Instance is available only in some regions. Before deploying, check the [official list of supported regions](https://learn.microsoft.com/azure/app-service/overview-managed-instance#current-limitations). The list as of 2026-12-13 was East Asia, West Central US, North Europe, East US, Australia East, Central India, and South India. The regions where Pv4 can be created are not the same as the regions where Managed Instance is available.

If you specify a region that is not in this list, `deploy.ps1` stops before creating any resources. If supported regions are added, also update `$documentedRegions` in the script.

## Repository layout

```
build.ps1 / deploy.ps1 / destroy.ps1   Build, deploy, and delete
ContosoInvoice.sln
install/
  Install.ps1                          Managed Instance configuration script
  settings.json                        Non-secret registry values that the configuration script writes
  settings.en.json                     English settings.json (used by build.ps1 -Language en)
infra/
  main.bicep                           Subscription scope (creates the resource group)
  resources.bicep                      All resources
  upload-install-script.bicep          Upload container used in the private networking configuration
src/                                   App and stand-in legacy components
tests/                                 Unit tests, UI tests, and tests for the delete script
docs/                                  This documentation (docsify)
artifacts/video/edit/                  Scripts for recording and compositing the demo video
```

## Build

```powershell
.\build.ps1
```

`build.ps1` runs in the following 5 stages.

1. Build the COM component (`ContosoLegacy.TaxCalculator`) and the CLI (`Fabrikam.ReportWriter`) with `dotnet build`.
2. Build the MSI (`Fabrikam.ReportWriter.Installer`) with WiX v5.
3. Publish the Web Forms app to `artifacts\publish\web` with the MSBuild `WebPublish` target.
4. Run the unit tests (skipped with `-SkipTests`).
5. Create the zip files for distribution, and write the hash of the configuration script zip to `artifacts\install-scripts.hash`.

The following files are created in the `artifacts` folder. `artifacts` holds build output and is not tracked by Git.

| File | Contents |
| --- | --- |
| `app.zip` | Published web app. Deployed to both App Service apps |
| `install-scripts.zip` | Configuration script package. Contains `Install.ps1`, `settings.json`, `Fabrikam.ReportWriter.msi`, and `ContosoLegacy.TaxCalculator.dll` at the root |

### Options

| Option | Description |
| --- | --- |
| `-Configuration` | The default is `Release` |
| `-SkipTests` | Does not run the unit tests |
| `-Language` | The default is `ja`. If you specify `en`, `install/settings.en.json` (English address and bank account details) is put into `install-scripts.zip` as `settings.json` |

The display language of the screens and the PDF itself is determined by the web app's app setting `UiLanguage`, not by the build. To run the app in English, specify `-Language en` in [Deployment](deploy.md).
