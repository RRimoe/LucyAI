<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, a little desktop cat"></p>

# LucyAI · 0.7.1

**English** · [Italiano](README.it.md)

Lucy identifies controls under your pointer and answers a small set of spoken questions in English and Italian. Speech runs on the PC. This preview uses Windows UI Automation and local speech models. In the optional **Act** mode it can also press a button, open an app or handle windows for you, always under the safety rules below. Free-form chat is outside this release.

## Try it on Windows

1. Close the previous version from the tray. Download **LucyAI-…-windows.zip** from [Releases](https://github.com/RRimoe/LucyAI/releases/latest) (or the [source ZIP](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip); the installer then also downloads the .NET SDK, about 250 MB, to compile Lucy). Right-click it, choose **Extract All** and pick a folder of yours, such as Documents. You need Windows 10 or 11, 64-bit, with .NET Framework 4.8 (already included in current Windows).
2. Double-click **Install.cmd** (**Installa.cmd** is the same in Italian). It checks Windows, prepares Lucy, downloads the offline speech (about 1 GB from GitHub and PyPI, about 3 GB of disk), runs a four-voice self-test, adds **LucyAI** to the Desktop and Start menu and starts Lucy. No administrator rights. **No Python to install**: Lucy downloads its own private Python into its folder and never uses or changes the Python already on your PC, whatever its version. If the download stops, run Install.cmd again: it resumes. Without the manual ZIP, the same install runs from PowerShell: `powershell -c "irm https://raw.githubusercontent.com/RRimoe/LucyAI/main/scripts/bootstrap.ps1 | iex"` (installs into `%LOCALAPPDATA%\LucyAI`).
3. Bring Calculator to the front, point at **7** and press **Ctrl + Alt + L**. Look for the outline and button name. Without the model pack, Lucy can use an installed English or Italian Windows SAPI voice. The visual display works independently.
4. Later, start Lucy from the **LucyAI** shortcut. To add or repair only the speech part, choose **Add-ons / Componenti → Offline speech** in the tray menu (or run `Install.cmd voice`). The same menu installs the optional OCR, local language model and vision.
5. Press **Ctrl + Alt + V** and wait for **Listening** before asking “What button is this?” Keep the pointer over the control until the reply. The first request loads the models and may take a few seconds.

If something goes wrong:

- **Windows protected your PC** (SmartScreen): the script and executable are unsigned. Choose **More info → Run anyway** only for files downloaded from this repository.
- **Antivirus**: some products slow down or block the download of `tools\uv.exe` or Python. Allow the Lucy folder, then run Install.cmd again.
- **Proxy or firewall**: the installer uses the Windows proxy settings. `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`, `pypi.org` and `files.pythonhosted.org` must be reachable.
- **Disk space**: keep about 3 GB free on the drive with the Lucy folder.
- **Uninstall**: quit Lucy from the tray, delete the Lucy folder and the two LucyAI shortcuts. Nothing else is changed: no registry entries, no PATH changes, no system Python.

Details for advanced users (offline install, updates, your own Python): [docs/INSTALL.md](docs/INSTALL.md).

Right-click Lucy near the clock and open **Lingua / Language** to switch languages. Lucy starts in Italian on Italian Windows and English elsewhere. The selected language controls replies and UI. Both sets of commands work in either mode. App-provided labels stay in their original language. Lucy remembers your choices (language, voice, mode, position) in `%APPDATA%\LucyAI\settings.json`.

| Action | Shortcut or phrase |
| --- | --- |
| Identify a control | Ctrl + Alt + L · “What am I pointing at?” |
| Listen for one request | Ctrl + Alt + V · up to eight seconds |
| Write instead of speaking | Ctrl + Alt + C · type any request and press Enter; Lucy answers in writing, without speaking |
| Identify the active process | “Where am I?” |
| Guide me to a command | “Where is the Export button?” · “Where do I click to save?” · “How do I print?” · “Show me Insert” |
| List the main commands | “What can I click here?” |
| Read the text under the pointer | “Read this text” · “What does this say?” |
| Read an error message | “Read the error” · “What does the message say?” |
| Describe a picture (optional local vision) | “What do you see?” · “Describe this image” |
| Stop guiding | Ctrl + Alt + X · “Never mind” · switch window |
| Change mode | Tray → **Modalità / Mode** · “Act mode” · “Guide me” · “Observe mode” |
| Press a control (Act mode) | “Click Save” · “Press OK” |
| Open an app from the Start menu (Act mode) | “Open Notepad” · “Open Calculator” |
| Handle the window (Act mode) | “Close this window” · “Minimize” · “Maximize” · “Restore” · “Switch to Chrome” |
| Page, clipboard and volume (Act mode) | “Scroll down/up” · “Go back” · “Copy” · “Volume up/down” · “Mute” |
| Confirm or refuse a sensitive action | “Yes” · “Confirm” · “Go ahead” · “No” (within 10 seconds) |
| Stop any action | Ctrl + Alt + X · “Stop” |
| Greeting and help | “Can you hear me?” · “What can you do?” |
| Cancel speech, listening or inspection | Ctrl + Alt + X |
| Pause or resume monitoring | Ctrl + Alt + P · double-click tray icon |
| Pause by voice | “Pause” |
| Back to the previous window (memory) | “Go back to the previous window” · “Switch back” (Act mode switches; otherwise Lucy tells you where it was) |
| What the last error said (memory) | “What did the error say?” · “Read me the error again” |
| An app from earlier (memory) | “What app did I have open 5 minutes ago?” · “…half an hour ago” · “…before?” |
| Short recap (memory) | “What did I do in the last 10 minutes?” |
| Memory on, off or forgotten | Tray → **Memoria / Memory** → Off · RAM only · Also on disk · Forget everything |
| Install optional parts | Tray → **Add-ons / Componenti** |
| Several actions in one go | “Open Notepad and maximize” · “Click Insert, then click Chart” |
| A task step by step (local model) | “How do I create a chart?” · “You do it” · “Wait” · “Continue” |
| Teach and replay a procedure | “Record a procedure” · “Save the procedure as …” · “Run the procedure …” · “What procedures do you know?” |
| Let other assistants use Lucy | Tray → **MCP** (off by default) |
| Quit | Tray → Quit |

If a shortcut is occupied, use the tray’s delayed actions and switch back to the app within three seconds. The tray also offers a voice preview, mute, an alternate voice and the top-right position. **Interrupt by speaking** is off by default. With it enabled, Lucy listens during replies to voice requests. Use headphones to prevent feedback. Say “Stop” or ask another supported question. The yellow indicator means microphone input is active.

### Guide me

Ask where a command is and Lucy reads the named buttons, menus, tabs, checkboxes and links of the active window, picks the best match (accents, synonyms such as save/salva and small spelling slips are tolerated) and frames it with a pulsing amber outline: “Here it is: the Export button. Click when you’re ready.” Lucy then waits up to 30 seconds for **your** click on that control and says “Done!”. In Guide me mode Lucy never clicks for you. If several commands match, Lucy names them and asks you to repeat the full name. Switching window, Ctrl + Alt + X or “Never mind” ends the guide. Field contents, documents and password controls are never read; open pop-up menus are separate windows and are not searched yet.

### Modes

Choose a mode from the tray (**Modalità / Mode**) or by voice. **Observe** only answers: asked to act, Lucy says what she would do and touches nothing. **Guide me** (the default) highlights the control and waits for your click, as above; for window and system actions she explains and offers Act mode. **Act** lets Lucy carry out a small, fixed set of actions: press a named control of the active window (through UI Automation, with a click at its centre only if the control offers nothing else), close, minimize, maximize or restore the window, switch to another open window, scroll, go back, copy the selection, change the volume, or open an app **only** from your Start menu shortcuts (plus built-in Calculator, Notepad, Paint, Snipping Tool and Photos). Lucy never types text, runs commands or opens arbitrary paths.

**Safety in Act mode.** Ctrl + Alt + X stops any action at once. Before each step Lucy checks that the same window of the same app is still in front, and if you are moving the mouse or typing she waits briefly and then gives up: your hands always win. Closing a window, and pressing anything named like send, delete, buy, pay, order, publish, sign out, uninstall or “don’t save”, needs a spoken “yes” within 10 seconds. Lucy refuses password fields, apps running as administrator, terminals (for Ctrl + C) and her own windows, and closes windows the polite way (like the title-bar ×), never by ending a process. After each action she checks the result where she can and tells you. Each action is written as one line (time, mode, action, app, control role and name, outcome; never typed text or field contents) to `%LOCALAPPDATA%\LucyAI\actions.log`, kept to about 1 MB; open it from the tray with **Registro azioni / Action log**.

### Tasks in several steps

Many things take more than one click. **Without any model**, say two to four actions in one breath and Lucy does them in order: “Open Notepad and maximize”, “Scroll down and then copy”, “Click Insert, then click Chart”. Each part follows the usual mode rules, so in Guide me mode Lucy highlights one control at a time and waits for your click.

**With the optional local model**, ask how to do something, such as “How do I create a chart?”. Lucy highlights the first control and waits for your click. Then she reads the window again and asks the model for the next step only, with the goal and what has already been done, until the task is finished. You can steer her at any moment:

- “You do it” / “Vabbè, fallo tu”: Lucy presses what she is pointing at and completes the remaining steps herself, with all the Act mode safety rules (sensitive steps still need a spoken “yes”). This works from Guide me mode too, for this task only; never in Observe mode.
- “Wait” stops and keeps the task; “Continue” goes on.
- A correction, such as “Actually, I want a pie chart”, updates the goal and plans again.
- Ctrl + Alt + X, “Stop” or switching to another app ends the task. A task stops by itself after 8 steps or 5 minutes.

### Saved procedures

Teach Lucy something you do often. Say “Record a procedure”, then click the steps yourself, one at a time, in the same app: Lucy notes the name of each control you click. Say “Save the procedure as monthly report”. You can also save a task you just finished with her. Later, “Run the procedure monthly report” replays it step by step with your mode: in Guide me mode she highlights each step and waits for your click, in Act mode she presses them with the usual safety rules. “What procedures do you know?” lists them, “Forget the procedure …” deletes one. Procedures keep only app and control names, in `%APPDATA%\LucyAI\procedures.json`.

### External assistants (MCP)

Lucy can be a tool for other AI assistants, local or in the cloud, through the [Model Context Protocol](https://modelcontextprotocol.io). It is **off by default**. In the tray choose **MCP → External assistants (MCP)**, then **Copy the assistant configuration** and paste it into your assistant's MCP settings (for example Claude Desktop's `claude_desktop_config.json`):

```json
{ "mcpServers": { "lucy": { "command": "C:\\path\\to\\LucyAI\\bin\\LucyMcp.exe" } } }
```

The assistant then gets ten tools: `lucy_status`, `read_window`, `highlight_control`, `press_control`, `window_action`, `open_app`, `switch_window`, `say`, `list_procedures` and `run_procedure`. Lucy stays in charge: every call follows **your** mode (Observe refuses, Guide me only highlights and waits for your click, Act presses), sensitive actions wait for **your** spoken yes, private apps are not read, the bubble shows “External assistant” whenever one is working, and Ctrl + Alt + X stops it. The assistant receives app and control names of the window in front, never field contents, documents or passwords; whether those names leave your PC depends on the assistant you connect. `LucyMcp.exe` talks to Lucy over a local pipe that only your Windows user can open.

### Read and see

Some text is not exposed to UI Automation: pictures of text, PDFs, canvases, odd dialogs. Point at it and ask “Read this text”, or ask “Read the error” for the dialog in front: Lucy takes **one** picture of that area only, reads it with text recognition (OCR) on this PC and says up to about two sentences. When “Where is …?” finds no named control, Lucy also reads the window and highlights matching text the same way (Guide me only: she never clicks text found this way, in any mode). Lucy uses the OCR built into Windows 10/11 (no download; it reads Italian and English when the Windows language is installed). If Windows has no OCR language, choose **Add-ons → Fallback text reading (OCR)** in the tray (`Install.cmd ocr`, about 85 MB) for a local fallback. With the optional local model plus its vision part (**Add-ons → Local vision**, `Install.cmd vision`, about 0.7–0.9 GB more), “What do you see?” describes the picture under the pointer in one or two sentences. Pictures are never saved: they stay in memory, or for a moment in a private temporary file that is deleted right after reading. Password fields and Lucy’s own windows are blanked first; password managers and banking windows are not read at all. Read text is spoken and shown, never logged.

**Optional local model (off by default).** When a request is not understood, Lucy can ask a language model running on this PC. The easy way: choose **Add-ons → Local language model** in the tray (or run `Install.cmd model`). It checks the PC’s memory and graphics card, picks a Qwen3.5 model that fits (about 1.3 GB on an 8 GB PC, about 3 GB on 16 GB, about 6 GB with an 8 GB graphics card), downloads it with llama.cpp into the Lucy folder (SHA-256 verified) and asks before downloading. Lucy then starts the model only when needed, on this PC only. You can also run your own OpenAI-compatible server and write `models\llm.json` yourself: see [docs/INSTALL.md](docs/INSTALL.md#optional-local-model). Only loopback addresses are accepted, proxies and redirects are ignored, and the model receives your sentence plus the list of command names, marked as data. Its reply must be a strict JSON plan that can only point at a listed control, ask to press one (carried out only in Act mode, through the same checks; otherwise it is just highlighted) or answer in one short sentence. Requires the speech install. Delete `models\llm.json` to turn it off.

### Memory

Lucy keeps a short timeline of what happened on the desktop: which app or window you switched to, top-level windows opened and closed, and dialogs or errors that appeared, with the message they showed. Ask “go back to the previous window”, “what did the error say?”, “what app did I have open five minutes ago?” or “what did I do in the last 10 minutes?”. In Act mode Lucy switches back for you, with the usual safety checks; in Guide me and Observe she tells you which window it was and to press Alt + Tab. Choose the mode in the tray under **Memoria / Memory**: **RAM only** (the default: the last hour, at most 200 events, gone when Lucy quits), **Also on disk** (opt-in: the last 24 hours in `%LOCALAPPDATA%\LucyAI\memory.jsonl`, each line encrypted with Windows DPAPI for your user) or **Off**. **Forget everything** clears memory and the file; leaving disk mode deletes the file. Pause stops recording.

## Privacy and limitations

- The badge shows the foreground process. On inspection the bubble displays a window title, role and selected command labels. Labels can contain private information and be read aloud. Mute or pause before sharing your screen. Password controls are excluded from highlighting and field values are never requested.
- Memory records app names, window titles and dialog messages only: never keystrokes, field values, documents or password fields, and nothing from password managers (1Password, Bitwarden, KeePass and others), banking or password pages, or private browsing (InPrivate, Incognito). Add your own apps as `"privateApps": "Signal, MyBank"` (process names, comma-separated) in `%APPDATA%\LucyAI\settings.json`. Titles can still contain private information: choose **Off** if you share your screen or PC.
- No screenshots except the single on-demand picture for “Read …” and “What do you see?” (see Read and see), and no remote inference. Simulated clicks and keys happen only in Act mode, for the actions listed above. Lucy does not save recordings or transcripts. Changing foreground windows cancels the request. The speech worker communicates over local pipes and loads weights from the project folder.
- UI Automation may omit buttons, especially in elevated apps, browsers and custom canvases. Hosted controls from a different process must have a verified child window. Calculator digit IDs and nested button content receive special handling. OCR is for reading on request only; small or stylized text can be misread. Slow providers time out after two seconds. Restart Lucy if the provider remains blocked.
- Check microphone permissions and default audio devices if listening fails. Input expects 16 kHz mono. For a fresh model installation close Lucy, rename the local models and .voice folders, then rerun the installer.

## Development

| Component | Purpose |
| --- | --- |
| [Desktop](src/Program.cs) · C# / WPF | Click-through mascot, tray, hotkeys and foreground tracking |
| [UI Automation](src/Desktop.cs) | Win32 host checks, accessible roles and labels |
| [Guide and actions](src/Actions.cs) | Intent parsing, modes, safety checks and the action executor |
| [Reading and memory](src/Ocr.cs) | On-demand OCR, local vision and the [temporal memory](src/Memory.cs) |
| [Speech bridge](src/Voice.cs) | Bilingual command routing and cancellation |
| [Worker](voice/worker.py) · Python | [Silero VAD](https://github.com/snakers4/silero-vad), [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) via [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), [Kokoro 82M](https://huggingface.co/hexgrad/Kokoro-82M) via [kokoro-onnx](https://github.com/thewh1teagle/kokoro-onnx), optional [local planner](voice/brain.py) |
| [MCP server](mcp/Bridge.cs) · C# | `LucyMcp.exe`: stdio MCP (2024-11-05 to 2026-07-28) forwarding to Lucy over a per-user pipe ([host](src/McpHost.cs)) |
| [Installer](scripts/install.ps1) · PowerShell 5.1 | Private Python with uv, models, optional parts, shortcuts |

The desktop app is written in current C# and built with the [.NET SDK](https://dot.net) 8 or later (`build.cmd`, or `dotnet build LucyAI.csproj -c Release`). It targets .NET Framework 4.8, which ships with Windows 10 and 11, so users install no runtime. Release ZIPs contain the prebuilt `bin\LucyAI.exe`; for a source copy without it, the installer downloads a private .NET SDK into `tools\dotnet` to compile it.

Run `build.cmd test` in an interactive Windows session and `python -m unittest discover -s tests` for device-free speech and installer tests. The voice installer tests synthesis, detection and transcription in memory. Verify actual microphones, speakers, mixed-DPI displays and third-party apps manually. [Windows CI](.github/workflows/windows.yml) runs both on every push, plus the full install with models through manual dispatch or the commit marker `[models]`. Pushing a `v*` tag publishes a release ZIP with [release.yml](.github/workflows/release.yml).

LucyAI is released under the [MIT License](LICENSE). Model weights are downloaded separately and keep their own licenses (Silero VAD MIT, Parakeet CC-BY-4.0, Kokoro Apache-2.0, Qwen Apache-2.0). The next milestone is 1.0: a signed installer, automatic hardware setup and model management.
