using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using LucyAI.Apps.Pdf;

namespace LucyAI
{
    // The checks of src\apps\pdf. Owned by that program's thread. Run alone with: Tests.exe --app pdf
    internal static class PdfProgramTests
    {
        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            string folder = Path.Combine(Path.GetTempPath(), "lucy pdf è " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Lang.English = false;
                Phrases(check);
                Words(check);
                PdfFile.Prepare();
                Engine(check, folder);
                Window(check, folder);
                Paper(check, folder);
            }
            finally
            {
                Lang.English = english;
                for (int i = 0; i < 20; i++) try { Directory.Delete(folder, true); break; } catch (IOException) { AppTests.Pump(100); }
            }
        }

        private static string Say(string text, bool open)
        {
            var c = PdfWords.Read(text, open);
            return c == null ? "" : (c.Action + " " + String.Join(" ", c.Args.Values)).Trim();
        }

        private static void Phrases(Action<bool, string> check)
        {
            var closed = new Dictionary<string, string> {
                { "Apri il PDF contratto", "open_file contratto" }, { "Lucy, apri il pdf del contratto di affitto", "open_file contratto di affitto" }, { "apri Fattura 12.pdf", "open_file Fattura 12.pdf" },
                { "Ehi Lucy, aprimi l'ultimo pdf scaricato per favore", "open_file #latest" }, { "apri un pdf", "choose_file" }, { "open the PDF invoice", "open_file invoice" }, { "mostrami il documento pdf chiamato Curriculum Elena.", "open_file Curriculum Elena" },
                { "vai a pagina 3", "" }, { "cerca canone", "" }, { "stampa", "" }, { "apri il pdf contratto e dimmi quanto costa", "" }, { "apri il pdf contratto con Acrobat", "" }, { "trova i pdf", "" }, { "crea un pdf", "" }, { "apri Excel", "" }
            };
            foreach (var pair in closed) check(Say(pair.Key, false) == pair.Value, "pdf closed: «" + pair.Key + "» → " + Say(pair.Key, false));
            var open = new Dictionary<string, string> {
                { "vai a pagina 3", "go_to_page 3" }, { "pagina dodici", "go_to_page 12" }, { "vai alla terza pagina", "go_to_page 3" }, { "go to page 5", "go_to_page 5" }, { "prossima pagina", "turn_page next" }, { "vai avanti", "turn_page next" },
                { "pagina precedente", "turn_page previous" }, { "torna alla prima pagina", "turn_page first" }, { "vai all'ultima pagina", "turn_page last" }, { "Cerca «canone»", "find_text canone" }, { "cerca la parola disdetta nel documento", "find_text disdetta" },
                { "find deposit in the pdf", "find_text deposit" }, { "prossimo risultato", "next_result False" }, { "zoom al 150%", "zoom 150" }, { "ingrandisci", "zoom in" }, { "rimpicciolisci la pagina", "zoom out" }, { "adatta alla larghezza", "zoom width" },
                { "pagina intera", "zoom page" }, { "stampalo", "print" }, { "stampa il documento", "print" }, { "copia la pagina", "copy_text page" }, { "copia tutto", "copy_text document" }, { "leggi la pagina", "read_page" }, { "leggimi pagina 2", "read_page 2" },
                { "Quanto è il canone nel documento?", "ask_document Quanto è il canone nel documento" }, { "cosa dice il pdf sulla disdetta?", "ask_document cosa dice il pdf sulla disdetta" },
                { "di cosa parla il pdf?", "" }, { "cosa dice il documento?", "" }, { "riassumi", "" }, { "cerca foto del mare su internet", "" }, { "trova il file preventivo", "" }, { "clicca Salva", "" }, { "chiudi", "" }, { "pagina bianca", "" }
            };
            foreach (var pair in open) check(Say(pair.Key, true) == pair.Value, "pdf open: «" + pair.Key + "» → " + Say(pair.Key, true));
        }

        private static void Words(Action<bool, string> check)
        {
            check(PdfPageText.Fold("Perché  l’\uFB01lo\u0002\r\ndi \u201CARIA\u201D") == "perche l'filodi \"aria\"", "pdf: accents, ligatures and split words are folded");
            check(PdfLink.Safe("https://example.com/a") != null && PdfLink.Safe("mailto:a@example.com") != null && PdfLink.Safe("file:///C:/Windows/calc.exe") == null && PdfLink.Safe("ms-msdt:/id") == null && PdfLink.Safe(@"\\server\a") == null, "pdf: only web and mail links");
            var pages = Enumerable.Range(1, 300).Select(i => "Pagina " + i + ". " + String.Concat(Enumerable.Repeat("Testo qualunque del documento. ", 60)) + (i == 217 ? "La penale per il recesso anticipato è di 900 euro." : "")).ToList();
            var found = PdfExcerpt.Pick(pages, "Quanto è la penale di recesso?", 3000);
            check(!found.Whole && found.Best == 217 && found.Text.Contains("900 euro") && found.Text.Length <= 3000, "pdf: the passage that answers is found in 300 pages");
            var sum = PdfExcerpt.Pick(pages, "", 3000);
            check(sum.Text.Length > 1500 && sum.Text.Length <= 3000 && sum.Pages.Contains(1) && sum.Pages.Max > 200, "pdf: a summary reads the whole length");
            check(PdfExcerpt.Pick(new[] { "", " " }, "x", 500).Text == "" && PdfExcerpt.Pick(new[] { "ciao" }, "", 500).Whole, "pdf: empty and short documents");
        }

        private static string Fixture(string name) { return Path.Combine("tests", "apps", "pdf", name); }

        private static PdfProblem? Problem(string path, string key = null) { try { using (new PdfFile(path, key)) return null; } catch (PdfException e) { return e.Problem; } }

        private static void Engine(Action<bool, string> check, string folder)
        {
            string path = Path.Combine(folder, "Così è.pdf");
            File.Copy(Fixture("prova.pdf"), path);
            using (var file = new PdfFile(path))
            {
                check(file.Pages == 4 && file.MayCopy && file.MayPrint, "pdf: opens a path with accents");
                var text = file.Text(0);
                check(text.Clean().Contains("Il canone è di 650 euro al mese"), "pdf: reads the text");
                check(text.Links.Count == 2 && text.Links[0].Page == 2 && text.Links[1].Address == "https://example.com/a", "pdf: links to pages and sites, not to programs");
                check(text.Find("perche", 0).Count() == 1 && text.Find("sei mesi prima della", 0).Count() == 1, "pdf: finds without accents and across lines");
                var box = text.Lines(text.Find("perche", 0).First().From, text.Find("perche", 0).First().To).Single();
                check(box.Left > 55 && box.Left < 65 && box.Top > 120 && box.Bottom < 145 && text.Caret(box.Left + 1, box.Top + 5) == text.Find("perche", 0).First().From, "pdf: a word is where it is drawn");
                var turned = file.Text(2);
                check(file.Width(2) > file.Height(2) && turned.Box(0).Left > 700 && turned.Box(0).Top < 100, "pdf: a rotated page keeps its places");
                check(Dark(file, 0, 60, 280, 240, 330) > 40, "pdf: a filled form field is drawn");
                check(Dark(file, 3, 150, 400, 250, 450) == 100 * 50, "pdf: drawings");
                File.Move(path, path + ".bak"); // The user can still move an open file.
                File.Move(path + ".bak", path);
                check(file.Text(1).Clean().Contains("1300 euro"), "pdf: other programs can move an open file");
            }
            check(Problem(Fixture("chiuso.pdf")) == PdfProblem.Password && Problem(Fixture("chiuso.pdf"), "no") == PdfProblem.Password, "pdf: a password is asked");
            using (var file = new PdfFile(Fixture("chiuso.pdf"), "segreto")) check(file.Pages == 4 && !file.MayCopy && !file.MayPrint && file.MayRead, "pdf: the author's limits");
            string bad = Path.Combine(folder, "rotto.pdf");
            File.WriteAllText(bad, "non sono un pdf");
            check(Problem(bad) == PdfProblem.Damaged && Problem(Path.Combine(folder, "manca.pdf")) == PdfProblem.Missing, "pdf: damaged and missing files");
        }

        // Dark pixels in a part of a page drawn at one pixel for each point.
        private static int Dark(PdfFile file, int page, int left, int top, int right, int bottom)
        {
            int count = 0;
            file.Render(page, (int)file.Width(page), (int)file.Height(page), left, top, right - left, bottom - top, false, (pixels, stride) => {
                for (int y = 0; y < bottom - top; y++) for (int x = 0; x < right - left; x++) if (System.Runtime.InteropServices.Marshal.ReadByte(pixels, y * stride + x * 4 + 1) < 160) count++;
            });
            return count;
        }

        private static void Window(Action<bool, string> check, string folder)
        {
            var program = MiniApps.Find("pdf");
            var host = new FakeHost();
            host.Allowed.Add(folder);
            string old = Path.Combine(folder, "Contratto vecchio.pdf"), path = Path.Combine(folder, "Contratto casa.pdf");
            File.Copy(Fixture("prova.pdf"), old);
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-9));
            File.Copy(Fixture("prova.pdf"), path);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            string root = MiniStore.Root;
            MiniStore.Root = Path.Combine(folder, "store");
            var window = new MiniWindow(program, host) { Width = 900, Height = 640, Left = 0, Top = 0 };
            try
            {
                window.Show();
                var view = (PdfView)window.View;
                check(!AppTests.Do(program, view, "go_to_page", "page", 2).Ok && view.State().Length > 0 && AppTests.Wait(view.Text(1000, CancellationToken.None)) == "", "pdf: nothing open is said");
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext()); // As a Windows Forms menu leaves it.
                check(!AppTests.Do(program, view, "open_file", "path", "inesistente").Ok, "pdf: a missing name is said");
                check(!AppTests.Do(program, view, "open_file", "path", @"\\server\share\a.pdf").Ok, "pdf: no network addresses from a request");
                var said = AppTests.Do(program, view, "open_file", "path", "contratto");
                check(said.Ok && view.Title == "Contratto casa.pdf" && said.Say.Contains("2"), "pdf: opened by name, the newest of two");
                AppTests.Pump(600);
                check(AppTests.Do(program, view, "go_to_page", "page", 3).Ok && view.Pages.Current == 2, "pdf: goes to a page");
                check(!AppTests.Do(program, view, "go_to_page", "page", 9).Ok && view.Pages.Current == 2, "pdf: a page that isn't there");
                AppTests.Do(program, view, "turn_page", "where", "previous");
                check(view.Pages.Current == 1, "pdf: turns back");
                AppTests.Do(program, view, "turn_page", "where", "last");
                check(view.Pages.Current == 3 && AppTests.Do(program, view, "turn_page", "where", "next").Ok && view.Pages.Current == 3, "pdf: stops at the last page");
                said = AppTests.Do(program, view, "find_text", "text", "perche");
                AppTests.Pump(300);
                check(said.Say == "L’ho trovato 2 volte, alle pagine 1 e 3. Ti mostro pagina 1." && MiniJson.Write(said.Data).Contains("\"count\":2"), "pdf: says how many times and where: " + said.Say);
                check(said.Ok && view.Pages.Hits.Count == 2 && view.Pages.Hits[0].Page == 0 && view.Pages.Hits[1].Page == 2 && view.Pages.Current == 0, "pdf: finds in the whole document, in order");
                AppTests.Do(program, view, "next_result", "back", false);
                AppTests.Pump(300);
                check(view.Pages.Hit == 1 && view.Pages.Current == 2, "pdf: next result");
                AppTests.Do(program, view, "next_result");
                AppTests.Pump(300);
                check(view.Pages.Hit == 0 && view.Pages.Current == 0, "pdf: and around");
                check(!AppTests.Do(program, view, "find_text", "text", "elefante").Ok, "pdf: not found is said");
                double before = view.Pages.Zoom;
                AppTests.Do(program, view, "zoom", "how", "in");
                check(view.Pages.Zoom > before && AppTests.Do(program, view, "zoom", "percent", 300).Ok && view.Pages.Zoom == 3, "pdf: zoom");
                AppTests.Pump(900); // The part on screen is drawn again, sharp.
                AppTests.Do(program, view, "zoom", "how", "width");
                AppTests.Do(program, view, "turn_page", "where", "first");
                AppTests.Pump(500);
                said = AppTests.Do(program, view, "ask_document", "question", "Quanto è il canone?");
                check(said.Ok && said.Say.Contains("650 euro") && said.Say.Contains("pagina 1"), "pdf: answers without a model: " + said.Say);
                host.Written = "Il canone è di 650 euro.";
                check(AppTests.Do(program, view, "ask_document", "question", "Quanto è il canone?").Say == "Il canone è di 650 euro. (pagina 1)", "pdf: answers with a model");
                check(AppTests.Do(program, view, "read_page", "page", 2).Say == "Pagina larga: il deposito vale 1300 euro.", "pdf: reads a page");
                check(AppTests.Wait(view.Text(4000, CancellationToken.None)).Contains("Terza pagina"), "pdf: gives Lucy its text");
                AppTests.Do(program, view, "copy_text", "what", "page");
                check(Clipboard.GetText().Contains("1300 euro"), "pdf: copies a page");
                check(!AppTests.Do(program, view, "copy_text", "what", "selection").Ok, "pdf: nothing selected");
                view.Pages.SelectAll();
                check(AppTests.Do(program, view, "copy_text", "what", "selection").Ok && Clipboard.GetText().Contains("Terza pagina") && Clipboard.GetText().Contains("Contratto di affitto"), "pdf: copies the selection");

                AppTests.Do(program, view, "go_to_page", "page", 3);
                var saved = view.Save();
                check(MiniJson.Str(saved, "path") == path && (double)saved["page"] == 3, "pdf: remembers file and page");
                var shared = program.Share(saved);
                check(shared.Count == 1 && shared[0].Kind == MiniKind.File && (string)shared[0].Value == path && shared[0].Name == "Contratto casa.pdf" && program.Share(MiniJson.Map()).Count == 0, "pdf: offers the open file to the other programs");
                view.Load((IDictionary<string, object>)MiniJson.Parse(MiniJson.Write(saved)));
                AppTests.Pump(1000);
                check(view.Pages.File != null && view.Pages.Current == 2, "pdf: comes back to the page");

                said = AppTests.Do(program, view, "open_file", "path", Path.GetFullPath(Fixture("chiuso.pdf")));
                check(!said.Ok && said.Say.Contains("password") && view.State().Contains("password") && view.Save() == null, "pdf: a protected file waits for its password");
                check(AppTests.Do(program, view, "open_file", "path", path).Ok, "pdf: and another one opens");
                Scan(check, program, view);
                Long(check, program, view, folder);
                Exception lost = null;
                try { var task = view.Text(4000, CancellationToken.None); window.Close(); AppTests.Wait(task); } catch (OperationCanceledException) { } catch (Exception e) { lost = e; }
                check(lost == null, "pdf: closes while reading");
            }
            finally { window.Close(); MiniStore.Root = root; }
        }

        private static void Scan(Action<bool, string> check, MiniProgram program, PdfView view)
        {
            AppTests.Do(program, view, "open_file", "path", Path.GetFullPath(Fixture("scansione.pdf")));
            if (!WindowsOcr.Available) { Console.WriteLine("--  no Windows OCR here: scans not tested"); return; }
            var said = AppTests.Do(program, view, "find_text", "text", "275 euro");
            if (!said.Ok && AppTests.Do(program, view, "read_page").Say.Length == 0) { Console.WriteLine("--  no OCR language here: scans not tested"); return; }
            var hit = view.Pages.Hits.Count == 0 ? new PdfBox() : view.Pages.TextOf(0) == null ? new PdfBox() : view.Pages.TextOf(0).Lines(view.Pages.Hits[0].From, view.Pages.Hits[0].To)[0];
            check(said.Ok && hit.Top > 100 && hit.Top < 170 && hit.Left > 100, "pdf: finds words in a scan, where they are: " + said.Say + " " + hit.Left + "," + hit.Top);
        }

        // A thousand pages: quick, and as light as a letter.
        private static void Long(Action<bool, string> check, MiniProgram program, PdfView view, string folder)
        {
            string path = Path.Combine(folder, "lungo.pdf");
            File.WriteAllBytes(path, PdfSample.Make(Enumerable.Range(1, 1000).Select(i => new[] { "Capitolo " + i }.Concat(Enumerable.Repeat("Una riga di testo come tante, per riempire la pagina.", 25)).Concat(new[] { i == 900 ? "Qui si parla di balene." : "" }).ToArray()).ToList()));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            AppTests.Do(program, view, "open_file", "path", path);
            long opened = clock.ElapsedMilliseconds;
            AppTests.Pump(500);
            var me = System.Diagnostics.Process.GetCurrentProcess();
            long before = me.PrivateMemorySize64;
            clock.Restart();
            var said = AppTests.Do(program, view, "find_text", "text", "balene");
            long found = clock.ElapsedMilliseconds;
            for (int i = 1; i <= 1000; i += 25) { AppTests.Do(program, view, "go_to_page", "page", i); AppTests.Pump(30); }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            me.Refresh();
            long grown = (me.PrivateMemorySize64 - before) >> 20;
            check(said.Say.Contains("900") && opened < 5000 && found < 15000 && grown < 200, "pdf: 1000 pages, open " + opened + " ms, search " + found + " ms, memory +" + grown + " MB");
        }

        private static void Paper(Action<bool, string> check, string folder)
        {
            var settings = new PrinterSettings { PrinterName = "Microsoft Print to PDF" };
            if (!settings.IsValid) { Console.WriteLine("--  no printer here: printing not tested"); return; }
            string path = Path.Combine(folder, "stampa.pdf");
            settings.PrintToFile = true;
            settings.PrintFileName = path;
            var work = Task.Run(() => { using (var file = new PdfFile(Fixture("prova.pdf"))) PdfPrint.Run(file, settings, 0, 1); return true; });
            AppTests.Wait(work, 60);
            for (int i = 0; i < 100 && Problem(path) != null; i++) AppTests.Pump(200);
            using (var file = new PdfFile(path))
                check(file.Pages == 2 && Dark(file, 0, 50, 40, 300, 100) > 200, "pdf: prints the pages asked for, " + file.Width(0) + "x" + file.Height(0) + " and " + file.Width(1) + "x" + file.Height(1));
        }
    }
}
