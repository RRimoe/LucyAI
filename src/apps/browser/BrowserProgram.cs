using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Browser
{
    // Lucy's own browser: a few tabs beside her, on the engine Windows already has. The user's Chrome, with its accounts, stays
    // where it is and Lucy keeps working in it as before (Reach.cs).
    internal sealed class BrowserProgram : MiniProgram
    {
        internal override string Id { get { return "browser"; } }
        internal override string Name { get { return "Browser"; } }
        internal override string[] Words { get { return new[] { "browser di lucy", "tuo browser", "lucy browser", "your browser" }; } }
        internal override string About { get { return "Lucy's own web browser: open sites, search the web, use web pages"; } }
        internal override string[] Examples
        {
            get
            {
                return new[] { Lang.T("apri il tuo browser", "open your browser"), Lang.T("cerca voli per Palermo nel tuo browser", "search flights to Palermo in your browser"),
                    Lang.T("nel tuo browser vai su wikipedia.org", "in your browser go to wikipedia.org") };
            }
        }

        private static MiniAction Do(string id, string it, string en, MiniRisk risk, bool opens, params MiniParam[] values)
        {
            return new MiniAction { Id = id, It = it, En = en, Risk = risk, Opens = opens, Params = values };
        }

        private static MiniParam Value(string name, string about, bool required = true, params string[] choices)
        {
            return new MiniParam { Name = name, About = about, Required = required, Choices = choices.Length > 0 ? choices : null };
        }

        private static readonly MiniAction[] All = {
            Do("open_browser", "Apre il browser di Lucy", "open Lucy's browser without a page", MiniRisk.Read, true),
            Do("go_to", "Va su un sito, un preferito o un link", "go to a web site, a bookmark or a section of the page by its name", MiniRisk.Read, true,
                Value("place", "name or address of the site"), Value("then", "what to do after arriving there, in the user's words", false)),
            Do("search_web", "Cerca sul web", "search the web for something", MiniRisk.Read, true, Value("query", "what to search for")),
            Do("import_data", "Porta qui preferiti e cronologia di un altro browser", "import bookmarks and history from Chrome or Edge", MiniRisk.Read, true),
            Do("back", "Torna alla pagina di prima", "go back to the previous page", MiniRisk.Read, false),
            Do("forward", "Va alla pagina dopo", "go forward to the next page", MiniRisk.Read, false),
            Do("reload", "Ricarica la pagina", "reload this page", MiniRisk.Read, false),
            Do("new_tab", "Apre una scheda", "open a new empty tab", MiniRisk.Read, false),
            Do("switch_tab", "Passa a un’altra scheda", "switch to another open tab", MiniRisk.Read, false, Value("name", "words of the tab's title, or its number")),
            Do("close_tab", "Chiude una scheda", "close a tab", MiniRisk.Edit, false, Value("name", "words of the tab's title; empty for the one in front", false)),
            Do("scroll", "Scorre la pagina", "scroll the page up or down", MiniRisk.Read, false, Value("direction", "up or down", true, "up", "down")),
            Do("add_bookmark", "Aggiunge la pagina ai preferiti", "add this page to the bookmarks", MiniRisk.Edit, false),
            Do(MiniApps.Press, "Preme un pulsante o un link della pagina", "press a button or a link of the page", MiniRisk.Edit, false, Value("id", "id or name of the control")),
            Do(MiniApps.TypeText, "Scrive in un campo della pagina", "type text into a field of the page", MiniRisk.Edit, false,
                Value("id", "id or name of the field"), Value("text", "the text to type")),
            Do("press_enter", "Preme Invio nel campo in cui si è scritto", "press Enter in the field just typed, to start its search", MiniRisk.Edit, false)
        };
        internal override MiniAction[] Actions { get { return All; } }

        internal override MiniView Create(IMiniHost host)
        {
            BrowserEngine.Load(); // The pane names the engine's types: its libraries must be findable first.
            return Make(host);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static MiniView Make(IMiniHost host) { return new BrowserPane(host); }

        // --- phrases -------------------------------------------------------------------------------------------------------------

        private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string Mine = @"(?:(?:tuo|il tuo) browser|browser di lucy|lucy browser|your(?: own)? browser|lucy['’]?\s?s browser)";
        private static readonly Regex Start = new Regex(@"^(?:apri|aprimi|avvia|mostra|mostrami|open|start|show|show me) (?:il |the )?" + Mine + "$", Plain);
        private static readonly Regex Lead = new Regex(@"^(?:(?:apri|avvia|open|start) (?:il |the )?" + Mine + @"(?: e| and|,)(?: poi| then)?|(?:nel|col|con il|dal|in|with|from) " + Mine + @",?) (?<rest>.+)$", Plain);
        private static readonly Regex Tail = new Regex(@"^(?<rest>.+?),? (?:nel|sul|col|con il|dal|in|with|on) " + Mine + "$", Plain);
        private static readonly Regex Imports = new Regex(@"^(?:importa|copia|porta|trasferisci|import|copy|bring|transfer)(?: qui| over)? (?:(?:i|la|tutti i|my|the|all my) )?(?:miei |mia )?(?:preferiti|segnalibri|cronologia|dati|bookmarks|favou?rites|history|data)(?: (?:e|and) (?:(?:la|i|my|the) )?(?:preferiti|cronologia|bookmarks|favou?rites|history))? (?:da|di|from|dal|del) (?:(?:google|microsoft|mio|my) )?(?:chrome|edge|brave|browser)$", Plain);
        private static readonly Regex Hello = new Regex(@"^(?:(?:ehi|ciao|hey|ok|okay)[ ,]+)?(?:lucy[ ,]+)?(?:(?:per favore|please|ora|adesso|now)[ ,]+)?", Plain);
        private static readonly Regex Bye = new Regex(@"[ ,]+(?:per favore|please|grazie|thanks)$", Plain);
        private static readonly Regex Can = new Regex(@"^(?:(?:mi )?(?:puoi|potresti)|(?:can|could) you) (?:(?<inf>andare|aprire|cercare) )?", Plain);

        private static readonly Tuple<Regex, string>[] Simple = {
            One(@"(?:vai |torna |torna alla pagina )?indietro|(?:torna )?alla pagina (?:di prima|precedente)|torna alla pagina (?:di prima|precedente)|(?:go )?back|(?:go to the )?previous page", "back"),
            One(@"(?:vai )?avanti|vai alla pagina (?:dopo|successiva)|(?:go )?forward", "forward"),
            One(@"(?:ricarica|aggiorna)(?: (?:la |questa )?pagina)?|(?:reload|refresh)(?: (?:the |this )?page)?", "reload"),
            One(@"(?:apri |apri una |aprimi una )?nuova scheda|(?:open )?(?:a )?new tab", "new_tab"),
            One(@"chiudi (?:la |questa )?scheda|close (?:the |this )?tab", "close_tab"),
            One(@"(?:aggiungi|metti|salva)(?: (?:la |questa )?pagina| questo sito| il sito)? (?:ai|tra i|nei) preferiti|(?:add|save)(?: this(?: page| site)?)? (?:to|in) (?:the |my )?(?:bookmarks|favorites|favourites)|bookmark this(?: page)?", "add_bookmark"),
            One(@"(?:premi|press|dai) (?:il tasto )?(?:invio|enter)", "press_enter")
        };
        private static Tuple<Regex, string> One(string words, string action) { return Tuple.Create(new Regex("^(?:" + words + ")$", Plain), action); }

        private static readonly Regex Scrolls = new Regex(@"^(?:(?:scorri|vai|scendi|sali)(?: (?:più |piu )?(?<w>giù|giu|su|in basso|in alto|sotto|sopra))?|scroll(?: (?<w>down|up))?)(?: (?:la|nella|the) (?:pagina|page))?$", Plain);
        private static readonly Regex Switches = new Regex(@"^(?:passa|vai|torna|switch|go)(?: back)? (?:alla|a|to)(?: the| my)? (?:scheda|tab)(?: (?:di|del|della|numero|number))? (?<n>.+)$|^(?:switch|go) to (?:the )?(?<n>.+) tab$", Plain);
        private static readonly Regex Closes = new Regex(@"^(?:chiudi la scheda|close the tab)(?: (?:di|del|della|numero|number))? (?<n>.+)$|^close the (?<n>.+) tab$", Plain);
        private static readonly Regex Types = new Regex(@"^(?:scrivi|digita|inserisci|type|write|enter) [«“""]?(?<t>.+?)[»”""]? (?:nel campo|nella casella|nel riquadro|in the|into the|into|in the field|in the box) [«“""]?(?<n>.+?)[»”""]?(?: field| box)?$", Plain);
        private static readonly Regex Chooses = new Regex(@"^(?:scegli|seleziona|choose|select) [«“""]?(?<t>.+?)[»”""]? (?:nell['’]elenco|nel menu|dal menu|dall['’]elenco|in the list|from the list|from the menu) [«“""]?(?<n>.+?)[»”""]?$", Plain);
        private static readonly Regex Presses = new Regex(@"^(?:premi|clicca(?: su)?|fai clic su|press|click(?: on)?)(?: (?:il|la|lo|sul|sulla|the|on the))?(?: (?:pulsante|bottone|tasto|link|collegamento|button))? [«“""]?(?<n>.+?)[»”""]?(?: button| link)?$", Plain);
        private static readonly Regex Search = new Regex(@"^(?:cerca|cercami|googla|google|search|search for|look up)(?: (?:su internet|online|sul web|su google|the web for|the web|online for))? (?<q>.+?)(?: (?:su internet|online|sul web|su google|on the web|on google))?$", Plain);
        private static readonly Regex NotWeb = new Regex(@"\b(?:file|cartell\w|document\w|foto|folders?|documents?|photos?|e dimmi|and tell me|(?:nella|in questa|in the|on this) (?:pagina|page))\b", Plain);
        private static readonly Regex Visits = new Regex(@"^(?:apri|aprimi|open|visita|visit)(?: (?:il|la|l|the|my))?(?: (?<sort>sito|preferito|segnalibro|pagina|site|website|bookmark|page))?(?: (?:di|del|della|of))? (?<n>.+)$", Plain);

        internal override MiniCommand Read(string text, bool open)
        {
            string s = Regex.Replace((text ?? "").Trim(), @"\s+", " ");
            if (s.Length == 0 || s.Length > 500) return null;
            s = Bye.Replace(Regex.Replace(Hello.Replace(s, ""), @"[.!?]+$", ""), "");
            var can = Can.Match(s);
            if (can.Success)
            {
                string verb = can.Groups["inf"].Value.ToLowerInvariant();
                s = (verb == "andare" ? "vai " : verb == "aprire" ? "apri " : verb == "cercare" ? "cerca " : "") + s.Substring(can.Length);
            }
            if (Start.IsMatch(s)) return new MiniCommand("open_browser");
            if (Imports.IsMatch(s)) return new MiniCommand("import_data");
            var named = Lead.Match(s);
            if (!named.Success) named = Tail.Match(s);
            // Closed, it answers only when it is called by name: "vai su Gmail" belongs to the user's own browser.
            if (!named.Success && !open) return null;
            if (named.Success) s = named.Groups["rest"].Value.Trim();

            if (open)
            {
                foreach (var one in Simple) if (one.Item1.IsMatch(s)) return new MiniCommand(one.Item2);
                Match match;
                if ((match = Scrolls.Match(s)).Success && (match.Groups["w"].Success || !Regex.IsMatch(s, "^vai", Plain)))
                    return new MiniCommand("scroll", "direction", Regex.IsMatch(s, @"\b(?:su|in alto|sopra|up|sali)\b", Plain) ? "up" : "down");
                if ((match = Switches.Match(s)).Success) return new MiniCommand("switch_tab", "name", match.Groups["n"].Value);
                if ((match = Closes.Match(s)).Success) return new MiniCommand("close_tab", "name", match.Groups["n"].Value);
                if ((match = Types.Match(s)).Success || (match = Chooses.Match(s)).Success)
                    return new MiniCommand(MiniApps.TypeText, "id", match.Groups["n"].Value, "text", match.Groups["t"].Value);
                if ((match = Presses.Match(s)).Success) return new MiniCommand(MiniApps.Press, "id", match.Groups["n"].Value);
            }
            var search = Search.Match(s);
            if (search.Success && !NotWeb.IsMatch(s)) return new MiniCommand("search_web", "query", search.Groups["q"].Value);
            return Going(s, named.Success);
        }

        private static MiniCommand Going(string s, bool named)
        {
            var parts = DecisionPlan.Parts(s);
            string then = String.Join(Lang.T(" e ", " and "), parts.Skip(1).ToArray());
            string place = null;
            var opens = Visits.Match(parts[0]);
            if (opens.Success)
            {
                string name = opens.Groups["n"].Value;
                // "apri Excel" is a program of the PC, unless the words say it is a site.
                if (named || opens.Groups["sort"].Success || Web.SiteUrl(name) != null) place = name;
            }
            else
            {
                string address = parts[0].Split(' ').Last();
                var to = Reach.Of(parts[0]);
                if (Regex.IsMatch(parts[0], @"^(?:vai|andiamo|portami|go|take me|naviga)\b.* \S+$", Plain) && Web.SiteUrl(address) != null) place = address;
                else if (to != null && to.Verb == "go") place = to.Sort.Length > 0 ? to.Sort + " " + to.Name : to.Name;
            }
            if (place == null) return null;
            return then.Length > 0 ? new MiniCommand("go_to", "place", place, "then", then) : new MiniCommand("go_to", "place", place);
        }
    }
}
