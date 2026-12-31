using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Explorer
{
    // 1.12: Lucy's file manager. The phrases already in FileWords (Files.cs) stay hers when it is closed;
    // when it is in front they act on the folder shown. She has no action that deletes.
    internal sealed class ExplorerProgram : MiniProgram
    {
        internal const string Show = "show_folder", Back = "go_back", Up = "go_up", List = "list_files", Search = "search_files", Sort = "sort_files", Select = "select_files",
            Open = "open_item", NewFolder = "new_folder", Rename = "rename_item", Copy = "copy_items", Move = "move_items", Measure = "measure_space";

        internal override string Id { get { return "explorer"; } }
        internal override string Name { get { return Lang.T("File", "Files"); } }
        internal override string[] Words { get { return new[] { "i miei file", "file manager", "gestore file", "gestore dei file", "my files" }; } }
        internal override string About { get { return "folders and files on this PC"; } }
        internal override string[] Examples
        {
            get
            {
                return Lang.English ? new[] { "open my files", "what’s in Downloads", "move invoice.pdf to Documents" }
                                    : new[] { "apri i miei file", "cosa c’è in Download", "sposta preventivo.pdf in Documenti" };
            }
        }
        internal override MiniAction[] Actions { get { return All; } }

        private static MiniParam P(string name, string about, bool required = false, string kind = MiniKind.Text, string[] choices = null)
        {
            return new MiniParam { Name = name, About = about, Required = required, Kind = kind, Choices = choices };
        }

        internal static readonly string[] Kinds = { "all", "image", "pdf", "video", "audio", "sheet", "word", "slides", "archive", "program", "text", "folder" };
        private static MiniParam OfKind(string about) { return P("kind", about, false, MiniKind.Text, Kinds); }

        private const string Which = "file name as shown; leave out for the selected files";
        private static readonly MiniAction[] All = {
            new MiniAction { Id = Show, It = "Mostra una cartella", En = "Show what is inside a folder", Risk = MiniRisk.Read, Opens = true,
                Params = new[] { P("folder", "folder name or path, like Documents; leave out for the start page"), P("of", "a file: shows the folder that contains it") } },
            new MiniAction { Id = Back, It = "Torna alla cartella di prima", En = "Go back to the previous folder", Risk = MiniRisk.Read },
            new MiniAction { Id = Up, It = "Vai alla cartella superiore", En = "Go up to the parent folder", Risk = MiniRisk.Read },
            new MiniAction { Id = List, It = "Dimmi che cosa c’è qui", En = "Tell which files are in this folder", Risk = MiniRisk.Read },
            new MiniAction { Id = Search, It = "Cerca file per nome", En = "Search files by name", Risk = MiniRisk.Read,
                Params = new[] { P("words", "words in the file name", true) } },
            new MiniAction { Id = Sort, It = "Ordina i file", En = "Sort the files by name, date, size or type", Risk = MiniRisk.Read,
                Params = new[] { P("by", "what to sort by", true, MiniKind.Text, new[] { FileList.ByName, FileList.ByDate, FileList.BySize, FileList.ByKind }), P("descending", "newest or largest first", false, MiniKind.Flag) } },
            new MiniAction { Id = Select, It = "Seleziona file", En = "Select a file, all files or none", Risk = MiniRisk.Read,
                Params = new[] { P("name", "file name as shown, or none"), OfKind("every file of this kind") } },
            new MiniAction { Id = Open, It = "Apri un file o una cartella", En = "Open one of the files shown", Risk = MiniRisk.Read, Params = new[] { P("name", Which) } },
            new MiniAction { Id = NewFolder, It = "Crea una cartella", En = "Create a new folder", Risk = MiniRisk.Outside,
                Params = new[] { P("name", "name of the new folder", true), P("place", "where; leave out for the folder shown") } },
            new MiniAction { Id = Rename, It = "Rinomina un file o una cartella", En = "Rename a file or folder", Risk = MiniRisk.Outside,
                Params = new[] { P("new_name", "the new name", true), P("name", Which) } },
            new MiniAction { Id = Copy, It = "Copia file in una cartella", En = "Copy files to another folder", Risk = MiniRisk.Outside,
                Params = new[] { P("to", "destination folder", true), P("name", Which), OfKind("every file of this kind, instead of name") } },
            new MiniAction { Id = Move, It = "Sposta file in una cartella", En = "Move files to another folder", Risk = MiniRisk.Outside,
                Params = new[] { P("to", "destination folder", true), P("name", Which), OfKind("every file of this kind, instead of name") } },
            new MiniAction { Id = Measure, It = "Quanto spazio occupano i file", En = "Tell how much disk space files or a folder take up", Risk = MiniRisk.Read, Opens = true,
                Params = new[] { OfKind("only files of this kind"), P("folder", "folder name or path; leave out for the folder shown") } },
            new MiniAction { Id = MiniApps.Undo, It = "Annulla l’ultimo spostamento o cambio di nome", En = "Undo the last move or rename", Risk = MiniRisk.Outside }
        };

        // The file selected in the window, for the other programs.
        internal override IList<MiniShared> Share(Map saved)
        {
            string file = MiniJson.Str(saved, "file") ?? "";
            return file.Length == 0 ? new MiniShared[0] : new[] { new MiniShared { Part = "selected", Kind = MiniKind.File, Name = Path.GetFileName(file), Value = file } };
        }

        internal override MiniView Create(IMiniHost host) { return new ExplorerView(host); }
        internal override MiniCommand Read(string text, bool open) { return ExplorerWords.Read(text, open); }
    }

    // The exact phrases. Names keep the form in which they were written.
    internal static class ExplorerWords
    {
        private const RegexOptions Raw = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string In = @"(?:dentro(?: a)?|nella|nelle|nello|nell'|negli|nei|nel|sulla|sul|in|to|into|inside)";
        private static readonly Regex Lead = new Regex(@"^\W*(?:(?:ehi|ciao|hey|ok|okay)\W+)?(?:lucy|luci|lusi)\b\W*", Raw);
        private static readonly Regex Polite = new Regex(@"^(?:per favore|please|puoi|potresti|can you|could you)\s+|\s+(?:per favore|please)$", Raw);
        private static readonly Regex Mine = new Regex(@"^(?:(?:apri|aprimi|mostrami|mostra|fammi vedere|sfoglia|esplora|open|show me|show|browse) )(?:(?:i|the|il|tutti i) )?(?:miei file|my files|file manager|gestore file|gestore dei file|gestione file)$");
        private static readonly Regex Inside = new Regex(@"^(?:cosa|che cosa|che file|quali file|what|what files|which files)(?: ?(?:c'è|c’è|ci sono|ho|are|is|'s|’s|do i have))\s+" + In + @"\s+(?<d>.+)$", Raw);
        private static readonly Regex Browse = new Regex(@"^(?:sfoglia|esplora|browse|explore)\s+(?<d>.+)$", Raw);
        private static readonly Regex Shows = new Regex(@"^(?:apri|aprimi|mostra|mostrami|fammi vedere|open|show me|show|go to)\s+(?<d>.+)$", Raw);
        private static readonly Regex Goto = new Regex(@"^(?:vai|torna|andiamo|spostati|go|go back)\s+" + In + @"\s+(?<d>.+)$", Raw);
        private static readonly Regex Enter = new Regex(@"^(?:entra)\s+" + In + @"\s+(?<d>.+)$", Raw);
        private static readonly Regex GoBack = new Regex(@"^(?:(?:torna|vai) )?indietro$|^(?:vai alla |torna alla )?cartella (?:precedente|di prima)$|^(?:go )?back$|^previous folder$");
        private static readonly Regex GoUp = new Regex(@"^(?:vai alla |torna alla |apri la )?cartella (?:superiore|sopra)$|^(?:sali|torna su|vai su|sali di (?:un livello|una cartella))$|^(?:go up|up one (?:level|folder)|go up one (?:level|folder)|(?:go to the )?parent folder)$");
        private static readonly Regex Here = new Regex(@"^(?:(?:che cosa|cosa|che file|quali file|quanti file|what|what files|which files|how many files)(?: (?:c e|ci sono|vedi|is|are|s|are there|do you see))?(?: (?:qui|qua|in questa cartella|here|in this folder|in here))|(?:elenca|leggi|list|read)(?: (?:i|the))? (?:file|files)(?: (?:qui|qua|in questa cartella|here|in this folder))?)$");
        private static readonly Regex SortBy = new Regex(@"^(?:ordina|ordinali|metti in ordine|sort|sort them|order)(?: (?:i file|i documenti|le cartelle|the files|files|tutto))?(?: (?:per|by|dal|dai|dalla|from the|from))?(?: (?:la|il|the))? (?<k>nome|name|data|date|dimensione|grandezza|size|tipo|type|kind|piu recente|piu recenti|newest|piu vecchio|piu vecchi|oldest|piu grande|piu grandi|largest|biggest|piu piccolo|piu piccoli|smallest)(?: (?<o>crescente|decrescente|ascending|descending))?$");
        private static readonly Regex FindHere = new Regex(@"^(?:cerca|cercami|trova|trovami|search for|search|find|look for)\s+(?<w>.+?)\s+(?:qui|qua|qui dentro|in questa cartella|tra i (?:miei )?file|tra questi file|here|in here|in this folder|in my files)$", Raw);
        private static readonly Regex Choose = new Regex(@"^(?:seleziona|scegli|select)\s+(?<n>.+)$", Raw);
        private static readonly Regex None = new Regex(@"^(?:deseleziona(?: tutto| tutti)?|togli la selezione|deselect(?: all)?|clear (?:the )?selection)$");
        private static readonly Regex Everything = new Regex(@"^(?:tutto|tutti|tutti i file|tutte le cartelle|everything|all|all files|all the files)$");
        private static readonly Regex OpenFile = new Regex(@"^(?:apri|aprimi|open)\s+(?<n>[^\\/:*?""<>|]+\.[A-Za-z0-9]{1,5})$", Raw);
        private static readonly Regex Transfer = new Regex(@"^(?:(?<c>copia|duplica|copy)|sposta|muovi|metti|move|put)(?<it>lo|la|li|le)?\s+(?:(?<n>.*?)\s+)?(?:dentro|nella|nelle|nello|negli|nei|nel|in|to|into)\s+(?<d>.+)$", Raw);
        private static readonly Regex NewName = new Regex(@"^(?:rinomina(?<it>lo|la)?|rename)\s+(?:(?<n>.+?)\s+)?(?:in|to|as|come)\s+(?<d>.+)$", Raw);
        private static readonly Regex TransferKind = new Regex(@"^(?:(?<c>copia|duplica|copy)|sposta|muovi|metti|move|put)\s+(?:(?<all>tutti|tutte|all)(?:\s+(?:i|gli|le|the|my))?|i|gli|le)\s+(?<k>.+?)\s+(?:dentro|nella|nelle|nello|negli|nei|nel|sulla|sul|su|in|to|into|on)\s+(?<d>.+)$", Raw);
        private static readonly Regex AllOfKind = new Regex(@"^(?:tutti|tutte|all)(?: (?:i|gli|le|the))? (?<k>.+)$|^(?:i|gli|le) (?<k>.+)$");
        private static readonly Regex Weight = new Regex(@"^quanto (?:spazio )?(?:occupano|occupa|pesano|pesa)(?: in tutto)? (?<x>.+)$|^how much (?:disk )?space (?:do|does|is|are) (?<x>.+?) (?:take up|take|takes|use|using|taking up)(?: (?<w>(?:in|on) .+))?$|^how big is (?<x>.+)$");
        private static readonly Regex Marked = new Regex(@"^(?:questo|questa|questi|queste|quelli|quelle|it|this|that|these|those|them|(?:questi|i|gli|the|these|this|questo|il)\s+(?:file|files|elementi|items)(?:\s+(?:selezionati|selezionato))?|la selezione|the selection|(?:the\s+)?selected (?:file|files|items))$", Raw);
        private static readonly Regex HasExtension = new Regex(@"\.[A-Za-z0-9]{1,5}$");
        private static readonly Regex Ordinal = new Regex(@"\b(?:primo|prima|first)\b");
        // Words of other programs and of Windows, never of a file: "sposta la finestra in alto", "copia il testo in Word".
        private static readonly Regex NotFiles = new Regex(@"^(?:(?:il|la|lo|le|i|gli|the)\s+|l')?(?:finestra|window|testo|text|cursore|cursor|mouse|riga|righe|row|rows|colonna|colonne|column|columns|foglio|sheet|scheda|tab|cella|cell|link|indirizzo|volume)\b", Raw);

        internal static MiniCommand Read(string text, bool open)
        {
            string raw = Polite.Replace(Lead.Replace((text ?? "").Trim(), ""), "").Trim().TrimEnd('.', '!', '?', ' ');
            string s = Intent.Normalize(raw);
            if (s.Length == 0) return null;
            if (Mine.IsMatch(s)) return new MiniCommand(ExplorerProgram.Show);
            var weight = Weight.Match(s);
            if (weight.Success) return Weigh((weight.Groups["x"].Value + " " + weight.Groups["w"].Value).Trim(), open);
            var many = open ? TransferKind.Match(raw) : Match.Empty;
            if (many.Success)
            {
                string kind = KindOf(many.Groups["k"].Value, many.Groups["all"].Success);
                if (kind != null) return new MiniCommand(many.Groups["c"].Success ? ExplorerProgram.Copy : ExplorerProgram.Move, "kind", kind, "to", FileWords.Unquote(many.Groups["d"].Value));
            }
            var known = FileWords.Parse(text);
            if (known != null) return open ? FromFiles(known, s) : null;
            var match = Inside.Match(raw);
            if (!match.Success)
            {
                match = Browse.Match(raw);
                // "browse my photos" is for the viewer, "browse the photos folder" for this program.
                string leaf = match.Success ? Folders.KeyOf(match.Groups["d"].Value) : null;
                if ((leaf == "pictures" || leaf == "videos") && !Regex.IsMatch(raw, @"\b(?:cartella|folder)\b", Raw)) return null;
            }
            if (match.Success && FileWords.LooksLikeFolder(match.Groups["d"].Value)) return Folder(match.Groups["d"].Value);
            // "show me my downloads", "open the Downloads folder". Photos and videos have their own viewer.
            match = Shows.Match(raw);
            string shown = match.Success ? Folders.KeyOf(match.Groups["d"].Value) : null;
            if (shown == "downloads" || shown == "documents" || shown == "desktop") return Folder(match.Groups["d"].Value);
            if (!open) return null;

            match = Goto.Match(raw);
            if (match.Success && FileWords.LooksLikeFolder(match.Groups["d"].Value)) return Folder(match.Groups["d"].Value);
            match = Enter.Match(raw);
            if (match.Success) return Folder(match.Groups["d"].Value);
            if (GoBack.IsMatch(s)) return new MiniCommand(ExplorerProgram.Back);
            if (GoUp.IsMatch(s)) return new MiniCommand(ExplorerProgram.Up);
            if (Here.IsMatch(s)) return new MiniCommand(ExplorerProgram.List);
            match = SortBy.Match(s);
            if (match.Success) return Sorted(match.Groups["k"].Value, match.Groups["o"].Value);
            match = FindHere.Match(raw);
            if (match.Success) return new MiniCommand(ExplorerProgram.Search, "words", Bare(match.Groups["w"].Value));
            if (None.IsMatch(s)) return new MiniCommand(ExplorerProgram.Select, "name", "none");
            match = Choose.Match(raw);
            if (match.Success)
            {
                string name = match.Groups["n"].Value;
                if (Everything.IsMatch(Intent.Normalize(name))) return new MiniCommand(ExplorerProgram.Select, "kind", "all");
                var group = AllOfKind.Match(Intent.Normalize(name));
                string kind = group.Success ? KindOf(group.Groups["k"].Value, false) : null;
                if (kind != null) return new MiniCommand(ExplorerProgram.Select, "kind", kind);
                return NotFiles.IsMatch(name) ? null : new MiniCommand(ExplorerProgram.Select, "name", Bare(name));
            }
            match = OpenFile.Match(raw);
            if (match.Success) return new MiniCommand(ExplorerProgram.Open, "name", Bare(match.Groups["n"].Value));
            match = NewName.Match(raw);
            if (match.Success && !NotFiles.IsMatch(match.Groups["n"].Value))
                return Named(ExplorerProgram.Rename, "new_name", match.Groups["d"].Value, match.Groups["it"].Success ? "" : match.Groups["n"].Value);
            match = Transfer.Match(raw);
            if (match.Success)
            {
                // A destination that is only a word ("in Lavoro") counts when what is moved is surely a file.
                string name = match.Groups["n"].Value;
                if (match.Groups["it"].Success || Marked.IsMatch(name) || HasExtension.IsMatch(name))
                    return Named(match.Groups["c"].Success ? ExplorerProgram.Copy : ExplorerProgram.Move, "to", match.Groups["d"].Value, name);
            }
            return null;
        }

        // The kind a plural names; null when it is not one. all: "tutti i file" is every file.
        private static string KindOf(string words, bool all)
        {
            string s = Intent.Normalize(words);
            if (Regex.IsMatch(s, "^(?:archivi|zip|file zip|archives|zip files)$")) return "archive";
            if (Regex.IsMatch(s, "^(?:programmi|installer|programs|installers)$")) return "program";
            if (Regex.IsMatch(s, "^(?:file|files)$")) return all ? "all" : null;
            if (Regex.IsMatch(s, "^(?:file di testo|text files)$")) return "text";
            string kind = FileWords.KindOf(s);
            if (kind.Length == 0) kind = FileWords.KindOf(s.EndsWith("s", StringComparison.Ordinal) ? s.Substring(0, s.Length - 1) : s);
            return kind.Length == 0 ? null : kind;
        }

        // "i miei video", "le foto in download", "la cartella lavoro", "questa cartella".
        private static MiniCommand Weigh(string words, bool open)
        {
            string bare = Regex.Replace(words, @"^(?:(?:tutti|tutte|all|i|gli|le|la|il|lo|the|my|miei|mie|mia|mio) )+", "");
            if (Regex.IsMatch(bare, "^(?:qui|questa cartella|this folder|here|this)$")) return open ? new MiniCommand(ExplorerProgram.Measure) : null;
            string kind = KindOf(bare, true), left, place;
            if (kind == "folder") return null;
            if (kind != null) return new MiniCommand(ExplorerProgram.Measure, "kind", kind);
            if (FileWords.SplitDest(bare, out left, out place) && (kind = KindOf(left, true)) != null && kind != "folder") return new MiniCommand(ExplorerProgram.Measure, "kind", kind, "folder", place);
            return FileWords.LooksLikeFolder(bare) ? new MiniCommand(ExplorerProgram.Measure, "folder", bare) : null;
        }

        // "sposta preventivo.pdf in Documenti", "apri il secondo"… as FileWords reads them, on the folder shown.
        private static MiniCommand FromFiles(FileRequest request, string s)
        {
            // "#1" is "lo", "it": the selection. "il primo" is the first of the list.
            string name = request.Name == "#1" && !Ordinal.IsMatch(s) ? "" : request.Name;
            switch (request.Op)
            {
                case FileRequest.Find: return request.Name.Length == 0 || request.Recent ? null : new MiniCommand(ExplorerProgram.Search, "words", request.Name);
                case FileRequest.Open:
                    if (request.Kind == "folder" && !name.StartsWith("#", StringComparison.Ordinal) && name.Length > 0) return Folder(name);
                    return name.Length == 0 ? new MiniCommand(ExplorerProgram.Open) : new MiniCommand(ExplorerProgram.Open, "name", name);
                case FileRequest.OpenFolder: return new MiniCommand(ExplorerProgram.Show, "of", name);
                case FileRequest.Move: return Named(ExplorerProgram.Move, "to", request.Dest, name);
                case FileRequest.Copy: return Named(ExplorerProgram.Copy, "to", request.Dest, name);
                case FileRequest.Rename: return Named(ExplorerProgram.Rename, "new_name", request.Dest, name);
                case FileRequest.Mkdir: return request.Dest.Length == 0 ? new MiniCommand(ExplorerProgram.NewFolder, "name", request.Name)
                                                                        : new MiniCommand(ExplorerProgram.NewFolder, "name", request.Name, "place", request.Dest);
                case FileRequest.Undo: return new MiniCommand(MiniApps.Undo);
                default: return null; // Deleting (she refuses) and the terminal are not of this program.
            }
        }

        private static MiniCommand Named(string action, string key, string value, string name)
        {
            value = FileWords.Unquote(value);
            return name.Length == 0 || Marked.IsMatch(name.Trim()) ? new MiniCommand(action, key, value) : new MiniCommand(action, key, value, "name", Bare(name));
        }

        private static MiniCommand Folder(string words) { return new MiniCommand(ExplorerProgram.Show, "folder", FileWords.Unquote(words)); }

        private static string Bare(string words)
        {
            string kind, name = FileWords.Subject(words, out kind);
            return name.Length == 0 ? words.Trim() : name;
        }

        private static MiniCommand Sorted(string key, string order)
        {
            string by = key == "nome" || key == "name" ? FileList.ByName : key == "tipo" || key == "type" || key == "kind" ? FileList.ByKind :
                        Regex.IsMatch(key, "data|date|recent|newest|vecchi|oldest") ? FileList.ByDate : FileList.BySize;
            bool down = by == FileList.ByDate || by == FileList.BySize;
            if (Regex.IsMatch(key, "vecchi|oldest|piccol|smallest")) down = false;
            if (order == "crescente" || order == "ascending") down = false;
            if (order == "decrescente" || order == "descending") down = true;
            return new MiniCommand(ExplorerProgram.Sort, "by", by, "descending", down);
        }
    }

    // What Lucy may do in the window. Every path she touches passes FileSafety.Allowed.
    internal sealed class ExplorerView : MiniView
    {
        private readonly IMiniHost host;
        private readonly ExplorerPanel panel = new ExplorerPanel();
        private readonly List<TaskCompletionSource<string>> waiting = new List<TaskCompletionSource<string>>();
        private string restoring, restoringFile; // The saved folder and file while they are being read.
        private bool closed;

        internal ExplorerView(IMiniHost host)
        {
            this.host = host;
            panel.OpenHere = host.OpenFile;
            panel.TitleChanged += delegate { restoring = null; OnChanged(); };
            panel.Picked += delegate { if (!closed && restoring == null) { restoringFile = null; OnChanged(); } };
        }

        internal override FrameworkElement Body { get { return panel; } }
        internal override string Title { get { return panel.Caption; } }
        internal ExplorerPanel Panel { get { return panel; } }

        public override void Dispose()
        {
            closed = true;
            panel.Release();
            foreach (var task in waiting.ToArray()) task.TrySetResult(Lang.T("Ho chiuso la finestra dei file.", "I closed the files window."));
        }

        internal override Map Save() { return MiniJson.Map("folder", restoring ?? panel.Here, "sort", panel.SortedBy, "descending", panel.Descending, "file", restoringFile ?? Marked()); }

        // The one selected file, when Lucy may use it.
        private string Marked()
        {
            var chosen = panel.Chosen();
            return chosen.Count == 1 && panel.Items.Any(i => !i.Folder && i.Path == chosen[0]) && Permitted(chosen[0]) != null ? chosen[0] : "";
        }

        internal override void Load(Map saved)
        {
            string folder = MiniJson.Str(saved, "folder") ?? "";
            object down;
            string file = MiniJson.Str(saved, "file") ?? "";
            restoring = folder;
            restoringFile = file;
            panel.Restore(folder, MiniJson.Str(saved, "sort") ?? "", saved.TryGetValue("descending", out down) && down is bool && (bool)down, file);
        }

        // --- state ----------------------------------------------------------------------------------

        internal override string State()
        {
            var text = new StringBuilder();
            text.Append("Folder shown: ").Append(panel.Here.Length == 0 ? "start page (this PC)" : Folders.Describe(panel.Here));
            if (panel.Searched.Length > 0) text.Append(", search results for \"").Append(Short(panel.Searched)).Append('"');
            text.Append(". ").Append(Amount(panel.Items)).Append('.');
            // Names of private folders the person opened by hand are not for the models.
            if (panel.Here.Length > 0 && Permitted(panel.Here) == null) return text.ToString();
            var chosen = panel.Chosen();
            if (chosen.Count > 0) text.Append("\nSelected: ").Append(String.Join("; ", chosen.Take(5).Select(p => Short(Path.GetFileName(p))))).Append(chosen.Count > 5 ? "; …" : "");
            text.Append("\nItems:");
            foreach (var item in panel.Items)
            {
                string line = "\n" + (item.Folder ? "[folder] " : "") + Short(item.Name);
                if (text.Length + line.Length > 1190) { text.Append("\n…"); break; }
                text.Append(line);
            }
            return text.ToString();
        }

        private static string Short(string name) { return name.Length > 90 ? name.Substring(0, 90) + "…" : name; }

        private static string Amount(IList<FileItem> items)
        {
            int folders = items.Count(i => i.Folder), files = items.Count - folders;
            string a = folders + Lang.T(folders == 1 ? " cartella" : " cartelle", folders == 1 ? " folder" : " folders"), b = files + " file" + (Lang.English && files != 1 ? "s" : "");
            return folders == 0 ? b : files == 0 ? a : a + Lang.T(" e ", " and ") + b;
        }

        // --- actions --------------------------------------------------------------------------------

        internal override async Task<MiniResult> Run(string action, Map args, CancellationToken token)
        {
            string name = MiniJson.Str(args, "name") ?? "", error;
            switch (action)
            {
                case ExplorerProgram.Show: return await Folder(args, token);
                case ExplorerProgram.Back:
                    error = await Until(panel.GoBack, token);
                    return error == null ? Arrived() : MiniResult.No(error);
                case ExplorerProgram.Up:
                    error = panel.Here.Length > 0 && FolderTrail.Up(panel.Here).Length > 0 ? Refused(FolderTrail.Up(panel.Here)) : null;
                    if (error == null) error = await Until(panel.GoUp, token);
                    return error == null ? Arrived() : MiniResult.No(error);
                case ExplorerProgram.List: return Listed();
                case ExplorerProgram.Search: return await Find(MiniJson.Str(args, "words") ?? "", token);
                case ExplorerProgram.Sort:
                {
                    object down;
                    if (panel.Here.Length == 0 || panel.Searched.Length > 0) return MiniResult.No(Lang.T("Prima apri una cartella: qui non c’è un ordine da cambiare.", "Open a folder first: there’s no order to change here."));
                    panel.Sort(MiniJson.Str(args, "by"), args.TryGetValue("descending", out down) && down is bool && (bool)down);
                    OnChanged();
                    return MiniResult.Done(Lang.T("Fatto, ho riordinato i file.", "Done, I sorted the files."));
                }
                case ExplorerProgram.Select:
                {
                    string group = MiniJson.Str(args, "kind") ?? (name == "all" ? "all" : "");
                    if (group.Length > 0)
                    {
                        // "Select everything" takes the folders too; "all the PDFs" only those.
                        var fits = group == "all" ? panel.Items.ToList() : panel.Items.Where(i => i.Kind == group).ToList();
                        if (fits.Count == 0) return MiniResult.No(None(group));
                        panel.Select(fits.Select(i => i.Path).ToArray());
                        return MiniResult.Done(Lang.T("Ho selezionato ", "I selected ") + Amount(fits) + ".");
                    }
                    if (name.Length == 0) return MiniResult.No(Nothing());
                    if (name == "none") { panel.Select(); return MiniResult.Done(Lang.T("Ho tolto la selezione.", "I cleared the selection.")); }
                    var item = Pick(name, out error);
                    return item == null ? MiniResult.No(error) : MiniResult.Done(Lang.T("Ho selezionato ", "I selected ") + Quoted(item.Name) + ".");
                }
                case ExplorerProgram.Open: return await Open(name, token);
                case ExplorerProgram.NewFolder: return await Create(name, MiniJson.Str(args, "place") ?? "", token);
                case ExplorerProgram.Rename: return await Rename(name, MiniJson.Str(args, "new_name") ?? "", token);
                case ExplorerProgram.Copy: return await Transfer(name, MiniJson.Str(args, "kind") ?? "", MiniJson.Str(args, "to") ?? "", false, token);
                case ExplorerProgram.Move: return await Transfer(name, MiniJson.Str(args, "kind") ?? "", MiniJson.Str(args, "to") ?? "", true, token);
                case ExplorerProgram.Measure: return await Measured(MiniJson.Str(args, "kind") ?? "", MiniJson.Str(args, "folder") ?? "", token);
                case MiniApps.Undo:
                    error = panel.UndoTouches().Select(Refused).FirstOrDefault(e => e != null) ?? await Until(panel.Undo, token);
                    return error == null ? MiniResult.Done(Lang.T("Ho rimesso tutto com’era.", "I put everything back.")) : MiniResult.No(error);
                default: return MiniResult.No(Lang.T("Questo non lo so fare con i file.", "I can’t do that with files."));
            }
        }

        // Ends with null or a sentence; also when the window closes or the person stops Lucy.
        private async Task<string> Until(Action<Action<string>> start, CancellationToken token)
        {
            if (closed) return Lang.T("Ho chiuso la finestra dei file.", "I closed the files window.");
            var done = new TaskCompletionSource<string>();
            waiting.Add(done);
            try
            {
                using (token.Register(delegate { done.TrySetCanceled(); }))
                {
                    start(delegate(string error) { done.TrySetResult(error); });
                    return await done.Task;
                }
            }
            finally { waiting.Remove(done); }
        }

        private async Task<MiniResult> Folder(Map args, CancellationToken token)
        {
            string of = MiniJson.Str(args, "of"), words = MiniJson.Str(args, "folder") ?? "", error;
            if (of != null)
            {
                string file;
                if (of.IndexOf('\\') >= 0) { file = Permitted(of); if (file == null) return MiniResult.No(Refused(of)); }
                else
                {
                    var item = Pick(of, out error);
                    if (item == null) return MiniResult.No(error);
                    file = item.Path;
                }
                string parent = Path.GetDirectoryName(file);
                error = Refused(parent) ?? await Until(then => panel.Go(parent, then), token);
                if (error != null) return MiniResult.No(error);
                panel.Select(file);
                return Arrived();
            }
            string place = "";
            if (words.Trim().Length > 0)
            {
                var found = await Place(words, token);
                if (found.Value != null) return MiniResult.No(found.Value);
                place = found.Key;
            }
            error = await Until(then => panel.Go(place, then), token);
            return error == null ? Arrived() : MiniResult.No(error);
        }

        private MiniResult Arrived()
        {
            if (panel.Here.Length == 0) return MiniResult.Done(Lang.T("Ecco le tue cartelle.", "Here are your folders."), Told());
            return MiniResult.Done(Lang.T("Ecco ", "Here is ") + Quoted(Folders.Describe(panel.Here)) + ": " + (panel.Items.Count == 0 ? Lang.T("è vuota", "it’s empty") : Amount(panel.Items)) + ".", Told());
        }

        private MiniResult Listed()
        {
            if (panel.Items.Count == 0) return MiniResult.Done(Lang.T("Qui non c’è niente.", "There’s nothing here."), Told());
            string some = String.Join(", ", panel.Items.Take(5).Select(i => i.Name));
            return MiniResult.Done(Amount(panel.Items) + ": " + some + (panel.Items.Count > 5 ? Lang.T(" e altri ", " and ") + (panel.Items.Count - 5) + Lang.T("", " more") : "") + ".", Told());
        }

        // For an external assistant, like the list of FileFind: only where Lucy may work.
        private object Told()
        {
            if (panel.Here.Length > 0 && Permitted(panel.Here) == null) return null;
            return MiniJson.Map("folder", panel.Here.Length == 0 ? "" : Folders.Describe(panel.Here), "count", (double)panel.Items.Count,
                "items", panel.Items.Take(50).Select(i => (object)MiniJson.Map("name", i.Name, "folder", i.Folder)).ToList());
        }

        private async Task<MiniResult> Find(string words, CancellationToken token)
        {
            string error = await Until(then => panel.Search(words, then), token);
            if (error != null) return MiniResult.No(error);
            if (panel.Items.Count == 0 && panel.Here.Length > 0)
            {
                // Not below this folder: everywhere else.
                error = await Until(then => panel.Go("", then), token);
                if (error == null) error = await Until(then => panel.Search(words, then), token);
                if (error != null) return MiniResult.No(error);
            }
            if (panel.Items.Count == 0) return MiniResult.No(Lang.T("Non trovo niente per ", "I can’t find anything for ") + Quoted(words) + ".");
            return MiniResult.Done(Lang.T(panel.Items.Count == 1 ? "Ho trovato " : "Ecco i risultati: ", panel.Items.Count == 1 ? "I found " : "Here are the results: ") +
                (panel.Items.Count == 1 ? Quoted(panel.Items[0].Name) : Amount(panel.Items)) + ".", Told());
        }

        // Only the totals: "In Download i video occupano 4,2 GB (12 file). Il più grande è …".
        private async Task<MiniResult> Measured(string kind, string folder, CancellationToken token)
        {
            if (kind == "all") kind = "";
            string place = panel.Here;
            if (folder.Trim().Length > 0)
            {
                var found = await Place(folder, token);
                if (found.Value != null) return MiniResult.No(found.Value);
                place = found.Key;
            }
            if (place.Length > 0 && Refused(place) != null) return MiniResult.No(Refused(place));
            var roots = place.Length > 0 ? new List<string> { place } : host.Roots.ToList();
            var sum = await Task.Run(() => FolderWeight.Of(roots, kind, TimeSpan.FromSeconds(20), token), token);
            string where = place.Length > 0 ? Lang.T("In ", "In ") + Folders.Describe(place) : Lang.T("Nelle tue cartelle", "In your folders");
            if (sum.Files == 0) return MiniResult.Done(where + Lang.T(" non trovo ", " I can’t find ") + (kind.Length == 0 ? Lang.T("nessun file", "any files") : Lang.T("niente di questo tipo: ", "any of these: ") + FileList.Many(kind)) + ".");
            string size = (sum.Partial ? Lang.T("almeno ", "at least ") : "") + FileList.SizeText(sum.Bytes), count = " (" + sum.Files + " file" + (Lang.English && sum.Files != 1 ? "s" : "") + ")";
            string say = where + " " + (kind.Length == 0 ? Lang.T("i file occupano ", "files take up ") : FileList.Many(kind) + Lang.T(" occupano ", " take up ")) + size + count + ".";
            var top = sum.Kinds.OrderByDescending(k => k.Value).Take(3).ToList();
            if (kind.Length == 0 && top.Count > 1) say += Lang.T(" Di più: ", " Mostly: ") + String.Join(", ", top.Select(k => FileList.Many(k.Key) + " " + FileList.SizeText(k.Value))) + ".";
            else if (sum.Files > 1) say += Lang.T(" Il più grande è ", " The largest is ") + Quoted(sum.Largest) + ", " + FileList.SizeText(sum.LargestBytes) + ".";
            return MiniResult.Done(say, MiniJson.Map("bytes", (double)sum.Bytes, "files", (double)sum.Files, "partial", sum.Partial));
        }

        private async Task<MiniResult> Open(string name, CancellationToken token)
        {
            string error;
            var item = Pick(name, out error);
            if (item == null) return MiniResult.No(error);
            error = Refused(item.Path);
            if (item.Folder)
            {
                // A disk of the start page is shown by hand only: Lucy stays in the person's folders.
                if (error == null) error = await Until(then => panel.Go(item.Path, then), token);
                return error == null ? Arrived() : MiniResult.No(error);
            }
            if (error != null) return MiniResult.No(error);
            if (!panel.OpenSelected()) return MiniResult.No(Lang.T("Non sono riuscita ad aprirlo.", "I couldn’t open it."));
            return MiniResult.Done(FileSafety.Runs(item.Path) ? Lang.T(Quoted(item.Name) + " è un programma: per sicurezza non lo avvio, te lo mostro in Esplora file.", Quoted(item.Name) + " is a program: for safety I don’t start it, I’m showing it in File Explorer.")
                                                              : Lang.T("Apro ", "Opening ") + Quoted(item.Name) + ".");
        }

        private async Task<MiniResult> Create(string name, string place, CancellationToken token)
        {
            string parent = panel.Here, error;
            if (place.Trim().Length > 0)
            {
                var found = await Place(place, token);
                if (found.Value != null) return MiniResult.No(found.Value);
                parent = found.Key;
            }
            if (parent.Length == 0) return MiniResult.No(Lang.T("Dimmi dove: per esempio «crea la cartella Fatture in Documenti».", "Tell me where: for example “create the folder Invoices in Documents”."));
            error = Refused(parent);
            if (error != null) return MiniResult.No(error);
            string safe = FileSafety.NewName(name, "", true);
            if (safe == null) return MiniResult.No(Lang.T("Questo nome di cartella non va bene.", "That folder name won’t work."));
            bool existed = Directory.Exists(Path.Combine(parent, safe));
            string made = FileOps.Mkdir(parent, safe, out error);
            if (made == null) return MiniResult.No(error);
            await Until(then => panel.Go(parent, then), token);
            panel.Select(made);
            return MiniResult.Done((existed ? Lang.T("C’è già la cartella ", "There’s already a folder ") : Lang.T("Ho creato la cartella ", "I created the folder ")) + Quoted(Path.GetFileName(made)) + Lang.T(" in ", " in ") + Folders.Describe(parent) + ".");
        }

        private async Task<MiniResult> Rename(string name, string typed, CancellationToken token)
        {
            string error;
            var item = Pick(name, out error);
            if (item == null) return MiniResult.No(error);
            error = Refused(item.Path) ?? (Fixed(item) ? Lang.T("Le cartelle principali non le rinomino.", "I don’t rename the main folders.") : null);
            if (error != null) return MiniResult.No(error);
            string safe = FileSafety.NewName(typed, item.Name, item.Folder);
            if (safe == null) return MiniResult.No(Lang.T("Questo nome non va bene.", "That name won’t work."));
            string now = HandOps.Rename(item.Path, safe, out error);
            if (now == null) return MiniResult.No(error);
            if (now != item.Path) panel.Remember(new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(item.Path, now) });
            await Until(then => panel.Refresh(then, false), token);
            panel.Select(now);
            return MiniResult.Done(Lang.T("Ora si chiama ", "It’s now called ") + Quoted(Path.GetFileName(now)) + Lang.T(". Per tornare indietro di’ «annulla l’ultimo spostamento».", ". To go back, say “undo the last move”."));
        }

        private async Task<MiniResult> Transfer(string name, string kind, string to, bool move, CancellationToken token)
        {
            string error;
            List<FileItem> chosen;
            if (kind.Length > 0 && name.Length == 0)
            {
                chosen = panel.Items.Where(i => kind == "all" ? !i.Folder : i.Kind == kind).ToList();
                if (chosen.Count == 0) return MiniResult.No(None(kind));
            }
            else if (name.Length > 0)
            {
                var item = Pick(name, out error);
                if (item == null) return MiniResult.No(error);
                chosen = new List<FileItem> { item };
            }
            else
            {
                var paths = panel.Chosen();
                chosen = panel.Items.Where(i => paths.Contains(i.Path)).ToList();
                if (chosen.Count == 0) return MiniResult.No(Nothing());
            }
            foreach (var item in chosen)
            {
                error = Refused(item.Path) ?? (move && Fixed(item) ? Lang.T("Le cartelle principali restano dove sono.", "The main folders stay where they are.") : null);
                if (error != null) return MiniResult.No(error);
            }
            var found = await Place(to, token);
            if (found.Value != null) return MiniResult.No(found.Value);
            string target = found.Key;
            chosen.RemoveAll(i => String.Equals(i.Path, target, StringComparison.OrdinalIgnoreCase)); // "tutte le cartelle in Archivio": not Archivio itself.
            if (move && chosen.All(i => String.Equals(Path.GetDirectoryName(i.Path), target, StringComparison.OrdinalIgnoreCase))) return MiniResult.No(Lang.T("È già lì.", "It’s already there."));
            error = await Until(then => panel.Put(chosen.Select(i => i.Path).ToList(), target, move, then, token), token);
            if (error != null) return MiniResult.No(error);
            string what = chosen.Count == 1 ? Quoted(chosen[0].Name) : chosen.Count + Lang.T(" elementi", " items");
            return MiniResult.Done((move ? Lang.T("Ho spostato ", "I moved ") : Lang.T("Ho copiato ", "I copied ")) + what + Lang.T(" in ", " to ") + Folders.Describe(target) + "." +
                (move ? Lang.T(" Per rimetterlo com’era di’ «annulla l’ultimo spostamento».", " To put it back, say “undo the last move”.") : ""));
        }

        // --- names and places -----------------------------------------------------------------------

        // One of the items shown: "" the selected one, "#2" the second, "#-1" the last, else by name. It ends up selected.
        private FileItem Pick(string name, out string error)
        {
            error = null;
            var items = panel.Items;
            name = (name ?? "").Trim();
            FileItem found = null;
            if (name.Length == 0)
            {
                var chosen = panel.Chosen();
                if (chosen.Count == 1) return items.First(i => i.Path == chosen[0]);
                if (chosen.Count == 0 && items.Count == 1) found = items[0];
                else { error = chosen.Count == 0 ? Nothing() : Lang.T("Ce n’è più di uno selezionato: dimmi quale.", "More than one is selected: tell me which."); return null; }
            }
            else if (name[0] == '#')
            {
                int n;
                Int32.TryParse(name.Substring(1), out n);
                int at = n < 0 ? items.Count - 1 : n - 1;
                if (at < 0 || at >= items.Count) { error = Lang.T("Qui ci sono solo ", "There are only ") + Amount(items) + Lang.T(".", " here."); return null; }
                found = items[at];
            }
            else
            {
                var fits = Matches(items, name);
                if (fits.Count == 0) { error = Lang.T("Qui non vedo ", "I don’t see ") + Quoted(name) + Lang.T(". Per cercarlo di’ «trova il file " + name + "».", " here. To look for it, say “find the file " + name + "”."); return null; }
                if (fits.Count > 1)
                {
                    panel.Select(fits.Select(i => i.Path).ToArray());
                    error = Lang.T("Ce n’è più di uno: ", "There’s more than one: ") + String.Join(", ", fits.Take(4).Select(i => i.Name)) + (fits.Count > 4 ? "…" : "") + Lang.T(". Dimmi il nome completo.", ". Tell me the full name.");
                    return null;
                }
                found = fits[0];
            }
            panel.Select(found.Path);
            return found;
        }

        // The full name, then the name without its extension, then every word inside it.
        internal static List<FileItem> Matches(IList<FileItem> items, string name)
        {
            string plain = Intent.Normalize(name);
            var fits = items.Where(i => String.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (fits.Count == 0) fits = items.Where(i => Intent.Normalize(i.Name) == plain).ToList();
            if (fits.Count == 0) fits = items.Where(i => !i.Folder && Intent.Normalize(Path.GetFileNameWithoutExtension(i.Name)) == plain).ToList();
            if (fits.Count > 0 || plain.Length == 0) return fits;
            string[] words = plain.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return items.Where(i => { string all = " " + Intent.Normalize(i.Name) + " "; return words.All(w => all.Contains(" " + w + " ")); }).ToList();
        }

        // A folder by its usual name, a path, a name shown here, or a search. Key: the path; Value: what went wrong.
        private async Task<KeyValuePair<string, string>> Place(string words, CancellationToken token)
        {
            string text = FileWords.Unquote(words), key = Folders.KeyOf(text);
            string path = key != null ? Folders.PathOf(key) : text.IndexOf('\\') >= 0 || text.IndexOf('/') >= 0 || Regex.IsMatch(text, "^[A-Za-z]:") ? text : null;
            if (key != null && String.IsNullOrEmpty(path)) return Wrong(Lang.T("Non trovo quella cartella.", "I can’t find that folder."));
            if (path == null)
            {
                string name = Regex.Replace(text, @"^(?:(?:la|the|my|mia)\s+)?(?:cartella|folder)\s+|\s+(?:folder|cartella)$", "", RegexOptions.IgnoreCase).Trim();
                var here = Matches(panel.Items.Where(i => i.Folder && !i.Drive).ToList(), name);
                if (here.Count > 1) return Wrong(Lang.T("Ci sono più cartelle ", "There are several folders ") + Quoted(name) + Lang.T(": dimmi il nome completo.", ": tell me the full name."));
                if (here.Count == 1) path = here[0].Path;
                else
                {
                    var roots = host.Roots.ToList();
                    var found = await Task.Run(() => FileSearch.Find(name, "folder", false, roots, DateTime.UtcNow, true), token);
                    if (found.Count == 0) return Wrong(Lang.T("Non trovo la cartella ", "I can’t find the folder ") + Quoted(name) + ".");
                    if (found.Count > 1) return Wrong(Lang.T("Ci sono più cartelle ", "There are several folders ") + Quoted(name) + ": " + String.Join(", ", found.Take(4).Select(Folders.Describe)) + ".");
                    path = found[0];
                }
            }
            string full = Permitted(path);
            if (full == null) return Wrong(Refused(path));
            if (!await Task.Run(() => Directory.Exists(full), token)) return Wrong(Lang.T("Quella cartella non esiste.", "That folder doesn’t exist."));
            return new KeyValuePair<string, string>(full, null);
        }

        private static KeyValuePair<string, string> Wrong(string error) { return new KeyValuePair<string, string>(null, error); }
        private static string Profile { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
        private string Permitted(string path) { string error; return FileSafety.Allowed(path, Profile, host.Roots, out error); }
        private string Refused(string path) { string error; return FileSafety.Allowed(path, Profile, host.Roots, out error) == null ? error : null; }
        private bool Fixed(FileItem item) { return item.Drive || FileSafety.IsRoot(item.Path, Profile, host.Roots) || FileSafety.IsRoot(item.Path, Profile, Folders.Roots()); }
        private static string Quoted(string name) { return Lang.T("«", "“") + name + Lang.T("»", "”"); }
        private static string None(string kind) { return kind == "all" ? Lang.T("Qui non ci sono file.", "There are no files here.") : Lang.T("Qui non trovo file di questo tipo: ", "I can’t find any of these here: ") + FileList.Many(kind) + "."; }
        private static string Nothing() { return Lang.T("Prima seleziona un file o dimmi il suo nome.", "Select a file first, or tell me its name."); }

        // --- sample ---------------------------------------------------------------------------------

        internal override void Sample()
        {
            string place = @"C:\Users\Giovanni\Documents\Lavoro";
            var day = DateTime.Today;
            var items = new List<FileItem>();
            foreach (string name in new[] { "Clienti", "Fatture 2026", "Foto sopralluogo" }) items.Add(new FileItem { Path = place + "\\" + name, Name = name, Folder = true, Kind = "folder", Modified = day.AddDays(-items.Count * 9).AddHours(10.4) });
            foreach (var file in new[] { "Preventivo Rossi.pdf|284160", "Preventivo Bianchi.pdf|301056", "Spese dicembre.xlsx|48128", "Relazione finale.docx|96256", "Facciata nord.jpg|3565158", "Presentazione progetto.pptx|7340032", "Visita cantiere.mp4|88080384", "Appunti.txt|2048" })
            {
                var part = file.Split('|');
                items.Add(new FileItem { Path = place + "\\" + part[0], Name = part[0], Size = Int64.Parse(part[1]), Kind = FileList.KindOf(part[0], false), Modified = day.AddDays(-items.Count).AddHours(9 + items.Count * .7) });
            }
            panel.Pretend(place, items, place + @"\Facciata nord.jpg", Drawing());
        }

        private static BitmapSource Drawing()
        {
            var visual = new DrawingVisual();
            using (var canvas = visual.RenderOpen())
            {
                canvas.DrawRectangle(new LinearGradientBrush(Color.FromRgb(120, 180, 235), Color.FromRgb(240, 225, 200), 90), null, new Rect(0, 0, 400, 260));
                canvas.DrawRectangle(new SolidColorBrush(Color.FromRgb(196, 150, 110)), null, new Rect(70, 70, 260, 190));
                for (int x = 0; x < 4; x++) for (int y = 0; y < 3; y++) canvas.DrawRectangle(new SolidColorBrush(Color.FromRgb(70, 90, 120)), null, new Rect(92 + x * 58, 90 + y * 55, 34, 34));
            }
            var picture = new RenderTargetBitmap(400, 260, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            picture.Freeze();
            return picture;
        }
    }
}
