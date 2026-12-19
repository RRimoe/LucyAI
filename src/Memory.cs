using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Threading;

// Temporal screen memory: a short, local timeline of SEMANTIC desktop changes (app switches, top-level
// windows opened or closed, dialogs and the message they showed), so Lucy can answer "go back to the
// previous window", "what did the error say?" or "what app did I have open five minutes ago?".
// Never keystrokes, field values, documents or screenshots. RAM-only by default; "disk" is opt-in,
// DPAPI-encrypted for the current Windows user and kept 24 hours at most.
namespace LucyAI
{
    internal sealed class MemoryEvent
    {
        internal const string Switch = "switch", Open = "open", Close = "close", Dialog = "dialog";
        internal DateTime Utc;
        internal string Kind = Switch;
        internal string App = "";      // Process name, e.g. "WINWORD".
        internal string Title = "";    // Cleaned window title.
        internal string Message = "";  // Dialogs only: the static text the dialog showed.
        internal IntPtr Window;        // Not persisted: handles mean nothing after a restart.
        internal uint Pid;

        // "Budget - Excel" -> "Excel"; titles without a dash fall back to the process name.
        internal string Name
        {
            get
            {
                string tail = TopWindows.TitleApp(Title);
                return tail.Length > 0 && tail.Length <= 40 && tail != Title ? tail : App.Length > 0 ? App : Title;
            }
        }
    }

    internal sealed class Memory
    {
        internal const string Off = "off", Ram = "ram", Disk = "disk";
        private static readonly string[] Modes = { Off, Ram, Disk };
        // RAM keeps the last hour; disk mode is the user's explicit choice to keep a day.
        internal const int RamEvents = 200, DiskEvents = 2000, TitleLimit = 120, MessageLimit = 400;
        internal static readonly TimeSpan RamAge = TimeSpan.FromMinutes(60), DiskAge = TimeSpan.FromHours(24);
        // Passing through a window (Alt+Tab, a flashing pop-up) is not a visit.
        internal static readonly TimeSpan Transit = TimeSpan.FromMilliseconds(800), Repeat = TimeSpan.FromSeconds(2);

        private readonly object gate = new object();
        private readonly List<MemoryEvent> events = new List<MemoryEvent>();
        private string mode = Ram;
        private MemoryStore store;
        internal Func<DateTime> Clock = delegate { return DateTime.UtcNow; };
        internal string[] PrivateApps = new string[0];

        internal static bool IsMode(string value) { return Array.IndexOf(Modes, value) >= 0; }
        internal string Mode { get { return mode; } }
        internal bool Recording { get { return mode != Off; } }
        internal int MaxEvents { get { return mode == Disk ? DiskEvents : RamEvents; } }
        internal TimeSpan MaxAge { get { return mode == Disk ? DiskAge : RamAge; } }

        // Switching to "disk" loads what an earlier session saved; leaving it deletes the file, and
        // "off" also forgets RAM: turning memory down never leaves old copies behind.
        internal void Apply(string value, MemoryStore disk)
        {
            if (!IsMode(value)) value = Ram;
            lock (gate)
            {
                if (value == mode && (value != Disk || store != null)) return;
                if (value != Disk && store != null) { store.Delete(); store = null; }
                if (value == Off) events.Clear();
                mode = value;
                if (value != Disk || disk == null) return;
                store = disk;
                var now = Clock();
                var known = new List<MemoryEvent>(events);
                events.Clear();
                foreach (var saved in store.Load(now - DiskAge)) events.Add(saved);
                events.AddRange(known);
                events.Sort(delegate(MemoryEvent a, MemoryEvent b) { return a.Utc.CompareTo(b.Utc); });
                Trim(now);
                store.Rewrite(events);
            }
        }

        // "Dimentica tutto": RAM and file.
        internal void Forget()
        {
            lock (gate)
            {
                events.Clear();
                if (store != null) store.Delete(); // Recreated by the next event.
            }
        }

        internal int Count { get { lock (gate) { Trim(Clock()); return events.Count; } } }

        // Returns false when the event was dropped (off, private, debounced or empty).
        internal bool Record(MemoryEvent item)
        {
            if (item == null || mode == Off) return false;
            item.App = Field(item.App, 60);
            item.Title = Field(item.Title, TitleLimit);
            item.Message = Field(item.Message, MessageLimit);
            if (item.App.Length == 0 && item.Title.Length == 0) return false;
            if (Private(item.App, item.Title, PrivateApps)) return false;
            lock (gate)
            {
                var now = Clock();
                if (item.Utc == default(DateTime)) item.Utc = now;
                Trim(now);
                var last = events.Count > 0 ? events[events.Count - 1] : null;
                if (item.Kind == MemoryEvent.Switch)
                {
                    // A, then B for 300 ms, then A again: B was only on the way.
                    if (last != null && last.Kind == MemoryEvent.Switch && item.Utc - last.Utc < Transit)
                    {
                        events.RemoveAt(events.Count - 1);
                        last = LastSwitch();
                    }
                    else last = LastSwitch();
                    if (last != null && last.Window == item.Window && last.App == item.App && last.Title == item.Title) return false;
                }
                else
                {
                    // Same window, same title, same kind within two seconds: one event.
                    for (int i = events.Count - 1; i >= 0 && item.Utc - events[i].Utc < Repeat; i--)
                    {
                        var e = events[i];
                        if (e.Window != item.Window || e.Title != item.Title) continue;
                        if (e.Kind == item.Kind && e.Message == item.Message) return false;
                        // Closed and reopened (or the reverse) at once: a refresh, not two events.
                        if ((e.Kind == MemoryEvent.Open && item.Kind == MemoryEvent.Close) ||
                            (e.Kind == MemoryEvent.Close && item.Kind == MemoryEvent.Open))
                        {
                            events.RemoveAt(i);
                            if (store != null) store.Rewrite(events);
                            return false;
                        }
                    }
                }
                events.Add(item);
                if (events.Count > MaxEvents) events.RemoveRange(0, events.Count - MaxEvents);
                if (store != null) store.Append(item);
                return true;
            }
        }

        private MemoryEvent LastSwitch()
        {
            for (int i = events.Count - 1; i >= 0; i--)
                if (events[i].Kind == MemoryEvent.Switch) return events[i];
            return null;
        }

        private void Trim(DateTime now)
        {
            int drop = 0;
            while (drop < events.Count && now - events[drop].Utc > MaxAge) drop++;
            if (drop > 0) events.RemoveRange(0, drop);
        }

        // Oldest first.
        internal List<MemoryEvent> Snapshot()
        {
            lock (gate) { Trim(Clock()); return new List<MemoryEvent>(events); }
        }

        // The most recent other window the user was in; alive says whether it still exists.
        internal MemoryEvent Previous(IntPtr current, Predicate<MemoryEvent> alive)
        {
            var list = Snapshot();
            var tried = new HashSet<IntPtr>();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var e = list[i];
                if (e.Kind != MemoryEvent.Switch || e.Window == current || !tried.Add(e.Window)) continue;
                if (alive == null || alive(e)) return e;
            }
            return null;
        }

        // minutes == 0: the app before the current one. Otherwise the window in front at that time.
        internal MemoryEvent At(int minutes, IntPtr current)
        {
            if (minutes <= 0) return Previous(current, null);
            var list = Snapshot();
            var when = Clock() - TimeSpan.FromMinutes(minutes);
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Kind == MemoryEvent.Switch && list[i].Utc <= when) return list[i];
            return null;
        }

        internal MemoryEvent LastDialog()
        {
            var list = Snapshot();
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Kind == MemoryEvent.Dialog) return list[i];
            return null;
        }

        // Apps in the order they were first used in the last minutes, deduplicated.
        internal List<string> Apps(int minutes)
        {
            var names = new List<string>();
            var since = Clock() - TimeSpan.FromMinutes(minutes);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = Snapshot();
            // The window already in front when the period began counts too.
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Kind == MemoryEvent.Switch && list[i].Utc <= since) { seen.Add(list[i].Name); names.Add(list[i].Name); break; }
            foreach (var e in list)
                if (e.Utc > since && (e.Kind == MemoryEvent.Switch || e.Kind == MemoryEvent.Open) && seen.Add(e.Name)) names.Add(e.Name);
            return names;
        }

        private static readonly string[] PrivateProcesses = {
            "1password", "bitwarden", "keepass", "keepassxc", "keeweb", "lastpass", "dashlane", "enpass",
            "roboform", "nordpass", "keeper", "keeperpasswordmanager", "protonpass", "passwordsafe", "credentialuibroker",
            "consent", "logonui", "lockapp"
        };
        private static readonly string[] PrivateWords = {
            "password", "passwort", "contrasena", "mot de passe", "bank", "banca", "banking", "1password",
            "bitwarden", "keepass", "lastpass", "inprivate", "incognito", "private browsing", "navigazione anonima",
            "navigazione privata", "finestra privata", "private window"
        };

        // Password managers, banking, private browsing and the user's own list are never recorded.
        internal static bool Private(string app, string title, IList<string> extra)
        {
            string process = (app ?? "").ToLowerInvariant();
            if (process.EndsWith(".exe", StringComparison.Ordinal)) process = process.Substring(0, process.Length - 4);
            if (Array.IndexOf(PrivateProcesses, process) >= 0) return true;
            if (extra != null)
                foreach (string name in extra)
                    if (String.Equals(name, process, StringComparison.OrdinalIgnoreCase)) return true;
            string text = " " + Intent.Normalize(title) + " ";
            foreach (string word in PrivateWords)
                if (text.Contains(word)) return true;
            return false;
        }

        // One line, no control characters, at most limit characters.
        internal static string Field(string value, int limit)
        {
            if (String.IsNullOrEmpty(value)) return "";
            var plain = new StringBuilder(value.Length);
            foreach (char c in value) plain.Append(Char.IsControl(c) || Char.IsWhiteSpace(c) ? ' ' : c);
            string clean = Regex.Replace(plain.ToString(), " {2,}", " ").Trim();
            return clean.Length > limit ? clean.Substring(0, limit).TrimEnd() + "…" : clean;
        }

        // At most two sentences, so a long dialog stays a short spoken answer.
        internal static string Sentences(string text, int count)
        {
            text = Field(text, MessageLimit);
            int end = 0;
            for (int i = 0; i < count; i++)
            {
                var match = Regex.Match(text.Substring(end), @"[.!?](?:\s|$)");
                if (!match.Success) return text;
                end += match.Index + 1;
            }
            return text.Substring(0, end).Trim();
        }

        // Spoken answers. None of them read anything new from the screen: only what was recorded.
        internal static string Quote(string text) { return Lang.T("«", "“") + text + Lang.T("»", "”"); }

        internal static string Ago(int minutes)
        {
            if (minutes <= 0) return Lang.T("Prima", "Before");
            if (minutes == 30) return Lang.T("Mezz’ora fa", "Half an hour ago");
            if (minutes % 60 == 0)
                return minutes == 60 ? Lang.T("Un’ora fa", "An hour ago") :
                    (minutes / 60).ToString(CultureInfo.InvariantCulture) + Lang.T(" ore fa", " hours ago");
            return minutes.ToString(CultureInfo.InvariantCulture) + (minutes == 1 ? Lang.T(" minuto fa", " minute ago") : Lang.T(" minuti fa", " minutes ago"));
        }

        internal static string Within(int minutes)
        {
            if (minutes == 30) return Lang.T("Nell’ultima mezz’ora", "In the last half hour");
            if (minutes == 60) return Lang.T("Nell’ultima ora", "In the last hour");
            if (minutes % 60 == 0)
                return Lang.T("Nelle ultime ", "In the last ") + (minutes / 60).ToString(CultureInfo.InvariantCulture) + Lang.T(" ore", " hours");
            return Lang.T("Negli ultimi ", "In the last ") + minutes.ToString(CultureInfo.InvariantCulture) + Lang.T(" minuti", " minutes");
        }

        internal static string Disabled()
        {
            return Lang.T("La memoria è spenta. Accendila dal menu di Lucy, alla voce Memoria.",
                          "Memory is off. Turn it on from my tray menu, under Memory.");
        }

        private string Forgotten(int minutes)
        {
            return minutes > MaxAge.TotalMinutes ?
                Lang.T("Non ricordo così indietro: tengo solo ", "I don’t remember that far back: I only keep ") +
                    (mode == Disk ? Lang.T("le ultime 24 ore.", "the last 24 hours.") : Lang.T("l’ultima ora.", "the last hour.")) :
                Lang.T("Non ho ricordi di quel momento.", "I don’t remember anything from then.");
        }

        internal string AnswerPrevious(MemoryEvent e)
        {
            if (!Recording) return Disabled();
            if (e == null) return Lang.T("Non ricordo un’altra finestra aperta.", "I don’t remember another open window.");
            return Lang.T("Prima eri in ", "Before this you were in ") + e.Name +
                (e.Title.Length > 0 && e.Title != e.Name ? ": " + Quote(e.Title) : "") + ". " +
                Lang.T("Per tornarci premi Alt + Tab, oppure dì «modalità agisci» e chiedimelo di nuovo.",
                       "To go back press Alt + Tab, or say “act mode” and ask me again.");
        }

        internal string AnswerError()
        {
            if (!Recording) return Disabled();
            var e = LastDialog();
            if (e == null) return Lang.T("Non ho visto comparire errori o avvisi di recente.", "I haven’t seen any error or warning recently.");
            string where = (e.Title.Length > 0 ? Quote(e.Title) : Lang.T("una finestra", "a dialog")) +
                (e.App.Length > 0 ? Lang.T(" di ", " from ") + e.Name : "");
            if (e.Message.Length == 0)
                return Lang.T("L’ultimo avviso era ", "The last dialog was ") + where +
                    Lang.T(", ma non sono riuscita a leggerne il testo.", ", but I couldn’t read its text.");
            return Lang.T("L’ultimo avviso, ", "The last dialog, ") + where + Lang.T(", diceva: ", ", said: ") + Quote(Sentences(e.Message, 2));
        }

        internal string AnswerEarlier(int minutes, IntPtr current)
        {
            if (!Recording) return Disabled();
            var e = At(minutes, current);
            if (e == null) return minutes <= 0 ? Lang.T("Non ricordo un altro programma prima di questo.", "I don’t remember another app before this one.") : Forgotten(minutes);
            return Ago(minutes) + Lang.T(" eri in ", " you were in ") + e.Name +
                (e.Title.Length > 0 && e.Title != e.Name ? ": " + Quote(e.Title) : "") + ".";
        }

        internal string AnswerRecap(int minutes)
        {
            if (!Recording) return Disabled();
            if (minutes <= 0) minutes = (int)MaxAge.TotalMinutes;
            var names = Apps(minutes);
            if (names.Count == 0) return Lang.T("Non ho ricordi di quel periodo.", "I don’t remember anything from that time.");
            if (names.Count > 8) names.RemoveRange(8, names.Count - 8);
            return Within(minutes) + Lang.T(" hai usato: ", " you used: ") + String.Join(", ", names.ToArray()) + ".";
        }
    }

    // Spoken time phrases (already Intent.Normalize'd) -> minutes. -1 when not a time phrase.
    internal static class TimePhrase
    {
        private static readonly Dictionary<string, int> Words = BuildWords();

        private static Dictionary<string, int> BuildWords()
        {
            var words = new Dictionary<string, int>(StringComparer.Ordinal);
            string[] it = { "zero", "uno", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci",
                "undici", "dodici", "tredici", "quattordici", "quindici", "sedici", "diciassette", "diciotto", "diciannove" };
            string[] en = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
                "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
            for (int i = 0; i < it.Length; i++) { words[it[i]] = i; words[en[i]] = i; }
            words["un"] = words["una"] = words["a"] = words["an"] = 1;
            words["paio"] = words["couple"] = 2;
            // Tens: Italian joins them ("venticinque", "trentuno"); English uses two words.
            string[] tensIt = { "venti", "trenta", "quaranta", "cinquanta", "sessanta" };
            string[] tensEn = { "twenty", "thirty", "forty", "fifty", "sixty" };
            for (int t = 0; t < tensIt.Length; t++)
            {
                int ten = 20 + 10 * t;
                words[tensIt[t]] = words[tensEn[t]] = ten;
                string stem = tensIt[t].Substring(0, tensIt[t].Length - 1);
                for (int u = 1; u <= 9; u++)
                {
                    words[(u == 1 || u == 8 ? stem : tensIt[t]) + it[u]] = ten + u;
                    words[tensEn[t] + " " + en[u]] = ten + u;
                }
            }
            return words;
        }

        // 1.0 scheduled tasks build their clock patterns from the same words.
        internal static ICollection<string> NumberWords { get { return Words.Keys; } }

        // "5", "cinque", "venticinque", "twenty five", "un paio di", "a couple of".
        internal static int Number(string text)
        {
            text = (text ?? "").Trim();
            text = Regex.Replace(text, @"^(?:circa|tipo|quasi|forse|about|around|roughly|maybe|like|almost) ", "");
            text = Regex.Replace(text, @"^(?:un paio di|un paio|a couple of|a couple)$", "couple");
            int value;
            if (Regex.IsMatch(text, @"^\d{1,4}$") && Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)) return value;
            return Words.TryGetValue(text, out value) ? value : -1;
        }

        // A span: "10 minuti", "dieci minuti", "mezz ora", "un ora", "2 ore", "half an hour", "the hour".
        internal static int Span(string text)
        {
            text = Regex.Replace((text ?? "").Trim(), @"^(?:circa|tipo|quasi|about|around|roughly|almost) ", "");
            switch (text)
            {
                case "mezz ora": case "mezzora": case "mezza ora": case "half an hour": case "half hour": case "a half hour": return 30;
                case "quarto d ora": case "un quarto d ora": case "quarter of an hour": case "a quarter of an hour": case "quarter hour": case "a quarter hour": return 15;
                case "ora": case "un ora": case "una ora": case "hour": case "an hour": case "one hour": return 60;
                case "minuto": case "un minuto": case "minute": case "a minute": case "one minute": return 1;
            }
            var match = Regex.Match(text, @"^(?<n>.+?) (?:minuti|minuto|min|minutes|minute|mins)$");
            int n;
            if (match.Success) { n = Number(match.Groups["n"].Value); return n > 0 ? n : -1; }
            match = Regex.Match(text, @"^(?<n>.+?) (?:ore|ora|hours|hour)(?: e mezza| and a half)?$");
            if (match.Success)
            {
                n = Number(match.Groups["n"].Value);
                return n > 0 ? n * 60 + (text.EndsWith("mezza") || text.EndsWith("half") ? 30 : 0) : -1;
            }
            return -1;
        }

        // A moment: "prima" / "before" -> 0, "5 minuti fa" / "five minutes ago" -> 5.
        internal static int Ago(string text)
        {
            text = (text ?? "").Trim();
            switch (text)
            {
                case "prima": case "di prima": case "poco fa": case "un attimo fa": case "appena prima": case "prima di questo":
                case "prima di questa": case "in precedenza": case "precedentemente":
                case "before": case "earlier": case "previously": case "just now": case "a moment ago": case "a minute ago":
                case "before this": case "before this one": case "a little while ago": case "a while ago":
                    return text == "a minute ago" ? 1 : 0;
            }
            var match = Regex.Match(text, @"^(?<s>.+) (?:fa|ago|prima)$");
            return match.Success ? Span(match.Groups["s"].Value) : -1;
        }
    }

    // Opt-in disk copy: one line per event, each line DPAPI-encrypted for the current Windows user.
    internal interface IProtector
    {
        byte[] Protect(byte[] data);
        byte[] Unprotect(byte[] data);
    }

    // CryptProtectData through P/Invoke, so the build needs no System.Security.dll reference.
    internal sealed class Dpapi : IProtector
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { internal int Size; internal IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string description, ref Blob entropy,
            IntPtr reserved, IntPtr prompt, int flags, out Blob output);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, ref Blob entropy,
            IntPtr reserved, IntPtr prompt, int flags, out Blob output);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

        private readonly byte[] purpose;
        private const int UiForbidden = 0x1;

        internal Dpapi() : this("LucyAI.memory.v1") { }

        // 1.0: the external brain's API key uses its own purpose ("LucyAI.brain.v1"), shared with voice\brain.py.
        internal Dpapi(string purpose) { this.purpose = Encoding.UTF8.GetBytes(purpose); }

        public byte[] Protect(byte[] data) { return Run(data, true); }
        public byte[] Unprotect(byte[] data) { return Run(data, false); }

        private byte[] Run(byte[] data, bool protect)
        {
            var input = Pin(data);
            var entropy = Pin(purpose);
            var output = new Blob();
            try
            {
                bool ok = protect ?
                    CryptProtectData(ref input, "LucyAI", ref entropy, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output) :
                    CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
                if (!ok || output.Data == IntPtr.Zero) return null;
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
                Marshal.FreeHGlobal(entropy.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }

        private static Blob Pin(byte[] data)
        {
            var blob = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
            Marshal.Copy(data, 0, blob.Data, data.Length);
            return blob;
        }
    }

    internal sealed class MemoryStore
    {
        internal const int MaxBytes = 8 << 20;
        private readonly string path;
        private readonly IProtector protector;

        internal static string DefaultPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"LucyAI\memory.jsonl"); }
        }

        internal MemoryStore(string path, IProtector protector)
        {
            this.path = path;
            this.protector = protector;
        }

        internal static string Serialize(MemoryEvent e)
        {
            return "{\"t\":" + Json.Quote(e.Utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)) +
                ",\"k\":" + Json.Quote(e.Kind) + ",\"app\":" + Json.Quote(e.App) + ",\"title\":" + Json.Quote(e.Title) +
                ",\"msg\":" + Json.Quote(e.Message) + "}";
        }

        // null for anything damaged or unknown.
        internal static MemoryEvent Deserialize(string json)
        {
            var values = Json.Flat(json);
            string time, kind, app, title, message;
            if (values == null || !values.TryGetValue("t", out time) || !values.TryGetValue("k", out kind) ||
                !values.TryGetValue("app", out app) || !values.TryGetValue("title", out title)) return null;
            if (kind != MemoryEvent.Switch && kind != MemoryEvent.Open && kind != MemoryEvent.Close && kind != MemoryEvent.Dialog) return null;
            DateTime utc;
            if (!DateTime.TryParseExact(time, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc)) return null;
            values.TryGetValue("msg", out message);
            return new MemoryEvent {
                Utc = utc, Kind = kind, App = Memory.Field(app, 60), Title = Memory.Field(title, Memory.TitleLimit),
                Message = Memory.Field(message, Memory.MessageLimit)
            };
        }

        internal string Line(MemoryEvent e)
        {
            var sealedBytes = protector.Protect(Encoding.UTF8.GetBytes(Serialize(e)));
            return sealedBytes == null ? null : Convert.ToBase64String(sealedBytes);
        }

        internal MemoryEvent Read(string line)
        {
            try
            {
                var open = protector.Unprotect(Convert.FromBase64String(line.Trim()));
                return open == null ? null : Deserialize(Encoding.UTF8.GetString(open));
            }
            catch (FormatException) { return null; } // Not base64: a damaged or foreign line.
        }

        // Events newer than since, oldest first. A file from another user or PC simply reads as empty.
        internal List<MemoryEvent> Load(DateTime since)
        {
            var list = new List<MemoryEvent>();
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxBytes) return list;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (line.Trim().Length == 0) continue;
                    var e = Read(line);
                    if (e != null && e.Utc > since) list.Add(e);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            list.Sort(delegate(MemoryEvent a, MemoryEvent b) { return a.Utc.CompareTo(b.Utc); });
            return list;
        }

        internal void Append(MemoryEvent e)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes) return; // Rewrite at the next start trims it.
                string line = Line(e);
                if (line == null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Atomic: a temporary file swapped in, like Settings.Save.
        internal void Rewrite(IEnumerable<MemoryEvent> events)
        {
            string temp = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var text = new StringBuilder();
                foreach (var e in events)
                {
                    string line = Line(e);
                    if (line != null) text.Append(line).Append('\n');
                }
                File.WriteAllText(temp, text.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                temp = null;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { }
            }
        }

        internal void Delete()
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Listens for top-level windows and dialogs with out-of-context WinEvents (delivered on the UI
    // thread's message loop). Callbacks stay cheap: Win32 checks only. Reading a dialog's message
    // uses UI Automation on a worker, one at a time, because a hung app can block it.
    internal sealed class MemoryWatch
    {
        private const uint DialogStart = 0x0010, Destroy = 0x8001, Show = 0x8002, Hide = 0x8003;
        private readonly Memory memory;
        private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        private readonly Native.FocusEvent callback;
        private IntPtr dialogHook, windowHook;
        private readonly Dictionary<IntPtr, MemoryEvent> open = new Dictionary<IntPtr, MemoryEvent>();
        private readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        private int reading;
        private bool running;

        private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.Ordinal) {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "MultitaskingViewFrame",
            "XamlExplorerHostIslandWindow", "ForegroundStaging", "TaskSwitcherWnd", "TaskListThumbnailWnd",
            "tooltips_class32", "#32768", "NotifyIconOverflowWindow", "SysShadow", "IME", "MSCTFIME UI",
            "Windows.UI.Input.InputSite.WindowClass", "TopLevelWindowForOverflowXamlIsland"
        };
        private static readonly HashSet<string> ShellApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "TextInputHost",
            "LockApp", "LucyAI"
        };

        internal MemoryWatch(Memory memory)
        {
            this.memory = memory;
            callback = OnEvent;
        }

        internal void Start()
        {
            if (running || !memory.Recording) return;
            running = true;
            dialogHook = Native.SetWinEventHook(DialogStart, DialogStart, IntPtr.Zero, callback, 0, 0, 0);
            windowHook = Native.SetWinEventHook(Destroy, Hide, IntPtr.Zero, callback, 0, 0, 0);
        }

        internal void Stop()
        {
            running = false;
            if (dialogHook != IntPtr.Zero) Native.UnhookWinEvent(dialogHook);
            if (windowHook != IntPtr.Zero) Native.UnhookWinEvent(windowHook);
            dialogHook = windowHook = IntPtr.Zero;
            open.Clear();
            names.Clear();
        }

        // The foreground changed (from Program.Sync).
        internal void Switched(IntPtr hwnd)
        {
            if (!running || hwnd == IntPtr.Zero) return;
            var e = Describe(hwnd, MemoryEvent.Switch);
            if (e == null) return;
            if (memory.Record(e) && !open.ContainsKey(hwnd) && open.Count < 400) open[hwnd] = e;
        }

        private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
        {
            // Only whole windows: carets, cursors and child controls fire the same events.
            if (!running || hwnd == IntPtr.Zero || objectId != 0 || childId != 0) return;
            try
            {
                if (type == Destroy || type == Hide)
                {
                    MemoryEvent known;
                    if (!open.TryGetValue(hwnd, out known)) return;
                    open.Remove(hwnd);
                    memory.Record(new MemoryEvent { Kind = MemoryEvent.Close, App = known.App, Title = known.Title, Window = hwnd, Pid = known.Pid });
                    return;
                }
                if (Input.GetAncestor(hwnd, 2) != hwnd || !Input.IsWindowVisible(hwnd)) return; // GA_ROOT
                MemoryEvent seen;
                if (open.TryGetValue(hwnd, out seen) && seen.Kind == MemoryEvent.Dialog) return; // DIALOGSTART and SHOW both fire.
                bool dialog = type == DialogStart || IsDialog(hwnd);
                if (type == Show && !dialog && Input.GetWindow(hwnd, 4) != IntPtr.Zero) return; // Owned, not a dialog.
                var e = Describe(hwnd, dialog ? MemoryEvent.Dialog : MemoryEvent.Open);
                if (e == null) return;
                if (!dialog)
                {
                    if (open.ContainsKey(hwnd) || open.Count >= 400) return;
                    if (memory.Record(e)) open[hwnd] = e;
                    return;
                }
                open[hwnd] = e;
                ReadDialog(e);
            }
            catch (Exception ex)
            {
                // A window that vanished mid-check must not take down the UI.
                System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            }
        }

        private static bool IsDialog(IntPtr hwnd)
        {
            if (Input.ClassName(hwnd) == "#32770") return true;
            // An owned window with a modal dialog frame (WS_EX_DLGMODALFRAME).
            return Input.GetWindow(hwnd, 4) != IntPtr.Zero && (Native.GetWindowLong(hwnd, -20) & 0x1) != 0;
        }

        // null for Lucy's own windows, shell surfaces, tool windows, minimized, cloaked or untitled ones.
        private MemoryEvent Describe(IntPtr hwnd, string kind)
        {
            uint pid = Desktop.ProcessId(hwnd);
            if (pid == 0 || pid == Input.Self) return null;
            string cls = Input.ClassName(hwnd);
            if (ShellClasses.Contains(cls) || Input.IsIconic(hwnd)) return null;
            if (kind != MemoryEvent.Switch && (Native.GetWindowLong(hwnd, -20) & 0x80) != 0) return null; // WS_EX_TOOLWINDOW
            int cloaked;
            if (Input.DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return null;
            string title = Desktop.Title(hwnd);
            if (title.Length == 0 && kind != MemoryEvent.Dialog) return null;
            string app;
            if (!names.TryGetValue(pid, out app))
            {
                app = Desktop.AppName(hwnd);
                if (names.Count > 256) names.Clear();
                names[pid] = app;
            }
            if (ShellApps.Contains(app)) return null;
            return new MemoryEvent { Kind = kind, App = app, Title = title, Window = hwnd, Pid = pid };
        }

        // The dialog's static texts are its message: the one place memory reads screen text. Never
        // edit fields, documents or password controls. Recorded with the title alone if the read fails.
        private void ReadDialog(MemoryEvent e)
        {
            if (Memory.Private(e.App, e.Title, memory.PrivateApps)) return;
            if (Interlocked.CompareExchange(ref reading, 1, 0) != 0) { memory.Record(e); return; }
            IntPtr hwnd = e.Window;
            uint pid = e.Pid;
            ThreadPool.QueueUserWorkItem(delegate {
                string message = "";
                try { message = DialogText(hwnd, (int)pid); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
                finally { Interlocked.Exchange(ref reading, 0); }
                ui.BeginInvoke(new Action(delegate {
                    if (!running) return;
                    e.Message = message;
                    memory.Record(e);
                }));
            });
        }

        // Worker thread only: UI Automation calls may block on a hung provider.
        internal static string DialogText(IntPtr hwnd, int pid)
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return "";
            var condition = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.IsPasswordProperty, false));
            var texts = root.FindAll(TreeScope.Descendants, condition);
            var parts = new List<string>();
            int length = 0;
            foreach (AutomationElement text in texts)
            {
                if (parts.Count >= 6 || length > Memory.MessageLimit) break;
                var info = text.Current;
                if (info.ProcessId != pid || info.IsOffscreen) continue;
                string name = Target.Clean(info.Name);
                if (name.Length == 0 || parts.Contains(name)) continue;
                parts.Add(name);
                length += name.Length + 1;
            }
            return String.Join(" ", parts.ToArray());
        }
    }
}
