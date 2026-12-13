# Deployment

## Basic steps

```powershell
az login
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -PreflightOnly
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia
```

The first `deploy.ps1` command, with `-PreflightOnly`, runs only the Azure preflight validation. It does not build, create resources, or upload anything. Problems such as insufficient quota are not detected until the plan is created, so checking first reduces failures. However, a successful preflight validation does not guarantee that Managed Instance starts or that the adapters succeed.

The second `deploy.ps1` command creates everything in the resource group `rg-<EnvironmentName>` and shows 2 URLs at the end. Creating the Managed Instance plan and enabling MSMQ in the configuration script take time, so the whole deployment can take several tens of minutes.

`deploy.ps1` prints its messages in Japanese.

```
デプロイが完了しました。
  Managed Instance  : https://contoso-invoice-mi-<token>.azurewebsites.net
  通常の App Service: https://contoso-invoice-std-<token>.azurewebsites.net
  リソース グループ : rg-contoso-mi-demo
  構成ログの送信先 : log-contoso-mi-demo (AppServiceConsoleLogs / AppServicePlatformLogs)
```

The lines mean: the deployment has completed; the URL of the Managed Instance app; the URL of the regular App Service app; the resource group; and the destination of the configuration logs.

## Options

| Option | Description |
| --- | --- |
| `-EnvironmentName` | 1 to 20 characters. Becomes part of the resource group name and the resource names. The default is `contoso-mi-demo` |
| `-Location` | The default is `eastasia`. For a region that is not in the verified list of Managed Instance regions, the script stops before creating resources |
| `-PreflightOnly` | Runs only the Azure preflight validation |
| `-SkipBuild` | Does not run `build.ps1` and uses the zip files in `artifacts`. Stops if `settings.json` in the zip does not match `-Language` |
| `-PublicNetworking` | Does not use the private networking configuration, and uses storage and Key Vault through public endpoints. Cannot be used in subscriptions where Azure Policy disables public access |
| `-InvoiceMountType` | The default is `AzureFiles` (persistent share). For a demo with temporary storage only, specify `LocalStorage` explicitly. The script never switches automatically |
| `-EnableBastion` | Creates Azure Bastion and allows RDP to the instances. Bastion charges apply |
| `-NoComparison` | Does not create the regular App Service for comparison |
| `-Language` | The default is `ja`. With `en`, the script builds with `build.ps1 -Language en` and sets the app setting `UiLanguage` of both web apps to `en` |
| `-IssuerName` | The issuer name on invoices (stored in Key Vault). If omitted with `-Language en`, it is `Contoso Trading Co., Ltd.` |
| `-PrincipalId` | Object ID of the deployment principal that roles are assigned to. If omitted, the signed-in user or service principal is used |

## `deploy.ps1` processing flow

1. Show the sign-in state and the subscription with `az account show`.
2. Check that the region is in the verified list of Managed Instance regions.
3. Run preflight validation with `az deployment sub validate`. Errors that contain `OverQuota` are reported as insufficient quota.
4. Build with `build.ps1 -Language <Language>` (skipped with `-SkipBuild`).
5. Determine the blob name `install-<hash>.zip` from the SHA-256 hash of `install-scripts.zip`.
6. In the first-stage deployment (`deployCompute=false`), create the identities, storage, Key Vault, secrets, role assignments, and the network for the private networking configuration.
7. Check the actual storage settings. If Azure Policy has changed public access or shared key access, stop depending on the combination.
8. Upload the configuration script zip. In the private networking configuration, it is uploaded from a disposable container in the VNet. In the public configuration, it is uploaded from the machine.
9. In the second-stage deployment (`deployCompute=true`), create the Managed Instance plan, the comparison plan, both web apps, and Log Analytics.
10. Deploy the same `app.zip` to both web apps with `az webapp deploy`.

For why the deployment is split into two stages, see [Architecture](architecture.md#why-the-deployment-runs-in-two-stages).

## Deploying the English version

```powershell
.\deploy.ps1 -EnvironmentName contoso-mi-en -Location eastasia -Language en
```

The screens, the invoice PDF, the address and bank account details, and the issuer name are in English. If you switch between the Japanese and English versions with the same environment name, redeploying replaces the app settings and the configuration script zip. When the configuration script zip changes, the instances restart.

## When Azure Files cannot be used

The Azure Files mount uses a connection string that contains the account key and is stored in Key Vault. If Azure Policy changes the shared key access setting to disabled, `deploy.ps1` stops so that you can check your organization's policy on using account keys. The script does not conclude from this setting alone whether SMB mounts are possible, and it does not replace the persistent share with temporary storage.

To show only writes to a drive letter, you can specify `-InvoiceMountType LocalStorage` explicitly. This is temporary storage. It is not shared between instances and is lost on restart. The architecture diagram and the results on the dashboard also show it as temporary storage. Do not present it as a successful example of sharing or persistence.

```powershell
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -InvoiceMountType LocalStorage
```

## After deployment

The configuration script runs when an instance starts. If the "Server build runbook" row on the dashboard shows that the script has not run, wait a few minutes and reload the page. If 504 errors continue after several minutes and no configuration script logs appear in Log Analytics, restart the instances by following the steps in [Troubleshooting](troubleshooting.md).

For how to run the demo, see [Walkthrough](walkthrough.md).

## Security notes

- The inbound side of the web apps remains a public endpoint. Use only test data, and outside demo time, either configure access restrictions or App Service authentication, or delete the environment.
- The demo license key, registration number, and DB connection string are fictitious values. Do not use real credentials.
- `api/checks.ashx` returns read-only diagnostic results to all origins through CORS. Values are masked, but information such as host names and OS versions is shown.
