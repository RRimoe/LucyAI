using System;
using System.Collections.Generic;
using System.IO;

namespace LucyAI
{
    // 1.1 why: the reason fields of actions.log, the questions and the factual answers.
    internal static class WhyTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 19, 10, 45, 0, DateTimeKind.Utc);

        private static string Base(int minutesAgo, string mode, string verb, string app, string name, string outcome)
        {
            return Now.AddMinutes(-minutesAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) +
                "\t" + mode + "\t" + verb + "\t" + app + "\t" + name + "\t" + outcome;
        }

        private static string Ask(string question, IList<LoggedAction> log)
        {
            return Why.Answer(Intent.Parse(question), log, Now, TimeZoneInfo.Utc);
        }

        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            try { Body(check); }
            finally { Lang.English = english; Why.Forget(); }
        }

        private static void Body(Action<bool, string> check)
        {
            // --- the line format ---------------------------------------------------------------------
            var voice = new Reason { Origin = "voice", Request = "click", Confirm = "none" };
            string fields = Why.Fields(voice);
            check(fields == "\tr1\tvoice\tclick\t\t\t\t\tnone", "why: fields " + fields);
            check(Why.Fields(null) == "", "why: no reason, no fields (1.0 line unchanged)");
            string line = Base(3, "act", "invoke", "notepad", "button Salva", "done") + fields;
            check(line.Split('\t').Length == 14, "why: six old fields plus eight");
            var parsed = Why.Parse(line);
            check(parsed != null && parsed.Verb == "invoke" && parsed.Role == "button" && parsed.Name == "Salva" && parsed.App == "notepad" &&
                  parsed.Outcome == "done" && parsed.Why != null && parsed.Why.Origin == "voice" && parsed.Why.Request == "click" &&
                  parsed.Why.Confirm == "none" && parsed.Why.Step == 0 && !parsed.Why.Handed && !parsed.Why.Lucy, "why: parse a 1.1 line");
            var step = new Reason { Origin = "chat", Request = "task", Step = 3, Total = 7, Lucy = true, Handed = true, Confirm = "yes" };
            var back = Why.Parse(Base(1, "act", "keys", "EXCEL", "enter", "done") + Why.Fields(step)).Why;
            check(back.Step == 3 && back.Total == 7 && back.Lucy && back.Handed && back.Confirm == "yes" && back.Origin == "chat", "why: step fields round trip");
            back = Why.Parse(Base(1, "act", "invoke", "x", "button OK", "done") + Why.Fields(new Reason { Origin = "voice", Request = "task", Step = 4 })).Why;
            check(back.Step == 4 && back.Total == 0, "why: a step of a model-led task has no total");
            var old = Why.Parse("2026-12-18T09:30:05Z\tact\tinvoke\tchrome\tbutton Invia ora\tdone");
            check(old != null && old.Why == null && old.Role == "button" && old.Name == "Invia ora", "why: old six-field line still parses");
            var oldBackground = Why.Parse("2026-12-18T09:30:05Z\tguide\tbackground\temail\tbozza.eml\tdone");
            check(oldBackground != null && oldBackground.Verb == "background" && oldBackground.Why == null, "why: old background line");
            check(Why.Parse("") == null && Why.Parse("garbage") == null && Why.Parse("x\ty\tz\tw\tv\tu") == null, "why: junk lines are skipped");
            check(Why.Parse(Base(1, "act", "open", "explorer", "Word", "done")).Role == "", "why: no role without a control");
            check(Why.Parse("2026-12-18T09:30:05Z\tact\tinvoke\tx\tbutton A\tdone\tr9\tvoice\tclick\t\t\t\t\tnone").Why == null, "why: unknown marker is not read");
#if !WHY_SCRATCH
            var logged = Why.Parse(Actions.LogLine(Now.AddMinutes(-3), Mode.Act, Verb.Invoke, "notepad", "button", "Salva", "done") + fields);
            check(logged != null && logged.Line == line, "why: Actions.LogLine plus Why.Fields is the 1.1 line");
#endif

            // --- privacy: typed text, goals and sentences never reach the reason fields -------------------
            string[] secrets = { "password123", "Caro Mario, ti scrivo per", "IBAN IT60X0542811101000000123456", "=SOMMA(A1:A9)",
                                 "mario.rossi@example.com", "segreto\tcon\ttab", "riga1\nriga2", "«citazione»", "1234 5678 9012 3456" };
            bool clean = true;
            foreach (string secret in secrets)
            {
                var reasons = new List<Reason> {
                    Why.Ask("voice", new Intent("type", secret)),
                    Why.Ask("chat", new Intent("click", secret)),
                    Why.Ask("chat", new Intent("open", "excel e scrivi " + secret)),
                    Why.Ask("voice", new Intent("unknown", secret)),
                    Why.Ask("voice", new Intent("draft", "scrivi una mail a Mario: " + secret)),
                    Why.Ask("voice", new Intent("keys", secret)),
                    Why.Ask("mcp", new Intent(secret, "")),
                    new Reason { Origin = secret, Request = "task", Target = secret, Confirm = secret },
                    new Reason { Origin = "voice", Request = secret, Target = secret }
                };
                foreach (var reason in reasons)
                {
                    string written = Why.Fields(reason);
                    foreach (string piece in secret.Split(' ', '\t', '\n'))
                        if (piece.Length >= 4 && written.IndexOf(piece, StringComparison.OrdinalIgnoreCase) >= 0) { clean = false; Console.WriteLine("LEAK " + written); }
                    if (written.Split('\t').Length != 9 || written.IndexOf('\n') >= 0) clean = false;
                }
            }
            check(clean, "why: typed text, goals, mails and sentences never reach the reason fields");
            check(Why.Fields(Why.Ask("voice", new Intent("keys", "ctrl+s"))).Contains("\tkeys\tctrl+s\t"), "why: an allowlisted key is kept");
            check(Why.Fields(Why.Ask("voice", new Intent("run-procedure", "posta del mattino"))).Contains("\trun-procedure\tposta del mattino\t"), "why: a procedure name is kept");
            check(Why.Fields(Why.Ask("voice", new Intent("do", "close"))).Contains("\tdo-close\t\t"), "why: window command kind");
            check(Why.Fields(Why.Ask("mcp", new Intent("press_control", ""))).Contains("\tmcp\tpress_control\t"), "why: MCP tool kind");

            // --- the questions ---------------------------------------------------------------------------
            Func<string, string> parse = delegate(string text) { var i = Intent.Parse(text); return i.Kind + "|" + i.Argument; };
            check(parse("Perché hai fatto così?") == "why|any:", "why: perché hai fatto così " + parse("Perché hai fatto così?"));
            check(parse("Perché hai cliccato Salva?") == "why|press:salva", "why: perché hai cliccato Salva");
            check(parse("Perché hai premuto invio?") == "why|press:invio", "why: perché hai premuto invio");
            check(parse("perche l'hai fatto") == "why|any:", "why: perché l'hai fatto");
            check(parse("Come mai hai aperto Excel?") == "why|open:excel", "why: come mai hai aperto Excel");
            check(parse("Perché sei passata a Word?") == "why|switch:word", "why: perché sei passata a Word");
            check(parse("Cosa hai fatto?") == "did|any:", "why: cosa hai fatto");
            check(parse("Cos'hai fatto?") == "did|any:", "why: cos'hai fatto");
            check(parse("Cosa hai fatto prima?") == "did|before:", "why: cosa hai fatto prima");
            check(parse("Chi ti ha detto di farlo?") == "why|any:", "why: chi ti ha detto di farlo");
            check(parse("Chi te l'ha chiesto?") == "why|any:", "why: chi te l'ha chiesto");
            check(parse("Why did you do that?") == "why|any:", "why: why did you do that");
            check(parse("Why did you click Save?") == "why|press:save", "why: why did you click Save");
            check(parse("Why did you press enter?") == "why|press:enter", "why: why did you press enter");
            check(parse("What did you just do?") == "did|any:", "why: what did you just do");
            check(parse("What did you do before that?") == "did|before:", "why: what did you do before that");
            check(parse("Who asked you to do that?") == "why|any:", "why: who asked you to do that");
            check(parse("Lucy, perché hai chiuso la finestra?") == "why|close:", "why: with the wake word");
            check(parse("Perché hai aperto la finestra di Word?") == "why|open:word", "why: generic nouns are not names");
            check(Intent.Parse("Perché sei triste?").Kind != "why", "why: not every perché is about an action");
            check(Intent.Parse("Cosa ho fatto negli ultimi 10 minuti?").Kind == "recap", "why: the user's own recap is unchanged");
            check(Intent.Parse("Clicca Salva").Kind == "click" && Intent.Parse("premi invio").Kind == "keys", "why: commands unchanged");

            // --- answers ---------------------------------------------------------------------------------
            Lang.English = false;
            check(Ask("perché hai fatto così?", new List<LoggedAction>()) == "Il registro delle azioni è vuoto: non ho ancora fatto niente al tuo posto.", "why: empty log");
            var log = Why.Merge(new[] {
                Base(30, "act", "open", "explorer", "Blocco note", "done") + Why.Fields(new Reason { Origin = "chat", Request = "open", Confirm = "none" }),
                Base(20, "act", "keys", "notepad", "enter", "done") + Why.Fields(new Reason { Origin = "voice", Request = "keys", Target = "enter", Confirm = "none" }),
                Base(10, "act", "invoke", "EXCEL", "button Inserisci", "done") + Why.Fields(new Reason { Origin = "voice", Request = "task", Step = 3, Total = 7, Handed = true, Confirm = "none" }),
                Base(5, "act", "invoke", "notepad", "button Salva", "done") + Why.Fields(new Reason { Origin = "voice", Request = "click", Confirm = "none" })
            }, null);
            string answer = Ask("Perché hai cliccato Salva?", log);
            check(answer == "Ho premuto «Salva» in notepad alle 10:40 perché me l’hai chiesto a voce con il comando «clicca Salva», in modalità Agisci, senza bisogno di conferma.",
                  "why: voice click " + answer);
            check(Ask("Perché hai fatto così?", log) == answer, "why: default is the last action");
            answer = Ask("Perché hai premuto invio?", log);
            check(answer.StartsWith("Ho premuto Invio in notepad alle 10:25 perché me l’hai chiesto a voce con il comando «premi Invio»", StringComparison.Ordinal), "why: key by name " + answer);
            answer = Ask("Perché hai cliccato Inserisci?", log);
            check(answer == "Ho premuto «Inserisci» in EXCEL alle 10:35 perché me l’hai chiesto a voce, in modalità Agisci, senza bisogno di conferma. " +
                            "Era il passo 3 di 7 del compito che mi avevi affidato con «fallo tu».", "why: task step " + answer);
            answer = Ask("Perché hai aperto Blocco note?", log);
            check(answer.Contains("perché me l’hai chiesto per scritto nella chat con il comando «apri Blocco note»"), "why: chat open " + answer);
            check(Ask("Perché hai premuto excel?", log).Contains("«Inserisci» in EXCEL"), "why: matched by app name");
            check(Ask("perche hai cliccato sálva", log).Contains("«Salva»"), "why: accents and case ignored");
            check(Ask("Perché hai cliccato Stampa?", log) == "Non trovo quell’azione nel registro delle ultime ore.", "why: nothing matches");
            check(Ask("Perché hai chiuso la finestra?", log) == "Non trovo quell’azione nel registro delle ultime ore.", "why: no such verb");
            answer = Ask("Cosa hai fatto prima?", log);
            check(answer == "Ho premuto «Salva» in notepad alle 10:40; prima ho premuto «Inserisci» in EXCEL alle 10:35; prima ho premuto Invio in notepad alle 10:25.", "why: before " + answer);

            var others = Why.Merge(new[] {
                Base(50, "act", "invoke", "outlook", "button Invia", "done") + Why.Fields(new Reason { Origin = "mcp", Request = "press_control", Confirm = "yes" }),
                Base(40, "act", "invoke", "outlook", "button Archivia", "done") + Why.Fields(new Reason { Origin = "task", Request = "procedure", Target = "posta", Step = 2, Total = 4, Confirm = "none" }),
                Base(35, "act", "type", "notepad", "edit Nome (12 chars)", "done") + Why.Fields(new Reason { Origin = "voice", Request = "type", Handed = true, Confirm = "none" }),
                Base(33, "act", "invoke", "EXCEL", "button Tabella", "done") + Why.Fields(new Reason { Origin = "chat", Request = "unknown", Lucy = true, Confirm = "none" }),
                Base(32, "act", "close", "notepad", "", "declined") + Why.Fields(new Reason { Origin = "voice", Request = "do-close" }),
                Base(31, "act", "invoke", "chrome", "button Avanti", "aborted:input") + Why.Fields(new Reason { Origin = "voice", Request = "click", Confirm = "none" }),
                Base(15, "act", "invoke", "chrome", "button Elimina", "done"),
                Base(2, "act", "background", "sheet", "vendite.xlsx 12 cells", "done") + Why.Fields(new Reason { Origin = "voice", Request = "sheet" })
            }, null);
            answer = Ask("Perché hai cliccato Invia?", others);
            check(answer == "Ho premuto «Invia» in outlook alle 09:55 perché me l’ha chiesto un assistente esterno via MCP (strumento press_control), in modalità Agisci, dopo che mi hai confermato con «sì».",
                  "why: MCP " + answer);
            answer = Ask("Perché hai cliccato Archivia?", others);
            check(answer == "Ho premuto «Archivia» in outlook alle 10:05 perché era un compito programmato e, quando te l’ho chiesto, mi hai detto sì, in modalità Agisci, senza bisogno di conferma. " +
                            "Era il passo 2 di 4 della procedura «posta».", "why: scheduled procedure " + answer);
            answer = Ask("Perché hai scritto nel campo nome?", others);
            check(answer.StartsWith("Ho scritto 12 caratteri nel campo «Nome» in notepad alle 10:10 perché me l’hai chiesto a voce con il comando «scrivi»", StringComparison.Ordinal) &&
                  answer.EndsWith("Me l’avevi lasciato fare con «fallo tu».", StringComparison.Ordinal), "why: typing, count only " + answer);
            answer = Ask("Perché hai cliccato Tabella?", others);
            check(answer.Contains("per scritto nella chat,") && answer.EndsWith("Il controllo da usare l’ho scelto io, leggendo la finestra.", StringComparison.Ordinal), "why: Lucy chose " + answer);
            answer = Ask("Perché hai chiuso la finestra?", others);
            check(answer.StartsWith("Ti ho chiesto se chiudere la finestra in notepad alle 10:13 e mi hai detto no, quindi non l’ho fatto", StringComparison.Ordinal), "why: declined " + answer);
            answer = Ask("Perché hai cliccato Avanti?", others);
            check(answer.StartsWith("Stavo per premere «Avanti» in chrome alle 10:14, ma mi sono fermata perché stavi usando mouse o tastiera", StringComparison.Ordinal), "why: aborted " + answer);
            answer = Ask("Perché hai cliccato Elimina?", others);
            check(answer == "Ho premuto «Elimina» in chrome alle 10:30. Quell’azione è stata registrata da una versione precedente, che non annotava il motivo.", "why: old line, no invented reason " + answer);
            answer = Ask("Cosa hai fatto?", others);
            check(answer.StartsWith("Ho fatto un lavoro in background (tabella) alle 10:43, finito perché me l’hai chiesto a voce", StringComparison.Ordinal), "why: background job " + answer);
            var stale = Why.Merge(new[] { Now.AddHours(-13).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") + "\tact\tinvoke\tx\tbutton Salva\tdone" }, null);
            check(Ask("perché hai fatto così?", stale) == "Non trovo quell’azione nel registro delle ultime ore.", "why: only the last hours");

            Lang.English = true;
            answer = Ask("Why did you click Save?", Why.Merge(new[] { Base(5, "act", "invoke", "notepad", "button Save", "done") + Why.Fields(new Reason { Origin = "voice", Request = "click", Confirm = "none" }) }, null));
            check(answer == "I pressed “Save” in notepad at 10:40 because you asked me out loud with the command “click Save”, in Act mode, with no confirmation needed.", "why: English voice " + answer);
            answer = Ask("Who asked you to do that?", others);
            check(answer.StartsWith("I did a background job (table) at 10:43, finished because you asked me out loud", StringComparison.Ordinal), "why: English who " + answer);
            answer = Ask("why did you click send", others);
            check(answer.Contains("because an external assistant asked me over MCP") && answer.Contains("after you confirmed with “yes”"), "why: English MCP " + answer);
            answer = Ask("why did you click archivia", others);
            check(answer.EndsWith("It was step 2 of 4 of the procedure “posta”.", StringComparison.Ordinal) && answer.Contains("scheduled task"), "why: English task " + answer);
            check(Ask("What did you just do?", new List<LoggedAction>()) == "The action log is empty: I haven’t done anything for you yet.", "why: English empty");
            check(Ask("Why did you click Print?", others) == "I can’t find that action in the log of the last few hours.", "why: English not found");
            Lang.English = false;

            // --- ring and tail ---------------------------------------------------------------------------
            Why.Forget();
            string a = Base(9, "act", "invoke", "x", "button A", "done") + Why.Fields(voice);
            string b = Base(8, "act", "invoke", "x", "button B", "done") + Why.Fields(voice);
            string c = Base(8, "act", "invoke", "x", "button B", "done") + Why.Fields(voice); // Same action twice in one second.
            string d = Base(7, "act", "invoke", "x", "button D", "done") + Why.Fields(voice);
            foreach (string l in new[] { a, b, c, d }) Why.Remember(l);
            var merged = Why.Merge(new[] { "2026-12-19T08:00:00Z\tact\tinvoke\tx\tbutton Old\tdone", a, b }, Why.Ring());
            check(merged.Count == 5 && merged[0].Name == "D" && merged[1].Name == "B" && merged[2].Name == "B" && merged[3].Name == "A" && merged[4].Name == "Old",
                  "why: ring and tail merge without duplicates, keeping real repeats");
            for (int i = 0; i < 80; i++) Why.Remember(Base(1, "act", "invoke", "x", "button R" + i, "done"));
            check(Why.Ring().Count == Why.RingSize && Why.Ring()[Why.RingSize - 1].Contains("R79"), "why: the ring keeps the last 50");

            string folder = Path.Combine(Path.GetTempPath(), "lucy-why-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string file = Path.Combine(folder, "actions.log");
                check(Why.Tail(file, Why.TailBytes).Count == 0, "why: no log file");
                File.WriteAllText(file + ".1", "2026-12-19T07:00:00Z\tact\tinvoke\tx\tbutton Rotated\tdone\n");
                File.WriteAllText(file, a + "\r\n" + b + "\r\n" + "partial");
                var tail = Why.Tail(file, Why.TailBytes);
                check(tail.Count == 3 && tail[0].Contains("Rotated") && tail[2] == b, "why: tail reads the rotated file first, whole lines only");
                File.Delete(file + ".1");
                var big = new System.Text.StringBuilder();
                for (int i = 0; i < 4000; i++) big.Append(Base(1, "act", "invoke", "x", "button N" + i, "done")).Append('\n');
                File.WriteAllText(file, big.ToString());
                tail = Why.Tail(file, 4096);
                check(tail.Count > 0 && tail.Count < 100 && tail[tail.Count - 1].EndsWith("N3999\tdone", StringComparison.Ordinal) && Why.Parse(tail[0]) != null,
                      "why: tail is bounded and starts on a whole line");
                tail = Why.Tail(file, Why.TailBytes);
                long size = new FileInfo(file).Length;
                check(size > Why.TailBytes ? tail.Count < 4000 : tail.Count == 4000, "why: tail at most 256 KB");
            }
            finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
        }
    }
}
