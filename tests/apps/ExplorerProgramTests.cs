using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LucyAI.Apps.Explorer;

namespace LucyAI
{
    // The checks of src\apps\explorer. Owned by that program's thread. Run alone with: Tests.exe --app explorer
    internal static class ExplorerProgramTests
    {
        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            try
            {
                Lang.English = false;
                Logic(check);
                Phrases(check);
                Hands(check);
                Window(check);
            }
            finally { Lang.English = english; }
        }

        private static void Logic(Action<bool, string> check)
        {
            check(FileList.Natural("foto 2.jpg", "foto 10.jpg") < 0 && FileList.Natural("a", "B") < 0 && FileList.Natural("x1", "x1") == 0 && FileList.Natural("v007", "v7a") < 0, "explorer: numbers sort as numbers");
            check(FileList.SizeText(0) == "0 B" && FileList.SizeText(1023) == "1023 B" && FileList.SizeText(1536) == "1,5 KB" && FileList.SizeText(1024 * 1024 - 1) == "1 MB" && FileList.SizeText(5L << 30) == "5 GB", "explorer: sizes");
            check(FileList.KindOf("a.PDF", false) == "pdf" && FileList.KindOf("a.exe", false) == "program" && FileList.KindOf("a.xlsx", false) == "sheet" && FileList.KindOf("a.zip", false) == "archive" && FileList.KindOf("x.jpg", true) == "folder", "explorer: kinds");
            var items = new List<FileItem> { Item("b.txt", 5, 3), Item("a.txt", 9, 1), Item("z", -1, 2, true), Item("c.txt", 1, 2) };
            FileList.Sort(items, FileList.BySize, true);
            check(Names(items) == "z a.txt b.txt c.txt", "explorer: largest first, folders on top");
            FileList.Sort(items, FileList.ByDate, true);
            check(Names(items) == "z b.txt c.txt a.txt", "explorer: newest first");
            FileList.Sort(items, FileList.ByName, true);
            check(Names(items) == "z c.txt b.txt a.txt", "explorer: names backwards");
            var trail = new FolderTrail();
            trail.Go(@"C:\"); trail.Go(@"C:\a"); trail.Go(@"C:\a"); trail.Go(@"C:\a\b"); trail.Back();
            check(trail.Here == @"C:\a" && trail.After == @"C:\a\b" && trail.Before == @"C:\", "explorer: back");
            trail.Go(@"C:\c");
            check(!trail.CanForward && trail.Before == @"C:\a", "explorer: a new place forgets forward");
            check(FolderTrail.Up(@"C:\a\b") == @"C:\a" && FolderTrail.Up(@"C:\a") == @"C:\" && FolderTrail.Up(@"C:\") == "" && FolderTrail.Up("") == "", "explorer: up");
            string error;
            check(HandOps.Name(" Offerta 2.pdf ", out error) == "Offerta 2.pdf" && HandOps.Name("a/b", out error) == null && HandOps.Name("con.txt", out error) == null && HandOps.Name("fine.", out error) == null && error != null, "explorer: names typed by hand");
            var shown = new List<FileItem> { Item("Preventivo Rossi.pdf", 1, 1), Item("Preventivo Bianchi.pdf", 1, 1), Item("Note.txt", 1, 1), Item("Note", -1, 1, true) };
            check(ExplorerView.Matches(shown, "note").Count == 1 && ExplorerView.Matches(shown, "note.txt")[0].Name == "Note.txt" && ExplorerView.Matches(shown, "preventivo").Count == 2 &&
                  ExplorerView.Matches(shown, "bianchi").Count == 1 && ExplorerView.Matches(shown, "verdi").Count == 0, "explorer: items by name");
            check(MiniApps.Find("explorer").Actions.All(a => !a.Id.Contains("delete") && !a.Id.Contains("bin") && !a.Id.Contains("remove")), "explorer: Lucy cannot delete");
        }

        private static FileItem Item(string name, long size, int day, bool folder = false)
        {
            return new FileItem { Name = name, Path = @"C:\t\" + name, Size = size, Modified = new DateTime(2026, 1, day), Folder = folder };
        }

        private static string Names(IEnumerable<FileItem> items) { return String.Join(" ", items.Select(i => i.Name)); }

        private static string Said(string text, bool open)
        {
            var command = ExplorerWords.Read(text, open);
            return command == null ? "-" : command.Action + String.Concat(command.Args.OrderBy(a => a.Key).Select(a => " " + a.Key + "=" + a.Value));
        }

        private static void Phrases(Action<bool, string> check)
        {
            var closed = new Dictionary<string, string> {
                { "Lucy, apri i miei file", "show_folder" }, { "open my files", "show_folder" }, { "apri il file manager", "show_folder" },
                { "cosa c'è in Download?", "show_folder folder=Download" }, { "che file ci sono nella cartella Fatture 2026", "show_folder folder=cartella Fatture 2026" },
                { "what's in Documents", "show_folder folder=Documents" }, { "sfoglia Immagini", "show_folder folder=Immagini" },
                { "quanto occupano i video?", "measure_space kind=video" }, { "quanto spazio occupano le foto in Download", "measure_space folder=download kind=image" },
                { "quanto pesa la cartella Lavoro", "measure_space folder=cartella lavoro" }, { "how much space do my videos take up", "measure_space kind=video" }, { "quanto occupano i Documenti", "measure_space folder=documenti" },
                { "quanto pesa un elefante", "-" }, { "how big is the moon", "-" }, { "quanto occupa questa cartella", "-" },
                // Files.cs keeps its own phrases, and the rest is not about files.
                { "trova il file preventivo", "-" }, { "sposta preventivo.pdf in Documenti", "-" }, { "apri Documenti", "-" }, { "indietro", "-" },
                { "cosa c'è in tv stasera", "-" }, { "cosa c'è in programma", "-" }, { "seleziona tutto", "-" }, { "ordina per data", "-" }, { "apri Excel", "-" }
            };
            foreach (var pair in closed) check(Said(pair.Key, false) == pair.Value, "explorer closed: " + pair.Key + " -> " + Said(pair.Key, false));
            var open = new Dictionary<string, string> {
                { "apri i miei file", "show_folder" }, { "vai in Documenti", "show_folder folder=Documenti" }, { "vai nella cartella Lavoro", "show_folder folder=cartella Lavoro" },
                { "entra in Clienti", "show_folder folder=Clienti" }, { "apri Documenti", "show_folder folder=documenti" }, { "apri la cartella Clienti", "show_folder folder=Clienti" },
                { "torna indietro", "go_back" }, { "go back", "go_back" }, { "cartella superiore", "go_up" }, { "go up", "go_up" },
                { "che file ci sono qui?", "list_files" }, { "cosa c'è qui", "list_files" }, { "what files are here", "list_files" },
                { "ordina per data", "sort_files by=date descending=True" }, { "ordina i file per nome", "sort_files by=name descending=False" }, { "ordina dal più grande", "sort_files by=size descending=True" },
                { "sort by size ascending", "sort_files by=size descending=False" }, { "ordina dal più vecchio", "sort_files by=date descending=False" },
                { "trova il file preventivo", "search_files words=preventivo" }, { "cerca fattura Rossi in questa cartella", "search_files words=fattura Rossi" },
                { "seleziona tutto", "select_files kind=all" }, { "seleziona tutti i pdf", "select_files kind=pdf" }, { "sposta tutti i pdf in Clienti", "move_items kind=pdf to=Clienti" }, { "copia le foto sul Desktop", "copy_items kind=image to=Desktop" },
                { "move all the videos to Documents", "move_items kind=video to=Documents" }, { "sposta tutti i file in Clienti", "move_items kind=all to=Clienti" }, { "quanto occupa questa cartella", "measure_space" },
                { "deseleziona", "select_files name=none" }, { "seleziona Preventivo Rossi.pdf", "select_files name=Preventivo Rossi.pdf" },
                { "aprilo", "open_item" }, { "apri il primo", "open_item name=#1" }, { "apri il secondo", "open_item name=#2" }, { "apri Relazione finale.docx", "open_item name=Relazione finale.docx" },
                { "apri la cartella che lo contiene", "show_folder of=" },
                { "crea una cartella Offerte", "new_folder name=Offerte" }, { "crea la cartella Offerte in Documenti", "new_folder name=Offerte place=Documenti" },
                { "rinomina preventivo in offerta", "rename_item name=preventivo new_name=offerta" }, { "rinominalo in Offerta 2026", "rename_item new_name=Offerta 2026" },
                { "sposta Preventivo Rossi.pdf in Clienti", "move_items name=Preventivo Rossi.pdf to=Clienti" }, { "spostali in Clienti", "move_items to=Clienti" }, { "copia questi file in Clienti", "copy_items to=Clienti" },
                { "copia note.txt su Desktop", "copy_items name=note.txt to=Desktop" }, { "annulla l'ultimo spostamento", "undo" },
                // Not hers, also when she is in front.
                { "vai su Gmail", "-" }, { "sposta la finestra sul secondo schermo", "-" }, { "copia il testo in Word", "-" }, { "elimina il file preventivo", "-" }, { "esegui il comando dir", "-" },
                { "apri Excel", "-" }, { "seleziona la riga 3", "-" }, { "cerca il meteo di domani", "-" }, { "ciao", "-" }, { "metti in pausa", "-" }
            };
            foreach (var pair in open) check(Said(pair.Key, true) == pair.Value, "explorer open: " + pair.Key + " -> " + Said(pair.Key, true));
        }

        private static string Box()
        {
            // In the profile: Lucy does not work in the temporary folder, which is under AppData.
            string box = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "LucyProva-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(Path.Combine(box, "Clienti"));
            File.WriteAllText(Path.Combine(box, "Preventivo Rossi.pdf"), "rossi");
            File.WriteAllText(Path.Combine(box, "Preventivo Bianchi.pdf"), "bianchi");
            File.WriteAllText(Path.Combine(box, "Note.txt"), "note");
            return box;
        }

        private static void Hands(Action<bool, string> check)
        {
            string box = Box(), error;
            Func<bool> go = delegate { return false; };
            Action<string> quiet = delegate { };
            try
            {
                string note = Path.Combine(box, "Note.txt"), clients = Path.Combine(box, "Clienti");
                check(HandOps.Rename(note, "Preventivo Rossi.pdf", out error) == null && error != null && File.ReadAllText(note) == "note", "explorer: a rename never overwrites");
                string lower = HandOps.Rename(note, "note.txt", out error);
                check(lower != null && Path.GetFileName(Directory.GetFiles(box, "note.*")[0]) == "note.txt", "explorer: only the capitals of a file");
                check(HandOps.Rename(clients, "clienti", out error) != null && Path.GetFileName(Directory.GetDirectories(box)[0]) == "clienti", "explorer: only the capitals of a folder");
                File.WriteAllText(Path.Combine(clients, "dentro.txt"), "x");
                var copied = HandOps.Put(new[] { clients }, box, false, go, quiet);
                check(copied.Error == null && copied.Done == 1 && File.ReadAllText(Path.Combine(box, "clienti (2)", "dentro.txt")) == "x", "explorer: a folder is copied beside itself " + copied.Error);
                check(HandOps.Put(new[] { box }, clients, false, go, quiet).Error != null && !Directory.Exists(Path.Combine(clients, Path.GetFileName(box))), "explorer: never a folder into itself");
                check(HandOps.Put(new[] { lower }, clients, false, delegate { return true; }, quiet).Done == 0, "explorer: stopping stops");
                File.WriteAllText(Path.Combine(clients, "note.txt"), "altro");
                var moved = HandOps.Put(new[] { lower }, clients, true, go, quiet);
                check(moved.Done == 1 && File.ReadAllText(Path.Combine(clients, "note.txt")) == "altro" && File.ReadAllText(moved.Moves[0].Value) == "note", "explorer: a move keeps both files");
                string junk = Path.Combine(box, "Preventivo Bianchi.pdf");
                check(HandOps.Recycle(new[] { junk }, IntPtr.Zero) && !File.Exists(junk), "explorer: by hand, to the Recycle Bin");
            }
            finally { Directory.Delete(box, true); }
        }

        private static void Window(Action<bool, string> check)
        {
            // As in Lucy, where every action starts from the window's own loop and comes back to it.
            var before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var program = MiniApps.Find("explorer");
            var host = new FakeHost();
            string box = Box();
            host.Allowed.Add(box);
            var view = (ExplorerView)program.Create(host);
            try
            {
                Func<string, object[], MiniResult> act = delegate(string id, object[] pairs) { return AppTests.Do(program, view, id, pairs); };
                var shown = act("show_folder", new object[] { "folder", box });
                check(shown.Ok && view.Panel.Items.Count == 4 && shown.Say.Contains("1 cartella e 3 file"), "explorer: shows a folder: " + shown.Say);
                check(view.State().Contains("Note.txt") && view.State().Contains("[folder] Clienti"), "explorer: tells what is on screen");
                check(!act("show_folder", new object[] { "folder", @"C:\Windows" }).Ok && view.Panel.Here == box, "explorer: Lucy stays in the person's folders");
                check(!act("open_item", new object[] { "name", "preventivo" }).Ok && view.Panel.Chosen().Count == 2 && host.Opened.Count == 0, "explorer: two names fit: she asks");
                check(act("open_item", new object[] { "name", "preventivo rossi" }).Ok && host.Opened.Single() == Path.Combine(box, "Preventivo Rossi.pdf"), "explorer: opens in Lucy's programs");
                check(act("rename_item", new object[] { "new_name", "Offerta" }).Ok && File.Exists(Path.Combine(box, "Offerta.pdf")), "explorer: renames the selected file, keeping its type");
                var move = act("move_items", new object[] { "to", "Clienti" });
                check(move.Ok && File.Exists(Path.Combine(box, "Clienti", "Offerta.pdf")) && !File.Exists(Path.Combine(box, "Offerta.pdf")), "explorer: moves it into a folder shown: " + move.Say);
                check(act("undo", new object[0]).Ok && File.Exists(Path.Combine(box, "Offerta.pdf")), "explorer: and puts it back");
                check(act("undo", new object[0]).Ok && File.Exists(Path.Combine(box, "Preventivo Rossi.pdf")) && !act("undo", new object[0]).Ok, "explorer: the name too, then nothing is left");
                check(act("copy_items", new object[] { "name", "Note.txt", "to", "Clienti" }).Ok && File.Exists(Path.Combine(box, "Note.txt")) && File.Exists(Path.Combine(box, "Clienti", "Note.txt")), "explorer: copies");
                check(act("new_folder", new object[] { "name", "Offerte" }).Ok && Directory.Exists(Path.Combine(box, "Offerte")), "explorer: new folder here");
                check(!act("move_items", new object[] { "name", "Note.txt", "to", @"C:\" }).Ok && File.Exists(Path.Combine(box, "Note.txt")), "explorer: never outside the person's folders");
                check(act("show_folder", new object[] { "folder", "Clienti" }).Ok && act("go_up", new object[0]).Ok && view.Panel.Here == box && act("go_back", new object[0]).Ok && view.Panel.Here.EndsWith("Clienti"), "explorer: in, up and back");
                act("go_up", new object[0]);
                check(act("search_files", new object[] { "words", "bianchi" }).Ok && view.Panel.Items.Count == 1, "explorer: searches");
                check(act("show_folder", new object[] { "of", "#1" }).Ok && view.Panel.Here == box && view.Panel.Chosen().Single().EndsWith("Bianchi.pdf"), "explorer: from a result to its folder");
                var weight = act("measure_space", new object[] { "kind", "pdf" });
                check(weight.Ok && weight.Say.Contains("i PDF occupano 12 B (2 file)") && weight.Say.Contains("Bianchi.pdf"), "explorer: only the total: " + weight.Say);
                check(act("measure_space", new object[0]).Say.Contains("Di più: i PDF 12 B"), "explorer: what takes the room");
                check(act("move_items", new object[] { "kind", "pdf", "to", "Offerte" }).Ok && Directory.GetFiles(Path.Combine(box, "Offerte")).Length == 2 && File.Exists(Path.Combine(box, "Note.txt")), "explorer: moves a kind at once");
                check(act("undo", new object[0]).Ok && Directory.GetFiles(box, "*.pdf").Length == 2, "explorer: and one undo brings all back");
                act("select_files", new object[] { "name", "Note.txt" });
                var shared = program.Share(view.Save());
                check(shared.Count == 1 && shared[0].Kind == MiniKind.File && (string)shared[0].Value == Path.Combine(box, "Note.txt"), "explorer: the selected file for the other programs");
                act("sort_files", new object[] { "by", "size", "descending", true });
                var saved = view.Save();
                check(MiniJson.Str(saved, "folder") == box && MiniJson.Str(saved, "sort") == "size", "explorer: remembers folder and order");
                File.WriteAllText(Path.Combine(box, "Arrivato.txt"), "nuovo");
                for (int i = 0; i < 60 && view.Panel.Items.All(x => x.Name != "Arrivato.txt"); i++) AppTests.Pump(100);
                check(view.Panel.Items.Any(x => x.Name == "Arrivato.txt"), "explorer: notices a new file by itself");
                var late = view.Run("show_folder", MiniJson.Map("folder", "Clienti"), CancellationToken.None);
                view.Dispose();
                check(AppTests.Wait(late) != null, "explorer: closing never leaves Lucy waiting");
            }
            finally { SynchronizationContext.SetSynchronizationContext(before); view.Dispose(); Directory.Delete(box, true); }
        }
    }
}
