using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // What Program knows about the window and the PC and the planner's request does not carry.
    internal sealed class Around
    {
        internal string Title = "";                       // The window's title: a browser writes the open page there.
        internal bool Browser;                            // The window belongs to a web browser.
        internal Func<string, bool> Known = n => false;   // An installed app whose name has exactly these words.
        internal Func<string, bool> Near = n => false;    // The same, forgiving a spelling mistake.
    }

    // 1.10: "vai su Gmail", "apri Claude e vai nel progetto Argos". A place the user names is first looked for where
    // the user would look: bookmarks, tabs and links on screen, then the PC's apps, then a new browser tab, then a web
    // search that the user completes. No model and no list of sites: names come from the user and from the window.
    // Pure logic: no screen or actions. Every step passes the same mode gate and safety checks as the others.
    internal static class Reach
    {
        internal enum Kind { Model, Plan, Compose, Search, Browser }

        internal sealed class Step
        {
            internal Kind Kind;
            internal Dictionary<string, object> Plan;                 // Kind.Plan
            internal string Name = "";                                // Search: what to look for.
            internal string Mail = "", Subject, Body;                 // Compose: the request and the ids of the fields.
            internal string Goal;                                     // Model, Search: what is left to do. Model: also its history.
            internal List<string> History;
        }

        private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string OpenVerb = "apri|aprimi|aprire|open|visita|visitare|visit";
        private const string GoVerb = "vai|andare|entra|entrare|torna|passa|portami|go|navigate|enter|switch|take me";
        private const string PressVerb = "clicca|cliccare|premi|premere|click|press";
        private const string To = @"(?: (?:su|sul|sull|sulla|sullo|sui|sugli|sulle|a|ad|al|all|alla|allo|ai|agli|alle|in|nel|nell|nella|nello|nei|negli|nelle|dentro|to|into|on))?";
        private const string The = @"(?: (?:il|lo|la|l|i|gli|le|un|una|the|my|mio|mia|miei|mie|a|an))?";
        // What kind of thing the name is: "nel progetto Argos". Also how its section may be called, in both languages.
        private static readonly string[] Kinds = {
            "progetto progetti project projects", "chat chats conversazione conversazioni conversation conversations", "cartella cartelle folder folders",
            "canale canali channel channels", "gruppo gruppi group groups", "documento documenti document documents file files",
            "foglio fogli sheet sheets", "nota note notes", "playlist", "squadra team teams", "calendario calendari calendar calendars",
            "corso corsi course courses", "repository repositories repo repos", "contatto contatti contact contacts", "lista liste list lists elenco elenchi"
        };
        private const string Plainly = "sito|sito web|site|website|web site|pagina|pagina web|page|web page|scheda|tab|voce|sezione|section|menu|link|collegamento|pulsante|bottone|tasto|button|preferito|segnalibro|bookmark|finestra|window|app|programma";
        private static readonly Regex Where = new Regex("^(?:(?<open>" + OpenVerb + ")|(?<go>" + GoVerb + ")|(?<press>" + PressVerb + "))" + To + The +
            "(?: (?<plain>" + Plainly + @")(?= ))?(?: (?<kind>" + String.Join("|", Kinds.SelectMany(k => k.Split(' ')).ToArray()) + @")(?= ))?(?: (?:di|del|della|dei|chiamato|chiamata|named|called|of))?(?: (?:il|lo|la|l|the))? (?<name>.+)$");
        // Words that say how to move and name nothing.
        private static readonly Regex Moves = new Regex(@"^(?:avanti|indietro|giu|su|sotto|sopra|capo|fine|inizio|fondo|cima|destra|sinistra|qui|qua|li|la|next|back|forward|up|down|top|bottom|end|start|here|there|ahead|on|prima|dopo|di prima)\b|" +
            @"\b(?:successiv\w|precedent\w|prossim\w|prim[oa]|second[oa]|terz[oa]|ultim[oa]|previous|first|second|third|last|quest[oa]|quell[oa]|this|that)\b|^\d+$|\d$");
        // Parts of any program or page rather than a site: never searched on the web.
        private static readonly Regex Common = new Regex(@"^(?:impostazion\w|preferenz\w|opzion\w|cronologia|download|scaricati|estension\w|segnalibri|preferiti|home|homepage|profilo|account|notifich\w|menu|aiuto|mail|email|posta|finestra|scheda|pagina|cartella|documento|foglio|tab|window|page|folder|document|sheet|programma|app|" +
            @"settings|preferences|options|history|downloads|extensions|bookmarks|favorites|profile|notifications|help|file|modifica|visualizza|inserisci|strumenti|edit|view|insert|tools)\b");
        private static readonly Regex Beside = new Regex(@"^(?:altr[ieo]|more|opzioni|options|menu|elimina|delete|rimuovi|remove|chiudi|close|modifica|edit|condividi|share|aggiungi|add|rinomina|rename|archivia|archive|disattiva|mute|segna|mark|star|pin|unpin|fissa)\b");
        private static readonly Regex Piece = new Regex(@"\s+[-–—|·•»]\s+|:\s+|\n", RegexOptions.CultureInvariant);

        private static readonly Regex Doing = new Regex(@"^(?:vai|torna|andare|go|passa) (?:a|ad|to) \w+(?:are|ere|ire|arlo|erlo|irlo)\b"); // "vai a dormire"

        internal sealed class Place
        {
            internal string Name = "", Verb = "", Sort = "";
            internal bool Site;  // "il sito", "il preferito": only the web has those.
            internal bool Named; // "il sito", "la scheda": the words say what it is, so it need not be an app.
        }

        // The place a part of the goal names, or null.
        internal static Place Of(string part)
        {
            string words = Intent.CommandText(part);
            var match = Where.Match(words);
            if (!match.Success || Doing.IsMatch(words)) return null;
            string name = match.Groups["name"].Value.Trim();
            if (name.Length < 2 || name.Length > 60 || name.Split(' ').Length > 6 || Moves.IsMatch(name)) return null;
            return new Place { Name = name, Sort = match.Groups["kind"].Value, Named = match.Groups["plain"].Success, Site = OnWeb.IsMatch(match.Groups["plain"].Value),
                Verb = match.Groups["open"].Success ? "open" : match.Groups["go"].Success ? "go" : "press" };
        }

        private static readonly Regex OnWeb = new Regex(@"^(?:sito|sito web|site|website|web site|pagina web|web page|preferito|segnalibro|bookmark)$");

        // 1.13: where Lucy's own browser should go for these words, or null when they are for something else: a program, a part of the
        // window, a place inside the page. browsing: the user is in a web page, so any name is a site; otherwise only what surely is one.
        internal static MiniCommand Own(string goal, Around around, bool browsing)
        {
            var parts = DecisionPlan.Parts(goal);
            var place = Of(parts[0]);
            if (place == null || place.Verb == "press" || place.Sort.Length > 0 || (place.Named && !place.Site)) return null;
            string name = place.Name, url = Web.SiteUrl(parts[0].Trim().TrimEnd('.', '!', '?').Split(' ').Last());
            if (!place.Site && around.Known(name)) return null; // A program of this PC with that name.
            // The browser finds the address: the user's own bookmark first, then the well-known site.
            if (url == null && Web.Known(name) == null && !place.Site && (!browsing || Common.IsMatch(name) || (place.Verb == "open" && around.Near(name)))) return null;
            foreach (string part in parts.Skip(1)) { var next = Of(part); if (next != null && next.Verb != "press" && around.Known(next.Name)) return null; }
            string then = String.Join(Lang.T(" e ", " and "), parts.Skip(1).ToArray());
            return then.Length > 0 ? new MiniCommand("go_to", "place", url ?? name, "then", then) : new MiniCommand("go_to", "place", url ?? name);
        }

        private static readonly Regex Mine = new Regex(@"[\s,]*\b(?:nel|sul|dal|col|con il|in|on|with|from|using) (?:mio|my)(?: own)? browser\b[\s,]*", Plain);
        private static readonly Regex Mention = new Regex(@"\b(?:apri|avvia|open|launch|start|su|con|in|da|dal|nel|sul|usando|on|with|from|using) (?:il |the )?(?:(?:google|microsoft|mozilla) )?(?<b>\w+)", Plain);

        // "vai su Gmail nel mio browser": the user's browser, not Lucy's. The words come back without it.
        internal static bool Theirs(ref string text)
        {
            if (String.IsNullOrEmpty(text) || !Mine.IsMatch(text)) return false;
            text = Mine.Replace(text, " ").Trim();
            return true;
        }

        // Whether the words name one of the PC's browsers as the place to work in.
        internal static bool Names(string text, Func<string, bool> browser)
        {
            return Mention.Matches(text ?? "").Cast<Match>().Any(m => browser(m.Groups["b"].Value));
        }

        // "cerca voli su Chrome": the words without the browser's name at the end.
        internal static string Without(string text, Func<string, bool> browser)
        {
            var last = Regex.Match(text, @"\s+(?:su|con|in|nel|on|with|using)\s+(?:(?:google|microsoft|mozilla)\s+)?(?<b>\w+)[\s.!?]*$", Plain);
            return last.Success && browser(last.Groups["b"].Value) ? text.Substring(0, last.Index) : text;
        }

        // Whether the words say to go to a place that is not simply an app to open or a window to switch to.
        internal static bool Asked(string goal, Around around)
        {
            var parts = DecisionPlan.Parts(goal);
            var first = Of(parts[0]);
            if (first == null || (first.Verb == "press" && parts.Count == 1)) return false;
            foreach (string part in parts)
            {
                var place = Of(part);
                if (place == null) return false;
                if (place.Verb != "press" && !around.Known(place.Name)) return true;
            }
            return false;
        }

        // --- the words before Lucy reads them -----------------------------------------------------------------

        private static readonly Regex Start = new Regex(@"^\s*(?:(?:e|ed|ok|okay|va bene|bene|perfetto|and)[,\s]+)?(?:ora|adesso|poi|quindi|allora|dunque|now|then|next)[,\s]+(?=\S)", Plain);
        private static readonly Regex Polite = new Regex(@"^\s*(?:(?:mi|ci)\s+)?(?:puoi|potresti|riesci a|vorrei|devi|can you|could you|would you)\s+(?:please\s+)?(?=(?:aprire|andare|entrare|visitare|aprirmi|open|go|visit)\b)", Plain);
        private static readonly Regex From = new Regex(@"^\s*(?:da|dal|dalla|su|sul|sulla|in|con|usando|from|in|on|with|using)\s+(?:(?:il|la|the|my)\s+)?(?<rest>\S.*)$", Plain);
        private static readonly Regex By = new Regex(@"^(?<what>\s*(?:" + OpenVerb + "|" + GoVerb + @")\s+.+?)\s+(?:da|dal|su|sul|in|con|from|on|in|with)\s+(?<app>\S+(?:\s\S+)?)(?<more>\s*(?:[,;].*|\s(?:e|ed|poi|and|then)\s.*)?)$", Plain);

        // "ora vai su Gmail" -> "vai su Gmail"; "da Chrome apri Claude" -> "apri Chrome e vai su Claude".
        // find: the app those words name as Windows writes it, or null. browser: whether it opens web pages.
        internal static string Clean(string text, Func<string, string> find, Func<string, bool> browser)
        {
            if (String.IsNullOrEmpty(text)) return text;
            string words = text.Trim();
            var lead = Start.Match(words);
            if (lead.Success)
            {
                string after = words.Substring(lead.Length);
                if (ModelRoute.StartsWithAction(after)) words = after;
                else if (From.IsMatch(after)) // "ora da Chrome vai su Gmail"
                {
                    string inner = Clean(after, find, browser);
                    if (inner != after) return inner;
                }
            }
            words = Polite.Replace(words, "");
            var from = From.Match(words);
            if (from.Success)
            {
                string rest = from.Groups["rest"].Value;
                var ends = Regex.Matches(rest, @"[,\s]+");
                for (int i = 0; i < ends.Count && i < 3; i++)
                {
                    string name = rest.Substring(0, ends[i].Index), what = rest.Substring(ends[i].Index + ends[i].Length), app;
                    if (!ModelRoute.StartsWithAction(what) || (app = find(name)) == null) continue;
                    return Within(app, what, browser);
                }
            }
            var by = By.Match(words);
            if (by.Success)
            {
                string app = find(by.Groups["app"].Value);
                if (app != null) return Within(app, by.Groups["what"].Value.Trim() + by.Groups["more"].Value, browser);
            }
            return words;
        }

        private static readonly Regex Opens = new Regex(@"^(?:apri|aprimi|aprire|visita|open|visit)\s+", Plain);

        private static string Within(string app, string what, Func<string, bool> browser)
        {
            // Inside a browser "apri Claude" is a page, not the program of the same name.
            if (browser(app)) what = Opens.Replace(what, m => m.Value.StartsWith("o", StringComparison.OrdinalIgnoreCase) || m.Value.StartsWith("visit ", StringComparison.OrdinalIgnoreCase) ? "go to " : "vai su ");
            return (Lang.English ? "open " : "apri ") + app + (Lang.English ? " and " : " e ") + what;
        }

        // --- the next step --------------------------------------------------------------------------------------

        private const int Patience = 4, SitePatience = 2, MailPatience = 6; // Looks at a page that is still loading.

        internal static Step Next(PlanRequest request, Around around)
        {
            bool en = request.English;
            var history = request.History.ToList();
            var parts = DecisionPlan.Parts(request.Goal);
            bool reached = false;
            for (int i = 0; i < parts.Count; i++)
            {
                string part = parts[i], mail = String.Join(", ", parts.Skip(i).ToArray());
                if (Requests.Kind(Intent.Normalize(part)) == "draft" && (reached || around.Browser)) return Compose(request, Send.Replace(mail, ""), history) ?? Rest(parts, i, history);
                var place = Of(part);
                if (place == null) return Rest(parts, i, history);
                if (place.Verb != "press" && place.Sort.Length == 0 && !place.Named && around.Known(place.Name) && !(place.Verb == "go" && around.Browser && Find(place, request.Items, around, !reached).Count > 0))
                {
                    // An app of this PC.
                    int opened = history.FindIndex(h => Went(h, place.Name));
                    if (opened >= 0) { history.RemoveRange(0, opened + 1); continue; }
                    if (Typing.SameApp(place.Name, request.App, "")) continue;
                    return Open(place.Name, en);
                }
                // Already pressed or opened for this task.
                int done = history.FindIndex(h => Reached(h, place, around, !reached));
                if (done >= 0) { history.RemoveRange(0, done + 1); reached = true; continue; }
                bool site = !reached && place.Sort.Length == 0 && place.Verb != "press" && !Common.IsMatch(place.Name);
                if (site && around.Browser && Showing(around.Title, place.Name)) { reached = true; continue; }
                var found = Find(place, request.Items, around, site);
                bool worked;
                string failed = history.LastOrDefault(h => DecisionPlan.Pressed(h, out worked) != null && !worked);
                if (found.Count > 0 && failed != null) found.RemoveAll(f => failed.StartsWith("pressed " + f.Role + " " + f.Name + ":", StringComparison.Ordinal));
                if (found.Count == 1) return Pick(found[0], en);
                if (found.Count > 1)
                    return Say("answer", (en ? "I see more than one: " : "Ne vedo più di uno: ") + String.Join(en ? " or " : " oppure ", found.Take(3).Select(f => f.Name).ToArray()) + (en ? ". Which one?" : ". Quale apro?"));
                int waits = 0;
                while (waits < history.Count && history[history.Count - 1 - waits].StartsWith("waited", StringComparison.Ordinal)) waits++;
                bool moving = reached || history.Count > waits;
                if (moving && waits == 0) return Wait(en);
                if (place.Sort.Length > 0)
                {
                    // Not on screen: the section where things of this kind are, once.
                    var section = Section(place.Sort, request.Items);
                    if (section != null && !history.Any(h => h.StartsWith("pressed " + section.Role + " " + section.Name, StringComparison.Ordinal))) return Pick(section, en);
                }
                if (moving && waits < (site ? SitePatience : Patience)) return Wait(en);
                if (!site) return Rest(parts, i, history);
                if (place.Verb == "open" && around.Near(place.Name)) return Open(place.Name, en);
                if (!around.Browser) return new Step { Kind = Kind.Browser, Name = place.Name, Goal = String.Join(", ", parts.Skip(i + 1).ToArray()) };
                // A new tab always shows the bookmarks, also when the bar is hidden on the other pages.
                if (!request.History.Any(h => h.StartsWith("pressed ctrl+t", StringComparison.Ordinal) || h.StartsWith("opened ", StringComparison.Ordinal)))
                {
                    var tab = Say("keys", en ? "I open a new tab and look at the bookmarks." : "Apro una nuova scheda e guardo i preferiti.");
                    tab.Plan["keys"] = "ctrl+t";
                    return tab;
                }
                return new Step { Kind = Kind.Search, Name = place.Name, Goal = String.Join(", ", parts.Skip(i + 1).ToArray()) };
            }
            return Say("done", en ? "Here we are." : "Eccoci.");
        }

        private static Step Rest(List<string> parts, int from, List<string> history)
        {
            return new Step { Kind = Kind.Model, Goal = String.Join(", ", parts.Skip(from).ToArray()), History = history };
        }

        // "opened Gmail" and "switched to Gmail": the last also when the user did it.
        private static bool Went(string line, string name)
        {
            var match = Regex.Match(line, @"^(?:opened|switched to|asked the user to (?:open|switch to)) (?<n>[^:]+)");
            return match.Success && Typing.SameApp(name, match.Groups["n"].Value, "");
        }

        private static bool Reached(string line, Place place, Around around, bool site)
        {
            if (Went(line, place.Name)) return true;
            bool worked;
            string what = DecisionPlan.Pressed(line, out worked);
            if (what == null || !worked) return false;
            int space = what.IndexOf(' ');
            return space > 0 && Score(place.Name, what.Substring(0, space), what.Substring(space + 1), site && place.Sort.Length == 0) > 0;
        }

        // The page in front is the site itself: "Posta in arrivo - Gmail", not a search about it.
        private static bool Showing(string title, string name)
        {
            var pieces = Piece.Split(title ?? "").Select(Intent.Normalize).Where(p => p.Length > 0).ToList();
            if (pieces.Count > 1 && Regex.IsMatch(pieces[pieces.Count - 1], @"\b(?:chrome|edge|firefox|opera|brave|vivaldi|browser)\b")) pieces.RemoveAt(pieces.Count - 1);
            return pieces.Count > 0 && pieces[pieces.Count - 1] == Intent.Normalize(name);
        }

        // The controls that carry the name. Several only when they are equally good and differ.
        private static List<PlanRequest.Item> Find(Place place, List<PlanRequest.Item> items, Around around, bool site)
        {
            double best = 0;
            var found = new List<PlanRequest.Item>();
            foreach (var item in items)
            {
                if (!item.Enabled) continue;
                double score = Score(place.Name, item.Role, item.Name, site && place.Sort.Length == 0);
                if (score < 3 && !around.Browser && place.Sort.Length == 0) continue; // In a program a button is called by its name.
                if (score <= 0 || score < best - .001) continue;
                if (score > best + .001) { found.Clear(); best = score; }
                if (!found.Any(f => Intent.Normalize(f.Name) == Intent.Normalize(item.Name))) found.Add(item);
            }
            return found;
        }

        private static readonly string[] Presses = { "button", "link", "tab", "menuitem", "listitem", "treeitem", "splitbutton", "radio" };

        // How well a control is called as the place; 0 when it is not. site: a page's own links only count when they are
        // called exactly so, because a list of results names every site.
        internal static double Score(string name, string role, string label, bool site)
        {
            if (Array.IndexOf(Presses, role) < 0) return 0;
            string x = Intent.Normalize(name), n = Intent.Normalize(label);
            if (x.Length == 0 || n.Length == 0) return 0;
            bool bar = role == "button" || role == "tab" || role == "splitbutton";
            if (n == x) return 3 + (role == "tab" ? .2 : bar ? .1 : 0);
            if (Beside.IsMatch(n)) return 0;
            if (Regex.IsMatch(n, "^" + Regex.Escape(x) + @"(?: \d+)+$")) return 2.8; // "Bozze 3"
            var pieces = Piece.Split(label).Select(Intent.Normalize).ToList();
            // A tab ends with the name of its site: "gmail - Cerca con Google" is a search.
            if (site && role == "tab" ? pieces[pieces.Count - 1] == x : pieces.Contains(x)) return !site || bar ? 2.4 + (role == "tab" ? .2 : 0) : 0;
            if (site && role == "tab" && pieces.Count > 1) return 0;
            if (!(" " + n + " ").Contains(" " + x + " ")) return 0;
            int extra = n.Split(' ').Length - x.Split(' ').Length;
            bool first = n.StartsWith(x + " ", StringComparison.Ordinal);
            if (site) return bar && first && extra <= 2 ? 2 - .1 * extra : 0;
            return Math.Max(.2, (first ? 1.8 : 1.4) - .05 * Math.Min(extra, 12));
        }

        private static PlanRequest.Item Section(string sort, List<PlanRequest.Item> items)
        {
            string line = Kinds.First(k => (" " + k + " ").Contains(" " + sort + " "));
            var names = line.Split(' ');
            return items.FirstOrDefault(i => i.Enabled && Array.IndexOf(Presses, i.Role) >= 0 && names.Contains(Regex.Replace(Intent.Normalize(i.Name), @"^(?:i|le|gli|tutti i|tutte le|all|my|miei|mie) ", "")));
        }

        // --- a mail in the window that is open ---------------------------------------------------------------

        private static readonly Regex Send = new Regex(@"[\s,;]+(?:(?:e|ed|poi|and|then)\s+)*(?:inviala|mandala|spediscila|invia|manda|send(?: it)?)\s*[.!]?\s*$", Plain);
        private static readonly Regex New = new Regex(@"^(?:scrivi|componi|nuov[oa](?: (?:messaggio|mail|email|e mail|posta))?|scrivi (?:un )?(?:nuovo )?(?:messaggio|una mail|una email)|crea (?:messaggio|mail|email)|compose|new(?: (?:message|mail|email|e mail))?|write|compose (?:mail|email|message))$");
        private static readonly Regex BodyField = new Regex(@"^(?:(?:corpo|testo|contenuto)(?: (?:del|della|dell))?(?: (?:messaggio|mail|email|e mail))?|(?:message|email|mail) (?:body|text|content)|body)\b");
        private static readonly Regex SubjectField = new Regex(@"^(?:oggetto|subject|aggiungi (?:un )?oggetto|add (?:a )?subject)\b");

        // Null when nothing here looks like a mail to write.
        private static Step Compose(PlanRequest request, string mail, List<string> history)
        {
            bool en = request.English;
            var edits = request.Items.Where(i => i.Enabled && i.Role == "edit").ToList();
            var body = edits.FirstOrDefault(i => BodyField.IsMatch(Intent.Normalize(i.Name)));
            Func<Regex, bool> typed = field => history.Any(h => {
                var match = Regex.Match(h, @"^typed \d+ characters into edit (?<n>.+)$");
                return match.Success && field.IsMatch(Intent.Normalize(match.Groups["n"].Value));
            });
            if (typed(BodyField))
                return Say("done", en ? "The email is written. Check it, add the recipient and send it yourself." : "La mail è scritta. Controllala, metti il destinatario e inviala tu.");
            if (body != null)
            {
                var subject = edits.FirstOrDefault(i => SubjectField.IsMatch(Intent.Normalize(i.Name)));
                return new Step { Kind = Kind.Compose, Mail = mail, Body = body.Id, Subject = subject == null || typed(SubjectField) ? null : subject.Id };
            }
            var start = request.Items.FirstOrDefault(i => i.Enabled && Array.IndexOf(Presses, i.Role) >= 0 && New.IsMatch(Intent.Normalize(i.Name)));
            if (start != null && !history.Any(h => h.StartsWith("pressed " + start.Role + " " + start.Name, StringComparison.Ordinal))) return Pick(start, en);
            int waits = 0;
            while (waits < history.Count && history[history.Count - 1 - waits].StartsWith("waited", StringComparison.Ordinal)) waits++;
            return waits < MailPatience && (history.Count > waits || request.History.Count > history.Count) ? Wait(en) : null;
        }

        internal static Step Type(string id, string text, bool subject, bool en)
        {
            var step = Say("type", subject ? (en ? "I write the subject." : "Scrivo l’oggetto.") : (en ? "I write the message." : "Scrivo il messaggio."));
            step.Plan["text"] = text;
            step.Plan["target"] = id;
            return step;
        }

        private static Step Wait(bool en) { return Say("wait", en ? "The page is loading…" : "La pagina si sta caricando…"); }

        private static Step Open(string app, bool en)
        {
            var step = Say("open", (en ? "Opening " : "Apro ") + app + ".");
            step.Plan["app"] = app;
            return step;
        }

        private static Step Pick(PlanRequest.Item item, bool en)
        {
            var step = Say("invoke", (en ? "I press “" : "Premo «") + item.Name + (en ? "”." : "»."));
            step.Plan["target"] = item.Id;
            step.Plan["confidence"] = "high";
            return step;
        }

        private static Step Say(string action, string say)
        {
            return new Step { Kind = Kind.Plan, Plan = MiniJson.Map("action", action, "say", PlanRequest.Line(say, PlanRequest.MaxSay)) };
        }
    }
}
