# Walkthrough

After [Deployment](deploy.md) finishes, check the demo environment in the following order. Each app fetches the other's results, so you can start every operation from the Managed Instance URL.

## Step 1: Compare the two environments on the dashboard

Open the Managed Instance URL. The 2 cards at the top show, for each environment, the results of running the 7 checks, the capture time, the host name, the OS, and the .NET Framework version.

What to check:

- On regular App Service, only 1 of the 7 checks (the app itself) works. On Managed Instance, all 7 checks work.
- Both cards show "Live" and the capture time.
- The OS fields differ (during validation, regular App Service showed Windows Server 2022 Datacenter Azure Edition, and Managed Instance showed Windows Server 2022 Datacenter).

If the comparison card shows "Not checked", the app cannot connect to the comparison target. This is not a dependency failure, so check the app setting `CONTOSO_COMPARE_URL` and the state of the comparison app.

## Step 2: Explain the mapping with the architecture diagram

The diagram "How Managed Instance meets the on-premises prerequisites" shows, from left to right, the Azure resources, the Managed Instance plan settings, and what is created inside the instance.

| Azure resource | Plan setting | Inside the instance |
| --- | --- | --- |
| Blob Storage (configuration script zip) | Configuration script | `frwcli.exe`, COM registration, MSMQ, and non-secret registry values |
| Key Vault (secrets) | Registry adapter | Values such as those in `HKLM\SOFTWARE\Contoso\InvoiceSystem` |
| Azure Files (connection string in Key Vault) | Storage mount | `Z:\Invoices` |

This diagram explains the configuration and does not show success or failure. Check success or failure in each row of "Migration blockers and results in each environment", described next.

## Step 3: Check the migration blockers row by row

In each row, the left side is the result on regular App Service and the right side is the result on Managed Instance. On regular App Service, exceptions such as the following actually occur.

| Row | Exception on regular App Service (during validation) | What to check on Managed Instance |
| --- | --- | --- |
| 01 App itself | None (works) | Also works. Only the OS-dependent parts differ |
| 02 Drive letter | `System.IO.DirectoryNotFoundException`: Could not find a part of the path 'Z:\\_heartbeat'. (HRESULT 0x80070003) | The time to write to Z:, the drive type, and the configured mount type |
| 03 Registry | `LegacyDependencyException`: The registry key HKLM\SOFTWARE\Contoso\InvoiceSystem does not exist. | The list of values. Secrets are masked, and a badge on each value shows whether it comes from Key Vault or the configuration script |
| 04 Third-party tool | `LegacyDependencyException`: HKLM\SOFTWARE\Fabrikam\ReportWriter does not exist. Fabrikam ReportWriter CLI (MSI) is not installed. | The MSI product registration, the output of `frwcli --version`, and the result of generating a diagnostic PDF |
| 05 COM | `COMException` `CO_E_CLASSSTRING` (0x800401F3) | The CLSID, the CodeBase, and the results of `CalcTax(12345, 1)` and `CalcTax(12345, 2)` |
| 06 MSMQ | `InvalidOperationException`: Message Queuing has not been installed on this computer. | The state of the MSMQ service and the number of messages in the queue |
| 07 Server build runbook | No run record for the configuration script | The result and time taken for each step in `Install.ps1`, and the last lines of `install.log` |

![Z: drive comparison](../images/en/drive-comparison.png)

## Step 4: Issue an invoice on regular App Service

Open the regular App Service URL, go to "Invoicing" at the top, and select "Issue invoice". The input fields already contain sample invoice details.

The processing steps stop at step 1 (Read issuer details from the registry) with the message "The registry key HKLM\SOFTWARE\Contoso\InvoiceSystem does not exist." Step 2 and later are skipped. The "Issued invoices" (Z:) and "MSMQ message history" panels also show the exceptions from their respective dependencies.

## Step 5: Issue an invoice on Managed Instance

Issue an invoice with the same details on Managed Instance.

What to check:

- All 5 steps succeed, and each step shows the Managed Instance feature it depends on (registry adapter, configuration script, or storage mount).
- "Open PDF" shows the PDF saved in `Z:\Invoices\<year-month>\`.
- The issuer name and registration number in the PDF are the Key Vault values. With the sample input, the amounts are 10% taxable ¥210,000, 8% taxable ¥13,440, and total ¥245,515.
- The PDF footer includes the CLI version, the host name, and the masked license key.
- The issued invoice is added to "Issued invoices" (Z:) and "MSMQ message history".

The image below shows the "Processing steps" panel on Managed Instance after all 5 steps succeeded.

![Processing steps panel on the Invoicing page (all 5 steps succeeded)](../images/en/invoices.png)

## Step 6 (optional): Change a Key Vault value to confirm distribution

Change the issuer name to confirm that the registry adapter distributes the Key Vault value.

In the default private networking configuration, public access to Key Vault is disabled, so you cannot use `az keyvault secret set` from your machine. To update the value through the template, redeploy with `-IssuerName`. The configuration script zip does not change, so you can add `-SkipBuild` (also specify the same `-InvoiceMountType` and `-Language` as in the original deployment).

```powershell
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -SkipBuild `
  -IssuerName "Contoso Trading Co., Ltd. (changed)"
```

If you deployed with the public configuration (`-PublicNetworking`), you can also update the Key Vault secret directly.

```powershell
az keyvault secret set --vault-name kv-<token> --name invoice-issuer-name `
  --value "Contoso Trading Co., Ltd. (changed)"
```

Registry adapter values are written when an instance starts, so restart the plan's instances after changing the value. In the Azure portal, you can restart them from [Instances] on the plan. With the CLI, run the following.

```powershell
$plan = az appservice plan show -g rg-<EnvironmentName> -n asp-<EnvironmentName>-mi --query id -o tsv
az rest --method get `
  --url "https://management.azure.com$plan/instances?api-version=2025-03-01" `
  --query "instances[].instanceName" -o tsv
az rest --method post `
  --url "https://management.azure.com$plan/workers/<instanceName>/reboot?api-version=2025-03-01"
```

If the issuer name in a PDF issued after the restart has changed, the registry value is being distributed from Key Vault. The `IssuerName` value in the registry row on the dashboard also changes.

## Step 7 (optional): Look inside the instance directly

If you deployed with `-EnableBastion`, you can connect to an instance with RDP through Azure Bastion. In the following locations, you can check the results of the configuration script, the registry adapters, and the storage mount from the OS side.

| Location | Contents |
| --- | --- |
| `Z:\Invoices` | Issued PDFs and the JSON issue records |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem` | Values written by the adapters and the configuration script |
| `HKLM\SOFTWARE\Fabrikam\ReportWriter` | Installation information written by the MSI and the license key written by the adapter |
| `C:\Program Files\Fabrikam\ReportWriter\frwcli.exe` | The CLI installed from the MSI |
| `C:\ContosoSetup\install.log` / `setup-status.json` | Configuration script log and results |
| Computer Management > Message Queuing | The `contoso-invoice-events` queue and its messages |

## Step 8: Check the logs

The configuration script output goes to `AppServiceConsoleLogs` in the Log Analytics workspace `log-<EnvironmentName>`, and the adapter and mount events go to `AppServicePlatformLogs`.

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

## Other things to try

The following are results expected from how the code works. They have not been confirmed in the validation environment.

- When an instance restarts, `Install.ps1` runs again. The steps for the MSI and MSMQ, which are already installed, become "Skipped", and the start time in `setup-status.json` is updated.
- If you deploy with Azure Files and scale out to 2 or more instances, "Instances using the share" in the Z: row lists multiple host names. With temporary storage (`LocalStorage`), only the instance's own host name is shown.

## When you are done

Delete the environment when you no longer need it by following the steps in [Costs and cleanup](cleanup.md).
