"""Render missing match signals, or explicitly re-record named keys from the manifest."""
import argparse
import asyncio
import hashlib
import json
import re
import shutil
import subprocess
import tempfile
from pathlib import Path

VOICE = Path(__file__).resolve().parents[2] / "unity/Assets/Spacewars/Resources/Sfx/Voice"
MANIFEST = VOICE / "manifest.json"
# https://models.silero.ai/models/tts/ru/v4_ru.pt
SILERO_SHA256 = "896ab96347d5bd781ab97959d4fd6885620e5aab52405d3445626eb7c1414b00"
PREVIEWS = {"system-mine-hit": "system-mine", "system-unit-captured": "system-captured",
            "ally-advance": "ally-moving", "ally-need-defense": "ally-defense"}


def load_silero(path):
    if path is None or hashlib.sha256(path.read_bytes()).hexdigest() != SILERO_SHA256:
        raise ValueError("Pass --silero-model with the approved Silero v4_ru.pt package")
    import torch
    torch.set_num_threads(3)
    return torch.package.PackageImporter(str(path)).load_pickle("tts_models", "model")


async def render(sample, manifest, model, temp):
    key = sample["key"]
    family = key.split("-")[0]
    output = temp / f"{key}.wav"
    preview = VOICE / "approved-previews" / (PREVIEWS.get(key, key) + ".wav")
    if "silero_speaker" in sample:
        import torch
        # Silero expects '+' before the stressed vowel; the manifest uses normal accents.
        if sample["pronunciation"].replace("\u0301", "") != sample["text"]:
            raise ValueError(f"{key}: pronunciation differs from the displayed phrase")
        text = re.sub(r"(.)\u0301", r"+\1", sample["pronunciation"])
        torch.manual_seed(42)
        pcm = model.apply_tts(text=text, speaker=sample["silero_speaker"], sample_rate=48000,
                              put_accent=False, put_yo=False)
        source = ["-f", "f32le", "-ar", "48000", "-ac", "1", "-i", "pipe:0"]
        payload = pcm.numpy().astype("<f4").tobytes()
    elif key in PREVIEWS and preview.is_file():
        shutil.copyfile(preview, output)
        return output
    else:
        payload = None
        if "Milena" in sample.get("generator", ""):
            raw = temp / f"{key}.aiff"
            subprocess.run(["say", "-o", str(raw), "-v", "Milena", "-r", "188", sample["text"]], check=True)
        else:
            import edge_tts
            voice, rate, pitch = manifest["female" if family == "system" else "male"].split()
            raw = temp / f"{key}.mp3"
            speech = edge_tts.Communicate(sample["text"], voice, rate=rate, pitch=pitch)
            await asyncio.wait_for(speech.save(str(raw)), 60)
        source = ["-i", str(raw)]
    subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", *source, "-af",
                    manifest["filters"][family], "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le",
                    str(output)], input=payload, check=True)
    return output


async def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("keys", nargs="*", help="Existing clips to replace (default: only missing clips)")
    parser.add_argument("--silero-model", type=Path, help="Local Silero v4_ru.pt (requires torch and numpy)")
    args = parser.parse_args()
    manifest = json.loads(MANIFEST.read_text())
    samples = {sample["key"]: sample for sample in manifest["samples"]}
    unknown = set(args.keys) - samples.keys()
    if unknown:
        parser.error("Unknown signal keys: " + ", ".join(sorted(unknown)))
    selected = args.keys or [key for key in samples if not (VOICE / f"{key}.wav").exists()]
    if not selected:
        return
    model = load_silero(args.silero_model) if any("silero_speaker" in samples[k] for k in selected) else None
    with tempfile.TemporaryDirectory() as directory:
        temp = Path(directory)
        for key in dict.fromkeys(selected):
            output = await render(samples[key], manifest, model, temp)
            samples[key]["sha256"] = hashlib.sha256(output.read_bytes()).hexdigest()
        # Finish all synthesis before replacing any packaged clip.
        for output in temp.glob("*.wav"):
            shutil.copyfile(output, VOICE / output.name)
        MANIFEST.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n")


if __name__ == "__main__":
    asyncio.run(main())
