"""Only the explicit installer accesses the network. Never extract arbitrary tar paths."""
from pathlib import Path
import shutil
import subprocess
import tarfile

ROOT = Path(__file__).resolve().parents[1] / "models"
ASR = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"
BASE = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/"
TTS = "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.1/"
FILES = ["tokens.txt", "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx"]


def download(url, minimum):
    dest = ROOT / url.split("/")[-1]
    if dest.exists() and dest.stat().st_size >= minimum:
        return dest
    tmp = dest.with_suffix(dest.suffix + ".part")
    print("Scarico", dest.name, flush=True)
    subprocess.run(["curl.exe", "--fail", "--location", "--proto", "=https",
                    "--retry", "3", "--connect-timeout", "30", "--output", str(tmp), url],
                   check=True)
    if tmp.stat().st_size < minimum:
        raise ValueError(f"Download incompleto: {dest.name}")
    tmp.replace(dest)
    return dest


def extract(archive):
    folder = ROOT / "parakeet"
    folder.mkdir(exist_ok=True)
    with tarfile.open(archive, "r|bz2") as tar:
        missing = set(FILES)
        for member in tar:
            name = member.name.removeprefix("./").removeprefix(ASR + "/")
            if name not in missing or not member.isfile():
                continue
            tmp = folder / (name + ".part")
            with tar.extractfile(member) as src, tmp.open("wb") as out:
                shutil.copyfileobj(src, out)
            tmp.replace(folder / name)
            missing.remove(name)
        if missing:
            raise ValueError("File mancanti: " + str(missing))


if __name__ == "__main__":
    ROOT.mkdir(exist_ok=True)
    (ROOT / "ready").unlink(missing_ok=True)
    download(BASE + "silero_vad.onnx", 100_000)
    if not all((ROOT / "parakeet" / name).is_file() for name in FILES):
        archive = download(BASE + ASR + ".tar.bz2", 300_000_000)
        try:
            extract(archive)
        finally:
            archive.unlink(missing_ok=True)
    download(TTS + "kokoro-v1.0.int8.onnx", 70_000_000)
    download(TTS + "voices-v1.0.bin", 20_000_000)
