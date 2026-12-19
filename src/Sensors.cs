using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// 1.1 sensors: level 0 of discreet proactivity. Cheap, deterministic, model-free watchers that wake
// Lucy only when something real happens: a finished download, the same error dialog again and again,
// a date or an email address copied to the clipboard. Lucy then PROPOSES one thing and waits for a
// yes; she never acts alone. Every sensor is off by default and the Governor lets through at most one
// proposal every half hour, never while paused, busy, typing or in a full-screen app.
// Nothing here reads file contents, logs clipboard text or keeps it beyond the 60-second question.
namespace LucyAI
{
    internal static class Sensor
    {
        internal const string Downloads = "downloads", Errors = "errors", Clipboard = "clipboard";
    }

    // One thing Lucy may offer. Question false: a heads-up with nothing to answer.
    internal sealed class Proposal
    {
        internal const string MoveDocument = "move-documents", MovePicture = "move-pictures", Installer = "installer",
            Error = "error", Remind = "remind", Draft = "draft";
        internal string Sensor = "";
        internal string Kind = "";
        internal string Text = "";
        internal bool Question = true;
        internal string Path = "";     // Downloads: the finished file.
        internal long Size;            // Downloads: its size when it settled.
        internal string Key = "";      // Errors: the repeated dialog's key; its title is Title.
        internal string Title = "";
        internal int Count;
        internal DateTime When;        // Clipboard date: local due time.
        internal string Address = "";  // Clipboard email: kept in RAM for the question only.
        internal DateTime Created;
    }

    // The global rules. Not thread-safe: desktop thread only.
    internal sealed class Governor
    {
        internal const int GapMinutes = 30;          // At most one proposal per half hour, all sensors together.
        internal const int FreshMinutes = 5;         // A candidate that could not be shown by then is dropped.
        internal const int TypingSeconds = 3;        // Input this recent means the user is busy.
        internal const int AnswerSeconds = 60;       // The yes/no window, as for scheduled tasks.
        internal static readonly TimeSpan Gap = TimeSpan.FromMinutes(GapMinutes);

        internal Func<DateTime> Clock = delegate { return DateTime.Now; };
        internal bool Downloads, Errors, Clipboard;
        internal string MutedOn = "";                // yyyy-MM-dd: "Silenzia per oggi".
        private DateTime last = DateTime.MinValue;
        private Proposal waiting;

        internal bool Any { get { return Downloads || Errors || Clipboard; } }
        internal Proposal Waiting { get { return waiting; } }

        internal bool Enabled(string sensor)
        {
            switch (sensor)
            {
                case Sensor.Downloads: return Downloads;
                case Sensor.Errors: return Errors;
                case Sensor.Clipboard: return Clipboard;
                default: return false;
            }
        }

        internal void Set(string sensor, bool on)
        {
            switch (sensor)
            {
                case Sensor.Downloads: Downloads = on; break;
                case Sensor.Errors: Errors = on; break;
                case Sensor.Clipboard: Clipboard = on; break;
            }
            if (!on && waiting != null && waiting.Sensor == sensor) waiting = null;
        }

        internal static string Day(DateTime local) { return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        internal bool MutedToday { get { return MutedOn == Day(Clock()); } }

        internal void MuteToday() { MutedOn = Day(Clock()); waiting = null; }

        // Why a proposal from this sensor cannot be shown now, or null. "off", "muted" and "rate" drop the
        // candidate; the others are moments that pass (paused, busy, typing, fullscreen).
        internal string Block(string sensor, bool paused, bool busy, bool typing, bool fullScreen)
        {
            if (!Enabled(sensor)) return "off";
            if (MutedToday) return "muted";
            if (paused) return "paused";
            if (Clock() - last < Gap) return "rate";
            if (busy) return "busy";
            if (typing) return "typing";
            if (fullScreen) return "fullscreen";
            return null;
        }

        // Keeps the newest candidate (one at a time). False when the sensor is off or muted or too soon.
        internal bool Offer(Proposal proposal)
        {
            if (proposal == null || !Enabled(proposal.Sensor) || MutedToday) return false;
            if (Clock() - last < Gap) return false;
            proposal.Created = Clock();
            waiting = proposal;
            return true;
        }

        internal void Drop() { waiting = null; }

        // The candidate to show now, or null. Taking it starts the half-hour gap.
        internal Proposal Take(bool paused, bool busy, bool typing, bool fullScreen)
        {
            if (waiting == null) return null;
            if (Clock() - waiting.Created > TimeSpan.FromMinutes(FreshMinutes)) { waiting = null; return null; }
            string reason = Block(waiting.Sensor, paused, busy, typing, fullScreen);
            if (reason == "off" || reason == "muted" || reason == "rate") { waiting = null; return null; }
            if (reason != null) return null;
            var proposal = waiting;
            waiting = null;
            last = Clock();
            return proposal;
        }
    }

    // ---- Downloads ------------------------------------------------------------------------------

    internal static class DownloadRules
    {
        internal const string Document = "document", Installer = "installer", Image = "image";
        private static readonly string[] Documents = {
            ".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt", ".xls", ".xlsx", ".xlsm", ".ods", ".csv",
            ".ppt", ".pptx", ".odp", ".epub"
        };
        private static readonly string[] Installers = { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle" };
        private static readonly string[] Images = { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".bmp", ".tif", ".tiff" };
        // Browsers and download managers write under these names until the file is complete.
        private static readonly string[] Partials = {
            ".crdownload", ".part", ".partial", ".tmp", ".temp", ".download", ".opdownload", ".!ut", ".!qb",
            ".bc!", ".td", ".aria2", ".filepart", ".dtapart"
        };

        // "document", "installer", "image" or null for anything else (archives, media, unknown).
        internal static string Kind(string path)
        {
            if (String.IsNullOrEmpty(path) || Partial(path)) return null;
            string ext;
            try { ext = Path.GetExtension(path).ToLowerInvariant(); }
            catch (ArgumentException) { return null; }
            if (Array.IndexOf(Documents, ext) >= 0) return Document;
            if (Array.IndexOf(Installers, ext) >= 0) return Installer;
            if (Array.IndexOf(Images, ext) >= 0) return Image;
            return null;
        }

        internal static bool Partial(string path)
        {
            if (String.IsNullOrEmpty(path)) return true;
            string name;
            try { name = Path.GetFileName(path); }
            catch (ArgumentException) { return true; }
            if (name.Length == 0 || name.StartsWith("~$", StringComparison.Ordinal) || name.StartsWith(".~", StringComparison.Ordinal) ||
                name.StartsWith(".", StringComparison.Ordinal) || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
            string lower = name.ToLowerInvariant();
            foreach (string end in Partials)
                if (lower.EndsWith(end, StringComparison.Ordinal)) return true;
            // "Unconfirmed 123456.crdownload" was renamed but Chrome may still be finishing.
            return lower.StartsWith("unconfirmed ", StringComparison.Ordinal);
        }

        // name, "name (2).ext", "name (3).ext"…: the first that taken() says is free. Null after 999.
        internal static string FreeName(string folder, string fileName, Func<string, bool> taken)
        {
            for (int n = 1; n <= 999; n++)
            {
                string candidate = Path.Combine(folder, Numbered(fileName, n));
                if (!taken(candidate)) return candidate;
            }
            return null;
        }

        internal static string Numbered(string fileName, int n)
        {
            if (n <= 1) return fileName;
            string ext = Path.GetExtension(fileName);
            string stem = fileName.Substring(0, fileName.Length - ext.Length);
            return stem + " (" + n.ToString(CultureInfo.InvariantCulture) + ")" + ext;
        }

        // Moves source into folder under a free name and returns the new path, or null. Never overwrites:
        // File.Move refuses an existing target, so a file that appears meanwhile only moves us to the next name.
        internal static string Move(string source, string folder)
        {
            string name = Path.GetFileName(source);
            for (int n = 1; n <= 999; n++)
            {
                string target = Path.Combine(folder, Numbered(name, n));
                if (File.Exists(target) || Directory.Exists(target)) continue;
                try { File.Move(source, target); return target; }
                catch (IOException)
                {
                    if (File.Exists(target) || Directory.Exists(target)) continue;
                    return null; // The source is open, gone or the disk refused.
                }
                catch (UnauthorizedAccessException) { return null; }
            }
            return null;
        }

        internal static bool Inside(string path, string folder)
        {
            try
            {
                string dir = Path.GetFullPath(Path.GetDirectoryName(path)).TrimEnd('\\', '/');
                return String.Equals(dir, Path.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }
    }

    // Size-stable detection with an injected clock: a file is ready once its size has been the same,
    // and above zero, for Quiet. Missing files are forgotten. Not thread-safe: the caller locks.
    internal sealed class SizeSettle
    {
        internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3);
        internal static readonly TimeSpan GiveUp = TimeSpan.FromMinutes(30);
        internal const int MaxFiles = 200;
        private sealed class Entry { internal long Size = -2; internal DateTime Since, First; }
        private readonly Func<DateTime> clock;
        private readonly Dictionary<string, Entry> files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        internal SizeSettle(Func<DateTime> clock) { this.clock = clock; }

        internal int Count { get { return files.Count; } }

        internal void Seen(string path)
        {
            if (String.IsNullOrEmpty(path) || files.ContainsKey(path) || files.Count >= MaxFiles) return;
            var now = clock();
            files[path] = new Entry { Since = now, First = now };
        }

        // size(path) returns -1 when the file is gone. Ready files are returned once and forgotten.
        internal List<string> Ready(Func<string, long> size)
        {
            var ready = new List<string>();
            var drop = new List<string>();
            var now = clock();
            foreach (var pair in files)
            {
                long current = size(pair.Key);
                var entry = pair.Value;
                if (current < 0 || now - entry.First > GiveUp) { drop.Add(pair.Key); continue; }
                if (current != entry.Size) { entry.Size = current; entry.Since = now; continue; }
                if (current > 0 && now - entry.Since >= Quiet) { ready.Add(pair.Key); drop.Add(pair.Key); }
            }
            foreach (string path in drop) files.Remove(path);
            return ready;
        }
    }

    // FileSystemWatcher on the Downloads folder (top level only). found(path) runs on a pool thread for a
    // finished document, installer or image that appeared after Start. Only names, sizes and times are read.
    internal sealed class DownloadWatch : IDisposable
    {
        private readonly object gate = new object();
        private readonly string folder;
        private readonly Action<string> found;
        private readonly DateTime startUtc = DateTime.UtcNow;
        private readonly SizeSettle settle = new SizeSettle(delegate { return DateTime.UtcNow; });
        private FileSystemWatcher watcher;
        private Timer timer;
        private bool disposed;

        internal string Folder { get { return folder; } }

        private DownloadWatch(string folder, Action<string> found)
        {
            this.folder = folder;
            this.found = found;
        }

        // Null when the folder is missing or cannot be watched.
        internal static DownloadWatch Start(string folder, Action<string> found)
        {
            if (String.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            var watch = new DownloadWatch(folder, found);
            try
            {
                watch.watcher = new FileSystemWatcher(folder) {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite
                };
                watch.watcher.Created += delegate(object s, FileSystemEventArgs e) { watch.Saw(e.FullPath); };
                watch.watcher.Changed += delegate(object s, FileSystemEventArgs e) { watch.Saw(e.FullPath); };
                watch.watcher.Renamed += delegate(object s, RenamedEventArgs e) { watch.Saw(e.FullPath); };
                watch.timer = new Timer(delegate { watch.Tick(); }, null, 1000, 1000);
                watch.watcher.EnableRaisingEvents = true;
                return watch;
            }
            catch (Exception) { watch.Dispose(); return null; }
        }

        private void Saw(string path)
        {
            if (DownloadRules.Partial(path) || DownloadRules.Kind(path) == null) return;
            lock (gate) { if (!disposed) settle.Seen(path); }
        }

        private void Tick()
        {
            List<string> ready;
            lock (gate)
            {
                if (disposed || settle.Count == 0) return;
                ready = settle.Ready(SizeOf);
            }
            foreach (string path in ready)
                if (Eligible(path, startUtc)) found(path);
        }

        private static long SizeOf(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? info.Length : -1;
            }
            catch (Exception) { return -1; }
        }

        // A plain, complete file that was created after the watcher started; never an older file moved in.
        internal static bool Eligible(string path, DateTime startUtc)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0) return false;
                var skip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary | FileAttributes.ReparsePoint | FileAttributes.Offline;
                if ((info.Attributes & skip) != 0) return false;
                var slack = TimeSpan.FromSeconds(2);
                if (info.CreationTimeUtc < startUtc - slack || info.LastWriteTimeUtc < startUtc - slack) return false;
                // Firefox keeps an empty placeholder next to "name.part" until it is done.
                foreach (string end in new[] { ".part", ".crdownload", ".download" })
                    if (File.Exists(path + end)) return false;
                return DownloadRules.Kind(path) != null;
            }
            catch (Exception) { return false; }
        }

        public void Dispose()
        {
            lock (gate) { disposed = true; }
            if (watcher != null) { try { watcher.EnableRaisingEvents = false; watcher.Dispose(); } catch (Exception) { } watcher = null; }
            if (timer != null) { timer.Dispose(); timer = null; }
        }
    }

    // ---- Repeated errors ------------------------------------------------------------------------

    // The same dialog (same app, same title) Count times within Window, from Memory's timeline.
    internal sealed class ErrorRepeat
    {
        internal const int Count = 3;
        internal static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
        internal static readonly TimeSpan Again = TimeSpan.FromMinutes(60); // Not the same error twice in an hour.
        private readonly Dictionary<string, DateTime> asked = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        internal static string Key(MemoryEvent e)
        {
            if (e == null) return "";
            string what = e.Title.Length > 0 ? e.Title : e.Message.Length > 80 ? e.Message.Substring(0, 80) : e.Message;
            string text = Intent.Normalize(what);
            return text.Length == 0 ? "" : (e.App ?? "").ToLowerInvariant() + "|" + text;
        }

        // The newest dialog whose key repeats enough, or null. A found key is not offered again for an hour.
        internal MemoryEvent Find(IList<MemoryEvent> events, DateTime nowUtc, IList<string> privateApps, out int count)
        {
            count = 0;
            if (events == null) return null;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var newest = new Dictionary<string, MemoryEvent>(StringComparer.Ordinal);
            foreach (var e in events)
            {
                if (e == null || e.Kind != MemoryEvent.Dialog || nowUtc - e.Utc > Window || e.Utc > nowUtc + TimeSpan.FromMinutes(1)) continue;
                if (Memory.Private(e.App, e.Title, privateApps)) continue;
                string key = Key(e);
                if (key.Length == 0) continue;
                int n;
                counts.TryGetValue(key, out n);
                counts[key] = n + 1;
                newest[key] = e;
            }
            MemoryEvent best = null;
            foreach (var pair in counts)
            {
                if (pair.Value < Count) continue;
                DateTime when;
                if (asked.TryGetValue(pair.Key, out when) && nowUtc - when < Again) continue;
                var e = newest[pair.Key];
                if (best == null || e.Utc > best.Utc) { best = e; count = pair.Value; }
            }
            if (best != null) asked[Key(best)] = nowUtc;
            return best;
        }
    }

    // ---- Clipboard ------------------------------------------------------------------------------

    // The SHAPE of short copied text: a whole date (optionally with a time) or a whole email address.
    // The text itself is never stored or logged; only the parsed date or the address leaves here.
    internal static class ClipboardShape
    {
        internal const int MaxLength = 500;
        internal const string Date = "date", Email = "email";

        private static readonly Dictionary<string, int> Months = BuildMonths();
        private static Dictionary<string, int> BuildMonths()
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            string[] it = { "gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre" };
            string[] itShort = { "gen", "feb", "mar", "apr", "mag", "giu", "lug", "ago", "set", "ott", "nov", "dic" };
            string[] en = { "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december" };
            string[] enShort = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
            for (int i = 0; i < 12; i++)
                foreach (var name in new[] { it[i], itShort[i], en[i], enShort[i] }) map[name] = i + 1;
            map["sept"] = 9;
            return map;
        }

        private const string MonthWords = "gennaio|febbraio|marzo|aprile|maggio|giugno|luglio|agosto|settembre|ottobre|novembre|dicembre|" +
            "january|february|march|april|may|june|july|august|september|october|november|december|" +
            "gen|feb|mar|apr|mag|giu|lug|ago|set|ott|nov|dic|jan|jun|jul|aug|sept|sep|oct|dec";
        private const string DayWords = @"(?:(?:lunedi|martedi|mercoledi|giovedi|venerdi|sabato|domenica|lun|mar|mer|gio|ven|sab|dom|" +
            @"monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)\.?,? )?";
        private const string TimePart = @"(?:,? (?:(?:ore|alle|at|h|dalle|from) )?(?:(?<h>\d{1,2})[:.](?<mi>\d{2})(?::\d{2})?(?: ?(?<ap>am|pm))?|(?<h>\d{1,2}) ?(?<ap>am|pm))|,? (?:ore|alle|at) (?<h>\d{1,2}))?";
        private static readonly Regex Numeric = new Regex("^" + DayWords + @"(?<a>\d{1,2})(?<sep>[/.\-])(?<b>\d{1,2})\k<sep>(?<y>\d{4}|\d{2})" + TimePart + "$");
        private static readonly Regex Iso = new Regex(@"^(?<y>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})(?:(?:t| )(?<h>\d{1,2}):(?<mi>\d{2})(?::\d{2}(?:\.\d+)?)?(?:z|[+\-]\d{2}:?\d{2})?)?$");
        private static readonly Regex DayMonth = new Regex("^" + DayWords + @"(?<d>\d{1,2})(?:°|º|st|nd|rd|th)? (?:di )?(?<mon>" + MonthWords + @")\.?(?:,? (?<y>\d{4}))?" + TimePart + "$");
        private static readonly Regex MonthDay = new Regex("^" + DayWords + @"(?<mon>" + MonthWords + @")\.? (?<d>\d{1,2})(?:st|nd|rd|th)?(?:,? (?<y>\d{4}))?" + TimePart + "$");
        private static readonly Regex Address = new Regex(@"^(?:mailto:)?(?:[^<>@\r\n]{1,60} )?<?(?<a>[A-Za-z0-9._%+'-]{1,64}@[A-Za-z0-9-]{1,63}(?:\.[A-Za-z0-9-]{1,63})*\.[A-Za-z]{2,24})>?$");

        // "date", "email" or null. now is local time; monthFirst reads 03/04/2027 as March 4 (US style).
        internal static string Kind(string text, DateTime now, bool monthFirst, out DateTime when, out string address)
        {
            when = default(DateTime);
            address = null;
            if (text == null || text.Length > MaxLength) return null;
            string s = Regex.Replace(text.Trim(), @"\s+", " ");
            if (s.Length == 0 || s.Length > 80) return null;
            if (ParseEmail(s, out address)) return Email;
            if (ParseDate(s, now, monthFirst, out when)) return Date;
            return null;
        }

        internal static bool ParseEmail(string s, out string address)
        {
            address = null;
            var match = Address.Match(s.Trim());
            if (!match.Success || match.Groups["a"].Value.Length > 254 || match.Groups["a"].Value.Contains("..")) return false;
            address = match.Groups["a"].Value;
            return true;
        }

        // A whole date in the future (within two years), with its time or 9:00.
        internal static bool ParseDate(string text, DateTime now, bool monthFirst, out DateTime when)
        {
            when = default(DateTime);
            string s = Plain(text).TrimEnd('.');
            int year = -1, month, day;
            Match match;
            if ((match = Iso.Match(s)).Success)
            {
                year = Int(match.Groups["y"].Value);
                month = Int(match.Groups["m"].Value);
                day = Int(match.Groups["d"].Value);
            }
            else if ((match = Numeric.Match(s)).Success)
            {
                int a = Int(match.Groups["a"].Value), b = Int(match.Groups["b"].Value);
                bool first = a <= 12 && (b > 12 || monthFirst);
                month = first ? a : b;
                day = first ? b : a;
                year = Int(match.Groups["y"].Value);
                if (year < 100) year += 2000;
            }
            else if ((match = DayMonth.Match(s)).Success || (match = MonthDay.Match(s)).Success)
            {
                day = Int(match.Groups["d"].Value);
                month = Months[match.Groups["mon"].Value];
                if (match.Groups["y"].Success) year = Int(match.Groups["y"].Value);
            }
            else return false;
            int hour = 9, minute = 0;
            if (match.Groups["h"].Success)
            {
                hour = Int(match.Groups["h"].Value);
                minute = match.Groups["mi"].Success ? Int(match.Groups["mi"].Value) : 0;
                string ap = match.Groups["ap"].Success ? match.Groups["ap"].Value : "";
                if (ap.Length > 0 && (hour < 1 || hour > 12)) return false;
                if (ap == "pm" && hour < 12) hour += 12;
                if (ap == "am" && hour == 12) hour = 0;
                if (hour > 23 || minute > 59) return false;
            }
            bool yearGiven = year > 0;
            if (!yearGiven) year = now.Year;
            if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(Math.Max(1, Math.Min(9999, year)), month)) return false;
            if (year < 1 || year > 9998) return false;
            var at = new DateTime(year, month, day, hour, minute, 0);
            if (!yearGiven && at <= now && month <= 12)
            {
                if (day > DateTime.DaysInMonth(year + 1, month)) return false;
                at = new DateTime(year + 1, month, day, hour, minute, 0);
            }
            if (at <= now || at > now.AddYears(2)) return false;
            when = at;
            return true;
        }

        // Lower case, no accents, single spaces; keeps digits and the punctuation dates use.
        private static string Plain(string text)
        {
            string decomposed = (text ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var plain = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
            return Regex.Replace(plain.ToString(), @"\s+", " ").Trim();
        }

        private static int Int(string digits)
        {
            int value;
            return Int32.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value) ? value : -1;
        }

        // Whether Lucy may look at the clipboard at all: not over private apps (Memory's rules), not when
        // the copying app asked clipboard monitors to ignore it, not for Lucy's own copies.
        internal static bool MayLook(string app, string title, IList<string> privateApps, bool excluded, bool ownCopy)
        {
            if (excluded || ownCopy) return false;
            return !Memory.Private(app, title, privateApps);
        }
    }

    // ---- Windows ---------------------------------------------------------------------------------

    internal static class SensorNative
    {
        internal const int ClipboardUpdate = 0x031D; // WM_CLIPBOARDUPDATE
        private const int AcceptsNotifications = 5;  // QUNS_ACCEPTS_NOTIFICATIONS

        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("ole32.dll")] private static extern void CoTaskMemFree(IntPtr memory);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { internal uint Size, Time; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        private static readonly Guid DownloadsId = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        // A presentation, a full-screen game or video, Focus assist's quiet time: not now.
        internal static bool FullScreen()
        {
            try
            {
                int state;
                return SHQueryUserNotificationState(out state) == 0 && state != AcceptsNotifications;
            }
            catch (Exception) { return false; }
        }

        // FOLDERID_Downloads, which the user may have moved; the profile's Downloads otherwise.
        internal static string Downloads()
        {
            try
            {
                IntPtr path;
                if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out path) == 0 && path != IntPtr.Zero)
                {
                    try { return Marshal.PtrToStringUni(path); }
                    finally { CoTaskMemFree(path); }
                }
            }
            catch (Exception) { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        // Input within the last seconds (keyboard or mouse).
        internal static bool RecentInput(int seconds)
        {
            try
            {
                var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
                if (!GetLastInputInfo(ref info)) return false;
                return unchecked((uint)Environment.TickCount - info.Time) < (uint)(seconds * 1000);
            }
            catch (Exception) { return false; }
        }

        // Password managers mark their copies with these formats so clipboard watchers stay away.
        internal static bool ExcludedCopy()
        {
            try
            {
                foreach (string name in new[] { "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                {
                    uint format = RegisterClipboardFormat(name);
                    if (format != 0 && IsClipboardFormatAvailable(format)) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        internal static bool OwnCopy(uint self)
        {
            try
            {
                IntPtr owner = GetClipboardOwner();
                if (owner == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(owner, out pid);
                return pid == self;
            }
            catch (Exception) { return false; }
        }
    }
}
