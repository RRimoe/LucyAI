"""Optional local language model: one-click setup ("Installa.cmd modello" or the tray's Add-ons menu).

Picks a profile from the PC's memory, downloads llama.cpp's Windows build into ``tools\\llama``
and one Qwen GGUF model into ``models\\llm``, both pinned and checked with SHA-256 (resumable,
helpers from install.py), then writes ``models\\llm.json`` so Lucy starts ``llama-server`` on
127.0.0.1 when it needs it. Standard library only. Everything stays inside the Lucy folder.

    python -I voice/llm_setup.py --ram-gb 16 --vram-gb 6 --gpu [--profile standard] [--yes]
"""
import argparse
import importlib.util
import json
import os
import re
import shutil
import socket
import sys
import zipfile
from pathlib import Path


def _load_install():
    """install.py by path: isolated mode (-I) keeps voice/ off sys.path."""
    spec = importlib.util.spec_from_file_location("lucy_install", Path(__file__).with_name("install.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


install = _load_install()

ROOT = Path(__file__).resolve().parents[1]

# llama.cpp release, pinned. Sizes and SHA-256 of the GitHub release assets
# (https://github.com/ggml-org/llama.cpp/releases/tag/b12939).
LLAMA_TAG = "b12939"
LLAMA_BUILDS = {
    "cpu": (25_586_205, "68a6b1fa1c3ed2ee6e0944fb2b377b6f751c6f6942d45d12ba186773332978be"),
    "vulkan": (38_115_951, "c12b1deb323c3ec7158d6c16184fcd701b7da2ec5ad1c7d929c50931d3c14edf"),
}
LLAMA_URL = "https://github.com/ggml-org/llama.cpp/releases/download/{tag}/llama-{tag}-bin-win-{build}-x64.zip"
LLAMA_MAX_UNPACKED = 1 << 30
MEMBER = re.compile(r"[A-Za-z0-9][A-Za-z0-9._+-]{0,99}")

# Qwen3.5 GGUF builds by Unsloth (Apache-2.0), pinned to a commit. Size and SHA-256 from the
# Hugging Face API (siblings with blobs=true, lfs.sha256).
PROFILES = {
    "lite": {
        "repo": "unsloth/Qwen3.5-2B-GGUF", "revision": "f6d5376be1edb4d416d56da11e5397a961aca8ae",
        "file": "Qwen3.5-2B-Q4_K_M.gguf", "size": 1_280_835_840,
        "sha256": "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223",
        "model": "qwen3.5-2b", "ctx": 4096,
        "en": "Lite: Qwen3.5 2B, for PCs with 8 GB of memory", "it": "Leggero: Qwen3.5 2B, per PC con 8 GB di memoria",
    },
    "standard": {
        "repo": "unsloth/Qwen3.5-4B-GGUF", "revision": "e87f176479d0855a907a41277aca2f8ee7a09523",
        "file": "Qwen3.5-4B-Q4_K_M.gguf", "size": 2_740_937_888,
        "sha256": "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4",
        "model": "qwen3.5-4b", "ctx": 8192,
        "en": "Standard: Qwen3.5 4B, for 16 GB of memory or a 6 GB graphics card",
        "it": "Standard: Qwen3.5 4B, per 16 GB di memoria o una scheda video da 6 GB",
    },
    "performance": {
        "repo": "unsloth/Qwen3.5-9B-GGUF", "revision": "3885219b6810b007914f3a7950a8d1b469d598a5",
        "file": "Qwen3.5-9B-Q4_K_M.gguf", "size": 5_680_522_464,
        "sha256": "03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8",
        "model": "qwen3.5-9b", "ctx": 8192,
        "en": "Performance: Qwen3.5 9B, for a graphics card with 8 GB or more",
        "it": "Prestazioni: Qwen3.5 9B, per una scheda video da 8 GB o piu'",
    },
}
HF_URL = "https://huggingface.co/{repo}/resolve/{revision}/{file}"

# Optional vision projector (--vision, install.ps1 -Vision): lets llama-server look at one screen
# capture for "cosa vedi?" / "what do you see?". Same repo and commit as the profile's model; size and
# lfs.sha256 from the same Hugging Face API listing. Every repo names it mmproj-F16.gguf, so each one is
# kept in its own folder, models\llm\mmproj-<model>\.
MMPROJ = {
    "lite": {"file": "mmproj-F16.gguf", "size": 668_227_264,
             "sha256": "7035e9cb8d7c6a9681d07eef9a364783e86ea4cd73faab2eabb4f43a101830c7"},
    "standard": {"file": "mmproj-F16.gguf", "size": 672_423_616,
                 "sha256": "cd88edcf8d031894960bb0c9c5b9b7e1fea6ebee02b9f7ce925a00d12891f864"},
    "performance": {"file": "mmproj-F16.gguf", "size": 918_166_080,
                    "sha256": "f70dc3509053962b0d0d3ee8a7eacebf5d60aa560cad78254ae8698516ae029f"},
}


def mmproj_relative(profile):
    """Path of the profile's vision projector inside the Lucy folder, as written to llm.json."""
    return "models\\llm\\mmproj-" + PROFILES[profile]["model"] + "\\" + MMPROJ[profile]["file"]


# Windows reports slightly less than the nominal size (a "16 GB" PC shows about 15.8 GB).
MIN_RAM_GB = 6
STANDARD_RAM_GB = 14
STANDARD_VRAM_GB = 6
PERFORMANCE_RAM_GB = 14
PERFORMANCE_VRAM_GB = 8
# llama-server fits as many layers as the card holds by itself (-ngl auto, --fit on are its defaults), so even a
# 2 GB card takes most of the 2B model and processes the prompt several times faster than the CPU alone.
GPU_VRAM_GB = 1.5
PORTS = range(8080, 8090)


def pick_profile(ram_gb, vram_gb=0):
    """Profile name for this much memory (GB), or None when the PC is too small."""
    ram_gb, vram_gb = float(ram_gb or 0), float(vram_gb or 0)
    if ram_gb < MIN_RAM_GB:
        return None
    if vram_gb >= PERFORMANCE_VRAM_GB and ram_gb >= PERFORMANCE_RAM_GB:
        return "performance"
    if ram_gb >= STANDARD_RAM_GB or vram_gb >= STANDARD_VRAM_GB:
        return "standard"
    return "lite"


def pick_build(vram_gb, gpu=True):
    """Vulkan for a graphics card with at least 1.5 GB of its own memory; the CPU build works everywhere."""
    return "vulkan" if gpu and float(vram_gb or 0) >= GPU_VRAM_GB else "cpu"


def inside(root, relative):
    """Resolved path of ``relative`` under ``root``; ValueError if it is absolute or escapes."""
    text = str(relative)
    if not text or ":" in text or text.startswith(("/", "\\")) or "\0" in text:
        raise ValueError(f"Path outside the Lucy folder / Percorso fuori dalla cartella di Lucy: {text}")
    base = Path(root).resolve()
    path = (base / text.replace("\\", "/")).resolve()
    if path == base or base not in path.parents:
        raise ValueError(f"Path outside the Lucy folder / Percorso fuori dalla cartella di Lucy: {text}")
    return path


def free_port(ports=PORTS):
    """First loopback port nobody listens on; llama-server's usual 8080 when possible."""
    for port in ports:
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
            try:
                probe.bind(("127.0.0.1", port))
            except OSError:
                continue
            return port
    raise OSError("No free local port between 8080 and 8089 / Nessuna porta locale libera tra 8080 e 8089")


def config_for(profile, build, port, vision=False):
    spec = PROFILES[profile]
    config = {
        "url": f"http://127.0.0.1:{port}/v1",
        "model": spec["model"],
        "server": "tools\\llama\\llama-server.exe",
        "gguf": "models\\llm\\" + spec["file"],
        "ctx": spec["ctx"],
        "profile": profile,
        "build": build,
    }
    if vision:
        config["mmproj"] = mmproj_relative(profile)
    return config


def write_config(root, config):
    """Atomically write models/llm.json. A hand-made llm.json (no "server") is kept as llm.json.bak."""
    for key in ("server", "gguf", "mmproj"):
        if key in config or key != "mmproj":
            inside(root, config[key])
    models = inside(root, "models")
    models.mkdir(parents=True, exist_ok=True)
    target = models / "llm.json"
    try:
        old = json.loads(target.read_text(encoding="utf-8"))
        if isinstance(old, dict) and "server" not in old:
            shutil.copyfile(target, models / "llm.json.bak")
    except (OSError, ValueError):
        pass
    tmp = models / "llm.json.tmp"
    tmp.write_text(json.dumps(config, indent=2) + "\n", encoding="utf-8")
    os.replace(tmp, target)
    return target


def extract_llama(archive, folder):
    """Unpack the flat llama.cpp ZIP. Only plain file names are written: no folders, no paths."""
    folder = Path(folder)
    if folder.exists():
        shutil.rmtree(folder)
    folder.mkdir(parents=True)
    total = 0
    with zipfile.ZipFile(archive) as bundle:
        for member in bundle.infolist():
            if member.is_dir() or not MEMBER.fullmatch(member.filename) or member.filename.startswith(".."):
                continue
            total += member.file_size
            if total > LLAMA_MAX_UNPACKED:
                raise ValueError("Archive too large / Archivio troppo grande")
            with bundle.open(member) as src, (folder / member.filename).open("wb") as out:
                shutil.copyfileobj(src, out)
    if not (folder / "llama-server.exe").is_file():
        raise ValueError("llama-server.exe missing from the archive / assente dall'archivio")


def install_llama(root, build):
    tools = inside(root, "tools")
    target = tools / "llama"
    stamp = target / "lucy-build.txt"
    wanted = f"{LLAMA_TAG} {build}"
    if stamp.is_file() and (target / "llama-server.exe").is_file() and stamp.read_text().strip() == wanted:
        print(f"llama.cpp {wanted}: already present / gia' presente", flush=True)
        return target
    if target.is_symlink():
        raise ValueError("tools\\llama is a link: remove it first / e' un collegamento: rimuovilo")
    tools.mkdir(parents=True, exist_ok=True)
    size, digest = LLAMA_BUILDS[build]
    archive = install.download(LLAMA_URL.format(tag=LLAMA_TAG, build=build), size, digest, folder=tools)
    staging = tools / "llama.new"
    extract_llama(archive, staging)
    (staging / "lucy-build.txt").write_text(wanted + "\n")
    if target.exists():
        shutil.rmtree(target)
    staging.replace(target)
    archive.unlink()
    print(f"llama.cpp {wanted}: ready / pronto", flush=True)
    return target


def install_model(root, profile):
    spec = PROFILES[profile]
    folder = inside(root, "models/llm")
    folder.mkdir(parents=True, exist_ok=True)
    path = install.download(HF_URL.format(**spec), spec["size"], spec["sha256"], folder=folder)
    # Switching profile: drop the other known models (and their partial downloads) to free the disk.
    for other in PROFILES.values():
        if other["file"] != spec["file"]:
            for stale in (folder / other["file"], folder / (other["file"] + ".part")):
                stale.unlink(missing_ok=True)
    return path


def mmproj_path(root, profile):
    return inside(root, mmproj_relative(profile).replace("\\", "/"))


def has_mmproj(root, profile):
    spec = MMPROJ[profile]
    return install.valid(mmproj_path(root, profile), spec["size"], spec["sha256"])


def install_mmproj(root, profile):
    """Download the profile's vision projector (pinned, SHA-256, resumable); drop the other profiles' ones."""
    spec = dict(PROFILES[profile], **MMPROJ[profile])
    folder = mmproj_path(root, profile).parent
    folder.mkdir(parents=True, exist_ok=True)
    path = install.download(HF_URL.format(**spec), spec["size"], spec["sha256"], folder=folder)
    for other in PROFILES:
        stale = inside(root, "models/llm/mmproj-" + PROFILES[other]["model"])
        if other != profile and stale.is_dir() and not stale.is_symlink():
            shutil.rmtree(stale)
    return path


def needed_bytes(root, profile, build, vision=False):
    spec = PROFILES[profile]
    need = 300_000_000
    if not install.valid(Path(root) / "models" / "llm" / spec["file"], spec["size"], spec["sha256"]):
        need += spec["size"]
    need += 3 * LLAMA_BUILDS[build][0]
    if vision and not has_mmproj(root, profile):
        need += MMPROJ[profile]["size"]
    return need


def detect_ram_gb():
    """Physical memory in GB on Windows (fallback when the installer did not pass it), else 0."""
    if os.name != "nt":
        return 0
    import ctypes

    class Status(ctypes.Structure):
        _fields_ = [("length", ctypes.c_ulong), ("load", ctypes.c_ulong), ("total", ctypes.c_ulonglong),
                    ("avail", ctypes.c_ulonglong), ("page", ctypes.c_ulonglong), ("availpage", ctypes.c_ulonglong),
                    ("virtual", ctypes.c_ulonglong), ("availvirtual", ctypes.c_ulonglong),
                    ("extended", ctypes.c_ulonglong)]
    status = Status()
    status.length = ctypes.sizeof(Status)
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
        return 0
    return status.total / (1 << 30)


def confirm(question):
    # The prompt ends with a newline: PowerShell shows a native program's output line by line.
    print(question + " [Y/n] / [S/n]", flush=True)
    try:
        answer = input().strip().lower()
    except EOFError:
        return False
    return answer in ("", "s", "si", "y", "yes")


def main(argv=None, root=None):
    parser = argparse.ArgumentParser(description="LucyAI optional local model / modello locale facoltativo")
    parser.add_argument("--ram-gb", type=float, default=None)
    parser.add_argument("--vram-gb", type=float, default=0)
    parser.add_argument("--gpu", action="store_true", help="a graphics card with Vulkan drivers is present")
    parser.add_argument("--profile", choices=sorted(PROFILES))
    parser.add_argument("--cpu-only", action="store_true")
    parser.add_argument("--yes", action="store_true", help="do not ask for confirmation")
    parser.add_argument("--vision", action="store_true",
                        help="also download the vision projector (mmproj) for 'what do you see?'")
    args = parser.parse_args(argv)
    root = Path(root or ROOT)
    ram = args.ram_gb if args.ram_gb is not None else detect_ram_gb()
    print(f"Memory / Memoria: {ram:.1f} GB, graphics card / scheda video: {args.vram_gb:.1f} GB", flush=True)
    profile = args.profile or pick_profile(ram, args.vram_gb)
    if profile is None:
        print("This PC has less than 8 GB of memory: the local model would be too slow. Lucy works without it.\n"
              "Questo PC ha meno di 8 GB di memoria: il modello locale sarebbe troppo lento. Lucy funziona anche senza.",
              flush=True)
        return 3
    build = "cpu" if args.cpu_only else pick_build(args.vram_gb, args.gpu)
    spec = PROFILES[profile]
    # A projector downloaded earlier stays in use on later runs, also without --vision.
    vision = args.vision or has_mmproj(root, profile)
    total_gb = (spec["size"] + LLAMA_BUILDS[build][0] + (MMPROJ[profile]["size"] if vision else 0)) / 1e9
    print(f"\n  {spec['en']}\n  {spec['it']}\n  llama.cpp {LLAMA_TAG} ({'Vulkan GPU' if build == 'vulkan' else 'CPU'})", flush=True)
    if vision:
        print("  + vision / visione: mmproj-F16.gguf", flush=True)
    print(f"  Download: about {total_gb:.1f} GB / circa {total_gb:.1f} GB", flush=True)
    free = shutil.disk_usage(root).free
    need = needed_bytes(root, profile, build, vision)
    if free < need:
        print(f"Not enough disk space: {free / 1e9:.1f} GB free, {need / 1e9:.1f} GB needed.\n"
              f"Spazio su disco insufficiente: {free / 1e9:.1f} GB liberi, ne servono {need / 1e9:.1f}.", flush=True)
        return 1
    if not args.yes and not confirm("\nContinue? / Continuo?"):
        print("Cancelled / Annullato.", flush=True)
        return 4
    install_llama(root, build)
    install_model(root, profile)
    if vision:
        install_mmproj(root, profile)
    path = write_config(root, config_for(profile, build, free_port(), vision))
    print(f"\nReady / Pronto: {path}\nTo turn it off delete models\\llm.json. / Per disattivarlo elimina models\\llm.json.",
          flush=True)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        print("ERROR / ERRORE:", error, file=sys.stderr, flush=True)
        sys.exit(1)
