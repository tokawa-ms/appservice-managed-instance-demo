# 構成

デモ環境は `infra/main.bicep` (サブスクリプション スコープ) と `infra/resources.bicep` (リソース グループ スコープ) で定義しています。`deploy.ps1` がこのテンプレートを 2 回に分けてデプロイし、1 つのリソース グループ `rg-<EnvironmentName>` に一式を作ります。

## 全体構成

```mermaid
flowchart LR
    Blob["Blob Storage<br/>install-xxxx.zip"]
    KV["Key Vault<br/>社名・登録番号<br/>接続文字列・ライセンス キー"]
    Files["Azure Files<br/>invoices 共有"]
    subgraph MI["Managed Instance プラン (P1v4)"]
        direction LR
        Script["構成スクリプト<br/>Install.ps1"]
        Reg["レジストリ<br/>アダプター"]
        Mount["ストレージ<br/>マウント Z:"]
        App1["Web アプリ<br/>ContosoInvoice.Web"]
    end
    subgraph STD["App Service プラン (B1)"]
        App2["Web アプリ<br/>ContosoInvoice.Web<br/>(同じ app.zip)"]
    end
    Blob --> Script
    KV --> Reg
    KV --> Mount
    Files --> Mount
    Script ~~~ App1
    Reg ~~~ App1
    Mount ~~~ App1
    App1 <-. 結果を<br/>相互に取得 .-> App2
```

Managed Instance プランには、インスタンスの起動時に実行する構成スクリプト、Key Vault の値を HKLM に書き込むレジストリ アダプター、ファイル共有をドライブ文字に割り当てるストレージ マウントを設定します。比較用の通常プランには、これらの設定はありません。両方の Web アプリには同じ `app.zip` を配置するため、結果の違いはホスティング環境の違いだけから生じます。

## リソース一覧

名前の `<env>` は `-EnvironmentName`、`<token>` はサブスクリプション ID、リソース グループ ID、環境名から `uniqueString()` で作る 13 文字の文字列です。

| リソース | 名前 | 用途 |
| --- | --- | --- |
| リソース グループ | `rg-<env>` | タグ `demo=appservice-managed-instance` を付ける。`destroy.ps1` はこのタグを確認してから削除する |
| ユーザー割り当てマネージド ID | `id-<env>-plan` | Managed Instance プランの ID。構成スクリプトの取得 (Blob) とシークレットの取得 (Key Vault) に使う |
| ユーザー割り当てマネージド ID | `id-<env>-deploy` | 閉域構成のとき、VNet 内のコンテナーから構成スクリプトをアップロードする |
| ストレージ アカウント | `st<token>` | Blob コンテナー `installscripts` (構成スクリプトの zip) と、Azure Files 共有 `invoices` (Z: ドライブ) |
| Key Vault | `kv-<token>` | レジストリ アダプターとストレージ マウントが参照するシークレット。RBAC で認可する |
| 仮想ネットワーク | `vnet-<env>` | 閉域構成または Bastion を使うときに作る |
| プライベート エンドポイント | `pe-<env>-blob` / `-vault` / `-file` | 閉域構成で使う。`-file` は Azure Files のときだけ |
| プライベート DNS ゾーン | `privatelink.blob.core.windows.net` など | プライベート エンドポイントの名前解決 |
| App Service プラン | `asp-<env>-mi` | Managed Instance (既定 P1v4、`isCustomMode: true`) |
| Web アプリ | `contoso-invoice-mi-<token>` | Managed Instance 側のアプリ |
| App Service プラン | `asp-<env>-std` | 比較用の通常プラン (既定 B1) |
| Web アプリ | `contoso-invoice-std-<token>` | 通常の App Service 側のアプリ |
| Log Analytics ワークスペース | `log-<env>` | 構成スクリプトのログとアダプター・マウントのイベントを受け取る |
| Azure Bastion | `bas-<env>` | `-EnableBastion` のときだけ作る。インスタンスへの RDP に使う |

## ネットワーク

既定では依存先を閉域化します。ストレージと Key Vault のパブリック ネットワーク アクセスを無効にし、Managed Instance プランの VNet 統合とプライベート エンドポイントで接続します。

```mermaid
flowchart LR
    subgraph VNet["VNet 10.40.0.0/16"]
        A["snet-appservice 10.40.1.0/24<br/>Managed Instance の VNet 統合"]
        P["snet-private-endpoints 10.40.2.0/24<br/>blob / file / vault"]
        D["snet-deploy 10.40.3.0/27<br/>アップロード用コンテナー (一時)"]
        B["AzureBastionSubnet 10.40.4.0/26<br/>(-EnableBastion のとき)"]
    end
    A --> P
    D --> P
```

閉域構成では、デプロイ端末からストレージに直接アップロードできません。そのため `deploy.ps1` は `infra/upload-install-script.bicep` で Azure Container Instances のコンテナーを `snet-deploy` に一時的に起動し、コンテナーの中から `az storage blob upload` で構成スクリプトの zip をアップロードします。zip は Base64 にしてコンテナーのシークレット ボリュームとして渡します。アップロードが終わるとコンテナーは削除します。

`-PublicNetworking` を付けると VNet とプライベート エンドポイントを作らず、ストレージと Key Vault をパブリック エンドポイントで使います。Azure Policy でパブリック アクセスが無効にされるサブスクリプションでは、この構成は使えません。

Web アプリの受信側は、どちらの構成でも公開エンドポイントのままです。

## ID と権限

Managed Instance プランはユーザー割り当てマネージド ID (`id-<env>-plan`) を既定の ID (`planDefaultIdentity`) として使います。構成スクリプトの取得、レジストリ アダプター、ストレージ マウントは、いずれもこの ID で Blob と Key Vault にアクセスします。

| 割り当て先 | ロール | スコープ | 目的 |
| --- | --- | --- | --- |
| `id-<env>-plan` | Key Vault Secrets User | Key Vault | レジストリ アダプターとストレージ マウントがシークレットを読む |
| `id-<env>-plan` | Storage Blob Data Reader | ストレージ アカウント | 構成スクリプトの zip を読む |
| `id-<env>-deploy` | Storage Blob Data Contributor | ストレージ アカウント | VNet 内のコンテナーが zip をアップロードする |
| デプロイ実行者 | Storage Blob Data Contributor | ストレージ アカウント | パブリック構成で端末から zip をアップロードする |
| デプロイ実行者 | Key Vault Secrets Officer | Key Vault | シークレットを管理する (デモ中に発行元名を変えるときなど) |

デプロイ実行者のオブジェクト ID は、`deploy.ps1` が `az ad signed-in-user show` (サービス プリンシパルの場合は `az ad sp show`) で取得します。`-PrincipalId` で明示することもできます。

## Key Vault のシークレット

| シークレット | 値 | 使う機能 |
| --- | --- | --- |
| `invoice-issuer-name` | 発行元名 (既定は `株式会社コントソ商事`、英語版は `Contoso Trading Co., Ltd.`) | レジストリ アダプター |
| `invoice-issuer-registration-no` | 登録番号 (既定は架空の `T1234567890123`) | レジストリ アダプター |
| `invoice-db-connection-string` | 実在しない DB への接続文字列。パスワードは `newGuid()` で生成 | レジストリ アダプター |
| `invoice-max-lines-per-invoice` | `10` (REG_DWORD として書き込む) | レジストリ アダプター |
| `reportwriter-license-key` | デモ用の架空のライセンス キー | レジストリ アダプター |
| `invoice-share-connection-string` | ストレージ アカウントのキーを含む接続文字列 (Azure Files のときだけ) | ストレージ マウント |

`DbConnectionString` はレジストリ読み取りの例として置いているもので、デモには DB への接続処理も DB サーバーも含みません。

## アプリ設定

両方の Web アプリに次のアプリ設定を入れます。アプリはこれらを環境変数として読み、ダッシュボードの表示に使います。

| 名前 | Managed Instance 側 | 通常の App Service 側 |
| --- | --- | --- |
| `CONTOSO_HOSTING_KIND` | `managed-instance` | `standard` |
| `CONTOSO_HOSTING_LABEL` | `App Service Managed Instance (P1v4)` | `App Service (B1, マルチテナント)` |
| `CONTOSO_STORAGE_MOUNT_TYPE` | `AzureFiles` または `LocalStorage` | なし |
| `CONTOSO_COMPARE_URL` | 通常の App Service 側の URL | Managed Instance 側の URL |
| `UiLanguage` | `ja` または `en` | `ja` または `en` |
| `WEBSITE_TIME_ZONE` | `Tokyo Standard Time` | `Tokyo Standard Time` |

検証では `WEBSITE_TIME_ZONE` は Managed Instance の OS に反映されず、UTC のままでした。そのため Managed Instance では構成スクリプトが OS のタイム ゾーンを設定します。

## デプロイを 2 段階に分ける理由

構成スクリプトの blob が無い状態で Managed Instance プランを作ると、インスタンスの起動時にスクリプトを取得できません。そこで `deploy.ps1` はテンプレートのパラメーター `deployCompute` を切り替えて 2 回デプロイします。

```mermaid
sequenceDiagram
    participant PC as デプロイ端末
    participant ARM as Azure Resource Manager
    participant ST as ストレージ (Blob)
    participant MI as Managed Instance プラン
    PC->>ARM: 事前検証<br/>(az deployment sub validate)
    PC->>PC: build.ps1 で app.zip と<br/>install-scripts.zip を作る
    PC->>ARM: 1 段階目 (deployCompute=false)<br/>ID・ストレージ<br/>Key Vault・ネットワーク
    PC->>ST: install-<hash>.zip を<br/>アップロード
    PC->>ARM: 2 段階目 (deployCompute=true)<br/>プランと Web アプリ
    ARM->>MI: プランを作成
    MI->>ST: 構成スクリプトを<br/>取得して実行
    PC->>MI: az webapp deploy (app.zip)
```

blob 名には zip の内容から計算した SHA-256 ハッシュの先頭 12 文字を含めます。`Install.ps1` や `settings.json` を変えて再デプロイすると blob 名が変わり、プランの `installScripts` の設定が変わるため、インスタンスが再起動して新しいスクリプトが実行されます。
