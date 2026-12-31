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
    // 1.12: Lucy's own programs. She calls their actions directly, without looking at the screen or clicking.
    internal sealed partial class Program : IMiniHost
    {
        private sealed class AppAsk { internal Action<bool> Answer; internal DateTime End; }

        // One thing at a time: the action running, then the ones asked for by the programs themselves.
        private sealed class AppCall
        {
            internal MiniProgram Program;
            internal MiniAction Action;
            internal MiniCommand Command;
            internal string Request = "", Folder;
            internal bool Exact, Quiet;
        }

        private const int AppAnswerSeconds = 60, AppText = 6000, AppRecent = 10, AppShared = 20;
        private readonly Dictionary<string, MiniWindow> appWindows = new Dictionary<string, MiniWindow>();
        private readonly List<string> appOrder = new List<string>(); // Open programs, the last used first.
        private string appFront;                  // The program the user is in: no window of another app came after it.
        private AppAsk appAsk;
        private DispatcherTimer appAskTimer;
        private CancellationTokenSource appRun, appPick;
        private string appRunning = "";          // The program whose action is running.
        private readonly Queue<AppCall> appNext = new Queue<AppCall>();
        private string appFolder;                 // Of the file one program is asking another to open.
        private Forms.MenuItem appsItem;

        // --- menu and windows ---------------------------------------------------------------------

        private Forms.MenuItem AppsMenu() { return appsItem = new Forms.MenuItem(""); }

        private void LocalizeApps()
        {
            appsItem.Text = Lang.T("Programmi di Lucy", "Lucy’s programs");
            appsItem.Visible = MiniApps.Ready.Any();
            appsItem.MenuItems.Clear();
            foreach (var each in MiniApps.Ready)
            {
                var program = each;
                var saved = program.Documents ? MiniStore.List(program.Id).Take(AppRecent).ToList() : new List<MiniDocument>();
                if (saved.Count == 0) { appsItem.MenuItems.Add(new Forms.MenuItem(program.Name, delegate { OpenApp(program, false); })); continue; }
                var list = new Forms.MenuItem(program.Name, new[] { new Forms.MenuItem(Lang.T("Nuovo", "New"), delegate { OpenApp(program, true); }), new Forms.MenuItem("-") });
                foreach (var document in saved)
                {
                    string id = document.Id;
                    list.MenuItems.Add(new Forms.MenuItem(DocumentName(document).Replace("&", "&&"), delegate { Reopen(program, id); }));
                }
                appsItem.MenuItems.Add(list);
            }
        }

        private static string DocumentName(MiniDocument document)
        {
            return document.Name.Length > 0 ? document.Name : Lang.T("Senza nome, ", "Untitled, ") + document.Saved.ToLocalTime().ToString("dd/MM HH:mm");
        }

        private MiniWindow AppWindow(MiniProgram program)
        {
            MiniApps.Desk();
            MiniWindow window;
            if (appWindows.TryGetValue(program.Id, out window)) return window;
            window = new MiniWindow(program, this);
            window.SaveFailed += delegate { Say(Lang.T("Non riesco a salvare «" + program.Name + "». Il contenuto resta aperto: controlla lo spazio sul disco.", "I can’t save “" + program.Name + "”. It stays open: check the disk space.")); };
            window.Activated += delegate { Use(program.Id); };
            window.Closed += delegate {
                if (appRunning == program.Id && appRun != null) appRun.Cancel();
                appWindows.Remove(program.Id);
                appOrder.Remove(program.Id);
                if (appFront == program.Id) appFront = null;
            };
            appWindows[program.Id] = window;
            var lucy = chat.IsVisible ? System.Drawing.Rectangle.Union(perch.Body, chat.Bounds) : perch.Body;
            window.Beside(lucy);
            window.Show();
            Use(program.Id);
            return window;
        }

        private void Use(string id)
        {
            appFront = id;
            appOrder.Remove(id);
            appOrder.Insert(0, id);
        }

        // Called by Sync: another app came to the front.
        private void LeaveApps()
        {
            if (appFront != null) { appLeft = appFront; appLeftAt = DateTime.UtcNow; }
            appFront = null;
        }

        internal MiniView AppView(string id) { MiniWindow window; return appWindows.TryGetValue(id, out window) ? window.View : null; } // For the tests.

        private string appLeft;
        private DateTime appLeftAt;
        private static readonly TimeSpan BesideFor = TimeSpan.FromMinutes(10);

        // The program the user was in until a moment ago, when its window is still there to see.
        private string Beside()
        {
            MiniWindow window;
            return appLeft != null && DateTime.UtcNow - appLeftAt < BesideFor && appWindows.TryGetValue(appLeft, out window) && window.IsVisible && window.WindowState != System.Windows.WindowState.Minimized ? appLeft : null;
        }

        private MiniView FrontView { get { MiniWindow window; return appFront != null && appWindows.TryGetValue(appFront, out window) ? window.View : null; } }

        // fresh: a new document. Otherwise the last one, or where the user was.
        private bool OpenApp(MiniProgram program, bool fresh)
        {
            if (disposed) return false;
            try
            {
                bool already = appWindows.ContainsKey(program.Id);
                if (fresh && already && program.Documents)
                {
                    if (!appWindows[program.Id].Flush()) return false;
                    appWindows[program.Id].Close();
                    already = false;
                }
                var window = AppWindow(program);
                if (!already && !fresh)
                {
                    var last = program.Documents ? MiniStore.List(program.Id).FirstOrDefault() : null;
                    var document = MiniStore.Load(program.Id, program.Documents ? last == null ? null : last.Id : "last");
                    if (document != null) window.Show(document);
                }
                if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
                window.Activate();
                return true;
            }
            catch (Exception ex) { AppFailed(program, ex); return false; }
        }

        private void AppFailed(MiniProgram program, Exception ex)
        {
            // The type only: a message may hold a file name or a text.
            FileLog("app", program.Id, "failed " + ex.GetType().Name, null);
            FileSay(Lang.T("«" + program.Name + "» ha avuto un problema e non ha finito.", "“" + program.Name + "” had a problem and did not finish."), null, null, false);
        }

        private bool Reopen(MiniProgram program, string id)
        {
            var document = MiniStore.Load(program.Id, id);
            if (document == null) { FileSay(Lang.T("Non riesco a leggere quel documento.", "I can’t read that document."), null, null, false); return false; }
            try
            {
                var window = AppWindow(program);
                if (window.Document.Id != id && !window.Show(document)) return false;
                window.Activate();
                return true;
            }
            catch (Exception ex) { AppFailed(program, ex); return false; }
        }

        private static MiniDocument SavedAs(MiniProgram program, string name)
        {
            string wanted = Intent.Normalize(name);
            if (wanted.Length == 0) return null;
            var list = MiniStore.List(program.Id);
            return list.FirstOrDefault(d => Intent.Normalize(d.Name) == wanted) ?? (wanted.Length < 3 ? null : list.FirstOrDefault(d => (" " + Intent.Normalize(d.Name) + " ").Contains(" " + wanted + " ")));
        }

        // --- words --------------------------------------------------------------------------------

        // Speech and typed commands enter here before the ones for other apps. otherwise: what to do when it was not for a program.
        private bool TryApps(string text, bool written, Action otherwise)
        {
            if (disposed || session.Paused || !MiniApps.Ready.Any()) return false;
            if (appPick != null) { appPick.Cancel(); appPick = null; chat.Thinking(false); }
            string kind = Intent.Parse(text).Kind;
            if (appAsk != null)
            {
                bool answers = kind == "yes" || kind == "no";
                if (answers) { typed = written; voice.Stop(); }
                if (kind == "no") FileSay(Lang.T("Va bene, non lo faccio.", "Okay, I won’t."), null, null, true);
                EndAppAsk(kind == "yes");
                if (answers) return true;
            }
            if (AppsBusyElsewhere(kind)) return false;
            // "ferma" can be for a video, but first of all it stops Lucy when she is doing something.
            if ((kind == "stop" || kind == "pause" || kind == "cancel") && (appRun != null || mission != null || pending != null || commandRun != null || serverRequest != null || Jobs.Busy)) return false;
            var open = appOrder.ToList();
            // Another app is in front: only words that name a program's own things, not "fai il totale".
            var found = MiniRoute.Find(text, MiniApps.Ready.ToList(), appFront == null ? new List<string>() : open, (p, name) => SavedAs(p, name) != null);
            // 1.13: "aggiungi una riga" said while another window has the focus, with the program still in view beside it. Only words that mean nothing else.
            if (found == null && appFront == null && kind == "unknown" && Beside() != null)
            {
                found = MiniRoute.Find(text, MiniApps.Ready.ToList(), new List<string> { Beside() }, (p, name) => false);
                if (found != null && (found.Command == null || found.Command.Action == MiniApps.Press || found.Command.Action == MiniApps.TypeText)) found = null;
            }
            if (found == null && appFront == null) return false;
            typed = written;
            if (found != null) { voice.Stop(); return Follow(found, text); }
            var view = FrontView;
            if (view == null) return false;
            var program = MiniApps.Find(appFront);
            if (MiniRoute.Asks(text)) { voice.Stop(); Explain(program, view, text, otherwise); return true; }
            if (kind == "click") { voice.Stop(); PressIn(program, view, Intent.Parse(text).Argument, text, otherwise); return true; }
            if (kind != "unknown" || !NativeDecision.Configured || Facts.Secret(text)) return false;
            voice.Stop();
            ChooseIn(program, view, text, otherwise);
            return true;
        }

        // A yes, a no or an answer that something else is waiting for.
        private bool AppsBusyElsewhere(string kind)
        {
            return mailWords != null || ((kind == "yes" || kind == "no") && (pending != null || fileAsk != null || serverAsk != null || taskAsk != null || sensorAsk != null || openDraft != null || factsAsk != null));
        }

        private bool Follow(MiniRoute.Found found, string text)
        {
            var program = found.Program;
            switch (found.Do)
            {
                case "open":
                    if (OpenApp(program, false)) FileSay(Lang.T("Ecco: ", "Here: ") + program.Name + "." + Hint(program), Lang.T("Ecco.", "Here."), null, true);
                    return true;
                case "close":
                    MiniWindow window;
                    if (appWindows.TryGetValue(program.Id, out window))
                    {
                        if (!window.Flush()) return true; // SaveFailed has already told why it stays open.
                        window.Close();
                    }
                    FileSay(program.Documents ? Lang.T("Chiuso e salvato.", "Closed and saved.") : Lang.T("Chiuso.", "Closed."), null, null, true);
                    return true;
                case "list":
                {
                    var saved = MiniStore.List(program.Id);
                    FileSay(saved.Count == 0 ? Lang.T("Non c’è ancora niente di salvato in «" + program.Name + "».", "Nothing is saved in “" + program.Name + "” yet.") :
                        Lang.T("In «" + program.Name + "» hai:\n", "In “" + program.Name + "” you have:\n") + String.Join("\n", saved.Take(AppRecent).Select(d => "• " + DocumentName(d))), null, null, true);
                    return true;
                }
                case "reopen":
                {
                    var document = SavedAs(program, found.Name);
                    if (document != null && Reopen(program, document.Id)) FileSay(Lang.T("Ho riaperto «" + DocumentName(document) + "».", "I reopened “" + DocumentName(document) + "”."), null, null, true);
                    return true;
                }
            }
            Start(new AppCall { Program = program, Action = program.Find(found.Command.Action), Command = found.Command, Request = text, Exact = true });
            return true;
        }

        private static string Hint(MiniProgram program)
        {
            var examples = program.Examples.Take(2).Select(e => Lang.T("«", "“") + e + Lang.T("»", "”")).ToArray();
            return examples.Length == 0 ? "" : Lang.T(" Prova ", " Try ") + String.Join(Lang.T(" o ", " or "), examples) + ".";
        }

        private string AppsHelp()
        {
            var names = MiniApps.Ready.Select(p => p.Name).ToArray();
            return names.Length == 0 ? "" : Lang.T(" Ho anche programmi miei: ", " I also have my own programs: ") + String.Join(", ", names) + Lang.T(". Per aprirne uno di’ «apri» e il nome.", ". Say “open” and the name.");
        }

        // --- running an action ----------------------------------------------------------------------

        private void Start(AppCall call)
        {
            if (disposed || call.Action == null) return;
            if (appRun != null)
            {
                if (call.Quiet) { if (appNext.Count < 8) appNext.Enqueue(call); }
                else FileSay(Lang.T("Sto ancora finendo la richiesta di prima. Per fermarla di’ «basta».", "I’m still finishing the last request. Say “stop” to end it."), null, null, true);
                return;
            }
            string gate = MiniRoute.Gate(call.Action.Risk, mode, call.Exact);
            if (gate == "observe")
            {
                FileSay(Lang.T("In modalità Osserva non lo faccio. Passa a Guidami o Agisci e richiedimelo.", "I don’t do that in Observe mode. Switch to Guide me or Act and ask again."), null, null, true);
                return;
            }
            if (!appWindows.ContainsKey(call.Program.Id) && !call.Action.Opens)
            {
                FileSay(Lang.T("Prima apri «" + call.Program.Name + "».", "Open “" + call.Program.Name + "” first."), null, null, true);
                return;
            }
            if (!Resolve(call)) return;
            List<string> missing;
            var args = MiniApps.Check(call.Action, call.Command.Args, out missing);
            var content = call.Action.Params.FirstOrDefault(p => MiniApps.Content(p) && missing.Contains(p.Name));
            if (args == null && (content == null || missing.Count > 1))
            {
                FileSay(missing.Count > 0 ? Lang.T("Mi manca qualcosa per farlo: ", "I need something more: ") + String.Join(", ", missing) + "." : Lang.T("Non ho capito bene i dati. Ripeti la richiesta in modo più preciso.", "I’m not sure about the details. Please ask more precisely."), null, null, true);
                return;
            }
            if (gate == "ask")
            {
                string values = McpArgs.Show(args == null ? new Dictionary<string, object>() : args.Where(a => !call.Action.Params.Any(p => p.Name == a.Key && MiniApps.Content(p))).ToDictionary(a => a.Key, a => a.Value is MiniShared ? ((MiniShared)a.Value).Name : a.Value));
                AskApps(call.Program.Name + ": " + call.Action.Label + "?" + (values.Length > 0 ? "\n" + values : ""), delegate(bool yes) {
                    FileLog("app", call.Program.Id + " " + call.Action.Id, yes ? "confirmed" : "declined", null);
                    if (yes && mode != Mode.Observe) Begin(call, args, content);
                });
                return;
            }
            Begin(call, args, content);
        }

        // "la tabella spese": from its name to the thing itself. False when Lucy has already said that it is not there.
        private bool Resolve(AppCall call)
        {
            foreach (var p in call.Action.Params.Where(p => p.Kind == MiniKind.Shared))
            {
                object value;
                bool given = call.Command.Args.TryGetValue(p.Name, out value) && value != null;
                if (value is MiniShared || (!given && !p.Required)) continue;
                string name = value as string ?? "";
                var all = Offered(p.Of, call.Program.Id);
                var found = MiniRoute.Pick(all, name);
                if (found == null)
                {
                    FileSay(all.Count == 0 ? Lang.T("Non c’è ancora niente da usare: prima crealo in uno dei miei programmi.", "There is nothing to use yet: create it in one of my programs first.") :
                        Lang.T("Non trovo «" + name + "». Posso usare: ", "I can’t find “" + name + "”. I can use: ") + String.Join(", ", all.Take(5).Select(s => s.Name)) + ".", null, null, true);
                    return false;
                }
                call.Command = new MiniCommand { Action = call.Command.Action, Args = new Dictionary<string, object>(call.Command.Args) };
                call.Command.Args[p.Name] = found;
            }
            return true;
        }

        // Everything of this kind the programs offer, open or saved, the last used first.
        private List<MiniShared> Offered(string kind, string except)
        {
            var list = new List<MiniShared>();
            foreach (var program in MiniApps.Ready.Where(p => p.Id != except).OrderBy(p => { int at = appOrder.IndexOf(p.Id); return at < 0 ? Int32.MaxValue : at; }))
            {
                MiniWindow window;
                string shown = null;
                if (appWindows.TryGetValue(program.Id, out window)) { shown = window.Document.Id; list.AddRange(Parts(program, shown, window)); }
                foreach (string id in program.Documents ? MiniStore.List(program.Id).Take(AppShared).Select(d => d.Id) : new[] { "last" })
                    if (id != shown) list.AddRange(Parts(program, id, null));
            }
            return list.Where(s => s.Kind == kind).ToList();
        }

        private static IEnumerable<MiniShared> Parts(MiniProgram program, string id, MiniWindow window)
        {
            try
            {
                // What is open is saved first, so that the version always names one state.
                if (window != null) window.Flush();
                var document = MiniStore.Load(program.Id, id);
                var data = window != null ? window.View.Save() : document == null ? null : document.Data;
                if (data == null) return new MiniShared[0];
                int version = window != null ? window.Document.Version : document.Version;
                var parts = program.Share(data).Where(s => s != null && s.Value != null && Regex.IsMatch(s.Part ?? "", @"\A[\w\-]{1,40}\z")).ToList();
                foreach (var s in parts) { s.Ref = program.Id + "/" + id + "/" + s.Part; s.Version = version; }
                return parts;
            }
            catch (Exception) { return new MiniShared[0]; }
        }

        private void Begin(AppCall call, Map args, MiniParam content)
        {
            if (content == null) { Perform(call, args); return; }
            string what = content.Kind == MiniKind.Rows ? Lang.T("riempire una tabella", "fill in a table") : Lang.T("scrivere un testo", "write a text");
            WithWriter(what, delegate { Fill(call, content); });
        }

        // The writing model prepares the content of a new document from the user's words.
        private void Fill(AppCall call, MiniParam content)
        {
            MiniApps.Desk();
            if (disposed || appRun != null) return;
            var cancel = appRun = new CancellationTokenSource(TimeSpan.FromSeconds(ComposeSeconds));
            chat.Thinking(true);
            chat.ThinkingFor(ComposeSeconds);
            bool half = false;
            Action<object> done = delegate(object value) {
                if (disposed || appRun != cancel) return;
                appRun = null;
                cancel.Dispose();
                chat.Thinking(false);
                List<string> missing;
                var full = new Dictionary<string, object>(call.Command.Args);
                full[content.Name] = value;
                var args = value == null ? null : MiniApps.Check(call.Action, full, out missing);
                if (args != null)
                {
                    if (half) Say(Lang.T("Il testo era lungo e mi sono fermata all’ultima frase completa. Per continuare dimmi cosa aggiungere.", "The text was long, so I stopped at the last complete sentence. Tell me what to add to go on."));
                    Perform(call, args);
                    return;
                }
                FileSay(NativeBrain.Configured ? Lang.T("Non sono riuscita a preparare il contenuto. Riprova con meno richieste insieme, oppure dimmelo tu.", "I couldn’t prepare the content. Try asking for less at once, or tell me what to put in.") :
                    Lang.T("Senza il modello per i testi non posso inventare il contenuto: dimmi tu cosa metterci.", "Without the writing model I can’t make up the content: tell me what to put in."), null, null, true);
                NextApp();
            };
            if (content.Kind == MiniKind.Rows)
                Compose(MiniJson.Write(MiniJson.Map("kind", "table", "lang", Lang.T("it", "en"), "instructions", call.Request)), delegate(string json, string reason) { done(Requests.ParseTable(json)); });
            else
                Compose(call.Request, cancel.Token, delegate { half = true; }).ContinueWith(delegate(Task<string> task) {
                    dispatcher.BeginInvoke(new Action(delegate { done(task.Status == TaskStatus.RanToCompletion && !String.IsNullOrWhiteSpace(task.Result) ? half ? MiniRoute.Whole(task.Result) : task.Result : null); }));
                }, TaskScheduler.Default);
        }

        private async void Perform(AppCall call, Map args)
        {
            MiniApps.Desk();
            if (disposed || appRun != null) return;
            var cancel = appRun = new CancellationTokenSource();
            appRunning = call.Program.Id;
            appFolder = call.Folder;
            string label = call.Program.Id + " " + call.Action.Id;
            try
            {
                var window = AppWindow(call.Program);
                // A new document must not take the place of the one on screen.
                if (call.Program.Documents && call.Action.Opens && !window.Renew()) return;
                if (call.Action.Opens) window.Activate();
                chat.Thinking(true);
                var result = await window.View.Run(call.Action.Id, args, cancel.Token) ?? MiniResult.No(Lang.T("Non è successo niente.", "Nothing happened."));
                if (disposed) return;
                FileLog("app", label, cancel.IsCancellationRequested ? "stopped" : result.Ok ? "done" : "refused", null);
                if (cancel.IsCancellationRequested || (call.Quiet && result.Ok)) return;
                FileSay(String.IsNullOrEmpty(result.Say) ? Lang.T("Fatto.", "Done.") : result.Say, null, null, result.Ok);
            }
            catch (OperationCanceledException) { if (!disposed) FileLog("app", label, "stopped", null); }
            catch (Exception ex) { if (!disposed) AppFailed(call.Program, ex); }
            finally
            {
                if (appRun == cancel) { appRun = null; appRunning = ""; appFolder = null; }
                cancel.Dispose();
                if (!disposed) { chat.Thinking(false); NextApp(); }
            }
        }

        private void NextApp()
        {
            if (appRun == null && appNext.Count > 0) Start(appNext.Dequeue());
        }

        // "basta", Ctrl + Alt + X, a pause: the action, the choice and the question all end.
        private void StopApps()
        {
            appNext.Clear();
            var run = appRun;
            var pick = appPick;
            appRun = appPick = null;
            if (pick != null) pick.Cancel();
            if (run != null) try { run.Cancel(); } catch (ObjectDisposedException) { }
            EndAppAsk(false);
        }

        private bool CloseApps()
        {
            StopApps();
            foreach (var window in appWindows.Values.ToArray()) window.Close();
            return appWindows.Count == 0;
        }

        // --- the models, for words nobody recognised ----------------------------------------------

        private void ChooseIn(MiniProgram program, MiniView view, string text, Action otherwise)
        {
            StartModel();
            var decision = NativeDecision.Load();
            string state = SafeState(view);
            var cancel = appPick = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            var token = cancel.Token;
            chat.Thinking(true);
            chat.ThinkingFor(100);
            Task.Run(delegate {
                MiniAction action = null;
                Map args = null;
                bool understood = true, unsure = false;
                try
                {
                    action = MiniRoute.Choose(text, program, state, (about, question, options) => {
                        string error;
                        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            limit.CancelAfter(TimeSpan.FromSeconds(NativeDecision.Budget));
                            return NativeDecision.Ask(decision, about, question, options, limit.Token, out error, true);
                        }
                    }, out unsure);
                    if (action != null) args = ValuesFor(text, action, token, out understood);
                }
                catch (Exception) { understood = false; }
                dispatcher.BeginInvoke(new Action(delegate {
                    using (cancel)
                    {
                        if (disposed || appPick != cancel) return;
                        appPick = null;
                        chat.Thinking(false);
                        if (action == null) { otherwise(); return; }
                        if (!understood)
                        {
                            FileSay(Lang.T("Credo tu voglia: " + action.It + ". Mi mancano però i dati per farlo: ripetilo con tutti i dettagli.", "I think you want: " + action.En + ". I still need the details: please say it again with them."), null, null, true);
                            return;
                        }
                        var call = new AppCall { Program = program, Action = action, Command = new MiniCommand { Action = action.Id, Args = args }, Request = text };
                        // Outside Lucy the usual question comes anyway: one is enough.
                        if (!unsure || MiniRoute.Gate(action.Risk, mode, false) != null) { Start(call); return; }
                        AskApps(Lang.T("Non sono sicura. Vuoi questo: «", "I’m not sure. Is this what you want: “") + action.Label + Lang.T("»?", "”?"), delegate(bool yes) {
                            FileLog("app", program.Id + " " + action.Id, yes ? "confirmed" : "declined", null);
                            if (yes) Start(call);
                        });
                    }
                }));
            });
        }

        // Off the desktop thread. Only the user's words are read: nothing of what is on screen.
        private Map ValuesFor(string text, MiniAction action, CancellationToken token, out bool understood)
        {
            understood = true;
            var schema = MiniApps.Schema(action);
            var fields = new McpArgs(schema);
            if (fields.Fields.Count == 0) return new Dictionary<string, object>();
            List<string> missing;
            var direct = fields.Direct(text);
            Map values = direct == null ? null : fields.Check(direct, out missing);
            if (values != null) return values;
            var server = NativeBrain.Load();
            if (server != null)
            {
                dispatcher.Invoke(new Action(delegate { if (!token.IsCancellationRequested) StartWords(); }));
                var tool = new McpTool { Name = action.Id, Title = "", Description = action.En, Schema = schema };
                string content = NativeBrain.Say(McpWords.Fill(text, tool, fields, DateTime.Now), 300, fields.Schema(), server, token);
                values = content == null ? null : fields.Check(MiniJson.Parse(content) as Map, out missing);
            }
            if (values == null && !fields.Fields.Any(f => f.Required)) values = new Dictionary<string, object>();
            understood = values != null;
            return values;
        }

        private async void PressIn(MiniProgram program, MiniView view, string name, string text, Action otherwise)
        {
            MiniApps.Desk();
            var cancel = appPick = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            PlanRequest.Item item = null;
            bool lists = false;
            try
            {
                var items = await view.Controls(cancel.Token);
                lists = items != null;
                item = MiniRoute.Control(items, name);
            }
            catch (Exception) { }
            using (cancel)
            {
                if (disposed || appPick != cancel) return;
                appPick = null;
            }
            if (!lists) { otherwise(); return; }
            var press = program.Find(MiniApps.Press);
            if (item == null || press == null)
                FileSay(Lang.T("In questa pagina non trovo un comando solo che si chiami «" + name + "».", "I can’t find a single control called “" + name + "” in this page."), null, null, true);
            else Start(new AppCall { Program = program, Action = press, Command = new MiniCommand(MiniApps.Press, "id", item.Id), Request = text, Exact = true });
        }

        // "riassumi", "cosa dice questa pagina?": from the content of the program in front. The answer is only shown.
        private async void Explain(MiniProgram program, MiniView view, string text, Action otherwise)
        {
            MiniApps.Desk();
            var cancel = appPick = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            chat.Thinking(true);
            chat.ThinkingFor(120);
            string content = "", sum = null;
            bool english = Lang.English;
            try
            {
                content = (await view.Text(AppText, cancel.Token) ?? "").Trim();
                if (content.Length == 0 && program.Documents) content = SafeState(view);
                if (content.Length > AppText) content = content.Substring(0, AppText);
                if (content.Length > 0 && NativeBrain.Configured && appPick == cancel)
                {
                    StartWords();
                    var token = cancel.Token;
                    var server = NativeBrain.Load();
                    if (server != null) sum = await Task.Run(() => NativeBrain.Say(McpWords.Sum(text, content, english, server.Model), 220, null, server, token));
                }
            }
            catch (Exception) { }
            using (cancel)
            {
                if (disposed || appPick != cancel) return;
                appPick = null;
            }
            chat.Thinking(false);
            if (content.Length == 0) { otherwise(); return; }
            if (!String.IsNullOrWhiteSpace(sum)) FileSay(McpTool.Clean(sum, 900), null, null, true);
            else FileSay((NativeBrain.Configured ? Lang.T("Non riesco a riassumerlo adesso. Comincia così:\n", "I can’t sum it up right now. It starts like this:\n") :
                Lang.T("Per riassumere mi serve il modello per i testi, in Impostazioni · Modelli. Comincia così:\n", "To sum it up I need the writing model, under Settings · Models. It starts like this:\n")) + McpSay.Clip(content, 500),
                Lang.T("L’inizio è in chat.", "The beginning is in the chat."), null, true);
        }

        private static string SafeState(MiniView view)
        {
            try { string state = view.State() ?? ""; return state.Length > 1200 ? state.Substring(0, 1200) : state; }
            catch (Exception) { return ""; }
        }

        // --- questions ------------------------------------------------------------------------------

        private void AskApps(string question, Action<bool> answer)
        {
            EndAppAsk(false);
            DropPending();
            DropFileQuestion();
            DropServerQuestion();
            appAsk = new AppAsk { Answer = answer, End = DateTime.Now.AddSeconds(AppAnswerSeconds) };
            if (appAskTimer == null)
            {
                appAskTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                appAskTimer.Tick += delegate { if (appAsk == null) appAskTimer.Stop(); else if (DateTime.Now > appAsk.End) EndAppAsk(false); };
            }
            appAskTimer.Start();
            FileSay(question + Lang.T("\nRispondi «sì» o «no».", "\nAnswer “yes” or “no”."), question.Split('\n')[0] + Lang.T(" Rispondi sì o no.", " Answer yes or no."), null, true);
        }

        private void EndAppAsk(bool yes)
        {
            var ask = appAsk;
            appAsk = null;
            if (appAskTimer != null) appAskTimer.Stop();
            if (ask != null) ask.Answer(yes && DateTime.Now <= ask.End);
        }

        // --- what the programs ask of Lucy (IMiniHost) ------------------------------------------------

        public void Say(string text) { if (!disposed) FileSay(text, null, null, true); }

        public void Ask(string question, Action<bool> answer)
        {
            if (disposed || mode == Mode.Observe) { answer(false); return; }
            if (!chat.IsVisible) chat.ShowQuietly(); // The question may come from a click in the program: it must be seen.
            AskApps(question, answer);
        }

        public bool OpenFile(string path)
        {
            var program = MiniApps.ForFile(path);
            if (disposed || program == null) return false;
            // A file the user reached in one program may be on a disk that is not among Lucy's folders: that folder counts for this opening only.
            string folder = System.IO.Path.GetDirectoryName(path);
            var command = new MiniCommand(MiniApps.OpenFile, "path", path);
            dispatcher.BeginInvoke(new Action(delegate { Start(new AppCall { Program = program, Action = program.Find(MiniApps.OpenFile), Command = command, Quiet = true, Folder = folder }); }));
            return true;
        }

        void IMiniHost.Run(string id, MiniCommand command)
        {
            var program = MiniApps.Ready.FirstOrDefault(p => p.Id == id);
            var action = program == null || command == null ? null : program.Find(command.Action);
            if (action != null) dispatcher.BeginInvoke(new Action(delegate { Start(new AppCall { Program = program, Action = action, Command = command, Quiet = true }); }));
        }

        public IList<MiniShared> Shared(string kind) { return Offered(kind, null); }

        public MiniShared Get(string reference)
        {
            var bits = (reference ?? "").Split('/');
            var program = bits.Length == 3 ? MiniApps.Ready.FirstOrDefault(p => p.Id == bits[0]) : null;
            if (program == null) return null;
            MiniWindow window;
            bool open = appWindows.TryGetValue(program.Id, out window) && window.Document.Id == bits[1];
            return Parts(program, bits[1], open ? window : null).FirstOrDefault(s => s.Part == bits[2]);
        }

        public string SearchEngine { get { return settings.SearchEngine; } }

        public IList<string> Roots { get { var roots = FileRoots(); if (!String.IsNullOrEmpty(appFolder)) roots.Add(appFolder); return roots; } }

        // For the programs: a text cut in half is no text.
        public async Task<string> Write(string request, CancellationToken token)
        {
            bool half = false;
            string text = await Compose(request, token, delegate { half = true; });
            return half ? null : text;
        }

        private Task<string> Compose(string request, CancellationToken token, Action cut)
        {
            if (disposed || !NativeBrain.Configured) return Task.FromResult<string>(null);
            StartWords();
            bool english = Lang.English;
            return Task.Run(() => NativeBrain.Say(MiniRoute.Prose(request, english), 900, null, NativeBrain.Load(), token, true, cut));
        }
    }
}
