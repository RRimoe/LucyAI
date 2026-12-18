using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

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
            app.Shutdown();
            Console.WriteLine("{0} checks passed", passed);
        }
    }
}
