# Changelog

## 0.3.0

**Installazione semplice / Easy install**
- `Installa.cmd` / `Install.cmd`: un doppio clic installa tutto (desktop, voce, modelli, collegamenti) e avvia Lucy. One double-click installs everything and starts Lucy.
- Python privato gestito da [uv](https://github.com/astral-sh/uv) dentro la cartella di Lucy: nessun Python da installare, il Python di sistema (anche 3.14/3.15) non viene mai toccato. Lucy brings its own private Python; the system Python is never touched.
- Dipendenze bloccate con hash SHA-256, modelli verificati con SHA-256, download ripristinabili senza `curl.exe`. Hash-locked dependencies, SHA-256 verified models, resumable downloads.
- `scripts/bootstrap.ps1`: installazione con una riga di PowerShell. One-line PowerShell install.
- Release ZIP con `LucyAI.exe` già compilato (workflow `release.yml`). Release ZIPs ship a prebuilt executable.

**Comprensione del contesto e Guidami / Context and Guide me**
- Motore di percezione: istantanea semantica dei comandi della finestra attiva via UI Automation con cache. Perception engine with a cached semantic snapshot of the foreground window.
- Router delle intenzioni di livello 0, senza LLM, in italiano e inglese. Level-0 intent router, no LLM.
- Modalità Guidami: «dov'è Esporta?» evidenzia il comando e aspetta il tuo clic. Lucy non clicca mai. Guide me mode highlights the command and waits for your click.
- «Cosa posso cliccare qui?» elenca i comandi principali. "What can I click here?" lists the main commands.
- LLM locale facoltativo (llama.cpp, solo indirizzi locali) tramite `models\llm.json`. Optional local LLM, loopback only.
