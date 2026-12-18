using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    // Pure logic of contextual understanding and Guide me: no UIA provider, no window.
    internal static class GuideTests
    {
        private static Element Make(string id, string kind, ControlType type, string name, bool enabled = true)
        {
            return new Element { Id = id, Kind = kind, Type = type, Name = name, Enabled = enabled,
                                 Bounds = new Rect(10, 10, 40, 20) };
        }

        private static string Pick(IList<Element> elements, string target)
        {
            var chosen = Intent.Choose(Intent.Rank(elements, target));
            var ids = new List<string>();
            foreach (var element in chosen) ids.Add(element.Id);
            return String.Join(",", ids.ToArray());
        }

        private static bool Is(string text, string kind, string argument)
        {
            var intent = Intent.Parse(text);
            return intent.Kind == kind && intent.Argument == argument;
        }

        internal static void Run(Action<bool, string> check)
        {
            check(Intent.Normalize("  Dov’è  l'IMPOSTAZIONE, già?") == "dov e l impostazione gia", "normalize accents and apostrophes");
            check(Is("Lucy, dov’è il pulsante Esporta?", "guide", "esporta"), "guide: dov'è il pulsante");
            check(Is("Dove clicco per salvare?", "guide", "salvare"), "guide: dove clicco per");
            check(Is("Dove devo cliccare per stampare?", "guide", "stampare"), "guide: dove devo cliccare");
            check(Is("Come faccio a stampare?", "guide", "stampare"), "guide: come faccio a");
            check(Is("Mostrami Inserisci", "guide", "inserisci"), "guide: mostrami");
            check(Is("Ehi Lucy dovè il menu File per favore", "guide", "file"), "guide without apostrophe, polite");
            check(Is("Dov'è il menu?", "guide", "menu"), "guide: only filler keeps longer words");
            check(Is("Dov'è?", "unknown", ""), "guide without target");
            check(Is("Where is the export button?", "guide", "export"), "guide: where is the button");
            check(Is("Hey Lucy, where's Settings?", "guide", "settings"), "guide: where's");
            check(Is("Where do I click to save?", "guide", "save"), "guide: where do I click to");
            check(Is("Show me Insert", "guide", "insert"), "guide: show me");
            check(Is("How do I print?", "guide", "print"), "guide: how do I");
            check(Is("Cosa posso cliccare qui?", "list", ""), "list in Italian");
            check(Is("What can I click here?", "list", ""), "list in English");
            check(Is("Lascia stare", "cancel", "") && Is("Never mind.", "cancel", "") && Is("Annulla", "cancel", ""), "cancel");
            check(Is("Dov'è Annulla?", "guide", "annulla"), "annulla as a target, not a command");
            check(Is("Dove sono?", "app", "") && Is("Where am I?", "app", "") && Is("Cosa puoi fare?", "help", ""),
                "existing whole-sentence commands win");
            check(Is("Come stai?", "unknown", "") && Is("Apri il browser", "unknown", "") && Is("How are you?", "unknown", ""),
                "no guide without a guide phrase, no autonomous actions");
            check(SpeechText.Command("Lucy, dov'è Salva?") == "guide", "SpeechText.Command exposes the new kind");

            var word = new List<Element> {
                Make("e1", "tab", ControlType.TabItem, "File"),
                Make("e2", "tab", ControlType.TabItem, "Home"),
                Make("e3", "tab", ControlType.TabItem, "Inserisci"),
                Make("e4", "button", ControlType.Button, "Salva"),
                Make("e5", "button", ControlType.Button, "Salva con nome"),
                Make("e6", "button", ControlType.Button, "Stampa"),
                Make("e7", "button", ControlType.Button, "Esporta in PDF"),
                Make("e8", "button", ControlType.Button, "Opzioni"),
                Make("e9", "button", ControlType.Button, "Chiudi"),
                Make("e10", "listitem", ControlType.ListItem, "Relazione finale"),
                Make("e11", "button", ControlType.Button, "Salva"),
                Make("e12", "button", ControlType.Button, "Proprietà")
            };
            check(Pick(word, "salva") == "e4", "exact beats prefix; duplicate names collapse to the first");
            check(Pick(word, "save") == "e4", "English synonym prefers the short exact command");
            check(Pick(word, "salvare") == "e4", "Italian infinitive");
            check(Pick(word, "salva con nome") == "e5", "full multiword name");
            check(Pick(word, "esporta") == "e7" && Pick(word, "export") == "e7", "prefix and synonym");
            check(Pick(word, "print") == "e6" && Pick(word, "stampare") == "e6", "print synonyms");
            check(Pick(word, "insert") == "e3", "tab by English name");
            check(Pick(word, "settings") == "e8" && Pick(word, "impostazioni") == "e8", "settings, options, opzioni");
            check(Pick(word, "stmapa") == "e6", "Levenshtein for long words");
            check(Pick(word, "proprieta") == "e12", "accents ignored");
            check(Pick(word, "fila") == "", "no fuzzy matching for short words");
            check(Pick(word, "apri opzioni") == "e8", "light verbs defer to the object");
            check(Pick(word, "zebra") == "", "nothing found");
            check(Pick(word, "relazione") == "e10", "named list item");
            var twins = new List<Element> {
                Make("e1", "button", ControlType.Button, "Salva con nome"),
                Make("e2", "button", ControlType.Button, "Salva come modello"),
                Make("e3", "button", ControlType.Button, "Salvataggio automatico")
            };
            check(Pick(twins, "salva") == "e1,e2", "ambiguous names are announced, not guessed");
            var disabled = new List<Element> {
                Make("e1", "button", ControlType.Button, "Salva", false),
                Make("e2", "menuitem", ControlType.MenuItem, "Salva")
            };
            check(Pick(disabled, "salva") == "e2", "enabled control preferred");
            check(Intent.Distance("stampa", "stmapa", 2) == 2 && Intent.Distance("abc", "abcdef", 2) == 3, "bounded distance");

            var raws = new List<Raw> {
                new Raw { Type = ControlType.Button, Name = "Salva", Bounds = new Rect(0, 0, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "Salva", Bounds = new Rect(0, 0, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "Secret", Password = true, Bounds = new Rect(0, 30, 30, 20) },
                new Raw { Type = ControlType.Edit, Name = "Mario Rossi", Bounds = new Rect(0, 60, 30, 20) },
                new Raw { Type = ControlType.Document, Name = "Testo privato", Bounds = new Rect(0, 90, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "Nascosto", Offscreen = true, Bounds = new Rect(0, 120, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "Vuoto", Bounds = Rect.Empty },
                new Raw { Type = ControlType.ListItem, Name = "Cella modificabile", HasValue = true, Bounds = new Rect(0, 150, 30, 20) },
                new Raw { Type = ControlType.ListItem, Name = "Relazione\nfinale", Bounds = new Rect(0, 180, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "localized", AutomationId = "num7Button", Bounds = new Rect(0, 210, 30, 20) },
                new Raw { Type = ControlType.TabItem, Name = "Inserisci", Enabled = false, Bounds = new Rect(0, 240, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "", Bounds = new Rect(0, 270, 30, 20) }
            };
            var snapshot = Perception.Build(new IntPtr(5), 3, raws, 400);
            var names = new List<string>();
            foreach (var element in snapshot.Elements) names.Add(element.Id + ":" + element.Kind + ":" + element.Name);
            check(String.Join("|", names.ToArray()) == "e1:button:Salva|e2:listitem:Relazione finale|e3:button:7|e4:tab:Inserisci",
                "snapshot keeps only named commands and safe list items");
            check(!snapshot.Truncated && snapshot.Find("e3").Name == "7" && snapshot.Find("e9") == null, "find by id");
            check(Perception.Build(IntPtr.Zero, 0, raws, 2).Truncated, "element limit");
            snapshot.Taken = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
            check(snapshot.Fresh(new IntPtr(5), 3, snapshot.Taken.AddSeconds(1)), "fresh cache");
            check(!snapshot.Fresh(new IntPtr(5), 4, snapshot.Taken.AddSeconds(1)), "focus change invalidates cache");
            check(!snapshot.Fresh(new IntPtr(6), 3, snapshot.Taken) && !snapshot.Fresh(new IntPtr(5), 3, snapshot.Taken.AddSeconds(5)),
                "other window or old snapshot");

            var main = new List<string>();
            foreach (var element in Perception.Highlights(word, 5)) main.Add(element.Name);
            check(String.Join(",", main.ToArray()) == "File,Home,Inserisci,Salva,Salva con nome",
                "main commands: tabs first, no list items");
            var chrome = new List<Element> { Make("e1", "button", ControlType.Button, "Riduci a icona"),
                Make("e2", "button", ControlType.Button, "Close"), Make("e3", "button", ControlType.Button, "OK") };
            check(Perception.Highlights(chrome, 5).Count == 1, "window chrome is not a main command");

            var quoted = Make("e2", "button", ControlType.Button, "Say \"hi\"\\\n", false);
            check(Perception.Serialize(quoted) == "{\"id\":\"e2\",\"role\":\"button\",\"name\":\"Say \\\"hi\\\"\\\\\\u000a\",\"enabled\":false}",
                "element serialization escapes quotes and control characters");
            Lang.English = false;
            string payload = Perception.Payload("dov'è\nil menu", "WINWORD", snapshot, 4000);
            check(payload.StartsWith("{\"lang\":\"it\",\"text\":\"dov'è il menu\",\"app\":\"WINWORD\",\"elements\":[{\"id\":\"e1\"") &&
                payload.EndsWith("],\"truncated\":false}"), "payload for the local model");
            check(Perception.Payload("x", "app", snapshot, 120).EndsWith("\"truncated\":true}"), "payload budget");
            check(Perception.Payload("x", "app", null, 4000).Contains("\"elements\":[]"), "payload without snapshot");

            var plan = Json.Flat(" {\"action\":\"highlight\", \"target\":\"e2\",\"say\":\"Ecco \\u00e8 \\\"qui\\\"\"} ");
            check(plan != null && plan["action"] == "highlight" && plan["target"] == "e2" && plan["say"] == "Ecco è \"qui\"",
                "flat JSON plan");
            check(Json.Flat("{}") != null && Json.Flat("{\"a\":\"b\"} x") == null && Json.Flat("{\"a\":1}") == null &&
                Json.Flat("{\"a\":\"b\",\"a\":\"c\"}") == null && Json.Flat("{\"a\":\"b") == null &&
                Json.Flat("{\"a\":\"\\u12\"}") == null && Json.Flat("{\"a\":\"line\nbreak\"}") == null && Json.Flat(null) == null,
                "strict flat JSON");

            var target = new Rect(100, 100, 50, 20);
            var watch = new ClickWatch(target, false);
            check(!watch.Step(false, false, new Point(110, 110)), "no press");
            check(!watch.Step(true, true, new Point(10, 10)), "press outside");
            check(!watch.Step(true, false, new Point(110, 110)), "held button is not a new press");
            check(watch.Step(true, false, new Point(110, 110)) == false && !watch.Step(false, false, new Point(110, 110)) &&
                watch.Step(true, false, new Point(102, 98)), "new press inside, with tolerance");
            var quick = new ClickWatch(target, false);
            check(quick.Step(false, true, new Point(120, 110)), "quick click between polls");
            check(!new ClickWatch(target, true).Step(true, false, new Point(110, 110)), "button already down at start");
            check(!new ClickWatch(Rect.Empty, false).Step(true, true, new Point(0, 0)), "no target bounds");

            check(Perception.Here(Make("e1", "button", ControlType.Button, "Esporta")) == "Eccolo: pulsante Esporta.", "Italian guide sentence");
            check(Perception.Here(Make("e1", "tab", ControlType.TabItem, "Inserisci")) == "Eccola: scheda Inserisci.", "Italian feminine role");
            Lang.English = true;
            check(Perception.Here(Make("e1", "button", ControlType.Button, "Export", false)) ==
                "Here it is: the Export button. It’s disabled right now.", "English guide sentence");
        }
    }
}
