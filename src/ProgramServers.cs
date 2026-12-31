using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.8: Lucy uses the tools of the MCP servers the user added. Only the user's own words start a call: never a model's
    // plan, a server's answer, another assistant or a scheduled task.
    internal sealed partial class Program
    {
        private sealed class ServerAsk
        {
            internal McpServer Server;
            internal McpTool Tool;
            internal Map Args;
            internal string Request;
            internal DateTime End;
        }

        private const int ServerAnswerSeconds = 90;
        private readonly McpHub hub = new McpHub();
        private List<McpServer> mcpServers;
        private bool mcpReadable;
        private CancellationTokenSource serverRequest;
        private ServerAsk serverAsk;
        private bool choosing; // Still picking a tool: new words replace the old request. A call already sent is left alone.
        private Forms.MenuItem serversItem;
        private ServersWindow serversWindow;
        private DispatcherTimer serversIdle;

        private List<McpServer> Servers
        {
            get { return mcpServers ?? (mcpServers = McpStore.Load(McpStore.FilePath, McpStore.Protector, out mcpReadable)); }
        }

        private bool SaveServers()
        {
            if (!mcpReadable) return false;
            return McpStore.Save(Servers, McpStore.FilePath, McpStore.Protector);
        }

        private Forms.MenuItem ServersItem()
        {
            return serversItem = new Forms.MenuItem("", delegate { OpenServers(); });
        }

        private void OpenServers()
        {
            if (disposed) return;
            if (serversWindow == null)
            {
                var list = Servers;
                if (!mcpReadable && Forms.MessageBox.Show(Lang.T("Non riesco a leggere l’elenco dei server salvato. Vuoi ricominciare con un elenco vuoto?", "I can’t read the saved server list. Start again with an empty list?"),
                    "LucyAI · MCP", Forms.MessageBoxButtons.YesNo, Forms.MessageBoxIcon.Question, Forms.MessageBoxDefaultButton.Button2) != Forms.DialogResult.Yes) return;
                mcpReadable = true;
                serversWindow = new ServersWindow(list, hub, SaveServers, delegate { DropServerQuestion(); CancelServers(); });
                serversWindow.Closed += delegate { serversWindow = null; };
                serversWindow.Show();
            }
            serversWindow.Activate();
        }

        private void DropServerQuestion() { serverAsk = null; }

        private void CancelServers()
        {
            var old = serverRequest;
            if (old == null) return;
            serverRequest = null;
            choosing = false;
            old.Cancel();
            if (!disposed) chat.Thinking(false);
        }

        private List<McpChoice.Offer> Offers(McpServer only)
        {
            return Servers.Where(s => s.Enabled && (only == null || s == only)).SelectMany(s => s.Usable.Select(t => new McpChoice.Offer { Server = s, Tool = t })).ToList();
        }

        // Speech and typed commands enter here before anything else. True when the words were for a server.
        private bool TryServers(string text, bool written)
        {
            if (disposed || session.Paused) return false;
            if (choosing) CancelServers();
            if (serverAsk != null)
            {
                var ask = serverAsk;
                string kind = Intent.Parse(text).Kind;
                serverAsk = null; // Any other words mean the question no longer stands.
                if (DateTime.Now <= ask.End && (kind == "yes" || kind == "no"))
                {
                    typed = written;
                    if (kind == "yes" && mode == Mode.Act) CallServer(ask);
                    else { FileLog("mcp", ask.Server.Name + " " + ask.Tool.Name, "declined", null); FileSay(Lang.T("Va bene, non lo faccio.", "Okay, I won’t."), null, null, true); }
                    return true;
                }
            }
            var named = McpRoute.Find(text, Servers.Where(s => s.Enabled));
            if (named == null) return false;
            typed = written;
            voice.Stop();
            if (!written) OpenChat();
            var offers = Offers(named.Server);
            string name = named.Server.Name;
            if (mode == Mode.Observe)
                FileSay(Lang.T("In modalità Osserva non uso server esterni. Passa ad Agisci e richiedimelo.", "In Observe mode I don’t use external servers. Switch to Act and ask again."), null, null, true);
            else if (Facts.Secret(named.Request))
                FileSay(Lang.T("La richiesta sembra contenere una password o un codice. Non la invio a " + name + ".", "The request seems to contain a password or code. I won’t send it to " + name + "."), null, null, true);
            else if (offers.Count == 0)
                FileSay(Lang.T(name + " non ha strumenti utilizzabili. Apri MCP → Server collegati dal menu di Lucy e prova la connessione.", name + " has no usable tools. Open MCP → Connected servers from Lucy’s menu and test the connection."), null, null, true);
            else if (named.Request.Length == 0) FileSay(ToolList(named.Server, offers), null, null, true);
            else Choose(named.Request, offers, named.Server, null);
            return true;
        }

        private string ServersHelp()
        {
            var names = Servers.Where(s => s.Enabled && s.Usable.Any()).Select(s => s.Name).Take(5).ToArray();
            return names.Length == 0 ? "" : Lang.T(" Sono collegata a ", " I’m connected to ") + String.Join(", ", names) +
                Lang.T(": prova «chiedi a " + names[0] + "…».", ": try “ask " + names[0] + "…”.");
        }

        private static string ToolList(McpServer server, List<McpChoice.Offer> offers)
        {
            var lines = offers.Take(12).Select(o => "• " + o.Tool.Name + (o.Tool.Description.Length > 0 ? ": " + McpTool.Clean(o.Tool.Description, 90) : ""));
            return Lang.T("Con " + server.Name + " posso usare:\n", "With " + server.Name + " I can use:\n") + String.Join("\n", lines) +
                (offers.Count > 12 ? Lang.T("\n…e altri " + (offers.Count - 12) + ".", "\n…and " + (offers.Count - 12) + " more.") : "") +
                Lang.T("\nDimmi cosa ti serve, oppure il nome dello strumento.", "\nTell me what you need, or the name of the tool.");
        }

        // Words that fit no command of Lucy's: maybe one of the tools answers them. otherwise runs when none does.
        private bool TryTools(string heard, Action otherwise)
        {
            if (mode == Mode.Observe || mcpAfter != null || whyScheduled || !NativeDecision.Configured || Facts.Secret(heard) || heard.Length > 300) return false;
            var offers = Offers(null);
            if (offers.Count == 0) return false;
            Choose(heard, offers, null, otherwise);
            return true;
        }

        // Picks the tool and reads its values off the desktop thread, then shows, asks or calls.
        private void Choose(string request, List<McpChoice.Offer> offers, McpServer named, Action otherwise)
        {
            CancelServers();
            choosing = true;
            var cancel = serverRequest = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            var token = cancel.Token;
            chat.Thinking(true);
            chat.ThinkingFor(100);
            bool judge = NativeDecision.Configured && (offers.Count > 1 || named == null) && StartModel();
            var decision = judge ? NativeDecision.Load() : null;
            Func<NativeBrain.Server> words = delegate {
                var server = NativeBrain.Load();
                if (server != null) dispatcher.Invoke(new Action(delegate { if (!token.IsCancellationRequested) StartWords(); }));
                return server;
            };
            Task.Run(delegate {
                McpChoice.Offer pick = null;
                Map values = null;
                string problem = null;
                try
                {
                    pick = McpChoice.Pick(request, offers, named != null, decision == null ? (DecisionPlan.Judge)null : (state, question, options) => {
                        string error;
                        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            limit.CancelAfter(TimeSpan.FromSeconds(NativeDecision.Budget));
                            return NativeDecision.Ask(decision, state, question, options, limit.Token, out error);
                        }
                    });
                    if (pick != null) values = Values(request, pick, words, token, out problem);
                }
                catch (Exception) { problem = problem ?? Lang.T("Non sono riuscita a preparare la richiesta.", "I could not prepare the request."); }
                dispatcher.BeginInvoke(new Action(delegate {
                    using (cancel)
                    {
                        if (disposed || cancel != serverRequest) return;
                        serverRequest = null;
                        choosing = false;
                        chat.Thinking(false);
                        if (pick == null && otherwise != null) { otherwise(); return; }
                        if (pick == null)
                            FileSay(Lang.T("Non ho capito quale strumento usare. ", "I’m not sure which tool to use. ") + ToolList(named, offers), Lang.T("Non ho capito quale strumento usare. Li trovi in chat.", "I’m not sure which tool to use. They are in the chat."), null, true);
                        else if (values == null) FileSay(problem, null, null, true);
                        else Offer(request, pick, values, named != null);
                    }
                }));
            });
        }

        // The tool's values: straight from the words when that is enough, otherwise read by the language model and checked.
        private static Map Values(string request, McpChoice.Offer pick, Func<NativeBrain.Server> words, CancellationToken token, out string problem)
        {
            problem = null;
            var args = new McpArgs(pick.Tool.Schema);
            string tool = pick.Server.Name + " · " + pick.Tool.Name;
            if (!args.Supported)
            {
                problem = Lang.T("Lo strumento " + tool + " chiede dati troppo complessi perché io li compili in modo sicuro.", "The tool " + tool + " needs data too complex for me to fill in safely.");
                return null;
            }
            List<string> missing;
            var direct = args.Direct(request);
            if (direct != null) return args.Check(direct, out missing);
            string needs = String.Join(", ", args.Fields.Where(f => f.Required).Select(f => f.Name));
            var server = words();
            string content = server == null ? null : NativeBrain.Say(McpWords.Fill(request, pick.Tool, args, DateTime.Now), 300, args.Schema(), server, token);
            if (content == null)
            {
                problem = server == null ? Lang.T("Per usare " + tool + " devo ricavare dalla frase: " + needs + ". Mi serve il modello per i testi, che trovi in Impostazioni · Modelli.",
                                                  "To use " + tool + " I have to read from your words: " + needs + ". That needs the writing model, under Settings · Models.")
                                         : Lang.T("Il modello locale non ha risposto in tempo. Riprova.", "The local model did not answer in time. Try again.");
                return null;
            }
            var values = args.Check(MiniJson.Parse(content) as Map, out missing);
            if (values == null)
                problem = missing.Count > 0 ? Lang.T("Per usare " + tool + " mi manca: " + String.Join(", ", missing) + ". Ripeti la richiesta aggiungendolo.", "To use " + tool + " I still need: " + String.Join(", ", missing) + ". Ask again with it.")
                                            : Lang.T("Non sono sicura dei dati per " + tool + ". Ripeti la richiesta in modo più preciso.", "I’m not sure about the data for " + tool + ". Please ask more precisely.");
            return values;
        }

        private void Offer(string request, McpChoice.Offer pick, Map values, bool named)
        {
            string what = pick.Server.Name + " · " + pick.Tool.Name + (values.Count == 0 ? "" : "\n" + McpArgs.Show(values));
            if (mode != Mode.Act)
            {
                FileSay(Lang.T("Userei ", "I would use ") + what + Lang.T("\nPer farlo passa ad Agisci e ripeti la richiesta.", "\nTo do it, switch to Act and ask again."), null, null, true);
                return;
            }
            var ask = new ServerAsk { Server = pick.Server, Tool = pick.Tool, Args = values, Request = request, End = DateTime.Now.AddSeconds(ServerAnswerSeconds) };
            bool sensitive = Memory.Private(app, session.Window == IntPtr.Zero ? "" : Desktop.Title(session.Window), Settings.AppList(settings.PrivateApps));
            if (named && !sensitive && pick.Server.Rule(pick.Tool) == McpServer.Allow && McpArgs.Grounded(values, request)) { CallServer(ask); return; }
            DropPending();
            DropFileQuestion();
            serverAsk = ask;
            FileSay(Lang.T("Vuoi che usi ", "Shall I use ") + what + "\n" +
                (pick.Tool.ReadOnly ? Lang.T("Il server dichiara che legge soltanto.", "The server says it only reads.") : Lang.T("Può modificare o inviare dati.", "It may change or send data.")) +
                Lang.T(" Rispondi «sì» o «no».", " Answer “yes” or “no”."),
                Lang.T("Vuoi che usi " + pick.Server.Name + "? I dati sono in chat. Rispondi sì o no.", "Shall I use " + pick.Server.Name + "? The data is in the chat. Answer yes or no."), null, true);
        }

        private void CallServer(ServerAsk ask)
        {
            // The window may have changed the permission while the question was open.
            if (!Servers.Contains(ask.Server) || !ask.Server.Enabled || ask.Server.Rule(ask.Tool) == McpServer.Off) return;
            CancelServers();
            var cancel = serverRequest = new CancellationTokenSource(TimeSpan.FromSeconds(240));
            var token = cancel.Token;
            chat.Thinking(true);
            chat.ThinkingFor(180);
            string label = ask.Server.Name + " " + ask.Tool.Name;
            FileLog("mcp", label, "started", null);
            Task.Run(delegate {
                McpResult result = null;
                Exception failure = null;
                List<McpTool> renewed = null;
                try { result = hub.Call(ask.Server, ask.Tool, ask.Args, token); }
                catch (Exception e)
                {
                    failure = e;
                    var known = e as McpException;
                    if (known != null && (known.Kind == "changed" || known.Kind == "missing")) try { renewed = hub.List(ask.Server, token); } catch (Exception) { }
                }
                dispatcher.BeginInvoke(new Action(delegate {
                    if (disposed) { cancel.Dispose(); return; }
                    bool current = cancel == serverRequest;
                    FileLog("mcp", label, failure != null ? (failure is McpException ? ((McpException)failure).Kind : current ? "failed" : "stopped") : result.Failed ? "error" : "answered", null);
                    ServersRest();
                    if (renewed != null) { ask.Server.Tools = renewed; SaveServers(); if (serversWindow != null) serversWindow.Refresh(); }
                    if (!current) { cancel.Dispose(); return; }
                    if (failure != null)
                    {
                        serverRequest = null;
                        string text = cancel.IsCancellationRequested ? Lang.T(ask.Server.Name + " non ha risposto in tempo.", ask.Server.Name + " did not answer in time.") : McpSay.Problem(ask.Server, failure);
                        if (!ask.Tool.ReadOnly && McpSay.Unsure(failure)) text += Lang.T(" Non so se l’operazione sia stata fatta: controlla prima di riprovare.", " I don’t know whether it went through: check before you try again.");
                        cancel.Dispose();
                        FileSay(text, null, null, true);
                        return;
                    }
                    Answer(ask, result, cancel);
                }));
            });
        }

        // The answer is shown as text. The language model may sum it up, but nothing in it can start an action.
        private void Answer(ServerAsk ask, McpResult result, CancellationTokenSource cancel)
        {
            string text = result.Text.Length == 0 ? Lang.T("(risposta vuota)", "(empty answer)") : result.Text;
            string name = ask.Server.Name, shown = (result.Failed ? Lang.T(name + " segnala un errore:\n", name + " reports an error:\n") : Lang.T("Da " + name + ":\n", "From " + name + ":\n")) + McpSay.Clip(text, 1500);
            if (result.Failed || text.Length <= 240 || !NativeBrain.Configured)
            {
                serverRequest = null;
                cancel.Dispose();
                FileSay(shown, text.Length <= 240 && text[0] != '{' ? null : Lang.T("La risposta di " + name + " è in chat.", "The answer from " + name + " is in the chat."), null, true);
                return;
            }
            StartWords();
            bool english = Lang.English;
            var token = cancel.Token;
            Task.Run(delegate {
                string sum = null;
                try { var server = NativeBrain.Load(); sum = server == null ? null : NativeBrain.Say(McpWords.Sum(ask.Request, text, english, server.Model), 160, null, server, token); }
                catch (Exception) { }
                dispatcher.BeginInvoke(new Action(delegate {
                    using (cancel)
                    {
                        if (disposed) return;
                        bool current = cancel == serverRequest;
                        if (current) serverRequest = null;
                        sum = McpTool.Clean(sum, 400);
                        chat.Add(false, shown);
                        if (!current) return;
                        FileSay(sum.Length > 0 ? Lang.T("In breve: ", "In short: ") + sum : Lang.T("La risposta di " + name + " è in chat.", "The answer from " + name + " is in the chat."), null, null, true);
                    }
                }));
            });
        }

        // Connections, and the programs behind them, close after a quiet spell.
        private void ServersRest()
        {
            if (serversIdle == null)
            {
                serversIdle = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
                serversIdle.Tick += delegate {
                    if (serverRequest != null) return;
                    serversIdle.Stop();
                    hub.StopAll();
                };
            }
            serversIdle.Stop();
            serversIdle.Start();
        }

        private void StopServers()
        {
            DropServerQuestion();
            CancelServers();
            if (serversIdle != null) serversIdle.Stop();
            if (serversWindow != null) serversWindow.Close();
            hub.Dispose();
        }
    }
}
