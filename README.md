<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, a little desktop cat"></p>

# LucyAI · 0.2.0

**English** · [Italiano](README.it.md)

Lucy identifies controls under your pointer and answers a small set of spoken questions in English and Italian. Speech runs on the PC. This preview uses Windows UI Automation and local speech models. Free-form chat and autonomous actions are outside this release.

## Try it on Windows

1. Close the previous version from the tray. Extract the entire [source ZIP](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip) to a writable folder on Windows 10 or 11 with .NET Framework 4.8.
2. Double-click **Start.cmd** to compile and start Lucy. No administrator rights needed. The development executable is unsigned. Use the script again after updating the sources.
3. Bring Calculator to the front, point at **7** and press **Ctrl + Alt + L**. Look for the outline and button name. Without the model pack, Lucy can use an installed English or Italian Windows SAPI voice. The visual display works independently.
4. For microphone input, install 64-bit [Python 3.12](https://www.python.org/downloads/windows/) with the Python launcher. Run **InstallVoice.cmd** once. Allow about 1 GB of downloads from PyPI and GitHub, and about 3 GB of free disk space. Wait for the four-voice self-test to finish. The installer also accepts Python 3.11. Windows CI uses 3.12.
5. Press **Ctrl + Alt + V** and wait for **Listening** before asking “What button is this?” Keep the pointer over the control until the reply. The first request loads the models and may take a few seconds.

Right-click Lucy near the clock and open **Lingua / Language** to switch languages. Lucy starts in Italian on Italian Windows and English elsewhere. The selected language controls replies and UI. Both sets of commands work in either mode. App-provided labels stay in their original language. Settings last until you quit.

| Action | Shortcut or phrase |
| --- | --- |
| Identify a control | Ctrl + Alt + L · “What am I pointing at?” |
| Listen for one request | Ctrl + Alt + V · up to eight seconds |
| Identify the active process | “Where am I?” |
| Guide me to a command | “Where is the Export button?” · “Where do I click to save?” · “How do I print?” · “Show me Insert” |
| List the main commands | “What can I click here?” |
| Stop guiding | Ctrl + Alt + X · “Never mind” · switch window |
| Greeting and help | “Can you hear me?” · “What can you do?” |
| Cancel speech, listening or inspection | Ctrl + Alt + X |
| Pause or resume monitoring | Ctrl + Alt + P · double-click tray icon |
| Pause by voice | “Pause” |
| Quit | Tray → Quit |

If a shortcut is occupied, use the tray’s delayed actions and switch back to the app within three seconds. The tray also offers a voice preview, mute, an alternate voice and the top-right position. **Interrupt by speaking** is off by default. With it enabled, Lucy listens during replies to voice requests. Use headphones to prevent feedback. Say “Stop” or ask another supported question. The yellow indicator means microphone input is active.

### Guide me

Ask where a command is and Lucy reads the named buttons, menus, tabs, checkboxes and links of the active window, picks the best match (accents, synonyms such as save/salva and small spelling slips are tolerated) and frames it with a pulsing amber outline: “Here it is: the Export button. Click when you’re ready.” Lucy then waits up to 30 seconds for **your** click on that control and says “Done!”. Lucy never clicks for you. If several commands match, Lucy names them and asks you to repeat the full name. Switching window, Ctrl + Alt + X or “Never mind” ends the guide. Field contents, documents and password controls are never read; open pop-up menus are separate windows and are not searched yet.

**Optional local model (off by default).** When a request is not understood, Lucy can ask a language model running on this PC. Start an OpenAI-compatible server such as llama.cpp `llama-server` and create `models\llm.json` with `{"url": "http://127.0.0.1:8080/v1", "model": "your-model"}`. Only loopback addresses are accepted, proxies and redirects are ignored, and the model receives your sentence plus the list of command names, marked as data. Its reply must be a strict JSON plan that can only point at a listed control or answer in one short sentence. Requires the speech install. Delete the file to turn it off.

## Privacy and limitations

- The badge shows the foreground process. On inspection the bubble displays a window title, role and selected command labels. Labels can contain private information and be read aloud. Mute or pause before sharing your screen. Password controls are excluded from highlighting and field values are never requested.
- No screenshot capture, remote inference, simulated clicks or keystrokes. Lucy does not save recordings or transcripts. Changing foreground windows cancels the request. The speech worker communicates over local pipes and loads weights from the project folder.
- UI Automation may omit buttons, especially in elevated apps, browsers and custom canvases. Hosted controls from a different process must have a verified child window. Calculator digit IDs and nested button content receive special handling. No OCR. Slow providers time out after two seconds. Restart Lucy if the provider remains blocked.
- Check microphone permissions and default audio devices if listening fails. Input expects 16 kHz mono. For a fresh model installation close Lucy, rename the local models and .voice folders, then rerun the installer.

## Development

| Component | Purpose |
| --- | --- |
| [Desktop](src/Program.cs) · C# / WPF | Click-through mascot, tray, hotkeys and foreground tracking |
| [UI Automation](src/Desktop.cs) | Win32 host checks, accessible roles and labels |
| [Speech bridge](src/Voice.cs) | Bilingual command routing and cancellation |
| [Worker](voice/worker.py) · Python | [Silero VAD](https://github.com/snakers4/silero-vad), [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) via [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), [Kokoro 82M](https://huggingface.co/hexgrad/Kokoro-82M) via [kokoro-onnx](https://github.com/thewh1teagle/kokoro-onnx) |
| [Optional panel](panel/) · Rust / Tauri 2 / React | Model status, setup and voice preferences |

The tray works without the panel. To add it, install Node.js with npm, Rust stable MSVC, Visual Studio C++ Build Tools, Windows SDK and WebView2. Run **CompilaPannello.cmd** from a developer prompt and restart Lucy. Open **Voice and listening** from the tray. Switching language closes the panel. Reopen it to see the new language.

Run `build.cmd test` in an interactive Windows session, `python -m unittest discover -s tests` for device-free speech tests, and `cargo test --release` in panel/src-tauri after building the frontend. The voice installer tests synthesis, detection and transcription in memory. Verify actual microphones, speakers, mixed-DPI displays and third-party apps manually. [Windows CI](.github/workflows/windows.yml) supports optional model and panel checks through manual dispatch or commit markers `[models]` and `[panel]`.

Weights are downloaded separately. Review upstream licenses before redistribution. The project license and public release are pending. The next milestone is local contextual guidance.
