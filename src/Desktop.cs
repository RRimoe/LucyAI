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
        [DllImport("user32.dll")] internal static extern bool DestroyIcon(IntPtr icon);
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
            catch (System.ComponentModel.Win32Exception) { return "App protetta"; }
        }

        internal static string Title(IntPtr hwnd)
        {
            var title = new StringBuilder(512);
            Native.GetWindowText(hwnd, title, title.Capacity);
            return Target.Clean(title.ToString());
        }

        // UI Automation provider calls can block. Only call this on an MTA worker.
        internal static Target Inspect(Point pointer, uint pid)
        {
            var element = AutomationElement.FromPoint(pointer);
            if (element == null || element.Current.ProcessId != (int)pid) return null;
            var info = element.Current;
            if (info.IsPassword) return new Target { Role = "Campo protetto", Bounds = Rect.Empty };
            return new Target {
                Role = Target.Clean(info.LocalizedControlType),
                Label = Target.MayName(info.ControlType, false) ? Target.Clean(info.Name) : "",
                Bounds = info.BoundingRectangle
            };
        }
    }

    // Only the most recent request in the same foreground window may update the overlay.
    internal sealed class Session
    {
        internal bool Paused { get; private set; }
        internal IntPtr Window { get; private set; }
        internal long Revision { get; private set; }

        internal void Focus(IntPtr window)
        {
            if (Paused || window == Window) return;
            Window = window;
            Revision++;
        }

        internal void SetPaused(bool paused)
        {
            Paused = paused;
            Window = IntPtr.Zero;
            Revision++;
        }

        internal long Next() { return ++Revision; }
        internal bool Accept(long request, IntPtr foreground)
        {
            return !Paused && request == Revision && Window != IntPtr.Zero && foreground == Window;
        }
    }
}
