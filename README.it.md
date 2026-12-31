<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, una gattina con una stellina"></p>

[English](README.md) · **Italiano** · Windows 10/11 x64 · 1.13.0

# LucyAI

Un assistente locale per Windows. Scrivi in chat o usa la voce per trovare comandi, aprire applicazioni, creare promemoria, preparare bozze e gestire file.

## Avvio

1. Scarica `LucyAI-<versione>-Windows-x64.exe` dall’[ultima release](https://github.com/RRimoe/LucyAI/releases/latest).
2. Fai doppio clic e premi **Installa**. Non servono permessi di amministratore. Se SmartScreen lo ferma: **Ulteriori informazioni › Esegui comunque**.
3. Scrivi **Cosa puoi fare?**. Per riaprire la chat clicca Lucy o premi **Ctrl + Alt + C**. Con il clic destro su Lucy apri il menu, e trascinandola la sposti.

L’installer include MiniLM. Lucy resta nel menu Start e si rimuove da **Impostazioni › App**. In alternativa c’è lo ZIP, da estrarre e aprire con **Installa.cmd**. La copia del codice da GitHub scarica i pesi al primo avvio (135 MB). Le regole funzionano anche senza rete. Dal menu di Lucy (clic destro sul personaggio o sull’icona vicino all’orologio) apri **Impostazioni · Modelli** per verificare MiniLM o aggiungere il modello che sceglie i passi di un compito (1,1 o 2,6 GB) e quello che conversa e scrive (da 1,3 a 6,7 GB). Lucy propone quelli adatti al tuo PC e usa la scheda grafica quando aiuta ([come sceglie](docs/MODELS.md)). [Guida e risoluzione dei problemi](docs/INSTALL.md) · [Decision Engine](docs/DECISION.md)

## Uso quotidiano

| Per fare questo | Di’ o premi |
| --- | --- |
| Parlare a Lucy | «Ehi Lucy, che ore sono?» oppure **Ctrl + Alt + V** |
| Spegnere o accendere il microfono | clic sull’icona del microfono accanto a Lucy |
| Scrivere a Lucy | **Ctrl + Alt + C**, scrivi, Invio (↑ richiama i messaggi precedenti, Esc chiude) |
| Che controllo è? | **Ctrl + Alt + L** · «Che cosa sto indicando?» |
| In che app sono? | «Dove sono?» · «Che programma ho aperto?» |
| Trovare un comando | «Dov’è il pulsante Esporta?» · «Come faccio a stampare?» · «Mostrami Inserisci» |
| Elencare i comandi principali | «Cosa posso cliccare qui?» |
| Premere, scrivere, tasti (Agisci) | «Clicca Salva» · «Scrivi Ciao Mario» · «Premi invio» · «Premi ctrl s» |
| Aprire e gestire app (Agisci) | «Apri Blocco note» · «Passa a Chrome» · «Ingrandisci» · «Chiudi questa finestra» · «Scorri giù» |
| Compiti in più passaggi (con il modello decisionale) | «Come faccio a inserire un grafico?» · «Apri Blocco note e scrivi la lista della spesa» · «Continua» · «Fallo tu» |
| Bozza di mail in background | «Scrivi una mail a Mario per dirgli che la riunione passa a venerdì» |
| Excel in background | «Nel file spese aggiungi una tabella con affitto 800, luce 60» · «Crea un file excel budget con colonne data, voce, importo» |
| Stato dei lavori | «Cosa stai facendo?» · «A che punto sei?» · «Annulla il lavoro in background» |
| Siti e pagine | Nel browser di Lucy: «Apri LinkedIn» · «Vai su Gmail» · «Cerca su internet voli per Palermo». Nel tuo: «Da Chrome apri Claude e vai nel progetto Argos» · «Vai su Gmail nel mio browser» |
| Promemoria e programmazioni | «Ricordami tra 20 minuti di scolare la pasta» · «Ogni giorno alle 9 apri Outlook» · «Quali promemoria ho?» · «Cancella il promemoria 2» |
| Memoria | «Cosa diceva l’errore?» · «Cosa ho fatto negli ultimi 10 minuti?» · «Torna alla finestra di prima» |
| Perché l’ha fatto? | «Perché hai fatto così?» · «Perché hai cliccato Salva?» · «Cosa hai fatto prima?» |
| Suggerimenti | Menu → **Suggerimenti / Suggestions** · «Attiva i suggerimenti sui download» · «Non chiedermelo più» · «Smetti di darmi suggerimenti» |
| Programmi di Lucy | Menu → **Programmi di Lucy** · «Apri il foglio» · «Apri il documento» · «Apri i miei file» · «Apri il tuo browser» |
| Tabelle | «Crea una tabella con le spese di casa» · «Aggiungi una riga» · «Fai il totale» |
| Documenti | «Scrivi una lettera al condominio per il cancello rotto» · «Metti in grassetto il titolo» · «Inserisci la tabella spese» |
| Foto, video e PDF | «Sfoglia le foto» · «Foto successiva» · «Apri il pdf contratto» · «Vai a pagina 3» · «Riassumi» |
| File | «Trova il file preventivo» · «Apri il secondo» · «Sposta preventivo.pdf in Documenti» · «Rinomina preventivo.pdf in offerta» · «Annulla l’ultimo spostamento» |
| Terminale (spento di default) | Menu → Modalità → **Comandi del terminale** · «Esegui il comando Get-Date» → «Sì» |
| Memoria a lungo termine | «Ricorda che mia moglie si chiama Anna» · «Cosa sai di me?» · «Come si chiama mia moglie?» · «Dimentica la numero 2» · Menu → **Cosa ricordo di te…** |
| Server collegati (Agisci) | «Chiedi a Meteo se piove a Roma» · «Cerca su GitHub i bug aperti» → «Sì» |
| Procedure | «Registra una procedura» · «Salva la procedura come …» · «Esegui la procedura …» · «Quali procedure conosci?» |
| Cambiare modalità | Menu → **Modalità / Mode** · il bottone della modalità in chat · «Modalità agisci» · «Guidami» · «Solo osserva» |
| Confermare un passo delicato | «Sì» / «No» (entro 10 secondi), a voce o per iscritto |
| Fermare tutto | **Ctrl + Alt + X** · «Basta» · il pulsante Ferma della chat |
| Pausa | **Ctrl + Alt + P** · doppio clic sull’icona · «Vai in pausa» |

## Modalità e dati

Lucy parte in **Guidami**. **Osserva** descrive le azioni. **Agisci** permette di eseguirle, con conferma per quelle delicate. **Ctrl + Alt + X** interrompe il compito. Il riconoscimento vocale usa Parakeet sul PC (670 MB, scaricato alla prima apertura) o, finché manca, Windows. «Ehi Lucy» tiene il microfono in ascolto solo se lo accetti: l’audio non viene salvato né inviato. Il testo sullo schermo lo legge un lettore incluso. Lucy parla con una voce sua (145 MB) o, se manca, con quella di Windows. Le stime MiniLM sono sperimentali e non eseguono azioni. I modelli aggiuntivi operano solo in locale. Le normali ricerche web aprono il browser. Per descrivere un’immagine serve un componente facoltativo in Modelli. Modelli remoti e conversazione duplex non sono inclusi. Impostazioni e dati persistenti sono conservati nel profilo Windows.

## Collegare altri server MCP

Lucy può usare gli strumenti di altri server MCP, sul PC o su un indirizzo https: meteo, GitHub, note, casa. Apri **MCP → Server collegati**, incolla l’indirizzo, il comando o la configurazione `mcpServers`, poi in Agisci prova «chiedi a Meteo se piove a Roma». Ogni strumento chiede conferma mostrando i dati che invia. Puoi vietarlo o, se legge soltanto, consentirlo senza domande. Le chiavi restano cifrate sul PC e non passano ai modelli. [Guida](docs/INSTALL.md#server-mcp-collegati)

## Cercare su Microsoft Learn

Dal menu dell’icona accanto all’orologio apri **MCP → Microsoft Learn**, seleziona **Consenti ricerche in sola lettura** e accetta. **Verifica connessione** controlla se il servizio offre lo strumento di ricerca. Prova **«Cerca su Microsoft Learn tabelle pivot Excel»**. In Guidami e Osserva ottieni un’anteprima locale. In Agisci Lucy invia i termini di ricerca a Microsoft e mostra fino a tre titoli in chat. Un clic sul link apre la pagina nel browser.

La connessione è facoltativa e disattivata all’avvio iniziale. Evita dati riservati. Puoi revocare il consenso dallo stesso menu. Non occorre abilitare Assistenti esterni o scaricare Qwen.

## Lucy come server MCP

Lucy può essere uno strumento per altri assistenti AI tramite il [Model Context Protocol](https://modelcontextprotocol.io). È **spento di default**. Nel menu scegli **MCP → Assistenti esterni (MCP)**, poi **Copia la configurazione per l’assistente** e incollala nel tuo client, per esempio nel `claude_desktop_config.json` di Claude Desktop:

```json
{ "mcpServers": { "lucy": { "command": "C:\\percorso\\di\\LucyAI\\bin\\LucyMcp.exe" } } }
```

## Sviluppo

Vedi [compilazione e distribuzione](docs/INSTALL.md).

[MIT](LICENSE) · ThirdParty.zip
