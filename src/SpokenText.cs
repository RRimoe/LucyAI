using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.13: what Lucy's voice reads. The voice model pronounces words well, but guesses at digits and symbols:
    // numbers, times, prices, sizes, keys, addresses and file names are written out first.
    internal static class SpokenText
    {
        private const RegexOptions Plain = RegexOptions.CultureInvariant;
        private const RegexOptions Loose = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        private static readonly string[] Units = { "zero", "uno", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci", "undici", "dodici",
            "tredici", "quattordici", "quindici", "sedici", "diciassette", "diciotto", "diciannove" };
        private static readonly string[] Tens = { "", "", "venti", "trenta", "quaranta", "cinquanta", "sessanta", "settanta", "ottanta", "novanta" };
        private static readonly string[] EnUnits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
            "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
        private static readonly string[] EnTens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

        internal static string Number(long n, bool english)
        {
            if (n < 0) return (english ? "minus " : "meno ") + Number(-n, english);
            if (english)
            {
                if (n < 20) return EnUnits[n];
                if (n < 100) return EnTens[n / 10] + (n % 10 == 0 ? "" : "-" + EnUnits[n % 10]);
                if (n < 1000) return EnUnits[n / 100] + " hundred" + (n % 100 == 0 ? "" : " and " + Number(n % 100, true));
                if (n >= 1100 && n < 2000 && n % 100 != 0) return Number(n / 100, true) + " " + (n % 100 < 10 ? "oh " : "") + Number(n % 100, true); // A year.
                foreach (var step in new[] { new KeyValuePair<long, string>(1000000000, " billion"), new KeyValuePair<long, string>(1000000, " million"), new KeyValuePair<long, string>(1000, " thousand") })
                    if (n >= step.Key) return Number(n / step.Key, true) + step.Value + (n % step.Key == 0 ? "" : (n % step.Key < 100 ? " and " : " ") + Number(n % step.Key, true));
            }
            if (n < 20) return Units[n];
            if (n < 100)
            {
                string tens = Tens[n / 10];
                if (n % 10 == 1 || n % 10 == 8) tens = tens.Substring(0, tens.Length - 1); // ventuno, ventotto
                return tens + (n % 10 == 0 ? "" : n % 10 == 3 ? "tré" : Units[n % 10]);
            }
            if (n < 1000) return (n / 100 == 1 ? "" : Units[n / 100]) + "cento" + (n % 100 == 0 ? "" : Number(n % 100, false));
            if (n < 1000000) return (n / 1000 == 1 ? "mille" : (n / 1000 % 10 == 1 && n / 1000 > 20 ? Number(n / 1000, false).TrimEnd('o') : Number(n / 1000, false)) + "mila") + (n % 1000 == 0 ? "" : Number(n % 1000, false));
            bool milliards = n >= 1000000000;
            long size = milliards ? 1000000000 : 1000000;
            return (n / size == 1 ? "un " + (milliards ? "miliardo" : "milione") : Number(n / size, false) + (milliards ? " miliardi" : " milioni")) +
                (n % size == 0 ? "" : " e " + Number(n % size, false));
        }

        // Digits one by one: phone numbers, codes, anything with a leading zero.
        private static string Digits(string digits, bool english)
        {
            var words = new List<string>();
            foreach (char c in digits) if (c >= '0' && c <= '9') words.Add((english ? EnUnits : Units)[c - '0']);
            return String.Join(" ", words.ToArray());
        }

        private static string Whole(string digits, bool english)
        {
            long n;
            return digits.Length > 1 && digits[0] == '0' || digits.Length > 10 || !Int64.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? Digits(digits, english) : Number(n, english);
        }

        // "2.500,75" in Italian and "2,500.75" in English.
        private static string Amount(string text, bool english, string money)
        {
            char thousands = english ? ',' : '.', point = english ? '.' : ',';
            int at = text.LastIndexOf(point);
            string whole = (at < 0 ? text : text.Substring(0, at)).Replace(thousands.ToString(), ""), rest = at < 0 ? "" : text.Substring(at + 1);
            if (money != null)
            {
                string spoken = (whole == "1" ? (english ? "one" : "un") : Whole(whole, english)) + " " + money;
                return rest.Trim('0').Length == 0 ? spoken : spoken + (english ? " and " : " e ") + Whole(rest.Length == 1 ? rest + "0" : rest.TrimStart('0'), english);
            }
            return Whole(whole, english) + (rest.Length == 0 ? "" : (english ? " point " : " virgola ") + (english || rest[0] == '0' || rest.Length > 2 ? Digits(rest, english) : Whole(rest, english)));
        }

        private static string Spell(string letters, bool english)
        {
            const string order = "abcdefghijklmnopqrstuvwxyz";
            string[] names = { "a", "bi", "ci", "di", "e", "effe", "gi", "acca", "i", "gei", "cappa", "elle", "emme", "enne", "o", "pi", "cu", "erre", "esse", "ti", "u", "vu", "doppia vu", "ics", "ipsilon", "zeta" };
            var words = new List<string>();
            foreach (char c in letters.ToLowerInvariant())
            {
                int i = order.IndexOf(c);
                if (i >= 0) words.Add(english ? c.ToString().ToUpperInvariant() : names[i]);
                else if (c >= '0' && c <= '9') words.Add((english ? EnUnits : Units)[c - '0']);
            }
            return String.Join(" ", words.ToArray());
        }

        internal static string Prepare(string text, bool english)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            Func<string, string, string> t = (it, en) => english ? en : it;
            string number = english ? @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?" : @"\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:,\d+)?";
            text = Regex.Replace(text, @"https?://(www\.)?", "", Loose);
            text = Regex.Replace(text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+", m => m.Value.Replace("@", t(" chiocciola ", " at ")).Replace(".", t(" punto ", " dot ")).Replace("_", " ").Replace("-", " "), Loose);
            // File names and sites: the ending is read as letters when it is not a word.
            text = Regex.Replace(text, @"(?<=[\w)])\.(xlsx?|docx?|pptx?|pdf|txt|csv|jpe?g|png|mp[34]|html?|zip|exe|eml|json)\b", m => t(" punto ", " dot ") + Spell(m.Groups[1].Value, english), Loose);
            text = Regex.Replace(text, @"(?<=\w)\.(com|it|org|net|eu|io|ai)\b", t(" punto ", " dot ") + "$1", Loose);
            text = Regex.Replace(text, @"(?<![\d.])\d{1,2}(\.\d{1,2}){2,}(?![\d.]*\d)", m => { // A version.
                var parts = new List<string>();
                foreach (string part in m.Value.Split('.')) parts.Add(Whole(part, english));
                return String.Join(t(" punto ", " point "), parts.ToArray());
            }, Plain);
            text = Regex.Replace(text, @"\bctrl\b", t("control", "control"), Loose);
            text = Regex.Replace(text, @"\bcanc\b", "canc", Loose);
            text = Regex.Replace(text, @"(?<=\w) ?\+ ?(?=\w)", ", ", Plain);
            text = Regex.Replace(text, @"(?<=, )[A-Z]\b", m => Spell(m.Value, english), Plain);
            text = Regex.Replace(text, @"(?<![\d.,:])([01]?\d|2[0-3])[:.]([0-5]\d)(?![\d.,:]\d|\d| ?(€|%|euro|MB|GB|KB))", m => {
                if (m.Value.IndexOf(':') < 0 && (english || !Regex.IsMatch(text.Substring(0, m.Index), @"\b(alle|dalle|ore|le) $", Loose))) return m.Value; // «3.10» may be a version.
                string hour = Number(Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), english), minutes = m.Groups[2].Value;
                return minutes == "00" ? (english ? hour + " o’clock" : hour) : hour + t(" e ", " ") + (minutes[0] == '0' ? t("zero ", "oh ") : "") + Number(Int32.Parse(minutes, CultureInfo.InvariantCulture), english);
            }, Plain);
            text = Regex.Replace(text, @"\b(\d{1,2})/(\d{1,2})/(\d{4})\b", m => {
                int a = Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = Int32.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int month = english ? a : b, day = english ? b : a;
                if (month < 1 || month > 12) return m.Value;
                string name = CultureInfo.GetCultureInfo(english ? "en-US" : "it-IT").DateTimeFormat.GetMonthName(month);
                return english ? name + " " + day + ", " + m.Groups[3].Value : (day == 1 ? "primo" : day.ToString(CultureInfo.InvariantCulture)) + " " + name + " " + m.Groups[3].Value;
            }, Plain);
            foreach (var money in new[] { new[] { "€|euro|EUR", "euro", "euros" }, new[] { @"\$|USD", "dollari", "dollars" }, new[] { "£|GBP", "sterline", "pounds" } })
            {
                string name = english ? money[2] : money[1];
                text = Regex.Replace(text, "(?:" + money[0].Split('|')[0] + @") ?(" + number + @")(?![\d])", m => Amount(m.Groups[1].Value, english, name), Plain);
                text = Regex.Replace(text, @"(?<![\d.,])(" + number + ") ?(?:" + money[0] + @")(?!\w)", m => Amount(m.Groups[1].Value, english, name), Plain);
            }
            text = Regex.Replace(text, @"(?<=\d) ?%", t(" per cento", " percent"), Plain);
            foreach (var unit in new[] { new[] { "KB", "kilobyte", "kilobytes" }, new[] { "MB", "megabyte", "megabytes" }, new[] { "GB", "gigabyte", "gigabytes" }, new[] { "TB", "terabyte", "terabytes" } })
                text = Regex.Replace(text, @"(?<=\d) ?" + unit[0] + @"\b", " " + (english ? unit[2] : unit[1]), Plain);
            text = Regex.Replace(text, @"(?<![\w.,])-(?=\d)", t("meno ", "minus "), Plain);
            text = Regex.Replace(text, @"(?<![\d.,])(?:" + number + @")(?![\d])", m => (m.Index > 0 && Char.IsLetter(text[m.Index - 1]) ? " " : "") + Amount(m.Value, english, null), Plain);
            text = Regex.Replace(text, @"\d+", m => " " + Whole(m.Value, english), Plain);
            text = text.Replace("&", t(" e ", " and ")).Replace("=", t(" uguale ", " equals ")).Replace("€", " euro ");
            text = Regex.Replace(text, @"[«»“”""*_#|\\/<>\[\]{}()·•→~^`]", " ", Plain);
            // Emoji and other symbols are for the eyes.
            var clean = new StringBuilder();
            foreach (char c in text)
            {
                var kind = Char.GetUnicodeCategory(c);
                if (kind != UnicodeCategory.OtherSymbol && kind != UnicodeCategory.Surrogate && kind != UnicodeCategory.Control && kind != UnicodeCategory.Format && c != '\uFE0F') clean.Append(c);
                else clean.Append(' ');
            }
            clean.Replace("trém", "trem").Replace("trée", "tree");
            return Regex.Replace(Regex.Replace(clean.ToString(), @"\s+", " ", Plain), @" (?=[.,;:!?…])", "", Plain).Trim();
        }

        // One piece at a time, so the first words are heard while the rest is still being prepared.
        internal static List<string> Pieces(string text)
        {
            var pieces = new List<string>();
            var piece = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                piece.Append(text[i]);
                bool stop = ".!?…\n".IndexOf(text[i]) >= 0 && (i + 1 == text.Length || text[i + 1] == ' ');
                bool pause = ",;:".IndexOf(text[i]) >= 0 && piece.Length > 90 || text[i] == ' ' && piece.Length > 220;
                if (!(stop && piece.Length >= 12) && !pause) continue;
                pieces.Add(piece.ToString().Trim());
                piece.Clear();
            }
            string last = piece.ToString().Trim();
            if (last.Length > 0) pieces.Add(last);
            pieces.RemoveAll(p => { foreach (char c in p) if (Char.IsLetterOrDigit(c)) return false; return true; });
            return pieces;
        }
    }
}
