# App Service Managed Instance で .NET Framework アプリを動かすデモ

オンプレミスの Windows Server で動いている ASP.NET Web Forms (.NET Framework 4.8) の業務アプリを、コードを変えずに Azure App Service へ移すデモです。このサイトでは、デモ環境を作って実験する手順と、リポジトリに含まれる実装の内容を説明します。

ソース コードは GitHub の [tokawa-ms/appservice-managed-instance-demo](https://github.com/tokawa-ms/appservice-managed-instance-demo) にあります。

## デモの題材

題材は架空の会社 Contoso の請求書発行システムです。2009 年に構築され、次のように OS 側の設定に依存しているという想定です。

- ファイル サーバーを Z: ドライブにマップし、請求書 PDF を保存する
- 発行元の社名や DB 接続文字列をレジストリ (HKLM) から読む
- PDF の作成に、MSI でインストールした他社製のコマンドライン ツールを使う
- 消費税の計算に、社内共通部品の COM コンポーネントを使う
- 基幹システムへの通知に、Windows の機能である MSMQ を使う

通常の App Service (Windows のコードベース配置) には、こうした OS 側の設定をそのまま持ち込めません。外部 EXE の起動や PDF の生成そのものが禁止されているわけではなく、比較の対象は MSI によるマシン単位の導入、HKLM の設定、COM の登録、任意のドライブ文字です。App Service Managed Instance では、構成スクリプト、レジストリ アダプター、ストレージ マウントの 3 つの機能でこれらの依存先を用意できます。

デモでは同じアプリ パッケージ (`app.zip`) を通常の App Service と Managed Instance の両方に配置し、それぞれの環境で依存先を実際に呼び出した結果を 1 つの画面に並べます。

## 確認できたこと

2026-12-13 に East Asia の実環境で確認した結果は次のとおりです。

| 環境 | 7 項目のチェック | 請求書発行 (5 手順) |
| --- | --- | --- |
| 通常の App Service (B1) | 1 項目だけ動作 (アプリ本体のみ) | 手順 1 (レジストリの読み込み) で停止 |
| App Service Managed Instance (P1v4) | 7 項目すべて動作 | 5 手順すべて成功 |

検証に使ったサブスクリプションでは Azure Policy によってストレージの共有キー アクセスが無効になるため、Z: には Azure Files ではなくローカルの一時ストレージを割り当てて確認しています。Azure Files のマウントは実機では未確認です。詳しくは [動作確認の結果](validation.md) を参照してください。

## 画面

### 移行ダッシュボード

左が通常の App Service、右が Managed Instance です。ページを開くたびに、業務コードと同じクラスを呼び出して結果を表示します。

![移行ダッシュボード](images/dashboard.png)

各行は「オンプレミスでの前提」と「移行先で使う機能」の組み合わせです。下の画像は Z: ドライブの行で、通常の App Service では `DirectoryNotFoundException` が発生し、Managed Instance では読み書きに成功しています。

![Z ドライブの比較表示](images/drive-comparison.png)

### 請求書発行

入力した請求内容から適格請求書の PDF を作り、Z: ドライブに保存して MSMQ に通知します。右側の「処理の流れ」に、5 つの手順それぞれの成否と、その手順が依存している Managed Instance の機能を表示します。

![請求書発行](images/invoices.png)

### 作成される PDF

PDF は架空の他社製ツール `frwcli.exe` が作ります。発行元の社名と登録番号は、Key Vault の値をレジストリ アダプターが HKLM に書き込んだものです。

![請求書 PDF](images/invoice-pdf.png)

## このサイトの構成

| ページ | 内容 |
| --- | --- |
| [構成](architecture.md) | Azure のリソース、ネットワーク、ID と権限、2 段階に分けたデプロイの理由 |
| [アプリの実装](app.md) | 業務コードが OS に依存する箇所、ダッシュボードのチェック、疑似レガシー部品 (COM・CLI・MSI) |
| [Managed Instance の設定](managed-instance.md) | 構成スクリプト、レジストリ アダプター、ストレージ マウントの定義と動き |
| [準備とビルド](setup.md) | 必要なツールと `build.ps1` の処理 |
| [デプロイ](deploy.md) | `deploy.ps1` のオプションと処理の流れ |
| [実験手順](walkthrough.md) | デモ環境で何をどの順に確認するか |
| [ローカルでの確認とテスト](local.md) | 単体テスト、IIS Express での起動、UI テスト |
| [動作確認の結果](validation.md) | 実環境と事前検証で確認した範囲 |
| [トラブルシューティング](troubleshooting.md) | デプロイ時のエラーと対処 |
| [費用と削除](cleanup.md) | 料金の内訳と `destroy.ps1` |
| [デモ動画の作成](video.md) | 動画の収録・合成スクリプト |

## 注意事項

- このリポジトリは個人が作成した検証用のサンプルです。Microsoft の公式なガイダンスではなく、Microsoft のサポート対象でもありません。
- Contoso、Fabrikam、Northwind は架空の会社です。`frwcli.exe` と COM コンポーネントはこのデモのために作ったもので、実在の製品ではありません。
- デモ用のライセンス キーや登録番号は架空の値です。実在の資格情報は使わないでください。
- Web アプリの受信側は公開エンドポイントのままです。検証データだけを使い、デモの前後はアクセス制限や App Service 認証の設定、または環境の削除を行ってください。
- このリポジトリは MIT ライセンスで公開しています。

## 参考資料

- [Managed Instance on Azure App Service の概要](https://learn.microsoft.com/azure/app-service/overview-managed-instance)
- [Managed Instance の構成](https://learn.microsoft.com/azure/app-service/configure-managed-instance)
- [クイックスタート: Managed Instance を作成する](https://learn.microsoft.com/azure/app-service/quickstart-managed-instance)
