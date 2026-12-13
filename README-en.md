# Demo: Running a .NET Framework Web Forms app unchanged on App Service Managed Instance

[日本語](README.md) | English

The walkthrough and the implementation details are on the documentation site. The English site is at <https://tokawa-ms.github.io/appservice-managed-instance-demo/#/en/>, and the Japanese site is at <https://tokawa-ms.github.io/appservice-managed-instance-demo/>. The site source is in [`docs/`](docs/).

This demo moves a line-of-business ASP.NET Web Forms (.NET Framework 4.8) app that runs on an on-premises Windows Server to Azure App Service without changing its code. The subject is an invoicing system that depends on OS-level configuration as follows.

- Maps a file server to the Z: drive and saves invoice PDFs there
- Reads the issuer's company name and the DB connection string from the registry (HKLM)
- Uses a third-party command-line tool installed from an MSI to create PDFs
- Uses a shared in-house COM component to calculate consumption tax
- Uses MSMQ, a Windows feature, to notify the core business system

Regular App Service (Windows, code-based deployment) cannot take the OS-level configuration that this demo requires as is. This demo provides the dependencies with the Managed Instance configuration script, registry adapters, and storage mount. Starting external EXEs and generating PDFs are not prohibited on regular App Service in themselves; what this example compares is **machine-wide installation from an MSI, HKLM settings, COM registration, and arbitrary drive letters**.

The demo deploys the same app package to both environments, calls the dependencies in each environment, and shows the results side by side on one page.

The demo was confirmed in a live East Asia environment on 2026-12-13. The checks that worked were 1 of 7 on regular App Service (B1) and all 7 on Managed Instance (P1v4). On Managed Instance, all 5 invoice issuing steps also succeeded. However, because Azure Policy in the subscription used for validation disables shared key access on storage, local temporary storage was assigned to Z: instead of Azure Files for this check. The Azure Files mount has not been verified on a live instance. For the scope of validation, see "[Validation status](#validation-status)". How to create a video of the demo flow is described in "[Demo video](#demo-video)".

## Screens

### Migration dashboard (`/Default.aspx`)

When both environments can be reached, the left side is regular App Service and the right side is Managed Instance. Each time the page opens, it calls the same classes as the business code and shows the results. If no comparison target is configured, only the dashboard's own environment is shown. If the comparison target cannot be reached, the dashboard shows "Not checked" to distinguish this from a dependency failure.

![Migration dashboard](docs/images/en/dashboard.png)

The image was captured on 2026-12-13 by opening the Managed Instance URL in the live East Asia environment. The left side shows the live results of regular App Service (B1), and the right side shows the live results of Managed Instance (P1v4). The same app.zip is deployed to both.

Each row pairs an "On-premises prerequisite" with a "Feature used after migration". In the live environment, the dashboard shows exception types, messages, and HRESULTs, COM calculation results, CLI output, registry values (secrets are masked), and the configuration script logs. The CLI check not only gets the version but also generates a diagnostic PDF, and it also detects license problems. The diagnostic PDF is deleted, and the checks do not issue invoices or send notifications to the queue.

![Z: drive comparison](docs/images/en/drive-comparison.png)

In this environment, local temporary storage (`LocalStorage`) is assigned to Z:, so the right side shows that it is temporary storage and shows the configured mount type.

### Invoicing (`/Invoices.aspx`)

This page creates a qualified invoice PDF from the entered invoice details, saves it to the Z: drive, and sends a notification to MSMQ. The "Processing steps" panel on the right shows whether each of the 5 steps succeeded and the Managed Instance feature that each step depends on. On regular App Service, processing stops at step 1 (reading the registry). The "Issued invoices" (Z: drive) and "MSMQ message history" panels also show the exceptions from their respective dependencies.

![Processing steps panel on the Invoicing page (all 5 steps succeeded)](docs/images/en/invoices.png)

The image shows the "Processing steps" panel after selecting "Issue invoice" on Managed Instance. All 5 steps succeeded, and the invoice was also added to "Issued invoices" (Z:) and "MSMQ message history", which are not shown in the image. On regular App Service, processing stops at step 1 with the message "The registry key HKLM\SOFTWARE\Contoso\InvoiceSystem does not exist."

### Generated PDF

The PDF is created by `frwcli.exe`, a fictitious third-party tool. The image below shows a PDF issued on Managed Instance. The issuer's company name and registration number are Key Vault values that the registry adapter wrote to HKLM. The footer includes the CLI version, the host name, and the masked license.

![Invoice PDF](docs/images/en/invoice-pdf.png)

## On-premises prerequisites and Managed Instance features

| On-premises prerequisite | How the app uses it | Regular App Service | Feature used on Managed Instance |
| --- | --- | --- | --- |
| Drive letter (Z:) | Saves PDFs to `Z:\Invoices`, which is hard-coded in `Web.config` | Cannot assign drive letters | Storage mount (assigns Azure Files to Z:. The connection string is in Key Vault) |
| Registry | Reads the company name, registration number, and DB connection string from `HKLM\SOFTWARE\Contoso\InvoiceSystem` | Cannot create keys in HKLM | Registry adapter (writes Key Vault secrets as HKLM values) |
| Third-party tool (MSI) | Creates PDFs with `C:\Program Files\Fabrikam\ReportWriter\frwcli.exe`. The license key is in HKLM | Cannot install MSIs | Configuration script (`msiexec /qn`). The license key comes from a registry adapter |
| COM component | Calls the ProgID `ContosoLegacy.TaxCalculator` through late binding | Cannot register COM components | Configuration script (`RegAsm /codebase`) |
| Windows feature | Sends messages to the MSMQ private queue `.\private$\contoso-invoice-events` | Cannot enable Windows features | Configuration script (`Install-WindowsFeature MSMQ-Server`) |
| Server build runbook | MSI installation and COM registration were done by hand | ― | The configuration script creates the same configuration every time an instance starts |

Blob Storage and Key Vault are accessed with the plan's user-assigned managed identity. The account key for the Azure Files mount is stored in Key Vault. If you enable Bastion, you can connect to an instance with RDP and check the Z: drive and the registry.

`DbConnectionString` is there only as an example of a registry read. The demo includes neither code that connects to a DB nor a DB server. MSMQ is also a notification demo that stays within the instance. The configuration does not guarantee message delivery for production use, idempotency, retention across restarts, or sharing between multiple instances.

## Architecture

```mermaid
flowchart LR
    Blob["Blob Storage<br/>install-xxxx.zip"]
    KV["Key Vault<br/>Company name, registration no.,<br/>connection string, license key"]
    Files["Azure Files<br/>invoices share"]
    subgraph MI["Managed Instance plan (P1v4)"]
        direction LR
        Script["Configuration script<br/>Install.ps1"]
        Reg["Registry<br/>adapter"]
        Mount["Storage<br/>mount Z:"]
        App1["Web app<br/>ContosoInvoice.Web"]
    end
    subgraph STD["App Service plan (B1)"]
        App2["Web app<br/>ContosoInvoice.Web<br/>(same app.zip)"]
    end
    Blob --> Script
    KV --> Reg
    KV --> Mount
    Files --> Mount
    Script ~~~ App1
    Reg ~~~ App1
    Mount ~~~ App1
    App1 <-. Fetch each<br/>other's results .-> App2
```

By default, the dependencies are kept private. Public access to storage and Key Vault is disabled, and the Managed Instance plan connects to them through VNet integration and private endpoints. In the live environment, getting the configuration script zip and getting Key Vault values through the registry adapters both succeeded over this path. The inbound side of the web apps remains public, so use only test data, and configure access restrictions or App Service Authentication during demos.

```mermaid
flowchart LR
    subgraph VNet["VNet 10.40.0.0/16"]
        A["snet-appservice<br/>Managed Instance VNet integration"]
        P["snet-private-endpoints<br/>blob / file / vault"]
        D["snet-deploy<br/>Upload container (temporary)"]
    end
    A --> P
    D --> P
```

In the private networking configuration, the deployment machine cannot upload directly to storage. For this reason, `deploy.ps1` temporarily starts an Azure Container Instances container in the VNet and uploads the configuration script zip to the blob from there. The container is deleted when the upload finishes.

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
src/
  ContosoInvoice.Web/                  Web Forms app being migrated (.NET Framework 4.8)
    Legacy/                            Business logic (the parts that use the registry, COM, the CLI, Z:, and MSMQ)
    Diagnostics/                       Environment checks for the dashboard
    api/checks.ashx                    Returns the environment check results as JSON
  ContosoLegacy.TaxCalculator/         COM component, assumed to be a shared in-house component
  Fabrikam.ReportWriter/               PDF creation CLI (frwcli.exe), assumed to be a third-party tool
  Fabrikam.ReportWriter.Installer/     MSI for frwcli.exe (WiX)
tests/
  ContosoInvoice.Tests/                Unit tests (xUnit)
  ui/                                  Screen capture scripts and sample data
docs/                                  Documentation site (docsify; Japanese, and English under /en/)
artifacts/video/
  読み上げ原稿.md                      Narration script for the video
  edit/                                Scripts for recording and compositing the video
```

Contoso and Fabrikam are fictitious companies. `frwcli.exe` and the COM component were created for this demo and are not real products.

## Prerequisites

- Windows and Visual Studio 2022 or later (the "ASP.NET and web development" workload and the .NET Framework 4.8 targeting pack). MSBuild is used to publish the Web Forms project
- .NET SDK 8 or later (to build the COM component, CLI, MSI, and tests)
- Azure CLI and Bicep (`az bicep install`)
- An Azure subscription that can use Managed Instance, and Pv4 / Pmv4 quota. For regions, check the [official list of supported regions](https://learn.microsoft.com/azure/app-service/overview-managed-instance#current-limitations). The list as of 2026-12-13 was East Asia, West Central US, North Europe, East US, Australia East, Central India, and South India. The regions where Pv4 can be created are not the same as the regions where MI is available

## Build

```powershell
.\build.ps1
```

The following files are created in the `artifacts` folder.

| File | Contents |
| --- | --- |
| `app.zip` | Published web app. Deployed to both App Service apps |
| `install-scripts.zip` | Configuration script package. Contains `Install.ps1`, `settings.json`, `Fabrikam.ReportWriter.msi`, and `ContosoLegacy.TaxCalculator.dll` at the root |

With `.\build.ps1 -Language en`, `install/settings.en.json` (English address and bank account details) is put into `install-scripts.zip` as `settings.json`.

## Deployment

```powershell
az login
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -PreflightOnly
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia
```

The script creates everything in the resource group `rg-<EnvironmentName>` and shows 2 URLs at the end. Creating the Managed Instance plan and enabling MSMQ in the configuration script take time, so the whole deployment can take several tens of minutes.

The main options are as follows.

| Option | Description |
| --- | --- |
| `-Location` | The default is `eastasia`. For a region that is not in the verified list of MI regions, the script stops before creating resources. If supported regions are added, also update the list in the script |
| `-PreflightOnly` | Runs only the Azure preflight validation. Does not build, create resources, or upload anything. A successful preflight validation does not guarantee that MI starts on a live instance or that the adapters succeed |
| `-PublicNetworking` | Does not use the private networking configuration, and uses storage and Key Vault through public endpoints. Cannot be used in subscriptions where Azure Policy disables public access |
| `-InvoiceMountType` | The default is `AzureFiles` (persistent share). To choose a demo with temporary storage only, specify `LocalStorage` explicitly. The script never switches automatically |
| `-EnableBastion` | Creates Azure Bastion and allows RDP to the instances |
| `-NoComparison` | Does not create the regular App Service for comparison |
| `-Language` | The default is `ja`. With `en`, the screens and the invoice PDF are displayed in English. The script builds with `build.ps1 -Language en` and sets the app setting `UiLanguage` of both web apps to `en`. If `-IssuerName` is omitted, the issuer name is `Contoso Trading Co., Ltd.` |

The deployment runs in two stages. If the plan is created before the configuration script blob exists, the instances cannot get the script when they start. For this reason, the script first creates storage and Key Vault, uploads the zip, and then creates the plan. The blob name includes a hash of the zip contents, so when you change `Install.ps1` and redeploy, the plan settings change, and the instances restart and run the new script.

The configuration script sets the OS time zone (`timeZone` in `install/settings.json`; the default is `Tokyo Standard Time`). In this validation, the app setting `WEBSITE_TIME_ZONE` was not applied to the Managed Instance OS, which stayed in UTC.

### When Azure Files cannot be used

The Azure Files mount uses a connection string that contains the account key and is stored in Key Vault. If Azure Policy changes the shared key setting, the script stops so that you can check your organization's policy on using account keys. The script does not conclude from this setting alone whether SMB mounts are possible, and it does not replace the persistent share with temporary storage.

To show only writes to a drive letter, you can specify `-InvoiceMountType LocalStorage` explicitly. This is 2 GB of temporary storage. It is not shared between instances and is lost on restart. The architecture diagram and the results on the dashboard also show it as temporary storage. Do not present it as a successful example of sharing or persistence.

### When the deployment fails

| Error shown | Cause and resolution |
| --- | --- |
| `InternalSubscriptionIsOverQuotaForSku` in preflight validation | Change the deployment target to another region where MI is available, or request a quota increase. This validation can stop the deployment even when `az quota` shows enough headroom |
| `Requested features are not allowed for subscription` / `59910` | Check the region, the SKU, and the usage conditions of the subscription. This message alone does not identify the cause. Details are saved in `artifacts\deployment-failure.json`. You can delete the resources that were already created with `destroy.ps1` |
| `ResourceNotFound` when deploying with the same name to a different region right after deleting the resource group | Wait for the deletion to complete, or change `-EnvironmentName` |
| The site keeps returning 504 after deployment, and no configuration script logs appear in Log Analytics | On initial creation, instance configuration sometimes did not start. Restart the instance from [Instances] on the plan in the Azure portal. The configuration runs on a new instance. For the CLI steps, see below |

To restart the instances with the CLI when 504 errors continue, run the following.

```powershell
$plan = az appservice plan show -g rg-<EnvironmentName> -n asp-<EnvironmentName>-mi --query id -o tsv
az rest --method get --url "https://management.azure.com$plan/instances?api-version=2025-03-01" --query "instances[].instanceName" -o tsv
az rest --method post --url "https://management.azure.com$plan/workers/<instanceName>/reboot?api-version=2025-03-01"
```

## Running the demo

1. After deployment, open the Managed Instance URL. In the cards at the top, check the live results, the capture time, and the host name. In the live environment on 2026-12-13, the regular plan was 1/7 and MI was 7/7. If the comparison target shows "Not checked", start by checking the connection settings.
2. Use the "How Managed Instance meets the on-premises prerequisites" diagram to explain how the Azure resources, the plan settings, and what is created inside the instance correspond.
3. Show each row of "Migration blockers and results in each environment" from top to bottom. The left side shows the exceptions that actually occurred on regular App Service (such as `DirectoryNotFoundException` for the Z: drive, `CO_E_CLASSSTRING` for COM, and `Message Queuing has not been installed` for MSMQ), and the right side shows the evidence that the same processing succeeded.
4. On the regular App Service side, issue an invoice on the "Invoicing" page and show that it stops at step 1.
5. Issue an invoice with the same details on the Managed Instance side. Check that all 5 steps succeed, that the PDF can be downloaded, and that the invoice appears in the list of issued invoices on Z: and in the MSMQ message history. Also check the PDF contents, the issuer, and the amounts.
6. (Optional) Change the issuer name and restart the plan's instances. In the default private networking configuration, you cannot write to Key Vault from your machine, so redeploy with `deploy.ps1 -SkipBuild -IssuerName "<new name>"` to update the Key Vault secret `invoice-issuer-name` (see the [Walkthrough](https://tokawa-ms.github.io/appservice-managed-instance-demo/#/en/walkthrough) in the documentation). The issuer name on the next PDF you issue changes, which shows that the registry value is distributed from Key Vault.
7. (Optional) If you deployed with `-EnableBastion`, connect to an instance with RDP and show the Z: drive, the registry, and `C:\ContosoSetup\install.log` directly.

The results of the configuration script are recorded in `C:\ContosoSetup\setup-status.json` and `install.log`. If any step fails, the script exits with exit code 1, and the failure is also reported to the platform. The configuration script output goes to `AppServiceConsoleLogs` in the Log Analytics workspace `log-<EnvironmentName>`, and the adapter and mount events go to `AppServicePlatformLogs`. If the web app does not start, check these logs or connect through Bastion.

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

Run MSI installations, COM registration, and adding Windows features on an MI instance or a disposable test VM, not on a shared host.

## Local checks

Run the unit tests with the following command. The tests also validate the PDF structure and write a sample PDF for visual inspection (`tests/ContosoInvoice.Tests/bin/Release/net48/sample-invoice.pdf`).

```powershell
dotnet test .\tests\ContosoInvoice.Tests -c Release
```

You can also run the published output on IIS Express. The development machine has no Z: drive and no COM registration, so the dashboard shows failures in the same way as on regular App Service.

```powershell
& "C:\Program Files\IIS Express\iisexpress.exe" /path:$PWD\artifacts\publish\web /port:8088
```

`tests\ui\capture.py` captures the screens. `--fixtures` checks the layout by intercepting network requests in Playwright. The app has no mode that returns samples and no fallback to success. `standard.json` contains display fixtures based on exceptions previously seen on the regular plan, and `managed-instance.json` contains fictitious data that assumes success. The live-result cases in the UI tests assume a local environment where the OS dependencies are not set up. If you specify the Azure Managed Instance URL without `--fixtures`, the script captures the same live screens as the images in this README (it issues 1 invoice).

```powershell
pip install playwright
$env:PYTHONIOENCODING = 'utf-8'
python .\tests\ui\test_dashboard.py
python .\tests\ui\capture.py --base http://localhost:8088 --fixtures --out artifacts\screenshots
```

## Validation status

| Target | What was verified |
| --- | --- |
| Build and unit tests | `build.ps1` created the Web Forms app, COM component, CLI, MSI, and distribution zip files. 43 tests passed. The tests include registry type checks and detection of missing values, CLI process startup and exit codes, PDF structure, and file saving |
| Development machine (IIS Express) | Live result: 1/7. Failures were shown for the unconfigured Z:, HKLM, MSI, COM, and MSMQ. An actual Web Forms postback showed the failure at step 1 |
| UI | Playwright confirmed the distinction between live results, display fixtures, and an unreachable comparison target, the display of temporary storage, and the comparison layout |
| Azure preflight validation | A provider-level what-if succeeded in East Asia (37 resources to be created, none deleted). `deploy.ps1 -PreflightOnly` also succeeded. No resources were created |
| Previous Azure creation attempt | The Activity Log showed that creating the MI plan in Japan West failed with `BadRequest` / `59910`. Japan West was not in the official list of MI regions at the time it was checked, so it cannot be concluded that the subscription as a whole is unsupported. The previous resource group has been deleted |
| Live Azure environment (East Asia, 2026-12-13) | MI (P1v4): 7/7. Regular App Service (B1): 1/7. Both the Japanese and English UIs were checked. On MI, all 5 invoice issuing steps succeeded, and the PDF contents, the list of issued invoices on Z:, and the MSMQ message history were checked. All configuration script steps succeeded (version 1.1.2 took about 42 seconds with the Japanese UI, and version 1.2.0 took about 44 seconds after redeploying with the English UI; most of the time was spent enabling MSMQ). The 5 registry adapters and the Blob and Key Vault connections through private endpoints also succeeded |
| Z: storage mount | Verified with `LocalStorage` in the live environment. Azure Policy in the subscription used for validation disables shared key access on storage, so the default Azure Files mount has not been verified |

The Managed Instance settings (`installScripts`, `registryAdapters`, and `storageMounts` in `infra/resources.bicep`) follow the Microsoft Learn documentation and the official quickstart sample.

The actual processing in the app is in `src\ContosoInvoice.Web\Legacy\LegacySettings.cs` (HKLM), `ReportWriterCli.cs` (Process.Start), and `InvoiceShare.cs` (File.Copy / File.WriteAllText on Z:). `InvoiceService.cs` calls them in order. The MI plan settings are the identity, the configuration script, the 5 registry adapters, and the Z: storage mount that follow `isCustomMode: true` in `infra\resources.bicep`. The [Azure validation record](docs/azure-validation.json) contains the failures that were confirmed, the scope of the preflight validation, and the results confirmed in the live environment.

## Demo video

The scripts below create Japanese and English videos that summarize the demo flow in about 3 minutes 25 seconds. Both use the screens of the live environment and the code, with subtitles and zoomed-in views of areas of interest. The video files (mp4) and the narration audio are not included in the repository because they are large and because the narration is synthesized with an individual's voice (personal voice). The narration scripts are in [`artifacts/video/読み上げ原稿.md`](artifacts/video/読み上げ原稿.md) (Japanese) and [`artifacts/video/narration-script-en.md`](artifacts/video/narration-script-en.md) (English).

To re-create the videos, use the same language in the app settings and the recording scripts. For the English version, deploy the English UI with the `deploy.ps1` line in the code example before recording. You need Python (Playwright with Chromium, Pillow, and NumPy), ffmpeg, Windows PowerShell 5.1 (used to convert the PDF to images), and BIZ UDGothic. The recording issues 1 invoice on Managed Instance.

```powershell
$env:PYTHONIOENCODING = 'utf-8'
# Japanese version (the default when --lang is omitted)
python .\artifacts\video\edit\record_scenes.py --mi https://<MI app>.azurewebsites.net --std https://<regular app>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --stills
python .\artifacts\video\edit\build_demo_video.py

# English version (requires UiLanguage=en in the app)
# .\deploy.ps1 -EnvironmentName <environment name> -Location eastasia -InvoiceMountType LocalStorage -Language en
python .\artifacts\video\edit\record_scenes.py --lang en --mi https://<MI app>.azurewebsites.net --std https://<regular app>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --lang en --stills
python .\artifacts\video\edit\build_demo_video.py --lang en

# To redo the narration, set the Speech endpoint / resource ID and your personal speaker profile ID as environment variables
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_ja.json
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_en.json
```

`--stills` writes a still image for each zoomed-in view to `artifacts/video/work/stills` for the Japanese version and to `artifacts/video/work/stills_en` for the English version. Check that the subtitles do not overlap or cut off the screen content before rendering the full video. To synthesize narration, set `SPEECH_ENDPOINT`, `SPEECH_RESOURCE_ID`, and `SPEECH_SPEAKER_PROFILE_ID`. Do not store your personal speaker profile ID in the repository.

## Costs and cleanup

Most of the cost comes from the Managed Instance plan (P1v4). The B1 plan for comparison, private endpoints, storage, and Key Vault are also charged. Delete the environment when you no longer need it.

```powershell
.\destroy.ps1 -EnvironmentName contoso-mi-demo
```

After deleting the resource group, the script purges the Key Vault. Soft delete cannot be disabled for Key Vault, so unless the vault is purged, you cannot re-create it with the same name.

To prevent accidental deletion, `destroy.ps1` does not delete resource groups that do not have the demo's identification tag. The tests for the delete process run with a stand-in for the Azure CLI and do not change real resources: `.\tests\scripts\Destroy.Tests.ps1`.

## Notes

- This repository is a personal sample created for validation. It is not official Microsoft guidance and is not supported by Microsoft.
- The configuration script runs with administrator privileges when an instance starts, and it checks the existing installation state so that it can be run again. Failures are recorded in the logs and as a non-zero exit code. The platform manages OS updates, but you are responsible for maintaining components that you install yourself, such as CLIs and COM components.
- Adding or changing registry adapters, storage mounts, or configuration scripts restarts the plan's instances.
- Key Vault is the source of the secrets. After the registry adapters distribute them, the values also exist in the instance's HKLM, and the app reads them there. The demo license is a fictitious value. Do not use real credentials.
- The PDF fonts are not embedded (Heisei Kaku Gothic is specified). The Japanese fonts in the viewing environment are used for display.
- The MSI is built with WiX Toolset v5. WiX v6 and later are subject to the Open Source Maintenance Fee, so the version is pinned to v5.
- References: [Managed Instance on Azure App Service overview](https://learn.microsoft.com/azure/app-service/overview-managed-instance), [Configure Managed Instance](https://learn.microsoft.com/azure/app-service/configure-managed-instance)

## License

This repository is published under the [MIT License](LICENSE).
