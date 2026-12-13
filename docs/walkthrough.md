# 実験手順

[デプロイ](deploy.md) が終わったら、次の順にデモ環境を確認します。両方のアプリは互いの結果を取得するので、操作はすべて Managed Instance 側の URL から始められます。

## 1. ダッシュボードで 2 つの環境を比べる

Managed Instance 側の URL を開きます。上部の 2 枚のカードに、それぞれの環境で 7 項目のチェックを実行した結果、取得日時、ホスト名、OS、.NET Framework のバージョンが表示されます。

確認すること:

- 通常の App Service は 7 項目中 1 項目 (アプリ本体) だけが動作し、Managed Instance は 7 項目すべてが動作する
- 両方のカードに「実測」と取得日時が表示されている
- OS の欄が異なる (検証時は、通常の App Service が Windows Server 2022 Datacenter Azure Edition、Managed Instance が Windows Server 2022 Datacenter)

比較先のカードが「未確認」の場合は、比較先に接続できていません。依存先の失敗ではないので、アプリ設定 `CONTOSO_COMPARE_URL` と比較先のアプリの状態を確認してください。

## 2. 構成図で対応関係を説明する

「Managed Instance がオンプレミスの前提を満たすしくみ」の図は、左から Azure のリソース、Managed Instance プランの設定、インスタンス内にできるものを並べています。

| Azure のリソース | プランの設定 | インスタンス内 |
| --- | --- | --- |
| Blob Storage (構成スクリプトの zip) | 構成スクリプト | `frwcli.exe`、COM の登録、MSMQ、非機密のレジストリ値 |
| Key Vault (シークレット) | レジストリ アダプター | `HKLM\SOFTWARE\Contoso\InvoiceSystem` などの値 |
| Azure Files (接続文字列は Key Vault) | ストレージ マウント | `Z:\Invoices` |

この図は構成の説明であり、成否は表しません。成否は次の「移行の障壁」の各行で確認します。

## 3. 移行の障壁を 1 行ずつ確認する

各行の左側が通常の App Service、右側が Managed Instance の結果です。通常の App Service 側では、次のような例外が実際に発生します。

| 行 | 通常の App Service で出る例外 (検証時) | Managed Instance 側で確認すること |
| --- | --- | --- |
| 01 アプリ本体 | なし (動作する) | 同じく動作する。違いは OS 依存の部分だけ |
| 02 ドライブ文字 | `System.IO.DirectoryNotFoundException`: Could not find a part of the path 'Z:\\_heartbeat'. (HRESULT 0x80070003) | Z: への書き込み時間、ドライブの種類、構成上のマウント種別 |
| 03 レジストリ | `LegacyDependencyException`: レジストリ キー HKLM\SOFTWARE\Contoso\InvoiceSystem が存在しません。 | 値の一覧。秘密値はマスク表示、値ごとに Key Vault か構成スクリプトかのバッジ |
| 04 他社製ツール | `LegacyDependencyException`: HKLM\SOFTWARE\Fabrikam\ReportWriter が存在しません。 | MSI 製品の登録、`frwcli --version` の出力、診断用 PDF の生成結果 |
| 05 COM | `COMException` `CO_E_CLASSSTRING` (0x800401F3) | CLSID、CodeBase、`CalcTax(12345, 1)` と `CalcTax(12345, 2)` の結果 |
| 06 MSMQ | `InvalidOperationException`: Message Queuing has not been installed on this computer. | MSMQ サービスの状態、キュー内のメッセージ数 |
| 07 サーバー構築手順書 | 構成スクリプトの実行記録がない | `Install.ps1` の各手順の結果と所要時間、`install.log` の末尾 |

![Z ドライブの比較表示](images/drive-comparison.png)

## 4. 通常の App Service で請求書を発行する

通常の App Service 側の URL を開き、上部の「請求書発行」に移って「請求書を発行する」を押します。入力欄にはサンプルの請求内容が入っています。

処理の流れは手順 1 (発行元情報をレジストリから読み込む) で止まり、「レジストリ キー HKLM\SOFTWARE\Contoso\InvoiceSystem が存在しません。」と表示されます。手順 2 以降はスキップになります。発行済み一覧 (Z:) と MSMQ の送信履歴の欄にも、それぞれの依存先で出た例外が表示されます。

## 5. Managed Instance で請求書を発行する

Managed Instance 側で同じ内容を発行します。

確認すること:

- 5 つの手順がすべて成功し、それぞれに依存している Managed Instance の機能 (レジストリ アダプター、構成スクリプト、ストレージ マウント) が表示される
- 「PDF を開く」で、`Z:\Invoices\<年月>\` に保存された PDF を表示できる
- PDF の発行元名と登録番号が Key Vault の値になっている。金額は 10% 対象 ￥210,000、8% 対象 ￥13,440、合計 ￥245,515 (サンプルの入力の場合)
- PDF のフッターに CLI のバージョン、ホスト名、ライセンス キーのマスク表示が入っている
- 発行済み一覧 (Z:) と MSMQ の送信履歴に、発行した請求書が追加される

![請求書発行](images/invoices.png)

## 6. (任意) Key Vault の値を変えて配布を確かめる

発行元名を変え、レジストリ アダプターが Key Vault の値を配っていることを確かめます。

既定の閉域構成では Key Vault のパブリック アクセスが無効なので、端末から `az keyvault secret set` は使えません。テンプレート経由で値を更新するため、`-IssuerName` を付けて再デプロイします。構成スクリプトの zip は変わらないため、`-SkipBuild` を付けて構いません (デプロイ時と同じ `-InvoiceMountType` や `-Language` も指定してください)。

```powershell
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -SkipBuild `
  -IssuerName "株式会社コントソ商事 (変更後)"
```

パブリック構成 (`-PublicNetworking`) でデプロイした場合は、Key Vault のシークレットを直接更新することもできます。

```powershell
az keyvault secret set --vault-name kv-<token> --name invoice-issuer-name `
  --value "株式会社コントソ商事 (変更後)"
```

レジストリ アダプターの値はインスタンスの起動時に書き込まれるため、値を変えたらプランのインスタンスを再起動します。Azure portal ではプランの [インスタンス] から再起動できます。CLI の場合は次のとおりです。

```powershell
$plan = az appservice plan show -g rg-<EnvironmentName> -n asp-<EnvironmentName>-mi --query id -o tsv
az rest --method get `
  --url "https://management.azure.com$plan/instances?api-version=2025-03-01" `
  --query "instances[].instanceName" -o tsv
az rest --method post `
  --url "https://management.azure.com$plan/workers/<instanceName>/reboot?api-version=2025-03-01"
```

再起動後に発行した PDF の発行元名が変わっていれば、レジストリの値が Key Vault から配られていることが分かります。ダッシュボードのレジストリの行でも、`IssuerName` の値が変わります。

## 7. (任意) インスタンスの中を直接見る

`-EnableBastion` でデプロイした場合は、Azure Bastion 経由でインスタンスに RDP で入れます。次の場所を見ると、構成スクリプト、レジストリ アダプター、ストレージ マウントの結果を OS 側から確かめられます。

| 場所 | 内容 |
| --- | --- |
| `Z:\Invoices` | 発行した PDF と発行記録の JSON |
| `HKLM\SOFTWARE\Contoso\InvoiceSystem` | アダプターと構成スクリプトが書き込んだ値 |
| `HKLM\SOFTWARE\Fabrikam\ReportWriter` | MSI が書いたインストール情報とアダプターが書いたライセンス キー |
| `C:\Program Files\Fabrikam\ReportWriter\frwcli.exe` | MSI でインストールした CLI |
| `C:\ContosoSetup\install.log` / `setup-status.json` | 構成スクリプトのログと実行結果 |
| コンピューターの管理 > メッセージ キュー | `contoso-invoice-events` キューとメッセージ |

## 8. ログを確認する

構成スクリプトの出力は Log Analytics ワークスペース `log-<EnvironmentName>` の `AppServiceConsoleLogs` に、アダプターとマウントのイベントは `AppServicePlatformLogs` に届きます。

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

## ほかに試せること

次の項目はコードの動きから想定される結果で、検証環境では確認していません。

- インスタンスを再起動すると `Install.ps1` が再び実行されます。導入済みの MSI や MSMQ の手順は「Skipped」になり、`setup-status.json` の開始時刻が更新されます。
- Azure Files でデプロイしてインスタンスを 2 台以上にすると、Z: の行の「共有を使っているインスタンス」に複数のホスト名が並びます。一時ストレージ (`LocalStorage`) では自分のホスト名だけになります。

## 終わったら

使い終わった環境は [費用と削除](cleanup.md) の手順で削除してください。
