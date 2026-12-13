# App Service Managed Instance で .NET Framework の Web Forms アプリをそのまま動かすデモ

日本語 | [English](README-en.md)

実験手順と実装の解説は、ドキュメント サイト (日本語) <https://tokawa-ms.github.io/appservice-managed-instance-demo/> にまとめています。英語版は [English documentation](https://tokawa-ms.github.io/appservice-managed-instance-demo/#/en/) を参照してください。サイトのソースは [`docs/`](docs/) にあります。

オンプレミスの Windows Server で動いている ASP.NET Web Forms (.NET Framework 4.8) の業務アプリを、コードを変えずに Azure App Service へ移すデモです。題材は請求書発行システムで、次のように OS 側の設定に依存しています。

- ファイル サーバーを Z: ドライブにマップし、請求書 PDF を保存する
- 発行元の社名や DB 接続文字列をレジストリ (HKLM) から読む
- PDF の作成に、MSI でインストールした他社製のコマンドライン ツールを使う
- 消費税の計算に、社内共通部品の COM コンポーネントを使う
- 基幹システムへの通知に、Windows の機能である MSMQ を使う

通常の App Service (Windows のコードベース配置) には、このデモが要求する OS 側の設定をそのまま持ち込めません。Managed Instance の構成スクリプト、レジストリ アダプター、ストレージ マウントで依存先を用意する構成です。外部 EXE の起動や PDF の生成そのものが通常の App Service で禁止されているわけではなく、この例の **MSI によるマシン単位の導入、HKLM の設定、COM 登録、任意のドライブ文字** が比較対象です。

デモでは同じアプリ パッケージを両方の環境に配置し、それぞれの環境で依存先を実際に呼び出した結果を 1 つの画面に並べて表示します。

2026-12-13 に East Asia の実環境で確認しました。動作した項目は、通常の App Service (B1) が 7 項目中 1 項目、Managed Instance (P1v4) が 7 項目すべてです。Managed Instance では、請求書発行の 5 つの手順もすべて成功しました。ただし、検証に使ったサブスクリプションでは Azure Policy によってストレージの共有キー アクセスが無効になるため、Z: には Azure Files ではなくローカルの一時ストレージを割り当てて確認しています。Azure Files のマウントは実機では未確認です。確認範囲は「[動作確認の状況](#動作確認の状況)」を参照してください。デモの流れを収めた動画の作り方は「[デモ動画](#デモ動画)」にあります。

## 画面

### 移行ダッシュボード (`/Default.aspx`)

両環境に接続できる場合は、左が通常の App Service、右が Managed Instance です。ページを開くたびに、業務コードと同じクラスを呼び出して結果を表示します。比較先未設定なら自環境だけ、接続できない場合は「未確認」と表示し、依存先の失敗とは区別します。

![移行ダッシュボード](docs/images/dashboard.png)

画像は 2026-12-13 に East Asia の実環境で、Managed Instance 側の URL を開いて取得したものです。左が通常の App Service (B1)、右が Managed Instance (P1v4) の実測結果で、どちらにも同じ app.zip を配置しています。

各行は「オンプレミスでの前提」と「移行先で使う機能」の組み合わせです。実環境では例外の型・メッセージ・HRESULT、COM の計算結果、CLI の出力、レジストリ値 (秘密値はマスク)、構成スクリプトのログを表示します。CLI はバージョンの取得だけでなく診断用 PDF を生成し、ライセンス不備も検出します。診断用 PDF は削除され、請求書の発行やキューへの通知は行いません。

![Z ドライブの比較表示](docs/images/drive-comparison.png)

この環境では Z: にローカルの一時ストレージ (`LocalStorage`) を割り当てているため、右側には一時ストレージであることと、構成上のマウント種別を表示しています。

### 請求書発行 (`/Invoices.aspx`)

入力した請求内容から適格請求書の PDF を作り、Z: ドライブに保存して MSMQ に通知します。右側の「処理の流れ」に、5 つの手順それぞれの成否と、その手順が依存している Managed Instance の機能を表示します。通常の App Service では手順 1 (レジストリの読み込み) で止まります。発行済み一覧 (Z: ドライブ) と MSMQ の送信履歴の欄にも、それぞれの依存先で出た例外を表示します。

![請求書発行](docs/images/invoices.png)

画像は、Managed Instance で発行ボタンを押したあとの画面です。5 つの手順がすべて成功し、発行済み一覧 (Z:) と MSMQ の送信履歴に反映されています。通常の App Service では、手順 1 で「レジストリ キー HKLM\SOFTWARE\Contoso\InvoiceSystem が存在しません。」と表示して止まります。

### 作成される PDF

PDF は架空の他社製ツール `frwcli.exe` が作ります。下の画像は、Managed Instance で発行した PDF です。発行元の社名と登録番号は、Key Vault の値をレジストリ アダプターが HKLM に書き込んだものです。フッターには CLI のバージョン、ホスト名、ライセンスのマスク表示が入ります。

![請求書 PDF](docs/images/invoice-pdf.png)

## オンプレミスの前提と Managed Instance の機能

| オンプレミスでの前提 | アプリでの使い方 | 通常の App Service | Managed Instance で使う機能 |
| --- | --- | --- | --- |
| ドライブ文字 (Z:) | `Web.config` に固定で書かれた `Z:\Invoices` に PDF を保存 | ドライブ文字を割り当てられない | ストレージ マウント (Azure Files を Z: に割り当て。接続文字列は Key Vault) |
| レジストリ | `HKLM\SOFTWARE\Contoso\InvoiceSystem` から社名・登録番号・DB 接続文字列を読む | HKLM にキーを作れない | レジストリ アダプター (Key Vault のシークレットを HKLM の値として書き込む) |
| 他社製ツール (MSI) | `C:\Program Files\Fabrikam\ReportWriter\frwcli.exe` で PDF を作成。ライセンス キーは HKLM | MSI をインストールできない | 構成スクリプト (`msiexec /qn`)。ライセンス キーはレジストリ アダプター |
| COM コンポーネント | ProgID `ContosoLegacy.TaxCalculator` を遅延バインディングで呼ぶ | COM を登録できない | 構成スクリプト (`RegAsm /codebase`) |
| Windows の機能 | MSMQ のプライベート キュー `.\private$\contoso-invoice-events` に送信 | Windows の機能を有効にできない | 構成スクリプト (`Install-WindowsFeature MSMQ-Server`) |
| サーバー構築手順書 | 手作業で MSI 導入や COM 登録を行っていた | ― | 構成スクリプトがインスタンスの起動のたびに同じ構成を作る |

Blob Storage と Key Vault にはプランのユーザー割り当てマネージド ID でアクセスします。Azure Files のマウント用アカウントキーは Key Vault に格納します。Bastion を有効にすると、インスタンスに RDP で入って Z: ドライブやレジストリを確認できます。

`DbConnectionString` はレジストリ読み取りの例示用で、DB 接続処理や DB サーバーは含みません。MSMQ もインスタンス内の通知デモです。実運用のメッセージ配送、冪等性、再起動時の保持、複数インスタンス間の共有を保証する構成ではありません。

## 構成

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

既定では依存先を閉域化します。ストレージと Key Vault のパブリック アクセスを無効にし、Managed Instance プランの VNet 統合とプライベート エンドポイントで接続する設定です。実環境では、この経路で構成スクリプトの zip の取得と、レジストリ アダプターによる Key Vault の値の取得が成功しました。Web アプリの受信側は公開のままなので、検証データだけを使い、デモ時はアクセス制限や App Service Authentication を設定してください。

```mermaid
flowchart LR
    subgraph VNet["VNet 10.40.0.0/16"]
        A["snet-appservice<br/>Managed Instance の VNet 統合"]
        P["snet-private-endpoints<br/>blob / file / vault"]
        D["snet-deploy<br/>アップロード用コンテナー (一時)"]
    end
    A --> P
    D --> P
```

閉域構成ではデプロイ端末からストレージに直接アップロードできないため、`deploy.ps1` は VNet 内で Azure Container Instances のコンテナーを一時的に起動し、そこから構成スクリプトの zip を blob にアップロードします。アップロードが終わるとコンテナーは削除します。

## リポジトリの構成

```
build.ps1 / deploy.ps1 / destroy.ps1   ビルド、デプロイ、削除
ContosoInvoice.sln
install/
  Install.ps1                          Managed Instance の構成スクリプト
  settings.json                        構成スクリプトが書き込む非機密のレジストリ値
  settings.en.json                     英語版の settings.json (build.ps1 -Language en で使う)
infra/
  main.bicep                           サブスクリプション スコープ (リソース グループを作成)
  resources.bicep                      リソース一式
  upload-install-script.bicep          閉域構成で使うアップロード用コンテナー
src/
  ContosoInvoice.Web/                  移行対象の Web Forms アプリ (.NET Framework 4.8)
    Legacy/                            業務ロジック (レジストリ、COM、CLI、Z:、MSMQ を使う部分)
    Diagnostics/                       ダッシュボード用の環境チェック
    api/checks.ashx                    環境チェックの結果を JSON で返す
  ContosoLegacy.TaxCalculator/         社内共通部品という想定の COM コンポーネント
  Fabrikam.ReportWriter/               他社製ツールという想定の PDF 作成 CLI (frwcli.exe)
  Fabrikam.ReportWriter.Installer/     frwcli.exe の MSI (WiX)
tests/
  ContosoInvoice.Tests/                単体テスト (xUnit)
  ui/                                  画面のスクリーンショット取得スクリプトとサンプル データ
docs/                                  ドキュメント サイト (docsify。日本語と英語 /en/)
artifacts/video/
  読み上げ原稿.md                      動画の読み上げ原稿
  edit/                                動画の収録・合成スクリプト
```

Contoso、Fabrikam は架空の会社です。`frwcli.exe` と COM コンポーネントは、このデモのために作ったもので、実在の製品ではありません。

## 必要なもの

- Windows と Visual Studio 2022 以降 (「ASP.NET と Web 開発」ワークロード、.NET Framework 4.8 ターゲット パック)。Web Forms プロジェクトの発行に MSBuild を使います
- .NET SDK 8 以降 (COM、CLI、MSI、テストのビルド)
- Azure CLI と Bicep (`az bicep install`)
- Managed Instance を使える Azure サブスクリプションと Pv4 / Pmv4 のクォータ。リージョンは [公式の対応一覧](https://learn.microsoft.com/azure/app-service/overview-managed-instance#current-limitations) を確認してください。2026-12-13 に参照した一覧は East Asia、West Central US、North Europe、East US、Australia East、Central India、South India です。Pv4 が作れるリージョンと MI が使えるリージョンは同一ではありません

## ビルド

```powershell
.\build.ps1
```

`artifacts` フォルダーに次のファイルができます。

| ファイル | 内容 |
| --- | --- |
| `app.zip` | Web アプリの発行結果。両方の App Service に配置する |
| `install-scripts.zip` | 構成スクリプト一式。ルートに `Install.ps1`、`settings.json`、`Fabrikam.ReportWriter.msi`、`ContosoLegacy.TaxCalculator.dll` |

`.\build.ps1 -Language en` とすると、`install/settings.en.json` (英語の住所・振込先) を `settings.json` として `install-scripts.zip` に入れます。

## デプロイ

```powershell
az login
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia -PreflightOnly
.\deploy.ps1 -EnvironmentName contoso-mi-demo -Location eastasia
```

リソース グループ `rg-<EnvironmentName>` に一式を作り、最後に 2 つの URL を表示します。Managed Instance プランの作成と、構成スクリプトでの MSMQ の有効化に時間がかかるため、全体で数十分かかることがあります。

主なオプションは次のとおりです。

| オプション | 説明 |
| --- | --- |
| `-Location` | 既定は `eastasia`。確認済みの MI 対応一覧にないリージョンは作成前に停止します。対応が追加された場合はスクリプトの一覧も更新してください |
| `-PreflightOnly` | Azure の事前検証のみ。ビルド、リソース作成、アップロードは行いません。事前検証の成功は MI 実機の起動やアダプターの成功を保証しません |
| `-PublicNetworking` | 閉域構成をやめ、ストレージと Key Vault をパブリック エンドポイントで使う。Azure Policy でパブリック アクセスが無効にされるサブスクリプションでは使えません |
| `-InvoiceMountType` | 既定は `AzureFiles` (永続共有)。一時保存だけのデモを選ぶ場合は `LocalStorage` を明示します。自動的な切り替えはしません |
| `-EnableBastion` | Azure Bastion を作り、インスタンスへの RDP を許可する |
| `-NoComparison` | 比較用の通常の App Service を作らない |
| `-Language` | 既定は `ja`。`en` を指定すると、画面と請求書 PDF を英語で表示します。`build.ps1 -Language en` でビルドし、両方の Web アプリのアプリ設定 `UiLanguage` を `en` にします。発行元名は `-IssuerName` を省略すると `Contoso Trading Co., Ltd.` になります |

デプロイは 2 段階に分けています。構成スクリプトの blob が無い状態でプランを作るとインスタンスの起動時にスクリプトを取得できないため、先にストレージと Key Vault を作り、zip をアップロードしてからプランを作ります。blob 名には zip の内容のハッシュを含めているので、`Install.ps1` を変えて再デプロイするとプランの設定が変わり、インスタンスが再起動して新しいスクリプトが実行されます。

OS のタイム ゾーンは構成スクリプトが設定します (`install/settings.json` の `timeZone`。既定は `Tokyo Standard Time`)。この検証では、アプリ設定の `WEBSITE_TIME_ZONE` は Managed Instance の OS に反映されず、UTC のままでした。

### Azure Files を使えない場合

Azure Files のマウントは Key Vault 内のアカウントキー入り接続文字列を使います。Policy が共有キーの設定を変更した場合、スクリプトは組織のアカウントキー利用方針を確認するため停止します。この設定だけで SMB マウントの可否を断定したり、永続共有を一時ストレージに置き換えたりはしません。

ドライブ文字への書き込みだけを見せる場合は `-InvoiceMountType LocalStorage` を明示できます。これは 2 GB の一時ストレージで、インスタンス間では共有されず、再起動で消えます。ダッシュボードの構成図と実行結果にも一時ストレージと表示します。共有・永続化の成功例としては扱わないでください。

### デプロイが失敗する場合

| 表示されるエラー | 原因と対処 |
| --- | --- |
| 事前検証で `InternalSubscriptionIsOverQuotaForSku` | MI 対応リージョン内で配置先を変更するか、クォータの引き上げを申請してください。`az quota` の値に余裕があってもこの検証で止まることがあります |
| `Requested features are not allowed for subscription` / `59910` | リージョン、SKU、サブスクリプションの利用条件を確認してください。このメッセージだけでは原因を特定できません。`artifacts\deployment-failure.json` に詳細を保存します。作成済みリソースは `destroy.ps1` で削除できます |
| リソース グループを削除した直後に、同じ名前で別のリージョンへデプロイして `ResourceNotFound` | 削除の反映を待つか、`-EnvironmentName` を変えてください |
| デプロイ後もサイトが 504 を返し続け、Log Analytics に構成スクリプトのログが出ない | 初回作成時に、インスタンスの構成が始まらないことがありました。Azure portal でプランの [インスタンス] からインスタンスを再起動してください。新しいインスタンスで構成が実行されます。CLI での手順は下記を参照してください |

504 が続く場合に CLI でインスタンスを再起動する手順です。

```powershell
$plan = az appservice plan show -g rg-<EnvironmentName> -n asp-<EnvironmentName>-mi --query id -o tsv
az rest --method get --url "https://management.azure.com$plan/instances?api-version=2025-03-01" --query "instances[].instanceName" -o tsv
az rest --method post --url "https://management.azure.com$plan/workers/<instanceName>/reboot?api-version=2025-03-01"
```

## デモの進め方

1. デプロイ後に Managed Instance 側の URL を開きます。上部のカードで実測の成否、取得日時、ホスト名を確認します。2026-12-13 の実環境では、通常プランが 1/7、MI が 7/7 でした。比較先が未確認の場合は接続設定から確認します。
2. 「Managed Instance がオンプレミスの前提を満たすしくみ」の図で、Azure のリソース、プランの設定、インスタンス内にできるものの対応を説明します。
3. 「移行の障壁」の各行を上から順に見せます。左側には通常の App Service で実際に出た例外 (Z: ドライブの `DirectoryNotFoundException`、COM の `CO_E_CLASSSTRING`、MSMQ の `Message Queuing has not been installed` など) が、右側には同じ処理が成功した根拠が並びます。
4. 通常の App Service 側の「請求書発行」で請求書を発行し、手順 1 で止まることを見せます。
5. Managed Instance 側で同じ内容を発行し、5 手順の成功、PDF のダウンロード、Z: の発行済み一覧と MSMQ の送信履歴への反映を確認します。PDF の内容と発行元、金額も照合します。
6. (任意) 発行元名を変えてプランのインスタンスを再起動します。既定の閉域構成では Key Vault に端末から直接書き込めないため、`deploy.ps1 -SkipBuild -IssuerName "<新しい社名>"` で再デプロイして Key Vault のシークレット `invoice-issuer-name` を更新します (手順はドキュメントの「[実験手順](https://tokawa-ms.github.io/appservice-managed-instance-demo/#/walkthrough)」を参照)。次に発行した PDF の発行元名が変わり、レジストリの値が Key Vault から配られていることが分かります。
7. (任意) `-EnableBastion` でデプロイした場合は、インスタンスに RDP で入り、Z: ドライブ、レジストリ、`C:\ContosoSetup\install.log` を直接見せます。

構成スクリプトの実行結果は `C:\ContosoSetup\setup-status.json` と `install.log` に記録します。いずれかの手順が失敗すると終了コード 1 になり、プラットフォームにも失敗を通知します。構成スクリプトの出力は Log Analytics ワークスペース `log-<EnvironmentName>` の `AppServiceConsoleLogs` に、アダプターとマウントのイベントは `AppServicePlatformLogs` に届きます。Web アプリが起動しない場合は、これらのログまたは Bastion から確認してください。

```kusto
AppServiceConsoleLogs
| where ResultDescription has "Install.ps1"
| project TimeGenerated, ResultDescription
| order by TimeGenerated desc
```

共有ホストで MSI・COM 登録・Windows 機能追加を試すのではなく、MI インスタンスや使い捨ての検証 VM で実行します。

## ローカルでの確認

単体テストは次のコマンドで実行します。PDF の構造の検証と、目視確認用のサンプル PDF (`tests/ContosoInvoice.Tests/bin/Release/net48/sample-invoice.pdf`) の出力も行います。

```powershell
dotnet test .\tests\ContosoInvoice.Tests -c Release
```

発行結果を IIS Express で動かすこともできます。開発端末には Z: ドライブも COM 登録も無いため、ダッシュボードは通常の App Service と同じように失敗を表示します。

```powershell
& "C:\Program Files\IIS Express\iisexpress.exe" /path:$PWD\artifacts\publish\web /port:8088
```

`tests\ui\capture.py` は画面取得用です。`--fixtures` は Playwright の通信差し替えによるレイアウト確認で、アプリにはサンプルを返すモードや成功へのフォールバックはありません。`standard.json` は過去の通常プランの例外を基にした表示用データ、`managed-instance.json` は成功を想定した架空データです。UI テストの実測ケースは、OS 依存先をセットアップしていないローカル環境を前提とします。`--fixtures` を付けずに Azure の Managed Instance 側の URL を指定すると、README の画像と同じ実測の画面を取得します (請求書を 1 件発行します)。

```powershell
pip install playwright
$env:PYTHONIOENCODING = 'utf-8'
python .\tests\ui\test_dashboard.py
python .\tests\ui\capture.py --base http://localhost:8088 --fixtures --out artifacts\screenshots
```

## 動作確認の状況

| 対象 | 確認した内容 |
| --- | --- |
| ビルドと単体テスト | `build.ps1` で Web Forms、COM、CLI、MSI と配布 zip を作成。43 件成功。レジストリの型・欠落検出、CLI のプロセス起動と終了コード、PDF 構造、ファイル保存を含む |
| 開発端末 (IIS Express) | 実測は 1/7。未構成の Z:・HKLM・MSI・COM・MSMQ に対して失敗を表示。Web Forms の実際のポストバックで手順 1 の失敗を表示 |
| UI | 実測、表示用データ、接続不能の区別、一時ストレージの表示、比較レイアウトを Playwright で確認 |
| Azure 事前検証 | East Asia で Provider レベルの what-if が成功 (37 リソースの作成予定、削除なし)。`deploy.ps1 -PreflightOnly` も成功。リソース作成は行っていない |
| 前回の Azure 作成 | 西日本で MI プラン作成が `BadRequest` / `59910` となったことを Activity Log で確認。西日本は参照時点の公式 MI 対応一覧になく、サブスクリプション全体が非対応と断定はできない。前回のリソースグループは削除済み |
| Azure 実環境 (East Asia、2026-12-13) | MI (P1v4) が 7/7、通常の App Service (B1) が 1/7。日本語・英語の両 UI を確認。MI で請求書発行の 5 手順が成功し、PDF の内容、Z: の発行済み一覧、MSMQ の送信履歴を確認。構成スクリプトは全ステップ成功 (日本語 UI の 1.1.2 が約 42 秒、英語 UI で再デプロイした 1.2.0 が約 44 秒。大半は MSMQ の有効化)。5 つのレジストリ アダプターと、プライベート エンドポイント経由の Blob・Key Vault 接続も成功 |
| Z: のストレージ マウント | 実環境では `LocalStorage` で確認。検証に使ったサブスクリプションでは Azure Policy によってストレージの共有キー アクセスが無効になるため、既定の Azure Files のマウントは未確認 |

Managed Instance の設定 (`infra/resources.bicep` の `installScripts`、`registryAdapters`、`storageMounts`) は、Microsoft Learn のドキュメントと公式のクイックスタート サンプルに合わせて書いています。

アプリ側の実処理は `src\ContosoInvoice.Web\Legacy\LegacySettings.cs` (HKLM)、`ReportWriterCli.cs` (Process.Start)、`InvoiceShare.cs` (Z: の File.Copy / File.WriteAllText) にあります。`InvoiceService.cs` がこれらを順に呼び出します。MI のプラン設定は `infra\resources.bicep` の `isCustomMode: true` に続く ID、構成スクリプト、5 つのレジストリ アダプター、Z: のストレージ マウントです。[Azure の検証記録](docs/azure-validation.json) には、確認できた失敗、事前検証の範囲、実環境での確認結果を残しています。

## デモ動画

デモの流れを約 3 分 25 秒にまとめた日本語版と英語版の動画を、下記のスクリプトで作れます。どちらも実環境の画面とコードを使い、字幕と注目箇所の拡大表示を入れます。動画ファイル (mp4) とナレーションの音声はサイズが大きく、ナレーションは個人の音声 (パーソナル音声) で合成しているため、リポジトリには含めていません。読み上げ原稿は日本語版 [`artifacts/video/読み上げ原稿.md`](artifacts/video/読み上げ原稿.md)、英語版 [`artifacts/video/narration-script-en.md`](artifacts/video/narration-script-en.md) にあります。

作り直す場合は、言語をアプリ設定と収録スクリプトで合わせてください。英語版は、コード例にある `deploy.ps1` の行で英語 UI を配置してから収録します。Python (Playwright と Chromium、Pillow、NumPy)、ffmpeg、Windows PowerShell 5.1 (PDF の画像化に使用)、BIZ UD ゴシックが必要です。収録では Managed Instance で請求書を 1 件発行します。

```powershell
$env:PYTHONIOENCODING = 'utf-8'
# 日本語版 (省略時の既定)
python .\artifacts\video\edit\record_scenes.py --mi https://<MI のアプリ>.azurewebsites.net --std https://<通常のアプリ>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --stills
python .\artifacts\video\edit\build_demo_video.py

# 英語版 (アプリの UiLanguage=en が必要)
# .\deploy.ps1 -EnvironmentName <環境名> -Location eastasia -InvoiceMountType LocalStorage -Language en
python .\artifacts\video\edit\record_scenes.py --lang en --mi https://<MI のアプリ>.azurewebsites.net --std https://<通常のアプリ>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --lang en --stills
python .\artifacts\video\edit\build_demo_video.py --lang en

# 音声を付け直す場合は、Speech の endpoint / resource ID と個人用 speaker profile ID を環境変数に設定
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_ja.json
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_en.json
```

`--stills` は、拡大表示ごとの静止画を日本語版は `artifacts/video/work/stills`、英語版は `artifacts/video/work/stills_en` に出力します。字幕と画面の重なりや切れを確認してから、本編をレンダリングします。ナレーションを合成するには `SPEECH_ENDPOINT`、`SPEECH_RESOURCE_ID`、`SPEECH_SPEAKER_PROFILE_ID` を設定してください。個人用 speaker profile ID はリポジトリに保存しないでください。

## 費用と削除

費用の大半は Managed Instance プラン (P1v4) です。ほかに比較用の B1 プラン、プライベート エンドポイント、ストレージ、Key Vault の料金がかかります。使い終わったら削除してください。

```powershell
.\destroy.ps1 -EnvironmentName contoso-mi-demo
```

リソース グループを削除したあと、Key Vault を消去 (purge) します。Key Vault は論理的な削除を無効にできないため、消去しないと同じ名前で作り直せません。

誤削除を避けるため、`destroy.ps1` はデモの識別タグを持たないリソースグループを削除しません。削除処理のテストは Azure CLI を差し替えて実行でき、実リソースを変更しません: `.\tests\scripts\Destroy.Tests.ps1`。

## 補足

- このリポジトリは個人が作成した検証用のサンプルです。Microsoft の公式なガイダンスではなく、Microsoft のサポート対象でもありません。
- 構成スクリプトは管理者権限でインスタンス起動時に実行され、再実行できるよう既存の導入状態を確認します。失敗はログと非ゼロ終了コードに残します。OS の更新はプラットフォームが管理しますが、独自に導入した CLI・COM 等の保守は利用者の責任です。
- レジストリ アダプター、ストレージ マウント、構成スクリプトを追加・変更すると、プランのインスタンスが再起動します。
- 秘密値の配布元は Key Vault です。レジストリ アダプターによる配布後はインスタンスの HKLM にも値が存在し、アプリはそれを読みます。デモ用ライセンスは架空の値です。実在の資格情報は使わないでください。
- PDF のフォントは埋め込んでいません (平成角ゴシックを指定)。表示には閲覧する環境の日本語フォントを使います。
- MSI は WiX Toolset v5 でビルドします。v6 以降は Open Source Maintenance Fee の対象になるため、v5 に固定しています。
- 参考: [Managed Instance on Azure App Service の概要](https://learn.microsoft.com/azure/app-service/overview-managed-instance)、[Managed Instance の構成](https://learn.microsoft.com/azure/app-service/configure-managed-instance)

## ライセンス

[MIT License](LICENSE) で公開しています。
