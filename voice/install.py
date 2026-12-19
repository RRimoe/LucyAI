"""Download the speech models. Only this explicit installer accesses the network.

Every file is checked against a pinned size and SHA-256. Interrupted downloads
resume from the ``.part`` file. Tar members are matched against a fixed list of
names, so arbitrary or unsafe paths are never extracted.
"""
from pathlib import Path
import hashlib
import http.client
import shutil
import sys
import tarfile
import time
import urllib.error
import urllib.request

ROOT = Path(__file__).resolve().parents[1] / "models"
ASR = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"
BASE = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/"
TTS = "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.1/"
FILES = ["tokens.txt", "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx"]
SCHEMES = ("https",)
ATTEMPTS = 5
CHUNK = 1 << 20

# name: (exact size in bytes, SHA-256). Computed from the upstream release assets.
MODELS = {
    "silero_vad.onnx": (643_854, "9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6"),
    ASR + ".tar.bz2": (488_251_891, "a2bc508667e1016024d4a335627c1f3d866a0b9e70a2279fed299b18e756e3d1"),
    "kokoro-v1.0.onnx": (325_505_369, "beb0d1848dee9a49da392cc3df26958d46cfa35d321edf434f52949153f0df3a"),
    "voices-v1.0.bin": (28_214_398, "bca610b8308e8d99f32e6fe4197e7ec01679264efed0cac9140fe9c29f1fbf7d"),
}


class SafeRedirects(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        check_scheme(newurl)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def check_scheme(url):
    if url.split(":", 1)[0].lower() not in SCHEMES:
        raise ValueError("Refusing insecure URL / URL non sicuro: " + url)


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(CHUNK), b""):
            digest.update(block)
    return digest.hexdigest()


def valid(path, size, digest):
    return path.is_file() and path.stat().st_size == size and sha256(path) == digest


def fetch(url, tmp, size):
    """Append to tmp until it holds size bytes. Resumes with a Range request when possible."""
    have = tmp.stat().st_size if tmp.exists() else 0
    if have > size:
        tmp.unlink()
        have = 0
    if have == size:
        return
    request = urllib.request.Request(url, headers={"User-Agent": "LucyAI-installer"})
    if have:
        request.add_header("Range", f"bytes={have}-")
    opener = urllib.request.build_opener(SafeRedirects)
    with opener.open(request, timeout=60) as response:
        if have and response.status != 206:
            have = 0  # The server ignored Range: start again.
        with tmp.open("ab" if have else "wb") as out:
            step = max(size // 10, 1)
            mark = have // step
            while True:
                block = response.read(CHUNK)
                if not block:
                    break
                out.write(block)
                have += len(block)
                if have // step > mark:
                    mark = have // step
                    print(f"  {tmp.name[:-5]}: {min(100, have * 100 // size)}%", flush=True)
    if have != size:
        raise OSError(f"Incomplete download / Download incompleto: {have} of {size} bytes")


def download(url, size, digest, folder=None, attempts=None):
    check_scheme(url)
    folder = Path(folder or ROOT)
    dest = folder / url.split("/")[-1]
    if valid(dest, size, digest):
        return dest
    tmp = dest.with_name(dest.name + ".part")
    print("Downloading / Scarico", dest.name, f"({size / 1e6:.0f} MB)", flush=True)
    attempts = attempts or ATTEMPTS
    for attempt in range(1, attempts + 1):
        try:
            fetch(url, tmp, size)
            break
        except urllib.error.HTTPError as error:
            if error.code == 416:
                tmp.unlink(missing_ok=True)  # Stale partial file: start again.
            if error.code < 500 and error.code not in (408, 416, 429) or attempt == attempts:
                raise
            print(f"  Retry / Nuovo tentativo {attempt}/{attempts - 1}: {error}", flush=True)
            time.sleep(min(2 ** attempt, 30))
        except (OSError, http.client.HTTPException) as error:
            if attempt == attempts:
                raise
            print(f"  Retry / Nuovo tentativo {attempt}/{attempts - 1}: {error}", flush=True)
            time.sleep(min(2 ** attempt, 30))
    if sha256(tmp) != digest:
        tmp.unlink()
        raise ValueError(f"Checksum mismatch / Checksum errato: {dest.name}. Run the installer again.")
    tmp.replace(dest)
    return dest


def extract(archive, folder=None):
    folder = Path(folder or ROOT / "parakeet")
    folder.mkdir(parents=True, exist_ok=True)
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
            raise ValueError("Missing files / File mancanti: " + str(sorted(missing)))


def main():
    ROOT.mkdir(exist_ok=True)
    (ROOT / "ready").unlink(missing_ok=True)
    download(BASE + "silero_vad.onnx", *MODELS["silero_vad.onnx"])
    if not all((ROOT / "parakeet" / name).is_file() for name in FILES):
        archive = download(BASE + ASR + ".tar.bz2", *MODELS[ASR + ".tar.bz2"])
        extract(archive)
        archive.unlink()  # Kept until extraction succeeds, so a retry does not download it again.
    download(TTS + "kokoro-v1.0.onnx", *MODELS["kokoro-v1.0.onnx"])
    download(TTS + "voices-v1.0.bin", *MODELS["voices-v1.0.bin"])


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, tarfile.TarError) as error:
        print("ERROR / ERRORE:", error, file=sys.stderr, flush=True)
        sys.exit(1)
