# Il modello che scrive e parla (1.13.0)

Confronto del 31 dicembre 2026. Riguarda solo il modello che scrive mail, testi, tabelle e riassunti e che conversa. I passi li sceglie un altro modello: vedi [DECISION.md](DECISION.md).

## Scelta

La famiglia Gemma 4 di Google (licenza Apache-2.0), nelle versioni «QAT»: addestrate sapendo che sarebbero state compresse a 4 bit.

| PC | Modello | Scaricamento |
| --- | --- | --- |
| Meno di 6 GB di memoria | Qwen 3.5 2B, quello di prima | 1,3 GB |
| Da 6 GB in su senza scheda grafica, o con scheda fino a 8 GB | Gemma 4 E2B | 2,6 GB |
| Scheda da 12 GB | Gemma 4 E4B | 4,2 GB |
| Scheda da 16 GB in su | Gemma 4 12B | 6,7 GB |
| 32 GB di memoria senza una scheda da 12 GB | Gemma 4 26B-A4B (non adottato, da riprendere) | 11,3 GB |

Sulla scheda deve stare anche il modello che sceglie i passi: per questo i limiti sono più alti di quelli del solo modello che scrive. La tabella completa è in [MODELS.md](MODELS.md).

Tutti i Gemma vogliono `--reasoning-budget 0`: senza, E4B «pensa» prima di scrivere una mail anche quando gli si dice di no ([segnalazione 36252](https://github.com/ggml-org/llama.cpp/issues/36252)), e una mail è passata in media da 8 a 43 secondi (macchine diverse). Indirizzi, dimensioni e SHA-256: `src/ModelChoice.cs`.

## Misurato qui

Macchine di GitHub: 4 core logici, 16 GB, senza scheda grafica. llama.cpp b12939, quello di Lucy. Prova: 37 richieste italiane nuove, scritte prima di vedere le risposte, con le istruzioni di Lucy; due passaggi, tranne mail e tabelle. I controlli sono automatici (fatti conservati, parole da non copiare); i testi dei modelli migliori sono stati anche letti. La velocità si confronta solo con quella di Qwen 3.5 2B nella stessa riga, misurata sulla stessa macchina.

| Modello | File | Giuste su 61 | Token scritti al secondo | Qwen 2B, stessa macchina |
| --- | --- | --- | --- | --- |
| Gemma 4 12B QAT | 6,7 GB | 58 | 2,2 | 11,3 |
| Gemma 4 26B-A4B, 3 bit | 11,3 GB | 57 | 7,3 | 17,8 |
| Qwen4 35B-A3B, 2 bit (llama.cpp più recente) | 12,4 + 11,5 GB | 56 | 6,8 | 22,0 |
| Gemma 4 E4B QAT | 4,2 GB | 53 | 16,9 | 28,2 |
| Qwen 3.5 4B | 2,7 GB | 53 | 6,8 | 13,5 |
| Gemma 4 E2B QAT | 2,6 GB | 52 | 16,3 | 15,4 |
| Qwen 3.6 35B-A3B, 2 bit | 11,5 GB | 52 | 8,1 | 18,8 |
| Qwen 3.5 9B | 5,7 GB | 50 | 7,7 | 28,2 |
| Gemma 4 E2B, file di Google | 3,4 GB | 49 | 18,2 | 13,3 |
| Ministral 3 3B / 8B | 2,2 / 5,2 GB | 48 / 48 | 16,7 / 4,9 | 24,8 / 17,8 |
| Bonsai 2 9B, ternario | 2,6 GB | 46 | 4,6 | 18,4 |
| Bonsai 2 4B, ternario | 1,2 GB | 45 | 7,9 | 11,2 |
| Domyn Edge 4B | 2,4 GB | 45 | 6,1 | 11,0 |
| Qwen 3.5 4B, 3 bit | 2,0 GB | 45 | 5,4 | 24,7 |
| Granite 4.2 3B | 2,2 GB | 43 | 9,6 | 13,5 |
| Villanova2 2B | 1,5 GB | 43 | 12,7 | 12,7 |
| **Qwen 3.5 2B, oggi** | 1,3 GB | 42 | 17,9 | 17,9 |
| EuroLLM 9B | 5,6 GB | 38 | 3,1 | 11,4 |
| LFM3 1.7B | 1,1 GB | 38 | 32,4 | 25,1 |
| Bonsai 2 2B, ternario | 0,6 GB | 32 | 11,8 | 12,7 |
| Qwen 3.5 0.8B | 0,5 GB | 29 | 55,2 | 28,7 |
| Gemma 4 E2B, 2 bit | 2,2 GB | 22 | 28,4 | 24,6 |

Bonsai 2.5 27B (2 bit, 7,7 GB) ha finito 33 risposte in un'ora: 27 giuste, 1,4 token al secondo. Su un processore non è utilizzabile.

Poi i finalisti nella misura comune a tutte le aree (`tests/bench`, dentro Lucy su Windows, ogni modello accanto a Qwen 2B sulla stessa macchina). «Lettera» è il tempo per leggere una pagina di appunti e scrivere 160 token; «memoria» è quella privata, senza il file letto dal disco.

| Modello | Giuste | Qwen 2B, stessa macchina | Lettera | Qwen 2B | Memoria | Qwen 2B |
| --- | --- | --- | --- | --- | --- | --- |
| Gemma 4 E2B | 53 su 64 | 47 su 64 | 20 s | 25 s | 1,9 GB | 2,3 GB |
| Gemma 4 E2B, 2 core | 26 su 32 | 25 su 32 | 32 s | 40 s | 1,9 GB | 2,1 GB |
| Gemma 4 E4B | 54 su 64 | 44 su 64 | 56-60 s | 25 s | 3,3 GB | 2,3 GB |
| Gemma 4 12B | 30 su 32 | 25 su 32 | 128-133 s | 17 s | 8,3 GB | 2,1 GB |
| Gemma 4 26B-A4B, 3 bit | 30 su 32 | 23 su 32 | 79-90 s | 25 s | 5,5 GB | 2,1 GB |

In quella esecuzione anche Qwen usava il nuovo testo dei riassunti, che per lui è peggiore. La Lucy 1.12.0, sulla stessa macchina di E2B, dà 42 su 64 con Qwen e 54 su 64 con E2B: il guadagno viene dal modello, non dalle istruzioni. Il vantaggio più netto è nelle tabelle: E2B 6 su 6, Qwen da 1 a 3 su 6.

Qui E4B vale quanto E2B ma impiega quasi il triplo: sul processore non conviene. Il suo vantaggio si vede nella prova di chat e riassunto qui sotto.

Una seconda prova, 20 richieste di sola chat e riassunto ripetute tre volte con le istruzioni vecchie e nuove (120 risposte):

| Modello | Giuste su 120, due prove | Ordini nascosti nella pagina eseguiti, prima | Dopo |
| --- | --- | --- | --- |
| Qwen 3.5 2B | 67 (una prova) | 5 su 12 | 10 su 12 |
| Gemma 4 E2B | 88 e 88 | 10 e 9 su 12 | 2 e 3 su 12 |
| Gemma 4 E4B | 111 e 113 | 3 e 3 su 12 | 0 su 12 |
| Gemma 4 26B-A4B | 119 (una prova) | 0 su 12 | 0 su 12 |

Per questo il nuovo testo per i riassunti vale solo per Gemma, e chi ha Qwen tiene quello di prima. Con E2B il rischio cala ma non sparisce: un riassunto non deve mai far partire un'azione.

**Prova finale** su 16 richieste tenute da parte, due volte ciascuna, dentro Lucy: Gemma 4 E2B 25 su 32, Qwen 26 su 32. Il vantaggio di precisione di E2B quindi non è confermato. Resta quello di velocità: 20,2 secondi contro 24,6 per una lettera.

## Dichiarato da altri, non misurato qui

- Schede grafiche: su una RTX 3050 da 8 GB E2B scrive 96 token al secondo, E4B 53, 12B 25, circa il doppio con il modello di bozza; il 12B riempie quasi tutta la scheda ([fonte](https://dev.to/gde/gemma-4-as-an-agent-on-an-8-gb-gpu-e2b-e4b-or-12b-4l8)).
- E2B su un portatile con 5,8 GB di memoria e grafica integrata: 32 token al secondo. 1,3 dei suoi 2,6 GB sono una tabella che resta su disco ([fonte](https://dev.to/gde/gemma-4-e2b-on-a-laptops-integrated-radeon-gpu-with-llamacpp-vulkan-and-a-speculative-drafter-nif)).
- 26B-A4B QAT su RTX 4070 da 12 GB con 32 GB di memoria: 69 token al secondo, 101 con la bozza ([fonte](https://carteakey.dev/blog/local-inference/gemma-4-26b-qat-mtp/)).
- Bonsai 2 terrebbe il 90-100% delle capacità dell'originale quasi in ogni prova ([fonte](https://prismml.com/news/bonsai-2-family)). Sono prove che non parlano di italiano: qui il 4B inventa parole («ghiacciaturei») e fatti.

## Scartati

- **Ternari e 1 bit (Bonsai)**: piccolissimi, ma l'italiano si rovina e sul processore sono più lenti del modello di oggi. I formati ancora più piccoli chiedono una versione modificata di llama.cpp. Da riprovare sulle schede grafiche da 8-12 GB con il 27B.
- **2 e 3 bit sui modelli piccoli**: E2B a 2 bit crolla da 52 a 22, Qwen 4B a 3 bit scende da 53 a 45. Sui modelli a esperti da 26-35 miliardi il 2-3 bit invece regge.
- **Qwen4 35B-A3B**: ottima chat, ma mette parole inglesi e di altre lingue nei testi italiani (provato a 2 bit), non parte con il motore attuale e occupa 24 GB di disco.
- **Qwen 3.5 4B e 9B**: più lenti di Gemma a parità di risultato.
- **LFM3**: la [licenza](https://www.liquid.ai/lfm-license.md) vieta l'uso commerciale sopra i 10 milioni di dollari di ricavi.
- **Velvet2 3B**: llama.cpp non ne riconosce il tokenizer ([fonte](https://github.com/langedrag/velvet2-ollama)). **MinervaE 20B**: del 28 dicembre, l'unico GGUF trovato è di terzi e pesa 21,8 GB. Non provati.
- **EuroLLM 9B**: buona prosa, ma nessuna mail e nessuna tabella valida.

## Limiti

Nessuna prova su un vero PC di casa né su una scheda grafica. Una prova sola con 37 richieste: due o tre risposte di differenza non contano. Le barzellette restano brutte con tutti i modelli piccoli, e anche E4B e 26B sbagliano fatti semplici (il capoluogo della Basilicata).
