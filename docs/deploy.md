# デプロイ

## 基本の手順

```powershell
az login
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -PreflightOnly
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia
```

1 行目の `-PreflightOnly` は Azure の事前検証だけを行い、ビルド、リソース作成、アップロードはしません。クォータ不足などはプランの作成時まで分からないため、先に確認しておくと失敗を減らせます。ただし、事前検証の成功は Managed Instance の起動やアダプターの成功を保証しません。

2 行目でリソース グループ `rg-<EnvironmentName>` に一式を作り、最後に 2 つの URL を表示します。Managed Instance プランの作成と、構成スクリプトでの MSMQ の有効化に時間がかかるため、全体で数十分かかることがあります。

```
デプロイが完了しました。
  Managed Instance  : https://contoso-invoice-mi-<token>.azurewebsites.net
  通常の App Service: https://contoso-invoice-std-<token>.azurewebsites.net
  リソース グループ : rg-contoso-mi-demo
  構成ログの送信先 : log-contoso-mi-demo (AppServiceConsoleLogs / AppServicePlatformLogs)
```

## オプション

| オプション | 説明 |
| --- | --- |
| `-EnvironmentName` | 1 から 20 文字。リソース グループ名とリソース名の一部になる。既定は `contoso-mi-demo` |
| `-Location` | 既定は `eastasia`。確認済みの Managed Instance 対応一覧にないリージョンは作成前に停止する |
| `-PreflightOnly` | Azure の事前検証だけを行う |
| `-SkipBuild` | `build.ps1` を実行せず、`artifacts` にある zip を使う。zip の `settings.json` が `-Language` と一致しなければ停止する |
| `-PublicNetworking` | 閉域構成をやめ、ストレージと Key Vault をパブリック エンドポイントで使う。Azure Policy でパブリック アクセスが無効にされるサブスクリプションでは使えない |
| `-InvoiceMountType` | 既定は `AzureFiles` (永続共有)。一時保存だけのデモにする場合は `LocalStorage` を明示する。自動では切り替えない |
| `-EnableBastion` | Azure Bastion を作り、インスタンスへの RDP を許可する。Bastion の料金がかかる |
| `-NoComparison` | 比較用の通常の App Service を作らない |
| `-Language` | 既定は `ja`。`en` にすると `build.ps1 -Language en` でビルドし、両方の Web アプリのアプリ設定 `UiLanguage` を `en` にする |
| `-IssuerName` | 請求書の発行元名 (Key Vault に格納)。`-Language en` で省略すると `Contoso Trading Co., Ltd.` |
| `-PrincipalId` | ロールを割り当てるデプロイ実行者のオブジェクト ID。省略時はサインイン中のユーザーまたはサービス プリンシパル |

## `deploy.ps1` の処理の流れ

1. `az account show` でサインイン状態とサブスクリプションを表示する
2. リージョンが確認済みの Managed Instance 対応一覧にあるかを確かめる
3. `az deployment sub validate` で事前検証する。`OverQuota` を含むエラーはクォータ不足として案内する
4. `build.ps1 -Language <Language>` でビルドする (`-SkipBuild` で省略)
5. `install-scripts.zip` の SHA-256 ハッシュから blob 名 `install-<hash>.zip` を決める
6. 1 段階目のデプロイ (`deployCompute=false`) で、ID、ストレージ、Key Vault、シークレット、ロール割り当て、閉域構成のネットワークを作る
7. ストレージの実際の設定を確認する。Azure Policy がパブリック アクセスや共有キー アクセスを書き換えていれば、組み合わせに応じて停止する
8. 構成スクリプトの zip をアップロードする。閉域構成では VNet 内の使い捨てコンテナーから、パブリック構成では端末からアップロードする
9. 2 段階目のデプロイ (`deployCompute=true`) で、Managed Instance プラン、比較用プラン、両方の Web アプリ、Log Analytics を作る
10. `az webapp deploy` で両方の Web アプリに同じ `app.zip` を配置する

2 段階に分けている理由は [構成](architecture.md#デプロイを-2-段階に分ける理由) を参照してください。

## 英語版をデプロイする

```powershell
.\deploy.ps1 -EnvironmentName contoso-mi-en -Location eastasia -Language en
```

画面、請求書 PDF、住所・振込先、発行元名が英語になります。日本語版と英語版を同じ環境名で切り替える場合は、再デプロイでアプリ設定と構成スクリプトの zip が入れ替わります。構成スクリプトの zip が変わるとインスタンスが再起動します。

## Azure Files を使えない場合

Azure Files のマウントは、Key Vault 内のアカウント キー入り接続文字列を使います。Azure Policy が共有キー アクセスの設定を無効に変更した場合、`deploy.ps1` は組織のアカウント キー利用方針を確認するため停止します。この設定だけで SMB マウントの可否を断定したり、永続共有を一時ストレージに置き換えたりはしません。

ドライブ文字への書き込みだけを見せる場合は、`-InvoiceMountType LocalStorage` を明示できます。これは一時ストレージで、インスタンス間では共有されず、再起動で消えます。ダッシュボードの構成図と実行結果にも一時ストレージと表示します。共有・永続化の成功例としては扱わないでください。

```powershell
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -InvoiceMountType LocalStorage
```

## デプロイ後の確認

構成スクリプトはインスタンスの起動時に実行されます。ダッシュボードの「サーバー構築手順書」の行が未実行と表示される場合は、数分待ってから再読み込みしてください。数分たっても 504 が続き、Log Analytics に構成スクリプトのログが出ない場合は、[トラブルシューティング](troubleshooting.md) の手順でインスタンスを再起動します。

デモの進め方は [実験手順](walkthrough.md) を参照してください。

## セキュリティ上の注意

- Web アプリの受信側は公開エンドポイントのままです。検証データだけを使い、デモの時間以外はアクセス制限や App Service 認証を設定するか、環境を削除してください。
- デモ用のライセンス キー、登録番号、DB 接続文字列は架空の値です。実在の資格情報は使わないでください。
- `api/checks.ashx` は読み取り専用の診断結果を CORS ですべてのオリジンに返します。値はマスクしていますが、ホスト名や OS のバージョンなどは表示されます。
