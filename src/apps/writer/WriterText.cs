using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Writer
{
    // Changes to the words of a paragraph that keep the look of what stays.
    internal static class WriterText
    {
        internal struct Letter
        {
            internal char Char;
            internal string Object;
            internal DocFormat Format;
        }

        internal static List<Letter> Letters(DocPara para)
        {
            var all = new List<Letter>();
            foreach (var piece in para.Pieces)
                if (piece.Object != null) all.Add(new Letter { Char = '\uFFFC', Object = piece.Object, Format = piece.Format });
                else foreach (char c in piece.Text) all.Add(new Letter { Char = c, Format = piece.Format });
            return all;
        }

        internal static void Set(DocPara para, IEnumerable<Letter> letters)
        {
            para.Pieces.Clear();
            foreach (var l in letters)
                if (l.Object != null) para.Pieces.Add(new DocPiece { Object = l.Object, Format = l.Format });
                else para.Add(l.Char.ToString(), l.Format);
        }

        // Where the words are. Whole words, unless what is asked for begins or ends with something else.
        internal static List<int> Find(string text, string words)
        {
            var found = new List<int>();
            if (words.Length == 0) return found;
            for (int at = 0; (at = text.IndexOf(words, at, StringComparison.CurrentCultureIgnoreCase)) >= 0; at += words.Length)
            {
                int end = at + words.Length;
                if (end > text.Length) break;
                if (Char.IsLetterOrDigit(words[0]) && at > 0 && Char.IsLetterOrDigit(text[at - 1])) continue;
                if (Char.IsLetterOrDigit(words[words.Length - 1]) && end < text.Length && Char.IsLetterOrDigit(text[end])) continue;
                found.Add(at);
            }
            return found;
        }

        internal static int Replace(DocPara para, string words, string with)
        {
            var places = Find(para.Text, words);
            if (places.Count == 0) return 0;
            var letters = Letters(para);
            for (int i = places.Count - 1; i >= 0; i--)
            {
                var format = letters[places[i]].Format;
                bool capital = Char.IsUpper(letters[places[i]].Char) && Char.IsLower(words[0]);
                letters.RemoveRange(places[i], words.Length);
                letters.InsertRange(places[i], with.Select((c, n) => new Letter { Char = n == 0 && capital ? Char.ToUpper(c) : c, Format = format }));
            }
            Set(para, letters);
            return places.Count;
        }

        // A rewritten paragraph: the words that stay keep their look, pictures and notes stay where they were.
        internal static void Rewrite(DocPara para, string text)
        {
            var old = Tokens(Letters(para));
            var plain = new DocFormat();
            if (old.Count > 0) plain = old[0][0].Format;
            var fresh = Tokens(text.Replace("\uFFFC", "").Select(c => new Letter { Char = c, Format = plain }).ToList());
            var result = new List<Letter>();
            if ((long)old.Count * fresh.Count > 4000000)
            {
                foreach (var token in fresh) result.AddRange(token);
                result.AddRange(old.SelectMany(t => t).Where(l => l.Object != null));
                Set(para, result);
                return;
            }
            Func<List<Letter>, string> word = t => t[0].Object ?? new string(t.Select(l => l.Char).ToArray());
            var a = old.Select(word).ToArray();
            var b = fresh.Select(word).ToArray();
            var common = new int[a.Length + 1, b.Length + 1];
            for (int i = a.Length - 1; i >= 0; i--)
                for (int j = b.Length - 1; j >= 0; j--) common[i, j] = a[i] == b[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            var near = plain;
            for (int i = 0, j = 0; i < a.Length || j < b.Length;)
            {
                if (i < a.Length && j < b.Length && a[i] == b[j]) { result.AddRange(old[i]); near = old[i][0].Format; i++; j++; }
                else if (i < a.Length && (j >= b.Length || common[i + 1, j] >= common[i, j + 1]))
                {
                    if (old[i][0].Object != null) result.AddRange(old[i]);
                    else if (a[i].Trim().Length > 0) near = old[i][0].Format;
                    i++;
                }
                else { result.AddRange(fresh[j].Select(l => new Letter { Char = l.Char, Format = near })); j++; }
            }
            Set(para, result);
        }

        private static List<List<Letter>> Tokens(List<Letter> letters)
        {
            var tokens = new List<List<Letter>>();
            foreach (var l in letters)
            {
                var last = tokens.Count == 0 ? null : tokens[tokens.Count - 1];
                bool joins = last != null && l.Object == null && last[0].Object == null && Char.IsLetterOrDigit(l.Char) && Char.IsLetterOrDigit(last[last.Count - 1].Char);
                if (joins) last.Add(l); else tokens.Add(new List<Letter> { l });
            }
            return tokens;
        }

        // --- text from the user or the writing model -------------------------------------------------

        private static readonly Regex Heading = new Regex(@"^(#{1,6})\s+(.+?)\s*#*$"), Bullet = new Regex(@"^(\s*)(?:[-*•–]\s+)(.+)$"), Numbered = new Regex(@"^(\s*)\d{1,3}[.)]\s+(.+)$");
        private static readonly Regex Strong = new Regex(@"\*\*(?<b>[^*\n]+?)\*\*|__(?<b>[^_\n]+?)__|(?<![\*\w])\*(?<i>[^\s*][^*\n]*?)\*(?![\*\w])");

        // The light marks that writing models use: # headings, - and 1. lists, **bold**, *italic*. look gives the format of a style.
        internal static List<DocPara> Paragraphs(string text, Func<string, string> style, Func<string, DocFormat> look)
        {
            var all = new List<DocPara>();
            int group = -1; // Below zero: never the number of a list in the file.
            string kind = "";
            foreach (string raw in (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0) continue;
                if (Regex.IsMatch(line, @"^\s*(?:```.*|-{3,}|\*{3,})$")) continue;
                Match head = Heading.Match(line), dot = Bullet.Match(line), number = Numbered.Match(line);
                string name = "", words = line, list = "";
                int level = 0;
                if (head.Success) { int depth = head.Groups[1].Length; name = depth == 1 && all.Count == 0 ? "title" : "heading " + Math.Min(3, depth); words = head.Groups[2].Value; }
                else if (dot.Success || number.Success)
                {
                    var item = dot.Success ? dot : number;
                    list = dot.Success ? "bullet" : "number";
                    level = Math.Min(8, item.Groups[1].Value.Replace("\t", "    ").Length / 2);
                    words = item.Groups[2].Value;
                }
                if (list.Length > 0 && (kind.Length == 0 || (level == 0 && list != kind))) group--;
                if (list.Length == 0 || level == 0) kind = list;
                var para = new DocPara { Style = style(name), List = list, Level = level, Group = list.Length > 0 ? group : 0 };
                var format = look(para.Style);
                int at = 0;
                foreach (Match m in Strong.Matches(words))
                {
                    para.Add(words.Substring(at, m.Index - at), format);
                    var strong = format;
                    if (m.Groups["b"].Success) strong.Bold = true; else strong.Italic = true;
                    para.Add(m.Groups["b"].Success ? m.Groups["b"].Value : m.Groups["i"].Value, strong);
                    at = m.Index + m.Length;
                }
                para.Add(words.Substring(at), format);
                all.Add(para);
            }
            return all;
        }

        // The answer of the writing model as the new words of one paragraph, or null when it cannot be one.
        internal static string Answer(string reply, string before)
        {
            string text = (reply ?? "").Replace("\r\n", "\n").Trim();
            text = Regex.Replace(text, @"^<<<\s*|\s*>>>$", "").Trim();
            text = Regex.Replace(text, @"\*\*([^*\n]+)\*\*", "$1");
            foreach (string pair in new[] { "\"\"", "«»", "“”" })
                if (text.Length > 2 && text[0] == pair[0] && text[text.Length - 1] == pair[1] && before.Trim().IndexOf(pair[0]) != 0) text = text.Substring(1, text.Length - 2).Trim();
            text = Regex.Replace(text, @"\n\s*\n+", "\n");
            // The model stops at its limit in the middle of a sentence: half a paragraph must not replace a whole one.
            if (text.Length > 500 && Regex.IsMatch(before, @"[.!?…][»”""')\s]*$") && !Regex.IsMatch(text, @"[.!?…:;][»”""')\s]*$")) return null;
            return text.Length == 0 || text.Length > before.Length * 4 + 600 ? null : text;
        }

        internal static int CountWords(string text) { return Regex.Matches(text ?? "", @"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*").Count; }
    }
}
