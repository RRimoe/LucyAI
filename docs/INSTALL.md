# LucyAI per Windows

## Primo avvio

1. Scarica `LucyAI-<versione>-Windows-x64.exe` dall’[ultima release](https://github.com/RRimoe/LucyAI/releases/latest) e aprilo con un doppio clic.
2. Premi **Installa**. Lucy si installa solo per il tuo utente in `%LOCALAPPDATA%\Programs\LucyAI`, senza permessi di amministratore e senza servizi, poi si apre. La ritrovi nel menu Start e, se vuoi, sul desktop.
3. Scrivi «Cosa puoi fare?», «Che ore sono?» o «In che modalità sei?». Usa **Ctrl + Alt + C** per riaprire la chat.

L’installer non ha una firma digitale. Sul tuo PC SmartScreen può fermarlo la prima volta: **Ulteriori informazioni › Esegui comunque**. Sul PC aziendale può bloccarlo una regola dell’IT, e in quel caso serve la loro autorizzazione.

**Aggiornare.** Apri l’installer nuovo e premi **Aggiorna**. Chiude Lucy, sostituisce il programma e la riapre. Impostazioni, ricordi e modelli scaricati restano.

**Rimuovere.** Impostazioni di Windows › App › LucyAI › Disinstalla. Cancella anche i modelli scaricati. Impostazioni e ricordi restano, a meno che togli la spunta.

**Per l’IT.** `--quiet` installa senza finestra per l’utente corrente. Il codice di uscita è 0 se è riuscito, altrimenti il motivo è in `%LOCALAPPDATA%\LucyAI\install.log`. Per rimuovere: `LucyAI.exe --uninstall --quiet`.

## Senza installer: lo ZIP

1. Chiudi la versione precedente dall’icona accanto all’orologio. Estrai tutto lo ZIP in una cartella nuova e scrivibile, autorizzata dalla tua azienda. Non sovrapporre copie diverse.
2. Fai doppio clic su **Installa.cmd**. Apre direttamente `bin\LucyAI.exe`. Il programma resta nella cartella estratta. Non modifica il PATH, non installa servizi e non richiede privilegi elevati.
3. La chat si apre subito. Scrivi «Cosa puoi fare?», «Che ore sono?» o «In che modalità sei?». Usa **Ctrl + Alt + C** per riaprirla.

È richiesta una versione x64 di Windows 10 o 11 con .NET Framework 4.8. Nel pacchetto completo MiniLM è pronto per l’uso offline. Nella copia **Code → Download ZIP** l’app estrae le librerie ONNX incluse e scarica una volta circa 135 MB da Hugging Face. I comandi integrati restano disponibili durante il download. I dati dei modelli sono verificati con SHA-256 prima della sostituzione. Se manca un file puoi riprovare dal menu dell’icona vicino all’orologio, **Impostazioni · Modelli**.

## Funzioni e modelli

- I comandi locali funzionano senza modello generativo. **Guidami** è la modalità iniziale. **Ctrl + Alt + X** interrompe il compito.
- **Comandi locali → Decision Engine → Regole + ONNX in prova** abilita le stime di MiniLM. Vedi [come misurarle](DECISION.md).
- **Impostazioni · Modelli** offre due download facoltativi e separati da Hugging Face e GitHub. Il **modello decisionale** (d3-lite, 1,1 GB, o d3-nano, 2,6 GB) sceglie cosa fare e quale comando usare. Il **modello che scrive** (Qwen 3.5 2B, 1,3 GB, o Gemma 4, da 2,6 a 6,7 GB) serve solo quando Lucy deve conversare o scrivere un testo. Lucy propone quelli adatti al PC: vedi [come sceglie](MODELS.md). Girano sul PC solo quando servono e richiedono il permesso di eseguire `llama-server.exe`. Le configurazioni esistenti in `models\steps.json` e `models\llm.json` vengono conservate.
- Con il modello decisionale puoi chiedere «come faccio a…» o «crea una tabella…». Lucy legge i nomi dei comandi nella finestra e propone un passo alla volta. In **Guidami** clicchi tu, poi continua. In **Agisci** esegue lei, con conferma per i passi delicati. La prima risposta dopo una pausa è più lenta perché il modello va ricaricato: quello decisionale si chiude da solo dopo 10 minuti senza richieste, l’altro dopo 3. Con il solo modello decisionale Lucy scrive le parole che le detti («scrivi: comprare il latte»), ma non conversa e non compone testi. Con il solo modello che scrive, i passi li sceglie lui. **Registro del modello** nel menu contiene solo tempi ed esiti, mai le tue parole.
- **Voce.** Alla prima apertura Lucy scarica Parakeet Ultra (670 MB da Hugging Face) in `models\speech-ultra`. Puoi annullare e riprenderlo da **Impostazioni · Modelli**; finché manca, **Ctrl + Alt + V** usa la dettatura di Windows, che capisce meno: Lucy lo scrive mentre ascolta. **Impostazioni · Modelli · Prova microfono** mostra che cosa ha capito, in quanto tempo e se il volume va bene, senza eseguire nulla. Il riconoscimento gira in un secondo processo `LucyAI.exe --ears`, che occupa circa 900 MB mentre trascrive e li libera dopo tre minuti senza richieste (dieci con almeno 12 GB di memoria, trenta con 16 GB). Un rumore forte vicino al microfono, come una ventola, rende ancora meno preciso il testo.
- **«Ehi Lucy»** è spento finché non lo accetti. Un modello piccolo ascolta solo il nome; quando crede di sentirlo, Parakeet controlla le parole. L’audio resta in memoria finché dura la frase, non viene scritto su disco né inviato. Il microfono è spento in pausa, con il PC bloccato e con un clic sull’icona accanto a Lucy.
- **Lettura dello schermo.** Le lettere molto piccole (8 punti al 100%) senza smussatura possono essere lette con qualche errore, per esempio «enrore» per «errore»: ingrandire la finestra aiuta. Se il lettore di Lucy non è installato, usa quello di Windows.
- In questa versione non sono disponibili la conversazione duplex, i modelli remoti o le risposte da pagine web. Puoi aprire ricerche nel browser.

## Server MCP collegati

Un server MCP offre strumenti a un assistente: meteo, GitHub, note, casa, file. Lucy non ne include e non ne installa. Aggiungi solo quelli di cui conosci chi li pubblica.

1. Dal menu di Lucy apri **MCP → Server collegati**.
2. Incolla una di queste cose e premi **Aggiungi**: l’indirizzo `https://…`, il comando (per esempio `npx -y nome-del-server`), oppure il blocco `{"mcpServers": …}` dalla pagina del server. Le chiavi vanno in `env` per i programmi e in `headers` per gli indirizzi.
3. Lucy chiede conferma, si collega e legge l’elenco degli strumenti. In **Permessi degli strumenti** scegli per ognuno: **Chiedi ogni volta**, **Mai** o, se dichiara di leggere soltanto, **Senza chiedere**.
4. In **Agisci** scrivi «chiedi a Meteo se piove a Roma», «cerca su GitHub i bug aperti» o «usa Casa per spegnere la luce». Se non nomini il server, Lucy lo propone solo quando la corrispondenza è chiara, e chiede sempre.

Cosa succede ai dati:

- Al server arrivano solo i valori che vedi nella conferma. Lucy non invia schermate, altri file, la chat o i ricordi. Rifiuta le frasi che sembrano contenere password o codici.
- **Senza chiedere** vale solo se nomini il server e se ogni valore è nelle tue parole. Con una finestra privata davanti Lucy chiede comunque.
- Se la definizione di uno strumento cambia, Lucy non lo usa finché non confermi di nuovo.
- Se il server non risponde durante un’operazione che può modificare dati, Lucy lo dice: controlla prima di riprovare, perché potrebbe averla già eseguita.
- Un comando esegue un programma con i tuoi permessi di Windows. Lucy lo avvia senza finestra solo quando serve e lo chiude dopo tre minuti. La sua autorizzazione aziendale resta dell’IT.
- L’elenco è in `%APPDATA%\LucyAI\mcp-servers.dat`, cifrato per il tuo utente Windows. **Rimuovi** cancella anche chiavi e permessi. Il registro azioni riporta solo server, strumento ed esito.

Limiti attuali: non c’è l’accesso con finestra del browser (OAuth), quindi serve una chiave. Il vecchio trasporto SSE non è supportato. Lucy compila testi, numeri, scelte ed elenchi semplici, non strutture annidate. Senza il modello che scrive può usare gli strumenti di ricerca e quelli a cui basta una parola.

## Microsoft Learn facoltativo

1. Apri **MCP → Microsoft Learn → Consenti ricerche in sola lettura** dall’icona di Lucy e conferma. Puoi togliere la spunta quando vuoi. Il server per gli assistenti esterni ha un permesso distinto.
2. **Verifica connessione** controlla il catalogo degli strumenti su `https://learn.microsoft.com/api/mcp`. Il menu indica l’esito dell’ultimo controllo. Se il servizio non è raggiungibile, i comandi locali continuano a funzionare.
3. Scrivi «Cerca su Microsoft Learn tabelle pivot Excel». In Guidami o Osserva vedrai l’anteprima. Passa ad **Agisci** e ripeti la richiesta per inviare i termini di ricerca. Non includere dati riservati. Lucy scarta alcune richieste sospette, ma il filtro non può riconoscere ogni dato personale.
4. Scegli un risultato per aprire il browser. **Ctrl + Alt + X** interrompe l’attesa e scarta i risultati tardivi. Una richiesta già trasmessa non può essere ritirata.

Questa voce usa un solo strumento, `microsoft_docs_search`. Accetta risposte JSON o SSE, verifica schema e permessi a ogni ricerca e mostra solo titoli e link HTTPS del dominio Microsoft Learn. Non esegue istruzioni restituite dal servizio. Non invia a Microsoft schermate, file o il resto della chat. Il comando è disponibile direttamente in chat e a voce. Non è esposto agli assistenti esterni.

## Problemi di avvio

Se Lucy non parte, l’installer mostra il motivo e un codice. **Copia i dettagli** prepara il testo da mandare all’IT. Con lo ZIP fa lo stesso **Installa.cmd**, che crea `Diagnosi.txt` nella stessa cartella.

| Codice | Significato | Cosa fare |
| --- | --- | --- |
| 1260 | Una regola aziendale (AppLocker o simili) consente solo programmi approvati | Serve l’autorizzazione dell’IT |
| 4551, 577 | Il controllo delle app di Windows blocca i programmi senza firma | Sul PC aziendale decide l’IT. Microsoft non permette eccezioni per una singola app |
| 225, 226 | L’antivirus ha fermato il file | Lascialo attivo e segnala il file |
| 5 | Accesso negato | Regola aziendale, antivirus o permessi della cartella |
| missing | Manca `bin\LucyAI.exe` | Estrai tutto lo ZIP. Se era già estratto controlla la quarantena |
| closed | Lucy si è aperta e chiusa | Invia `Diagnosi.txt` |

**Per l’IT.** Lucy è un’app desktop .NET Framework 4.8 senza firma digitale. Gira con i permessi dell’utente, non installa servizi o driver e non modifica il sistema. Per autorizzarla usa l’impronta SHA-256 riportata in `Diagnosi.txt`, che cambia a ogni versione. I file da autorizzare sono `bin\LucyAI.exe`, `bin\lucy_decision.dll` e le librerie `onnxruntime*.dll`. Il file `bin\LucyMcp.exe` e i modelli con `llama-server.exe` sono facoltativi. Lucy legge i comandi della finestra attiva, registra scorciatoie globali e, con il consenso dell’utente, può cliccare e scrivere al suo posto. È utile dirlo a chi valuta la richiesta.

Il solo eseguibile desktop è `bin\LucyAI.exe`. Il bridge `bin\LucyMcp.exe` è riservato ai client MCP. Se Windows nega l’accesso, comunica all’IT il nome del file, il percorso, l’orario e il messaggio. Gli eseguibili non sono firmati. Non disabilitare le protezioni. Se MiniLM non si carica, chiedi all’IT di controllare le autorizzazioni delle librerie e il runtime Microsoft Visual C++ x64. La chat di base resta utilizzabile se è consentito l’avvio di LucyAI.

Le preferenze restano in `%APPDATA%\LucyAI\native-settings.json`. Memoria, procedure, promemoria e registri possono essere condivisi con una versione precedente nelle cartelle LucyAI del profilo. La nuova versione non rimuove i vecchi ambienti sul disco. Se usi lo ZIP, per rimuovere l’app esci dal menu e cancella la sola cartella estratta.

## Per sviluppatori

`bin\Tests.exe --decide <cartella vuota> 3 1` scarica il modello decisionale e misura la scelta dei passi su un caso ogni tre, dal secondo. `bin\Tests.exe --plans <cartella vuota> 3 1` scarica il modello che scrive, lo avvia e misura il pianificatore su un caso ogni tre, dal secondo, di `tests/corpus/plans.jsonl`. Al posto della cartella puoi indicare un server locale, per esempio `http://127.0.0.1:8080/v1`. Il flusso GitHub **LucyAI Planner** ripete la misura quando cambia il pianificatore.

I test automatici comprendono un server MCP simulato in memoria. Dopo la compilazione puoi ripeterli con `bin\Tests.exe --learn`. `bin\Tests.exe --tools <cartella> <cartella>` scarica i due modelli e misura la scelta degli strumenti su `tests/corpus/tools.jsonl`. L’opzione esplicita `bin\Tests.exe --learn --live` invia anche la ricerca di prova «Excel pivot table» a Microsoft. Il test di rete è escluso dalla suite automatica.

Su Windows x64 con .NET SDK 8 o successivo, Rust stabile e gli strumenti di compilazione MSVC, esegui `build.cmd test`. Compila il desktop, MCP e la libreria Rust, prepara il modello e testa anche la classificazione. `scripts/package.ps1` crea in `artifacts` l’installer e lo ZIP completo, con checksum. `tests/Setup.ps1` prova l’installer vero: installazione, avvio, aggiornamento, blocco aziendale, file danneggiato e rimozione. Il pacchetto è creato da un elenco esplicito, senza dati utente. Alla pubblicazione aggiorna i tre binari versionati in `bin` insieme ai sorgenti corrispondenti. L’archivio ONNX proviene da Microsoft.ML.OnnxRuntime 1.28.2 per Windows x64. Licenze e attribuzioni in `ThirdParty.zip`.

Per ogni nuova versione usa il solo numero come titolo del commit su `main`, ad esempio `1.6.0`.
