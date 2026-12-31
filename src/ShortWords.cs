using System;
using System.Collections.Generic;
using System.Text;

namespace LucyAI
{
    // 1.13: a request of one or two words is too short for the recognizer to know the language: «cerca» comes back as "Черка"
    // or "Cerka", «sì» as "See". When the whole request sounds exactly like one of the words Lucy expects, that word is used.
    // Only equal sounds, never similar ones: everything else stays as it was heard.
    internal static class ShortWords
    {
        private static readonly string[] Italian = { "Sì", "No", "Annulla", "Conferma", "Continua", "Procedi", "Va bene", "Grazie", "Basta", "Stop", "Ferma",
            "Aiuto", "Avanti", "Indietro", "Cerca", "Leggi", "Salva", "Apri", "Chiudi", "Pausa", "Scrivi", "Invia" };
        // How a listener who expects English writes the Italian word, after Fold has made double letters single.
        private static readonly Dictionary<string, string> Heard = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "c", "Sì" }, { "enola", "Annulla" }, { "anola", "Annulla" }, { "procedy", "Procedi" }, { "va ben", "Va bene" },
            { "veben", "Va bene" }, { "vabin", "Va bene" }, { "vebin", "Va bene" }, { "weben", "Va bene" }, { "verbein", "Va bene" } };
        private static readonly Dictionary<string, string> Sounds = Table();

        private static Dictionary<string, string> Table()
        {
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string word in Italian) table[Sound(word)] = word;
            return table;
        }

        internal static string Fix(string text, bool english)
        {
            if (english || String.IsNullOrWhiteSpace(text) || text.Length > 16) return text;
            string word;
            if (text.Trim(' ', '.', ',', '!', '?').Equals("see", StringComparison.OrdinalIgnoreCase)) return "Sì"; // «se» is another word.
            string plain = Plain(text);
            if (Heard.TryGetValue(plain, out word)) return word;
            // «Sì» confirms things: only its own spellings count, not "Sy" or "Cy".
            return Sounds.TryGetValue(Sound(text), out word) && (word != "Sì" || plain == "si") ? word : text;
        }

        // Lower case letters without accents, other alphabets in Latin letters, one space between words.
        private static string Plain(string text)
        {
            var words = new List<string>();
            foreach (string part in text.Split(new[] { ' ', '-', '.', ',', '!', '?', '…' }, StringSplitOptions.RemoveEmptyEntries)) words.Add(WakeWord.Fold(part));
            return String.Join(" ", words.ToArray());
        }

        // Italian spelling and the ways the other 24 languages write the same sounds.
        internal static string Sound(string text)
        {
            bool cyrillic = WakeWord.Foreign(text);
            string word = Plain(text.Replace("č", "ch").Replace("Č", "Ch").Replace("Ч", "ch").Replace("ч", "ch"));
            var sound = new StringBuilder();
            for (int i = 0; i < word.Length; i++)
            {
                char c = word[i], next = i + 1 < word.Length ? word[i + 1] : ' ';
                if (c == 'c' && next == 'h' && i + 2 < word.Length && "ei".IndexOf(word[i + 2]) >= 0 && !Slavic(text)) { sound.Append('k'); i++; } // «chiudi»
                else if (c == 'c' && next == 'h') { sound.Append('C'); i++; }
                else if (c == 'c' && "eiy".IndexOf(next) >= 0) sound.Append('C');
                else if (c == 'c' || c == 'q') sound.Append('k');
                else if (c == 'w') sound.Append('v');
                else if (c == 'y' || c == 'j') sound.Append('i');
                else if (c == 'z' && cyrillic) sound.Append('z');
                else if (c != 'h') sound.Append(c);
            }
            return sound.ToString();
        }

        private static bool Slavic(string text) { return text.IndexOfAny(new[] { 'č', 'Č', 'ч', 'Ч' }) >= 0; }
    }
}
