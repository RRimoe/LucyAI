# I modelli di Lucy e come li sceglie (1.13.0)

Lucy usa modelli piccoli, ognuno per un lavoro, tutti sul PC. Dalla 1.13.0 guarda memoria, core del processore e scheda grafica (`src/Hardware.cs`) e propone i modelli adatti (`src/ModelChoice.cs`). Li scarica solo se accetti, e un modello scelto da te non viene mai sostituito.

## Chi fa cosa

| Lavoro | Modello | Download | Dettagli |
| --- | --- | --- | --- |
| Scegliere i passi | d3-lite oppure d3-nano | 1,1 / 2,6 GB | [DECISION.md](DECISION.md) |
| Scrivere e conversare | Qwen 3.5 2B oppure Gemma 4 | da 1,3 a 6,7 GB | [WRITING.md](WRITING.md) |
| Capire la voce | Parakeet Ultra | 0,67 GB | [INSTALL.md](INSTALL.md) |
| Parlare | Supertonic 3 | 0,15 GB | [INSTALL.md](INSTALL.md) |
| Leggere lo schermo | PP-OCRv6 | incluso | [INSTALL.md](INSTALL.md) |
| Vedere un’immagine | il modello che scrive, con un componente in più | da 0,2 a 1 GB | [INSTALL.md](INSTALL.md) |

Il motore che li fa girare, e la prova fra scheda grafica e processore, sono in [ENGINES.md](ENGINES.md).

## Che cosa propone

| PC | Passi | Testi |
| --- | --- | --- |
| Meno di 5,5 GB di memoria | d3-lite | Qwen 3.5 2B |
| Da 5,5 GB, senza scheda o con una scheda sotto i 5,5 GB | d3-lite | Gemma 4 E2B |
| Da 15 GB, con almeno 6 core fisici | d3-nano | Gemma 4 E2B |
| Scheda da 5,5 GB | d3-nano | Gemma 4 E2B |
| Scheda da 11 GB | d3-nano | Gemma 4 E4B |
| Scheda da 15 GB | d3-nano | Gemma 4 12B |

Le soglie sono poco sotto i valori commerciali, perché Windows ne mostra sempre un po’ meno. Le righe con una scheda chiedono anche 7 GB di memoria del PC. I limiti contano i due modelli insieme, con 1 GB libero. Una scheda più piccola resta utile: Lucy prova se aiuta e la usa se non rallenta.

## Misurato

Su computer di GitHub Actions con Windows, 16 GB, 2 core fisici e nessuna scheda grafica. Le velocità valgono solo fra modelli provati nello stesso lavoro.

| | 1.12.0 | 1.13.0 |
| --- | --- | --- |
| Passi giusti con d3-lite | 61 su 76 | 61 su 76 |
| Passi giusti con d3-nano | – | 70 su 76 |
| Testi giusti | 47 su 64 | 52 su 64 |
| Lettura delle istruzioni | 92 token/s | 144 token/s |
| Memoria privata del modello che scrive | 2,19 GB | 1,96 GB |
| Tempo per una mail | 8,4 s | 7,2 s |

d3-nano chiede conferma meno spesso (15 pressioni su 43 invece di 28 su 46) ma su 2 core impiega 8,5 secondi a passo contro 3,6: per questo non è proposto ai PC piccoli. Nelle altre app, i passi sui PC che restano con d3-lite non sono migliorati. Migliorano invece le richieste per i programmi di Lucy: su 200 frasi nuove, 174 giuste invece di 137, grazie a un adattatore italiano da 13 MB incluso in Lucy (solo il modello, senza le regole).

### Prova finale

48 passi e 32 testi (16 richieste, due volte) tenuti da parte e misurati una volta sola, alla fine:

| | 1.12.0 | 1.13.0 | d3-lite, altra macchina | d3-nano, altra macchina |
| --- | --- | --- | --- | --- |
| Passi giusti | 38 su 48 | 38 su 48 | 37 su 48 | 40 su 48 |
| Pressioni sbagliate senza chiedere | 4 su 32 | 4 su 32 | 4 su 32 | 2 su 31 |
| Testi giusti | 26 su 32 | 25 su 32 | | |
| Lettera di 160 token | 24,6 s | 20,2 s | | |

Qui il vantaggio di d3-nano è più piccolo che nella prima misura, e i testi di Gemma 4 E2B non sono più giusti di quelli di Qwen: sono più veloci. I casi sono pochi, quindi differenze di uno o due non contano. Le 4 pressioni sbagliate su 32 dicono che in Agisci conviene ancora guardare che cosa fa.

I casi e le regole della misura sono in [tests/bench](../tests/bench/README.md).

## Non misurato

- **Nessuna scheda grafica vera e nessun PC di casa.** Tutte le righe con una scheda si basano sulla memoria richiesta e su risultati pubblicati da altri.
- Il limite di 6 core per d3-nano è una stima.
- Gemma 4 E2B da 5,5 GB si basa sulla memoria misurata su un PC da 16 GB e su una prova pubblicata su un portatile da 5,8 GB.
- Le voci e il microfono sono stati provati solo con registrazioni.
