using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// 1.2 memory: LONG-term memory, facts the user asks Lucy to keep ("ricorda che mia moglie si chiama Anna").
// (Memory.cs is the short-term memory of what happened on screen; this file never touches it.)
//
// %APPDATA%\LucyAI\facts.json: {"facts":[{"text","created","source","category"}]} as UTF-8, the whole file
// DPAPI-encrypted for the current Windows user (purpose "LucyAI.facts.v1"). At most MaxFacts facts.
// Passwords, PINs, codes, IBANs and card numbers are refused (Refusal), never stored.
// Phrases work without the model: remember / list / forget (one, by words, all after a "sì") / ask.
// "ricorda che / ricordati che / remember that" = a fact; "ricordami di / alle / tra" stays a reminder (Tasks.cs).
// Facts reach the model only as a "facts" list in the request JSON (Attach), rendered by the model
// inside the fenced data block of the user message; an external brain gets them only with the user's opt-in.
namespace LucyAI
{
    internal sealed class Fact
    {
        internal string Text = "";
        internal DateTime Created;
        internal string Source = Facts.Chat;      // voice | chat | mcp
        internal string Category = Facts.Other;   // person | preference | place | work | other
    }

    // What a sentence asks of the long-term memory. Kind: remember, list, forget-number, forget-text, forget-all, ask.
    internal sealed class FactCommand
    {
        internal string Kind = "";
        internal string Text = "";   // remember: the fact as said; forget-text: the words; ask: the key word
        internal int Number;         // forget-number: 1-based
        internal bool Strong;        // ask: a "who/what is the name" question, answered "I don't know" when nothing matches
    }

    internal static class Facts
    {
        internal const int MaxFacts = 200, MaxText = 300, MaxSent = 8, MaxSentChars = 800, MaxSpoken = 15;
        internal const string Purpose = "LucyAI.facts.v1";
        internal const string Voice = "voice", Chat = "chat", Mcp = "mcp";
        internal const string Person = "person", Preference = "preference", Place = "place", Work = "work", Other = "other";
        private const string Stamp = "yyyy-MM-dd'T'HH:mm:ss";
        private const int MaxFileBytes = 1 << 20;

        internal static string FilePath { get { return Path.Combine(BrainConfig.Folder, "facts.json"); } }

        // --- phrases ----------------------------------------------------------------------------------

        // On the raw words, so names and addresses keep their case.
        private static readonly Regex RememberRx = new Regex(
            @"^\W*(?:(?:ehi|ciao|hey|ok|okay)\W+)?(?:lucy|luci)?\W*(?:(?:per favore|please)\W+)?" +
            @"(?:ricorda|ricordati|ricordatelo|ricordate|tieni a mente|memorizza|segnati|remember|keep in mind)" +
            @"(?:\s+(?:bene|per sempre|forever))?\s*(?:\bche\b|\bthat\b|:)\s*(?<t>.+?)[\s.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex ForgetTextRx = new Regex(
            @"^\W*(?:lucy\W+)?(?:(?:per favore|please)\W+)?(?:dimentica|dimenticati|scordati|forget)\s+(?:\bche\b|\bthat\b)\s*(?<t>.+?)[\s.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        // A time or day in the fact: a reminder in disguise, left to Tasks ("ricordati che domani alle 15 ho il dentista").
        private static readonly Regex TimeRx = new Regex(
            @"\b(?:alle \d|alle ore|all una|a mezzogiorno|tra \d|fra \d|tra (?:un|una|mezz)|fra (?:un|una|mezz)|domani|dopodomani|stasera|stamattina|stanotte|oggi|" +
            @"at \d|in \d+ (?:min|hour)|in an hour|in half an hour|tomorrow|tonight|this (?:evening|afternoon|morning)|today)\b");
        private static readonly Regex Prefix = new Regex(@"^(?:(?:(?:ehi|ciao|hey|ok|okay) )?(?:lucy|luci|lusi) |per favore |please )+");
        private static readonly Regex ListRx = new Regex(
            @"^(?:(?:cosa|che cosa|che|quali cose) (?:sai|ricordi|ti ricordi|hai memorizzato|conosci) (?:di me|su di me)|" +
            @"(?:cosa|che cosa) ti ho (?:chiesto|detto) di ricordare|(?:quali sono )?i tuoi ricordi(?: su di me)?|" +
            @"(?:mostrami|elenca|elencami|dimmi) (?:i )?(?:tuoi )?ricordi(?: su di me)?|cosa ricordi di me|" +
            @"what do you (?:know|remember) about me|what have i asked you to remember|(?:list|show|show me) (?:my|your) (?:facts|memories))$");
        private static readonly Regex ForgetAllRx = new Regex(
            @"^(?:dimentica|dimenticati|scordati|cancella) (?:tutto (?:di me|su di me|quello che sai di me|cio che sai di me)|" +
            @"tutti i (?:ricordi|miei dati|tuoi ricordi)|tutto quello che ti ho chiesto di ricordare)|" +
            @"forget (?:everything|all) (?:about me|you know about me|i asked you to remember)$");
        private static readonly Regex ForgetNumberRx = new Regex(
            @"^(?:dimentica|dimenticati|scordati|forget|(?:cancella|elimina|delete|remove) (?:il |the )?(?:ricordo|fact|memory)) " +
            @"(?:(?:il|la|lo|l|the|ricordo|fatto|numero|n|nr|number|fact|memory) )*(?<n>\d{1,3}|" + NumberWords + @")$");
        private const string NumberWords = "uno|una|due|tre|quattro|cinque|sei|sette|otto|nove|dieci|one|two|three|four|five|six|seven|eight|nine|ten";
        private static readonly Regex AskRx = new Regex(
            @"^(?<w>come si chiama(?:no)?|chi e|chi sono|qual e|quale e|qual era|quali sono|dove (?:e|abita|lavora|vive|sta)|quando e|" +
            @"what s|whats|what is|what are|who s|who is|who are|where (?:is|does|do)|when is) (?<q>.*?\b(?:mio|mia|miei|mie|my) .+)$");

        internal static FactCommand Parse(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            string s = Prefix.Replace(Intent.Normalize(text), "");
            if (Regex.IsMatch(s, @"^(?:ricordami|ricordarmi|remind me)\b")) return null; // Always a reminder (Tasks.cs).
            var match = RememberRx.Match(text.Trim());
            if (match.Success)
            {
                string fact = Regex.Replace(match.Groups["t"].Value, @"\s+", " ").Trim();
                fact = Regex.Replace(fact, @"[\s,]+(?:per favore|please|grazie|thanks)$", "", RegexOptions.IgnoreCase).Trim();
                if (fact.Length == 0 || TimeRx.IsMatch(Intent.Normalize(fact))) return null;
                return new FactCommand { Kind = "remember", Text = fact };
            }
            if (ListRx.IsMatch(s)) return new FactCommand { Kind = "list" };
            if (ForgetAllRx.IsMatch(s)) return new FactCommand { Kind = "forget-all" };
            match = ForgetNumberRx.Match(s);
            if (match.Success)
            {
                int number = Number(match.Groups["n"].Value);
                if (number > 0) return new FactCommand { Kind = "forget-number", Number = number };
            }
            match = ForgetTextRx.Match(text.Trim());
            if (match.Success && Intent.Normalize(match.Groups["t"].Value).Length > 0)
                return new FactCommand { Kind = "forget-text", Text = match.Groups["t"].Value.Trim() };
            match = AskRx.Match(s);
            if (match.Success)
            {
                string after = Regex.Match(match.Groups["q"].Value, @"\b(?:mio|mia|miei|mie|my) (?<k>.+)$").Groups["k"].Value;
                string key = null;
                foreach (string word in after.Split(' '))
                    if (word.Length >= 3 && !Stop.Contains(word) && word != "nome" && word != "name") { key = word; break; }
                if (key == null) return null;
                string w = match.Groups["w"].Value;
                bool strong = w.StartsWith("come si chiama", StringComparison.Ordinal) || w.StartsWith("chi ", StringComparison.Ordinal) ||
                              w.StartsWith("who", StringComparison.Ordinal) || Regex.IsMatch(s, @"\b(?:nome|name)\b");
                return new FactCommand { Kind = "ask", Text = key, Strong = strong };
            }
            return null;
        }

        private static int Number(string value)
        {
            int n;
            if (Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
            string[] words = NumberWords.Split('|');
            int i = Array.IndexOf(words, value);
            if (i < 0) return 0;
            // uno, una, due … dieci (11 words), then one … ten.
            return i < 11 ? (i == 0 || i == 1 ? 1 : i) : i - 10;
        }

        // --- what may be stored ---------------------------------------------------------------------

        private static readonly Regex SecretWord = new Regex(
            @"\b(?:password|passwd|passw|pwd|pass|parola d ordine|parola chiave|pin|puk|otp|cvv|cvc|cvv2|iban|seed|token|" +
            @"chiave api|api key|frase di recupero|recovery phrase|codice segreto|secret code|passcode|passphrase)\b");
        private static readonly Regex CodeWord = new Regex(@"\b(?:codice|codici|code|codes|combinazione|combination|chiave|key)\b");
        private static readonly Regex Iban = new Regex(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]){11,30}\b");

        internal static bool Secret(string text) { return SecretWord.IsMatch(Intent.Normalize(text)); }

        // Why the text must not be stored, or null when it may be.
        internal static string Refusal(string text)
        {
            string s = Intent.Normalize(text);
            string digits = Regex.Replace(text ?? "", @"[\s\-.]", "");
            bool longRun = Regex.IsMatch(digits, @"\d{13,}");
            bool iban = Iban.IsMatch((text ?? "").ToUpperInvariant());
            bool code = CodeWord.IsMatch(s) && Regex.IsMatch(text ?? "", @"\d");
            if (!SecretWord.IsMatch(s) && !longRun && !iban && !code) return null;
            return Lang.T("Non salvo password, PIN, codici, IBAN o numeri di carta, nemmeno cifrati: è più sicuro tenerli in un gestore di password.",
                          "I don’t store passwords, PINs, codes, IBANs or card numbers, not even encrypted: a password manager keeps them safer.");
        }

        // --- categories -----------------------------------------------------------------------------

        private static readonly string[][] CategoryWords = {
            new[] { Person, "moglie", "marito", "figlio", "figlia", "figli", "madre", "mamma", "padre", "papa", "fratello", "sorella", "nonno", "nonna",
                    "zio", "zia", "cugino", "cugina", "nipote", "fidanzato", "fidanzata", "compagno", "compagna", "amico", "amica", "suocera", "suocero",
                    "wife", "husband", "son", "daughter", "mother", "mom", "mum", "father", "dad", "brother", "sister", "grandma", "grandpa",
                    "uncle", "aunt", "cousin", "friend", "boyfriend", "girlfriend", "partner", "chiama", "chiamano", "called", "named", "compleanno", "birthday" },
            new[] { Work, "capo", "collega", "colleghi", "ufficio", "lavoro", "lavora", "azienda", "ditta", "cliente", "clienti", "responsabile", "riunione",
                    "boss", "colleague", "colleagues", "office", "work", "job", "company", "client", "customer", "manager", "meeting" },
            new[] { Place, "abito", "abita", "vivo", "vive", "casa", "indirizzo", "via", "citta", "paese", "piazza", "parcheggio",
                    "live", "lives", "home", "address", "street", "city", "town" },
            new[] { Preference, "preferisco", "preferisce", "preferito", "preferita", "piace", "piacciono", "odio", "amo", "sempre", "mai",
                    "prefer", "favorite", "favourite", "like", "love", "hate", "always", "never" }
        };

        internal static string Category(string text)
        {
            var words = new HashSet<string>(Intent.Normalize(text).Split(' '), StringComparer.Ordinal);
            foreach (var group in CategoryWords)
                for (int i = 1; i < group.Length; i++)
                    if (words.Contains(group[i])) return group[0];
            return Other;
        }

        internal static bool IsCategory(string value)
        {
            return value == Person || value == Preference || value == Place || value == Work || value == Other;
        }

        // --- the list -------------------------------------------------------------------------------

        // Adds (or refreshes the same fact). answer: what Lucy says either way.
        internal static bool Add(List<Fact> list, string text, string source, DateTime now, out string answer)
        {
            text = Clean(text);
            if (text.Length == 0) { answer = Lang.T("Cosa devo ricordare? Per esempio «ricorda che mia moglie si chiama Anna».", "What should I remember? For example “remember that my wife is called Anna”."); return false; }
            if (text.Length > MaxText) { answer = Lang.T("È un po’ lungo: dimmelo in una frase più breve.", "That’s a bit long: tell me in a shorter sentence."); return false; }
            string refusal = Refusal(text);
            if (refusal != null) { answer = refusal; return false; }
            string key = Intent.Normalize(text);
            var same = list.FirstOrDefault(f => Intent.Normalize(f.Text) == key);
            if (same != null) list.Remove(same);
            else if (list.Count >= MaxFacts)
            {
                answer = Lang.T("Ho già " + MaxFacts + " ricordi: dimenticane qualcuno prima, per esempio «dimentica la numero 3».",
                                "I already keep " + MaxFacts + " facts: forget some first, like “forget number 3”.");
                return false;
            }
            list.Add(new Fact { Text = text, Created = now, Source = source == Voice || source == Mcp ? source : Chat, Category = Category(text) });
            answer = Lang.T("Va bene, me lo ricordo: «", "Okay, I’ll remember: “") + text + Lang.T("».", "”.");
            return true;
        }

        internal static string Clean(string text)
        {
            var plain = new StringBuilder();
            foreach (char c in text ?? "") plain.Append(Char.IsControl(c) ? ' ' : c);
            return Regex.Replace(plain.ToString(), @"\s+", " ").Trim();
        }

        internal static string Describe(IList<Fact> list)
        {
            if (list.Count == 0)
                return Lang.T("Non mi hai ancora chiesto di ricordare niente. Prova «ricorda che mia moglie si chiama Anna».",
                              "You haven’t asked me to remember anything yet. Try “remember that my wife is called Anna”.");
            var text = new StringBuilder(Lang.T("Ecco cosa ricordo di te: ", "Here’s what I remember about you: "));
            for (int i = 0; i < list.Count && i < MaxSpoken; i++)
                text.Append(i == 0 ? "" : "; ").Append(i + 1).Append(". ").Append(list[i].Text);
            text.Append('.');
            if (list.Count > MaxSpoken)
                text.Append(Lang.T(" E altri " + (list.Count - MaxSpoken) + ": li vedi tutti nel menu «Cosa ricordo di te…».",
                                   " And " + (list.Count - MaxSpoken) + " more: see them all under “What I remember…” in the menu."));
            return text.ToString();
        }

        // Facts that contain every content word of the words ("che mia moglie si chiama Anna" → that fact).
        internal static List<Fact> Matching(IList<Fact> list, string words)
        {
            var wanted = Stems(words);
            if (wanted.Count == 0) return new List<Fact>();
            return list.Where(f => { var have = Stems(f.Text); return wanted.All(have.Contains); }).ToList();
        }

        // Fixed-phrase answer to "come si chiama mia moglie?", or null to let the question go on (a weak question, no match).
        internal static string Answer(IList<Fact> list, FactCommand ask)
        {
            var found = Matching(list, ask.Text);
            if (found.Count == 0)
                return ask.Strong ? Lang.T("Non lo so: non me l’hai detto. Se vuoi, dimmi «ricorda che…».", "I don’t know: you haven’t told me. If you like, say “remember that…”.") : null;
            return Lang.T("Mi hai detto: ", "You told me: ") + String.Join("; ", found.Take(3).Select(f => f.Text).ToArray()) + ".";
        }

        private static readonly Regex Address = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}");

        // "scrivi una mail al mio capo": the one address remembered for "capo", or null (none, or more than one).
        internal static string AddressFor(IList<Fact> list, string who)
        {
            if (String.IsNullOrWhiteSpace(who) || who.IndexOf('@') >= 0) return null;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var fact in Matching(list, who))
                foreach (Match match in Address.Matches(fact.Text)) found.Add(match.Value.TrimEnd('.'));
            return found.Count == 1 ? found.First() : null;
        }

        // --- relevance: which facts go with a request to the model ------------------------------------

        private static readonly HashSet<string> Stop = new HashSet<string>(StringComparer.Ordinal) {
            "che", "chi", "come", "cosa", "con", "per", "del", "della", "dello", "dei", "degli", "delle", "dal", "dalla", "nel", "nella", "sul",
            "sulla", "una", "uno", "gli", "le", "mio", "mia", "miei", "mie", "tuo", "tua", "suo", "sua", "non", "piu", "anche", "sono", "sei",
            "era", "fai", "fare", "puoi", "questo", "questa", "quello", "quella", "alla", "allo", "agli", "alle", "dove", "quando", "qual", "quale",
            "the", "and", "for", "with", "that", "this", "what", "who", "whose", "where", "when", "which", "you", "your", "are", "was", "were", "can",
            "please", "lucy", "about", "from", "into", "his", "her", "their", "its", "has", "have", "had", "per favore", "favore", "grazie", "thanks"
        };

        internal static HashSet<string> Stems(string text)
        {
            var stems = new HashSet<string>(StringComparer.Ordinal);
            foreach (string word in Intent.Normalize(text).Split(' '))
            {
                if (word.Length < 3 || Stop.Contains(word)) continue;
                stems.Add(word.Length > 5 ? word.Substring(0, 5) : word);
            }
            return stems;
        }

        // At most max facts and chars characters, the most overlapping first (newest on ties); none without overlap.
        internal static List<Fact> Relevant(IList<Fact> list, string request, int max = MaxSent, int chars = MaxSentChars)
        {
            var wanted = Stems(request);
            var chosen = new List<Fact>();
            if (wanted.Count == 0) return chosen;
            int total = 0;
            var ranked = list.Select(f => new { Fact = f, Score = Stems(f.Text).Count(wanted.Contains) })
                             .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenByDescending(x => x.Fact.Created);
            foreach (var item in ranked)
            {
                if (chosen.Count >= max) break;
                if (total + item.Fact.Text.Length > chars) continue;
                chosen.Add(item.Fact);
                total += item.Fact.Text.Length;
            }
            return chosen;
        }

        // The request JSON with "facts":[...] added before its closing brace; unchanged without facts.
        internal static string Attach(string requestJson, IList<Fact> facts)
        {
            if (facts == null || facts.Count == 0 || requestJson == null) return requestJson;
            int end = requestJson.LastIndexOf('}');
            if (end < 0) return requestJson;
            var items = new List<object>();
            foreach (var fact in facts) items.Add(fact.Text);
            string head = requestJson.Substring(0, end).TrimEnd();
            return head + (head.EndsWith("{", StringComparison.Ordinal) ? "" : ",") + "\"facts\":" + MiniJson.Write(items) + requestJson.Substring(end);
        }

        // --- storage --------------------------------------------------------------------------------

        internal static string ToJson(IList<Fact> list)
        {
            var items = new List<object>();
            foreach (var fact in list)
                items.Add(MiniJson.Map("text", fact.Text, "created", fact.Created.ToString(Stamp, CultureInfo.InvariantCulture),
                                       "source", fact.Source, "category", fact.Category));
            return MiniJson.Write(MiniJson.Map("facts", items));
        }

        // Never null; anything invalid is skipped. Sensitive text saved by mistake is dropped too.
        internal static List<Fact> FromJson(string json)
        {
            var list = new List<Fact>();
            var items = MiniJson.Parse(json) is IDictionary<string, object> root && root.TryGetValue("facts", out object raw) ? raw as List<object> : null;
            if (items == null) return list;
            foreach (var item in items)
            {
                var map = item as IDictionary<string, object>;
                string text = Clean(MiniJson.Str(map, "text"));
                if (text.Length == 0 || text.Length > MaxText || Refusal(text) != null || list.Count >= MaxFacts) continue;
                DateTime created;
                if (!DateTime.TryParseExact(MiniJson.Str(map, "created") ?? "", Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out created))
                    created = DateTime.MinValue;
                string source = MiniJson.Str(map, "source"), category = MiniJson.Str(map, "category");
                list.Add(new Fact { Text = text, Created = created, Source = source == Voice || source == Mcp ? source : Chat,
                                    Category = IsCategory(category) ? category : Category(text) });
            }
            return list;
        }

        internal static List<Fact> Load(string path, IProtector protector)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0 || info.Length > MaxFileBytes) return new List<Fact>();
                byte[] plain = protector.Unprotect(File.ReadAllBytes(path));
                return plain == null ? new List<Fact>() : FromJson(new UTF8Encoding(false).GetString(plain));
            }
            catch (Exception) { return new List<Fact>(); }
        }

        // Atomic: a crash leaves the old or the new file. False on errors (nothing half-written).
        internal static bool Save(IList<Fact> list, string path, IProtector protector)
        {
            try
            {
                byte[] data = protector.Protect(new UTF8Encoding(false).GetBytes(ToJson(list)));
                if (data == null) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllBytes(temp, data);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
