using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LucyAI.Apps.Pdf
{
    internal struct PdfBox
    {
        internal float Left, Top, Right, Bottom;
        internal PdfBox(float left, float top, float right, float bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }
        internal bool Empty { get { return Right <= Left || Bottom <= Top; } }
        internal bool Contains(double x, double y) { return x >= Left && x < Right && y >= Top && y < Bottom; }
    }

    internal sealed class PdfLink
    {
        internal PdfBox Box;
        internal int Page = -1;      // A page of the same document, from 0.
        internal string Address;     // Or a web or mail address.

        // Only what a browser or a mail program opens: a document must not start programs or files.
        internal static string Safe(string address)
        {
            Uri uri;
            return Uri.TryCreate((address ?? "").Trim(), UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto) ? uri.AbsoluteUri : null;
        }
    }

    internal struct PdfHit { internal int Page, From, To; }

    // The characters of one page in reading order, each with its place. Filled by PdfFile, or by OCR for a scanned page.
    internal sealed class PdfPageText
    {
        internal const char Hyphen = '\u0002'; // A word split at the end of a line.
        private readonly StringBuilder text = new StringBuilder();
        private readonly List<PdfBox> boxes = new List<PdfBox>();
        private string raw;
        private string folded;
        private int[] origin;
        internal readonly List<PdfLink> Links = new List<PdfLink>();
        internal bool Scanned;

        internal string Raw { get { return raw ?? (raw = text.ToString()); } }
        internal int Length { get { return text.Length; } }
        internal bool Blank { get { return String.IsNullOrWhiteSpace(Raw); } }
        internal PdfBox Box(int index) { return boxes[index]; }

        internal void Add(uint code, PdfBox box)
        {
            raw = folded = null;
            string letters = code == 0 || code == 0xFFFE || code == 0xFFFF || code > 0x10FFFF || (code >= 0xD800 && code < 0xE000) ? "\uFFFD" : Char.ConvertFromUtf32((int)code);
            text.Append(letters);
            for (int i = 0; i < letters.Length; i++) boxes.Add(box);
        }

        // A recognized word: its letters share its width.
        internal void AddWord(string word, PdfBox box, bool newLine)
        {
            if (Length > 0) Add(newLine ? '\n' : ' ', new PdfBox());
            float step = (box.Right - box.Left) / Math.Max(1, word.Length);
            for (int i = 0; i < word.Length; i++)
            {
                raw = folded = null;
                text.Append(word[i]);
                boxes.Add(new PdfBox(box.Left + i * step, box.Top, box.Left + (i + 1) * step, box.Bottom));
            }
        }

        // For people and for the model: words split at the end of a line are whole again.
        internal string Clean() { return Clean(0, Length); }
        internal string Clean(int from, int to)
        {
            var result = new StringBuilder();
            string s = Raw;
            for (int i = Math.Max(0, from); i < Math.Min(to, s.Length); i++)
            {
                char c = s[i];
                if (c == Hyphen) { while (i + 1 < s.Length && (s[i + 1] == '\r' || s[i + 1] == '\n')) i++; continue; }
                if (c == '\r') { if (i + 1 < s.Length && s[i + 1] == '\n') continue; c = '\n'; }
                if (c == '\u00A0') c = ' ';
                if (c == '\uFFFD' || c == '\u00AD' || (c < ' ' && c != '\n' && c != '\t')) continue;
                result.Append(c);
            }
            return result.ToString();
        }

        // The gap between characters nearest to a point: 0 is before the first one.
        internal int Caret(double x, double y)
        {
            double best = Double.MaxValue;
            int at = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                if (b.Empty) continue;
                double dx = x < b.Left ? b.Left - x : x > b.Right ? x - b.Right : 0, dy = y < b.Top ? b.Top - y : y > b.Bottom ? y - b.Bottom : 0;
                double far = dx + dy * 4; // Prefer the same line.
                if (far >= best) continue;
                best = far;
                at = x > (b.Left + b.Right) / 2 ? i + 1 : i;
            }
            return at;
        }

        internal bool Over(double x, double y) { foreach (var b in boxes) if (b.Contains(x, y)) return true; return false; }

        internal PdfLink LinkAt(double x, double y) { return Links.FirstOrDefault(l => l.Box.Contains(x, y)); }

        internal void Word(double x, double y, out int from, out int to)
        {
            from = to = 0;
            for (int i = 0; i < boxes.Count; i++)
                if (boxes[i].Contains(x, y))
                {
                    from = i; to = i + 1;
                    if (!Char.IsLetterOrDigit(Raw[i])) return;
                    while (from > 0 && Char.IsLetterOrDigit(Raw[from - 1])) from--;
                    while (to < Length && Char.IsLetterOrDigit(Raw[to])) to++;
                    return;
                }
        }

        // One rectangle per line, to paint over the page.
        internal List<PdfBox> Lines(int from, int to)
        {
            var lines = new List<PdfBox>();
            for (int i = Math.Max(0, from); i < Math.Min(to, boxes.Count); i++)
            {
                var b = boxes[i];
                if (b.Empty) continue;
                if (lines.Count > 0)
                {
                    var last = lines[lines.Count - 1];
                    float height = Math.Min(b.Bottom - b.Top, last.Bottom - last.Top);
                    float shared = Math.Min(b.Bottom, last.Bottom) - Math.Max(b.Top, last.Top);
                    float gap = Math.Max(b.Left - last.Right, last.Left - b.Right);
                    if (shared > height / 2 && gap < height * 2)
                    {
                        lines[lines.Count - 1] = new PdfBox(Math.Min(last.Left, b.Left), Math.Min(last.Top, b.Top), Math.Max(last.Right, b.Right), Math.Max(last.Bottom, b.Bottom));
                        continue;
                    }
                }
                lines.Add(b);
            }
            return lines;
        }

        // Lower case without accents, one space between words, ligatures opened: «perche» finds «Perché», also across lines.
        internal static string Fold(string s, List<int> from = null)
        {
            var result = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == Hyphen) { while (i + 1 < s.Length && (s[i + 1] == '\r' || s[i + 1] == '\n')) i++; continue; }
                if (c == '\u00AD') continue;
                if (c < 128)
                {
                    if (c <= ' ') { if (result.Length > 0 && result[result.Length - 1] != ' ') { result.Append(' '); if (from != null) from.Add(i); } continue; }
                    result.Append(Char.ToLowerInvariant(c));
                    if (from != null) from.Add(i);
                    continue;
                }
                if (c == '\u2019' || c == '\u2018') c = '\'';
                else if (c == '\u201C' || c == '\u201D') c = '"';
                else if (c == '\u2013' || c == '\u2014' || c == '\u2011') c = '-';
                string open = Char.IsSurrogate(c) || c == '\uFFFD' ? c.ToString() : c.ToString().Normalize(NormalizationForm.FormKD);
                foreach (char part in open)
                {
                    if (CharUnicodeInfo.GetUnicodeCategory(part) == UnicodeCategory.NonSpacingMark) continue;
                    if (Char.IsWhiteSpace(part)) { if (result.Length == 0 || result[result.Length - 1] == ' ') continue; result.Append(' '); }
                    else result.Append(Char.ToLowerInvariant(part));
                    if (from != null) from.Add(i);
                }
            }
            return result.ToString();
        }

        internal IEnumerable<PdfHit> Find(string words, int page)
        {
            string wanted = Fold(words ?? "").Trim();
            if (wanted.Length == 0) yield break;
            if (folded == null)
            {
                var map = new List<int>(Length);
                string made = Fold(Raw, map);
                origin = map.ToArray();
                folded = made;
            }
            for (int at = 0; (at = folded.IndexOf(wanted, at, StringComparison.Ordinal)) >= 0; at += wanted.Length)
                yield return new PdfHit { Page = page, From = origin[at], To = origin[at + wanted.Length - 1] + 1 };
        }
    }

    // What Lucy reads to answer about a document: all of it when it fits, otherwise the passages that matter, in order.
    internal sealed class PdfExcerpt
    {
        internal string Text = "";
        internal bool Whole;                                       // Nothing was left out.
        internal int Best;                                         // The page that answers best, from 1; 0 when no word of the question is there.
        internal string BestText = "";
        internal readonly SortedSet<int> Pages = new SortedSet<int>(); // From 1.

        private sealed class Piece { internal int Page, Order; internal string Text; internal double Score; }
        private const int Size = 700;
        private static readonly HashSet<string> Common = new HashSet<string>((
            "che chi cosa come dove quando quanto quanti quale quali perche con per del della dello dei delle degli dal dalla nel nella nei nelle sul sulla " +
            "una uno gli sono questo questa quello quella documento file pdf pagina dice dimmi spiegami riassumi leggi parla the what which when where how why who " +
            "does this that with from for and are document page tell say says about summarize summarise read").Split(' '));

        // question empty: a summary, so passages from the whole length. pages holds each page's clean text.
        internal static PdfExcerpt Pick(IList<string> pages, string question, int max)
        {
            var result = new PdfExcerpt();
            var pieces = new List<Piece>();
            for (int i = 0; i < pages.Count; i++)
                foreach (string part in Split(pages[i])) pieces.Add(new Piece { Page = i + 1, Order = pieces.Count, Text = part });
            Func<Piece, int> cost = p => p.Text.Length + 16;
            var words = Keys(question);
            var chosen = new List<Piece>();
            int left = max;
            if (words.Count > 0 && pieces.Count > 0)
            {
                var folded = pieces.Select(p => " " + PdfPageText.Fold(p.Text).Replace('\'', ' ')).ToList();
                foreach (string word in words)
                {
                    var with = pieces.Where(p => folded[p.Order].Contains(" " + word)).ToList();
                    foreach (var p in with) p.Score += Math.Log(1 + (double)pieces.Count / with.Count);
                }
                foreach (var p in pieces.Where(p => p.Score > 0).OrderByDescending(p => p.Score).ThenBy(p => p.Order))
                {
                    if (cost(p) > left) continue;
                    chosen.Add(p);
                    left -= cost(p);
                    if (left < Size / 2) break;
                }
                // What comes before and after the best passages explains them.
                foreach (var p in chosen.ToArray())
                    foreach (int near in new[] { p.Order + 1, p.Order - 1 })
                    {
                        if (near < 0 || near >= pieces.Count || chosen.Contains(pieces[near]) || cost(pieces[near]) > left) continue;
                        chosen.Add(pieces[near]);
                        left -= cost(pieces[near]);
                    }
                if (chosen.Count > 0) { var best = chosen[0]; result.Best = best.Page; result.BestText = best.Text; }
            }
            if (pieces.Sum(cost) <= max) { result.Whole = true; return result.Fill(pieces); }
            if (chosen.Count == 0)
            {
                // The beginning says what the document is; then one passage every so often.
                int count = Math.Max(1, max / (int)Math.Ceiling(pieces.Average(cost)));
                for (int i = 0; i < count; i++)
                {
                    var p = pieces[(int)((long)i * pieces.Count / count)];
                    if (cost(p) > left || chosen.Contains(p)) continue;
                    chosen.Add(p);
                    left -= cost(p);
                }
                if (chosen.Count == 0) chosen.Add(new Piece { Page = pieces[0].Page, Text = pieces[0].Text.Substring(0, Math.Max(0, Math.Min(pieces[0].Text.Length, max - 16))) });
            }
            return result.Fill(chosen.OrderBy(p => p.Order));
        }

        // The part of a passage with most of the question's words, from the start of its sentence.
        internal static string Around(string passage, string question)
        {
            var words = Keys(question);
            var sentences = System.Text.RegularExpressions.Regex.Split(passage, @"(?<=[.!?;])\s+");
            int best = 0, most = -1;
            for (int i = 0; i < sentences.Length; i++)
            {
                string folded = " " + PdfPageText.Fold(sentences[i]).Replace('\'', ' ');
                int count = words.Count(w => folded.Contains(" " + w));
                if (count > most) { most = count; best = i; }
            }
            return String.Join(" ", sentences.Skip(best).Take(2));
        }

        // The words that matter in a question, without their endings: "canoni" finds "canone".
        private static List<string> Keys(string question)
        {
            return PdfPageText.Fold(question ?? "").Split(" .,;:!?'\"()/".ToCharArray(), StringSplitOptions.RemoveEmptyEntries)
                .Where(w => (w.Length > 2 || w.All(Char.IsDigit)) && !Common.Contains(w)).Select(w => w.Length > 6 ? w.Substring(0, w.Length - 2) : w.Length > 4 ? w.Substring(0, w.Length - 1) : w).Distinct().ToList();
        }

        private PdfExcerpt Fill(IEnumerable<Piece> pieces)
        {
            var text = new StringBuilder();
            int page = 0;
            foreach (var p in pieces)
            {
                if (p.Page != page) text.Append(text.Length == 0 ? "" : "\n").Append("[").Append(Lang.T("pag. ", "page ")).Append(p.Page).Append("]\n");
                page = p.Page;
                Pages.Add(page);
                text.Append(p.Text).Append('\n');
            }
            Text = text.ToString().TrimEnd();
            return this;
        }

        // Pieces of about Size characters, cut after a line or a sentence.
        private static IEnumerable<string> Split(string page)
        {
            string s = (page ?? "").Trim();
            while (s.Length > Size * 3 / 2)
            {
                int cut = s.LastIndexOf('\n', Size);
                if (cut < Size / 2) { cut = s.LastIndexOf(". ", Size, StringComparison.Ordinal); if (cut > 0) cut++; }
                if (cut < Size / 2) cut = s.LastIndexOf(' ', Size);
                if (cut < Size / 2) cut = Size;
                yield return s.Substring(0, cut).Trim();
                s = s.Substring(cut).Trim();
            }
            if (s.Length > 0) yield return s;
        }
    }
}
