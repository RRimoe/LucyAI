using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.2 files: find, open, move, copy and rename files and create folders in the user's own folders,
    // by fixed phrases (no model needed), by a task's "files" step and by MCP. Never delete, never
    // overwrite: a name already taken gets " (2)", " (3)"… (DownloadRules.Numbered). Only inside the
    // user's profile (and OneDrive), never AppData or dot folders.
    internal sealed class FileRequest
    {
        internal const string Find = "find", Open = "open", OpenFolder = "open-folder", Move = "move", Copy = "copy",
            Rename = "rename", Mkdir = "mkdir", Undo = "undo", Delete = "delete", Run = "run", TerminalOn = "terminal-on", TerminalOff = "terminal-off";
        internal string Op = "";
        internal string Name = "";   // The file or folder as said ("preventivo.pdf"), or "#1".."#5", "#-1" for a result of the last search.
        internal string Dest = "";   // move, copy, mkdir: the folder as said ("Documenti", "cartella Fatture"); rename: the new name.
        internal string Kind = "";   // "", image, pdf, video, audio, folder, sheet, word, slides.
        internal bool Recent;
        internal string Command = ""; // run: as written.

        // Steps a task (the model) may ask for: never undo, delete, commands or the terminal switch.
        internal bool ForTask { get { return Op == Find || Op == Open || Op == OpenFolder || Op == Move || Op == Copy || Op == Rename || Op == Mkdir; } }
        internal bool Changes { get { return Op == Move || Op == Copy || Op == Rename || Op == Mkdir; } }
    }

    internal static class FileWords
    {
        internal const int MaxName = 120;
        private const RegexOptions Raw = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string Art = @"(?:il|lo|la|l|i|gli|le|un|una|uno|the|my|a|an|mio|mia|miei|mie|questo|questa|quel|quella|this|that)";
        private const string Ord = @"(?<n>primo|prima|secondo|seconda|terzo|terza|quarto|quarta|quinto|quinta|ultimo|ultima|first|second|third|fourth|fifth|last)";
        private const string Recentness = @"(?:recenti|recente|recent|ultimi|ultime|latest|newest)";

        // Spoken nouns and the kind of file they mean ("" any file).
        private static readonly string[][] Nouns = {
            new[] { "", "file", "files", "documento", "documenti", "document", "documents" },
            new[] { "image", "foto", "fotografia", "fotografie", "immagine", "immagini", "photo", "photos", "picture", "pictures", "image", "images" },
            new[] { "pdf", "pdf", "file pdf" },
            new[] { "video", "video", "videos", "filmato", "filmati" },
            new[] { "audio", "canzone", "canzoni", "musica", "brano", "song", "songs", "music", "audio" },
            new[] { "folder", "cartella", "cartelle", "folder", "folders" },
            // App names alone ("apri Excel") stay apps: only with a file word.
            new[] { "sheet", "foglio excel", "fogli excel", "file excel", "foglio di calcolo", "spreadsheet", "spreadsheets", "excel file" },
            new[] { "word", "documento word", "file word", "word document", "word file" },
            new[] { "slides", "presentazione", "presentazioni", "file powerpoint", "presentation", "presentations", "powerpoint file" }
        };
        private static readonly string NounPattern = BuildNouns();

        private static string BuildNouns()
        {
            var words = new List<string>();
            foreach (var group in Nouns) for (int i = 1; i < group.Length; i++) words.Add(Regex.Escape(group[i]).Replace(@"\ ", " "));
            words.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); }); // Longest first: "documento word" before "documento".
            return "(?:" + String.Join("|", words.ToArray()) + ")";
        }

        internal static string KindOf(string noun)
        {
            foreach (var group in Nouns) for (int i = 1; i < group.Length; i++) if (group[i] == noun) return group[0];
            return "";
        }

        private static readonly Regex Lead = new Regex(@"^\W*(?:(?:ehi|ciao|hey|ok|okay)\W+)?(?:lucy|luci|lusi)\b\W*", Raw);
        private static readonly Regex Please = new Regex(@"^(?:per favore|please|puoi|potresti|can you|could you)\s+|\s+(?:per favore|please)$", Raw);
        private static readonly Regex RunCommand = new Regex(@"^(?:esegui|lancia|run|execute)(?:\s+(?:il|questo|un|the|this|a))?\s+(?:comando|command)(?:\s+(?:powershell|del terminale|nel terminale|in the terminal))?(?:\s*:\s*|\s+|$)(?<c>.*)$", Raw | RegexOptions.Singleline);
        private static readonly Regex TerminalOn = new Regex(@"^(?:attiva|accendi|abilita|turn on|enable|switch on)(?: (?:i|il|the))? (?:comandi del terminale|comandi powershell|terminale|terminal commands|terminal|powershell commands)$");
        private static readonly Regex TerminalOff = new Regex(@"^(?:disattiva|spegni|disabilita|turn off|disable|switch off)(?: (?:i|il|the))? (?:comandi del terminale|comandi powershell|terminale|terminal commands|terminal|powershell commands)$");
        private static readonly Regex UndoMove = new Regex(@"^(?:(?:annulla|disfa|undo)(?: (?:l ultimo|l ultima|lo|la|il|the last|the|last|my last))? (?:spostamento|rinomina|move|rename|file move)|" +
            @"(?:rimetti|riporta) (?:a posto|indietro|com era|dov era)(?: (?:il|la|lo) (?:file|cartella))?|put it back|undo that|move it back)$");
        private static readonly Regex DeleteFile = new Regex(@"^(?:cancella(?:mi)?|elimina(?:mi)?|rimuovi|butta(?: via)?|cestina|delete|remove|erase|trash)(?: " + Art + @")? " +
            @"(?:file|files|cartella|cartelle|foto|documento|documenti|folder|folders|photo|photos|picture|document|documents|pdf)\b");
        private static readonly Regex FindVerb = new Regex(@"^(?:trova(?:mi)?|cerca(?:mi)?|dov e|dove e|dove sta|dove stanno|dove sono|dove si trova|dove ho messo|dove ho salvato|mostrami|fammi vedere|elenca|" +
            @"where is|where s|where are|where did i put|where did i save|find(?: me)?|search for|look for|locate|show me|list)(?: (?:tutti|tutte|all))?(?: " + Art + @")?(?: (?<r>" + Recentness + @"))? " +
            @"(?<noun>" + NounPattern + @")(?: (?<name>.+))?$");
        private static readonly Regex RecentOnly = new Regex(@"^(?:(?:mostrami|elenca|show me|list) )?(?:(?:i|the|my) )?(?:(?:file|documenti) (?:recenti|recente)|(?:recent|latest) (?:files|documents))$");
        private static readonly Regex OpenIt = new Regex(@"^(?:aprilo|aprila|aprili|aprile|apri quello|apri questo|apri quel file|open it|open that|open that one|open this one)$");
        private static readonly Regex OpenNth = new Regex(@"^(?:apri|aprimi|open)(?: (?:il|la|lo|l|the))? " + Ord + @"(?: (?:file|one|foto|documento|cartella|risultato|result|photo|folder))?$");
        private static readonly Regex OpenItsFolder = new Regex(@"^(?:apri|aprimi|mostrami|open|show me)(?: (?:la|the|its))? (?:sua )?(?:cartella|folder)(?: (?:che lo contiene|che la contiene|dove si trova|del primo|del file|containing it|where it is|of the first one))?$");
        private static readonly Regex OpenNamed = new Regex(@"^(?:apri|aprimi|open)(?: " + Art + @")? (?<noun>" + NounPattern + @")(?: (?:chiamato|chiamata|di nome|named|called))? (?<name>.+)$");
        private static readonly Regex OpenPlace = new Regex(@"^(?:apri|aprimi|open)(?: (?:i|la|il|the|my))? (?<name>documenti|documents|download|downloads|scaricati|desktop|scrivania)$");
        private static readonly Regex MoveVerb = new Regex(@"^(?<v>sposta|muovi|metti|move|put|copia|duplica|copy|duplicate)(?<it>lo|la|li|le|mi)?(?:\s+(?<rest>.+))?$", Raw | RegexOptions.Singleline);
        private static readonly Regex RenameVerb = new Regex(@"^(?:rinomina(?<it>lo|la)?|rename|cambia (?:il )?nome (?:a|al|alla|all'|del|della|di)|change the name of)(?:\s+(?<rest>.+))?$", Raw | RegexOptions.Singleline);
        private static readonly Regex MkdirVerb = new Regex(@"^(?:(?:crea(?:mi)?|fai|fammi|create|make)(?:\s+(?:una|un|la|a|an|the))?(?:\s+(?:nuova|new))?|nuova|new)\s+(?:cartella|folder)\s+(?<rest>.+)$", Raw | RegexOptions.Singleline);
        private static readonly Regex Link = new Regex(@"\s+(?:dentro a|dentro|nella|nelle|nello|negli|nei|nel|sulla|sullo|sui|sul|su|in|into|onto|on|to)\s+", Raw);
        private static readonly Regex RenameLink = new Regex(@"\s+(?:in|come|con|to|as|into)\s+", Raw);
        private static readonly Regex Called = new Regex(@"^(?:chiamata|chiamato|di nome|dal nome|col nome|con il nome|named|called)\s+", Raw);
        private static readonly Regex Linking = new Regex(@"^(?:(?:del|della|dello|dei|delle|degli|di|d|chiamato|chiamata|chiamati|di nome|dal nome|col nome|con nome|che si chiama|named|called|of|about|from|with the name)\s+)+");
        private static readonly Regex Online = new Regex(@"\b(?:su internet|sul web|online|on the web|on the internet|on google|su google|in rete)$");

        // null when the words are not about files.
        internal static FileRequest Parse(string text)
        {
            string raw = Please.Replace(Lead.Replace((text ?? "").Trim(), ""), "").Trim();
            var run = RunCommand.Match(raw);
            if (run.Success) return new FileRequest { Op = FileRequest.Run, Command = Unquote(run.Groups["c"].Value.Trim()) };
            raw = Unquote(raw.TrimEnd('.', '!', '?', ' ', '\t'));
            string s = Intent.Normalize(raw);
            if (s.Length == 0) return null;
            if (TerminalOn.IsMatch(s)) return new FileRequest { Op = FileRequest.TerminalOn };
            if (TerminalOff.IsMatch(s)) return new FileRequest { Op = FileRequest.TerminalOff };
            if (UndoMove.IsMatch(s)) return new FileRequest { Op = FileRequest.Undo };
            if (DeleteFile.IsMatch(s)) return new FileRequest { Op = FileRequest.Delete };
            if (RecentOnly.IsMatch(s)) return new FileRequest { Op = FileRequest.Find, Recent = true };
            var match = FindVerb.Match(s);
            if (match.Success)
            {
                string kind = KindOf(match.Groups["noun"].Value);
                string name = match.Groups["name"].Value;
                bool recent = match.Groups["r"].Success;
                var tail = Regex.Match(name, @"(?:^| )" + Recentness + "$");
                if (tail.Success) { recent = true; name = name.Substring(0, tail.Index); }
                name = Linking.Replace(name.Trim(), "").Trim();
                if (Online.IsMatch(name)) return null; // "cerca foto del mare su internet": a web search, not a file.
                // "dov'è il file" or "trova la cartella" alone is a control or a menu, not a file.
                // "mostrami le foto" lists the newest pictures; a name or "recenti" is needed for anything else.
                if (name.Length == 0 && !recent && kind != "image" && kind != "pdf" && kind != "video" && kind != "audio") return null;
                return new FileRequest { Op = FileRequest.Find, Name = Clip(name), Kind = kind, Recent = recent };
            }
            if (OpenIt.IsMatch(s)) return new FileRequest { Op = FileRequest.Open, Name = "#1" };
            match = OpenNth.Match(s);
            if (match.Success) return new FileRequest { Op = FileRequest.Open, Name = "#" + Nth(match.Groups["n"].Value) };
            if (OpenItsFolder.IsMatch(s)) return new FileRequest { Op = FileRequest.OpenFolder, Name = "#1" };
            match = OpenPlace.Match(s);
            if (match.Success) return new FileRequest { Op = FileRequest.Open, Name = match.Groups["name"].Value, Kind = "folder" };
            match = OpenNamed.Match(s);
            if (match.Success)
            {
                string name = Linking.Replace(match.Groups["name"].Value, "").Trim();
                if (name.Length == 0) return null;
                return new FileRequest { Op = FileRequest.Open, Name = Clip(Reference(name) ?? RawName(raw, name)), Kind = KindOf(match.Groups["noun"].Value) };
            }
            return Changing(raw);
        }

        // Move, copy, rename, new folder: names as written, so "Preventivo.pdf" and "Fatture 2025" keep their form.
        private static FileRequest Changing(string raw)
        {
            var match = MoveVerb.Match(raw);
            if (match.Success)
            {
                string verb = match.Groups["v"].Value.ToLowerInvariant();
                string op = verb.StartsWith("cop", StringComparison.Ordinal) || verb == "duplica" || verb == "duplicate" ? FileRequest.Copy : FileRequest.Move;
                string rest = match.Groups["rest"].Value.Trim(), source, dest;
                if (match.Groups["it"].Success && match.Groups["it"].Value.ToLowerInvariant() != "mi")
                {
                    // "spostalo in Documenti": the last result.
                    var lead = Regex.Match(rest, @"^(?:dentro a|dentro|nella|nelle|nello|negli|nei|nel|sulla|sullo|sui|sul|su|in|into|onto|on|to)\s+(?<d>.+)$", Raw);
                    if (!lead.Success || !LooksLikeFolder(lead.Groups["d"].Value)) return null;
                    return new FileRequest { Op = op, Name = "#1", Dest = Clip(lead.Groups["d"].Value.Trim()) };
                }
                if (!SplitDest(rest, out source, out dest)) return null;
                string kind;
                source = Subject(source, out kind);
                return new FileRequest { Op = op, Name = Clip(source.Length == 0 ? "#1" : source), Dest = Clip(dest), Kind = kind };
            }
            match = RenameVerb.Match(raw);
            if (match.Success)
            {
                string rest = match.Groups["rest"].Value.Trim();
                string source = "#1", name;
                var lead = Regex.Match(rest, @"^(?:in|come|to|as)\s+(?<n>.+)$", Raw);
                if (match.Groups["it"].Success || lead.Success) name = lead.Success ? lead.Groups["n"].Value : rest;
                else
                {
                    var split = RenameLink.Match(rest);
                    if (!split.Success) return null;
                    string kind, said = rest.Substring(0, split.Index).Trim();
                    // Only what is clearly a file: "rinomina il foglio in Gennaio" is a sheet in Excel.
                    if (!Regex.IsMatch(said, @"\.[A-Za-z0-9]{1,5}$") && !Regex.IsMatch(said, @"^(?:" + Art + @"\s+|l')?" + NounPattern + @"\b", Raw) &&
                        Reference(Intent.Normalize(said)) == null) return null;
                    source = Subject(said, out kind);
                    if (source.Length == 0) source = "#1";
                    name = rest.Substring(split.Index + split.Length);
                }
                name = Unquote(name.Trim());
                if (name.Length == 0) return null;
                return new FileRequest { Op = FileRequest.Rename, Name = Clip(source), Dest = Clip(name) };
            }
            match = MkdirVerb.Match(raw);
            if (match.Success)
            {
                string rest = match.Groups["rest"].Value.Trim(), name = rest, dest = "";
                if (Regex.IsMatch(rest, @"^(?:di lavoro|excel|di excel)\b", Raw)) return null; // An Excel workbook (Background.cs).
                // "crea una cartella sul Desktop chiamata Fatture".
                var first = Regex.Match(rest, @"^(?:in|nella|nei|nel|sul|sulla|su|on|in|to)\s+(?<d>.+?)\s+(?:chiamata|di nome|dal nome|named|called)\s+(?<n>.+)$", Raw);
                if (first.Success && LooksLikeFolder(first.Groups["d"].Value)) { name = first.Groups["n"].Value; dest = first.Groups["d"].Value; }
                else
                {
                    string left, right;
                    if (SplitDest(rest, out left, out right)) { name = left; dest = right; }
                    name = Called.Replace(name.Trim(), "");
                }
                name = Unquote(name.Trim());
                if (name.Length == 0) return null;
                return new FileRequest { Op = FileRequest.Mkdir, Name = Clip(name), Dest = Clip(dest.Trim()) };
            }
            return null;
        }

        // The rightmost "in/su/to …" whose right side names a folder: "sposta foto in montagna in Documenti".
        internal static bool SplitDest(string rest, out string source, out string dest)
        {
            source = dest = "";
            var links = Link.Matches(rest ?? "");
            for (int i = links.Count - 1; i >= 0; i--)
            {
                string right = rest.Substring(links[i].Index + links[i].Length).Trim();
                if (!LooksLikeFolder(right)) continue;
                source = rest.Substring(0, links[i].Index).Trim();
                dest = right;
                return true;
            }
            return false;
        }

        // Known folders, "cartella X", "the X folder" and typed paths. Anything else is not about files.
        internal static bool LooksLikeFolder(string words)
        {
            string text = (words ?? "").Trim();
            if (text.IndexOf('\\') >= 0 || text.IndexOf('/') >= 0 || Regex.IsMatch(text, @"^[A-Za-z]:")) return true;
            string s = Intent.Normalize(text);
            return Folders.KeyOf(s) != null || Regex.IsMatch(s, @"^(?:" + Art + @" )?(?:cartella|folder) \S") || Regex.IsMatch(s, @"\S (?:folder|cartella)$");
        }

        // "il file Preventivo.pdf" -> "Preventivo.pdf" (kind ""), "la foto del mare" -> "mare" (image), "lo"/"it" -> "#1".
        internal static string Subject(string words, out string kind)
        {
            kind = "";
            string text = Unquote((words ?? "").Trim());
            string reference = Reference(Intent.Normalize(text));
            if (reference != null) return reference;
            var match = Regex.Match(text, @"^(?:" + Art + @"\s+|l')?(?<noun>" + NounPattern + @")(?:\s+|$)", Raw);
            if (match.Success)
            {
                kind = KindOf(match.Groups["noun"].Value.ToLowerInvariant());
                text = text.Substring(match.Length);
                text = Regex.Replace(text, @"^(?:(?:del|della|dello|dei|delle|di|chiamato|chiamata|di nome|named|called|of)\s+)+", "", Raw);
            }
            else text = Regex.Replace(text, @"^(?:" + Art + @"\s+|l')", "", Raw);
            string again = Reference(Intent.Normalize(text));
            return again ?? text.Trim();
        }

        // "il primo", "lo", "it", "the second one": a result of the last search ("#1", "#-1" for the last).
        private static string Reference(string s)
        {
            if (Regex.IsMatch(s, @"^(?:lo|la|li|le|it|this|that|questo|questa|quello|quella|this one|that one|this file|that file|questo file|quel file)$")) return "#1";
            var match = Regex.Match(s, @"^(?:il |la |lo |l |the )?" + Ord + @"(?: (?:file|one|foto|documento|cartella|risultato|result|photo|folder))?$");
            return match.Success ? "#" + Nth(match.Groups["n"].Value) : null;
        }

        private static int Nth(string word)
        {
            switch (word)
            {
                case "primo": case "prima": case "first": return 1;
                case "secondo": case "seconda": case "second": return 2;
                case "terzo": case "terza": case "third": return 3;
                case "quarto": case "quarta": case "fourth": return 4;
                case "quinto": case "quinta": case "fifth": return 5;
                default: return -1; // ultimo, last
            }
        }

        // The words as written for a normalized tail ("apri il file Preventivo.pdf" -> "Preventivo.pdf").
        private static string RawName(string raw, string normalized)
        {
            string[] words = raw.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
                if (Intent.Normalize(String.Join(" ", words, i, words.Length - i)) == normalized) return String.Join(" ", words, i, words.Length - i);
            return normalized;
        }

        internal static string Unquote(string text)
        {
            text = (text ?? "").Trim();
            foreach (var pair in new[] { "«»", "“”", "\"\"", "''", "‘’", "``" })
                if (text.Length >= 2 && text[0] == pair[0] && text[text.Length - 1] == pair[1]) return text.Substring(1, text.Length - 2).Trim();
            return text;
        }

        private static string Clip(string text)
        {
            text = (text ?? "").Trim();
            return text.Length > MaxName ? text.Substring(0, MaxName).Trim() : text;
        }
    }

    // The user's usual folders. Names are matched on Intent.Normalize'd words.
    internal static class Folders
    {
        private static readonly string[][] Words = {
            new[] { "desktop", "desktop", "scrivania", "sulla scrivania" },
            new[] { "documents", "documenti", "documents", "i miei documenti", "my documents", "cartella documenti", "documents folder" },
            new[] { "downloads", "download", "downloads", "scaricati", "scaricamenti", "cartella download", "downloads folder" },
            new[] { "pictures", "immagini", "pictures", "photos", "cartella immagini", "pictures folder" },
            new[] { "music", "musica", "music", "cartella musica", "music folder" },
            new[] { "videos", "video", "videos", "cartella video", "videos folder" },
            new[] { "onedrive", "onedrive", "one drive" }
        };

        internal static string KeyOf(string words)
        {
            string s = Regex.Replace(Intent.Normalize(words), @"^(?:(?:il|la|lo|l|i|gli|le|the|my|mia|mio|miei|mie) )+", "");
            foreach (var group in Words) for (int i = 1; i < group.Length; i++) if (group[i] == s) return group[0];
            return null;
        }

        internal static string Label(string key)
        {
            switch (key)
            {
                case "desktop": return "Desktop";
                case "documents": return Lang.T("Documenti", "Documents");
                case "downloads": return "Download";
                case "pictures": return Lang.T("Immagini", "Pictures");
                case "music": return Lang.T("Musica", "Music");
                case "videos": return Lang.T("Video", "Videos");
                case "onedrive": return "OneDrive";
                default: return key;
            }
        }

        // Known folder paths through the shell's known-folder lookups (moved folders included).
        internal static string PathOf(string key)
        {
            switch (key)
            {
                case "desktop": return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                case "documents": return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                case "downloads": return SensorNative.Downloads();
                case "pictures": return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                case "music": return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
                case "videos": return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                case "onedrive": return OneDrive().Count > 0 ? OneDrive()[0] : null;
                default: return null;
            }
        }

        internal static List<string> OneDrive()
        {
            var list = new List<string>();
            foreach (string name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            {
                string path = Environment.GetEnvironmentVariable(name);
                if (!String.IsNullOrEmpty(path) && Directory.Exists(path) && !list.Exists(delegate(string p) { return String.Equals(p, path, StringComparison.OrdinalIgnoreCase); })) list.Add(path);
            }
            return list;
        }

        // Where a search looks, in this order.
        internal static List<string> Roots()
        {
            var roots = new List<string>();
            foreach (string key in new[] { "desktop", "documents", "downloads", "pictures", "music", "videos" })
            {
                string path = PathOf(key);
                if (!String.IsNullOrEmpty(path) && Directory.Exists(path)) roots.Add(path);
            }
            roots.AddRange(OneDrive());
            return roots;
        }

        // "Documenti" for Documents itself, "Documenti\Lavoro" below it; the folder's own name elsewhere.
        internal static string Describe(string folder)
        {
            foreach (string key in new[] { "desktop", "documents", "downloads", "pictures", "music", "videos", "onedrive" })
            {
                string root = PathOf(key);
                if (String.IsNullOrEmpty(root)) continue;
                string relative = FileSafety.Relative(folder, root);
                if (relative != null) return relative.Length == 0 ? Label(key) : Label(key) + "\\" + relative;
            }
            return Path.GetFileName(folder.TrimEnd('\\', '/'));
        }
    }

    internal static class FileSafety
    {
        // Opened only by showing them in their folder: anything that runs code when "opened".
        private static readonly string[] Runnable = {
            ".exe", ".msi", ".msp", ".bat", ".cmd", ".com", ".scr", ".pif", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
            ".hta", ".lnk", ".url", ".cpl", ".msc", ".jar", ".reg", ".inf", ".appref-ms", ".application", ".msix", ".msixbundle", ".appx",
            ".appxbundle", ".library-ms", ".settingcontent-ms", ".scf", ".xll", ".iso", ".img", ".vhd", ".vhdx", ".diagcab", ".gadget", ".chm"
        };

        internal static bool Runs(string path)
        {
            string ext;
            try { ext = Path.GetExtension(path ?? "").ToLowerInvariant(); }
            catch (ArgumentException) { return true; }
            return Array.IndexOf(Runnable, ext) >= 0;
        }

        // The path below root ("" for root itself), or null when it is not inside root.
        internal static string Relative(string path, string root)
        {
            if (String.IsNullOrEmpty(path) || String.IsNullOrEmpty(root)) return null;
            string p = path.TrimEnd('\\', '/'), r = root.TrimEnd('\\', '/');
            if (String.Equals(p, r, StringComparison.OrdinalIgnoreCase)) return "";
            if (p.Length > r.Length + 1 && p.StartsWith(r, StringComparison.OrdinalIgnoreCase) && (p[r.Length] == '\\' || p[r.Length] == '/'))
                return p.Substring(r.Length + 1);
            return null;
        }

        // A path from the user, a search or an assistant: the full path when Lucy may touch it, else null
        // and a sentence. Inside the profile or OneDrive only; never AppData, dot folders (.ssh…), the
        // profile's own files (NTUSER…), network or device paths, wildcards, "..", or alternate streams.
        internal static string Allowed(string path, string profile, IList<string> extra, out string error)
        {
            error = null;
            path = (path ?? "").Trim().Trim('"');
            if (path.Length == 0) { error = Lang.T("Manca il nome del file.", "The file name is missing."); return null; }
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) || path.IndexOf(':', Math.Min(2, path.Length)) >= 0 ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOf('*') >= 0 || path.IndexOf('?') >= 0)
            { error = Lang.T("Questo percorso non è valido.", "That path isn’t valid."); return null; }
            foreach (string part in path.Split('\\', '/'))
                if (part == "..") { error = Lang.T("Non seguo percorsi con «..».", "I don’t follow paths with “..”."); return null; }
            string full;
            try { full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(profile, path)).TrimEnd('\\', '/'); }
            catch (Exception) { error = Lang.T("Questo percorso non è valido.", "That path isn’t valid."); return null; }
            string inside = Relative(full, profile);
            if (inside == null && extra != null)
                foreach (string root in extra) if ((inside = Relative(full, root)) != null) break;
            if (inside == null) { error = Lang.T("Lavoro solo sui file nella tua cartella utente.", "I only work on files in your user folder."); return null; }
            string[] parts = inside.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && String.Equals(parts[0], "AppData", StringComparison.OrdinalIgnoreCase))
            { error = Lang.T("Non tocco i file delle app in AppData.", "I don’t touch app files in AppData."); return null; }
            foreach (string part in parts)
                if (part.StartsWith(".", StringComparison.Ordinal) || part.TrimEnd().EndsWith(".", StringComparison.Ordinal))
                { error = Lang.T("Non tocco le cartelle nascoste e di configurazione.", "I don’t touch hidden and configuration folders."); return null; }
            if (parts.Length == 1 && Relative(full, profile) != null && parts[0].StartsWith("ntuser", StringComparison.OrdinalIgnoreCase))
            { error = Lang.T("Quello è un file di sistema.", "That is a system file."); return null; }
            return full;
        }

        // The profile, a known folder or a OneDrive root: these stay where they are.
        internal static bool IsRoot(string path, string profile, IList<string> roots)
        {
            if (Relative(path, profile) == "") return true;
            foreach (string root in roots ?? new string[0]) if (Relative(path, root) == "") return true;
            return false;
        }

        // A new name for rename and new folders: no path, no reserved names; the old extension kept
        // when the new name has none ("rinomina preventivo.pdf in offerta" -> offerta.pdf).
        internal static string NewName(string spoken, string oldName, bool folder)
        {
            string name = Places.SafeName(spoken);
            if (name.Length == 0 || name.StartsWith(".", StringComparison.Ordinal)) return null;
            string ext = folder ? "" : Path.GetExtension(oldName ?? "");
            if (ext.Length > 0 && Path.GetExtension(name).Length == 0) name += ext;
            if (!folder && Runs(name) && !Runs(oldName ?? "")) return null; // Never turn a document into something that runs.
            return name;
        }
    }

    internal static class FileSearch
    {
        internal const int MaxDepth = 6, MaxEntries = 30000, MaxResults = 50, Show = 5;
        internal static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(4);
        internal static readonly TimeSpan RecentDays = TimeSpan.FromDays(30);
        private static readonly Dictionary<string, string[]> Extensions = new Dictionary<string, string[]> {
            { "image", new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".bmp", ".tif", ".tiff" } },
            { "pdf", new[] { ".pdf" } },
            { "video", new[] { ".mp4", ".mov", ".avi", ".mkv", ".wmv", ".m4v", ".webm" } },
            { "audio", new[] { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".wma" } },
            { "sheet", new[] { ".xlsx", ".xlsm", ".xls", ".csv", ".ods" } },
            { "word", new[] { ".doc", ".docx", ".odt", ".rtf" } },
            { "slides", new[] { ".ppt", ".pptx", ".odp" } }
        };
        private static readonly HashSet<string> Small = new HashSet<string>(StringComparer.Ordinal) {
            "il", "lo", "la", "l", "i", "gli", "le", "di", "del", "della", "dei", "delle", "al", "alla", "a", "in", "e", "con", "per", "su",
            "the", "of", "a", "an", "and", "at", "to", "with", "for", "on"
        };

        // The words a name is matched on, and the extension when the user said one ("preventivo pdf").
        internal static string[] Words(string spoken, ref string ext)
        {
            string s = Intent.Normalize(spoken);
            var words = new List<string>(s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (words.Count > 1 && Regex.IsMatch(words[words.Count - 1], "^(?:pdf|docx?|xlsx?|xlsm|csv|pptx?|txt|jpe?g|png|gif|heic|mp3|mp4|mov|zip|odt|ods|rtf)$"))
            {
                ext = "." + words[words.Count - 1];
                words.RemoveAt(words.Count - 1);
            }
            var content = words.FindAll(delegate(string w) { return !Small.Contains(w); });
            return (content.Count > 0 ? content : words).ToArray();
        }

        // Does a file or folder name match? exact: the whole name; otherwise every word starts a word of the name.
        internal static int Score(string fileName, string[] words, bool folder)
        {
            if (words.Length == 0) return 1;
            string plain = Intent.Normalize(folder ? fileName : Path.GetFileNameWithoutExtension(fileName));
            if (plain == String.Join(" ", words)) return 3;
            string padded = " " + plain + " ";
            if (Array.TrueForAll(words, delegate(string w) { return padded.Contains(" " + w); })) return 2;
            // Names written together ("preventivoMario2025") still match when every word is inside.
            string joined = plain.Replace(" ", "");
            return Array.TrueForAll(words, delegate(string w) { return w.Length >= 3 && joined.Contains(w); }) ? 1 : 0;
        }

        internal static bool KindFits(string path, string kind, string ext)
        {
            string actual = Path.GetExtension(path).ToLowerInvariant();
            if (!String.IsNullOrEmpty(ext)) return actual == ext || (ext == ".jpg" && actual == ".jpeg");
            string[] allowed;
            return String.IsNullOrEmpty(kind) || !Extensions.TryGetValue(kind, out allowed) || Array.IndexOf(allowed, actual) >= 0;
        }

        // Breadth first through the roots (no hidden, system, dot or linked folders), best matches first;
        // "recent": changed in the last 30 days, newest first. Bounded in depth, entries and time.
        // best: only the best-scoring names (to pick one file by name).
        internal static List<string> Find(string name, string kind, bool recent, IList<string> roots, DateTime nowUtc, bool best)
        {
            string ext = null;
            string[] words = Words(name, ref ext);
            bool folders = kind == "folder";
            var hits = new List<KeyValuePair<string, int>>();
            var times = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<KeyValuePair<string, int>>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots) if (!String.IsNullOrEmpty(root) && Directory.Exists(root)) pending.Enqueue(new KeyValuePair<string, int>(root, 0));
            var clock = Stopwatch.StartNew();
            int seen = 0;
            while (pending.Count > 0 && seen < MaxEntries && clock.Elapsed < MaxTime)
            {
                var next = pending.Dequeue();
                if (!visited.Add(next.Key.TrimEnd('\\', '/'))) continue;
                try
                {
                    foreach (var info in new DirectoryInfo(next.Key).EnumerateFileSystemInfos())
                    {
                        if (++seen > MaxEntries) break;
                        var attributes = info.Attributes;
                        if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || info.Name.StartsWith(".", StringComparison.Ordinal) ||
                            info.Name.StartsWith("~$", StringComparison.Ordinal)) continue;
                        bool isFolder = (attributes & FileAttributes.Directory) != 0;
                        if (isFolder && (attributes & FileAttributes.ReparsePoint) == 0 && next.Value + 1 < MaxDepth &&
                            !info.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) pending.Enqueue(new KeyValuePair<string, int>(info.FullName, next.Value + 1));
                        if (isFolder != folders || (!isFolder && !KindFits(info.Name, kind, ext))) continue;
                        if (recent && nowUtc - info.LastWriteTimeUtc > RecentDays) continue;
                        int score = Score(info.Name, words, isFolder);
                        if (score == 0) continue;
                        hits.Add(new KeyValuePair<string, int>(info.FullName, score));
                        times[info.FullName] = info.LastWriteTimeUtc;
                    }
                }
                catch (Exception) { } // Unreadable folder: skip it.
            }
            // Best score first; among equals (and always for "recent") the newest first.
            hits.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) {
                if (!recent && a.Value != b.Value) return b.Value.CompareTo(a.Value);
                return times[b.Key].CompareTo(times[a.Key]);
            });
            var result = new List<string>();
            for (int i = 0; i < hits.Count && result.Count < MaxResults; i++)
                if (!best || recent || hits[i].Value == hits[0].Value) result.Add(hits[i].Key);
            return result;
        }
    }

    // The changes themselves. Each returns the new path, or null with a sentence for the user.
    internal static class FileOps
    {
        // name: the name in folder (null: the same name), "name (2)"… when taken.
        internal static string Move(string source, string folder, string name, out string error)
        {
            bool directory = Directory.Exists(source);
            if (directory && FileSafety.Relative(folder, source) != null) { error = Lang.T("Non posso spostare una cartella dentro se stessa.", "I can’t move a folder into itself."); return null; }
            return Free(folder, name ?? Path.GetFileName(source), delegate(string target) { if (directory) Directory.Move(source, target); else File.Move(source, target); }, out error);
        }

        internal static string Copy(string source, string folder, out string error)
        {
            if (Directory.Exists(source)) { error = Lang.T("Copio solo file, non cartelle intere.", "I only copy files, not whole folders."); return null; }
            return Free(folder, Path.GetFileName(source), delegate(string target) { File.Copy(source, target, false); }, out error);
        }

        internal static string Mkdir(string parent, string name, out string error)
        {
            string target = Path.Combine(parent, name);
            if (Directory.Exists(target)) { error = null; return target; }
            return Free(parent, name, delegate(string path) { Directory.CreateDirectory(path); }, out error);
        }

        // Tries name, "name (2)", "name (3)"… and runs the change on the first free one; never overwrites
        // (File.Move, File.Copy(…, false) and Directory.Move refuse an existing target).
        private static string Free(string folder, string name, Action<string> change, out string error)
        {
            error = null;
            for (int n = 1; n <= 999; n++)
            {
                string target = Path.Combine(folder, DownloadRules.Numbered(name, n));
                if (File.Exists(target) || Directory.Exists(target)) continue;
                try { change(target); return target; }
                catch (IOException)
                {
                    if (File.Exists(target) || Directory.Exists(target)) continue;
                    break;
                }
                catch (UnauthorizedAccessException) { break; }
            }
            error = Lang.T("Non ci sono riuscita: forse il file è aperto o la cartella è protetta.", "It didn’t work: maybe the file is open or the folder is protected.");
            return null;
        }

        // Opens a document or folder with its usual app; anything that could run code is shown in its folder instead.
        internal static bool Open(string path, bool folderOnly)
        {
            try
            {
                if (Directory.Exists(path) && !folderOnly) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }).Dispose();
                else if (folderOnly || FileSafety.Runs(path)) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }).Dispose();
                else { var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); if (process != null) process.Dispose(); }
                return true;
            }
            catch (Exception) { return false; }
        }

        // The model's request: the usual payload with the tools this task may use (the model checks them again).
        internal static string WithTools(string payload, bool terminal)
        {
            if (String.IsNullOrEmpty(payload) || !payload.EndsWith("}", StringComparison.Ordinal)) return payload;
            return payload.Substring(0, payload.Length - 1) + ",\"tools\":[\"files\"" + (terminal ? ",\"run\"" : "") + "]}";
        }
    }
}
