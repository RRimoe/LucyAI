<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, a little desktop cat"></p>

<h1 align="center">LucyAI</h1>

<p align="center"><b>A local-first AI desktop assistant for Windows that you talk to, write to and give tasks to.</b><br>
Voice and chat computer control, background work, reminders and an MCP server. Open source, MIT.</p>

<p align="center"><b>English</b> · <a href="README.it.md">Italiano</a> · version 1.3.0</p>

---

[LucyAI Native 1.5 preview](docs/NATIVE.md) for Windows x64. The Lite and MiniLM ZIPs run without Python. The instructions below cover the classic build.

Lucy lives next to the Windows clock. Ask her out loud (**Ctrl + Alt + V**) or write to her (**Ctrl + Alt + C**) and she finds the button you need, shows you where to click, or does it for you: she clicks, types, presses shortcuts, opens apps and follows a task across several steps. While you keep working, she can write an email draft or fill an Excel sheet **in the background**, then tell you in the chat when it's done. Speech, memory and the optional language model run **on your PC**.

If you have seen [OpenAI Skydive](https://techradar.com/ai-platforms-assistants/openais-skydive-is-so-much-more-than-voice-control-for-your-mac-and-its-demo-nearly-brought-me-to-tears) (voice control of the Mac) or [OpenClaw](https://clawdocs.org/getting-started/introduction) (the open-source agent that does tasks for you), Lucy plays in the same space, with a different bet:

| | LucyAI | Cloud voice agents (e.g. Skydive) | Agent gateways (e.g. OpenClaw) |
| --- | --- | --- | --- |
| Platform | **Windows 10/11** | macOS | Server or desktop, chat apps |
| Where the brain runs | **On your PC** by default; optional external brain | Cloud | Cloud or local, your choice |
| How you ask | Voice, written chat, hotkeys | Voice | Chat apps, web UI, terminal |
| Works on | The apps on your screen (UI Automation), Outlook drafts, Excel files | The apps on your screen | Shell, files, browser, APIs |
| Safety model | Your mode (Observe / Guide me / Act), spoken yes for risky steps, Ctrl + Alt + X kill switch, no shell | Vendor's | Configurable; shell often enabled |
| Can be used by other AIs | Yes, as an **MCP server** | No | Uses MCP servers |
| Price | Free, MIT | Subscription | Free + model costs |

Lucy is not affiliated with OpenAI or the OpenClaw project; the names are only there to explain what she is.

## Experimental Decision Engine

Local rules are on by default. Try “How can you help me?”, “What time is it?” or “Which mode is active?” in chat without opening another app. Help examples reflect your mode and available components.

To test the optional classifier, choose **Brain → Decision Engine → Install local ONNX** or run `Install.cmd decision`. Then select **Rules + ONNX shadow**. Check the last estimate in the same menu. Shadow samples selected unknown requests and never executes its predictions. The existing assistant still responds under your configured permissions. Choose **Off** to return to the classic parser. [Setup and benchmark notes](docs/DECISION.md).

## What Lucy can do

- **Talk or write.** Offline speech recognition and a natural voice in Italian and English (Lucy speaks with a female voice). The written chat opens with Ctrl + Alt + C for when you can't speak: in the office, on a call, at night. Typed requests get written answers.
- **Guide you.** “Where is Export?” and Lucy outlines the button and waits for **your** click. “How do I create a chart?” and, with the local model, she guides you one step at a time, reading the window again after each step.
- **Do it for you.** In **Act** mode, or with “you do it” during a task, Lucy presses buttons, types text, presses shortcuts, opens apps, switches windows and scrolls. Tasks can span apps: “open Excel, create a new file and make a table with three columns: names, things, cities”.
- **Work in the background.** “Write an email to Mario to tell him I'll be there at 10” ends up as a **draft** in Outlook (never sent), or as a `.eml` file if you use the new Outlook or another mail app. “In the expenses file add a table with December's costs” writes straight into the workbook, even while you are using Excel for something else. Lucy tells you in the chat when she's done.
- **Remember and remind.** “Remind me at 3 pm to call Marco”, “every weekday at 9 open Outlook”, “every Monday at 10 run the procedure weekly report”. Scheduled actions always ask for your “yes” before they start.
- **Read and see.** Text that apps don't expose (pictures, PDFs, error dialogs) is read on request with on-device OCR; with the optional vision part, “what do you see?” describes the picture under the pointer.
- **Learn procedures.** “Record a procedure”, click through it once, “save the procedure as monthly report”, and replay it later.
- **Remember what happened.** “What did the error say?”, “what app did I have open five minutes ago?”, “go back to the previous window”.
- **Explain herself.** “Why did you click Save?” and Lucy answers from her action log: who asked, which step of which task, whether you confirmed it.
- **Suggest, quietly.** Off by default: when a file lands in Downloads, the same error shows up three times, or you copy a date or an email address, Lucy can offer one thing and wait for your “yes”. Never more than one suggestion every 30 minutes, never in full screen or while you type.
- **Handle your files.** “Find the file invoice”, “open it”, “move invoice.pdf to Documents”, “create a folder Invoices on the Desktop”. Only in your own folders; Lucy never deletes or overwrites, and “undo that” puts the last move back. Optional terminal commands (off by default) always show the full command and wait for your “yes”.
- **Search the web.** “Find a pharmacy near me” opens your browser. With web search turned on, “search and tell me…” and “summarize this page” read up to three pages and answer with sources.
- **Remember you.** “Remember that my boss is Marco Rossi, marco@example.com”, “what do you know about me?”. Facts stay encrypted on your PC; “write an email to my boss” uses them.
- **Be a tool for other AIs.** Turn on the MCP server and Claude Desktop, or any MCP client, can ask Lucy to read the window, press a control, draft an email or write an Excel range, always under your rules.

## Install on Windows

1. Download **LucyAI-…-windows.zip** from [Releases](https://github.com/RRimoe/LucyAI/releases/latest) (or the [source ZIP](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip); the installer then also downloads a private .NET SDK, about 250 MB, to compile Lucy). Right-click it, choose **Extract All** and pick a folder of yours, such as Documents. You need Windows 10 or 11, 64-bit; .NET Framework 4.8 is already part of Windows.
2. Double-click **Install.cmd** (**Installa.cmd** is the same in Italian). It checks Windows, downloads the offline speech (about 1 GB, about 3 GB on disk), runs a voice self-test, adds **LucyAI** to the Desktop and Start menu and starts Lucy. No administrator rights. **No Python to install**: Lucy brings her own private Python and never touches the one on your PC. If the download stops, run it again: it resumes. Without the manual ZIP: `powershell -c "irm https://raw.githubusercontent.com/RRimoe/LucyAI/main/scripts/bootstrap.ps1 | iex"` (installs into `%LOCALAPPDATA%\LucyAI`).
3. For tasks in several steps and for writing emails and tables, add the local model: tray menu **Add-ons / Componenti → Local language model** (or `Install.cmd model`). It picks a Qwen3.5 model that fits your PC (about 1.3 GB on 8 GB of RAM, 3 GB on 16 GB, 6 GB with an 8 GB graphics card) and verifies its SHA-256.
4. Try it: open Calculator, point at **7** and press **Ctrl + Alt + L**. Then press **Ctrl + Alt + C** and write “what can you do?”.

Troubleshooting: SmartScreen may warn about the unsigned script (**More info → Run anyway**, only for files from this repository); some antivirus products slow the download of `tools\uv.exe` or Python (allow the Lucy folder and run the installer again); the installer uses the Windows proxy settings and needs `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`, `pypi.org` and `files.pythonhosted.org`. To uninstall, quit Lucy from the tray and delete her folder and the two shortcuts: no registry entries, no PATH changes, no system Python. Advanced setups: [docs/INSTALL.md](docs/INSTALL.md).

## Everyday use

| Do this | Say or press |
| --- | --- |
| Talk to Lucy | **Ctrl + Alt + V**, then speak (up to eight seconds) |
| Write to Lucy | **Ctrl + Alt + C**, write, Enter (↑ recalls earlier messages, Esc closes) |
| What is this control? | **Ctrl + Alt + L** · “What am I pointing at?” |
| Which app is this? | “Where am I?” · “What program do I have open?” |
| Find a command | “Where is the Export button?” · “How do I print?” · “Show me Insert” |
| List the main commands | “What can I click here?” |
| Press, type, press keys (Act) | “Click Save” · “Type Hello Mario” · “Press enter” · “Press ctrl s” |
| Open or handle apps (Act) | “Open Notepad” · “Switch to Chrome” · “Maximize” · “Close this window” · “Scroll down” |
| A task in several steps | “Open Excel and create a table with names, things and cities” · “How do I make a chart?” · “You do it” · “Wait” · “Continue” |
| Email draft in the background | “Write an email to Mario to tell him the meeting moves to Friday” |
| Excel in the background | “In the file expenses add a table with rent 800, power 60” · “Create an Excel file budget with columns date, item, amount” |
| Background status | “What are you working on?” · “Cancel the background job” |
| Reminders and schedules | “Remind me in 20 minutes to take out the pasta” · “Every day at 9 open Outlook” · “What reminders do I have?” · “Delete reminder 2” |
| Read text or an error | “Read this text” · “Read the error” · “What do you see?” (optional vision) |
| Memory | “What did the error say?” · “What did I do in the last 10 minutes?” · “Go back to the previous window” |
| Why did Lucy do that? | “Why did you do that?” · “Why did you click Save?” · “What did you just do?” |
| Suggestions | Tray → **Suggerimenti / Suggestions** · “Turn on download suggestions” · “Don't ask me again” · “Stop suggestions” |
| Files | “Find the file invoice” · “Open the second one” · “Move invoice.pdf to Documents” · “Rename it to Report 2025” · “Undo that” |
| Terminal (off by default) | Tray → Mode → **Comandi del terminale / Terminal commands** · “Run the command Get-Date” → “Yes” |
| Web | “Find a pharmacy near me” · “Open the website wikipedia.org” · with Tray → **Web → Web search** on: “Search and tell me who won the match” · “Summarize this page” |
| Long-term memory | “Remember that my wife is called Anna” · “What do you know about me?” · “What's my wife's name?” · “Forget number 2” · Tray → **What I remember…** |
| Procedures | “Record a procedure” · “Save the procedure as …” · “Run the procedure …” · “What procedures do you know?” |
| Change mode | Tray → **Modalità / Mode** · chat mode chip · “Act mode” · “Guide me” · “Observe mode” |
| Confirm a risky step | “Yes” / “No” (within 10 seconds), spoken or typed |
| Stop everything | **Ctrl + Alt + X** · “Stop” · the chat's Stop button |
| Pause | **Ctrl + Alt + P** · double-click the tray icon · “Pause” |

The tray menu (right-click Lucy near the clock) also has language, memory, reminders, add-ons, the brain choice, MCP, the action log, voice preview, mute and the corner position. Lucy remembers your choices in `%APPDATA%\LucyAI\settings.json`.

## Modes and safety

Lucy has three modes, chosen from the tray, the chat or by voice:

- **Observe** only answers. Asked to act, she says what she would do and touches nothing, and she doesn't write files.
- **Guide me** (the default) highlights the control and waits for your click; for typing and shortcuts she tells you exactly what to write or press.
- **Act** lets Lucy carry out the actions herself.

The rules that never change:

- **Ctrl + Alt + X stops any action at once**, even halfway through typing, and cancels background jobs.
- **Your hands win.** Before each step Lucy checks that the same window of the same app is in front; if you are moving the mouse or typing, she waits briefly and then gives up.
- **Risky steps need your yes.** Closing a window, or pressing anything named like send, delete, buy, pay, order, publish, sign out, uninstall or “don't save”, waits for a “yes” within 10 seconds. Scheduled actions ask too.
- **No shell, no arbitrary paths.** Lucy opens apps only from your Start menu, presses only keys from a fixed list of 31 shortcuts (enter, tab, arrows, ctrl+n, ctrl+s, ctrl+c, ctrl+v, ctrl+z, ctrl+t and similar), and refuses to type into terminals, the Run box, password fields, apps running as administrator and her own windows.
- **Emails are only drafts.** Lucy never sends mail. Recipients are filled in only when exactly one Outlook contact matches the name you said.
- **Files are backed up.** Before changing a closed workbook Lucy copies it to `%LOCALAPPDATA%\LucyAI\backups` (last 20 kept). In a workbook you have open she writes the cells but does not save: you decide. Macros never run in the hidden Excel she uses.
- **Everything is logged, nothing private.** One line per action in `%LOCALAPPDATA%\LucyAI\actions.log` (time, mode, action, app, control, outcome; never typed text, email bodies or cell contents). Open it from the tray with **Registro azioni / Action log**.
- A task stops by itself after 20 steps or 10 minutes, and when you switch to an app the task didn't open.

## The brain: local by default, external if you want

Out of the box Lucy understands a fixed set of phrases with no model at all. The optional **local model** (Qwen3.5 through llama.cpp, started only when needed, on this PC only) adds free-form requests, step-by-step tasks and writing. The model receives your words plus the names of the controls on screen, fenced as untrusted data, and must answer with a strict JSON plan that Lucy validates before doing anything. Since 1.1 the answer is constrained by a JSON schema built for each request (only the controls on screen, only the allowed keys), and a step the model is unsure about is shown, never pressed.

Small models running on a normal PC make mistakes on long tasks. If you want more power, tray → **Cervello / Brain → Set up external brain…** connects any OpenAI-compatible server: [Ollama](https://ollama.com) or [LM Studio](https://lmstudio.ai) on your PC, or a cloud API such as OpenAI or OpenRouter. It is **off by default** and needs your explicit consent. Lucy shows which host will receive the control names and your requests; passwords and field contents are never sent. Non-local addresses must use HTTPS, the API key is stored encrypted with Windows DPAPI for your user only, and if the external brain fails Lucy falls back to the local model. Choosing **Local** again keeps the configuration but stops using it. With **Use the local model first** ticked, the external brain is asked only when the local model is unsure, fails twice or a task gets stuck.

## Lucy as an MCP server

Lucy can be a tool for other AI assistants through the [Model Context Protocol](https://modelcontextprotocol.io). It is **off by default**. In the tray choose **MCP → External assistants (MCP)**, then **Copy the assistant configuration** and paste it into your client, for example Claude Desktop's `claude_desktop_config.json`:

```json
{ "mcpServers": { "lucy": { "command": "C:\\path\\to\\LucyAI\\bin\\LucyMcp.exe" } } }
```

Tools: `lucy_status`, `read_window`, `highlight_control`, `press_control`, `window_action`, `open_app`, `switch_window`, `say`, `list_procedures`, `run_procedure`, `draft_email`, `excel_read`, `excel_write`, `background_status`. Every call follows **your** mode, sensitive actions wait for **your** yes, private apps are not read, the bubble shows “External assistant” while one is working, and Ctrl + Alt + X stops it. The assistant receives app and control names, never field contents or passwords; `excel_read` returns only the range it asks for, at most 2,000 cells. `LucyMcp.exe` talks to Lucy over a local pipe that only your Windows user can open.

## Privacy

- Speech recognition, voice, memory, OCR, vision and the local model all run on your PC. Nothing leaves it unless you connect an external brain or an MCP client, or turn on web search (queries go to DuckDuckGo and the pages' own sites), yourself.
- No screenshots except the single on-demand picture for “read …” and “what do you see?”, kept in memory or for a moment in a private temporary file. Password fields and Lucy's own windows are blanked first; password managers and banking windows are never read.
- Memory records app names, window titles and dialog messages only, never keystrokes, field values or documents, and nothing from password managers, banking pages or private browsing. Choose **RAM only** (default), **Also on disk** (encrypted with DPAPI) or **Off** in the tray, and add your own private apps as `"privateApps": "Signal, MyBank"` in `settings.json`.
- The chat transcript stays in memory and disappears when Lucy quits. Reminders are in `%APPDATA%\LucyAI\tasks.json`, procedures in `procedures.json`. Facts you ask Lucy to remember are in `facts.json`, encrypted with DPAPI; they go to an external brain only if you tick the box for it.
- Labels on screen can contain private information and may be read aloud: mute or pause before sharing your screen.

## Limits

UI Automation can miss buttons in some apps, browsers and custom canvases. Excel's grid and new Outlook expose less to UI Automation than classic apps, which is why emails and spreadsheets also have a direct background path. The local model works best on short tasks; for long ones use the external brain or guide her step by step. Background Excel needs Microsoft Excel installed (CSV works without). Lucy has only been tested by a small group so far: please report what breaks.

## Development

| Part | What it does |
| --- | --- |
| [Desktop](src/Program.cs) · C# / WPF | Mascot, tray, hotkeys, chat ([ChatBox](src/ChatBox.cs)), foreground tracking |
| [Understanding](src/Intent.cs) | Phrases in Italian and English, compound commands |
| [Hands](src/Hands.cs) and [actions](src/Actions.cs) | Modes, safety checks, typing, shortcuts and the action executor |
| [Tasks](src/Mission.cs) | Step-by-step tasks that follow the apps they open |
| [Background](src/Background.cs) | Job runner, [Outlook drafts](src/Office.cs), [Excel and CSV](src/Sheets.cs) |
| [Reminders](src/Tasks.cs) | Scheduled reminders, procedures and requests |
| [Brain](src/Brain.cs) | Local or optional external model, consent and key storage |
| [Reading and memory](src/Ocr.cs) | OCR, local vision and the [timeline memory](src/Memory.cs) |
| [Worker](voice/worker.py) · Python | [Silero VAD](https://github.com/snakers4/silero-vad), [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) via [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), [Kokoro 82M](https://huggingface.co/hexgrad/Kokoro-82M) via [kokoro-onnx](https://github.com/thewh1teagle/kokoro-onnx), the [planner and writer](voice/brain.py) |
| [MCP server](mcp/Bridge.cs) · C# | `LucyMcp.exe`: stdio MCP (2024-11-05 to 2026-07-28) over a per-user pipe ([host](src/McpHost.cs)) |
| [Installer](scripts/install.ps1) · PowerShell 5.1 | Private Python with uv, models, optional parts, shortcuts |

Build with the [.NET SDK](https://dot.net) 8 or later: `build.cmd`, or `dotnet build LucyAI.csproj -c Release`. The app targets .NET Framework 4.8, which ships with Windows, so users install no runtime. Run `build.cmd test` in an interactive Windows session and `python -m unittest discover -s tests` for the device-free tests. [Windows CI](.github/workflows/windows.yml) runs both on every push; a `v*` tag publishes a release ZIP with [release.yml](.github/workflows/release.yml). Contributions, bug reports and phrase suggestions in any language are welcome.

LucyAI is released under the [MIT License](LICENSE). Model weights are downloaded separately and keep their own licenses (Silero VAD MIT, Parakeet CC-BY-4.0, Kokoro Apache-2.0, Qwen Apache-2.0).

<sub>Keywords: AI desktop assistant for Windows, voice control, computer use agent, local LLM, offline speech recognition, open-source Skydive alternative for Windows, local OpenClaw alternative, MCP server, UI Automation, Outlook and Excel automation, accessibility.</sub>
