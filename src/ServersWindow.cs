using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LucyAI
{
    // 1.8: the MCP servers Lucy may use, what each tool may do and whether the connection works.
    internal sealed class ServersWindow : Window
    {
        private readonly List<McpServer> servers;
        private readonly McpHub hub;
        private readonly Func<bool> save;
        private readonly Action changed; // Drops a waiting question or request before something changes.
        private readonly StackPanel list = new StackPanel();
        private readonly TextBox box;
        private readonly TextBlock note;
        private readonly Dictionary<McpServer, string> said = new Dictionary<McpServer, string>();
        private readonly HashSet<McpServer> opened = new HashSet<McpServer>();
        private readonly Dictionary<McpServer, CancellationTokenSource> testing = new Dictionary<McpServer, CancellationTokenSource>();
        private bool closing;

        internal ServersWindow(List<McpServer> servers, McpHub hub, Func<bool> save, Action changed)
        {
            this.servers = servers;
            this.hub = hub;
            this.save = save;
            this.changed = changed;
            Title = Lang.T("LucyAI · Server collegati", "LucyAI · Connected servers");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(620, SystemParameters.WorkArea.Width);
            Height = Math.Min(720, SystemParameters.WorkArea.Height);
            Background = new SolidColorBrush(Color.FromRgb(19, 23, 45));
            FontFamily = new FontFamily("Segoe UI");
            var body = new StackPanel { Margin = new Thickness(24) };
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            body.Children.Add(ModelsWindow.Label(Lang.T("Server MCP collegati", "Connected MCP servers"), 23, ModelsWindow.White));
            body.Children.Add(ModelsWindow.Label(Lang.T("Lucy usa questi strumenti solo quando glielo chiedi, in modalità Agisci. Prova «chiedi a Meteo se piove a Roma».",
                "Lucy uses these tools only when you ask, in Act mode. Try “ask Weather if it rains in Rome”."), 13, ModelsWindow.Muted));
            body.Children.Add(list);
            var add = ModelsWindow.Card(body);
            add.Children.Add(ModelsWindow.Label(Lang.T("Aggiungi un server", "Add a server"), 16, ModelsWindow.Mint));
            add.Children.Add(ModelsWindow.Label(Lang.T("Incolla l’indirizzo https, il comando (per esempio npx -y nome-del-server) o la configurazione «mcpServers» dalla pagina del server.",
                "Paste the https address, the command (such as npx -y server-name) or the “mcpServers” configuration from the server’s page."), 13, ModelsWindow.White));
            add.Children.Add(box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinLines = 2, MaxLines = 10, MaxLength = McpConfig.MaxText,
                FontFamily = new FontFamily("Consolas"), FontSize = 12.5, Padding = new Thickness(8), Margin = new Thickness(0, 6, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            System.Windows.Automation.AutomationProperties.SetName(box, Lang.T("Configurazione del server", "Server configuration"));
            add.Children.Add(note = ModelsWindow.Label("", 13, ModelsWindow.White));
            add.Children.Add(ModelsWindow.ButtonFor(Lang.T("Aggiungi", "Add"), Add));
            body.Children.Add(ModelsWindow.Label(Lang.T("Aggiungi solo server di cui ti fidi. Le chiavi restano cifrate su questo PC e non passano ai modelli.",
                "Add only servers you trust. Keys stay encrypted on this PC and are never given to the models."), 12, ModelsWindow.Muted));
            Closed += delegate { closing = true; foreach (var test in testing.Values.ToArray()) test.Cancel(); };
            Refresh();
        }

        private void Add()
        {
            string error;
            var found = McpConfig.Parse(box.Text, out error);
            if (found != null)
            {
                var twin = found.FirstOrDefault(f => servers.Any(s => McpConfig.Same(s.Name, f.Name)));
                if (twin != null) error = Lang.T("Hai già un server «" + twin.Name + "». Rimuovilo prima di aggiungerlo di nuovo.", "You already have a server called “" + twin.Name + "”. Remove it before adding it again.");
                else if (found.Count + servers.Count > McpConfig.MaxServers) error = Lang.T("Puoi collegare al massimo " + McpConfig.MaxServers + " server.", "You can connect up to " + McpConfig.MaxServers + " servers.");
            }
            if (error != null) { note.Text = error; return; }
            string what = String.Join("\n\n", found.Select(s => s.Name + "\n" + McpSay.Clip(s.Describe(), 700)));
            bool local = found.Any(s => s.Local);
            string warning = local ? Lang.T("Il comando esegue un programma su questo PC con i tuoi permessi. Continua solo se conosci chi lo pubblica.", "The command runs a program on this PC with your permissions. Continue only if you know who publishes it.")
                                   : Lang.T("Lucy invierà a questo indirizzo le richieste che le fai per il server.", "Lucy will send this address the requests you make for the server.");
            if (MessageBox.Show(this, Lang.T("Vuoi collegare Lucy a:\n\n", "Connect Lucy to:\n\n") + what + "\n\n" + warning, "LucyAI · MCP", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            foreach (var server in found) { server.Enabled = true; servers.Add(server); }
            box.Clear();
            note.Text = Keep() ? "" : Unsaved;
            Refresh();
            foreach (var server in found) Test(server);
        }

        private static string Unsaved { get { return Lang.T("Non riesco a salvare l’elenco: varrà fino alla chiusura di Lucy.", "I can’t save the list: it lasts until Lucy closes."); } }

        private bool Keep()
        {
            bool ok = save();
            if (!ok) note.Text = Unsaved;
            return ok;
        }

        internal void Refresh()
        {
            if (closing) return;
            list.Children.Clear();
            foreach (var item in servers)
            {
                var server = item;
                var card = ModelsWindow.Card(list);
                var on = new CheckBox { Content = server.Name, IsChecked = server.Enabled, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = ModelsWindow.Mint,
                    VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 3) };
                on.Click += delegate {
                    changed();
                    server.Enabled = on.IsChecked == true;
                    if (!server.Enabled) Halt(server);
                    Keep();
                    Refresh();
                };
                card.Children.Add(on);
                card.Children.Add(ModelsWindow.Label(McpSay.Clip(server.Describe(), 300), 12, ModelsWindow.Muted));
                string state;
                card.Children.Add(ModelsWindow.Label(testing.ContainsKey(server) ? Lang.T("Mi collego…", "Connecting…") : said.TryGetValue(server, out state) ? state :
                    server.Tools.Count == 0 ? Lang.T("Connessione da provare.", "Connection not tested.") : Lang.T("Strumenti: ", "Tools: ") + server.Tools.Count + ".", 13, ModelsWindow.White));
                if (server.Tools.Count > 0) card.Children.Add(Tools(server));
                var buttons = new WrapPanel();
                var test = ModelsWindow.ButtonFor(Lang.T("Prova connessione", "Test connection"), () => Test(server));
                test.IsEnabled = server.Enabled && !testing.ContainsKey(server);
                test.Margin = new Thickness(0, 10, 10, 0);
                buttons.Children.Add(test);
                var remove = ModelsWindow.ButtonFor(Lang.T("Rimuovi", "Remove"), () => Remove(server));
                remove.Background = ModelsWindow.Muted;
                buttons.Children.Add(remove);
                card.Children.Add(buttons);
            }
        }

        private Expander Tools(McpServer server)
        {
            var rows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var item in server.Tools)
            {
                var tool = item;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
                var choice = new ComboBox { Width = 150, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 2, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(choice, Lang.T("Permesso per ", "Permission for ") + tool.Name);
                var rules = tool.ReadOnly ? new[] { McpServer.Ask, McpServer.Allow, McpServer.Off } : new[] { McpServer.Ask, McpServer.Off };
                foreach (string rule in rules)
                    choice.Items.Add(rule == McpServer.Ask ? Lang.T("Chiedi ogni volta", "Ask every time") : rule == McpServer.Off ? Lang.T("Mai", "Never") : Lang.T("Senza chiedere", "Without asking"));
                choice.SelectedIndex = Array.IndexOf(rules, server.Rule(tool));
                choice.SelectionChanged += delegate { changed(); server.SetRule(tool, rules[choice.SelectedIndex]); Keep(); };
                DockPanel.SetDock(choice, Dock.Right);
                row.Children.Add(choice);
                var words = new StackPanel();
                words.Children.Add(ModelsWindow.Label(tool.Name + (tool.ReadOnly ? Lang.T("  ·  sola lettura", "  ·  read-only") : ""), 13, ModelsWindow.White));
                if (tool.Description.Length > 0) words.Children.Add(ModelsWindow.Label(McpTool.Clean(tool.Description, 160), 12, ModelsWindow.Muted));
                row.Children.Add(words);
                rows.Children.Add(row);
            }
            var expander = new Expander { Header = Lang.T("Permessi degli strumenti", "Tool permissions"), Foreground = ModelsWindow.White, Content = rows, IsExpanded = opened.Contains(server), Margin = new Thickness(0, 6, 0, 0) };
            expander.Expanded += delegate { opened.Add(server); };
            expander.Collapsed += delegate { opened.Remove(server); };
            return expander;
        }

        internal void Expand(McpServer server) { opened.Add(server); Refresh(); }

        private void Halt(McpServer server)
        {
            CancellationTokenSource test;
            if (testing.TryGetValue(server, out test)) test.Cancel();
            hub.Stop(server);
        }

        private void Remove(McpServer server)
        {
            if (MessageBox.Show(this, Lang.T("Rimuovere «" + server.Name + "» con le sue chiavi e i suoi permessi?", "Remove “" + server.Name + "” with its keys and permissions?"), "LucyAI · MCP",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            changed();
            Halt(server);
            servers.Remove(server);
            Keep();
            Refresh();
        }

        // Only asks for the list of tools: nothing is run.
        private async void Test(McpServer server)
        {
            if (closing || testing.ContainsKey(server)) return;
            changed();
            var cancel = testing[server] = new CancellationTokenSource(TimeSpan.FromSeconds(150));
            Refresh();
            string text;
            try
            {
                var tools = await Task.Run(() => hub.List(server, cancel.Token));
                server.Tools = tools;
                text = tools.Count == 0 ? Lang.T("Collegato, ma non offre strumenti.", "Connected, but it offers no tools.") : Lang.T("Collegato. Strumenti: ", "Connected. Tools: ") + tools.Count + ".";
                if (!closing && servers.Contains(server)) { opened.Add(server); Keep(); }
            }
            catch (OperationCanceledException) { text = Lang.T("Prova interrotta.", "Test stopped."); }
            catch (Exception e) { text = McpSay.Problem(server, e); }
            testing.Remove(server);
            cancel.Dispose();
            hub.Stop(server); // The next request opens it again: no program stays running after a test.
            said[server] = text;
            Refresh();
        }
    }
}
