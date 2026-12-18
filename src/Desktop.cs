using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    internal static class Native
    {
        internal delegate void FocusEvent(IntPtr hook, uint type, IntPtr hwnd,
            int objectId, int childId, uint threadId, uint time);

        [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(
            uint first, uint last, IntPtr module, FocusEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowText(IntPtr hwnd, StringBuilder buffer, int size);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr hwnd, int index, int style);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,
            int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] internal static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
    }

    internal sealed class Target
    {
        internal string Role;
        internal string Label;
        internal Rect Bounds;

        // Only expose the accessible name of command-like controls. Never read ValuePattern,
        // document text, or the accessible name of a field, password or generic container.
        internal static bool MayName(ControlType type, bool password)
        {
            return !password && (type == ControlType.Button || type == ControlType.MenuItem ||
                type == ControlType.TabItem || type == ControlType.CheckBox ||
                type == ControlType.RadioButton || type == ControlType.Hyperlink ||
                type == ControlType.SplitButton);
        }

        internal static string Clean(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            return value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
        }

        internal static bool CanMark(Rect box, Point pointer, System.Drawing.Rectangle monitor)
        {
            return !box.IsEmpty && box.Width >= 3 && box.Height >= 3 &&
                box.Contains(pointer) && box.Width <= monitor.Width && box.Height <= monitor.Height &&
                box.Width * box.Height < (double)monitor.Width * monitor.Height * .65;
        }
    }

    internal static class Desktop
    {
        internal static uint ProcessId(IntPtr hwnd)
        {
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            return pid;
        }

        internal static string AppName(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "Desktop";
            try
            {
                using (var app = Process.GetProcessById((int)ProcessId(hwnd)))
                    return app.ProcessName;
            }
            catch (ArgumentException) { return "Desktop"; }
            catch (InvalidOperationException) { return "Desktop"; }
            catch (System.ComponentModel.Win32Exception) { return Lang.T("App protetta", "Protected app"); }
        }

        internal static string Title(IntPtr hwnd)
        {
            var title = new StringBuilder(512);
            Native.GetWindowText(hwnd, title, title.Capacity);
            return Target.Clean(title.ToString());
        }

        internal static string CommandLabel(ControlType type, bool password, string id, string name)
        {
            if (!Target.MayName(type, password)) return "";
            // Windows Calculator localizes the spoken name but uses num0Button ... num9Button.
            if (type == ControlType.Button && id != null && id.Length == 10 &&
                id.StartsWith("num", StringComparison.OrdinalIgnoreCase) &&
                id.EndsWith("Button", StringComparison.OrdinalIgnoreCase) &&
                id[3] >= '0' && id[3] <= '9') return id[3].ToString();
            return Target.Clean(name);
        }

        internal static string Role(ControlType type, string fallback)
        {
            if (type == ControlType.Button) return Lang.T("Pulsante", "Button");
            if (type == ControlType.MenuItem) return Lang.T("Voce di menu", "Menu item");
            if (type == ControlType.TabItem) return Lang.T("Scheda", "Tab");
            if (type == ControlType.CheckBox) return Lang.T("Casella di controllo", "Checkbox");
            if (type == ControlType.RadioButton) return Lang.T("Pulsante di opzione", "Radio button");
            if (type == ControlType.Hyperlink) return Lang.T("Collegamento", "Link");
            if (type == ControlType.SplitButton) return Lang.T("Pulsante diviso", "Split button");
            if (type == ControlType.ListItem) return Lang.T("Elemento dell’elenco", "List item");
            if (type == ControlType.TreeItem) return Lang.T("Elemento dell’albero", "Tree item");
            if (type == ControlType.Text) return Lang.T("Testo", "Text");
            if (type == ControlType.Edit) return Lang.T("Campo di testo", "Text field");
            if (type == ControlType.Document) return Lang.T("Documento", "Document");
            if (type == ControlType.Image) return Lang.T("Immagine", "Image");
            if (type == ControlType.Window) return Lang.T("Finestra", "Window");
            return Target.Clean(fallback);
        }

        // A packaged app can own the control while a different process hosts its frame.
        // Require an actual child HWND belonging to the provider, never just overlapping bounds.
        internal static bool Hosted(AutomationElement element, IntPtr frame, int provider)
        {
            if (frame == IntPtr.Zero || provider <= 0) return false;
            for (int i = 0; i < 24 && element != null; i++)
            {
                var info = element.Current;
                if (info.ProcessId != provider || info.IsPassword) break;
                if (info.NativeWindowHandle != 0)
                {
                    var child = new IntPtr(info.NativeWindowHandle);
                    return ProcessId(child) == (uint)provider && Native.IsChild(frame, child);
                }
                element = TreeWalker.RawViewWalker.GetParent(element);
            }
            return false;
        }

        // UI Automation provider calls can block. Only call this on an MTA worker.
        internal static Target Inspect(Point pointer, uint pid, IntPtr frame = default(IntPtr))
        {
            return Resolve(AutomationElement.FromPoint(pointer), pid, frame);
        }

        internal static Target Resolve(AutomationElement element, uint pid, IntPtr frame = default(IntPtr))
        {
            if (element == null || pid == 0) return null;
            int provider = element.Current.ProcessId;
            if (provider != (int)pid && (ProcessId(frame) != pid || !Hosted(element, frame, provider)))
                return null;
            var candidate = element;
            for (int depth = 0; depth < 10 && candidate != null; depth++)
            {
                var current = candidate.Current;
                if (current.ProcessId != provider) break;
                if (current.IsPassword) return new Target { Role = Lang.T("Campo protetto", "Protected field"), Bounds = Rect.Empty };
                var type = current.ControlType;
                if (Target.MayName(type, false))
                {
                    string label = CommandLabel(type, false, current.AutomationId, current.Name);
                    return new Target {
                        Role = Role(type, current.LocalizedControlType),
                        Label = label, Bounds = current.BoundingRectangle
                    };
                }
                if (type != ControlType.Text && type != ControlType.Image && type != ControlType.Group &&
                    type != ControlType.Custom && type != ControlType.Pane) break;
                candidate = TreeWalker.RawViewWalker.GetParent(candidate);
            }
            return new Target {
                Role = Role(element.Current.ControlType, element.Current.LocalizedControlType),
                Label = "", Bounds = element.Current.BoundingRectangle
            };
        }
    }

    // Only the most recent request in the same foreground window may update the overlay.
    internal sealed class Session
    {
        internal bool Paused { get; private set; }
        internal IntPtr Window { get; private set; }
        internal long Revision { get; private set; }
        // Changes only when the watched window changes, unlike Revision which every request bumps.
        internal long Epoch { get; private set; }

        internal void Focus(IntPtr window)
        {
            if (Paused || window == Window) return;
            Window = window;
            Revision++;
            Epoch++;
        }

        internal void SetPaused(bool paused)
        {
            Paused = paused;
            Window = IntPtr.Zero;
            Revision++;
            Epoch++;
        }

        internal long Next() { return ++Revision; }
        internal bool Accept(long request, IntPtr foreground)
        {
            return !Paused && request == Revision && Window != IntPtr.Zero && foreground == Window;
        }
    }
}
