# Troubleshooting

## When the deployment fails

`deploy.ps1` prints its error messages in Japanese. The table quotes each message in Japanese with an English translation in parentheses.

| Error shown | Cause and resolution |
| --- | --- |
| `... は確認済みの Managed Instance 対応リージョンに含まれません` (... is not in the verified list of Managed Instance regions) | Change `-Location` to a supported region. If supported regions are added, update `$documentedRegions` in `deploy.ps1` |
| `InternalSubscriptionIsOverQuotaForSku` in preflight validation | Change the deployment target to another region where Managed Instance is available, or request a quota increase. This validation can stop the deployment even when `az quota` shows enough headroom |
| `Requested features are not allowed for subscription` / `59910` | Check the region, the SKU, and the usage conditions of the subscription. This message alone does not identify the cause. Details are saved in `artifacts\deployment-failure.json`. You can delete the resources that were already created with `destroy.ps1` |
| `共有キー認証の設定が無効に変更されています` (the shared key authentication setting has been changed to disabled) | Azure Policy has disabled shared key access on storage. Check your organization's policy, and if a demo with temporary storage is acceptable, specify `-InvoiceMountType LocalStorage` explicitly. See [Deployment](deploy.md#when-azure-files-cannot-be-used) |
| `ストレージ アカウントのパブリック アクセスが無効にされています` (public access to the storage account has been disabled) | You specified `-PublicNetworking`, but Azure Policy has disabled public access. Remove `-PublicNetworking` and deploy with the private networking configuration |
| `VNet 内からのアップロードに失敗しました` (the upload from inside the VNet failed) | The logs of the upload container are shown. The upload can fail while role assignments are still propagating, so wait a while and run the script again |
| `ResourceNotFound` when deploying with the same name to a different region right after deleting the resource group | Wait for the deletion to complete, or change `-EnvironmentName` |
| `install-scripts.zip の settings.json が -Language ... と一致しません` (settings.json in install-scripts.zip does not match -Language ...) | You are trying to use build output for a different language with `-SkipBuild`. Rebuild with `build.ps1 -Language <language>` |

## The site keeps returning 504

After deployment, the site can keep returning 504, with no configuration script logs in Log Analytics. On initial creation, instance configuration sometimes did not start. If you restart the instance from [Instances] on the plan in the Azure portal, the configuration runs on a new instance.

To restart with the CLI, run the following.

```powershell
$plan = az appservice plan show -g rg-<EnvironmentName> -n asp-<EnvironmentName>-mi --query id -o tsv
az rest --method get `
  --url "https://management.azure.com$plan/instances?api-version=2025-03-01" `
  --query "instances[].instanceName" -o tsv
az rest --method post `
  --url "https://management.azure.com$plan/workers/<instanceName>/reboot?api-version=2025-03-01"
```

## When the dashboard shows unexpected results

| Symptom | What to check |
| --- | --- |
| The comparison card shows "Not checked" | Whether the comparison app is running and whether the app setting `CONTOSO_COMPARE_URL` is correct. This is shown when `api/checks.ashx` cannot be fetched from the comparison target, and it is not a dependency failure |
| "Server build runbook" fails on Managed Instance | The configuration script has not run yet or is still running. Wait a few minutes and reload the page. If it continues, check `AppServiceConsoleLogs` |
| The registry row fails on Managed Instance | Check the adapter events in `AppServicePlatformLogs`. Check whether the plan's identity has Key Vault Secrets User and, in the private networking configuration, whether the private DNS zones are linked to the VNet |
| The Z: row fails on Managed Instance | Check the mount events in `AppServicePlatformLogs`. For Azure Files, check the connection string in Key Vault and the shared key access setting of the storage account |

## Reading the logs

The configuration script output goes to `AppServiceConsoleLogs` in the Log Analytics workspace `log-<EnvironmentName>`, and the adapter and mount events go to `AppServicePlatformLogs`.

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

```kusto
AppServicePlatformLogs
| order by TimeGenerated desc
| take 50
```

Inside the instance, the configuration script results remain in `C:\ContosoSetup\setup-status.json` and `C:\ContosoSetup\install.log`. If the web app does not start, check the logs or connect with RDP through Bastion.
