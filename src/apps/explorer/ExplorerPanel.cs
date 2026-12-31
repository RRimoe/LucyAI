using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LucyAI.Apps.Explorer
{
    // 1.12 file manager: places on the left, the folder in the middle, details and a preview on the right.
    // Folders, searches, previews and copies are read off the window's thread; nothing runs once it is
    // closed (Release). Hands and Lucy share the same list: what she selects is what the person sees.
    internal sealed class ExplorerPanel : UserControl
    {
        private const long MaxPicture = 40L * 1024 * 1024;

        private static readonly Brush Accent = MiniUi.Mint, Ink = MiniUi.White, Dim = MiniUi.Muted, Field = MiniUi.Dark, Edge = MiniUi.Line, Back = MiniUi.Back,
            Panel = MiniUi.Panel, Danger = Solid(255, 255, 122, 138);
        private static readonly FontFamily Icons = new FontFamily("Segoe MDL2 Assets");

        private readonly FolderTrail trail = new FolderTrail();
        private readonly ListView list;
        private readonly StackPanel places = new StackPanel(), crumbs = new StackPanel { Orientation = Orientation.Horizontal }, details = new StackPanel();
        private readonly TextBox address, search;
        private readonly TextBlock status, empty, question;
        private readonly TextBox answer;
        private readonly Border ask, answerFrame;
        private readonly Button back, forward, up, paste, undo, stop, yes, rename, bin, copy, cut, folder;
        private readonly GridViewColumn whereColumn;
        private readonly Dictionary<string, GridViewColumnHeader> headers = new Dictionary<string, GridViewColumnHeader>();
        private readonly DispatcherTimer settle;                 // Joins a burst of changes on disk into one reading.
        private readonly Stack<List<KeyValuePair<string, string>>> undos = new Stack<List<KeyValuePair<string, string>>>(); // from, to
        private List<FileItem> items = new List<FileItem>();
        private FileSystemWatcher watcher;
        private string sort = FileList.ByName, searched = "";
        private bool down, busy, released, going, asked; // going: a folder or a search is on its way; asked: someone already chose where to start.
        private volatile bool stopping;
        private int reading, previewing;
        private Action agreed;

        // Opens a file in one of Lucy's own programs; false: use the usual app.
        internal Func<string, bool> OpenHere;
        internal event Action TitleChanged;
        internal event Action Picked;     // The selection changed.

        internal string Here { get { return trail.Here; } }
        internal string SortedBy { get { return sort; } }
        internal bool Descending { get { return down; } }
        internal string Searched { get { return searched; } }
        internal bool CanUndo { get { return undos.Count > 0; } }
        internal IList<FileItem> Items { get { return items; } }
        internal string Caption { get { return searched.Length > 0 ? Lang.T("Ricerca: ", "Search: ") + searched : Here.Length == 0 ? Lang.T("Questo PC", "This PC") : NameOf(Here); } }

        internal ExplorerPanel()
        {
            Resources = (ResourceDictionary)XamlReader.Parse(Look);
            FontFamily = new FontFamily("Segoe UI");
            Background = Back;
            Foreground = Ink;
            Focusable = false;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            back = Tool("\uE72B", Lang.T("Indietro (Alt + ←)", "Back (Alt + ←)"), delegate { GoBack(null); });
            forward = Tool("\uE72A", Lang.T("Avanti (Alt + →)", "Forward (Alt + →)"), delegate { GoForward(null); });
            up = Tool("\uE74A", Lang.T("Cartella superiore (Alt + ↑)", "Up (Alt + ↑)"), delegate { GoUp(null); });
            address = Box(Lang.T("Percorso", "Path"));
            address.Visibility = Visibility.Collapsed;
            address.LostKeyboardFocus += delegate { ShowAddress(false); };
            address.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; list.Focus(); }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string typed = Environment.ExpandEnvironmentVariables(address.Text.Trim().Trim('"'));
                list.Focus();
                Go(typed, null);
            };
            var path = new Grid { Background = Brushes.Transparent, Cursor = Cursors.IBeam, ClipToBounds = true };
            path.Children.Add(crumbs);
            path.Children.Add(address);
            path.MouseLeftButtonDown += delegate { ShowAddress(true); };
            var pathFrame = Frame(path);
            search = Box(Lang.T("Cerca", "Search"));
            search.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { e.Handled = true; Search(search.Text, null); }
                else if (e.Key == Key.Escape) { e.Handled = true; if (searched.Length > 0) Refresh(null, true); else search.Text = ""; list.Focus(); }
            };
            var hint = new TextBlock { Text = Lang.T("Cerca qui", "Search here"), Foreground = Dim, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            search.TextChanged += delegate { hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            var searchGrid = new Grid();
            searchGrid.Children.Add(search);
            searchGrid.Children.Add(hint);
            var searchFrame = Frame(searchGrid);
            searchFrame.Width = 210;
            searchFrame.Margin = new Thickness(8, 0, 0, 0);
            var top = new DockPanel { Margin = new Thickness(10, 8, 10, 6) };
            foreach (var button in new[] { back, forward, up }) { DockPanel.SetDock(button, Dock.Left); top.Children.Add(button); }
            DockPanel.SetDock(searchFrame, Dock.Right);
            top.Children.Add(searchFrame);
            pathFrame.Margin = new Thickness(6, 0, 0, 0);
            top.Children.Add(pathFrame);

            folder = Tool("\uE8F4", Lang.T("Nuova cartella (Ctrl + Maiusc + N)", "New folder (Ctrl + Shift + N)"), delegate { AskNewFolder(); }, Lang.T("Nuova cartella", "New folder"));
            copy = Tool("\uE8C8", Lang.T("Copia (Ctrl + C)", "Copy (Ctrl + C)"), delegate { ToClipboard(false); }, Lang.T("Copia", "Copy"));
            cut = Tool("\uE8C6", Lang.T("Taglia (Ctrl + X)", "Cut (Ctrl + X)"), delegate { ToClipboard(true); }, Lang.T("Taglia", "Cut"));
            paste = Tool("\uE77F", Lang.T("Incolla (Ctrl + V)", "Paste (Ctrl + V)"), delegate { FromClipboard(); }, Lang.T("Incolla", "Paste"));
            rename = Tool("\uE8AC", Lang.T("Rinomina (F2)", "Rename (F2)"), delegate { AskRename(); }, Lang.T("Rinomina", "Rename"));
            bin = Tool("\uE74D", Lang.T("Sposta nel Cestino (Canc)", "Move to the Recycle Bin (Del)"), delegate { AskBin(); }, Lang.T("Cestino", "Recycle Bin"));
            undo = Tool("\uE7A7", Lang.T("Annulla l’ultimo spostamento o cambio di nome (Ctrl + Z)", "Undo the last move or rename (Ctrl + Z)"), delegate { Undo(); }, Lang.T("Annulla", "Undo"));
            var tools = new WrapPanel { Margin = new Thickness(10, 0, 10, 6) };
            foreach (var button in new[] { folder, copy, cut, paste, rename, bin, undo }) tools.Children.Add(button);

            var view = new GridView { AllowsColumnReorder = false };
            view.Columns.Add(Column(Lang.T("Nome", "Name"), FileList.ByName, 236, NameCell));
            view.Columns.Add(Column(Lang.T("Modificato", "Modified"), FileList.ByDate, 125, "<TextBlock Text='{Binding DateText}' Foreground='#B8C5E0'/>"));
            view.Columns.Add(Column(Lang.T("Tipo", "Type"), FileList.ByKind, 100, "<TextBlock Text='{Binding KindText}' Foreground='#B8C5E0'/>"));
            view.Columns.Add(Column(Lang.T("Dimensione", "Size"), FileList.BySize, 90, "<TextBlock Text='{Binding SizeText}' Foreground='#B8C5E0' HorizontalAlignment='Right'/>"));
            whereColumn = Column(Lang.T("Dove", "Where"), null, 170, "<TextBlock Text='{Binding WhereText}' Foreground='#B8C5E0' TextTrimming='CharacterEllipsis'/>");
            list = new ListView { View = view, SelectionMode = SelectionMode.Extended, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ink };
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            System.Windows.Automation.AutomationProperties.SetName(list, Lang.T("File", "Files"));
            list.SelectionChanged += delegate { Selected(); };
            list.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ChangedButton == MouseButton.Left && ItemAt(e.OriginalSource) != null) OpenSelected();
            };
            list.PreviewMouseDown += delegate(object sender, MouseButtonEventArgs e) {
                // A click on the empty space clears the selection.
                if (ItemAt(e.OriginalSource) == null && Above<ScrollBar>(e.OriginalSource) == null && Above<GridViewColumnHeader>(e.OriginalSource) == null) { list.UnselectAll(); list.Focus(); }
            };
            list.ContextMenu = new ContextMenu();
            list.ContextMenuOpening += delegate { FillMenu(list.ContextMenu); };
            empty = new TextBlock { Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(30), IsHitTestVisible = false };
            var middle = new Grid();
            middle.Children.Add(list);
            middle.Children.Add(empty);

            question = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            answer = Box(Lang.T("Nome", "Name"));
            answer.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Agree(); } };
            answerFrame = Frame(answer);
            answerFrame.Width = 260;
            answerFrame.Margin = new Thickness(10, 0, 0, 0);
            yes = Tool("", "", delegate { Agree(); }, "OK");
            yes.Background = Accent;
            var no = Tool("", "", delegate { CloseQuestion(); }, Lang.T("Annulla", "Cancel"));
            var askRow = new DockPanel();
            DockPanel.SetDock(no, Dock.Right);
            DockPanel.SetDock(yes, Dock.Right);
            DockPanel.SetDock(answerFrame, Dock.Right);
            askRow.Children.Add(no);
            askRow.Children.Add(yes);
            askRow.Children.Add(answerFrame);
            askRow.Children.Add(question);
            ask = new Border { Background = Panel, BorderBrush = Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 7, 7),
                               Margin = new Thickness(8, 4, 8, 4), Child = askRow, Visibility = Visibility.Collapsed };
            ask.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; CloseQuestion(); } };

            status = new TextBlock { Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            stop = Tool("", "", delegate { stopping = true; }, Lang.T("Interrompi", "Stop"));
            stop.Visibility = Visibility.Collapsed;
            var bottom = new DockPanel { Margin = new Thickness(14, 2, 10, 6), MinHeight = 28 };
            DockPanel.SetDock(stop, Dock.Right);
            bottom.Children.Add(stop);
            bottom.Children.Add(status);

            var side = new ScrollViewer { Content = places, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Width = 168, Margin = new Thickness(8, 0, 0, 0), Focusable = false };
            var info = new Border { Background = Panel, CornerRadius = new CornerRadius(12), Width = 232, Margin = new Thickness(4, 0, 10, 4),
                                    Child = new ScrollViewer { Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14), Focusable = false } };
            SizeChanged += delegate {
                info.Visibility = ActualWidth >= 820 ? Visibility.Visible : Visibility.Collapsed;
                side.Visibility = ActualWidth >= 560 ? Visibility.Visible : Visibility.Collapsed;
                searchFrame.Width = ActualWidth >= 700 ? 210 : 130;
            };
            var root = new DockPanel();
            foreach (UIElement element in new UIElement[] { top, tools }) { DockPanel.SetDock(element, Dock.Top); root.Children.Add(element); }
            foreach (UIElement element in new UIElement[] { bottom, ask }) { DockPanel.SetDock(element, Dock.Bottom); root.Children.Add(element); }
            DockPanel.SetDock(side, Dock.Left);
            DockPanel.SetDock(info, Dock.Right);
            root.Children.Add(side);
            root.Children.Add(info);
            root.Children.Add(middle);
            Content = root;

            settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            settle.Tick += delegate { settle.Stop(); if (!busy && !going && searched.Length == 0 && Here.Length > 0) Refresh(null, false); };
            PreviewKeyDown += Keys;
            FillPlaces();
            Selected();
            Buttons();
            Loaded += delegate { if (!asked) Go("", null); };
        }

        // The window is closing: no thread, timer, watcher or picture stays behind.
        internal void Release()
        {
            released = true;
            stopping = true;
            reading++;
            previewing++;
            settle.Stop();
            Watch(null);
            list.ItemsSource = null;
            items = new List<FileItem>();
            details.Children.Clear();
        }

        // Where the person left it last time; the start page when that folder is gone.
        internal void Restore(string place, string by, bool descending, string chosen)
        {
            if (Array.IndexOf(new[] { FileList.ByName, FileList.ByDate, FileList.BySize, FileList.ByKind }, by) >= 0) { sort = by; down = descending; }
            Go(place, delegate(string error) { if (error == null && chosen.Length > 0) Select(chosen); if (error != null && !released && !going && trail.Here.Length == 0) Go("", null); });
        }

        // Invented files for the pictures of the tests: nothing is read from the disk.
        internal void Pretend(string place, List<FileItem> pretended, string chosen, BitmapSource picture)
        {
            asked = true;
            reading++;
            trail.Go(place);
            items = pretended;
            FileList.Sort(items, sort, down);
            Arrange(false);
            Show(new List<string>());
            FillCrumbs();
            Buttons();
            Select(chosen);
            if (picture != null) ((Border)details.Children[0]).Child = new Image { Source = picture, Stretch = Stretch.Uniform };
        }

        // --- moving around --------------------------------------------------------------------------

        // then: null when it worked, else a sentence. "" is the start page.
        internal void Go(string path, Action<string> then)
        {
            path = (path ?? "").Trim();
            if (path.Length > 0)
            {
                try
                {
                    if (path.Length == 2 && path[1] == ':') path += "\\";
                    if (!Path.IsPathRooted(path)) path = Path.Combine(Here.Length > 0 ? Here : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path);
                    path = Path.GetFullPath(path);
                    if (path.Length > 3) path = path.TrimEnd('\\');
                }
                catch (Exception) { Tell(Lang.T("Questo percorso non è valido.", "That path isn’t valid."), true, then); return; }
            }
            Load(path, "", delegate { trail.Go(path); }, then);
        }

        internal void GoBack(Action<string> then)
        {
            if (searched.Length > 0) { Load(Here, "", null, then); return; }
            if (!trail.CanBack) { Tell(Lang.T("Non c’è una cartella precedente.", "There’s no previous folder."), true, then); return; }
            Load(trail.Before, "", trail.Back, then);
        }

        internal void GoForward(Action<string> then)
        {
            if (!trail.CanForward) { Tell(Lang.T("Non c’è una cartella successiva.", "There’s no next folder."), true, then); return; }
            Load(trail.After, "", trail.Forward, then);
        }

        internal void GoUp(Action<string> then)
        {
            string from = Here;
            if (from.Length == 0) { Tell(Lang.T("Sei già all’inizio.", "You’re already at the top."), true, then); return; }
            Go(FolderTrail.Up(from), delegate(string error) { if (error == null) Select(from); if (then != null) then(error); });
        }

        internal void Search(string words, Action<string> then)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0) { Load(Here, "", null, then); return; }
            search.Text = words;
            Load(Here, words, null, then);
        }

        internal void Refresh(Action<string> then, bool leaveSearch)
        {
            if (going) { if (then != null) then(null); return; } // The new place is read anyway.
            Load(Here, leaveSearch ? "" : searched, null, then, false);
        }

        internal void Sort(string by, bool descending)
        {
            sort = by;
            down = descending;
            FileList.Sort(items, sort, down);
            Show(Chosen());
        }

        // Reads the folder (or searches it) on another thread; only the last request is shown.
        private void Load(string place, string words, Action arrived, Action<string> then, bool moving = true)
        {
            asked = true;
            going = moving;
            int turn = ++reading;
            settle.Stop();
            var keep = String.Equals(place, Here, StringComparison.OrdinalIgnoreCase) && words == searched ? Chosen() : new List<string>();
            if (words.Length > 0) status.Text = Lang.T("Cerco…", "Searching…");
            ThreadPool.QueueUserWorkItem(delegate {
                List<FileItem> found = null;
                bool cut = false;
                string error = null;
                try
                {
                    if (words.Length > 0) found = SearchIn(place, words);
                    else if (place.Length == 0) found = FileList.Home();
                    else if (File.Exists(place)) error = Lang.T("Quello è un file, non una cartella.", "That’s a file, not a folder.");
                    else if (!Directory.Exists(place)) error = Lang.T("Quella cartella non esiste.", "That folder doesn’t exist.");
                    else found = FileList.Read(place, out cut);
                }
                catch (UnauthorizedAccessException) { error = Lang.T("Windows non permette di aprire questa cartella.", "Windows doesn’t allow opening this folder."); }
                catch (Exception) { error = Lang.T("Non riesco a leggere questa cartella.", "I can’t read this folder."); }
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (released) return;
                    if (turn != reading) { if (then != null) then(Lang.T("Nel frattempo la cartella è cambiata.", "The folder changed in the meantime.")); return; }
                    going = false;
                    if (found == null) { Tell(error, true, then); return; }
                    if (arrived != null) arrived();
                    searched = words;
                    if (words.Length == 0) search.Text = "";
                    items = found;
                    // The start page keeps its order; search results keep the best match first.
                    if (words.Length == 0 && place.Length > 0) FileList.Sort(items, sort, down);
                    Arrange(words.Length > 0 || place.Length == 0);
                    Show(keep);
                    Watch(words.Length == 0 && place.Length > 0 ? place : null);
                    FillCrumbs();
                    MarkPlace();
                    Buttons();
                    if (cut) Tell(Lang.T("Mostro i primi " + FileList.Most + " elementi: usa la ricerca per gli altri.", "Showing the first " + FileList.Most + " items: search for the others."), false, null);
                    var changed = TitleChanged;
                    if (changed != null) changed();
                    if (then != null) then(null);
                }));
            });
        }

        private static List<FileItem> SearchIn(string place, string words)
        {
            var roots = place.Length > 0 ? new List<string> { place } : Folders.Roots();
            var result = new List<FileItem>();
            foreach (string kind in new[] { "folder", "" })
                foreach (string path in FileSearch.Find(words, kind, false, roots, DateTime.UtcNow, false))
                {
                    try
                    {
                        var item = FileList.Item(kind == "folder" ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path));
                        string parent = Path.GetDirectoryName(path);
                        string below = place.Length > 0 ? FileSafety.Relative(parent, place) : null;
                        item.Where = below == null ? Folders.Describe(parent) : below.Length == 0 ? NameOf(place) : below;
                        result.Add(item);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            return result;
        }

        private static string NameOf(string path)
        {
            string name = Path.GetFileName(path.TrimEnd('\\', '/'));
            return name.Length == 0 ? path : name;
        }

        private void Arrange(bool where)
        {
            var columns = ((GridView)list.View).Columns;
            if (where && !columns.Contains(whereColumn)) columns.Insert(1, whereColumn);
            else if (!where) columns.Remove(whereColumn);
            foreach (var pair in headers) pair.Value.Content = (string)pair.Value.Tag + (!where && pair.Key == sort ? (down ? "  ↓" : "  ↑") : "");
        }

        private void Show(List<string> keep)
        {
            list.ItemsSource = null;
            list.ItemsSource = items;
            if (keep.Count > 0)
            {
                var wanted = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
                foreach (var item in items) if (wanted.Contains(item.Path)) list.SelectedItems.Add(item);
            }
            foreach (var pair in headers) pair.Value.Content = (string)pair.Value.Tag + (searched.Length == 0 && Here.Length > 0 && pair.Key == sort ? (down ? "  ↓" : "  ↑") : "");
            empty.Text = items.Count > 0 ? "" : searched.Length > 0 ? Lang.T("Nessun risultato per «" + searched + "».", "No results for “" + searched + "”.") : Lang.T("Questa cartella è vuota.", "This folder is empty.");
            Count();
        }

        private void Count()
        {
            var chosen = Chosen();
            if (chosen.Count == 0) { status.Foreground = Dim; status.Text = Elements(items.Count); return; }
            long total = 0;
            foreach (FileItem item in list.SelectedItems) if (item.Size > 0) total += item.Size;
            status.Foreground = Dim;
            status.Text = Elements(items.Count) + "  ·  " + chosen.Count + Lang.T(chosen.Count == 1 ? " selezionato" : " selezionati", " selected") + (total > 0 ? "  ·  " + FileList.SizeText(total) : "");
        }

        private static string Elements(int n) { return n + Lang.T(n == 1 ? " elemento" : " elementi", n == 1 ? " item" : " items"); }

        private void Tell(string text, bool problem, Action<string> then)
        {
            status.Foreground = problem ? Danger : Accent;
            status.Text = text;
            if (then != null) then(problem ? text : null);
        }

        private void Watch(string place)
        {
            if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; }
            if (place == null) return;
            try
            {
                watcher = new FileSystemWatcher(place) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                Action changed = delegate { Dispatcher.BeginInvoke(new Action(delegate { if (!released && !settle.IsEnabled) settle.Start(); })); };
                watcher.Created += delegate { changed(); };
                watcher.Deleted += delegate { changed(); };
                watcher.Renamed += delegate { changed(); };
                watcher.Changed += delegate { changed(); };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception) { if (watcher != null) watcher.Dispose(); watcher = null; } // Some disks don't tell: F5 still works.
        }

        // --- selection ------------------------------------------------------------------------------

        internal List<string> Chosen()
        {
            var paths = new List<string>();
            foreach (FileItem item in list.SelectedItems) paths.Add(item.Path);
            return paths;
        }

        internal bool Select(params string[] paths)
        {
            list.UnselectAll();
            foreach (var item in items)
                if (Array.Exists(paths, delegate(string p) { return String.Equals(p, item.Path, StringComparison.OrdinalIgnoreCase); }))
                { list.SelectedItems.Add(item); list.ScrollIntoView(item); }
            return list.SelectedItems.Count > 0;
        }

        private void Selected()
        {
            Count();
            Buttons();
            var picked = Picked;
            if (picked != null) picked();
            details.Children.Clear();
            int turn = ++previewing;
            if (list.SelectedItems.Count != 1)
            {
                Line(list.SelectedItems.Count == 0 ? Lang.T("Seleziona un file per vedere i dettagli.", "Select a file to see its details.")
                                                   : list.SelectedItems.Count + Lang.T(" elementi selezionati", " items selected"), Dim, 12.5, 0);
                return;
            }
            var item = (FileItem)list.SelectedItem;
            var stage = new Border { MinHeight = 90, CornerRadius = new CornerRadius(8), Background = Field, Margin = new Thickness(0, 0, 0, 10), ClipToBounds = true,
                Child = new TextBlock { Text = item.Glyph, FontFamily = Icons, FontSize = 40, Foreground = Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            details.Children.Add(stage);
            Line(item.Name, Ink, 13.5, 0);
            Line(item.KindText + (item.Size >= 0 ? "  ·  " + item.SizeText : ""), Dim, 12, 4);
            if (item.DateText.Length > 0) Line(Lang.T("Modificato: ", "Modified: ") + item.DateText, Dim, 12, 4);
            if (item.Where.Length > 0) Line(item.Where, Dim, 12, 4);
            if (item.Drive) return;
            ThreadPool.QueueUserWorkItem(delegate {
                BitmapSource picture = null;
                string text = null, extra = null;
                try
                {
                    if (item.Folder)
                    {
                        int count = 0;
                        foreach (var info in new DirectoryInfo(item.Path).EnumerateFileSystemInfos()) if (FileList.Visible(info) && ++count > FileList.Most) break;
                        extra = count > FileList.Most ? Lang.T("Più di ", "More than ") + Elements(FileList.Most) : Elements(count);
                    }
                    else if ((File.GetAttributes(item.Path) & FolderWeight.OnlineOnly) != 0) extra = Lang.T("Solo online: si scarica quando lo apri.", "Online only: it downloads when you open it.");
                    else if (item.Kind == "image" && item.Size < MaxPicture) picture = Picture(item.Path, out extra);
                    else if (FileList.Readable(item.Path)) text = Beginning(item.Path);
                }
                catch (Exception) { } // No preview: the icon stays.
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (released || turn != previewing) return;
                    if (picture != null) stage.Child = new Image { Source = picture, MaxHeight = 220, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
                    if (!String.IsNullOrEmpty(text))
                        stage.Child = new TextBlock { Text = text, FontFamily = new FontFamily("Consolas"), FontSize = 10.5, Foreground = Dim, TextWrapping = TextWrapping.Wrap, MaxHeight = 220, Margin = new Thickness(8) };
                    if (extra != null) Line(extra, Dim, 12, 4);
                }));
            });
        }

        // Decoded at the size it is shown: a 12 MP photo takes under 1 MB instead of 48.
        private static BitmapSource Picture(string path, out string size)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                int width = frame.PixelWidth;
                size = width + " × " + frame.PixelHeight + " pixel";
                stream.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (width > 420) image.DecodePixelWidth = 420;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        private static string Beginning(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                var letters = new char[1200];
                int n = reader.ReadBlock(letters, 0, letters.Length);
                return new string(letters, 0, n).Replace("\0", "");
            }
        }

        private void Line(string text, Brush color, double size, double gap)
        {
            details.Children.Add(new TextBlock { Text = text, Foreground = color, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, gap, 0, 0) });
        }

        private void Buttons()
        {
            var chosen = Chosen();
            bool drive = false;
            foreach (FileItem item in list.SelectedItems) drive |= item.Drive;
            bool movable = chosen.Count > 0 && !busy && !drive && !chosen.Exists(MainFolder);
            back.IsEnabled = trail.CanBack || searched.Length > 0;
            forward.IsEnabled = trail.CanForward;
            up.IsEnabled = Here.Length > 0;
            folder.IsEnabled = paste.IsEnabled = Here.Length > 0 && !busy;
            copy.IsEnabled = chosen.Count > 0 && !drive;
            cut.IsEnabled = bin.IsEnabled = movable;
            rename.IsEnabled = movable && chosen.Count == 1;
            undo.IsEnabled = undos.Count > 0 && !busy;
        }

        // Documents, Desktop… and the profile stay where they are.
        private static bool MainFolder(string path)
        {
            return FileSafety.IsRoot(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Folders.Roots());
        }

        // --- opening --------------------------------------------------------------------------------

        internal bool OpenSelected()
        {
            var chosen = new List<FileItem>();
            foreach (FileItem item in list.SelectedItems) chosen.Add(item);
            if (chosen.Count == 0) return false;
            if (chosen[0].Folder) { Go(chosen[0].Path, null); return true; }
            if (chosen.Count > 5) { Tell(Lang.T("Apro al massimo 5 file alla volta.", "I open at most 5 files at a time."), true, null); return false; }
            bool all = true;
            foreach (var item in chosen) if (!item.Folder) all &= Open(item.Path);
            return all;
        }

        // Programs and scripts are never started from here: Explorer shows them (FileOps.Open).
        private bool Open(string path)
        {
            if (!FileSafety.Runs(path) && OpenHere != null && OpenHere(path)) return true;
            if (!FileOps.Open(path, false)) { Tell(Lang.T("Non sono riuscita ad aprirlo.", "I couldn’t open it."), true, null); return false; }
            if (FileSafety.Runs(path)) Tell(Lang.T("È un programma: te lo mostro in Esplora file, lì puoi avviarlo tu.", "It’s a program: I’m showing it in File Explorer, where you can start it."), false, null);
            return true;
        }

        // --- changes by hand ------------------------------------------------------------------------

        private void AskNewFolder()
        {
            if (Here.Length == 0 || busy) return;
            string place = Here;
            Ask(Lang.T("Nuova cartella:", "New folder:"), Lang.T("Crea", "Create"), Lang.T("Nuova cartella", "New folder"), delegate {
                string error, name = HandOps.Name(answer.Text, out error);
                if (name == null) { Tell(error, true, null); return false; }
                if (File.Exists(Path.Combine(place, name)) || Directory.Exists(Path.Combine(place, name)))
                { Tell(Lang.T("C’è già un elemento con questo nome.", "Something with that name is already here."), true, null); return false; }
                string made = FileOps.Mkdir(place, name, out error);
                if (made == null) { Tell(error, true, null); return false; }
                Refresh(delegate(string problem) { if (problem == null) Select(made); }, true);
                return true;
            });
        }

        private void AskRename()
        {
            var chosen = Chosen();
            if (chosen.Count != 1 || !rename.IsEnabled) return;
            string path = chosen[0], old = NameOf(path);
            bool directory = ((FileItem)list.SelectedItem).Folder;
            string warned = null;
            Ask(Lang.T("Nuovo nome:", "New name:"), Lang.T("Rinomina", "Rename"), old, delegate {
                string error, typed = answer.Text.Trim();
                if (!directory && !String.Equals(Path.GetExtension(HandOps.Name(typed, out error) ?? old), Path.GetExtension(old), StringComparison.OrdinalIgnoreCase) && warned != typed)
                {
                    warned = typed;
                    Tell(Lang.T("Così cambia il tipo di file e potrebbe non aprirsi più. Premi di nuovo Rinomina per confermare.",
                                "This changes the file type and it may stop opening. Press Rename again to confirm."), true, null);
                    return false;
                }
                string now = HandOps.Rename(path, typed, out error);
                if (now == null) { Tell(error, true, null); return false; }
                if (now != path) Remember(new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(path, now) });
                Refresh(delegate(string problem) { if (problem == null) Select(now); }, false);
                return true;
            });
            int stem = directory ? old.Length : Path.GetFileNameWithoutExtension(old).Length;
            answer.Select(0, stem);
        }

        private void AskBin()
        {
            var chosen = Chosen();
            if (chosen.Count == 0 || !bin.IsEnabled) return;
            Ask(chosen.Count == 1 ? Lang.T("Sposto «" + NameOf(chosen[0]) + "» nel Cestino?", "Move “" + NameOf(chosen[0]) + "” to the Recycle Bin?")
                                  : Lang.T("Sposto " + chosen.Count + " elementi nel Cestino?", "Move " + chosen.Count + " items to the Recycle Bin?"),
                Lang.T("Sposta nel Cestino", "Move to Recycle Bin"), null, delegate {
                    var window = Window.GetWindow(this);
                    bool done = HandOps.Recycle(chosen, window == null ? IntPtr.Zero : new WindowInteropHelper(window).Handle);
                    Refresh(delegate {
                        if (done) Tell(Lang.T("Spostato nel Cestino: da lì puoi ripristinarlo.", "Moved to the Recycle Bin: you can restore it from there."), false, null);
                        else Tell(Lang.T("Non tutto è finito nel Cestino: forse un file è aperto.", "Not everything went to the Recycle Bin: maybe a file is open."), true, null);
                    }, false);
                    return true;
                });
        }

        // A question under the list. act returns false to keep it open. name null: only yes or no.
        private void Ask(string words, string button, string name, Func<bool> act)
        {
            question.Text = words;
            ((TextBlock)((StackPanel)yes.Content).Children[0]).Text = button;
            ((TextBlock)((StackPanel)yes.Content).Children[0]).Foreground = Back;
            answerFrame.Visibility = name == null ? Visibility.Collapsed : Visibility.Visible;
            ask.Visibility = Visibility.Visible;
            agreed = delegate { if (act()) CloseQuestion(); };
            if (name == null) { yes.Focus(); return; }
            answer.Text = name;
            answer.Focus();
            answer.SelectAll();
        }

        private void Agree() { var act = agreed; if (act != null && !busy) act(); }

        private void CloseQuestion()
        {
            agreed = null;
            ask.Visibility = Visibility.Collapsed;
            list.Focus();
        }

        // The Windows clipboard, so files can go to and come from Explorer and mail programs.
        private void ToClipboard(bool move)
        {
            var chosen = Chosen();
            if (chosen.Count == 0 || !(move ? cut : copy).IsEnabled) return;
            var paths = new StringCollection();
            paths.AddRange(chosen.ToArray());
            var data = new DataObject();
            data.SetFileDropList(paths);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(move ? 2 : 5)));
            try { Clipboard.SetDataObject(data, true); }
            catch (ExternalException) { Tell(Lang.T("Gli appunti sono occupati: riprova.", "The clipboard is busy: try again."), true, null); return; }
            Tell(chosen.Count + Lang.T(chosen.Count == 1 ? " elemento pronto: apri la cartella giusta e premi Incolla." : " elementi pronti: apri la cartella giusta e premi Incolla.",
                                       " ready: open the right folder and press Paste."), false, null);
        }

        private void FromClipboard()
        {
            if (Here.Length == 0 || busy) return;
            var paths = new List<string>();
            bool move = false;
            try
            {
                if (Clipboard.ContainsFileDropList()) foreach (string path in Clipboard.GetFileDropList()) paths.Add(path);
                var effect = Clipboard.GetData("Preferred DropEffect") as MemoryStream;
                move = effect != null && effect.Length > 0 && (effect.ReadByte() & 2) != 0;
            }
            catch (ExternalException) { }
            if (paths.Count == 0) { Tell(Lang.T("Non ci sono file copiati.", "No files have been copied."), true, null); return; }
            if (move && paths.Exists(MainFolder)) { Tell(Lang.T("Le cartelle principali restano dove sono.", "The main folders stay where they are."), true, null); return; }
            Put(paths, Here, move, delegate(string error) { if (error == null && move) try { Clipboard.Clear(); } catch (ExternalException) { } });
        }

        // Copies or moves in the background, with a way to stop it. then: null or the first problem.
        internal void Put(List<string> paths, string target, bool move, Action<string> then, CancellationToken token = default(CancellationToken))
        {
            if (busy) { Tell(Lang.T("Aspetta: sto ancora copiando.", "Wait: I’m still copying."), true, then); return; }
            Work(true);
            DateTime told = DateTime.MinValue;
            Action<string> progress = delegate(string name) {
                if (DateTime.UtcNow - told < TimeSpan.FromMilliseconds(150)) return;
                told = DateTime.UtcNow;
                Dispatcher.BeginInvoke(new Action(delegate { if (busy && !released) { status.Foreground = Accent; status.Text = (move ? Lang.T("Sposto ", "Moving ") : Lang.T("Copio ", "Copying ")) + name + "…"; } }));
            };
            ThreadPool.QueueUserWorkItem(delegate {
                HandOps.Outcome outcome;
                try { outcome = HandOps.Put(paths, target, move, delegate { return stopping || token.IsCancellationRequested; }, progress); }
                catch (Exception) { outcome = new HandOps.Outcome { Error = Lang.T("Non ci sono riuscita.", "It didn’t work.") }; }
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (released) return;
                    Work(false);
                    if (outcome.Moves.Count > 0) Remember(outcome.Moves);
                    string error = outcome.Error;
                    Refresh(delegate {
                        if (error != null) Tell(error, true, then);
                        else Tell((move ? Lang.T(outcome.Done == 1 ? "Spostato " : "Spostati ", "Moved ") : Lang.T(outcome.Done == 1 ? "Copiato " : "Copiati ", "Copied ")) + Elements(outcome.Done) + ".", false, then);
                    }, false);
                }));
            });
        }

        private void Work(bool on)
        {
            busy = on;
            stopping = false;
            stop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Buttons();
        }

        internal void Remember(List<KeyValuePair<string, string>> moves) { undos.Push(moves); Buttons(); }

        // The paths the next Undo would touch.
        internal List<string> UndoTouches()
        {
            var paths = new List<string>();
            if (undos.Count > 0) foreach (var pair in undos.Peek()) { paths.Add(pair.Key); paths.Add(pair.Value); }
            return paths;
        }

        // Puts back the last move or rename, last item first. Never over something else.
        internal void Undo(Action<string> then = null)
        {
            if (undos.Count == 0 || busy) { Tell(busy ? Lang.T("Aspetta: sto ancora copiando.", "Wait: I’m still copying.") : Lang.T("Qui non ci sono spostamenti da annullare.", "There’s no move to undo here."), true, then); return; }
            var moves = undos.Pop();
            Work(true);
            ThreadPool.QueueUserWorkItem(delegate {
                string error = null;
                for (int i = moves.Count - 1; i >= 0; i--)
                {
                    string from = moves[i].Key, to = moves[i].Value, problem = null;
                    if (!File.Exists(to) && !Directory.Exists(to)) problem = Lang.T("Quel file non c’è più.", "That file is gone.");
                    else if (!Directory.Exists(Path.GetDirectoryName(from))) problem = Lang.T("La cartella di prima non c’è più.", "The old folder is gone.");
                    else if (String.Equals(Path.GetDirectoryName(from), Path.GetDirectoryName(to), StringComparison.OrdinalIgnoreCase)) HandOps.Rename(to, Path.GetFileName(from), out problem);
                    else FileOps.Move(to, Path.GetDirectoryName(from), Path.GetFileName(from), out problem);
                    error = error ?? problem;
                }
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (released) return;
                    Work(false);
                    Refresh(delegate { Tell(error ?? Lang.T("Rimesso com’era.", "Put back."), error != null, then); }, false);
                }));
            });
        }

        // --- keys and menus -------------------------------------------------------------------------

        private void Keys(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var held = Keyboard.Modifiers;
            bool typing = e.OriginalSource is TextBox;
            if (held == ModifierKeys.Alt && key == Key.Left) GoBack(null);
            else if (held == ModifierKeys.Alt && key == Key.Right) GoForward(null);
            else if (held == ModifierKeys.Alt && key == Key.Up) GoUp(null);
            else if (held == ModifierKeys.Control && key == Key.F) { search.Focus(); search.SelectAll(); }
            else if (held == ModifierKeys.Control && key == Key.L) ShowAddress(true);
            else if (key == Key.F5) Refresh(null, false);
            else if (typing) return;
            else if (held == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.N) AskNewFolder();
            else if (held == ModifierKeys.Control && key == Key.C) ToClipboard(false);
            else if (held == ModifierKeys.Control && key == Key.X) ToClipboard(true);
            else if (held == ModifierKeys.Control && key == Key.V) FromClipboard();
            else if (held == ModifierKeys.Control && key == Key.Z) Undo();
            else if (held == ModifierKeys.None && key == Key.F2) AskRename();
            else if (held == ModifierKeys.None && key == Key.Delete) AskBin();
            else if (held == ModifierKeys.None && key == Key.Back) GoUp(null);
            else if (held == ModifierKeys.None && key == Key.Enter && !(e.OriginalSource is Button)) OpenSelected();
            else return;
            e.Handled = true;
        }

        private void FillMenu(ContextMenu menu)
        {
            menu.Items.Clear();
            Action<string, bool, Action> add = delegate(string text, bool on, Action act) {
                var item = new MenuItem { Header = text, IsEnabled = on };
                item.Click += delegate { act(); };
                menu.Items.Add(item);
            };
            var chosen = Chosen();
            if (chosen.Count > 0)
            {
                add(Lang.T("Apri", "Open"), true, delegate { OpenSelected(); });
                if (searched.Length > 0 && chosen.Count == 1) add(Lang.T("Vai alla sua cartella", "Go to its folder"), true, delegate { Go(Path.GetDirectoryName(chosen[0]), delegate(string error) { if (error == null) Select(chosen[0]); }); });
                add(Lang.T("Copia", "Copy"), copy.IsEnabled, delegate { ToClipboard(false); });
                add(Lang.T("Taglia", "Cut"), cut.IsEnabled, delegate { ToClipboard(true); });
                add(Lang.T("Rinomina", "Rename"), rename.IsEnabled, AskRename);
                add(Lang.T("Sposta nel Cestino", "Move to the Recycle Bin"), bin.IsEnabled, AskBin);
                return;
            }
            add(Lang.T("Incolla", "Paste"), paste.IsEnabled, FromClipboard);
            add(Lang.T("Nuova cartella", "New folder"), folder.IsEnabled, AskNewFolder);
            add(Lang.T("Aggiorna", "Refresh"), true, delegate { Refresh(null, false); });
        }

        private void FillPlaces()
        {
            places.Children.Clear();
            PlaceButton("\uE80F", Lang.T("Questo PC", "This PC"), "");
            foreach (var item in FileList.Home()) PlaceButton(item.Glyph, item.Name, item.Path);
        }

        private void PlaceButton(string glyph, string name, string path)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Foreground = Accent, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = name, Foreground = Ink, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 112 });
            var button = new Button { Content = row, Tag = path, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 4, 2), Padding = new Thickness(9, 6, 9, 6), ToolTip = name };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += delegate { Go(path, null); };
            places.Children.Add(button);
        }

        private void MarkPlace()
        {
            foreach (Button button in places.Children)
                button.Background = String.Equals(((string)button.Tag).TrimEnd('\\'), Here.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? Edge : Brushes.Transparent;
        }

        // Questo PC › C: › … › the folder, each one a click. Long paths keep the last four.
        private void FillCrumbs()
        {
            crumbs.Children.Clear();
            var parts = new List<string>();
            for (string place = Here; place.Length > 0; place = FolderTrail.Up(place)) parts.Insert(0, place);
            parts.Insert(0, "");
            if (parts.Count > 5) parts.RemoveRange(1, parts.Count - 5);
            for (int i = 0; i < parts.Count; i++)
            {
                string place = parts[i];
                if (i > 0) crumbs.Children.Add(new TextBlock { Text = "›", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
                var button = new Button { Content = new TextBlock { Text = place.Length == 0 ? Lang.T("Questo PC", "This PC") : NameOf(place), Foreground = i == parts.Count - 1 ? Ink : Dim, FontSize = 13 },
                                          Padding = new Thickness(5, 2, 5, 2), Cursor = Cursors.Hand };
                button.Click += delegate { Go(place, null); };
                crumbs.Children.Add(button);
            }
        }

        private void ShowAddress(bool on)
        {
            address.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            crumbs.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (!on) return;
            address.Text = Here;
            address.Focus();
            address.SelectAll();
        }

        // --- look -----------------------------------------------------------------------------------

        private static FileItem ItemAt(object source)
        {
            var row = Above<ListViewItem>(source);
            return row == null ? null : row.Content as FileItem;
        }

        private static T Above<T>(object source) where T : DependencyObject
        {
            var element = source as DependencyObject;
            while (element != null && !(element is T)) element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            return element as T;
        }

        private GridViewColumn Column(string title, string by, double width, string cell)
        {
            var header = new GridViewColumnHeader { Content = title, Tag = title };
            if (by != null)
            {
                headers[by] = header;
                header.Click += delegate { if (searched.Length == 0 && Here.Length > 0) Sort(by, sort == by ? !down : by == FileList.ByDate || by == FileList.BySize); };
            }
            var template = (DataTemplate)XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" + cell + "</DataTemplate>");
            return new GridViewColumn { Header = header, Width = width, CellTemplate = template };
        }

        private static Button Tool(string glyph, string tip, Action click, string text = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph.Length > 0) row.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center });
            if (text != null) row.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = Ink, Margin = new Thickness(glyph.Length > 0 ? 7 : 0, 0, 0, 0) });
            var button = new Button { Content = row, Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 3, 0) };
            if (tip.Length > 0) button.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetName(button, text ?? tip);
            button.Click += delegate { click(); };
            return button;
        }

        private static TextBox Box(string name)
        {
            var box = new TextBox { Background = Brushes.Transparent, Foreground = Ink, CaretBrush = Accent, SelectionBrush = Accent, BorderThickness = new Thickness(0), FontSize = 13, Padding = new Thickness(2, 3, 2, 3) };
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            return box;
        }

        private static Border Frame(UIElement child)
        {
            return new Border { Child = child, Background = Field, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5, 1, 5, 1), MinHeight = 30 };
        }

        private static Brush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        private const string NameCell =
            "<DockPanel><TextBlock Text='{Binding Glyph}' FontFamily='Segoe MDL2 Assets' FontSize='15' Foreground='#4AF6D6' Margin='0,0,10,0' VerticalAlignment='Center'/>" +
            "<TextBlock Text='{Binding Name}' TextTrimming='CharacterEllipsis' ToolTip='{Binding Name}'/></DockPanel>";

        private const string Look = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='Button'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='#EEF2FF'/><Setter Property='BorderThickness' Value='0'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='{TemplateBinding Background}' BorderBrush='Transparent' BorderThickness='1' CornerRadius='8' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#3E4774'/></Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#4AF6D6'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.7'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.35'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ListViewItem'>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Foreground' Value='#EEF2FF'/><Setter Property='FontSize' Value='13'/>
    <Setter Property='AutomationProperties.Name' Value='{Binding Name}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListViewItem'>
      <Border x:Name='B' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' CornerRadius='7' Padding='4,5'>
        <GridViewRowPresenter VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='#1C2046'/></Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#3E4774'/></Trigger>
        <Trigger Property='IsSelected' Value='True'><Setter TargetName='B' Property='Background' Value='#2A3A66'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='GridViewColumnHeader'>
    <Setter Property='Foreground' Value='#B8C5E0'/><Setter Property='FontSize' Value='12'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='GridViewColumnHeader'>
      <Grid Background='Transparent'>
        <ContentPresenter Margin='6,5' HorizontalAlignment='Left' VerticalAlignment='Center'/>
        <Thumb x:Name='PART_HeaderGripper' HorizontalAlignment='Right' Width='8' Cursor='SizeWE'>
          <Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Rectangle Width='1' Margin='0,7' HorizontalAlignment='Right' Fill='#3E4774'/></Border></ControlTemplate></Thumb.Template>
        </Thumb></Grid></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Grip' TargetType='Thumb'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'>
    <Border Background='#3E4774' CornerRadius='4' Margin='2'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Page' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'>
    <Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='11'/><Setter Property='MinWidth' Value='11'/><Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True'>
        <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Style='{StaticResource Page}'/></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Style='{StaticResource Page}'/></Track.IncreaseRepeatButton>
        <Track.Thumb><Thumb Style='{StaticResource Grip}'/></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter>
    <Style.Triggers><Trigger Property='Orientation' Value='Horizontal'>
      <Setter Property='Width' Value='Auto'/><Setter Property='MinWidth' Value='0'/><Setter Property='Height' Value='11'/><Setter Property='MinHeight' Value='11'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track'>
          <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageLeftCommand' Style='{StaticResource Page}'/></Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageRightCommand' Style='{StaticResource Page}'/></Track.IncreaseRepeatButton>
          <Track.Thumb><Thumb Style='{StaticResource Grip}'/></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter></Trigger></Style.Triggers>
  </Style>
</ResourceDictionary>";
    }
}
