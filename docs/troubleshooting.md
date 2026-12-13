# トラブルシューティング

## デプロイが失敗する場合

| 表示されるエラー | 原因と対処 |
| --- | --- |
| `... は確認済みの Managed Instance 対応リージョンに含まれません` | `-Location` を対応リージョンに変えてください。対応リージョンが追加された場合は `deploy.ps1` の `$documentedRegions` を更新します |
| 事前検証で `InternalSubscriptionIsOverQuotaForSku` | Managed Instance の対応リージョン内で配置先を変更するか、クォータの引き上げを申請してください。`az quota` の値に余裕があってもこの検証で止まることがあります |
| `Requested features are not allowed for subscription` / `59910` | リージョン、SKU、サブスクリプションの利用条件を確認してください。このメッセージだけでは原因を特定できません。詳細は `artifacts\deployment-failure.json` に保存されます。作成済みリソースは `destroy.ps1` で削除できます |
| `共有キー認証の設定が無効に変更されています` | Azure Policy がストレージの共有キー アクセスを無効にしています。組織の方針を確認し、一時保存のデモでよければ `-InvoiceMountType LocalStorage` を明示してください。[デプロイ](deploy.md#azure-files-を使えない場合) を参照 |
| `ストレージ アカウントのパブリック アクセスが無効にされています` | `-PublicNetworking` を付けたが、Azure Policy がパブリック アクセスを無効にしています。`-PublicNetworking` を外して閉域構成でデプロイしてください |
| `VNet 内からのアップロードに失敗しました` | アップロード用コンテナーのログが表示されます。ロール割り当ての反映待ちで失敗することがあるので、時間をおいて再実行してください |
| リソース グループを削除した直後に、同じ名前で別のリージョンへデプロイして `ResourceNotFound` | 削除の反映を待つか、`-EnvironmentName` を変えてください |
| `install-scripts.zip の settings.json が -Language ... と一致しません` | `-SkipBuild` で別の言語のビルド結果を使おうとしています。`build.ps1 -Language <言語>` でビルドし直してください |

## サイトが 504 を返し続ける

デプロイ後もサイトが 504 を返し続け、Log Analytics に構成スクリプトのログが出ない場合があります。初回作成時に、インスタンスの構成が始まらないことがありました。Azure portal でプランの [インスタンス] からインスタンスを再起動すると、新しいインスタンスで構成が実行されます。

CLI で再起動する手順は次のとおりです。

```powershell
$plan = az appservice plan show -g rg-<EnvironmentName> -n asp-<EnvironmentName>-mi --query id -o tsv
az rest --method get `
  --url "https://management.azure.com$plan/instances?api-version=2025-03-01" `
  --query "instances[].instanceName" -o tsv
az rest --method post `
  --url "https://management.azure.com$plan/workers/<instanceName>/reboot?api-version=2025-03-01"
```

## ダッシュボードの表示がおかしい場合

| 症状 | 確認すること |
| --- | --- |
| 比較先のカードが「未確認」 | 比較先のアプリが起動しているか、アプリ設定 `CONTOSO_COMPARE_URL` が正しいか。比較先から `api/checks.ashx` を取得できない場合の表示で、依存先の失敗ではない |
| Managed Instance の「サーバー構築手順書」が失敗 | 構成スクリプトが未実行か実行中。数分待って再読み込みする。続く場合は `AppServiceConsoleLogs` を確認する |
| Managed Instance のレジストリの行が失敗 | `AppServicePlatformLogs` でアダプターのイベントを確認する。プランの ID に Key Vault Secrets User が付いているか、閉域構成ならプライベート DNS ゾーンが VNet にリンクされているか |
| Managed Instance の Z: の行が失敗 | `AppServicePlatformLogs` でマウントのイベントを確認する。Azure Files の場合は Key Vault の接続文字列と、ストレージの共有キー アクセスの設定 |

## ログの見方

構成スクリプトの出力は Log Analytics ワークスペース `log-<EnvironmentName>` の `AppServiceConsoleLogs` に、アダプターとマウントのイベントは `AppServicePlatformLogs` に届きます。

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

インスタンスの中では `C:\ContosoSetup\setup-status.json` と `C:\ContosoSetup\install.log` に構成スクリプトの結果が残ります。Web アプリが起動しない場合は、ログまたは Bastion 経由の RDP で確認してください。
