# Motori e velocità

Che cosa fa girare i modelli di Lucy, che cosa è stato provato il 31 dicembre 2026 e perché. «Misurato» vuol dire provato con le richieste vere di Lucy su computer di GitHub Actions, sempre nello stesso lavoro del termine di paragone. «Pubblicato» vuol dire che lo dice qualcun altro. **Nessuna scheda grafica e nessuna NPU è stata provata da noi.**

## In uso

| Scelta | Risultato | Fonte |
| --- | --- | --- |
| llama.cpp b13852 al posto di b12939 (MIT) | Stesse decisioni in 60 casi su 60. Attesa totale per scrivere −10% con Qwen 3.5 2B e −12% con Gemma 4 E2B, perché rilegge meno istruzioni | Misurato |
| Motore nativo sui PC Windows con processore ARM | Una decisione passa da 7,8 a 0,54 secondi. Prima girava emulato | Misurato (solo il modello decisionale) |
| Limite di 512 MB alle istruzioni già lette (`--cache-ram`) | Stesso riuso del valore predefinito, che può crescere fino a 8 GB. Con 256 MB l’attesa cresce del 46%, con 0 del 79% rispetto a 512 | Misurato con Qwen 3.5 2B, 41 richieste |
| Una sola versione per tutte le schede grafiche (Vulkan, 31 MB) | Senza scheda è veloce come quella per solo processore | Misurato senza scheda |
| Prova fra scheda e processore sul PC dell’utente | Vedi sotto | Logica provata, scheda vera no |

### Scheda grafica o processore

Nome e memoria della scheda non bastano: alcune integrate leggono più in fretta del processore ma scrivono più piano, e alcuni driver danno risposte senza senso. `src/Engine.cs` fa a entrambi le stesse domande, con risposte note, e scrive il vincitore nel file del modello. La scheda vince solo se risponde come il processore e impiega al massimo l’80% del tempo. Se il modello decisionale è già sulla scheda, quello che scrive viene provato insieme a lui. Se il motore si chiude mentre usa la scheda, alla richiesta successiva riparte sul processore. Il test si ripete solo se cambiano motore, scheda o modelli.

### Campi facoltativi in `models\llm.json`

`"reasoning": "off"`, `"draft"` (un file .gguf nella cartella di Lucy), `"drafts"` da 1 a 8, `"cache"` in MB, `"gpu"` (lo scrive Lucy). Altri argomenti vengono ignorati.

## Scartate dopo la prova

| Tecnica | Perché |
| --- | --- |
| Bozze MTP con Gemma 4 E2B sul processore | 5–8% più lente, anche con il 78% di bozze giuste |
| Bozze dal testo già scritto (`ngram-simple`) | Nessun guadagno con Qwen 3.5 2B: le risposte di Lucy sono corte |
| Più domande insieme sullo stesso stato | Stesso tempo: per d3-lite llama.cpp rilegge lo stato a ogni domanda |
@LAST@

## Esaminate e non adottate

| Tecnica | Perché |
| --- | --- |
| Istruzioni salvate su disco fra un avvio e l’altro | Per i modelli ibridi come Qwen 3.5 il ripristino non viene riusato ([#28194](https://github.com/ggml-org/llama.cpp/issues/28194)). Il motore si avvia già in circa 2 secondi |
| CUDA | 11–36% più veloce a leggere, quasi pari a scrivere, ma circa 660–760 MB contro 31 ([confronto](https://meghraj.dev/posts/llama-cpp-cuda-vs-vulkan-nvidia-prefill-decode)) |
| NPU AMD con FastFlowLM (MIT dalla 1.0.17) | La più promettente: ha già d3-lite, circa 0,16 s a domanda ([1.0.11](https://github.com/ROCm/FastFlowLM/releases/tag/v1.0.11)). È un secondo motore, solo per Ryzen AI, e serve un PC per provarlo |
| NPU Intel con OpenVINO (Apache-2.0) | In una prova va come il processore e impiega 96 s a caricare ([prova](https://dev.to/mr1azl/i-tried-running-llms-on-intels-npu-heres-what-actually-happened-5h17)). Pacchetto da 111 MB |
| OpenVINO e SYCL sulle grafiche Intel | OpenVINO pari a Vulkan con molta più memoria, SYCL più lento ([prova](https://dev.to/gde/gemma-4-e2b-on-an-intel-iris-xe-laptop-vulkan-sycl-openvino-or-the-cpu-437f)) |
| Foundry Local, ONNX Runtime GenAI | Foundry accetta solo i modelli del suo catalogo. Per entrambi servirebbe convertire i modelli. Il «3,9 volte più veloce» è di Microsoft |
| LiteRT-LM | Più veloce su Gemma 4 26B e schede RTX: 78 contro 70 token al secondo ([prova](https://dev.to/maruhana/litert-lm-vs-llamacpp-on-my-surface-laptop-ultra-googles-speed-held-up-but-the-gap-was-smaller-2n2m)). Non abbiamo trovato conferma delle risposte vincolate a uno schema, che a Lucy servono |
| BitNet a 1,58 bit | Un solo modello ufficiale utilizzabile, che Microsoft sconsiglia per l’uso reale |
| Cache degli esperti (`--moe-cache-fit`) | Da 1,6 a 2,2 volte più veloce su RTX 4090 e 5090 con modelli da oltre 90 GB ([prova](https://xerj.org/science/llama-cpp-moe-cache)). Interessante solo se Lucy offrirà modelli così grandi |

## Da provare su PC veri

1. La scelta della scheda su NVIDIA, AMD e Intel, soprattutto con 2 GB e con due modelli insieme. I margini di memoria (512 MB sotto i 4 GB, altrimenti 1 GB) sono stime.
2. Le bozze MTP su una scheda grafica: i guadagni pubblicati riguardano modelli da 9B in su.
3. FastFlowLM su un Ryzen AI.
