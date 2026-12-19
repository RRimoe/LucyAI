using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LucyAI
{
    // 1.1 why: "perché hai fatto così?". Lucy explains an action with the facts written in actions.log
    // when it happened, never with a story made up afterwards and never with a language model.
    //
    // Each action line keeps its six 1.0 fields (time, mode, verb, app, "role name", outcome) and, from
    // 1.1, appends the reason: a version marker and seven short fields, all from closed sets or labels
    // Lucy already shows on screen. Never typed text, a field's contents, a mail, a cell, the clipboard,
    // a task's goal or the user's whole sentence.
    internal sealed class Reason
    {
        internal string Origin = "";  // Who asked: voice, chat (written chat), mcp (external assistant), task (scheduled); "" unknown.
        internal string Request = ""; // The request reduced to its kind: click, open, keys, do-close, task, compound, procedure, press_control…
        internal string Target = "";  // The key or procedure the request named; nothing else (the control or app is in the line already).
        internal int Step, Total;     // Step of a task (0: none) and how many steps it has (0: not known in advance).
        internal bool Lucy;           // Lucy chose this step herself (the local or external model planned it).
        internal bool Handed;         // The user had handed the work over with "fallo tu".
        internal string Confirm = ""; // yes: the user confirmed; none: no confirmation was needed; "": not executed.

        internal Reason Copy()
        {
            return (Reason)MemberwiseClone();
        }
    }

    // One parsed line of actions.log. Why is null for lines written before 1.1.
    internal sealed class LoggedAction
    {
        internal DateTime Utc;
        internal string Mode = "", Verb = "", App = "", Role = "", Name = "", Outcome = "";
        internal Reason Why;
        internal string Line = "";
    }

    internal static class Why
    {
        internal const string Marker = "r1";
        internal const int RingSize = 50, TailBytes = 256 * 1024;
        internal static readonly TimeSpan Window = TimeSpan.FromHours(12);

        private static readonly HashSet<string> Origins = new HashSet<string>(StringComparer.Ordinal) { "voice", "chat", "mcp", "task" };
        // Request kinds whose argument is kept: a key of the allowlist or a saved procedure's name. Spoken
        // control and app names are not: "apri Excel e crea…" would keep part of the sentence.
        private static readonly HashSet<string> Labelled = new HashSet<string>(StringComparer.Ordinal) {
            "keys", "run-procedure", "procedure"
        };

        // The request kinds a line may carry: intent kinds, task kinds and the MCP tools. Anything else is "other".
        private static readonly HashSet<string> Requests = new HashSet<string>(StringComparer.Ordinal) {
            "click", "open", "switch", "type", "keys", "takeover", "yes", "no", "continue", "wait", "guide", "unknown",
            "run-procedure", "draft", "sheet", "task", "compound", "procedure",
            "do-minimize", "do-maximize", "do-restore", "do-close", "do-scroll-up", "do-scroll-down", "do-back", "do-copy",
            "do-volume-up", "do-volume-down", "do-mute",
            "lucy_status", "read_window", "highlight_control", "press_control", "window_action", "open_app", "switch_window",
            "say", "list_procedures", "run_procedure", "draft_email", "excel_read", "excel_write", "background_status",
            "files", "find_files", "file_action", "run_command" // 1.2 files
        };

        // --- writing --------------------------------------------------------------------------------

        // The reason of a request as it arrives. Typing ("scrivi …") keeps only its kind.
        internal static Reason Ask(string origin, Intent intent)
        {
            var reason = new Reason { Origin = origin ?? "" };
            if (intent == null) return reason;
            reason.Request = intent.Kind == "do" ? "do-" + intent.Argument : intent.Kind;
            if (Labelled.Contains(intent.Kind)) reason.Target = intent.Kind == "keys" ? (Keys.Exact(intent.Argument) ?? "") : intent.Argument;
            return reason;
        }

        // The fields appended to a 1.0 line: "\tr1\torigin\trequest\ttarget\tstep\tlucy\thanded\tconfirm".
        internal static string Fields(Reason why)
        {
            if (why == null) return "";
            string step = why.Step <= 0 ? "" : why.Step.ToString(CultureInfo.InvariantCulture) +
                (why.Total >= why.Step ? "/" + why.Total.ToString(CultureInfo.InvariantCulture) : "");
            return "\t" + Marker + "\t" + (Origins.Contains(why.Origin ?? "") ? why.Origin : "") + "\t" + Kind(why.Request) + "\t" +
                (why.Request == "keys" ? Keys.Exact(why.Target) ?? "" : Labelled.Contains(why.Request ?? "") ? Plain(why.Target, 40) : "") + "\t" + step + "\t" + (why.Lucy ? "lucy" : "") + "\t" +
                (why.Handed ? "handed" : "") + "\t" + (why.Confirm == "yes" || why.Confirm == "none" ? why.Confirm : "");
        }

        // A kind from the closed list, never words.
        private static string Kind(string value)
        {
            if (String.IsNullOrEmpty(value)) return "";
            return Requests.Contains(value) ? value : "other";
        }

        private static string Plain(string value, int limit)
        {
            var plain = new StringBuilder();
            foreach (char c in value ?? "") plain.Append(Char.IsControl(c) || Char.IsWhiteSpace(c) ? ' ' : c);
            string clean = System.Text.RegularExpressions.Regex.Replace(plain.ToString(), " {2,}", " ").Trim();
            return clean.Length > limit ? clean.Substring(0, limit).TrimEnd() : clean;
        }

        // --- reading --------------------------------------------------------------------------------

        // null for a line that is not an action line. Old lines (six fields) parse with Why = null.
        internal static LoggedAction Parse(string line)
        {
            if (String.IsNullOrEmpty(line)) return null;
            string[] f = line.TrimEnd('\r', '\n').Split('\t');
            if (f.Length < 6) return null;
            DateTime utc;
            if (!DateTime.TryParseExact(f[0], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc)) return null;
            var entry = new LoggedAction { Utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc), Mode = f[1], Verb = f[2], App = f[3], Name = f[4], Outcome = f[5], Line = line.TrimEnd('\r', '\n') };
            // "button Salva": the role is the first word when the action had a control.
            int space = f[4].IndexOf(' ');
            if (space > 0 && (entry.Verb == "invoke" || (entry.Verb == "type" && f[4].StartsWith("edit ", StringComparison.Ordinal))))
            {
                entry.Role = f[4].Substring(0, space);
                entry.Name = f[4].Substring(space + 1);
            }
            if (f.Length >= 14 && f[6] == Marker)
            {
                var why = new Reason { Origin = f[7], Request = f[8], Target = f[9], Lucy = f[11] == "lucy", Handed = f[12] == "handed", Confirm = f[13] };
                string[] step = f[10].Split('/');
                int number;
                if (Int32.TryParse(step[0], NumberStyles.None, CultureInfo.InvariantCulture, out number)) why.Step = number;
                if (step.Length > 1 && Int32.TryParse(step[1], NumberStyles.None, CultureInfo.InvariantCulture, out number)) why.Total = number;
                entry.Why = why;
            }
            return entry;
        }

        // The last actions written by this run, also when the file could not be written.
        private static readonly object RingLock = new object();
        private static readonly Queue<string> ring = new Queue<string>();

        internal static void Remember(string line)
        {
            lock (RingLock)
            {
                ring.Enqueue(line);
                while (ring.Count > RingSize) ring.Dequeue();
            }
        }

        internal static List<string> Ring()
        {
            lock (RingLock) return new List<string>(ring);
        }

        internal static void Forget()
        {
            lock (RingLock) ring.Clear();
        }

        // The last whole lines of the log (at most maxBytes, the rotated file first if the log is short),
        // so Lucy still knows after a restart. Never throws.
        internal static List<string> Tail(string path, int maxBytes)
        {
            var lines = new List<string>();
            long left = maxBytes;
            var current = Read(path, left);
            left -= current.Value;
            if (left > 0) lines.AddRange(Read(path + ".1", left).Key);
            lines.AddRange(current.Key);
            return lines;
        }

        private static KeyValuePair<List<string>, long> Read(string path, long maxBytes)
        {
            var lines = new List<string>();
            long used = 0;
            try
            {
                if (!File.Exists(path)) return new KeyValuePair<List<string>, long>(lines, 0);
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, stream.Length - maxBytes);
                    stream.Seek(start, SeekOrigin.Begin);
                    var buffer = new byte[stream.Length - start];
                    int read = 0;
                    while (read < buffer.Length)
                    {
                        int got = stream.Read(buffer, read, buffer.Length - read);
                        if (got <= 0) break;
                        read += got;
                    }
                    used = read;
                    string text = new UTF8Encoding(false).GetString(buffer, 0, read);
                    if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
                    string[] parts = text.Split('\n');
                    // Started in the middle of a line: drop that piece. The last piece is unfinished or empty.
                    for (int i = start > 0 ? 1 : 0; i < parts.Length - 1; i++)
                    {
                        string line = parts[i].TrimEnd('\r');
                        if (line.Length > 0) lines.Add(line);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            return new KeyValuePair<List<string>, long>(lines, used);
        }

        // File lines, then ring lines the file does not have (counted, so two identical actions in the
        // same second both stay), newest first.
        internal static List<LoggedAction> Merge(IList<string> tail, IList<string> recent)
        {
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            var lines = new List<string>();
            foreach (string line in tail ?? new string[0])
            {
                int n;
                count.TryGetValue(line, out n);
                count[line] = n + 1;
                lines.Add(line);
            }
            foreach (string line in recent ?? new string[0])
            {
                int n;
                if (count.TryGetValue(line, out n) && n > 0) { count[line] = n - 1; continue; }
                lines.Add(line);
            }
            var entries = new List<LoggedAction>();
            foreach (string line in lines)
            {
                var entry = Parse(line);
                if (entry != null) entries.Add(entry);
            }
            // Stable, oldest first by time; then reversed so the newest comes first.
            var order = new List<KeyValuePair<int, LoggedAction>>();
            for (int i = 0; i < entries.Count; i++) order.Add(new KeyValuePair<int, LoggedAction>(i, entries[i]));
            order.Sort(delegate(KeyValuePair<int, LoggedAction> a, KeyValuePair<int, LoggedAction> b) {
                int byTime = a.Value.Utc.CompareTo(b.Value.Utc);
                return byTime != 0 ? byTime : a.Key.CompareTo(b.Key);
            });
            var newest = new List<LoggedAction>();
            for (int i = order.Count - 1; i >= 0; i--) newest.Add(order[i].Value);
            return newest;
        }

        internal static List<LoggedAction> Recent(string path)
        {
            return Merge(Tail(path, TailBytes), Ring());
        }

        // --- finding the action a question is about --------------------------------------------------

        // Intent "why"/"did" arguments are "hint:target"; hint is one of the keys below or "any".
        private static string[] Verbs(string hint)
        {
            switch (hint)
            {
                case "press": return new[] { "invoke", "keys" };
                case "open": return new[] { "open", "invoke" };
                case "close": return new[] { "close" };
                case "type": return new[] { "type" };
                case "switch": return new[] { "switch", "focus" };
                case "minimize": return new[] { "minimize" };
                case "maximize": return new[] { "maximize", "restore" };
                case "scroll": return new[] { "scrollup", "scrolldown" };
                case "copy": return new[] { "copy" };
                case "background": return new[] { "background" };
                default: return null;
            }
        }

        internal static void Split(string argument, out string hint, out string target)
        {
            argument = argument ?? "";
            int colon = argument.IndexOf(':');
            hint = colon < 0 ? argument : argument.Substring(0, colon);
            target = colon < 0 ? "" : argument.Substring(colon + 1).Trim();
            if (hint.Length == 0) hint = "any";
        }

        // The newest entry within the window that the question names; the newest of all when it names
        // nothing. null when nothing matches.
        internal static LoggedAction Find(IList<LoggedAction> newest, string argument, DateTime nowUtc)
        {
            string hint, target;
            Split(argument, out hint, out target);
            var recent = new List<LoggedAction>();
            foreach (var entry in newest ?? new LoggedAction[0])
                if (nowUtc - entry.Utc <= Window && entry.Utc - nowUtc <= TimeSpan.FromMinutes(5)) recent.Add(entry);
            if (recent.Count == 0) return null;
            var verbs = Verbs(hint);
            var fitting = new List<LoggedAction>();
            foreach (var entry in recent)
                if (verbs == null || Array.IndexOf(verbs, entry.Verb) >= 0) fitting.Add(entry);
            if (target.Length == 0) return fitting.Count > 0 ? fitting[0] : null;
            // "perché hai premuto invio?": a key the allowlist knows.
            string combo = Keys.Spoken(target) ?? Keys.Spoken("tasto " + target);
            if (combo != null)
                foreach (var entry in fitting.Count > 0 ? fitting : recent)
                    if (entry.Verb == "keys" && entry.Name == combo) return entry;
            var found = Match(fitting, target);
            return found ?? (verbs == null ? null : Match(recent, target));
        }

        // Control, app and window names through the Guide me matcher (accents and case ignored). Ties
        // keep list order, so the newest wins.
        private static LoggedAction Match(List<LoggedAction> entries, string target)
        {
            var names = new List<Element>();
            var owners = new List<LoggedAction>();
            foreach (var entry in entries)
            {
                string name = Label(entry);
                if (name.Length > 0) { names.Add(Candidate(names.Count, name)); owners.Add(entry); }
                if (entry.App.Length > 0) { names.Add(Candidate(names.Count, entry.App)); owners.Add(entry); }
            }
            var ranked = Intent.Rank(names, target);
            if (ranked.Count == 0) return null;
            // Rank keeps one element per distinct name; among the best names, the newest action wins.
            double top = ranked[0].Score;
            LoggedAction best = null;
            int bestIndex = Int32.MaxValue;
            foreach (var candidate in ranked)
            {
                if (candidate.Score < top - 1e-9) break;
                int index = entries.IndexOf(owners[Int32.Parse(candidate.Element.Id, CultureInfo.InvariantCulture)]);
                if (index < bestIndex) { bestIndex = index; best = entries[index]; }
            }
            // A name that appears in several entries: Rank kept the first (newest) one.
            return best;
        }

        private static Element Candidate(int index, string name)
        {
            return new Element { Id = index.ToString(CultureInfo.InvariantCulture), Kind = "button", Name = name, Enabled = true };
        }

        // The name an action is known by: the control, the app opened or switched to, the field typed into.
        private static string Label(LoggedAction entry)
        {
            if (entry.Verb == "type")
            {
                // "Nome (12 chars)" or "12 chars": only the field's label.
                int paren = entry.Name.LastIndexOf(" (", StringComparison.Ordinal);
                return paren > 0 ? entry.Name.Substring(0, paren) : "";
            }
            if (entry.Verb == "keys") return Keys.Say(entry.Name);
            if (entry.Verb == "background") return "";
            return entry.Name;
        }

        // --- answering -------------------------------------------------------------------------------

        // The whole answer to "why"/"did" questions, from the newest-first log entries.
        internal static string Answer(Intent question, IList<LoggedAction> newest, DateTime nowUtc, TimeZoneInfo zone)
        {
            if (newest == null || newest.Count == 0)
                return Lang.T("Il registro delle azioni è vuoto: non ho ancora fatto niente al tuo posto.",
                              "The action log is empty: I haven’t done anything for you yet.");
            string hint, target;
            Split(question.Argument, out hint, out target);
            if (question.Kind == "did" && hint == "before") return Before(newest, nowUtc, zone);
            var entry = Find(newest, question.Argument, nowUtc);
            if (entry == null)
                return Lang.T("Non trovo quell’azione nel registro delle ultime ore.", "I can’t find that action in the log of the last few hours.");
            return Explain(entry, zone);
        }

        // "cosa hai fatto prima?": the last three actions, what only.
        private static string Before(IList<LoggedAction> newest, DateTime nowUtc, TimeZoneInfo zone)
        {
            var parts = new List<string>();
            foreach (var entry in newest)
            {
                if (nowUtc - entry.Utc > Window) break;
                parts.Add(What(entry, zone));
                if (parts.Count == 3) break;
            }
            if (parts.Count == 0)
                return Lang.T("Non trovo azioni nel registro delle ultime ore.", "I can’t find any actions in the log of the last few hours.");
            return Capital(String.Join(Lang.T("; prima ", "; before that "), parts.ToArray())) + ".";
        }

        // One or two sentences: what happened, when, and the recorded reason. Nothing that is not recorded.
        internal static string Explain(LoggedAction entry, TimeZoneInfo zone)
        {
            string text = Capital(What(entry, zone));
            var why = entry.Why;
            if (why == null)
                return text + Lang.T(". Quell’azione è stata registrata da una versione precedente, che non annotava il motivo.",
                                     ". That action was logged by an earlier version, which didn’t record the reason.");
            string who = Who(entry, why);
            string how = How(entry, why);
            string sentence = text + (who.Length > 0 ? " " + who : "") + (how.Length > 0 ? ", " + how : "") + ".";
            string task = Task(why);
            return task.Length > 0 ? sentence + " " + task : sentence;
        }

        private static string Time(LoggedAction entry, TimeZoneInfo zone)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(entry.Utc, zone ?? TimeZoneInfo.Local);
            return Lang.T(" alle ", " at ") + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        private static string Quote(string label)
        {
            return Lang.T("«", "“") + label + Lang.T("»", "”");
        }

        private static string In(LoggedAction entry)
        {
            return entry.App.Length == 0 ? "" : Lang.T(" in ", " in ") + entry.App;
        }

        // "ho premuto «Salva» in notepad alle 10:42", in the words of the outcome.
        private static string What(LoggedAction entry, TimeZoneInfo zone)
        {
            string at = Time(entry, zone);
            if (entry.Verb == "background")
            {
                string state = entry.Outcome == "done" ? Lang.T("finito", "finished") : entry.Outcome == "failed" ? Lang.T("non riuscito", "failed") :
                               entry.Outcome == "cancelled" ? Lang.T("annullato", "cancelled") : entry.Outcome;
                return Lang.T("ho fatto un lavoro in background (", "I did a background job (") + Job(entry.App) + ")" + at + ", " + state;
            }
            string act = Act(entry, true), plan = Act(entry, false);
            string o = entry.Outcome;
            if (o == "done" || o == "clicked") return act + In(entry) + at;
            if (o == "unverified") return Lang.T("ho provato a ", "I tried to ") + plan + In(entry) + at + Lang.T(", senza vedere il risultato", ", without seeing the result");
            if (o == "declined") return Lang.T("ti ho chiesto se ", "I asked whether to ") + plan + In(entry) + at + Lang.T(" e mi hai detto no, quindi non l’ho fatto", " and you said no, so I didn’t");
            if (o == "expired") return Lang.T("ti ho chiesto se ", "I asked whether to ") + plan + In(entry) + at + Lang.T(", ma non hai risposto in tempo, quindi non l’ho fatto", ", but you didn’t answer in time, so I didn’t");
            if (o.StartsWith("aborted", StringComparison.Ordinal))
            {
                string because = o == "aborted:input" ? Lang.T(" perché stavi usando mouse o tastiera", " because you were using the mouse or keyboard") :
                                 o == "aborted:foreground" ? Lang.T(" perché la finestra era cambiata", " because the window had changed") :
                                 o == "aborted:cancel" ? Lang.T(" perché mi hai fermata", " because you stopped me") : "";
                return Lang.T("stavo per ", "I was about to ") + plan + In(entry) + at + Lang.T(", ma mi sono fermata", ", but I stopped") + because;
            }
            if (o.StartsWith("refused", StringComparison.Ordinal))
                return Lang.T("dovevo ", "I was to ") + plan + In(entry) + at + Lang.T(", ma per sicurezza non l’ho fatto", ", but for safety I didn’t");
            return Lang.T("ho provato a ", "I tried to ") + plan + In(entry) + at + Lang.T(", ma non ci sono riuscita", ", but it didn’t work");
        }

        private static string Job(string kind)
        {
            switch (kind)
            {
                case "email": return Lang.T("bozza di mail", "mail draft");
                case "sheet": return Lang.T("tabella", "table");
                case "read": return Lang.T("lettura di un foglio", "reading a sheet");
                default: return kind;
            }
        }

        // done: "ho premuto «Salva»"; plan (done = false): "premere «Salva»".
        private static string Act(LoggedAction entry, bool done)
        {
            string name = entry.Name, quoted = Quote(name);
            switch (entry.Verb)
            {
                case "invoke": return done ? Lang.T("ho premuto ", "I pressed ") + quoted : Lang.T("premere ", "press ") + quoted;
                case "keys": return done ? Lang.T("ho premuto ", "I pressed ") + Keys.Say(name) : Lang.T("premere ", "press ") + Keys.Say(name);
                case "open": return done ? Lang.T("ho aperto ", "I opened ") + quoted : Lang.T("aprire ", "open ") + quoted;
                case "switch": case "focus":
                    return done ? Lang.T("sono passata a ", "I switched to ") + quoted : Lang.T("passare a ", "switch to ") + quoted;
                case "type":
                {
                    // "Nome (12 chars)" or "12 chars": the count and the field, never the text.
                    string field = Label(entry), count = name;
                    int paren = name.LastIndexOf(" (", StringComparison.Ordinal);
                    if (paren > 0) count = name.Substring(paren + 2).TrimEnd(')');
                    int chars;
                    Int32.TryParse(count.Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out chars);
                    string what = chars + Lang.T(chars == 1 ? " carattere" : " caratteri", chars == 1 ? " character" : " characters") +
                                  (field.Length > 0 ? Lang.T(" nel campo ", " into the ") + Quote(field) + Lang.T("", " field") : "");
                    return done ? Lang.T("ho scritto ", "I typed ") + what : Lang.T("scrivere ", "type ") + what;
                }
                case "close": return done ? Lang.T("ho chiuso la finestra", "I closed the window") : Lang.T("chiudere la finestra", "close the window");
                case "minimize": return done ? Lang.T("ho ridotto a icona la finestra", "I minimized the window") : Lang.T("ridurre a icona la finestra", "minimize the window");
                case "maximize": return done ? Lang.T("ho ingrandito la finestra", "I maximized the window") : Lang.T("ingrandire la finestra", "maximize the window");
                case "restore": return done ? Lang.T("ho ripristinato la finestra", "I restored the window") : Lang.T("ripristinare la finestra", "restore the window");
                case "scrollup": return done ? Lang.T("ho scorso in su", "I scrolled up") : Lang.T("scorrere in su", "scroll up");
                case "scrolldown": return done ? Lang.T("ho scorso in giù", "I scrolled down") : Lang.T("scorrere in giù", "scroll down");
                case "back": return done ? Lang.T("sono tornata indietro", "I went back") : Lang.T("tornare indietro", "go back");
                case "copy": return done ? Lang.T("ho copiato la selezione", "I copied the selection") : Lang.T("copiare la selezione", "copy the selection");
                case "volumeup": return done ? Lang.T("ho alzato il volume", "I turned the volume up") : Lang.T("alzare il volume", "turn the volume up");
                case "volumedown": return done ? Lang.T("ho abbassato il volume", "I turned the volume down") : Lang.T("abbassare il volume", "turn the volume down");
                case "mute": return done ? Lang.T("ho attivato o tolto il muto", "I toggled mute") : Lang.T("attivare o togliere il muto", "toggle mute");
                // 1.2 files: the name is a file or folder name, or the first word of a command.
                case "filemove": return done ? Lang.T("ho spostato ", "I moved ") + quoted : Lang.T("spostare ", "move ") + quoted;
                case "filecopy": return done ? Lang.T("ho copiato ", "I copied ") + quoted : Lang.T("copiare ", "copy ") + quoted;
                case "filerename": return done ? Lang.T("ho rinominato ", "I renamed ") + quoted : Lang.T("rinominare ", "rename ") + quoted;
                case "filemkdir": return done ? Lang.T("ho creato la cartella ", "I created the folder ") + quoted : Lang.T("creare la cartella ", "create the folder ") + quoted;
                case "fileopen": return done ? Lang.T("ho aperto ", "I opened ") + quoted : Lang.T("aprire ", "open ") + quoted;
                case "fileundo": return done ? Lang.T("ho rimesso a posto ", "I put back ") + quoted : Lang.T("rimettere a posto ", "put back ") + quoted;
                case "command": return done ? Lang.T("ho eseguito il comando ", "I ran the command ") + quoted : Lang.T("eseguire il comando ", "run the command ") + quoted;
                default: return done ? Lang.T("ho fatto «", "I did “") + entry.Verb + Lang.T("»", "”") : entry.Verb;
            }
        }

        // "perché me l’hai chiesto a voce con il comando «clicca salva»".
        private static string Who(LoggedAction entry, Reason why)
        {
            string command = Command(entry, why);
            switch (why.Origin)
            {
                case "voice": return Lang.T("perché me l’hai chiesto a voce", "because you asked me out loud") + command;
                case "chat": return Lang.T("perché me l’hai chiesto per scritto nella chat", "because you asked me in the written chat") + command;
                case "mcp": return Lang.T("perché me l’ha chiesto un assistente esterno via MCP", "because an external assistant asked me over MCP") +
                                   (why.Request.Length > 0 && why.Step == 0 ? Lang.T(" (strumento ", " (tool ") + why.Request + ")" : "");
                case "task": return Lang.T("perché era un compito programmato e, quando te l’ho chiesto, mi hai detto sì",
                                           "because it was a scheduled task and, when I asked, you said yes") + command;
                default: return Lang.T("(non ho registrato chi me l’aveva chiesto)", "(I didn’t record who asked)");
            }
        }

        // The request as a command, only for kinds that name a label and only outside a task (a task says it itself).
        private static string Command(LoggedAction entry, Reason why)
        {
            if (why.Step > 0 || why.Origin == "mcp" || why.Lucy) return ""; // Lucy's own choice is not the user's command.
            string word;
            switch (why.Request)
            {
                case "click": word = Lang.T("clicca", "click"); break;
                case "open": word = Lang.T("apri", "open"); break;
                case "switch": word = Lang.T("passa a", "switch to"); break;
                case "keys": return Lang.T(" con il comando «premi ", " with the command “press ") + Keys.Say(why.Target) + Lang.T("»", "”");
                case "type": return Lang.T(" con il comando «scrivi»", " with the command “type”");
                case "takeover": return Lang.T(" con «fallo tu»", " with “you do it”");
                case "run-procedure": return why.Target.Length > 0 ? Lang.T(" con la procedura «", " with the procedure “") + why.Target + Lang.T("»", "”") : "";
                default:
                    if (why.Request.StartsWith("do-", StringComparison.Ordinal)) return Lang.T(" con un comando per la finestra", " with a window command");
                    return "";
            }
            return entry.Name.Length > 0 ? Lang.T(" con il comando «", " with the command “") + word + " " + entry.Name + Lang.T("»", "”") : "";
        }

        // "in modalità Agisci, senza bisogno di conferma" / "…e mi hai confermato con «sì»".
        private static string How(LoggedAction entry, Reason why)
        {
            string mode = entry.Mode == "act" ? Lang.T("in modalità Agisci", "in Act mode") :
                          entry.Mode == "guide" ? Lang.T("in modalità Guidami", "in Guide me mode") :
                          entry.Mode == "observe" ? Lang.T("in modalità Osserva", "in Observe mode") : "";
            string confirm = why.Confirm == "yes" ? Lang.T("dopo che mi hai confermato con «sì»", "after you confirmed with “yes”") :
                             why.Confirm == "none" ? Lang.T("senza bisogno di conferma", "with no confirmation needed") : "";
            if (mode.Length > 0 && confirm.Length > 0) return mode + ", " + confirm;
            return mode + confirm;
        }

        // The second sentence for a step of a task.
        private static string Task(Reason why)
        {
            if (why.Step <= 0)
            {
                string alone = why.Handed && why.Request != "takeover" ?
                    Lang.T("Me l’avevi lasciato fare con «fallo tu».", "You had let me do it with “you do it”.") : "";
                if (why.Lucy) alone += (alone.Length > 0 ? " " : "") +
                    Lang.T("Il controllo da usare l’ho scelto io, leggendo la finestra.", "I chose the control myself, reading the window.");
                return alone;
            }
            string number = why.Total >= why.Step ? why.Step + Lang.T(" di ", " of ") + why.Total : why.Step.ToString(CultureInfo.InvariantCulture);
            string of;
            switch (why.Request)
            {
                case "procedure": of = Lang.T(" della procedura ", " of the procedure ") + (why.Target.Length > 0 ? Quote(why.Target) : ""); break;
                case "compound": of = Lang.T(" del comando in più passi che mi avevi dato", " of the multi-step command you gave me"); break;
                default: of = Lang.T(" del compito che mi avevi affidato", " of the task you gave me"); break;
            }
            string text = Lang.T("Era il passo ", "It was step ") + number + of.TrimEnd();
            if (why.Handed) text += Lang.T(" con «fallo tu»", " with “you do it”");
            if (why.Lucy) text += Lang.T(", e quel passo l’ho scelto io leggendo la finestra", ", and I chose that step myself, reading the window");
            return text + ".";
        }

        private static string Capital(string text)
        {
            return String.IsNullOrEmpty(text) ? "" : Char.ToUpperInvariant(text[0]) + text.Substring(1);
        }
    }
}
