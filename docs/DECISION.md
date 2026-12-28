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

Qwen viene avviato solo per conversare, comporre un testo, ricavare il nome di un’app o una richiesta sui file. Se il modello decisionale non è installato, i passi li sceglie Qwen come prima.

Il modello è [d3-lite](https://huggingface.co/ggml-org/vllm-d3-lite-GGUF) (Apache-2.0, derivato da Qwen 3.5 0.8B, 1,08 GB), servito da llama.cpp tramite `/v1/systemone`.

### Misure

`tests/corpus/plans.jsonl`, gruppi 0 e 1, stesso computer di GitHub Actions, solo CPU, versione 1.7.0:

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
