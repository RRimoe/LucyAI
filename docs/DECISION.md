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
