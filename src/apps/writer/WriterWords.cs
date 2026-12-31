using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Writer
{
    // The phrases the word processor understands without any model, Italian and English. null unless sure.
    internal static class WriterWords
    {
        private const RegexOptions Rules = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // What people write here. "Testo" and "nota" alone are too common to start a program.
        private const string Kinds = @"document[oi]|lettera(?: di [\p{L}]+)?|relazione|articolo|tema|saggio|verbale|curriculum|racconto|poesia|comunicato|discorso|volantino|avviso|" +
            @"document|letter|cover letter|report|article|essay|story|poem|speech|notice|resume";
        // Another program or another job: mails and sheets have their own.
        private static readonly Regex Elsewhere = new Regex(@"\b(?:e-?mail|mail|posta|gmail|outlook|whatsapp|telegram|messaggi?o?|message|sms|excel|foglio|spreadsheet|sheet|google|pdf|power ?point|presentazione|" +
            @"(?:in|su|con|apri|using|open|with) (?:microsoft )?word|libre ?office|blocco note|notepad|cartella|folder)\b", Rules);

        private static readonly Regex Start = new Regex(@"^(?:(?:ehi|ciao|hey|hello|hi|ok|okay)[ ,]+)?(?:(?:lucy|luci)[ ,:]+)?(?:(?:per favore|please)[ ,]+)?(?:(?:mi )?(?:puoi|potresti)|(?:can|could|would) you|vorrei|i want to)?\s*", Rules);
        private static readonly Regex End = new Regex(@"[\s,]*(?:per favore|please|grazie|thanks)?[\s.!?]*$", Rules);

        private static readonly Regex Blank = new Regex(@"^(?:crea(?:mi)?|creare|apri(?:mi)?|aprire|nuovo|inizia(?:re)?|fammi|create|open|new|start|make)\s*(?:me )?(?:(?:un[ao']?|a|an|the|il)\s*)?(?:(?:nuov[oa]|new|vuoto|blank|empty)\s*)*(?:documento|foglio di testo|document|text document)(?:\s+(?:nuovo|vuoto|bianco|in bianco|di testo|di word|word))*$", Rules);
        private static readonly Regex Compose = new Regex(@"^(?:scriv(?:i|imi|ere)|crea(?:mi|re)?|prepara(?:mi|re)?|fa(?:mmi|i)|fare|redigi|write|draft|create|prepare|make)\s+(?:me )?(?:(?:un[ao']?|una breve|a|an|a short|the|la|il)\s*)?(?:(?:breve|nuov[oa]|short|new|formale|formal)\s+)?(?<k>" + Kinds + @")\b(?<rest>.*)$", Rules | RegexOptions.Singleline);
        private static readonly Regex Dictated = new Regex(@"^[\s,]*(?:(?:con scritto|che dice|con il testo|con questo testo|saying|that says|with the text)\s*:?|:)\s*(?<t>.+)$", Rules | RegexOptions.Singleline);

        private const string Ordinals = "primo|secondo|terzo|quarto|quinto|sesto|settimo|ottavo|nono|decimo|first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth";
        private const string Quoted = "[«\"“](?<q>[^«»\"“”]+)[»\"”]";
        // A part of the text, as people say it.
        private const string Part = @"(?:(?:il|lo|la|l'|l’|al|allo|alla|all'|all’|nel|nella|del|dello|della|dell'|the|to the|in the|of the|a|in|di)\s*)?(?:" +
            @"(?<ord>" + Ordinals + @")\s+(?:paragrafo|capoverso|paragraph)|(?:paragrafo|capoverso|paragraph)\s+(?<num>\d{1,3})|(?<last>(?:ultimo|last)\s+(?:paragrafo|capoverso|paragraph))|" +
            @"(?<title>titolo|title)|(?<all>tutto(?:\s+il\s+(?:testo|documento))?|(?:tutto\s+)?(?:il\s+)?(?:documento|testo)|everything|(?:whole |all the )?(?:document|text))|" +
            @"(?<sel>selezione|testo selezionato|parte selezionata|questo(?: paragrafo| testo)?|questa (?:parte|frase)|quest[oa]|selection|selected text|this(?: paragraph| text| part| sentence)?|it|lo|la)|" +
            @"(?:(?:la |le |the )?(?:parol[ae]|frase|scritta|words?|phrase)\s+)?(?:" + Quoted + @")|(?:la |the )?(?:parola|frase|word|phrase)\s+(?<w>.+?))";

        private static Regex Whole(string pattern) { return new Regex("^(?:" + pattern + ")$", Rules | RegexOptions.Singleline); }

        private static readonly string[][] Styles = {
            new[] { "bold", "grassetto|neretto|bold" }, new[] { "italic", "corsivo|italics?" }, new[] { "underline", "sottolineato|underlined?" }, new[] { "strike", "barrato|strikethrough|struck through" } };
        private const string StyleNames = @"(?<s>grassetto|neretto|bold|corsivo|italics?|sottolineato|underlined?|barrato|strikethrough)";
        private static readonly Regex StyleOn = Whole(@"(?:metti|mettere|fai|rendi|scrivi|make|set|put)(?:l[oa])?\s+(?:in\s+)?(?:" + StyleNames + @"(?:\s+(?<p>" + Part + @"))?|(?<p>" + Part + @")\s+(?:in\s+)?" + StyleNames + ")");
        private static readonly Regex StyleOff = Whole(@"(?:togli|rimuovi|leva|remove|take off)\s+(?:il\s+|lo\s+|the\s+)?" + StyleNames + @"(?:\s+(?:da|dal|dallo|dalla|dall'|from)?\s*(?<p>" + Part + "))?");
        private static readonly Regex Underline = Whole(@"(?:sottolinea|underline)(?:l[oa])?(?:\s+(?<p>" + Part + "))?");
        private static readonly Regex Mark = Whole(@"(?:evidenzia|highlight)(?:l[oa])?(?:\s+(?<p>" + Part + @"))?(?:\s+(?:in|di)\s+(?<c>giallo|verde|azzurro|yellow|green|cyan))?");
        private static readonly Regex Side = Whole(@"(?:(?<c>centra|center|centre)|(?<j>giustifica|justify)|(?:allinea|align)(?=.*\b(?:a sinistra|a destra|al centro|left|right|center|centre)$))(?:l[oa])?(?:\s+(?<p>" + Part + @"))?(?:\s+(?:(?<l>a sinistra|left|to the left)|(?<r>a destra|right|to the right)|(?<m>al centro|center|centre)))?");
        private static readonly Regex List = Whole(@"(?:fai|crea|trasforma|metti|make|turn|create)(?:l[oa])?\s*(?:(?<p>" + Part + @")\s+)?(?:(?:in|un|into|as|a)\s+)*(?:elenco|lista|list|(?<b>bulleted list|bullet list)|(?<n>numbered list))(?:\s+(?:(?<b>puntat[oa]|a punti|con i punti)|(?<n>numerat[oa]|con i numeri)))?(?:\s+(?:con\s+|with\s+)?(?<p>" + Part + "))?");
        private static readonly Regex NoList = Whole(@"(?:togli|rimuovi|leva|remove)\s+(?:l'|l’|la\s+|the\s+)?(?:elenco|lista|list|punti|bullets)(?:\s+puntat[oa]|\s+numerat[oa])?");
        private static readonly Regex Level = Whole(@"(?:trasforma|fai|metti|rendi|make|turn)(?:l[oa])?\s*(?:(?<p>" + Part + @")\s+)?(?:(?:come|in|un|into|as|a)\s+)*(?:(?<t>titolo principale|main title)|(?:titolo|intestazione|heading)\s*(?<h>[123])?|(?<z>testo normale|paragrafo normale|normal text)|(?<cit>citazione|quote))");
        private static readonly Regex Title = Whole(@"(?:metti|aggiungi|scrivi|inserisci|cambia|imposta|set|add|change|put)\s+(?:come\s+|il\s+|un\s+|the\s+|a\s+|as\s+)*(?:titolo|title)\s*(?:in\s+|to\s+|con\s+)?(?::\s*)?(?:" + Quoted + @"|(?<w>.+))");
        private static readonly Regex Swap = Whole(@"(?:sostituisci|rimpiazza|cambia|replace|change)\s+(?:la parola |le parole |the word |the words )?(?<a>.+?)\s+(?:con|in|with|to)\s+(?<b>.+)");
        private static readonly Regex Rewrite = Whole(@"(?:riscriv(?:i|ere|ilo|ila)|riformula(?:lo|la)?|rewrite|rephrase)(?:\s+(?<p>" + Part + @"))?(?:[\s,]+(?<h>.+))?");
        private static readonly Regex Correct = Whole(@"(?:corregg(?:i|ilo|ila)|correct|fix|proofread)(?:\s+(?:(?:gli |the )?(?:errori|refusi|ortografia|l['’]ortografia|mistakes|typos|errors|spelling)(?:\s+(?:di|del|nel|in|of)\b)?\s*)?(?<p>" + Part + ")?)?");
        private static readonly Regex Shorten = Whole(@"(?:(?<s>accorcia|abbrevia|shorten)|(?<l>allunga|amplia|sviluppa|expand|lengthen))(?:l[oa])?(?:\s+(?<p>" + Part + "))?");
        private static readonly Regex Tone = Whole(@"(?:rendi|fai|make)(?:l[oa])?\s*(?:(?<p>" + Part + @")\s+)?(?<h>(?:più|meno|piu|more|less)\s+[\p{L}]+|shorter|longer|simpler|clearer|friendlier)");
        private static readonly Regex Translate = Whole(@"(?:traduc(?:i|ilo|ila)|translate)(?:\s+(?<p>" + Part + @"))?\s+(?<h>(?:in|into|to)\s+[\p{L}]+)");
        private static readonly Regex Type = Whole(@"(?:scrivi|aggiungi|inserisci|write|type|add|insert)(?:\s+(?<e>(?:alla|in) fine|in fondo|at the end)|\s+(?<st>all['’]inizio|in cima|at the (?:start|top|beginning))|\s+(?<he>qui|here))?(?:\s*:\s*(?<t>.+)|\s+" + Quoted + @")(?:\s+(?:(?<e>(?:alla|in) fine|in fondo|at the end)|(?<st>all['’]inizio|in cima|at the (?:start|top|beginning))|(?<he>qui|here)))?");
        private static readonly Regex More = Whole(@"(?:aggiungi|scrivi|inserisci|add|write|insert)\s+(?:un altro|un nuovo|un|una|another|a new|a|an)\s*(?:paragrafo|capoverso|frase|conclusione|introduzione|paragraph|sentence|conclusion|introduction)\b.*");
        private static readonly Regex Grid = Whole(@"(?:inserisci|aggiungi|metti|insert|add)\s+(?:una|a)\s+(?:tabella|table)(?:\s+(?:vuota|empty))?(?:\s+(?:con|di|da|with|of)?\s*(?:(?<r>\d{1,2})\s*(?:righe|rows)\s*(?:e|x|per|and|by)?\s*(?<c>\d{1,2})\s*(?:colonne|columns)|(?<r>\d{1,2})\s*(?:x|per|by)\s*(?<c>\d{1,2})))?");
        private static readonly Regex Bring = Whole(@"(?:inserisci|aggiungi|metti|incolla|porta|insert|add|paste|put)\s+(?:qui\s+|here\s+)?(?:(?:la|the)\s+(?:mia\s+|my\s+)?tab(?:ella|le)(?:\s+(?:chiamata\s+|called\s+|named\s+|dell[ae]\s+|dei\s+|degli\s+|del\s+|di\s+|of\s+(?:the\s+)?)?(?<w>.+?))?|(?:the|my)\s+(?<w>.+?)\s+table)(?:\s+(?:qui|here|nel documento|in the document))?");
        private static readonly Regex Refresh = Whole(@"(?:aggiorna|refresh|update)\s+(?:la\s+|le\s+|the\s+)?(?:tabell[ae]|tables?)(?:\s+(?:nel|del|in the)\s+(?:documento|document))?");
        private static readonly Regex Drop = Whole(@"(?:togli|elimina|cancella|rimuovi|leva|delete|remove)\s+(?<p>" + Part + ")");
        private static readonly Regex Undo = Whole(@"annulla|annulla (?:l['’]ultima )?(?:modifica|operazione)|torna indietro|undo(?: that| it| the last change)?");
        private static readonly Regex Redo = Whole(@"ripristina|ripeti(?: la)? modifica|rifai|redo(?: that| it)?");
        private static readonly Regex Count = Whole(@"(?:conta|count)(?:\s+(?:le|the))?\s+(?:parole|words)|quante parole (?:ci sono|ho scritto|sono|ha)?.*|how many words.*");
        private static readonly Regex Keep = Whole(@"(?:salva(?:lo|re)?|esporta(?:lo)?|save|export)(?:\s+(?:il\s+|the\s+|this\s+|questo\s+)?(?:documento|file|testo|document|it))?(?:\s+(?:in|as|come|as a|come file)\s+(?:formato\s+)?(?:word|docx|word file))?" +
            @"(?:\s+(?:sul|sulla|in|nei|nella|on|on the|to|to the)\s+(?:my\s+|cartella\s+)?(?<f>desktop|scrivania|documenti|documents|download|downloads))?(?:\s+(?:come|con nome|con il nome|as|named|called)\s+(?:" + Quoted + @"|(?<w>.+)))?");
        private static readonly Regex Print = Whole(@"(?:stampa(?:lo|re)?|print)(?:\s+(?:il\s+|the\s+|this\s+|questo\s+)?(?:documento|testo|document|it))?");
        private static readonly Regex Size = Whole(@"(?:(?:metti|imposta|usa|cambia|set|make|use)\s+)(?:(?:il|la|the)\s+)?(?:carattere|dimensione|grandezza|font size|size|font)\s+(?:a\s+|to\s+|in\s+|dimensione\s+)?(?:(?<z>\d{1,3})(?:\s*(?:punti|pt|points))?|(?<f>calibri|arial|times new roman|verdana|georgia|cambria|segoe ui|courier new|garamond|tahoma|trebuchet ms))(?:\s+(?:a|al|alla|per|for|to)?\s*(?<p>" + Part + "))?");
        private static readonly Regex Paint = Whole(@"(?:colora|scrivi|metti|color|colour|make)(?:l[oa])?\s*(?<p>" + Part + @")?\s+(?:di |in )?(?<c>nero|rosso|blu|verde|arancione|viola|grigio|black|red|blue|green|orange|purple|gr[ea]y)");

        internal static MiniCommand Parse(string text, bool open)
        {
            string s = End.Replace(Start.Replace((text ?? "").Trim(), "", 1), "").Trim();
            if (s.Length == 0 || s.Length > 4000) return null;
            // The words the user dictates may name anything: only the command is looked at.
            string command = Regex.Replace(s.Split(new[] { ':' }, 2)[0], Quoted, "");
            bool elsewhere = Elsewhere.IsMatch(command);
            Match m;
            if (!elsewhere)
            {
                if (Blank.IsMatch(s)) return new MiniCommand("new_document");
                if ((m = Compose.Match(s)).Success)
                {
                    var said = Dictated.Match(m.Groups["rest"].Value);
                    if (said.Success) return new MiniCommand("write", "text", Strip(said.Groups["t"].Value));
                    if (m.Groups["rest"].Value.Trim().Length > 0) return new MiniCommand("write"); // The writing model prepares the text from the request.
                }
            }
            if (!open) return null;
            if (Undo.IsMatch(s)) return new MiniCommand(MiniApps.Undo);
            if (Redo.IsMatch(s)) return new MiniCommand("redo");
            if (Count.IsMatch(s)) return new MiniCommand("count_words");
            if (Print.IsMatch(s)) return new MiniCommand("print");
            if ((m = Keep.Match(s)).Success) return Save(m);
            if (Refresh.IsMatch(s)) return new MiniCommand("refresh_table");
            if ((m = Bring.Match(Regex.Replace(s, @"\s+(?:dal|from the)\s+(?:foglio|sheet|spreadsheet)$", "", Rules))).Success) return new MiniCommand("insert_table", "table", Strip(m.Groups["w"].Value));
            if (elsewhere) return null;
            if ((m = Type.Match(s)).Success)
                return new MiniCommand("add_text", "text", Strip(m.Groups["t"].Success ? m.Groups["t"].Value : m.Groups["q"].Value), "where", m.Groups["st"].Success ? "start" : m.Groups["he"].Success ? "here" : "end");
            if ((m = StyleOff.Match(s)).Success) return With("style", m, "style", StyleOf(m.Groups["s"].Value), "off", true);
            if ((m = StyleOn.Match(s)).Success) return With("style", m, "style", StyleOf(m.Groups["s"].Value));
            if ((m = Underline.Match(s)).Success) return With("style", m, "style", "underline");
            if ((m = Mark.Match(s)).Success) return With("look", m, "highlight", ColorOf(m.Groups["c"].Success ? m.Groups["c"].Value : "giallo"));
            if ((m = Side.Match(s)).Success)
                return With("align", m, "side", m.Groups["j"].Success ? "justify" : m.Groups["l"].Success ? "left" : m.Groups["r"].Success ? "right" : "center");
            if ((m = Level.Match(s)).Success)
                return With("heading", m, "level", m.Groups["t"].Success ? "title" : m.Groups["z"].Success ? "normal" : m.Groups["cit"].Success ? "quote" :
                    "heading" + (m.Groups["h"].Success ? m.Groups["h"].Value : "1"));
            if (NoList.IsMatch(s)) return new MiniCommand("list", "kind", "none");
            if ((m = List.Match(s)).Success) return With("list", m, "kind", m.Groups["n"].Success ? "numbers" : "bullets");
            if ((m = Size.Match(s)).Success)
                return m.Groups["z"].Success ? With("look", m, "size", Double.Parse(m.Groups["z"].Value)) : With("look", m, "font", System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(m.Groups["f"].Value.ToLowerInvariant()).Replace(" Ui", " UI").Replace(" Ms", " MS"));
            if ((m = Paint.Match(s)).Success) return With("look", m, "color", ColorOf(m.Groups["c"].Value));
            if ((m = Title.Match(s)).Success) return new MiniCommand("set_title", "title", Strip(m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["w"].Value));
            if ((m = Translate.Match(s)).Success || (m = Tone.Match(s)).Success) return With("rewrite", m, "how", m.Groups["h"].Value.Trim());
            if ((m = Shorten.Match(s)).Success) return With("rewrite", m, "how", m.Groups["s"].Success ? Lang.T("più breve", "shorter") : Lang.T("più lungo e dettagliato", "longer, with more detail"));
            if ((m = Correct.Match(s)).Success) return With("rewrite", m, "how", Lang.T("correggi gli errori di ortografia e grammatica, senza cambiare altro", "fix spelling and grammar mistakes and change nothing else"));
            if ((m = Rewrite.Match(s)).Success) return With("rewrite", m, "how", m.Groups["h"].Success ? m.Groups["h"].Value.Trim() : Lang.T("più chiaro e scorrevole", "clearer and smoother"));
            if ((m = Swap.Match(s)).Success) return new MiniCommand("replace_words", "find", Strip(m.Groups["a"].Value), "with", Strip(m.Groups["b"].Value));
            if ((m = Grid.Match(s)).Success)
                return m.Groups["r"].Success ? new MiniCommand("insert_table", "rows", Double.Parse(m.Groups["r"].Value), "columns", Double.Parse(m.Groups["c"].Value)) : new MiniCommand("insert_table");
            if ((m = Drop.Match(s)).Success && !m.Groups["all"].Success) return With("remove_text", m);
            if (More.IsMatch(s)) return new MiniCommand("add_text");
            return null;
        }

        private static MiniCommand Save(Match m)
        {
            var command = new MiniCommand("save_file");
            string folder = m.Groups["f"].Value.ToLowerInvariant(), name = Strip(m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["w"].Value);
            if (folder.Length > 0) command.Args["folder"] = folder == "desktop" || folder == "scrivania" ? "desktop" : folder.StartsWith("doc", StringComparison.Ordinal) ? "documents" : "downloads";
            if (name.Length > 0) command.Args["name"] = name;
            return command;
        }

        private static MiniCommand With(string action, Match m, params object[] pairs)
        {
            var command = new MiniCommand(action, pairs);
            string where = Place(m);
            if (where.Length > 0) command.Args["where"] = where;
            else if (action == "remove_text") command.Args["where"] = "selection";
            return command;
        }

        // The value of "where" for the part that was named.
        private static string Place(Match m)
        {
            if (m.Groups["ord"].Success) return (Array.IndexOf(Ordinals.Split('|'), m.Groups["ord"].Value.ToLowerInvariant()) % 10 + 1).ToString();
            if (m.Groups["num"].Success) return m.Groups["num"].Value;
            if (m.Groups["last"].Success) return "last";
            if (m.Groups["title"].Success) return "title";
            if (m.Groups["sel"].Success) return "selection";
            if (m.Groups["all"].Success) return "all";
            if (m.Groups["w"].Success) return Strip(m.Groups["w"].Value);
            return m.Groups["q"].Success ? m.Groups["q"].Value.Trim() : "";
        }

        internal static string Strip(string text) { return (text ?? "").Trim().Trim('«', '»', '"', '“', '”').Trim(); }
        private static string StyleOf(string word) { return Styles.First(s => Regex.IsMatch(word, "^(?:" + s[1] + ")$", Rules))[0]; }

        private static string ColorOf(string word)
        {
            string[] it = { "nero", "rosso", "blu", "verde", "arancione", "viola", "grigio", "giallo", "azzurro", "gray" }, en = { "black", "red", "blue", "green", "orange", "purple", "grey", "yellow", "cyan", "grey" };
            int at = Array.IndexOf(it, word.ToLowerInvariant());
            return at < 0 ? word.ToLowerInvariant() : en[at];
        }
    }
}
