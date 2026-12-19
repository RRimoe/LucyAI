using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    // 1.0 "hands": typing text and pressing allowlisted keys, spoken phrases, Guide me wording, task
    // history, and the app a task opened taking it over.
    internal static class HandsTests
    {
        private static string Kinds(List<Intent> parts)
        {
            if (parts == null) return "null";
            var kinds = new List<string>();
            foreach (var part in parts) kinds.Add(part.Kind + ":" + part.Argument);
            return String.Join("|", kinds.ToArray());
        }

        private static string Shape(List<Piece> pieces)
        {
            var shape = new List<string>();
            foreach (var piece in pieces) shape.Add(piece.Text != null ? "'" + piece.Text + "'" : "<" + piece.Key + ">");
            return String.Join(" ", shape.ToArray());
        }

        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            try
            {
                Pure(check);
                Desktop(check);
            }
            finally { Lang.English = english; }
        }

        private static void Pure(Action<bool, string> check)
        {
            // The allowlist: exactly these combinations, each with a virtual key.
            check(Keys.Allowed.Length == 31, "keys: 31 allowed combinations");
            foreach (string combo in Keys.Allowed)
            {
                List<ushort> modifiers;
                ushort vk;
                bool extended;
                check(Keys.Map(combo, out modifiers, out vk, out extended) && vk != 0, "keys: " + combo + " maps to a virtual key");
            }
            List<ushort> mods;
            ushort key;
            bool ext;
            check(Keys.Map("ctrl+n", out mods, out key, out ext) && mods.Count == 1 && mods[0] == 0x11 && key == 0x4E && !ext, "keys: ctrl+n");
            check(Keys.Map("shift+tab", out mods, out key, out ext) && mods[0] == 0x10 && key == 0x09, "keys: shift+tab");
            check(Keys.Map("down", out mods, out key, out ext) && mods.Count == 0 && key == 0x28 && ext, "keys: arrows are extended");
            check(!Keys.Map("alt+f4", out mods, out key, out ext) && !Keys.Map("ctrl+shift+escape", out mods, out key, out ext), "keys: outside the allowlist");
            check(Keys.Exact("Ctrl + N") == "ctrl+n" && Keys.Exact("ENTER") == "enter" && Keys.Exact("esc") == "escape", "keys: model spelling");
            check(Keys.Exact("alt+f4") == null && Keys.Exact("win+r") == null && Keys.Exact("ctrl+alt+delete") == null &&
                  Keys.Exact("ctrl+w") == null && Keys.Exact("") == null && Keys.Exact(null) == null, "keys: model cannot leave the allowlist");

            // Spoken forms.
            check(Keys.Spoken("invio") == "enter" && Keys.Spoken("enter") == "enter" && Keys.Spoken("return") == "enter", "spoken: enter");
            check(Keys.Spoken("controllo più esse") == "ctrl+s" && Keys.Spoken("ctrl+s") == "ctrl+s" && Keys.Spoken("control n") == "ctrl+n", "spoken: ctrl combos");
            check(Keys.Spoken("ctrl più home") == "ctrl+home" && Keys.Spoken("maiusc tab") == "shift+tab" && Keys.Spoken("shift plus tab") == "shift+tab", "spoken: modifiers");
            check(Keys.Spoken("freccia giù") == "down" && Keys.Spoken("down arrow") == "down" && Keys.Spoken("freccia in su") == "up", "spoken: arrows");
            check(Keys.Spoken("pagina giù") == "pagedown" && Keys.Spoken("page up") == "pageup" && Keys.Spoken("esc") == "escape", "spoken: navigation");
            check(Keys.Spoken("il tasto fine") == "end" && Keys.Spoken("home key") == "home" && Keys.Spoken("tasto canc") == "delete", "spoken: marked keys");
            check(Keys.Spoken("fine") == null && Keys.Spoken("home") == null && Keys.Spoken("delete") == null && Keys.Spoken("elimina") == null,
                  "spoken: button names stay buttons");
            check(Keys.Spoken("ok") == null && Keys.Spoken("salva") == null && Keys.Spoken("a") == null && Keys.Spoken("alt f4") == null &&
                  Keys.Spoken("ctrl s invio") == null && Keys.Spoken("ctrl shift esc") == null, "spoken: not a key");
            check(Keys.Say("ctrl+n") == "Ctrl + N" && Keys.Say("enter") == "Invio" && Keys.Say("down") == "freccia giù", "say: Italian");

            // Intents: "premi OK" still clicks, a key combination presses it.
            var intent = Intent.Parse("Premi invio");
            check(intent.Kind == "keys" && intent.Argument == "enter", "intent: premi invio");
            intent = Intent.Parse("premi OK");
            check(intent.Kind == "click" && intent.Argument == "ok", "intent: premi OK clicks");
            check(Intent.Parse("Clicca Salva").Kind == "click", "intent: clicca Salva clicks");
            check(Intent.Parse("Premi Fine").Kind == "click", "intent: premi Fine (wizard button) clicks");
            intent = Intent.Parse("press ctrl+s");
            check(intent.Kind == "keys" && intent.Argument == "ctrl+s", "intent: press ctrl+s");
            intent = Intent.Parse("Lucy, premi control n");
            check(intent.Kind == "keys" && intent.Argument == "ctrl+n", "intent: premi control n");
            intent = Intent.Parse("premi il tasto Tab");
            check(intent.Kind == "keys" && intent.Argument == "tab", "intent: premi il tasto Tab");
            intent = Intent.Parse("Press the enter key");
            check(intent.Kind == "keys" && intent.Argument == "enter", "intent: press the enter key");

            // Typing keeps the case of the words as written.
            intent = Intent.Parse("scrivi Ciao Mondo");
            check(intent.Kind == "type" && intent.Argument == "Ciao Mondo", "intent: scrivi keeps case");
            intent = Intent.Parse("Lucy, scrivi Ciao Mondo.");
            check(intent.Kind == "type" && intent.Argument == "Ciao Mondo", "intent: recognizer full stop dropped");
            intent = Intent.Parse("Type «Hello World.»");
            check(intent.Kind == "type" && intent.Argument == "Hello World.", "intent: quoted text kept whole");
            intent = Intent.Parse("digita 12,50");
            check(intent.Kind == "type" && intent.Argument == "12,50", "intent: digita");
            intent = Intent.Parse("write Hello please");
            check(intent.Kind == "type" && intent.Argument == "Hello", "intent: write … please");
            intent = Intent.Parse("scrivi: la data di oggi");
            check(intent.Kind == "type" && intent.Argument == "la data di oggi", "intent: colon means dictation");
            check(Intent.Parse("scrivi una mail a Mario").Kind != "type", "intent: a task, not dictation");
            check(Intent.Parse("write a poem").Kind != "type", "intent: write a poem is a task");
            check(Intent.Parse("scrivi").Kind != "type", "intent: nothing to type");

            // Chains keep the typed case; names with "e" stay whole.
            check(Kinds(Intent.Split("Scrivi Ciao e premi invio")) == "type:Ciao|keys:enter", "chain: type then enter");
            check(Kinds(Intent.Split("Apri Blocco note e scrivi Buongiorno a tutti")) == "open:blocco note|type:Buongiorno a tutti", "chain: open then type");
            check(Intent.Split("scrivi pane, latte e uova") == null && Intent.Parse("scrivi pane, latte e uova").Argument == "pane, latte e uova",
                  "chain: a list stays one text");

            // "apri Excel e crea una tabella…": open first, then a model-led task.
            var names = new List<string> { "Excel", "Word", "Bianco e nero" };
            intent = Intent.Lead("Apri Excel, crea un file nuovo e fai una tabella con 3 colonne: nomi, cose, città", names);
            check(intent != null && intent.Kind == "open" && intent.Argument == "excel", "lead: apri Excel, …");
            intent = Intent.Lead("apri Excel e crea una tabella con 3 colonne: nomi, cose, città", names);
            check(intent != null && intent.Kind == "open" && intent.Argument == "excel", "lead: apri Excel e …");
            intent = Intent.Lead("passa a Word e fai un riassunto", names);
            check(intent != null && intent.Kind == "switch" && intent.Argument == "word", "lead: switch first");
            check(Intent.Lead("Apri Bianco e nero", names) == null, "lead: a name with e stays whole");
            intent = Intent.Lead("Lucy, apri Bianco e nero, poi togli il colore", names);
            check(intent != null && intent.Argument == "bianco nero", "lead: wake word, then a name with e");
            check(Intent.Lead("Dov'è Salva e Stampa?", names) == null, "lead: questions are not tasks");
            check(Intent.Lead("apri Excel", names) == null, "lead: nothing after the app");

            // Text pieces: Tab and Enter between runs of characters.
            check(Shape(Typing.Pieces("nomi\tcose\tcittà\n")) == "'nomi' <tab> 'cose' <tab> 'città' <enter>", "pieces: tab and enter");
            check(Shape(Typing.Pieces("a\r\nb\rc")) == "'a' <enter> 'b' <enter> 'c'", "pieces: CR LF is one Enter");
            check(Shape(Typing.Pieces("x\u0007y")) == "'xy'", "pieces: control characters dropped");
            var long70 = Typing.Pieces(new string('a', 70));
            check(long70.Count == 3 && long70[0].Text.Length == 32 && long70[2].Text.Length == 6, "pieces: chunks of 32");
            var emoji = Typing.Pieces(new string('a', 31) + "\U0001F600" + "b");
            check(emoji.Count == 2 && emoji[0].Text.Length == 33 && Char.IsLowSurrogate(emoji[0].Text[32]), "pieces: surrogate pair kept together");
            check(Typing.Pieces("").Count == 0 && Typing.Count("nomi\tcose") == 9, "pieces: empty and count");

            // Guide me tells; the log and the history never hold the typed text.
            check(Typing.Instruction("nomi\tcose\n") == "scrivi «nomi», premi Tab, scrivi «cose» e premi Invio", "tell: instruction");
            check(Typing.Tell("keys", "", "ctrl+n", "Ctrl + N") == "Ora premi Ctrl + N.", "tell: keys");
            check(Typing.Tell("type", "Ciao", "", "Ciao") == "Ora scrivi «Ciao».", "tell: text");
            check(Typing.Tell("open", "", "", "Excel") == "Apri «Excel» dal menu Start.", "tell: open");
            check(Typing.Instruction(new string('x', 400)) == "scrivi «" + new string('x', 60) + "…»", "tell: long text shortened");
            check(Typing.Instruction("a\tb\tc\td\te\tf").EndsWith(", …", StringComparison.Ordinal), "tell: many pieces shortened");
            check(Typing.History("type", "nomi\tcose\tcittà", "", "", "edit", "Nome", false) == "typed 15 characters into edit Nome", "history: typed");
            check(Typing.History("type", "Ciao", "", "", null, null, false) == "typed 4 characters", "history: typed into focus");
            check(Typing.History("keys", "", "ctrl+n", "Ctrl + N", null, null, false) == "pressed ctrl+n", "history: keys");
            check(Typing.History("open", "", "", "Excel", null, null, false) == "opened Excel", "history: opened");
            check(Typing.History("type", "Ciao", "", "", null, null, true) == "asked the user to type 4 characters", "history: told");
            check(Typing.Logged("segreto123", "Nome") == "Nome (10 chars)" && Typing.Logged("abc", "") == "3 chars", "log: only the length");
            check(Typing.Label("riga uno\triga due") == "riga uno riga due" && Typing.Label(new string('z', 90)).Length == 41, "label: one short line");

            // Never into consoles, terminals, the Run box or Start search.
            check(Typing.CommandWindow("ConsoleWindowClass", "cmd") && Typing.CommandWindow("CASCADIA_HOSTING_WINDOW_CLASS", "WindowsTerminal") &&
                  Typing.CommandWindow("", "powershell_ise") && Typing.CommandWindow("#32770", "explorer") &&
                  Typing.CommandWindow("Windows.UI.Core.CoreWindow", "SearchHost"), "refuse: command windows");
            check(!Typing.CommandWindow("XLMAIN", "EXCEL") && !Typing.CommandWindow("Notepad", "Notepad") && !Typing.CommandWindow("#32770", "EXCEL"),
                  "refuse: ordinary apps are fine");

            // The "focused" hint: role and label, never the content or a password field.
            check(Typing.Focused("dataitem", "A1", false, "nomi") == "dataitem A1", "focused: Excel cell");
            check(Typing.Focused("edit", "Casella nome", false, "") == "edit Casella nome", "focused: labelled field");
            check(Typing.Focused("edit", "Mario Rossi", false, "Mario Rossi") == "edit", "focused: label repeating content dropped");
            check(Typing.Focused("edit", "Mario Rossi", false, null) == "edit", "focused: unknown content, role only");
            check(Typing.Focused("edit", "Password", true, "") == "", "focused: nothing for passwords");
            check(Typing.Focused("document", new string('d', 300), false, "").Length <= Typing.MaxFocused, "focused: bounded");
            check(Typing.Role("ControlType.DataItem") == "dataitem", "focused: role from UIA");
            check(Typing.FieldName("Nome", "", false) == "Nome" && Typing.FieldName("Mario Rossi", "Mario Rossi", false) == "" &&
                  Typing.FieldName("Nome", null, false) == "" && Typing.FieldName("Nome", "", true) == "", "field: listed only by a safe label");

            // A task follows the app it opened.
            check(Typing.SameApp("Excel", "EXCEL", "Cartella1 - Excel") && Typing.SameApp("Blocco note", "Notepad", "Senza titolo - Blocco note"),
                  "same app: process or title");
            check(!Typing.SameApp("Excel", "Notepad", "Senza titolo - Blocco note") && !Typing.SameApp("", "EXCEL", "Excel"), "same app: other apps");
        }

        // --- desktop types below (WPF / UI Automation): not in the Linux scratch check ---
        private static void Desktop(Action<bool, string> check)
        {
            Verb verb;
            check(Actions.FromIntent(new Intent("type", "Ciao"), out verb) && verb == Verb.Type, "verb: type");
            check(Actions.FromIntent(new Intent("keys", "enter"), out verb) && verb == Verb.Keys, "verb: keys");
            check(Actions.Decide(Mode.Guide, Verb.Type, false) == Gate.Tell && Actions.Decide(Mode.Guide, Verb.Keys, false) == Gate.Tell, "gate: Guide me tells");
            check(Actions.Decide(Mode.Act, Verb.Type, false) == Gate.Execute && Actions.Decide(Mode.Act, Verb.Keys, false) == Gate.Execute, "gate: Act types");
            check(Actions.Decide(Mode.Observe, Verb.Type, false) == Gate.Describe && Actions.Decide(Mode.Guide, Verb.Open, false) == Gate.AskAct, "gate: Observe describes");
            var plan = new Plan { Verb = Verb.Type, Mode = Mode.Act, Text = "segreto123", Label = Typing.Label("segreto123") };
            check(!Actions.Sensitive(plan), "gate: typing is not a sensitive click");
            string line = Actions.LogLine(DateTime.UtcNow, Mode.Act, Verb.Type, "EXCEL", "edit", Typing.Logged(plan.Text, "Nome"), "done");
            check(line.Contains("\ttype\t") && line.Contains("Nome (10 chars)") && !line.Contains("segreto"), "log: typed text never logged");
            check(Actions.Report(Verb.Type, plan.Label, "refused:console").Length > 0 && Actions.Report(Verb.Type, plan.Label, "failed:focus").Length > 0 &&
                  Actions.Report(Verb.Keys, "Ctrl + N", "done") == "Fatto: ho premuto Ctrl + N.", "report: new outcomes");
            check(Actions.Describe(Gate.Describe, Verb.Type, "Ciao").Contains("scrivere «Ciao»"), "describe: Observe mode");

            // Text fields join the snapshot only with a label that is not their content.
            var raws = new List<Raw> {
                new Raw { Type = ControlType.Edit, Name = "Nome", Value = "", Bounds = new Rect(0, 0, 30, 20) },
                new Raw { Type = ControlType.Edit, Name = "Mario Rossi", Value = "Mario Rossi", Bounds = new Rect(0, 30, 30, 20) },
                new Raw { Type = ControlType.Edit, Name = "Città", Bounds = new Rect(0, 60, 30, 20) },
                new Raw { Type = ControlType.Edit, Name = "Codice", Value = "", ReadOnly = true, Bounds = new Rect(0, 90, 30, 20) },
                new Raw { Type = ControlType.Edit, Name = "PIN", Value = "", Password = true, Bounds = new Rect(0, 120, 30, 20) },
                new Raw { Type = ControlType.Button, Name = "Salva", Bounds = new Rect(0, 150, 30, 20) }
            };
            var snapshot = Perception.Build(new IntPtr(5), 1, raws, 400);
            var listed = new List<string>();
            foreach (var element in snapshot.Elements) listed.Add(element.Kind + ":" + element.Name);
            check(String.Join("|", listed.ToArray()) == "edit:Nome|button:Salva", "snapshot: only safe text fields");
            check(Perception.Highlights(snapshot.Elements, 5).Count == 1, "snapshot: fields are not main commands");

            // Missions: twenty steps, ten minutes; the opened app takes the task over.
            var start = new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);
            var mission = new Mission("apri Excel e crea una tabella", 10, start);
            check(!mission.Expired(start.AddMinutes(9)) && mission.Expired(start.AddMinutes(11)), "mission: ten minutes");
            mission.Expect("Excel", 0, start.AddSeconds(30));
            check(mission.Waiting(start.AddSeconds(5)) && !mission.Missed(start.AddSeconds(5)) && mission.Missed(start.AddSeconds(31)), "mission: waits for its app");
            check(!mission.Accepts(20, "Notepad", "Senza titolo - Blocco note", start.AddSeconds(2)), "mission: another app is not it");
            check(mission.Accepts(30, "EXCEL", "Excel", start.AddSeconds(3)), "mission: Excel is it");
            mission.Rebind(30, "EXCEL");
            check(mission.Pid == 30 && mission.App == "EXCEL" && mission.ExpectApp == null && !mission.Waiting(start.AddSeconds(4)), "mission: rebound");
            mission.Expect("Word", 44, start.AddSeconds(10));
            check(!mission.Accepts(45, "WINWORD", "Word", start.AddSeconds(1)) && mission.Accepts(44, "x", "y", start.AddSeconds(1)), "mission: switch knows the pid");
            mission.Rebind(44, "WINWORD");
            mission.Step = "waited";
            mission.Record("");
            check(mission.History[mission.History.Count - 1] == "waited", "mission: history without outcome");
            mission.Step = "typed 4 characters";
            mission.Record("aborted:input");
            check(mission.History[mission.History.Count - 1] == "typed 4 characters: aborted:input", "mission: history with outcome");
            snapshot.Focused = "dataitem A1";
            string payload = mission.Payload("", "EXCEL", snapshot, 12000);
            check(payload.Contains(",\"focused\":\"dataitem A1\",\"step\":3}"), "mission: payload focused");
            snapshot.Focused = "";
            check(!mission.Payload("", "EXCEL", snapshot, 12000).Contains("focused"), "mission: no focused hint when unknown");
            for (int i = 0; i < 25; i++) { mission.Step = "pressed enter"; mission.Record(""); }
            check(mission.History.Count == Mission.MaxSteps && Mission.MaxSteps == 20 && mission.Expired(start), "mission: at most twenty steps");
        }
    }
}
