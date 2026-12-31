using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Sheet
{
    // The phrases understood without a model, Italian and English. null unless sure: the rest goes to the decision model.
    internal static class SheetTalk
    {
        private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string Op = @"(?<op>total[ei]|somm[ae]|medi[ae]|minim[oi]|massim[oi]|valore più (?:alto|basso)|conteggio|numero di righe|totals?|sums?|average|mean|minimum|min|maximum|max|count)";
        private const string The = @"(?:il |lo |la |i |gli |le |l['’]\s*|un |una |uno |un['’]\s*|the |a |an )?";
        private const string Of = @"(?:di |del |dello |della |dei |degli |delle |dell['’]\s*|d['’]\s*|of (?:the )?)";
        private const string Here = @"(?:\s+(?:alla|nella|dalla|della|sulla|in|al|nel|dal|del|to|in|from|on|of) (?:questa |questo |the |this )?(?:tabella|foglio|table|sheet))?";
        private const string Table = @"(?:tabella|tabellina|foglio(?: di calcolo| elettronico)?|spreadsheet|table|sheet)";

        private static Match Try(string text, string pattern) { return Regex.Match(text, "^(?:" + pattern + ")$", Loose); }

        internal static MiniCommand Read(string text, bool open)
        {
            string said = Regex.Replace((text ?? "").Trim(), @"[\s.!?]+$", "");
            if (said.Length == 0 || said.Length > 400) return null;
            for (string before = null; before != said;)
            {
                before = said;
                said = Regex.Replace(said, @"^(?:(?:ehi |hey )?lucy|ok|ora|adesso|poi|allora|per favore|per piacere|please|now|then|(?:mi )?(?:puoi|potresti)|can you|could you|vorrei che tu|vorrei(?!\s+un)|voglio che tu|I(?:['’]d| would) like you to)[\s,:]+", "", Loose);
                said = Regex.Replace(said, @"[\s,]+(?:per favore|per piacere|please|grazie|thanks)$", "", Loose);
            }
            return Make(said) ?? (open ? Change(said) : null);
        }

        private static MiniCommand Make(string said)
        {
            // "Crea una tabella nel documento" is for whoever writes the document.
            var made = Try(said, @"(?:crea(?:mi|re)?|fa(?:i|mmi|re)|prepara(?:mi|re)?|inizia(?:re)?|genera(?:mi|re)?|dammi|voglio|vorrei|mi serve|ho bisogno di|create(?: me)?|make(?: me)?|give me|I (?:want|need)|I(?:['’]d| would) like|start|build|apri(?:mi)?|open)\s+(?:un['’]?a?\s+|a\s+|an\s+)?(?:altr[ao]\s+|another\s+)?(?:nuov[ao]\s+|new\s+)?(?:vuot[ao]\s+|empty\s+|blank\s+)?" + Table + @"(?<rest>[\s,:].+)?");
            if (!made.Success) { made = Try(said, @"(?:nuov[ao]|new)\s+" + Table + @"(?<rest>[\s,:].+)?"); if (!made.Success) return null; }
            string rest = Regex.Replace(made.Groups["rest"].Value.Trim(), @"^(?:vuot[ao]|nuov[ao]|empty|blank)\b\s*", "", Loose).Trim(' ', ',', ':');
            bool plain = Regex.IsMatch(said, @"^(?:apri|open)", Loose);
            if (plain && !Regex.IsMatch(said, @"\b(?:nuov[ao]|new|vuot[ao]|empty|blank)\b", Loose)) return null; // "apri il foglio spese" is a saved one
            if (Regex.IsMatch(rest, @"\b(?:excel|word|google|documento|document|testo|pagina|page|mail|e-?mail|doc|docs|powerpoint)\b", Loose)) return null;
            if (rest.Length == 0) return new MiniCommand("empty_table");
            var columns = Regex.Match(rest, @"^(?<t>.*?)[\s,:]*\b(?:con|with)\s+(?:(?:le|i|the|queste|these)\s+)?(?:(?:seguenti|following|\d+|due|tre|quattro|cinque|sei|two|three|four|five|six)\s+)?(?:colonne|campi|columns|fields)[\s:,]+(?:(?:called|named|chiamate|di nome)\s+)?(?<c>.+)$", Loose);
            if (!columns.Success) columns = Regex.Match(rest, @"^(?<t>.*?)[\s,:]*\b(?:con|with)\s+(?:(?:le|the)\s+)?(?<c>.+?)\s+(?:come colonne|as columns|columns)$", Loose);
            if (!columns.Success)
            {
                // "with item, price and quantity", as people say it: short names one after the other, no contents.
                var list = Regex.Match(rest, @"^(?<t>.*?)[\s,:]*\b(?:con|with)\s+(?<c>[^\d:]+)$", Loose);
                if (list.Success && Split(list.Groups["c"].Value, true).Count > 1 && Split(list.Groups["c"].Value, true).All(n => Heading.IsMatch(n))) columns = list;
            }
            if (columns.Success)
            {
                var names = Names(columns.Groups["c"].Value);
                string title = Titled(columns.Groups["t"].Value);
                return title.Length > 0 ? new MiniCommand("empty_table", "columns", names, "title", title) : new MiniCommand("empty_table", "columns", names);
            }
            string called = Titled(rest);
            // Without the content in the words, the writing model prepares the rows.
            var named = Regex.Match(rest, @"^(?:chiamat[ao]|intitolat[ao]|di nome|called|named)\s+(?<n>.+)$", Loose);
            if (named.Success) return new MiniCommand("empty_table", "title", Clean(named.Groups["n"].Value));
            return called.Length > 0 && called.Length <= 60 ? new MiniCommand("new_table", "title", called) : new MiniCommand("new_table");
        }

        private static readonly Regex Heading = new Regex(@"^(?!(?:il|lo|la|i|gli|le|un|una|the|a|an|my|our|all|mie|miei|mio|mia|tutt[eio]|alcun[ei]|some|di|del|della|dei|delle|of)\s|l['’])[^\s]+(?:\s[^\s]+)?$", Loose);

        private static string Clean(string text) { return (text ?? "").Trim().Trim('«', '»', '"', '“', '”', '\'', ':', ',').Trim(); }

        private static string Titled(string text)
        {
            text = Regex.Replace(Clean(text), @"^(?:(?:chiamat[ao]|intitolat[ao]|called|named|con|per|di|del|della|dei|degli|delle|dell['’]|sull[ae]|su|with|for|of|about)\s*)+\b(?:(?:il|lo|la|i|gli|le|the|my|mie|miei|mio|mia)\s+)*", "", Loose);
            return text.Length == 0 ? "" : Char.ToUpper(text[0], CultureInfo.CurrentCulture) + text.Substring(1);
        }

        // "nome, prezzo e quantità": commas, then the last "e".
        internal static List<object> Names(string text) { return Split(text, true).Select(t => (object)(Char.ToUpper(t[0], CultureInfo.CurrentCulture) + t.Substring(1))).ToList(); }

        // A comma between digits is a decimal mark.
        internal static List<string> Split(string text, bool ands)
        {
            string marks = text.IndexOf(';') >= 0 ? @"\s*;\s*" : @",(?!\d)\s*|(?<!\d),\s*";
            var parts = Regex.Split(Clean(text), marks).Select(Clean).Where(p => p.Length > 0).ToList();
            if (ands && parts.Count > 0)
            {
                // "item, price, and quantity"
                var last = Regex.Split(Regex.Replace(parts[parts.Count - 1], @"^(?:e|ed|and)\s+", "", Loose), @"\s+(?:e|ed|and)\s+", Loose).Select(Clean).Where(p => p.Length > 0).ToList();
                parts.RemoveAt(parts.Count - 1);
                parts.AddRange(last);
            }
            return parts;
        }

        internal static string Operation(string word)
        {
            word = Intent.Normalize(word);
            if (Regex.IsMatch(word, "^(?:medi|average|mean)")) return "average";
            if (Regex.IsMatch(word, "^(?:min|valore piu basso)")) return "min";
            if (Regex.IsMatch(word, "^(?:mass|max|valore piu alto)")) return "max";
            return Regex.IsMatch(word, "^(?:conteggio|count|numero)") ? "count" : "sum";
        }

        private static MiniCommand With(string action, params object[] pairs)
        {
            var command = new MiniCommand(action);
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                var text = pairs[i + 1] as string;
                if (text != null) { text = Clean(text); if (text.Length > 0) command.Args[(string)pairs[i]] = text; }
                else if (pairs[i + 1] != null) command.Args[(string)pairs[i]] = pairs[i + 1];
            }
            return command;
        }

        private static string Bare(string column) { return Regex.Replace(Clean(column), @"^(?:(?:la |the )?(?:colonna|column)\s+|" + The.Replace("?:", "?:") + ")", "", Loose); }

        private static MiniCommand Change(string said)
        {
            Match m;
            // "B two", "B 2": as speech is written down.
            said = Regex.Replace(said, @"\b(?<w>in|into|nella|cella|cell)\s+(?<c>[a-z])\s+(?<n>\d{1,4}|[a-z]{2,9})\b", x => {
                int row = TimePhrase.Number(x.Groups["n"].Value.ToLowerInvariant());
                return row > 0 ? x.Groups["w"].Value + " " + x.Groups["c"].Value + row : x.Value;
            }, Loose);
            if (Try(said, @"(?:annulla|undo)(?:\s+(?:l['’]\s*ultima (?:modifica|azione|operazione)|the last change|last change))?|torna indietro di uno").Success) return new MiniCommand("undo");
            if (Try(said, @"(?:ripeti|ripristina|rifai|redo)(?:\s+(?:l['’]\s*ultima )?(?:modifica|azione|operazione))?").Success) return new MiniCommand("redo");

            // Rows
            if ((m = Try(said, @"(?:aggiungi|inserisci|metti|crea|add|insert)\s+(?:un['’]?\s*altra |una |un['’]|another |a |one )?(?:nuova |new )?(?:riga|row)(?:\s+vuota|\s+empty)?" + Here + @"(?:\s*(?::|,|\bcon\b|\bwith\b)\s*(?<v>.+))?")).Success)
                return m.Groups["v"].Success ? With("add_row", "values", Values(m.Groups["v"].Value)) : new MiniCommand("add_row");
            if ((m = Try(said, @"(?:aggiungi|inserisci|add|insert)\s+(?:una |a )?(?:riga|row)\s+(?:(?:vuota|empty)\s+)?(?:prima della|prima di|sopra(?: la| alla)?|above|before)\s+(?:riga |row )?(?<n>\d+)")).Success)
                return With("add_row", "before", Double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture));
            string drop = @"(?:elimina|cancella|togli|rimuovi|delete|remove)\s+";
            if ((m = Try(said, drop + @"(?:la |the )?(?:riga|row)\s+(?:numero |number )?(?<n>\d+)")).Success) return With("delete_row", "row", m.Groups["n"].Value);
            if (Try(said, drop + @"(?:l['’]\s*ultima riga|the last row|last row)").Success) return With("delete_row", "row", "last");
            if ((m = Try(said, drop + @"(?:la |the )?(?:riga|row)\s+(?:con |di |del |della |dell['’]\s*|with |of |for )(?<n>.+)")).Success) return With("delete_row", "row", m.Groups["n"].Value);

            // Look
            if ((m = Try(said, @"(?:metti|formatta|mostra|format|show)\s+(?:la |the )?(?:colonna |column )(?<c>.+?)\s+(?:in|come|as)\s+(?<l>euro|dollari|dollars|percentual[ei]|percent(?:age)?|numer[oi]|numbers?|dat[ae]|dates?|testo|text)")).Success)
                return With("format", "column", m.Groups["c"].Value, "look", Look(m.Groups["l"].Value));

            // Columns
            if ((m = Try(said, drop + @"(?:la |the )?(?:colonna|column)\s+(?<c>.+)")).Success) return With("delete_column", "column", m.Groups["c"].Value);
            if ((m = Try(said, @"(?:rinomina|chiama|rename|call)\s+(?:la |the )?(?:colonna|column)\s+(?<c>.+?)\s+(?:in|come|to|as)\s+(?<n>.+)")).Success) return With("rename_column", "column", m.Groups["c"].Value, "name", m.Groups["n"].Value);
            if ((m = Try(said, @"(?:aggiungi|inserisci|crea|metti|add|insert)\s+(?:un['’]?\s*altra |una |la |another |a |the )?(?:nuova |new )?(?:colonna|column)" + Here + @"\s*(?:chiamata |con nome |called |named |:\s*)?(?<c>.+?)(?:\s+(?:=|uguale a|data da|calcolata come|come|equal to|as)\s*(?<f>.+))?")).Success)
                return With("add_column", "name", Upper(m.Groups["c"].Value), "formula", m.Groups["f"].Value);

            // Order
            if ((m = Try(said, @"(?:ordina(?:re)?|riordina|metti in ordine|sort|order)(?:\s+(?:la |le |il |the )?(?:tabella|righe|foglio|table|rows|sheet|tutto))?(?:\s+(?:per|in base a(?:l|lla|gli|lle|i)?|secondo|by))?(?:\s+(?<c>(?!(?:in ordine|dal|dalla|da|crescente|decrescente|alfabetic\w*|from|ascending|descending|desc|asc)\b).+?))?(?:[\s,]+(?:in (?:ordine|modo) )?(?<o>crescente|decrescente|alfabetico|ascending|descending|dal(?:la|l['’])?\s.+|da a a z|da z a a|a-z|z-a|from .+|largest first|smallest first|newest first|oldest first))?")).Success)
            {
                string way = Intent.Normalize(m.Groups["o"].Value);
                bool down = Regex.IsMatch(way, @"^(?:decrescente|descending|z a|largest|newest|da z|dalla z|from z|(?:dal|dalla|from)\b.*\b(?:grande|alto|alta|maggiore|recente|costoso|costosa|caro|cara|largest|highest|newest|biggest)\b(?!.* (?:al|to) .*$))") ||
                            Regex.IsMatch(way, @"^(?:dal|dalla|from) (?:piu |the )?(?:grande|alto|alta|maggiore|recente|costoso|costosa|caro|cara|largest|highest|newest|biggest)");
                return With("sort", "column", Bare(m.Groups["c"].Value), "order", down ? "descending" : "ascending");
            }

            // Filter
            if (Try(said, @"(?:mostra(?:mi)?|fai vedere|show(?: me)?)\s+(?:di nuovo )?(?:tutto|tutte le righe|everything|all(?: the)? rows|all)|(?:togli|rimuovi|cancella|remove|clear)\s+(?:il |i |the )?(?:filtr[oi]|filters?)").Success) return new MiniCommand("show_all");
            if ((m = Try(said, @"(?:mostra(?:mi)?|fammi vedere|filtra|lascia|tieni|show(?: me)?|filter|keep)\s+(?:solo|soltanto|only)\s+(?:(?:le |the )?(?:righe|rows)\s+)?(?:(?:con|dove|in cui|di|del|della|with|where|for)\s+)?(?<w>.+)")).Success ||
                (m = Try(said, @"(?:filtra|filter)(?:\s+(?:la tabella|le righe|the table|the rows|rows))?\s+(?:per|con|dove|by|with|where)\s+(?<w>.+)")).Success)
                return With("filter", "condition", Regex.Replace(m.Groups["w"].Value, @"^(?:il |lo |la |i |gli |le |l['’]\s*|the )", "", Loose));

            // Results: by group on a new sheet, one row of totals, or just the answer
            string by = @"\s+(?:per|by|for each|per each|raggruppat[oaie] per|divis[oaie] per)\s+(?:ogni |ciascun[oa]? |each )?(?<g>.+?)";
            string where = @"(?:\s*,?\s+(?:dove|in cui|solo (?:per|dove|con)|se|where|only where|if)\s+(?<w>.+))?";
            if ((m = Try(said, @"(?:crea|fai|fammi|prepara|make|create|build)\s+(?:un |a )?(?:riepilogo|riassunto|summary)\s+(?:" + Of + @"(?<c>.+?))?" + by)).Success) return With("summary_table", "column", Bare(m.Groups["c"].Value), "by", Bare(m.Groups["g"].Value));
            string asks = @"(?:(?:qual|quale|quanto|quant['’])\s*(?:è|e'|e|fa|fanno|sono|viene)?|dimmi|calcola(?:mi)?|(?:trova|mostra)(?:mi)?|fammi|fai|what(?:['’]s| is| are)|tell me|calculate|compute|show me|give me)\s+";
            if ((m = Try(said, asks + The + Op + @"(?:\s+" + Of + @"(?<c>.+?))?" + by + where)).Success)
                return Ask(m);
            if ((m = Try(said, @"(?:quant[eio]|how many)\s+(?:righe|voci|rows|entries)\s*(?:ci sono|abbiamo|ho|are there)?(?:\s+(?:con|dove|in cui|with|where)\s+(?<w>.+))?")).Success) return With("aggregate", "operation", "count", "condition", m.Groups["w"].Value);
            if ((m = Try(said, @"(?:(?:qual|quale|quanto|quant['’])\s*(?:è|e'|e|fa|viene)?|dimmi|what(?:['’]s| is)|tell me)\s+" + The + Op + @"(?:\s+" + Of + @"(?<c>.+?))?" + where)).Success) return Ask(m);
            if ((m = Try(said, @"(?:fai|fammi|calcola(?:mi)?|aggiungi|metti|inserisci|mostra|add|do|make|insert|calculate|compute|put)\s+" + The + Op + @"(?:\s+" + Of + @"(?<c>.+?))?" + where + Here)).Success)
            {
                if (m.Groups["w"].Success) return Ask(m);
                string column = Bare(m.Groups["c"].Value);
                if (Regex.IsMatch(column, @"^(?:tutto|tutte|tutti|tutte le colonne|colonne|everything|all|tabella|table|foglio|questa tabella|this table)$", Loose)) column = "";
                return With("total", "column", column, "operation", Operation(m.Groups["op"].Value));
            }
            if ((m = Try(said, @"(?:somma|sum|add up)\s+(?:(?:tutt[aei]|all)\s+)?(?<c>.+?)(?:" + by + ")?" + where)).Success)
            {
                string column = Bare(m.Groups["c"].Value);
                if (Regex.IsMatch(column, @"\d")) return null; // "somma 2 e 3" is for the calculator
                return m.Groups["g"].Success || m.Groups["w"].Success ? With("aggregate", "operation", "sum", "column", column, "by", Bare(m.Groups["g"].Value), "condition", m.Groups["w"].Value) : With("total", "column", column, "operation", "sum");
            }

            // One cell
            string at = @"(?:la |the )?(?:cella |cell )?(?<a>[a-z]{1,3}\d{1,7})";
            if ((m = Try(said, @"(?:scrivi|metti|inserisci|write|put|enter|type)\s+(?<v>.+?)\s+(?:in|nella|dentro|into)\s+" + at)).Success ||
                (m = Try(said, @"(?:cambia|modifica|imposta|change|set)\s+" + at + @"\s+(?:in|a|con|to)\s+(?<v>.+)")).Success ||
                (m = Try(said, @"(?:in|nella)\s+" + at + @"\s+(?:scrivi|metti|write|put)\s+(?<v>.+)")).Success) return With("set_cell", "cell", m.Groups["a"].Value.ToUpperInvariant(), "value", m.Groups["v"].Value);
            if ((m = Try(said, @"(?:svuota|cancella|clear|empty)\s+" + at)).Success) { var c = With("set_cell", "cell", m.Groups["a"].Value.ToUpperInvariant()); c.Args["value"] = ""; return c; }
            if ((m = Try(said, @"(?:cerca|trova|find|search)\s+(?<t>.+?)\s+(?:nel foglio|nella tabella|in the (?:sheet|table)|in questa tabella|in questo foglio)")).Success) return With("find", "text", m.Groups["t"].Value);

            // Files
            if ((m = Try(said, @"(?:esporta(?:la|lo)?|salva(?:la|lo)?|export|save)(?:\s+(?:la tabella|il foglio|it|the table|the sheet|tutto))?\s*(?:in|come|as|to|a|an)?\s*(?:un |a |an )?(?:file )?(?<f>excel|xlsx|csv)?(?:\s+(?:sul|nel|nella cartella|in|on (?:the|my)|to (?:the|my))\s+(?<p>desktop|documenti|documents|downloads?|download))?(?:\s+(?:col nome|con nome|con il nome|chiamat[ao]|come|named|called|as)\s+(?<n>.+))?")).Success)
            {
                bool export = Regex.IsMatch(said, "^(?:esporta|export)", Loose);
                if (!export && !m.Groups["f"].Success && !m.Groups["p"].Success && !m.Groups["n"].Success) return new MiniCommand("save_file");
                string place = Intent.Normalize(m.Groups["p"].Value);
                return With("export", "format", m.Groups["f"].Value.ToLowerInvariant() == "csv" ? "csv" : "xlsx", "folder", place.Length == 0 ? null : place.StartsWith("desk") ? "desktop" : place.StartsWith("down") ? "downloads" : "documents", "name", m.Groups["n"].Value);
            }
            return null;
        }

        private static string Upper(string name) { name = Clean(name); return name.Length == 0 ? name : Char.ToUpper(name[0], CultureInfo.CurrentCulture) + name.Substring(1); }

        private static List<object> Values(string text)
        {
            text = Regex.Replace(Clean(text), @"^(?:i valori|scritto|the values)\s*:?\s*", "", Loose);
            var parts = Split(text, false);
            if (parts.Count == 1) parts = Split(text, true);
            return parts.Cast<object>().ToList();
        }

        private static string Look(string word)
        {
            word = Intent.Normalize(word);
            return word.StartsWith("euro") ? "euro" : word.StartsWith("dol") ? "dollar" : word.StartsWith("perc") ? "percent" : word.StartsWith("num") ? "number" : word.StartsWith("dat") ? "date" : "text";
        }

        private static MiniCommand Ask(Match m)
        {
            string column = Bare(m.Groups["c"].Value), operation = Operation(m.Groups["op"].Value);
            if (Regex.IsMatch(column, "^(?:tabella|table|foglio|righe|rows)$", Loose)) column = "";
            return With("aggregate", "operation", operation, "column", column, "by", Bare(m.Groups["g"].Value), "condition", m.Groups["w"].Value);
        }
    }
}
