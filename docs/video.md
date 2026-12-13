# デモ動画の作成

デモの流れを約 3 分 25 秒にまとめた動画を、日本語版と英語版で作るスクリプトを用意しています。実環境の画面とコードを収録し、字幕と注目箇所の拡大表示を合成します。動画ファイル (mp4) はサイズが大きいため、リポジトリには含めていません。

## ファイル

| パス | 内容 |
| --- | --- |
| `artifacts/video/edit/record_scenes.py` | Playwright で実環境の画面を収録する |
| `artifacts/video/edit/code_view.py` | 動画に映すコード (`resources.bicep`、`Install.ps1`) のページを作る |
| `artifacts/video/edit/build_demo_video.py` | 収録した素材に字幕と拡大表示を合成して mp4 を作る |
| `artifacts/video/edit/render_pdf.ps1` | 請求書 PDF を Windows の PDF レンダラーで画像にする |
| `artifacts/video/edit/narrate.py` | Azure AI Speech でナレーションを合成し、動画に重ねる |
| `artifacts/video/edit/narration_ja.json` / `narration_en.json` | ナレーションの原稿と、動画のどの場面に合わせるか |
| `artifacts/video/読み上げ原稿.md` / `narration-script-en.md` | 読み上げ原稿 (日本語版、英語版) |

収録した素材、中間ファイル、完成した動画は `artifacts/video` の下 (`raw`、`work` など) に出力され、Git の管理対象外です。

## 必要なもの

- Python (Playwright と Chromium、Pillow、NumPy)
- ffmpeg
- Windows PowerShell 5.1 (PDF の画像化に使う)
- BIZ UD ゴシック
- ナレーションを付ける場合は Azure AI Speech のリソース

## 作り方

言語は、アプリ設定と収録スクリプトで合わせてください。英語版は、英語 UI (`deploy.ps1 -Language en`) を配置してから収録します。収録では Managed Instance で請求書を 1 件発行します。

```powershell
$env:PYTHONIOENCODING = 'utf-8'

# 日本語版 (省略時の既定)
python .\artifacts\video\edit\record_scenes.py `
  --mi https://<MI のアプリ>.azurewebsites.net `
  --std https://<通常のアプリ>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --stills
python .\artifacts\video\edit\build_demo_video.py

# 英語版 (アプリの UiLanguage=en が必要)
python .\artifacts\video\edit\record_scenes.py --lang en `
  --mi https://<MI のアプリ>.azurewebsites.net `
  --std https://<通常のアプリ>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --lang en --stills
python .\artifacts\video\edit\build_demo_video.py --lang en
```

`--stills` は、拡大表示ごとの静止画を日本語版は `artifacts/video/work/stills`、英語版は `artifacts/video/work/stills_en` に出力します。字幕と画面の重なりや切れを確認してから、本編をレンダリングしてください。

## ナレーション

```powershell
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_ja.json
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_en.json
```

ナレーションを合成するには、環境変数 `SPEECH_ENDPOINT` と `SPEECH_SPEAKER_PROFILE_ID` を設定します (`SPEECH_RESOURCE_ID` は省略すると Azure CLI で検索します)。認証は Microsoft Entra ID (`DefaultAzureCredential`) で行うため、サインインしたユーザーに Speech リソースの Cognitive Services Speech User などのロールが必要です。合成した音声はキャッシュされ、読み上げ原稿の Markdown も更新されます。

`SPEECH_SPEAKER_PROFILE_ID` は Azure AI Speech のパーソナル音声 (personal voice) の話者プロファイルです。話者プロファイル ID と、合成した音声ファイル (`.wav`) はリポジトリに保存しないでください。`.gitignore` で音声と動画のファイルを除外しています。パーソナル音声の利用には、話者本人の同意と Microsoft の利用条件の順守が必要です。
