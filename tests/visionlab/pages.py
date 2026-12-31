# Screens written for this test: the text is known, the browser draws it with the fonts of Windows.
import html
CSS = 'body{margin:0;font-family:"Segoe UI",sans-serif;font-size:12px;width:860px;height:560px;background:#f3f3f3;color:#1b1b1b}div{padding:3px 14px;white-space:nowrap}'
PAGES = {
 'impostazioni': (CSS + '.t{font-size:20px;font-weight:600;padding:14px}', [('t', 'Sistema › Schermo'), ('', 'Luminosità e colore'), ('', 'Regola la luminosità dello schermo incorporato'), ('', 'Luce notturna: disattivata'), ('', 'Usa colori più caldi per bloccare la luce blu'), ('', 'Ridimensionamento e layout'), ('', 'Modifica la dimensione di testo, app e altri elementi'), ('', '125% (scelta consigliata)'), ('', 'Risoluzione dello schermo 1920 × 1080'), ('', 'Orientamento: Orizzontale'), ('', 'Più schermi')]),
 'errore': (CSS + 'body{background:#fff}.b{background:#e1e1e1;display:inline-block;margin:6px;padding:4px 18px}', [('', 'Impossibile salvare il documento'), ('', 'Il file «Relazione finale.docx» è aperto in un altro programma.'), ('', 'Codice errore: 0x80070020'), ('', 'Verifica che non sia già in uso, quindi riprova.'), ('b', 'Riprova'), ('b', 'Salva con nome…'), ('b', 'Annulla')]),
 'terminale': ('body{margin:0;background:#0c0c0c;color:#ccc;font:13px Consolas,monospace;width:860px;height:560px}div{padding:1px 8px;white-space:pre}.r{color:#e74856}.g{color:#16c60c}', [('', r'C:\Users\giulia> dotnet build LucyAI.csproj -c Release'), ('', '  Determinazione dei progetti da ripristinare...'), ('r', 'error CS0103: Il nome "conteggio" non esiste nel contesto corrente'), ('g', 'Compilazione completata.'), ('', '    0 Avvisi, 1 Errori'), ('', 'Tempo trascorso 00:00:04.74'), ('', r'C:\Users\giulia> git commit -m "corregge il totale"')]),
 'scuro': (CSS + 'body{background:#202020;color:#9a9a9a;font-size:11px}', [('', 'Posta in arrivo (12)'), ('', 'Marta Bianchi · Preventivo per la cucina · 14:32'), ('', 'Ciao, ti mando il preventivo aggiornato con lo sconto del 10%.'), ('', 'Comune di Rimini · Avviso di pagamento · ieri'), ('', 'La scadenza è fissata al 31/01/2027, importo € 148,50.'), ('', 'Segna come già letto'), ('', 'Sposta nel cestino')]),
 'tabella': (CSS + 'body{background:#fff}span{display:inline-block;width:130px}', [('', 'Mese|Entrate|Uscite|Saldo'), ('', 'Gennaio|2.450,00|1.980,35|469,65'), ('', 'Febbraio|2.450,00|2.105,10|344,90'), ('', 'Marzo|2.610,00|1.875,80|734,20'), ('', 'Totale|7.510,00|5.961,25|1.548,75')]),
}
# Written after the first comparison, for the second one.
FRESH = {
 'accesso': (CSS + 'body{background:#fff}.p{color:#fff;background:#0067c0;display:inline-block;padding:6px 22px;margin:8px 14px}.g{color:#767676}', [('', 'Accedi al tuo account'), ('g', 'Indirizzo e-mail o numero di telefono'), ('', 'Password errata. Ti restano 2 tentativi.'), ('g', 'Hai dimenticato la password?'), ('p', 'Avanti'), ('', 'Non hai un account? Creane uno!'), ('g', 'Informativa sulla privacy'), ('g', 'Condizioni d’uso')]),
 'articolo': (CSS + 'body{background:#fff;font-family:Georgia,serif;font-size:15px}.t{font-size:26px}', [('t', 'La città che cambia più in fretta'), ('', 'Perché nei piccoli comuni si torna ad aprire botteghe,'), ('', 'e quanto c’è ancora da fare per chi resta.'), ('', 'Nel 2026 le nuove attività sono state 1.284, il 7,5% in più.'), ('', '«Non è solo nostalgia», spiega la titolare del forno.'), ('', 'Così, giù al porto, si è deciso di riaprire anche il mercato.')]),
 'fattura': (CSS + 'body{background:#fff;font-family:Arial;font-size:11px}span{display:inline-block;width:190px}', [('', 'Fattura n. 2026/0417'), ('', 'Descrizione|Quantità|Prezzo'), ('', 'Carta A4, 80 g/m²|12|€ 4,90'), ('', 'Cartuccia nera|3|€ 27,35'), ('', 'Imponibile|€ 140,85'), ('', 'IVA 22%|€ 30,99'), ('', 'IBAN IT60X0542811101000000123456')]),
 'english': (CSS + 'body{background:#1e1e1e;color:#d4d4d4;font-family:Consolas,monospace;font-size:12px}', [('', 'Your changes have been saved.'), ('', 'Update failed: not enough disk space (3.2 GB needed)'), ('', 'Restart now'), ('', 'Remind me tomorrow'), ('', 'for (int i = 0; i < rows.Length; i++)'), ('', 'Last synced 5 minutes ago')]),
}
import os
if os.environ.get('FRESH'): PAGES = FRESH
def lines(name): return [p for _, t in PAGES[name][1] for p in t.split('|')]
def page(name):
    css, rows = PAGES[name]
    return '<!doctype html><meta charset=utf-8><style>' + css + '</style>' + ''.join('<div class="%s">%s</div>' % (c, ''.join('<span>%s</span>' % html.escape(p) for p in t.split('|')) if '|' in t else html.escape(t)) for c, t in rows)
