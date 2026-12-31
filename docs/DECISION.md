# Decision Engine

Prima fase della [roadmap #9](https://github.com/RRimoe/LucyAI/issues/9). La grammatica italiana e inglese gestisce i comandi integrati. Il classificatore sperimentale multilingue è una libreria Rust caricata su richiesta. Nessun processo separato viene avviato per classificare le frasi.

## Una prova sicura

1. Premi **Ctrl + Alt + C** e scrivi «Cosa puoi fare?», «Che ore sono?» o «In che modalità sei?».
2. Prova «apri» o «apri Chrome oppure Firefox». Lucy chiede di specificare il nome.
3. Scegli **Comandi locali → Decision Engine → Regole + ONNX in prova**. Con una finestra non privata in primo piano prova «mi spieghi le tue funzioni». Riapri il menu dopo qualche secondo per vedere **Ultima stima**. Una stima bassa è possibile. Le frasi già riconosciute o escluse dai filtri non aggiornano la stima.
4. Torna a **Regole locali** per interrompere il campionamento. Una risposta tardiva viene scartata. La modalità **Osserva** permette di provare i comandi senza agire sul desktop.

## Implementazione

`DecisionRouter` applica le regole e seleziona fino a sei capacità pertinenti. La libreria in `native/src/lib.rs` riceve soltanto testo, ID ed esempi italiani e inglesi. Verifica gli hash dei pesi, del tokenizer e della libreria ONNX. Calcola la media dei vettori dei token, normalizza e prende la massima similarità coseno fra i due esempi di ogni ID. La cache conserva solo gli esempi. C# verifica ID, ordinamento, punteggi, soglia e margine. Una stima non diventa un comando né una conferma. La memoria del modello viene liberata dopo 60 secondi di inattività.

Dopo la compilazione, dalla radice del repository esegui `bin\Tests.exe --decision .` per confrontare le regole e misurare la classifica sul corpus IT/EN. Il test non esegue azioni sul desktop. I punteggi sono similarità, non probabilità.

## Chi sceglie i passi

Quando regole e nomi dei comandi non bastano, un piccolo modello decisionale sceglie il passo. Non scrive testo: Lucy gli fa domande brevi («di cosa ha bisogno l’obiettivo?», «quale scorciatoia?», «quale comando?») e riceve una probabilità per ogni opzione che ha offerto. Il resto lo fa Lucy in `DecisionPlan.cs`:

- divide «apri Excel, crea una tabella e salva» in parti e tiene il conto di quelle già fatte, così non chiede al modello se ha finito;
- non ripropone un passo che non ha cambiato nulla e, se è incerta, indica senza cliccare;
- scrive da sola le frasi di risposta e il testo dettato dopo i due punti.
- riconosce dalle parole le ricerche, gli indirizzi e i testi da scrivere dove c’è il cursore, senza chiedere al modello. Se il cursore è in un campo e la frase non basta, confronta «scrivere qui» con il comando migliore;
- prima di premere fa una seconda domanda, «è il passo giusto?». Sotto 0,5 il passo viene scartato. Sotto 0,95 Lucy chiede un «sì», oppure sotto 0,8 se il nome del comando è già nella tua frase. Per Canc, Taglia ed Esc chiede sempre;
- dopo un comando premuto da lei confronta nomi, stati, posizioni e titolo della finestra con quelli di prima. Se un menu o una scheda non si è aperta prova un’altra strada. Se un pulsante non ha effetti visibili non lo ripreme e non dice «Fatto». Dopo aver scritto controlla che il contenuto del campo sia cambiato. Il contenuto serve solo per il confronto.

Qwen viene avviato solo per conversare, comporre un testo, ricavare il nome di un’app o una richiesta sui file. Se il modello decisionale non è installato, i passi li sceglie Qwen come prima.

Il modello è [d3-lite](https://huggingface.co/ggml-org/vllm-d3-lite-GGUF) (Apache-2.0, derivato da Qwen 3.5 0.8B, 1,08 GB), servito da llama.cpp tramite `/v1/systemone`.

## Quale modello decide (1.13.0)

Confronto del 31 dicembre 2026.

### Scelta

| PC | Modello | Scaricamento |
| --- | --- | --- |
| Senza scheda grafica adatta e meno di 16 GB o 6 core fisici | d3-lite, quello di prima | 1,1 GB |
| Scheda da 6 GB in su, oppure 16 GB di memoria e almeno 6 core fisici | d3-nano Q8 | 2,6 GB |

d3-mini (4B, 3,7 GB) non è adottato: capisce meglio degli altri le frasi per i programmi di Lucy, ma nei passi delle altre app fa peggio di d3-nano ed è molto più lento.

Sono modelli della stessa famiglia, con licenza Apache-2.0, derivati da Qwen 3.5 0.8B, 2B e 4B (anch’essi Apache-2.0). Chi li pubblica non elenca i dati con cui sono stati addestrati. I limiti per PC sono una stima: nessuna prova su un portatile vero o su una scheda grafica.

Nei programmi di Lucy un’azione scelta dal modello parte da sola solo se la probabilità è almeno 0,7 (azioni che mostrano) o 0,8 (azioni che cambiano). Fra 0,5 e quel limite Lucy chiede «Vuoi questo?». Sotto 0,5 non propone nulla. I limiti sono stati scelti sulle frasi di taratura, prima di misurare quelle nuove.

### Misurato qui: i programmi di Lucy

`apps-blind.jsonl`: 200 frasi nuove (152 con un’azione giusta, 48 senza), scritte da un altro agente che non ha visto né le regole né le frasi di taratura, prima di ogni misura. Primo e unico passaggio, solo il modello, senza le regole di Lucy:

| | d3-lite | d3-nano | d3-mini |
| --- | --- | --- | --- |
| Risposte giuste, comportamento della 1.12.0 | 138 | 159 | 187 |
| Azioni sbagliate, comportamento della 1.12.0 | 20 | 23 | 6 |
| Con la domanda: azioni sbagliate fatte senza chiedere | 12 | 8 | 3 |
| Con la domanda: Lucy chiede, e propone quella giusta | 23 | 10 | 15 |
| Con la domanda: Lucy chiede, e propone quella sbagliata | 8 | 15 | 3 |
| Tempo mediano, stessa macchina con 4 core logici | 2,5 s | 6,2 s | 13,7 s |

Sulle 78 frasi della 1.12.0 (`apps.jsonl`), sempre senza regole: 65, 74 e 78 giuste, con 7, 1 e 0 azioni sbagliate.

### Misurato qui: i passi nelle altre app

Misura comune (`tests/bench`), dentro Lucy su Windows, stessa macchina, primo passaggio:

| | d3-lite | d3-nano |
| --- | --- | --- |
| Passi giusti, 76 casi nuovi | 61 | 70 |
| Comandi per cui Lucy chiede prima | 28 su 46 | 15 su 43 |
| Comandi sbagliati premuti senza chiedere | 1 | 0 |
| Passi giusti in `unseen.jsonl` | 80 su 92 | 84 su 92 |
| Tempo mediano per passo | 3,6 s | 8,5 s |
| Memoria privata, oltre al file | 551 MB | 644 MB |

d3-mini, da solo su un’altra macchina: 66 su 76, 0 comandi sbagliati senza chiedere, conferma chiesta 19 volte su 40, 23,6 s per passo, 2,1 GB di memoria privata oltre al file.

Una seconda prova di d3-nano, su un’altra macchina, ha dato 1 comando sbagliato premuto su 44 invece di 0. Le differenze di uno o due casi non contano.

**Prova finale** su 48 passi tenuti da parte, stessa macchina: d3-nano 40 giusti e 2 pressioni sbagliate su 31, d3-lite 37 e 4 su 32. Lo stesso verso, ma un vantaggio più piccolo.

**d3-nano compresso a Q4** (1,6 GB invece di 2,6), stessa macchina, con una domanda più corta che non è adottata (Lucy mostrava al modello solo gli 8 comandi più probabili; con d3-lite i risultati non cambiano, il tempo risparmiato non è misurato):

| | d3-nano Q8 | d3-nano Q4 |
| --- | --- | --- |
| Passi giusti, 76 casi nuovi | 70 | 68 |
| Passi giusti in `unseen.jsonl` | 84 su 92 | 83 su 92 |
| Comandi sbagliati premuti, nelle due raccolte | 1 e 0 | 1 e 1 |
| Tempo mediano per passo | 19,0 s | 10,1 s |
| Memoria privata, oltre al file | 597 MB | 1200 MB |

È quasi altrettanto preciso e molto più veloce sul solo processore. Sulle frasi per i programmi di Lucy però fa più azioni sbagliate (28 contro 19 su 213). Non è adottato ora: è il primo candidato per i PC senza scheda grafica adatta.

### L’adattatore italiano per d3-lite

Un file da 12,8 MB (`resources/lucy-steps-lora.gguf`, LoRA di rango 16 sui 24 strati, SHA-256 `bfc953f32a8fe22df0d28637f92b82c7c7400a111f997d14c8e8e5dab94fbf4e`) che si aggiunge a d3-lite con `--lora`. Il modello di base resta quello scaricato oggi. Ogni riga confronta i due sulla stessa macchina, llama.cpp b13852, solo il modello senza regole:

| | d3-lite | d3-lite con adattatore |
| --- | --- | --- |
| 200 frasi nuove, giuste | 137 | 174 |
| 200 frasi nuove, azioni sbagliate | 20 | 18 |
| 200 frasi nuove, azioni sbagliate senza chiedere | 12 | 9 |
| 200 frasi nuove, azioni giuste senza chiedere | 79 | 125 |
| 78 frasi della 1.12.0, giuste e sbagliate | 65 e 7 | 73 e 3 |
| 213 frasi di taratura, giuste e sbagliate | 141 e 24 | 181 e 16 |
| Tempo mediano, 200 frasi nuove | 0,70 s | 0,79 s |
| Passi nelle altre app, 76 casi nuovi | 61 | 60 |
| Passi: comandi sbagliati premuti senza chiedere | 1 su 46 | 2 su 45 |
| Passi in `unseen.jsonl` | 80 su 92 | 83 su 92 |

Nei passi delle altre app l’adattatore non aiuta in modo chiaro, e in una raccolta perde un caso. Per questo è acceso **solo quando la domanda riguarda i programmi di Lucy**, e spento subito dopo, anche dopo un errore o un annullamento. Lucy lo imposta prima di ogni domanda, qualunque sia lo stato in cui parte il motore. Se non si riesce a spegnerlo, non sceglie nessun passo. Se il motore non lo ha, lavora senza.

Accenderlo o spegnerlo richiede da 0,5 a 5 millesimi di secondo e non rallenta la domanda dopo. Da spento, su sei domande di prova le probabilità sono identiche a quelle del modello senza adattatore. Con llama.cpp b13852 `--lora-init-without-apply` **non** lo lascia spento all’avvio, e `--lora-scaled <file>:0` non accetta i percorsi di Windows, perché divide il testo a ogni due punti. Per questo il motore parte con l’adattatore acceso e Lucy lo spegne prima della prima domanda. Il campo `lora` dentro la singola richiesta non è stato verificato.

Come sono nate le frasi. Le 688 frasi di addestramento (`apps-examples.jsonl`, gruppo `train`) le ha scritte a mano Claude, circa 85% italiane, una decina per azione. Non vengono da utenti né da altre raccolte. In addestramento le opzioni cambiano ordine e numero, e nel 6% dei casi la risposta giusta è tolta, così il modello impara a dire «nessuna». Nessuna frase di `apps-blind.jsonl` o `apps.jsonl` è stata usata: quelle uguali, 7 in tutto, sono state tolte prima di cominciare. Due limiti: chi ha scritto le frasi di addestramento aveva già letto quelle della 1.12.0, e prima di addestrare aveva visto, nel resoconto dell’agente, circa dieci delle 200 nuove. L’adattatore è stato scelto fra due prove guardando solo 70 frasi di taratura. Addestramento: 2 ore e mezza su una macchina di GitHub senza scheda grafica, quindi senza costi (`trial/train.py` nel ramo di studio).

L’adattatore conosce le azioni dei sei programmi di oggi. Per azioni nuove il guadagno non è misurato.

### Frasi di taratura, per scegliere fra i candidati

213 frasi (`apps-examples.jsonl`, gruppo `dev`), scritte da chi ha fatto le prove. Macchine diverse, quindi i tempi non sono confrontabili:

| Candidato | Giuste | Azioni sbagliate | Licenza |
| --- | --- | --- | --- |
| d3-mini 4B, Q4_K_M | 186 | 13 | Apache-2.0 |
| d3-nano 2B, Q8 | 173 | 19 | Apache-2.0 |
| d3-nano 2B, Q4_K_M | 169 | 28 | Apache-2.0 |
| d1-2B (Liquid AI) | 166 | 16 | LFM, limiti sopra i 10 milioni di dollari di ricavi |
| Nev 2B | 148 | 27 | Apache-2.0, una fonte dei dati ha licenza ignota |
| **d3-lite 0,8B, oggi** | 141 | 24 | Apache-2.0 |
| GLiNER2.5-multi-Decide | 101 | 107 | Apache-2.0 |
| Julia-1, 144 milioni di parametri | 40 | 144 | Apache-2.0 |

### Tecniche provate

- **Chiedere invece di indovinare**: adottata.
- **Elenco corto**: le 10 azioni più simili alle frasi d’esempio contengono quella giusta 171 volte su 177. Con d3-lite però il risultato non migliora (143 contro 141, con 29 azioni sbagliate contro 24) e il tempo mediano passa solo da 2,3 a 2,2 s. Scartata.
- **Frasi d’esempio dentro le opzioni**: il doppio del tempo e nessun guadagno. Scartata.
- **Descrizioni in italiano, ordine inverso, media di più ordini**: fra 136 e 146 su 213 contro 141, differenze troppo piccole. Scartate.
- **Solo somiglianza con le frasi d’esempio**, con sette modelli di embedding: al massimo 140 giuste ma 65 azioni sbagliate. Scartata.
- **Unire le probabilità del modello e degli esempi**: d3-lite passa da 141-146 a 153, d3-nano da 173 a 179, d3-mini da 186 a 191. Promettente ma misurata solo sulle frasi di taratura: da riprovare su frasi nuove.
- **Modello più grande solo nel dubbio**: da d3-nano a d3-mini sotto 0,7 dà 184 giuste passando la domanda 58 volte su 213, quasi come d3-mini da solo. Servono però due modelli in memoria. Non adottata.
- **Testo comune fra le domande di un passo**: con questi modelli llama.cpp b12939 non riusa nulla, né in tre richieste né in una sola. Mettere i comandi nella parte comune raddoppia il tempo. Scartata.
- **Addestrare un modello piccolo su frasi italiane**: è il guadagno più grande sulle frasi per i programmi di Lucy, quasi nullo sui passi nelle altre app. Adottata solo per i primi, vedi sopra.

### Prossimi passi

- d3-nano Q4 per i PC senza scheda grafica adatta, con altri casi nuovi.
- Lo stesso addestramento su d3-nano. Serve una scheda grafica in affitto: per modelli da 2B i costi dichiarati da altri sono di pochi dollari ([4,37 dollari per Nev 2B](https://huggingface.co/EryriLabs/Nev-2B-GGUF)). Il guadagno non si conosce.
- Unire le probabilità degli esempi, su frasi nuove.
- Le frasi vere che Lucy non ha capito: valgono più di quelle inventate.

### Dichiarato da altri, non misurato qui

- Decision Index 0.3, parte pubblica: d3-lite 36,9, d3-nano 42,2, d3-mini 54,9 ([fonte](https://www.narenvadapalli.com/blog/vllm-decision-3-multimodal-system-one/)).
- Un modello da 270 milioni di parametri addestrato su circa 8.500 esempi sintetici passa da 29% a 76% nei comandi del telefono, in inglese ([fonte](https://arxiv.org/html/2609.25373v1)).
- La ricerca per parole vale quanto un modello di embedding da 8 miliardi nel trovare lo strumento giusto ([fonte](https://towardsdatascience.com/keyword-search-tied-an-8b-embedding-model-at-picking-agent-tools/)).
- pplx-decider-flash 1.2 e h2o-lightning-4b (Apache-2.0): b12939 risponde che non sono modelli decisionali. Non misurati.
- JPT ([licenza non commerciale](https://huggingface.co/DreamBlooms/jpt-4b-GGUF)): escluso.

### Misure della 1.9.0 e precedenti

Tre gruppi di casi inventati, italiani e inglesi: `plans.jsonl` (i primi, usati per scrivere le regole), `steps.jsonl` (88 passi, usati per correggerle) e `unseen.jsonl` (92 passi, scritti dopo le correzioni e prima di misurarle).

Il risultato che conta è il primo passaggio su `unseen.jsonl`, con app e frasi che le regole non avevano mai visto:

| | Regole precedenti | Regole nuove | Qwen 3.5 2B da solo |
| --- | --- | --- | --- |
| Passi corretti | 48 su 92 | 74 su 92 | 53 su 92 |
| Comandi sbagliati premuti senza chiedere | 30, molti dei quali clic su un campo invece di scriverci | 2 | non misurato |

Quel passaggio ha mostrato altri errori (Esc, «avvia…», «prendi nota»). Dopo averli corretti i passi giusti sono 80 su 92, con 28 comandi su 28 giusti fra quelli premuti senza chiedere e 15 per cui Lucy chiede prima. Questo secondo valore non è più una verifica indipendente. Con le stesse regole: 83 su 88 in `steps.jsonl` e 94 su 98 nei compiti di `plans.jsonl`.

Tempi della versione finale su un computer di GitHub Actions, solo CPU: mediana 3,3 s per passo su `unseen.jsonl` contro 2,4 s di Qwen sullo stesso computer, picco di memoria 1,0 GB. Quando serve anche Qwen per il testo il suo tempo si aggiunge.

### Prima misura

Con le regole precedenti, `tests/corpus/plans.jsonl`, gruppi 0 e 1, stesso computer di GitHub Actions, solo CPU, versione 1.7.0:

| | d3-lite | Qwen 3.5 2B |
| --- | --- | --- |
| Tipo di risposta corretto, richiesta singola | 117 su 123 | 115 su 123 |
| Comando indicato corretto, richiesta singola | 106 su 111 | 103 su 107 |
| Tipo di passo corretto nei compiti | 54 su 65 | 47 su 65 |
| Nei compiti, pulsante proposto quando non serviva | 3 su 49 | 6 su 49 |
| Tempo mediano | 2,2 s richiesta singola, 4,7 s compiti | 5,6 s nell’insieme |
| Picco di memoria | 1,0 GB | non misurato |

Su altri computer di GitHub i tempi sono cambiati fino a tre volte e la memoria di d3-lite è arrivata a 1,8 GB. Nel gruppo 2, senza Qwen a confronto, d3-lite ha 28 passi corretti su 33 nei compiti. I risultati di Qwen variano di qualche caso da una prova all’altra.

Limiti: il corpus è sintetico, piccolo e simile ai casi usati per scrivere le regole. La scelta «richiesta sui file» non ha casi nel corpus. Nessuna prova su un portatile da 8 GB o in un’app reale. Per i compiti in più passaggi è consigliato **Guidami**.

### Altri modelli provati

Stesse domande per tutti, prima delle regole di Lucy sui passi già fatti. Per ogni modello è riportato il migliore fra due modi di porre le domande, sui 98 casi dei compiti:

| Modello | Passi corretti | Note |
| --- | --- | --- |
| Jev-Style 2B v4 | 77 | Serve un programma aggiuntivo da compilare, 2,4 GB |
| d3-lite | 65 | Funziona con llama.cpp già usato da Lucy |
| Kev 0.8B | 52 | |
| Jev-Style 0.8B v3 | 54 | Serve lo stesso programma aggiuntivo |
| d3-edge 0.7B | 53 | |
| d1-omni 600M | 45 | Licenza non Apache |

d3-nano (2B, 2,55 GB) è più preciso ma circa tre volte più lento: sui 72 casi completati 64 corretti contro 53 di d3-lite, a parità di regole. È un candidato per PC con più memoria.
