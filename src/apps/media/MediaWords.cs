using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Media
{
    // The Italian and English phrases of the viewer, matched whole. No model needed.
    internal static class MediaWords
    {
        private const string Item = @"(?: (?:foto|fotografia|immagine|video|filmato|file|photo|picture|image|one|clip))?";
        private const string Clip = @" (?:video|filmato|animazione|gif|clip|animation)";
        private const string It = @"(?: (?:la|il|lo|l|the|this|questa|questo|quella|quello|it|that))?";
        private const string Percent = @"(?: (?:per cento|percento|percent))?";

        private static readonly string[][] Phrases = {
            new[] { "next", "", @"(?:(?:vai|passa|go) (?:al|alla|all|a|to) )?(?:il |la |the )?(?:prossim[oa]|successiv[oa]|next)" + Item, @"(?:(?:vai|passa|go) (?:al|alla|all|to the) )?(?:la |il |l )?(?:foto|immagine|video|file) (?:successiv[oa]|dopo|seguente)", @"(?:vai )?avanti|(?:vai avanti|go forward|forward)", @"(?:mostrami |fammi vedere |show me )(?:il |la |the )?(?:prossim[oa]|next)" + Item },
            new[] { "previous", "", @"(?:(?:vai|torna|passa|go|go back) (?:al|alla|all|a|to) )?(?:il |la |the )?(?:precedente|previous)" + Item, @"(?:(?:vai|torna|passa) (?:al|alla|all) )?(?:la |il |l )?(?:foto|immagine|video|file) (?:precedente|prima|di prima)", @"(?:vai |torna )?indietro|go back|back" },
            new[] { "zoom", "in", @"(?:ingrandisci|ingrandiscil[ao]|avvicina|zooma|zoom|zoom in|enlarge|magnify)" + It + Item + @"(?: (?:di piu|ancora|more))?", @"(?:aumenta|piu) (?:lo )?zoom|make it bigger|piu grande" },
            new[] { "zoom", "out", @"(?:rimpicciolisci|rimpiccioliscil[ao]|riduci|allontana|zoom out)" + It + Item + @"(?: (?:di piu|ancora|more))?", @"(?:diminuisci|riduci|meno) (?:lo )?zoom|make it smaller|piu piccol[ao]" },
            new[] { "zoom", "fit", @"(?:adatta|adattal[ao])" + It + Item + @"(?: (?:alla finestra|allo schermo))?", @"(?:mostra(?:mi)?|fammi vedere) (?:tutta l|l intera) immagine|fit(?: it)?(?: to)?(?: the)?(?: window| screen)?|zoom normale|reset(?: the)? zoom|togli lo zoom" },
            new[] { "rotate", "left", @"(?:ruota|ruotal[ao]|gira|giral[ao]|rotate|turn)" + It + Item + @" (?:a|verso|to the|in senso)? ?(?:sinistra|left|antiorario|counterclockwise)" },
            new[] { "rotate", "right", @"(?:ruota|ruotal[ao]|gira|giral[ao]|rotate|turn)" + It + Item + @"(?: (?:(?:a|verso|to the|in senso) )?(?:destra|right|orario|clockwise))?" },
            new[] { "full_screen", "off", @"(?:esci|togli|chiudi|exit|leave|close|quit)(?: (?:da|dallo|lo|a|the))? (?:schermo intero|tutto schermo|full screen|fullscreen)" },
            new[] { "full_screen", "on", @"(?:(?:metti|mettil[ao]|mostra|mostral[ao]|vai|apri|april[ao]|make it|go|show it)(?: (?:a|in|il video a|la foto a))? )?(?:schermo intero|tutto schermo|full screen|fullscreen)" },
            new[] { "play", "", @"(?:riproduci|play|resume|riprendi|continua|fai partire|avvia|premi play su)" + It + Clip, @"(?:riproducil[ao]|fallo partire|premi play|play it)" },
            new[] { "pause", "", @"(?:metti in pausa|pausa|ferma|blocca|pause|stop)" + It + Clip, @"(?:mettil[ao] in pausa|fermal[ao]|pause it)" },
            new[] { "volume", "up", @"(?:alza|aumenta|raise|turn up|increase)(?: (?:il|the))? (?:volume|audio)|volume up|piu forte|louder|turn it up" },
            new[] { "volume", "down", @"(?:abbassa|diminuisci|riduci|lower|turn down|decrease)(?: (?:il|l|the))? (?:volume|audio)|volume down|piu piano|quieter|turn it down" },
            new[] { "volume", "on", @"(?:riattiva|attiva|rimetti|riaccendi)(?: (?:il|l))? (?:audio|volume|suono)|unmute(?: it| the video)?|turn the sound on" },
            new[] { "volume", "off", @"(?:togli|disattiva|spegni)(?: (?:il|l))? (?:audio|volume|suono)|(?:metti |mettil[ao] )?(?:muto|in muto|senza audio)|mute(?: it| the video)?|turn the sound off" },
        };

        // The viewer closed: only phrases that name it, a folder of pictures, or a file by its full path.
        private static readonly Regex OpenPath = new Regex(@"^\W*(?:(?:ehi |hey )?lucy\W+)?(?:apri(?:mi)?|mostra(?:mi)?|riproduci|guarda|open|show(?: me)?|play)\s+(?:(?:il|la|l'|the)\s*)?(?:(?:foto|immagine|video|file|photo|picture|image)\s+)?[""«“]?(?<p>[A-Za-z]:\\[^""»”]+?)[""»”]?\s*[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OpenViewer = new Regex(@"^(?:apri(?:mi)?|avvia|open|start)(?: (?:il|the|your|tuo|il tuo))? (?:(?:visualizzatore|visore)(?: (?:di|delle|per le))?(?: (?:foto|immagini|video|immagini e video|foto e video))?|(?:photo |picture |image |video |media )?viewer)$");
        private static readonly Regex Leaf = new Regex(@"^(?:sfoglia|browse|scorri|flip through)(?: (?:le|i|the|my|mie|le mie|i miei))? (?:foto|immagini|video|photos|pictures|images|videos)(?: (?:(?:della|dei|del|nella|nei|in|sul|sulla|of|from|on)(?: (?:the|my))? )(?<f>.+))?$");

        // playing, paused: a video is on screen. Only then a bare "pausa" or "continua" is for the viewer and not for Lucy.
        internal static MiniCommand Parse(string text, bool open, bool playing, bool paused)
        {
            var path = OpenPath.Match((text ?? "").Trim());
            if (path.Success && MediaTypes.KindOf(path.Groups["p"].Value) != MediaKind.None) return new MiniCommand(MiniApps.OpenFile, "path", path.Groups["p"].Value.Trim());
            string s = Intent.CommandText(text);
            if (s.Length == 0) return null;
            if (OpenViewer.IsMatch(s)) return new MiniCommand("browse_folder");
            var match = Leaf.Match(s);
            if (match.Success)
            {
                if (!match.Groups["f"].Success) return new MiniCommand("browse_folder");
                string key = Folders.KeyOf(match.Groups["f"].Value);
                return key == null ? null : new MiniCommand("browse_folder", "folder", Folders.Label(key));
            }
            if (!open) return null;
            if (playing && Regex.IsMatch(s, "^(?:pausa|pause|ferma|stop|aspetta|wait)$")) return new MiniCommand("pause");
            if (paused && Regex.IsMatch(s, "^(?:continua|riprendi|play|vai|parti|continue|resume)$")) return new MiniCommand("play");
            string clock = Regex.Match(text ?? "", @"\b\d{1,2}(?::\d{2}){1,2}\b").Value; // "1:30" before punctuation goes.
            if (clock.Length != 0 && Regex.IsMatch(s, @"^(?:vai|salta|torna|go|jump|skip|go back)(?: (?:a|al|alle|al minuto|to|to minute))? [\d ]+$"))
            {
                double total = 0;
                foreach (string part in clock.Split(':')) total = total * 60 + Int32.Parse(part, CultureInfo.InvariantCulture);
                return new MiniCommand("seek", "seconds", total);
            }
            if (Regex.IsMatch(s, @"^(?:(?:torna|vai|riparti|ricomincia|go|go back|start)(?: (?:all|dall|al|to the|from the))? (?:inizio|beginning|start)|ricomincia(?: il video)?|restart(?: the video)?|start over|da capo)$"))
                return new MiniCommand("seek", "seconds", 0.0);
            match = Regex.Match(s, @"^(?:(?:vai|torna|go|go back) (?:all|alla|al|to) )?(?:il |la |l |the )?(?<w>prim[oa]|ultim[oa]|first|last) (?:foto|immagine|video|file|photo|picture|image|one)$");
            if (match.Success) return new MiniCommand(Regex.IsMatch(match.Groups["w"].Value, "^(?:p|f)") ? "previous" : "next", "to_end", true);
            int n;
            match = Regex.Match(s, @"^(?:vai|salta|torna|go|jump|go back)(?: (?:al|a|to))? (?:minuto|minute) (?<m>.+?)(?: (?:e|and) (?<s>.+?)(?: (?:secondi|seconds))?)?$");
            if (match.Success && (n = TimePhrase.Number(match.Groups["m"].Value)) >= 0)
            {
                int extra = match.Groups["s"].Success ? TimePhrase.Number(match.Groups["s"].Value) : 0;
                return extra < 0 ? null : new MiniCommand("seek", "seconds", n * 60.0 + extra);
            }
            match = Regex.Match(s, @"^(?:vai |manda |salta |torna |go |skip |jump )?(?:il video )?(?<d>avanti|indietro|forward|back|backward|ahead)(?: (?:di|by))? (?<n>.+?) (?<u>secondi|secondo|sec|seconds|second|minuti|minuto|min|minutes|minute)$");
            if (match.Success && (n = TimePhrase.Number(match.Groups["n"].Value)) > 0)
            {
                string way = match.Groups["d"].Value;
                double span = n * (match.Groups["u"].Value.StartsWith("m", StringComparison.Ordinal) ? 60 : 1);
                return new MiniCommand("skip", "seconds", way == "indietro" || way.StartsWith("back", StringComparison.Ordinal) ? -span : span);
            }
            match = Regex.Match(s, @"^(?:(?:metti|porta|imposta|alza|abbassa|set|turn)(?: (?:il|the))? )?volume(?: (?:al|a|to|at))? (?<n>.+?)" + Percent + "$");
            if (match.Success && (n = Hundred(match.Groups["n"].Value)) >= 0) return new MiniCommand("volume", "percent", Math.Min(100, n));
            match = Regex.Match(s, @"^(?:(?:metti|porta|imposta|set)(?: (?:lo|il|the))? )?(?:zoom|ingrandisci)(?: (?:al|a|to))? (?<n>.+?)" + Percent + "$");
            if (match.Success && (n = Hundred(match.Groups["n"].Value)) > 0) return new MiniCommand("zoom", "percent", n);
            if (Regex.IsMatch(s, @"^(?:(?:a )?dimension[ei] (?:reale|reali|originale|originali)|actual size)$")) return new MiniCommand("zoom", "percent", 100);
            foreach (var row in Phrases)
                for (int i = 2; i < row.Length; i++)
                    if (Regex.IsMatch(s, "^(?:" + row[i] + ")$"))
                        return row[0] == "full_screen" ? new MiniCommand(row[0], "on", row[1] == "on") : row[1].Length == 0 ? new MiniCommand(row[0]) :
                               new MiniCommand(row[0], row[0] == "rotate" ? "direction" : "change", row[1]);
            return null;
        }

        private static int Hundred(string words)
        {
            switch (words)
            {
                case "massimo": case "maximum": case "max": case "cento": case "one hundred": case "a hundred": return 100;
                case "meta": case "half": return 50;
                case "minimo": case "minimum": return 0;
                case "settanta": case "seventy": return 70;
                case "ottanta": case "eighty": return 80;
                case "novanta": case "ninety": return 90;
                case "duecento": case "two hundred": return 200;
                default: return TimePhrase.Number(words);
            }
        }
    }
}
