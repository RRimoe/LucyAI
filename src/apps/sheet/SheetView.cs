using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Sheet
{
    // The spreadsheet in Lucy's window: a line to correct the cell, the cells, and what Lucy just did or found.
    internal sealed class SheetView : MiniView
    {
        private readonly IMiniHost host;
        private readonly SheetWork work = new SheetWork(SheetBook.New());
        private readonly SheetGrid grid;
        private readonly DockPanel body = new DockPanel { Background = MiniUi.Back };
        private readonly TextBox line;
        private readonly TextBlock place = MiniUi.Text("A1", 13, MiniUi.Muted), status = MiniUi.Text("", 13), sums = MiniUi.Text("", 12, MiniUi.Muted);
        private readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly Button undo, redo, save;
        private string title = "", path = "", stamp = "";
        private string kept;             // the .xlsx of the version below, as text
        private int keptVersion;
        private bool filling, gone;

        internal SheetView(IMiniHost host)
        {
            this.host = host;
            undo = MiniUi.Button("↶", Lang.T("Annulla", "Undo"), () => Click("undo"));
            redo = MiniUi.Button("↷", Lang.T("Ripeti", "Redo"), () => Click("redo"));
            save = MiniUi.Button(Lang.T("Salva", "Save"), Lang.T("Salva nel file aperto", "Save to the opened file"), () => Click("save_file"));
            var bar = MiniUi.Bar(undo, redo,
                MiniUi.Button(Lang.T("+ Riga", "+ Row"), Lang.T("Aggiungi una riga alla tabella", "Add a row to the table"), () => { Click("add_row"); grid.Take(); }),
                MiniUi.Button(Lang.T("Σ Totale", "Σ Total"), Lang.T("Totale sotto la tabella", "Total under the table"), () => Click("total")),
                MiniUi.Button("A→Z", Lang.T("Ordina per questa colonna", "Sort by this column"), () => Click("sort")),
                MiniUi.Button("Z→A", Lang.T("Ordina per questa colonna al contrario", "Sort by this column in reverse"), () => Click("sort", "order", "descending")),
                MiniUi.Button(Lang.T("Apri…", "Open…"), Lang.T("Apri un file Excel o CSV", "Open an Excel or CSV file"), Browse), save,
                MiniUi.Button(Lang.T("Esporta", "Export"), Lang.T("Esporta in Excel nei Documenti", "Export to Excel in Documents"), () => Click("export"), true));
            DockPanel.SetDock(bar, Dock.Top);
            body.Children.Add(bar);

            line = MiniUi.Box(Lang.T("Contenuto della cella", "Cell content"), 100);
            line.Width = Double.NaN;
            var top = new DockPanel();
            place.MinWidth = 56;
            DockPanel.SetDock(place, Dock.Left);
            top.Children.Add(place);
            top.Children.Add(line);
            DockPanel.SetDock(top, Dock.Top);
            body.Children.Add(top);

            var bottom = new DockPanel { Background = MiniUi.Panel };
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            status.TextWrapping = TextWrapping.Wrap;
            status.MaxHeight = 60;
            DockPanel.SetDock(status, Dock.Bottom);
            DockPanel.SetDock(sums, Dock.Right);
            bottom.Children.Add(status);
            bottom.Children.Add(sums);
            bottom.Children.Add(new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
            DockPanel.SetDock(bottom, Dock.Bottom);
            body.Children.Add(bottom);

            grid = new SheetGrid(work);
            grid.Selected += Follow;
            grid.Problem += text => status.Text = text;
            grid.Command += ByMenu;
            body.Children.Add(grid);

            line.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { if (grid.Write(line.Text)) { grid.Take(); grid.Go(work.Row + 1, work.Col); } e.Handled = true; }
                else if (e.Key == Key.Escape) { Follow(); grid.Take(); e.Handled = true; }
            };
            line.LostKeyboardFocus += delegate { if (!gone && line.Text != work.Book.Typed(work.Book.Page, work.Row, work.Col)) grid.Write(line.Text); Follow(); };
            Attach(work.Book, "", "", "");
        }

        internal override FrameworkElement Body { get { return body; } }
        internal override string Title { get { return title; } }
        internal SheetBook Book { get { return work.Book; } }
        internal SheetGrid Cells { get { return grid; } }

        // --- the document ----------------------------------------------------------------------------

        private void Attach(SheetBook book, string name, string file, string mark)
        {
            work.Book.Changed -= OnBook;
            work.Book = book;
            title = name; path = file; stamp = mark;
            kept = null;
            work.Row = work.Col = 1;
            book.Changed += OnBook;
            grid.Home();
            Refresh(true);
        }

        private void OnBook() { Refresh(false); OnChanged(); }

        private void Refresh(bool show)
        {
            grid.Refresh(show);
            undo.IsEnabled = work.Book.CanUndo;
            redo.IsEnabled = work.Book.CanRedo;
            save.Visibility = path.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Tabs();
        }

        private void Tabs()
        {
            tabs.Children.Clear();
            foreach (var one in work.Book.Pages.Where(p => !p.Hidden))
            {
                var page = one;
                var tab = MiniUi.Button(page.Name, Lang.T("Foglio ", "Sheet ") + page.Name, () => { grid.Settle(); work.Book.Page = page; work.Row = work.Col = 1; grid.Home(); Refresh(true); }, page == work.Book.Page);
                tab.Height = 26;
                var rename = new MenuItem { Header = Lang.T("Rinomina", "Rename") };
                rename.Click += delegate { Rename(page, tab); };
                var remove = new MenuItem { Header = Lang.T("Elimina il foglio", "Delete the sheet") };
                remove.Click += delegate { Guard(() => { work.Book.Remove(page); work.Row = work.Col = 1; Refresh(true); return Lang.T("Ho tolto il foglio «", "I removed the sheet “") + page.Name + Lang.T("».", "”."); }); };
                tab.ContextMenu = new ContextMenu();
                tab.ContextMenu.Items.Add(rename);
                tab.ContextMenu.Items.Add(remove);
                tabs.Children.Add(tab);
            }
            var add = MiniUi.Button("+", Lang.T("Nuovo foglio", "New sheet"), () => Guard(() => { work.Book.AddPage(); work.Row = work.Col = 1; Refresh(true); return ""; }));
            add.Height = 26;
            tabs.Children.Add(add);
        }

        private void Rename(SheetPage page, Button tab)
        {
            int at = tabs.Children.IndexOf(tab);
            if (at < 0) return;
            var box = MiniUi.Box(Lang.T("Nome del foglio", "Sheet name"), 140);
            box.Text = page.Name;
            box.MaxLength = 31;
            tabs.Children.RemoveAt(at);
            tabs.Children.Insert(at, box);
            bool done = false;
            Action<bool> end = keep =>
            {
                if (done) return;
                done = true;
                if (keep) Guard(() => { work.Book.Rename(page, box.Text); return ""; });
                Tabs();
            };
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Escape) { end(e.Key == Key.Enter); e.Handled = true; } };
            box.LostKeyboardFocus += delegate { body.Dispatcher.BeginInvoke(new Action(() => end(true))); };
            box.Focus();
            box.SelectAll();
        }

        // The selected cell above the grid, and the quick sums of a block.
        private void Follow()
        {
            if (filling) return;
            filling = true;
            var area = grid.Area;
            place.Text = Sheets.Column(work.Col) + work.Row;
            line.Text = work.Book.Typed(work.Book.Page, work.Row, work.Col);
            var cell = work.Book.Page.At(work.Row, work.Col);
            if (cell != null && cell.Foreign != null) status.Text = Lang.T("Questa formula la calcola solo Excel: qui vedi il suo ultimo risultato.", "Only Excel can compute this formula: this is its last result.");
            sums.Text = "";
            if (area.Top != area.Bottom || area.Left != area.Right)
            {
                double sum = 0;
                int count = 0;
                SheetFormat format = null;
                foreach (long key in SheetBook.Keys(work.Book.Page, area))
                {
                    int r = SheetPage.RowOf(key), c = SheetPage.ColOf(key);
                    object value = work.Book.Page.RowHidden(r) ? null : work.Book.Value(work.Book.Page, r, c);
                    if (!(value is double)) continue;
                    sum += (double)value; count++;
                    if (format == null) format = work.Book.Page.At(r, c).Style.Format;
                }
                if (count > 1 && !format.Dated) sums.Text = Lang.T("Somma ", "Sum ") + format.Show(sum, work.Book.Locale) + "   " + Lang.T("Media ", "Average ") + format.Show(sum / count, work.Book.Locale) + "   " + Lang.T("Numeri ", "Count ") + count;
            }
            filling = false;
        }

        // --- actions ---------------------------------------------------------------------------------

        private void Guard(Func<string> act)
        {
            try { status.Text = act(); }
            catch (SheetRefusal e) { status.Text = e.Message; }
            catch (SheetSyntaxException e) { status.Text = e.Message; }
        }

        private bool byHand;

        private async void Click(string action, params object[] pairs)
        {
            byHand = true;
            try { await Run(action, MiniJson.Map(pairs), CancellationToken.None); }
            finally { byHand = false; }
        }

        private void ByMenu(string command)
        {
            var area = grid.Area;
            Guard(() =>
            {
                switch (command)
                {
                    case "undo": case "redo": Click(command); return status.Text;
                    case "insert_row": work.Book.Insert(true, area.Top, 1); break;
                    case "remove_row": work.Book.Delete(true, area.Top, area.Bottom - area.Top + 1); break;
                    case "insert_column": work.Book.Insert(false, area.Left, 1); break;
                    case "remove_column": work.Book.Delete(false, area.Left, area.Right - area.Left + 1); break;
                    case "bold":
                        var cell = work.Book.Page.At(work.Row, work.Col);
                        bool on = cell == null || !cell.Style.Bold;
                        work.Book.Restyle(area, s => s.With(x => x.Bold = on));
                        break;
                    default: work.Book.Restyle(area, SheetWork.Look(command)); break;
                }
                return "";
            });
        }

        internal override async Task<MiniResult> Run(string action, Map args, CancellationToken token)
        {
            bool hand = byHand;
            MiniResult result;
            grid.Settle();
            work.Data = null;
            try
            {
                if (action == MiniApps.OpenFile) result = await Open(MiniJson.Str(args, "path"), token);
                else if (action == "export") result = await Export(args);
                else if (action == "save_file") result = await SaveFile(hand);
                else result = MiniResult.Done(Act(action, args), work.Data);
            }
            catch (SheetRefusal e) { result = MiniResult.No(e.Message); }
            catch (SheetSyntaxException e) { result = MiniResult.No(e.Message); }
            catch (UnauthorizedAccessException) { result = MiniResult.No(Lang.T("Windows non mi lascia usare quel file o quella cartella.", "Windows doesn’t let me use that file or folder.")); }
            catch (FileNotFoundException) { result = MiniResult.No(Lang.T("Non trovo quel file.", "I can’t find that file.")); }
            catch (DirectoryNotFoundException) { result = MiniResult.No(Lang.T("Non trovo quella cartella.", "I can’t find that folder.")); }
            catch (IOException) { result = MiniResult.No(Lang.T("Il file è usato da un altro programma, forse Excel: chiudilo e riprova.", "The file is in use by another program, maybe Excel: close it and try again.")); }
            if (!gone) status.Text = result.Say;
            return result;
        }

        private static string Arg(Map args, string name) { return MiniJson.Str(args, name); }

        private string Act(string action, Map args)
        {
            string said;
            object value;
            switch (action)
            {
                case "new_table":
                {
                    var rows = args["rows"] as List<List<object>>;
                    if (rows == null || rows.Count == 0 || rows.All(r => r.Count == 0)) throw new SheetRefusal(Lang.T("Non ho trovato righe da scrivere.", "I found no rows to write."));
                    if (rows.Count > 100000 || rows.Max(r => r.Count) > 200) throw new SheetRefusal(Lang.T("La tabella è troppo grande.", "The table is too big."));
                    string name = Arg(args, "title") ?? "";
                    Attach(SheetWork.Create(rows, name), Named(name), "", "");
                    OnChanged();
                    return Lang.T("Ecco la tabella: ", "Here is the table: ") + (rows.Count - 1) + (rows.Count == 2 ? Lang.T(" riga e ", " row and ") : Lang.T(" righe e ", " rows and ")) + rows.Max(r => r.Count) + Lang.T(" colonne. Controlla i dati e correggi quello che serve.", " columns. Check the data and correct what you need.");
                }
                case "empty_table":
                {
                    var columns = args.TryGetValue("columns", out value) && value is List<object> ? ((List<object>)value).Where(c => !String.IsNullOrWhiteSpace(c as string)).ToList() : new List<object>();
                    if (columns.Count > 200) throw new SheetRefusal(Lang.T("Sono troppe colonne.", "Those are too many columns."));
                    string name = Arg(args, "title") ?? "";
                    Attach(columns.Count == 0 ? SheetBook.New() : SheetWork.Create(new List<List<object>> { columns }, name), Named(name), "", "");
                    if (columns.Count > 0) { work.Row = 2; Refresh(true); }
                    OnChanged();
                    return columns.Count == 0 ? Lang.T("Ecco un foglio vuoto.", "Here is an empty sheet.") : Lang.T("Ecco la tabella con ", "Here is the table with ") + String.Join(", ", columns.Take(8)) + Lang.T(". Dimmi le righe o scrivile.", ". Tell me the rows or type them.");
                }
                case "aggregate": return work.Calculate(Arg(args, "operation"), Arg(args, "column"), Arg(args, "by"), Arg(args, "condition"));
                case "total": said = work.Total(Arg(args, "column"), Arg(args, "operation")); break;
                case "summary_table": said = work.Summary(Arg(args, "operation"), Arg(args, "column"), Arg(args, "by")); break;
                case "sort": said = work.Sort(Arg(args, "column"), Arg(args, "order") == "descending"); break;
                case "filter": said = work.Filter(Arg(args, "condition")); break;
                case "show_all": said = work.ShowAll(); break;
                case "add_row":
                    if (args.TryGetValue("before", out value) && value is double) { said = work.InsertRow((int)Math.Min((double)value, Sheets.ExcelRows)); break; }
                    said = work.AddRow(args.TryGetValue("values", out value) ? value as List<object> : null);
                    break;
                case "delete_row": said = work.DeleteRow(Arg(args, "row")); break;
                case "add_column": said = work.AddColumn(Arg(args, "name"), Arg(args, "formula")); break;
                case "delete_column": said = work.DeleteColumn(Arg(args, "column")); break;
                case "rename_column": said = work.RenameColumn(Arg(args, "column"), Arg(args, "name")); break;
                case "set_cell": said = work.SetCell(Arg(args, "cell"), Arg(args, "row"), Arg(args, "column"), Arg(args, "value") ?? ""); break;
                case "format": said = work.Format(Arg(args, "column"), Arg(args, "look")); break;
                case "find": said = work.Search(Arg(args, "text")); break;
                case "undo":
                    if (!work.Book.Undo()) throw new SheetRefusal(Lang.T("Non c’è niente da annullare.", "There is nothing to undo."));
                    said = Lang.T("Ho annullato l’ultima modifica.", "I undid the last change.");
                    break;
                case "redo":
                    if (!work.Book.Redo()) throw new SheetRefusal(Lang.T("Non c’è niente da ripetere.", "There is nothing to redo."));
                    said = Lang.T("Ho ripetuto la modifica.", "I redid the change.");
                    break;
                default: throw new SheetRefusal(Lang.T("Questo non so farlo.", "I can’t do that."));
            }
            Refresh(true);
            return said;
        }

        private static string Named(string name)
        {
            name = Regex.Replace(SheetBook.Clean(name), @"\s+", " ").Trim();
            return name.Length == 0 ? Lang.T("Senza nome", "Untitled") : name;
        }

        // --- files -----------------------------------------------------------------------------------

        private string Allowed(string file)
        {
            string error, full = FileSafety.Allowed(file, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), host.Roots, out error);
            if (full == null) throw new SheetRefusal(error);
            return full;
        }

        private static string Mark(string file) { var info = new FileInfo(file); return info.Exists ? info.LastWriteTimeUtc.Ticks + "/" + info.Length : ""; }

        private void Browse()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Lang.T("Fogli di calcolo", "Spreadsheets") + "|*.xlsx;*.xlsm;*.csv;*.tsv" };
            // Through Lucy, so that the table on screen is saved as its own document first.
            if (dialog.ShowDialog(Window.GetWindow(body)) == true && !host.OpenFile(dialog.FileName)) status.Text = Lang.T("Non riesco ad aprire questo file.", "I can’t open this file.");
        }

        private async Task<MiniResult> Open(string file, CancellationToken token)
        {
            string full = Allowed(file), ext = Path.GetExtension(full).ToLowerInvariant();
            if (Array.IndexOf(new[] { ".xlsx", ".xlsm", ".csv", ".tsv" }, ext) < 0) throw new SheetRefusal(Lang.T("Apro solo file .xlsx, .xlsm e .csv.", "I only open .xlsx, .xlsm and .csv files."));
            string mark = Mark(full);
            var book = await Task.Run(() => SheetFile.Open(full), token);
            if (gone || token.IsCancellationRequested) return MiniResult.No(Lang.T("Mi sono fermata.", "I stopped."));
            Attach(book, Path.GetFileNameWithoutExtension(full), full, mark);
            OnChanged();
            var table = SheetTable.Find(book, 1, 1);
            string size = table == null ? Lang.T(": è vuoto.", ": it is empty.") : Lang.T(": ", ": ") + table.Count + Lang.T(" righe e ", " rows and ") + (table.Right - table.Left + 1) + Lang.T(" colonne.", " columns.");
            return MiniResult.Done(Lang.T("Ho aperto ", "I opened ") + Path.GetFileName(full) + size);
        }

        private Task<bool> Yes(string question)
        {
            var answer = new TaskCompletionSource<bool>();
            host.Ask(question, yes => answer.TrySetResult(yes));
            return answer.Task;
        }

        private byte[] Bytes(string file, bool own) { return SheetFile.Text(file) ? SheetFile.ToCsv(work.Book, work.Book.Page, own) : SheetFile.ToXlsx(work.Book, Path.GetExtension(file).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)); }

        // What a .csv cannot hold, said before or after writing it.
        private string Loses(string file)
        {
            if (!SheetFile.Text(file)) return "";
            bool more = work.Book.Pages.Count > 1, formulas = work.Book.Page.Cells.Values.Any(c => c.Computed);
            return more ? Lang.T(" Nel CSV va solo questo foglio, con i risultati al posto delle formule.", " A CSV only holds this sheet, with results in place of formulas.") : formulas ? Lang.T(" Nel CSV ci sono i risultati, non le formule.", " A CSV holds the results, not the formulas.") : "";
        }

        private async Task<MiniResult> SaveFile(bool hand)
        {
            if (path.Length == 0) throw new SheetRefusal(Lang.T("Questa tabella è già salvata dentro Lucy. Se ti serve un file, di’ «esporta in Excel».", "This table is already kept inside Lucy. If you need a file, say “export to Excel”."));
            string full = Allowed(path), name = Path.GetFileName(full);
            if (SheetFile.Text(full) && Path.GetExtension(full).ToLowerInvariant() == ".tsv") throw new SheetRefusal(Lang.T("Non scrivo i file .tsv: esporta in CSV o in Excel.", "I don’t write .tsv files: export to CSV or Excel."));
            string now = Mark(full);
            bool changed = now.Length > 0 && now != stamp;
            // The button on this very file is already a yes, unless someone else changed it meanwhile.
            if (now.Length > 0 && (changed || !hand) &&
                !await Yes((changed ? name + Lang.T(" è cambiato da quando l’hai aperto. Lo sostituisco con quello che vedi qui?", " changed since you opened it. Replace it with what you see here?")
                                    : Lang.T("Salvo le modifiche in ", "Save the changes to ") + name + "?") + Loses(full)))
                return MiniResult.No(Lang.T("Va bene, non ho toccato il file.", "All right, I left the file alone."));
            if (gone) return MiniResult.No("");
            // Asked once, about the file as it was then.
            if (Mark(full) != now) throw new SheetRefusal(name + Lang.T(" è appena cambiato: riprova.", " has just changed: try again."));
            byte[] bytes = Bytes(full, true);
            await Task.Run(() => SheetFile.Put(full, bytes));
            stamp = Mark(full);
            OnChanged();
            return MiniResult.Done(Lang.T("Ho salvato ", "I saved ") + name + "." + (hand ? Loses(full) : ""));
        }

        private async Task<MiniResult> Export(Map args)
        {
            string place = Arg(args, "folder") ?? "documents", profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string folder = place == "desktop" ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : place == "downloads" ? Path.Combine(profile, "Downloads") : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string ext = Arg(args, "format") == "csv" ? ".csv" : ".xlsx";
            string name = Places.SafeName(Regex.Replace(Arg(args, "name") ?? title, @"\.(?:xlsx|csv)$", "", RegexOptions.IgnoreCase));
            if (name.Length == 0) name = Lang.T("Tabella", "Table");
            if (work.Book.Pages.All(p => p.Used == null)) throw new SheetRefusal(Lang.T("Il foglio è vuoto: non c’è niente da esportare.", "The sheet is empty: there is nothing to export."));
            string full = Path.Combine(folder, name + ext);
            for (int i = 2; File.Exists(full); i++) full = Path.Combine(folder, name + " (" + i + ")" + ext);
            full = Allowed(full);
            byte[] bytes = Bytes(full, false);
            string loses = Loses(full);
            // Put replaces; here a file born meanwhile must win.
            await Task.Run(() => { using (var to = new FileStream(full, FileMode.CreateNew, FileAccess.Write)) to.Write(bytes, 0, bytes.Length); });
            string where = place == "desktop" ? Lang.T(" sul desktop.", " on the desktop.") : place == "downloads" ? Lang.T(" in Download.", " in Downloads.") : Lang.T(" in Documenti.", " in Documents.");
            return MiniResult.Done(Lang.T("Ho creato ", "I made ") + Path.GetFileName(full) + where + loses, MiniJson.Map("path", full));
        }

        // --- for Lucy --------------------------------------------------------------------------------

        internal override string State() { return SheetWork.Short((title.Length > 0 ? "\"" + SheetWork.Short(title, 80) + "\". " : "") + work.State(), 1200); }
        internal override Task<string> Text(int limit, CancellationToken token) { return Task.FromResult(work.Content(limit)); }

        internal override Map Save()
        {
            grid.Settle();
            var book = work.Book;
            if (path.Length == 0 && !book.CanUndo && !book.CanRedo && kept == null && book.Pages.All(p => p.Used == null) && title.Length == 0) return null;
            if (kept == null || keptVersion != book.Version) { kept = Convert.ToBase64String(SheetFile.ToXlsx(book)); keptVersion = book.Version; }
            return SheetSaved.Keep(book, title, path, stamp, work.Row, work.Col, kept);
        }

        internal override void Load(Map saved)
        {
            string name;
            SheetBook book;
            try { book = SheetSaved.Open(saved, out name); }
            catch (SheetRefusal e) { Attach(SheetBook.New(), "", "", ""); status.Text = e.Message; return; }
            if (book == null) { Attach(SheetBook.New(), name, "", ""); return; }
            Attach(book, name, MiniJson.Str(saved, "path") ?? "", MiniJson.Str(saved, "stamp") ?? "");
            work.Row = Math.Max(1, Math.Min(Sheets.ExcelRows, SheetSaved.Whole(saved, "row")));
            work.Col = Math.Max(1, Math.Min(Sheets.ExcelCols, SheetSaved.Whole(saved, "col")));
            kept = MiniJson.Str(saved, "xlsx");
            keptVersion = book.Version;
            Refresh(true);
        }

        internal override void Sample()
        {
            var rows = new List<List<object>> { new List<object> { Lang.T("Spesa", "Expense"), Lang.T("Categoria", "Category"), Lang.T("Data", "Date"), Lang.T("Importo", "Amount") } };
            Action<string, string, int, double> add = (what, kind, day, amount) => rows.Add(new List<object> { what, kind, new DateTime(2026, 12, day).ToString("yyyy-MM-dd"), amount });
            add(Lang.T("Affitto", "Rent"), Lang.T("Casa", "Home"), 1, 750); add(Lang.T("Spesa settimanale", "Groceries"), Lang.T("Cibo", "Food"), 5, 84.35); add(Lang.T("Bolletta luce", "Electricity bill"), Lang.T("Casa", "Home"), 9, 62.1);
            add(Lang.T("Cena fuori", "Dinner out"), Lang.T("Cibo", "Food"), 13, 46); add(Lang.T("Treno per Roma", "Train to Rome"), Lang.T("Viaggi", "Travel"), 18, 59.9); add(Lang.T("Regali", "Gifts"), Lang.T("Casa", "Home"), 22, 120.5);
            Attach(SheetWork.Create(rows, Lang.T("Spese di dicembre", "December expenses")), Lang.T("Spese di dicembre", "December expenses"), "", "");
            work.Format(rows[0][3].ToString(), "euro");
            work.Total(null, null);
            work.Row = 4; work.Col = 4;
            Refresh(true);
            status.Text = work.Calculate("sum", rows[0][3].ToString(), rows[0][1].ToString(), null);
        }

        public override void Dispose()
        {
            gone = true;
            work.Book.Changed -= OnBook;
            work.Book = SheetBook.New(); // lets go of a big file even if something still holds the view
            kept = null;
        }
    }
}
