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
        public static void Main(string[] args)
        {
            if (args.Length != 0 && args[0] == "--decision")
            {
                DecisionTests.Run(Check);
                DecisionTests.Measure(args);
                VisionTests.Read(System.IO.Path.GetFullPath(args.Length > 1 ? args[1] : "."), Check);
                return;
            }
            if (args.Length != 0 && args[0] == "--learn")
            {
                LearnTests.Run(Check);
                if (args.Length == 2 && args[1] == "--live") LearnTests.Live(Check);
                return;
            }
            if (args.Length > 1 && args[0] == "--plans")
            {
                PlanTests.Run(Check);
                PlanTests.Measure(args);
                return;
            }
            if (args.Length > 1 && args[0] == "--ears") { EarsTests.Run(Check); EarsTests.Measure(args, Check); return; }
            if (args.Length > 1 && args[0] == "--mic") { PerchTests.Mic(args[1], Check); return; }
            if (args.Length > 1 && args[0] == "--shots") { PerchTests.Shots(args[1]); return; }
            if (args.Length > 1 && args[0] == "--engine") { EngineTests.Measure(args[1]); return; }
            if (args.Length > 1 && args[0] == "--mails") { PlanTests.MeasureMails(args); return; }
            if (args.Length > 1 && args[0] == "--decide")
            {
                DecisionPlanTests.Run(Check);
                DecisionPlanTests.Measure(args);
                return;
            }
            if (args.Length > 2 && args[0] == "--tools")
            {
                ServersTests.Run(Check);
                ServersTests.Measure(args);
                return;
            }
            if (args.Length > 1 && args[0] == "--app") { AppTests.Run(Check, args[1]); if (args[1] == "all") AppTests.Lucy(Check); Console.WriteLine("{0} checks passed", passed); return; }
            if (args.Length > 1 && args[0] == "--app-choice") { AppTests.Measure(args[1]); return; }
            if (args.Length > 1 && args[0] == "--app-shots") { AppTests.Shots(args[1], args.Length > 2 ? args[2] : "all"); return; }
            DesktopChecks();
        }

        private static void DesktopChecks()
        {
            DecisionTests.Run(Check);
            LearnTests.Run(Check);
            PlanTests.Run(Check);
            DecisionPlanTests.Run(Check);
            ReachTests.Run(Check);
            ServersTests.Run(Check);
            ServersTests.Programs(Check);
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
            for (int digit = 0; digit < 10; digit++)
                Check(Desktop.CommandLabel(ControlType.Button, false, "num" + digit + "Button", "localized") ==
                    digit.ToString(), "Calculator button " + digit);
            Check(Desktop.CommandLabel(ControlType.Button, false, "newTab", "Nuova scheda") == "Nuova scheda",
                "Chrome named button");
            Check(Desktop.CommandLabel(ControlType.Button, false, "home", "Home") == "Home", "Home");
            Check(Desktop.CommandLabel(ControlType.Button, true, "num7Button", "7") == "", "protected digit");
            Check(Desktop.CommandLabel(ControlType.Edit, false, "num7Button", "7") == "", "not a button");
            Lang.English = false;
            Check(SpeechText.Describe(new Target { Role = "Pulsante", Label = "7" }) == "Pulsante sette.",
                "speak digit in Italian");
            Check(SpeechText.Command("Lucy, che tasto è?") == "inspect", "request inspection");
            Check(SpeechText.Command("Che cos’è?") == "inspect", "spoken apostrophe");
            Check(SpeechText.Command("Dove sono?") == "app", "request app");
            Check(SpeechText.Command("Ciao Lucy!") == "hello", "greeting");
            Check(SpeechText.Command("Ehi Lucy, basta!") == "stop", "stop");
            Check(SpeechText.Command("Vai in pausa") == "pause", "pause");
            Check(SpeechText.Command("non andare in pausa") == "unknown", "no substring commands");
            // 0.4: "apri …" is an explicit action intent; whether it runs is decided by the mode gate.
            Check(SpeechText.Command("apri il browser") == "open", "open is an explicit action request");
            Check(SpeechText.Command("non aprire il browser") == "unknown", "no substring actions");
            Check(Lang.Primary == "if_sara", "Italian voice");
            Lang.English = true;
            Check(Lang.Primary == "af_heart", "English voice");
            Check(SpeechText.Command("Hello Lucy, what am I pointing at?") == "inspect", "English ASR");
            Check(SpeechText.Command("What’s this?") == "inspect", "English apostrophe");
            Check(SpeechText.Command("What button is this?") == "inspect", "English inspection");
            Check(SpeechText.Command("Where am I?") == "app", "English foreground");
            Check(SpeechText.Command("Hey Lucy, stop talking.") == "stop", "English stop");
            Check(SpeechText.Command("Don't pause") == "unknown", "English negation");
            Check(SpeechText.Describe(new Target { Role = Desktop.Role(ControlType.Button, "Pulsante"),
                Label = "7" }) == "Button seven.", "English spoken number and role");
            var monitor = new System.Drawing.Rectangle(-1920, 0, 1920, 1080);
            var point = new Point(-70, 50);
            Check(Target.CanMark(new Rect(-90, 40, 60, 20), point, monitor), "negative coordinates");
            Check(!Target.CanMark(new Rect(-1920, 0, 1920, 1080), point, monitor), "skip large surfaces");
            Check(!Target.CanMark(Rect.Empty, point, monitor), "skip empty rect");
            Check(!Target.CanMark(new Rect(0, 0, 70, 80), point, monitor), "skip moved target");
            GuideTests.Run(Check);
            ActionTests.Run(Check);
            SettingsTests.Run(Check);
            MemoryTests.Run(Check);
            VisionTests.Run(Check);
            MissionTests.Run(Check);
            McpTests.Run(Check);
            HandsTests.Run(Check);
            TasksTests.Run(Check);
            ChatTests.Run(Check);
            PerchTests.Run(Check);
            EarsTests.Run(Check);
            BrainTests.Run(Check);
            BackgroundTests.Run(Check);
            SpeedTests.Run(Check);
            HardwareTests.Run(Check);
            ModelChoiceTests.Run(Check);
            EngineTests.Run(Check);
            WhyTests.Run(Check); // 1.1 why
            SensorsTests.Run(Check);
            FilesTests.Run(Check); // 1.2 files
            WebTests.Run(Check); // 1.2 web
            FactsTests.Run(Check); // 1.2 memory

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var hud = new Overlay();
            using (var icon = hud.MakeIcon()) Check(icon.Width > 0, "tray icon");
            hud.Update("test", false);
            var spot = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            double dpi;
            var figure = hud.Measure(spot, out dpi);
            hud.Place(new System.Drawing.Rectangle(spot.Right - figure.Width - 12, spot.Bottom - figure.Height - 12, figure.Width, figure.Height), true);
            hud.Message("TEST", "LucyAI", "Finestra", "Pulsante", 1);
            hud.Mark(new Rect(100, 100, 100, 40));
            var style = Native.GetWindowLong(hud.Handle, -20);
            Check((style & 0x08000020) == 0x08000000, "the character takes clicks and never the keyboard");
            Check((Native.GetWindowLong(hud.SpeechHandle, -20) & 0x08000020) == 0x08000020, "bubble: click through and no activation");
            hud.Through(true);
            Check((Native.GetWindowLong(hud.Handle, -20) & 0x20) == 0x20, "the character lets Lucy's own clicks through");
            hud.Through(false);
            Check((Native.GetWindowLong(hud.Handle, -20) & 0x20) == 0, "the character takes clicks again");
            hud.Audio("listening");
            hud.Audio("speaking");
            hud.Audio(null);
            hud.Clear();
            hud.Update("", true);
            hud.Close();
            AppTests.Run(Check, "all");
            AppTests.Lucy(Check);
            ChatTests.Smoke(Check);
            PerchTests.Smoke(Check);
            using (var desktop = new Program())
            {
                PerchTests.Menu(desktop, Check);
                // A real, local UIA provider. Pump messages on the UI thread while
                // the worker queries the button, without moving the system cursor.
                var button = new Button { Content = "Lucy test" };
                AutomationProperties.SetAutomationId(button, "LucyTestButton");
                var digitButton = new Button { Content = new TextBlock { Text = "7" } };
                AutomationProperties.SetAutomationId(digitButton, "num7Button");
                AutomationProperties.SetName(digitButton, "Seven");
                var pad = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
                pad.Children.Add(button);
                pad.Children.Add(digitButton);
                var fixture = new Window {
                    Width = 260, Height = 135, Top = 12, Left = 12, Topmost = true,
                    Content = pad, Title = "LucyAI fixture", WindowStartupLocation = WindowStartupLocation.Manual
                };
                fixture.Show();
                fixture.UpdateLayout();
                var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                var digitCenter = digitButton.PointToScreen(new Point(
                    digitButton.ActualWidth / 2, digitButton.ActualHeight / 2));
                var pid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                var frame = new DispatcherFrame();
                var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                limit.Tick += delegate { frame.Continue = false; };
                limit.Start();
                var handle = new WindowInteropHelper(fixture).Handle;
                var probe = Task.Run(delegate {
                    var window = AutomationElement.FromHandle(handle);
                    var command = window.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "LucyTestButton"));
                    var direct = Desktop.Resolve(command, pid);
                    Console.WriteLine("Fixture at {0}, UIA role {1}, bounds {2}", center,
                        direct == null ? "missing" : direct.Role, direct == null ? Rect.Empty : direct.Bounds);
                    Check(direct != null && direct.Label == "Lucy test" && direct.Bounds.Contains(center),
                        "resolve the fixture button by automation ID");
                    Check(Desktop.Resolve(command, pid + 1, handle) == null, "reject unrelated process");
                    var digitHit = Desktop.Inspect(digitCenter, pid, handle);
                    Check(digitHit != null && digitHit.Label == "7" && digitHit.Bounds.Contains(digitCenter),
                        "resolve nested Calculator-style digit by pointer on a live WPF button");
                    return Desktop.Inspect(center, pid, handle);
                });
                probe.ContinueWith(delegate(Task<Target> done) {
                    fixture.Dispatcher.BeginInvoke(new Action(delegate { frame.Continue = false; }));
                });
                Dispatcher.PushFrame(frame);
                limit.Stop();
                Check(probe.IsCompleted, "desktop started and UIA probe completed");
                Check(probe.Result != null && probe.Result.Label == "Lucy test" &&
                    probe.Result.Bounds.Contains(center), "find live WPF button at screen coordinates and verify bounds");
                fixture.Close();
            }
            app.Shutdown();
            Console.WriteLine("{0} checks passed", passed);
        }
    }
}
