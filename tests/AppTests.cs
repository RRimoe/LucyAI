using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // A Lucy that only takes notes, for the programs' tests.
    internal sealed class FakeHost : IMiniHost
    {
        internal readonly List<string> Said = new List<string>(), Asked = new List<string>(), Opened = new List<string>();
        internal readonly List<MiniCommand> Commands = new List<MiniCommand>();
        internal bool Yes = true;
        internal string Written;
        internal readonly List<string> Allowed = new List<string>();
        public void Say(string text) { Said.Add(text); }
        public void Ask(string question, Action<bool> answer) { Asked.Add(question); answer(Yes); }
        public bool OpenFile(string path) { Opened.Add(path); return true; }
        public void Run(string program, MiniCommand command) { Commands.Add(command); }
        internal readonly List<MiniShared> Things = new List<MiniShared>();
        public MiniShared Get(string reference) { return Things.FirstOrDefault(s => s.Ref == reference); }
        public IList<MiniShared> Shared(string kind) { return Things.Where(s => s.Kind == kind).ToList(); }
        public string SearchEngine { get { return Web.Google; } }
        public IList<string> Roots { get { return Allowed; } }
        public Task<string> Write(string request, CancellationToken token) { return Task.FromResult(Written); }
    }

    // 1.12: the contract every program keeps, then each program's own checks.
    internal static class AppTests
    {
        private static readonly Dictionary<string, Action<Action<bool, string>>> Own = new Dictionary<string, Action<Action<bool, string>>> {
            { "sheet", SheetProgramTests.Run }, { "writer", WriterProgramTests.Run }, { "browser", BrowserProgramTests.Run },
            { "explorer", ExplorerProgramTests.Run }, { "media", MediaProgramTests.Run }, { "pdf", PdfProgramTests.Run }
        };

        internal static void Run(Action<bool, string> check, string only)
        {
            MiniApps.Desk();
            if (only != "all" && MiniApps.Find(only) == null) throw new ArgumentException("no program " + only);
            Contract(check);
            foreach (var program in MiniApps.All.Where(p => only == "all" || p.Id == only))
            {
                if (program.Ready) Keeps(program, check);
                Own[program.Id](check);
            }
        }

        // Waits for a program's action while the window keeps working.
        internal static T Wait<T>(Task<T> task, int seconds = 20)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (!task.IsCompleted)
            {
                if (DateTime.UtcNow > end) throw new TimeoutException("the action did not finish");
                Pump(15);
            }
            return task.GetAwaiter().GetResult();
        }

        internal static void Pump(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        // Runs an action the way Lucy does: values checked first.
        internal static MiniResult Do(MiniProgram program, MiniView view, string action, params object[] pairs)
        {
            List<string> missing;
            var found = program.Find(action);
            MiniApps.Desk();
            if (found == null) throw new Exception(program.Id + " has no action " + action);
            var args = MiniApps.Check(found, MiniJson.Map(pairs), out missing);
            if (args == null) throw new Exception(program.Id + "." + action + ": values refused, missing: " + String.Join(", ", missing));
            return Wait(view.Run(action, args, CancellationToken.None));
        }

        private static void Contract(Action<bool, string> check)
        {
            check(MiniApps.All.Select(p => p.Id).SequenceEqual(new[] { "sheet", "writer", "browser", "explorer", "media", "pdf" }), "the six programs are registered");
            var action = new MiniAction { Id = "sort", Params = new[] {
                new MiniParam { Name = "column", Required = true }, new MiniParam { Name = "count", Kind = MiniKind.Integer },
                new MiniParam { Name = "order", Choices = new[] { "up", "down" } }, new MiniParam { Name = "rows", Kind = MiniKind.Rows, Required = true } } };
            List<string> missing;
            check(MiniApps.Check(action, MiniJson.Map("column", "A"), out missing) == null && missing.SequenceEqual(new[] { "rows" }), "missing content is reported");
            var rows = new List<List<object>> { new List<object> { "a", 1.0 } };
            var good = MiniApps.Check(action, MiniJson.Map("column", "A", "count", 3, "rows", rows), out missing);
            check(good != null && (double)good["count"] == 3 && good["rows"] == rows, "values reach the program checked");
            check(MiniApps.Check(action, MiniJson.Map("column", "A", "order", "left", "rows", rows), out missing) == null, "a value outside the choices is refused");
            check(MiniApps.Check(action, MiniJson.Map("column", "A", "path", "x", "rows", rows), out missing) == null, "an unknown value is refused");

            string root = MiniStore.Root;
            MiniStore.Root = Path.Combine(Path.GetTempPath(), "lucy-apps-" + MiniStore.NewId());
            try
            {
                var document = new MiniDocument { Id = MiniStore.NewId(), Name = "Spese", Data = MiniJson.Map("cells", new List<object> { "é", 2.5 }) };
                check(MiniStore.Save("sheet", document) && MiniStore.Save("sheet", document), "a document is saved and saved again");
                var back = MiniStore.Load("sheet", document.Id);
                check(back != null && back.Name == "Spese" && MiniJson.Write(back.Data) == MiniJson.Write(document.Data), "a document comes back the same");
                check(MiniStore.List("sheet").Count == 1 && MiniStore.List("writer").Count == 0, "documents are listed by program");
                check(MiniStore.Load("sheet", @"..\..\settings") == null && !MiniStore.Save("..", document), "only Lucy's own names are read or written");
            }
            finally { MiniStore.Root = root; }

            Routes(check);

            var area = new System.Drawing.Rectangle(0, 0, 1920, 1040);
            check(MiniWindow.Room(area, new System.Drawing.Rectangle(1500, 400, 408, 628)).Right <= 1500, "a program opens on the left of Lucy");
            check(MiniWindow.Room(area, new System.Drawing.Rectangle(12, 400, 408, 628)).Left >= 420, "or on her right when she is on the left");
            check(area.Contains(MiniWindow.Room(new System.Drawing.Rectangle(0, 0, 1024, 728), new System.Drawing.Rectangle(604, 90, 408, 628))), "a small screen keeps it inside");
        }

        // A small program that takes notes, to check Lucy's side without depending on the real ones.
        private sealed class Notes : MiniProgram
        {
            internal readonly List<string> Ran = new List<string>();
            internal int Closed;
            internal string Key = "sheet", Called = "Prova";
            internal override string Id { get { return Key; } }
            internal override string Name { get { return Called; } }
            internal override string[] Words { get { return Key == "sheet" ? new[] { "foglio di prova", "prova" } : new[] { "altra" }; } }
            internal override string About { get { return "test notes"; } }
            internal override bool Documents { get { return true; } }
            internal override MiniAction[] Actions { get { return new[] {
                new MiniAction { Id = "create", It = "Crea", En = "Create", Opens = true, Params = new[] { new MiniParam { Name = "name" } } },
                new MiniAction { Id = "add", It = "Aggiungi", En = "Add a note", Params = new[] { new MiniParam { Name = "note", Required = true } } },
                new MiniAction { Id = "export", It = "Esporta", En = "Export to a file", Risk = MiniRisk.Outside },
                new MiniAction { Id = "paste", It = "Incolla", En = "Paste", Params = new[] { new MiniParam { Name = "table", Kind = MiniKind.Shared, Required = true } } },
                new MiniAction { Id = "undo", It = "Annulla", En = "Undo" } }; } }
            internal override MiniCommand Read(string text, bool open)
            {
                string said = Intent.Normalize(text);
                if (Key != "sheet" && !open) return null;
                if (said.StartsWith("crea una prova ")) return new MiniCommand("create", "name", said.Substring(15));
                if (!open) return said == "esporta" ? new MiniCommand("export") : null;
                if (said.StartsWith("incolla ")) return new MiniCommand("paste", "table", said.Substring(8));
                if (said.StartsWith("segna ")) return new MiniCommand("add", "note", said.Substring(6));
                return said == "esporta" ? new MiniCommand("export") : null;
            }
            internal override IList<MiniShared> Share(Map saved)
            {
                return new[] { new MiniShared { Part = "main", Name = MiniJson.Str(saved, "name"), Value = new List<List<object>> { new List<object> { MiniJson.Str(saved, "text") } } } };
            }
            internal override MiniView Create(IMiniHost host) { return new Sheet { Owner = this }; }

            private sealed class Sheet : MiniView
            {
                internal Notes Owner;
                private string name = "";
                private readonly System.Windows.Controls.TextBlock body = new System.Windows.Controls.TextBlock();
                internal override FrameworkElement Body { get { return body; } }
                internal override string Title { get { return name; } }
                internal override Task<MiniResult> Run(string action, Map args, CancellationToken token)
                {
                    Owner.Ran.Add(action + ":" + (MiniJson.Str(args, "note") ?? MiniJson.Str(args, "name") ?? ""));
                    if (action == "paste") { var given = (MiniShared)args["table"]; Owner.Ran.Add(given.Name + "=" + ((List<List<object>>)given.Value)[0][0] + " " + given.Ref.Split('/')[0] + " " + (given.Version > 0)); }
                    if (action == "create") { name = MiniJson.Str(args, "name"); body.Text = ""; }
                    if (action == "add") body.Text += MiniJson.Str(args, "note") + ";";
                    OnChanged();
                    return Task.FromResult(MiniResult.Done("ok"));
                }
                internal override string State() { return body.Text; }
                internal override Map Save() { return MiniJson.Map("name", name, "text", body.Text); }
                internal override void Load(Map saved) { name = MiniJson.Str(saved, "name"); body.Text = MiniJson.Str(saved, "text"); }
                public override void Dispose() { Owner.Closed++; }
            }
        }

        private static void Routes(Action<bool, string> check)
        {
            var notes = new Notes();
            var all = new MiniProgram[] { notes };
            string[] none = { }, open = { "sheet" };
            Func<string, string[], string> find = delegate(string text, string[] on) {
                var found = MiniRoute.Find(text, all, on, (p, name) => name == "spese");
                return found == null ? "-" : found.Do + (found.Command == null ? found.Name : " " + found.Command.Action);
            };
            check(find("Crea una prova spese", none) == "run create", "a phrase that names what a program makes starts it");
            check(find("crea una prova in Excel", none) == "-", "words for Excel are left to Excel");
            check(find("segna pane", none) == "-" && find("segna pane", open) == "run add", "the program in front hears its own phrases");
            check(find("esporta", none) == "-" && find("esporta", open) == "run export", "an action that needs the program open does not start it");
            check(find("Apri il foglio di prova", none) == "open" && find("mostrami la tua prova", none) == "open", "a program opens by name");
            check(find("chiudi la prova", none) == "-" && find("chiudi la prova", open) == "close", "only an open program is closed");
            check(find("apri il foglio di prova spese", none) == "reopenspese" && find("riapri la prova delle spese", none) == "reopenspese", "a saved document opens by name");
            check(find("quali prova ho salvato", none) == "list", "the saved documents are listed");
            foreach (string other in new[] { "apri Calcolatrice", "apri Excel", "vai su Gmail", "chiudi la finestra", "clicca Salva", "apri il file preventivo" })
                check(find(other, none) == "-" && find(other, open) == "-", "not for a program of Lucy's: " + other);
            check(MiniRoute.Gate(MiniRisk.Read, Mode.Observe, false) == null && MiniRoute.Gate(MiniRisk.Edit, Mode.Observe, true) == "observe" && MiniRoute.Gate(MiniRisk.Edit, Mode.Guide, false) == null &&
                MiniRoute.Gate(MiniRisk.Outside, Mode.Guide, true) == "ask" && MiniRoute.Gate(MiniRisk.Outside, Mode.Act, false) == "ask" && MiniRoute.Gate(MiniRisk.Outside, Mode.Act, true) == null, "each mode allows what it promises");
            check(MiniRoute.Asks("Riassumi") && MiniRoute.Asks("cosa dice questa pagina?") && !MiniRoute.Asks("che ore sono?") && !MiniRoute.Asks("aggiungi una riga"), "questions about the content are recognised");
            string offered = "";
            check(find("annulla", open) == "run undo" && find("annulla", none) == "-" && find("annulla il promemoria", open) == "-", "undo is for the program in front");
            var tables = new[] { new MiniShared { Name = "Spese casa" }, new MiniShared { Name = "Ore" } };
            check(MiniRoute.Pick(tables, "la tabella ore").Name == "Ore" && MiniRoute.Pick(tables, "spese").Name == "Spese casa" && MiniRoute.Pick(tables, "").Name == "Spese casa" && MiniRoute.Pick(tables, "viaggi") == null, "a shared thing is found by name, the last one without");
            check(MiniRoute.Whole("Gentile condominio. Il cancello è rotto. Vi chie") == "Gentile condominio. Il cancello è rotto." && MiniRoute.Whole("una") == "una", "a text that ran out of room ends with a whole sentence");
            var chosen = MiniRoute.Choose("metti il latte nella lista", notes, "x", (state, question, options) => { offered = state; return options.ToDictionary(o => o.Key, o => o.Key == "add" ? .8 : .05); });
            check(chosen != null && chosen.Id == "add" && offered.Contains("On screen: x"), "a model picks among the actions of the program");
            check(MiniRoute.Choose("come stai", notes, "", (state, question, options) => options.ToDictionary(o => o.Key, o => o.Key == MiniRoute.None ? .9 : .02)) == null, "or none of them");
            bool unsure;
            Func<string, double, bool> doubt = (id, value) => { MiniRoute.Choose("metti il latte nella lista", notes, "x", (state, question, options) => options.ToDictionary(o => o.Key, o => o.Key == id ? value : .01), out unsure); return unsure; };
            check(doubt("add", .75) && !doubt("add", .85), "Lucy asks before a change she is not sure of");
            check(MiniRoute.Choose("metti il latte nella lista", notes, "x", (state, question, options) => options.ToDictionary(o => o.Key, o => o.Key == "add" ? .4 : .01), out unsure) == null && !unsure, "a guess is not even proposed");
            var items = new List<PlanRequest.Item> { new PlanRequest.Item { Id = "e1", Role = "button", Name = "Accedi" }, new PlanRequest.Item { Id = "e2", Role = "link", Name = "Accedi con un codice" }, new PlanRequest.Item { Id = "e3", Role = "link", Name = "Aiuto" }, new PlanRequest.Item { Id = "e4", Role = "link", Name = "Aiuto" } };
            check(MiniRoute.Control(items, "accedi").Id == "e1" && MiniRoute.Control(items, "codice").Id == "e2" && MiniRoute.Control(items, "Aiuto") == null, "a control is pressed only when its name is clear");
        }

        // The real programs side by side: each phrase reaches the right one, and the ones for the rest of Lucy reach none.
        // front: the program the user is in, "" when it is another app. expected: program.action, program:open… or "-".
        private static readonly string[][] Side = {
            // 1.13: the same in English and as speech is written down, with Lucy in Italian.
            new[] { "", "Create a table with item, price and quantity.", "sheet.empty_table" },
            new[] { "", "Crea una tabella, con le colonne, voce, prezzo e quantità.", "sheet.empty_table" },
            new[] { "", "I want a table with the columns name and phone.", "sheet.empty_table" },
            new[] { "", "Create a table with my monthly expenses.", "sheet.new_table" },
            new[] { "", "Write a letter to the landlord about the broken boiler.", "writer.write" },
            new[] { "", "Create a new document.", "writer.new_document" },
            new[] { "", "Show me my downloads.", "explorer.show_folder" },
            new[] { "", "Open the Downloads folder.", "explorer.show_folder" },
            new[] { "", "Open the contract PDF.", "pdf.open_file" },
            new[] { "", "Browse my photos.", "media.browse_folder" },
            new[] { "", "Open your browser.", "browser.open_browser" },
            new[] { "sheet", "Add a row with rent, 800.", "sheet.add_row" },
            new[] { "sheet", "Write 800 in B two.", "sheet.set_cell" },
            new[] { "sheet", "What's the total?", "sheet.aggregate" },
            new[] { "writer", "Make the title bold.", "writer.style" },
            new[] { "pdf", "Go to page three.", "pdf.go_to_page" },
            new[] { "", "Importa i preferiti da Chrome.", "browser.import_data" }, new[] { "", "import my bookmarks from Edge", "browser.import_data" },
            new[] { "", "I want a coffee", "-" },
            new[] { "", "vorrei una mail", "-" },
            new[] { "", "crea un documento", "writer.new_document" },
            new[] { "", "scrivi una lettera al condominio per il cancello rotto", "writer.write" },
            new[] { "", "apri il tuo browser", "browser.open_browser" },
            new[] { "", "cosa c'è in Download", "explorer.show_folder" },
            new[] { "", "apri i miei file", "explorer.show_folder" },
            new[] { "", "quanto occupano i video?", "explorer.measure_space" },
            new[] { "", "sfoglia le foto", "media.browse_folder" },
            new[] { "", "apri il pdf contratto", "pdf.open_file" }, new[] { "", "apri un pdf", "pdf.choose_file" },
            new[] { "pdf", "vai a pagina 3", "pdf.go_to_page" }, new[] { "pdf", "cerca canone", "pdf.find_text" }, new[] { "pdf", "basta", "-" }, new[] { "pdf", "riassumi", "-" },
            new[] { "pdf", "crea un documento", "writer.new_document" }, new[] { "pdf", "che ore sono?", "-" }, new[] { "writer", "vai a pagina 3", "-" },
            new[] { "", "crea una tabella con le colonne nome e prezzo", "sheet.empty_table" }, new[] { "", "crea una tabella con le spese di casa", "sheet.new_table" },
            new[] { "", "apri il foglio", "sheet:open" }, new[] { "", "crea un file excel budget con colonne data, voce, importo", "-" }, new[] { "", "crea una tabella in Excel con le spese", "-" },
            new[] { "", "nel file spese aggiungi una tabella con affitto 800, luce 60", "-" }, new[] { "", "fai il totale", "-" },
            new[] { "sheet", "fai il totale", "sheet.total" }, new[] { "sheet", "ordina per data", "sheet.sort" }, new[] { "sheet", "aggiungi una riga", "sheet.add_row" },
            new[] { "sheet", "esporta in Excel", "sheet.export" }, new[] { "sheet", "annulla", "sheet.undo" }, new[] { "sheet", "basta", "-" }, new[] { "sheet", "che ore sono?", "-" },
            new[] { "sheet", "crea un documento", "writer.new_document" }, new[] { "sheet", "scrivi una mail a Mario per dirgli che arrivo tardi", "-" }, new[] { "sheet", "vai su Gmail", "-" },
            new[] { "writer", "crea una tabella con le spese di casa", "sheet.new_table" }, new[] { "explorer", "fai il totale", "-" },
            new[] { "", "scrivi una mail a Mario per dirgli che arrivo tardi", "-" },
            new[] { "", "ricordami alle 15 di chiamare Marco", "-" },
            new[] { "", "apri Excel", "-" }, new[] { "", "apri Word e scrivi una lettera", "-" }, new[] { "", "crea un documento in Word", "-" },
            new[] { "", "vai su Gmail", "-" }, new[] { "", "cerca Leroy Merlin vicino a me", "-" }, new[] { "", "da Chrome apri Claude", "-" },
            new[] { "", "clicca Salva", "-" }, new[] { "", "dov'è Salva?", "-" }, new[] { "", "scrivi Ciao", "-" }, new[] { "", "premi invio", "-" },
            new[] { "", "annulla", "-" }, new[] { "", "basta", "-" }, new[] { "", "che ore sono?", "-" }, new[] { "", "leggi l'errore", "-" }, new[] { "", "pausa", "-" },
            new[] { "", "ricorda che mia moglie si chiama Anna", "-" }, new[] { "", "scorri giù", "-" }, new[] { "", "trova il file preventivo", "-" },
            new[] { "", "sposta preventivo.pdf in Documenti", "-" }, new[] { "", "annulla l'ultimo spostamento", "-" }, new[] { "", "attiva i suggerimenti", "-" },
            new[] { "writer", "metti in grassetto il titolo", "writer.style" }, new[] { "writer", "inserisci la tabella spese", "writer.insert_table" },
            new[] { "writer", "annulla", "writer.undo" }, new[] { "writer", "scrivi una mail a Mario per dirgli che arrivo tardi", "-" },
            new[] { "writer", "cosa c'è in Download", "explorer.show_folder" }, new[] { "writer", "che ore sono?", "-" }, new[] { "writer", "basta", "-" },
            new[] { "writer", "ricordami alle 15 di chiamare Marco", "-" }, new[] { "writer", "apri il tuo browser", "browser.open_browser" },
            new[] { "browser", "vai su Gmail", "browser.go_to" }, new[] { "browser", "indietro", "browser.back" }, new[] { "browser", "scorri giù", "browser.scroll" },
            new[] { "browser", "scrivi una lettera al condominio per il cancello rotto", "writer.write" }, new[] { "browser", "basta", "-" }, new[] { "browser", "sì", "-" },
            new[] { "browser", "sfoglia le foto", "media.browse_folder" }, new[] { "browser", "ricordami alle 15 di chiamare Marco", "-" },
            new[] { "explorer", "ordina per data", "explorer.sort_files" }, new[] { "explorer", "sposta tutti i pdf in Clienti", "explorer.move_items" },
            new[] { "explorer", "crea un documento", "writer.new_document" }, new[] { "explorer", "basta", "-" }, new[] { "explorer", "che ore sono?", "-" },
            new[] { "media", "foto successiva", "media.next" }, new[] { "media", "ruotala a sinistra", "media.rotate" }, new[] { "media", "basta", "-" },
            new[] { "media", "cosa c'è in Download", "explorer.show_folder" }, new[] { "media", "annulla", "-" }
        };

        private static void Together(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            try
            {
                var wrong = new List<string>();
                var ready = MiniApps.Ready.ToList();
                foreach (var row in Side)
                {
                    var found = MiniRoute.Find(row[1], ready, row[0].Length == 0 ? new string[0] : new[] { row[0] }, (p, name) => false);
                    string got = found == null ? "-" : found.Program.Id + (found.Command == null ? ":" + found.Do : "." + found.Command.Action);
                    if (got != row[2]) wrong.Add((row[0].Length == 0 ? "" : row[0] + " > ") + row[1] + ": " + got + ", expected " + row[2]);
                }
                foreach (string line in wrong) Console.WriteLine("WRONG " + line);
                check(wrong.Count == 0, "the programs share " + Side.Length + " phrases without mistakes");
                foreach (string extension in new[] { ".jpg", ".mp4", ".docx", ".txt", ".pdf", ".xlsx", ".csv" }) check(MiniApps.Ready.Count(p => p.Opens(extension)) == 1, "one program opens " + extension);
            }
            finally { Lang.English = english; }
        }

        // The real sheet and the real document, only with typed words and no model.
        private static void Table(Action<bool, string> check)
        {
            string root = MiniStore.Root;
            bool english = Lang.English;
            MiniStore.Root = Path.Combine(Path.GetTempPath(), "lucy-apps-" + MiniStore.NewId());
            try
            {
                using (var lucy = new Program())
                {
                    var before = lucy.CurrentMode;
                    Lang.English = false;
                    lucy.SetMode(Mode.Guide, false);
                    Action<string> say = delegate(string text) { lucy.OnTyped(text); Pump(700); };
                    say("crea una tabella con le colonne voce e prezzo");
                    say("scrivi affitto in A2");
                    say("scrivi 800 in B2");
                    say("chiudi il foglio");
                    var sheet = MiniApps.Find("sheet");
                    var made = MiniStore.List("sheet").Select(d => MiniStore.Load("sheet", d.Id)).FirstOrDefault();
                    var shared = made == null ? null : sheet.Share(made.Data).FirstOrDefault();
                    string cells = shared == null ? "nothing" : MiniJson.Write(((List<List<object>>)shared.Value).Select(r => (object)r).ToList());
                    Console.WriteLine("The sheet holds " + cells);
                    check(cells.Contains("affitto") && cells.Contains("800"), "typed words make a table that stays saved");
                    say("crea un documento");
                    say("inserisci la tabella");
                    say("chiudi il documento");
                    var text = MiniStore.List("writer").Select(d => MiniStore.Load("writer", d.Id)).Select(d => MiniApps.Find("writer").Share(d.Data).FirstOrDefault(s => s.Kind == MiniKind.Prose)).FirstOrDefault(s => s != null);
                    Console.WriteLine("The document holds " + (text == null ? "nothing" : (string)text.Value));
                    check(text != null && ((string)text.Value).Contains("affitto"), "the document takes the table of the closed sheet");
                    // Said in English while Lucy speaks Italian: the same table, by the same rules and at once.
                    Action<string> speak = delegate(string words) { lucy.Spoken(words); Pump(700); };
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    speak("Create a table with item, price and quantity.");
                    speak("Write rent in A2.");
                    speak("Write 800 in B two.");
                    Console.WriteLine("Three spoken requests took {0:F1} s, waits included", clock.Elapsed.TotalSeconds);
                    var spoken = lucy.AppView("sheet");
                    string grid = spoken == null ? "nothing" : MiniJson.Write(((List<List<object>>)sheet.Share(spoken.Save()).First().Value).Select(r => (object)r).ToList());
                    Console.WriteLine("The spoken sheet holds " + grid);
                    check(grid.Contains("Quantity") && grid.Contains("rent") && grid.Contains("800"), "spoken English makes and fills a table like typed Italian");
                    check(clock.Elapsed.TotalSeconds < 10, "without waiting for a model");
                    // A site opens in Lucy's browser, straight at its address.
                    string saved = "";
                    clock.Restart();
                    lucy.OnTyped("apri linkedin");
                    while (clock.Elapsed.TotalSeconds < 30 && !saved.Contains("linkedin.com"))
                    {
                        Pump(300);
                        var pane = lucy.AppView("browser");
                        saved = pane == null ? "" : MiniJson.Write(pane.Save());
                    }
                    Console.WriteLine("Her browser after «apri linkedin»: " + saved);
                    check(saved.Contains("linkedin.com") && !saved.Contains("google."), "«apri linkedin» opens the site in Lucy's browser, without a search");
                    say("chiudi il tuo browser");
                    lucy.SetMode(before, false);
                }
            }
            finally { MiniStore.Root = root; Lang.English = english; }
        }

        // The whole of Lucy with a program: typed words to saved document.
        internal static void Lucy(Action<bool, string> check)
        {
            MiniApps.Desk();
            Together(check);
            Table(check);
            var notes = new Notes();
            var other = new Notes { Key = "writer", Called = "Altra" };
            var real = MiniApps.All[0];
            var second = MiniApps.All[1];
            string root = MiniStore.Root;
            MiniStore.Root = Path.Combine(Path.GetTempPath(), "lucy-apps-" + MiniStore.NewId());
            MiniApps.All[0] = notes;
            MiniApps.All[1] = other;
            try
            {
                using (var lucy = new Program())
                {
                    var before = lucy.CurrentMode;
                    lucy.SetMode(Mode.Guide, false);
                    Action<string> say = delegate(string text) { lucy.OnTyped(text); Pump(250); };
                    say("crea una prova spese");
                    check(notes.Ran.SequenceEqual(new[] { "create:spese" }), "typed words open the program and run the action");
                    say("segna pane");
                    check(notes.Ran.Last() == "add:pane", "the open program hears the next words");
                    say("esporta");
                    check(!notes.Ran.Contains("export:"), "in Guide me a file is not written without a yes");
                    say("no");
                    check(!notes.Ran.Contains("export:"), "a no is respected");
                    say("esporta");
                    say("sì");
                    check(notes.Ran.Last() == "export:", "a yes lets it go on");
                    say("crea una prova casa");
                    check(MiniStore.List("sheet").Count >= 1 && MiniStore.List("sheet").Any(d => d.Name == "spese"), "the document on screen is saved before a new one");
                    say("chiudi la prova");
                    check(notes.Closed == 1 && MiniStore.List("sheet").Count == 2, "closing saves and frees the program");
                    say("riapri la prova spese");
                    var saved = MiniStore.Load("sheet", MiniStore.List("sheet").First(d => d.Name == "spese").Id);
                    check(MiniJson.Str(saved.Data, "text") == "pane;", "a document keeps its content");
                    say("apri altra");
                    say("incolla la tabella spese");
                    check(other.Ran.SequenceEqual(new[] { "paste:", "spese=pane; sheet True" }), "one program uses what another made, with its reference");
                    say("chiudi la prova");
                    say("incolla la tabella casa");
                    check(other.Ran.Last() == "casa= sheet True", "also when the other program is closed");
                    say("chiudi altra");
                    say("apri la prova");
                    lucy.SetMode(Mode.Observe, false);
                    int count = notes.Ran.Count;
                    say("segna latte");
                    check(notes.Ran.Count == count, "Observe changes nothing");
                    lucy.SetMode(before, false);
                }
                check(notes.Closed == 3, "quitting closes the programs");
            }
            finally { MiniApps.All[0] = real; MiniApps.All[1] = second; MiniStore.Root = root; }
        }

        // What Lucy counts on, for every program.
        private static void Keeps(MiniProgram program, Action<bool, string> check)
        {
            string id = program.Id;
            check(program.Actions.Length > 0 && program.Actions.Select(a => a.Id).Distinct().Count() == program.Actions.Length &&
                program.Actions.All(a => Regex.IsMatch(a.Id, @"\A[a-z][a-z_]{1,40}\z") && a.It.Length > 0 && a.En.Length > 0 && a.En.Length <= 160), id + ": actions have an id and both languages");
            check(program.Actions.All(a => new McpArgs(MiniApps.Schema(a)).Supported && a.Params.All(p => Regex.IsMatch(p.Name, @"\A[a-z][a-z_]{0,30}\z"))), id + ": every value can be checked");
            check(program.Actions.Any(a => a.Opens), id + ": something can start it");
            check(!program.Documents || program.Find(MiniApps.Undo) != null, id + ": documents can be undone");
            check(program.Extensions.All(e => e.StartsWith(".") && e == e.ToLowerInvariant()) && (program.Extensions.Length == 0 || program.Find(MiniApps.OpenFile) != null), id + ": files it reads");
            foreach (string other in new[] { "ciao", "che ore sono", "clicca Salva", "sì", "no", "scrivi una mail a Mario", "ricordami alle 15 di chiamare Marco", "grazie", "what time is it" })
                check(program.Read(other, false) == null, id + ": leaves alone «" + other + "»");
            var view = program.Create(new FakeHost());
            try
            {
                check(view.Body != null && !(view.Body is Window), id + ": has a body for the window");
                view.Sample();
                check((view.State() ?? "").Length <= 1200, id + ": a short state");
                var saved = view.Save();
                if (saved != null)
                {
                    string text = MiniJson.Write(saved);
                    view.Load((Map)MiniJson.Parse(text));
                    check(MiniJson.Write(view.Save()) == text, id + ": comes back the same after saving");
                }
            }
            finally { view.Dispose(); }
        }

        // One picture of each program with its sample content.
        // The real decision model choosing among a program's actions, with words no rule was written for.
        internal static void Measure(string folder)
        {
            NativeBrain.LogFile = null;
            Lang.English = false;
            string root = Path.GetFullPath(folder);
            if (!File.Exists(Path.Combine(root, "models", NativeDecision.ConfigName))) ModelStore.AddSteps(root, CancellationToken.None, delegate { });
            using (var local = new LocalModel(root, NativeDecision.ConfigName))
            {
                if (!local.Start()) throw new Exception("llama-server did not start");
                var server = new NativeBrain.Server { Url = NativeDecision.Endpoint(local.Load().Url), Model = local.Load().Model ?? "decision" };
                if (!NativeDecision.Warm(server, CancellationToken.None)) throw new Exception("the model did not load");
                var totals = new SortedDictionary<string, int[]>();
                Action<string, bool> count = (key, hit) => {
                    int[] pair;
                    if (!totals.TryGetValue(key, out pair)) totals[key] = pair = new int[2];
                    if (hit) pair[0]++;
                    pair[1]++;
                };
                var times = new List<double>();
                foreach (var item in File.ReadLines(Path.Combine("tests", "corpus", "apps.jsonl")).Where(l => l.Length > 0).Select(l => (Map)MiniJson.Parse(l)))
                {
                    var program = MiniApps.Find(MiniJson.Str(item, "app"));
                    string text = MiniJson.Str(item, "text"), wanted = MiniJson.Str(item, "action"), seen = "", error = "";
                    if (wanted != MiniRoute.None && program.Find(wanted) == null) throw new Exception("No action " + program.Id + "." + wanted);
                    var ruled = MiniRoute.Find(text, MiniApps.Ready.ToList(), new[] { program.Id }, (p, name) => false);
                    string got;
                    if (ruled != null) got = (ruled.Program == program ? "" : ruled.Program.Id + ".") + (ruled.Command == null ? ruled.Do : ruled.Command.Action);
                    else
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var action = MiniRoute.Choose(text, program, MiniJson.Str(item, "state"), (state, question, options) => {
                            var answer = NativeDecision.Ask(server, state, question, options, CancellationToken.None, out error, true);
                            if (answer != null) seen = String.Join(" ", answer.OrderByDescending(p => p.Value).Take(2).Select(p => p.Key + "=" + p.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));
                            return answer;
                        });
                        times.Add(watch.Elapsed.TotalSeconds);
                        if (seen.Length == 0) throw new Exception("No answer: " + error);
                        got = action == null ? MiniRoute.None : action.Id;
                    }
                    string by = ruled != null ? "rules" : "model", kind = by + (wanted == MiniRoute.None ? ", nothing fits" : ", an action fits");
                    count(kind + ": right", got == wanted);
                    if (wanted != MiniRoute.None) count(kind + ": wrong action", got != wanted && got != MiniRoute.None);
                    count(program.Id + ": right", got == wanted);
                    if (got != wanted) Console.WriteLine("MISS {0} | {1} | {2}, expected {3} | {4} {5}", program.Id, text, got, wanted, by, seen);
                }
                foreach (var pair in totals) Console.WriteLine("{0}: {1}/{2}", pair.Key, pair.Value[0], pair.Value[1]);
                times.Sort();
                if (times.Count > 0) Console.WriteLine("choice seconds p50={0:F1} p95={1:F1}", times[times.Count / 2], times[times.Count * 95 / 100]);
            }
        }

        internal static void Shots(string folder, string only)
        {
            MiniApps.Desk();
            Directory.CreateDirectory(folder);
            foreach (var program in MiniApps.Ready.Where(p => only == "all" || p.Id == only))
            {
                string root = MiniStore.Root;
                MiniStore.Root = Path.Combine(Path.GetTempPath(), "lucy-apps-" + MiniStore.NewId());
                var window = new MiniWindow(program, new FakeHost());
                try
                {
                    window.Beside(System.Drawing.Rectangle.Empty);
                    window.Topmost = true;
                    window.Show();
                    window.View.Sample();
                    Pump(2500);
                    var from = window.PointToScreen(new Point(0, 0));
                    var to = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
                    using (var image = new System.Drawing.Bitmap((int)(to.X - from.X), (int)(to.Y - from.Y)))
                    {
                        using (var canvas = System.Drawing.Graphics.FromImage(image)) canvas.CopyFromScreen((int)from.X, (int)from.Y, 0, 0, image.Size);
                        image.Save(Path.Combine(folder, program.Id + ".jpg"), System.Drawing.Imaging.ImageFormat.Jpeg);
                    }
                }
                finally { window.Close(); MiniStore.Root = root; }
            }
        }
    }
}
