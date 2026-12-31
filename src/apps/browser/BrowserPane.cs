using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Browser
{
    // The browser on screen: tabs, address bar, bookmarks, page. The engine starts with the first page, not with the window.
    internal sealed class BrowserPane : MiniView
    {
        private const int MarksShown = 60; // Bookmarks Lucy can press by name in one look.
        private readonly IMiniHost host;
        private readonly Grid root = new Grid { Background = MiniUi.Back };
        private readonly Grid pages = new Grid();
        private readonly StackPanel strip = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly ScrollViewer stripScroll;
        private readonly DockPanel bar = new DockPanel { Background = MiniUi.Panel };
        private readonly WrapPanel marksBar = new WrapPanel { Height = 34, ClipToBounds = true };
        private readonly Border notice = new Border { Background = MiniUi.Panel, BorderBrush = MiniUi.Mint, BorderThickness = new Thickness(0, 1, 0, 1), Visibility = Visibility.Collapsed };
        private readonly TextBox address;
        private readonly TextBlock prompt = MiniUi.Text(Lang.T("Cerca o scrivi un indirizzo", "Search or type an address"), 13, MiniUi.Muted);
        private readonly Button back, forward, reload, star, more;
        private readonly Popup hints = new Popup { StaysOpen = false, Placement = PlacementMode.Bottom, AllowsTransparency = false };
        private readonly ListBox hintList = new ListBox { Background = MiniUi.Dark, Foreground = MiniUi.White, BorderBrush = MiniUi.Line, MaxHeight = 280 };
        private readonly ScrollViewer start = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly DispatcherTimer rest = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private readonly List<BrowserTab> tabs = new List<BrowserTab>();
        private readonly List<string> downloads = new List<string>();
        private BrowserStore store = new BrowserStore();
        private BrowserTab active;
        private bool typing, disposed, full;
        private WindowState before;
        private WindowStyle style;
        internal string Engine = global::LucyAI.Web.Google;

        internal BrowserPane(IMiniHost host)
        {
            this.host = host;
            Engine = host.SearchEngine;
            for (int i = 0; i < 5; i++) root.RowDefinitions.Add(new RowDefinition { Height = i == 4 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

            var top = new DockPanel { Background = MiniUi.Dark };
            var plus = MiniUi.Button("+", Lang.T("Nuova scheda (Ctrl + T)", "New tab (Ctrl + T)"), delegate { Open("", true); FocusAddress(); });
            DockPanel.SetDock(plus, Dock.Right);
            top.Children.Add(plus);
            top.Children.Add(stripScroll = new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
            stripScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e) { stripScroll.ScrollToHorizontalOffset(stripScroll.HorizontalOffset - e.Delta); e.Handled = true; };
            Place(top, 0);

            back = MiniUi.Button("←", Lang.T("Indietro", "Back"), delegate { if (active.CanBack) active.Core.GoBack(); });
            forward = MiniUi.Button("→", Lang.T("Avanti", "Forward"), delegate { if (active.CanForward) active.Core.GoForward(); });
            reload = MiniUi.Button("⟳", Lang.T("Ricarica", "Reload"), Reload);
            star = MiniUi.Button("☆", Lang.T("Aggiungi ai preferiti (Ctrl + D)", "Add to bookmarks (Ctrl + D)"), delegate { ToggleMark(); });
            more = MiniUi.Button("⋯", Lang.T("Altri comandi", "More commands"), OpenMenu);
            address = MiniUi.Box(Lang.T("Indirizzo o ricerca", "Address or search"), Double.NaN);
            foreach (var button in new[] { back, forward, reload }) bar.Children.Add(button);
            foreach (var button in new[] { more, star }) { DockPanel.SetDock(button, Dock.Right); bar.Children.Add(button); }
            var field = new Grid();
            field.Children.Add(address);
            field.Children.Add(prompt);
            bar.Children.Add(field);
            Place(bar, 1);
            Place(marksBar, 2);
            marksBar.Background = MiniUi.Panel;
            Place(notice, 3);
            Place(pages, 4);
            pages.Children.Add(start);

            hints.PlacementTarget = address;
            hints.Child = hintList;
            address.GotKeyboardFocus += delegate { address.Dispatcher.BeginInvoke(new Action(address.SelectAll)); };
            prompt.IsHitTestVisible = false;
            prompt.Margin = new Thickness(14, 0, 14, 0);
            prompt.TextWrapping = TextWrapping.NoWrap;
            address.TextChanged += delegate { prompt.Visibility = address.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (address.IsKeyboardFocused) { typing = true; Suggest(); } };
            address.LostKeyboardFocus += delegate { if (!hints.IsKeyboardFocusWithin) { typing = false; ShowAddress(); } };
            address.PreviewKeyDown += AddressKey;
            hintList.PreviewMouseLeftButtonUp += delegate { Pick(hintList.SelectedItem as ListBoxItem); };

            // Also the keys pressed inside the page: the engine hands them back when it does not use them.
            root.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler(Shortcut));
            root.Loaded += delegate { WakeActive(); };
            rest.Tick += delegate { RestOthers(); };
            rest.Start();
            tabs.Add(active = NewTab("", ""));
            Refresh();
        }

        private void Place(UIElement item, int row) { Grid.SetRow(item, row); root.Children.Add(item); }

        internal override FrameworkElement Body { get { return root; } }
        internal override string Title { get { return active == null || active.Url.Length == 0 ? "" : active.Label; } }
        internal BrowserTab Active { get { return active; } }
        internal IList<BrowserTab> Tabs { get { return tabs; } }
        internal BrowserStore Store { get { return store; } }

        // --- tabs ----------------------------------------------------------------------------------------------------------

        private BrowserTab NewTab(string url, string name)
        {
            var tab = new BrowserTab(pages, url, name);
            tab.Changed += OnTab;
            tab.Trouble += delegate(BrowserTab t, string text) { if (t == active) Notice(text, null, null); };
            tab.Saved += delegate(string file) {
                if (disposed) return;
                downloads.Add(file);
                host.Say(Lang.T("Ho scaricato «", "Downloaded “") + file + Lang.T("» nella cartella Download.", "” to the Downloads folder."));
            };
            tab.CloseAsked = t => Close(t);
            tab.FullScreen = (t, yes) => { if (t == active) Fill(yes); };
            tab.Popup = async (from, e) => {
                // Pages open windows by themselves mostly for advertising.
                if (!e.IsUserInitiated || !BrowserRules.MayLoad(e.Uri.Length == 0 ? "about:blank" : e.Uri) || tabs.Count >= BrowserRules.MaxTabs)
                {
                    e.Handled = true;
                    if (from != active) return;
                    string blocked = e.Uri;
                    Notice(Lang.T("Ho bloccato una finestra che la pagina voleva aprire.", "I blocked a window the page wanted to open."),
                        BrowserRules.Web(blocked) ? Lang.T("Aprila", "Open it") : null, delegate { Open(blocked, true); });
                    return;
                }
                var wait = e.GetDeferral();
                try
                {
                    // The same window for the page that asked: sign-in windows answer to it.
                    var made = NewTab("", "");
                    tabs.Insert(tabs.IndexOf(from) + 1, made);
                    Select(made, false);
                    await made.Wake(false);
                    if (made.Live) e.NewWindow = made.Core;
                    e.Handled = true;
                }
                catch (Exception ex) { e.Handled = true; Failed(ex); }
                finally { wait.Complete(); }
            };
            return tab;
        }

        private void OnTab(BrowserTab tab)
        {
            if (disposed) return;
            if (!tab.Loading && tab.Url.Length > 0 && tab.Live) store.Visited(tab.Label, tab.Url);
            Refresh();
            if (tab == active)
            {
                if (BrowserRules.Refused(tab.Url)) Google(true);
                else if (BrowserRules.GoogleSignIn(tab.Url)) Google(false);
                else if (googling) HideNotice();
            }
            OnChanged();
        }

        internal BrowserTab Open(string url, bool front)
        {
            if (tabs.Count >= BrowserRules.MaxTabs)
            {
                Notice(Lang.T("Ci sono già " + tabs.Count + " schede: chiudine qualcuna.", "There are already " + tabs.Count + " tabs: close some."), null, null);
                return null;
            }
            var tab = NewTab(url, "");
            tabs.Insert(active == null ? tabs.Count : tabs.IndexOf(active) + 1, tab);
            if (front) Select(tab, true); else { Refresh(); OnChanged(); }
            return tab;
        }

        internal void Select(BrowserTab tab, bool wake)
        {
            if (active != null && active != tab) active.Show(false);
            if (full) Fill(false);
            active = tab;
            typing = false;
            HideNotice();
            tab.Show(true);
            Refresh();
            OnChanged();
            if (wake) WakeActive();
            RestOthers();
        }

        internal void Close(BrowserTab tab)
        {
            int at = tabs.IndexOf(tab);
            if (at < 0) return;
            tabs.RemoveAt(at);
            tab.Dispose();
            if (tabs.Count == 0) tabs.Add(NewTab("", ""));
            if (tab == active) Select(tabs.OrderByDescending(t => t.Used).First(), true); // Back to the one the user came from.
            else { Refresh(); OnChanged(); }
        }

        private async void WakeActive()
        {
            var tab = active;
            if (disposed || tab == null || tab.Live || tab.Url.Length == 0 || !root.IsLoaded) return;
            try { await tab.Wake(); }
            catch (Exception ex) { Failed(ex); }
        }

        // The tabs at the back pause after a while; beyond a few, the oldest give their memory back.
        private async void RestOthers()
        {
            if (disposed) return;
            var live = tabs.Where(t => t != active && t.Live).OrderByDescending(t => t.Used).ToList();
            for (int i = 0; i < live.Count; i++)
            {
                bool aside = i >= BrowserRules.MaxLive - 1;
                if (!aside && DateTime.UtcNow - live[i].Used < TimeSpan.FromMinutes(3)) continue;
                try { await live[i].Rest(aside); }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); }
                if (disposed) return;
            }
        }

        // --- the parts of the window -------------------------------------------------------------------------------------

        private void Refresh()
        {
            if (disposed || active == null) return;
            bool keys = strip.IsKeyboardFocusWithin; // Rebuilding the strip must not drop the keyboard.
            strip.Children.Clear();
            foreach (var item in tabs)
            {
                var tab = item;
                bool here = tab == active;
                var name = MiniUi.Button("", tab.Label, delegate { Select(tab, true); });
                name.Content = new TextBlock { Text = (tab.Loading ? "… " : "") + tab.Label, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
                name.Margin = new Thickness(4, 4, 0, 4);
                if (here) { name.BorderBrush = MiniUi.Mint; name.Background = MiniUi.Panel; }
                AutomationProperties.SetItemStatus(name, here ? Lang.T("aperta", "open") : "");
                name.PreviewMouseDown += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) { Close(tab); e.Handled = true; } };
                var close = MiniUi.Button("×", Lang.T("Chiudi ", "Close ") + tab.Label, delegate { Close(tab); });
                close.MinWidth = 24;
                close.Padding = new Thickness(4, 0, 4, 0);
                close.Margin = new Thickness(0, 4, 2, 4);
                close.BorderThickness = new Thickness(0);
                strip.Children.Add(name);
                strip.Children.Add(close);
                if (here && keys) name.Focus();
                if (here) name.Dispatcher.BeginInvoke(new Action(name.BringIntoView), DispatcherPriority.Background);
            }
            back.IsEnabled = active.CanBack;
            forward.IsEnabled = active.CanForward;
            reload.IsEnabled = star.IsEnabled = active.Url.Length > 0;
            star.Content = store.Marked(active.Url) ? "★" : "☆";
            bool empty = active.Url.Length == 0 && !active.Live;
            if (empty && start.Visibility != Visibility.Visible || start.Content == null) ShowStart();
            start.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            marksBar.Visibility = !empty && store.Marks.Count > 0 && !full ? Visibility.Visible : Visibility.Collapsed;
            ShowAddress();
        }

        private void ShowAddress() { if (!typing && address.Text != active.Url) address.Text = active.Url; }

        private void ShowMarks()
        {
            marksBar.Children.Clear();
            foreach (var mark in store.Marks.Take(30)) marksBar.Children.Add(MarkButton(mark, 26, 120));
            ShowStart();
            Refresh();
        }

        private Button MarkButton(BrowserMark mark, double height, double width)
        {
            var button = MiniUi.Button("", mark.Name, delegate { Navigate(mark.Url); });
            button.ToolTip = mark.Name + "\n" + mark.Url;
            button.Content = new TextBlock { Text = mark.Name, MaxWidth = width, TextTrimming = TextTrimming.CharacterEllipsis };
            button.Height = height;
            button.PreviewMouseDown += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) { Open(mark.Url, false); e.Handled = true; } };
            return button;
        }

        // An empty tab: bookmarks and nothing to load.
        private void ShowStart()
        {
            var body = new StackPanel { Margin = new Thickness(24, 20, 24, 20), MaxWidth = 760 };
            body.Children.Add(MiniUi.Text(Lang.T("Dove andiamo?", "Where shall we go?"), 22));
            body.Children.Add(MiniUi.Text(Lang.T("Scrivi qui sopra un indirizzo o cosa cerchi, oppure dimmelo: «vai su Wikipedia», «cerca voli per Palermo».",
                "Type an address or a search above, or just tell me: “go to Wikipedia”, “search flights to Palermo”."), 13, MiniUi.Muted));
            var tiles = new WrapPanel { Margin = new Thickness(0, 10, 0, 10) };
            foreach (var mark in store.Marks.Take(60)) tiles.Children.Add(MarkButton(mark, 36, 200));
            body.Children.Add(tiles);
            if (store.Marks.Count == 0)
            {
                body.Children.Add(MiniUi.Text(Lang.T("Non hai ancora preferiti. Posso copiare quelli di Chrome, Edge o Brave: solo nomi e indirizzi, non le password.",
                    "You have no bookmarks yet. I can copy the ones from Chrome, Edge or Brave: only names and addresses, no passwords."), 13));
                var import = MiniUi.Button(Lang.T("Copia i preferiti", "Copy the bookmarks"), Lang.T("Copia i preferiti degli altri browser", "Copy the bookmarks of the other browsers"), Import, true);
                import.HorizontalAlignment = HorizontalAlignment.Left;
                body.Children.Add(import);
            }
            start.Content = body;
        }

        private bool googling;

        private void Notice(string text, string button, Action act)
        {
            googling = false;
            var line = new DockPanel();
            var close = MiniUi.Button("×", Lang.T("Chiudi l’avviso", "Close the notice"), HideNotice);
            DockPanel.SetDock(close, Dock.Right);
            line.Children.Add(close);
            if (button != null)
            {
                var go = MiniUi.Button(button, button, delegate { HideNotice(); act(); }, true);
                DockPanel.SetDock(go, Dock.Right);
                line.Children.Add(go);
            }
            line.Children.Add(MiniUi.Text(text, 12.5));
            notice.Child = line;
            notice.Visibility = Visibility.Visible;
        }

        private void HideNotice() { notice.Visibility = Visibility.Collapsed; googling = false; }

        internal bool Noticed { get { return notice.Visibility == Visibility.Visible; } }

        private void Google(bool refused)
        {
            if (googling && !refused) return;
            Notice(refused ? Lang.T("Google non permette l’accesso da qui. Aprilo nel tuo browser, dove sei già collegato.", "Google does not allow signing in here. Open it in your own browser, where you are already signed in.")
                           : Lang.T("Google può rifiutare l’accesso dentro altri programmi. Se succede, usa il tuo browser.", "Google may refuse sign-in inside other programs. If it does, use your own browser."),
                Lang.T("Apri nel mio browser", "Open in my browser"), Outside);
            googling = true;
        }

        private void Failed(Exception e)
        {
            if (disposed) return;
            if (e is WebView2RuntimeNotFoundException) Notice(BrowserRules.Why("noengine") + Lang.T(" Si scarica gratis da Microsoft.", " It is a free download from Microsoft."),
                Lang.T("Scaricalo", "Get it"), delegate { global::LucyAI.Web.Open(BrowserEngine.GetIt); });
            else Notice(Lang.T("La pagina non si è aperta. Riprova tra poco.", "The page did not open. Try again in a moment."), Lang.T("Riprova", "Try again"), WakeActive);
            Refresh();
        }

        // A video on the whole screen.
        private void Fill(bool yes)
        {
            var window = Window.GetWindow(root);
            if (window == null || yes == full) return;
            full = yes;
            for (int i = 0; i < 2; i++) root.Children[i].Visibility = yes ? Visibility.Collapsed : Visibility.Visible;
            if (yes)
            {
                before = window.WindowState;
                style = window.WindowStyle;
                window.WindowState = WindowState.Normal; // A maximized window would leave the taskbar out.
                window.WindowStyle = WindowStyle.None;
                window.WindowState = WindowState.Maximized;
            }
            else { window.WindowStyle = style; window.WindowState = before; }
            Refresh();
        }

        private void OpenMenu()
        {
            var menu = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom };
            Action<string, bool, Action> add = (text, on, act) => {
                var item = new MenuItem { Header = text, IsEnabled = on };
                item.Click += delegate { act(); };
                menu.Items.Add(item);
            };
            add(Lang.T("Nuova scheda", "New tab"), true, delegate { Open("", true); FocusAddress(); });
            add(Lang.T("Download", "Downloads"), active.Live, delegate { active.Core.OpenDefaultDownloadDialog(); });
            add(Lang.T("Stampa…", "Print…"), active.Live, delegate { active.Core.ShowPrintUI(); });
            add(Lang.T("Apri nel mio browser", "Open in my browser"), active.Url.Length > 0, Outside);
            menu.Items.Add(new Separator());
            var all = new MenuItem { Header = Lang.T("Preferiti", "Bookmarks"), IsEnabled = store.Marks.Count > 0 };
            foreach (var item in store.Marks.Take(200))
            {
                var mark = item;
                var entry = new MenuItem { Header = new TextBlock { Text = mark.Name }, ToolTip = mark.Url };
                entry.Click += delegate { Navigate(mark.Url); };
                all.Items.Add(entry);
            }
            menu.Items.Add(all);
            add(Lang.T("Copia i preferiti da Chrome, Edge o Brave", "Copy bookmarks from Chrome, Edge or Brave"), true, Import);
            menu.Items.Add(new Separator());
            add(Lang.T("Cancella i dati di navigazione…", "Clear browsing data…"), true, Clear);
            menu.IsOpen = true;
        }

        private void Outside()
        {
            if (!global::LucyAI.Web.Open(active.Url)) Notice(Lang.T("Non riesco ad aprire il tuo browser.", "I can’t open your browser."), null, null);
        }

        private async void Import()
        {
            int added = 0, files = 0;
            var found = await Task.Run(delegate {
                var all = new List<BrowserMark>();
                foreach (string file in BrowserStore.Sources())
                    try
                    {
                        // The other browser may be open: only read.
                        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            var marks = BrowserStore.Read(reader.ReadToEnd());
                            if (marks != null) { all.AddRange(marks); files++; }
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                return all;
            });
            if (disposed) return;
            added = store.Import(found);
            ShowMarks();
            OnChanged();
            Notice(added > 0 ? Lang.T("Preferiti copiati: ", "Bookmarks copied: ") + added + "." :
                files > 0 ? Lang.T("Non ci sono preferiti nuovi da copiare.", "There are no new bookmarks to copy.") :
                Lang.T("Non ho trovato preferiti di altri browser su questo PC.", "I found no bookmarks of other browsers on this PC."), null, null);
        }

        private void Clear()
        {
            var window = Window.GetWindow(root);
            string question = Lang.T("Cancello cookie, accessi, cronologia e file temporanei del browser di Lucy? Dovrai rifare l’accesso ai siti. I preferiti e i file scaricati restano.",
                "Clear the cookies, sign-ins, history and temporary files of Lucy’s browser? You will have to sign in to sites again. Bookmarks and downloaded files stay.");
            if (window == null || MessageBox.Show(window, question, "Lucy", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Wipe();
        }

        internal async void Wipe()
        {
            try
            {
                await active.Wake(false);
                if (!active.Live) return;
                await active.Core.Profile.ClearBrowsingDataAsync();
                store.Recent.Clear();
                OnChanged();
                if (active.Url.Length > 0) active.Core.Reload(); else active.Sleep();
                Refresh();
                Notice(Lang.T("Dati di navigazione cancellati.", "Browsing data cleared."), null, null);
            }
            catch (Exception e) { Failed(e); }
        }

        // --- the address bar and the keys ----------------------------------------------------------------------------------

        private void FocusAddress() { address.Dispatcher.BeginInvoke(new Action(delegate { address.Focus(); address.SelectAll(); }), DispatcherPriority.Input); }

        private void Suggest()
        {
            hintList.Items.Clear();
            foreach (var mark in store.Suggest(address.Text, 6))
            {
                var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                text.Inlines.Add(mark.Name + "   ");
                text.Inlines.Add(new System.Windows.Documents.Run(mark.Url) { Foreground = MiniUi.Muted });
                var item = new ListBoxItem { Content = text, Tag = mark.Url, Foreground = MiniUi.White, Padding = new Thickness(8, 5, 8, 5), Focusable = false };
                AutomationProperties.SetName(item, mark.Name);
                hintList.Items.Add(item);
            }
            hintList.Width = Math.Max(200, address.ActualWidth);
            hints.IsOpen = hintList.Items.Count > 0;
        }

        private void Pick(ListBoxItem item) { if (item != null) Navigate((string)item.Tag); }

        private void AddressKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                var chosen = hints.IsOpen ? hintList.SelectedItem as ListBoxItem : null;
                if (chosen != null) { Pick(chosen); return; }
                string url = BrowserRules.Address(address.Text, Engine);
                if (url != null) Navigate(url);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                hints.IsOpen = typing = false;
                ShowAddress();
                address.SelectAll();
            }
            else if ((e.Key == Key.Down || e.Key == Key.Up) && hints.IsOpen)
            {
                e.Handled = true;
                int next = hintList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                if (next >= -1 && next < hintList.Items.Count) hintList.SelectedIndex = next;
            }
        }

        private void Shortcut(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, alt = Keyboard.Modifiers == ModifierKeys.Alt;
            bool turn = key == Key.Tab && (ctrl || Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
            if (ctrl && key == Key.T) { Open("", true); FocusAddress(); }
            else if (ctrl && key == Key.W) Close(active);
            else if ((ctrl && key == Key.L) || (alt && key == Key.D)) FocusAddress();
            else if (ctrl && key == Key.D) ToggleMark();
            else if (turn) Select(tabs[(tabs.IndexOf(active) + (ctrl ? 1 : tabs.Count - 1)) % tabs.Count], true);
            else if (((ctrl && key == Key.R) || key == Key.F5) && active.Url.Length > 0) Reload();
            else if (alt && key == Key.Left && active.CanBack) active.Core.GoBack();
            else if (alt && key == Key.Right && active.CanForward) active.Core.GoForward();
            else return;
            e.Handled = true;
        }

        private void Reload() { if (active.Live) active.Core.Reload(); else WakeActive(); }

        internal bool ToggleMark()
        {
            if (active.Url.Length == 0) return false;
            bool now = store.Toggle(active.Label, active.Url);
            ShowMarks();
            OnChanged();
            return now;
        }

        // Where the user's own hand sends the tab in front.
        internal async void Navigate(string url)
        {
            hints.IsOpen = typing = false;
            HideNotice();
            var tab = active;
            try
            {
                var going = tab.Go(url);
                Refresh();
                await going;
                if (tab == active) tab.Focus();
            }
            catch (Exception e) { Failed(e); }
        }

        // --- what Lucy does --------------------------------------------------------------------------------------------------

        private Task<bool> Ask(string question)
        {
            var answer = new TaskCompletionSource<bool>();
            host.Ask(question, yes => answer.TrySetResult(yes));
            return answer.Task;
        }

        private static MiniResult Tell(BrowserResult result) { return result.Ok ? MiniResult.Done(result.Say) : MiniResult.No(result.Say); }

        private static string Arg(Map args, string name) { return (MiniJson.Str(args, name) ?? "").Trim(); }

        internal override async Task<MiniResult> Run(string action, Map args, CancellationToken token)
        {
            try { return await Act(action, args, token); }
            catch (WebView2RuntimeNotFoundException e) { Failed(e); return MiniResult.No(BrowserRules.Why("noengine")); }
            catch (TimeoutException) { return MiniResult.No(BrowserRules.Why("noanswer")); }
            catch (InvalidOperationException) { return MiniResult.No(BrowserRules.Why("noanswer")); } // The tab was closed meanwhile.
            catch (Exception e) when (e is COMException || e is IOException || e is UnauthorizedAccessException) { Failed(e); return MiniResult.No(BrowserRules.Why("noanswer")); }
        }

        private async Task<MiniResult> Act(string action, Map args, CancellationToken token)
        {
            switch (action)
            {
                case "open_browser": return MiniResult.Done(Lang.T("Ecco il mio browser. Dove andiamo?", "Here is my browser. Where shall we go?"));
                case "go_to": return await Reach(Arg(args, "place"), Arg(args, "then"), token);
                case "search_web":
                    string query = Arg(args, "query");
                    if (query.Length == 0) return MiniResult.No(Lang.T("Cosa cerco?", "What shall I search for?"));
                    return await Visit(global::LucyAI.Web.SearchUrl(Engine, query), Lang.T("Ecco i risultati per «", "Here are the results for “") + query + Lang.T("».", "”."), token);
                case "back": case "forward":
                    if (action == "back" ? !active.CanBack : !active.CanForward) return MiniResult.No(BrowserRules.Why("first"));
                    if (action == "back") active.Core.GoBack(); else active.Core.GoForward();
                    await active.Settle(6000, token);
                    return Here();
                case "reload":
                    if (active.Url.Length == 0) return MiniResult.No(BrowserRules.Why("nopage"));
                    if (active.Live) active.Core.Reload(); else await active.Wake();
                    await active.Settle(8000, token);
                    return Here();
                case "new_tab": return Open("", true) == null ? MiniResult.No(Lang.T("Ci sono già troppe schede.", "There are too many tabs already.")) : MiniResult.Done(Lang.T("Nuova scheda.", "New tab."));
                case "close_tab": return await CloseTab(Arg(args, "name"));
                case "switch_tab":
                    var tabFound = FindTab(Arg(args, "name"));
                    if (tabFound == null) return MiniResult.No(Lang.T("Non trovo una scheda con quel nome.", "I can’t find a tab with that name."));
                    Select(tabFound, true);
                    return Here();
                case "scroll": return Tell(await active.Scroll(Arg(args, "direction") != "up"));
                case "add_bookmark":
                    if (active.Url.Length == 0) return MiniResult.No(BrowserRules.Why("nopage"));
                    if (store.Marked(active.Url)) return MiniResult.Done(Lang.T("È già tra i preferiti.", "It is already a bookmark."));
                    return ToggleMark() ? MiniResult.Done(Lang.T("L’ho aggiunta ai preferiti.", "I added it to the bookmarks.")) : MiniResult.No(Lang.T("Non posso aggiungerla ai preferiti.", "I can’t add it to the bookmarks."));
                case MiniApps.Press: return await PressNamed(Arg(args, "id"), token);
                case MiniApps.TypeText: return await TypeNamed(Arg(args, "id"), MiniJson.Str(args, "text") ?? "");
                case "press_enter":
                    var entered = await active.Enter(Ask);
                    if (entered.Ok) await active.Settle(8000, token);
                    return Tell(entered);
                default: return MiniResult.No(Lang.T("Questo il browser non lo sa fare.", "The browser can’t do that."));
            }
        }

        private MiniResult Here()
        {
            return MiniResult.Done(active.Url.Length == 0 ? Lang.T("Ecco.", "Here.") : Lang.T("Siamo su «", "We are on “") + PlanRequest.Line(active.Label, 80) + Lang.T("».", "”."));
        }

        private async Task<MiniResult> Visit(string url, string say, CancellationToken token)
        {
            HideNotice();
            await Load(url);
            await active.Settle(8000, token);
            return say == null ? Here() : MiniResult.Done(say);
        }

        // Lucy never takes away the page the user is on: another address goes in another tab.
        private async Task Load(string url)
        {
            var open = tabs.FirstOrDefault(t => t.Url == url);
            if (open != null) { Select(open, false); await open.Wake(); return; }
            if (active.Url.Length > 0)
            {
                if (tabs.Count < BrowserRules.MaxTabs) { Select(tabs[Insert(url)], false); await active.Wake(); return; }
                throw new InvalidOperationException("tabs");
            }
            var going = active.Go(url);
            Refresh();
            await going;
        }

        private int Insert(string url)
        {
            int at = tabs.IndexOf(active) + 1;
            tabs.Insert(at, NewTab(url, ""));
            return at;
        }

        private BrowserTab FindTab(string name)
        {
            string wanted = Intent.Normalize(name);
            if (wanted.Length == 0) return null;
            int number;
            if (Int32.TryParse(wanted, out number)) return number >= 1 && number <= tabs.Count ? tabs[number - 1] : null;
            return tabs.FirstOrDefault(t => Intent.Normalize(t.Label) == wanted) ??
                tabs.FirstOrDefault(t => (" " + Intent.Normalize(t.Label + " " + global::LucyAI.Web.HostOf(t.Url)) + " ").Contains(" " + wanted + " "));
        }

        private async Task<MiniResult> CloseTab(string name)
        {
            var tab = name.Length == 0 ? active : FindTab(name);
            if (tab == null) return MiniResult.No(Lang.T("Non trovo una scheda con quel nome.", "I can’t find a tab with that name."));
            if (await tab.Written() && !await Ask(Lang.T("In «", "Something is written in “") + PlanRequest.Line(tab.Label, 60) + Lang.T("» c’è qualcosa di scritto che andrebbe perso. La chiudo?", "” and would be lost. Close it?")))
                return MiniResult.No(BrowserRules.Why("asked"));
            Close(tab);
            return MiniResult.Done(Lang.T("Scheda chiusa.", "Tab closed."));
        }

        private const int NoControl = -1;

        private static int Number(string id, int first, int count)
        {
            int n;
            return id.Length > 1 && id[0] == 'e' && Int32.TryParse(id.Substring(1), out n) && n >= first && n < first + count ? n - first : NoControl;
        }

        // Tabs and bookmarks first, as the user sees them, then the page.
        private async Task<List<PlanRequest.Item>> Look(bool far)
        {
            var list = new List<PlanRequest.Item>();
            for (int i = 0; i < tabs.Count; i++)
                if (tabs[i].Url.Length > 0) list.Add(new PlanRequest.Item { Id = "e" + (BrowserRules.FirstTab + i), Role = "tab", Name = PlanRequest.Line(tabs[i].Label, PlanRequest.MaxName) });
            for (int i = 0; i < store.Marks.Count && i < MarksShown; i++)
                list.Add(new PlanRequest.Item { Id = "e" + (BrowserRules.FirstMark + i), Role = "button", Name = store.Marks[i].Name });
            if (!active.Live) return list;
            var view = await active.Look(far);
            if (view != null) list.AddRange(view.Items.Select(i => i.ForPlan()));
            return list;
        }

        internal override async Task<List<PlanRequest.Item>> Controls(CancellationToken token)
        {
            try { return await Look(true); }
            catch (Exception e) when (e is TimeoutException || e is InvalidOperationException) { return new List<PlanRequest.Item>(); }
        }

        // id: one that Controls gave, or the name the user said.
        private async Task<MiniResult> PressNamed(string id, CancellationToken token)
        {
            int tab = Number(id, BrowserRules.FirstTab, tabs.Count), mark = Number(id, BrowserRules.FirstMark, Math.Min(store.Marks.Count, MarksShown));
            if (tab != NoControl) { Select(tabs[tab], true); return Here(); }
            if (mark != NoControl) return await Visit(store.Marks[mark].Url, null, token);
            if (!active.Live) return MiniResult.No(BrowserRules.Why("nopage"));
            string problem = null;
            var item = Known(id) ?? Pick(await active.Look(true), id, i => i.Role != "edit", out problem);
            if (item == null) return MiniResult.No(problem);
            var from = active;
            var result = await from.Press(item, Ask);
            if (result.Ok) await active.Settle(8000, token);
            return Tell(result);
        }

        private async Task<MiniResult> TypeNamed(string id, string text)
        {
            if (!active.Live) return MiniResult.No(BrowserRules.Why("nopage"));
            string problem = null;
            var item = Known(id) ?? Pick(await active.Look(true), id, i => i.Role == "edit" || i.Role == "combobox", out problem);
            return item == null ? MiniResult.No(problem) : Tell(await active.Type(item, text));
        }

        private BrowserItem Known(string id) { return active.Seen == null ? null : active.Seen.Find(id); }

        internal static BrowserItem Pick(BrowserView view, string name, Func<BrowserItem, bool> fits, out string problem)
        {
            problem = Lang.T("Non trovo «", "I can’t find “") + PlanRequest.Line(name, 60) + Lang.T("» in questa pagina.", "” on this page.");
            string wanted = Intent.Normalize(name);
            if (view == null || wanted.Length == 0) return null;
            var all = view.Items.Where(fits).ToList();
            var found = all.Where(i => Intent.Normalize(i.Name) == wanted).ToList();
            if (found.Count == 0) found = all.Where(i => (" " + Intent.Normalize(i.Name) + " ").Contains(" " + wanted + " ")).ToList();
            var names = found.Select(i => i.Name).Distinct().ToList();
            if (found.Count == 0) return null;
            if (names.Count == 1) return found[0];
            problem = Lang.T("Ne vedo più di uno: ", "I see more than one: ") + String.Join(Lang.T(" oppure ", " or "), names.Take(3).ToArray()) + Lang.T(". Quale?", ". Which one?");
            return null;
        }

        // "vai su Claude", then "vai nel progetto Argos": the same steps as in the user's own browser (Reach.cs), without a model.
        private async Task<MiniResult> Reach(string place, string then, CancellationToken token)
        {
            if (place.Length == 0) return MiniResult.No(Lang.T("Dove vado?", "Where shall I go?"));
            string site = place.IndexOf(' ') < 0 ? global::LucyAI.Web.SiteUrl(place) : null;
            string goal = then, first = site == null ? Lang.T("vai su ", "go to ") + place : null;
            if (site != null)
            {
                var went = await Visit(site, null, token);
                if (then.Length == 0) return went;
            }
            else goal = first + (then.Length > 0 ? Lang.T(" e ", " and ") + then : "");
            var history = new List<string>();
            if (site != null) history.Add("opened " + global::LucyAI.Web.HostOf(site));
            else if (active.Url.Length == 0) history.Add("pressed ctrl+t");
            var around = new Around { Browser = true };
            for (int step = 0; step < Mission.MaxSteps; step++)
            {
                token.ThrowIfCancellationRequested();
                var request = new PlanRequest { English = Lang.English, Task = true, Goal = goal, Text = goal, App = "Lucy" };
                request.Items.AddRange(await Look(history.Count > 0 && history[history.Count - 1] == "waited"));
                request.History.AddRange(history);
                around.Title = active.Label;
                var next = global::LucyAI.Reach.Next(request, around);
                if (next.Kind == global::LucyAI.Reach.Kind.Search) return await Visit(global::LucyAI.Web.SearchUrl(Engine, next.Name),
                    Lang.T("Non trovo «", "I can’t find “") + next.Name + Lang.T("» tra i preferiti e le schede, quindi ho aperto la ricerca. Scegli tu il sito giusto.", "” in the bookmarks and tabs, so I opened a search. Choose the right site."), token);
                if (next.Kind == global::LucyAI.Reach.Kind.Compose)
                {
                    var wrote = await Compose(next, token);
                    if (!wrote.Ok) return Tell(wrote);
                    return MiniResult.Done(Lang.T("La mail è scritta. Controllala, metti il destinatario e inviala tu.", "The email is written. Check it, add the recipient and send it yourself."));
                }
                if (next.Kind != global::LucyAI.Reach.Kind.Plan)
                    return MiniResult.No(Lang.T("Siamo su «", "We are on “") + PlanRequest.Line(active.Label, 60) + Lang.T("». Non so ancora come fare il resto: «", "”. I don’t know how to do the rest yet: “") + PlanRequest.Line(next.Goal ?? then, 100) + Lang.T("».", "”."));
                switch (MiniJson.Str(next.Plan, "action"))
                {
                    case "done": return Here();
                    case "wait": history.Add("waited"); await Task.Delay(active.Loading ? 1500 : 900, token); continue;
                    case "keys": Open("", true); history.Add("pressed ctrl+t"); continue;
                    case "invoke":
                        var item = request.Items.First(i => i.Id == MiniJson.Str(next.Plan, "target"));
                        var pressed = await PressNamed(item.Id, token);
                        if (!pressed.Ok) return pressed;
                        history.Add("pressed " + item.Role + " " + item.Name);
                        continue;
                    default: return MiniResult.No(MiniJson.Str(next.Plan, "say") ?? "");
                }
            }
            return MiniResult.No(BrowserRules.Why("noanswer"));
        }

        // Subject and message in the fields of the page. Recipient and sending stay with the user.
        private async Task<BrowserResult> Compose(global::LucyAI.Reach.Step step, CancellationToken token)
        {
            var mail = Requests.Mail(step.Mail);
            if (mail == null || mail.What.Length == 0) return new BrowserResult { Code = "what", Say = Lang.T("La finestra è pronta. Dimmi cosa scrivere nella mail.", "The window is ready. Tell me what to write in the email.") };
            string subject, body;
            Requests.Fallback(mail, out subject, out body);
            string better = await host.Write(Lang.T("Scrivi solo il testo di una breve mail in italiano, con saluto e chiusura, senza oggetto e senza inventare nulla. Deve dire: ",
                "Write only the text of a short email in English, with a greeting and a closing, no subject and nothing invented. It must say: ") + mail.What, token);
            if (!String.IsNullOrWhiteSpace(better)) body = better;
            var seen = await active.Look(true); // The ids stay the same while the page does.
            var where = seen == null ? null : seen.Find(step.Body);
            var title = seen == null || step.Subject == null ? null : seen.Find(step.Subject);
            if (where == null) return BrowserResult.No("gone");
            if (title != null)
            {
                var named = await active.Type(title, subject);
                if (!named.Ok) return named;
            }
            return await active.Type(where, body.Trim());
        }

        // --- what Lucy knows of it --------------------------------------------------------------------------------------------

        internal override string State()
        {
            var text = new StringBuilder();
            if (active.Url.Length == 0) text.AppendLine("Empty tab, no page open.");
            else
            {
                // What follows the "?" may carry private keys.
                text.AppendLine("Page: " + PlanRequest.Line(active.Label, 160));
                text.AppendLine("Address: " + PlanRequest.Line(new Uri(active.Url).GetLeftPart(UriPartial.Path), 200) + (active.Loading ? " (loading)" : ""));
                if (active.Seen != null && active.Seen.Login) text.AppendLine("The page asks the user to sign in.");
            }
            if (tabs.Count > 1) text.AppendLine("Tabs: " + PlanRequest.Line(String.Join(" | ", tabs.Take(10).Select(t => PlanRequest.Line(t.Label, 40)).ToArray()), 400));
            if (downloads.Count > 0) text.AppendLine("Last download: " + PlanRequest.Line(downloads[downloads.Count - 1], 120));
            return text.ToString().Trim();
        }

        internal override async Task<string> Text(int limit, CancellationToken token)
        {
            try { return await active.Read(limit); }
            catch (Exception e) when (e is TimeoutException || e is InvalidOperationException) { return ""; }
        }

        internal override Map Save()
        {
            store.Tabs.Clear();
            var kept = tabs.Where(t => BrowserRules.Web(t.Url)).ToList();
            store.Tabs.AddRange(kept.Select(t => new BrowserMark { Name = t.Label, Url = t.Url }));
            store.Active = Math.Max(0, kept.IndexOf(active));
            return store.ToMap();
        }

        internal override void Load(Map saved)
        {
            store = new BrowserStore(saved);
            foreach (var tab in tabs) tab.Dispose();
            tabs.Clear();
            foreach (var mark in store.Tabs) tabs.Add(NewTab(mark.Url, mark.Name));
            if (tabs.Count == 0) tabs.Add(NewTab("", ""));
            active = null;
            ShowNew(tabs[Math.Min(store.Active, tabs.Count - 1)]);
        }

        private void ShowNew(BrowserTab tab)
        {
            active = tab;
            ShowMarks();
            Select(tab, true);
        }

        internal override void Sample()
        {
            Load(MiniJson.Map("bookmarks", new List<object> {
                MiniJson.Map("name", "Gmail", "url", "https://mail.google.com/"), MiniJson.Map("name", "Claude", "url", "https://claude.ai/"),
                MiniJson.Map("name", "Wikipedia", "url", "https://it.wikipedia.org/"), MiniJson.Map("name", "Meteo", "url", "https://www.meteoam.it/") }));
        }

        public override void Dispose()
        {
            if (disposed) return;
            disposed = true;
            rest.Stop();
            hints.IsOpen = false;
            foreach (var tab in tabs) tab.Dispose();
        }
    }
}
