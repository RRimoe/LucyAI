# LucyAI Native 1.5 · Anteprima per Windows x64

## Primo avvio

1. Chiudi eventuali copie di Lucy dal menu vicino all’orologio. Estrai lo ZIP completo in una cartella separata autorizzata dall’azienda. Conserva la struttura delle cartelle.
2. Avvia `bin\LucyAI.exe` come utente normale. Il pacchetto è senza firma digitale. Se Windows o un controllo aziendale lo blocca, comunica all’IT il nome del file, l’ora e il messaggio. Lascia attive le protezioni.
3. Premi **Ctrl + Alt + C** e scrivi «Cosa puoi fare?», «Che ore sono?» o «In che modalità sei?». Se la scorciatoia è occupata, usa **Scrivi a Lucy** dal menu dell’icona.
4. Per provare l’ispezione punta un pulsante e premi **Ctrl + Alt + L**. **Ctrl + Alt + X** interrompe il compito. La modalità iniziale è Guidami. MCP resta opzionale e usa il bridge locale `bin\LucyMcp.exe`.

Entrambi gli ZIP richiedono Windows 10 o 11 x64 con .NET Framework 4.8. Non avviare Installa.cmd. Non servono Python, uv, pip, SDK o privilegi elevati per il normale avvio. Il pacchetto non installa servizi o collegamenti. Lucy salva le preferenze in `%APPDATA%\LucyAI\native-settings.json`. Le altre informazioni, tra cui memoria, attività pianificate, procedure e registri, usano le cartelle LucyAI del profilo Windows condivise con l’edizione classica.

## Due pacchetti

- **Lite** comprende interfaccia C#, regole locali, controlli Windows e MCP. La chat comprende i comandi integrati. Per una conversazione libera serve un modello linguistico separato.
- **MiniLM** aggiunge il classificatore Rust, ONNX Runtime CPU e il modello multilingue. Seleziona **LucyAI Native → Decision Engine → Regole + ONNX in prova**. Prova una parafrasi breve non riconosciuta dalle regole e riapri il menu per leggere **Ultima stima**. Il classificatore valuta solo richieste idonee e non esegue azioni. Può richiedere le librerie Microsoft Visual C++ x64. Se manca un componente, le regole restano attive. Il modello non genera risposte.

La lettura a voce alta usa SAPI. La dettatura con **Ctrl + Alt + V** richiede un riconoscitore Windows compatibile con System.Speech nella lingua selezionata. Una voce italiana per la sintesi non garantisce la dettatura. L’OCR usa i componenti linguistici di Windows. Mancano ancora le voci neurali dell’edizione classica, il duplex, l’OCR di riserva, la descrizione immagini, i modelli esterni e i riassunti web. La ricerca tramite browser rimane disponibile.

## Modello locale facoltativo

Con un server compatibile con llama.cpp già approvato e configurato sul PC puoi creare `models\llm.json` accanto alla cartella bin. Esempio per un server già in ascolto sulla porta 8080, con il nome del modello da adattare al server.

```json
{"url":"http://127.0.0.1:8080/v1","model":"local"}
```

Per le risposte il client passa solo il testo della domanda o l’obiettivo. Per bozze e tabelle passa la richiesta di composizione con il contesto associato. Usa solo il server locale, senza proxy o reindirizzamenti. Le risposte conversazionali sono limitate a 200 caratteri. Il modello non può generare azioni da eseguire. Nessun LLM è incluso.

## English quick start

Close any running copy of Lucy. Extract the entire ZIP into its own approved folder on Windows x64 with .NET Framework 4.8. Run `bin\LucyAI.exe` as a standard user. Press **Ctrl + Alt + C** and try “What can you do?” or “What time is it?”. **Ctrl + Alt + X** stops the current task. These preview binaries are unsigned. Report blocks to IT. Preferences are stored separately, while other Lucy profile data can be shared with the classic build.

Lite provides rule-based commands, Windows speech and OCR where available, and optional MCP. MiniLM adds a Rust classifier in suggestion-only mode, enabled under **LucyAI Native → Decision Engine**. ONNX may require the x64 Visual C++ runtime. A conversational model is optional and separate. Neural speech, duplex, fallback OCR, vision, cloud providers and web summaries are unavailable in this preview.

## Maintainers

From the repository root on Windows x64, run `python scripts/package_native.py` with Python 3.11+ for packaging only, .NET SDK 8+, stable Rust with MSVC build tools, and access to NuGet, crates.io and Hugging Face. The packager verifies pinned downloads, runs desktop and classifier tests on Windows, then writes ZIPs and SHA-256 files to `bin/native`. Use `--lite` to omit the Rust build and model downloads. The desktop and MCP projects also build directly with `dotnet build -c Release -p:LucyNative=true` and their respective project paths. The classic profile and installer remain available separately.

For cross-compilation, provide an LLVM-MinGW linker, the Rust Windows GNU LLVM target and `--target x86_64-pc-windows-gnullvm`. Windows desktop tests require Windows. For an offline comparison from the repository root run `bin\native\Tests.exe --decision <absolute-worker-path>` with the matching runtime beside the worker and the model files under `models\decision`. Use the classic Tests.exe and the development interpreter for the reference run. Compare candidate order and reasons, not elapsed times.
