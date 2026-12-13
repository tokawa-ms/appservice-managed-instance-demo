# アプリの実装

このページでは、移行対象の Web アプリが OS のどこに依存しているかと、その依存を確かめるダッシュボードのしくみを説明します。Azure 側の設定は [Managed Instance の設定](managed-instance.md) で扱います。

## プロジェクト構成

| プロジェクト | 種類 | 役割 |
| --- | --- | --- |
| `src/ContosoInvoice.Web` | ASP.NET Web Forms (.NET Framework 4.8) | 移行対象の請求書発行システム。両方の App Service に同じものを配置する |
| `src/ContosoLegacy.TaxCalculator` | クラス ライブラリ (net48、COM 公開) | 社内共通部品という想定の消費税計算 COM コンポーネント |
| `src/Fabrikam.ReportWriter` | コンソール アプリ (net48) | 他社製ツールという想定の PDF 作成 CLI `frwcli.exe` |
| `src/Fabrikam.ReportWriter.Installer` | WiX v5 | `frwcli.exe` の MSI |
| `tests/ContosoInvoice.Tests` | xUnit (net48) | 単体テスト |
| `tests/ui` | Python + Playwright | 画面のテストとスクリーンショットの取得 |

Web アプリのコードは次のように分かれています。

```
src/ContosoInvoice.Web/
  Legacy/          業務ロジック。レジストリ、COM、CLI、Z:、MSMQ を使う
  Diagnostics/     ダッシュボード用の環境チェック
  api/checks.ashx  環境チェックの結果を JSON で返す
  Default.aspx     移行ダッシュボード
  Invoices.aspx    請求書発行
  Download.ashx    Z: に保存した PDF を返す
  Scripts/dashboard.js   ダッシュボードの描画と比較先の取得
  UiText.cs        表示言語の切り替え
```

## 業務コードが OS に依存する箇所

`Legacy/` のクラスは、オンプレミス時代のコードという想定で書いています。Azure 向けの分岐や、依存先が無いときの代替処理はありません。依存先が無ければ OS や .NET の例外がそのまま上がります。

### レジストリ (`LegacySettings.cs`)

発行元の社名、登録番号、住所、DB 接続文字列などを `HKLM\SOFTWARE\Contoso\InvoiceSystem` から読みます。キーのパスは `Web.config` の `Invoice:RegistryKey` です。

```csharp
// 抜粋 (英語表示の分岐は省略)
using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
using (var key = hklm.OpenSubKey(KeyPath))
{
    if (key == null)
    {
        throw new LegacyDependencyException("レジストリ キー " + DisplayPath + " が存在しません。");
    }

    return ReadSettings(key);
}
```

`IssuerName`、`IssuerRegistrationNo`、`DbConnectionString` は必須の文字列、`MaxLinesPerInvoice` は正の REG_DWORD でなければ例外にします。値の型まで確かめているため、レジストリ アダプターで `DWORD` を指定し忘れると、Managed Instance でもこの段階で失敗します。

ダッシュボードに値を表示するときは、名前に `ConnectionString`、`Password`、`Secret`、`LicenseKey` を含む値をマスクします。表示するのは `●●●●●●●●` と文字数だけで、値が 12 文字を超える場合に限り末尾 4 文字も表示します。

### COM コンポーネント (`TaxEngine.cs`)

消費税は、社内共通部品の COM コンポーネント `ContosoLegacy.TaxCalculator` を ProgID から遅延バインディングで呼んで計算します。VBScript や ASP の時代から変わっていない呼び出し方という想定です。

```csharp
// throwOnError: true で、未登録時は OS からの COMException (CO_E_CLASSSTRING など) をそのまま返す
var type = Type.GetTypeFromProgID(ProgId, true);
_instance = Activator.CreateInstance(type);
```

通常の App Service では ProgID が登録されていないため、`COMException` (`CO_E_CLASSSTRING`、0x800401F3) になります。

### 他社製 CLI (`ReportWriterCli.cs`)

PDF は他社製の `frwcli.exe` を `Process.Start` で起動して作ります。ベンダーの決まりとして、インストール先は MSI が作るレジストリ `HKLM\SOFTWARE\Fabrikam\ReportWriter` の `InstallDir` から探します。

1. `HKLM\SOFTWARE\Fabrikam\ReportWriter` を開き、`InstallDir` から `frwcli.exe` のパスを決める
2. 帳票データを JSON にして一時フォルダーに書く
3. `frwcli render --template invoice-jp --input <json> --output <pdf>` を実行する (英語表示のときは `invoice-en`)
4. 30 秒以内に終わらなければプロセスを終了して `TimeoutException`、終了コードが 0 以外なら `ExternalToolException` にする

標準出力と標準エラーは UTF-8 で受け取り、画面の「処理の流れ」に表示します。

### Z: ドライブ (`InvoiceShare.cs`)

保存先は `Web.config` の `Invoice:ShareRoot` に `Z:\Invoices` と固定で書かれています。発行した PDF は `Z:\Invoices\<yyyy-MM>\INV-xxxx.pdf` に `File.Copy` で置き、同じ名前の `.json` に発行記録を書きます。発行済み一覧は、この `.json` を新しい月から最大 3 か月分読んで作ります。

ダッシュボードのチェックでは、`Z:\_heartbeat\<コンピューター名>.txt` に書き込んで読み戻します。共有を使っているインスタンスの一覧は、このフォルダーにあるファイル名から作ります。Azure Files なら複数のインスタンスのファイルが並び、一時ストレージなら自分のファイルだけになります。

`Download.ashx` は年月 (`^\d{4}-\d{2}$`) とファイル名 (`^INV-\d{6}-\d{6}[0-9A-Z]{2}\.pdf$`) の書式を検証してから PDF を返します。任意のパスを読ませないための制限です。

### MSMQ (`InvoiceEventQueue.cs`)

発行の通知は、MSMQ のプライベート キュー `.\private$\contoso-invoice-events` に JSON のメッセージとして送ります。ラベルは請求書番号で、`Recoverable = true` を付けています。キューのパスは `Web.config` の `Invoice:QueuePath` です。

MSMQ が入っていない通常の App Service では、ダッシュボードのチェックで呼ぶ `MessageQueue.Exists` が `InvalidOperationException` (Message Queuing has not been installed on this computer.) になりました。

このキューはインスタンス内で完結する通知のデモです。実運用のメッセージ配送、冪等性、再起動時の保持、複数インスタンス間の共有を保証する構成ではありません。

### 請求書発行の処理順 (`InvoiceService.cs`)

`InvoiceService.Issue` は 5 つの手順を順に実行し、途中で失敗したらそこで止めます。止まった手順には例外の型とメッセージを記録し、残りの手順は「スキップ」にします。

| 順番 | 手順 | 依存先 | Managed Instance で使う機能 |
| --- | --- | --- | --- |
| 1 | 発行元情報をレジストリから読み込む | `HKLM\SOFTWARE\Contoso\InvoiceSystem` | レジストリ アダプター + Key Vault |
| 2 | 消費税を COM コンポーネントで計算する | `ContosoLegacy.TaxCalculator` | 構成スクリプト (regasm で COM 登録) |
| 3 | 他社製ツールで PDF を作成する | `frwcli.exe` | 構成スクリプト (MSI をサイレント インストール) |
| 4 | Z: ドライブに保存する | `Z:\Invoices` | ストレージ マウント |
| 5 | MSMQ で基幹システムへ通知する | `.\private$\contoso-invoice-events` | 構成スクリプト (Windows 機能 MSMQ) |

消費税は税率ごとに税抜合計額をまとめてから COM の `CalcTax` を 1 回ずつ呼びます。適格請求書の要件に合わせ、端数処理は 1 枚の請求書につき税率ごとに 1 回 (切り捨て) です。請求書番号は `INV-yyMMdd-HHmmss` にランダムな英数字 2 文字を付けた形式です。

## 疑似レガシー部品

COM コンポーネント、CLI、MSI は、実在の製品の代わりにこのデモのために作ったものです。Managed Instance の構成スクリプトで導入する対象として、実際の製品と同じ導入方法と同じ失敗のしかたをするように作っています。

### `ContosoLegacy.TaxCalculator` (COM)

デュアル インターフェイス `ITaxCalculator` を公開するクラスで、ProgID は `ContosoLegacy.TaxCalculator`、CLSID は `{6363C498-7354-41A0-9FC5-F65501E73BBE}` です。`Version`、`GetRatePercent(rateCategory)`、`CalcTax(taxableAmount, rateCategory)` の 3 つのメンバーを持ち、税率区分は 1 が標準税率 10%、2 が軽減税率 8% です。登録は `RegAsm.exe /codebase` で行います。

### `frwcli.exe` (Fabrikam ReportWriter CLI)

外部ライブラリを使わずに PDF を組み立てるコンソール アプリです。日本語は埋め込みなしの CID フォント (平成角ゴシック、Adobe-Japan1) で出力し、表示側の環境のフォントで描画させます。請求書番号の Code 39 バーコードも描きます。

| コマンド | 動作 |
| --- | --- |
| `frwcli --version` | 製品名、バージョン、実行環境、ライセンス キーのマスク表示 |
| `frwcli render --input <json> --output <pdf> [--template invoice-jp\|invoice-en]` | 請求書 PDF を作る |

ライセンス キーは `HKLM\SOFTWARE\Fabrikam\ReportWriter\LicenseKey` (REG_SZ) から読み、`FRW-XXXX-XXXX-XXXX-XXXX` の形式でなければ PDF を作りません。終了コードは 0 が成功、2 が使い方の誤り、3 がライセンス、4 が入力、5 が出力のエラーです。PDF のフッターには CLI のバージョン、テンプレート、ホスト名、ライセンスのマスク表示、生成日時が入ります。

### `Fabrikam.ReportWriter.msi`

WiX Toolset v5 で作るマシン単位 (`Scope="perMachine"`) の MSI です。`C:\Program Files\Fabrikam\ReportWriter` に `frwcli.exe` を配置し、`HKLM\SOFTWARE\Fabrikam\ReportWriter` に `InstallDir`、`Version`、`Edition` を書き込みます。ライセンス キーは MSI では入れず、レジストリ アダプターが同じキーに書き込みます。WiX v6 以降は Open Source Maintenance Fee の対象になるため、v5 に固定しています。

## 移行ダッシュボード

### 7 項目の環境チェック

`Diagnostics/EnvironmentChecks.cs` の `RunAll()` が、次の 7 項目を順に実行します。各チェックは業務コードと同じクラスを呼び、例外が出なければ「動作する」、例外が出たら「動作しない」と判定します。結果には例外の型、メッセージ、HRESULT と、成功時の根拠 (COM の計算結果、CLI の出力、レジストリ値など) が入ります。

| ID | オンプレミスでの前提 | チェックの内容 |
| --- | --- | --- |
| `webforms` | ASP.NET Web Forms アプリ本体 | .NET Framework のバージョン、ワーカー プロセス、IIS パイプライン、実行 ID、タイム ゾーンを取得する |
| `drive` | ドライブ文字・ファイル共有 | `Z:\_heartbeat` への書き込みと読み戻し、ドライブの種類と容量、保存済みの請求書の一覧 |
| `registry` | レジストリを使う構成 | `HKLM\SOFTWARE\Contoso\InvoiceSystem` の値を列挙し、業務コードと同じ `LegacySettings.Load()` を実行する |
| `tool` | 他社製コマンドライン ツール (MSI) | インストール情報と MSI の登録を確認し、`frwcli --version` と診断用 PDF の生成を実行する |
| `com` | COM コンポーネント | HKCR の登録情報を読み、COM オブジェクトを作って `CalcTax` を呼ぶ |
| `msmq` | Windows の機能 (MSMQ) | MSMQ サービスの状態を確認し、キューのメッセージを覗く (Peek) |
| `setup` | サーバー構築手順書 | `C:\ContosoSetup\setup-status.json` と `install.log` を読み、構成スクリプトの各手順の結果を表示する |

診断用 PDF は一時フォルダーに作ってすぐに削除します。チェックの中で請求書の発行やキューへの送信は行いません。

### 2 つの環境の結果を並べるしくみ

`api/checks.ashx` は `RunAll()` の結果を JSON で返します。比較相手のダッシュボードからブラウザーで直接取得できるように、読み取り専用のこのエンドポイントだけ `Access-Control-Allow-Origin: *` を返します。

`Scripts/dashboard.js` は、自分自身の `/api/checks.ashx` と比較先の `/api/checks.ashx` を `Promise.all` で並行して取得します。比較先の URL は、URL のクエリ `?compare=` があればそれを、無ければアプリ設定 `CONTOSO_COMPARE_URL` (`Default.aspx` が `data-compare` 属性に出力) を使い、`http://` か `https://` で始まるものだけを受け付けます。比較先から結果を取得できない場合 (45 秒のタイムアウト、HTTP エラー、通信の失敗) は「未確認」と表示し、依存先の失敗とは区別します。比較先が未設定なら、自分の環境だけを表示します。

UI テスト用の表示データ (`tests/ui/fixtures`) を差し込んだ場合は、`IsFixture` フラグにより「サンプル」と明示し、実測の結果と取り違えないようにしています。アプリ自体には、サンプルを返すモードや成功に見せかける代替処理はありません。

## 表示言語

画面と請求書 PDF は日本語と英語に対応しています。アプリ設定 (または `Web.config`) の `UiLanguage` が `en` のときだけ英語で表示し、それ以外は日本語です。

- 画面の文言は `UiText.T("日本語", "English")` で切り替えます。
- 英語表示のときは `UiText.ApplyCulture()` でスレッドのカルチャを `en-US` にし、.NET の例外メッセージも英語にします。
- `frwcli` のテンプレートは `invoice-jp` と `invoice-en` を切り替えます。
- 住所と振込先は構成スクリプトがレジストリに書き込むため、`build.ps1 -Language en` で `install/settings.en.json` を `settings.json` として zip に入れます。
- 発行元名は Key Vault の値です。`deploy.ps1 -Language en` で `-IssuerName` を省略すると `Contoso Trading Co., Ltd.` になります。
