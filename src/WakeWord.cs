using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.11: decides whether a transcript opens with «Ehi Lucy» and what was asked after it.
    // The recognizer writes the name in many ways ("Ei, Lucy", "Ey lusi", "È lusi", "Ей, Луси"): words are compared
    // by sound. It is the second check, on speech where the small spotter already thought it heard the name.
    internal static class WakeWord
    {
        private const RegexOptions Plain = RegexOptions.CultureInvariant;
        private static readonly Regex Clear = new Regex("^(ehi|hey|hei|ei|ey|he|eh|eih|ehy|ay|ai|hi)l(u|uu|ou|oo|o)(s|ss|c|sc|sh|z)(i|y|ie|ee|ey)$", Plain);
        // The recognizer often hears «ehi» as a single vowel. Accepted only as the very first word.
        private static readonly Regex Faint = new Regex("^(e|a|i|eil|eli|ei)l(u|uu|ou|oo)(s|ss|sh|z)(i|y|ie|ee|ey)$|^(e|a|i|eil)lucy$", Plain);
        // The name alone, too short for the recognizer to be precise.
        private static readonly Regex Short = new Regex("^(h?[eai][hiy]*)l?[uo](s|ss|c|sc|sh|z)(i|y|ie|ku)?$", Plain);
        // The name called alone, after the spotter heard it: "Rei Lucy", "Yeah Lucy", "I Lucy", "Lucy!". Not «dai», «mai», «la» or «di» Lucy.
        private static readonly Regex Called = new Regex("^((b|r|y|p|t|k|ab|ok)?(a|e|i|ye)+(i|y|j|h)?(a|h)?)?l(u|uu|ou|oo)(s|ss|c|sh|z)(i|y|ie|ee|ey)$", Plain);
        private static readonly Regex Other = new Regex("^(h?[eai][hiy]*)?lu(ca|cia|ce|ci|cio|cas|cida|igi)$", Plain);
        private const string Cyrillic = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
        private static readonly string[] Latin = { "a", "b", "v", "g", "d", "e", "e", "z", "z", "i", "i", "k", "l", "m", "n", "o", "p",
            "r", "s", "t", "u", "f", "h", "c", "c", "s", "s", "", "i", "", "e", "u", "a" };

        // Null when the name is not there, otherwise the request that follows it ("" when there is none).
        internal static string Command(string text, bool brief = false)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 2000) return null;
            var words = new List<string>();
            var ends = new List<int>();
            for (int i = 0; i < text.Length;)
            {
                if (!Char.IsLetterOrDigit(text[i])) { i++; continue; }
                int start = i;
                while (i < text.Length && Char.IsLetterOrDigit(text[i])) i++;
                words.Add(Fold(text.Substring(start, i - start)));
                ends.Add(i);
            }
            for (int first = 0; first < Math.Min(8, words.Count); first++)
            {
                string joined = "";
                for (int last = first; last < Math.Min(first + 4, words.Count); last++)
                {
                    joined += words[last];
                    if (Other.IsMatch(joined) && !(joined.EndsWith("luci") && Clear.IsMatch(joined))) continue;
                    if (Clear.IsMatch(joined) || (first == 0 && Faint.IsMatch(joined)) ||
                        (brief && first == 0 && last == words.Count - 1 && (Short.IsMatch(joined) || (Named(joined) && Called.IsMatch(joined)))))
                        return Tidy(text.Substring(ends[last]));
                }
            }
            return null;
        }

        private static bool Named(string word) { return word != "luci" && !word.EndsWith("aluci", StringComparison.Ordinal); } // «luci», «le luci»

        private static string Tidy(string rest)
        {
            rest = rest.Trim().TrimStart(',', '.', '!', '?', ';', ':', '…', '-', '–', ' ');
            bool any = false;
            foreach (char c in rest) any |= Char.IsLetterOrDigit(c);
            return any ? Char.ToUpper(rest[0], CultureInfo.InvariantCulture) + rest.Substring(1) : "";
        }

        internal static string Fold(string word)
        {
            var text = new StringBuilder();
            foreach (char raw in word.ToLowerInvariant().Normalize(NormalizationForm.FormC))
            {
                int at = Cyrillic.IndexOf(raw);
                if (at >= 0) { text.Append(Latin[at]); continue; }
                foreach (char c in raw.ToString().Normalize(NormalizationForm.FormD))
                    if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark &&
                        (text.Length == 0 || text[text.Length - 1] != c)) text.Append(c); // «illusi» sounds like «ilusi».
            }
            return text.ToString();
        }

        // The model knows 25 languages: a mumbled word may come back in another alphabet. It is not a request.
        internal static bool Foreign(string text)
        {
            foreach (char c in text ?? "") if (Char.IsLetter(c) && c >= '\u0250' && c < '\u1E00') return true;
            return false;
        }
    }
}
