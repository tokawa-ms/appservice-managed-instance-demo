# 動作確認の結果

このデモで確認した内容と、確認していない内容をまとめます。詳細な記録は [docs/azure-validation.json](https://github.com/tokawa-ms/appservice-managed-instance-demo/blob/main/docs/azure-validation.json) にあります。

## 確認した範囲

| 対象 | 確認した内容 |
| --- | --- |
| ビルドと単体テスト | `build.ps1` で Web Forms、COM、CLI、MSI と配布 zip を作成。単体テストはすべて成功。レジストリの型・欠落検出、CLI のプロセス起動と終了コード、PDF 構造、ファイル保存を含む |
| 開発端末 (IIS Express) | 実測は 7 項目中 1 項目。未構成の Z:・HKLM・MSI・COM・MSMQ に対して失敗を表示。Web Forms の実際のポストバックで手順 1 の失敗を表示 |
| UI | 実測、表示用データ、接続不能の区別、一時ストレージの表示、比較レイアウトを Playwright で確認 |
| Azure 事前検証 | East Asia で Provider レベルの what-if が成功 (37 リソースの作成予定、削除なし)。`deploy.ps1 -PreflightOnly` も成功 |
| Azure 実環境 (East Asia、2026-12-13) | Managed Instance (P1v4) が 7/7、通常の App Service (B1) が 1/7。日本語・英語の両方の画面を確認。Managed Instance で請求書発行の 5 手順が成功し、PDF の内容、Z: の発行済み一覧、MSMQ の送信履歴を確認 |
| 構成スクリプト | すべての手順が成功。日本語 UI で確認した 1.1.2 は約 42 秒 (うち MSMQ の有効化が約 39 秒)、英語 UI で再デプロイした 1.2.0 は約 44 秒 (同 約 42 秒) |
| レジストリ アダプター | 5 つのアダプターすべてが、プライベート エンドポイント経由で Key Vault の値を書き込んだ |
| 閉域構成 | VNet 統合とプライベート エンドポイント経由で、構成スクリプトの zip の取得 (Blob) と Key Vault の値の取得が成功 |

## 実環境の詳細

| 項目 | 通常の App Service | Managed Instance |
| --- | --- | --- |
| SKU | B1 | P1v4 |
| OS | Windows Server 2022 Datacenter Azure Edition (build 20348.5773) | Windows Server 2022 Datacenter (build 20348.4893) |
| .NET Framework | 4.8.1 (release 533509) | 4.8 (release 528449) |
| チェック | 1/7 | 7/7 |

## 確認していない範囲

| 対象 | 状況 |
| --- | --- |
| Azure Files のマウント | 検証に使ったサブスクリプションでは Azure Policy によってストレージの共有キー アクセスが無効になるため、既定の Azure Files ではなく `LocalStorage` で確認した。Azure Files のマウントは実機では未確認 |
| 複数インスタンス | インスタンス 1 台で確認した。Z: の共有や MSMQ のインスタンス間の挙動は未確認 |
| 西日本リージョン | 以前の試行で Managed Instance プランの作成が `BadRequest` / `59910` (Requested features are not allowed for subscription) となった。西日本は参照時点の公式の対応一覧になく、サブスクリプション全体が非対応とは断定できない |

## 検証で分かったこと

- 初回のプラン作成後、サイトが 504 を返し、構成スクリプトが実行されないことがありました。インスタンスを再起動すると、新しいインスタンスで構成が実行されました。手順は [トラブルシューティング](troubleshooting.md) にあります。
- アプリ設定の `WEBSITE_TIME_ZONE` は Managed Instance の OS に反映されず、UTC のままでした。そのため構成スクリプトで OS のタイム ゾーンを設定しています。
- 構成スクリプトの blob 名を変えてプランを更新すると、インスタンスが再起動し、`Install.ps1` が再び実行されました。

## 設定の根拠

Managed Instance の設定 (`infra/resources.bicep` の `installScripts`、`registryAdapters`、`storageMounts`) は、Microsoft Learn のドキュメントと公式のクイックスタート サンプルに合わせて書いています。

- [Managed Instance on Azure App Service の概要](https://learn.microsoft.com/azure/app-service/overview-managed-instance)
- [Managed Instance の構成](https://learn.microsoft.com/azure/app-service/configure-managed-instance)
- [クイックスタート: Managed Instance を作成する](https://learn.microsoft.com/azure/app-service/quickstart-managed-instance)
