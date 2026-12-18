"""Prepare the local worker without installing packages into the user's Python."""
from pathlib import Path
import subprocess
import sys
import venv

ROOT = Path(__file__).resolve().parents[1]
ENV = ROOT / ".voice"
PYTHON = ENV / "Scripts" / "python.exe"


def supported(version, maxsize):
    return version[:2] >= (3, 12) and maxsize > 2**32


def run(*args):
    subprocess.run([str(PYTHON), "-I", *args], cwd=ROOT, check=True)


def setup():
    if ENV.exists():
        if ENV.is_symlink() or ENV.is_junction() or not (ENV / "pyvenv.cfg").is_file():
            raise SystemExit("Check .voice before installing / Controlla la cartella .voice")
        try:
            run("-c", "import sys; sys.exit(not (sys.prefix != sys.base_prefix and "
                "sys.version_info >= (3,12) and sys.maxsize > 2**32))")
        except (OSError, subprocess.CalledProcessError):
            backup = ROOT / ".voice.previous"
            if backup.exists():
                raise SystemExit("Move .voice.previous first / Sposta prima .voice.previous")
            ENV.rename(backup)
            print("Backup: .voice.previous", flush=True)
    if not ENV.exists():
        venv.create(ENV, with_pip=True)
    run("-c", "import sys; print('LucyAI Python', sys.version)")
    run("-m", "pip", "install", "--disable-pip-version-check", "--only-binary=:all:",
        "-r", "voice/requirements.txt")
    run("-m", "pip", "check")
    run("voice/install.py")
    run("voice/worker.py", "--check")


if __name__ == "__main__":
    if not supported(sys.version_info, sys.maxsize):
        sys.exit(1)
    if "--probe" not in sys.argv:
        setup()
