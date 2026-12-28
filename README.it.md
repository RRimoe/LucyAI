<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, una gattina con una stellina"></p>

<h1 align="center">LucyAI</h1>

<p align="center"><b>L’assistente AI per Windows a cui parli, scrivi e affidi compiti, con il cervello sul tuo PC.</b><br>
Controllo del computer a voce e in chat, lavori in background, promemoria e server MCP. Open source, MIT.</p>

<p align="center"><a href="README.md">English</a> · <b>Italiano</b> · versione 1.3.0</p>

---

[LucyAI Native 1.5 in anteprima](docs/NATIVE.md) per Windows x64. Gli ZIP Lite e MiniLM si avviano senza Python. Le istruzioni sotto riguardano la versione classica.

Lucy vive accanto all’orologio di Windows. Chiedile a voce (**Ctrl + Alt + V**) o scrivile (**Ctrl + Alt + C**): trova il pulsante che ti serve, ti mostra dove cliccare oppure lo fa lei. Clicca, scrive, preme le scorciatoie, apre le app e porta avanti un compito in più passaggi. Mentre tu continui a lavorare può scrivere una bozza di mail o riempire un foglio Excel **in background**, e ti avvisa in chat quando ha finito. Voce, memoria e modello linguistico facoltativo girano **sul tuo PC**.

Se hai visto [Skydive di OpenAI](https://techradar.com/ai-platforms-assistants/openais-skydive-is-so-much-more-than-voice-control-for-your-mac-and-its-demo-nearly-brought-me-to-tears) (il Mac comandato a voce) o [OpenClaw](https://clawdocs.org/getting-started/introduction) (l’agente open source che svolge compiti al posto tuo), Lucy gioca nello stesso campo, con una scommessa diversa:

| | LucyAI | Agenti vocali cloud (es. Skydive) | Gateway di agenti (es. OpenClaw) |
| --- | --- | --- | --- |
| Piattaforma | **Windows 10/11** | macOS | Server o desktop, app di chat |
| Dove gira il cervello | **Sul tuo PC** di base; cervello esterno facoltativo | Cloud | Cloud o locale, a scelta |
| Come le chiedi le cose | Voce, chat scritta, scorciatoie | Voce | App di chat, pagina web, terminale |
| Su cosa lavora | Le app sullo schermo (UI Automation), bozze Outlook, file Excel | Le app sullo schermo | Shell, file, browser, API |
| Sicurezza | La tua modalità (Osserva / Guidami / Agisci), «sì» per i passi delicati, Ctrl + Alt + X, niente shell | Del fornitore | Configurabile; spesso shell attiva |
| Usabile da altre AI | Sì, come **server MCP** | No | Usa server MCP |
| Prezzo | Gratis, MIT | Abbonamento | Gratis + costo del modello |

Lucy non è affiliata a OpenAI né al progetto OpenClaw: i nomi servono solo a spiegare cos’è.

## Decision Engine sperimentale

Le regole locali sono attive di default. Anche senza una finestra aperta puoi scrivere «Come puoi aiutarmi?», «Che ore sono?» o «In che modalità sei?». Gli esempi di aiuto cambiano con la modalità e i componenti disponibili.

Per provare il classificatore facoltativo apri **Cervello → Decision Engine → Installa ONNX locale** oppure esegui `Installa.cmd decision`. Dopo l'installazione scegli **Regole + ONNX in prova**. L'ultima stima appare nello stesso menu. Il classificatore osserva solo alcune richieste sconosciute e non esegue azioni. Il normale assistente continua a rispondere con le autorizzazioni già configurate. **Disattivato** ripristina il parser classico. [Prove, requisiti e limiti](docs/DECISION.md).

## Cosa sa fare Lucy

- **Parla o scrive.** Riconoscimento vocale offline e una voce naturale in italiano e inglese (Lucy parla con voce femminile). La chat scritta si apre con Ctrl + Alt + C quando non puoi parlare: in ufficio, in chiamata, di notte. Alle richieste scritte risponde per iscritto.
- **Ti guida.** «Dov’è Esporta?» e Lucy contorna il pulsante e aspetta il **tuo** clic. «Come faccio a creare un grafico?» e, con il modello locale, ti accompagna un passo alla volta, rileggendo la finestra dopo ogni passo.
- **Lo fa al posto tuo.** In modalità **Agisci**, oppure con «fallo tu» durante un compito, Lucy preme pulsanti, scrive testo, preme scorciatoie, apre app, cambia finestra e scorre. I compiti possono passare da un’app all’altra: «apri Excel, crea un file nuovo e fai una tabella con tre colonne: nomi, cose, città».
- **Lavora in background.** «Scrivi una mail a Mario per dirgli che arrivo alle 10» diventa una **bozza** in Outlook (mai inviata), oppure un file `.eml` se usi il nuovo Outlook o un’altra posta. «Nel file spese aggiungi una tabella con le spese di dicembre» scrive direttamente nella cartella di lavoro, anche mentre stai usando Excel per altro. Quando ha finito te lo dice in chat.
- **Ricorda e ti ricorda.** «Ricordami alle 15 di chiamare Marco», «nei giorni feriali alle 9 apri Outlook», «ogni lunedì alle 10 esegui la procedura report settimanale». Le azioni programmate chiedono sempre il tuo «sì» prima di partire.
- **Legge e vede.** Il testo che le app non espongono (immagini, PDF, finestre di errore) lo legge su richiesta con l’OCR del PC; con la visione facoltativa, «cosa vedi?» descrive l’immagine sotto il puntatore.
- **Impara le procedure.** «Registra una procedura», la fai una volta, «salva la procedura come report mensile», e poi la ripete quando vuoi.
- **Ricorda cosa è successo.** «Cosa diceva l’errore?», «che app avevo aperto cinque minuti fa?», «torna alla finestra di prima».
- **Spiega cosa ha fatto.** «Perché hai cliccato Salva?» e Lucy risponde dal suo registro delle azioni: chi l’ha chiesto, quale passo di quale compito, se hai confermato.
- **Suggerisce, con discrezione.** Spento di default: quando arriva un file nei Download, lo stesso errore compare tre volte o copi una data o un indirizzo email, Lucy può proporti una cosa e aspettare il tuo «sì». Mai più di un suggerimento ogni 30 minuti, mai a schermo intero o mentre scrivi.
- **Gestisce i tuoi file.** «Trova il file preventivo», «aprilo», «sposta preventivo.pdf in Documenti», «crea una cartella Fatture sul Desktop». Solo nelle tue cartelle; Lucy non cancella e non sovrascrive mai, e «annulla l’ultimo spostamento» rimette tutto com’era. I comandi del terminale (facoltativi, spenti di default) mostrano sempre il comando intero e aspettano il tuo «sì».
- **Cerca sul web.** «Cerca Leroy Merlin vicino a me» apre il browser. Con la ricerca sul web attiva, «cerca e dimmi…» e «riassumi questa pagina» leggono fino a tre pagine e rispondono con le fonti.
- **Si ricorda di te.** «Ricorda che il mio capo è Marco Rossi, marco@esempio.it», «cosa sai di me?». I ricordi restano cifrati sul tuo PC; «scrivi una mail al mio capo» li usa.
- **È uno strumento per altre AI.** Accendi il server MCP e Claude Desktop, o qualsiasi client MCP, può chiedere a Lucy di leggere la finestra, premere un comando, preparare una bozza di mail o scrivere celle Excel, sempre con le tue regole.

## Installazione su Windows

1. Scarica **LucyAI-…-windows.zip** dalle [Release](https://github.com/RRimoe/LucyAI/releases/latest) (oppure lo [ZIP dei sorgenti](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip); in quel caso l’installazione scarica anche un .NET SDK privato, circa 250 MB, per compilare Lucy). Clic destro, **Estrai tutto**, scegli una tua cartella, per esempio Documenti. Serve Windows 10 o 11 a 64 bit; .NET Framework 4.8 è già incluso in Windows.
2. Doppio clic su **Installa.cmd**. Controlla Windows, scarica la voce offline (circa 1 GB, circa 3 GB su disco), prova le voci, aggiunge **LucyAI** al Desktop e al menu Start e avvia Lucy. Niente privilegi di amministratore. **Non devi installare Python**: Lucy ha il suo Python privato e non tocca quello del tuo PC. Se il download si interrompe, rilancialo: riprende. Senza scaricare lo ZIP: `powershell -c "irm https://raw.githubusercontent.com/RRimoe/LucyAI/main/scripts/bootstrap.ps1 | iex"` (installa in `%LOCALAPPDATA%\LucyAI`).
3. Per i compiti in più passaggi e per scrivere mail e tabelle aggiungi il modello locale: menu dell’icona **Componenti / Add-ons → Modello linguistico locale** (oppure `Installa.cmd modello`). Sceglie un modello Qwen3.5 adatto al tuo PC (circa 1,3 GB con 8 GB di RAM, 3 GB con 16 GB, 6 GB con una scheda video da 8 GB) e ne verifica lo SHA-256.
4. Prova: apri Calcolatrice, punta il **7** e premi **Ctrl + Alt + L**. Poi premi **Ctrl + Alt + C** e scrivi «cosa sai fare?».

Se qualcosa non va: SmartScreen può avvisare che lo script non è firmato (**Ulteriori informazioni → Esegui comunque**, solo per i file di questo repository); alcuni antivirus rallentano il download di `tools\uv.exe` o di Python (consenti la cartella di Lucy e rilancia l’installazione); l’installazione usa il proxy di Windows e deve raggiungere `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`, `pypi.org` e `files.pythonhosted.org`. Per disinstallare chiudi Lucy dal menu ed elimina la sua cartella e i due collegamenti: niente registro, niente PATH, niente Python di sistema. Configurazioni avanzate: [docs/INSTALL.md](docs/INSTALL.md).

## Uso quotidiano

| Per fare questo | Di’ o premi |
| --- | --- |
| Parlare con Lucy | **Ctrl + Alt + V**, poi parla (fino a otto secondi) |
| Scrivere a Lucy | **Ctrl + Alt + C**, scrivi, Invio (↑ richiama i messaggi precedenti, Esc chiude) |
| Che controllo è? | **Ctrl + Alt + L** · «Che cosa sto indicando?» |
| In che app sono? | «Dove sono?» · «Che programma ho aperto?» |
| Trovare un comando | «Dov’è il pulsante Esporta?» · «Come faccio a stampare?» · «Mostrami Inserisci» |
| Elencare i comandi principali | «Cosa posso cliccare qui?» |
| Premere, scrivere, tasti (Agisci) | «Clicca Salva» · «Scrivi Ciao Mario» · «Premi invio» · «Premi ctrl s» |
| Aprire e gestire app (Agisci) | «Apri Blocco note» · «Passa a Chrome» · «Ingrandisci» · «Chiudi questa finestra» · «Scorri giù» |
| Un compito in più passaggi | «Apri Excel e crea una tabella con nomi, cose e città» · «Come faccio un grafico?» · «Fallo tu» · «Aspetta» · «Continua» |
| Bozza di mail in background | «Scrivi una mail a Mario per dirgli che la riunione passa a venerdì» |
| Excel in background | «Nel file spese aggiungi una tabella con affitto 800, luce 60» · «Crea un file excel budget con colonne data, voce, importo» |
| Stato dei lavori | «Cosa stai facendo?» · «A che punto sei?» · «Annulla il lavoro in background» |
| Promemoria e programmazioni | «Ricordami tra 20 minuti di scolare la pasta» · «Ogni giorno alle 9 apri Outlook» · «Quali promemoria ho?» · «Cancella il promemoria 2» |
| Leggere testo o errori | «Leggi qui» · «Leggi l’errore» · «Cosa vedi?» (visione facoltativa) |
| Memoria | «Cosa diceva l’errore?» · «Cosa ho fatto negli ultimi 10 minuti?» · «Torna alla finestra di prima» |
| Perché l’ha fatto? | «Perché hai fatto così?» · «Perché hai cliccato Salva?» · «Cosa hai fatto prima?» |
| Suggerimenti | Menu → **Suggerimenti / Suggestions** · «Attiva i suggerimenti sui download» · «Non chiedermelo più» · «Smetti di darmi suggerimenti» |
| File | «Trova il file preventivo» · «Apri il secondo» · «Sposta preventivo.pdf in Documenti» · «Rinomina preventivo.pdf in offerta» · «Annulla l’ultimo spostamento» |
| Terminale (spento di default) | Menu → Modalità → **Comandi del terminale** · «Esegui il comando Get-Date» → «Sì» |
| Web | «Cerca Leroy Merlin vicino a me» · «Apri il sito leroymerlin.it» · con Menu → **Web → Ricerca sul web** attiva: «Cerca e dimmi chi ha vinto il Giro» · «Riassumi questa pagina» |
| Memoria a lungo termine | «Ricorda che mia moglie si chiama Anna» · «Cosa sai di me?» · «Come si chiama mia moglie?» · «Dimentica la numero 2» · Menu → **Cosa ricordo di te…** |
| Procedure | «Registra una procedura» · «Salva la procedura come …» · «Esegui la procedura …» · «Quali procedure conosci?» |
| Cambiare modalità | Menu → **Modalità / Mode** · il bottone della modalità in chat · «Modalità agisci» · «Guidami» · «Solo osserva» |
| Confermare un passo delicato | «Sì» / «No» (entro 10 secondi), a voce o per iscritto |
| Fermare tutto | **Ctrl + Alt + X** · «Basta» · il pulsante Ferma della chat |
| Pausa | **Ctrl + Alt + P** · doppio clic sull’icona · «Vai in pausa» |

Nel menu dell’icona (clic destro su Lucy vicino all’orologio) trovi anche lingua, memoria, promemoria, componenti, la scelta del cervello, MCP, il registro azioni, la prova della voce, il muto e la posizione. Lucy ricorda le tue scelte in `%APPDATA%\LucyAI\settings.json`.

## Modalità e sicurezza

Lucy ha tre modalità, da scegliere nel menu, nella chat o a voce:

- **Osserva** risponde soltanto. Se le chiedi di agire dice cosa farebbe e non tocca nulla, e non scrive file.
- **Guidami** (quella di partenza) evidenzia il comando e aspetta il tuo clic; per testo e scorciatoie ti dice esattamente cosa scrivere o premere.
- **Agisci** le permette di eseguire le azioni da sola.

Le regole che non cambiano mai:

- **Ctrl + Alt + X ferma subito qualsiasi azione**, anche a metà di una scrittura, e annulla i lavori in background.
- **Le tue mani hanno la precedenza.** Prima di ogni passo Lucy controlla che in primo piano ci sia ancora la stessa finestra della stessa app; se stai muovendo il mouse o scrivendo aspetta un attimo e poi rinuncia.
- **I passi delicati vogliono il tuo sì.** Chiudere una finestra o premere qualcosa che si chiama invia, elimina, acquista, paga, ordina, pubblica, esci, disinstalla o «non salvare» aspetta un «sì» entro 10 secondi. Anche le azioni programmate chiedono.
- **Niente shell, niente percorsi arbitrari.** Lucy apre le app solo dal tuo menu Start, preme solo tasti di un elenco chiuso di 31 scorciatoie (invio, tab, frecce, ctrl+n, ctrl+s, ctrl+c, ctrl+v, ctrl+z, ctrl+t e simili) e non scrive nei terminali, nella finestra Esegui, nei campi password, nelle app avviate come amministratore e nelle sue finestre.
- **Le mail restano bozze.** Lucy non invia mai posta. Il destinatario viene compilato solo se un unico contatto di Outlook corrisponde al nome che hai detto.
- **I file hanno una copia di sicurezza.** Prima di modificare una cartella di lavoro chiusa Lucy la copia in `%LOCALAPPDATA%\LucyAI\backups` (tiene le ultime 20). In un file che hai aperto scrive le celle ma non salva: decidi tu. Nell’Excel nascosto che usa le macro non partono mai.
- **Tutto registrato, niente di privato.** Una riga per azione in `%LOCALAPPDATA%\LucyAI\actions.log` (ora, modalità, azione, app, comando, esito; mai testo digitato, corpo delle mail o contenuto delle celle). Lo apri dal menu con **Registro azioni / Action log**.
- Un compito si ferma da solo dopo 20 passi o 10 minuti, e quando passi a un’app che il compito non ha aperto.

## Il cervello: locale di base, esterno se vuoi

Appena installata Lucy capisce un insieme fisso di frasi senza nessun modello. Il **modello locale** facoltativo (Qwen3.5 con llama.cpp, avviato solo quando serve, solo su questo PC) aggiunge le richieste libere, i compiti passo passo e la scrittura. Il modello riceve le tue parole e i nomi dei comandi sullo schermo, marcati come dati non fidati, e deve rispondere con un piano JSON rigido che Lucy controlla prima di fare qualsiasi cosa. Dalla 1.1 la risposta è vincolata da uno schema JSON costruito per ogni richiesta (solo i comandi sullo schermo, solo i tasti permessi), e un passo su cui il modello è incerto viene mostrato, mai premuto.

I modelli piccoli che girano su un PC normale sbagliano nei compiti lunghi. Se vuoi più potenza, menu → **Cervello / Brain → Configura cervello esterno…** collega un qualsiasi server compatibile OpenAI: [Ollama](https://ollama.com) o [LM Studio](https://lmstudio.ai) sul tuo PC, oppure un’API cloud come OpenAI o OpenRouter. È **spento di default** e serve il tuo consenso esplicito. Lucy ti mostra a quale indirizzo andranno i nomi dei comandi e le tue richieste; password e contenuto dei campi non vengono mai inviati. Gli indirizzi non locali devono usare HTTPS, la chiave API è salvata cifrata con DPAPI di Windows solo per il tuo utente, e se il cervello esterno non risponde Lucy torna al modello locale. Scegliendo di nuovo **Locale** la configurazione resta salvata ma non viene usata. Con **Usa prima il modello locale** spuntato, il cervello esterno viene interpellato solo quando il modello locale è incerto, sbaglia due volte o un compito si blocca.

## Lucy come server MCP

Lucy può essere uno strumento per altri assistenti AI tramite il [Model Context Protocol](https://modelcontextprotocol.io). È **spento di default**. Nel menu scegli **MCP → Assistenti esterni (MCP)**, poi **Copia la configurazione per l’assistente** e incollala nel tuo client, per esempio nel `claude_desktop_config.json` di Claude Desktop:

```json
{ "mcpServers": { "lucy": { "command": "C:\\percorso\\di\\LucyAI\\bin\\LucyMcp.exe" } } }
```

Strumenti: `lucy_status`, `read_window`, `highlight_control`, `press_control`, `window_action`, `open_app`, `switch_window`, `say`, `list_procedures`, `run_procedure`, `draft_email`, `excel_read`, `excel_write`, `background_status`. Ogni chiamata segue la **tua** modalità, le azioni delicate aspettano il **tuo** sì, le app private non vengono lette, il fumetto mostra «Assistente esterno» mentre lavora e Ctrl + Alt + X lo ferma. L’assistente riceve nomi di app e comandi, mai contenuti dei campi o password; `excel_read` restituisce solo l’intervallo richiesto, al massimo 2.000 celle. `LucyMcp.exe` parla con Lucy su un canale locale che solo il tuo utente Windows può aprire.

## Privacy

- Riconoscimento vocale, voce, memoria, OCR, visione e modello locale girano sul tuo PC. Niente esce, a meno che tu non colleghi un cervello esterno o un client MCP, o non attivi la ricerca sul web (le ricerche vanno a DuckDuckGo e ai siti delle pagine).
- Nessuno screenshot, tranne la singola immagine su richiesta per «leggi…» e «cosa vedi?», tenuta in memoria o per un attimo in un file temporaneo privato. Campi password e finestre di Lucy vengono oscurati prima; gestori di password e finestre della banca non vengono mai letti.
- La memoria registra solo nomi delle app, titoli delle finestre e messaggi delle finestre di dialogo: mai tasti premuti, valori dei campi o documenti, e niente da gestori di password, pagine bancarie o navigazione privata. Nel menu scegli **Solo RAM** (predefinito), **Anche su disco** (cifrato con DPAPI) o **Spenta**, e aggiungi le tue app private con `"privateApps": "Signal, MiaBanca"` in `settings.json`.
- I ricordi che chiedi a Lucy di tenere sono in `%APPDATA%\LucyAI\facts.json`, cifrati con DPAPI; vanno al cervello esterno solo se spunti la casella apposita.
- La conversazione in chat resta in memoria e sparisce quando chiudi Lucy. I promemoria sono in `%APPDATA%\LucyAI\tasks.json`, le procedure in `procedures.json`.
- Le etichette sullo schermo possono contenere informazioni private e venire lette ad alta voce: metti il muto o la pausa prima di condividere lo schermo.

## Limiti

UI Automation può non vedere alcuni pulsanti in certe app, nei browser e nelle aree disegnate a mano. La griglia di Excel e il nuovo Outlook espongono meno delle app classiche, ed è per questo che mail e fogli di calcolo hanno anche una via diretta in background. Il modello locale va meglio sui compiti brevi; per quelli lunghi usa il cervello esterno o guidala passo passo. Excel in background richiede Microsoft Excel installato (i CSV no). Lucy finora è stata provata da poche persone: segnala pure cosa non funziona.

## Sviluppo

| Parte | Cosa fa |
| --- | --- |
| [Desktop](src/Program.cs) · C# / WPF | Mascotte, menu, scorciatoie, chat ([ChatBox](src/ChatBox.cs)), finestra in primo piano |
| [Comprensione](src/Intent.cs) | Frasi in italiano e inglese, comandi composti |
| [Mani](src/Hands.cs) e [azioni](src/Actions.cs) | Modalità, controlli di sicurezza, scrittura, scorciatoie, esecuzione |
| [Compiti](src/Mission.cs) | Compiti passo passo che seguono le app che aprono |
| [Background](src/Background.cs) | Coda dei lavori, [bozze Outlook](src/Office.cs), [Excel e CSV](src/Sheets.cs) |
| [Promemoria](src/Tasks.cs) | Promemoria, procedure e richieste programmate |
| [Cervello](src/Brain.cs) | Modello locale o esterno facoltativo, consenso e chiave |
| [Lettura e memoria](src/Ocr.cs) | OCR, visione locale e [memoria degli eventi](src/Memory.cs) |
| [Worker](voice/worker.py) · Python | [Silero VAD](https://github.com/snakers4/silero-vad), [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) con [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), [Kokoro 82M](https://huggingface.co/hexgrad/Kokoro-82M) con [kokoro-onnx](https://github.com/thewh1teagle/kokoro-onnx), il [pianificatore e scrittore](voice/brain.py) |
| [Server MCP](mcp/Bridge.cs) · C# | `LucyMcp.exe`: MCP su stdio (dal 2024-11-05 al 2026-07-28) su un canale per utente ([host](src/McpHost.cs)) |
| [Installazione](scripts/install.ps1) · PowerShell 5.1 | Python privato con uv, modelli, componenti, collegamenti |

Si compila con il [.NET SDK](https://dot.net) 8 o successivo: `build.cmd`, oppure `dotnet build LucyAI.csproj -c Release`. L’app usa .NET Framework 4.8, già incluso in Windows, quindi chi la usa non installa runtime. Esegui `build.cmd test` in una sessione Windows interattiva e `python -m unittest discover -s tests` per i test senza dispositivi. La [CI Windows](.github/workflows/windows.yml) li esegue a ogni push; un tag `v*` pubblica lo ZIP con [release.yml](.github/workflows/release.yml). Contributi, segnalazioni e nuove frasi in qualsiasi lingua sono benvenuti.

LucyAI è rilasciata con [licenza MIT](LICENSE). I pesi dei modelli si scaricano a parte e mantengono le loro licenze (Silero VAD MIT, Parakeet CC-BY-4.0, Kokoro Apache-2.0, Qwen Apache-2.0).

<sub>Parole chiave: assistente AI per Windows, controllo vocale del PC, agente che usa il computer, LLM locale, riconoscimento vocale offline, alternativa open source a Skydive per Windows, alternativa locale a OpenClaw, server MCP, UI Automation, automazione Outlook ed Excel, accessibilità.</sub>
