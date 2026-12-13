# Validation results

This page summarizes what was verified in this demo and what was not. The detailed records are in [docs/azure-validation.json](https://github.com/tokawa-ms/appservice-managed-instance-demo/blob/main/docs/azure-validation.json).

## What was verified

| Target | What was verified |
| --- | --- |
| Build and unit tests | `build.ps1` created the Web Forms app, COM component, CLI, MSI, and distribution zip files. All unit tests passed. The tests include registry type checks and detection of missing values, CLI process startup and exit codes, PDF structure, and file saving |
| Development machine (IIS Express) | Live result: 1 of 7 checks. Failures were shown for the unconfigured Z:, HKLM, MSI, COM, and MSMQ. An actual Web Forms postback showed the failure at step 1 |
| UI | Playwright confirmed the distinction between live results, display fixtures, and an unreachable comparison target, the display of temporary storage, and the comparison layout |
| Azure preflight validation | A provider-level what-if succeeded in East Asia (37 resources to be created, none deleted). `deploy.ps1 -PreflightOnly` also succeeded |
| Live Azure environment (East Asia, 2026-12-13) | Managed Instance (P1v4): 7/7. Regular App Service (B1): 1/7. Both the Japanese and English screens were checked. On Managed Instance, all 5 invoice issuing steps succeeded, and the PDF contents, the list of issued invoices on Z:, and the MSMQ message history were checked |
| Configuration script | All steps succeeded. Version 1.1.2, checked with the Japanese UI, took about 42 seconds (enabling MSMQ took about 39 seconds of that). Version 1.2.0, redeployed with the English UI, took about 44 seconds (about 42 seconds for MSMQ) |
| Registry adapters | All 5 adapters wrote the Key Vault values through the private endpoint |
| Private networking configuration | Getting the configuration script zip (Blob) and the Key Vault values succeeded through VNet integration and private endpoints |

## Live environment details

| Item | Regular App Service | Managed Instance |
| --- | --- | --- |
| SKU | B1 | P1v4 |
| OS | Windows Server 2022 Datacenter Azure Edition (build 20348.5773) | Windows Server 2022 Datacenter (build 20348.4893) |
| .NET Framework | 4.8.1 (release 533509) | 4.8 (release 528449) |
| Checks | 1/7 | 7/7 |

## What was not verified

| Target | Status |
| --- | --- |
| Azure Files mount | Azure Policy in the subscription used for validation disabled shared key access on storage, so the check used `LocalStorage` instead of the default Azure Files. The Azure Files mount has not been verified on a live instance |
| Multiple instances | Verified with 1 instance. Sharing Z: and the behavior of MSMQ across instances have not been verified |
| Japan West region | In an earlier attempt, creating the Managed Instance plan failed with `BadRequest` / `59910` (Requested features are not allowed for subscription). Japan West was not in the official list of supported regions at the time it was checked, so it cannot be concluded that the subscription as a whole is unsupported |

## Findings from validation

- After the plan was first created, the site sometimes returned 504 and the configuration script did not run. Restarting the instances made the configuration run on a new instance. The steps are in [Troubleshooting](troubleshooting.md).
- The app setting `WEBSITE_TIME_ZONE` was not applied to the Managed Instance OS, which stayed in UTC. For this reason, the configuration script sets the OS time zone.
- When the plan was updated with a different configuration script blob name, the instances restarted and `Install.ps1` ran again.

## Basis for the settings

The Managed Instance settings (`installScripts`, `registryAdapters`, and `storageMounts` in `infra/resources.bicep`) follow the Microsoft Learn documentation and the official quickstart sample.

- [Managed Instance on Azure App Service overview](https://learn.microsoft.com/azure/app-service/overview-managed-instance)
- [Configure Managed Instance](https://learn.microsoft.com/azure/app-service/configure-managed-instance)
- [Quickstart: Create a Managed Instance](https://learn.microsoft.com/azure/app-service/quickstart-managed-instance)
