# Narration script: Run OS-dependent .NET Framework apps on App Service with Managed Instance

- Video: `contoso-invoice-managed-instance-demo-en.mp4` (3:25, 1920×1080, 30 fps, silent). The version with this narration is `contoso-invoice-managed-instance-demo-en-narrated.mp4`.
- Times are positions in the video and show when each line is actually spoken in the narrated version. Each line starts at the beginning of its range.
- Captions appear at the top of the screen, and a magnifier highlights the point being discussed. The four stages at the top right (Same app / MI setup / Verification / Invoicing) show the current position.

## Script by segment

| Time | Screen | Caption | Narration |
| --- | --- | --- | --- |
| 0:00.3–0:02.8 | Title | (none) | Let's run a legacy Web Forms app on App Service. |
| 0:04.8–0:07.8 | Migration dashboard (zoom: same package deployed) | One app.zip, deployed to two plans / Left: regular App Service (B1)    Right: App Service Managed Instance (P1v4) | We deployed the same app.zip to two plans. |
| 0:08.5–0:14.5 | Zoom: 1 / 7 on B1, then 7 / 7 on MI | (same as above) | On regular App Service, one of seven checks passed. On Managed Instance, all seven passed. |
| 0:15.1–0:19.1 | Architecture (zoom: configuration script) | Three plan features provide the OS setup / Configuration script · Registry adapters · Storage mounts | A Managed Instance plan provides the OS prerequisites with three features: |
| 0:19.7–0:23.3 | Architecture (zoom: registry adapters, then storage mounts) | (same as above) | configuration scripts, registry adapters, and storage mounts. |
| 0:26.2–0:30.8 | resources.bicep (zoom: isCustomMode and the plan's managed identity) | Create the Managed Instance plan in Bicep / isCustomMode: true and a managed identity for the plan | In Bicep, set isCustomMode to true, and assign a managed identity to the plan. |
| 0:33.4–0:39.5 | resources.bicep (zoom: installScripts) | Configuration script: Install.ps1 at startup / The zip is in Blob Storage; the plan's managed identity fetches it | Install.ps1 runs at every startup. The zip file comes from Blob Storage. |
| 0:41.1–0:47.8 | Install.ps1 (zoom: msiexec) | Set up the third-party CLI (MSI) and COM / msiexec /qn for a silent install, RegAsm /codebase to register | The steps mirror the on-premises runbook. The third-party CLI is installed silently from its MSI. |
| 0:48.1–0:51.5 | Install.ps1 (zoom: RegAsm) | (same as above) | Our in-house COM component is registered with RegAsm. |
| 0:54.5–0:57.1 | Install.ps1 (zoom: Install-WindowsFeature) | Windows features and the time zone, too / Install-WindowsFeature and Set-TimeZone run with admin rights | MSMQ is added as a Windows feature. |
| 1:01.0–1:04.0 | Install.ps1 (zoom: Set-TimeZone) | (same as above) | It also sets the Tokyo time zone, all with admin rights. |
| 1:05.9–1:10.6 | resources.bicep (zoom: registryAdapters) | Registry adapters: Key Vault → HKLM / Company name, registration no., connection string, license key: not in code | Registry adapters write Key Vault secrets as HKLM registry values. |
| 1:13.4–1:18.8 | resources.bicep (zoom: Azure Files mount) | Storage mounts: Azure Files can map to Z: / The Azure Files connection string comes from Key Vault | With a storage mount, Azure Files can map to Z:. Its connection string comes from Key Vault. |
| 1:20.5–1:25.1 | resources.bicep (zoom: storageMounts and network) | Private access through VNet integration / Public access is off; Blob and Key Vault use private endpoints | VNet integration connects to Blob Storage and Key Vault, with public access turned off. |
| 1:26.9–1:30.9 | Dashboard, Z: drive (zoom: B1 error) | Z: drive: read and write on MI / In this recording, Z: is mapped to local temporary storage | Now let's verify. Regular App Service has no Z: drive. |
| 1:32.0–1:34.3 | Z: drive (zoom: MI write test) | (same as above) | On Managed Instance, it can read and write. |
| 1:36.4–1:39.3 | Registry (zoom: B1 error) | Registry: the app reads its values from HKLM / On regular App Service, the key doesn't exist at all | Regular App Service doesn't even have the registry key. |
| 1:40.2–1:43.4 | Registry (zoom: MI key) | (same as above) | Managed Instance reads the values from HKLM. |
| 1:45.0–1:47.6 | Registry (zoom: values from Key Vault) | Values from Key Vault and from the script / Connection string is masked; name and registration no. appear on the PDF | The company name and connection string come from Key Vault. |
| 1:48.3–1:50.7 | Registry (zoom: values written by the script) | (same as above) | Values like the phone number were written by the script. |
| 1:53.0–1:55.8 | Third-party CLI (zoom: B1 error) | Third-party CLI: frwcli.exe creates PDFs / Its license key was written to HKLM by a registry adapter | Regular App Service doesn't have the third-party CLI. |
| 1:56.4–1:59.6 | Third-party CLI (zoom: frwcli --version output) | (same as above) | On Managed Instance, it runs and can create PDFs. |
| 2:01.9–2:04.9 | COM (zoom: B1 error) | COM: objects are created from the ProgID / On regular App Service the class isn't registered, so it fails | On regular App Service, the COM class isn't registered. |
| 2:05.1–2:07.8 | COM (zoom: MI result) | (same as above) | On Managed Instance, the object is created. |
| 2:09.6–2:12.2 | MSMQ (zoom: B1 error) | MSMQ: messages reach the private queue / Regular App Service has no MSMQ | Regular App Service has no MSMQ either. |
| 2:12.8–2:16.0 | MSMQ (zoom: MI result) | (same as above) | On Managed Instance, messages reach the queue. |
| 2:16.9–2:21.9 | Configuration script results (zoom: run summary) | The configuration script's results, too / The same log goes to Log Analytics (AppServiceConsoleLogs) | You can also check the configuration script's results. The same log goes to Log Analytics. |
| 2:25.0–2:30.5 | Configuration script results (zoom: MSI to MSMQ steps) | Runbook steps run at every startup / A replaced instance gets the same configuration | Each runbook step runs at every startup, so a replaced instance gets the same configuration. |
| 2:33.3–2:36.2 | Invoicing on MI (zoom: issue button) | Issue an invoice on Managed Instance / Registry → COM → CLI → Z: → MSMQ, in that order | Now, let's issue an invoice on Managed Instance. |
| 2:37.7–2:44.6 | Invoicing on MI (zoom: the five steps) | (same as above) | It goes through the registry, COM, the CLI, the Z: drive, and MSMQ. |
| 2:44.9–2:46.3 | Invoicing on MI (zoom: PDF link) | All five steps succeeded / Open the generated PDF | All five steps succeeded. |
| 2:48.6–2:52.1 | Invoice PDF (full page) | The invoice PDF created by frwcli.exe / Issuer name and registration no. are read from the registry | This is the invoice PDF that the third-party CLI created. |
| 2:52.6–2:55.7 | Invoice PDF (closer: issuer and registration no.) | (same as above) | The issuer name and registration number come from the registry. |
| 2:57.5–2:59.5 | Invoice PDF (closer: footer) | (same as above) | The footer shows the CLI's details. |
| 3:01.3–3:03.6 | Invoicing on MI (zoom: issued invoices) | PDF saved to Z:\Invoices, MSMQ notified / Issued invoices and the queue's send history | The PDF was saved to the Z: drive. |
| 3:04.7–3:07.2 | Invoicing on MI (zoom: queue history) | (same as above) | And MSMQ received a notification. |
| 3:08.0–3:10.3 | Invoicing on B1 (zoom: issue button) | Regular App Service stops at step 1 / HKLM\SOFTWARE\Contoso\InvoiceSystem doesn't exist | Let's try the same thing on regular App Service. |
| 3:13.2–3:17.9 | Invoicing on B1 (zoom: first step error) | (same as above) | It stopped at the first step, the registry, because the key isn't in HKLM. |
| 3:19.8–3:23.7 | End card | (none) | The app code stays the same. The plan provides the OS prerequisites. |

## Full script

Let's run a legacy Web Forms app on App Service.

We deployed the same app.zip to two plans. On regular App Service, one of seven checks passed. On Managed Instance, all seven passed.

A Managed Instance plan provides the OS prerequisites with three features: configuration scripts, registry adapters, and storage mounts.

In Bicep, set isCustomMode to true, and assign a managed identity to the plan.

Install.ps1 runs at every startup. The zip file comes from Blob Storage.

The steps mirror the on-premises runbook. The third-party CLI is installed silently from its MSI.

Our in-house COM component is registered with RegAsm.

MSMQ is added as a Windows feature.

It also sets the Tokyo time zone, all with admin rights.

Registry adapters write Key Vault secrets as HKLM registry values.

With a storage mount, Azure Files can map to Z:. Its connection string comes from Key Vault.

VNet integration connects to Blob Storage and Key Vault, with public access turned off.

Now let's verify. Regular App Service has no Z: drive. On Managed Instance, it can read and write.

Regular App Service doesn't even have the registry key. Managed Instance reads the values from HKLM.

The company name and connection string come from Key Vault. Values like the phone number were written by the script.

Regular App Service doesn't have the third-party CLI. On Managed Instance, it runs and can create PDFs.

On regular App Service, the COM class isn't registered. On Managed Instance, the object is created.

Regular App Service has no MSMQ either. On Managed Instance, messages reach the queue.

You can also check the configuration script's results. The same log goes to Log Analytics.

Each runbook step runs at every startup, so a replaced instance gets the same configuration.

Now, let's issue an invoice on Managed Instance. It goes through the registry, COM, the CLI, the Z: drive, and MSMQ.

All five steps succeeded.

This is the invoice PDF that the third-party CLI created. The issuer name and registration number come from the registry. The footer shows the CLI's details.

The PDF was saved to the Z: drive. And MSMQ received a notification.

Let's try the same thing on regular App Service. It stopped at the first step, the registry, because the key isn't in HKLM.

The app code stays the same. The plan provides the OS prerequisites.

## Pronunciation (SSML sub element)

The narration replaces these terms with `<sub alias="spoken form">term</sub>` before synthesis. narrate.py writes the SSML for each segment to `artifacts/video/narration/en` when it runs (not included in the repository).

| Written | Spoken as |
| --- | --- |
| app.zip | app dot zip |
| Install.ps1 | install dot P S one |
| isCustomMode | is custom mode |
| HKLM | H K L M |
| MSMQ | M S M Q |
| RegAsm | reg asm |
| VNet | V net |
| Z: | Z |

## Notes on the footage

- Recorded on December 13, 2026 in East Asia. The Managed Instance plan is P1v4 (Windows Server 2022 Datacenter, .NET Framework 4.8); the comparison App Service plan is B1.
- The Z: drive uses LocalStorage in this recording. Azure Files could not be mounted because subscription policy disables storage-account shared-key access. LocalStorage is temporary, has 2 GB capacity, and is not shared or persistent. The Bicep excerpt shows the default Azure Files configuration.
- Install.ps1 1.2.0 completed its startup steps in about 44 seconds. Enabling MSMQ took about 42 seconds of that; MSI installation and COM registration also completed successfully.
- The regular App Service comparison shows the constraints directly: the registry key is absent, the third-party CLI is not installed, the COM class is not registered, and MSMQ is unavailable.
- The invoice, company, registration number, customer, and license details are fictional demo data. Fabrikam ReportWriter (frwcli.exe) is a simulated third-party command-line tool built in this repository.
- The personal voice narration was synthesized with Azure AI Speech (DragonLatestNeural) and normalized to -16 LUFS. See the README's demo-video section for regeneration instructions.
