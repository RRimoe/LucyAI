using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using LucyAI.Apps.Sheet;

namespace LucyAI
{
    // The checks of src\apps\sheet. Owned by that program's thread. Run alone with: Tests.exe --app sheet
    internal static class SheetProgramTests
    {
        internal static void Run(Action<bool, string> check)
        {
            SheetEngineTests.Run(check);
            bool english = Lang.English;
            Lang.English = false;
            // Not in the temporary folder: it is inside AppData, which Lucy leaves alone.
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "lucy-sheet-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            // Lucy calls the programs from her message loop: work done aside comes back to this thread.
            var before = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            try { Window(check, folder); Hand(check); }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(before); Lang.English = english; Directory.Delete(folder, true); }
        }

        private static void Window(Action<bool, string> check, string folder)
        {
            var program = MiniApps.Find("sheet");
            var host = new FakeHost();
            host.Allowed.Add(folder);
            var view = (SheetView)program.Create(host);
            try
            {
                Func<string, object[], MiniResult> run = (action, pairs) => AppTests.Do(program, view, action, pairs);
                Action<string> say = text => { var command = program.Read(text, true); check(command != null, "sheet: heard «" + text + "»"); List<string> missing; var result = AppTests.Wait(view.Run(command.Action, MiniApps.Check(program.Find(command.Action), command.Args, out missing), System.Threading.CancellationToken.None)); check(result.Ok, "sheet: done «" + text + "» " + (result.Ok ? "" : result.Say)); };
                int changes = 0;
                view.Changed += delegate { changes++; };
                say("crea una tabella spese con le colonne voce, categoria e importo");
                say("aggiungi una riga con pane, cibo, € 10");
                say("aggiungi una riga con treno, viaggi, € 30");
                say("aggiungi una riga con mele, cibo, € 5");
                say("fai il totale");
                say("ordina per importo decrescente");
                check(view.Title == "Spese" && changes >= 6 && view.Book.Show(view.Book.Page, 2, 1) == "treno" && view.Book.Show(view.Book.Page, 5, 1) == "Totale", "sheet: a table made with words");
                var answer = run("aggregate", new object[] { "operation", "sum", "column", "importo", "by", "categoria" });
                check(answer.Ok && answer.Say.Contains("viaggi 30") && answer.Say.Contains("cibo 15") && answer.Data != null, "sheet: an answer by group: " + answer.Say);
                MiniJson.Write(answer.Data);
                check(view.State().Contains("3 rows") && view.State().Contains("total row"), "sheet: the state tells what the table is");
                var saved = view.Save();
                var shared = program.Share((IDictionary<string, object>)MiniJson.Parse(MiniJson.Write(saved)));
                var rows = shared.Count == 1 ? shared[0].Value as List<List<object>> : null;
                check(rows != null && shared[0].Name == "Spese" && shared[0].Kind == MiniKind.Rows && rows.Count == 5 && (string)rows[0][2] == "Importo", "sheet: the table is offered to the other programs");
                run("summary_table", new object[] { "by", "categoria" });
                var both = program.Share(view.Save());
                check(both.Count == 2 && both[1].Part == shared[0].Part && both[1].Name == "Spese", "sheet: a table keeps its reference when sheets are added");
                run("undo", new object[0]);
                check(view.Book.Pages.Count == 1, "sheet: a summary is one step to undo");
                check(!run("sort", new object[] { "column", "prezzo" }).Ok, "sheet: an unknown column is said, not guessed");

                string csv = Path.Combine(folder, "prova.csv");
                File.WriteAllText(csv, "a;b\r\n1;2\r\n");
                var opened = run("open_file", new object[] { "path", csv });
                check(opened.Ok && view.Title == "prova", "sheet: a CSV opens: " + opened.Say);
                run("set_cell", new object[] { "cell", "B2", "value", "7" });
                host.Yes = false;
                check(!run("save_file", new object[0]).Ok && File.ReadAllText(csv).Contains("1;2") && host.Asked.Count == 1, "sheet: an existing file is not replaced without a yes");
                host.Yes = true;
                check(run("save_file", new object[0]).Ok && File.ReadAllText(csv).Contains("1;7"), "sheet: with a yes it is");
                File.WriteAllText(csv, "a;b\r\n1;changed\r\n");
                run("save_file", new object[0]);
                check(host.Asked.Last().Contains("cambiato"), "sheet: a file changed by someone else is pointed out");
                check(!run("open_file", new object[] { "path", Path.Combine(folder, "manca.xlsx") }).Ok, "sheet: a missing file is a sentence");
                check(!run("open_file", new object[] { "path", @"C:\Windows\win.csv" }).Ok, "sheet: only the user's own folders");
                using (File.Open(csv, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) check(!run("save_file", new object[0]).Ok, "sheet: a file held by another program is a sentence");
                check(Directory.GetFiles(folder).Length == 1, "sheet: no temporary files left behind");
            }
            finally { view.Dispose(); }
        }

        // Correcting by hand, with the keys a person uses.
        private static void Hand(Action<bool, string> check)
        {
            var view = (SheetView)MiniApps.Find("sheet").Create(new FakeHost());
            var window = new Window { Content = view.Body, Width = 800, Height = 600, Topmost = true };
            try
            {
                window.Show();
                window.Activate();
                view.Sample();
                AppTests.Pump(300);
                var grid = view.Cells;
                var page = view.Book.Page;
                Action<UIElement, Key> press = (on, key) =>
                {
                    var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    on.RaiseEvent(e);
                    if (!e.Handled) on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
                    AppTests.Pump(30);
                };
                Action<string> type = text => { grid.Screen.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, grid.Screen, text)) { RoutedEvent = TextCompositionManager.TextInputEvent }); AppTests.Pump(30); };
                grid.Go(2, 4);
                type("8");
                check(grid.Editor.IsVisible && grid.Editor.Text == "8", "sheet: typing opens the cell");
                grid.Editor.Text = "800";
                press(grid.Editor, Key.Enter);
                check(!grid.Editor.IsVisible && (double)page.At(2, 4).Value == 800 && page.At(2, 4).Style.Format.Symbol == "€", "sheet: Enter writes it, with the look it had");
                check(grid.Area.Top == 3 && grid.Area.Left == 4, "sheet: and goes to the cell below");
                press(grid.Screen, Key.Left);
                press(grid.Screen, Key.F2);
                string shown = grid.Editor.Text;
                press(grid.Editor, Key.Escape);
                check(shown.Length > 0 && !grid.Editor.IsVisible && view.Book.Typed(page, 3, 3) == shown, "sheet: Esc changes nothing");
                type("=");
                grid.Editor.Text = "=SOMMA(";
                press(grid.Editor, Key.Enter);
                check(grid.Editor.IsVisible && grid.Editor.Text == "=SOMMA(", "sheet: a formula left half way stays open to be corrected");
                press(grid.Editor, Key.Escape);
                press(grid.Screen, Key.Delete);
                check(view.Book.Show(page, 3, 3) == "", "sheet: Delete empties the cell");
                view.Book.Undo();
                check(view.Book.Show(page, 3, 3) != "", "sheet: and undo brings it back");
                for (int i = 0; i < 40; i++) grid.Go(grid.Area.Top + 1, 3);
                AppTests.Pump(60);
                check(grid.Area.Top == 43, "sheet: the cells scroll with the selection");
            }
            finally { window.Close(); view.Dispose(); }
        }
    }
}
