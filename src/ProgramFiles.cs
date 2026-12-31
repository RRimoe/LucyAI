using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    // --- 1.2 files and terminal (Files.cs, Terminal.cs) -------------------------------------------
    // "trova il file preventivo", "aprilo", "sposta preventivo.pdf in Documenti", "rinomina … in …",
    // "crea una cartella Fatture sul Desktop", "annulla l'ultimo spostamento", "esegui il comando …".
    // No window is needed. Finding is reading, so it works in every mode. Opening works in Guide me and
    // Act; moving, copying, renaming and new folders happen at once in Act mode and after a "sì" in
    // Guide me (an assistant over MCP and a task step follow the same gate). Nothing is ever deleted or
    // overwritten. Commands: only with the tray switch on, never in Observe, always after the user's
    // own "sì" (also in Act mode, from a schedule, a task or an assistant). Every outcome goes to
    // actions.log with file names only, never contents or command arguments.
    internal sealed partial class Program
    {
        private sealed class FileAsk
        {
            internal FileRequest Request;
            internal string Source = "", Folder = "", Name = ""; // What, where to, and the new name (rename, mkdir, undo).
            internal Reason Why;
            internal Action<Dictionary<string, object>> Mcp;     // An assistant waiting for the outcome.
            internal Mission Task;                               // The task step that asked for it.
            internal DateTime End, McpEnd;
        }

        private const int FileAnswerSeconds = 30, FoundMinutes = 10, McpFileSeconds = 70;
        private FileAsk fileAsk;           // Waiting for the user's yes.
        private FileAsk commandAsk;        // The command running now.
        private CommandRun commandRun;
        private List<string> fileFound = new List<string>();
        private DateTime fileFoundAt;
        private string undoFrom, undoTo;   // The last move or rename, for "annulla l'ultimo spostamento".
        private DispatcherTimer fileTimer;
        private Forms.MenuItem terminalItem;

        private static string Profile { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        // --- tray ---------------------------------------------------------------------------------

        private Forms.MenuItem TerminalItem()
        {
            terminalItem = new Forms.MenuItem("", delegate { SetTerminal(!settings.Terminal, false); });
            return terminalItem;
        }

        private void LocalizeFiles()
        {
            if (terminalItem == null) return;
            terminalItem.Text = Lang.T("Comandi del terminale (chiedo sempre «sì»)", "Terminal commands (I always ask “yes”)");
            terminalItem.Checked = settings.Terminal;
        }

        private void SetTerminal(bool on, bool announce)
        {
            if (disposed) return;
            settings.Terminal = on;
            if (!on && fileAsk != null && fileAsk.Request.Op == FileRequest.Run) DropFileQuestion();
            Persist();
            LocalizeFiles();
            string text = on ? Lang.T("Comandi del terminale attivi: ti mostro ogni comando per intero e lo eseguo solo dopo il tuo «sì».",
                                      "Terminal commands are on: I show you every command in full and run it only after your “yes”.")
                             : Lang.T("Comandi del terminale spenti.", "Terminal commands are off.");
            if (announce) FileSay(text, null, null, true);
            else overlay.Message(Lang.T("TERMINALE", "TERMINAL"), "LucyAI", text, "", 6);
        }

        // --- words --------------------------------------------------------------------------------

        // From the written chat: files and commands need no window in front.
        private bool FilesTyped(string text, Intent intent)
        {
            if (!FilesWant(intent)) return false;
            voice.Stop();
            typed = true;
            chat.ShowQuietly();
            asking = Why.Ask("chat", intent);
            return FilesHeard(intent, text);
        }

        private bool FilesWant(Intent intent)
        {
            if (intent.Kind == "files") return true;
            return fileAsk != null && DateTime.Now <= fileAsk.End && (intent.Kind == "yes" || intent.Kind == "no");
        }

        private bool FilesHeard(Intent intent, string heard)
        {
            if (!FilesWant(intent)) return false;
            if (intent.Kind == "yes" || intent.Kind == "no") { FileAnswer(intent.Kind == "yes"); return true; }
            var request = FileWords.Parse(heard);
            if (request == null) return false;
            FileStart(request, null, null, false);
            return true;
        }

        // Like Reply, but it answers only its own assistant call; spoken: what the voice says instead of a long text.
        private void FileSay(string text, string spoken, Action<Dictionary<string, object>> mcp, bool ok, object data = null)
        {
            if (mcp != null) mcp(ok ? McpHost.Ok(text, data) : McpHost.Error(text));
            chat.Thinking(false);
            chat.Add(false, text);
            string first = text.Split('\n')[0];
            if (typed && chat.IsVisible) overlay.Clear();
            else overlay.Message("LUCY", app, first, Lang.T("Voce locale", "Offline speech"), 7);
            if (!typed || !chat.IsVisible) voice.Speak(spoken ?? text, true);
        }

        // A refusal or failure: the assistant gets an error and a task step ends the task.
        private void FileNo(string text, Action<Dictionary<string, object>> mcp, Mission task)
        {
            FileSay(text, null, mcp, false);
            if (task != null && task == mission) EndMission(null);
        }

        // --- requests -----------------------------------------------------------------------------

        // mcp: an assistant's call; task: a step the model asked for (mayAct: it may act without a yes).
        private void FileStart(FileRequest request, Action<Dictionary<string, object>> mcp, Mission task, bool mayAct)
        {
            switch (request.Op)
            {
                case FileRequest.TerminalOn:
                    // Only from the tray: a sentence (or a page read aloud) never turns commands on.
                    FileNo(Lang.T("Per sicurezza i comandi del terminale si attivano solo dal menu: tasto destro su Lucy vicino all’orologio → Modalità → Comandi del terminale.",
                                   "For safety, terminal commands are turned on only from the menu: right-click Lucy near the clock → Mode → Terminal commands."), mcp, task);
                    return;
                case FileRequest.TerminalOff: SetTerminal(false, true); return;
                case FileRequest.Delete:
                    FileNo(Lang.T("Non cancello mai i file. Se vuoi ti apro la cartella e lo cancelli tu: trovalo con «trova il file…» e poi di’ «apri la cartella».",
                                   "I never delete files. If you like, I’ll open the folder and you delete it: find it with “find the file…”, then say “open the folder”."), mcp, task);
                    return;
                case FileRequest.Run: CommandAsk(request.Command, mcp, task); return;
                case FileRequest.Find: FileFind(request, mcp, task); return;
                case FileRequest.Undo: FileUndo(mcp); return;
            }
            if (mode == Mode.Observe)
            {
                FileNo(Lang.T("In modalità Osserva non apro e non sposto file. Passa a Guidami o Agisci e richiedimelo.",
                               "In Observe mode I don’t open or move files. Switch to Guide me or Act and ask again."), mcp, task);
                return;
            }
            var ask = new FileAsk { Request = request, Why = StampWhy(), Mcp = mcp, Task = task };
            if (request.Op == FileRequest.Mkdir)
            {
                string name = FileSafety.NewName(request.Name, "", true);
                if (name == null) { FileNo(Lang.T("Questo nome di cartella non va bene.", "That folder name won’t work."), mcp, task); return; }
                ask.Name = name;
                FileFolder(request.Dest, ask, delegate(string parent) { ask.Folder = parent; FileGate(ask, mayAct); });
                return;
            }
            FileLocate(request.Name, request.Kind, ask, delegate(string source) {
                ask.Source = source;
                var roots = FileRoots();
                bool directory = Directory.Exists(source);
                switch (request.Op)
                {
                    case FileRequest.Open: case FileRequest.OpenFolder: FileGate(ask, mayAct); return;
                    case FileRequest.Rename:
                    {
                        if (FileSafety.IsRoot(source, Profile, roots)) { FileNo(Lang.T("Le cartelle principali non le rinomino.", "I don’t rename the main folders."), mcp, task); return; }
                        string name = FileSafety.NewName(request.Dest, Path.GetFileName(source), directory);
                        if (name == null) { FileNo(Lang.T("Questo nome non va bene.", "That name won’t work."), mcp, task); return; }
                        ask.Name = name;
                        ask.Folder = Path.GetDirectoryName(source);
                        FileGate(ask, mayAct);
                        return;
                    }
                    default: // move, copy
                        if (request.Op == FileRequest.Move && FileSafety.IsRoot(source, Profile, roots))
                        { FileNo(Lang.T("Le cartelle principali restano dove sono.", "The main folders stay where they are."), mcp, task); return; }
                        FileFolder(request.Dest, ask, delegate(string folder) {
                            if (request.Op == FileRequest.Move && String.Equals(Path.GetDirectoryName(source), folder, StringComparison.OrdinalIgnoreCase))
                            { FileNo(Lang.T("È già lì.", "It’s already there."), mcp, task); return; }
                            ask.Folder = folder;
                            FileGate(ask, mayAct);
                        });
                        return;
                }
            });
        }

        // The usual folders that are inside the profile or OneDrive.
        private static List<string> FileRoots()
        {
            string error;
            return Folders.Roots().FindAll(delegate(string root) { return FileSafety.Allowed(root, Profile, Folders.OneDrive(), out error) != null; });
        }

        private static string Allowed(string path, out string error)
        {
            return FileSafety.Allowed(path, Profile, Folders.OneDrive(), out error);
        }

        private void FileSearchAsync(string name, string kind, bool recent, bool best, Action<List<string>> then)
        {
            var roots = FileRoots();
            chat.Thinking(true);
            ThreadPool.QueueUserWorkItem(delegate {
                List<string> found;
                try { found = FileSearch.Find(name, kind, recent, roots, DateTime.UtcNow, best); }
                catch (Exception) { found = new List<string>(); }
                dispatcher.BeginInvoke(new Action(delegate { if (!disposed) then(found); }));
            });
        }

        // "trova il file preventivo": a short list in the chat, remembered for "aprilo" and "il secondo".
        private void FileFind(FileRequest request, Action<Dictionary<string, object>> mcp, Mission task)
        {
            FileSearchAsync(request.Name, request.Kind, request.Recent, false, delegate(List<string> found) {
                fileFound = found;
                fileFoundAt = DateTime.Now;
                string what = request.Name.Length > 0 ? Lang.T("«", "“") + request.Name + Lang.T("»", "”") : Lang.T("recenti", "recent");
                if (found.Count == 0)
                {
                    FileSay(Lang.T("Non trovo file " + what + " in Desktop, Documenti, Download, Immagini, Musica, Video e OneDrive.",
                                   "I can’t find " + what + " files in Desktop, Documents, Downloads, Pictures, Music, Videos and OneDrive."), null, mcp, true,
                            MiniJson.Map("files", new List<object>()));
                    if (task != null && task == mission) { task.Step = "find files " + request.Name; StepDone("nothing found"); }
                    return;
                }
                var lines = new List<string>();
                var items = new List<object>();
                for (int i = 0; i < found.Count && i < 20; i++)
                {
                    string folder = Folders.Describe(Path.GetDirectoryName(found[i]));
                    if (i < FileSearch.Show) lines.Add((i + 1) + ". " + Path.GetFileName(found[i]) + " (" + folder + ")");
                    items.Add(MiniJson.Map("name", Path.GetFileName(found[i]), "folder", folder, "path", FileSafety.Relative(found[i], Profile) ?? found[i]));
                }
                string more = found.Count > FileSearch.Show ? Lang.T("\n…e altri " + (found.Count - FileSearch.Show) + ".", "\n…and " + (found.Count - FileSearch.Show) + " more.") : "";
                string head = found.Count == 1 ? Lang.T("Ho trovato:", "I found:") : Lang.T("Ho trovato " + found.Count + " risultati:", "I found " + found.Count + " results:");
                string tail = found.Count == 1 ? Lang.T("Di’ «aprilo» per aprirlo.", "Say “open it” to open it.") : Lang.T("Di’ «apri il primo» o «apri il secondo».", "Say “open the first one” or “open the second one”.");
                FileSay(head + "\n" + String.Join("\n", lines.ToArray()) + more + "\n" + tail,
                        found.Count == 1 ? Lang.T("Ho trovato ", "I found ") + Path.GetFileName(found[0]) + ". " + tail : head + " " + Lang.T("te li ho scritti nella chat. ", "they’re in the chat. ") + tail,
                        mcp, true, MiniJson.Map("files", items, "more", found.Count > items.Count));
                if (task != null && task == mission)
                {
                    task.Step = "find files " + request.Name;
                    // An external brain gets the count only: file names stay on this PC.
                    StepDone(brain.Active ? found.Count + " found" : "found " + String.Join(", ", lines.ToArray()));
                }
            });
        }

        // A file by "#2" (the last list), a usual folder ("Documenti"), a path, or a name searched in the usual folders.
        private void FileLocate(string name, string kind, FileAsk ask, Action<string> then)
        {
            string error;
            if (name.StartsWith("#", StringComparison.Ordinal))
            {
                int n;
                Int32.TryParse(name.Substring(1), out n);
                if (fileFound.Count == 0 || DateTime.Now - fileFoundAt > TimeSpan.FromMinutes(FoundMinutes))
                { FileNo(Lang.T("Prima dimmi quale file: per esempio «trova il file preventivo».", "Tell me which file first: for example “find the file invoice”."), ask.Mcp, ask.Task); return; }
                int index = n < 0 ? Math.Min(fileFound.Count, FileSearch.Show) - 1 : n - 1;
                if (index < 0 || index >= fileFound.Count) { FileNo(Lang.T("Nella lista ce ne sono solo " + fileFound.Count + ".", "There are only " + fileFound.Count + " in the list."), ask.Mcp, ask.Task); return; }
                FileChecked(fileFound[index], ask, then);
                return;
            }
            string key = Folders.KeyOf(name);
            if (key != null && (kind == "folder" || ask.Request.Op == FileRequest.Open))
            {
                string place = Folders.PathOf(key);
                if (String.IsNullOrEmpty(place) || !Directory.Exists(place)) { FileNo(Lang.T("Non trovo quella cartella.", "I can’t find that folder."), ask.Mcp, ask.Task); return; }
                FileChecked(place, ask, then);
                return;
            }
            if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0)
            {
                string full = Allowed(name, out error);
                if (full == null) { FileNo(error, ask.Mcp, ask.Task); return; }
                FileChecked(full, ask, then);
                return;
            }
            FileSearchAsync(name, kind, false, true, delegate(List<string> found) {
                if (found.Count == 0)
                {
                    FileNo(Lang.T("Non trovo «", "I can’t find “") + name + Lang.T("» nelle tue cartelle.", "” in your folders."), ask.Mcp, ask.Task);
                    return;
                }
                if (found.Count > 1)
                {
                    fileFound = found;
                    fileFoundAt = DateTime.Now;
                    var lines = new List<string>();
                    for (int i = 0; i < found.Count && i < FileSearch.Show; i++)
                        lines.Add((i + 1) + ". " + Path.GetFileName(found[i]) + " (" + Folders.Describe(Path.GetDirectoryName(found[i])) + ")");
                    FileNo(Lang.T("Ce n’è più di uno:\n", "There’s more than one:\n") + String.Join("\n", lines.ToArray()) +
                            Lang.T("\nDimmi quale, per esempio con «il secondo».", "\nTell me which, for example with “the second one”."), ask.Mcp, ask.Task);
                    return;
                }
                FileChecked(found[0], ask, then);
            });
        }

        private void FileChecked(string path, FileAsk ask, Action<string> then)
        {
            string error;
            string full = Allowed(path, out error);
            if (full == null) { FileNo(error, ask.Mcp, ask.Task); return; }
            if (!File.Exists(full) && !Directory.Exists(full)) { FileNo(Lang.T("Quel file non c’è più.", "That file is gone."), ask.Mcp, ask.Task); return; }
            then(full);
        }

        // Where to: a usual folder ("Documenti"), "cartella Fatture" (searched), or a path. "" means Documents.
        private void FileFolder(string words, FileAsk ask, Action<string> then)
        {
            string error;
            string text = (words ?? "").Trim();
            string key = text.Length == 0 ? "documents" : Folders.KeyOf(text);
            if (key != null)
            {
                string place = Folders.PathOf(key);
                if (String.IsNullOrEmpty(place) || Allowed(place, out error) == null || !Directory.Exists(place))
                { FileNo(Lang.T("Non trovo quella cartella.", "I can’t find that folder."), ask.Mcp, ask.Task); return; }
                then(place);
                return;
            }
            if (text.IndexOf('\\') >= 0 || text.IndexOf('/') >= 0)
            {
                string full = Allowed(text, out error);
                if (full == null) { FileNo(error, ask.Mcp, ask.Task); return; }
                if (!Directory.Exists(full)) { FileNo(Lang.T("Quella cartella non esiste.", "That folder doesn’t exist."), ask.Mcp, ask.Task); return; }
                then(full);
                return;
            }
            string name = System.Text.RegularExpressions.Regex.Replace(text, @"^(?:(?:la|the|my|mia)\s+)?(?:cartella|folder)\s+|\s+(?:folder|cartella)$", "",
                                                                       System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            FileSearchAsync(name, "folder", false, true, delegate(List<string> found) {
                if (found.Count != 1)
                {
                    FileNo(found.Count == 0 ? Lang.T("Non trovo la cartella «", "I can’t find the folder “") + name + Lang.T("». Puoi crearla con «crea la cartella ", "”. You can create it with “create the folder ") + name + Lang.T("».", "”.")
                                             : Lang.T("Ci sono più cartelle «", "There are several “") + name + Lang.T("»: dimmi il percorso, per esempio «Documenti\\Lavoro».", "” folders: tell me the path, like “Documents\\Work”."), ask.Mcp, ask.Task);
                    return;
                }
                FileChecked(found[0], ask, then);
            });
        }

        // Opening (asked by the user) happens at once; other changes in Act mode (or a step that may act),
        // otherwise after a "sì".
        private void FileGate(FileAsk ask, bool mayAct)
        {
            string op = ask.Request.Op;
            bool open = op == FileRequest.Open || op == FileRequest.OpenFolder;
            bool act = ask.Task != null ? mayAct : ask.Mcp == null && open || mode == Mode.Act;
            // Into OneDrive means into the cloud: a task or an assistant always asks first.
            if ((ask.Task != null || ask.Mcp != null) && ask.Folder.Length > 0 &&
                Folders.OneDrive().Exists(delegate(string root) { return FileSafety.Relative(ask.Folder, root) != null; })) act = false;
            if (act) { FileDo(ask); return; }
            ask.End = DateTime.Now.AddSeconds(FileAnswerSeconds);
            DropServerQuestion();
            fileAsk = ask;
            FileTimer();
            FileSay(FileQuestion(ask) + Lang.T(" Rispondi «sì» o «no».", " Answer “yes” or “no”."), null, null, true);
        }

        private string FileQuestion(FileAsk ask)
        {
            string name = Lang.T("«", "“") + Path.GetFileName(ask.Source) + Lang.T("»", "”");
            string folder = Folders.Describe(ask.Folder);
            switch (ask.Request.Op)
            {
                case FileRequest.Move: return Lang.T("Sposto ", "Shall I move ") + name + Lang.T(" in ", " to ") + folder + "?";
                case FileRequest.Copy: return Lang.T("Copio ", "Shall I copy ") + name + Lang.T(" in ", " to ") + folder + "?";
                case FileRequest.Rename: return Lang.T("Rinomino ", "Shall I rename ") + name + Lang.T(" in «", " to “") + ask.Name + Lang.T("»?", "”?");
                case FileRequest.Mkdir: return Lang.T("Creo la cartella «", "Shall I create the folder “") + ask.Name + Lang.T("» in ", "” in ") + folder + "?";
                case FileRequest.Undo: return Lang.T("Rimetto ", "Shall I put ") + name + Lang.T(" in ", " back in ") + folder + "?";
                default: return Lang.T("Apro ", "Shall I open ") + name + "?";
            }
        }

        private void FileAnswer(bool yes)
        {
            var ask = fileAsk;
            fileAsk = null;
            if (ask == null) return;
            string verb = FileVerb(ask.Request.Op);
            if (!yes)
            {
                FileLog(verb, FileLabel(ask), "declined", ask.Why);
                FileNo(Lang.T("Va bene, lascio stare.", "Okay, never mind."), ask.Mcp, ask.Task);
                return;
            }
            if (ask.Why != null) ask.Why.Confirm = "yes";
            if (ask.Request.Op == FileRequest.Run) { CommandStart(ask); return; }
            if (mode == Mode.Observe) { FileNo(Lang.T("In modalità Osserva non tocco i file.", "In Observe mode I don’t touch files."), ask.Mcp, ask.Task); return; }
            FileDo(ask);
        }

        private void FileDo(FileAsk ask)
        {
            string error = null, result = null, text;
            string name = Path.GetFileName(ask.Source);
            switch (ask.Request.Op)
            {
                case FileRequest.Open: case FileRequest.OpenFolder:
                {
                    bool folderOnly = ask.Request.Op == FileRequest.OpenFolder && !Directory.Exists(ask.Source);
                    // 1.12: a picture, a video or a PDF opens in Lucy. Documents to edit stay with the user's own programs.
                    var own = folderOnly || ask.Mcp != null || ask.Task != null || Directory.Exists(ask.Source) ? null : MiniApps.ForFile(ask.Source);
                    if (own != null && !own.Documents && OpenFile(ask.Source))
                    {
                        result = ask.Source;
                        text = Lang.T("Apro «" + name + "».", "Opening “" + name + "”.");
                        break;
                    }
                    // A folder opens in Lucy's file manager, unless she is working for a task or an assistant.
                    var files = ask.Mcp != null || ask.Task != null || !Directory.Exists(ask.Source) ? null : MiniApps.Ready.FirstOrDefault(p => p.Id == "explorer");
                    if (files != null)
                    {
                        ((IMiniHost)this).Run(files.Id, new MiniCommand("show_folder", "folder", ask.Source));
                        result = ask.Source;
                        text = Lang.T("Apro «" + name + "».", "Opening “" + name + "”.");
                        break;
                    }
                    bool runs = !Directory.Exists(ask.Source) && FileSafety.Runs(ask.Source);
                    result = FileOps.Open(ask.Source, folderOnly) ? ask.Source : null;
                    text = result == null ? Lang.T("Non sono riuscita ad aprirlo.", "I couldn’t open it.") :
                           runs ? Lang.T("«" + name + "» è un programma o uno script: per sicurezza non lo avvio, ti mostro la cartella in cui si trova.",
                                         "“" + name + "” is a program or a script: for safety I don’t start it, I’m showing you its folder.") :
                           folderOnly ? Lang.T("Ti apro la cartella di «" + name + "».", "Opening the folder of “" + name + "”.") : Lang.T("Apro «" + name + "».", "Opening “" + name + "”.");
                    break;
                }
                case FileRequest.Move: case FileRequest.Undo:
                    result = FileOps.Move(ask.Source, ask.Folder, ask.Request.Op == FileRequest.Undo ? ask.Name : null, out error);
                    text = Lang.T("Fatto: «", "Done: “") + Path.GetFileName(result ?? "") + Lang.T("» ora è in ", "” is now in ") + Folders.Describe(ask.Folder) + "." +
                           (ask.Request.Op == FileRequest.Move ? Lang.T(" Per rimetterlo dov’era di’ «annulla l’ultimo spostamento».", " To put it back, say “undo the last move”.") : "");
                    break;
                case FileRequest.Copy:
                    result = FileOps.Copy(ask.Source, ask.Folder, out error);
                    text = Lang.T("Fatto: ho copiato «", "Done: I copied “") + name + Lang.T("» in ", "” to ") + Folders.Describe(ask.Folder) +
                           (result != null && Path.GetFileName(result) != name ? Lang.T(" come «", " as “") + Path.GetFileName(result) + Lang.T("»", "”") : "") + ".";
                    break;
                case FileRequest.Rename:
                    result = FileOps.Move(ask.Source, ask.Folder, ask.Name, out error);
                    text = Lang.T("Fatto: ora si chiama «", "Done: it’s now called “") + Path.GetFileName(result ?? "") + Lang.T("».", "”.");
                    break;
                default: // mkdir
                    bool existed = Directory.Exists(Path.Combine(ask.Folder, ask.Name));
                    result = FileOps.Mkdir(ask.Folder, ask.Name, out error);
                    text = existed ? Lang.T("La cartella «" + ask.Name + "» c’è già in ", "The folder “" + ask.Name + "” is already in ") + Folders.Describe(ask.Folder) + "."
                                   : Lang.T("Fatto: ho creato la cartella «", "Done: I created the folder “") + ask.Name + Lang.T("» in ", "” in ") + Folders.Describe(ask.Folder) + ".";
                    break;
            }
            if (ask.Why != null && ask.Why.Confirm.Length == 0) ask.Why.Confirm = "none";
            FileLog(FileVerb(ask.Request.Op), FileLabel(ask), result != null ? "done" : "failed", ask.Why);
            if (result == null) { FileNo(error ?? text, ask.Mcp, ask.Task); return; }
            if (ask.Request.Op == FileRequest.Move || ask.Request.Op == FileRequest.Rename) { undoFrom = ask.Source; undoTo = result; }
            else if (ask.Request.Op == FileRequest.Undo) undoFrom = undoTo = null;
            FileSay(text, null, ask.Mcp, true, MiniJson.Map("path", FileSafety.Relative(result, Profile) ?? result));
            if (ask.Task != null && ask.Task == mission)
            {
                ask.Task.Step = "file " + ask.Request.Op + " " + name;
                StepDone("done");
            }
        }

        // "annulla l'ultimo spostamento": the last move or rename goes back, under its old name when free.
        private void FileUndo(Action<Dictionary<string, object>> mcp)
        {
            if (undoTo == null || (!File.Exists(undoTo) && !Directory.Exists(undoTo)))
            {
                FileNo(Lang.T("Non ho spostamenti da annullare.", "I have no move to undo."), mcp, null);
                return;
            }
            if (mode == Mode.Observe) { FileNo(Lang.T("In modalità Osserva non tocco i file.", "In Observe mode I don’t touch files."), mcp, null); return; }
            var ask = new FileAsk { Request = new FileRequest { Op = FileRequest.Undo }, Source = undoTo, Folder = Path.GetDirectoryName(undoFrom),
                                    Name = Path.GetFileName(undoFrom), Why = StampWhy(), Mcp = mcp };
            if (!Directory.Exists(ask.Folder)) { FileNo(Lang.T("La cartella di prima non c’è più.", "The old folder is gone."), mcp, null); return; }
            FileGate(ask, false);
        }

        // --- commands -----------------------------------------------------------------------------

        private void CommandAsk(string command, Action<Dictionary<string, object>> mcp, Mission task)
        {
            command = (command ?? "").Trim();
            string refusal = !settings.Terminal ?
                Lang.T("I comandi del terminale sono spenti. Se vuoi usarli: tasto destro su Lucy vicino all’orologio → Modalità → Comandi del terminale. Ti chiederò sempre «sì» prima di ogni comando.",
                       "Terminal commands are off. To use them: right-click Lucy near the clock → Mode → Terminal commands. I’ll always ask “yes” before each command.") :
                mode == Mode.Observe ? Lang.T("In modalità Osserva non eseguo comandi.", "In Observe mode I don’t run commands.") :
                commandRun != null ? Lang.T("Sto già eseguendo un comando: aspetta che finisca o premi Ctrl + Alt + X.", "I’m already running a command: wait for it or press Ctrl + Alt + X.") :
                CommandRules.Denied(command) ??
                (CommandRules.Elevated() ? Lang.T("Sono stata avviata come amministratore: per sicurezza non eseguo comandi.", "I was started as administrator: for safety I don’t run commands.") : null);
            var why = StampWhy();
            if (refusal != null)
            {
                if (settings.Terminal && command.Length > 0) FileLog("command", CommandRules.Label(command), "refused", why);
                FileNo(refusal, mcp, task);
                return;
            }
            var ask = new FileAsk { Request = new FileRequest { Op = FileRequest.Run, Command = command }, Why = why, Mcp = mcp, Task = task,
                                    End = DateTime.Now.AddSeconds(FileAnswerSeconds), McpEnd = DateTime.Now.AddSeconds(McpFileSeconds) };
            DropServerQuestion();
            fileAsk = ask;
            FileTimer();
            // Always the user's own yes: also in Act mode, for a task and for an assistant.
            FileSay(Lang.T("Vuoi che esegua questo comando di PowerShell nella tua cartella utente?\n", "Shall I run this PowerShell command in your user folder?\n") + command +
                    Lang.T("\nRispondi «sì» o «no».", "\nAnswer “yes” or “no”."),
                    Lang.T("Vuoi che esegua il comando che ti ho scritto nella chat? Rispondi sì o no.", "Shall I run the command I wrote in the chat? Answer yes or no."), null, true);
        }

        private void CommandStart(FileAsk ask)
        {
            if (!settings.Terminal || commandRun != null) { FileNo(Lang.T("Non posso eseguirlo adesso.", "I can’t run it now."), ask.Mcp, ask.Task); return; }
            commandAsk = ask;
            overlay.Message(Lang.T("TERMINALE", "TERMINAL"), "PowerShell", Lang.T("Eseguo il comando…", "Running the command…"),
                canStop ? Lang.T("Ctrl + Alt + X    ·    Ferma", "Ctrl + Alt + X    ·    Stop") : Lang.T("Ferma dal menu", "Stop from the tray"), CommandRules.Seconds);
            chat.Thinking(true);
            FileTimer();
            commandRun = CommandRun.Start(ask.Request.Command, Profile, delegate(CommandRun run) {
                dispatcher.BeginInvoke(new Action(delegate { CommandDone(ask, run); }));
            });
        }

        private void CommandDone(FileAsk ask, CommandRun run)
        {
            commandRun = null;
            commandAsk = null;
            if (disposed) return;
            bool cut;
            string output = CommandRules.Cap(run.Output, out cut);
            string outcome = run.Killed ? "aborted:cancel" : run.TimedOut ? "timeout" : run.Failed ? "failed" : run.ExitCode == 0 ? "done" : "exit " + run.ExitCode;
            FileLog("command", CommandRules.Label(ask.Request.Command), outcome, ask.Why);
            string head = run.Killed ? Lang.T("Ho fermato il comando.", "I stopped the command.") :
                          run.TimedOut ? Lang.T("Il comando durava più di 60 secondi: l’ho fermato.", "The command took more than 60 seconds: I stopped it.") :
                          run.Failed ? Lang.T("Non sono riuscita ad avviare PowerShell.", "I couldn’t start PowerShell.") :
                          Lang.T("Comando finito, codice di uscita ", "Command finished, exit code ") + run.ExitCode + ".";
            string text = head + (output.Length > 0 ? "\n" + output : run.Failed || run.Killed ? "" : Lang.T("\n(nessun output)", "\n(no output)")) +
                          (cut ? Lang.T("\n… (output tagliato a 4 KB)", "\n… (output cut at 4 KB)") : "");
            bool ok = !run.Killed && !run.Failed && !run.TimedOut;
            FileSay(text, ok ? (run.ExitCode == 0 ? Lang.T("Fatto: il risultato è nella chat.", "Done: the result is in the chat.") : Lang.T("Il comando ha dato un errore: guarda la chat.", "The command reported an error: see the chat.")) : head,
                    ask.Mcp, ok, MiniJson.Map("exit_code", run.ExitCode, "output", output, "truncated", cut, "timed_out", run.TimedOut));
            if (ask.Task != null && ask.Task == mission)
            {
                if (!ok) { EndMission(null); return; }
                ask.Task.Step = "ran a command";
                StepDone("exit code " + run.ExitCode);
            }
        }

        // Ctrl + Alt + X.
        private void StopCommand()
        {
            if (commandRun != null) commandRun.Kill();
        }

        // --- the yes, the clock, the log ----------------------------------------------------------

        private void DropFileQuestion()
        {
            var ask = fileAsk;
            fileAsk = null;
            if (ask != null && ask.Mcp != null) ask.Mcp(McpHost.Error("Cancelled by the user."));
        }

        private void FileTimer()
        {
            if (fileTimer == null)
            {
                fileTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                fileTimer.Tick += delegate { FileTick(); };
            }
            fileTimer.Start();
        }

        private void FileTick()
        {
            var now = DateTime.Now;
            var ask = fileAsk;
            if (ask != null && now > ask.End)
            {
                fileAsk = null;
                FileLog(FileVerb(ask.Request.Op), FileLabel(ask), "expired", ask.Why);
                if (ask.Mcp != null) ask.Mcp(McpHost.Error("The user did not confirm in time."));
                overlay.Message("LUCY", app, Lang.T("Nessuna conferma: lascio stare.", "No confirmation, so I left it."), "", 4);
                if (ask.Task != null && ask.Task == mission) EndMission(null);
            }
            // An assistant gets an answer before its call times out; the result still comes in the chat.
            var running = commandAsk;
            if (running != null && running.Mcp != null && now > running.McpEnd)
            {
                running.Mcp(McpHost.Ok("The command is still running; Lucy will show the result to the user in the chat."));
                running.Mcp = null;
            }
            if (fileAsk == null && commandAsk == null) fileTimer.Stop();
        }

        private static string FileVerb(string op)
        {
            switch (op)
            {
                case FileRequest.Run: return "command";
                case FileRequest.OpenFolder: return "fileopen";
                default: return "file" + op;
            }
        }

        private static string FileLabel(FileAsk ask)
        {
            if (ask.Request.Op == FileRequest.Run) return CommandRules.Label(ask.Request.Command);
            if (ask.Request.Op == FileRequest.Mkdir) return ask.Name;
            return Path.GetFileName(ask.Source) + (ask.Request.Op == FileRequest.Rename ? " -> " + ask.Name : "");
        }

        // One actions.log line: names only, like "move preventivo.pdf done".
        private void FileLog(string verb, string name, string outcome, Reason why)
        {
            ActionLog.Append(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) + "\t" + Actions.Key(mode) +
                "\t" + verb + "\t\t" + Memory.Field(name, 100).Replace('\t', ' ') + "\t" + outcome + Why.Fields(why));
        }

        // --- MCP and tasks ------------------------------------------------------------------------

        private void FilesMcp(string tool, IDictionary<string, object> args, Action<Dictionary<string, object>> reply)
        {
            string text = (MiniJson.Str(args, tool == "run_command" ? "command" : tool == "find_files" ? "query" : "path") ?? "").Trim();
            if (text.Length > (tool == "run_command" ? CommandRules.MaxLength : FileWords.MaxName * 2)) { reply(McpHost.Error("Too long.")); return; }
            External(tool == "run_command" ? Lang.T("Chiede di eseguire un comando", "Asks to run a command") : Memory.Field(text, 60));
            if (tool == "run_command") { CommandAsk(text, reply, null); return; }
            if (tool == "find_files")
            {
                string kind = MiniJson.Str(args, "kind") ?? "";
                if (kind == "any") kind = "";
                object recent;
                bool isRecent = args.TryGetValue("recent", out recent) && recent is bool && (bool)recent;
                if (text.Length == 0 && !isRecent) { reply(McpHost.Error("Give a query, or recent: true.")); return; }
                FileFind(new FileRequest { Op = FileRequest.Find, Name = text, Kind = kind, Recent = isRecent }, reply, null);
                return;
            }
            string action = MiniJson.Str(args, "action") ?? "";
            string to = (MiniJson.Str(args, "to") ?? "").Trim();
            if (Array.IndexOf(new[] { "open", "move", "copy", "rename", "mkdir" }, action) < 0 || text.Length == 0 ||
                (action != "open" && action != "mkdir" && to.Length == 0)) { reply(McpHost.Error("Unknown action or missing path/to.")); return; }
            FileStart(new FileRequest { Op = action, Name = text, Dest = to }, reply, null, false);
        }

        // A task step from the model: {"action":"files","request":"…"} or {"action":"run","command":"…"}.
        private void FilePlan(string action, Dictionary<string, string> plan, string say, bool step)
        {
            string value;
            if (!step || mission == null) { Reply(NotUnderstood()); return; }
            var task = mission;
            chat.Add(false, say);
            if (action == "run" && plan.TryGetValue("command", out value)) { task.Step = "asked to run a command"; CommandAsk(value, null, task); return; }
            var request = action == "files" && plan.TryGetValue("request", out value) ? FileWords.Parse(value) : null;
            if (request == null || !request.ForTask) { EndMission(null); Reply(NotUnderstood()); return; }
            bool mayAct = !Unsure(plan) && mode != Mode.Observe && (task.Hands || (mode == Mode.Act && ponderingAct));
            FileStart(request, null, task, mayAct);
        }
    }
}
