using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace LucyAI
{
    // Observe only answers, Guide me highlights and waits (0.3 behaviour), Act may execute.
    internal enum Mode { Observe, Guide, Act }

    // The closed set of things Lucy can do. Type sends the given text as characters and Keys one
    // combination of Keys.Allowed (1.0), never into a console or terminal: nothing runs a command line.
    internal enum Verb { Invoke, Focus, Minimize, Maximize, Restore, Close, Switch, ScrollUp, ScrollDown, Back, Copy, VolumeUp, VolumeDown, Mute, Open, Type, Keys }

    // Tell: Guide me explains what to type or press, and the user does it (1.0).
    internal enum Gate { Describe, Highlight, AskAct, Confirm, Execute, Tell }

    // One planned action, bound to the foreground window it was planned for.
    internal sealed class Plan
    {
        internal Verb Verb;
        internal Mode Mode;
        internal IntPtr Window;
        internal uint Pid;
        internal string App = "";
        internal Element Element;      // Invoke: a control from the snapshot of Window.
        internal bool Ask;             // The model chose the control from other words: the user confirms it first.
        internal string Label = "";    // What the user hears: control, app or shortcut name.
        internal string Launch = "";   // Open: a Start Menu .lnk or a fixed packaged-app id, never typed text.
        internal IntPtr Destination;   // Switch / Focus.
        internal uint DestinationPid;
        internal string Text = "";     // Type: the text, "\t" = Tab, "\n" = Enter. Never logged; Element = the field, if any.
        internal bool Mail;            // Type: a mail Lucy wrote for this task, longer than ordinary text.
        internal string Keys = "";     // Keys: one entry of Keys.Allowed.
        internal Reason Why;           // 1.1 why: who asked and how, appended to the log line (Why.cs).
    }

    internal static class Actions
    {
        internal const int QuietMs = 400, ConfirmSeconds = 10;

        internal static string Key(Mode mode)
        {
            return mode == Mode.Observe ? "observe" : mode == Mode.Act ? "act" : "guide";
        }

        // Accepts "observe" and "mode-observe"; null when unknown.
        internal static Mode? ParseMode(string text)
        {
            if (text == null) return null;
            if (text.StartsWith("mode-", StringComparison.Ordinal)) text = text.Substring(5);
            switch (text)
            {
                case "observe": return Mode.Observe;
                case "guide": return Mode.Guide;
                case "act": return Mode.Act;
                default: return null;
            }
        }

        internal static bool FromIntent(Intent intent, out Verb verb)
        {
            verb = Verb.Invoke;
            switch (intent.Kind)
            {
                case "click": verb = Verb.Invoke; return true;
                case "open": verb = Verb.Open; return true;
                case "switch": verb = Verb.Switch; return true;
                case "type": verb = Verb.Type; return true;
                case "keys": verb = Verb.Keys; return true;
                case "do": break;
                default: return false;
            }
            switch (intent.Argument)
            {
                case "minimize": verb = Verb.Minimize; return true;
                case "maximize": verb = Verb.Maximize; return true;
                case "restore": verb = Verb.Restore; return true;
                case "close": verb = Verb.Close; return true;
                case "scroll-up": verb = Verb.ScrollUp; return true;
                case "scroll-down": verb = Verb.ScrollDown; return true;
                case "back": verb = Verb.Back; return true;
                case "copy": verb = Verb.Copy; return true;
                case "volume-up": verb = Verb.VolumeUp; return true;
                case "volume-down": verb = Verb.VolumeDown; return true;
                case "mute": verb = Verb.Mute; return true;
                default: return false;
            }
        }

        // Words that commit, spend, publish, destroy or sign out. Whole words only, so "Cancel"
        // (annulla) or "Postazione" stay harmless while "Cancella" or "Post" ask first.
        private static readonly HashSet<string> Risky = new HashSet<string>(StringComparer.Ordinal) {
            "invia", "inviare", "invio", "send", "sending", "inoltra", "forward", "rispondi", "reply", "submit",
            "elimina", "eliminare", "cancella", "cancellare", "delete", "remove", "rimuovi", "erase", "wipe",
            "svuota", "empty", "scarta", "discard", "sovrascrivi", "overwrite", "formatta", "format",
            "acquista", "acquistare", "compra", "comprare", "buy", "purchase", "checkout", "paga", "pagare",
            "pay", "payment", "pagamento", "ordina", "order", "bonifico", "transfer", "trasferisci", "abbonati",
            "subscribe", "pubblica", "pubblicare", "publish", "post", "condividi", "share", "esci", "logout",
            "signout", "disconnetti", "disconnect", "disinstalla", "uninstall", "reimposta", "reset"
        };
        private static readonly string[] RiskyPhrases = {
            "sign out", "log out", "log off", "non salvare", "don t save", "dont save", "conferma pagamento",
            "confirm payment", "place order", "empty trash", "svuota cestino"
        };

        internal static bool Sensitive(string name)
        {
            string text = Intent.Normalize(name);
            if (text.Length == 0) return false;
            foreach (string word in text.Split(' '))
                if (Risky.Contains(word)) return true;
            string padded = " " + text + " ";
            foreach (string phrase in RiskyPhrases)
                if (padded.Contains(" " + phrase + " ")) return true;
            return false;
        }

        internal static bool Sensitive(Plan plan)
        {
            return plan.Verb == Verb.Close || (plan.Verb == Verb.Invoke && plan.Element != null && Sensitive(plan.Element.Name));
        }

        // The mode decision table. Observe never acts; Guide me points at controls and explains the
        // rest; Act executes, asking first for anything sensitive.
        internal static Gate Decide(Mode mode, Verb verb, bool sensitive)
        {
            if (mode == Mode.Observe) return Gate.Describe;
            if (mode == Mode.Guide) return verb == Verb.Invoke ? Gate.Highlight : verb == Verb.Type || verb == Verb.Keys ? Gate.Tell : Gate.AskAct;
            return sensitive ? Gate.Confirm : Gate.Execute;
        }

        // Hard refusals, whatever the mode. elevated: null when Windows would not tell us.
        internal static string Refusal(bool own, bool? elevated, bool selfElevated, bool password)
        {
            if (own) return "refused:own";
            if (password) return "refused:password";
            if (!selfElevated && elevated != false) return elevated == true ? "refused:elevated" : "refused:protected";
            return null;
        }

        // Physical input wins. GetLastInputInfo also counts Lucy's own SendInput, so input that
        // arrived just after Lucy injected some is attributed to Lucy. Tick counts wrap: unsigned math.
        internal static bool UserActive(uint lastInput, uint now, uint injected, int quietMs)
        {
            unchecked
            {
                if (now - lastInput >= (uint)quietMs) return false;
                return injected == 0 || lastInput - injected > 300u;
            }
        }

        // Terminals treat Ctrl+C as "interrupt the running program".
        internal static bool Terminal(string windowClass, string process)
        {
            string c = windowClass ?? "", p = (process ?? "").ToLowerInvariant();
            return c == "ConsoleWindowClass" || c == "CASCADIA_HOSTING_WINDOW_CLASS" || c == "mintty" || c == "PuTTY" ||
                p == "windowsterminal" || p == "cmd" || p == "powershell" || p == "pwsh" || p == "conhost" ||
                p == "wt" || p == "putty" || p == "mintty";
        }

        // SendInput absolute coordinates: 0..65535 across the virtual desktop.
        internal static int Absolute(int pixel, int origin, int size)
        {
            if (size <= 1) return 0;
            long value = ((long)(pixel - origin) * 65535 + (size - 1) / 2) / (size - 1);
            return (int)Math.Max(0, Math.Min(65535, value));
        }

        // Indices of the best names for a spoken target, reusing the Guide me matcher.
        internal static List<int> Best(IList<string> names, string spoken)
        {
            var elements = new List<Element>();
            for (int i = 0; i < names.Count; i++)
                elements.Add(new Element { Id = i.ToString(CultureInfo.InvariantCulture), Kind = "button", Type = ControlType.Button,
                                           Name = names[i] ?? "", Enabled = true, Bounds = new Rect(0, 0, 10, 10) });
            var result = new List<int>();
            foreach (var element in Intent.Choose(Intent.Rank(elements, spoken)))
                result.Add(Int32.Parse(element.Id, CultureInfo.InvariantCulture));
            return result;
        }

        // Shortcuts that uninstall or set things up are never offered.
        internal static bool Offered(string shortcutName)
        {
            foreach (string word in Intent.Normalize(shortcutName).Split(' '))
                if (word.StartsWith("uninstall", StringComparison.Ordinal) || word.StartsWith("disinstall", StringComparison.Ordinal) ||
                    word.StartsWith("setup", StringComparison.Ordinal) || word.StartsWith("install", StringComparison.Ordinal) ||
                    word == "remove" || word == "rimuovi") return false;
            return true;
        }

        // Only a .lnk inside one of the Start Menu folders, or one of the fixed built-in app ids.
        internal static bool Launchable(string launch, IList<string> roots)
        {
            if (String.IsNullOrEmpty(launch)) return false;
            foreach (var app in Shortcuts.Packaged)
                if (launch == "shell:AppsFolder\\" + app[0]) return true;
            if (!launch.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || launch.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            string full;
            try { full = Path.GetFullPath(launch); }
            catch (Exception) { return false; }
            foreach (string root in roots)
            {
                if (String.IsNullOrEmpty(root)) continue;
                string prefix = root.TrimEnd('\\', '/') + "\\";
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // One log line. Only labels Lucy already shows on screen: never typed text or field values.
        internal static string LogLine(DateTime utc, Mode mode, Verb verb, string app, string role, string name, string outcome)
        {
            return utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "\t" +
                Key(mode) + "\t" + verb.ToString().ToLowerInvariant() + "\t" + Field(app, 60) + "\t" +
                Field((Field(role, 20) + " " + Field(name, 80)).Trim(), 101) + "\t" + Field(outcome, 40);
        }

        private static string Field(string value, int limit)
        {
            var plain = new StringBuilder();
            foreach (char c in value ?? "") plain.Append(Char.IsControl(c) || Char.IsWhiteSpace(c) ? ' ' : c);
            string clean = System.Text.RegularExpressions.Regex.Replace(plain.ToString(), " {2,}", " ").Trim();
            return clean.Length > limit ? clean.Substring(0, limit).TrimEnd() : clean;
        }

        // "press “Save”": used for Observe, Guide me and confirmation questions.
        internal static string Phrase(Verb verb, string label)
        {
            string quoted = Lang.T("«", "“") + Target.Clean(label) + Lang.T("»", "”");
            switch (verb)
            {
                case Verb.Invoke: return Lang.T("premere ", "press ") + quoted;
                case Verb.Open: return Lang.T("aprire ", "open ") + quoted;
                case Verb.Type: return Lang.T("scrivere ", "type ") + quoted;
                case Verb.Keys: return Lang.T("premere ", "press ") + Target.Clean(label);
                case Verb.Switch: case Verb.Focus: return Lang.T("passare a ", "switch to ") + quoted;
                case Verb.Minimize: return Lang.T("ridurre a icona la finestra", "minimize the window");
                case Verb.Maximize: return Lang.T("ingrandire la finestra", "maximize the window");
                case Verb.Restore: return Lang.T("ripristinare la finestra", "restore the window");
                case Verb.Close: return Lang.T("chiudere questa finestra", "close this window");
                case Verb.ScrollUp: return Lang.T("scorrere in su", "scroll up");
                case Verb.ScrollDown: return Lang.T("scorrere in giù", "scroll down");
                case Verb.Back: return Lang.T("tornare indietro", "go back");
                case Verb.Copy: return Lang.T("copiare la selezione", "copy the selection");
                case Verb.VolumeUp: return Lang.T("alzare il volume", "turn the volume up");
                case Verb.VolumeDown: return Lang.T("abbassare il volume", "turn the volume down");
                default: return Lang.T("attivare o togliere il muto", "toggle mute");
            }
        }

        internal static string Describe(Gate gate, Verb verb, string label)
        {
            string phrase = Phrase(verb, label);
            if (gate == Gate.Describe)
                return Lang.T("Sono in modalità Osserva, quindi non agisco. Altrimenti potrei ", "I’m in Observe mode, so I won’t act. Otherwise I could ") + phrase + ".";
            if (gate == Gate.Confirm)
                return Lang.T("Devo davvero ", "Should I really ") + phrase + Lang.T("? Dì «sì» entro 10 secondi.", "? Say “yes” within 10 seconds.");
            return Lang.T("Posso ", "I can ") + phrase + Lang.T(" in modalità Agisci. Dì «modalità agisci» o sceglila dal menu.",
                " in Act mode. Say “act mode” or choose it from the tray menu.");
        }

        // What Lucy says when an action ends. outcome is the same word written to the log.
        internal static string Report(Verb verb, string label, string outcome)
        {
            string quoted = Lang.T("«", "“") + Target.Clean(label) + Lang.T("»", "”");
            switch (outcome)
            {
                case "done":
                    switch (verb)
                    {
                        case Verb.Invoke: return Lang.T("Fatto: ho premuto ", "Done: I pressed ") + quoted + ".";
                        case Verb.Open: return Lang.T("Apro ", "Opening ") + quoted + ".";
                        case Verb.Switch: case Verb.Focus: return Lang.T("Eccoti in ", "Here you are in ") + quoted + ".";
                        case Verb.Close: return Lang.T("Finestra chiusa.", "Window closed.");
                        case Verb.Type: return Lang.T("Fatto, ho scritto.", "Done, I typed it.");
                        case Verb.Keys: return Lang.T("Fatto: ho premuto ", "Done: I pressed ") + Target.Clean(label) + ".";
                        default: return Lang.T("Fatto!", "Done!");
                    }
                case "clicked": return Lang.T("Ho cliccato ", "I clicked ") + quoted + ".";
                case "unverified":
                    if (verb == Verb.Close)
                        return Lang.T("La finestra è ancora aperta: forse l’app ti chiede qualcosa.", "The window is still open: the app may be asking you something.");
                    if (verb == Verb.Type)
                        return Lang.T("Ho scritto, ma nel campo non vedo il testo. Clicca nel punto giusto e chiedimelo di nuovo.", "I typed it, but I don’t see the text in the field. Click in the right place and ask me again.");
                    return Lang.T("Ho provato a ", "I tried to ") + Phrase(verb, label) + Lang.T(", ma non vedo il risultato.", ", but I can’t see the result.");
                case "aborted:foreground": return Lang.T("La finestra è cambiata, quindi mi sono fermata.", "The window changed, so I stopped.");
                case "aborted:input": return Lang.T("Stai usando mouse o tastiera: mi fermo, decidi tu.", "You’re using the mouse or keyboard, so I stopped.");
                case "refused:elevated": return Lang.T("Questa app è aperta come amministratore: per sicurezza non la tocco.", "This app runs as administrator, so for safety I won’t touch it.");
                case "refused:protected": return Lang.T("Questa app è protetta: per sicurezza non la tocco.", "This app is protected, so for safety I won’t touch it.");
                case "refused:own": return Lang.T("Non agisco sulle mie finestre.", "I don’t act on my own windows.");
                case "refused:password": return Lang.T("Non tocco i campi password.", "I don’t touch password fields.");
                case "refused:console": return Lang.T("Qui Invio esegue comandi: nei terminali non scrivo.", "Enter runs commands here, so I don’t type in terminals.");
                case "refused:field": return Lang.T("Lì non si può scrivere.", "That isn’t a place to type.");
                case "failed:focus": return Lang.T("Non so dove scrivere: clicca nel punto giusto e riprova.", "I can’t tell where to type: click in the right place and try again.");
                case "refused:terminal": return Lang.T("Nel terminale Ctrl+C ferma i programmi: non lo premo.", "In a terminal Ctrl+C stops programs, so I won’t press it.");
                case "refused:covered": return Lang.T("Qualcosa copre il controllo: non clicco.", "Something covers the control, so I won’t click.");
                case "refused:disabled": return quoted + Lang.T(" è disattivato.", " is disabled.");
                case "refused:mode": return Lang.T("Posso agire solo in modalità Agisci.", "I can only act in Act mode.");
                case "refused:launch": return Lang.T("Apro solo app dal menu Start.", "I only open apps from the Start menu.");
                case "busy": return Lang.T("Sto già facendo un’altra cosa.", "I’m already doing something.");
                default: return Lang.T("Non ci sono riuscita.", "I couldn’t do it.");
            }
        }
    }

    // SendInput needs the exact native layout on both 32- and 64-bit (the app builds as anycpu):
    // a union at the pointer-aligned offset and an IntPtr dwExtraInfo. 28 bytes on x86, 40 on x64.
    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        internal uint Type;
        internal InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] internal MOUSEINPUT Mouse;
        [FieldOffset(0)] internal KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        internal int Dx, Dy;
        internal uint MouseData, Flags, Time;
        internal IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT
    {
        internal ushort Vk, Scan;
        internal uint Flags, Time;
        internal IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT { internal int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { internal int Left, Top, Right, Bottom; }

    internal static class Input
    {
        internal delegate bool WindowVisitor(IntPtr hwnd, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
        [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { internal uint Size, Time; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int length);

        private const uint Mouse = 0, Keyboard = 1, KeyUp = 0x2, Extended = 0x1, UnicodeFlag = 0x4;
        private const uint Move = 0x1, LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10, Wheel = 0x800,
            VirtualDesk = 0x4000, AbsoluteFlag = 0x8000;
        // Marks Lucy's events for anyone watching with a low-level hook ("Lucy").
        private static readonly IntPtr Marker = new IntPtr(0x4C756379);
        private static uint injected;

        internal static int Size { get { return Marshal.SizeOf(typeof(INPUT)); } }

        internal static bool UserBusy()
        {
            var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (GetLastInputInfo(ref info) &&
                Actions.UserActive(info.Time, unchecked((uint)Environment.TickCount), injected, Actions.QuietMs)) return true;
            // Buttons or modifiers held down would combine with anything Lucy sends.
            foreach (int key in new[] { 0x01, 0x02, 0x04, 0x10, 0x11, 0x12, 0x5B, 0x5C })
                if ((Native.GetAsyncKeyState(key) & 0x8000) != 0) return true;
            return false;
        }

        // One SendInput call per gesture: Windows never interleaves other input inside it,
        // and a key or button cannot be left pressed halfway.
        private static bool Send(List<INPUT> inputs)
        {
            injected = unchecked((uint)Environment.TickCount);
            if (injected == 0) injected = 1;
            var array = inputs.ToArray();
            return SendInput((uint)array.Length, array, Size) == array.Length;
        }

        private static INPUT Key(ushort vk, bool up, bool extended)
        {
            var input = new INPUT { Type = Keyboard };
            input.Data.Keyboard = new KEYBDINPUT {
                Vk = vk, Scan = (ushort)MapVirtualKey(vk, 0), ExtraInfo = Marker,
                Flags = (up ? KeyUp : 0) | (extended ? Extended : 0)
            };
            return input;
        }

        private static INPUT Pointer(uint flags, int x, int y, int data)
        {
            var input = new INPUT { Type = Mouse };
            input.Data.Mouse = new MOUSEINPUT { Dx = x, Dy = y, MouseData = unchecked((uint)data), Flags = flags, ExtraInfo = Marker };
            return input;
        }

        internal static bool Tap(ushort vk, bool extended, int times)
        {
            var inputs = new List<INPUT>();
            for (int i = 0; i < times; i++) { inputs.Add(Key(vk, false, extended)); inputs.Add(Key(vk, true, extended)); }
            return Send(inputs);
        }

        // 1.0: text as Unicode characters (VK_PACKET): the keyboard layout and Caps Lock do not matter.
        internal static bool Text(string text)
        {
            var inputs = new List<INPUT>();
            foreach (char c in text ?? "")
            {
                if (Char.IsControl(c)) continue;
                inputs.Add(Character(c, false));
                inputs.Add(Character(c, true));
            }
            return inputs.Count > 0 && Send(inputs);
        }

        private static INPUT Character(char c, bool up)
        {
            var input = new INPUT { Type = Keyboard };
            input.Data.Keyboard = new KEYBDINPUT { Vk = 0, Scan = c, ExtraInfo = Marker, Flags = UnicodeFlag | (up ? KeyUp : 0) };
            return input;
        }

        // 1.0: one combination of Keys.Allowed, modifiers released in reverse order in the same call.
        internal static bool Press(string combo)
        {
            List<ushort> modifiers;
            ushort vk;
            bool extended;
            if (!LucyAI.Keys.Map(combo, out modifiers, out vk, out extended)) return false;
            var inputs = new List<INPUT>();
            foreach (ushort modifier in modifiers) inputs.Add(Key(modifier, false, false));
            inputs.Add(Key(vk, false, extended));
            inputs.Add(Key(vk, true, extended));
            for (int i = modifiers.Count - 1; i >= 0; i--) inputs.Add(Key(modifiers[i], true, false));
            return Send(inputs);
        }

        internal static bool Chord(ushort modifier, ushort vk)
        {
            return Send(new List<INPUT> { Key(modifier, false, false), Key(vk, false, false), Key(vk, true, false), Key(modifier, true, false) });
        }

        private static INPUT MoveTo(int x, int y)
        {
            return Pointer(Move | AbsoluteFlag | VirtualDesk,
                Actions.Absolute(x, Native.GetSystemMetrics(76), Native.GetSystemMetrics(78)),
                Actions.Absolute(y, Native.GetSystemMetrics(77), Native.GetSystemMetrics(79)), 0);
        }

        // Moves to the point, clicks the primary button (or turns the wheel) and puts the pointer back.
        internal static bool PointAt(int x, int y, int wheel)
        {
            POINT back;
            GetCursorPos(out back);
            var inputs = new List<INPUT> { MoveTo(x, y) };
            if (wheel != 0) inputs.Add(Pointer(Wheel, 0, 0, wheel));
            else
            {
                // Injected buttons are physical buttons: with swapped buttons the primary one is the right.
                bool swapped = Native.GetSystemMetrics(23) != 0;
                inputs.Add(Pointer(swapped ? RightDown : LeftDown, 0, 0, 0));
                inputs.Add(Pointer(swapped ? RightUp : LeftUp, 0, 0, 0));
            }
            inputs.Add(MoveTo(back.X, back.Y));
            return Send(inputs);
        }

        // Windows lets the process that sent the last input take the foreground; a zero-length
        // mouse move (as PowerToys does) earns that right without pressing any key.
        internal static bool Bring(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindowAsync(hwnd, 9); // SW_RESTORE
            if (SetForegroundWindow(hwnd)) return true;
            Send(new List<INPUT> { Pointer(Move, 0, 0, 0) });
            return SetForegroundWindow(hwnd);
        }

        internal static IntPtr RootAt(int x, int y)
        {
            return GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2); // GA_ROOT
        }

        internal static string ClassName(IntPtr hwnd)
        {
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, name.Capacity);
            return name.ToString();
        }

        // TokenElevation; null when Windows will not open the process (protected or another user).
        internal static bool? Elevated(uint pid)
        {
            IntPtr process = OpenProcess(0x1000, false, pid), token;
            if (process == IntPtr.Zero) return null;
            try
            {
                if (!OpenProcessToken(process, 0x0008, out token)) return null;
                try
                {
                    int value, length;
                    if (!GetTokenInformation(token, 20, out value, 4, out length)) return null;
                    return value != 0;
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }

        internal static readonly uint Self = (uint)Process.GetCurrentProcess().Id;
        internal static readonly bool SelfElevated = Elevated(Self) == true;
    }

    internal sealed class WindowInfo
    {
        internal IntPtr Handle;
        internal uint Pid;
        internal string Process = "", Title = "";
    }

    internal static class TopWindows
    {
        // Visible, uncloaked, unowned top-level windows with a title, topmost first; never Lucy's.
        internal static List<WindowInfo> Visible()
        {
            var found = new List<WindowInfo>();
            Input.WindowVisitor visit = delegate(IntPtr hwnd, IntPtr data) {
                if (found.Count >= 200) return false;
                if (!Input.IsWindowVisible(hwnd) || Input.GetWindow(hwnd, 4) != IntPtr.Zero ||
                    (Native.GetWindowLong(hwnd, -20) & 0x80) != 0) return true;
                int cloaked;
                if (Input.DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                string title = Desktop.Title(hwnd), cls = Input.ClassName(hwnd);
                uint pid = Desktop.ProcessId(hwnd);
                if (title.Length == 0 || pid == Input.Self || cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return true;
                found.Add(new WindowInfo { Handle = hwnd, Pid = pid, Process = Desktop.AppName(hwnd), Title = title });
                return true;
            };
            Input.EnumWindows(visit, IntPtr.Zero);
            GC.KeepAlive(visit);
            return found;
        }

        // "Report - Word" names the app after the last dash; the process name covers the rest.
        internal static string TitleApp(string title)
        {
            title = Target.Clean(title);
            int dash = Math.Max(title.LastIndexOf(" - ", StringComparison.Ordinal), title.LastIndexOf(" — ", StringComparison.Ordinal));
            return dash >= 0 ? title.Substring(dash + 3).Trim() : title;
        }

        internal static WindowInfo Find(List<WindowInfo> windows, string spoken, out List<string> ambiguous)
        {
            ambiguous = new List<string>();
            var names = new List<string>();
            var owners = new List<WindowInfo>();
            foreach (var window in windows)
            {
                names.Add(window.Process); owners.Add(window);
                names.Add(TitleApp(window.Title)); owners.Add(window);
            }
            var best = Actions.Best(names, spoken);
            if (best.Count == 0) return null;
            var apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int index in best)
                if (apps.Add(owners[index].Process)) ambiguous.Add(names[index]);
            if (apps.Count > 1) return null;
            ambiguous.Clear();
            return owners[best[0]];
        }
    }

    internal sealed class Shortcut
    {
        internal string Name, Launch;
    }

    internal static class Shortcuts
    {
        // Built-in packaged apps have no .lnk: a fixed table, launched by id through Explorer, and
        // only offered when the package is installed for this user. { id, Italian, English }.
        internal static readonly string[][] Packaged = {
            new[] { "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calcolatrice", "Calculator" },
            new[] { "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", "Blocco note", "Notepad" },
            new[] { "Microsoft.Paint_8wekyb3d8bbwe!App", "Paint", "Paint" },
            new[] { "Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "Strumento di cattura", "Snipping Tool" },
            new[] { "Microsoft.Windows.Photos_8wekyb3d8bbwe!App", "Foto", "Photos" }
        };

        internal static string[] Roots()
        {
            return new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
            };
        }

        internal static List<Shortcut> List()
        {
            var list = new List<Shortcut>();
            foreach (string root in Roots())
            {
                if (!Directory.Exists(root)) continue;
                var pending = new Stack<KeyValuePair<string, int>>();
                pending.Push(new KeyValuePair<string, int>(root, 0));
                while (pending.Count > 0 && list.Count < 2000)
                {
                    var folder = pending.Pop();
                    try
                    {
                        foreach (string file in Directory.GetFiles(folder.Key, "*.lnk"))
                        {
                            string name = Path.GetFileNameWithoutExtension(file);
                            if (Actions.Offered(name)) list.Add(new Shortcut { Name = name, Launch = file });
                        }
                        if (folder.Value < 3)
                            foreach (string sub in Directory.GetDirectories(folder.Key))
                                pending.Push(new KeyValuePair<string, int>(sub, folder.Value + 1));
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            foreach (var app in Packaged)
            {
                if (!Directory.Exists(Path.Combine(packages, app[0].Substring(0, app[0].IndexOf('!'))))) continue;
                list.Add(new Shortcut { Name = app[1], Launch = "shell:AppsFolder\\" + app[0] });
                if (app[2] != app[1]) list.Add(new Shortcut { Name = app[2], Launch = "shell:AppsFolder\\" + app[0] });
            }
            return list;
        }

        internal static Shortcut Find(List<Shortcut> shortcuts, string spoken, out List<string> ambiguous)
        {
            ambiguous = new List<string>();
            var names = new List<string>();
            foreach (var shortcut in shortcuts) names.Add(shortcut.Name);
            var best = Actions.Best(names, spoken);
            if (best.Count == 0) return null;
            var launches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int index in best)
                if (launches.Add(shortcuts[index].Launch)) ambiguous.Add(names[index]);
            if (launches.Count > 1) return null;
            ambiguous.Clear();
            return shortcuts[best[0]];
        }

        internal static bool Start(string launch)
        {
            if (!Actions.Launchable(launch, Roots())) return false;
            var info = launch.StartsWith("shell:", StringComparison.Ordinal) ?
                new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), launch) :
                new ProcessStartInfo(launch);
            info.UseShellExecute = true;
            using (Process.Start(info)) { }
            return true;
        }
    }

    // %LOCALAPPDATA%\LucyAI\actions.log, one line per action, rotated at about 1 MB. From 1.1 each line
    // ends with the reason fields of Why.Fields; readers accept the older six-field lines too.
    internal static class ActionLog
    {
        private static readonly object Lock = new object();
        internal static readonly string File = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LucyAI", "actions.log");

        internal static void Write(Plan plan, string outcome)
        {
            string role = "", name = plan.Label;
            if (plan.Element != null) { role = plan.Element.Kind; name = plan.Element.Name; }
            // Typed text never reaches the log: only the field's label and how many characters.
            if (plan.Verb == Verb.Type) name = Typing.Logged(plan.Text, plan.Element == null ? "" : plan.Element.Name);
            else if (plan.Verb == Verb.Keys) name = plan.Keys;
            Append(Actions.LogLine(DateTime.UtcNow, plan.Mode, plan.Verb, plan.App, role, name, outcome) + Why.Fields(plan.Why));
        }

        internal static void Append(string line)
        {
            Why.Remember(line); // 1.1 why: also known when the file cannot be written.
            lock (Lock)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(File));
                    var info = new FileInfo(File);
                    if (info.Exists && info.Length > 1 << 20)
                    {
                        string old = File + ".1";
                        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                        System.IO.File.Move(File, old);
                    }
                    System.IO.File.AppendAllText(File, line + Environment.NewLine, Encoding.UTF8);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    // Runs one plan at a time on the UI thread (UI Automation calls go to a worker). Every step
    // re-checks the kill switch, the foreground window and the user's own input.
    internal sealed class Executor
    {
        private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        private long generation;
        private Plan current;
        private const uint SysCommand = 0x0112;

        internal bool Busy { get { return current != null; } }
        // The log word of the plan that just ended ("done", "aborted:input"…), for the report callback.
        internal string Outcome { get; private set; }

        // Kill switch: whatever is in flight is dropped before its next step.
        internal void Abort()
        {
            generation++;
            if (current != null) ActionLog.Write(current, "aborted:cancel");
            current = null;
        }

        internal void Run(Plan plan, Action<string> report)
        {
            if (Busy) { Outcome = "busy"; report(Actions.Report(plan.Verb, plan.Label, "busy")); return; }
            long ticket = ++generation;
            current = plan;
            string refusal = Refuse(plan);
            if (refusal != null) { Finish(ticket, plan, refusal, report); return; }
            var started = DateTime.UtcNow;
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            wait.Tick += delegate {
                if (ticket != generation) { wait.Stop(); return; }
                if (!Still(plan)) { wait.Stop(); Finish(ticket, plan, "aborted:foreground", report); return; }
                // Wait briefly for the user to stop; if they keep going, they win.
                if (Input.UserBusy())
                {
                    if ((DateTime.UtcNow - started).TotalMilliseconds < 2000) return;
                    wait.Stop();
                    Finish(ticket, plan, "aborted:input", report);
                    return;
                }
                wait.Stop();
                Perform(ticket, plan, report);
            };
            wait.Start();
        }

        // Checked once, before anything is sent.
        private static string Refuse(Plan plan)
        {
            if (plan.Mode != Mode.Act) return "refused:mode";
            if (plan.Verb == Verb.Open)
                return Actions.Launchable(plan.Launch, Shortcuts.Roots()) ? null : "refused:launch";
            if (plan.Verb == Verb.VolumeUp || plan.Verb == Verb.VolumeDown || plan.Verb == Verb.Mute) return null;
            // Switching only touches the destination window; everything else acts on the planned one.
            if (plan.Verb == Verb.Switch || plan.Verb == Verb.Focus)
            {
                if (!Input.IsWindow(plan.Destination) || Desktop.ProcessId(plan.Destination) != plan.DestinationPid) return "failed";
                return Actions.Refusal(plan.DestinationPid == Input.Self, Input.Elevated(plan.DestinationPid), Input.SelfElevated, false);
            }
            string refusal = Actions.Refusal(plan.Pid == Input.Self, Input.Elevated(plan.Pid), Input.SelfElevated, false);
            if (refusal != null) return refusal;
            if (plan.Verb == Verb.Copy && Actions.Terminal(Input.ClassName(plan.Window), plan.App)) return "refused:terminal";
            if (plan.Verb == Verb.Type || plan.Verb == Verb.Keys)
            {
                // Enter in a console runs a command: Lucy's hands stay out of terminals.
                if (Typing.CommandWindow(Input.ClassName(plan.Window), plan.App)) return "refused:console";
                if (plan.Verb == Verb.Keys) return Keys.IsAllowed(plan.Keys) ? null : "failed";
                if (String.IsNullOrEmpty(plan.Text) || plan.Text.Length > (plan.Mail ? Typing.MaxMail : Typing.MaxText)) return "failed";
                if (plan.Element != null && (plan.Element.Ref == null || plan.Element.Kind != "edit")) return "refused:field";
                return null;
            }
            if (plan.Verb == Verb.Invoke && (plan.Element == null || plan.Element.Ref == null)) return "failed";
            if (plan.Verb == Verb.Invoke && !plan.Element.Enabled) return "refused:disabled";
            return null;
        }

        // The window the plan was made for must still be in front, owned by the same process.
        private static bool Still(Plan plan)
        {
            return Native.GetForegroundWindow() == plan.Window && Desktop.ProcessId(plan.Window) == plan.Pid;
        }

        private void Finish(long ticket, Plan plan, string outcome, Action<string> report)
        {
            if (ticket != generation) return;
            current = null;
            ActionLog.Write(plan, outcome);
            Outcome = outcome;
            report(Actions.Report(plan.Verb, plan.Label, outcome));
        }

        private void Later(int milliseconds, Action then)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); then(); };
            timer.Start();
        }

        private void Perform(long ticket, Plan plan, Action<string> report)
        {
            IntPtr hwnd = plan.Window;
            try
            {
                switch (plan.Verb)
                {
                    case Verb.Invoke: InvokeElement(ticket, plan, report); return;
                    case Verb.Minimize: case Verb.Maximize: case Verb.Restore: case Verb.Close:
                        // WM_SYSCOMMAND is what the title-bar buttons send: the app may still ask to
                        // save before closing. Posted, so a hung app cannot freeze Lucy. No process is killed.
                        int command = plan.Verb == Verb.Minimize ? 0xF020 : plan.Verb == Verb.Maximize ? 0xF030 :
                                      plan.Verb == Verb.Restore ? 0xF120 : 0xF060;
                        if (!Input.PostMessage(hwnd, SysCommand, new IntPtr(command), IntPtr.Zero)) { Finish(ticket, plan, "failed", report); return; }
                        Later(plan.Verb == Verb.Close ? 900 : 500, delegate {
                            bool ok = plan.Verb == Verb.Minimize ? Input.IsIconic(hwnd) :
                                      plan.Verb == Verb.Maximize ? Input.IsZoomed(hwnd) :
                                      plan.Verb == Verb.Restore ? !Input.IsIconic(hwnd) && !Input.IsZoomed(hwnd) :
                                      !Input.IsWindow(hwnd) || !Input.IsWindowVisible(hwnd);
                            Finish(ticket, plan, ok ? "done" : "unverified", report);
                        });
                        return;
                    case Verb.Switch: case Verb.Focus:
                        Input.Bring(plan.Destination);
                        Later(400, delegate {
                            Finish(ticket, plan, Native.GetForegroundWindow() == plan.Destination ? "done" : "unverified", report);
                        });
                        return;
                    case Verb.ScrollUp: case Verb.ScrollDown:
                        int x, y;
                        if (!Over(hwnd, out x, out y)) { Finish(ticket, plan, "refused:covered", report); return; }
                        Finish(ticket, plan, Input.PointAt(x, y, (plan.Verb == Verb.ScrollUp ? 1 : -1) * 120 * 5) ? "done" : "failed", report);
                        return;
                    case Verb.Back: Finish(ticket, plan, Input.Tap(0xA6, true, 1) ? "done" : "failed", report); return;
                    case Verb.Copy: Finish(ticket, plan, Input.Chord(0x11, 0x43) ? "done" : "failed", report); return;
                    // Each key press is two volume steps.
                    case Verb.VolumeUp: Finish(ticket, plan, Input.Tap(0xAF, true, 5) ? "done" : "failed", report); return;
                    case Verb.VolumeDown: Finish(ticket, plan, Input.Tap(0xAE, true, 5) ? "done" : "failed", report); return;
                    case Verb.Mute: Finish(ticket, plan, Input.Tap(0xAD, true, 1) ? "done" : "failed", report); return;
                    case Verb.Open: Finish(ticket, plan, Shortcuts.Start(plan.Launch) ? "done" : "refused:launch", report); return;
                    case Verb.Type: case Verb.Keys: Hands(ticket, plan, report); return;
                }
            }
            catch (Exception ex)
            {
                // A vanished window or a refused launch must not take down the UI.
                Debug.WriteLine(ex.GetType().Name);
                Finish(ticket, plan, "failed", report);
            }
        }

        // 1.0 hands: text piece by piece, or one shortcut. Before each piece the planned window must
        // still be in front and the user's hands still; before the first piece and after every Tab or
        // Enter the control with keyboard focus is checked again (never a password field, always in the
        // planned app). Ctrl+Alt+X (Abort) drops the rest between two pieces.
        private void Hands(long ticket, Plan plan, Action<string> report)
        {
            var pieces = plan.Verb == Verb.Type ? Typing.Pieces(plan.Text) : new List<Piece> { new Piece { Key = plan.Keys } };
            if (pieces.Count == 0) { Finish(ticket, plan, "failed", report); return; }
            int index = 0;
            bool check = true, verify = plan.Verb == Verb.Type && plan.Text.IndexOfAny(new[] { '\n', '\r', '\t' }) < 0;
            string before = null;
            Action next = null;
            next = delegate {
                if (ticket != generation) return;
                if (index >= pieces.Count)
                {
                    if (!verify) { Finish(ticket, plan, "done", report); return; }
                    // 1.7: a field that reads the same as before did not take the words.
                    Later(150, delegate { Content(ticket, after => Finish(ticket, plan, before != null && before == after ? "unverified" : "done", report)); });
                    return;
                }
                if (!Still(plan)) { Finish(ticket, plan, "aborted:foreground", report); return; }
                if (Input.UserBusy()) { Finish(ticket, plan, "aborted:input", report); return; }
                if (check)
                {
                    check = false;
                    var field = index == 0 && plan.Element != null ? plan.Element.Ref : null;
                    CheckFocus(ticket, plan, field, delegate(string refusal) {
                        if (refusal != null) Finish(ticket, plan, refusal, report);
                        else if (verify && index == 0) Content(ticket, value => { before = value; next(); });
                        else next();
                    });
                    return;
                }
                var piece = pieces[index++];
                if (!(piece.Text != null ? Input.Text(piece.Text) : Input.Press(piece.Key))) { Finish(ticket, plan, "failed", report); return; }
                if (piece.Text == null) check = true; // Tab or Enter may move the focus somewhere else.
                Later(piece.Text == null ? 150 : 30, next);
            };
            next();
        }

        // The words in the focused text field, only to compare them before and after typing: never kept, logged or sent.
        // Null when the control does not say, or takes longer than a second.
        private void Content(long ticket, Action<string> then)
        {
            int settled = 0;
            Later(1000, delegate { if (Interlocked.Exchange(ref settled, 1) == 0 && ticket == generation) then(null); });
            ThreadPool.QueueUserWorkItem(delegate {
                string value = null;
                try
                {
                    var focused = AutomationElement.FocusedElement;
                    object pattern;
                    if (focused != null && !focused.Current.IsPassword && focused.Current.ControlType == ControlType.Edit &&
                        focused.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) value = ((ValuePattern)pattern).Current.Value;
                }
                catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); }
                ui.BeginInvoke(new Action(delegate { if (Interlocked.Exchange(ref settled, 1) == 0 && ticket == generation) then(value); }));
            });
        }

        private void CheckFocus(long ticket, Plan plan, AutomationElement field, Action<string> then)
        {
            int settled = 0;
            Later(3000, delegate {
                if (Interlocked.Exchange(ref settled, 1) == 0 && ticket == generation) then("failed:focus");
            });
            ThreadPool.QueueUserWorkItem(delegate {
                string outcome;
                try { outcome = Focus(field, plan.Window, plan.Pid); }
                catch (ElementNotAvailableException) { outcome = "failed:focus"; }
                catch (InvalidOperationException) { outcome = "failed:focus"; }
                catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); outcome = "failed:focus"; }
                ui.BeginInvoke(new Action(delegate {
                    if (Interlocked.Exchange(ref settled, 1) != 0 || ticket != generation) return;
                    then(outcome);
                }));
            });
        }

        // Runs on an MTA worker. Focuses the planned field first, if any; null means typing may go on.
        private static string Focus(AutomationElement field, IntPtr window, uint pid)
        {
            if (field != null)
            {
                var info = field.Current;
                if (info.IsPassword) return "refused:password";
                if (!info.IsEnabled) return "refused:disabled";
                object pattern;
                bool editable = field.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) ? !((ValuePattern)pattern).Current.IsReadOnly :
                    info.ControlType == ControlType.Edit || info.ControlType == ControlType.Document;
                if (!editable) return "refused:field";
                if (Native.GetForegroundWindow() != window) return "aborted:foreground";
                field.SetFocus();
            }
            var focused = AutomationElement.FocusedElement;
            if (focused == null) return "failed:focus";
            var current = focused.Current;
            if (current.IsPassword) return "refused:password";
            if (current.ProcessId != (int)pid && !Desktop.Hosted(focused, window, current.ProcessId)) return "aborted:foreground";
            if (field != null && !Automation.Compare(focused, field))
            {
                // The focus may land on a part of the field (the inner edit of a combo box).
                Rect outer = field.Current.BoundingRectangle, inner = current.BoundingRectangle;
                if (outer.IsEmpty || inner.IsEmpty || !outer.Contains(inner)) return "failed:focus";
            }
            return null;
        }

        // Scroll where the pointer is if it is over the window; else at the window centre.
        private static bool Over(IntPtr hwnd, out int x, out int y)
        {
            POINT point;
            Input.GetCursorPos(out point);
            x = point.X; y = point.Y;
            if (Input.RootAt(x, y) == hwnd) return true;
            RECT rect;
            if (!Input.GetWindowRect(hwnd, out rect)) return false;
            x = (rect.Left + rect.Right) / 2; y = (rect.Top + rect.Bottom) / 2;
            return Input.RootAt(x, y) == hwnd;
        }

        // UI Automation patterns first: they act on the control itself, not on whatever is under a
        // point. A synthetic click is the last resort and is re-checked on the UI thread.
        private void InvokeElement(long ticket, Plan plan, Action<string> report)
        {
            var element = plan.Element.Ref;
            int settled = 0;
            Later(4000, delegate {
                // Some providers only return from Invoke when the dialog they opened closes.
                if (Interlocked.Exchange(ref settled, 1) == 0) Finish(ticket, plan, "unverified", report);
            });
            ThreadPool.QueueUserWorkItem(delegate {
                string outcome;
                Rect bounds = Rect.Empty;
                try { outcome = Use(element, plan.Window, out bounds); }
                catch (ElementNotAvailableException) { outcome = "failed"; }
                catch (InvalidOperationException) { outcome = "failed"; }
                catch (Exception ex) { Debug.WriteLine(ex.GetType().Name); outcome = "failed"; }
                ui.BeginInvoke(new Action(delegate {
                    if (Interlocked.Exchange(ref settled, 1) != 0 || ticket != generation) return;
                    if (outcome != "click") { Finish(ticket, plan, outcome, report); return; }
                    Click(ticket, plan, bounds, report);
                }));
            });
        }

        // Runs on an MTA worker: providers can block.
        private static string Use(AutomationElement element, IntPtr window, out Rect bounds)
        {
            var info = element.Current;
            bounds = info.BoundingRectangle;
            if (info.IsPassword) return "refused:password";
            if (!info.IsEnabled) return "refused:disabled";
            if (Native.GetForegroundWindow() != window) return "aborted:foreground";
            object pattern;
            // Further down in the page: bring it into view, so the user sees what is pressed.
            if (info.IsOffscreen && element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out pattern))
            {
                ((ScrollItemPattern)pattern).ScrollIntoView();
                bounds = element.Current.BoundingRectangle;
            }
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
            {
                ((InvokePattern)pattern).Invoke();
                return "done";
            }
            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
            {
                var toggle = (TogglePattern)pattern;
                var before = toggle.Current.ToggleState;
                toggle.Toggle();
                return toggle.Current.ToggleState != before ? "done" : "unverified";
            }
            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
            {
                var item = (SelectionItemPattern)pattern;
                item.Select();
                return item.Current.IsSelected ? "done" : "unverified";
            }
            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
            {
                var expand = (ExpandCollapsePattern)pattern;
                var before = expand.Current.ExpandCollapseState;
                if (before == ExpandCollapseState.Collapsed || before == ExpandCollapseState.PartiallyExpanded) expand.Expand();
                else expand.Collapse();
                return expand.Current.ExpandCollapseState != before ? "done" : "unverified";
            }
            return "click";
        }

        private void Click(long ticket, Plan plan, Rect bounds, Action<string> report)
        {
            if (plan.Mode != Mode.Act) { Finish(ticket, plan, "refused:mode", report); return; }
            if (!Still(plan)) { Finish(ticket, plan, "aborted:foreground", report); return; }
            if (Input.UserBusy()) { Finish(ticket, plan, "aborted:input", report); return; }
            if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2) { Finish(ticket, plan, "failed", report); return; }
            int x = (int)Math.Round(bounds.Left + bounds.Width / 2), y = (int)Math.Round(bounds.Top + bounds.Height / 2);
            // Only click if the centre really belongs to the planned window (nothing on top of it).
            if (Input.RootAt(x, y) != plan.Window) { Finish(ticket, plan, "refused:covered", report); return; }
            Finish(ticket, plan, Input.PointAt(x, y, 0) ? "clicked" : "failed", report);
        }
    }
}
