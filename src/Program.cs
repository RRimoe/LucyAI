using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("LucyAI")]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyInformationalVersion("0.2.0")]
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
                new Forms.MenuItem("LucyAI   ·   0.2.0") { Enabled = false },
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
            overlay.Message("LUCYAI  /  0.2", Lang.T("Ciao, sono Lucy!", "Hi, I’m Lucy!"),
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
                    overlay.Message(Lang.T("MICROFONO ATTIVO", "MICROPHONE ON"), Lang.T("Ti ascolto…", "Listening…"), Lang.T("Prova «Che tasto è?» oppure «Dove sono?»", "Try “What button is this?” or “Where am I?”"),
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
            if (!message.StartsWith("text ")) return;
            string command;
            try { command = SpeechText.Command(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(message.Substring(5)))); }
            catch (FormatException) { return; }
            string reply;
            switch (command)
            {
                case "inspect": Inspect(true); return;
                case "pause": TogglePause(); return;
                case "stop": Cancel(); return;
                case "app": reply = Lang.T("Sei in ", "You’re in ") + app + "."; break;
                case "hello": reply = Lang.T("Ciao, ti sento! Sono Lucy.", "Hi, I can hear you! I’m Lucy."); break;
                case "help": reply = Lang.T("Chiedimi che tasto è, oppure dove sei.", "Ask me what button this is or where you are."); break;
                default: reply = Lang.T("Non ho capito. Prova a dire che tasto è.", "I didn’t catch that. Try asking what button this is."); break;
            }
            overlay.Message("LUCY", app, reply, Lang.T("Voce locale", "Offline speech"), 7);
            voice.Speak(reply, true);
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
