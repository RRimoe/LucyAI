<p align="center"><img src="docs/lucy.svg" width="136" alt="Lucy, una gattina con una stellina"></p>

# LucyAI · 0.1.0

Un’assistente per Windows che vive sul desktop. In questa versione Lucy segue la finestra attiva e riconosce a richiesta i controlli sotto il puntatore. Tutto avviene in locale tramite le API di Windows.

## Primo avvio

1. Su Windows 10 aggiornato o Windows 11 con .NET Framework 4.8, scarica il [progetto in ZIP](https://github.com/RRimoe/LucyAI/archive/refs/heads/main.zip) ed estrai **tutta** la cartella.
2. Fai doppio clic su **Avvia.cmd**. Lo script usa il compilatore di .NET Framework installato con Windows e apre Lucy. Non servono privilegi amministrativi, Visual Studio, Python o modelli.
3. Apri **Calcolatrice**, punta il tasto **7** senza cliccare e premi **Ctrl + Alt + L**. Cerca il contorno verde e il fumetto vicino a Lucy. Passa a un’altra finestra per chiudere il fumetto.
4. Per gli avvii successivi puoi aprire direttamente **bin\\LucyAI.exe**. Dopo ogni aggiornamento dei sorgenti, esegui di nuovo **Avvia.cmd** con Lucy chiusa.

L’eseguibile di sviluppo non è firmato. Se il computer è gestito da un’organizzazione che blocca la compilazione o l’esecuzione di app locali, verifica le policy con il tuo amministratore.

## Comandi

| Azione | Comando |
| --- | --- |
| Ispeziona il punto sotto il mouse | **Ctrl + Alt + L** |
| Pausa o riprendi | **Ctrl + Alt + P** o doppio clic sull’icona vicino all’orologio |
| Ispeziona se la scorciatoia è già occupata | Tasto destro sull’icona → **Ispeziona tra 3 secondi**, poi attiva la finestra e punta il controllo |
| Sposta Lucy se copre qualcosa | Tasto destro sull’icona → **Posiziona in alto a destra** |
| Chiudi completamente | Tasto destro sull’icona → **Esci** |

L’icona potrebbe essere nella sezione delle icone nascoste della barra delle applicazioni. Il personaggio fluttua e sbatte le palpebre se le animazioni di Windows sono attive. I clic attraversano il personaggio, il fumetto e il contorno.

## Cosa legge

- Il badge mostra il **nome del processo** in primo piano. Lucy segue gli eventi di Windows e ricorre al controllo ogni due secondi solo se il sistema rifiuta la registrazione agli eventi.
- Su richiesta, il fumetto mostra per sei secondi il **titolo della finestra** e, quando disponibile, il tipo del controllo. I nomi sono ammessi solo per alcuni comandi, tra cui pulsanti e voci di menu. I campi identificati come password vengono esclusi dall’evidenziazione.
- Anche un titolo o un’etichetta può contenere dati personali. Metti Lucy in pausa prima di condividere lo schermo. La pausa rimuove il fumetto, interrompe il monitoraggio e scarta eventuali risultati ancora in arrivo.
- Nessuna acquisizione di schermate, registrazione audio, lettura dei valori dei campi, cronologia su disco o richiesta di rete nel programma. Non vengono simulati clic o pressioni di tasti.

## Limiti della 0.1

Il puntatore deve trovarsi sopra un controllo dello stesso processo della finestra attiva. Browser con più processi, giochi, app con privilegi elevati e interfacce disegnate su canvas possono restituire informazioni parziali. I riquadri estesi, vuoti o incoerenti vengono ignorati. L’evidenziazione è un’istantanea e non segue il controllo mentre lo sposti nell’app.

Se un provider UI Automation si blocca, Lucy mostra un avviso dopo due secondi. Accetta una sola lettura alla volta. Se il provider non torna disponibile, chiudi Lucy dal menu e riaprila.

## Sviluppo e verifica

In un prompt dei comandi nella cartella del progetto, esegui `build.cmd test`. Il test apre brevemente una finestra di prova e legge un pulsante tramite UI Automation. Usa una sessione Windows interattiva e lascia libera la parte in alto a sinistra dello schermo.

La [verifica Windows](https://github.com/RRimoe/LucyAI/actions/workflows/windows.yml) viene eseguita a ogni push e pull request. Solo un avvio manuale del workflow richiede anche il caricamento dell’eseguibile, soggetto alla quota di archiviazione di GitHub.

| File | Responsabilità |
| --- | --- |
| [Lucy.xaml](src/Lucy.xaml) | Disegno vettoriale, badge e fumetto |
| [Overlay.cs](src/Overlay.cs) | Animazioni, posizionamento e finestre trasparenti |
| [Desktop.cs](src/Desktop.cs) | Win32, UI Automation e validità delle letture |
| [Program.cs](src/Program.cs) | Eventi, scorciatoie, area di notifica e pausa |
| [Tests.cs](tests/Tests.cs) | Test di sessione, riservatezza, geometria e interfaccia |

Prima di una distribuzione, provare manualmente il passaggio tra monitor a scale diverse, la pausa durante una lettura, l’uso delle scorciatoie con altre app aperte e il passaggio dei clic dietro Lucy.

## Prossime tappe

- **0.2** – voce italiana locale e interruzione della risposta.
- **0.3** – comprensione contestuale e modalità Guidami con un modello locale.

La 0.1 è una versione preliminare. La scelta della licenza open source è prevista prima della distribuzione pubblica.
