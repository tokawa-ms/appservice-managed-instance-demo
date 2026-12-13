# Managed Instance の設定

Managed Instance プランは `infra/resources.bicep` の `managedInstancePlan` で定義しています。通常の App Service プランとの違いは、`isCustomMode: true` に続く次の設定です。

```bicep
properties: {
  isCustomMode: true
  planDefaultIdentity: {
    identityType: 'UserAssigned'
    userAssignedIdentityResourceId: planIdentity.id
  }
  installScripts: [ ... ]      // 構成スクリプト
  registryAdapters: [ ... ]    // レジストリ アダプター
  storageMounts: [ ... ]       // ストレージ マウント
  network: { virtualNetworkSubnetId: appServiceSubnetId }   // 閉域構成または Bastion のとき
  rdpEnabled: enableBastion
}
```

プランの API バージョンは `2025-03-01` です。これらの設定は Microsoft Learn のドキュメントと公式のクイックスタート サンプルに合わせて書いています。

## 構成スクリプト

### 定義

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

プラットフォームはプランの既定の ID で zip を取得し、展開したルートにある `Install.ps1` を管理者権限で実行します。実行はインスタンスが起動するたびに行われるため、スクリプトの各手順は、すでに構成済みなら何もしない (冪等な) 作りにしています。

zip の中身は `build.ps1` が作ります。

| ファイル | 内容 |
| --- | --- |
| `Install.ps1` | 構成スクリプト本体 (`install/Install.ps1`) |
| `settings.json` | タイム ゾーンと、機密でないレジストリ値 (住所、電話番号、振込先)。`-Language en` のときは `install/settings.en.json` |
| `Fabrikam.ReportWriter.msi` | 他社製 CLI の MSI |
| `ContosoLegacy.TaxCalculator.dll` | COM コンポーネント |

### `Install.ps1` の手順

各手順は `Invoke-Step` で囲み、成功・スキップ・失敗と所要時間を記録します。

| 手順 | 処理 | 構成済みと判断する条件 |
| --- | --- | --- |
| Set time zone | `Set-TimeZone -Id <settings.json の timeZone>` (既定は `Tokyo Standard Time`) | 現在のタイム ゾーンが同じ |
| Install Fabrikam ReportWriter CLI (MSI) | `msiexec /i Fabrikam.ReportWriter.msi /qn /norestart /l*v C:\ContosoSetup\msi-reportwriter.log`。終了コード 0 と 3010 を成功とする | HKLM のバージョンが 3.3.0 で、`frwcli.exe` がある |
| Register COM component ContosoLegacy.TaxCalculator | DLL を `C:\Program Files\Contoso\LegacyComponents` に置き、64 ビットと 32 ビットの `RegAsm.exe /codebase` で登録 | 毎回登録し直す |
| Enable Windows feature MSMQ-Server | `Install-WindowsFeature MSMQ-Server` (使えない場合は `Enable-WindowsOptionalFeature`) | 機能がインストール済み |
| Create private queue contoso-invoice-events | MSMQ サービスを起動し、キューを作って Everyone (S-1-1-0) にフル コントロールを付与 | キューがあればアクセス権だけ設定し直す |
| Write non-secret registry values | `settings.json` の値と `ConfiguredBy` を `HKLM\SOFTWARE\Contoso\InvoiceSystem` に書く | 毎回書き直す |
| Grant read access to C:\ContosoSetup | `icacls` で Everyone に読み取りを付与し、Web アプリがログを読めるようにする | 毎回設定し直す |

結果は `C:\ContosoSetup\setup-status.json` と `C:\ContosoSetup\install.log` に書きます。ダッシュボードの「サーバー構築手順書」の行は、このファイルを読んで表示しています。いずれかの手順が失敗するとスクリプトは終了コード 1 で終わり、プラットフォームにも失敗が伝わります。

Windows PowerShell 5.1 は BOM の無いスクリプトを ANSI コード ページで読むため、`Install.ps1` は ASCII 文字だけで書いています。日本語を含む値は UTF-8 の `settings.json` から読みます。

検証では、MSMQ の有効化に 39〜42 秒、スクリプト全体で 42〜44 秒かかりました。

### 秘密値を扱わない理由

構成スクリプトが書き込むのは、住所や電話番号のような機密でない値だけです。社名、登録番号、接続文字列、ライセンス キーはレジストリ アダプターが Key Vault から書き込みます。こうすることで、秘密値が zip やストレージに平文で残らず、Key Vault の値を変えてインスタンスを再起動すれば配布し直せます。

## レジストリ アダプター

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

レジストリ アダプターは、Key Vault のシークレットをインスタンスのレジストリ値として書き込みます。キーのパスはスラッシュ区切りで、最後の要素が値の名前です。このデモでは 5 つのアダプターを定義しています。

| レジストリ値 | 型 | Key Vault のシークレット |
| --- | --- | --- |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\IssuerName` | String | `invoice-issuer-name` |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\IssuerRegistrationNo` | String | `invoice-issuer-registration-no` |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\DbConnectionString` | String | `invoice-db-connection-string` |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem\MaxLinesPerInvoice` | DWORD | `invoice-max-lines-per-invoice` |
| `HKLM\SOFTWARE\Fabrikam\ReportWriter\LicenseKey` | String | `reportwriter-license-key` |

同じキー `HKLM\SOFTWARE\Contoso\InvoiceSystem` には、構成スクリプトが書く値 (住所など) とアダプターが書く値が並びます。ダッシュボードのレジストリの行では、値ごとに「Key Vault」か「構成スクリプト」かをバッジで示します。

アダプターによる配布後は、インスタンスの HKLM にも値が存在し、アプリはそれを読みます。秘密値の配布元は Key Vault ですが、インスタンスに入れる管理者は値を読めることに注意してください。

## ストレージ マウント

```bicep
// Azure Files (既定)
{
  name: 'invoice-share'
  type: 'AzureFiles'
  source: '\\\\st<token>.file.core.windows.net\\invoices'
  destinationPath: 'Z:\\'
  credentialsKeyVaultReference: {
    secretUri: secretFilesConnection.properties.secretUri
  }
}

// LocalStorage (-InvoiceMountType LocalStorage を明示したとき)
{
  name: 'invoice-share'
  type: 'LocalStorage'
  destinationPath: 'Z:\\'
}
```

Azure Files のマウントは、Key Vault に入れたアカウント キー入りの接続文字列で認証します。そのため Azure Files を使う場合はストレージ アカウントの `allowSharedKeyAccess` を `true` にしています。組織の Azure Policy がこの設定を無効に変更した場合、`deploy.ps1` は組織のアカウント キー利用方針を確認するために停止します (詳しくは [デプロイ](deploy.md#azure-files-を使えない場合))。

`LocalStorage` はインスタンスのローカルにある一時ストレージで、公式ドキュメントでは上限 2 GB とされています (検証環境のダッシュボードでは、ドライブの容量が 10.5 GB と表示されました)。インスタンス間では共有されず、再起動で消えます。ドライブ文字への書き込みだけを見せるための選択肢で、`deploy.ps1` が Azure Files から自動で切り替えることはありません。ダッシュボードでも、アプリ設定 `CONTOSO_STORAGE_MOUNT_TYPE` を基に一時ストレージであることを表示します。

## ログ

構成スクリプトの出力とアダプター・マウントのイベントはプラン単位で出力されます。インスタンスに入らずに確認できるよう、診断設定でプランのログを Log Analytics ワークスペース `log-<EnvironmentName>` に送っています。

| テーブル | 内容 |
| --- | --- |
| `AppServiceConsoleLogs` | 構成スクリプトの出力 |
| `AppServicePlatformLogs` | レジストリ アダプターとストレージ マウントのイベント |

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

`-EnableBastion` でデプロイした場合は、インスタンスに RDP で入って `C:\ContosoSetup\install.log`、レジストリ、Z: ドライブを直接確認できます。インスタンスにはプラットフォームのログ フォルダー `C:\InstallScripts` もあり、ダッシュボードはこのフォルダーがあればその場所も表示します。

## 運用上の注意

- レジストリ アダプター、ストレージ マウント、構成スクリプトを追加・変更すると、プランのインスタンスが再起動します。
- OS の更新はプラットフォームが管理します。構成スクリプトで独自に導入した CLI や COM などの保守は利用者の責任です。
- MSI のインストール、COM の登録、Windows 機能の追加は、共有ホストではなく Managed Instance のインスタンスか使い捨ての検証用 VM で試してください。
