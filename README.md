<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, a little desktop cat"></p>

**English** · [Italiano](README.it.md) · Windows 10/11 x64 · 1.13.0

# LucyAI

A local Windows assistant for finding controls, opening apps, preparing drafts, managing files and setting reminders by chat or voice.

## Start

1. Download `LucyAI-<version>-Windows-x64.exe` from the [latest release](https://github.com/RRimoe/LucyAI/releases/latest).
2. Double-click it and press **Install**. No admin rights needed. If SmartScreen stops it: **More info › Run anyway**.
3. Ask **What can you do?**. Click Lucy or press **Ctrl + Alt + C** to reopen chat. Right-click her for the menu, drag her to move her.

The installer includes MiniLM. Lucy stays in the Start menu and is removed from **Settings › Apps**. A ZIP to extract and open with **Installa.cmd** is available too. Source downloads fetch the weights on first use (135 MB). Built-in commands work offline. Right-click Lucy or the tray icon and open **Settings · Models** to verify MiniLM or add the model that chooses the steps of a task (1.1 or 2.6 GB) and the one that talks and writes (1.3 to 6.7 GB). Lucy suggests the ones that suit your PC and uses the graphics card when it helps ([how she chooses](docs/MODELS.md), in Italian). These unsigned builds require .NET Framework 4.8. Report blocked files to IT. Speech recognition runs on the PC with Parakeet (670 MB, downloaded on first launch); until then Lucy uses Windows dictation. “Hey Lucy” keeps the microphone listening only if you agree, and audio is never saved or sent. Lucy also downloads her own voice (145 MB); without it she uses a Windows voice. The screen reader is included.

## Everyday use

| Do this | Say or press |
| --- | --- |
| Talk to Lucy | “Hey Lucy, what time is it?” or **Ctrl + Alt + V** |
| Turn the microphone off or on | click the microphone icon next to Lucy |
| Write to Lucy | **Ctrl + Alt + C**, write, Enter (↑ recalls earlier messages, Esc closes) |
| What is this control? | **Ctrl + Alt + L** · “What am I pointing at?” |
| Which app is this? | “Where am I?” · “What program do I have open?” |
| Find a command | “Where is the Export button?” · “How do I print?” · “Show me Insert” |
| List the main commands | “What can I click here?” |
| Press, type, press keys (Act) | “Click Save” · “Type Hello Mario” · “Press enter” · “Press ctrl s” |
| Open or handle apps (Act) | “Open Notepad” · “Switch to Chrome” · “Maximize” · “Close this window” · “Scroll down” |
| Multi-step tasks (with the decision model) | “How do I insert a chart?” · “Open Notepad and write a shopping list” · “Continue” · “You do it” |
| Email draft in the background | “Write an email to Mario to tell him the meeting moves to Friday” |
| Excel in the background | “In the file expenses add a table with rent 800, power 60” · “Create an Excel file budget with columns date, item, amount” |
| Background status | “What are you working on?” · “Cancel the background job” |
| Sites and pages | In Lucy’s browser: “Open LinkedIn” · “Go to Gmail” · “Search the web for flights to Palermo”. In yours: “In Chrome open Claude and go to the project Argos” · “Go to Gmail in my browser” |
| Reminders and schedules | “Remind me in 20 minutes to take out the pasta” · “Every day at 9 open Outlook” · “What reminders do I have?” · “Delete reminder 2” |
| Memory | “What did the error say?” · “What did I do in the last 10 minutes?” · “Go back to the previous window” |
| Why did Lucy do that? | “Why did you do that?” · “Why did you click Save?” · “What did you just do?” |
| Suggestions | Tray → **Suggerimenti / Suggestions** · “Turn on download suggestions” · “Don't ask me again” · “Stop suggestions” |
| Lucy’s own programs | Menu → **Lucy’s programs** · “Open the spreadsheet” · “Open the document” · “Open my files” · “Open your browser” |
| Tables | “Create a table with the household expenses” · “Add a row” · “Do the total” |
| Documents | “Write a letter to the landlord about the broken boiler” · “Make the title bold” · “Insert the expenses table” |
| Photos, videos and PDFs | “Browse my photos” · “Next photo” · “Open the pdf contract” · “Go to page 3” · “Summarize” |
| Files | “Find the file invoice” · “Open the second one” · “Move invoice.pdf to Documents” · “Rename it to Report 2025” · “Undo that” |
| Terminal (off by default) | Tray → Mode → **Comandi del terminale / Terminal commands** · “Run the command Get-Date” → “Yes” |
| Long-term memory | “Remember that my wife is called Anna” · “What do you know about me?” · “What's my wife's name?” · “Forget number 2” · Tray → **What I remember…** |
| Connected servers (Act) | “Ask Weather if it rains in Rome” · “Search GitHub for open bugs” → “Yes” |
| Procedures | “Record a procedure” · “Save the procedure as …” · “Run the procedure …” · “What procedures do you know?” |
| Change mode | Tray → **Modalità / Mode** · chat mode chip · “Act mode” · “Guide me” · “Observe mode” |
| Confirm a risky step | “Yes” / “No” (within 10 seconds), spoken or typed |
| Stop everything | **Ctrl + Alt + X** · “Stop” · the chat's Stop button |
| Pause | **Ctrl + Alt + P** · double-click the tray icon · “Pause” |

## Modes and data

Lucy starts in **Guide me** mode. **Observe** describes actions. **Act** can perform them, with confirmation for sensitive actions. **Ctrl + Alt + X** stops the current task. MiniLM produces experimental suggestions only. The optional models run locally. Web searches open the browser. Describing a picture needs an optional download in Models. Cloud models and duplex conversation are unavailable. Settings and saved data use the Windows user profile.

## Connect other MCP servers

Lucy can use the tools of other MCP servers, on this PC or at an https address: weather, GitHub, notes, home. Open **MCP → Connected servers**, paste the address, the command or the `mcpServers` configuration, then in Act mode try “ask Weather if it rains in Rome”. Every tool asks first and shows the data it sends. You can forbid it or, if it only reads, allow it without questions. Keys stay encrypted on the PC and are never given to the models.

## Search Microsoft Learn

In the tray menu choose **MCP → Microsoft Learn → Allow read-only searches** and confirm. **Test connection** checks that the search tool is available. Try **“Search Microsoft Learn for Excel pivot tables”**. Guide me and Observe show a local preview. In Act mode Lucy sends the search terms to Microsoft and displays up to three titles in chat. Click a link to open it in your browser.

This connection is optional and off by default. Keep confidential data out of searches. Revoke permission in the same menu. External assistants and Qwen are independent of this feature.

## Lucy as an MCP server

Lucy can be a tool for other AI assistants through the [Model Context Protocol](https://modelcontextprotocol.io). It is **off by default**. In the tray choose **MCP → External assistants (MCP)**, then **Copy the assistant configuration** and paste it into your client, for example Claude Desktop's `claude_desktop_config.json`:

```json
{ "mcpServers": { "lucy": { "command": "C:\\path\\to\\LucyAI\\bin\\LucyMcp.exe" } } }
```

## Development

Use .NET SDK 8+, stable Rust and MSVC build tools. Run `build.cmd test` then `scripts/package.ps1` to produce the complete package.

[MIT](LICENSE) · ThirdParty.zip
