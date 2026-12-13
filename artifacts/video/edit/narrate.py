"""Synthesize the demo narration with an Azure AI Speech personal voice and add it to the demo video.

Usage:
    python narrate.py narration_ja.json [--verify] [--script-only]

The cue file lists one cue per sentence group, anchored to a part of the video timeline (work/timeline*.json).
Terms that are hard to read (file names, product names) are wrapped in <sub alias="..."> from the "aliases" table.
Each cue is synthesized once and cached by its SSML. If a cue would overrun the start of the next cue, it is
re-synthesized with a slightly faster <prosody rate>. The script then mixes the cues, normalizes loudness to
-16 LUFS, muxes the audio into a copy of the video, and regenerates the narration script (Markdown).

Settings (arguments or environment variables):
    --endpoint            SPEECH_ENDPOINT             e.g. https://<resource>.cognitiveservices.azure.com
    --resource-id         SPEECH_RESOURCE_ID          ARM ID of the Speech resource (looked up with az if omitted)
    --speaker-profile-id  SPEECH_SPEAKER_PROFILE_ID   personal voice speaker profile ID
Authentication uses Microsoft Entra ID (DefaultAzureCredential); the signed-in user needs a Cognitive Services
Speech User (or similar) role on the resource.

--verify transcribes every synthesized cue with speech to text and prints it next to the expected text.
--script-only rewrites the Markdown from the cached audio without calling the Speech service.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
import wave
from dataclasses import dataclass
from pathlib import Path
from xml.sax.saxutils import escape, quoteattr

import numpy as np

VIDEO_DIR = Path(__file__).resolve().parent.parent
SR = 48000
GAP = 0.25          # minimum pause between two cues
MAX_LAG = 0.8       # how far a cue may start after its anchor because the previous cue is still speaking
RATES = [0, 4, 8, 12, 16]


@dataclass
class Cue:
    id: str
    part: str
    at: float
    text: str
    screen: str
    anchor: float = 0.0
    start: float = 0.0
    dur: float = 0.0
    rate: int = 0
    wav: Path | None = None


BREAK = re.compile(r"\[(\d+)ms\]")


def plain(text: str) -> str:
    """Cue text as shown in the script: pause tokens removed."""
    return BREAK.sub("", text)


def apply_aliases(text: str, aliases: dict[str, str]) -> str:
    """Escape text for SSML, wrap known terms in <sub alias> (longest terms win) and turn [150ms] into <break>."""
    terms = sorted(aliases, key=len, reverse=True)
    pattern = re.compile("|".join(rf"(?<![A-Za-z0-9.\-]){re.escape(t)}(?![A-Za-z0-9\-])" for t in terms))
    out = []
    for k, chunk in enumerate(BREAK.split(text)):
        if k % 2:
            out.append(f"<break time='{chunk}ms'/>")
            continue
        pos = 0
        for m in pattern.finditer(chunk):
            out.append(escape(chunk[pos:m.start()]))
            out.append(f"<sub alias={quoteattr(aliases[m.group(0)])}>{escape(m.group(0))}</sub>")
            pos = m.end()
        out.append(escape(chunk[pos:]))
    return "".join(out)


def build_ssml(cfg: dict, cue: Cue, speaker: str, rate: int) -> str:
    lang = cfg["language"]
    body = apply_aliases(cue.text, cfg.get("aliases", {}))
    if rate:
        body = f"<prosody rate='+{rate}%'>{body}</prosody>"
    return (f"<speak version='1.0' xml:lang='{lang}' xmlns='http://www.w3.org/2001/10/synthesis' "
            f"xmlns:mstts='http://www.w3.org/2001/mstts'><voice name='{cfg['voice']}'>"
            f"<mstts:ttsembedding speakerProfileId='{speaker}'/><lang xml:lang='{lang}'>{body}</lang>"
            f"</voice></speak>")


def read_wav(path: Path) -> np.ndarray:
    with wave.open(str(path)) as w:
        if w.getframerate() != SR or w.getnchannels() != 1 or w.getsampwidth() != 2:
            raise ValueError(f"{path}: expected 48 kHz 16-bit mono")
        return np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768.0


def trim(samples: np.ndarray) -> np.ndarray:
    """Cut leading and trailing silence, keeping short margins and soft edges."""
    win = SR // 100
    n = len(samples) // win
    env = np.abs(samples[: n * win]).reshape(n, win).max(axis=1)
    loud = np.nonzero(env > max(0.02 * env.max(), 0.004))[0]
    if not len(loud):
        return samples[:0]
    a = max(0, loud[0] * win - int(0.03 * SR))
    b = min(len(samples), (loud[-1] + 1) * win + int(0.12 * SR))
    clip = samples[a:b].copy()
    fi, fo = int(0.01 * SR), int(0.06 * SR)
    clip[:fi] *= np.linspace(0, 1, fi)
    clip[-fo:] *= np.linspace(1, 0, fo)
    return clip


class Speech:
    def __init__(self, endpoint: str, resource_id: str):
        import azure.cognitiveservices.speech as speechsdk
        from azure.identity import DefaultAzureCredential

        self.sdk = speechsdk
        token = DefaultAzureCredential().get_token("https://cognitiveservices.azure.com/.default").token
        self.config = speechsdk.SpeechConfig(endpoint=endpoint.rstrip("/"))
        self.config.authorization_token = f"aad#{resource_id}#{token}"
        self.config.set_speech_synthesis_output_format(
            speechsdk.SpeechSynthesisOutputFormat.Riff48Khz16BitMonoPcm)

    def synthesize(self, ssml: str, out: Path) -> None:
        sdk = self.sdk
        tmp = out.with_suffix(".part.wav")
        synth = sdk.SpeechSynthesizer(speech_config=self.config,
                                      audio_config=sdk.audio.AudioOutputConfig(filename=str(tmp)))
        result = synth.speak_ssml_async(ssml).get()
        del synth
        if result.reason != sdk.ResultReason.SynthesizingAudioCompleted:
            details = result.cancellation_details
            tmp.unlink(missing_ok=True)
            raise RuntimeError(f"synthesis failed: {details.reason} {details.error_details}")
        tmp.replace(out)

    def transcribe(self, wav: Path, language: str) -> str:
        sdk = self.sdk
        self.config.speech_recognition_language = language
        rec = sdk.SpeechRecognizer(speech_config=self.config, audio_config=sdk.audio.AudioConfig(filename=str(wav)))
        parts, done = [], []
        rec.recognized.connect(lambda e: parts.append(e.result.text))
        rec.session_stopped.connect(lambda e: done.append(1))
        rec.canceled.connect(lambda e: done.append(1))
        rec.start_continuous_recognition()
        import time
        while not done:
            time.sleep(0.1)
        rec.stop_continuous_recognition()
        return " ".join(p for p in parts if p)


def resolve_resource_id(endpoint: str) -> str:
    az = "az.cmd" if os.name == "nt" else "az"
    out = subprocess.run([az, "cognitiveservices", "account", "list", "--query",
                          "[].{id:id, endpoint:properties.endpoint}", "-o", "json"],
                         capture_output=True, text=True, check=True).stdout
    host = endpoint.rstrip("/").lower()
    for item in json.loads(out):
        if (item.get("endpoint") or "").rstrip("/").lower() == host:
            return item["id"]
    raise SystemExit(f"no Speech resource with endpoint {endpoint}; pass --resource-id")


def fmt(t: float, precise: bool = False) -> str:
    if precise:
        t = round(t, 1)
        return f"{int(t // 60)}:{t % 60:04.1f}"
    t = round(t)
    return f"{t // 60}:{t % 60:02d}"


def write_script(cfg: dict, cues: list[Cue], parts: dict, total: float, path: Path) -> None:
    doc = cfg["doc"]
    h = doc["headings"]
    lines = [f"# {doc['title']}", ""]
    lines += [f"- {b.format(duration=fmt(total))}" for b in doc["bullets"]]
    lines += ["", f"## {h['cues']}", "", f"| {' | '.join(h['columns'])} |", "| --- | --- | --- | --- |"]
    english = cfg["language"].startswith("en")
    joiner = " / " if english else " ／ "
    previous = None
    for c in cues:
        p = parts[c.part]
        current = (p["caption"] + (f"{joiner}{p['sub']}" if p.get("sub") else "")) if p.get("caption") else None
        caption = doc["no_caption"] if current is None else doc["same_caption"] if current == previous else current
        previous = current
        lines.append(f"| {fmt(c.start, True)}–{fmt(c.start + c.dur, True)} | {c.screen} | {caption} | "
                     f"{plain(c.text)} |")
    lines += ["", f"## {h['full']}", ""]
    for p in dict.fromkeys(c.part for c in cues):
        sep = " " if english else ""
        lines += [sep.join(plain(c.text) for c in cues if c.part == p), ""]
    lines += [f"## {h['ssml']}", "", doc["ssml_note"], "", f"| {h['term']} | {h['reading']} |", "| --- | --- |"]
    used = " ".join(plain(c.text) for c in cues)
    for term, alias in cfg.get("aliases", {}).items():
        if re.search(rf"(?<![A-Za-z0-9.\-]){re.escape(term)}(?![A-Za-z0-9\-])", used):
            lines.append(f"| {term} | {alias} |")
    lines += ["", f"## {h['notes']}", ""] + [f"- {n}" for n in doc["notes"]]
    path.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("cues")
    ap.add_argument("--endpoint", default=os.environ.get("SPEECH_ENDPOINT"))
    ap.add_argument("--resource-id", default=os.environ.get("SPEECH_RESOURCE_ID"))
    ap.add_argument("--speaker-profile-id", default=os.environ.get("SPEECH_SPEAKER_PROFILE_ID"))
    ap.add_argument("--verify", action="store_true")
    ap.add_argument("--script-only", action="store_true")
    args = ap.parse_args()

    cue_path = Path(args.cues)
    if not cue_path.is_absolute():
        cue_path = Path(__file__).resolve().parent / cue_path
    cfg = json.loads(cue_path.read_text(encoding="utf-8"))
    timeline = json.loads((VIDEO_DIR / cfg["timeline"]).read_text(encoding="utf-8"))
    parts = {p["part"]: p for p in timeline["parts"]}
    total = timeline["total"]
    tag = cfg["language"].split("-")[0]
    ssml_dir = VIDEO_DIR / "narration" / tag
    audio_dir = VIDEO_DIR / "work" / "narration" / tag
    ssml_dir.mkdir(parents=True, exist_ok=True)
    audio_dir.mkdir(parents=True, exist_ok=True)

    cues = [Cue(**c) for c in cfg["cues"]]
    for c in cues:
        c.anchor = parts[c.part]["start"] + c.at

    if not args.speaker_profile_id:
        raise SystemExit("set --speaker-profile-id (or SPEECH_SPEAKER_PROFILE_ID); it is also part of the audio cache key")
    speech = None
    if not args.script_only:
        if not args.endpoint:
            raise SystemExit("set --endpoint (or SPEECH_ENDPOINT)")
        speech = Speech(args.endpoint, args.resource_id or resolve_resource_id(args.endpoint))
    speaker = args.speaker_profile_id

    def render(c: Cue, rate: int) -> np.ndarray:
        ssml = build_ssml(cfg, c, speaker, rate)
        key = hashlib.sha1(ssml.encode("utf-8")).hexdigest()[:10]
        wav = audio_dir / f"{c.id}_r{rate}_{key}.wav"
        if not wav.exists():
            if speech is None:
                raise SystemExit(f"{c.id}: no cached audio for rate +{rate}%; run without --script-only")
            speech.synthesize(ssml, wav)
        c.wav, c.rate = wav, rate
        return trim(read_wav(wav))

    problems = []
    clips = {}
    prev_end = -1.0
    for i, c in enumerate(cues):
        c.start = max(c.anchor, prev_end + GAP)
        deadline = (cues[i + 1].anchor + MAX_LAG - GAP) if i + 1 < len(cues) else total - 0.6
        for rate in RATES:
            clip = render(c, rate)
            c.dur = len(clip) / SR
            if c.start + c.dur <= deadline:
                break
        clips[c.id] = clip
        if c.start + c.dur > deadline:
            problems.append(f"{c.id}: ends at {c.start + c.dur:.2f}s, deadline {deadline:.2f}s (rate +{c.rate}%)")
        if c.start - c.anchor > MAX_LAG + 1e-6:
            problems.append(f"{c.id}: starts {c.start - c.anchor:.2f}s after its anchor")
        prev_end = c.start + c.dur
        (ssml_dir / f"{i + 1:02d}_{c.id}.ssml").write_text(
            build_ssml(cfg, c, "{speakerProfileId}", c.rate) + "\n", encoding="utf-8", newline="\n")
        slack = deadline - (c.start + c.dur)
        print(f"{i + 1:02d} {c.id:14s} {c.start:7.2f}-{c.start + c.dur:7.2f}  {c.dur:5.2f}s  "
              f"rate +{c.rate:<2d}%  slack {slack:5.2f}s")

    write_script(cfg, cues, parts, total, VIDEO_DIR / cfg["script"])
    print("script:", VIDEO_DIR / cfg["script"])
    if problems:
        print("\n".join(problems), file=sys.stderr)
        raise SystemExit(1)

    if args.verify and speech is not None:
        for c in cues:
            print(f"[{c.id}]\n  text : {plain(c.text)}\n  heard: {speech.transcribe(c.wav, cfg['language'])}")

    if args.script_only:
        return
    mix = np.zeros(int((total + 1) * SR), dtype=np.float32)
    for c in cues:
        a = int(round(c.start * SR))
        mix[a:a + len(clips[c.id])] += clips[c.id]
    raw = audio_dir / "narration_raw.wav"
    with wave.open(str(raw), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((np.clip(mix, -1, 1) * 32767).astype(np.int16).tobytes())
    video = VIDEO_DIR / cfg["video"]
    out = VIDEO_DIR / cfg["output"]
    subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", str(video), "-i", str(raw), "-map", "0:v", "-map", "1:a",
                    "-c:v", "copy", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000", "-ac", "2",
                    "-c:a", "aac", "-b:a", "192k", "-t", f"{total:.3f}", "-movflags", "+faststart", str(out)],
                   check=True)
    print("video:", out)


if __name__ == "__main__":
    main()
