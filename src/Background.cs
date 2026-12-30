using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LucyAI
{
    // 1.0 background jobs: Lucy drafts a mail or fills a spreadsheet FILE while the user keeps working.
    // Jobs never touch the foreground window, the mouse or the keyboard: they talk to Outlook and Excel
    // through COM (Office.cs) or write files. Nothing is ever sent. One job at a time on its own STA thread.
    internal enum JobState { Queued, Running, Done, Failed, Cancelled }

    internal sealed class Job
    {
        private static int last;
        internal readonly int Id = Interlocked.Increment(ref last);
        internal readonly string Kind;      // "email", "sheet", "read".
        internal readonly string Title;     // "Bozza mail a Mario".
        internal volatile JobState State = JobState.Queued;
        internal string Result = "";        // What Lucy tells the user (or the external assistant).
        internal Dictionary<string, object> Data; // Structured result for MCP.
        internal Func<Job, string> Work;    // Runs on the job thread; returns Result. Throw to fail.
        internal Action<Job> Finished;      // On the UI thread, once, for every end state.
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private volatile bool cancelled;

        internal Job(string kind, string title)
        {
            Kind = kind;
            Title = title ?? kind;
        }

        internal bool Cancelled { get { return cancelled; } }

        internal void Cancel()
        {
            cancelled = true;
            stop.Set();
        }

        internal void Check()
        {
            if (cancelled) throw new OperationCanceledException();
        }

        // Waits, but wakes up at once on cancel. False when cancelled.
        internal bool Sleep(int milliseconds)
        {
            return !stop.WaitOne(milliseconds) && !cancelled;
        }

        internal WaitHandle Stopped { get { return stop; } }
    }

    // Runs jobs one at a time, in order, on a background STA thread (COM servers need STA). At most
    // MaxQueued wait behind the running one. post marshals the Finished callback to the UI thread.
    internal sealed class JobRunner : IDisposable
    {
        internal const int MaxQueued = 5, MaxHistory = 5;
        private readonly object gate = new object();
        private readonly Queue<Job> queue = new Queue<Job>();
        private readonly List<Job> history = new List<Job>();
        private readonly Action<Action> post;
        private Thread thread;
        private Job running;
        private bool disposed;

        internal JobRunner(Action<Action> post)
        {
            this.post = post;
        }

        // Waits between retries while Office is busy: 250 ms doubling up to 4 s.
        internal static int Backoff(int attempt)
        {
            return Math.Min(4000, 250 << Math.Min(Math.Max(attempt, 0), 5));
        }

        // False when MaxQueued jobs are already waiting (or after Dispose).
        internal bool Enqueue(Job job)
        {
            lock (gate)
            {
                if (disposed || queue.Count >= MaxQueued) return false;
                queue.Enqueue(job);
                if (thread == null)
                {
                    thread = new Thread(Loop) { IsBackground = true, Name = "LucyAI background jobs" };
                    try { thread.SetApartmentState(ApartmentState.STA); }
                    catch (PlatformNotSupportedException) { } // Only off Windows (tests); COM is Windows-only anyway.
                    thread.Start();
                }
                Monitor.PulseAll(gate);
                return true;
            }
        }

        // The running job first, then the queued ones.
        internal List<Job> Active()
        {
            lock (gate)
            {
                var list = new List<Job>();
                if (running != null) list.Add(running);
                list.AddRange(queue);
                return list;
            }
        }

        internal List<Job> Recent()
        {
            lock (gate) return new List<Job>(history);
        }

        internal bool Busy { get { lock (gate) return running != null || queue.Count > 0; } }

        // Ctrl + Alt + X: the running job stops at its next check, the queued ones never start.
        // Returns how many jobs were cancelled.
        internal int Cancel()
        {
            var dropped = new List<Job>();
            int count;
            lock (gate)
            {
                dropped.AddRange(queue);
                queue.Clear();
                count = dropped.Count;
                if (running != null && !running.Cancelled) { running.Cancel(); count++; }
            }
            foreach (var job in dropped)
            {
                job.Cancel();
                job.State = JobState.Cancelled;
                Remember(job);
                Report(job);
            }
            return count;
        }

        // Cancels by id (running or queued). False when no such job is active.
        internal bool Cancel(int id)
        {
            Job dropped = null;
            lock (gate)
            {
                if (running != null && running.Id == id) { running.Cancel(); return true; }
                var rest = new List<Job>(queue);
                queue.Clear();
                foreach (var job in rest)
                    if (job.Id == id && dropped == null) dropped = job;
                    else queue.Enqueue(job);
            }
            if (dropped == null) return false;
            dropped.Cancel();
            dropped.State = JobState.Cancelled;
            Remember(dropped);
            Report(dropped);
            return true;
        }

        internal Job Find(int id)
        {
            lock (gate)
            {
                if (running != null && running.Id == id) return running;
                foreach (var job in queue) if (job.Id == id) return job;
                foreach (var job in history) if (job.Id == id) return job;
            }
            return null;
        }

        private void Loop()
        {
            while (true)
            {
                Job job;
                lock (gate)
                {
                    while (!disposed && queue.Count == 0) Monitor.Wait(gate);
                    if (disposed) return;
                    job = queue.Dequeue();
                    running = job;
                }
                job.State = JobState.Running;
                try
                {
                    job.Check();
                    string result = job.Work == null ? "" : job.Work(job);
                    job.Result = result ?? "";
                    job.State = job.Cancelled ? JobState.Cancelled : JobState.Done;
                }
                catch (OperationCanceledException) { job.State = JobState.Cancelled; }
                catch (JobFailure failure) { job.Result = failure.Message; job.State = JobState.Failed; }
                catch (Exception ex)
                {
                    job.Result = Lang.T("Non ci sono riuscita (", "I couldn’t do it (") + ex.GetType().Name + ").";
                    job.State = job.Cancelled ? JobState.Cancelled : JobState.Failed;
                }
                lock (gate) running = null;
                Remember(job);
                Report(job);
            }
        }

        private void Remember(Job job)
        {
            lock (gate)
            {
                history.Insert(0, job);
                if (history.Count > MaxHistory) history.RemoveRange(MaxHistory, history.Count - MaxHistory);
            }
        }

        private void Report(Job job)
        {
            var finished = job.Finished;
            if (finished == null) return;
            try { post(delegate { finished(job); }); }
            catch (Exception) { }
        }

        public void Dispose()
        {
            int ignored = Cancel();
            lock (gate)
            {
                disposed = true;
                Monitor.PulseAll(gate);
            }
        }
    }

    // A failure with a sentence for the user (thrown by job work).
    internal sealed class JobFailure : Exception
    {
        internal JobFailure(string message) : base(message) { }
    }

    // Which file a job may read or write: under the user's profile only, never in AppData, only .xlsx,
    // .xlsm (macros never run) and .csv; by name, it is searched in the usual folders.
    internal static class Places
    {
        internal static readonly string[] Extensions = { ".xlsx", ".xlsm", ".csv" };
        internal const int MaxDepth = 4, MaxEntries = 2000, MaxChoices = 5;

        internal static string Profile { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
        internal static string Documents { get { return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } }

        internal static List<string> Roots()
        {
            var roots = new List<string>();
            string profile = Profile;
            Add(roots, Documents);
            Add(roots, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Add(roots, Path.Combine(profile, "Downloads"));
            Add(roots, Environment.GetEnvironmentVariable("OneDrive"));
            Add(roots, Path.Combine(profile, "OneDrive"));
            return roots;
        }

        private static void Add(List<string> roots, string path)
        {
            if (String.IsNullOrEmpty(path)) return;
            foreach (var root in roots) if (String.Equals(root, path, StringComparison.OrdinalIgnoreCase)) return;
            roots.Add(path);
        }

        // A path the user (or an external assistant) gave. Returns the full path, or null with a reason.
        internal static string Allowed(string path, string profile, out string error)
        {
            error = null;
            path = (path ?? "").Trim().Trim('"');
            if (path.Length == 0) { error = Lang.T("Manca il nome del file.", "The file name is missing."); return null; }
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) || path.IndexOf(':', 2 < path.Length ? 2 : path.Length) >= 0 ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOf('*') >= 0 || path.IndexOf('?') >= 0)
            { error = Lang.T("Questo percorso non è valido.", "That path isn’t valid."); return null; }
            foreach (string part in path.Split('\\', '/'))
                if (part == "..") { error = Lang.T("Non seguo percorsi con «..».", "I don’t follow paths with “..”."); return null; }
            string full;
            try { full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(profile, path)); }
            catch (Exception) { error = Lang.T("Questo percorso non è valido.", "That path isn’t valid."); return null; }
            string home = profile.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (!full.StartsWith(home, StringComparison.OrdinalIgnoreCase))
            { error = Lang.T("Lavoro solo sui file nella tua cartella utente.", "I only work on files in your user folder."); return null; }
            string appData = home + "AppData" + Path.DirectorySeparatorChar;
            if (full.StartsWith(appData, StringComparison.OrdinalIgnoreCase))
            { error = Lang.T("Non tocco i file delle app in AppData.", "I don’t touch app files in AppData."); return null; }
            if (Array.IndexOf(Extensions, Path.GetExtension(full).ToLowerInvariant()) < 0)
            { error = Lang.T("Lavoro solo su file .xlsx, .xlsm e .csv.", "I only work on .xlsx, .xlsm and .csv files."); return null; }
            return full;
        }

        internal static bool Macros(string path)
        {
            return String.Equals(Path.GetExtension(path), ".xlsm", StringComparison.OrdinalIgnoreCase);
        }

        // A spoken or typed name ("spese", "budget 2025", "spese.csv") as a file name, or "" when nothing is left.
        internal static string SafeName(string name)
        {
            var clean = new StringBuilder();
            foreach (char c in (name ?? "").Trim())
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0 && "<>:\"/\\|?*".IndexOf(c) < 0 && !Char.IsControl(c)) clean.Append(c);
            string text = Regex.Replace(clean.ToString(), @"\s+", " ").Trim().TrimEnd('.').Trim();
            if (text.Length > 80) text = text.Substring(0, 80).Trim();
            if (Regex.IsMatch(text, @"^(?:con|prn|aux|nul|com\d|lpt\d)(?:\..*)?$", RegexOptions.IgnoreCase)) return "";
            return text;
        }

        // "nuovo file budget" -> Documents\budget.xlsx ("budget csv" -> budget.csv).
        internal static string NewFile(string name, string documents)
        {
            string ext = ".xlsx";
            string bare = Extension(name, ref ext);
            string safe = SafeName(bare);
            return safe.Length == 0 ? null : Path.Combine(documents, safe + ext);
        }

        // "spese xlsx" or "spese.csv": the name without its spoken extension.
        internal static string Extension(string name, ref string ext)
        {
            var match = Regex.Match((name ?? "").Trim(), @"^(?<n>.+?)[ .](?<e>xlsx|xlsm|csv)$", RegexOptions.IgnoreCase);
            if (!match.Success) return (name ?? "").Trim();
            ext = "." + match.Groups["e"].Value.ToLowerInvariant();
            return match.Groups["n"].Value;
        }

        // Finds files by name in roots (depth ≤ MaxDepth, at most MaxEntries entries looked at). Exact names
        // win over names that contain every spoken word. More than one result means the user must choose.
        internal static List<string> Search(string spoken, IList<string> roots)
        {
            string ext = null;
            string bare = Extension(spoken, ref ext);
            string wanted = Intent.Normalize(bare);
            var exact = new List<string>();
            var partial = new List<string>();
            if (wanted.Length == 0) return exact;
            string[] words = wanted.Split(' ');
            int seen = 0;
            var pending = new Queue<KeyValuePair<string, int>>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
                if (!String.IsNullOrEmpty(root) && Directory.Exists(root)) pending.Enqueue(new KeyValuePair<string, int>(root, 0));
            while (pending.Count > 0 && seen < MaxEntries)
            {
                var next = pending.Dequeue();
                string folder;
                try { folder = Path.GetFullPath(next.Key); } catch (Exception) { continue; }
                if (!visited.Add(folder.TrimEnd('\\', '/'))) continue;
                IEnumerable<string> entries;
                try { entries = Directory.EnumerateFileSystemEntries(folder); }
                catch (Exception) { continue; }
                try
                {
                    foreach (string entry in entries)
                    {
                        if (++seen > MaxEntries) break;
                        FileAttributes attributes;
                        try { attributes = File.GetAttributes(entry); } catch (Exception) { continue; }
                        if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            // Junctions and links could loop or leave the profile.
                            if ((attributes & FileAttributes.ReparsePoint) == 0 && next.Value + 1 < MaxDepth)
                                pending.Enqueue(new KeyValuePair<string, int>(entry, next.Value + 1));
                            continue;
                        }
                        string extension = Path.GetExtension(entry).ToLowerInvariant();
                        if (Array.IndexOf(Extensions, extension) < 0 || (ext != null && extension != ext)) continue;
                        string name = Path.GetFileName(entry);
                        if (name.StartsWith("~$", StringComparison.Ordinal)) continue; // Excel's lock files.
                        string plain = Intent.Normalize(Path.GetFileNameWithoutExtension(entry));
                        if (plain == wanted) exact.Add(entry);
                        else if (Array.TrueForAll(words, delegate(string word) { return (" " + plain + " ").Contains(" " + word) ; })) partial.Add(entry);
                    }
                }
                catch (Exception) { }
            }
            return exact.Count > 0 ? exact : partial;
        }

        internal static string Choices(IList<string> found)
        {
            var names = new List<string>();
            for (int i = 0; i < found.Count && i < MaxChoices; i++)
                names.Add(Path.GetFileName(found[i]) + " (" + Path.GetFileName(Path.GetDirectoryName(found[i])) + ")");
            return String.Join(", ", names.ToArray()) + (found.Count > MaxChoices ? ", …" : "");
        }

        // A copy before Lucy changes a file that is not open: %LOCALAPPDATA%\LucyAI\backups, newest Keep kept.
        internal const int Keep = 20;
        internal static string BackupFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LucyAI", "backups"); }
        }

        internal static string Backup(string path, string folder, DateTime now)
        {
            Directory.CreateDirectory(folder);
            string copy = Path.Combine(folder, now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + " " + Path.GetFileName(path));
            File.Copy(path, copy, false);
            foreach (string old in Prune(Directory.GetFiles(folder), Keep))
                try { File.Delete(old); } catch (Exception) { }
            return copy;
        }

        // The backups to delete: all but the newest keep (names start with a sortable time).
        internal static List<string> Prune(IList<string> files, int keep)
        {
            var sorted = new List<string>(files);
            sorted.Sort(delegate(string a, string b) { return String.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)); });
            return sorted.Count > keep ? sorted.GetRange(keep, sorted.Count - keep) : new List<string>();
        }
    }

    // A draft mail as a .eml file that any mail app opens as a new, unsent message (X-Unsent: 1).
    internal static class Eml
    {
        internal static string Folder { get { return Path.Combine(Places.Documents, "LucyAI", "Bozze"); } }

        private static readonly Regex Address = new Regex(@"^[A-Za-z0-9._%+'-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}$");

        internal static bool IsAddress(string text)
        {
            return text != null && text.Length <= 254 && Address.IsMatch(text.Trim());
        }

        // "mario@x.it; anna@y.com": every part must be an address. Null when not.
        internal static List<string> Addresses(string text)
        {
            var list = new List<string>();
            foreach (string part in (text ?? "").Split(';', ','))
            {
                string address = part.Trim();
                if (address.Length == 0) continue;
                if (!IsAddress(address) || list.Count >= 10) return null;
                list.Add(address);
            }
            return list.Count == 0 ? null : list;
        }

        // RFC 2047 encoded words (UTF-8, base64), each at most 75 characters, folded with CRLF + space.
        internal static string Header(string text)
        {
            text = Line(text);
            bool ascii = true;
            foreach (char c in text) if (c < 32 || c > 126) ascii = false;
            if (ascii && text.Length <= 900 && !text.Contains("=?")) return text;
            var words = new List<string>();
            var chunk = new StringBuilder();
            foreach (string element in TextElements(text))
            {
                // 45 bytes of UTF-8 become 60 base64 characters: "=?UTF-8?B?" + 60 + "?=" = 72.
                if (Encoding.UTF8.GetByteCount(chunk.ToString() + element) > 45)
                {
                    words.Add(Word(chunk.ToString()));
                    chunk.Clear();
                }
                chunk.Append(element);
            }
            if (chunk.Length > 0) words.Add(Word(chunk.ToString()));
            return String.Join("\r\n ", words.ToArray());
        }

        private static IEnumerable<string> TextElements(string text)
        {
            var e = StringInfo.GetTextElementEnumerator(text);
            while (e.MoveNext()) yield return (string)e.Current;
        }

        private static string Word(string text)
        {
            return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "?=";
        }

        // One header line: no CR, LF or other control characters (no header injection).
        internal static string Line(string text)
        {
            var clean = new StringBuilder();
            foreach (char c in text ?? "") clean.Append(Char.IsControl(c) ? ' ' : c);
            return Regex.Replace(clean.ToString(), " {2,}", " ").Trim();
        }

        internal static string Build(IList<string> to, string subject, string body, DateTime now, TimeSpan offset)
        {
            var text = new StringBuilder();
            text.Append("X-Unsent: 1\r\n");
            if (to != null && to.Count > 0) text.Append("To: ").Append(String.Join(", ", new List<string>(to).ToArray())).Append("\r\n");
            text.Append("Subject: ").Append(Header(subject)).Append("\r\n");
            string zone = (offset < TimeSpan.Zero ? "-" : "+") + Math.Abs(offset.Hours).ToString("00", CultureInfo.InvariantCulture) +
                          Math.Abs(offset.Minutes).ToString("00", CultureInfo.InvariantCulture);
            text.Append("Date: ").Append(now.ToString("ddd, dd MMM yyyy HH':'mm':'ss ", CultureInfo.InvariantCulture)).Append(zone).Append("\r\n");
            text.Append("MIME-Version: 1.0\r\n");
            text.Append("Content-Type: text/plain; charset=UTF-8\r\n");
            text.Append("Content-Transfer-Encoding: base64\r\n");
            text.Append("X-Mailer: LucyAI\r\n");
            text.Append("\r\n");
            string normalized = Regex.Replace(body ?? "", @"\r\n|\r|\n", "\r\n");
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalized));
            for (int i = 0; i < encoded.Length; i += 76)
                text.Append(encoded, i, Math.Min(76, encoded.Length - i)).Append("\r\n");
            return text.ToString();
        }

        // "2026-12-19 1530 Ritardo domani.eml"
        internal static string FileName(string subject, DateTime now)
        {
            string name = Places.SafeName(Line(subject));
            if (name.Length > 60) name = name.Substring(0, 60).Trim();
            if (name.Length == 0) name = Lang.T("Bozza", "Draft");
            return now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + " " + name + ".eml";
        }

        // Writes the draft; never overwrites another file. Returns the path.
        internal static string Save(IList<string> to, string subject, string body, DateTime now, string folder)
        {
            Directory.CreateDirectory(folder);
            string name = FileName(subject, now);
            string path = Path.Combine(folder, name);
            for (int n = 2; File.Exists(path) && n < 100; n++)
                path = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " (" + n + ").eml");
            File.WriteAllText(path, Build(to, subject, body, now, TimeZoneInfo.Local.GetUtcOffset(now)), new UTF8Encoding(false));
            return path;
        }
    }

    // What the user asked for, from the words: a mail ("scrivi una mail a Mario per dirgli…") or a table
    // in a file ("nel file spese aggiungi una tabella con…", "crea un file excel budget con colonne…").
    internal sealed class MailRequest
    {
        internal string To = "";        // Name or address as the user said it ("" when none).
        internal string What = "";      // What the mail should say, in the user's words.
        internal string Raw = "";
    }

    internal sealed class SheetRequest
    {
        internal string File = "";      // Spoken name ("spese") or a path.
        internal bool New;
        internal string What = "";
        internal List<string> Columns = new List<string>();
        internal string Raw = "";
    }

    internal static class Requests
    {
        private const string MailNoun = @"(?:mail|email|e mail|meil|messaggio di posta|messaggio email|posta elettronica)";
        private const string MailVerb = @"(?:scrivi|scrivimi|scrivere|prepara|preparami|componi|componimi|redigi|fai|fammi|crea|creami|manda|mandami|invia|write|draft|compose|prepare|make|send)";
        internal const string Languages = "inglese|italiano|francese|spagnolo|tedesco|portoghese|english|italian|french|spanish|german|portuguese";
        private const string InLanguage = "(?: (?:in|en) (?:" + Languages + "))?";
        private const string Tail = @"(?:per|che|scrivendo che|scrivendo|scrivendogli|scrivendole|dicendo|dicendogli|dicendole|dicendo loro|in cui|con|su|sul|sulla|sullo|riguardo|circa|chiedendo|chiedendogli|chiedendole|e digli|e dille|e chiedi|" +
                                    @"about|saying|writing that|writing|telling|that|to|regarding|with|asking|and tell|and ask|on)";
        // "per dire che…" is the message, not a recipient called "dire".
        private const string Recipient = @"(?<to>(?!(?:dir|dire|dirgli|dirle|digli|dille|chieder\w*|chiedi\w*|avvisar\w*|informar\w*|ricordar\w*|comunicar\w*|ringraziar\w*|invitar\w*|confermar\w*|" +
                                         @"tell|say|ask|let|remind|thank|invite|confirm|inform)\b).+?)";
        private static readonly Regex MailPattern = new Regex(
            @"^(?:(?:metti|salva) (?:in|come) bozza )?" + MailVerb + @"(?: me)?(?: (?:una|un|la|a|an|the))?(?: (?:bozza|draft)(?: (?:di|of|for))?(?: (?:una|un|a|an))?)? " + MailNoun + InLanguage +
            @"(?: (?:a|ad|al|alla|allo|ai|agli|alle|per|to|for) " + Recipient + @")?(?: " + Tail + @" (?<what>.+))?$");
        private static readonly Regex Draft = new Regex(
            @"^(?:metti|salva|save|put)(?: (?:in|come|as|in the|into))? (?:bozza|bozze|draft|drafts)(?: (?:una|un|la|a|an|the))?(?: " + MailNoun + @")?" +
            @"(?: (?:a|ad|al|alla|allo|ai|per|to|for) " + Recipient + @")?(?: " + Tail + @" (?<what>.+))?$");

        private const string FileNoun = @"(?:file excel|file|foglio excel|foglio di calcolo|cartella di lavoro|cartella excel|excel|spreadsheet|excel file|workbook|csv|file csv)";
        private const string AddVerb = @"(?:aggiungi|aggiungimi|inserisci|metti|scrivi|crea|compila|riempi|prepara|fai|add|insert|put|write|create|fill in|fill|make)";
        private static readonly Regex InFile = new Regex(
            @"^(?:nel|nello|nella|sul|sullo|sulla|in|dentro il|dentro al|dentro|al|in the|into the|to the|on the|in my|into my|to my|in|into|to) " + FileNoun +
            @" (?<file>.+?)(?: (?:,|di|di nome|chiamato))? " + AddVerb + @" (?<what>.+)$");
        private static readonly Regex ToFile = new Regex(
            @"^" + AddVerb + @" (?<what>.+?) (?:nel|nello|nella|al|allo|alla|sul|sullo|sulla|in|in the|into the|to the|into|to|in my|into my|to my) " + FileNoun + @" (?<file>\S+(?: \S+)?)$");
        private const string ExcelNoun = @"(?:file excel|foglio excel|foglio di calcolo|cartella di lavoro|cartella excel|file csv|excel file|excel spreadsheet|spreadsheet|workbook|csv file|excel|csv)";
        private static readonly Regex NewFile = new Regex(
            @"^(?:(?:crea|creami|fai|fammi|prepara|preparami|create|make|start|prepare)(?: (?:un|una|a|an))? (?:(?:nuovo|nuova|new) )?" + ExcelNoun + @"|(?:nuovo|nuova|new) (?:" + ExcelNoun + @"|file))" +
            @"(?: (?:nuovo|nuova))?(?: (?:chiamato|chiamata|di nome|dal nome|col nome|con il nome|con nome|called|named))? " +
            @"(?<file>(?!(?:e|ed|and|poi|then|con|with|di|da|per|for|of|in|nel|che|that) )\S+(?: \S+){0,3}?)" +
            @"(?: (?:con|contenente|che contiene|dove|per|with|containing|for|listing) (?<what>.+))?$");

        // Kinds for Intent.Parse: "draft", "sheet", or null. s is already normalized.
        internal static string Kind(string s)
        {
            s = Strip(s);
            if (MailPattern.IsMatch(s) || Draft.IsMatch(s)) return "draft";
            if (InFile.IsMatch(s) || ToFile.IsMatch(s)) return "sheet";
            // "apri il file spese" or "apri Excel e crea…" stay foreground actions.
            var created = NewFile.Match(s);
            if (created.Success && !Regex.IsMatch(created.Groups["file"].Value, @"^(?:nuovo|nuova|new)$")) return "sheet";
            return null;
        }

        private static readonly Regex AnyAddress = new Regex(@"[A-Za-z0-9._%+'-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}");

        // "apri Outlook e scrivi una mail…": the app that was named and the mail request, or false.
        internal static bool Led(string raw, out string app, out string request)
        {
            app = "";
            var lead = Intent.Lead(raw, null, out request);
            if (lead == null || Kind(Intent.Normalize(request)) != "draft") return false;
            app = Intent.Normalize(lead.Argument);
            return true;
        }

        // Whether the app the user named is the one that opens drafts on this PC.
        internal static bool IsMailApp(string app, IEnumerable<string> handlers)
        {
            app = Regex.Replace(app ?? "", @"^(?:il|lo|la|l|i|the|my|mia|mio) ", "");
            if (Regex.IsMatch(app, @"^(?:posta|posta elettronica|programma di posta|app di posta|mail|email|e mail|mail app|email app)$")) return true;
            if (app.Length < 3) return false;
            foreach (string handler in handlers)
                if ((" " + Intent.Normalize(handler) + " ").Contains(" " + app + " ")) return true;
            return false;
        }

        internal static MailRequest Mail(string raw)
        {
            string s = Strip(Intent.Normalize(raw));
            var match = MailPattern.Match(s);
            if (!match.Success) match = Draft.Match(s);
            var request = new MailRequest { Raw = (raw ?? "").Trim() };
            if (!match.Success) return request;
            request.To = Regex.Replace(match.Groups["to"].Value, @"^(?:il|lo|la|l|i|gli|le|mio|mia|the|my) ", "").Trim();
            request.What = match.Groups["what"].Value.Trim();
            // Spoken words lose "@" and "."; a typed address is taken from the words as written.
            var address = AnyAddress.Match(raw ?? "");
            if (address.Success) request.To = address.Value;
            else if (request.To.Length > 0)
            {
                // The recipient as written keeps its capitals ("Mario Rossi").
                var written = Regex.Match(raw ?? "", @"\b" + Regex.Escape(request.To).Replace(@"\ ", @"[\s,]+") + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (written.Success) request.To = written.Value;
                if (request.To.Length > 60) request.To = request.To.Substring(0, 60);
            }
            // The message in the user's own spelling: what follows the tail word ("per", "che", "saying"…)
            // after the recipient, if it is the same words.
            if (request.What.Length > 0 && raw != null)
            {
                string before = s.Substring(0, s.Length - request.What.Length).TrimEnd();
                string tail = Regex.Match(before, @"\S+$").Value;
                int from = 0;
                if (request.To.Length > 0)
                {
                    int at = raw.IndexOf(request.To, StringComparison.OrdinalIgnoreCase);
                    if (at >= 0) from = at + request.To.Length;
                }
                var written = Regex.Match(raw.Substring(from), @"\b" + Regex.Escape(tail) + @"\b[\s,:]*(?<w>.+)$",
                                          RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
                if (written.Success && Intent.Normalize(written.Groups["w"].Value) == request.What)
                    request.What = written.Groups["w"].Value.Trim().TrimEnd('.', '!').Trim();
            }
            return request;
        }

        internal static SheetRequest Sheet(string raw)
        {
            string s = Strip(Intent.Normalize(raw));
            var request = new SheetRequest { Raw = (raw ?? "").Trim() };
            var match = InFile.Match(s);
            if (!match.Success) match = ToFile.Match(s);
            if (!match.Success) { match = NewFile.Match(s); request.New = match.Success; }
            if (!match.Success) return request;
            request.File = match.Groups["file"].Value.Trim();
            request.File = Regex.Replace(request.File, @"^(?:il|lo|la|l|the|my|mio|mia) ", "");
            request.What = match.Groups["what"].Value.Trim();
            // A typed name with its extension ("spese.csv") keeps it.
            var typedName = Regex.Match(raw ?? "", @"\b(?<n>[\w\-]+(?: [\w\-]+)*\.(?:xlsx|xlsm|csv))\b", RegexOptions.IgnoreCase);
            if (typedName.Success && Regex.IsMatch(request.File, @" (?:xlsx|xlsm|csv)$"))
            {
                // As many words as the spoken name has before its extension: "nel file spese.csv" -> "spese.csv".
                string[] words = typedName.Groups["n"].Value.Trim().Split(' ');
                int count = request.File.Split(' ').Length - 1;
                string name = String.Join(" ", words, Math.Max(0, words.Length - count), Math.Min(count, words.Length));
                if (Intent.Normalize(name) == request.File) request.File = name;
            }
            request.Columns = Columns(raw);
            return request;
        }

        private static string Strip(string s)
        {
            s = Regex.Replace(s, @"^(?:(?:ehi|ciao|hey|hello|hi|ok|okay) )?(?:lucy|luci|lusi) ", "");
            s = Regex.Replace(s, @"^(?:per favore|please|scusa|puoi|potresti|riesci a|can you|could you|would you) ", "");
            s = Regex.Replace(s, @"^(?:per favore|please) ", "");
            return Regex.Replace(s, @"^(.+?) (?:per favore|please|lucy|grazie|thanks)$", "$1");
        }

        // "con colonne data, voce e importo", "with columns date, item, amount": the names as written.
        internal static List<string> Columns(string raw)
        {
            var list = new List<string>();
            var match = Regex.Match(raw ?? "", @"\b(?:colonne|columns|intestazioni|headers)\b\s*:?\s*(?<c>[^.\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) return list;
            string text = Regex.Replace(match.Groups["c"].Value, @"^(?:(?:che )?(?:sono|are)\s+)", "", RegexOptions.IgnoreCase);
            // The list ends where the sentence goes on ("… e poi …", "… nel foglio …").
            text = Regex.Split(text, @"\s+(?:e poi|poi|nel|nella|sul|sulla|in the|and then|then)\s+", RegexOptions.IgnoreCase)[0];
            foreach (string part in Regex.Split(text, @"\s*[,;]\s*|\s+(?:e|ed|and)\s+", RegexOptions.IgnoreCase))
            {
                string name = part.Trim().Trim('"', '«', '»', '“', '”', '\'').Trim();
                if (name.Length == 0) continue;
                if (name.Length > 40) name = name.Substring(0, 40).Trim();
                if (list.Count < Sheets.MaxCols) list.Add(name);
            }
            return list;
        }

        // --- content (the compose contract) ------------------------------------------------------
        // Lucy's model (voice worker "compose") writes the content; without it a plain draft is built
        // from the user's own words, and a table needs the columns.

        internal static string EmailJson(MailRequest request, string lang)
        {
            var map = MiniJson.Map("kind", "email", "lang", lang, "instructions", request.Raw);
            if (request.To.Length > 0) map["to"] = request.To;
            return MiniJson.Write(map);
        }

        internal static string TableJson(SheetRequest request, string lang)
        {
            var map = MiniJson.Map("kind", "table", "lang", lang, "instructions", request.Raw);
            if (request.Columns.Count > 0) map["columns"] = new List<object>(request.Columns.ToArray());
            return MiniJson.Write(map);
        }

        // The model's mail: subject and body, or null.
        internal static bool ParseEmail(string json, out string subject, out string body)
        {
            subject = body = null;
            var map = MiniJson.Parse(json ?? "") as IDictionary<string, object>;
            if (map == null || MiniJson.Str(map, "kind") != "email") return false;
            subject = Eml.Line(MiniJson.Str(map, "subject") ?? "");
            body = (MiniJson.Str(map, "body") ?? "").Trim();
            if (subject.Length > JobArgs.MaxSubject) subject = subject.Substring(0, JobArgs.MaxSubject);
            if (body.Length > JobArgs.MaxBody) body = body.Substring(0, JobArgs.MaxBody);
            return subject.Length > 0 && body.Length > 0;
        }

        // The model's table: header row (if any) and rows, within the limits. Null when unusable.
        internal static List<List<object>> ParseTable(string json)
        {
            var map = MiniJson.Parse(json ?? "") as IDictionary<string, object>;
            if (map == null || MiniJson.Str(map, "kind") != "table") return null;
            var all = new List<object>();
            object columns, rows;
            if (map.TryGetValue("columns", out columns) && columns is List<object> && ((List<object>)columns).Count > 0) all.Add(columns);
            if (map.TryGetValue("rows", out rows) && rows is List<object>) all.AddRange((List<object>)rows);
            if (all.Count > Sheets.MaxRows) all.RemoveRange(Sheets.MaxRows, all.Count - Sheets.MaxRows);
            string error;
            return Sheets.Rows(all, out error);
        }

        // Without a model: "per dirgli che domani arrivo tardi" -> "Ciao Mario,\n\ndomani arrivo tardi.\n\n".
        private static readonly Regex Lead = new Regex(
            @"^(?:per\s+)?(?:dirgli|dirle|dire|digli|dille|dir loro|avvisarlo|avvisarla|avvisarli|informarlo|informarla|informarli|comunicargli|comunicarle|ricordargli|ricordarle|" +
            @"tell (?:him|her|them)|telling (?:him|her|them)|let (?:him|her|them) know|saying|say|to say|to tell (?:him|her|them)|remind (?:him|her|them))\s+(?:che\s+|di\s+|that\s+)?|^(?:che|that)\s+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // "…che dice che", "in cui spiego che", "saying that": how the user describes the message, not the message.
        private static readonly Regex Reported = new Regex(
            @"^(?:(?:in cui|dove|nella quale|where|in which)\s+)?(?:(?:si|gli|le|li|i|you|it)\s+)?(?:dic[ae]|dico|dici|diciamo|dicendo|scriv[eoi]|scriviamo|spieg(?:a|o|hi|hiamo)|comunic(?:a|o|hi|hiamo)|inform[aoi]|informiamo|avvis[aoi]|avvisiamo|avvert[eoi]|avvertiamo|ricord[aoi]|ricordiamo|" +
            @"says?|tells?|explains?|informs?|reminds?)\s+(?:(?:a\s+)?(?:loro|lui|lei|tutti|him|her|them|everyone)\s+)?(?:che|that)\s+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static void Fallback(MailRequest request, out string subject, out string body)
        {
            string what = Reported.Replace(Lead.Replace(request.What ?? "", ""), "").Trim();
            if (what.Length == 0) what = (request.What ?? "").Trim();
            string name = Eml.IsAddress(request.To) ? "" : request.To;
            string sentence = what.Length == 0 ? "" : Char.ToUpper(what[0], CultureInfo.CurrentCulture) + what.Substring(1);
            if (sentence.Length > 0 && ".!?".IndexOf(sentence[sentence.Length - 1]) < 0) sentence += ".";
            body = Lang.T("Ciao", "Hi") + (name.Length > 0 ? " " + name : "") + ",\r\n\r\n" + sentence + "\r\n\r\n" + Lang.T("A presto", "Best regards") + "\r\n";
            string[] words = what.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            subject = words.Length == 0 ? Lang.T("Messaggio", "Message") + (name.Length > 0 ? Lang.T(" per ", " for ") + name : "") :
                String.Join(" ", words, 0, Math.Min(words.Length, 6)).TrimEnd('.', ',', ';', ':', '!', '?');
            if (subject.Length > 0) subject = Char.ToUpper(subject[0], CultureInfo.CurrentCulture) + subject.Substring(1);
        }
    }
}
