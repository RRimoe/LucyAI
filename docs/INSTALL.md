# LucyAI per Windows

## Primo avvio

1. Chiudi la versione precedente dall’icona accanto all’orologio. Estrai tutto lo ZIP in una cartella nuova e scrivibile, autorizzata dalla tua azienda. Non sovrapporre copie diverse.
2. Fai doppio clic su **Installa.cmd**. Apre direttamente `bin\LucyAI.exe`. Il programma resta nella cartella estratta. Non modifica il PATH, non installa servizi e non richiede privilegi elevati.
3. La chat si apre subito. Scrivi «Cosa puoi fare?», «Che ore sono?» o «In che modalità sei?». Usa **Ctrl + Alt + C** per riaprirla.

È richiesta una versione x64 di Windows 10 o 11 con .NET Framework 4.8. Nel pacchetto completo MiniLM è pronto per l’uso offline. Nella copia **Code → Download ZIP** l’app estrae le librerie ONNX incluse e scarica una volta circa 135 MB da Hugging Face. I comandi integrati restano disponibili durante il download. I dati dei modelli sono verificati con SHA-256 prima della sostituzione. Se manca un file puoi riprovare dal menu dell’icona vicino all’orologio, **Impostazioni · Modelli**.

## Funzioni e modelli

- I comandi locali funzionano senza modello generativo. **Guidami** è la modalità iniziale. **Ctrl + Alt + X** interrompe il compito.
- **Comandi locali → Decision Engine → Regole + ONNX in prova** abilita le stime di MiniLM. Vedi [come misurarle](DECISION.md).
- **Impostazioni · Modelli** permette di aggiungere Qwen 3.5 2B e llama.cpp per le risposte locali, le bozze e le tabelle. Download facoltativo di circa 1,31 GB da GitHub e Hugging Face. Richiede spazio e RAM aggiuntivi. Il server gira sul PC solo quando serve e richiede il permesso di eseguire `llama-server.exe`. La configurazione esistente in `models\llm.json` viene conservata.
- **Ctrl + Alt + V** usa un riconoscitore compatibile con System.Speech per la lingua selezionata. Sintesi SAPI e OCR dipendono dai componenti Windows. Una voce italiana non garantisce la dettatura italiana.
- In questa versione non sono disponibili le precedenti voci neurali, la conversazione duplex, l’OCR di riserva, la descrizione immagini, i modelli remoti o le risposte da pagine web. Puoi aprire ricerche nel browser.

## Problemi di avvio

Il solo eseguibile desktop è `bin\LucyAI.exe`. Il bridge `bin\LucyMcp.exe` è riservato ai client MCP. Se Windows nega l’accesso, comunica all’IT il nome del file, il percorso, l’orario e il messaggio. Gli eseguibili non sono firmati. Non disabilitare le protezioni. Se MiniLM non si carica, chiedi all’IT di controllare le autorizzazioni delle librerie e il runtime Microsoft Visual C++ x64. La chat di base resta utilizzabile se è consentito l’avvio di LucyAI.

Le preferenze restano in `%APPDATA%\LucyAI\native-settings.json`. Memoria, procedure, promemoria e registri possono essere condivisi con una versione precedente nelle cartelle LucyAI del profilo. La nuova versione non rimuove i vecchi ambienti sul disco. Per rimuovere l’app, esci dal menu e cancella la sola cartella estratta.

## Per sviluppatori

Su Windows x64 con .NET SDK 8 o successivo, Rust stabile e gli strumenti di compilazione MSVC, esegui `build.cmd test`. Compila il desktop, MCP e la libreria Rust, prepara il modello e testa anche la classificazione. `scripts/package.ps1` crea un solo ZIP completo in `artifacts` con checksum. Il pacchetto è creato da un elenco esplicito, senza dati utente. Alla pubblicazione aggiorna i tre binari versionati in `bin` insieme ai sorgenti corrispondenti. L’archivio ONNX proviene da Microsoft.ML.OnnxRuntime 1.23.2 per Windows x64. Licenze e attribuzioni in `ThirdParty.zip`.
