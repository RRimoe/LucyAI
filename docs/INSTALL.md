# Installing LucyAI: details for advanced users

**English** · Italian summary below.

Most people only need the steps in the [README](../README.md#try-it-on-windows): extract the release ZIP and double-click **Install.cmd** (or **Installa.cmd**). This page explains what the installer does and how to adapt it.

## What the installer does

`Install.cmd` and `Installa.cmd` run `scripts\install.ps1` with Windows PowerShell 5.1 (`-NoProfile -ExecutionPolicy Bypass`, for this process only). The steps:

1. **Check Windows**: Windows 10 or 11, 64-bit, .NET Framework 4.8, a writable folder that is not a temporary ZIP preview, about 3 GB free.
2. **Desktop app**: `bin\LucyAI.exe` is compiled with `build.cmd` only if it is missing or the sources changed. `bin\LucyAI.stamp` holds a SHA-256 fingerprint of `src\*` and `build.cmd`. Release ZIPs ship a prebuilt executable with its stamp, so nothing is compiled.
3. **Offline speech**:
   - downloads [uv](https://github.com/astral-sh/uv) (pinned version, Windows x64 ZIP) into `tools\uv.exe` and checks its SHA-256 against both the published `.sha256` file and the value pinned in the script;
   - installs a private CPython 3.12 into `.python` with `uv python install --no-bin --no-registry` and `--python-preference only-managed`;
   - creates the virtual environment `.voice` (Lucy and the panel start `.voice\Scripts\python.exe`);
   - installs the libraries with `uv pip sync --require-hashes voice\requirements-windows.lock`;
   - downloads the models with `voice\install.py` (resumable, exact size and SHA-256 for each file);
   - runs the self-test `voice\worker.py --check`, which writes `models\ready`.
4. **Shortcuts**: `LucyAI.lnk` on the Desktop and in the Start menu of the current user.
5. **Start Lucy**.

If the speech step fails, Lucy is still installed and started (exit code 2); run the installer again to resume. Every step is idempotent: a second run reuses what is already valid.

### Switches

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 [switches]
```

| Switch | Effect |
| --- | --- |
| `-SkipVoice` | Desktop app, shortcuts and launch only |
| `-VoiceOnly` | Speech only (what `InstallaVoce.cmd` / `InstallVoice.cmd` and the tray menu run) |
| `-Test` | Non-interactive: no shortcuts, no launch, stop at the first error (`Install.cmd test`) |
| `-NoShortcuts`, `-NoLaunch` | Skip one of the last two steps |
| `-SystemPython` | Do not use uv: keep an existing compatible `.voice` or create it from `py -3.12`, `-3.11` or `-3.13` |

## Where files live

Everything is inside the Lucy folder:

| Path | Content |
| --- | --- |
| `bin\` | `LucyAI.exe`, `LucyAI.stamp`, optional `lucy-panel.exe` |
| `tools\uv.exe` | uv |
| `.python\` | private Python managed by uv |
| `.voice\` | virtual environment with the speech libraries |
| `.uv-cache\` | uv download and package cache (safe to delete) |
| `models\` | Silero VAD, Parakeet, Kokoro and `ready` |

Outside the folder the installer creates only the two `LucyAI.lnk` shortcuts. It sets uv variables (`UV_PYTHON_INSTALL_DIR`, `UV_CACHE_DIR`, `UV_PYTHON_PREFERENCE=only-managed`, `UV_PYTHON_INSTALL_REGISTRY=0`, `UV_NO_CONFIG=1`, ...) for its own process only. It never changes PATH, the registry, user or system environment variables, or any Python installed on the PC.

**Uninstall**: quit Lucy from the tray, delete the folder and the two shortcuts.

## Network

Downloads come from `github.com` (uv, Python builds from `astral-sh/python-build-standalone`, models, release assets on `objects.githubusercontent.com` / `release-assets.githubusercontent.com`) and from `pypi.org` / `files.pythonhosted.org` (libraries). The Windows proxy settings are used; when a system proxy is configured it is passed to uv and Python as `HTTPS_PROXY` unless that variable is already set. uv uses the Windows certificate store (`UV_SYSTEM_CERTS=1`), so TLS inspection proxies with a company root certificate work. Proxies that require NTLM-only authentication are not supported by uv: set `HTTPS_PROXY=http://user:password@proxy:port` in the console first, or use the offline install. To get Python from another mirror set `UV_PYTHON_INSTALL_MIRROR`; for a private package index set `UV_INDEX_URL`.

## Update

- Release ZIP: quit Lucy, extract the new ZIP over the existing folder (replace files), run `Installa.cmd`. Models, `.python`, `.voice` and `tools` are kept; libraries are synchronized to the new lock and the self-test runs again.
- One-liner: run the same `irm ... | iex` command again; it overwrites the program files in `%LOCALAPPDATA%\LucyAI` (or `LUCYAI_DIR`) and keeps the rest.
- Git clone: `git pull`, then `Installa.cmd` (it recompiles when the sources changed).

If you move or rename the Lucy folder, run `Installa.cmd` again: the virtual environment stores absolute paths and is recreated, mostly from the local cache. If speech still fails, delete `.voice` and `.python` and run it once more.

## Offline install

Option A, copy a working install: run the installer on a PC with internet, quit Lucy, then copy the whole folder (including `tools`, `.python`, `.voice`, `.uv-cache` and `models`) to the offline PC, preferably to the same path. If the path differs, run `Installa.cmd` there with uv in offline mode:

```
set UV_OFFLINE=1
Installa.cmd
```

Option B, models only: put the files `silero_vad.onnx`, `sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2`, `kokoro-v1.0.onnx` and `voices-v1.0.bin` (from the URLs in `voice\install.py`) into `models\`. The installer verifies their SHA-256 and does not download them again.

## Using your own Python

The speech worker supports 64-bit CPython 3.10 to 3.13 (`requires-python = ">=3.10,<3.14"` in `pyproject.toml`; kokoro-onnx 0.6.1 does not support 3.14+). If uv cannot be downloaded, the installer falls back to `py -3.12`, `-3.11` or `-3.13` automatically. To always use your own interpreter:

```
py -3.12 -m venv .voice
.voice\Scripts\python.exe -m pip install --require-hashes -r voice\requirements-windows.lock
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -SystemPython
```

With Python 3.10, 3.11 or 3.13 use `-r voice\requirements.txt` (same pins, no hashes). `-SystemPython` keeps an existing compatible `.voice`; without it the installer replaces a `.voice` that is not based on the private Python.

## Maintainers

- Pins live in `pyproject.toml` and `voice/requirements.txt` (kept identical, checked by `tests/test_install.py`). After changing them regenerate the Windows lock:

  ```
  uv pip compile voice/requirements.txt --python-platform x86_64-pc-windows-msvc --python-version 3.12 --generate-hashes -o voice/requirements-windows.lock
  ```

- sherpa-onnx stays on 1.12.x: 2.x changed the `VoiceActivityDetector` API that `voice/worker.py` uses.
- To bump uv, change `$UvVersion` and `$UvSha256` in `scripts/install.ps1` (the hash is in the release's `uv-x86_64-pc-windows-msvc.zip.sha256`).
- Model sizes and SHA-256 are in `MODELS` in `voice/install.py`.
- Pushing a `v*` tag runs `.github/workflows/release.yml`: tests, `build.cmd test`, packaging of `LucyAI-<version>-windows.zip` (tracked files plus `bin\LucyAI.exe` and its stamp) with a `.sha256`, attached to the GitHub Release.

## Riepilogo in italiano

- **Installa.cmd** fa tutto: controlla Windows, prepara `bin\LucyAI.exe`, scarica uv (versione fissata, SHA-256 verificato) in `tools\`, un Python 3.12 privato in `.python`, crea `.voice`, installa le librerie con hash verificati, scarica i modelli (con ripresa e SHA-256), esegue il test delle voci, crea i collegamenti e avvia Lucy.
- Il Python di sistema, il PATH e il registro non vengono mai toccati. Disinstallazione: elimina la cartella e i due collegamenti.
- Se uv non si scarica, l'installazione prova `py -3.12`, `-3.11` o `-3.13` già presenti. Con `-SystemPython` usa sempre il tuo Python (3.10-3.13, 64 bit).
- Aggiornamento: estrai il nuovo ZIP sopra la cartella e riapri Installa.cmd; modelli e Python privato restano.
- Offline: copia l'intera cartella da un PC già installato, oppure metti i quattro file dei modelli in `models\`; con `set UV_OFFLINE=1` uv usa solo la cache locale.
- Proxy: vengono usate le impostazioni di Windows e i certificati di Windows. Servono `github.com`, `pypi.org` e `files.pythonhosted.org`.
