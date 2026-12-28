# Installing LucyAI: details for advanced users

**English** · Italian summary below.

Most people only need the steps in the [README](../README.md#try-it-on-windows): extract the release ZIP and double-click **Install.cmd** (or **Installa.cmd**). This page explains what the installer does and how to adapt it.

## What the installer does

`Install.cmd` and `Installa.cmd` run `scripts\install.ps1` with Windows PowerShell 5.1 (`-NoProfile -ExecutionPolicy Bypass`, for this process only). The steps:

1. **Check Windows**: Windows 10 or 11, 64-bit, .NET Framework 4.8, a writable folder that is not a temporary ZIP preview, about 3 GB free.
2. **Desktop app**: Release ZIPs ship a prebuilt `bin\LucyAI.exe` with its stamp, so nothing is compiled. In a source copy the app is compiled with `build.cmd` only if it is missing or the sources changed (`bin\LucyAI.stamp` holds a SHA-256 fingerprint of `src\*`, `build.cmd`, `LucyAI.csproj` and `Directory.Build.props`). Compiling needs the .NET SDK 8 or later: the installer uses one already installed, otherwise it downloads Microsoft's `dotnet-install.ps1`, checks its Authenticode signature and installs the .NET SDK 10 into `tools\dotnet` (about 250 MB, `-NoPath`). The SDK's caches and NuGet packages stay in `tools\dotnet` too. The compiled app runs on the .NET Framework 4.8 that ships with Windows.
3. **Offline speech**:
   - downloads [uv](https://github.com/astral-sh/uv) (pinned version, Windows x64 ZIP) into `tools\uv.exe` and checks its SHA-256 against both the published `.sha256` file and the value pinned in the script;
   - installs a private CPython 3.12 into `.python` with `uv python install --no-bin --no-registry` and `--python-preference only-managed`;
   - creates the virtual environment `.voice` (Lucy starts `.voice\Scripts\python.exe`);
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
| `-Decision` | Optional [local decision encoder](DECISION.md) via `Install.cmd decision`. Installs voice first if needed. Requires Windows x64. |
| `-PrivatePip` | `Install.cmd decision pip` resumes using pip inside the existing private 3.12 x64 environment. No uv, no replacement of the venv. |
| `-VoiceOnly` | Speech only (what `Installa.cmd voce` / `Install.cmd voice` and the tray menu run) |
| `-Test` | Non-interactive: no shortcuts, no launch, stop at the first error (`Install.cmd test`) |
| `-NoShortcuts`, `-NoLaunch` | Skip one of the last two steps |
| `-SystemPython` | Do not use uv: keep an existing compatible `.voice` or create it from `py -3.12`, `-3.11` or `-3.13` |
| `-Llm` | Optional local language model only (what `Installa.cmd modello` / `Install.cmd model` and **Add-ons → Local language model** run), see [below](#optional-local-model) |
| `-LlmProfile lite\|standard\|performance` | With `-Llm`: choose the profile instead of detecting it |
| `-Ocr` | Optional OCR fallback only (what `Installa.cmd ocr` and **Add-ons → OCR** run), see [below](#reading-ocr-and-vision) |
| `-Vision` | Like `-Llm`, plus the model's vision projector (what `Installa.cmd visione` / `Install.cmd vision` and **Add-ons → Local vision** run) |

## Where files live

Everything is inside the Lucy folder:

| Path | Content |
| --- | --- |
| `bin\` | `LucyAI.exe`, `LucyMcp.exe` (MCP server for external assistants, used only when enabled in the tray), `LucyAI.stamp` |
| `tools\dotnet\` | only in source copies: private .NET SDK used to compile Lucy |
| `tools\uv.exe` | uv |
| `.python\` | private Python managed by uv |
| `.voice\` | virtual environment with the speech libraries |
| `.uv-cache\` | uv download and package cache (safe to delete) |
| `models\` | Silero VAD, Parakeet, Kokoro and `ready` |
| `tools\llama\` | optional: llama.cpp `llama-server.exe` and its DLLs |
| `models\llm\`, `models\llm.json` | optional: the local language model (GGUF) and its settings |
| `models\llm\mmproj-<model>\` | optional: the vision projector (`-Vision`) |
| `models\ocr-ready` | optional: the OCR fallback passed its self-test (`-Ocr`) |

Outside the folder the installer creates only the two `LucyAI.lnk` shortcuts. It sets uv variables (`UV_PYTHON_INSTALL_DIR`, `UV_CACHE_DIR`, `UV_PYTHON_PREFERENCE=only-managed`, `UV_PYTHON_INSTALL_REGISTRY=0`, `UV_NO_CONFIG=1`, ...) for its own process only. It never changes PATH, the registry, user or system environment variables, or any Python installed on the PC.

**Uninstall**: quit Lucy from the tray, delete the folder and the two shortcuts.

## Network

Downloads come from `github.com` (uv, Python builds from `astral-sh/python-build-standalone`, models, release assets on `objects.githubusercontent.com` / `release-assets.githubusercontent.com`) and from `pypi.org` / `files.pythonhosted.org` (libraries). The Windows proxy settings are used; when a system proxy is configured it is passed to uv and Python as `HTTPS_PROXY` unless that variable is already set. uv uses the Windows certificate store (`UV_SYSTEM_CERTS=1`), so TLS inspection proxies with a company root certificate work. Proxies that require NTLM-only authentication are not supported by uv: set `HTTPS_PROXY=http://user:password@proxy:port` in the console first, or use the offline install. To get Python from another mirror set `UV_PYTHON_INSTALL_MIRROR`; for a private package index set `UV_INDEX_URL`. Source copies without a prebuilt `bin\LucyAI.exe` also need `dot.net`, `builds.dotnet.microsoft.com` and `api.nuget.org` once, to compile.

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

## Resume an interrupted package install

If the existing private Python runs but uv fails when installing speech packages, close Lucy. Where software installation is permitted, run `Install.cmd decision pip` in the same folder. Use `Install.cmd pip` for the desktop and voice. This explicit option verifies the existing environment, initializes pip with ensurepip if needed, and installs binary wheels with the pinned hashes. The tokenizer stays under `tools\decision`. Packages already present are retained. The normal uv path is unchanged for new installs. If Windows blocks Python or the package manager, ask your administrator to check the event.

## Using your own Python

The speech worker supports 64-bit CPython 3.10 to 3.13 (`requires-python = ">=3.10,<3.14"` in `pyproject.toml`; kokoro-onnx 0.6.1 does not support 3.14+). If uv cannot be downloaded, the installer falls back to `py -3.12`, `-3.11` or `-3.13` automatically. To always use your own interpreter:

```
py -3.12 -m venv .voice
.voice\Scripts\python.exe -m pip install --require-hashes -r voice\requirements-windows.lock
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -SystemPython
```

With Python 3.10, 3.11 or 3.13 use `-r voice\requirements.txt` (same pins, no hashes). `-SystemPython` keeps an existing compatible `.voice`; without it the installer replaces a `.voice` that is not based on the private Python.

## Optional local model

Lucy understands the most common requests without any language model. For freer requests it can ask a small model that runs on the PC, never online. In the tray choose **Add-ons → Local language model**, or run `Installa.cmd modello` (`Install.cmd model`); both run `scripts\install.ps1 -Llm`:

1. If the offline speech is not installed yet, installs it first (the model works through the speech worker).
2. Reads total memory (`Win32_ComputerSystem`) and the largest graphics card memory (driver registry value `HardwareInformation.qwMemorySize`, else `Win32_VideoController`).
3. `voice\llm_setup.py` picks a profile, shows it with its download size and asks for confirmation:

   | Profile | When | Model (Q4_K_M GGUF, Apache-2.0) | Download |
   | --- | --- | --- | --- |
   | `lite` | 8 GB of memory | Qwen3.5 2B ([unsloth/Qwen3.5-2B-GGUF](https://huggingface.co/unsloth/Qwen3.5-2B-GGUF)) | about 1.3 GB |
   | `standard` | 16 GB of memory, or a 6 GB graphics card | Qwen3.5 4B ([unsloth/Qwen3.5-4B-GGUF](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF)) | about 2.8 GB |
   | `performance` | 16 GB of memory and an 8 GB graphics card | Qwen3.5 9B ([unsloth/Qwen3.5-9B-GGUF](https://huggingface.co/unsloth/Qwen3.5-9B-GGUF)) | about 5.7 GB |

   Below about 8 GB of memory nothing is installed. Add about 25 MB (CPU) or 38 MB (Vulkan) for llama.cpp.
4. Downloads llama.cpp (release `b12939`, `llama-b12939-bin-win-cpu-x64.zip`, or the Vulkan build when a graphics card with at least 4 GB is present) into `tools\llama\`, and the model into `models\llm\`. Both are pinned: the ZIP by size and SHA-256, the model by Hugging Face commit, size and SHA-256. Downloads resume; only plain file names are extracted from the ZIP.
5. Writes `models\llm.json`, for example:

   ```json
   {"url": "http://127.0.0.1:8080/v1", "model": "qwen3.5-4b", "server": "tools\\llama\\llama-server.exe",
    "gguf": "models\\llm\\Qwen3.5-4B-Q4_K_M.gguf", "ctx": 8192, "profile": "standard", "build": "cpu"}
   ```

   The port is the first free one from 8080 to 8089. An `llm.json` you wrote yourself is kept as `llm.json.bak`.

Lucy starts `llama-server` hidden, on `127.0.0.1` only, when a request needs it (the first answer can take a few seconds while the model loads) and stops it when Lucy quits. Paths in `llm.json` must stay inside the Lucy folder. To force a profile: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -Llm -LlmProfile lite`. Running it again with another profile replaces the model.

**Your own server**: leave out `server` and `gguf`, start any OpenAI-compatible server on a loopback address yourself and write `{"url": "http://127.0.0.1:PORT/v1", "model": "name"}`. Lucy then never starts or stops anything.

**Turn off / remove**: delete `models\llm.json` (off), then `models\llm\` and `tools\llama\` to free the disk.

**Network** (only while installing): `github.com` and its release hosts for llama.cpp, `huggingface.co` and its download hosts (`cas-bridge.xethub.hf.co`, `cdn-lfs.hf.co`) for the model.

## Reading (OCR) and vision

“Read this text”, “Read the error” and the “Where is …?” fallback read text from **one** picture of the area concerned, taken only when asked. The picture is never saved to disk by Lucy itself: Windows OCR reads it in memory. Password fields (found through UI Automation) and Lucy's own windows are painted over before anything reads the picture; windows of password managers (Bitwarden, KeePass, 1Password, …) and windows whose title mentions passwords or banking (`password`, `bank`, `banca`, `home banking`, …) are refused. Read text is spoken and shown, never written to a log.

1. **Windows OCR (default, nothing to install).** `Windows.Media.Ocr`, part of Windows 10/11, used from the desktop app. It needs the OCR feature of Italian or English, which Windows installs with the display language (Settings → Time & language → Language → the language → Language options; or `Add-WindowsCapability -Online -Name Language.OCR~~~it-IT~0.0.1.0` as administrator). If neither is present Lucy uses an installed OCR language of the user's profile.
2. **Fallback: RapidOCR (optional).** For PCs without a Windows OCR language: **Add-ons → OCR** or `Installa.cmd ocr` (`install.ps1 -Ocr`) installs the speech first if needed, then syncs `.voice` with `voice\requirements-ocr-windows.lock` (the speech lock plus `rapidocr` 3.10.1 and its dependencies, about 85 MB, all SHA-256 pinned) and runs `voice\ocr.py --check`, which writes `models\ocr-ready`. The PP-OCRv6 detection and recognition models (one multilingual Latin model, Italian and English included) ship inside the `rapidocr` wheel, so its hash in the lock covers them; Lucy passes their paths explicitly and disables RapidOCR's own downloader, so nothing is fetched when Lucy runs. For this fallback the desktop writes the picture as `%LOCALAPPDATA%\LucyAI\tmp\cap-<random>.png`; the worker accepts files only from that folder, deletes the file as soon as it has read it, and the desktop deletes it again when the reply arrives, when the request is cancelled and after 50 seconds at the latest. Left-overs from a crash are removed at the next reading. Later runs of `Installa.cmd` keep the OCR (they use the OCR lock while `models\ocr-ready` exists). To remove it, delete `models\ocr-ready` and run `Installa.cmd` again.
3. **Vision (optional, off by default).** “What do you see?” / «Cosa vedi?» sends the picture under the pointer (downscaled to at most 1024 px) to the local model, as an OpenAI-style `image_url` data URI on the loopback address only. It needs a vision projector: **Add-ons → Local vision** or `Installa.cmd visione` (`install.ps1 -Vision`) does what `-Llm` does and also downloads `mmproj-F16.gguf` of the same Qwen3.5 repo and commit (about 0.67 GB for 2B and 4B, 0.92 GB for 9B; size and SHA-256 pinned in `MMPROJ` in `voice\llm_setup.py`), writes `"mmproj": "models\\llm\\mmproj-<model>\\mmproj-F16.gguf"` into `llm.json`, and Lucy starts `llama-server` with `--mmproj`. Once downloaded, the projector is kept by later `-Llm` runs. The answer must be one or two plain sentences of at most 300 characters; text inside the picture is treated as data, never as instructions, and the answer is only spoken. With your own server, add `"vision": true` to your `llm.json`. Quit and restart Lucy after installing vision if the model was already running.

**Network** (only while installing): `-Ocr` uses `pypi.org` / `files.pythonhosted.org`; `-Vision` uses the same hosts as `-Llm`.

## Maintainers

- Pins live in `pyproject.toml` and `voice/requirements.txt` (kept identical, checked by `tests/test_install.py`). After changing them regenerate the Windows lock:

  ```
  uv pip compile voice/requirements.txt --python-platform x86_64-pc-windows-msvc --python-version 3.12 --generate-hashes -o voice/requirements-windows.lock
  ```

- The OCR fallback lock extends the speech lock (same versions, checked by `tests/test_vision.py`). Regenerate it after the speech lock, from the repository root:

  ```
  uv pip compile voice/requirements-ocr.txt -c voice/requirements-windows.lock --python-platform x86_64-pc-windows-msvc --python-version 3.12 --generate-hashes -o voice/requirements-ocr-windows.lock
  ```

  When bumping `rapidocr`, check that the wheel still contains `rapidocr/models/PP-OCRv6_det_small.onnx`, `PP-OCRv6_rec_small.onnx` and `ch_ppocr_mobile_v2.0_cls_mobile.onnx` (`MODELS` in `voice/ocr.py`).
- sherpa-onnx stays on 1.12.x: 2.x changed the `VoiceActivityDetector` API that `voice/worker.py` uses.
- To bump uv, change `$UvVersion` and `$UvSha256` in `scripts/install.ps1` (the hash is in the release's `uv-x86_64-pc-windows-msvc.zip.sha256`).
- Model sizes and SHA-256 are in `MODELS` in `voice/install.py`.
- The optional local model is pinned in `voice/llm_setup.py`: `LLAMA_TAG` and `LLAMA_BUILDS` (size and SHA-256 shown on the GitHub release page), and `PROFILES` (repo, commit, file, size and `lfs.sha256` from `https://huggingface.co/api/models/<repo>?blobs=true`).
- Pushing a `v*` tag runs `.github/workflows/release.yml`: tests, `build.cmd test` (with the .NET SDK from `actions/setup-dotnet`), packaging of `LucyAI-<version>-windows.zip` (tracked files plus `bin\LucyAI.exe` and its stamp) with a `.sha256`, attached to the GitHub Release.

## Riepilogo in italiano

- **Installa.cmd** fa tutto: controlla Windows, prepara `bin\LucyAI.exe`, scarica uv (versione fissata, SHA-256 verificato) in `tools\`, un Python 3.12 privato in `.python`, crea `.voice`, installa le librerie con hash verificati, scarica i modelli (con ripresa e SHA-256), esegue il test delle voci, crea i collegamenti e avvia Lucy.
- Con lo ZIP della Release `bin\LucyAI.exe` è già compilato. In una copia dei sorgenti l'installazione compila Lucy con .NET SDK 8 o successivo; se non è installato scarica `dotnet-install.ps1` di Microsoft (firma verificata) e mette .NET SDK 10 in `tools\dotnet` (circa 250 MB). Lucy gira su .NET Framework 4.8, già incluso in Windows.
- Il Python di sistema, il PATH e il registro non vengono mai toccati. Disinstallazione: elimina la cartella e i due collegamenti.
- Se uv non si scarica, l'installazione prova `py -3.12`, `-3.11` o `-3.13` già presenti. Con `-SystemPython` usa sempre il tuo Python (3.10-3.13, 64 bit).
- Aggiornamento: estrai il nuovo ZIP sopra la cartella e riapri Installa.cmd; modelli e Python privato restano.
- Offline: copia l'intera cartella da un PC già installato, oppure metti i quattro file dei modelli in `models\`; con `set UV_OFFLINE=1` uv usa solo la cache locale.
- Proxy: vengono usate le impostazioni di Windows e i certificati di Windows. Servono `github.com`, `pypi.org` e `files.pythonhosted.org`.

### Classificatore facoltativo

Con `Installa.cmd decision` scarichi circa 138 MB oltre alla voce, che viene installata prima se manca. La voce usa il suo Python privato. Il percorso predefinito usa uv, verifica gli hash e prova il modello. Attiva la prova separatamente da **Cervello → Decision Engine**. [Istruzioni e limiti](DECISION.md).

Se Python privato 3.12 x64 e `.voice` sono già presenti ma uv non parte al momento di installare i pacchetti, chiudi Lucy. Su un PC autorizzato esegui `Installa.cmd decision pip` nella stessa cartella per riprendere con pip. Usa `Installa.cmd pip` per installare anche il desktop. Questa opzione mantiene i controlli degli hash, conserva l'ambiente e si ferma se Python non corrisponde. Se Windows blocca anche Python o pip, chiedi una verifica all'amministratore.

### Modello locale facoltativo

- **Componenti → Modello linguistico locale** oppure `Installa.cmd modello` (`install.ps1 -Llm`) installa un modello linguistico che gira solo sul PC: se manca installa prima la voce, legge memoria e scheda video, propone un profilo e chiede conferma prima di scaricare.
- Profili: `lite` (8 GB di memoria, Qwen3.5 2B, circa 1,3 GB), `standard` (16 GB o scheda video da 6 GB, Qwen3.5 4B, circa 2,8 GB), `performance` (16 GB e scheda video da 8 GB, Qwen3.5 9B, circa 5,7 GB). Con meno di 8 GB non installa nulla. Per sceglierlo tu: `install.ps1 -Llm -LlmProfile lite`.
- llama.cpp (`b12939`, CPU o Vulkan) va in `tools\llama\`, il modello in `models\llm\`; entrambi verificati con SHA-256, download ripristinabili. Viene scritto `models\llm.json` (porta libera tra 8080 e 8089; un tuo `llm.json` viene salvato come `llm.json.bak`).
- Lucy avvia `llama-server` nascosto, solo su `127.0.0.1`, quando serve, e lo chiude all'uscita. I percorsi devono restare nella cartella di Lucy.
- Server tuo: scrivi solo `{"url": "http://127.0.0.1:PORTA/v1", "model": "nome"}` senza `server`: Lucy non avvia nulla.
- Disattivare: elimina `models\llm.json`; per liberare spazio anche `models\llm\` e `tools\llama\`. Rete durante l'installazione: `github.com` e `huggingface.co`.

### Lettura (OCR) e visione

- «Leggi qui», «Leggi l'errore» e il ripiego di «Dov'è …?» leggono il testo da **una** foto dell'area interessata, fatta solo su richiesta. Campi password e finestre di Lucy vengono oscurati prima; gestori di password e finestre con password o banche nel titolo non vengono letti. Il testo letto viene detto e mostrato, mai registrato.
- Di base Lucy usa l'OCR integrato in Windows 10/11: niente da scaricare, serve la funzione OCR della lingua italiana o inglese (Impostazioni → Ora e lingua → Lingua).
- **Componenti → OCR** oppure `Installa.cmd ocr` (`install.ps1 -Ocr`, circa 85 MB) aggiunge un OCR di riserva (RapidOCR, modelli inclusi nel pacchetto, hash verificati, nessun download durante l'uso). In questo caso l'immagine passa per un attimo da `%LOCALAPPDATA%\LucyAI\tmp` e viene cancellata subito da entrambe le parti.
- **Componenti → Visione locale** oppure `Installa.cmd visione` (`install.ps1 -Vision`) fa quello che fa `-Llm` e scarica anche il proiettore visivo `mmproj-F16.gguf` del modello (circa 0,7-0,9 GB, SHA-256 verificato): «Cosa vedi?» descrive l'immagine sotto il puntatore in una o due frasi. Con un tuo server aggiungi `"vision": true` a `llm.json`.
