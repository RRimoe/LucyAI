using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("LucyAI")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyInformationalVersion("0.1.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace LucyAI
{
    internal sealed class Program : IDisposable
    {
        private const int InspectKey = 1, PauseKey = 2;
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
        private readonly bool canInspect, canPause;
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
                    MessageBox.Show("Lucy è già aperta. Cercala vicino all’orologio.", "LucyAI");
                    return;
                }
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                using (var program = new Program()) application.Run();
            }
        }

        internal Program()
        {
            source = HwndSource.FromHwnd(overlay.Handle);
            source.AddHook(HotKey);
            source.AddHook(BlockAccidentalClose);
            canInspect = Native.RegisterHotKey(overlay.Handle, InspectKey, CtrlAltNoRepeat, 'L');
            canPause = Native.RegisterHotKey(overlay.Handle, PauseKey, CtrlAltNoRepeat, 'P');
            pauseItem = new Forms.MenuItem("", delegate { TogglePause(); });
            inspectItem = new Forms.MenuItem("Ispeziona tra 3 secondi", delegate {
                delay.Stop();
                delay.Start();
            });
            var corner = new Forms.MenuItem("Posiziona in alto a destra", delegate(object sender, EventArgs e) {
                top = !top;
                ((Forms.MenuItem)sender).Checked = top;
                overlay.Dock(session.Window, top);
            });
            var menu = new Forms.ContextMenu(new[] {
                new Forms.MenuItem("LucyAI   ·   0.1.0") { Enabled = false },
                new Forms.MenuItem("-"), inspectItem, pauseItem, corner,
                new Forms.MenuItem("-"),
                new Forms.MenuItem("Esci", delegate { Dispose(); Application.Current.Shutdown(); })
            });
            tray = new Forms.NotifyIcon { Icon = overlay.MakeIcon(), ContextMenu = menu, Visible = true };
            tray.DoubleClick += delegate { TogglePause(); };
            delay.Interval = TimeSpan.FromSeconds(3);
            delay.Tick += delegate { delay.Stop(); Inspect(); };
            focusCallback = OnFocus;
            refresh.Interval = TimeSpan.FromSeconds(2);
            refresh.Tick += delegate { Sync(false); };
            Resume();
            overlay.Message("LUCYAI  /  0.1", "Ciao, sono Lucy!",
                canInspect ? "Punta un pulsante e premi Ctrl + Alt + L per riconoscerlo."
                           : "Scorciatoia occupata. Usa Ispeziona dal menu vicino all’orologio.",
                canPause ? "Ctrl + Alt + P    ·    Pausa" : "Pausa dal menu di Lucy", 9);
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
            session.Focus(hwnd);
            overlay.Clear();
            app = Desktop.AppName(hwnd);
            overlay.Update(app, false);
            overlay.Dock(hwnd, top);
        }

        private void Resume()
        {
            session.SetPaused(false);
            pauseItem.Text = canPause ? "Pausa    Ctrl+Alt+P" : "Pausa";
            tray.Text = canInspect ? "LucyAI · Ctrl+Alt+L per ispezionare" : "LucyAI · Ispeziona dal menu";
            inspectItem.Enabled = true;
            hook = Native.SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero,
                                          focusCallback, 0, 0, 0);
            if (hook == IntPtr.Zero) refresh.Start();
            Sync(true);
        }

        private void StopWatching()
        {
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
            pauseItem.Text = canPause ? "Riprendi    Ctrl+Alt+P" : "Riprendi";
            inspectItem.Enabled = false;
            tray.Text = "LucyAI · In pausa";
            overlay.Update("", true);
        }

        private void Inspect()
        {
            if (disposed || session.Paused) return;
            Sync(false);
            var hwnd = session.Window;
            var pid = Desktop.ProcessId(hwnd);
            if (hwnd == IntPtr.Zero || pid == 0) return;
            var position = Forms.Cursor.Position;
            var pointer = new Point(position.X, position.Y);
            var monitor = Forms.Screen.FromPoint(position).Bounds;
            var request = session.Next();
            var title = Desktop.Title(hwnd);
            if (title.Length == 0) title = app;
            overlay.Message("FINESTRA ATTIVA", app, title, "Cerco il controllo…", 3);
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                overlay.Message("FINESTRA ATTIVA", app, title, "Controllo occupato. Riprova.", 4);
                return;
            }
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timeout.Tick += delegate {
                timeout.Stop();
                if (disposed || !session.Accept(request, Native.GetForegroundWindow())) return;
                session.Next();
                overlay.Message("FINESTRA ATTIVA", app, title, "L’app non risponde alla lettura", 4);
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
                    string hint = "Controllo non disponibile";
                    if (target != null && !String.IsNullOrEmpty(target.Role))
                        hint = target.Role + (String.IsNullOrEmpty(target.Label) ? "" : "  ·  " + target.Label);
                    overlay.Message("FINESTRA ATTIVA", app, title, hint, 6);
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
