# 準備とビルド

## 必要なもの

| 用途 | ツール |
| --- | --- |
| Web Forms プロジェクトの発行 | Windows と Visual Studio 2022 以降 (「ASP.NET と Web 開発」ワークロード、.NET Framework 4.8 ターゲット パック)。`build.ps1` は `vswhere.exe` で MSBuild を探す |
| COM、CLI、MSI、テストのビルド | .NET SDK 8 以降 (WiX Toolset v5 は NuGet から取得される) |
| デプロイ | Azure CLI と Bicep (`az bicep install`) |
| Azure | Managed Instance を使える Azure サブスクリプションと、Pv4 / Pmv4 のクォータ |
| UI テスト・画面取得 (任意) | Python 3、`pip install playwright`、Microsoft Edge |
| デモ動画の作成 (任意) | [デモ動画の作成](video.md) を参照 |

### リージョン

Managed Instance を使えるリージョンは限られています。デプロイ前に [公式の対応一覧](https://learn.microsoft.com/azure/app-service/overview-managed-instance#current-limitations) を確認してください。2026-12-13 に参照した一覧は East Asia、West Central US、North Europe、East US、Australia East、Central India、South India です。Pv4 が作れるリージョンと Managed Instance が使えるリージョンは同一ではありません。

`deploy.ps1` はこの一覧にないリージョンを指定すると、リソースを作る前に停止します。対応リージョンが追加された場合は、スクリプト内の `$documentedRegions` も更新してください。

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
src/                                   アプリと疑似レガシー部品
tests/                                 単体テスト、UI テスト、削除スクリプトのテスト
docs/                                  このドキュメント (docsify)
artifacts/video/edit/                  デモ動画の収録・合成スクリプト
```

## ビルド

```powershell
.\build.ps1
```

`build.ps1` は次の 5 段階で処理します。

1. COM コンポーネント (`ContosoLegacy.TaxCalculator`) と CLI (`Fabrikam.ReportWriter`) を `dotnet build` でビルドする
2. MSI (`Fabrikam.ReportWriter.Installer`) を WiX v5 でビルドする
3. Web Forms アプリを MSBuild の `WebPublish` で `artifacts\publish\web` に発行する
4. 単体テストを実行する (`-SkipTests` で省略)
5. 配布用の zip を作り、構成スクリプトの zip のハッシュを `artifacts\install-scripts.hash` に書く

`artifacts` フォルダーに次のファイルができます。`artifacts` はビルド結果の置き場で、Git の管理対象外です。

| ファイル | 内容 |
| --- | --- |
| `app.zip` | Web アプリの発行結果。両方の App Service に配置する |
| `install-scripts.zip` | 構成スクリプト一式。ルートに `Install.ps1`、`settings.json`、`Fabrikam.ReportWriter.msi`、`ContosoLegacy.TaxCalculator.dll` |

### オプション

| オプション | 説明 |
| --- | --- |
| `-Configuration` | 既定は `Release` |
| `-SkipTests` | 単体テストを実行しない |
| `-Language` | 既定は `ja`。`en` を指定すると、`install/settings.en.json` (英語の住所・振込先) を `settings.json` として `install-scripts.zip` に入れる |

画面と PDF の表示言語そのものは、ビルドではなく Web アプリのアプリ設定 `UiLanguage` で決まります。英語で動かす場合は、[デプロイ](deploy.md) で `-Language en` を指定してください。
