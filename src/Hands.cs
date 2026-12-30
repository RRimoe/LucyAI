using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LucyAI
{
    // 1.0 "hands": the keys Lucy may press. A closed allowlist; nothing else is ever sent as a shortcut.
    internal static class Keys
    {
        // The only combinations Lucy presses (spoken, typed or planned by the model). Exact spelling.
        internal static readonly string[] Allowed = {
            "enter", "tab", "shift+tab", "escape", "up", "down", "left", "right", "home", "end",
            "pageup", "pagedown", "delete", "backspace", "f2",
            "ctrl+n", "ctrl+o", "ctrl+s", "ctrl+a", "ctrl+c", "ctrl+v", "ctrl+x", "ctrl+z", "ctrl+y",
            "ctrl+b", "ctrl+i", "ctrl+u", "ctrl+f", "ctrl+t", "ctrl+home", "ctrl+end"
        };

        private static readonly HashSet<string> AllowedSet = new HashSet<string>(Allowed, StringComparer.Ordinal);

        internal static bool IsAllowed(string combo)
        {
            return combo != null && AllowedSet.Contains(combo);
        }

        // A plan from the model: one of the allowlist, ignoring case and spaces ("Ctrl + N").
        internal static string Exact(string keys)
        {
            if (keys == null || keys.Length > 20) return null;
            var plain = new StringBuilder();
            foreach (char c in keys) if (!Char.IsWhiteSpace(c)) plain.Append(Char.ToLowerInvariant(c));
            string combo = plain.ToString().Replace("control+", "ctrl+");
            if (combo == "esc") combo = "escape";
            return IsAllowed(combo) ? combo : null;
        }

        private static readonly Dictionary<string, string> Words = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "enter", "enter" }, { "invio", "enter" }, { "return", "enter" }, { "tab", "tab" }, { "tabulazione", "tab" },
            { "tabulatore", "tab" }, { "esc", "escape" }, { "escape", "escape" }, { "home", "home" }, { "inizio", "home" },
            { "end", "end" }, { "fine", "end" }, { "delete", "delete" }, { "canc", "delete" }, { "del", "delete" },
            { "cancella", "delete" }, { "elimina", "delete" }, { "backspace", "backspace" }, { "f2", "f2" },
            { "pageup", "pageup" }, { "pgup", "pageup" }, { "pagsu", "pageup" }, { "pagedown", "pagedown" },
            { "pgdn", "pagedown" }, { "pgdown", "pagedown" }, { "paggiu", "pagedown" }
        };

        // Bare words that cannot also be the name of a button: "premi Fine" may be a wizard's Finish
        // button and "press Delete" a mail app's, so those need "tasto"/"key" or a modifier.
        private static readonly HashSet<string> Safe = new HashSet<string>(StringComparer.Ordinal) {
            "enter", "invio", "return", "tab", "tabulazione", "tabulatore", "esc", "escape", "canc", "backspace",
            "f2", "pageup", "pgup", "pagsu", "pagedown", "pgdn", "pgdown", "paggiu", "arrow", "freccia", "pagina", "page", "a capo"
        };

        private static readonly Dictionary<string, string> Letters = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "a", "a" }, { "b", "b" }, { "bi", "b" }, { "bee", "b" }, { "c", "c" }, { "ci", "c" }, { "see", "c" }, { "cee", "c" },
            { "f", "f" }, { "effe", "f" }, { "eff", "f" }, { "i", "i" }, { "n", "n" }, { "enne", "n" }, { "en", "n" },
            { "o", "o" }, { "oh", "o" }, { "s", "s" }, { "esse", "s" }, { "ess", "s" }, { "t", "t" }, { "ti", "t" }, { "tee", "t" },
            { "u", "u" }, { "you", "u" }, { "v", "v" }, { "vu", "v" }, { "vi", "v" }, { "vee", "v" }, { "x", "x" }, { "ics", "x" },
            { "ex", "x" }, { "y", "y" }, { "ipsilon", "y" }, { "why", "y" }, { "z", "z" }, { "zeta", "z" }, { "zed", "z" }, { "zee", "z" }
        };

        private static readonly Dictionary<string, string> Arrows = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "su", "up" }, { "alto", "up" }, { "up", "up" }, { "giu", "down" }, { "basso", "down" }, { "down", "down" },
            { "sinistra", "left" }, { "left", "left" }, { "destra", "right" }, { "right", "right" }
        };

        private static readonly HashSet<string> Glue = new HashSet<string>(StringComparer.Ordinal) {
            "il", "lo", "la", "i", "the", "piu", "plus", "e", "and", "con", "with", "in", "verso", "combinazione", "scorciatoia", "shortcut"
        };

        // Spoken or written words to a combination of the allowlist, or null: "premi controllo più esse",
        // "press ctrl+s", "il tasto invio", "freccia giù". Letters only count with a modifier.
        internal static string Spoken(string words)
        {
            string s = Intent.Normalize(words);
            if (s.Length == 0 || s.Length > 60) return null;
            var tokens = s.Split(' ');
            bool ctrl = false, shift = false, marked = false, safe = false;
            string key = null;
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i], next = i + 1 < tokens.Length ? tokens[i + 1] : "";
                string found = null, word = t;
                if (t == "tasto" || t == "tasti" || t == "key" || t == "keys") { marked = true; continue; }
                if (t == "ctrl" || t == "control" || t == "controllo" || t == "ctl" || t == "contrl") { ctrl = true; continue; }
                if (t == "shift" || t == "maiusc" || t == "maiuscolo" || t == "maiuscole") { shift = true; continue; }
                if (t == "freccia" || t == "arrow")
                {
                    int j = i + 1;
                    if (j < tokens.Length && tokens[j] == "in") j++;
                    if (j >= tokens.Length || !Arrows.ContainsKey(tokens[j])) return null;
                    found = Arrows[tokens[j]];
                    i = j;
                }
                else if (Arrows.ContainsKey(t) && (next == "arrow" || next == "freccia")) { found = Arrows[t]; word = "arrow"; i++; }
                else if ((t == "pagina" || t == "page" || t == "pag") && (next == "su" || next == "up" || next == "giu" || next == "down"))
                {
                    found = next == "su" || next == "up" ? "pageup" : "pagedown"; word = "pagina"; i++;
                }
                else if (t == "a" && next == "capo") { found = "enter"; word = "a capo"; i++; }
                else if (t == "back" && next == "space") { found = "backspace"; word = "backspace"; i++; }
                else if ((t == "f" || t == "effe") && next == "2") { found = "f2"; word = "f2"; i++; }
                else if (Words.ContainsKey(t)) found = Words[t];
                else if (Letters.ContainsKey(t) && (ctrl || shift || key == null) && !(Glue.Contains(t) && !ctrl)) found = Letters[t];
                else if (Glue.Contains(t)) continue;
                if (found == null || key != null) return null;
                key = found;
                safe = Safe.Contains(word);
            }
            if (key == null) return null;
            string combo = (ctrl ? "ctrl+" : "") + (shift ? "shift+" : "") + key;
            if (!IsAllowed(combo)) return null;
            if (!ctrl && !shift && !marked && !safe) return null;
            return combo;
        }

        // What Lucy says: "Ctrl + N", "Invio", "freccia giù".
        internal static string Say(string combo)
        {
            if (combo == null) return "";
            var parts = new List<string>();
            foreach (string part in combo.Split('+'))
            {
                switch (part)
                {
                    case "ctrl": parts.Add("Ctrl"); break;
                    case "shift": parts.Add(Lang.T("Maiusc", "Shift")); break;
                    case "enter": parts.Add(Lang.T("Invio", "Enter")); break;
                    case "tab": parts.Add("Tab"); break;
                    case "escape": parts.Add("Esc"); break;
                    case "up": parts.Add(Lang.T("freccia su", "Up arrow")); break;
                    case "down": parts.Add(Lang.T("freccia giù", "Down arrow")); break;
                    case "left": parts.Add(Lang.T("freccia sinistra", "Left arrow")); break;
                    case "right": parts.Add(Lang.T("freccia destra", "Right arrow")); break;
                    case "home": parts.Add(Lang.T("Inizio", "Home")); break;
                    case "end": parts.Add(Lang.T("Fine", "End")); break;
                    case "pageup": parts.Add(Lang.T("Pagina su", "Page Up")); break;
                    case "pagedown": parts.Add(Lang.T("Pagina giù", "Page Down")); break;
                    case "delete": parts.Add(Lang.T("Canc", "Delete")); break;
                    case "backspace": parts.Add("Backspace"); break;
                    default: parts.Add(part.ToUpperInvariant()); break;
                }
            }
            return String.Join(" + ", parts.ToArray());
        }

        // Virtual keys: modifiers in press order, then the key. extended: arrows and the navigation block.
        internal static bool Map(string combo, out List<ushort> modifiers, out ushort vk, out bool extended)
        {
            modifiers = new List<ushort>();
            vk = 0;
            extended = false;
            if (!IsAllowed(combo)) return false;
            string[] parts = combo.Split('+');
            for (int i = 0; i < parts.Length - 1; i++) modifiers.Add(parts[i] == "ctrl" ? (ushort)0x11 : (ushort)0x10);
            string key = parts[parts.Length - 1];
            switch (key)
            {
                case "enter": vk = 0x0D; break;
                case "tab": vk = 0x09; break;
                case "escape": vk = 0x1B; break;
                case "backspace": vk = 0x08; break;
                case "f2": vk = 0x71; break;
                case "pageup": vk = 0x21; extended = true; break;
                case "pagedown": vk = 0x22; extended = true; break;
                case "end": vk = 0x23; extended = true; break;
                case "home": vk = 0x24; extended = true; break;
                case "left": vk = 0x25; extended = true; break;
                case "up": vk = 0x26; extended = true; break;
                case "right": vk = 0x27; extended = true; break;
                case "down": vk = 0x28; extended = true; break;
                case "delete": vk = 0x2E; extended = true; break;
                default:
                    if (key.Length != 1 || key[0] < 'a' || key[0] > 'z') return false;
                    vk = (ushort)Char.ToUpperInvariant(key[0]);
                    break;
            }
            return true;
        }
    }

    // A piece of typed text: either characters (sent as Unicode, layout-independent) or one key.
    internal sealed class Piece
    {
        internal string Text;   // null for a key
        internal string Key;    // "tab" or "enter"; null for text
    }

    // 1.0 "hands": typing text. Pure helpers, so they can be tested without a desktop.
    internal static class Typing
    {
        internal const int MaxText = 500, MaxMail = 4000, Chunk = 32, MaxApp = 60, MaxFocused = 120;

        // "nomi\tcose\n" -> "nomi", Tab, "cose", Enter. CR LF is one Enter; other control
        // characters are dropped; text comes in chunks of at most Chunk UTF-16 units, never
        // splitting a surrogate pair.
        internal static List<Piece> Pieces(string text)
        {
            var pieces = new List<Piece>();
            var run = new StringBuilder();
            Action flush = delegate {
                if (run.Length > 0) pieces.Add(new Piece { Text = run.ToString() });
                run.Length = 0;
            };
            string value = text ?? "";
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\t' || c == '\n' || c == '\r')
                {
                    flush();
                    if (c == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;
                    pieces.Add(new Piece { Key = c == '\t' ? "tab" : "enter" });
                    continue;
                }
                if (Char.IsControl(c)) continue;
                if (run.Length >= Chunk && !(Char.IsLowSurrogate(c) && Char.IsHighSurrogate(run[run.Length - 1]))) flush();
                run.Append(c);
            }
            flush();
            return pieces;
        }

        // Characters that will really be typed (keys count as one each): what the log and history say.
        internal static int Count(string text)
        {
            int count = 0;
            foreach (var piece in Pieces(text)) count += piece.Text != null ? piece.Text.Length : 1;
            return count;
        }

        // A short one-line preview for the overlay and the Observe description.
        internal static string Label(string text)
        {
            var line = new StringBuilder();
            foreach (char c in text ?? "") line.Append(Char.IsControl(c) ? ' ' : c);
            string clean = System.Text.RegularExpressions.Regex.Replace(line.ToString(), " {2,}", " ").Trim();
            return clean.Length > 40 ? clean.Substring(0, 40).TrimEnd() + "…" : clean;
        }

        // Guide me: what the user should type, in words. "scrivi «nomi», premi Tab e scrivi «cose»".
        internal static string Instruction(string text)
        {
            var steps = new List<string>();
            int length = 0;
            foreach (var piece in Merge(Pieces(text)))
            {
                string shown = piece.Text != null && piece.Text.Length > 60 ? piece.Text.Substring(0, 60).TrimEnd() + "…" : piece.Text;
                string step = piece.Text != null ?
                    Lang.T("scrivi «", "type “") + shown + Lang.T("»", "”") :
                    Lang.T("premi ", "press ") + Keys.Say(piece.Key);
                if (steps.Count > 0 && (steps.Count >= 8 || length + step.Length > 220)) { steps.Add("…"); break; }
                steps.Add(step);
                length += step.Length;
            }
            if (steps.Count == 0) return "";
            if (steps.Count == 1) return steps[0];
            string last = steps[steps.Count - 1];
            steps.RemoveAt(steps.Count - 1);
            return String.Join(", ", steps.ToArray()) + (last == "…" ? ", …" : Lang.T(" e ", " and ") + last);
        }

        // Chunks of one run of text are joined back for speaking.
        private static List<Piece> Merge(List<Piece> pieces)
        {
            var merged = new List<Piece>();
            foreach (var piece in pieces)
            {
                if (piece.Text != null && merged.Count > 0 && merged[merged.Count - 1].Text != null)
                    merged[merged.Count - 1] = new Piece { Text = merged[merged.Count - 1].Text + piece.Text };
                else merged.Add(piece);
            }
            return merged;
        }

        // Guide me: "Ora scrivi «nomi» e premi Tab." / "Ora premi Ctrl + N." / "Apri «Excel»."
        internal static string Tell(string verb, string text, string keys, string label)
        {
            string quoted = Lang.T("«", "“") + label + Lang.T("»", "”");
            switch (verb)
            {
                case "type": return Lang.T("Ora ", "Now ") + Instruction(text) + ".";
                case "keys": return Lang.T("Ora premi ", "Now press ") + Keys.Say(keys) + ".";
                case "open": return Lang.T("Apri ", "Open ") + quoted + Lang.T(" dal menu Start.", " from the Start menu.");
                default: return Lang.T("Passa a ", "Switch to ") + quoted + ".";
            }
        }

        // The mission history line (plain English for the model), never the typed text itself.
        internal static string History(string verb, string text, string keys, string label, string fieldKind, string fieldName, bool told)
        {
            string line;
            switch (verb)
            {
                case "type":
                    line = (told ? "type " : "typed ") + Count(text).ToString(CultureInfo.InvariantCulture) + " characters" +
                        (String.IsNullOrEmpty(fieldName) ? "" : " into " + (fieldKind ?? "control") + " " + fieldName);
                    break;
                case "keys": line = (told ? "press " : "pressed ") + keys; break;
                case "open": line = (told ? "open " : "opened ") + label; break;
                default: line = (told ? "switch to " : "switched to ") + label; break;
            }
            return told ? "asked the user to " + line : line;
        }

        // The action log's name column: the field's label and how many characters, never the text.
        internal static string Logged(string text, string fieldName)
        {
            string count = Count(text).ToString(CultureInfo.InvariantCulture) + " chars";
            return String.IsNullOrEmpty(fieldName) ? count : fieldName + " (" + count + ")";
        }

        // Windows where Enter runs a command line: consoles, terminals, PowerShell ISE, the Run box
        // and the Start menu search. Lucy never types or presses keys there.
        internal static bool CommandWindow(string windowClass, string process)
        {
            string c = windowClass ?? "", p = (process ?? "").ToLowerInvariant();
            if (c == "ConsoleWindowClass" || c == "CASCADIA_HOSTING_WINDOW_CLASS" || c == "PseudoConsoleWindow" ||
                c == "mintty" || c == "PuTTY" || c == "VirtualConsoleClass") return true;
            switch (p)
            {
                case "windowsterminal": case "wt": case "openconsole": case "cmd": case "conhost": case "powershell":
                case "pwsh": case "powershell_ise": case "putty": case "mintty": case "wsl": case "bash": case "alacritty":
                case "wezterm-gui": case "conemu64": case "conemu": case "cmder": case "hyper": case "tabby":
                case "searchhost": case "searchapp": case "searchui": case "startmenuexperiencehost": return true;
            }
            return p == "explorer" && c == "#32770"; // Win+R "Esegui" / "Run".
        }

        // UIA's ControlType.ProgrammaticName ("ControlType.DataItem") to a short role ("dataitem").
        internal static string Role(string programmaticName)
        {
            string name = programmaticName ?? "";
            int dot = name.LastIndexOf('.');
            return (dot >= 0 ? name.Substring(dot + 1) : name).ToLowerInvariant();
        }

        // The "focused" hint for the model: role and label of the control with keyboard focus,
        // e.g. "edit Casella nome" or "dataitem A1". Nothing for password fields, and the label is
        // dropped when it repeats the control's content. value: the content, null when unknown.
        internal static string Focused(string role, string name, bool password, string value)
        {
            if (password) return "";
            role = Clean(role);
            name = Clean(name);
            // A text field whose content could not be read might be named after it: role only.
            if (value == null && (role == "edit" || role == "document")) name = "";
            string content = Clean(value);
            if (content.Length > 0 && name.Length > 0 && (name.IndexOf(content, StringComparison.Ordinal) >= 0 ||
                (name.Length > 12 && content.IndexOf(name, StringComparison.Ordinal) >= 0))) name = "";
            if (name.Length > 80) name = name.Substring(0, 80).TrimEnd();
            string result = (role + " " + name).Trim();
            return result.Length > MaxFocused ? result.Substring(0, MaxFocused).TrimEnd() : result;
        }

        // A text field's name in the snapshot: its label, only when the content was read and the label
        // does not repeat it, the field is writable and the label is short. "" leaves the field out.
        internal static string FieldName(string name, string value, bool readOnly)
        {
            if (value == null || readOnly) return "";
            name = Clean(name);
            string content = Clean(value);
            if (name.Length == 0 || name.Length > 60) return "";
            if (content.Length > 0 && (name.IndexOf(content, StringComparison.Ordinal) >= 0 ||
                content.IndexOf(name, StringComparison.Ordinal) >= 0)) return "";
            return name;
        }

        private static string Clean(string value)
        {
            var line = new StringBuilder();
            foreach (char c in value ?? "") line.Append(Char.IsControl(c) ? ' ' : c);
            return System.Text.RegularExpressions.Regex.Replace(line.ToString(), " {2,}", " ").Trim();
        }

        // After "apri Excel" a task follows the new app: its process ("EXCEL") or title ("Cartella1 - Excel")
        // must match the name that was opened.
        internal static bool SameApp(string expected, string process, string title)
        {
            if (String.IsNullOrEmpty(expected)) return false;
            var names = new List<Element>();
            foreach (string name in new[] { process, title, TitleTail(title) })
                if (!String.IsNullOrEmpty(name))
                    names.Add(new Element { Id = "w" + names.Count, Kind = "button", Name = name, Enabled = true });
            return Intent.Choose(Intent.Rank(names, expected)).Count > 0;
        }

        private static string TitleTail(string title)
        {
            title = title ?? "";
            int dash = Math.Max(title.LastIndexOf(" - ", StringComparison.Ordinal), title.LastIndexOf(" — ", StringComparison.Ordinal));
            return dash >= 0 ? title.Substring(dash + 3).Trim() : "";
        }
    }
}
