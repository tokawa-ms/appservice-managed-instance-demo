# Managed Instance configuration

The Managed Instance plan is defined as `managedInstancePlan` in `infra/resources.bicep`. What sets it apart from a regular App Service plan is the following settings that come after `isCustomMode: true`.

```bicep
properties: {
  isCustomMode: true
  planDefaultIdentity: {
    identityType: 'UserAssigned'
    userAssignedIdentityResourceId: planIdentity.id
  }
  installScripts: [ ... ]      // Configuration script
  registryAdapters: [ ... ]    // Registry adapters
  storageMounts: [ ... ]       // Storage mount
  network: { virtualNetworkSubnetId: appServiceSubnetId }   // Private networking or Bastion
  rdpEnabled: enableBastion
}
```

The API version of the plan is `2025-03-01`. These settings follow the Microsoft Learn documentation and the official quickstart sample.

## Configuration script

### Definition

```bicep
installScripts: [
  {
    name: 'ContosoLegacySetup'
    source: {
      type: 'RemoteAzureBlob'
      // https://st<token>.blob.core.windows.net/installscripts/install-<hash>.zip
      sourceUri: installScriptUri
    }
  }
]
```

The platform gets the zip with the plan's default identity and runs `Install.ps1` at the root of the extracted files with administrator privileges. The script runs every time an instance starts, so each step in the script is written to do nothing if the instance is already configured (idempotent).

`build.ps1` creates the contents of the zip.

| File | Contents |
| --- | --- |
| `Install.ps1` | The configuration script itself (`install/Install.ps1`) |
| `settings.json` | The time zone and non-secret registry values (address, phone number, bank account details). `install/settings.en.json` with `-Language en` |
| `Fabrikam.ReportWriter.msi` | MSI for the third-party CLI |
| `ContosoLegacy.TaxCalculator.dll` | COM component |

### `Install.ps1` steps

Each step is wrapped in `Invoke-Step`, which records success, skip, or failure and the time taken.

| Step | Processing | Condition for treating it as already configured |
| --- | --- | --- |
| Set time zone | `Set-TimeZone -Id <timeZone in settings.json>` (the default is `Tokyo Standard Time`) | The current time zone is the same |
| Install Fabrikam ReportWriter CLI (MSI) | `msiexec /i Fabrikam.ReportWriter.msi /qn /norestart /l*v C:\ContosoSetup\msi-reportwriter.log`. Exit codes 0 and 3010 are treated as success | The version in HKLM is 3.3.0 and `frwcli.exe` exists |
| Register COM component ContosoLegacy.TaxCalculator | Places the DLL in `C:\Program Files\Contoso\LegacyComponents` and registers it with the 64-bit and 32-bit `RegAsm.exe /codebase` | Registered again every time |
| Enable Windows feature MSMQ-Server | `Install-WindowsFeature MSMQ-Server` (`Enable-WindowsOptionalFeature` if that is not available) | The feature is installed |
| Create private queue contoso-invoice-events | Starts the MSMQ service, creates the queue, and grants full control to Everyone (S-1-1-0) | If the queue exists, only the permissions are set again |
| Write non-secret registry values | Writes the values in `settings.json` and `ConfiguredBy` to `HKLM\SOFTWARE\Contoso\InvoiceSystem` | Written again every time |
| Grant read access to C:\ContosoSetup | Grants read access to Everyone with `icacls` so that the web app can read the logs | Set again every time |

The results are written to `C:\ContosoSetup\setup-status.json` and `C:\ContosoSetup\install.log`. The "Server build runbook" row on the dashboard reads these files. If any step fails, the script exits with exit code 1, and the failure is also reported to the platform.

Windows PowerShell 5.1 reads scripts without a BOM using the ANSI code page, so `Install.ps1` is written in ASCII characters only. Values that contain Japanese are read from the UTF-8 `settings.json`.

In validation, enabling MSMQ took 39 to 42 seconds, and the whole script took 42 to 44 seconds.

### Why the script does not handle secrets

The configuration script writes only non-secret values, such as the address and phone number. The company name, registration number, connection string, and license key are written from Key Vault by the registry adapters. This way, secrets are not left in plain text in the zip or in storage, and you can redistribute them by changing the Key Vault values and restarting the instances.

## Registry adapters

```bicep
registryAdapters: [
  {
    registryKey: 'HKEY_LOCAL_MACHINE/SOFTWARE/Contoso/InvoiceSystem/IssuerName'
    type: 'String'
    keyVaultSecretReference: {
      secretUri: secretIssuerName.properties.secretUri
    }
  }
  ...
]
```

A registry adapter writes a Key Vault secret to the instance as a registry value. The key path is separated by slashes, and the last element is the value name. This demo defines 5 adapters.

| Registry value | Type | Key Vault secret |
| --- | --- | --- |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\IssuerName` | String | `invoice-issuer-name` |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\IssuerRegistrationNo` | String | `invoice-issuer-registration-no` |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\DbConnectionString` | String | `invoice-db-connection-string` |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\MaxLinesPerInvoice` | DWORD | `invoice-max-lines-per-invoice` |
| `HKLM\SOFTWARE\Fabrikam\ReportWriter\LicenseKey` | String | `reportwriter-license-key` |

The same key, `HKLM\SOFTWARE\Contoso\InvoiceSystem`, holds both the values written by the configuration script (such as the address) and the values written by the adapters. In the registry row on the dashboard, a badge shows whether each value comes from "Key Vault" or "Config script".

After the adapters distribute the values, the values also exist in the instance's HKLM, and the app reads them there. Note that although Key Vault is the source of the secrets, administrators who can sign in to the instance can read the values.

## Storage mount

```bicep
// Azure Files (default)
{
  name: 'invoice-share'
  type: 'AzureFiles'
  source: '\\\\st<token>.file.core.windows.net\\invoices'
  destinationPath: 'Z:\\'
  credentialsKeyVaultReference: {
    secretUri: secretFilesConnection.properties.secretUri
  }
}

// LocalStorage (when -InvoiceMountType LocalStorage is specified explicitly)
{
  name: 'invoice-share'
  type: 'LocalStorage'
  destinationPath: 'Z:\\'
}
```

The Azure Files mount authenticates with a connection string that contains the account key and is stored in Key Vault. For this reason, `allowSharedKeyAccess` on the storage account is set to `true` when Azure Files is used. If your organization's Azure Policy changes this setting to disabled, `deploy.ps1` stops so that you can check your organization's policy on using account keys (for details, see [Deployment](deploy.md#when-azure-files-cannot-be-used)).

`LocalStorage` is temporary storage that is local to the instance. The official documentation states a limit of 2 GB (on the dashboard in the validation environment, the drive capacity was shown as 10.5 GB). It is not shared between instances and is lost on restart. It is an option only for showing writes to a drive letter, and `deploy.ps1` never switches to it from Azure Files automatically. The dashboard also shows that it is temporary storage, based on the app setting `CONTOSO_STORAGE_MOUNT_TYPE`.

## Logs

The configuration script output and the adapter and mount events are emitted per plan. So that you can check them without signing in to an instance, a diagnostic setting sends the plan's logs to the Log Analytics workspace `log-<EnvironmentName>`.

| Table | Contents |
| --- | --- |
| `AppServiceConsoleLogs` | Configuration script output |
| `AppServicePlatformLogs` | Registry adapter and storage mount events |

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

If you deployed with `-EnableBastion`, you can connect to an instance with RDP and check `C:\ContosoSetup\install.log`, the registry, and the Z: drive directly. The instance also has the platform's log folder `C:\InstallScripts`, and if this folder exists, the dashboard also shows its location.

## Operational notes

- Adding or changing registry adapters, storage mounts, or configuration scripts restarts the plan's instances.
- The platform manages OS updates. You are responsible for maintaining components that you install yourself with the configuration script, such as CLIs and COM components.
- Try MSI installations, COM registration, and adding Windows features on a Managed Instance instance or a disposable test VM, not on a shared host.
