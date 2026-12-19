using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LucyAI
{
    // 1.2 memory: long-term facts. Phrases (and the boundary with reminders), refusals, relevance, categories, storage.
    internal static class FactsTests
    {
        private sealed class Xor : IProtector
        {
            public byte[] Protect(byte[] data) { return data.Select(b => (byte)(b ^ 0x5A)).ToArray(); }
            public byte[] Unprotect(byte[] data) { return Protect(data); }
        }

        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            try { Lang.English = false; Body(check); }
            finally { Lang.English = english; }
        }

        private static string Kind(string text)
        {
            var command = Facts.Parse(text);
            return command == null ? null : command.Kind;
        }

        private static void Body(Action<bool, string> check)
        {
            // --- phrases ---------------------------------------------------------------------------------
            var c = Facts.Parse("Ricorda che mia moglie si chiama Anna.");
            check(c != null && c.Kind == "remember" && c.Text == "mia moglie si chiama Anna", "facts: ricorda che");
            c = Facts.Parse("Lucy, ricordati che il mio capo è Marco Rossi, marco@esempio.it");
            check(c != null && c.Kind == "remember" && c.Text == "il mio capo è Marco Rossi, marco@esempio.it", "facts: ricordati che keeps case and address");
            c = Facts.Parse("remember that I prefer short emails please");
            check(c != null && c.Kind == "remember" && c.Text == "I prefer short emails", "facts: remember that");
            check(Kind("ricorda che preferisco le mail brevi") == "remember", "facts: preference");
            check(Kind("cosa sai di me?") == "list" && Kind("What do you know about me?") == "list" && Kind("cosa ti ho chiesto di ricordare") == "list", "facts: list");
            c = Facts.Parse("dimentica la numero 2");
            check(c != null && c.Kind == "forget-number" && c.Number == 2, "facts: forget number");
            c = Facts.Parse("forget number three");
            check(c != null && c.Kind == "forget-number" && c.Number == 3, "facts: forget number words");
            c = Facts.Parse("dimentica che preferisco le mail brevi");
            check(c != null && c.Kind == "forget-text" && c.Text == "preferisco le mail brevi", "facts: forget that");
            check(Kind("dimentica tutto di me") == "forget-all" && Kind("forget everything about me") == "forget-all", "facts: forget all");
            c = Facts.Parse("come si chiama mia moglie?");
            check(c != null && c.Kind == "ask" && c.Text == "moglie" && c.Strong, "facts: ask name");
            c = Facts.Parse("what's my wife's name?");
            check(c != null && c.Kind == "ask" && c.Text == "wife" && c.Strong, "facts: ask name en");
            c = Facts.Parse("dov'è il mio file?");
            check(c == null || (c.Kind == "ask" && !c.Strong), "facts: 'where is my…' is a weak question");

            // --- the boundary with reminders (Tasks.cs) ----------------------------------------------------
            foreach (string reminder in new[] { "ricordami alle 15 di chiamare Marco", "ricordami domani di pagare la bolletta",
                                                "ricordami tra 10 minuti di uscire", "ricordami di comprare il latte", "ricordami che devo uscire",
                                                "ricordati di chiamare la mamma", "remind me at 3 pm to call Mark", "remind me that the shop closes",
                                                "ricordati che domani alle 15 ho il dentista", "remember that tomorrow at 9 I have a meeting",
                                                "dimentica tutto", "cancella il promemoria 2", "dimentica la procedura fattura" })
                check(Facts.Parse(reminder) == null, "facts: not a fact: " + reminder);
            check(Tasks.Parse("ricordami alle 15 di chiamare Marco", new DateTime(2026, 12, 19, 10, 0, 0)) != null, "facts: the reminder still schedules");

            // --- what may be stored ------------------------------------------------------------------------
            foreach (string secret in new[] { "la password della mail è Pippo123", "il PIN del bancomat è 1234", "il mio IBAN è IT60X0542811101000000123456",
                                              "la carta 4111 1111 1111 1111", "il codice del cancello è 4589", "my api key is sk-abc" })
                check(Facts.Refusal(secret) != null, "facts: refused: " + secret);
            foreach (string fine in new[] { "mia moglie si chiama Anna", "il numero di Marco è 333 1234567", "abito in via Roma 12", "preferisco le mail brevi" })
                check(Facts.Refusal(fine) == null, "facts: allowed: " + fine);
            var list = new List<Fact>();
            string answer;
            check(!Facts.Add(list, "la password è segreta1", Facts.Voice, DateTime.Now, out answer) && list.Count == 0 && answer.Contains("password"), "facts: add refuses and says why");
            check(Facts.Add(list, "mia moglie si chiama Anna", Facts.Voice, new DateTime(2026, 1, 1), out answer) && answer.Contains("Anna"), "facts: add");
            check(Facts.Add(list, "il mio capo è Marco Rossi, marco@esempio.it", Facts.Chat, new DateTime(2026, 2, 1), out answer), "facts: add 2");
            check(Facts.Add(list, "preferisco le mail brevi", Facts.Mcp, new DateTime(2026, 3, 1), out answer), "facts: add 3");
            check(Facts.Add(list, "Mia moglie si chiama Anna", Facts.Voice, new DateTime(2026, 4, 1), out answer) && list.Count == 3, "facts: same fact not duplicated");
            var many = new List<Fact>();
            for (int i = 0; i < Facts.MaxFacts; i++) many.Add(new Fact { Text = "fatto " + i });
            check(!Facts.Add(many, "uno di troppo", Facts.Chat, DateTime.Now, out answer) && many.Count == Facts.MaxFacts, "facts: at most MaxFacts");

            // --- categories --------------------------------------------------------------------------------
            check(Facts.Category("mia moglie si chiama Anna") == Facts.Person, "facts: person");
            check(Facts.Category("il mio capo è Marco Rossi") == Facts.Work, "facts: work");
            check(Facts.Category("abito in via Roma 12") == Facts.Place, "facts: place");
            check(Facts.Category("preferisco le mail brevi") == Facts.Preference, "facts: preference");
            check(Facts.Category("la macchina è una Panda") == Facts.Other, "facts: other");

            // --- relevance ---------------------------------------------------------------------------------
            var chosen = Facts.Relevant(list, "scrivi una mail al mio capo che arrivo tardi");
            check(chosen.Count == 2 && chosen.Any(f => f.Text.Contains("Marco")) && chosen.Any(f => f.Text.Contains("brevi")), "facts: relevant to the mail");
            check(Facts.Relevant(list, "apri la calcolatrice").Count == 0, "facts: nothing relevant");
            var big = new List<Fact>();
            for (int i = 0; i < 30; i++) big.Add(new Fact { Text = "capo numero " + i + " " + new string('x', 120), Created = new DateTime(2026, 1, 1).AddDays(i) });
            var capped = Facts.Relevant(big, "il mio capo");
            check(capped.Count <= Facts.MaxSent && capped.Sum(f => f.Text.Length) <= Facts.MaxSentChars && capped[0].Text.StartsWith("capo numero 29"), "facts: capped, newest first");
            check(Facts.AddressFor(list, "capo") == "marco@esempio.it" && Facts.AddressFor(list, "moglie") == null, "facts: address for the boss");

            // --- fixed-phrase answers ----------------------------------------------------------------------
            string said = Facts.Answer(list, Facts.Parse("come si chiama mia moglie?"));
            check(said != null && said.Contains("Anna"), "facts: answer from facts");
            said = Facts.Answer(list, Facts.Parse("come si chiama mio figlio?"));
            check(said != null && said.StartsWith("Non lo so"), "facts: does not know");
            check(Facts.Answer(list, new FactCommand { Kind = "ask", Text = "file" }) == null, "facts: weak question falls through");
            check(Facts.Matching(list, "preferisco le mail brevi").Count == 1, "facts: forget by words");
            check(Facts.Describe(list).Contains("1. ") && Facts.Describe(new List<Fact>()).Contains("ricorda che"), "facts: describe");

            // --- request JSON ------------------------------------------------------------------------------
            string request = "{\"lang\":\"it\",\"text\":\"x\"}";
            check(Facts.Attach(request, null) == request && Facts.Attach(request, new List<Fact>()) == request, "facts: no facts, request unchanged");
            string attached = Facts.Attach(request, new List<Fact> { new Fact { Text = "dice \"ciao\"" } });
            object parsed = MiniJson.Parse(attached);
            var map = parsed as IDictionary<string, object>;
            var items = map == null ? null : map["facts"] as List<object>;
            check(items != null && items.Count == 1 && (string)items[0] == "dice \"ciao\"" && MiniJson.Str(map, "text") == "x", "facts: attached as a JSON list");

            // --- storage -----------------------------------------------------------------------------------
            string path = Path.Combine(Path.GetTempPath(), "lucy-facts-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                check(Facts.Save(list, path, new Xor()), "facts: save");
                check(!File.ReadAllText(path).Contains("Anna"), "facts: not plain text on disk");
                var again = Facts.Load(path, new Xor());
                check(again.Count == 3 && again[0].Text == list[0].Text && again[0].Source == list[0].Source && again[0].Category == Facts.Work &&
                      again[0].Created == list[0].Created, "facts: load round trip");
                check(Facts.FromJson("{\"facts\":[{\"text\":\"il pin è 1234\"},{\"text\":\"ok\",\"category\":\"weird\",\"source\":\"evil\"}]}").Count == 1 &&
                      Facts.FromJson("{\"facts\":[{\"text\":\"ok\",\"category\":\"weird\",\"source\":\"evil\"}]}")[0].Source == Facts.Chat, "facts: load drops secrets and bad fields");
                check(Facts.Load(path + ".missing", new Xor()).Count == 0 && Facts.FromJson("garbage").Count == 0, "facts: missing or bad file");
            }
            finally { try { File.Delete(path); } catch (Exception) { } }
        }
    }
}
