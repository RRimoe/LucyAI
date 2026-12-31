using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.7: a small decision model chooses every step. It writes nothing: it reads short typed questions and
    // returns a probability for each option Lucy offers. Lucy keeps the history, compares it with the choice and
    // words the reply herself. The language model is called only for what must be written (Words).
    // Pure logic: no network, screen or actions. The plan passes the same gates as before in Program.
    internal static class DecisionPlan
    {
        // Probabilities for the options of one question, in the same order; null when the model did not answer.
        internal delegate Dictionary<string, double> Judge(string state, string question, Dictionary<string, string> options);

        internal const int MaxControls = 40;
        // Below Weak Lucy only points (the plan says "low"). A shortcut this clear needs no look at the controls.
        internal const double Weak = .35, Clear = .7, SureKey = .85, SameStep = .5, OpenAgain = .8;
        // The second look at a chosen step: below Wrong it is dropped, below Agrees Lucy asks the user first.
        internal const double Wrong = .5, Agrees = .95, Named = .8, Types = .5;
        internal const string None = "none";

        // What the language model still has to write for this step.
        internal enum Words { Nothing, Talk, Text, App, File }

        internal sealed class Result
        {
            internal Dictionary<string, object> Plan;
            internal Words Words;
            internal string Goal; // The part of the goal the words are for.
            internal string Field; // The id of the listed text field they go into; null for the focused control.
        }

        // English and Italian words both reach the model as the user said them; the questions stay in English.
        internal static readonly Dictionary<string, string> Shortcuts = new Dictionary<string, string> {
            { "ctrl+n", "new file or document" }, { "ctrl+o", "open an existing file" }, { "ctrl+s", "save the document" },
            { "ctrl+a", "select everything" }, { "ctrl+c", "copy the selection" }, { "ctrl+v", "paste" }, { "ctrl+x", "cut the selection" },
            { "ctrl+z", "undo" }, { "ctrl+y", "redo" }, { "ctrl+b", "bold" }, { "ctrl+i", "italic" }, { "ctrl+u", "underline" },
            { "ctrl+f", "find text in the page" }, { "ctrl+t", "new browser tab" }, { "ctrl+home", "go to the start" },
            { "ctrl+end", "go to the end" }, { "enter", "confirm or new line" }, { "escape", "cancel or close" }, { "f2", "rename" },
            { "delete", "delete the selection" }
        };

        private static readonly Regex Joint = new Regex(@"[\s,;]+(?:e poi|e dopo|poi|dopo|e quindi|quindi|and then|then|e|ed|and)[\s,]+",
                                                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Literal = new Regex(@"^(?:scrivi|digita|aggiungi|annota|prendi nota|write|type|add|take a note|note)\b[^:«""“]*(?::\s*(?<t>.+)|[«""“](?<t>[^»""”]+)[»""”]\s*)\z",
                                                          RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Writes = new Regex(@"^(?:scrivi|digita|annota|prendi nota|write|type|take a note)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Looks = new Regex(@"^(?:cerca(?:mi)?|ricerca|trova(?:mi)?|search(?: for)?|find(?: me)?|look (?:for|up)|google)\s+(?<q>.+)\z", Plain);
        private static readonly Regex Visits = new Regex(@"^(?:vai (?:su|a|al sito)|apri|visita|go to|open|visit)\s+(?<q>(?:https?://)?[\w-]+(?:\.[\w-]+)*\.[a-z]{2,}(?:/\S*)?)\z", Plain);
        private static readonly Regex Address = new Regex(@"\b(?:indirizz|address|url)", Plain);
        private static readonly Regex SearchBox = new Regex(@"\b(?:cerca|ricerca|trova|filtra|search|find|filter)\b", Plain);
        private static readonly Regex Article = new Regex(@"^(?:(?:il|lo|la|i|gli|le|un|uno|una|the|a|an|my)\s+|l['’]|un['’])", Plain);
        // "la chat con Luca" is looked for as "Luca". What it is called says nothing to a search box.
        private static readonly Regex Sort = new Regex(@"^(?:chat|conversazion\w+|conversations?|contatt\w+|contacts?|(?:e-?)?mails?|messagg\w+|messages?|file|cartell\w+|folders?|impostazion\w+|settings?)\s+" +
            @"(?:(?:con|di|del|dello|della|dei|degli|delle|da|dal|dalla|with|from|of|for|about|named|called)\s+|dell['’]|dall['’]|d['’])", Plain);
        private static readonly Regex Vague = new Regex(@"^(?:chat|conversazione|conversation|contatto|contact|(?:e-?)?mail|messaggio|message|file|cartella|folder|testo|text|parola|word|qualcosa|something)\z", Plain);
        private static readonly Regex Where = new Regex(@"\s+(?:in|nel|nello|nella|nei|negli|nelle|su|sul|sulla|on|inside)\s+(?:the\s+)?(?<w>[^\s]+(?:\s[^\s]+)?)\z", Plain);
        private static readonly Regex Files = new Regex(@"\b(?:file|cartell\w+|documento?|folders?|documents?)\b", Plain);
        private static readonly Regex Online = new Regex(@"^(?:google|internet|web|bing|rete)\z", Plain);
        private static readonly Regex Into = new Regex(@"\s(?:in|nel|nello|nella|su|sul|sulla|into|on)\s+(?:the\s+)?(?<w>[^:«""“]+?)\s*(?:[:«""“]|\z)", Plain);
        private static readonly Regex Here = new Regex(@"^(?:documento?|campo|field|messag\w+|testo|text|nota|note|foglio|sheet|cella|cell|pagina|page|box|casella)\b", Plain);
        private static readonly Regex Apart = new Regex(@"\b(?:nuov[oaie]|new|(?:e-?)?mails?|messagg\w+|messages?)\b", Plain);
        private static readonly Regex Lists = new Regex(@"^(?:fai|crea|scrivi|inserisci|aggiungi|compila|make|create|write|type|enter|add|fill)\b.*\b(?:tabell\w+|table|elenc\w+|list\w*|intestazion\w+|headers?|colonn\w+|columns?|righe?|rows?)\b\s*(?::|con\b|di\b|with\b|of\b).*\w", Plain);
        private static readonly Regex Mine = new Regex(@"\b(?:(?:miei|nostri) dati|mie informazioni|(?:my|our) (?:details|data|information|info))\b", Plain);
        private static readonly Regex Recipient = new Regex(@"\b(?<t>[\w.+-]+@[\w-]+(?:\.[\w-]+)+)\b", Plain);
        private static readonly Regex Cell = new Regex(@"^dataitem [A-Z]{1,3}[0-9]{1,7}\z", RegexOptions.CultureInvariant);

        // The words of a search goal without the articles and the place, or null when it names nothing to look for.
        internal static string Query(string goal, string field, string app)
        {
            var visit = Visits.Match(goal);
            if (visit.Success) return Address.IsMatch(field) ? visit.Groups["q"].Value : null;
            var looks = Looks.Match(goal);
            if (!looks.Success) return null;
            string query = looks.Groups["q"].Value.Trim().TrimEnd('.', '?', '!');
            var where = Where.Match(query);
            if (where.Success)
            {
                string place = Article.Replace(where.Groups["w"].Value, "");
                if ((" " + Intent.Normalize(field) + " ").Contains(" " + Intent.Normalize(place) + " ") || Typing.SameApp(place, app, "") || (Address.IsMatch(field) && Online.IsMatch(place)))
                    query = query.Substring(0, where.Index);
                else if (!Address.IsMatch(field) && Char.IsUpper(place[0])) return null; // Another place: "cerca il meteo su Google" in a chat.
            }
            query = Article.Replace(Sort.Replace(Article.Replace(query.Trim(), ""), ""), "").Trim();
            return query.Length == 0 || query.Length > 120 || Vague.IsMatch(query) ? null : query;
        }

        private static bool Dictates(PlanRequest request, string goal)
        {
            string focus = request.Focused;
            bool cell = Cell.IsMatch(focus), text = cell || focus == "document" || focus.StartsWith("document ", StringComparison.Ordinal);
            var into = Into.Match(goal);
            string place = into.Success ? Article.Replace(into.Groups["w"].Value, "") : "";
            // "scrivi in Blocco note: ciao" belongs here only when this is that app.
            bool here = place.Length == 0 || Here.IsMatch(place) || Typing.SameApp(place, request.App, "") || focus.IndexOf(place, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Literal.IsMatch(goal)) return here && (text || focus == "edit" || focus.StartsWith("edit ", StringComparison.Ordinal));
            if (cell && Lists.IsMatch(goal)) return true;
            return text && here && Writes.IsMatch(goal) && !Apart.IsMatch(goal);
        }

        // "apri Excel, crea una tabella e salva" -> three goals. What follows a colon or a quote is text, never split.
        internal static List<string> Parts(string goal)
        {
            var parts = new List<string>();
            int start = 0;
            var lead = Intent.Lead(goal, null);
            foreach (Match joint in Regex.Matches(goal, Joint + @"|\s*[,;]\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (joint.Index < start) continue;
                string before = goal.Substring(start, joint.Index - start), after = goal.Substring(joint.Index + joint.Length);
                if (before.IndexOfAny(new[] { ':', '«', '"', '“' }) >= 0) break;
                if (before.Trim().Length == 0 || !(ModelRoute.StartsWithAction(after) || (parts.Count == 0 && lead != null && Opens(before) != null))) continue;
                parts.Add(before.Trim());
                start = joint.Index + joint.Length;
            }
            parts.Add(goal.Substring(start).Trim());
            return parts;
        }

        private static readonly Regex NotApp = new Regex(
            @"^(?:(?:il|la|lo|un|una|the|a|an) )?(?:nuov|new |menu|scheda|tab\b|file\b|cartell|folder|finestr|window|document|pagin|page\b|link\b|allegat|attachment)|\.[a-z]{2,}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The app named by "apri Excel" alone, or null.
        private static string Opens(string part)
        {
            var intent = Intent.Parse(part);
            string name = (intent.Kind == "open" || intent.Kind == "switch") && intent.Argument != null ? intent.Argument.Trim() : "";
            return name.Length > 0 && name.Length <= Typing.MaxApp && !NotApp.IsMatch(name) ? Written(part, name) : null;
        }

        // The name with the user's own capitals: "Paint", not "paint".
        private static string Written(string part, string name)
        {
            int at = part.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            return at < 0 ? name : part.Substring(at, name.Length);
        }

        // "apri Excel" is an app; "passa alla canzone successiva" or "apri i contatti", with Contatti on screen, may not be.
        private static bool Surely(string app, string part, PlanRequest request)
        {
            string name = Intent.Normalize(app);
            if (request.Items.Any(i => Intent.Normalize(i.Name) == name)) return false;
            if (Char.IsUpper(app[0])) return true;
            if (!Regex.IsMatch(part, @"^(?:apri|open)\b", Plain)) return false; // "start the presentation"
            var words = name.Split(' ').Where(w => w.Length > 3).ToList();
            return !request.Items.Any(i => words.Intersect(Intent.Normalize(i.Name).Split(' ')).Any());
        }

        private static readonly string[] Did = { "pressed ", "highlighted ", "asked the user to press " };

        // "pressed button Salva: Fatto: ho premuto «Salva»." -> the control or key, and whether it did something.
        internal static string Pressed(string line, out bool worked)
        {
            worked = false;
            string lead = Did.FirstOrDefault(d => line.StartsWith(d, StringComparison.Ordinal));
            if (lead == null) return null;
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            string outcome = colon < 0 ? "" : line.Substring(colon + 2);
            worked = outcome.Length == 0 || new[] { "done", "user ", "Fatto", "Done", "Ho cliccato", "I clicked", Unseen }.Any(w => outcome.StartsWith(w, StringComparison.Ordinal));
            return colon < 0 ? line.Substring(lead.Length) : line.Substring(lead.Length, colon - lead.Length);
        }

        // Outcomes Lucy records after comparing the window before and after a press (Mission.Compared).
        internal const string Nothing = "nothing changed", Unseen = "no visible change";

        internal static bool Worked(string line)
        {
            bool worked;
            return line.StartsWith("pressed ", StringComparison.Ordinal) && Pressed(line, out worked) != null && worked;
        }

        private static bool Typed(string line) { return line.StartsWith("typed ", StringComparison.Ordinal) || line.StartsWith("asked the user to type ", StringComparison.Ordinal); }
        private static bool Opened(string line) { return line.StartsWith("opened ", StringComparison.Ordinal) || line.StartsWith("switched ", StringComparison.Ordinal); }

        private static string Label(PlanRequest.Item item) { return item.Role + " \"" + item.Name + "\""; }

        private static Dictionary<string, string> Controls(IEnumerable<PlanRequest.Item> items, string none)
        {
            var options = items.ToDictionary(i => i.Id, Label);
            options[None] = none;
            return options;
        }

        private static KeyValuePair<string, double> Top(Dictionary<string, double> answer)
        {
            var best = new KeyValuePair<string, double>(None, 0);
            foreach (var pair in answer) if (pair.Value > best.Value) best = pair;
            return best;
        }

        // Null when the model did not answer.
        internal static Result Next(PlanRequest request, Judge ask)
        {
            if (!request.Task) return Point(request, ask);
            // The same question is never asked twice for one step.
            var known = new Dictionary<string, Dictionary<string, double>>();
            Judge once = (state, question, options) => {
                string id = state + "\n" + question;
                Dictionary<string, double> answer;
                if (!known.TryGetValue(id, out answer)) known[id] = answer = ask(state, question, options);
                return answer == null ? null : new Dictionary<string, double>(answer);
            };
            var result = Step(request, once);
            if (result != null && result.Plan != null && (string)result.Plan["action"] == "done" && request.History.Count > 0 &&
                request.History[request.History.Count - 1].EndsWith(": " + Unseen, StringComparison.Ordinal))
                result.Plan["say"] = request.English ? "I did the last step, but I see no change in the window. Please check it worked." :
                    "Ho fatto l’ultimo passo, ma nella finestra non vedo cambiamenti. Controlla che abbia funzionato.";
            return result;
        }

        private static Result Point(PlanRequest request, Judge ask)
        {
            var items = request.Items.Where(i => i.Enabled).Take(MaxControls).ToList();
            if (items.Count == 0) return new Result { Words = Words.Talk };
            var answer = ask("Application: " + request.App + "\nUser request: " + request.Text,
                "Which control does this directly? If none does it directly, which menu, tab or section leads to it?",
                Controls(items, "nothing listed is related to the request"));
            if (answer == null) return null;
            var best = Top(answer);
            if (best.Key == None) return new Result { Words = Words.Talk };
            return Pick("highlight", items.First(i => i.Id == best.Key), best.Value, 1, request.English);
        }

        private static Result Step(PlanRequest request, Judge ask)
        {
            bool en = request.English;
            var history = request.History.ToList();
            bool opened = history.Any(Opened);
            var last = new Result { Plan = Say("done", en ? "Done. If something is missing, tell me." : "Fatto. Se manca qualcosa, dimmelo.") };
            foreach (string part in Parts(request.Goal))
            {
                string app = Opens(part);
                if (app != null && Surely(app, part, request))
                {
                    int at = history.FindIndex(Opened);
                    if (at >= 0) { history.RemoveRange(0, at + 1); continue; }
                    if (Typing.SameApp(app, request.App, "")) continue;
                    return Open(app, en);
                }
                var result = One(request, part, history, opened, ask);
                if (result == null || result.Plan == null || (string)result.Plan["action"] != "done") return result;
                last = result;
            }
            return last;
        }

        // One goal: what does it need, and has it already happened? The model never judges its own progress.
        private static Result One(PlanRequest request, string goal, List<string> history, bool opened, Judge ask)
        {
            bool en = request.English;
            var items = request.Items.Where(i => i.Enabled).Take(MaxControls).ToList();
            string state = "Application: " + request.App + "\nGoal: " + goal;
            if (Mine.IsMatch(goal))
                return new Result { Plan = Say("answer", en ? "I don’t know your details and won’t make them up. Tell me what to write, for example: write: Turin." :
                    "I tuoi dati non li conosco e non li invento. Dimmi cosa scrivere, per esempio: scrivi: Torino.") };
            if (Writes.IsMatch(goal) && !Literal.IsMatch(goal) && Facts.Secret(goal))
                return new Result { Plan = Say("answer", en ? "I don’t write passwords, PINs or codes. Type it yourself, then say “continue”." :
                    "Password, PIN e codici non li scrivo io. Scrivilo tu e poi dimmi «continua».") };
            // What the words themselves say needs no question: a search with its field, a text with a place for it.
            bool write = false;
            string query = null;
            PlanRequest.Item field = null;
            // With the file tools, "trova il file…" is a request about files, not words for a search box.
            if (request.MayType && !(request.Files && Files.IsMatch(goal)))
            {
                bool inField = request.Focused.StartsWith("edit ", StringComparison.Ordinal);
                if (inField && (SearchBox.IsMatch(request.Focused) || Address.IsMatch(request.Focused))) query = Query(goal, request.Focused.Substring(5), request.App);
                else
                {
                    var boxes = items.Where(i => i.Role == "edit" && (SearchBox.IsMatch(i.Name) || Address.IsMatch(i.Name))).ToList();
                    if (boxes.Count == 1 && (query = Query(goal, boxes[0].Name, request.App)) != null) field = boxes[0];
                }
                write = query != null || Dictates(request, goal);
                // Already typed: Enter also starts a search in a field that is not called one.
                if (query == null && history.Any(Typed)) query = Looks.IsMatch(goal) ? Query(goal, "", request.App) : null;
            }
            int typed = history.FindIndex(Typed);
            if (typed >= 0 && query != null && (request.Focused == "edit" || request.Focused.StartsWith("edit ", StringComparison.Ordinal)))
            {
                // The words are in the search field: Enter starts the search.
                bool entered;
                int enter = history.FindIndex(typed, h => Pressed(h, out entered) == "enter");
                if (enter < 0)
                {
                    var start = Say("keys", en ? "I start the search." : "Avvio la ricerca.");
                    start["keys"] = "enter";
                    start["confidence"] = "high";
                    return new Result { Plan = start };
                }
                typed = enter;
            }
            if (typed >= 0 && write) { history.RemoveRange(0, typed + 1); return Finished(en); }
            // An e-mail address goes in the field with the cursor; the rest of the message has its own place.
            var to = Recipient.Match(goal);
            if (to.Success && !Literal.IsMatch(goal) && request.Focused.StartsWith("edit ", StringComparison.Ordinal) && !SearchBox.IsMatch(request.Focused) && !Address.IsMatch(request.Focused))
            {
                if (typed >= 0) return new Result { Plan = Say("answer", en ? "The address is in. Click in the message and tell me what to write." :
                    "L’indirizzo c’è. Clicca nel testo del messaggio e dimmi cosa scrivere.") };
                var address = Say("type", en ? "I write the address." : "Scrivo l’indirizzo.");
                address["text"] = to.Groups["t"].Value;
                return new Result { Plan = address };
            }
            if (query != null)
            {
                var search = Say("type", (en ? "I search for “" : "Cerco «") + query + (en ? "”." : "»."));
                search["text"] = query;
                if (field != null) search["target"] = field.Id;
                return new Result { Plan = search };
            }
            Dictionary<string, double> listed = null;
            if (!write && !history.Any(h => Typed(h) || h.StartsWith("pressed ", StringComparison.Ordinal)))
            {
                // Most steps are one plain button: two questions instead of four or five.
                bool failed;
                var plain = Plainly(request, goal, state, items, ask, out failed, out listed);
                if (failed) return null;
                if (plain != null) return plain;
            }
            string need = write ? "write" : Need(request, state, Likely(items, listed), opened, ask);
            if (need == null) return null;
            if (need == "open") return Opens(goal) != null ? Open(Opens(goal), en) : new Result { Words = Words.App, Goal = goal };
            if (need == "files")
            {
                if (history.Any(h => h.EndsWith("nothing found", StringComparison.Ordinal))) return Stop(en);
                bool handled;
                int filed = history.FindIndex(h => Pressed(h, out handled) == null && !Typed(h) && h.EndsWith(": done", StringComparison.Ordinal));
                if (filed < 0) return new Result { Words = Words.File, Goal = goal };
                history.RemoveRange(0, filed + 1);
                return Finished(en);
            }
            if (need == "ask") return Stop(en);
            if (typed >= 0 && (need == "write" || Writes.IsMatch(goal))) { history.RemoveRange(0, typed + 1); return Finished(en); }
            // With the cursor in a field, buttons and shortcuts are compared with typing before anything is written.
            bool cursor = typed < 0 && InText(request.Focused);
            if (need == "write" && (write || !cursor))
                return Text(request, goal, request.Focused.Length > 0 ? null : (items.FirstOrDefault(i => i.Role == "edit") ?? request.Items.First(i => i.Role == "edit")).Id);
            // Each part of a goal is one action, and the button or shortcut was chosen because it carries it out: once it
            // worked the part is finished. Menus, tabs and lists only lead there.
            int acted = history.FindIndex(Completes);
            if (acted >= 0)
            {
                history.RemoveRange(0, acted + 1);
                return Repeated(request);
            }
            return Command(request, goal, state, items, history, cursor, typed < 0, ask);
        }

        private static bool InText(string focus)
        {
            return focus == "edit" || focus == "document" || focus.StartsWith("edit ", StringComparison.Ordinal) || focus.StartsWith("document ", StringComparison.Ordinal) || Cell.IsMatch(focus);
        }

        // The dictated words, or the language model for the others. field: a listed one, null for the focused control.
        private static Result Text(PlanRequest request, string goal, string field)
        {
            var literal = Literal.Match(goal);
            string text = literal.Success ? literal.Groups["t"].Value.Trim() : "";
            if (text.Length == 0) text = Query(goal, "", request.App) ?? "";
            if (text.Length == 0 || text.Length > Typing.MaxText) return new Result { Words = Words.Text, Goal = goal, Field = field };
            var plan = Say("type", request.English ? "Writing it." : "Scrivo.");
            plan["text"] = text;
            if (field != null) plan["target"] = field;
            return new Result { Plan = plan };
        }

        // The controls that say what the window is for: reading all forty again takes as long as choosing among them.
        internal const int MaxLikely = 8;
        private static List<PlanRequest.Item> Likely(List<PlanRequest.Item> items, Dictionary<string, double> listed)
        {
            if (listed == null || items.Count <= MaxLikely) return items;
            var best = new HashSet<string>(listed.Where(p => p.Key != None).OrderByDescending(p => p.Value).Take(MaxLikely).Select(p => p.Key));
            return items.Where(i => best.Contains(i.Id)).ToList();
        }

        // What the goal needs first, or null when the model did not answer.
        private static string Need(PlanRequest request, string state, List<PlanRequest.Item> items, bool opened, Judge ask)
        {
            var needs = new Dictionary<string, string>();
            if (request.MayType) needs["write"] = "write words, numbers or a search in the document or field";
            needs["command"] = "use a command of the application: a button, a menu, a section or a shortcut";
            needs["ask"] = "it cannot be done here: a password, a private detail or a decision of the user is missing";
            needs["open"] = "first open another application, because the goal names or needs one that is not this one";
            if (request.Files) needs["files"] = "find, open, move, copy or rename a file or a folder of the user";
            var answer = ask(state + "\nFocused control: " + (request.Focused.Length > 0 ? request.Focused : "(none)") + "\nControls in the window:\n" +
                (items.Count == 0 ? "(none, the window is empty)" : String.Join("\n", items.Select(i => "- " + Label(i)))), "What does the goal need first?", needs);
            if (answer == null) return null;
            double again;
            // Once an app was opened for this task, another one needs a clear reason.
            if (opened && answer.TryGetValue("open", out again) && again < OpenAgain) answer.Remove("open");
            return Top(answer).Key;
        }

        // These often only prepare the rest: "aggiungi una riga in fondo" is not done at the end of the document.
        private static readonly string[] Moves = { "ctrl+home", "ctrl+end", "ctrl+f", "ctrl+t", "ctrl+a", "escape" };

        private static bool Completes(string line)
        {
            bool worked;
            string what = Pressed(line, out worked);
            return worked && Array.IndexOf(Moves, what) < 0 && (what.StartsWith("button ", StringComparison.Ordinal) || what.StartsWith("checkbox ", StringComparison.Ordinal) ||
                what.StartsWith("radio ", StringComparison.Ordinal) || Shortcuts.ContainsKey(what));
        }

        private static Dictionary<string, double> Listed(string state, List<PlanRequest.Item> items, Judge ask)
        {
            return ask(state, "Which control carries out the goal? If none does it directly, which menu, tab or section leads to it?",
                       Controls(items, "nothing listed helps with the goal"));
        }

        // One more question about the step just chosen: "stampa" is not the shortcut that saves. -1: no answer.
        private static double Check(PlanRequest request, string state, string step, Judge ask)
        {
            var answer = ask(About(request, state) + "\nProposed step: press " + step, "Is the proposed step right?", new Dictionary<string, string> {
                { "right", "it does what the goal asks or clearly leads there" }, { "wrong", "it does something else" } });
            return answer == null ? -1 : answer["right"];
        }

        private static string About(PlanRequest request, string state) { return state + "\nFocused control: " + (request.Focused.Length > 0 ? request.Focused : "(none)"); }

        // A button so clear that nothing else needs asking. Menus and tabs only lead to the command.
        private static Result Plainly(PlanRequest request, string goal, string state, List<PlanRequest.Item> items, Judge ask, out bool failed, out Dictionary<string, double> listed)
        {
            failed = false;
            listed = null;
            if (items.Count == 0) return null;
            listed = Listed(state, items, ask);
            if (listed == null) { failed = true; return null; }
            var control = Top(listed);
            if (control.Key == None || control.Value < .9) return null;
            var item = items.First(i => i.Id == control.Key);
            if (Array.IndexOf(Direct, item.Role) < 0) return null;
            double right = Check(request, state, Label(item), ask);
            failed = right < 0;
            return Obvious(control.Value, right) ? Pick("invoke", item, control.Value, right >= Named && Names(goal, item.Name) ? 1 : right, request.English) : null;
        }

        private static Result Command(PlanRequest request, string goal, string state, List<PlanRequest.Item> items, List<string> history, bool cursor, bool mayWrite, Judge ask)
        {
            bool en = request.English;
            // Steps that changed nothing are not proposed twice.
            Func<Dictionary<string, double>, Func<string, string>, bool> done = (answer, name) => {
                for (int i = 0; i < history.Count; i++)
                {
                    bool worked;
                    string what = Pressed(history[i], out worked);
                    if (what == null) continue;
                    foreach (string id in answer.Keys.Where(k => k != None && name(k) == what).ToList())
                    {
                        if (!worked) answer.Remove(id);
                        else if (answer[id] >= SameStep) { history.RemoveRange(0, i + 1); return true; }
                    }
                }
                return false;
            };
            string about = About(request, state);
            Func<string, double> check = step => Check(request, state, step, ask);
            // Whether the words belong where the cursor is; asked once, and only when a press is not obvious.
            double typing = -1;
            Func<double> type = () => {
                if (!cursor) return 0;
                if (typing >= 0) return typing;
                var answer = ask(about, "The text cursor is in the focused control. What is the next step towards the goal?", new Dictionary<string, string> {
                    { "type", "type words, a name, a number or a search in the focused control" }, { "press", "use a button, a menu or a shortcut of the application" },
                    { "user", "ask the user for a password or a private detail" } });
                if (answer == null) return -1;
                if (answer["type"] < Types) return typing = 0;
                answer = ask(about, "Do words from the goal, or words written for it, belong in the focused control?", new Dictionary<string, string> {
                    { "yes", "yes, they must be typed there" }, { "no", "no, the goal is a command" } });
                return answer == null ? -1 : typing = answer["yes"];
            };
            var listed = new Dictionary<string, double>();
            if (items.Count > 0)
            {
                listed = Listed(state, items, ask);
                if (listed == null) return null;
                if (done(listed, k => { var item = items.First(i => i.Id == k); return item.Role + " " + item.Name; })) return Repeated(request);
            }
            var control = Top(listed);
            var keys = new Dictionary<string, double>();
            if (!request.Blank)
            {
                var options = new Dictionary<string, string>(Shortcuts);
                options[None] = "no shortcut does this";
                keys = ask(state, "Which keyboard shortcut carries out the goal?", options);
                if (keys == null) return null;
            }
            if (done(keys, k => k)) return Repeated(request);
            var key = Top(keys);
            double right = -1;
            if (key.Key != None && key.Value >= SureKey)
            {
                right = check(Chord(key.Key));
                if (right < 0) return null;
                if (right >= Wrong && (!cursor || Obvious(key.Value, right))) return Press(key, right, en);
            }
            KeyValuePair<string, double> weak = control;
            for (int round = 0; round < 2; round++)
            {
                bool isKey = key.Key != None && (control.Key == None || key.Value >= control.Value);
                // A close call goes to the step that also passes the second look better.
                if (isKey && control.Key != None && right < 0 && control.Value >= key.Value / 2 && items.First(i => i.Id == control.Key).Role != "edit")
                {
                    right = check(Chord(key.Key));
                    double other = check(Label(items.First(i => i.Id == control.Key)));
                    if (right < 0 || other < 0) return null;
                    isKey = key.Value * right >= control.Value * other;
                }
                var chosen = isKey ? key : control;
                if (chosen.Key == None) break;
                var item = isKey ? null : items.First(i => i.Id == chosen.Key);
                // A text field is not a button: the goal's words go into it.
                if (item != null && (item.Role == "edit" || item.Role == "document") && mayWrite && request.MayType)
                {
                    if (request.Focused == item.Role + " " + item.Name) return Vaguely(goal) ? Repeated(request) : Text(request, goal, null);
                    if (item.Role == "edit") return Vaguely(goal) ? Which(item.Name, en) : Text(request, goal, item.Id);
                }
                double sure = isKey && right >= 0 ? right : check(isKey ? Chord(key.Key) : Label(item));
                if (sure < 0) return null;
                if (cursor && !Obvious(chosen.Value, sure))
                {
                    double words = type();
                    if (words < 0) return null;
                    if (words >= Types) return Text(request, goal, null);
                }
                if (sure >= Wrong) return isKey ? Press(key, sure, en) : Pick("invoke", item, chosen.Value, sure >= Named && Names(goal, item.Name) ? 1 : sure, en);
                if (isKey) key = new KeyValuePair<string, double>(None, 0); else control = new KeyValuePair<string, double>(None, 0);
            }
            double rest = type();
            if (rest < 0) return null;
            if (rest >= Types) return Text(request, goal, null);
            // A search with a single place to write in, whatever that field is called.
            var fields = items.Where(i => i.Role == "edit").ToList();
            if (mayWrite && request.MayType && fields.Count == 1 && Looks.IsMatch(goal) && !Vaguely(goal)) return Text(request, goal, fields[0].Id);
            // Nothing passed the second look. A control that seemed clear is still worth pointing at, never pressing.
            return weak.Key != None && weak.Value >= Clear ? Pick("highlight", items.First(i => i.Id == weak.Key), 0, 0, en) : Stop(en);
        }

        // "ricarica la pagina" and the button Ricarica: the user's own word is on the control.
        private static bool Names(string goal, string name)
        {
            var words = Intent.Normalize(goal).Split(' ').Where(w => w.Length > 3).ToList();
            return Intent.Normalize(name).Split(' ').Any(n => n.Length > 3 && words.Contains(n));
        }

        private static readonly string[] Direct = { "button", "checkbox", "radio", "link" };
        // Shortcuts that lose something when they are wrong: Lucy always asks first.
        private static readonly string[] Careful = { "delete", "ctrl+x", "escape" };

        private static bool Obvious(double value, double right) { return (value >= .9 && right >= .95) || (value >= .95 && right >= .8); }
        private static string Chord(string keys) { return "the shortcut " + keys + " (" + Shortcuts[keys] + ")"; }

        // "cerca una mail": there is a field for it but not what to look for.
        private static bool Vaguely(string goal) { return Looks.IsMatch(goal) && Query(goal, "", "") == null; }

        private static Result Press(KeyValuePair<string, double> key, double right, bool en)
        {
            var plan = Say("keys", (en ? "I use the shortcut " : "Uso la scorciatoia ") + key.Key + ".");
            plan["keys"] = key.Key;
            plan["confidence"] = Sure(key.Value, Array.IndexOf(Careful, key.Key) >= 0 ? 0 : right);
            return new Result { Plan = plan };
        }

        // The step already happened. A text field that now has the focus is a question for the user, like a file name.
        private static Result Repeated(PlanRequest request)
        {
            if (!request.Focused.StartsWith("edit ", StringComparison.Ordinal)) return Finished(request.English);
            return Which(PlanRequest.Line(request.Focused.Substring(5), PlanRequest.MaxName), request.English);
        }

        private static Result Which(string field, bool en)
        {
            return new Result { Plan = Say("answer", (en ? "What should I write in “" : "Cosa scrivo in «") + field + (en ? "”?" : "»?")) };
        }

        // High: Lucy acts. Medium: she asks for a yes first. Low: she only points.
        private static string Sure(double value, double right) { return Sure(value) == "high" && right < Agrees ? "medium" : Sure(value); }
        private static string Sure(double value) { return value >= Clear ? "high" : value >= Weak ? "medium" : "low"; }

        // Lucy's own words: they say what she is about to do and never claim more than she knows.
        private static Dictionary<string, object> Say(string action, string say) { return MiniJson.Map("action", action, "say", say); }
        private static Result Finished(bool en) { return new Result { Plan = Say("done", en ? "Done. If something is missing, tell me." : "Fatto. Se manca qualcosa, dimmelo.") }; }
        private static Result Stop(bool en)
        {
            return new Result { Plan = Say("answer", en ? "I can’t find the next step here. Show me where to click, or tell me more." :
                "Qui non trovo il prossimo passo. Mostrami dove cliccare o dammi qualche dettaglio in più.") };
        }

        private static Result Open(string app, bool en)
        {
            var plan = Say("open", (en ? "Opening " : "Apro ") + PlanRequest.Line(app, Typing.MaxApp) + ".");
            plan["app"] = app;
            return new Result { Plan = plan };
        }

        private static Result Pick(string action, PlanRequest.Item item, double value, double right, bool en)
        {
            string sure = Sure(value, right);
            if (sure == "low") action = "highlight"; // Unsure: point, never press.
            string name = (en ? "“" : "«") + item.Name + (en ? "”" : "»");
            var plan = Say(action, action == "invoke" ? (en ? "I press " : "Premo ") + name + "." :
                sure == "high" ? (en ? "Here it is: " : "Eccolo: ") + name + "." : (en ? "I would try " : "Proverei con ") + name + ".");
            plan["target"] = item.Id;
            plan["confidence"] = sure;
            return new Result { Plan = plan };
        }
    }
}
