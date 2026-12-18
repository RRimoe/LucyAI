<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, una gattina con una stellina"></p>

# LucyAI · 0.2.0

[English](README.md) · **Italiano**

Lucy riconosce i controlli sotto il puntatore e risponde in italiano e inglese a un insieme di comandi vocali. La voce funziona in locale. La conversazione libera e il controllo autonomo del PC sono previsti per versioni successive.

## Primo avvio

1. Chiudi la vecchia versione dal menu vicino all’orologio. Estrai tutto lo [ZIP del progetto](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip) in una cartella scrivibile su Windows 10 o 11 con .NET Framework 4.8.
2. Apri **Avvia.cmd**. Compila e avvia Lucy senza privilegi amministrativi. L’eseguibile di sviluppo non è firmato. Dopo un aggiornamento ripeti questo passaggio.
3. Apri Calcolatrice, punta **7** senza cliccare e premi **Ctrl + Alt + L**. Cerca il contorno verde e il nome del pulsante. Se Windows ha una voce SAPI adatta, Lucy può già leggere il nome. Il fumetto funziona anche senza audio.
4. Per il microfono installa [Python 3.12 a 64 bit](https://www.python.org/downloads/windows/) con il launcher py. Esegui **InstallaVoce.cmd** una volta. Servono circa 1 GB di download da PyPI e GitHub e 3 GB liberi. Attendi il test delle quattro voci. Lo script accetta anche Python 3.11. I test su Windows usano la 3.12.
5. Premi **Ctrl + Alt + V** e aspetta **Ti ascolto**. Chiedi «Che tasto è?» e tieni il mouse sul controllo fino alla risposta. Al primo uso il caricamento può durare qualche secondo.

Scegli **Lingua / Language** dal menu dell’icona vicino all’orologio. Lucy parte in italiano sui sistemi italiani, in inglese sugli altri. Riconosce i comandi in entrambe le lingue e risponde nella lingua scelta. Le etichette delle app rimangono nella lingua originale. Le preferenze valgono per la sessione.

| Azione | Tasti o frase |
| --- | --- |
| Riconosci il controllo | Ctrl + Alt + L · «Che cosa sto indicando?» |
| Ascolta una richiesta | Ctrl + Alt + V · fino a otto secondi |
| Identifica il processo attivo | «Dove sono?» |
| Guidami a un comando | «Dov’è il pulsante Esporta?» · «Dove clicco per salvare?» · «Come faccio a stampare?» · «Mostrami Inserisci» |
| Elenca i comandi principali | «Cosa posso cliccare qui?» |
| Interrompi la guida | Ctrl + Alt + X · «Lascia stare» · cambia finestra |
| Saluto e aiuto | «Mi senti?» · «Cosa sai fare?» |
| Interrompi voce, ascolto e ispezione | Ctrl + Alt + X |
| Pausa o ripresa | Ctrl + Alt + P · doppio clic sull’icona |
| Pausa vocale | «Vai in pausa» |
| Chiudi | Menu → Esci |

Se una scorciatoia è occupata, usa i comandi ritardati del menu e torna nell’app entro tre secondi. Dal menu puoi anche provare o disattivare la voce, scegliere Nicola o Michael e spostare Lucy in alto.

### Guidami

Chiedi dov’è un comando: Lucy legge i pulsanti, i menu, le schede, le caselle e i collegamenti con un nome nella finestra attiva, sceglie il più adatto (tollera accenti, sinonimi come salva/save e piccoli errori) e lo circonda con un contorno ambra pulsante: «Eccolo: pulsante Esporta. Clicca quando sei pronto.» Poi aspetta fino a 30 secondi che sia **tu** a cliccarlo e dice «Fatto!». Lucy non clicca mai al posto tuo. Se più comandi corrispondono, li elenca e ti chiede di ripetere il nome completo. Cambiare finestra, Ctrl + Alt + X o «Lascia stare» chiudono la guida. Lucy non legge il contenuto dei campi, i documenti né i campi password; i menu a comparsa aperti sono finestre separate e per ora non vengono cercati.

**Modello locale facoltativo (spento di default).** Se una richiesta non è capita, Lucy può chiedere a un modello linguistico in esecuzione su questo PC. Avvia un server compatibile OpenAI come `llama-server` di llama.cpp e crea `models\llm.json` con `{"url": "http://127.0.0.1:8080/v1", "model": "nome-modello"}`. Sono accettati solo indirizzi locali (loopback), proxy e reindirizzamenti vengono ignorati e il modello riceve la tua frase e l’elenco dei nomi dei comandi, marcati come dati. La risposta deve essere un piano JSON rigoroso che può solo indicare un comando dell’elenco o rispondere con una breve frase. Richiede la voce installata. Cancella il file per disattivarlo.

**Interrompimi parlando** è disattivato all’avvio. Se lo abiliti, Lucy ascolta durante le risposte alle richieste vocali. Usa le cuffie per evitare l’eco. Puoi dire «Basta» o fare un’altra domanda supportata. Il punto giallo indica che il microfono è attivo.

## Riservatezza e limiti

- Il badge mostra il processo in primo piano. Su richiesta Lucy visualizza il titolo della finestra, il tipo di controllo e alcune etichette dei comandi. Le etichette possono contenere dati personali e vengono lette ad alta voce. Metti in pausa prima di condividere lo schermo. Lucy esclude i campi password dall’evidenziazione e non richiede i valori dei campi.
- Lucy non cattura schermate, non invia audio a servizi remoti e non salva registrazioni o trascrizioni. Non simula clic o tasti. Cambiare finestra interrompe la richiesta in corso.
- Il riconoscimento dipende dai dati che ogni app espone a Windows. Lucy controlla l’appartenenza dei controlli ospitati da processi diversi, risale dai contenuti interni al pulsante e riconosce gli identificatori delle cifre della Calcolatrice. Browser, app con privilegi elevati e superfici disegnate possono dare risultati parziali. Non è presente OCR. Se un’app non risponde entro due secondi, compare un avviso. Se resta bloccata, riapri Lucy.
- Verifica permessi e dispositivi predefiniti se l’audio non funziona. L’ingresso richiede 16 kHz mono. Per reinstallare tutto, chiudi Lucy, rinomina le cartelle models e .voice ed esegui di nuovo lo script di installazione.

## Sviluppo

Il desktop usa C# e WPF. Il motore Python usa Silero per rilevare la voce, Parakeet per trascriverla e Kokoro per parlare. Il [pannello](panel/) in Rust, Tauri e React è facoltativo. Per compilarlo servono Node.js con npm, Rust MSVC, gli strumenti C++ di Visual Studio, Windows SDK e WebView2. Esegui **CompilaPannello.cmd**, riavvia Lucy e scegli **Voce e ascolto** dal menu. Dopo il cambio di lingua riapri il pannello.

Usa `build.cmd test` in una sessione Windows interattiva, `python -m unittest discover -s tests` per simulare l’audio e `cargo test --release` in panel/src-tauri dopo la compilazione del frontend. Il test di installazione usa audio sintetico in memoria. Microfono, altoparlanti, monitor a scale diverse e app reali richiedono una prova sul dispositivo.

I [modelli](README.md#development) sono distribuiti separatamente e hanno licenze proprie. La licenza del progetto resta da scegliere prima della pubblicazione. La prossima tappa è la modalità Guidami con un modello locale.
