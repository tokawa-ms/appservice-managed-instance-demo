# ローカルでの確認とテスト

Azure にデプロイしなくても、ビルド結果の確認、単体テスト、画面の確認はローカルでできます。開発端末には Z: ドライブも COM 登録も MSMQ のキューも無いため、ダッシュボードは通常の App Service と同じように失敗を表示します。

## 単体テスト

```powershell
dotnet test .\tests\ContosoInvoice.Tests -c Release
```

xUnit のテストで、次の内容を確認しています。

| テスト | 内容 |
| --- | --- |
| `LegacySettingsTests` | レジストリ値を型どおりに読むこと、必須値の欠落・型の誤り・0 以下の行数上限を例外にすること |
| `TaxCalculatorTests` | 税率区分ごとの税率、税率ごとに 1 回だけの切り捨て、未知の区分と負の金額の拒否 |
| `ReportWriterTests` | `frwcli.exe` を実際に起動したときの終了コードと標準エラー、PDF の相互参照表、Code 39 バーコード、日本語・英語テンプレート、構成スクリプトが確認する MSI のバージョンとの一致 |
| `InvoiceShareTests` | 年月とファイル名の検証、パス トラバーサルの拒否、保存した記録の読み戻し、共有が無いときの空の一覧 |
| `UiTextTests` | `en` のときだけ英語になり、設定が無ければ日本語になること |

`ReportWriterTests` は、目視確認用のサンプル PDF を `tests/ContosoInvoice.Tests/bin/Release/net48/sample-invoice.pdf` に出力します。

## IIS Express で動かす

`build.ps1` の発行結果を IIS Express で起動できます。

```powershell
& "C:\Program Files\IIS Express\iisexpress.exe" /path:$PWD\artifacts\publish\web /port:8088
```

`http://localhost:8088` を開くと、ダッシュボードは自分の環境だけを表示します (比較先が未設定のため)。7 項目中 1 項目 (アプリ本体) だけが動作し、請求書発行は手順 1 で止まります。これは通常の App Service と同じ状態で、業務コードに OS 依存先の代替処理が無いことを確かめられます。

英語表示を確かめる場合は、`artifacts\publish\web\Web.config` の `UiLanguage` を `en` に変えてから起動します。

## UI テスト

Playwright (Microsoft Edge) で、IIS Express 上の画面を確認します。

```powershell
pip install playwright
$env:PYTHONIOENCODING = 'utf-8'
python .\tests\ui\test_dashboard.py
```

| テスト | 内容 |
| --- | --- |
| `test_fixtures_cannot_be_mistaken_for_live_results` | 表示用データを差し込んだときに「サンプル」と明示される |
| `test_unreachable_comparison_is_unknown_not_failure` | 比較先に接続できないときは「未確認」になり、失敗とは表示しない |
| `test_temporary_mount_is_not_labelled_azure_files` | 一時ストレージを Azure Files と表示しない |
| `test_local_page_uses_real_report_and_postback_failure` | ローカルでは実測の結果を表示し、請求書発行のポストバックが手順 1 で失敗する |

`CONTOSO_TEST_URL` で対象の URL を変えられます (既定は `http://localhost:8088`)。

## スクリーンショットを撮る

`tests/ui/capture.py` は画面の取得用です。

```powershell
# 実測の画面 (ローカル)
python .\tests\ui\capture.py --base http://localhost:8088 --out artifacts\screenshots

# 表示用データを差し込んで、2 環境の比較レイアウトを確認する
python .\tests\ui\capture.py --base http://localhost:8088 --fixtures --out artifacts\screenshots

# Azure の Managed Instance 側の実測画面 (請求書を 1 件発行する)
python .\tests\ui\capture.py --base https://<MI のアプリ>.azurewebsites.net --out artifacts\screenshots
```

`--fixtures` は Playwright の通信差し替えで `api/checks.ashx` の応答を置き換えるもので、アプリ側にサンプルを返すモードはありません。`fixtures/standard.json` は過去の通常プランの例外を基にした表示用データ、`fixtures/managed-instance.json` は成功を想定した架空のデータです。

ローカルで撮ったスクリーンショットには、開発端末のコンピューター名や実行ユーザー名が写ります。公開する資料に使う場合は注意してください。

## 削除スクリプトのテスト

`destroy.ps1` の安全確認 (デモ用タグの確認など) は、Azure CLI を差し替えて実行できます。実リソースは変更しません。

```powershell
.\tests\scripts\Destroy.Tests.ps1
```
