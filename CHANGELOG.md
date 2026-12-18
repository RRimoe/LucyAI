# Changelog

## 0.4.0

**Controllo di finestre, mouse e tastiera / Window, mouse and keyboard control**
- Tre modalità: **Osserva**, **Guidami** (predefinita) e **Agisci**, dal menu, dal pannello o a voce. Three modes: Observe, Guide me (default) and Act.
- In modalità Agisci Lucy preme comandi con un nome (UI Automation prima, clic solo come ripiego), gestisce le finestre, scorre, torna indietro, copia, regola il volume e apre app solo dal menu Start. In Act mode Lucy presses named controls, handles windows, scrolls, goes back, copies, changes volume and opens apps from Start menu shortcuts only.
- Sicurezza: Ctrl+Alt+X ferma tutto, verifica della finestra prima di ogni passo, le mani dell'utente hanno la precedenza, conferma a voce per chiusure e comandi sensibili (invia, elimina, paga…), niente app amministrative né campi password, registro locale delle azioni. Safety: kill switch, foreground checks, user input wins, spoken confirmation for sensitive actions, local action log.

**Impostazioni e modello locale / Settings and local model**
- Le scelte (lingua, voce, modalità, posizione…) restano salvate in `%APPDATA%\LucyAI\settings.json`. Choices now persist.
- `InstallaModello.cmd` / `InstallModel.cmd`: rileva RAM e scheda video, sceglie un modello Qwen3.5 adatto, scarica llama.cpp e il modello con SHA-256 verificato. Lucy avvia il modello solo quando serve. Picks and installs a local model sized for the PC; started on demand.
- Pannello: selettore di modalità, stato del modello locale, apertura del registro azioni. Panel: mode selector, local model status, action log.
- Pianificatore più robusto per modelli piccoli (esempi, JSON obbligatorio, un nuovo tentativo) e nuova azione `invoke`, eseguita solo in modalità Agisci. Sturdier planner and a new `invoke` action, Act mode only.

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
