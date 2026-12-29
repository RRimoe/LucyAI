using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace LucyAI
{
    // 1.0 background jobs: file rules, the .eml draft, CSV, where a table goes, the phrases, the job
    // queue and the MCP tools. The COM parts (Office.cs) need Outlook and Excel and are not run here.
    internal static class BackgroundTests
    {
        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            try
            {
                FileRules(check);
                Drafts(check);
                Csv(check);
                Placement(check);
                Phrases(check);
                Queue(check);
                Mcp(check);
            }
            finally { Lang.English = english; }
        }

        private static string Temp()
        {
            string root = Path.Combine(Path.GetTempPath(), "lucy-bg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return root;
        }

        private static void Touch(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "x");
        }

        private static void FileRules(Action<bool, string> check)
        {
            string root = Temp();
            try
            {
                string home = Path.Combine(root, "home");
                string docs = Path.Combine(home, "Documents");
                Directory.CreateDirectory(docs);
                string error;
                check(Places.Allowed(Path.Combine(docs, "spese.xlsx"), home, out error) == Path.Combine(docs, "spese.xlsx"), "background: file under the profile allowed");
                string macro = Places.Allowed(Path.Combine(docs, "conti.xlsm"), home, out error);
                check(macro != null && Places.Macros(macro), "background: .xlsm allowed (macros are disabled)");
                check(Places.Allowed(Path.Combine(root, "other", "a.xlsx"), home, out error) == null && error.Length > 0, "background: outside the profile refused");
                check(Places.Allowed(Path.Combine(home, "..", "a.xlsx"), home, out error) == null, "background: .. traversal refused");
                check(Places.Allowed(Path.Combine(docs, "..", "..", "x", "a.csv"), home, out error) == null, "background: deep traversal refused");
                check(Places.Allowed(Path.Combine(home, "AppData", "Roaming", "a.xlsx"), home, out error) == null, "background: AppData refused");
                check(Places.Allowed(Path.Combine(docs, "a.exe"), home, out error) == null && Places.Allowed(Path.Combine(docs, "a.docx"), home, out error) == null,
                      "background: only spreadsheets");
                check(Places.Allowed(@"\\server\share\a.xlsx", home, out error) == null && Places.Allowed("//server/share/a.xlsx", home, out error) == null, "background: network paths refused");
                check(Places.Allowed(Path.Combine(docs, "a.xlsx:hidden"), home, out error) == null, "background: alternate streams refused");
                check(Places.Allowed(Path.Combine(docs, "a*.xlsx"), home, out error) == null, "background: wildcards refused");
                check(Places.Allowed(Path.Combine("Documents", "b.csv"), home, out error) == Path.Combine(docs, "b.csv"), "background: relative path is under the profile");
                check(Places.Allowed(home + "x" + Path.DirectorySeparatorChar + "a.xlsx", home, out error) == null, "background: a sibling folder with the same prefix is outside");

                // Search by name.
                Touch(Path.Combine(docs, "spese.xlsx"));
                Touch(Path.Combine(docs, "Lavoro", "Spese 2025.xlsx"));
                Touch(Path.Combine(docs, "~$spese.xlsx"));
                Touch(Path.Combine(docs, "spese.docx"));
                Touch(Path.Combine(home, "Desktop", "Budget.csv"));
                Touch(Path.Combine(docs, "a", "b", "c", "d", "profondo.xlsx"));
                var roots = new List<string> { docs, Path.Combine(home, "Desktop"), Path.Combine(home, "Downloads"), Path.Combine(home, "Missing") };
                var found = Places.Search("spese", roots);
                check(found.Count == 1 && Path.GetFileName(found[0]) == "spese.xlsx", "background: exact name wins, lock files and other types skipped");
                found = Places.Search("spese 2025", roots);
                check(found.Count == 1 && Path.GetFileName(found[0]) == "Spese 2025.xlsx", "background: name with words");
                check(Places.Search("budget", roots).Count == 1, "background: CSV found on the desktop");
                check(Places.Search("budget xlsx", roots).Count == 0 && Places.Search("budget.csv", roots).Count == 1, "background: spoken extension filters");
                check(Places.Search("profondo", roots).Count == 0, "background: search depth is limited");
                Touch(Path.Combine(home, "Downloads", "Spese.csv"));
                found = Places.Search("spese", roots);
                check(found.Count == 2 && Places.Choices(found).Contains("Spese.csv"), "background: several matches are a question");
                check(Places.Search("", roots).Count == 0, "background: no name, no search");
                var many = Path.Combine(root, "many");
                for (int i = 0; i < 30; i++) Touch(Path.Combine(many, "f" + i.ToString("000") + ".txt"));
                check(Places.Search("f029", new List<string> { many }).Count == 0, "background: only spreadsheets are matched");

                // New files and names.
                check(Places.NewFile("budget", docs) == Path.Combine(docs, "budget.xlsx"), "background: new file in Documents");
                check(Places.NewFile("budget csv", docs) == Path.Combine(docs, "budget.csv") && Places.NewFile("conti.xlsm", docs) == Path.Combine(docs, "conti.xlsm"),
                      "background: new file keeps a spoken extension");
                check(Places.NewFile("con", docs) == null && Places.NewFile("  ", docs) == null, "background: reserved or empty names refused");
                check(Places.NewFile("a/b:c", docs) == Path.Combine(docs, "abc.xlsx"), "background: separators removed from new names");

                // Backups: newest 20 kept.
                var names = new List<string>();
                for (int i = 0; i < 25; i++) names.Add(Path.Combine(root, "2026120" + (i / 10) + "-1200" + (i % 10).ToString("00") + "-000 spese.xlsx"));
                var drop = Places.Prune(names, 20);
                check(drop.Count == 5 && drop.Contains(names[0]) && !drop.Contains(names[24]), "background: backups pruned oldest first");
                string backups = Path.Combine(root, "backups");
                string copy = Places.Backup(Path.Combine(docs, "spese.xlsx"), backups, new DateTime(2026, 12, 19, 10, 0, 0));
                check(File.Exists(copy) && Path.GetFileName(copy).EndsWith(" spese.xlsx", StringComparison.Ordinal), "background: backup copy made");
            }
            finally { try { Directory.Delete(root, true); } catch (Exception) { } }
        }

        private static string Decode(string encoded)
        {
            var text = new StringBuilder();
            foreach (System.Text.RegularExpressions.Match word in System.Text.RegularExpressions.Regex.Matches(encoded, @"=\?UTF-8\?B\?(?<b>[^?]*)\?="))
                text.Append(Encoding.UTF8.GetString(Convert.FromBase64String(word.Groups["b"].Value)));
            return text.ToString();
        }

        private static void Drafts(Action<bool, string> check)
        {
            var when = new DateTime(2026, 12, 19, 15, 30, 5);
            string eml = Eml.Build(new List<string> { "mario@example.it" }, "Ritardo di domani: è tutto ok", "Ciao Mario,\ndomani arrivo tardi.\n", when, TimeSpan.FromHours(1));
            check(eml.StartsWith("X-Unsent: 1\r\n", StringComparison.Ordinal), "eml: X-Unsent first");
            check(eml.Contains("\r\nTo: mario@example.it\r\n") && eml.Contains("\r\nMIME-Version: 1.0\r\n") &&
                  eml.Contains("\r\nContent-Type: text/plain; charset=UTF-8\r\n") && eml.Contains("\r\nDate: Sat, 19 Dec 2026 15:30:05 +0100\r\n"), "eml: RFC 5322 headers");
            bool crlf = true;
            for (int i = 0; i < eml.Length; i++)
                if (eml[i] == '\n' && (i == 0 || eml[i - 1] != '\r')) crlf = false;
            check(crlf && eml.Contains("\r\n\r\n"), "eml: CRLF everywhere, blank line before the body");
            int subjectAt = eml.IndexOf("Subject: ", StringComparison.Ordinal);
            string subject = eml.Substring(subjectAt, eml.IndexOf("\r\nDate:", StringComparison.Ordinal) - subjectAt);
            check(subject.StartsWith("Subject: =?UTF-8?B?", StringComparison.Ordinal) && Decode(subject) == "Ritardo di domani: è tutto ok", "eml: encoded-word subject");
            string body = eml.Substring(eml.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4).Replace("\r\n", "");
            check(Encoding.UTF8.GetString(Convert.FromBase64String(body)) == "Ciao Mario,\r\ndomani arrivo tardi.\r\n", "eml: base64 body with CRLF");
            check(Eml.Header("Plain subject") == "Plain subject", "eml: ASCII subject stays plain");
            string longSubject = Eml.Header(new string('è', 120) + " 😀 fine");
            bool short75 = true;
            foreach (string line in longSubject.Split(new[] { "\r\n " }, StringSplitOptions.None)) if (line.Length > 75) short75 = false;
            check(short75 && longSubject.Contains("\r\n ") && Decode(longSubject) == new string('è', 120) + " 😀 fine", "eml: long subject folded in short encoded words");
            string injected = Eml.Build(null, "Ciao\r\nBcc: spy@example.com", "x", when, TimeSpan.Zero);
            check(!injected.Contains("\r\nBcc:") && !injected.Contains("\r\nTo:") && injected.Contains("+0000"), "eml: no header injection, no To without an address");
            check(Eml.IsAddress("anna.rossi@studio-legale.it") && !Eml.IsAddress("Mario") && !Eml.IsAddress("a@b") && !Eml.IsAddress("x@y.z\r\nBcc: q@w.it"), "eml: address check");
            var list = Eml.Addresses("a@b.it; c@d.com");
            check(list != null && list.Count == 2 && Eml.Addresses("a@b.it; Mario") == null && Eml.Addresses("") == null, "eml: address lists");
            string name = Eml.FileName("Preventivo: a/b? <ok>", when);
            check(name.StartsWith("2026-12-19 1530 Preventivo", StringComparison.Ordinal) && name.EndsWith(".eml", StringComparison.Ordinal) && name.IndexOfAny(new[] { '/', '?', '<', ':' }, 16) < 0,
                  "eml: safe file name");
            check(Eml.FileName("", when) == "2026-12-19 1530 Bozza.eml", "eml: empty subject");
            string folder = Path.Combine(Temp(), "Bozze");
            try
            {
                string first = Eml.Save(null, "Test", "x", when, folder), second = Eml.Save(null, "Test", "y", when, folder);
                check(first != second && File.Exists(second) && File.ReadAllBytes(first)[0] == (byte)'X', "eml: saved without BOM, never overwritten");
            }
            finally { try { Directory.Delete(Path.GetDirectoryName(folder), true); } catch (Exception) { } }

            // The compose contract, and the plain draft without a model.
            string s, b;
            check(Requests.ParseEmail("{\"kind\":\"email\",\"subject\":\"Ritardo\",\"body\":\"Ciao\",\"to\":\"Mario\"}", out s, out b) && s == "Ritardo" && b == "Ciao", "compose: email reply");
            check(!Requests.ParseEmail(null, out s, out b) && !Requests.ParseEmail("{\"kind\":\"table\"}", out s, out b) && !Requests.ParseEmail("{\"kind\":\"email\",\"subject\":\"\",\"body\":\"x\"}", out s, out b),
                  "compose: missing or wrong reply falls back");
            var table = Requests.ParseTable("{\"kind\":\"table\",\"columns\":[\"Data\",\"Importo\"],\"rows\":[[\"1/12\",12.5],[\"2/12\",3]]}");
            check(table != null && table.Count == 3 && (string)table[0][1] == "Importo" && (double)table[1][1] == 12.5, "compose: table reply with header");
            check(Requests.ParseTable("{\"kind\":\"table\",\"rows\":[[{\"x\":1}]]}") == null && Requests.ParseTable("nope") == null, "compose: bad table refused");
            var request = Requests.Mail("Scrivi una mail a Mario per dirgli che domani arrivo tardi.");
            string json = Requests.EmailJson(request, "it");
            var parsed = MiniJson.Parse(json) as Dictionary<string, object>;
            check(parsed != null && (string)parsed["kind"] == "email" && (string)parsed["to"] == "Mario" && ((string)parsed["instructions"]).Contains("arrivo tardi"), "compose: email request");
            Requests.Fallback(request, out s, out b);
            check(b.StartsWith("Ciao Mario,\r\n\r\nDomani arrivo tardi.", StringComparison.Ordinal) && s == "Domani arrivo tardi", "compose: plain draft from the user's words");
            foreach (var pair in new[] { new[] { "scrivi una bozza di email, che dice che la settimana prossima abbiamo 3 colloqui da fare", "La settimana prossima abbiamo 3 colloqui da fare." },
                new[] { "scrivi una mail ad Anna in cui spiego che il corso slitta", "Il corso slitta." }, new[] { "write an email to Tom that says that the office is closed", "The office is closed." },
                new[] { "scrivi una mail in cui diciamo che per la settimana prossima abbiamo 3 colloqui", "Per la settimana prossima abbiamo 3 colloqui." },
                new[] { "scrivi una mail a Mario per dirgli che dice la verità", "Dice la verità." } })
            {
                Requests.Fallback(Requests.Mail(pair[0]), out s, out b);
                check(b.Contains("\r\n\r\n" + pair[1] + "\r\n"), "compose: the message, not its description: " + pair[1]);
            }
            string app, rest;
            check(Requests.Led("apri outlook e scrivi una mail in cui diciamo che abiamo 3 colloqui", out app, out rest) && app == "outlook" && rest == "scrivi una mail in cui diciamo che abiamo 3 colloqui", "mail: the app and the request");
            check(!Requests.Led("apri Excel e crea una tabella con le spese", out app, out rest) && !Requests.Led("scrivi una mail a Mario per dirgli che arrivo", out app, out rest), "mail: other requests stay as they are");
            check(Requests.IsMailApp("outlook", new[] { "Outlook (classic)" }) && Requests.IsMailApp("la posta", new string[0]) && !Requests.IsMailApp("gmail", new[] { "Outlook" }) && !Requests.IsMailApp("excel", new[] { "Outlook" }), "mail: which app opens drafts");
            check(Requests.Mail("scrivi una mail in inglese a John per dirgli che la consegna slitta").To == "John", "mail: a language is not the recipient");
            Func<string, ComposeRequest> compose = words => ComposeRequest.Read(Requests.EmailJson(new MailRequest { Raw = words }, "it"));
            check(compose("scrivi una mail per dire che arrivo domani, sono Elena").Sender == "Elena" && compose("scrivi una mail per dire che sono stanca").Sender == "", "mail: signed only with the user's name");
            check(compose("scrivi una mail in inglese a John").Language == "English" && compose("scrivi una mail per dire che il corso in inglese slitta").Language == "Italian" && compose("scrivi una mail a Eva, in tedesco").Language == "German", "mail: the language asked for");
            var sheet = Requests.Sheet("Crea un file excel budget con colonne Data, Voce e Importo");
            parsed = MiniJson.Parse(Requests.TableJson(sheet, "it")) as Dictionary<string, object>;
            check(parsed != null && (string)parsed["kind"] == "table" && ((List<object>)parsed["columns"]).Count == 3, "compose: table request with columns");
        }

        private static void Csv(Action<bool, string> check)
        {
            var italian = new CultureInfo("it-IT");
            var american = new CultureInfo("en-US");
            var rows = new List<List<object>> {
                new List<object> { "Voce", "Importo", "Nota" },
                new List<object> { "Pane; latte", 12.5, "detto \"ok\"" },
                new List<object> { "=HYPERLINK(\"x\")", -5.0, null },
                new List<object> { "-riga", true, "a\nb" }
            };
            check(Sheets.Separator(italian) == ';' && Sheets.Separator(american) == ',', "csv: separator by region");
            string it = Sheets.CsvText(rows, ';', italian);
            check(it.StartsWith("Voce;Importo;Nota\r\n\"Pane; latte\";12,5;\"detto \"\"ok\"\"\"\r\n", StringComparison.Ordinal), "csv: Italian numbers and quoting");
            check(it.Contains("\r\n'=HYPERLINK(\"\"x\"\")") || it.Contains("\r\n\"'=HYPERLINK(\"\"x\"\")\""), "csv: formulas become text");
            check(it.Contains(";-5;") && it.Contains("'-riga;TRUE;\"a\nb\"\r\n"), "csv: negative numbers stay numbers, risky text is marked");
            string en = Sheets.CsvText(rows, ',', american);
            check(en.Contains("Pane; latte,12.5,") && en.EndsWith("\r\n", StringComparison.Ordinal), "csv: English numbers");
            check(Sheets.DetectSeparator("a;b;c\r\n1,5;2;3", ',') == ';' && Sheets.DetectSeparator("a,b\n", ';') == ',' && Sheets.DetectSeparator("solo", ';') == ';' &&
                  Sheets.DetectSeparator("\"a;b\",c,d", ';') == ',', "csv: separator of an existing file");
            check(Sheets.CsvAppend("a;b", rows.GetRange(0, 1), ';', italian) == "\r\nVoce;Importo;Nota\r\n" && Sheets.CsvAppend("a;b\r\n", rows.GetRange(0, 1), ';', italian) == "Voce;Importo;Nota\r\n",
                  "csv: append after the last line");
            var back = Sheets.ReadCsv("\uFEFF" + it, ';', 1000);
            check(back.Count == 4 && (string)back[1][0] == "Pane; latte" && (string)back[1][2] == "detto \"ok\"" && (string)back[3][2] == "a\nb" && (string)back[2][2] == "", "csv: read back");
            check(Sheets.ReadCsv("a,b\r\nc,d\r\ne,f\r\n", ',', 4).Count == 2, "csv: reading stops at the cell limit");
            var slice = Sheets.Slice(back, 2, 2, 3, 4);
            check(slice.Count == 2 && slice[0].Count == 3 && slice[0][2] == null && (string)slice[0][0] == "12,5", "csv: range slice");
        }

        private static void Placement(Action<bool, string> check)
        {
            check(Sheets.Column(1) == "A" && Sheets.Column(26) == "Z" && Sheets.Column(27) == "AA" && Sheets.Column(702) == "ZZ" && Sheets.Column(703) == "AAA" &&
                  Sheets.Column(16384) == "XFD", "sheet: column letters");
            int row, col;
            check(Sheets.ParseCell("B3", out row, out col) && row == 3 && col == 2, "sheet: cell");
            check(Sheets.ParseCell("$c$10", out row, out col) && row == 10 && col == 3, "sheet: absolute lower-case cell");
            check(!Sheets.ParseCell("XFE1", out row, out col) && !Sheets.ParseCell("A0", out row, out col) && !Sheets.ParseCell("A1048577", out row, out col) &&
                  !Sheets.ParseCell("Foglio1!A1", out row, out col) && !Sheets.ParseCell("", out row, out col), "sheet: cells outside Excel refused");
            int top, left, bottom, right;
            check(Sheets.ParseRange("C10:A1", out top, out left, out bottom, out right) && top == 1 && left == 1 && bottom == 10 && right == 3, "sheet: range put in order");
            check(Sheets.ParseRange("D4", out top, out left, out bottom, out right) && top == 4 && bottom == 4 && !Sheets.ParseRange("A1:B2:C3", out top, out left, out bottom, out right),
                  "sheet: one-cell range, three parts refused");
            check(Sheets.Address(1, 1, 1, 1) == "A1" && Sheets.Address(3, 2, 4, 3) == "B3:D6", "sheet: address");
            check(Sheets.NextRow(1, 1, true, true) == 1, "sheet: empty sheet starts at row 1");
            check(Sheets.NextRow(1, 10, false, false) == 11 && Sheets.NextRow(1, 10, false, true) == 12, "sheet: under the data (a gap before a table)");
            check(Sheets.NextRow(3, 5, false, false) == 8, "sheet: used area not starting at row 1");
            check(Sheets.Fits(1048576, 1, 1, 1) && !Sheets.Fits(1048576, 1, 2, 1) && !Sheets.Fits(1, 16384, 1, 2), "sheet: block must fit");
            check(Sheets.ClipRows(5000, 3, 2000) == 666 && Sheets.ClipRows(10, 3, 2000) == 10 && Sheets.ClipRows(10, 5000, 2000) == 1, "sheet: read limit");
            int width;
            var grid = Sheets.Grid(new List<List<object>> { new List<object> { "a" }, new List<object> { 1.0, "=1+1", "+39 333" } }, out width);
            check(width == 3 && grid.GetLength(0) == 2 && grid[0, 2] == null && (string)grid[1, 1] == "'=1+1" && (string)grid[1, 2] == "'+39 333" && (double)grid[1, 0] == 1.0,
                  "sheet: grid padded, formulas made text");
            check(Sheets.Cell("+5") as string == "+5" && Sheets.Cell("@x") as string == "'@x" && (double)Sheets.Cell(3) == 3.0, "sheet: cell values");
            check(JobRunner.Backoff(0) == 250 && JobRunner.Backoff(2) == 1000 && JobRunner.Backoff(20) == 4000, "background: retry backoff");
        }

        private static string Kind(string text)
        {
            var intent = Intent.Parse(text);
            return intent.Kind;
        }

        private static void Phrases(Action<bool, string> check)
        {
            foreach (string text in new[] {
                "Scrivi una mail a Mario per dirgli che domani arrivo tardi",
                "Lucy, prepara una bozza di email per il commercialista con le spese di dicembre",
                "scrivimi una email ad Anna dicendo che la riunione è spostata",
                "metti in bozza una mail a Luca per ringraziarlo",
                "Write an email to John to tell him I'm late",
                "draft an email to the team about the new schedule",
                "puoi scrivere una mail a mario.rossi@example.it per confermare?" })
                check(Kind(text) == "draft", "phrase: draft · " + text);
            foreach (string text in new[] {
                "Nel file spese aggiungi una tabella con le spese di dicembre",
                "crea un file excel budget con colonne data, voce, importo",
                "In the spreadsheet budget add a table of monthly costs",
                "aggiungi una tabella con i turni nel file turni",
                "crea un nuovo foglio excel chiamato inventario",
                "create a new spreadsheet called sales with columns region and total" })
                check(Kind(text) == "sheet", "phrase: sheet · " + text);
            check(Kind("Cosa stai facendo?") == "jobs" && Kind("A che punto sei?") == "jobs" && Kind("what are you working on") == "jobs", "phrase: job status");
            check(Kind("Annulla il lavoro in background") == "cancel-jobs" && Kind("cancel the background job") == "cancel-jobs", "phrase: cancel jobs");
            // No clash with typing, opening, procedures, reminders and the plain "annulla".
            var typed = Intent.Parse("scrivi Ciao Mario");
            check(typed.Kind == "type" && typed.Argument == "Ciao Mario", "phrase: «scrivi Ciao» still types");
            check(Kind("scrivi: una mail a Mario") == "type" && Kind("scrivi «una mail»") == "type", "phrase: colon or quotes still type");
            check(Kind("scrivi mail") == "type", "phrase: no article, still dictation");
            check(Kind("apri il file spese") != "sheet" && Kind("apri Excel") == "open" && Kind("apri Excel e crea una tabella con 3 colonne: nomi, cose, città") == "open",
                  "phrase: opening is not a background job");
            check(Kind("Esegui la procedura report mensile") == "run-procedure", "phrase: procedures unchanged");
            check(Kind("ricordami alle 15 di scrivere una mail a Mario") == "schedule", "phrase: reminders unchanged");
            check(Kind("annulla") == "cancel" && Kind("basta") == "stop", "phrase: annulla and basta unchanged");
            check(Kind("rispondi a Mario") != "draft", "phrase: replying is not drafted");
            check(Kind("dov'è il pulsante Invia?") == "guide", "phrase: guide unchanged");

            var mail = Requests.Mail("Scrivi una mail a Mario Rossi per dirgli che domani arrivo tardi.");
            check(mail.To == "Mario Rossi" && mail.What == "dirgli che domani arrivo tardi", "mail: recipient and message as written");
            mail = Requests.Mail("scrivi una mail per dire che il server è giù");
            check(mail.To == "" && mail.What.StartsWith("dire che il server", StringComparison.Ordinal), "mail: «per dire» is the message, not a recipient");
            mail = Requests.Mail("puoi scrivere una mail a mario.rossi@example.it per confermare l'appuntamento?");
            check(mail.To == "mario.rossi@example.it", "mail: typed address kept");
            mail = Requests.Mail("Write an email to John Smith to tell him the meeting moved to Friday");
            check(mail.To == "John Smith" && mail.What == "tell him the meeting moved to Friday", "mail: English recipient and message");
            mail = Requests.Mail("prepara una bozza di email per il commercialista con le spese di dicembre");
            check(mail.To == "commercialista" && mail.What == "le spese di dicembre", "mail: article dropped from the recipient");

            var sheet = Requests.Sheet("Nel file spese aggiungi una tabella con le spese di dicembre");
            check(sheet.File == "spese" && !sheet.New && sheet.What.StartsWith("una tabella", StringComparison.Ordinal), "sheet: file and request");
            sheet = Requests.Sheet("crea un file excel budget con colonne data, voce e importo");
            check(sheet.New && sheet.File == "budget" && String.Join("|", sheet.Columns.ToArray()) == "data|voce|importo", "sheet: new file with columns");
            sheet = Requests.Sheet("nel file spese.csv aggiungi una riga con colonne Data; Importo");
            check(sheet.File == "spese.csv" && sheet.Columns.Count == 2, "sheet: typed extension kept");
            sheet = Requests.Sheet("In the spreadsheet budget 2025 add a table with columns Month, Cost and Notes");
            check(sheet.File == "budget 2025" && sheet.Columns.Count == 3 && sheet.Columns[2] == "Notes", "sheet: English");
        }

        private static void Queue(Action<bool, string> check)
        {
            var finished = new List<Job>();
            var ended = new ManualResetEvent(false);
            using (var runner = new JobRunner(delegate(Action action) { lock (finished) action(); }))
            {
                var started = new ManualResetEvent(false);
                Action<Job> note = delegate(Job job) { finished.Add(job); if (finished.Count >= 6) ended.Set(); };
                var first = new Job("sheet", "lungo") { Finished = note };
                first.Work = delegate(Job self) {
                    started.Set();
                    while (self.Sleep(20)) { }
                    self.Check();
                    return "mai";
                };
                check(runner.Enqueue(first), "queue: first job accepted");
                started.WaitOne(5000);
                check(first.State == JobState.Running, "queue: runs on its own thread");
                int accepted = 0;
                for (int i = 0; i < 7; i++)
                    if (runner.Enqueue(new Job("email", "bozza " + i) { Work = delegate { return "ok"; }, Finished = note })) accepted++;
                check(accepted == JobRunner.MaxQueued && runner.Active().Count == JobRunner.MaxQueued + 1, "queue: at most 5 waiting");
                check(runner.Active()[0] == first && runner.Busy, "queue: running job listed first");
                check(runner.Cancel() == JobRunner.MaxQueued + 1, "queue: cancel drops the running and waiting jobs");
                check(ended.WaitOne(5000) && first.State == JobState.Cancelled, "queue: running job stops cooperatively");
                lock (finished) check(finished.TrueForAll(delegate(Job job) { return job.State == JobState.Cancelled; }), "queue: every job reports its end");
                for (int i = 0; i < 50 && runner.Busy; i++) Thread.Sleep(20);
                check(!runner.Busy && runner.Active().Count == 0, "queue: empty after cancel");

                var done = new ManualResetEvent(false);
                Job ok = new Job("email", "ok") { Work = delegate(Job self) { return Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? "sta" : "mta"; } };
                Job failed = new Job("sheet", "ko") { Work = delegate(Job self) { throw new JobFailure("Il file è aperto."); } };
                Job broken = new Job("sheet", "rotto") { Work = delegate(Job self) { throw new InvalidOperationException(); }, Finished = delegate { done.Set(); } };
                runner.Enqueue(ok);
                runner.Enqueue(failed);
                runner.Enqueue(broken);
                check(done.WaitOne(5000), "queue: jobs run in order after a cancel");
                check(ok.State == JobState.Done && ok.Result == "sta", "queue: jobs run on an STA thread (COM)");
                check(failed.State == JobState.Failed && failed.Result == "Il file è aperto.", "queue: a failure keeps its sentence");
                check(broken.State == JobState.Failed && broken.Result.Contains("InvalidOperationException"), "queue: an unexpected error fails the job");
                check(runner.Recent().Count == JobRunner.MaxHistory && runner.Find(ok.Id) == ok, "queue: recent jobs remembered");

                var gate = new ManualResetEvent(false);
                var hold = new Job("sheet", "attesa") { Work = delegate(Job self) { gate.WaitOne(5000); return "x"; } };
                var waiting = new Job("email", "dopo") { Work = delegate { return "y"; } };
                runner.Enqueue(hold);
                runner.Enqueue(waiting);
                check(runner.Cancel(waiting.Id) && waiting.State == JobState.Cancelled && !runner.Cancel(12345), "queue: cancel one waiting job by id");
                gate.Set();
            }
        }

        private static Dictionary<string, object> Answer(string line, Bridge.Caller call)
        {
            return MiniJson.Parse(Bridge.Handle(line, call)) as Dictionary<string, object>;
        }

        private static string Call(string tool, string arguments)
        {
            return "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + arguments + "}}";
        }

        private static void Mcp(Action<bool, string> check)
        {
            string seen = null;
            Bridge.Caller fake = delegate(string tool, IDictionary<string, object> args) {
                seen = tool;
                return MiniJson.Map("ok", true, "text", "done");
            };
            var list = Answer("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", fake);
            var tools = (List<object>)((Dictionary<string, object>)list["result"])["tools"];
            var names = new List<string>();
            foreach (Dictionary<string, object> tool in tools) names.Add((string)tool["name"]);
            check(String.Join(",", names.ToArray()).StartsWith("lucy_status,read_window,highlight_control,press_control,window_action,open_app,switch_window,say,list_procedures,run_procedure," +
                  "draft_email,excel_read,excel_write,background_status", StringComparison.Ordinal), "mcp: background tools after the first ten"); // 1.2 files: more tools follow
            var write = (Dictionary<string, object>)tools[12];
            var schema = (Dictionary<string, object>)write["inputSchema"];
            var required = (List<object>)schema["required"];
            check(required.Count == 2 && required.Contains("file") && required.Contains("rows") && !(bool)schema["additionalProperties"], "mcp: excel_write schema");
            var draft = (Dictionary<string, object>)((Dictionary<string, object>)tools[10])["inputSchema"];
            check(((List<object>)draft["required"]).Count == 2 && !((List<object>)draft["required"]).Contains("to"), "mcp: draft_email needs subject and body");
            check((bool)((Dictionary<string, object>)((Dictionary<string, object>)tools[11])["annotations"])["readOnlyHint"], "mcp: excel_read is read-only");

            Func<string, string, bool> refused = delegate(string tool, string arguments) {
                seen = null;
                var answer = Answer(Call(tool, arguments), fake);
                var result = answer["result"] as Dictionary<string, object>;
                return result != null && (bool)result["isError"] && seen == null;
            };
            Func<string, string, bool> passed = delegate(string tool, string arguments) {
                seen = null;
                var answer = Answer(Call(tool, arguments), fake);
                var result = answer["result"] as Dictionary<string, object>;
                return result != null && !(bool)result["isError"] && seen == tool;
            };
            check(passed("draft_email", "{\"to\":\"mario@example.it\",\"subject\":\"Ciao\",\"body\":\"Testo\"}"), "mcp: draft_email forwarded");
            check(refused("draft_email", "{\"subject\":\"Ciao\"}") && refused("draft_email", "{\"subject\":\" \",\"body\":\"x\"}") &&
                  refused("draft_email", "{\"subject\":\"a\",\"body\":\"b\",\"cc\":\"x@y.it\"}") && refused("draft_email", "{\"subject\":3,\"body\":\"b\"}"),
                  "mcp: draft_email arguments checked");
            check(refused("draft_email", "{\"subject\":\"" + new string('a', 300) + "\",\"body\":\"b\"}"), "mcp: subject length limit");
            check(passed("excel_read", "{\"file\":\"spese\",\"range\":\"A1:D20\"}") && passed("excel_read", "{\"file\":\"spese\"}"), "mcp: excel_read forwarded");
            check(refused("excel_read", "{\"file\":\"spese\",\"range\":\"A1:Z100\"}") && refused("excel_read", "{\"file\":\"spese\",\"range\":\"Foglio!A1\"}") &&
                  refused("excel_read", "{}") && refused("excel_read", "{\"file\":\"spese\",\"sheet\":\"a/b\"}"), "mcp: excel_read limits");
            check(passed("excel_write", "{\"file\":\"spese\",\"rows\":[[\"Voce\",\"Importo\"],[\"Pane\",2.5],[null,true]],\"as_table\":true,\"cell\":\"B2\",\"sheet\":\"Dicembre\"}"),
                  "mcp: excel_write forwarded");
            var tooMany = new StringBuilder("[");
            for (int i = 0; i < 201; i++) tooMany.Append(i == 0 ? "" : ",").Append("[1]");
            tooMany.Append("]");
            check(refused("excel_write", "{\"file\":\"spese\",\"rows\":" + tooMany + "}"), "mcp: at most 200 rows");
            check(refused("excel_write", "{\"file\":\"spese\",\"rows\":[[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21]]}"), "mcp: at most 20 columns");
            check(refused("excel_write", "{\"file\":\"spese\",\"rows\":[]}") && refused("excel_write", "{\"file\":\"spese\",\"rows\":[1,2]}") &&
                  refused("excel_write", "{\"file\":\"spese\",\"rows\":[[{\"a\":1}]]}") && refused("excel_write", "{\"file\":\"spese\",\"rows\":[[1]],\"cell\":\"ZZZZ1\"}") &&
                  refused("excel_write", "{\"file\":\"spese\",\"rows\":[[1]],\"as_table\":\"yes\"}") && refused("excel_write", "{\"rows\":[[1]]}") &&
                  refused("excel_write", "{\"file\":\"spese\",\"rows\":[[1],[2]],\"cell\":\"A1048576\"}"), "mcp: excel_write arguments checked");
            check(passed("background_status", "{}") && refused("background_status", "{\"all\":true}"), "mcp: background_status");
            check(passed("lucy_status", "{\"anything\":1}"), "mcp: older tools unchanged");
        }
    }
}
