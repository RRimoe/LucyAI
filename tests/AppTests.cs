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

            var area = new System.Drawing.Rectangle(0, 0, 1920, 1040);
            check(MiniWindow.Room(area, new System.Drawing.Rectangle(1500, 400, 408, 628)).Right <= 1500, "a program opens on the left of Lucy");
            check(MiniWindow.Room(area, new System.Drawing.Rectangle(12, 400, 408, 628)).Left >= 420, "or on her right when she is on the left");
            check(area.Contains(MiniWindow.Room(new System.Drawing.Rectangle(0, 0, 1024, 728), new System.Drawing.Rectangle(604, 90, 408, 628))), "a small screen keeps it inside");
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
        internal static void Shots(string folder, string only)
        {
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
