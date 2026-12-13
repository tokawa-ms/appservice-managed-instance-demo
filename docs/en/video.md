# Creating the demo video

The repository includes scripts that create Japanese and English videos summarizing the demo flow in about 3 minutes 25 seconds. The scripts record the screens of the live environment and the code, and composite subtitles and zoomed-in views of areas of interest. The video files (mp4) are large, so they are not included in the repository.

## Files

| Path | Contents |
| --- | --- |
| `artifacts/video/edit/record_scenes.py` | Records the screens of the live environment with Playwright |
| `artifacts/video/edit/code_view.py` | Creates the pages of code shown in the video (`resources.bicep` and `Install.ps1`) |
| `artifacts/video/edit/build_demo_video.py` | Composites subtitles and zoomed-in views onto the recorded material and creates the mp4 |
| `artifacts/video/edit/render_pdf.ps1` | Converts the invoice PDF to images with the Windows PDF renderer |
| `artifacts/video/edit/narrate.py` | Synthesizes narration with Azure AI Speech and overlays it on the video |
| `artifacts/video/edit/narration_ja.json` / `narration_en.json` | Narration text and the scenes in the video that it is aligned with |
| `artifacts/video/読み上げ原稿.md` / `narration-script-en.md` | Narration scripts (Japanese and English) |

The recorded material, intermediate files, and finished videos are written under `artifacts/video` (`raw`, `work`, and so on) and are not tracked by Git.

## Prerequisites

- Python (Playwright with Chromium, Pillow, and NumPy)
- ffmpeg
- Windows PowerShell 5.1 (used to convert the PDF to images)
- BIZ UDGothic
- An Azure AI Speech resource, if you add narration

## Steps

Use the same language in the app settings and the recording scripts. For the English version, deploy the English UI (`deploy.ps1 -Language en`) before recording. The recording issues 1 invoice on Managed Instance.

```powershell
$env:PYTHONIOENCODING = 'utf-8'

# Japanese version (the default when --lang is omitted)
python .\artifacts\video\edit\record_scenes.py `
  --mi https://<MI app>.azurewebsites.net `
  --std https://<regular app>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --stills
python .\artifacts\video\edit\build_demo_video.py

# English version (requires UiLanguage=en in the app)
python .\artifacts\video\edit\record_scenes.py --lang en `
  --mi https://<MI app>.azurewebsites.net `
  --std https://<regular app>.azurewebsites.net
python .\artifacts\video\edit\build_demo_video.py --lang en --stills
python .\artifacts\video\edit\build_demo_video.py --lang en
```

`--stills` writes a still image for each zoomed-in view to `artifacts/video/work/stills` for the Japanese version and to `artifacts/video/work/stills_en` for the English version. Check that the subtitles do not overlap or cut off the screen content before rendering the full video.

## Narration

```powershell
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_ja.json
python .\artifacts\video\edit\narrate.py .\artifacts\video\edit\narration_en.json
```

To synthesize narration, set the environment variables `SPEECH_ENDPOINT` and `SPEECH_SPEAKER_PROFILE_ID` (if `SPEECH_RESOURCE_ID` is omitted, the script finds the resource with the Azure CLI). Authentication uses Microsoft Entra ID (`DefaultAzureCredential`), so the signed-in user needs a role such as Cognitive Services Speech User on the Speech resource. The synthesized audio is cached, and the Markdown narration scripts are also updated.

`SPEECH_SPEAKER_PROFILE_ID` is a speaker profile for personal voice in Azure AI Speech. Do not store speaker profile IDs or the synthesized audio files (`.wav`) in the repository. `.gitignore` excludes audio and video files. Using personal voice requires the consent of the speaker and compliance with Microsoft's terms of use.
