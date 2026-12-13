# Demo: Running a .NET Framework app on App Service Managed Instance

This demo moves a line-of-business ASP.NET Web Forms (.NET Framework 4.8) app that runs on an on-premises Windows Server to Azure App Service without changing its code. This site explains how to build the demo environment and run the experiments, and describes the implementation included in the repository.

The source code is in [tokawa-ms/appservice-managed-instance-demo](https://github.com/tokawa-ms/appservice-managed-instance-demo) on GitHub.

## Demo scenario

The scenario is the invoicing system of Contoso, a fictitious company. The system was built in 2009 and is assumed to depend on OS-level configuration as follows.

- Maps a file server to the Z: drive and saves invoice PDFs there
- Reads the issuer's company name and the DB connection string from the registry (HKLM)
- Uses a third-party command-line tool installed from an MSI to create PDFs
- Uses a shared in-house COM component to calculate consumption tax
- Uses MSMQ, a Windows feature, to notify the core business system

Regular App Service (Windows, code-based deployment) cannot take this OS-level configuration as is. Starting external EXEs and generating PDFs are not prohibited in themselves; what this demo compares is machine-wide installation from an MSI, HKLM settings, COM registration, and arbitrary drive letters. App Service Managed Instance can provide these dependencies with three features: configuration scripts, registry adapters, and storage mounts.

The demo deploys the same app package (`app.zip`) to both regular App Service and Managed Instance, calls the dependencies in each environment, and shows the results side by side on one page.

## What was confirmed

The following results were confirmed in a live East Asia environment on 2026-12-13.

| Environment | 7 checks | Invoice issuing (5 steps) |
| --- | --- | --- |
| Regular App Service (B1) | Only 1 check works (the app itself) | Stops at step 1 (reading the registry) |
| App Service Managed Instance (P1v4) | All 7 checks work | All 5 steps succeed |

Because Azure Policy in the subscription used for validation disabled shared key access on storage, local temporary storage was assigned to Z: instead of Azure Files. The Azure Files mount has not been verified on a live instance. For details, see [Validation results](validation.md).

## Screens

### Migration dashboard

The left side is regular App Service and the right side is Managed Instance. Each time the page opens, it calls the same classes as the business code and shows the results.

![Migration dashboard](../images/en/dashboard.png)

Each row pairs an "On-premises prerequisite" with a "Feature used after migration". The image below shows the Z: drive row: regular App Service throws `DirectoryNotFoundException`, and Managed Instance reads and writes successfully.

![Z: drive comparison](../images/en/drive-comparison.png)

### Invoicing

This page creates a qualified invoice PDF from the entered invoice details, saves it to the Z: drive, and sends a notification through MSMQ. The "Processing steps" panel on the right shows whether each of the five steps succeeded and the Managed Instance feature that each step depends on. The image below shows this panel on Managed Instance after all five steps succeeded.

![Processing steps panel on the Invoicing page (all 5 steps succeeded)](../images/en/invoices.png)

### Generated PDF

The PDF is created by `frwcli.exe`, a fictitious third-party tool. The issuer's company name and registration number are Key Vault values that the registry adapter wrote to HKLM.

![Invoice PDF](../images/en/invoice-pdf.png)

## Site contents

| Page | Content |
| --- | --- |
| [Architecture](architecture.md) | Azure resources, networking, identities and permissions, and why the deployment runs in two stages |
| [App implementation](app.md) | Where the business code depends on the OS, the dashboard checks, and the stand-in legacy components (COM, CLI, MSI) |
| [Managed Instance configuration](managed-instance.md) | Definitions and behavior of the configuration script, registry adapters, and storage mounts |
| [Setup and build](setup.md) | Required tools and what `build.ps1` does |
| [Deployment](deploy.md) | `deploy.ps1` options and processing flow |
| [Walkthrough](walkthrough.md) | What to check in the demo environment, and in what order |
| [Local checks and tests](local.md) | Unit tests, running on IIS Express, and UI tests |
| [Validation results](validation.md) | What was verified in the live environment and by preflight validation |
| [Troubleshooting](troubleshooting.md) | Deployment errors and how to resolve them |
| [Costs and cleanup](cleanup.md) | Cost breakdown and `destroy.ps1` |
| [Creating the demo video](video.md) | Scripts for recording and compositing the video |

## Notes

- This repository is a personal sample created for validation. It is not official Microsoft guidance and is not supported by Microsoft.
- Contoso, Fabrikam, and Northwind are fictitious companies. `frwcli.exe` and the COM component were created for this demo and are not real products.
- The demo license keys and registration numbers are fictitious values. Do not use real credentials.
- The inbound side of the web apps remains a public endpoint. Use only test data, and before and after the demo, configure access restrictions or App Service authentication, or delete the environment.
- This repository is published under the MIT License.

## References

- [Managed Instance on Azure App Service overview](https://learn.microsoft.com/azure/app-service/overview-managed-instance)
- [Configure Managed Instance](https://learn.microsoft.com/azure/app-service/configure-managed-instance)
- [Quickstart: Create a Managed Instance](https://learn.microsoft.com/azure/app-service/quickstart-managed-instance)
