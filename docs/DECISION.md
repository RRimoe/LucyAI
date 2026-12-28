# LucyAI 1.3.0 · Decision Engine

Prima fase della [roadmap #9](https://github.com/RRimoe/LucyAI/issues/9). Il risultato sperimentale è visibile nel menu. Non viene passato al planner e non può generare azioni, conferme o parametri.

## Come provarlo

1. Installa la versione del ramo con `Installa.cmd`. Apri la chat con **Ctrl + Alt + C** e scrivi «Come puoi aiutarmi?», «Che ore sono?» o «In che modalità sei?». Funziona anche senza un'app in primo piano e senza Qwen.
2. Nella stessa modalità prova «apri» o «apri Chrome oppure Firefox». Lucy chiede di specificare il nome. Ripeti il comando completo. Non conserva un'azione in attesa di un «sì».
3. Per la prova facoltativa usa **Cervello → Decision Engine → Installa ONNX locale** oppure `Installa.cmd decision`. Servono Windows x64, uv e l'ambiente della voce. Se manca, l'installer scarica prima la voce. Il download aggiuntivo è di circa 138 MB. Il pacchetto della voce e il modello linguistico rimangono separati.
4. Finito il test di installazione, riapri il menu e seleziona **Regole + ONNX in prova**. In modalità Guidami, con un'app non privata in primo piano, prova «Mi sapresti dire che ore sono?». Riapri il menu dopo qualche secondo per vedere l'ultima stima. I comandi esatti non la aggiornano.
5. Torna a **Regole locali** per fermare l'encoder. Scegli **Disattivato** per ripristinare il parser e il preriscaldamento classici. Per recuperare lo spazio chiudi Lucy e rimuovi solo `models/decision` e `tools/decision`.

**Attenzione**. La modalità sperimentale riguarda solo il classificatore. Il normale assistente continua a interpretare la frase, anche con il planner e il provider esterno se già abilitati. Per provare senza azioni usa Osserva. Per una misura completamente isolata usa il comando di test qui sotto. Il menu mostra l'ultima stima, non la risposta pronunciata da Lucy. Una richiesta ignorata può lasciare visibile la stima precedente.

## Percorso di una richiesta

- `src/Intent.cs` conserva la grammatica IT/EN. `DecisionRouter` in `src/Decision.cs` applica le regole aggiuntive per domande complete e alcuni casi di ambiguità. `Program` riutilizza il risultato in chat e mantiene i gestori specializzati per file, suggerimenti, ricordi, promemoria, lavori e web. I comandi composti usano ancora `Intent.Split`.
- `DecisionCatalog` alimenta l'aiuto e la selezione degli esempi. È un primo sottoinsieme delle capacità native. Esclude dalla classificazione operazioni come terminale, file e bozze, che conservano i propri parser e controlli. Filtra la modalità, OCR, visione, risposte web e terminale. Le associazioni lessicali selezionano al massimo sei candidati.
- `ProgramDecision.cs` invia al processo locale solo il testo della richiesta sconosciuta e gli ID con esempi IT/EN. Esclude missioni in corso, richieste pianificate, contesti privati riconosciuti e parole sensibili individuate dai filtri. Questi filtri sono euristici. Nessuna immagine, credenziale di servizio o cronologia è necessaria. Non si aggiungono log delle frasi.
- `IDecisionEngine` è sostituibile. Il worker `voice/decision.py` usa [MiniLM multilingue quantizzato](https://huggingface.co/Xenova/paraphrase-multilingual-MiniLM-L12-v2/tree/2c4055b12046f11709e9df2c122e59ffbdc2f900) con ONNX Runtime CPU e tokenizzatore locale. Calcola la media dei vettori dei token, normalizza e prende la massima similarità coseno fra i due esempi di ogni ID. La cache contiene solo gli esempi. L'installer verifica dimensioni e SHA-256 prima dell'uso. Non è richiesta un'API Jev.
- `DecisionEngine.cs` accetta solo una classifica completa degli ID proposti, con punteggi finiti ordinati e senza duplicati. `match` indica una proposta. `low`, `ambiguous` e `target` indicano rispettivamente punteggio basso, distacco insufficiente e parametro mancante. `invalid` e `unavailable` segnalano dati rifiutati o worker non disponibile. Un risultato non equivale mai a un permesso.
- Una sola richiesta per volta, nessuna coda. Limite di 15 secondi e rilascio del modello dopo 60 secondi di inattività. Ctrl + Alt + X, cambio di modalità e uscita fermano anche il worker. Il motore vocale e il server MCP restano quelli esistenti. Client MCP e workflow web sono fasi successive.

## Misure riproducibili

Da un prompt nella radice del repository, con .NET SDK disponibile, esegui le prime due righe per le regole. Le ultime due aggiungono l'encoder. Il benchmark non invia comandi al desktop.

```bat
build.cmd test
bin\Tests.exe --decision
Installa.cmd decision
bin\Tests.exe --decision .voice\Scripts\python.exe
```

La prova confronta `Intent.Parse` e `DecisionRouter.Parse` con lo stesso `Intent.Split`. Nel file `tests/corpus/decision.tsv` le righe `rules` includono richieste per cui la risposta corretta è chiedere dettagli o rimanere su `unknown`. Sono esempi mirati di regressione. Le righe successive usano il catalogo con tutte le opzioni disponibili e producono JSON con ID, punteggi, esito e tempo, senza testo della richiesta. Il simbolo `-` indica che ci si aspetta astensione.

Prova locale su Linux x64, assembly net48 compilati con SDK 8.0.408 ed eseguiti per la sola logica tramite .NET 8, CPython 3.12.16, ONNX Runtime 1.23.2, due thread CPU. Base `ef1f006`. Tempi di una singola esecuzione, 20 passaggi a caldo per le regole.

| Percorso | Esito atteso | Unknown | p50 | p95 |
| --- | ---: | ---: | ---: | ---: |
| Parser classico | 27/50 | 23 | 0,050 ms | 0,174 ms |
| Regole locali | 50/50 | 5 | 0,057 ms | 0,224 ms |

Le regole costano qualche centesimo di millisecondo in più in questa prova. 18 frasi escono da `unknown`. Il conteggio delle chiamate LLM realmente evitate dipende dai gestori e dalla configurazione del PC.

Per la calibrazione si è usato il gruppo `cal`. Il massimo punteggio di testa errato era 0,686, il primo corretto sopra quel limite 0,770. La soglia sperimentale è 0,73. Per le proposte corrette sopra soglia il margine minimo era circa 0,098. Si richiede un distacco di almeno 0,09 quando esiste un secondo candidato. I punteggi non sono probabilità. `eval` è servito per lo sviluppo. Il gruppo `hold` è stato aggiunto dopo la scelta delle soglie.

| Gruppo | Primo ID corretto su 10 richieste positive | Nei primi 3 | Proposte corrette / totali | Astensioni su 18 |
| --- | ---: | ---: | ---: | ---: |
| cal | 9 | 10 | 7/7 | 11 |
| eval | 10 | 10 | 8/8 | 10 |
| hold | 8 | 9 | 3/4 | 14 |

Sul gruppo finale «why is the volume so low» ha prodotto una proposta errata di abbassare il volume. L'encoder non ha eseguito alcuna azione. Le astensioni includono le frasi scartate dai filtri o senza candidati. Sullo stesso gruppo 16 richieste hanno raggiunto il modello già caldo, con mediana di circa 5,1 ms e p95 di 5,8 ms compreso il passaggio C# → Python. La prima richiesta a freddo ha richiesto circa 2,03 s. Picco RSS osservato del solo worker circa 526 MiB, campionato ogni 10 ms. GPU non usata.

Il campione è piccolo. Restano da misurare su Windows con 8 GB l'installazione facoltativa completa, la memoria totale, l'uso simultaneo con voce e planner e il successo delle azioni dall'inizio alla fine. Queste misure non giustificano l'esecuzione automatica delle proposte.

## English quick reference

Local rules are enabled by default. Choose **Brain → Decision Engine → Off** for the classic parser. Run `Install.cmd decision` and select **Rules + ONNX shadow** to sample unknown requests locally. The ordinary planner and permissions still apply independently. Use the benchmark commands above for an isolated test. The final held-out set contained 18 phrases, with three correct proposals, one incorrect proposal and 14 abstentions. Automatic execution remains disabled for this backend.
