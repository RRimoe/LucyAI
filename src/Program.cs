using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("LucyAI")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyInformationalVersion("0.3.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace LucyAI
{
    internal sealed class Program : IDisposable
    {
        private const int InspectKey = 1, PauseKey = 2, TalkKey = 3, StopKey = 4;
        private const uint ForegroundChanged = 3, CtrlAltNoRepeat = 0x4003;
        private readonly Session session = new Session();
        private readonly Overlay overlay = new Overlay();
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Native.FocusEvent focusCallback;
        private readonly HwndSource source;
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.MenuItem pauseItem, inspectItem;
        private readonly DispatcherTimer refresh = new DispatcherTimer();
        private readonly DispatcherTimer delay = new DispatcherTimer();
        private readonly bool canInspect, canPause, canTalk, canStop;
        private readonly Voice voice;
        private readonly Forms.MenuItem talkItem, muteItem, duplexItem, stopItem, corner, panelItem, previewItem,
            quitItem, italianItem, englishItem, installItem, otherVoice;
        private readonly DispatcherTimer listenDelay = new DispatcherTimer();
        private readonly DispatcherTimer guideTimer = new DispatcherTimer();
        private ClickWatch watch;
        private IntPtr guideWindow;
        private DateTime guideEnd;
        private string guideName = "";
        private Snapshot seen, pondering;
        private IntPtr hook;
        private int busy;
        private bool disposed, top;
        private string app = "";

        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\LucyAI.Desktop", out first))
            {
                if (!first)
                {
                    MessageBox.Show(Lang.T("Lucy è già aperta. Cercala vicino all’orologio.", "Lucy is already running. Look in the system tray."), "LucyAI");
                    return;
                }
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                using (var program = new Program()) application.Run();
            }
        }

        internal Program()
        {
            voice = new Voice(OnVoice);
            source = HwndSource.FromHwnd(overlay.Handle);
            source.AddHook(HotKey);
            source.AddHook(BlockAccidentalClose);
            canInspect = Native.RegisterHotKey(overlay.Handle, InspectKey, CtrlAltNoRepeat, 'L');
            canPause = Native.RegisterHotKey(overlay.Handle, PauseKey, CtrlAltNoRepeat, 'P');
            canTalk = Native.RegisterHotKey(overlay.Handle, TalkKey, CtrlAltNoRepeat, 'V');
            canStop = Native.RegisterHotKey(overlay.Handle, StopKey, CtrlAltNoRepeat, 'X');
            talkItem = new Forms.MenuItem("",
                delegate { listenDelay.Stop(); listenDelay.Start(); });
            listenDelay.Interval = TimeSpan.FromSeconds(3);
            listenDelay.Tick += delegate { listenDelay.Stop(); Listen(); };
            muteItem = new Forms.MenuItem("", delegate {
                Configure(voice.Speaker == "mute" ? Lang.Primary : "mute");
            });
            duplexItem = new Forms.MenuItem("", delegate {
                Configure(voice.Duplex ? "single" : "duplex");
            });
            pauseItem = new Forms.MenuItem("", delegate { TogglePause(); });
            inspectItem = new Forms.MenuItem("", delegate {
                delay.Stop();
                delay.Start();
            });
            corner = new Forms.MenuItem("", delegate(object sender, EventArgs e) {
                top = !top;
                ((Forms.MenuItem)sender).Checked = top;
                overlay.Dock(session.Window, top);
            });
            stopItem = new Forms.MenuItem("", delegate { Cancel(); });
            panelItem = new Forms.MenuItem("", delegate { voice.OpenPanel(Configure); });
            panelItem.Visible = System.IO.File.Exists(System.IO.Path.Combine(Voice.Root, @"bin\lucy-panel.exe"));
            previewItem = new Forms.MenuItem("", delegate { Configure("preview"); });
            installItem = new Forms.MenuItem("", delegate { Configure("install"); });
            otherVoice = new Forms.MenuItem("", delegate {
                Configure(voice.Speaker == Lang.Secondary ? Lang.Primary : Lang.Secondary);
            });
            quitItem = new Forms.MenuItem("", delegate { Dispose(); Application.Current.Shutdown(); });
            italianItem = new Forms.MenuItem("Italiano", delegate { Language(false); });
            englishItem = new Forms.MenuItem("English", delegate { Language(true); });
            var menu = new Forms.ContextMenu(new[] {
                new Forms.MenuItem("LucyAI   ·   0.3.0") { Enabled = false },
                new Forms.MenuItem("-"), inspectItem, talkItem, stopItem,
                new Forms.MenuItem("Lingua / Language", new[] { italianItem, englishItem }),
                panelItem, installItem, previewItem, otherVoice, muteItem, duplexItem,
                new Forms.MenuItem("-"), pauseItem, corner, new Forms.MenuItem("-"), quitItem
            });
            menu.Popup += delegate { LocalizeMenu(); };
            tray = new Forms.NotifyIcon { Icon = overlay.MakeIcon(), ContextMenu = menu, Visible = true };
            tray.DoubleClick += delegate { TogglePause(); };
            delay.Interval = TimeSpan.FromSeconds(3);
            delay.Tick += delegate { delay.Stop(); Inspect(); };
            focusCallback = OnFocus;
            refresh.Interval = TimeSpan.FromSeconds(2);
            refresh.Tick += delegate { Sync(false); };
            guideTimer.Interval = TimeSpan.FromMilliseconds(150);
            guideTimer.Tick += delegate { GuideTick(); };
            Resume();
            Welcome();
        }

        private void Language(bool english)
        {
            if (Lang.English == english) return;
            Cancel();
            bool second = voice.Speaker == Lang.Secondary;
            Lang.English = english;
            voice.ResetLanguage();
            if (voice.Speaker != "mute") voice.Speaker = second ? Lang.Secondary : Lang.Primary;
            LocalizeMenu();
            if (session.Paused) overlay.Update("", true);
            else { Sync(true); Welcome(); }
        }

        private void LocalizeMenu()
        {
            italianItem.Checked = !Lang.English;
            englishItem.Checked = Lang.English;
            inspectItem.Text = Lang.T("Ispeziona tra 3 secondi", "Inspect in 3 seconds");
            talkItem.Text = Lang.T("Ascolta tra 3 secondi", "Listen in 3 seconds") + (canTalk ? "    Ctrl+Alt+V" : "");
            stopItem.Text = Lang.T("Ferma", "Stop") + (canStop ? "    Ctrl+Alt+X" : "");
            panelItem.Text = Lang.T("Voce e ascolto", "Voice and listening");
            installItem.Visible = !voice.Ready;
            installItem.Text = Lang.T("Installa i modelli vocali", "Install voice models");
            previewItem.Text = Lang.T("Prova la voce", "Try voice");
            previewItem.Enabled = !session.Paused;
            otherVoice.Visible = duplexItem.Visible = voice.Ready;
            otherVoice.Text = Lang.T("Usa Nicola", "Use Michael");
            otherVoice.Checked = voice.Speaker == Lang.Secondary;
            muteItem.Text = Lang.T("Voce disattivata", "Mute");
            duplexItem.Text = Lang.T("Interrompimi parlando (cuffie)", "Interrupt by speaking (headphones)");
            corner.Text = Lang.T("Posiziona in alto a destra", "Move to top right");
            quitItem.Text = Lang.T("Esci", "Quit");
            pauseItem.Text = (session.Paused ? Lang.T("Riprendi", "Resume") : Lang.T("Pausa", "Pause")) +
                (canPause ? "    Ctrl+Alt+P" : "");
            tray.Text = session.Paused ? Lang.T("LucyAI · In pausa", "LucyAI · Paused") :
                canInspect ? Lang.T("LucyAI · Ctrl+Alt+L per ispezionare", "LucyAI · Ctrl+Alt+L to inspect") :
                Lang.T("LucyAI · Ispeziona dal menu", "LucyAI · Inspect from the menu");
        }

        private void Welcome()
        {
            overlay.Message("LUCYAI  /  0.3", Lang.T("Ciao, sono Lucy!", "Hi, I’m Lucy!"),
                canInspect ? Lang.T("Punta un pulsante e premi Ctrl + Alt + L per riconoscerlo.", "Point to a button and press Ctrl + Alt + L to identify it.")
                           : Lang.T("Scorciatoia occupata. Usa Ispeziona dal menu vicino all’orologio.", "Shortcut in use. Choose Inspect from the tray menu."),
                canTalk ? Lang.T("Ctrl + Alt + V    ·    Parla con me", "Ctrl + Alt + V    ·    Talk to me") : Lang.T("Ascolta dal menu di Lucy", "Choose Listen from my menu"), 9);
        }

        // A non-activating overlay can still receive WM_CLOSE from the shell.
        private IntPtr BlockAccidentalClose(IntPtr hwnd, int message, IntPtr key, IntPtr data, ref bool handled)
        {
            if (message == 0x0010 && !disposed)
            {
                handled = true;
                dispatcher.BeginInvoke(new Action(delegate { Dispose(); Application.Current.Shutdown(); }));
            }
            return IntPtr.Zero;
        }

        private IntPtr HotKey(IntPtr hwnd, int message, IntPtr key, IntPtr data, ref bool handled)
        {
            if (message == 0x0312 && !disposed)
            {
                handled = true;
                if (key.ToInt32() == PauseKey) TogglePause();
                else if (key.ToInt32() == InspectKey) Inspect();
                else if (key.ToInt32() == TalkKey) Listen();
                else if (key.ToInt32() == StopKey) Cancel();
            }
            return IntPtr.Zero;
        }

        private void OnFocus(IntPtr handle, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (!disposed) dispatcher.BeginInvoke(new Action(delegate { Sync(false); }));
        }

        private void Sync(bool force)
        {
            if (disposed || session.Paused) return;
            IntPtr hwnd = Native.GetForegroundWindow();
            if (!force && hwnd == session.Window) return;
            StopGuide();
            seen = null;
            voice.Stop();
            session.Focus(hwnd);
            overlay.Clear();
            app = Desktop.AppName(hwnd);
            overlay.Update(app, false);
            overlay.Dock(hwnd, top);
        }

        private void Resume()
        {
            session.SetPaused(false);
            LocalizeMenu();
            inspectItem.Enabled = talkItem.Enabled = true;
            hook = Native.SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero,
                                          focusCallback, 0, 0, 0);
            if (hook == IntPtr.Zero) refresh.Start();
            Sync(true);
        }

        private void StopWatching()
        {
            Cancel();
            refresh.Stop();
            delay.Stop();
            if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
            hook = IntPtr.Zero;
            session.SetPaused(true);
            app = "";
            overlay.Clear();
        }

        private void TogglePause()
        {
            if (session.Paused) { Resume(); return; }
            StopWatching();
            LocalizeMenu();
            inspectItem.Enabled = talkItem.Enabled = false;
            overlay.Update("", true);
        }

        private void Configure(string command)
        {
            if (disposed) return;
            switch (command)
            {
                case "if_sara": case "im_nicola": case "af_heart": case "am_michael": case "mute":
                    if (command != "mute" && command != Lang.Primary && command != Lang.Secondary) return;
                    Cancel();
                    voice.Speaker = command;
                    muteItem.Checked = command == "mute";
                    break;
                case "single": case "duplex":
                    Cancel();
                    voice.Duplex = duplexItem.Checked = command == "duplex";
                    break;
                case "stop": Cancel(); break;
                case "preview":
                    if (session.Paused) return;
                    Sync(false);
                    Cancel();
                    if (voice.Speaker == "mute") { Notify(Lang.T("Attiva la voce dal menu di Lucy.", "Unmute me in the tray menu.")); return; }
                    voice.Speak(Lang.T("Ciao, sono Lucy. Ora posso parlare con te in italiano.", "Hi, I’m Lucy. I can speak English with you."), false);
                    break;
                case "install":
                    if (voice.Ready) return;
                    try {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            System.IO.Path.Combine(Voice.Root, "InstallaVoce.cmd")) {
                            WorkingDirectory = Voice.Root, UseShellExecute = true
                        });
                    }
                    catch (Exception) { Notify(Lang.T("Apri InstallaVoce.cmd dalla cartella di Lucy.", "Open InstallVoice.cmd in the Lucy folder.")); }
                    break;
            }
        }

        private void Notify(string message)
        {
            tray.ShowBalloonTip(5000, "LucyAI", message, Forms.ToolTipIcon.Info);
        }

        private void Cancel()
        {
            listenDelay.Stop();
            delay.Stop();
            session.Next();
            StopGuide();
            pondering = null;
            voice.Stop();
            overlay.Clear();
            if (!disposed) overlay.Audio(null);
        }

        private void Listen()
        {
            if (disposed || session.Paused) return;
            Sync(false);
            Cancel();
            if (!voice.Ready)
            {
                overlay.Message(Lang.T("VOCE LOCALE", "OFFLINE SPEECH"), Lang.T("Attiviamo la voce", "Set up speech"), Lang.T("Esegui InstallaVoce.cmd nella cartella di Lucy.", "Run InstallVoice.cmd in the Lucy folder."),
                    Lang.T("Poi premi Ctrl + Alt + V", "Then press Ctrl + Alt + V"), 8);
                return;
            }
            if (session.Window == IntPtr.Zero) return;
            overlay.Message(Lang.T("VOCE LOCALE", "OFFLINE SPEECH"), Lang.T("Un attimo…", "Just a moment…"), Lang.T("Preparo il microfono.", "Preparing the microphone."), Lang.T("Attendi il segnale di ascolto", "Wait for the listening indicator"), 45);
            voice.Listen();
        }

        private void OnVoice(string message)
        {
            if (disposed) return;
            if (message == "panel-error") { Notify(Lang.T("Pannello non compilato. Usa il menu o CompilaPannello.cmd.", "Panel unavailable. Use the tray or CompilaPannello.cmd.")); return; }
            if (session.Paused) return;
            if (session.Window != Native.GetForegroundWindow()) { Sync(false); return; }
            if (message == "no-voice") {
                Notify(Lang.T("Voce italiana Windows non disponibile. Esegui InstallaVoce.cmd.", "No English Windows voice available. Run InstallVoice.cmd."));
                return;
            }
            if (message == "speaking" || message == "duplex" || message == "listening")
            {
                overlay.Audio(message);
                if (message == "listening")
                    overlay.Message(Lang.T("MICROFONO ATTIVO", "MICROPHONE ON"), Lang.T("Ti ascolto…", "Listening…"), Lang.T("Prova «Che tasto è?» oppure «Dov’è Salva?»", "Try “What button is this?” or “Where is Save?”"),
                        canStop ? Lang.T("Ctrl + Alt + X    ·    Ferma", "Ctrl + Alt + X    ·    Stop") : Lang.T("Ferma dal menu", "Stop from the tray"), 10);
                return;
            }
            overlay.Audio(null);
            if (message == "done") return;
            if (message == "thinking") {
                overlay.Message(Lang.T("VOCE LOCALE", "OFFLINE SPEECH"), Lang.T("Un momento…", "Just a moment…"), Lang.T("Sto riconoscendo la frase.", "Recognizing your words."), Lang.T("Microfono spento", "Microphone off"), 30);
                return;
            }
            if (message == "silence") {
                overlay.Message(Lang.T("VOCE LOCALE", "OFFLINE SPEECH"), Lang.T("Non ti ho sentito", "I didn’t hear you"), Lang.T("Controlla il microfono e riprova.", "Check your microphone and try again."), Lang.T("Ascolto terminato", "Listening ended"), 5);
                return;
            }
            if (message.StartsWith("error")) {
                overlay.Message(Lang.T("VOCE LOCALE", "OFFLINE SPEECH"), Lang.T("Audio non disponibile", "Audio unavailable"), Lang.T("Controlla dispositivi, permessi e modelli.", "Check devices, permissions and models."),
                    message.Substring(5).Trim(), 7);
                return;
            }
            if (message == "plan-none" || message.StartsWith("plan ")) { OnPlan(message); return; }
            if (!message.StartsWith("text ")) return;
            string heard;
            try { heard = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(message.Substring(5))); }
            catch (FormatException) { return; }
            var intent = Intent.Parse(heard);
            StopGuide();
            switch (intent.Kind)
            {
                case "inspect": Inspect(true); return;
                case "pause": TogglePause(); return;
                case "stop": Cancel(); return;
                case "cancel": Cancel(); Reply(Lang.T("Va bene, lascio stare.", "Okay, never mind.")); return;
                case "app": Reply(Lang.T("Sei in ", "You’re in ") + app + "."); return;
                case "hello": Reply(Lang.T("Ciao, ti sento! Sono Lucy.", "Hi, I can hear you! I’m Lucy.")); return;
                case "help":
                    Reply(Lang.T("Chiedimi che tasto è, dove sei, oppure dov’è un comando: per esempio «dov’è Salva?». Ti mostro dove cliccare.",
                                 "Ask me what button this is, where you are, or where a command is, like “where is Save?”. I’ll show you where to click."));
                    return;
                case "guide": Perceive(delegate(Snapshot snapshot) { GuideTo(snapshot, intent.Argument, heard); }); return;
                case "list": Perceive(ListCommands); return;
                default:
                    if (voice.Planner) { Perceive(delegate(Snapshot snapshot) { Think(heard, snapshot); }); return; }
                    Reply(NotUnderstood());
                    return;
            }
        }

        private static string NotUnderstood()
        {
            return Lang.T("Non ho capito. Prova a dire «che tasto è?» o «dov’è Salva?».",
                          "I didn’t catch that. Try “what button is this?” or “where is Save?”.");
        }

        private void Reply(string text)
        {
            overlay.Message("LUCY", app, text, Lang.T("Voce locale", "Offline speech"), 7);
            voice.Speak(text, true);
        }

        // Builds (or reuses) the semantic snapshot of the foreground window off the UI thread.
        // then(null) means the window could not be read in time.
        private void Perceive(Action<Snapshot> then)
        {
            var hwnd = session.Window;
            var pid = Desktop.ProcessId(hwnd);
            if (hwnd == IntPtr.Zero || pid == 0) { then(null); return; }
            if (seen != null && seen.Fresh(hwnd, session.Epoch, DateTime.UtcNow)) { then(seen); return; }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                overlay.Message(Lang.T("FINESTRA ATTIVA", "ACTIVE WINDOW"), app, Lang.T("Sto ancora leggendo. Riprova.", "Still reading. Try again."), "", 4);
                return;
            }
            var request = session.Next();
            var epoch = session.Epoch;
            overlay.Message(Lang.T("FINESTRA ATTIVA", "ACTIVE WINDOW"), app, Lang.T("Guardo i comandi…", "Looking at the commands…"), "", 3);
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timeout.Tick += delegate {
                timeout.Stop();
                if (disposed || !session.Accept(request, Native.GetForegroundWindow())) return;
                session.Next();
                then(null);
            };
            timeout.Start();
            ThreadPool.QueueUserWorkItem(delegate {
                Snapshot snapshot = null;
                try { snapshot = Perception.Capture(hwnd, pid, epoch); }
                catch (Exception ex)
                {
                    // Same policy as inspection: a failing provider must not take down the UI.
                    System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
                }
                finally { Interlocked.Exchange(ref busy, 0); }
                dispatcher.BeginInvoke(new Action(delegate {
                    timeout.Stop();
                    if (disposed || !session.Accept(request, Native.GetForegroundWindow()) ||
                        pid != Desktop.ProcessId(hwnd)) return;
                    if (snapshot != null) seen = snapshot;
                    then(snapshot);
                }));
            });
        }

        private static string Unreadable()
        {
            return Lang.T("Non riesco a leggere i comandi di questa finestra.", "I can’t read the commands in this window.");
        }

        private void GuideTo(Snapshot snapshot, string target, string heard)
        {
            if (snapshot == null) { Reply(Unreadable()); return; }
            var chosen = Intent.Choose(Intent.Rank(snapshot.Elements, target));
            if (chosen.Count == 1) { StartGuide(chosen[0], null); return; }
            if (chosen.Count > 1)
            {
                var names = new List<string>();
                foreach (var element in chosen) names.Add(element.Name);
                Reply(Lang.T("Ne vedo più di uno: ", "I see more than one: ") +
                      String.Join(Lang.T(" oppure ", " or "), names.ToArray()) + ". " +
                      Lang.T("Ripeti con il nome completo.", "Say the full name."));
                return;
            }
            if (voice.Planner) { Think(heard, snapshot); return; }
            Reply(Lang.T("Non trovo «", "I can’t find “") + target + Lang.T("» in questa finestra.", "” in this window."));
        }

        private void ListCommands(Snapshot snapshot)
        {
            if (snapshot == null) { Reply(Unreadable()); return; }
            var main = Perception.Highlights(snapshot.Elements, 5);
            if (main.Count == 0) { Reply(Lang.T("Non vedo comandi con un nome qui.", "I don’t see any named commands here.")); return; }
            var names = new List<string>();
            foreach (var element in main) names.Add(element.Name);
            Reply(Lang.T("Qui puoi usare: ", "Here you can use: ") + String.Join(", ", names.ToArray()) + ". " +
                  Lang.T("Chiedimi «dov’è…» e te lo mostro.", "Ask “where is…” and I’ll show you."));
        }

        // Level 1, optional: only reached when Level 0 has no answer and models\llm.json exists.
        private void Think(string heard, Snapshot snapshot)
        {
            pondering = snapshot;
            overlay.Message("LUCY", app, Lang.T("Ci penso…", "Let me think…"), Lang.T("Modello locale", "Local model"), 30);
            voice.Think(Perception.Payload(heard, app, snapshot, 12000));
        }

        private void OnPlan(string message)
        {
            var snapshot = pondering;
            pondering = null;
            Dictionary<string, string> plan = null;
            if (message.StartsWith("plan "))
            {
                try { plan = Json.Flat(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(message.Substring(5)))); }
                catch (FormatException) { }
            }
            string action, say, target;
            if (plan == null || !plan.TryGetValue("action", out action) || !plan.TryGetValue("say", out say))
            {
                Reply(NotUnderstood());
                return;
            }
            // brain.py already validated; check again because this is model output.
            say = Target.Clean(say);
            if (say.Length == 0 || say.Length > 200) { Reply(NotUnderstood()); return; }
            if (action == "answer") { Reply(say); return; }
            Element element = null;
            if (action == "highlight" && snapshot != null && snapshot.Window == session.Window &&
                plan.TryGetValue("target", out target)) element = snapshot.Find(target);
            if (element == null) { Reply(NotUnderstood()); return; }
            StartGuide(element, say);
        }

        // Guide me: highlight, explain, then wait for the user's own click. Lucy never clicks.
        private static int PrimaryButton()
        {
            // GetAsyncKeyState reads physical buttons; SM_SWAPBUTTON tells which one is primary.
            return Native.GetSystemMetrics(23) != 0 ? 0x02 : 0x01;
        }

        private void StartGuide(Element target, string lead)
        {
            StopGuide();
            string sentence = (String.IsNullOrEmpty(lead) ? Perception.Here(target) : lead) + " " +
                Lang.T("Clicca quando sei pronto.", "Click when you’re ready.");
            overlay.Message(Lang.T("GUIDAMI", "GUIDE ME"), target.Name, sentence,
                canStop ? Lang.T("Ctrl + Alt + X    ·    Annulla", "Ctrl + Alt + X    ·    Cancel") : Lang.T("Annulla dal menu", "Cancel from the tray"), 30);
            overlay.Beacon(target.Bounds);
            int key = PrimaryButton();
            Native.GetAsyncKeyState(key); // Drop a stale "pressed since last call" bit.
            watch = new ClickWatch(target.Bounds, (Native.GetAsyncKeyState(key) & 0x8000) != 0);
            guideWindow = session.Window;
            guideName = target.Name;
            guideEnd = DateTime.UtcNow.AddSeconds(30);
            guideTimer.Start();
            voice.Speak(sentence, true);
        }

        private void GuideTick()
        {
            if (watch == null) { guideTimer.Stop(); return; }
            if (disposed || session.Paused || Native.GetForegroundWindow() != guideWindow) { StopGuide(); return; }
            if (DateTime.UtcNow > guideEnd)
            {
                StopGuide();
                overlay.Message("LUCY", app, Lang.T("Guida terminata.", "Guidance ended."), Lang.T("Chiedimi di nuovo quando vuoi", "Ask me again anytime"), 4);
                return;
            }
            var position = Forms.Cursor.Position;
            short state = Native.GetAsyncKeyState(PrimaryButton());
            if (!watch.Step((state & 0x8000) != 0, (state & 1) != 0, new Point(position.X, position.Y))) return;
            string name = guideName;
            StopGuide();
            seen = null; // The click probably changed the window.
            overlay.Message("LUCY", name, Lang.T("Fatto!", "Done!"), app, 3);
            voice.Speak(Lang.T("Fatto!", "Done!"), false);
        }

        private void StopGuide()
        {
            guideTimer.Stop();
            if (watch == null) return;
            watch = null;
            overlay.Beacon(Rect.Empty);
        }

        private void Inspect(bool conversation = false)
        {
            if (disposed || session.Paused) return;
            Sync(false);
            Cancel();
            var hwnd = session.Window;
            var pid = Desktop.ProcessId(hwnd);
            if (hwnd == IntPtr.Zero || pid == 0) return;
            var position = Forms.Cursor.Position;
            var pointer = new Point(position.X, position.Y);
            var monitor = Forms.Screen.FromPoint(position).Bounds;
            var request = session.Next();
            var title = Desktop.Title(hwnd);
            if (title.Length == 0) title = app;
            overlay.Message(Lang.T("FINESTRA ATTIVA", "ACTIVE WINDOW"), app, title, Lang.T("Cerco il controllo…", "Looking for the control…"), 3);
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                overlay.Message(Lang.T("FINESTRA ATTIVA", "ACTIVE WINDOW"), app, title, Lang.T("Controllo occupato. Riprova.", "Control busy. Try again."), 4);
                return;
            }
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timeout.Tick += delegate {
                timeout.Stop();
                if (disposed || !session.Accept(request, Native.GetForegroundWindow())) return;
                session.Next();
                overlay.Message(Lang.T("FINESTRA ATTIVA", "ACTIVE WINDOW"), app, title, Lang.T("L’app non risponde alla lettura", "The app isn’t responding"), 4);
            };
            timeout.Start();
            ThreadPool.QueueUserWorkItem(delegate {
                Target target = null;
                try { target = Desktop.Inspect(pointer, pid, hwnd); }
                catch (Exception ex)
                {
                    // A disappearing, protected or unsupported provider must not take down the UI.
                    System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
                }
                finally { Interlocked.Exchange(ref busy, 0); }
                dispatcher.BeginInvoke(new Action(delegate {
                    timeout.Stop();
                    if (disposed || !session.Accept(request, Native.GetForegroundWindow()) ||
                        pid != Desktop.ProcessId(hwnd)) return;
                    string hint = Lang.T("Controllo non disponibile", "Control unavailable");
                    if (target != null && !String.IsNullOrEmpty(target.Role))
                        hint = target.Role + (String.IsNullOrEmpty(target.Label) ? "" : "  ·  " + target.Label);
                    overlay.Message(Lang.T("SOTTO IL PUNTATORE", "UNDER THE POINTER"), hint, title, app, 6);
                    voice.Speak(SpeechText.Describe(target), conversation);
                    if (target != null && Target.CanMark(target.Bounds, pointer, monitor))
                        overlay.Mark(target.Bounds);
                }));
            });
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            StopWatching();
            voice.Dispose();
            if (canTalk) Native.UnregisterHotKey(overlay.Handle, TalkKey);
            if (canStop) Native.UnregisterHotKey(overlay.Handle, StopKey);
            if (canInspect) Native.UnregisterHotKey(overlay.Handle, InspectKey);
            if (canPause) Native.UnregisterHotKey(overlay.Handle, PauseKey);
            if (!source.IsDisposed)
            {
                source.RemoveHook(HotKey);
                source.RemoveHook(BlockAccidentalClose);
            }
            tray.Visible = false;
            tray.Icon.Dispose();
            tray.ContextMenu.Dispose();
            tray.Dispose();
            overlay.Close();
        }
    }
}
