<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, una gattina con una stellina"></p>

# LucyAI · 0.7.1

[English](README.md) · **Italiano**

Lucy riconosce i controlli sotto il puntatore e risponde in italiano e inglese a un insieme di comandi vocali. La voce funziona in locale. Nella modalità facoltativa **Agisci** può anche premere un pulsante, aprire un’app o gestire le finestre al posto tuo, sempre con le regole di sicurezza descritte sotto. La conversazione libera è prevista per versioni successive.

## Primo avvio

1. Chiudi la vecchia versione dal menu vicino all’orologio. Scarica **LucyAI-…-windows.zip** dalle [Release](https://github.com/RRimoe/LucyAI/releases/latest) (oppure lo [ZIP del progetto](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip); in quel caso l’installazione scarica anche .NET SDK, circa 250 MB, per compilare Lucy). Fai clic destro, scegli **Estrai tutto** e indica una tua cartella, per esempio Documenti. Serve Windows 10 o 11 a 64 bit con .NET Framework 4.8 (già incluso nelle versioni attuali di Windows).
2. Fai doppio clic su **Installa.cmd**. Controlla Windows, prepara Lucy, scarica la voce offline (circa 1 GB da GitHub e PyPI, circa 3 GB su disco), esegue il test delle quattro voci, aggiunge **LucyAI** al Desktop e al menu Start e avvia Lucy. Non servono privilegi amministrativi. **Non devi installare Python**: Lucy scarica un Python privato nella sua cartella e non usa né modifica il Python già presente sul PC, qualunque sia la versione. Se il download si interrompe, riapri Installa.cmd: riprende da dove era rimasto. Senza scaricare lo ZIP a mano puoi usare PowerShell: `powershell -c "irm https://raw.githubusercontent.com/RRimoe/LucyAI/main/scripts/bootstrap.ps1 | iex"` (installa in `%LOCALAPPDATA%\LucyAI`).
3. Apri Calcolatrice, punta **7** senza cliccare e premi **Ctrl + Alt + L**. Cerca il contorno verde e il nome del pulsante. Se Windows ha una voce SAPI adatta, Lucy può già leggere il nome. Il fumetto funziona anche senza audio.
4. In seguito avvia Lucy dal collegamento **LucyAI**. Per aggiungere o riparare solo la voce scegli **Componenti / Add-ons → Voce offline** dal menu dell’icona (oppure esegui `Installa.cmd voce`). Dallo stesso menu installi anche OCR, modello linguistico locale e visione, tutti facoltativi.
5. Premi **Ctrl + Alt + V** e aspetta **Ti ascolto**. Chiedi «Che tasto è?» e tieni il mouse sul controllo fino alla risposta. Al primo uso il caricamento può durare qualche secondo.

Se qualcosa non va:

- **Windows ha protetto il PC** (SmartScreen): script ed eseguibile non sono firmati. Scegli **Ulteriori informazioni → Esegui comunque** solo per file scaricati da questo repository.
- **Antivirus**: alcuni prodotti rallentano o bloccano il download di `tools\uv.exe` o di Python. Consenti la cartella di Lucy e riapri Installa.cmd.
- **Proxy o firewall**: l’installazione usa le impostazioni proxy di Windows. Devono essere raggiungibili `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`, `pypi.org` e `files.pythonhosted.org`.
- **Spazio su disco**: lascia circa 3 GB liberi sull’unità della cartella di Lucy.
- **Disinstallazione**: chiudi Lucy dal menu, elimina la cartella di Lucy e i due collegamenti LucyAI. Nient’altro viene modificato: niente registro, niente PATH, nessun Python di sistema.

Dettagli per utenti esperti (installazione offline, aggiornamenti, Python personale): [docs/INSTALL.md](docs/INSTALL.md).

Scegli **Lingua / Language** dal menu dell’icona vicino all’orologio. Lucy parte in italiano sui sistemi italiani, in inglese sugli altri. Riconosce i comandi in entrambe le lingue e risponde nella lingua scelta. Le etichette delle app rimangono nella lingua originale. Lucy ricorda le tue scelte (lingua, voce, modalità, posizione) in `%APPDATA%\LucyAI\settings.json`.

| Azione | Tasti o frase |
| --- | --- |
| Riconosci il controllo | Ctrl + Alt + L · «Che cosa sto indicando?» |
| Ascolta una richiesta | Ctrl + Alt + V · fino a otto secondi |
| Scrivi invece di parlare | Ctrl + Alt + C · scrivi la richiesta e premi Invio; Lucy risponde per iscritto, senza parlare |
| Identifica il processo attivo | «Dove sono?» |
| Guidami a un comando | «Dov’è il pulsante Esporta?» · «Dove clicco per salvare?» · «Come faccio a stampare?» · «Mostrami Inserisci» |
| Elenca i comandi principali | «Cosa posso cliccare qui?» |
| Leggi il testo sotto il puntatore | «Leggi qui» · «Cosa c’è scritto qui?» |
| Leggi un messaggio di errore | «Leggi l’errore» · «Cosa dice il messaggio?» |
| Descrivi un’immagine (visione locale facoltativa) | «Cosa vedi?» · «Descrivi questa immagine» |
| Interrompi la guida | Ctrl + Alt + X · «Lascia stare» · cambia finestra |
| Cambia modalità | Menu → **Modalità / Mode** · «Modalità agisci» · «Guidami» · «Solo osserva» |
| Premi un comando (Agisci) | «Clicca Salva» · «Premi OK» |
| Apri un’app dal menu Start (Agisci) | «Apri Blocco note» · «Apri Calcolatrice» |
| Gestisci la finestra (Agisci) | «Chiudi questa finestra» · «Riduci a icona» · «Ingrandisci» · «Ripristina» · «Passa a Chrome» |
| Pagina, appunti e volume (Agisci) | «Scorri giù/su» · «Torna indietro» · «Copia» · «Alza/abbassa il volume» · «Muto» |
| Conferma o rifiuta un’azione delicata | «Sì» · «Conferma» · «Procedi» · «No» (entro 10 secondi) |
| Ferma qualsiasi azione | Ctrl + Alt + X · «Basta» |
| Saluto e aiuto | «Mi senti?» · «Cosa sai fare?» |
| Interrompi voce, ascolto e ispezione | Ctrl + Alt + X |
| Pausa o ripresa | Ctrl + Alt + P · doppio clic sull’icona |
| Pausa vocale | «Vai in pausa» |
| Torna alla finestra di prima (memoria) | «Torna alla finestra di prima» · «Torna a quella di prima» (in Agisci cambia finestra, altrimenti Lucy ti dice qual era) |
| Cosa diceva l’ultimo errore (memoria) | «Cosa diceva l’errore?» · «Cosa c’era scritto nell’errore di prima?» |
| Un programma di prima (memoria) | «Che programma avevo aperto cinque minuti fa?» · «…mezz’ora fa» · «…prima?» |
| Breve riepilogo (memoria) | «Cosa ho fatto negli ultimi 10 minuti?» |
| Memoria accesa, spenta o cancellata | Menu → **Memoria / Memory** → Spenta · Solo in RAM · Anche su disco · Dimentica tutto |
| Installa le parti facoltative | Menu → **Componenti / Add-ons** |
| Più azioni in una frase | «Apri Blocco note e ingrandisci» · «Clicca Inserisci, poi clicca Grafico» |
| Un compito passo per passo (modello locale) | «Come faccio a creare un grafico?» · «Vabbè, fallo tu» · «Aspetta» · «Continua» |
| Insegna e ripeti una procedura | «Registra una procedura» · «Salva la procedura come …» · «Esegui la procedura …» · «Quali procedure conosci?» |
| Fai usare Lucy ad altri assistenti | Menu → **MCP** (spento di default) |
| Chiudi | Menu → Esci |

Se una scorciatoia è occupata, usa i comandi ritardati del menu e torna nell’app entro tre secondi. Dal menu puoi anche provare o disattivare la voce, scegliere Nicola o Michael e spostare Lucy in alto.

### Guidami

Chiedi dov’è un comando: Lucy legge i pulsanti, i menu, le schede, le caselle e i collegamenti con un nome nella finestra attiva, sceglie il più adatto (tollera accenti, sinonimi come salva/save e piccoli errori) e lo circonda con un contorno ambra pulsante: «Eccolo: pulsante Esporta. Clicca quando sei pronto.» Poi aspetta fino a 30 secondi che sia **tu** a cliccarlo e dice «Fatto!». In modalità Guidami Lucy non clicca mai al posto tuo. Se più comandi corrispondono, li elenca e ti chiede di ripetere il nome completo. Cambiare finestra, Ctrl + Alt + X o «Lascia stare» chiudono la guida. Lucy non legge il contenuto dei campi, i documenti né i campi password; i menu a comparsa aperti sono finestre separate e per ora non vengono cercati.

### Modalità

Scegli la modalità dal menu (**Modalità / Mode**) o a voce. **Osserva** risponde soltanto: se le chiedi di agire, Lucy dice cosa farebbe e non tocca nulla. **Guidami** (predefinita) evidenzia il comando e aspetta il tuo clic, come sopra; per le azioni su finestre e sistema spiega cosa serve e propone la modalità Agisci. **Agisci** permette a Lucy un piccolo insieme fisso di azioni: premere un comando con un nome nella finestra attiva (tramite UI Automation, con un clic al centro solo se il comando non offre altro), chiudere, ridurre a icona, ingrandire o ripristinare la finestra, passare a un’altra finestra aperta, scorrere, tornare indietro, copiare la selezione, regolare il volume, oppure aprire un’app **solo** dai collegamenti del tuo menu Start (più Calcolatrice, Blocco note, Paint, Strumento di cattura e Foto di Windows). Lucy non scrive testo, non esegue comandi e non apre percorsi arbitrari.

**Sicurezza in modalità Agisci.** Ctrl + Alt + X ferma subito qualsiasi azione. Prima di ogni passo Lucy controlla che in primo piano ci sia ancora la stessa finestra della stessa app; se stai muovendo il mouse o scrivendo aspetta un attimo e poi rinuncia: le tue mani hanno sempre la precedenza. Chiudere una finestra, o premere qualcosa che si chiama invia, elimina, cancella, acquista, paga, ordina, pubblica, esci, disinstalla o «non salvare», richiede un «sì» a voce entro 10 secondi. Lucy rifiuta i campi password, le app avviate come amministratore, i terminali (per Ctrl + C) e le proprie finestre, e chiude le finestre in modo gentile (come la × della barra del titolo), mai terminando un processo. Dopo ogni azione verifica il risultato quando può e te lo dice. Ogni azione viene scritta in una riga (ora, modalità, azione, app, tipo e nome del comando, esito; mai testo digitato o contenuti dei campi) in `%LOCALAPPDATA%\LucyAI\actions.log`, tenuto intorno a 1 MB; aprilo dal menu con **Registro azioni / Action log**.

### Compiti in più passaggi

Molte cose richiedono più di un clic. **Senza nessun modello** puoi chiedere da due a quattro azioni in una frase e Lucy le esegue in ordine: «Apri Blocco note e ingrandisci», «Scorri giù e poi copia», «Clicca Inserisci, poi clicca Grafico». Ogni parte segue le regole della modalità: in Guidami Lucy evidenzia un comando alla volta e aspetta il tuo clic.

**Con il modello locale facoltativo** chiedi come si fa qualcosa, per esempio «Come faccio a creare un grafico?». Lucy evidenzia il primo comando e aspetta il tuo clic. Poi rilegge la finestra e chiede al modello solo il passo successivo, con l’obiettivo e i passi già fatti, fino alla fine. Puoi intervenire quando vuoi:

- «Vabbè, fallo tu»: Lucy preme il comando che ti stava indicando e completa da sola i passi rimanenti, con tutte le regole di sicurezza di Agisci (i passi delicati chiedono sempre un «sì»). Funziona anche dalla modalità Guidami, solo per questo compito; mai in Osserva.
- «Aspetta» ferma e tiene il compito; «Continua» riprende.
- Una correzione, come «Aspetta, lo preferisco a torta», aggiorna l’obiettivo e ripianifica.
- Ctrl + Alt + X, «Basta» o il passaggio a un’altra app chiudono il compito. Un compito si ferma da solo dopo 8 passi o 5 minuti.

### Procedure salvate

Insegna a Lucy una cosa che fai spesso. Di’ «Registra una procedura», poi fai tu i clic, uno alla volta, nella stessa app: Lucy annota il nome di ogni comando che premi. Di’ «Salva la procedura come report mensile». Puoi salvare così anche un compito appena finito con lei. Poi «Esegui la procedura report mensile» la ripete passo per passo con la tua modalità: in Guidami evidenzia ogni passo e aspetta il tuo clic, in Agisci preme lei con le solite regole di sicurezza. «Quali procedure conosci?» le elenca, «Dimentica la procedura …» ne cancella una. Le procedure contengono solo nomi di app e di comandi, in `%APPDATA%\LucyAI\procedures.json`.

### Assistenti esterni (MCP)

Lucy può fare da strumento per altri assistenti, locali o cloud, tramite il [Model Context Protocol](https://modelcontextprotocol.io). È **spento di default**. Dal menu scegli **MCP → Assistenti esterni (MCP)**, poi **Copia la configurazione per l’assistente** e incollala nelle impostazioni MCP del tuo assistente (per esempio `claude_desktop_config.json` di Claude Desktop):

```json
{ "mcpServers": { "lucy": { "command": "C:\\percorso\\di\\LucyAI\\bin\\LucyMcp.exe" } } }
```

L’assistente ottiene dieci strumenti: `lucy_status`, `read_window`, `highlight_control`, `press_control`, `window_action`, `open_app`, `switch_window`, `say`, `list_procedures` e `run_procedure`. Comanda sempre Lucy: ogni chiamata segue **la tua** modalità (Osserva rifiuta, Guidami evidenzia soltanto e aspetta il tuo clic, Agisci preme), le azioni delicate aspettano il **tuo** «sì» a voce, le app private non vengono lette, il fumetto mostra «Assistente esterno» quando ne lavora uno e Ctrl + Alt + X lo ferma. L’assistente riceve i nomi dell’app e dei comandi della finestra attiva, mai contenuti dei campi, documenti o password; se quei nomi escono dal PC dipende dall’assistente che colleghi. `LucyMcp.exe` parla con Lucy attraverso un canale locale che solo il tuo utente Windows può aprire.

### Leggi e guarda

Alcuni testi non sono esposti a UI Automation: immagini con scritte, PDF, aree disegnate, finestre particolari. Punta il testo e chiedi «Leggi qui», oppure «Leggi l’errore» per la finestra di dialogo in primo piano: Lucy fa **una** foto solo di quell’area, la legge con il riconoscimento del testo (OCR) su questo PC e ti dice al massimo circa due frasi. Quando «Dov’è …?» non trova un comando con quel nome, Lucy legge anche la finestra ed evidenzia il testo corrispondente allo stesso modo (solo Guidami: non clicca mai su un testo trovato così, in nessuna modalità). Lucy usa l’OCR integrato in Windows 10/11 (niente da scaricare; legge italiano e inglese se la lingua è installata in Windows). Se Windows non ha l’OCR per queste lingue, scegli **Componenti → Lettura del testo di riserva (OCR)** dal menu (`Installa.cmd ocr`, circa 85 MB) per un OCR locale di riserva. Con il modello locale facoltativo e la sua parte visiva (**Componenti → Visione locale**, `Installa.cmd visione`, circa 0,7–0,9 GB in più), «Cosa vedi?» descrive in una o due frasi l’immagine sotto il puntatore. Le immagini non vengono mai salvate: restano in memoria, o per un attimo in un file temporaneo privato cancellato subito dopo la lettura. I campi password e le finestre di Lucy vengono oscurati prima; gestori di password e finestre di banche non vengono letti affatto. Il testo letto viene detto e mostrato, mai registrato.

**Modello locale facoltativo (spento di default).** Se una richiesta non è capita, Lucy può chiedere a un modello linguistico in esecuzione su questo PC. Il modo semplice: scegli **Componenti → Modello linguistico locale** dal menu (oppure esegui `Installa.cmd modello`). Controlla memoria e scheda video del PC, sceglie un modello Qwen3.5 adatto (circa 1,3 GB su un PC con 8 GB, circa 3 GB con 16 GB, circa 6 GB con una scheda video da 8 GB), lo scarica con llama.cpp nella cartella di Lucy (SHA-256 verificato) e chiede conferma prima di scaricare. Lucy poi avvia il modello solo quando serve, solo su questo PC. Puoi anche usare un tuo server compatibile OpenAI e scrivere tu `models\llm.json`: vedi [docs/INSTALL.md](docs/INSTALL.md#modello-locale-facoltativo). Sono accettati solo indirizzi locali (loopback), proxy e reindirizzamenti vengono ignorati e il modello riceve la tua frase e l’elenco dei nomi dei comandi, marcati come dati. La risposta deve essere un piano JSON rigoroso che può solo indicare un comando dell’elenco, chiedere di premerlo (eseguito solo in modalità Agisci, con gli stessi controlli; altrimenti viene solo evidenziato) o rispondere con una breve frase. Richiede la voce installata. Cancella `models\llm.json` per disattivarlo.

**Interrompimi parlando** è disattivato all’avvio. Se lo abiliti, Lucy ascolta durante le risposte alle richieste vocali. Usa le cuffie per evitare l’eco. Puoi dire «Basta» o fare un’altra domanda supportata. Il punto giallo indica che il microfono è attivo.

### Memoria

Lucy tiene una breve cronologia di ciò che succede sul desktop: a quale app o finestra sei passato, le finestre principali aperte e chiuse, gli avvisi e gli errori comparsi con il loro messaggio. Chiedi «torna alla finestra di prima», «cosa diceva l’errore?», «che programma avevo aperto cinque minuti fa?» o «cosa ho fatto negli ultimi 10 minuti?». In modalità Agisci Lucy ti riporta alla finestra, con i soliti controlli di sicurezza; in Guidami e Osserva ti dice qual era e di premere Alt + Tab. Scegli dal menu **Memoria / Memory**: **Solo in RAM** (predefinita: l’ultima ora, al massimo 200 eventi, sparisce quando chiudi Lucy), **Anche su disco** (a scelta: le ultime 24 ore in `%LOCALAPPDATA%\LucyAI\memory.jsonl`, ogni riga cifrata con DPAPI di Windows per il tuo utente) oppure **Spenta**. **Dimentica tutto** cancella la memoria e il file; uscire dalla modalità su disco elimina il file. La pausa interrompe la registrazione.

## Riservatezza e limiti

- Il badge mostra il processo in primo piano. Su richiesta Lucy visualizza il titolo della finestra, il tipo di controllo e alcune etichette dei comandi. Le etichette possono contenere dati personali e vengono lette ad alta voce. Metti in pausa prima di condividere lo schermo. Lucy esclude i campi password dall’evidenziazione e non richiede i valori dei campi.
- La memoria registra solo nomi delle app, titoli delle finestre e messaggi degli avvisi: mai tasti premuti, contenuti dei campi, documenti o campi password, e niente da gestori di password (1Password, Bitwarden, KeePass e altri), pagine di banca o password, navigazione privata (InPrivate, In incognito). Aggiungi le tue app con `"privateApps": "Signal, MiaBanca"` (nomi dei processi, separati da virgole) in `%APPDATA%\LucyAI\settings.json`. I titoli possono comunque contenere dati personali: scegli **Spenta** se condividi lo schermo o il PC.
- Lucy non cattura schermate, tranne la singola immagine su richiesta per «Leggi…» e «Cosa vedi?» (vedi Leggi e guarda), non invia audio a servizi remoti e non salva registrazioni o trascrizioni. Simula clic e tasti solo in modalità Agisci, per le azioni elencate sopra. Cambiare finestra interrompe la richiesta in corso.
- Il riconoscimento dipende dai dati che ogni app espone a Windows. Lucy controlla l’appartenenza dei controlli ospitati da processi diversi, risale dai contenuti interni al pulsante e riconosce gli identificatori delle cifre della Calcolatrice. Browser, app con privilegi elevati e superfici disegnate possono dare risultati parziali. L’OCR legge solo su richiesta; testi piccoli o molto decorati possono essere letti male. Se un’app non risponde entro due secondi, compare un avviso. Se resta bloccata, riapri Lucy.
- Verifica permessi e dispositivi predefiniti se l’audio non funziona. L’ingresso richiede 16 kHz mono. Per reinstallare tutto, chiudi Lucy, rinomina le cartelle models e .voice ed esegui di nuovo lo script di installazione.

## Sviluppo

Il desktop è scritto in C# moderno e WPF e si compila con [.NET SDK](https://dot.net) 8 o successivo (`build.cmd`, oppure `dotnet build LucyAI.csproj -c Release`). Gira su .NET Framework 4.8, già incluso in Windows 10 e 11, quindi chi usa Lucy non installa nessun runtime. Lo ZIP della Release contiene `bin\LucyAI.exe` già compilato; per una copia dei sorgenti senza l’eseguibile, l’installazione scarica un .NET SDK privato in `tools\dotnet` per compilarlo. Il motore Python usa Silero per rilevare la voce, Parakeet per trascriverla e Kokoro per parlare.

Usa `build.cmd test` in una sessione Windows interattiva e `python -m unittest discover -s tests` per i test di voce e installazione senza dispositivi. Il test di installazione usa audio sintetico in memoria. Microfono, altoparlanti, monitor a scale diverse e app reali richiedono una prova sul dispositivo. La [CI Windows](.github/workflows/windows.yml) esegue entrambi a ogni push e l’installazione completa con i modelli su richiesta o con `[models]` nel messaggio del commit. Un tag `v*` pubblica lo ZIP della Release.

LucyAI è distribuita con [licenza MIT](LICENSE). I [modelli](README.md#development) sono distribuiti separatamente e hanno licenze proprie (Silero VAD MIT, Parakeet CC-BY-4.0, Kokoro Apache-2.0, Qwen Apache-2.0). La prossima tappa è la 1.0: installatore firmato, configurazione automatica dell’hardware e gestione dei modelli.
