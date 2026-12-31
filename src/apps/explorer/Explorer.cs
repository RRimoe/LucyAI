using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LucyAI.Apps.Explorer
{
    // 1.12 file manager, the part without a window: what a folder holds, sorting, back and forward,
    // and the changes a person makes by hand. What Lucy does goes through FileOps and FileSafety
    // (Files.cs) and never here: she cannot use the Recycle Bin.
    internal sealed class FileItem
    {
        internal string Path = "";
        public string Name { get; internal set; }
        internal bool Folder;
        internal bool Drive;
        internal long Size = -1;
        internal DateTime Modified;
        internal string Where = "";   // Search results only: the folder it was found in.
        internal string Kind = "";    // folder, drive, image, pdf, video, audio, sheet, word, slides, archive, program, text, "" (other).

        // Bound by the list.
        public string Glyph { get { return FileList.Glyph(Kind); } }
        public string SizeText { get { return Size < 0 ? "" : FileList.SizeText(Size); } }
        public string DateText { get { return Modified == DateTime.MinValue ? "" : FileList.DateText(Modified); } }
        public string KindText { get { return FileList.KindText(Kind, Path); } }
        public string WhereText { get { return Where; } }
    }

    internal static class FileList
    {
        internal const int Most = 10000;
        internal const string ByName = "name", ByDate = "date", BySize = "size", ByKind = "kind";
        private static readonly string[] Archives = { ".zip", ".7z", ".rar", ".tar", ".gz", ".cab" };
        private static readonly string[] Texts = { ".txt", ".md", ".csv", ".log", ".json", ".xml", ".ini", ".yml", ".yaml", ".cs", ".py", ".css", ".sql", ".srt", ".tsv" };

        internal static string KindOf(string path, bool folder)
        {
            if (folder) return "folder";
            foreach (string kind in new[] { "image", "pdf", "video", "audio", "sheet", "word", "slides" })
                if (FileSearch.KindFits(path, kind, null)) return kind;
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (Array.IndexOf(Archives, ext) >= 0) return "archive";
            if (FileSafety.Runs(path)) return "program";
            return Array.IndexOf(Texts, ext) >= 0 ? "text" : "";
        }

        internal static bool Readable(string path)
        {
            return Array.IndexOf(Texts, System.IO.Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        internal static FileItem Item(FileSystemInfo info)
        {
            var file = info as FileInfo;
            return new FileItem { Path = info.FullName, Name = info.Name, Folder = file == null, Size = file == null ? -1 : file.Length,
                                  Modified = info.LastWriteTime, Kind = KindOf(info.FullName, file == null) };
        }

        // The visible content of a folder. cut: there were more than Most entries. Throws when it cannot be read.
        internal static List<FileItem> Read(string folder, out bool cut)
        {
            var list = new List<FileItem>();
            cut = false;
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (!Visible(info)) continue;
                if (list.Count >= Most) { cut = true; break; }
                try { list.Add(Item(info)); }
                catch (IOException) { } // Gone in the meantime.
            }
            return list;
        }

        internal static bool Visible(FileSystemInfo info)
        {
            return (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !info.Name.StartsWith(".", StringComparison.Ordinal) &&
                   !info.Name.StartsWith("~$", StringComparison.Ordinal);
        }

        // The start page: the usual folders and the drives that are ready.
        internal static List<FileItem> Home()
        {
            var list = new List<FileItem>();
            foreach (string key in new[] { "desktop", "documents", "downloads", "pictures", "music", "videos", "onedrive" })
            {
                string path = Folders.PathOf(key);
                if (!String.IsNullOrEmpty(path) && Directory.Exists(path)) list.Add(new FileItem { Path = path, Name = Folders.Label(key), Folder = true, Kind = "folder" });
            }
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable && drive.DriveType != DriveType.CDRom) continue;
                try
                {
                    if (!drive.IsReady) continue;
                    string label = drive.VolumeLabel;
                    list.Add(new FileItem { Path = drive.RootDirectory.FullName, Folder = true, Drive = true, Kind = "drive",
                        Name = (label.Length > 0 ? label : Lang.T("Disco", "Disk")) + " (" + drive.Name.TrimEnd('\\') + ")",
                        Where = Lang.T(SizeText(drive.AvailableFreeSpace) + " liberi", SizeText(drive.AvailableFreeSpace) + " free") });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return list;
        }

        // Folders first, whatever the order; equal values fall back to the name.
        internal static void Sort(List<FileItem> items, string by, bool down)
        {
            items.Sort(delegate(FileItem a, FileItem b) {
                if (a.Folder != b.Folder) return a.Folder ? -1 : 1;
                int order = 0;
                if (by == ByDate) order = a.Modified.CompareTo(b.Modified);
                else if (by == BySize) order = a.Size.CompareTo(b.Size);
                else if (by == ByKind) order = String.Compare(a.KindText, b.KindText, StringComparison.CurrentCultureIgnoreCase);
                if (order == 0) { order = Natural(a.Name, b.Name); return by == ByName && down ? -order : order; }
                return down ? -order : order;
            });
        }

        // "foto 2" before "foto 10".
        internal static int Natural(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (Digit(a[i]) && Digit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && Digit(a[i])) i++;
                    while (j < b.Length && Digit(b[j])) j++;
                    string x = a.Substring(si, i - si).TrimStart('0'), y = b.Substring(sj, j - sj).TrimStart('0');
                    if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
                    int number = String.CompareOrdinal(x, y);
                    if (number != 0) return number;
                    continue;
                }
                int ti = i, tj = j;
                while (i < a.Length && !Digit(a[i])) i++;
                while (j < b.Length && !Digit(b[j])) j++;
                int text = String.Compare(a.Substring(ti, i - ti), b.Substring(tj, j - tj), StringComparison.CurrentCultureIgnoreCase);
                if (text != 0) return text;
            }
            int rest = (a.Length - i).CompareTo(b.Length - j);
            return rest != 0 ? rest : String.CompareOrdinal(a, b);
        }

        private static bool Digit(char c) { return c >= '0' && c <= '9'; }

        internal static string SizeText(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            string[] units = { "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = -1;
            do { value /= 1024; unit++; } while (value >= 1023.95 && unit < units.Length - 1);
            return value.ToString(value < 10 ? "0.#" : "0", CultureInfo.GetCultureInfo(Lang.English ? "en-US" : "it-IT")) + " " + units[unit];
        }

        internal static string DateText(DateTime time)
        {
            string hour = time.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (time.Date == DateTime.Today) return Lang.T("Oggi ", "Today ") + hour;
            if (time.Date == DateTime.Today.AddDays(-1)) return Lang.T("Ieri ", "Yesterday ") + hour;
            return time.ToString("dd/MM/yyyy ", CultureInfo.InvariantCulture) + hour;
        }

        internal static string KindText(string kind, string path)
        {
            switch (kind)
            {
                case "folder": return Lang.T("Cartella", "Folder");
                case "drive": return Lang.T("Disco", "Disk");
                case "image": return Lang.T("Immagine", "Image");
                case "pdf": return "PDF";
                case "video": return "Video";
                case "audio": return "Audio";
                case "sheet": return Lang.T("Foglio", "Spreadsheet");
                case "word": return Lang.T("Documento", "Document");
                case "slides": return Lang.T("Presentazione", "Presentation");
                case "archive": return Lang.T("Archivio", "Archive");
                case "program": return Lang.T("Programma", "Program");
                case "text": return Lang.T("Testo", "Text");
                default:
                    string ext = System.IO.Path.GetExtension(path ?? "").TrimStart('.').ToUpperInvariant();
                    return ext.Length == 0 ? "File" : "File " + ext;
            }
        }

        // "i video", "le immagini"; "" for the files of no special kind.
        internal static string Many(string kind)
        {
            switch (kind)
            {
                case "folder": return Lang.T("le cartelle", "folders");
                case "image": return Lang.T("le immagini", "pictures");
                case "pdf": return Lang.T("i PDF", "PDFs");
                case "video": return Lang.T("i video", "videos");
                case "audio": return Lang.T("i file audio", "audio files");
                case "sheet": return Lang.T("i fogli di calcolo", "spreadsheets");
                case "word": return Lang.T("i documenti", "documents");
                case "slides": return Lang.T("le presentazioni", "presentations");
                case "archive": return Lang.T("gli archivi", "archives");
                case "program": return Lang.T("i programmi", "programs");
                case "text": return Lang.T("i file di testo", "text files");
                default: return Lang.T("gli altri file", "other files");
            }
        }

        // Segoe MDL2 Assets, part of Windows 10 and 11: no icon files to load.
        internal static string Glyph(string kind)
        {
            switch (kind)
            {
                case "folder": return "\uE8D5";
                case "drive": return "\uEDA2";
                case "image": return "\uEB9F";
                case "pdf": return "\uEA90";
                case "video": return "\uE8B2";
                case "audio": return "\uE8D6";
                case "sheet": return "\uE80A";
                case "slides": return "\uE7F4";
                case "archive": return "\uE7B8";
                case "program": return "\uECAA";
                default: return "\uE8A5";
            }
        }
    }

    // "Quanto occupano i video?": the answer, not a list to read.
    internal sealed class FolderWeight
    {
        // OneDrive files that are only online: they take no room here, and reading them would download them.
        internal const FileAttributes OnlineOnly = FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000;
        internal long Bytes, LargestBytes;
        internal int Files;
        internal bool Partial;      // Out of time, or a folder could not be read: at least this much.
        internal string Largest = "";
        internal readonly Dictionary<string, long> Kinds = new Dictionary<string, long>();

        // kind "" counts every file. Linked folders are left out, so nothing is counted twice.
        internal static FolderWeight Of(IEnumerable<string> roots, string kind, TimeSpan most, System.Threading.CancellationToken token)
        {
            var sum = new FolderWeight();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var pending = new Stack<string>(roots);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0)
            {
                string folder = pending.Pop();
                if (!visited.Add(folder.TrimEnd('\\', '/'))) continue;
                try
                {
                    foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        if (clock.Elapsed > most) { sum.Partial = true; return sum; }
                        var file = info as FileInfo;
                        if (file == null)
                        {
                            if ((info.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(info.FullName);
                            continue;
                        }
                        if ((file.Attributes & OnlineOnly) != 0) continue;
                        string actual = FileList.KindOf(file.Name, false);
                        if (kind.Length > 0 && actual != kind) continue;
                        long size = file.Length, before;
                        sum.Files++;
                        sum.Bytes += size;
                        sum.Kinds.TryGetValue(actual, out before);
                        sum.Kinds[actual] = before + size;
                        if (size > sum.LargestBytes) { sum.LargestBytes = size; sum.Largest = file.Name; }
                    }
                }
                catch (IOException) { sum.Partial = true; }
                catch (UnauthorizedAccessException) { sum.Partial = true; }
            }
            return sum;
        }
    }

    // Back and forward. "" is the start page.
    internal sealed class FolderTrail
    {
        private readonly List<string> places = new List<string>();
        private int at = -1;

        internal string Here { get { return at < 0 ? "" : places[at]; } }
        internal bool CanBack { get { return at > 0; } }
        internal bool CanForward { get { return at < places.Count - 1; } }
        internal string Before { get { return CanBack ? places[at - 1] : ""; } }
        internal string After { get { return CanForward ? places[at + 1] : ""; } }
        internal void Back() { if (CanBack) at--; }
        internal void Forward() { if (CanForward) at++; }

        internal void Go(string place)
        {
            if (at >= 0 && String.Equals(places[at], place, StringComparison.OrdinalIgnoreCase)) return;
            places.RemoveRange(at + 1, places.Count - at - 1);
            places.Add(place);
            if (places.Count > 100) places.RemoveAt(0);
            at = places.Count - 1;
        }

        // The folder above; the start page above a drive.
        internal static string Up(string place)
        {
            return String.IsNullOrEmpty(place) ? "" : Path.GetDirectoryName(place.Length > 3 ? place.TrimEnd('\\', '/') : place) ?? "";
        }
    }

    // Changes made by hand in the window. They never overwrite; "delete" means the Recycle Bin.
    internal static class HandOps
    {
        // The name as typed, or null with a sentence. Unlike FileSafety.NewName nothing is shortened or fixed in silence.
        internal static string Name(string typed, out string error)
        {
            error = null;
            string name = (typed ?? "").Trim();
            if (name.Length == 0) error = Lang.T("Scrivi un nome.", "Type a name.");
            else if (name.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                error = Lang.T("Un nome non può contenere  < > : \" / \\ | ? *", "A name can’t contain  < > : \" / \\ | ? *");
            else if (name.EndsWith(".", StringComparison.Ordinal)) error = Lang.T("Un nome non può finire con un punto.", "A name can’t end with a dot.");
            else if (name.Length > 200) error = Lang.T("Il nome è troppo lungo.", "The name is too long.");
            else if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^(?:con|prn|aux|nul|com\d|lpt\d)(?:\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                error = Lang.T("Windows non permette questo nome.", "Windows doesn’t allow that name.");
            return error == null ? name : null;
        }

        // The new path, or null with a sentence. A name already in use is an error here, not " (2)".
        internal static string Rename(string path, string typed, out string error)
        {
            string name = Name(typed, out error);
            if (name == null) return null;
            string folder = Path.GetDirectoryName(path), target = Path.Combine(folder, name);
            if (target == path) return path;
            bool directory = Directory.Exists(path), sameLetters = String.Equals(target, path, StringComparison.OrdinalIgnoreCase);
            if (!sameLetters && (File.Exists(target) || Directory.Exists(target)))
            { error = Lang.T("C’è già un elemento con questo nome.", "Something with that name is already here."); return null; }
            try
            {
                if (!directory) File.Move(path, target);
                else if (!sameLetters) Directory.Move(path, target);
                else
                {
                    // Directory.Move refuses a change of capital letters only.
                    string step = path + "~" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    Directory.Move(path, step);
                    try { Directory.Move(step, target); }
                    catch (Exception) { Directory.Move(step, path); throw; }
                }
                return target;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            error = Failed();
            return null;
        }

        private static string Failed()
        {
            return Lang.T("Non ci sono riuscita: forse il file è aperto o la cartella è protetta.", "It didn’t work: maybe the file is open or the folder is protected.");
        }

        internal sealed class Outcome
        {
            internal int Done;                    // Of the items asked for.
            internal int Skipped;                 // Files or linked folders left out of a copied folder.
            internal string Error;                // The first problem.
            internal readonly List<KeyValuePair<string, string>> Moves = new List<KeyValuePair<string, string>>(); // from, to
        }

        // Copies or moves into a folder, off the window's thread. stop is asked between files.
        internal static Outcome Put(IList<string> sources, string folder, bool move, Func<bool> stop, Action<string> progress)
        {
            var result = new Outcome();
            foreach (string source in sources)
            {
                if (stop()) { result.Error = result.Error ?? Lang.T("Interrotto.", "Stopped."); break; }
                bool directory = Directory.Exists(source);
                string error = null, target = null;
                if (!directory && !File.Exists(source)) error = Lang.T("Quel file non c’è più.", "That file is gone.");
                else if (move && String.Equals((Path.GetDirectoryName(source) ?? "").TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue; // Already here.
                else
                {
                    progress(Path.GetFileName(source));
                    if (move && directory && !SameDrive(source, folder))
                        error = Lang.T("Una cartella non si sposta su un altro disco: copiala e poi cestina l’originale.", "A folder can’t be moved to another disk: copy it, then put the original in the Recycle Bin.");
                    else if (move) target = FileOps.Move(source, folder, null, out error);
                    else if (!directory) target = FileOps.Copy(source, folder, out error);
                    else target = CopyFolder(source, folder, stop, progress, result, out error);
                }
                if (error != null) result.Error = result.Error ?? error;
                if (target == null) continue;
                if (error == null) result.Done++;
                if (move) result.Moves.Add(new KeyValuePair<string, string>(source, target));
            }
            return result;
        }

        private static bool SameDrive(string a, string b)
        {
            return String.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);
        }

        private static string CopyFolder(string source, string folder, Func<bool> stop, Action<string> progress, Outcome result, out string error)
        {
            if (FileSafety.Relative(folder, source) != null)
            { error = Lang.T("Non posso copiare una cartella dentro se stessa.", "I can’t copy a folder into itself."); return null; }
            string name = Path.GetFileName(source.TrimEnd('\\', '/'));
            if (name.Length == 0) { error = Lang.T("Un disco intero non si copia da qui.", "A whole disk can’t be copied from here."); return null; }
            string top = null;
            int before = result.Skipped;
            error = null;
            for (int n = 1; n <= 999 && top == null; n++)
            {
                // Not DownloadRules.Numbered: a folder "v1.2" has no extension.
                string free = Path.Combine(folder, n == 1 ? name : name + " (" + n + ")");
                if (!File.Exists(free) && !Directory.Exists(free)) top = free;
            }
            if (top == null) { error = Failed(); return null; }
            var pending = new Queue<KeyValuePair<string, string>>();
            pending.Enqueue(new KeyValuePair<string, string>(source, top));
            while (pending.Count > 0)
            {
                var next = pending.Dequeue();
                try
                {
                    Directory.CreateDirectory(next.Value);
                    foreach (var info in new DirectoryInfo(next.Key).EnumerateFileSystemInfos())
                    {
                        if (stop()) { error = Lang.T("Interrotto: la copia è incompleta.", "Stopped: the copy is incomplete."); return top; }
                        string target = Path.Combine(next.Value, info.Name);
                        if (info is DirectoryInfo)
                        {
                            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) result.Skipped++; // A link could lead back here.
                            else pending.Enqueue(new KeyValuePair<string, string>(info.FullName, target));
                            continue;
                        }
                        progress(info.Name);
                        try { ((FileInfo)info).CopyTo(target, false); }
                        catch (IOException) { result.Skipped++; }
                        catch (UnauthorizedAccessException) { result.Skipped++; }
                    }
                }
                catch (IOException) { result.Skipped++; }
                catch (UnauthorizedAccessException) { result.Skipped++; }
            }
            if (!Directory.Exists(top)) { error = Failed(); return null; }
            int missing = result.Skipped - before;
            if (missing > 0) error = Lang.T("La copia è incompleta: " + missing + (missing == 1 ? " elemento non si legge." : " elementi non si leggono."),
                                            "The copy is incomplete: " + missing + (missing == 1 ? " item can’t be read." : " items can’t be read."));
            return top;
        }

        // --- Recycle Bin (by hand only) -------------------------------------------------------------

        private const uint Delete = 3;
        private const ushort AllowUndo = 0x40, NoConfirmation = 0x10, WarnIfPermanent = 0x4000, NoProgress = 0x4;

        // hwnd owns the only question Windows may ask: when an item is too large for the bin or its disk
        // has none, it says so and the person can refuse. True when everything went to the bin.
        internal static bool Recycle(IList<string> paths, IntPtr hwnd)
        {
            var from = new StringBuilder();
            foreach (string path in paths) from.Append(Path.GetFullPath(path)).Append('\0');
            from.Append('\0');
            ushort flags = AllowUndo | NoConfirmation | WarnIfPermanent | NoProgress;
            if (IntPtr.Size == 8)
            {
                var operation = new Operation64 { Window = hwnd, Function = Delete, From = from.ToString(), Flags = flags };
                return SHFileOperation64(ref operation) == 0 && !operation.Aborted;
            }
            var small = new Operation32 { Window = hwnd, Function = Delete, From = from.ToString(), Flags = flags };
            return SHFileOperation32(ref small) == 0 && !small.Aborted;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Operation64
        {
            internal IntPtr Window; internal uint Function; internal string From, To; internal ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] internal bool Aborted;
            internal IntPtr Mappings; internal string Title;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)] // shellapi.h packs it on x86 only.
        private struct Operation32
        {
            internal IntPtr Window; internal uint Function; internal string From, To; internal ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] internal bool Aborted;
            internal IntPtr Mappings; internal string Title;
        }

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation64(ref Operation64 operation);
        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation32(ref Operation32 operation);
    }
}
