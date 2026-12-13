# Architecture

The demo environment is defined in `infra/main.bicep` (subscription scope) and `infra/resources.bicep` (resource group scope). `deploy.ps1` deploys these templates in two passes and creates everything in a single resource group, `rg-<EnvironmentName>`.

## Overall architecture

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

The Managed Instance plan is configured with a configuration script that runs when an instance starts, registry adapters that write Key Vault values to HKLM, and a storage mount that assigns a file share to a drive letter. The regular plan used for comparison has none of these settings. Both web apps get the same `app.zip`, so any difference in the results comes only from the difference in the hosting environment.

## Resources

In the names, `<env>` is `-EnvironmentName`, and `<token>` is a 13-character string that `uniqueString()` generates from the subscription ID, the resource group ID, and the environment name.

| Resource | Name | Purpose |
| --- | --- | --- |
| Resource group | `rg-<env>` | Tagged `demo=appservice-managed-instance`. `destroy.ps1` checks this tag before deleting |
| User-assigned managed identity | `id-<env>-plan` | Identity of the Managed Instance plan. Used to get the configuration script (Blob) and the secrets (Key Vault) |
| User-assigned managed identity | `id-<env>-deploy` | In the private networking configuration, uploads the configuration script from a container inside the VNet |
| Storage account | `st<token>` | Blob container `installscripts` (configuration script zip) and Azure Files share `invoices` (Z: drive) |
| Key Vault | `kv-<token>` | Secrets referenced by the registry adapters and the storage mount. Authorized with RBAC |
| Virtual network | `vnet-<env>` | Created when the private networking configuration or Bastion is used |
| Private endpoints | `pe-<env>-blob` / `-vault` / `-file` | Used in the private networking configuration. `-file` only with Azure Files |
| Private DNS zones | `privatelink.blob.core.windows.net` and others | Name resolution for the private endpoints |
| App Service plan | `asp-<env>-mi` | Managed Instance (P1v4 by default, `isCustomMode: true`) |
| Web app | `contoso-invoice-mi-<token>` | App on the Managed Instance side |
| App Service plan | `asp-<env>-std` | Regular plan for comparison (B1 by default) |
| Web app | `contoso-invoice-std-<token>` | App on the regular App Service side |
| Log Analytics workspace | `log-<env>` | Receives the configuration script logs and the adapter and mount events |
| Azure Bastion | `bas-<env>` | Created only with `-EnableBastion`. Used for RDP to the instances |

## Network

By default, the dependencies are kept private. Public network access to storage and Key Vault is disabled, and the Managed Instance plan connects to them through VNet integration and private endpoints.

```mermaid
flowchart LR
    subgraph VNet["VNet 10.40.0.0/16"]
        A["snet-appservice 10.40.1.0/24<br/>Managed Instance VNet integration"]
        P["snet-private-endpoints 10.40.2.0/24<br/>blob / file / vault"]
        D["snet-deploy 10.40.3.0/27<br/>Upload container (temporary)"]
        B["AzureBastionSubnet 10.40.4.0/26<br/>(with -EnableBastion)"]
    end
    A --> P
    D --> P
```

In the private networking configuration, the deployment machine cannot upload directly to storage. For this reason, `deploy.ps1` uses `infra/upload-install-script.bicep` to start an Azure Container Instances container in `snet-deploy` temporarily, and uploads the configuration script zip from inside the container with `az storage blob upload`. The zip is Base64-encoded and passed to the container as a secret volume. The container is deleted when the upload finishes.

With `-PublicNetworking`, the VNet and private endpoints are not created, and storage and Key Vault are used through public endpoints. This configuration cannot be used in subscriptions where Azure Policy disables public access.

In both configurations, the inbound side of the web apps remains a public endpoint.

## Identities and permissions

The Managed Instance plan uses a user-assigned managed identity (`id-<env>-plan`) as its default identity (`planDefaultIdentity`). Getting the configuration script, the registry adapters, and the storage mount all use this identity to access Blob Storage and Key Vault.

| Assignee | Role | Scope | Purpose |
| --- | --- | --- | --- |
| `id-<env>-plan` | Key Vault Secrets User | Key Vault | The registry adapters and the storage mount read secrets |
| `id-<env>-plan` | Storage Blob Data Reader | Storage account | Reads the configuration script zip |
| `id-<env>-deploy` | Storage Blob Data Contributor | Storage account | The container in the VNet uploads the zip |
| Deployment principal | Storage Blob Data Contributor | Storage account | Uploads the zip from the machine in the public configuration |
| Deployment principal | Key Vault Secrets Officer | Key Vault | Manages secrets (for example, when changing the issuer name during the demo) |

`deploy.ps1` gets the object ID of the deployment principal with `az ad signed-in-user show` (`az ad sp show` for a service principal). You can also specify it explicitly with `-PrincipalId`.

## Key Vault secrets

| Secret | Value | Used by |
| --- | --- | --- |
| `invoice-issuer-name` | Issuer name (the Japanese default is `株式会社コントソ商事`; the English version uses `Contoso Trading Co., Ltd.`) | Registry adapter |
| `invoice-issuer-registration-no` | Registration number (the default is the fictitious `T1234567890123`) | Registry adapter |
| `invoice-db-connection-string` | Connection string to a DB that does not exist. The password is generated with `newGuid()` | Registry adapter |
| `invoice-max-lines-per-invoice` | `10` (written as REG_DWORD) | Registry adapter |
| `reportwriter-license-key` | Fictitious demo license key | Registry adapter |
| `invoice-share-connection-string` | Connection string that includes the storage account key (only with Azure Files) | Storage mount |

`DbConnectionString` is there as an example of a registry read. The demo includes neither code that connects to a DB nor a DB server.

## App settings

Both web apps get the following app settings. The app reads them as environment variables and uses them for the dashboard display.

| Name | Managed Instance side | Regular App Service side |
| --- | --- | --- |
| `CONTOSO_HOSTING_KIND` | `managed-instance` | `standard` |
| `CONTOSO_HOSTING_LABEL` | `App Service Managed Instance (P1v4)` | `App Service (B1, multi-tenant)` (`App Service (B1, マルチテナント)` when `UiLanguage` is `ja`) |
| `CONTOSO_STORAGE_MOUNT_TYPE` | `AzureFiles` or `LocalStorage` | None |
| `CONTOSO_COMPARE_URL` | URL of the regular App Service side | URL of the Managed Instance side |
| `UiLanguage` | `ja` or `en` | `ja` or `en` |
| `WEBSITE_TIME_ZONE` | `Tokyo Standard Time` | `Tokyo Standard Time` |

During validation, `WEBSITE_TIME_ZONE` was not applied to the Managed Instance OS, which stayed in UTC. For this reason, on Managed Instance the configuration script sets the OS time zone.

## Why the deployment runs in two stages

If the Managed Instance plan is created before the configuration script blob exists, the instances cannot get the script when they start. For this reason, `deploy.ps1` deploys twice, switching the template parameter `deployCompute`.

```mermaid
sequenceDiagram
    participant PC as Deployment machine
    participant ARM as Azure Resource Manager
    participant ST as Storage (Blob)
    participant MI as Managed Instance plan
    PC->>ARM: Preflight validation<br/>(az deployment sub validate)
    PC->>PC: build.ps1 creates app.zip<br/>and install-scripts.zip
    PC->>ARM: Stage 1 (deployCompute=false)<br/>Identities, storage,<br/>Key Vault, network
    PC->>ST: Upload<br/>install-<hash>.zip
    PC->>ARM: Stage 2 (deployCompute=true)<br/>Plans and web apps
    ARM->>MI: Create the plan
    MI->>ST: Get and run the<br/>configuration script
    PC->>MI: az webapp deploy (app.zip)
```

The blob name includes the first 12 characters of a SHA-256 hash computed from the zip contents. When you change `Install.ps1` or `settings.json` and redeploy, the blob name changes, which changes the plan's `installScripts` setting, so the instances restart and run the new script.
