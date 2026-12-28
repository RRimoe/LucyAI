"""Maintainers only. Build portable Windows ZIPs from an explicit allowlist."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import urllib.request
from zipfile import ZipFile, ZIP_DEFLATED

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "bin" / "native"
ORT = "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime/1.23.2/microsoft.ml.onnxruntime.1.23.2.nupkg"
MODEL = ("https://huggingface.co/Xenova/paraphrase-multilingual-MiniLM-L12-v2/"
         "resolve/2c4055b12046f11709e9df2c122e59ffbdc2f900/")
FILES = {
    "tokenizer.json": "b60b6b43406a48bf3638526314f3d232d97058bc93472ff2de930d43686fa441",
    "onnx/model_quantized.onnx": "66fc00f5f29afcaff34092e1bdd20008ca3918265a82fb9695a551e510cc4ebc",
}
CARGO = ["--manifest-path", "native/Cargo.toml", "--locked"]


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def asset(cache, url, sha):
    cache.mkdir(parents=True, exist_ok=True)
    file = cache / url.split("/")[-1]
    if not file.exists():
        with tempfile.TemporaryDirectory(dir=cache) as tmp:
            part = Path(tmp) / "download"
            with urllib.request.urlopen(url, timeout=120) as response, part.open("wb") as stream:
                shutil.copyfileobj(response, stream)
            if digest(part) != sha:
                raise ValueError("Invalid download " + file.name)
            part.replace(file)
    if digest(file) != sha:
        raise ValueError("Invalid asset " + file.name)
    return file


def notices(folder, target):
    metadata = subprocess.check_output(["cargo", "metadata", *CARGO, "--format-version", "1",
                                        "--filter-platform", target])
    with (folder / "rust-dependencies.txt").open("w", encoding="utf-8") as out:
        for crate in json.loads(metadata)["packages"]:
            if crate["name"] == "lucy-decision":
                continue
            print(crate["name"], crate["version"], crate["license"], file=out)
            base = Path(crate["manifest_path"]).parent
            for file in sorted(base.iterdir()):
                if file.is_file() and file.name.lower().startswith(("licen", "notice", "copying")):
                    print(file.read_text(encoding="utf-8"), file=out)
    doc = Path(subprocess.check_output(["rustc", "--print", "sysroot"], text=True).strip()) / "share/doc/rust"
    shutil.copy(doc / "COPYRIGHT-library.html", folder)
    for name in ("Apache-2.0", "Unicode-3.0", "MIT"):
        shutil.copy(doc / "licenses" / (name + ".txt"), folder)
    (folder / "MiniLM.txt").write_text(
        "sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2 (Apache-2.0)\n"
        "https://huggingface.co/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2\n"
        "ONNX conversion by Xenova, tokenizer and quantized model unchanged.\n" + MODEL, encoding="utf-8")


def archive(stage, label):
    name = "LucyAI-Native-1.5-preview-" + label + "-win-x64"
    path = OUT / (name + ".zip")
    entries = sorted(f for f in stage.rglob("*") if f.is_file())
    with ZipFile(path, "w", compression=ZIP_DEFLATED) as z:
        for f in entries:
            z.write(f, name + "/" + f.relative_to(stage).as_posix())
        z.writestr(name + "/SHA256SUMS.txt", "".join(
            digest(f) + " *" + f.relative_to(stage).as_posix() + "\n" for f in entries))
    checksum = digest(path) + " *" + path.name
    print(checksum)
    path.with_suffix(".zip.sha256").write_text(checksum + "\n", encoding="ascii")


def build(stage, args):
    for project in ("LucyAI.csproj", "mcp/LucyMcp.csproj", "tests/Tests.csproj"):
        subprocess.run(["dotnet", "build", project, "-c", "Release", "-p:LucyNative=true"], check=True)
    if os.name == "nt":
        subprocess.run([OUT / "Tests.exe"], check=True)
    binaries = stage / "bin"
    binaries.mkdir()
    for name in ("LucyAI.exe", "LucyMcp.exe"):
        shutil.copy(OUT / name, binaries)
    shutil.copy(ROOT / "LICENSE", stage)
    shutil.copy(ROOT / "docs/NATIVE.md", stage / "LEGGIMI-README.txt")
    archive(stage, "Lite")
    if args.lite:
        return
    subprocess.run(["cargo", "test", *CARGO], check=True)
    subprocess.run(["cargo", "build", *CARGO, "--release", "--target", args.target], check=True)
    worker = "lucy-decision.exe"
    shutil.copy(ROOT / "native/target" / args.target / "release" / worker, binaries)
    licenses = stage / "licenses"
    licenses.mkdir()
    notices(licenses, args.target)
    nuget = asset(args.cache, ORT, "25fe172f7fcdf34f2b5b02c8b997f6b88abc282956849d4af4335af23d0c4e4a")
    with ZipFile(nuget) as z:
        for dll in ("onnxruntime.dll", "onnxruntime_providers_shared.dll"):
            (binaries / dll).write_bytes(z.read("runtimes/win-x64/native/" + dll))
        for name in ("LICENSE", "ThirdPartyNotices.txt"):
            (licenses / ("onnxruntime-" + name)).write_bytes(z.read(name))
    models = stage / "models/decision"
    models.mkdir(parents=True)
    for part, sha in FILES.items():
        shutil.copy(asset(args.cache, MODEL + part, sha), models)
    if os.name == "nt":
        example = {"text": "help", "options": [["help", "aiuto", "help"]]}
        result = subprocess.check_output([binaries / worker], cwd=stage, timeout=30,
                                         input=base64.b64encode(json.dumps(example).encode()) + b"\n")
        key, score = json.loads(result)[0]
        if key != "help" or not .99 <= score <= 1:
            raise ValueError("Offline self-test failed")
        # Run the actual C# bridge against the staged package, without an installed Python worker.
        shutil.copytree(ROOT / "tests/corpus", stage / "tests/corpus")
        subprocess.run([OUT / "Tests.exe", "--decision", binaries / worker], cwd=stage, check=True)
        shutil.rmtree(stage / "tests")
    archive(stage, "MiniLM")


if __name__ == "__main__":
    os.chdir(ROOT)
    parser = argparse.ArgumentParser()
    parser.add_argument("--target", choices=["x86_64-pc-windows-msvc", "x86_64-pc-windows-gnullvm"],
                        default="x86_64-pc-windows-msvc")
    parser.add_argument("--lite", action="store_true")
    parser.add_argument("--cache", type=Path, default=OUT / "cache")
    with tempfile.TemporaryDirectory() as temp:
        build(Path(temp), parser.parse_args())
