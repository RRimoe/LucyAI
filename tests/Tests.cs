using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace LucyAI
{
    internal static class Tests
    {
        private static int passed;
        private static void Check(bool success, string name)
        {
            if (!success) throw new Exception(name);
            Console.WriteLine("OK  " + name);
            passed++;
        }

        [STAThread]
        public static void Main()
        {
            var a = new IntPtr(7);
            var b = new IntPtr(8);
            var state = new Session();
            state.Focus(a);
            long request = state.Next();
            Check(state.Accept(request, a), "current request");
            Check(!state.Accept(request, b), "foreground changed before callback");
            state.Focus(b);
            state.Focus(a);
            Check(!state.Accept(request, a), "focus switched away and back");
            request = state.Next();
            state.Next();
            Check(!state.Accept(request, a), "newer result supersedes old one");
            request = state.Next();
            state.SetPaused(true);
            state.Focus(b);
            Check(state.Window == IntPtr.Zero && !state.Accept(request, a), "pause forgets focus");
            state.SetPaused(false);
            state.Focus(a);
            Check(!state.Accept(request, a), "no stale results after resume");
            Check(Target.MayName(ControlType.Button, false), "button label allowed");
            Check(!Target.MayName(ControlType.Button, true), "protected control blocked");
            Check(!Target.MayName(ControlType.Edit, false), "editor label blocked");
            Check(!Target.MayName(ControlType.Document, false), "document label blocked");
            Check(Target.Clean("  a\nb\t") == "a b", "single line");
            var monitor = new System.Drawing.Rectangle(-1920, 0, 1920, 1080);
            var point = new Point(-70, 50);
            Check(Target.CanMark(new Rect(-90, 40, 60, 20), point, monitor), "negative coordinates");
            Check(!Target.CanMark(new Rect(-1920, 0, 1920, 1080), point, monitor), "skip large surfaces");
            Check(!Target.CanMark(Rect.Empty, point, monitor), "skip empty rect");
            Check(!Target.CanMark(new Rect(0, 0, 70, 80), point, monitor), "skip moved target");

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var hud = new Overlay();
            using (var icon = hud.MakeIcon()) Check(icon.Width > 0, "tray icon");
            hud.Update("test", false);
            hud.Dock(IntPtr.Zero, false);
            hud.Message("TEST", "LucyAI", "Finestra", "Pulsante", 1);
            hud.Mark(new Rect(100, 100, 100, 40));
            var style = Native.GetWindowLong(hud.Handle, -20);
            Check((style & 0x08000020) == 0x08000020, "click through and no activation");
            hud.Clear();
            hud.Update("", true);
            hud.Close();
            using (var desktop = new Program())
            {
                // A real, local UIA provider. Pump messages on the UI thread while
                // the worker queries the button, without moving the system cursor.
                var button = new Button { Content = "Lucy test" };
                var fixture = new Window {
                    Width = 260, Height = 135, Top = 12, Left = 12, Topmost = true,
                    Content = button, Title = "LucyAI fixture", WindowStartupLocation = WindowStartupLocation.Manual
                };
                fixture.Show();
                fixture.UpdateLayout();
                var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                var pid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                var frame = new DispatcherFrame();
                var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                limit.Tick += delegate { frame.Continue = false; };
                limit.Start();
                var handle = new WindowInteropHelper(fixture).Handle;
                var probe = Task.Run(delegate {
                    var window = AutomationElement.FromHandle(handle);
                    var command = window.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    var direct = Desktop.Resolve(command, pid);
                    Console.WriteLine("Fixture at {0}, UIA role {1}, bounds {2}", center,
                        direct == null ? "missing" : direct.Role, direct == null ? Rect.Empty : direct.Bounds);
                    var hit = Desktop.Inspect(center, pid);
                    Console.WriteLine("Point lookup: {0}", hit == null ? "unavailable" : hit.Role);
                    // Hosted services may run on a non-interactive window station.
                    if (!Environment.UserInteractive) return direct;
                    return hit;
                });
                probe.ContinueWith(delegate(Task<Target> done) {
                    fixture.Dispatcher.BeginInvoke(new Action(delegate { frame.Continue = false; }));
                });
                Dispatcher.PushFrame(frame);
                limit.Stop();
                Check(probe.IsCompleted, "desktop started and UIA probe completed");
                Check(probe.Result != null && probe.Result.Label == "Lucy test" &&
                    probe.Result.Bounds.Contains(center), "read live WPF button and bounds");
                fixture.Close();
            }
            app.Shutdown();
            Console.WriteLine("{0} checks passed", passed);
        }
    }
}
