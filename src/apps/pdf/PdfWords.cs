using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Pdf
{
    // The phrases the viewer understands without a model.
    internal static class PdfWords
    {
        internal const string Latest = "#latest"; // The newest PDF of the user's folders.

        private const RegexOptions Raw = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Lead = new Regex(@"^\W*(?:(?:ehi|ciao|hey|hi|hello|ok|okay)\W+)?(?:(?:lucy|luci|lusi)\b\W*)?(?:(?:per favore|please|puoi|potresti|can you|could you)\W+)?", Raw);
        private static readonly Regex Tail = new Regex(@"[\s,]*(?:per favore|please)?[\s.!?]*$", Raw);
        private const string OpenVerb = @"(?:apri(?:mi)?|aprire|mostra(?:mi)?|fammi vedere|leggi(?:mi)?|open|show me|view)";
        private static readonly Regex OpenLatest = new Regex(@"^" + OpenVerb + @"\s+(?:l['’]\s*ultimo|il\s+mio\s+ultimo|il\s+più\s+recente|the\s+latest|the\s+last|my\s+latest|the\s+newest)\s+(?:file\s+)?pdf(?:\s+(?:scaricato|downloaded|che ho scaricato|i downloaded))?$", Raw);
        private static readonly Regex OpenNamed = new Regex(@"^" + OpenVerb + @"\s+(?:(?:il|un|lo|questo|the|a|my)\s+)?(?:(?:mio|file|documento|document)\s+)*pdf\s+(?:file\s+)?(?:(?:chiamato|di nome|che si chiama|named|called|del|della|dello|dei|delle|di|con|of|about)\s+|dell['’]\s*)?(?<name>.+)$", Raw);
        // "open the contract PDF"
        private static readonly Regex OpenBefore = new Regex(@"^(?:open|show me|show)\s+(?:(?:the|my|a)\s+)?(?<name>(?!(?:new|another|this|that|latest|last|newest|file)\b).+?)\s+pdf(?:\s+file)?$", Raw);
        private static readonly Regex OpenFile = new Regex(@"^" + OpenVerb + @"\s+(?:(?:il|un|lo|la|the|a|my)\s+)?(?:(?:file|documento|document)\s+)?(?<name>.+\.pdf)$", Raw);
        private static readonly Regex Choose = new Regex(@"^(?:apri|aprimi|open|scegli|choose)\s+(?:(?:un|un altro|il|a|an|another|the)\s+)?(?:file\s+)?pdf$", Raw);
        private static readonly Regex OtherPlace = new Regex(@"\b(?:in|nel|nella|con|su|with|using)\s+(?:acrobat|adobe|adobe reader|edge|chrome|browser|firefox|word|the browser)$", Raw);

        private const string Page = @"(?:pagina|pag|page)";
        private static readonly Regex GoTo = new Regex(@"^(?:(?:vai|va|torna|portami|salta|passa|mostrami|mostra|apri|go|jump|turn|show me|back|go back)\s+)?(?:(?:alla|a|to|la|the)\s+)*" + Page + @"\s+(?:numero\s+|number\s+)?(?<n>\w+)$");
        private static readonly Regex Nth = new Regex(@"^(?:(?:vai|torna|portami|salta|mostrami|go|jump|show me)\s+)?(?:(?:alla|a|to|la|the)\s+)*(?<n>\w+)\s+" + Page + "$");
        private static readonly Regex Next = new Regex(@"^(?:(?:vai|passa|go)\s+)?(?:(?:alla|a|to|la|the)\s+)*(?:(?:prossima|next|following)\s+" + Page + "|" + Page + @"\s+(?:successiva|seguente|dopo|avanti)|avanti|gira pagina|volta pagina|cambia pagina)$");
        private static readonly Regex Previous = new Regex(@"^(?:(?:vai|torna|go|go back)\s+)?(?:(?:alla|a|to|la|the)\s+)*(?:(?:previous|precedente)\s+" + Page + "|" + Page + @"\s+(?:precedente|prima|indietro)|indietro(?: di una pagina)?)$");
        private static readonly Regex First = new Regex(@"^(?:(?:vai|torna|portami|go|go back)\s+)?(?:(?:alla|all|a|to|la|the)\s+)*(?:prima pagina|first page|inizio(?: del (?:pdf|documento))?|beginning(?: of the (?:pdf|document))?)$");
        private static readonly Regex Last = new Regex(@"^(?:(?:vai|portami|go)\s+)?(?:(?:alla|all|a|to|l|the)\s+)*(?:ultima pagina|last page|fine del (?:pdf|documento)|end of the (?:pdf|document))$");

        private const string Here = @"(?:\s+(?:(?:qui|qua)?\s*(?:nel|in questo|nel mio|in the|in this)\s+(?:pdf|documento|document|file|testo|text)|qui|qua|here))";
        private static readonly Regex Search = new Regex(@"^(?:cerca(?:mi)?|trova(?:mi)?|dove (?:si )?parla (?:di|del|della)|search(?: for)?|find|look for)\s+(?:(?:la|le)\s+(?:parola|parole|frase)\s+|the\s+(?:word|words|phrase)\s+)?(?<q>.+?)(?<here>" + Here + @")?$", Raw);
        private static readonly Regex Outside = new Regex(@"\b(?:internet|web|google|rete|online|youtube|wikipedia|gmail|amazon|chrome|pc|computer)\b", Raw);
        private static readonly Regex NextHit = new Regex(@"^(?:(?:il|the)\s+)?(?:(?:prossimo|next)\s+(?:risultato|result|match)|(?:risultato|occorrenza)\s+(?:successivo|successiva)|cerca ancora|find next)$");
        private static readonly Regex PreviousHit = new Regex(@"^(?:(?:il|the)\s+)?(?:(?:previous)\s+(?:result|match)|(?:risultato|occorrenza)\s+precedente|find previous)$");

        private static readonly Regex ZoomTo = new Regex(@"^(?:(?:metti|imposta|porta|fai|set)\s+)?(?:lo\s+|the\s+)?(?:zoom|ingrandisci|ingrandimento|zoomma)\s+(?:(?:al|a|to|del|at)\s+)*(?<n>\d{2,3})(?:\s*(?:%|per ?cento|percent))?$", Raw);
        private static readonly Regex Bigger = new Regex(@"^(?:ingrandisci(?: (?:la pagina|il pdf|il documento|ancora|di piu))?|zoom(?: in| avanti)?|piu grande|aumenta lo zoom|bigger|zoom in more)$");
        private static readonly Regex Smaller = new Regex(@"^(?:rimpicciolisci(?: (?:la pagina|il pdf|il documento|ancora|di piu))?|zoom (?:out|indietro)|piu piccolo|riduci lo zoom|diminuisci lo zoom|smaller)$");
        private static readonly Regex Wide = new Regex(@"^(?:(?:adatta|allarga)(?: la pagina)? alla (?:larghezza|finestra)|fit (?:to )?(?:the )?width|larghezza pagina)$");
        private static readonly Regex Entire = new Regex(@"^(?:(?:mostra(?:mi)? |fammi vedere |show (?:me )?)?(?:la |the )?(?:pagina intera|tutta la pagina|whole page)|adatta la pagina|fit (?:to )?(?:the )?page)$");

        private static readonly Regex Print = new Regex(@"^(?:stampa(?:lo|mi)?|print(?: it)?)(?:\s+(?:il|questo|the|this)?\s*(?:pdf|documento|document|file))?$");
        private static readonly Regex CopyPage = new Regex(@"^(?:copia|copy)(?: il testo della| the text of)?(?: la| questa| the| this)? (?:pagina|page)$");
        private static readonly Regex CopyAll = new Regex(@"^(?:copia tutto(?: il (?:testo|documento|pdf))?|copia (?:il )?testo(?: del (?:pdf|documento))?|copy (?:everything|all(?: the)?(?: text)?|the text))$");
        private static readonly Regex CopyPicked = new Regex(@"^(?:copia(?:lo|la)?|copia (?:la selezione|il testo selezionato)|copy(?: it| the selection| the selected text)?)$");
        private static readonly Regex ReadPage = new Regex(@"^(?:leggi(?:mi)?|read(?: me)?)(?: (?:la|questa|il testo della|the|this))? " + Page + @"(?: (?:numero |number )?(?<n>\w+))?$");
        private static readonly Regex Asks = new Regex(@"^(?:(?:mi )?(?:dici|dimmi|sai dirmi|tell me)\s+)?(?:cosa|che cosa|che|quanto|quanti|quanta|quante|quando|dove|chi|quale|quali|come|perch[eé]|what|how|when|where|who|which|why|c['’]è scritto|does)\b", Raw);
        private static readonly Regex AboutThis = new Regex(@"\b(?:(?:nel|del|dal|il|questo|in questo|di questo|secondo il|in the|the|this|from the)\s+(?:pdf|documento|document))\b", Raw);
        // "Di cosa parla?" is a summary: Lucy makes it from the whole text.
        private static readonly Regex Whole = new Regex(@"^(?:(?:di (?:che )?cosa|di che) (?:parla|tratta)|what is (?:the|this) (?:pdf|document) about|(?:che )?(?:cosa|che) (?:dice|c['’]è scritto (?:in|nel))\s*(?:il|questo)?\s*(?:pdf|documento)$|what does (?:the|this) (?:pdf|document) say$)", Raw);

        private static readonly string[][] Numbers = {
            new[] { "un", "uno", "una", "one", "prima", "first" }, new[] { "due", "two", "seconda", "second" }, new[] { "tre", "three", "terza", "third" },
            new[] { "quattro", "four", "quarta", "fourth" }, new[] { "cinque", "five", "quinta", "fifth" }, new[] { "sei", "six", "sesta", "sixth" },
            new[] { "sette", "seven", "settima", "seventh" }, new[] { "otto", "eight", "ottava", "eighth" }, new[] { "nove", "nine", "nona", "ninth" },
            new[] { "dieci", "ten", "decima", "tenth" }, new[] { "undici", "eleven" }, new[] { "dodici", "twelve" }, new[] { "tredici", "thirteen" },
            new[] { "quattordici", "fourteen" }, new[] { "quindici", "fifteen" }, new[] { "sedici", "sixteen" }, new[] { "diciassette", "seventeen" },
            new[] { "diciotto", "eighteen" }, new[] { "diciannove", "nineteen" }, new[] { "venti", "twenty" }
        };

        internal static int Number(string word)
        {
            int n;
            if (Int32.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n > 0 && n < 100000 ? n : 0;
            for (int i = 0; i < Numbers.Length; i++) if (Array.IndexOf(Numbers[i], word) >= 0) return i + 1;
            return 0;
        }

        internal static MiniCommand Read(string text, bool open)
        {
            string raw = Tail.Replace(Lead.Replace((text ?? "").Trim(), "", 1), "", 1).Trim();
            if (raw.Length == 0 || raw.Length > 400) return null;
            if (OpenLatest.IsMatch(raw)) return new MiniCommand(MiniApps.OpenFile, "path", Latest);
            if (Choose.IsMatch(raw)) return new MiniCommand("choose_file");
            if (!OtherPlace.IsMatch(raw))
            {
                // "leggi il pdf contratto e dimmi quanto costa" is more than opening it.
                var named = OpenFile.Match(raw);
                if (!named.Success) named = OpenNamed.Match(raw);
                if (!named.Success) named = OpenBefore.Match(raw);
                string name = named.Success ? named.Groups["name"].Value.Trim().Trim('"', '«', '»', '“', '”', '\'').Trim() : "";
                if (name.Length > 0 && !Regex.IsMatch(name, @"\s(?:e|and|poi|then)\s+(?:poi\s+)?(?:dimmi|cerca|trova|vai|riassum\w*|stampa\w*|leggi\w*|copia\w*|mostra\w*|tell|find|go|search|summari\w*|print|read|copy)\b|\b(?:internet|online|sul web)\b", Raw))
                    return new MiniCommand(MiniApps.OpenFile, "path", name);
            }
            if (!open) return null;

            string s = Intent.Normalize(raw);
            if (First.IsMatch(s)) return new MiniCommand("turn_page", "where", "first");
            if (Last.IsMatch(s)) return new MiniCommand("turn_page", "where", "last");
            if (Next.IsMatch(s)) return new MiniCommand("turn_page", "where", "next");
            if (Previous.IsMatch(s)) return new MiniCommand("turn_page", "where", "previous");
            var match = GoTo.Match(s);
            if (!match.Success) match = Nth.Match(s);
            if (match.Success)
            {
                int n = Number(match.Groups["n"].Value);
                if (n > 0) return new MiniCommand("go_to_page", "page", n);
            }
            if (NextHit.IsMatch(s)) return new MiniCommand("next_result", "back", false);
            if (PreviousHit.IsMatch(s)) return new MiniCommand("next_result", "back", true);
            match = ZoomTo.Match(raw);
            if (match.Success) return new MiniCommand("zoom", "percent", Number(match.Groups["n"].Value));
            if (Bigger.IsMatch(s)) return new MiniCommand("zoom", "how", "in");
            if (Smaller.IsMatch(s)) return new MiniCommand("zoom", "how", "out");
            if (Wide.IsMatch(s)) return new MiniCommand("zoom", "how", "width");
            if (Entire.IsMatch(s)) return new MiniCommand("zoom", "how", "page");
            if (Print.IsMatch(s)) return new MiniCommand("print");
            if (CopyPage.IsMatch(s)) return new MiniCommand("copy_text", "what", "page");
            if (CopyAll.IsMatch(s)) return new MiniCommand("copy_text", "what", "document");
            if (CopyPicked.IsMatch(s)) return new MiniCommand("copy_text", "what", "selection");
            match = ReadPage.Match(s);
            if (match.Success)
            {
                int n = Number(match.Groups["n"].Value);
                if (n > 0) return new MiniCommand("read_page", "page", n);
                if (!match.Groups["n"].Success) return new MiniCommand("read_page");
            }
            match = Search.Match(raw);
            // "cerca foto del mare su internet" and "trova il file preventivo" are not about this document.
            if (match.Success && !Outside.IsMatch(raw) && (match.Groups["here"].Success || FileWords.Parse(raw) == null))
            {
                string q = match.Groups["q"].Value.Trim().Trim('"', '«', '»', '“', '”').Trim();
                if (q.Length > 0) return new MiniCommand("find_text", "text", q);
            }
            if (Asks.IsMatch(raw) && AboutThis.IsMatch(raw) && !Whole.IsMatch(raw)) return new MiniCommand("ask_document", "question", raw);
            return null;
        }
    }
}
