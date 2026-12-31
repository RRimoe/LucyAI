# Changelog

## 1.13.0

- Lucy sceglie i modelli in base al PC: memoria, core e scheda grafica. In **Impostazioni · Modelli** propone quello adatto, e a chi ne ha già uno più leggero propone il passaggio. [Come sceglie](docs/MODELS.md).
- I testi li scrive Gemma 4 sui PC con almeno 6 GB di memoria. È più veloce di Qwen (una lettera in 20 secondi invece di 25, sulla stessa macchina) e nei riassunti segue molto meno gli ordini nascosti nelle pagine. La precisione è simile. Qwen resta per i PC più piccoli.
- Con una scheda da 6 GB, o con 16 GB di memoria e almeno 6 core, i passi li sceglie d3-nano: 110 giusti su 124 invece di 98, con circa metà delle richieste di conferma, ma più lento.
- Sui PC che restano con d3-lite, Lucy capisce meglio le richieste per i suoi programmi: su 200 frasi nuove 174 giuste invece di 137. Il merito è di un piccolo file aggiuntivo, addestrato apposta, già incluso.
- Nei programmi di Lucy, se è incerta, chiede «Vuoi questo?» invece di indovinare.
- La scheda grafica viene usata davvero, anche se piccola. Lucy la confronta con il processore e la usa se dà le stesse risposte e non è più lenta. **Modelli · Velocità** dice che cosa usa ogni modello e perché.
- Motore più recente, che riusa meglio ciò che ha già letto. Sui PC con processore ARM gira in modo nativo.
- Voce: riconoscimento più preciso, anche con voce bassa o rumore, e meno attesa dopo la frase. Le parole riconosciute non si perdono più se nel frattempo un’altra finestra passa davanti. **Prova microfono** in Modelli mostra che cosa ha capito.
- Lucy ha una voce sua, creata sul PC. Se manca usa quella di Windows.
- Lucy legge il testo sullo schermo con un lettore incluso, senza componenti di Windows. Con «Cosa vedi?» descrive l’immagine sotto il mouse, se aggiungi la vista in Modelli.
- Il web si apre nel browser di Lucy: «apri LinkedIn», «vai su Gmail», «cerca su internet voli per Palermo». I siti più noti si aprono direttamente, senza passare da una ricerca. Per usare il tuo basta nominarlo: «apri LinkedIn su Chrome», «vai su Gmail nel mio browser».
- Le frasi dette a voce funzionano come quelle scritte, in italiano e in inglese, qualunque lingua usi Lucy. «Create a table with item, price and quantity» crea subito la tabella, senza passare dal modello.
- «Aggiungi una riga» detto mentre un’altra finestra è davanti arriva al programma di Lucy ancora visibile.

## 1.12.0

- Lucy ha programmi suoi: foglio, documento, browser, file, foto e video, PDF. Si aprono accanto a lei e li usa direttamente, senza cercare pulsanti sullo schermo. Li trovi anche nel menu, in **Programmi di Lucy**.
- Le frasi più comuni funzionano senza modelli: «crea una tabella», «scrivi una lettera», «apri il pdf contratto», «sfoglia le foto», «quanto occupano i video?». Con il programma davanti bastano frasi brevi, come «fai il totale» o «vai a pagina 3».
- I conti li fa il programma e Lucy riceve solo il risultato. Una tabella del foglio entra nel documento senza esportarla: «inserisci la tabella spese».
- Documenti e fogli si salvano da soli e si riaprono per nome. «Annulla» torna indietro di un passo.
- Osserva non modifica niente. In Guidami Lucy chiede prima di scrivere o spostare qualcosa fuori dai suoi programmi. Lucy non cancella file: il Cestino si usa solo a mano.
- «Apri» seguito da una foto, un video, un PDF o una cartella usa i programmi di Lucy. Se nomini Excel, Word o Chrome usa quelli.
- Ogni programma si carica solo quando lo apri e libera la memoria quando lo chiudi. Il browser usa WebView2, già presente in Windows 11.

## 1.11.0

- Lucy capisce la voce con un modello suo, NVIDIA Parakeet v3, al posto della dettatura di Windows. Gira tutto sul PC, conosce 25 lingue europee e non richiede componenti di Windows. Lo scarica alla prima apertura (670 MB); finché manca resta la dettatura di Windows.
- «Ehi Lucy»: la chiami per nome, anche con la richiesta nella stessa frase («Ehi Lucy, che ore sono?»). Alla prima apertura chiede se può restare in ascolto. Senza il tuo «Sì» il microfono si accende solo con Ctrl + Alt + V.
- Accanto al personaggio c’è l’icona del microfono: barrata quando è spento, accesa quando aspetta il nome, dorata mentre registra una richiesta. Un clic lo spegne e lo riaccende.
- L’audio resta in memoria solo mentre qualcuno parla, non viene salvato né inviato. In pausa e con il PC bloccato il microfono è spento.

## 1.10.0

- Lucy lavora nel browser che hai aperto. «Vai su Gmail» e «da Chrome apri Claude» usano i preferiti, le schede e i link che si vedono nella finestra, senza elenchi di siti nel programma e senza bisogno di un modello.
- Se il nome non si vede, apre una nuova scheda, dove i preferiti ci sono sempre. Se non c’è nemmeno lì, apre la ricerca e ti lascia scegliere il sito, perché tra i risultati possono esserci annunci.
- Le richieste con più luoghi vanno avanti da sole: «apri Claude e vai nel progetto Argos» aspetta che la pagina si carichi, cerca «Argos» e, se serve, passa prima dalla sezione dei progetti.
- «Vai su Gmail e scrivi una mail…» scrive oggetto e testo dentro la pagina. Il destinatario e l’invio restano a te.
- «Ora», «adesso», «poi» all’inizio della frase e «puoi aprire…» non trasformano più un comando in una chiacchierata, e Lucy non risponde più di non poter vedere o fare qualcosa.
- Legge anche le pagine con centinaia di comandi e riprova quando il browser risponde in ritardo.

## 1.9.2

- La chat si apre attaccata al personaggio, non più dal lato opposto dello schermo. Trascinando la chat o il personaggio si spostano insieme, e Lucy ricorda il posto anche dopo il riavvio.
- Clic destro sul personaggio: si apre il menu con le impostazioni, lo stesso dell’icona vicino all’orologio. Un clic normale apre o chiude la chat.
- Con poco spazio la chat passa sotto o di lato, o si accorcia, senza uscire dallo schermo. Si ridimensiona dall’angolo lontano dal personaggio.
- Con la chat aperta la risposta compare solo lì, senza ripetersi nel fumetto.
- Mentre Lucy clicca per te, il personaggio lascia passare il clic. Letture dello schermo e immagini escludono anche la chat.

## 1.9.1

- Se manca il modello per i testi, Lucy lo dice e chiede se scaricarlo. Dopo il «sì» lo scarica e poi scrive da sola la mail o la tabella richiesta. Con «no» prepara una bozza con le tue parole.
- Quando una bozza contiene solo le tue parole, Lucy spiega perché: modello mancante, non partito, troppo lento o risposta non valida.
- «Apri Outlook e scrivi una mail in cui…»: se nomini il programma di posta del PC, Lucy scrive la mail e ti apre la bozza già compilata. L’invio resta a te. Negli altri casi, quando ha finito, chiede se aprirla.
- «Scrivi la mail» riprende ciò che hai già detto negli ultimi dieci minuti. Se manca il contenuto Lucy lo chiede, e la risposta successiva diventa il testo.
- Un compito in più passaggi non si ferma più in silenzio quando clicchi nella chat: Lucy rilegge la finestra e continua. Se deve fermarsi dice perché.
- Le bozze non riportano più «dice che» o «in cui spiego che». Il modello riceve istruzioni più precise: correggere i refusi, mantenere giorni, numeri e nomi, non aggiungere altro. Firma con il tuo nome solo se lo dici («…, sono Elena») e scrive in un’altra lingua se la chiedi.

## 1.9.0

- Installer vero: un solo file `LucyAI-1.9.0-Windows-x64.exe`. Doppio clic, **Installa**, e Lucy si apre. Niente ZIP da estrarre e niente permessi di amministratore.
- Lucy ha la sua icona nel menu Start e, se vuoi, sul desktop. Si rimuove da **Impostazioni › App** come gli altri programmi.
- L’installer nuovo aggiorna quella presente: chiude Lucy, la sostituisce e la riapre. Impostazioni, ricordi e modelli scaricati restano. Un file danneggiato viene rifiutato senza toccare la copia installata.
- Se Windows blocca Lucy, la finestra dice perché e mostra il codice, con un pulsante per copiare i dettagli.
- Lo ZIP resta disponibile per chi non può usare un installer.

## 1.8.0

- Lucy può usare gli strumenti di altri server MCP: programmi sul PC o servizi con indirizzo https. Si aggiungono da **MCP → Server collegati**, incollando l’indirizzo, il comando o la configurazione `mcpServers`.
- Ogni strumento ha il suo permesso: chiedi ogni volta (predefinito), mai, oppure senza chiedere. L’ultimo è disponibile solo per gli strumenti che dichiarano di leggere soltanto, e decade se lo strumento cambia.
- Funziona solo in Agisci e solo per ciò che chiedi tu. Guidami mostra cosa farebbe, Osserva non usa server. Prima del «sì» Lucy mostra server, strumento e dati.
- Lo strumento lo sceglie il modello decisionale, i dati li ricava Qwen dalla frase, e Lucy ricontrolla tutto. Le risposte dei server sono solo testo: non possono avviare azioni.
- Chiavi e configurazioni sono cifrate sul PC e non passano ai modelli né ai registri. Nessun server è incluso o installato da solo.
- Compatibile con la revisione MCP 2026-07-28 e con le precedenti fino alla 2024-11-05.

## 1.7.1

- Installa.cmd dice perché Windows non ha avviato Lucy: regola aziendale, controllo delle app, antivirus, accesso negato, file mancante o cartella di rete. Prima mostrava sempre lo stesso messaggio.
- Quando l’avvio fallisce crea `Diagnosi.txt`, da inoltrare all’IT: codice di Windows, impronta del file e protezioni attive, senza nomi utente né cartelle.
- Se Lucy si interrompe mostra l’errore e lo salva, invece di chiudersi senza spiegazioni.
- L’avvio con doppio clic è provato su Windows a ogni modifica, anche con un blocco aziendale simulato.

## 1.7.0

- Lucy torna a guidare i compiti in più passaggi: «come faccio a…», «crea una tabella…», «apri Excel e…». Rilegge la finestra dopo ogni passo. Tutto in C#, senza Python.
- I passi li sceglie un piccolo modello decisionale (d3-lite, derivato da Qwen 3.5 0.8B), che risponde solo con probabilità sulle opzioni offerte da Lucy. Lucy tiene il conto dei passi già fatti. Qwen viene avviato solo per conversare o scrivere un testo. [Misure](docs/DECISION.md).
- Se il cursore è in un campo Lucy distingue «scrivi qui» da «premi quel pulsante», e una ricerca la scrive e la avvia da sola. Password, PIN e dati che non conosce non li scrive.
- Prima di premere un comando Lucy fa al modello una seconda domanda di controllo. Se resta un dubbio ti chiede un «sì». Dopo ogni passo confronta la finestra: se un menu non si è aperto prova un’altra strada, se non vede cambiamenti lo dice invece di rispondere «Fatto».
- Il modello può proporre solo comandi presenti nella finestra e tasti consentiti. Ogni proposta è verificata e passa da modalità e conferme. Se il modello è incerto Lucy indica senza cliccare, e se deduce quale pulsante intendi chiede prima di premerlo. La conversazione libera non può generare azioni.
- Bozze e tabelle con formato verificato. Il destinatario viene solo dalla tua richiesta.
- Tempo d’attesa calcolato sulla velocità del PC (fino a 150 secondi), motivo preciso quando il modello non risponde, registro dei tempi dal menu. I modelli liberano la memoria quando non servono.

## 1.6.0

- Lucy può interrogare Microsoft Learn come client MCP. Il permesso di sola lettura è facoltativo e separato dal server MCP.
- Connessione verificabile dal menu, anteprima in Guidami e Osserva, risultati con link in chat in Agisci.
- Test del protocollo con risposte simulate, verifica facoltativa sul servizio reale e controllo dei comandi nel pacchetto Windows.

## 1.5.1

- Un solo pacchetto Windows con avvio della chat e configurazione automatica di MiniLM.
- Classificatore Rust in libreria, modelli gestibili dalle impostazioni, voce e OCR di Windows.
- Le funzionalità non ancora migrate sono elencate nella [guida](docs/INSTALL.md).

## 1.3.0

- Aiuto dinamico, ora e modalità in chat anche senza finestre. Chiarimenti per alcuni comandi incompleti o ambigui. Il parser classico resta selezionabile.
- Optional CPU-only multilingual ONNX shadow ranking via `Install.cmd decision`. Predictions never grant permission or execute. See the [reproducible comparison](docs/DECISION.md) for phase 1 of #9.

## 1.2.0

**File e terminale / Files and terminal**
- Lucy trova, apre, sposta, copia e rinomina i file e crea cartelle nelle tue cartelle, anche senza modello: «trova il file preventivo», «aprilo», «sposta preventivo.pdf in Documenti», «crea una cartella Fatture sul Desktop». Non cancella e non sovrascrive mai; «annulla l'ultimo spostamento». Find, open, move, copy, rename, new folders; never deletes or overwrites; undo.
- Comandi del terminale (spenti di default, menu Modalità): «esegui il comando …» mostra il comando intero e lo esegue solo dopo il tuo «sì», ogni volta. Blocca i comandi che cancellano o toccano il sistema; PowerShell nascosta, mai da amministratore, 60 s, Ctrl + Alt + X la ferma. Terminal commands, off by default, always after your yes.

**Web**
- «cerca Leroy Merlin vicino a me», «cerca su internet…», «apri il sito leroymerlin.it» aprono il browser predefinito (Google, Bing o DuckDuckGo dal menu Web), senza modello. Voice searches open your default browser.
- Risposte dal web (spente di default, con consenso): «cerca e dimmi…», «cosa dice internet su…», «riassumi questa pagina». Lucy cerca su DuckDuckGo, legge fino a 3 pagine e risponde in poche frasi con le fonti; niente indirizzi di rete locale, limiti di tempo e dimensione, il testo delle pagine non può far fare azioni a Lucy. Opt-in web answers with sources.

**Memoria a lungo termine / Long-term memory**
- «ricorda che mia moglie si chiama Anna», «cosa sai di me?», «come si chiama mia moglie?», «dimentica la numero 2», «dimentica tutto di me» (con «sì»). Funziona senza modello; menu «Cosa ricordo di te…» per modificare. Remember, list, ask, forget.
- I ricordi restano sul PC, cifrati (DPAPI); password, PIN, codici, IBAN e numeri di carta vengono rifiutati. I ricordi utili accompagnano le richieste al modello locale: «scrivi una mail al mio capo» usa nome e indirizzo salvati. Al cervello esterno solo se lo scegli. Facts stay encrypted on the PC; sent to an external brain only if you opt in.

**MCP**: nuovi strumenti `find_files`, `file_action`, `run_command`, `web_search`, `web_read`, `remember_fact`, `list_facts`, `forget_fact`, con la tua modalità e le tue conferme. Eight new tools under the same rules.

## 1.1.0

**Risposte più affidabili / More reliable answers**
- Ogni richiesta al modello porta uno schema JSON costruito apposta (solo i comandi presenti sullo schermo, solo i 31 tasti permessi): il modello locale non può più inventare un comando o rispondere in un formato sbagliato. Se il server non accetta lo schema, Lucy passa da sola al JSON semplice. Schema-constrained replies with automatic fallback.
- Il modello dice quanto è sicuro: un passo incerto non viene mai eseguito, Lucy mostra dove cliccare invece di cliccare. Low-confidence steps only highlight.
- Facoltativo (finestra del cervello esterno → «Usa prima il modello locale…»): il modello locale prova per primo, quello esterno arriva solo se il locale è incerto, sbaglia due volte o il compito è bloccato. Optional escalation to the external brain.

**«Perché hai fatto così?» / "Why did you do that?"**
- Lucy spiega le sue azioni dal registro: «perché hai cliccato Salva?», «cosa hai fatto prima?». Il registro tiene solo etichette (origine, tipo di richiesta, passo, conferma), mai testo scritto, mail o celle. Answers from the action log, without a model.

**Suggerimenti discreti / Discreet suggestions**
- Spenti di default (menu → Suggerimenti, o «attiva i suggerimenti»): un file appena scaricato, lo stesso errore tre volte in dieci minuti, una data o un indirizzo email copiati. Lucy propone una cosa sola e aspetta un «sì»; al massimo un suggerimento ogni 30 minuti, mai a schermo intero o mentre scrivi; «non chiedermelo più», «niente suggerimenti per oggi». Off by default; one proposal at a time, never acts alone.

## 1.0.1

**Il modello locale sui PC normali / The local model on ordinary PCs**
- Su un portatile senza scheda video potente il modello impiegava più del tempo concesso e Lucy rispondeva «Non ho capito». Ora: istruzioni fisse riusate tra una richiesta e l'altra (cache del prompt), preparazione del modello quando apri la chat o premi Ctrl + Alt + V, al massimo 60 comandi per passo scelti in base alla richiesta, tempo d'attesa calcolato sulla velocità misurata del PC (fino a 150 s) con i secondi che passano mostrati in chat. Prompt caching, warm-up, ranked controls and adaptive time.
- Messaggi onesti: «ci sto mettendo troppo», «il modello non risponde», «risposta che non capisco» al posto di «Non ho capito». Honest failure messages.
- Registro del modello (`%LOCALAPPDATA%\LucyAI\brain.log`, dal menu): tempi e motivi, mai parole o contenuti dello schermo. Model log with timings only.
- Le schede video da 1,5 GB in su vengono usate per il modello (llama.cpp mette sulla scheda la parte che ci sta). Per chi ha già il modello: menu → Componenti → Modello linguistico locale per passare alla versione per scheda video. Graphics cards from 1.5 GB are used.

## 1.0.0

**Lucy diventa un’assistente a compiti / Lucy becomes a task assistant**
- **Mani**: Lucy scrive testo («scrivi Ciao Mario») e preme scorciatoie da un elenco chiuso di 31 tasti («premi invio», «premi ctrl s»), mai in terminali, finestra Esegui, campi password o app da amministratore; Ctrl + Alt + X ferma anche a metà. In Guidami dice cosa scrivere o premere. Typing and a fixed list of shortcuts, with the usual safety rules.
- **Compiti più lunghi**: i compiti seguono l’app che aprono («apri Excel e crea una tabella…»), fino a 20 passi o 10 minuti; il modello pianifica anche `type`, `keys`, `open`, `wait`. Tasks follow the apps they open; 20 steps / 10 minutes.
- **Lavori in background**: bozze di mail in Outlook classico (mai inviate) o file `.eml`, tabelle scritte direttamente in Excel o CSV con copia di sicurezza, mentre l’utente continua a lavorare; avviso in chat alla fine. Background email drafts and Excel/CSV writing.
- **Promemoria e compiti programmati**: «ricordami alle 15 di…», «ogni giorno alle 9 apri Outlook»; le azioni programmate chiedono sempre un «sì». Reminders and scheduled tasks that always ask first.
- **Cervello esterno facoltativo**: Ollama, LM Studio o un’API compatibile OpenAI, spento di default, con consenso esplicito, HTTPS per indirizzi remoti, chiave cifrata con DPAPI e ritorno automatico al modello locale. Optional external brain, off by default.
- **Scrittura**: il modello scrive mail, tabelle e brevi testi. The model composes emails, tables and short texts.
- **MCP**: nuovi strumenti `draft_email`, `excel_read`, `excel_write`, `background_status` (14 in tutto). Four new MCP tools.
- **Chat nuova**: mascotte, fumetti, «sta pensando…», barra di avanzamento con Ferma, suggerimenti, frecce per richiamare i messaggi, modalità a un clic. New chat design.
- **Dalla prima prova**: la chat ritrova la finestra dopo «apri Excel»; «che programma ho aperto?»; solo voci femminili (Sara e Heart). Fixes from the first test; female voices only.
- README riscritto per la pubblicazione. README rewritten for the public release.

## 0.7.1

**Chat scritta / Written chat**
- Ctrl + Alt + C (o menu → «Scrivi a Lucy») apre una finestrella in basso a sinistra: si scrive qualsiasi richiesta che si potrebbe dire a voce, anche «sì» per confermare, e si preme Invio. Lucy torna alla finestra in cui stavi lavorando, fa la stessa cosa del comando vocale e risponde nella chat e nel fumetto, senza parlare finché la chat è aperta. Esc la chiude. Ctrl + Alt + C opens a small chat: type any request you could say, Lucy handles it in the window you were working in and answers in writing.
- Funziona anche senza la voce offline installata. Works without offline speech.

## 0.7.0

**Lucy per altri assistenti (MCP) / Lucy as an MCP server**
- `bin\LucyMcp.exe`: server MCP su stdio (protocolli 2024-11-05 → 2026-07-28, anche `server/discover`) con dieci strumenti: stato, lettura della finestra, evidenzia, premi, azioni su finestre, apri app, cambia finestra, parla, procedure. MCP server with ten tools.
- Spento di default (menu → MCP). Ogni chiamata passa dagli stessi controlli dei comandi a voce: modalità dell'utente, conferma a voce per le azioni delicate, app private escluse, fumetto «Assistente esterno», Ctrl+Alt+X. Canale locale per utente, chiuso alla rete. Off by default; same gates as spoken commands.
- Menu → MCP → «Copia la configurazione per l'assistente». One-click client configuration.

**Procedure salvate / Saved procedures**
- «Registra una procedura»: Lucy annota i comandi che clicchi; «salva la procedura come…» la memorizza (anche un compito appena finito con lei). Teach by showing.
- «Esegui la procedura…» la ripete passo per passo con la modalità dell'utente; «quali procedure conosci?», «dimentica la procedura…». Solo nomi di app e comandi in `%APPDATA%\LucyAI\procedures.json`. Replay, list, forget.
- Un solo lettore JSON (`MiniJson`) per OCR, MCP e procedure. One shared JSON reader.

## 0.6.0

**Compiti in più passaggi / Multi-step tasks**
- Comandi composti senza modello: «apri Blocco note e ingrandisci», «clicca Inserisci, poi clicca Grafico» (2–4 azioni, ognuna con le regole della modalità). Compound commands without a model.
- Con il modello locale, «come faccio a…» diventa una guida passo per passo a ciclo chiuso: dopo ogni passo Lucy rilegge la finestra e chiede solo il passo successivo, con obiettivo e cronologia (nuova risposta `done`). Closed-loop step-by-step guidance with the local model.
- «Vabbè, fallo tu» / "you do it": Lucy preme il comando indicato e finisce da sola, con le regole di Agisci, anche partendo da Guidami e solo per quel compito. Hand the rest of a task over to Lucy.
- «Aspetta», «continua» e le correzioni («lo preferisco a torta») fermano, riprendono o ripianificano. Ctrl+Alt+X o il cambio di app chiudono il compito; massimo 8 passi o 5 minuti. Wait, continue and corrections; hard limits.

## 0.5.1

**Pulizia per la pubblicazione / Clean-up before going public**
- Il desktop si compila con .NET SDK (progetto `LucyAI.csproj`, C# moderno) e continua a girare su .NET Framework 4.8 incluso in Windows: per chi usa Lucy non cambia nulla. Lo ZIP della Release contiene l'eseguibile già pronto; da una copia dei sorgenti l'installazione scarica un .NET SDK privato in `tools\dotnet`. The desktop app now builds with the .NET SDK and modern C#, still running on the built-in .NET Framework 4.8.
- Rimosso il pannello facoltativo Rust/Tauri/React: tutte le sue scelte erano già nel menu dell'icona. Removed the optional Rust/Tauri/React panel; the tray menu covers it.
- Un solo installatore: `Installa.cmd` / `Install.cmd`, con `voce`, `ocr`, `modello`, `visione` per le parti facoltative, disponibili anche dal nuovo menu **Componenti / Add-ons**. Tolti gli altri dieci file `.cmd`. One installer with optional parts as arguments and a new Add-ons tray menu.
- Licenza MIT. MIT License.
- README e guida di installazione aggiornati (impostazioni salvate, componenti, sviluppo). Updated README and install guide.

## 0.5.0

**Leggi e guarda / Read and see**
- «Leggi qui», «leggi l'errore»: una sola immagine dell'area richiesta, letta con l'OCR integrato in Windows (nessun download). "Read this text", "read the error" with the OCR built into Windows.
- `InstallaOCR.cmd`: OCR locale di riserva (RapidOCR, circa 85 MB) se Windows non ha la lingua OCR. Optional local OCR fallback.
- «Dov'è…» usa l'OCR quando UI Automation non trova il comando, solo in modalità guida. "Where is…" falls back to OCR, guide only.
- `InstallaVisione.cmd`: parte visiva del modello locale; «cosa vedi?» descrive l'immagine sotto il puntatore. Optional local vision.
- Le immagini non vengono salvate; campi password e finestre di Lucy oscurati, password manager e banche esclusi. Pictures are never saved; sensitive windows are excluded.

**Memoria temporale / Temporal memory**
- Cronologia locale di app, finestre e messaggi di errore: «torna alla finestra di prima», «cosa diceva l'errore?», «che programma avevo aperto cinque minuti fa?», «cosa ho fatto negli ultimi 10 minuti?». Local timeline of apps, windows and error dialogs.
- Solo RAM per impostazione predefinita; su disco solo se scelto, cifrata con DPAPI, massimo 24 ore. «Dimentica tutto» dal menu. RAM-only by default; opt-in encrypted disk storage; Forget everything.
- App private configurabili (`privateApps`), navigazione in incognito e password manager mai registrati. Private apps are never recorded.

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
- Dipendenze bloccate con hash SHA-256, modelli verificati con SHA-256, download ripristinabili senza `curl.exe`. Hash-locked dependencies, SHA-256 verified models, resumable downloads.
- `scripts/bootstrap.ps1`: installazione con una riga di PowerShell. One-line PowerShell install.
- Release ZIP con `LucyAI.exe` già compilato (workflow `release.yml`). Release ZIPs ship a prebuilt executable.

**Comprensione del contesto e Guidami / Context and Guide me**
- Motore di percezione: istantanea semantica dei comandi della finestra attiva via UI Automation con cache. Perception engine with a cached semantic snapshot of the foreground window.
- Router delle intenzioni di livello 0, senza LLM, in italiano e inglese. Level-0 intent router, no LLM.
- Modalità Guidami: «dov'è Esporta?» evidenzia il comando e aspetta il tuo clic. Lucy non clicca mai. Guide me mode highlights the command and waits for your click.
- «Cosa posso cliccare qui?» elenca i comandi principali. "What can I click here?" lists the main commands.
- LLM locale facoltativo (llama.cpp, solo indirizzi locali) tramite `models\llm.json`. Optional local LLM, loopback only.
